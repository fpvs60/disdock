package main

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/http/httptest"
	"net/url"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"testing"
	"time"
)

// fakeSystem records what the API asks systemd to do.
type fakeSystem struct {
	mu      sync.Mutex
	calls   []string
	units   map[string]string
	state   map[string]UnitState
	logs    []LogLine
	users   map[string]bool
	builds  int
	buildCh chan struct{}

	buildFail      func(Bot) error // makes the install command fail
	crashOnRestart bool            // next (re)start crash-loops
}

func newFake() *fakeSystem {
	return &fakeSystem{units: map[string]string{}, state: map[string]UnitState{}, users: map[string]bool{}}
}

func (f *fakeSystem) record(s string) { f.mu.Lock(); f.calls = append(f.calls, s); f.mu.Unlock() }
func (f *fakeSystem) EnsureUser(name, home string) (int, int, error) {
	f.record("useradd " + name)
	f.users[name] = true
	return -1, -1, nil // tests run unprivileged: no chown
}
func (f *fakeSystem) RemoveUser(name string) error {
	f.record("userdel " + name)
	delete(f.users, name)
	return nil
}
func (f *fakeSystem) WriteUnit(name, content string) (bool, error) {
	changed := f.units[name] != content
	f.units[name] = content
	return changed, nil
}
func (f *fakeSystem) RemoveUnit(name string) error {
	delete(f.units, name)
	f.record("rm " + name)
	return nil
}
func (f *fakeSystem) Reload() error { f.record("daemon-reload"); return nil }
func (f *fakeSystem) Systemctl(action, unit string) error {
	f.record(action + " " + unit)
	f.mu.Lock()
	defer f.mu.Unlock()
	switch action {
	case "start", "restart":
		st := f.state[unit]
		st.Active, st.NRestarts = "active", 0
		if f.crashOnRestart {
			st.NRestarts, f.crashOnRestart = 1, false
		}
		f.state[unit] = st
	case "stop":
		f.state[unit] = UnitState{Active: "inactive"}
	}
	return nil
}
func (f *fakeSystem) Show(unit string) (UnitState, error) {
	f.mu.Lock()
	defer f.mu.Unlock()
	st, ok := f.state[unit]
	if !ok {
		return UnitState{Active: "inactive"}, nil
	}
	return st, nil
}
func (f *fakeSystem) Logs(units []string, after int64, limit int) ([]LogLine, error) {
	var out []LogLine
	for _, l := range f.logs {
		if l.Micros > after {
			out = append(out, l)
		}
	}
	return out, nil
}
func (f *fakeSystem) RunBuild(b Bot, s *Store) error {
	f.record("build " + b.ID)
	if f.buildCh != nil {
		<-f.buildCh
	}
	if f.buildFail != nil {
		return f.buildFail(b)
	}
	return nil
}

type harness struct {
	t      *testing.T
	srv    *httptest.Server
	sys    *fakeSystem
	store  *Store
	cfg    *Config
	token  string
	secret string
}

func setup(t *testing.T) *harness {
	t.Helper()
	dir := t.TempDir()
	cfg := DefaultConfig()
	cfg.DataDir, cfg.UnitDir = filepath.Join(dir, "data"), filepath.Join(dir, "units")
	client, secret, err := cfg.AddClient("test")
	if err != nil {
		t.Fatal(err)
	}
	store, err := NewStore(cfg.DataDir)
	if err != nil {
		t.Fatal(err)
	}
	sys := newFake()
	h := &harness{t: t, sys: sys, store: store, cfg: cfg, secret: secret}
	h.srv = httptest.NewServer(NewServer(cfg, store, sys).Handler())
	t.Cleanup(h.srv.Close)
	res, err := http.PostForm(h.srv.URL+"/oauth2/token", url.Values{"grant_type": {"client_credentials"}, "client_id": {client.ID}, "client_secret": {secret}})
	if err != nil {
		t.Fatal(err)
	}
	var tok map[string]any
	json.NewDecoder(res.Body).Decode(&tok)
	res.Body.Close()
	if res.StatusCode != 200 || tok["access_token"] == nil {
		t.Fatalf("token: %d %v", res.StatusCode, tok)
	}
	h.token = tok["access_token"].(string)
	return h
}

