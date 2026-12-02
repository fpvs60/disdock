package main

import (
	"archive/tar"
	"bytes"
	"context"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"strings"
	"time"
)

// GitHub deployment: a bot can follow a repository branch. The agent polls it with `git ls-remote`
// (no API rate limit), fetches new commits into a root-only bare repository, writes the tree into the
// bot folder through the confined BotFiles (so a bot cannot redirect root's writes), runs the install
// command as the bot user, restarts the bot if it was running and watches it. Any failure puts the
// previous version back.

type Source struct {
	Repo     string   `json:"repo"`   // owner/name on GitHub
	Branch   string   `json:"branch"` // followed branch
	Auto     bool     `json:"auto"`   // deploy every new commit automatically
	Deployed string   `json:"deployed"`
	Failed   string   `json:"failed"` // last commit that failed: not retried until a newer one arrives
	History  []Deploy `json:"history"`
}

type Deploy struct {
	SHA     string    `json:"sha"`
	Message string    `json:"message"`
	Author  string    `json:"author"`
	At      time.Time `json:"at"`
	Trigger string    `json:"trigger"` // push, manual, rollback
	Status  string    `json:"status"`  // running, success, failed
	Error   string    `json:"error,omitempty"`
}

// RepoConfig is the optional disdock.json at the root of a repository.
type RepoConfig struct {
	Runtime string `json:"runtime"`
	Start   string `json:"start"`
	Install string `json:"install"`
}

const maxHistory = 30

var (
	repoPattern   = regexp.MustCompile(`^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9._-]{1,100}$`)
	branchPattern = regexp.MustCompile(`^[A-Za-z0-9._/-]{1,200}$`)
	shaPattern    = regexp.MustCompile(`^[0-9a-f]{40}$`)
)

func validRepo(r string) bool {
	return repoPattern.MatchString(r) && !strings.HasSuffix(r, ".git") && !strings.Contains(r, "..")
}

func validBranch(b string) bool {
	return branchPattern.MatchString(b) && !strings.HasPrefix(b, "-") && !strings.HasPrefix(b, "/") &&
		!strings.HasSuffix(b, "/") && !strings.HasSuffix(b, ".lock") && !strings.Contains(b, "..") && !strings.Contains(b, "//")
}

func short(sha string) string {
	if len(sha) > 7 {
		return sha[:7]
	}
	return sha
}

// ---------- storage (root only) ----------

func (s *Store) sourcePath(id string) string { return filepath.Join(s.BotDir(id), "source.json") }
func (s *Store) tokenPath(id string) string  { return filepath.Join(s.BotDir(id), "github-token") }
func (s *Store) GitDir(id string) string     { return filepath.Join(s.BotDir(id), "src.git") }

func (s *Store) Source(id string) (*Source, error) {
	if !idPattern.MatchString(id) {
		return nil, ErrNotFound
	}
	raw, err := os.ReadFile(s.sourcePath(id))
	if errors.Is(err, os.ErrNotExist) {
		return nil, ErrNotFound
	}
	if err != nil {
		return nil, err
	}
	var src Source
	return &src, json.Unmarshal(raw, &src)
}

func (s *Store) SaveSource(id string, src *Source) error {
	if len(src.History) > maxHistory {
		src.History = src.History[:maxHistory]
	}
	raw, err := json.MarshalIndent(src, "", "  ")
	if err != nil {
		return err
	}
	return writeAtomic(s.sourcePath(id), raw, 0o600)
}

func (s *Store) DeleteSource(id string) error {
	for _, p := range []string{s.sourcePath(id), s.tokenPath(id)} {
		if err := os.Remove(p); err != nil && !errors.Is(err, os.ErrNotExist) {
			return err
		}
	}
	return os.RemoveAll(s.GitDir(id))
}

func (s *Store) Token(id string) string {
	b, err := os.ReadFile(s.tokenPath(id))
	if err != nil {
		return ""
	}
	return strings.TrimSpace(string(b))
}

func (s *Store) SetToken(id, token string) error {
	if token == "" {
		err := os.Remove(s.tokenPath(id))
		if errors.Is(err, os.ErrNotExist) {
			return nil
		}
		return err
	}
	return writeAtomic(s.tokenPath(id), []byte(token), 0o600)
}

// ---------- git ----------

