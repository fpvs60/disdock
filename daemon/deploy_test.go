package main

import (
	"encoding/json"
	"errors"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"testing"
	"time"
)

// remote is a real Git repository standing in for github.com/owner/bot.
type remote struct {
	t    *testing.T
	base string // gitBase given to the agent (file URL ending with /)
	work string
}

func gitCmd(t *testing.T, dir string, args ...string) string {
	t.Helper()
	cmd := exec.Command("git", append([]string{"-c", "user.name=Test Author", "-c", "user.email=test@example.com", "-c", "init.defaultBranch=main", "-c", "core.autocrlf=false"}, args...)...)
	cmd.Dir = dir
	cmd.Env = append(os.Environ(), "GIT_CONFIG_NOSYSTEM=1")
	out, err := cmd.CombinedOutput()
	if err != nil {
		t.Fatalf("git %v: %v\n%s", args, err, out)
	}
	return strings.TrimSpace(string(out))
}

func newRemote(t *testing.T) *remote {
	if _, err := exec.LookPath("git"); err != nil {
		t.Skip("git not installed")
	}
	root := t.TempDir()
	bare := filepath.Join(root, "remotes", "owner", "bot.git")
	os.MkdirAll(bare, 0o755)
	gitCmd(t, bare, "init", "--bare", "--quiet")
	work := filepath.Join(root, "work")
	os.MkdirAll(work, 0o755)
	gitCmd(t, work, "init", "--quiet", "-b", "main")
	gitCmd(t, work, "remote", "add", "origin", bare)
	base := "file://" + filepath.ToSlash(filepath.Join(root, "remotes")) + "/"
	if runtime.GOOS == "windows" {
		base = "file:///" + filepath.ToSlash(filepath.Join(root, "remotes")) + "/"
	}
	return &remote{t: t, base: base, work: work}
}

// commit writes files (nil content deletes), commits and pushes; returns the commit id.
func (r *remote) commit(message string, files map[string]*string) string {
	r.t.Helper()
	for name, content := range files {
		p := filepath.Join(r.work, filepath.FromSlash(name))
		if content == nil {
			gitCmd(r.t, r.work, "rm", "--quiet", name)
			continue
		}
		os.MkdirAll(filepath.Dir(p), 0o755)
		if err := os.WriteFile(p, []byte(*content), 0o644); err != nil {
			r.t.Fatal(err)
		}
		gitCmd(r.t, r.work, "add", name)
	}
	gitCmd(r.t, r.work, "commit", "--quiet", "-m", message)
	gitCmd(r.t, r.work, "push", "--quiet", "origin", "main")
	return gitCmd(r.t, r.work, "rev-parse", "HEAD")
}

func str(s string) *string { return &s }

func deployHarness(t *testing.T) (*harness, *Server, *remote) {
	h := setup(t)
	rem := newRemote(t)
	srv := NewServer(h.cfg, h.store, h.sys)
	srv.gitBase = rem.base
	srv.healthWait = 60 * time.Millisecond
	h.srv.Config.Handler = srv.Handler()
	h.token, _ = srv.auth.Issue(h.cfg.Clients[0].ID, h.secret)
	return h, srv, rem
}

func waitDeploy(t *testing.T, srv *Server, id string) map[string]any {
	t.Helper()
	deadline := time.Now().Add(30 * time.Second)
	for srv.isDeploying(id) {
		if time.Now().After(deadline) {
			t.Fatal("deployment never finished")
		}
		time.Sleep(20 * time.Millisecond)
	}
	raw, _ := json.Marshal(srv.sourceState(id))
	var st map[string]any
	json.Unmarshal(raw, &st)
	return st
}

func lastDeploy(st map[string]any) map[string]any {
	return st["history"].([]any)[0].(map[string]any)
}

func appFile(h *harness, id, name string) string {
	b, err := os.ReadFile(filepath.Join(h.store.AppDir(id), filepath.FromSlash(name)))
	if err != nil {
		return "<missing>"
	}
	return string(b)
}

