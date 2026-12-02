package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"io/fs"
	"log"
	"net/http"
	"strconv"
	"strings"
	"sync"
	"time"
)

var Version = "dev"

// Server implements the small HTTP protocol Disdock speaks: the PufferPanel-compatible subset the
// app already uses (/oauth2/token, /api/servers/...), plus a few disdockd extensions to create bots.
type Server struct {
	cfg   *Config
	store *Store
	sys   Manager
	auth  *Auth
	now   func() time.Time

	mu        sync.Mutex
	building  map[string]bool
	cpu       map[string]cpuSample
	botLocks  map[string]*sync.Mutex
	deploying map[string]bool
	checks    map[string]checkState

	templateStatus func(Template) TemplateStatus // replaced in tests (no runtimes on the test machine)
	gitBase        string                        // https://github.com/ (a local folder in tests)
	healthWait     time.Duration                 // how long a redeployed bot must stay up
}

type cpuSample struct {
	at   time.Time
	nsec uint64
}

func NewServer(cfg *Config, store *Store, sys Manager) *Server {
	s := &Server{cfg: cfg, store: store, sys: sys, now: time.Now,
		building: map[string]bool{}, cpu: map[string]cpuSample{}, botLocks: map[string]*sync.Mutex{},
		deploying: map[string]bool{}, checks: map[string]checkState{},
		gitBase: "https://github.com/", healthWait: 20 * time.Second}
	s.auth = NewAuth(func() []Client { return s.cfg.Clients })
	s.templateStatus = Template.Status
	return s
}

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /{$}", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, 200, map[string]any{"name": "disdockd", "version": Version})
	})
	mux.HandleFunc("POST /oauth2/token", s.token)
	api := func(pattern string, h func(http.ResponseWriter, *http.Request)) {
		mux.HandleFunc(pattern, func(w http.ResponseWriter, r *http.Request) {
			if !s.auth.Valid(r) {
				writeError(w, 401, "authentication required")
				return
			}
			h(w, r)
		})
	}
	api("GET /api/templates", s.listTemplates)
	api("GET /api/servers", s.listBots)
	api("POST /api/servers", s.createBot)
	api("GET /api/servers/{id}", s.getBot)
	api("PUT /api/servers/{id}", s.updateBot)
	api("DELETE /api/servers/{id}", s.deleteBot)
	api("GET /api/servers/{id}/status", s.status)
	api("GET /api/servers/{id}/stats", s.stats)
	for _, action := range []string{"start", "stop", "restart", "install"} {
		action := action
		api("POST /api/servers/{id}/"+action, func(w http.ResponseWriter, r *http.Request) { s.action(w, r, action) })
	}
	api("GET /api/servers/{id}/console", s.console)
	api("POST /api/servers/{id}/console", func(w http.ResponseWriter, r *http.Request) {
		writeError(w, 501, "disdockd does not send console input: bots read their settings from variables")
	})
	api("GET /api/servers/{id}/data", s.getData)
	api("POST /api/servers/{id}/data", s.setData)
	api("GET /api/servers/{id}/file/{path...}", s.getFile)
	api("PUT /api/servers/{id}/file/{path...}", s.putFile)
	api("DELETE /api/servers/{id}/file/{path...}", s.deleteFile)
	api("GET /api/servers/{id}/source", s.getSource)
	api("PUT /api/servers/{id}/source", s.putSource)
	api("DELETE /api/servers/{id}/source", s.deleteSource)
	api("POST /api/servers/{id}/deploy", s.deploy)

	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if !loopbackHost(r) {
			writeError(w, 403, "local requests only")
			return
		}
		w.Header().Set("Cache-Control", "no-store")
		w.Header().Set("X-Content-Type-Options", "nosniff")
		mux.ServeHTTP(w, r)
	})
}

func writeJSON(w http.ResponseWriter, code int, v any) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(code)
	json.NewEncoder(w).Encode(v)
}

func writeError(w http.ResponseWriter, code int, msg string) {
	writeJSON(w, code, map[string]any{"error": msg})
}

// fail maps internal errors to HTTP codes without leaking file contents or secrets.
func fail(w http.ResponseWriter, err error) {
	switch {
	case errors.Is(err, ErrNotFound), errors.Is(err, fs.ErrNotExist):
		writeError(w, 404, "not found")
	case errors.Is(err, fs.ErrExist):
		writeError(w, 409, "already exists")
	default:
		var ue userError
		if errors.As(err, &ue) {
			writeError(w, 400, ue.Error())
			return
		}
		log.Printf("error: %v", err)
		writeError(w, 500, "internal error, see journalctl -u disdockd")
	}
}

type userError struct{ error }

