package main

import (
	"net/http"
	"strings"
	"time"
)

// GET /api/servers/{id}/source: link, deployed commit, checks and history (never the token).
func (s *Server) getSource(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	writeJSON(w, 200, s.sourceState(b.ID))
}

func (s *Server) sourceState(id string) map[string]any {
	src, err := s.store.Source(id)
	if err != nil {
		return map[string]any{"linked": false, "git": gitAvailable()}
	}
	s.mu.Lock()
	c := s.checks[id]
	deploying := s.deploying[id]
	s.mu.Unlock()
	var lastCheck any
	if !c.at.IsZero() {
		lastCheck = c.at.UTC().Format(time.RFC3339)
	}
	history := src.History
	if history == nil {
		history = []Deploy{}
	}
	return map[string]any{
		"linked": true, "git": gitAvailable(), "repo": src.Repo, "branch": src.Branch, "auto": src.Auto,
		"hasToken": s.store.Token(id) != "", "deployed": src.Deployed, "failed": src.Failed,
		"deploying": deploying, "lastCheck": lastCheck, "remote": c.remote, "checkError": c.err, "history": history,
	}
}

type sourceInput struct {
	Repo       string `json:"repo"`
	Branch     string `json:"branch"`
	Auto       *bool  `json:"auto"`
	Token      string `json:"token"`
	ClearToken bool   `json:"clearToken"`
}

// PUT /api/servers/{id}/source links (or re-links) the bot to a GitHub branch.
func (s *Server) putSource(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	var in sourceInput
	if err := readJSON(r, &in); err != nil {
		fail(w, err)
		return
	}
	in.Repo = strings.TrimSuffix(strings.TrimSpace(in.Repo), ".git")
	in.Branch = strings.TrimSpace(in.Branch)
	if in.Branch == "" {
		in.Branch = "main"
	}
	if !validRepo(in.Repo) {
		fail(w, badRequest("repository must look like owner/name"))
		return
	}
	if !validBranch(in.Branch) {
		fail(w, badRequest("invalid branch name"))
		return
	}
	in.Token = strings.TrimSpace(in.Token)
	if len(in.Token) > 255 || strings.ContainsAny(in.Token, " \t\r\n\x00") {
		fail(w, badRequest("invalid token"))
		return
	}
	l := s.lock(b.ID)
	if !l.TryLock() {
		writeError(w, 409, "a deployment or another action is running for this bot")
		return
	}
	defer l.Unlock()
	src, err := s.store.Source(b.ID)
	if err != nil {
		src, err = &Source{Auto: true}, nil // first link
	}
	if src.Repo != in.Repo || src.Branch != in.Branch {
		// Another repository: its history does not apply and nothing is "deployed" from it yet.
		src.Deployed, src.Failed, src.History = "", "", nil
	}
	src.Repo, src.Branch = in.Repo, in.Branch
	if in.Auto != nil {
		src.Auto = *in.Auto
	}
	if in.ClearToken {
		err = s.store.SetToken(b.ID, "")
	} else if in.Token != "" {
		err = s.store.SetToken(b.ID, in.Token)
	}
	if err == nil {
		err = s.store.SaveSource(b.ID, src)
	}
	if err != nil {
		fail(w, err)
		return
	}
	s.mu.Lock()
	delete(s.checks, b.ID)
	s.mu.Unlock()
	writeJSON(w, 200, s.sourceState(b.ID))
}

// DELETE /api/servers/{id}/source unlinks the bot; its files stay as they are.
func (s *Server) deleteSource(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	l := s.lock(b.ID)
	if !l.TryLock() {
		writeError(w, 409, "a deployment or another action is running for this bot")
		return
	}
	defer l.Unlock()
	if err := s.store.DeleteSource(b.ID); err != nil {
		fail(w, err)
		return
	}
	w.WriteHeader(204)
}

// POST /api/servers/{id}/deploy deploys the branch head, or {"sha": …} from the history (rollback).
func (s *Server) deploy(w http.ResponseWriter, r *http.Request) {
	b, ok := s.bot(w, r)
	if !ok {
		return
	}
	src, err := s.store.Source(b.ID)
	if err != nil {
		writeError(w, 400, "link the bot to a GitHub repository first")
		return
	}
	var in struct {
		SHA string `json:"sha"`
	}
	if r.ContentLength != 0 {
		if err := readJSON(r, &in); err != nil {
			fail(w, err)
			return
		}
	}
	trigger := "manual"
	if in.SHA != "" {
		if !shaPattern.MatchString(in.SHA) {
			fail(w, badRequest("invalid commit"))
			return
		}
		known := false
		for _, d := range src.History {
			known = known || (d.SHA == in.SHA && d.Status == "success")
		}
		if !known {
			fail(w, badRequest("only a previously deployed version can be restored"))
			return
		}
		trigger = "rollback"
	}
	if !gitAvailable() {
		writeError(w, 400, "git is not installed on the server (sudo apt install git)")
		return
	}
	if !s.StartDeploy(b.ID, in.SHA, trigger) {
		writeError(w, 409, "a deployment is already running")
		return
	}
	w.WriteHeader(202)
}