func (h *harness) do(method, path string, body []byte, contentType string) (int, []byte) {
	h.t.Helper()
	req, _ := http.NewRequest(method, h.srv.URL+path, bytes.NewReader(body))
	req.Header.Set("Authorization", "Bearer "+h.token)
	if contentType != "" {
		req.Header.Set("Content-Type", contentType)
	}
	res, err := http.DefaultClient.Do(req)
	if err != nil {
		h.t.Fatal(err)
	}
	defer res.Body.Close()
	data, _ := io.ReadAll(res.Body)
	return res.StatusCode, data
}

func (h *harness) json(method, path string, body any, want int) map[string]any {
	h.t.Helper()
	var raw []byte
	if body != nil {
		raw, _ = json.Marshal(body)
	}
	code, data := h.do(method, path, raw, "application/json")
	if code != want {
		h.t.Fatalf("%s %s: got %d want %d: %s", method, path, code, want, data)
	}
	out := map[string]any{}
	json.Unmarshal(data, &out)
	return out
}

func (h *harness) create(name string) string {
	h.t.Helper()
	b := h.json("POST", "/api/servers", map[string]any{"name": name, "runtime": "node", "start": "node index.js", "install": "npm ci --omit=dev"}, 201)
	return b["id"].(string)
}

func TestAuthentication(t *testing.T) {
	h := setup(t)
	res, _ := http.Get(h.srv.URL + "/api/servers")
	if res.StatusCode != 401 {
		t.Fatalf("no token: %d", res.StatusCode)
	}
	res, _ = http.PostForm(h.srv.URL+"/oauth2/token", url.Values{"grant_type": {"client_credentials"}, "client_id": {h.cfg.Clients[0].ID}, "client_secret": {"wrong"}})
	if res.StatusCode != 401 {
		t.Fatalf("wrong secret: %d", res.StatusCode)
	}
	res, _ = http.Get(h.srv.URL + "/")
	if res.StatusCode != 200 {
		t.Fatalf("probe: %d", res.StatusCode)
	}
	// Requests carrying a foreign Host header are refused (DNS rebinding).
	req, _ := http.NewRequest("GET", h.srv.URL+"/", nil)
	req.Host = "evil.example:7745"
	res, _ = http.DefaultClient.Do(req)
	if res.StatusCode != 403 {
		t.Fatalf("foreign host: %d", res.StatusCode)
	}
	// Expired tokens stop working.
	srv := NewServer(h.cfg, h.store, h.sys)
	tok, ok := srv.auth.Issue(h.cfg.Clients[0].ID, "x")
	if ok || tok != "" {
		t.Fatal("wrong secret issued a token")
	}
}

func TestTokenExpiry(t *testing.T) {
	cfg := DefaultConfig()
	c, secret, _ := cfg.AddClient("t")
	a := NewAuth(func() []Client { return cfg.Clients })
	now := time.Now()
	a.now = func() time.Time { return now }
	tok, ok := a.Issue(c.ID, secret)
	if !ok {
		t.Fatal("valid client refused")
	}
	r := httptest.NewRequest("GET", "/", nil)
	r.Header.Set("Authorization", "Bearer "+tok)
	if !a.Valid(r) {
		t.Fatal("fresh token refused")
	}
	now = now.Add(tokenLifetime + time.Second)
	if a.Valid(r) {
		t.Fatal("expired token accepted")
	}
}