func (e userError) Unwrap() error { return e.error }

func badRequest(format string, a ...any) error { return userError{fmt.Errorf(format, a...)} }

func readJSON(r *http.Request, v any) error {
	dec := json.NewDecoder(io.LimitReader(r.Body, 1<<20))
	dec.UseNumber()
	if err := dec.Decode(v); err != nil {
		return badRequest("invalid JSON body")
	}
	return nil
}

func (s *Server) token(w http.ResponseWriter, r *http.Request) {
	r.Body = http.MaxBytesReader(w, r.Body, 8192)
	if err := r.ParseForm(); err != nil || r.PostForm.Get("grant_type") != "client_credentials" {
		writeJSON(w, 400, map[string]any{"error": "unsupported_grant_type"})
		return
	}
	token, ok := s.auth.Issue(r.PostForm.Get("client_id"), r.PostForm.Get("client_secret"))
	if !ok {
		time.Sleep(300 * time.Millisecond) // slows down guessing
		writeJSON(w, 401, map[string]any{"error": "invalid_client"})
		return
	}
	writeJSON(w, 200, map[string]any{"access_token": token, "token_type": "Bearer", "expires_in": int(tokenLifetime.Seconds())})
}

func (s *Server) lock(id string) *sync.Mutex {
	s.mu.Lock()
	defer s.mu.Unlock()
	m, ok := s.botLocks[id]
	if !ok {
		m = &sync.Mutex{}
		s.botLocks[id] = m
	}
	return m
}

func (s *Server) bot(w http.ResponseWriter, r *http.Request) (Bot, bool) {
	b, err := s.store.Get(r.PathValue("id"))
	if err != nil {
		fail(w, err)
		return Bot{}, false
	}
	return b, true
}

func publicBot(b Bot) map[string]any {
	return map[string]any{"id": b.ID, "name": b.Name, "runtime": b.Runtime, "start": b.Start, "install": b.Install, "created": b.Created}
}

func (s *Server) listBots(w http.ResponseWriter, r *http.Request) {
	bots, err := s.store.List()
	if err != nil {
		fail(w, err)
		return
	}
	list := make([]map[string]any, 0, len(bots))
	for _, b := range bots {
		list = append(list, publicBot(b))
	}
	writeJSON(w, 200, map[string]any{"servers": list, "metadata": map[string]any{"paging": map[string]any{"page": 1, "size": len(list), "total": len(list)}}})
}

// listTemplates tells the app which templates exist and which runtimes this server is missing.
func (s *Server) listTemplates(w http.ResponseWriter, r *http.Request) {
	list, err := Templates()
	if err != nil {
		fail(w, err)
		return
	}
	out := make([]TemplateStatus, 0, len(list))
	for _, t := range list {
		st := s.templateStatus(t)
		out = append(out, st)
	}
	writeJSON(w, 200, map[string]any{"templates": out})
}

type botInput struct {
	Name     *string `json:"name"`
	Runtime  *string `json:"runtime"`
	Start    *string `json:"start"`
	Install  *string `json:"install"`
	Template string  `json:"template"` // creation only: copy a built-in template
}

func (in botInput) apply(b *Bot) {
	if in.Name != nil {
		b.Name = *in.Name
	}
	if in.Runtime != nil {
		b.Runtime = *in.Runtime
	}
	if in.Start != nil {
		b.Start = *in.Start
	}
	if in.Install != nil {
		b.Install = *in.Install
	}
}

func (s *Server) createBot(w http.ResponseWriter, r *http.Request) {
	var in botInput
	if err := readJSON(r, &in); err != nil {
		fail(w, err)
		return
	}
	var b Bot
	var tpl *Template
	if in.Template != "" {
		t, err := GetTemplate(in.Template)
		if err != nil {
			fail(w, badRequest("unknown template %q", in.Template))
			return
		}
		tpl = &t
		// The template gives the defaults; the request may still override name and commands.
		b = Bot{Name: t.Name + " bot", Runtime: t.Runtime, Start: t.Start, Install: t.Install}
	}
	in.apply(&b)
	if err := b.validate(); err != nil {
		fail(w, userError{err})
		return
	}
	b, err := s.store.Create(b)
	if err != nil {
		fail(w, err)
		return
	}
	uid, gid, err := s.sys.EnsureUser(UserName(b.ID), s.store.HomeDir(b.ID))
	if err == nil {
		b.UID, b.GID = uid, gid
		err = s.store.Save(b)
	}
	if err == nil {
		err = chownTree(b, s.store)
	}
	if err == nil && tpl != nil {
		err = s.applyTemplate(b, *tpl)
	}
	if err != nil {
		s.store.Delete(b.ID)
		s.sys.RemoveUser(UserName(b.ID))
		fail(w, err)
		return
	}
	log.Printf("bot %s created (%s)", b.ID, b.Name)
	writeJSON(w, 201, publicBot(b))
}