func TestGitHubDeployment(t *testing.T) {
	h, srv, rem := deployHarness(t)
	sha1 := rem.commit("first version", map[string]*string{
		"index.js":     str("v1"),
		"lib/util.js":  str("util"),
		"disdock.json": str(`{"start":"node server.js","install":"npm ci"}`),
	})
	id := h.create("deployed")
	unit := UnitName(id)

	// Link: public repository, automatic deployment.
	st := h.json("PUT", "/api/servers/"+id+"/source", map[string]any{"repo": "owner/bot", "branch": "main"}, 200)
	if st["linked"] != true || st["auto"] != true || st["deployed"] != "" {
		t.Fatalf("link: %v", st)
	}

	// The poller sees the branch and deploys its head.
	srv.CheckAll()
	st = waitDeploy(t, srv, id)
	if st["deployed"] != sha1 || lastDeploy(st)["status"] != "success" || lastDeploy(st)["trigger"] != "push" || lastDeploy(st)["message"] != "first version" || lastDeploy(st)["author"] != "Test Author" {
		t.Fatalf("first deploy: %v", st)
	}
	if appFile(h, id, "index.js") != "v1" || appFile(h, id, "lib/util.js") != "util" {
		t.Fatal("files not written")
	}
	if b, _ := h.store.Get(id); b.Start != "node server.js" || b.Install != "npm ci" {
		t.Fatalf("disdock.json not applied: %+v", b)
	}

	// Nothing new: no deployment.
	srv.CheckAll()
	if st = waitDeploy(t, srv, id); len(st["history"].([]any)) != 1 {
		t.Fatal("deployed twice the same commit")
	}

	// New commit while the bot runs: files replaced, deleted file removed, bot restarted.
	h.sys.state[unit] = UnitState{Active: "active"}
	sha2 := rem.commit("second", map[string]*string{"index.js": str("v2"), "lib/util.js": nil})
	srv.CheckAll()
	st = waitDeploy(t, srv, id)
	if st["deployed"] != sha2 || appFile(h, id, "index.js") != "v2" || appFile(h, id, "lib/util.js") != "<missing>" {
		t.Fatalf("second deploy: %v / %s", st, appFile(h, id, "lib/util.js"))
	}
	if !strings.Contains(strings.Join(h.sys.calls, "|"), "restart "+unit) {
		t.Fatal("running bot not restarted")
	}

	// A failing install puts the previous version back and is not retried.
	h.sys.buildFail = func(b Bot) error {
		if b.Install == "exit 1" {
			return errors.New("exit status 1")
		}
		return nil
	}
	sha3 := rem.commit("broken build", map[string]*string{"index.js": str("v3"), "disdock.json": str(`{"start":"node server.js","install":"exit 1"}`)})
	srv.CheckAll()
	st = waitDeploy(t, srv, id)
	d := lastDeploy(st)
	if st["deployed"] != sha2 || st["failed"] != sha3 || d["status"] != "failed" || !strings.Contains(d["error"].(string), "previous version "+sha2[:7]+" restored") {
		t.Fatalf("failed build: %v", st)
	}
	if appFile(h, id, "index.js") != "v2" {
		t.Fatalf("code not rolled back: %s", appFile(h, id, "index.js"))
	}
	if b, _ := h.store.Get(id); b.Install != "npm ci" {
		t.Fatalf("install command not rolled back: %q", b.Install)
	}
	history := len(st["history"].([]any))
	srv.CheckAll()
	if st = waitDeploy(t, srv, id); len(st["history"].([]any)) != history {
		t.Fatal("failed commit retried automatically")
	}

	// A bot that crash-loops after the restart is rolled back too.
	h.sys.buildFail = nil
	h.sys.crashOnRestart = true
	sha4 := rem.commit("crashes", map[string]*string{"index.js": str("v4"), "disdock.json": str(`{"start":"node server.js","install":"npm ci"}`)})
	srv.CheckAll()
	st = waitDeploy(t, srv, id)
	if st["deployed"] != sha2 || st["failed"] != sha4 || !strings.Contains(lastDeploy(st)["error"].(string), "crashed") || appFile(h, id, "index.js") != "v2" {
		t.Fatalf("crash: %v", st)
	}

	// Manual rollback to the first version, from the history.
	h.json("POST", "/api/servers/"+id+"/deploy", map[string]any{"sha": sha3}, 400) // never succeeded
	h.json("POST", "/api/servers/"+id+"/deploy", map[string]any{"sha": "nothex"}, 400)
	h.json("POST", "/api/servers/"+id+"/deploy", map[string]any{"sha": sha1}, 202)
	st = waitDeploy(t, srv, id)
	if st["deployed"] != sha1 || lastDeploy(st)["trigger"] != "rollback" || appFile(h, id, "index.js") != "v1" || appFile(h, id, "lib/util.js") != "util" {
		t.Fatalf("rollback: %v", st)
	}

	// Manual deploy of the branch head (the crashing commit is fine now).
	h.json("POST", "/api/servers/"+id+"/deploy", nil, 202)
	st = waitDeploy(t, srv, id)
	if st["deployed"] != sha4 || lastDeploy(st)["trigger"] != "manual" {
		t.Fatalf("manual deploy: %v", st)
	}

	// Unlink: files stay, Git data and history go.
	if code, _ := h.do("DELETE", "/api/servers/"+id+"/source", nil, ""); code != 204 {
		t.Fatal("unlink")
	}
	if st := h.json("GET", "/api/servers/"+id+"/source", nil, 200); st["linked"] != false {
		t.Fatalf("still linked: %v", st)
	}
	if _, err := os.Stat(h.store.GitDir(id)); !os.IsNotExist(err) || appFile(h, id, "index.js") != "v4" {
		t.Fatal("unlink removed files or kept the Git data")
	}
	h.json("POST", "/api/servers/"+id+"/deploy", nil, 400)
}