func TestBotLifecycle(t *testing.T) {
	h := setup(t)
	id := h.create("Zeta")
	h.create("alpha")
	list := h.json("GET", "/api/servers?limit=100&page=1", nil, 200)
	servers := list["servers"].([]any)
	if len(servers) != 2 || servers[0].(map[string]any)["name"] != "alpha" {
		t.Fatalf("list: %v", list)
	}
	if list["metadata"].(map[string]any)["paging"].(map[string]any)["total"].(float64) != 2 {
		t.Fatal("paging total")
	}
	if !h.sys.users[UserName(id)] {
		t.Fatal("bot user not created")
	}
	st := h.json("GET", "/api/servers/"+id+"/status", nil, 200)
	if st["running"] != false || st["installing"] != false {
		t.Fatalf("status before start: %v", st)
	}
	h.json("POST", "/api/servers/"+id+"/start", nil, 204)
	unit := h.sys.units[UnitName(id)]
	for _, want := range []string{"User=dd-" + id, "ProtectSystem=strict", "NoNewPrivileges=yes", "EnvironmentFile=-", "MemoryMax=512M", "ReadWritePaths="} {
		if !strings.Contains(unit, want) {
			t.Fatalf("unit misses %q:\n%s", want, unit)
		}
	}
	if st := h.json("GET", "/api/servers/"+id+"/status", nil, 200); st["running"] != true {
		t.Fatalf("status after start: %v", st)
	}
	calls := strings.Join(h.sys.calls, "|")
	if !strings.Contains(calls, "enable "+UnitName(id)) || !strings.Contains(calls, "start "+UnitName(id)) {
		t.Fatalf("calls: %s", calls)
	}
	h.json("POST", "/api/servers/"+id+"/stop", nil, 204)
	if st := h.json("GET", "/api/servers/"+id+"/status", nil, 200); st["running"] != false {
		t.Fatal("still running after stop")
	}
	if !strings.Contains(strings.Join(h.sys.calls, "|"), "disable "+UnitName(id)) {
		t.Fatal("stopped bot still enabled at boot")
	}
	h.json("PUT", "/api/servers/"+id, map[string]any{"name": "Zeta 2", "start": "node dist/index.js"}, 200)
	b, _ := h.store.Get(id)
	if b.Name != "Zeta 2" || b.Start != "node dist/index.js" {
		t.Fatalf("update: %+v", b)
	}
	script, _ := os.ReadFile(filepath.Join(h.store.BotDir(id), "start.sh"))
	if string(script) != "#!/bin/sh\nnode dist/index.js\n" {
		t.Fatalf("start script: %q", script)
	}
	if code, _ := h.do("DELETE", "/api/servers/"+id, nil, ""); code != 204 {
		t.Fatalf("delete: %d", code)
	}
	if _, err := os.Stat(h.store.BotDir(id)); !os.IsNotExist(err) {
		t.Fatal("bot folder kept")
	}
	if h.sys.users[UserName(id)] {
		t.Fatal("bot user kept")
	}
	h.json("GET", "/api/servers/"+id+"/status", nil, 404)
	h.json("GET", "/api/servers/ABC/status", nil, 404)
}

func TestCreateValidation(t *testing.T) {
	h := setup(t)
	for _, body := range []map[string]any{
		{"name": "", "start": "node ."},
		{"name": "x", "start": ""},
		{"name": "x", "start": "node .\nrm -rf /"},
		{"name": "x", "start": "node .", "runtime": "cobol"},
		{"name": "a\nb", "start": "node ."},
	} {
		h.json("POST", "/api/servers", body, 400)
	}
}

func TestVariables(t *testing.T) {
	h := setup(t)
	id := h.create("vars")
	data := h.json("GET", "/api/servers/"+id+"/data", nil, 200)["data"].(map[string]any)
	tok := data["DISCORD_TOKEN"].(map[string]any)
	if tok["type"] != "password" || tok["userEditable"] != true {
		t.Fatalf("token variable: %v", tok)
	}
	// The app posts a flat {"KEY": value} map, sorted.
	code, body := h.do("POST", "/api/servers/"+id+"/data", []byte(`{"DISCORD_TOKEN":"abc\"d\\e","PREFIX":"!","DEBUG":true,"SHARDS":2}`), "application/json")
	if code != 204 {
		t.Fatalf("set: %d %s", code, body)
	}
	env, _ := os.ReadFile(h.store.EnvFile(id))
	want := "DEBUG=\"true\"\nDISCORD_TOKEN=\"abc\\\"d\\\\e\"\nPREFIX=\"!\"\nSHARDS=\"2\"\n"
	if !strings.HasSuffix(string(env), want) {
		t.Fatalf("env file:\n%s", env)
	}
	data = h.json("GET", "/api/servers/"+id+"/data", nil, 200)["data"].(map[string]any)
	if data["SHARDS"].(map[string]any)["value"].(float64) != 2 || data["DEBUG"].(map[string]any)["value"] != true {
		t.Fatalf("values: %v", data)
	}
	if data["PREFIX"].(map[string]any)["type"] == "password" || data["DISCORD_TOKEN"].(map[string]any)["value"] != "abc\"d\\e" {
		t.Fatalf("types: %v", data)
	}
	for _, bad := range []string{`{"BAD-NAME":"x"}`, `{"X":"a\nb"}`, `{"X":{"y":1}}`, `not json`} {
		if code, _ := h.do("POST", "/api/servers/"+id+"/data", []byte(bad), "application/json"); code != 400 {
			t.Fatalf("%s accepted: %d", bad, code)
		}
	}
	if runtime.GOOS != "windows" {
		info, _ := os.Stat(h.store.EnvFile(id))
		if info.Mode().Perm() != 0o600 {
			t.Fatalf("env file mode %v", info.Mode().Perm())
		}
	}
}