// git runs as root on the root-only bare repository. The token travels in the environment
// (never on the command line, never in a URL that could be logged).
func (s *Server) git(id string, timeout time.Duration, args ...string) ([]byte, error) {
	ctx, cancel := context.WithTimeout(context.Background(), timeout)
	defer cancel()
	cmd := exec.CommandContext(ctx, "git", args...)
	env := append(os.Environ(), "GIT_TERMINAL_PROMPT=0", "GIT_CONFIG_NOSYSTEM=1", "GIT_ASKPASS=true", "LC_ALL=C")
	if tok := s.store.Token(id); tok != "" {
		auth := base64.StdEncoding.EncodeToString([]byte("x-access-token:" + tok))
		env = append(env, "GIT_CONFIG_COUNT=1", "GIT_CONFIG_KEY_0=http.extraHeader", "GIT_CONFIG_VALUE_0=Authorization: Basic "+auth)
	}
	cmd.Env = env
	var stderr bytes.Buffer
	cmd.Stderr = &stderr
	out, err := cmd.Output()
	if err != nil {
		msg := strings.TrimSpace(stderr.String())
		if len(msg) > 300 {
			msg = msg[:300]
		}
		if strings.Contains(msg, "could not read Username") || strings.Contains(msg, "Authentication failed") || strings.Contains(msg, "not found") {
			msg = "repository or branch not found, or private without a valid token"
		}
		return out, errors.New("git " + args[0] + ": " + msg)
	}
	return out, nil
}

func (s *Server) gitDir(id string) string { return "--git-dir=" + s.store.GitDir(id) }

func (s *Server) remoteURL(repo string) string { return s.gitBase + repo + ".git" }

// RemoteHead returns the commit at the tip of the followed branch.
func (s *Server) RemoteHead(id string, src *Source) (string, error) {
	out, err := s.git(id, 30*time.Second, "ls-remote", "--heads", s.remoteURL(src.Repo), "refs/heads/"+src.Branch)
	if err != nil {
		return "", err
	}
	f := strings.Fields(string(out))
	if len(f) < 2 || !shaPattern.MatchString(f[0]) {
		return "", fmt.Errorf("branch %s not found in %s", src.Branch, src.Repo)
	}
	return f[0], nil
}

func (s *Server) fetch(id string, src *Source, sha string) (string, error) {
	if _, err := os.Stat(s.store.GitDir(id)); errors.Is(err, os.ErrNotExist) {
		if _, err := s.git(id, time.Minute, "init", "--bare", "--quiet", s.store.GitDir(id)); err != nil {
			return "", err
		}
	}
	ref := "refs/remotes/origin/" + src.Branch
	if _, err := s.git(id, 5*time.Minute, s.gitDir(id), "fetch", "--quiet", "--no-tags", "--force", "--depth=50",
		s.remoteURL(src.Repo), "+refs/heads/"+src.Branch+":"+ref); err != nil {
		return "", err
	}
	if sha == "" {
		out, err := s.git(id, time.Minute, s.gitDir(id), "rev-parse", "--verify", ref+"^{commit}")
		if err != nil {
			return "", err
		}
		return strings.TrimSpace(string(out)), nil
	}
	if _, err := s.git(id, time.Minute, s.gitDir(id), "cat-file", "-e", sha+"^{commit}"); err != nil {
		// Older commit (rollback): GitHub serves reachable commits by id.
		if _, err := s.git(id, 5*time.Minute, s.gitDir(id), "fetch", "--quiet", "--no-tags", "--depth=1", s.remoteURL(src.Repo), sha); err != nil {
			return "", err
		}
	}
	return sha, nil
}

func (s *Server) commitInfo(id, sha string) (author, message string) {
	out, err := s.git(id, time.Minute, s.gitDir(id), "log", "-1", "--format=%an%x00%s", sha)
	if err != nil {
		return "", ""
	}
	a, m, _ := strings.Cut(strings.TrimRight(string(out), "\n"), "\x00")
	if len(m) > 200 {
		m = m[:200]
	}
	return a, m
}