func (s *Server) getBot(w http.ResponseWriter, r *http.Request) {
	if b, ok := s.bot(w, r); ok {
		writeJSON(w, 200, publicBot(b))
	}
}

func (s *Server) updateBot(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	var in botInput
	if err := readJSON(r, &in); err != nil {
		fail(w, err)
		return
	}
	in.apply(&b)
	if err := b.validate(); err != nil {
		fail(w, userError{err})
		return
	}
	if err := s.store.Save(b); err != nil {
		fail(w, err)
		return
	}
	writeJSON(w, 200, publicBot(b))
}

func (s *Server) deleteBot(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	l := s.lock(b.ID)
	l.Lock()
	defer l.Unlock()
	unit := UnitName(b.ID)
	s.sys.Systemctl("disable", unit)
	if err := s.sys.Systemctl("stop", unit); err != nil {
		log.Printf("stop %s: %v", unit, err)
	}
	for _, step := range []func() error{
		func() error { return s.sys.RemoveUnit(unit) },
		s.sys.Reload,
		func() error { return s.store.Delete(b.ID) },
		func() error { return s.sys.RemoveUser(UserName(b.ID)) },
	} {
		if err := step(); err != nil {
			fail(w, err)
			return
		}
	}
	log.Printf("bot %s deleted", b.ID)
	w.WriteHeader(204)
}

func (s *Server) isBuilding(id string) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.building[id]
}

func (s *Server) status(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	st, err := s.sys.Show(UnitName(b.ID))
	if err != nil {
		fail(w, err)
		return
	}
	writeJSON(w, 200, map[string]any{"running": st.Active == "active" || st.Active == "activating" || st.Active == "reloading", "installing": s.isBuilding(b.ID), "state": st.Active})
}

func (s *Server) stats(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	st, err := s.sys.Show(UnitName(b.ID))
	if err != nil {
		fail(w, err)
		return
	}
	now := s.now()
	out := map[string]any{"memory": st.Memory, "cpu": 0.0}
	s.mu.Lock()
	prev, seen := s.cpu[b.ID]
	s.cpu[b.ID] = cpuSample{at: now, nsec: st.CPUNSec}
	s.mu.Unlock()
	if seen && st.CPUNSec >= prev.nsec {
		if elapsed := now.Sub(prev.at); elapsed > 0 {
			out["cpu"] = 100 * float64(st.CPUNSec-prev.nsec) / float64(elapsed.Nanoseconds())
		}
	}
	writeJSON(w, 200, out)
}

func (s *Server) action(w http.ResponseWriter, r *http.Request, action string) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	l := s.lock(b.ID)
	if !l.TryLock() {
		writeError(w, 409, "another action is running for this bot")
		return
	}
	defer l.Unlock()
	unit := UnitName(b.ID)
	switch action {
	case "stop":
		// A stopped bot stays stopped after a reboot.
		if err := s.sys.Systemctl("disable", unit); err != nil {
			log.Printf("disable %s: %v", unit, err)
		}
		if err := s.sys.Systemctl("stop", unit); err != nil {
			fail(w, err)
			return
		}
	case "start", "restart":
		if s.isBuilding(b.ID) {
			writeError(w, 409, "the bot is being installed")
			return
		}
		changed, err := s.sys.WriteUnit(unit, UnitFile(b, s.store, s.cfg))
		if err == nil && changed {
			err = s.sys.Reload()
		}
		if err == nil {
			s.sys.Systemctl("reset-failed", unit)
			err = s.sys.Systemctl("enable", unit) // started bots come back after a reboot
		}
		if err == nil {
			err = s.sys.Systemctl(action, unit)
		}
		if err != nil {
			fail(w, err)
			return
		}
	case "install":
		if strings.TrimSpace(b.Install) == "" {
			writeError(w, 400, "this bot has no install command")
			return
		}
		s.mu.Lock()
		if s.building[b.ID] {
			s.mu.Unlock()
			writeError(w, 409, "already installing")
			return
		}
		s.building[b.ID] = true
		s.mu.Unlock()
		go func() {
			defer func() { s.mu.Lock(); delete(s.building, b.ID); s.mu.Unlock() }()
			if err := s.sys.RunBuild(b, s.store); err != nil {
				log.Printf("install %s: %v", b.ID, err)
			}
			if b.UID >= 0 {
				chownTree(b, s.store)
			}
		}()
		w.WriteHeader(202)
		return
	}
	log.Printf("bot %s: %s", b.ID, action)
	w.WriteHeader(204)
}