func TestFiles(t *testing.T) {
	h := setup(t)
	id := h.create("files")
	base := "/api/servers/" + id + "/file/"
	if code, body := h.do("PUT", base+"src/index.js", []byte("console.log(1)"), "application/octet-stream"); code != 204 {
		t.Fatalf("put: %d %s", code, body)
	}
	if code, _ := h.do("PUT", base+"data?folder=true", nil, ""); code != 204 {
		t.Fatal("mkdir")
	}
	code, body := h.do("GET", base+"src/index.js", nil, "")
	if code != 200 || string(body) != "console.log(1)" {
		t.Fatalf("get: %d %q", code, body)
	}
	code, body = h.do("GET", base, nil, "")
	var list []FileEntry
	json.Unmarshal(body, &list)
	if code != 200 || len(list) != 2 || list[0].Name != "data" || list[0].IsFile || list[1].Name != "src" {
		t.Fatalf("list root: %d %s", code, body)
	}
	code, body = h.do("GET", base+"src", nil, "")
	json.Unmarshal(body, &list)
	if len(list) != 1 || !list[0].IsFile || list[0].Size != 14 || list[0].Extension != "js" {
		t.Fatalf("list src: %s", body)
	}
	// Overwrite keeps a single file and no temporary leftovers.
	h.do("PUT", base+"src/index.js", []byte("v2"), "application/octet-stream")
	entries, _ := os.ReadDir(filepath.Join(h.store.AppDir(id), "src"))
	if len(entries) != 1 {
		t.Fatalf("leftovers: %v", entries)
	}
	if code, _ := h.do("PUT", base+"src?folder=false", []byte("x"), ""); code != 400 {
		t.Fatalf("file over folder: %d", code)
	}
	if code, _ := h.do("DELETE", base+"src", nil, ""); code != 204 {
		t.Fatal("delete folder")
	}
	if code, _ := h.do("GET", base+"src/index.js", nil, ""); code != 404 {
		t.Fatal("deleted file still readable")
	}
	if code, _ := h.do("DELETE", base, nil, ""); code != 400 {
		t.Fatal("bot folder deletable")
	}
}

func TestFileConfinement(t *testing.T) {
	h := setup(t)
	id := h.create("jail")
	secret := filepath.Join(h.store.BotDir(id), "env")
	for _, p := range []string{"../env", "a/../../env", "..%2Fenv", "%2E%2E/env", "a%5C..%5Cenv"} {
		req, _ := http.NewRequest("GET", h.srv.URL+"/api/servers/"+id+"/file/"+p, nil)
		req.Header.Set("Authorization", "Bearer "+h.token)
		res, err := http.DefaultClient.Do(req)
		if err != nil {
			t.Fatal(err)
		}
		body, _ := io.ReadAll(res.Body)
		res.Body.Close()
		if res.StatusCode == 200 || bytes.Contains(body, []byte("DISCORD_TOKEN")) {
			t.Fatalf("%s escaped the bot folder: %d %s", p, res.StatusCode, body)
		}
	}
	// A symbolic link planted by the bot must not lead outside its folder.
	link := filepath.Join(h.store.AppDir(id), "leak")
	if err := os.Symlink(secret, link); err == nil {
		if code, body := h.do("GET", "/api/servers/"+id+"/file/leak", nil, ""); code == 200 || bytes.Contains(body, []byte("DISCORD_TOKEN")) {
			t.Fatalf("symlink escape: %d %s", code, body)
		}
		if code, _ := h.do("PUT", "/api/servers/"+id+"/file/leak", []byte("x"), ""); code == 204 {
			if b, _ := os.ReadFile(secret); string(b) == "x" {
				t.Fatal("write through symlink replaced a file outside the bot folder")
			}
		}
	} else {
		t.Logf("symlink test skipped: %v", err)
	}
}