// applyTree writes commit `to` into the bot folder and removes the files deleted since `from`.
func (s *Server) applyTree(b Bot, from, to string) error {
	bf, err := OpenBotFiles(s.store.AppDir(b.ID), b.UID, b.GID)
	if err != nil {
		return err
	}
	defer bf.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Minute)
	defer cancel()
	cmd := exec.CommandContext(ctx, "git", s.gitDir(b.ID), "archive", "--format=tar", to)
	cmd.Env = append(os.Environ(), "GIT_CONFIG_NOSYSTEM=1", "LC_ALL=C")
	stdout, err := cmd.StdoutPipe()
	if err != nil {
		return err
	}
	if err := cmd.Start(); err != nil {
		return err
	}
	tr := tar.NewReader(stdout)
	var written, skipped int
	var walkErr error
	for {
		h, err := tr.Next()
		if errors.Is(err, io.EOF) {
			break
		}
		if err != nil {
			walkErr = err
			break
		}
		if h.Typeflag == tar.TypeXGlobalHeader { // commit id comment added by git archive
			continue
		}
		rel, err := cleanRel(strings.TrimSuffix(h.Name, "/"))
		if err != nil || rel == "" {
			continue
		}
		switch h.Typeflag {
		case tar.TypeDir:
			walkErr = bf.Mkdir(rel)
		case tar.TypeReg:
			if _, err := bf.Write(rel, tr); err != nil {
				walkErr = fmt.Errorf("%s: %w", rel, err)
			} else if h.Mode&0o111 != 0 {
				bf.Executable(rel)
			}
			written++
		default: // symbolic links and special files are not deployed
			skipped++
		}
		if walkErr != nil {
			break
		}
	}
	io.Copy(io.Discard, stdout)
	if err := cmd.Wait(); err != nil && walkErr == nil {
		walkErr = fmt.Errorf("git archive: %w", err)
	}
	if walkErr != nil {
		return walkErr
	}
	if skipped > 0 {
		log.Printf("bot %s: %d symbolic link(s) or special file(s) not deployed", b.ID, skipped)
	}
	if from != "" && from != to {
		out, err := s.git(b.ID, time.Minute, s.gitDir(b.ID), "diff", "--name-only", "-z", "--no-renames", "--diff-filter=D", from, to)
		if err != nil {
			return err
		}
		for _, name := range strings.Split(string(out), "\x00") {
			if rel, err := cleanRel(name); err == nil && rel != "" {
				if err := bf.Delete(rel); err != nil && !errors.Is(err, os.ErrNotExist) {
					return fmt.Errorf("remove %s: %w", rel, err)
				}
			}
		}
	}
	return nil
}

// repoConfig applies disdock.json (start/install/runtime) when the repository has one.
func (s *Server) repoConfig(b Bot) (Bot, error) {
	bf, err := OpenBotFiles(s.store.AppDir(b.ID), b.UID, b.GID)
	if err != nil {
		return b, err
	}
	defer bf.Close()
	f, err := bf.Open("disdock.json")
	if errors.Is(err, os.ErrNotExist) {
		return b, nil
	}
	if err != nil {
		return b, err
	}
	defer f.Close()
	var c RepoConfig
	if err := json.NewDecoder(io.LimitReader(f, 64<<10)).Decode(&c); err != nil {
		return b, fmt.Errorf("disdock.json: %w", err)
	}
	next := b
	if c.Runtime != "" {
		next.Runtime = c.Runtime
	}
	if c.Start != "" {
		next.Start = c.Start
	}
	if c.Install != "" {
		next.Install = c.Install
	}
	if next == b {
		return b, nil
	}
	if err := next.validate(); err != nil {
		return b, fmt.Errorf("disdock.json: %w", err)
	}
	return next, s.store.Save(next)
}

// ---------- deployment ----------

func (s *Server) isDeploying(id string) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.deploying[id]
}

// StartDeploy launches a deployment in the background; false when one is already running.
func (s *Server) StartDeploy(id, sha, trigger string) bool {
	s.mu.Lock()
	if s.deploying[id] {
		s.mu.Unlock()
		return false
	}
	s.deploying[id] = true
	s.mu.Unlock()
	go func() {
		defer func() { s.mu.Lock(); delete(s.deploying, id); s.mu.Unlock() }()
		if err := s.runDeploy(id, sha, trigger); err != nil {
			log.Printf("bot %s: deploy failed: %v", id, err)
		}
	}()
	return true
}