// console returns new journal lines after the "time" cursor (microseconds, opaque to the app).
func (s *Server) console(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	after, _ := strconv.ParseInt(r.URL.Query().Get("time"), 10, 64)
	limit := 1000
	if after <= 0 {
		after, limit = 0, 300
	}
	lines, err := s.sys.Logs([]string{UnitName(b.ID), BuildUnit(b.ID) + ".service"}, after, limit)
	if err != nil {
		fail(w, err)
		return
	}
	text := make([]string, 0, len(lines))
	cursor := after
	for _, l := range lines {
		text = append(text, l.Text)
		cursor = max(cursor, l.Micros)
	}
	if cursor == 0 {
		cursor = s.now().UnixMicro()
	}
	writeJSON(w, 200, map[string]any{"logs": text, "epoch": cursor})
}

func (s *Server) getData(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	vars, err := s.store.Variables(b.ID)
	if err != nil {
		fail(w, err)
		return
	}
	writeJSON(w, 200, map[string]any{"data": vars})
}

func (s *Server) setData(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	var values map[string]any
	if err := readJSON(r, &values); err != nil {
		fail(w, err)
		return
	}
	// Accept both {"KEY":value} (what the app sends) and {"data":{"KEY":{"value":…}}}.
	if nested, ok := values["data"].(map[string]any); ok && len(values) == 1 {
		values = map[string]any{}
		for k, v := range nested {
			if m, ok := v.(map[string]any); ok {
				values[k] = m["value"]
			} else {
				values[k] = v
			}
		}
	}
	if _, err := s.store.SetVariables(b.ID, values); err != nil {
		fail(w, userError{err})
		return
	}
	w.WriteHeader(204)
}

func (s *Server) files(w http.ResponseWriter, r *http.Request) (*BotFiles, string, bool) {
	b, ok := s.bot(w, r)
	if !ok {
		return nil, "", false
	}
	rel, err := cleanRel(r.PathValue("path"))
	if err != nil {
		fail(w, userError{err})
		return nil, "", false
	}
	f, err := OpenBotFiles(s.store.AppDir(b.ID), b.UID, b.GID)
	if err != nil {
		fail(w, err)
		return nil, "", false
	}
	return f, rel, true
}

func (s *Server) getFile(w http.ResponseWriter, r *http.Request) {
	f, rel, ok := s.files(w, r)
	if !ok {
		return
	}
	defer f.Close()
	info, err := f.Stat(rel)
	if err != nil {
		fail(w, err)
		return
	}
	if info.IsDir() {
		list, err := f.List(rel)
		if err != nil {
			fail(w, err)
			return
		}
		writeJSON(w, 200, list)
		return
	}
	file, err := f.Open(rel)
	if err != nil {
		fail(w, err)
		return
	}
	defer file.Close()
	w.Header().Set("Content-Type", "application/octet-stream")
	w.Header().Set("Content-Length", strconv.FormatInt(info.Size(), 10))
	io.Copy(w, file)
}

func (s *Server) putFile(w http.ResponseWriter, r *http.Request) {
	f, rel, ok := s.files(w, r)
	if !ok {
		return
	}
	defer f.Close()
	var err error
	if r.URL.Query().Get("folder") == "true" {
		err = f.Mkdir(rel)
	} else {
		_, err = f.Write(rel, r.Body)
	}
	if err != nil {
		if errors.Is(err, fs.ErrNotExist) || errors.Is(err, fs.ErrExist) {
			fail(w, err)
		} else {
			fail(w, userError{err})
		}
		return
	}
	w.WriteHeader(204)
}

func (s *Server) deleteFile(w http.ResponseWriter, r *http.Request) {
	f, rel, ok := s.files(w, r)
	if !ok {
		return
	}
	defer f.Close()
	if err := f.Delete(rel); err != nil {
		if errors.Is(err, fs.ErrNotExist) {
			fail(w, err)
		} else {
			fail(w, userError{err})
		}
		return
	}
	w.WriteHeader(204)
}

// chownTree gives the app and home folders to the bot user (after creation and after an install).
func chownTree(b Bot, s *Store) error {
	if b.UID < 0 {
		return nil
	}
	for _, dir := range []string{s.AppDir(b.ID), s.HomeDir(b.ID)} {
		f, err := OpenBotFiles(dir, b.UID, b.GID)
		if err != nil {
			return err
		}
		err = fs.WalkDir(f.root.FS(), ".", func(p string, d fs.DirEntry, err error) error {
			if err == nil {
				f.chown(p)
			}
			return nil
		})
		f.Close()
		if err != nil {
			return err
		}
	}
	return nil
}