func TestStatsAndConsole(t *testing.T) {
	h := setup(t)
	id := h.create("stats")
	unit := UnitName(id)
	h.sys.state[unit] = UnitState{Active: "active", Memory: 50 << 20, CPUNSec: 1_000_000_000}
	h.json("GET", "/api/servers/"+id+"/stats", nil, 200)
	time.Sleep(50 * time.Millisecond)
	h.sys.state[unit] = UnitState{Active: "active", Memory: 60 << 20, CPUNSec: 1_025_000_000}
	st := h.json("GET", "/api/servers/"+id+"/stats", nil, 200)
	if st["memory"].(float64) != 60<<20 || st["cpu"].(float64) <= 0 || st["cpu"].(float64) > 100 {
		t.Fatalf("stats: %v", st)
	}
	h.sys.logs = []LogLine{{Micros: 100, Text: "ready"}, {Micros: 200, Text: "logged in as Bot#0001"}}
	c := h.json("GET", "/api/servers/"+id+"/console?time=0", nil, 200)
	if fmt.Sprint(c["logs"]) != "[ready logged in as Bot#0001]" || c["epoch"].(float64) != 200 {
		t.Fatalf("console: %v", c)
	}
	c = h.json("GET", "/api/servers/"+id+"/console?time=200", nil, 200)
	if len(c["logs"].([]any)) != 0 || c["epoch"].(float64) != 200 {
		t.Fatalf("console after cursor: %v", c)
	}
	h.json("POST", "/api/servers/"+id+"/console", nil, 501)
}

func TestInstall(t *testing.T) {
	h := setup(t)
	id := h.create("build")
	h.sys.buildCh = make(chan struct{})
	h.json("POST", "/api/servers/"+id+"/install", nil, 202)
	if st := h.json("GET", "/api/servers/"+id+"/status", nil, 200); st["installing"] != true {
		t.Fatalf("not installing: %v", st)
	}
	h.json("POST", "/api/servers/"+id+"/install", nil, 409)
	h.json("POST", "/api/servers/"+id+"/start", nil, 409)
	close(h.sys.buildCh)
	deadline := time.Now().Add(2 * time.Second)
	for time.Now().Before(deadline) {
		if st := h.json("GET", "/api/servers/"+id+"/status", nil, 200); st["installing"] == false {
			script, _ := os.ReadFile(filepath.Join(h.store.BotDir(id), "install.sh"))
			if !strings.Contains(string(script), "set -e\nnpm ci --omit=dev") {
				t.Fatalf("install script: %q", script)
			}
			return
		}
		time.Sleep(20 * time.Millisecond)
	}
	t.Fatal("install never finished")
}

func TestParsers(t *testing.T) {
	st := parseShow("ActiveState=active\nMemoryCurrent=[not set]\nCPUUsageNSec=18446744073709551615\n")
	if st.Active != "active" || st.Memory != 0 || st.CPUNSec != 0 {
		t.Fatalf("show: %+v", st)
	}
	st = parseShow("MemoryCurrent=1024\nCPUUsageNSec=5\nActiveState=failed")
	if st.Memory != 1024 || st.CPUNSec != 5 || st.Active != "failed" {
		t.Fatalf("show: %+v", st)
	}
	out := []byte(`{"MESSAGE":"hello","__REALTIME_TIMESTAMP":"100"}
{"MESSAGE":[104,105,255],"__REALTIME_TIMESTAMP":"200"}
{"MESSAGE":"old","__REALTIME_TIMESTAMP":"50"}
garbage`)
	lines := parseJournal(out, 60)
	if len(lines) != 2 || lines[0].Text != "hello" || lines[1].Text != "hi?" || lines[1].Micros != 200 {
		t.Fatalf("journal: %+v", lines)
	}
	if unitText("a%b\nc") != "a%%b c" {
		t.Fatal("unit text escaping")
	}
}

func TestConfig(t *testing.T) {
	path := filepath.Join(t.TempDir(), "disdockd.json")
	c := DefaultConfig()
	c.Listen = "0.0.0.0:7745"
	if c.Save(path) == nil {
		t.Fatal("public listen address accepted")
	}
	c.Listen = DefaultListen
	_, secret, _ := c.AddClient("x")
	if err := c.Save(path); err != nil {
		t.Fatal(err)
	}
	raw, _ := os.ReadFile(path)
	if strings.Contains(string(raw), secret) {
		t.Fatal("client secret stored in clear")
	}
	loaded, err := LoadConfig(path)
	if err != nil || len(loaded.Clients) != 1 {
		t.Fatalf("load: %v %+v", err, loaded)
	}
}