func (s *Server) runDeploy(id, sha, trigger string) error {
	l := s.lock(id)
	l.Lock()
	defer l.Unlock()
	b, err := s.store.Get(id)
	if err != nil {
		return err
	}
	src, err := s.store.Source(id)
	if err != nil {
		return err
	}
	target, err := s.fetch(id, src, sha)
	if err != nil {
		s.setCheckError(id, err.Error())
		return err
	}
	if target == src.Deployed && trigger == "push" {
		return nil
	}
	author, message := s.commitInfo(id, target)
	entry := Deploy{SHA: target, Message: message, Author: author, At: s.now().UTC(), Trigger: trigger, Status: "running"}
	src.History = append([]Deploy{entry}, src.History...)
	if err := s.store.SaveSource(id, src); err != nil {
		return err
	}
	st, _ := s.sys.Show(UnitName(id))
	wasRunning := st.Active == "active" || st.Active == "activating"
	prev := src.Deployed
	log.Printf("bot %s: deploying %s (%s) from %s", id, short(target), trigger, src.Repo)

	err = s.applyAndRestart(b, prev, target, wasRunning)
	src, _ = s.store.Source(id) // re-read: the history may have been read by the API meanwhile
	if src == nil {
		return errors.New("source removed during the deployment")
	}
	if err == nil {
		src.History[0].Status = "success"
		src.Deployed, src.Failed = target, ""
		log.Printf("bot %s: %s deployed", id, short(target))
		return s.store.SaveSource(id, src)
	}
	src.History[0].Status = "failed"
	src.History[0].Error = err.Error()
	src.Failed = target
	if prev != "" {
		b, _ = s.store.Get(id)
		if rbErr := s.applyAndRestart(b, target, prev, wasRunning); rbErr != nil {
			src.History[0].Error += "; rollback failed too: " + rbErr.Error()
			src.Deployed = ""
		} else {
			src.History[0].Error += "; previous version " + short(prev) + " restored"
		}
	}
	if serr := s.store.SaveSource(id, src); serr != nil {
		log.Printf("bot %s: save source: %v", id, serr)
	}
	return err
}

func (s *Server) applyAndRestart(b Bot, from, to string, wasRunning bool) error {
	if err := s.applyTree(b, from, to); err != nil {
		return fmt.Errorf("writing files: %w", err)
	}
	b, err := s.repoConfig(b)
	if err != nil {
		return err
	}
	if strings.TrimSpace(b.Install) != "" {
		s.mu.Lock()
		s.building[b.ID] = true
		s.mu.Unlock()
		err := s.sys.RunBuild(b, s.store)
		s.mu.Lock()
		delete(s.building, b.ID)
		s.mu.Unlock()
		chownTree(b, s.store)
		if err != nil {
			return fmt.Errorf("install command failed (see the console): %w", err)
		}
	}
	if !wasRunning {
		return nil
	}
	unit := UnitName(b.ID)
	changed, err := s.sys.WriteUnit(unit, UnitFile(b, s.store, s.cfg))
	if err == nil && changed {
		err = s.sys.Reload()
	}
	if err == nil {
		s.sys.Systemctl("reset-failed", unit)
		err = s.sys.Systemctl("restart", unit)
	}
	if err != nil {
		return err
	}
	// Health check: the bot must still be up, without automatic restarts, after the wait.
	deadline := s.now().Add(s.healthWait)
	for {
		st, err := s.sys.Show(unit)
		if err == nil && (st.Active == "failed" || st.NRestarts > 0) {
			return errors.New("the bot crashed after the restart (see the console)")
		}
		if !s.now().Before(deadline) {
			if err != nil || st.Active != "active" {
				return errors.New("the bot did not stay up after the restart (see the console)")
			}
			return nil
		}
		time.Sleep(min(time.Second, s.healthWait/4+time.Millisecond))
	}
}

// ---------- polling ----------

type checkState struct {
	at     time.Time
	remote string
	err    string
}

func (s *Server) setCheckError(id, msg string) {
	s.mu.Lock()
	defer s.mu.Unlock()
	c := s.checks[id]
	c.at, c.err = s.now(), msg
	s.checks[id] = c
}

// CheckAll looks once at every followed branch and starts the deployments that are due.
func (s *Server) CheckAll() {
	bots, err := s.store.List()
	if err != nil {
		return
	}
	for _, b := range bots {
		src, err := s.store.Source(b.ID)
		if err != nil || !src.Auto || s.isDeploying(b.ID) {
			continue
		}
		head, err := s.RemoteHead(b.ID, src)
		s.mu.Lock()
		c := checkState{at: s.now(), remote: head}
		if err != nil {
			c.err = err.Error()
		}
		s.checks[b.ID] = c
		s.mu.Unlock()
		if err == nil && head != src.Deployed && head != src.Failed {
			s.StartDeploy(b.ID, head, "push")
		}
	}
}

func (s *Server) Poll(ctx context.Context, every time.Duration) {
	t := time.NewTicker(every)
	defer t.Stop()
	for {
		s.CheckAll()
		select {
		case <-ctx.Done():
			return
		case <-t.C:
		}
	}
}

func gitAvailable() bool {
	_, err := exec.LookPath("git")
	return err == nil
}