func TestSourceValidationAndToken(t *testing.T) {
	h, srv, rem := deployHarness(t)
	rem.commit("init", map[string]*string{"a.txt": str("a")})
	id := h.create("tok")
	for _, bad := range []map[string]any{
		{"repo": "../etc", "branch": "main"},
		{"repo": "owner", "branch": "main"},
		{"repo": "owner/bot", "branch": "-x"},
		{"repo": "owner/bot", "branch": "a..b"},
		{"repo": "owner/bot", "branch": "main", "token": "has space"},
	} {
		h.json("PUT", "/api/servers/"+id+"/source", bad, 400)
	}
	st := h.json("PUT", "/api/servers/"+id+"/source", map[string]any{"repo": "owner/bot.git", "branch": "main", "auto": false, "token": "github_pat_secret123"}, 200)
	raw, _ := json.Marshal(st)
	if strings.Contains(string(raw), "github_pat_secret123") || st["hasToken"] != true || st["repo"] != "owner/bot" || st["auto"] != false {
		t.Fatalf("token handling: %s", raw)
	}
	src, _ := os.ReadFile(filepath.Join(h.store.BotDir(id), "source.json"))
	if strings.Contains(string(src), "github_pat_secret123") {
		t.Fatal("token stored in source.json")
	}
	if runtime.GOOS != "windows" {
		if info, _ := os.Stat(filepath.Join(h.store.BotDir(id), "github-token")); info.Mode().Perm() != 0o600 {
			t.Fatal("token file readable by others")
		}
	}
	// auto=false: the poller does not deploy.
	srv.CheckAll()
	if st := waitDeploy(t, srv, id); st["deployed"] != "" {
		t.Fatal("deployed although automatic deployment is off")
	}
	st = h.json("PUT", "/api/servers/"+id+"/source", map[string]any{"repo": "owner/bot", "branch": "main", "clearToken": true}, 200)
	if st["hasToken"] != false {
		t.Fatal("token not cleared")
	}
	// Unknown branch: the check reports it.
	h.json("PUT", "/api/servers/"+id+"/source", map[string]any{"repo": "owner/bot", "branch": "nope", "auto": true}, 200)
	srv.CheckAll()
	if st := h.json("GET", "/api/servers/"+id+"/source", nil, 200); !strings.Contains(st["checkError"].(string), "not found") {
		t.Fatalf("missing branch not reported: %v", st)
	}
}

func TestBranchValidation(t *testing.T) {
	for b, ok := range map[string]bool{"main": true, "feature/x": true, "release-1.2": true, "-x": false, "a..b": false, "x.lock": false, "a//b": false, "/a": false, "a b": false} {
		if validBranch(b) != ok {
			t.Errorf("validBranch(%q) = %v", b, !ok)
		}
	}
	for r, ok := range map[string]bool{"owner/bot": true, "my-org/bot.js": true, "../x": false, "owner": false, "o/b/c": false, "owner/..": false} {
		if validRepo(r) != ok {
			t.Errorf("validRepo(%q) = %v", r, !ok)
		}
	}
}
