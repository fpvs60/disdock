package main

import (
	"errors"
	"fmt"
	"log"
	"os"
	"os/exec"
	"os/user"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"syscall"
	"time"
)

// newManager picks systemd when it runs the server, the built-in supervisor otherwise. The returned
// function stops the bots when the agent stops (only the built-in supervisor needs it).
func newManager(cfg *Config) (Manager, func(), error) {
	if useSystemd(cfg.Supervisor) {
		return System{UnitDir: cfg.UnitDir}, func() {}, nil
	}
	sup, err := NewSupervisor(cfg.DataDir)
	if err != nil {
		return nil, nil, err
	}
	log.Printf("systemd is not running: bots are supervised by disdockd itself")
	sup.StartEnabled()
	return sup, sup.StopAll, nil
}

func useSystemd(choice string) bool {
	switch choice {
	case "systemd":
		return true
	case "builtin":
		return false
	}
	_, err := os.Stat("/run/systemd/system") // how systemd itself tells it is the init system
	return err == nil
}

// Supervisor is the Manager used when systemd is not running (see supervisor.go).
type Supervisor struct {
	dir    string // <data>/supervisor: units/, logs/
	self   string // path of disdockd, re-executed as "sandbox-exec" for each bot
	cgroup string // cgroup v2 folder for the bots, "" when limits cannot be enforced
	mu     sync.Mutex
	units  map[string]*supUnit
}

type supUnit struct {
	name     string
	spec     unitSpec
	state    string // inactive, active, activating (waiting to restart), failed
	pid      int
	stopping bool
	restarts uint64
	cpuDone  uint64 // CPU time of finished runs, in nanoseconds
	policy   restartPolicy
	done     chan struct{} // closed when the current process has exited
	timer    *time.Timer   // pending restart
	book     *logBook
}

func NewSupervisor(dataDir string) (*Supervisor, error) {
	self, err := os.Executable()
	if err != nil {
		return nil, err
	}
	s := &Supervisor{dir: filepath.Join(dataDir, "supervisor"), self: self, units: map[string]*supUnit{}}
	for _, d := range []string{s.unitDir(), s.logDir()} {
		if err := os.MkdirAll(d, 0o700); err != nil {
			return nil, err
		}
	}
	s.cgroup = setupCgroup()
	if s.cgroup == "" {
		log.Printf("supervisor: cgroup v2 not available, bot memory and CPU limits are not enforced")
	}
	entries, _ := os.ReadDir(s.unitDir())
	for _, e := range entries {
		if strings.HasSuffix(e.Name(), ".service") {
			if raw, err := os.ReadFile(filepath.Join(s.unitDir(), e.Name())); err == nil {
				s.load(e.Name(), string(raw))
			}
			s.killLeftover(e.Name())
		}
	}
	return s, nil
}

// killLeftover stops a bot still running from a previous agent that was killed without cleanup,
// so it never runs twice (two copies of a Discord bot would answer every command twice).
func (s *Supervisor) killLeftover(name string) {
	pidFile := filepath.Join(s.unitDir(), name+".pid")
	defer os.Remove(pidFile)
	raw, err := os.ReadFile(pidFile)
	if err != nil {
		return
	}
	pid, err := strconv.Atoi(strings.TrimSpace(string(raw)))
	if err != nil || pid <= 1 {
		return
	}
	u := s.units[name]
	if u == nil {
		return
	}
	usr, err := user.Lookup(u.spec.User)
	if err != nil || procUID(pid) != usr.Uid { // the pid was reused by another program
		return
	}
	syscall.Kill(-pid, syscall.SIGKILL)
	if s.cgroup != "" {
		killCgroup(filepath.Join(s.cgroup, cgroupName(name)))
	}
	log.Printf("supervisor: stopped %s left over by a previous agent", name)
}

// procUID is the real uid of a process, "" when it does not exist.
func procUID(pid int) string {
	raw, err := os.ReadFile(filepath.Join("/proc", strconv.Itoa(pid), "status"))
	if err != nil {
		return ""
	}
	for _, line := range strings.Split(string(raw), "\n") {
		if v, ok := strings.CutPrefix(line, "Uid:"); ok {
			if f := strings.Fields(v); len(f) > 0 {
				return f[0]
			}
		}
	}
	return ""
}

func (s *Supervisor) unitDir() string { return filepath.Join(s.dir, "units") }
func (s *Supervisor) logDir() string  { return filepath.Join(s.dir, "logs") }

func (s *Supervisor) unit(name string) *supUnit {
	u := s.units[name]
	if u == nil {
		u = &supUnit{name: name, state: "inactive", book: newLogBook(s.logDir(), name)}
		s.units[name] = u
	}
	return u
}

func (s *Supervisor) load(name, content string) {
	spec, err := parseUnit(content)
	if err != nil {
		log.Printf("supervisor: %s: %v", name, err)
		return
	}
	s.mu.Lock()
	s.unit(name).spec = spec
	s.mu.Unlock()
}

// StartEnabled starts the bots that were running before the agent (or the server) restarted.
func (s *Supervisor) StartEnabled() {
	s.mu.Lock()
	var names []string
	for name := range s.units {
		if _, err := os.Stat(filepath.Join(s.unitDir(), name+".enabled")); err == nil {
			names = append(names, name)
		}
	}
	s.mu.Unlock()
	for _, name := range names {
		if err := s.Systemctl("start", name); err != nil {
			log.Printf("supervisor: start %s: %v", name, err)
		}
	}
}

// StopAll stops every bot when the agent stops (they start again with it).
func (s *Supervisor) StopAll() {
	s.mu.Lock()
	var names []string
	for name, u := range s.units {
		if u.pid != 0 || u.timer != nil {
			names = append(names, name)
		}
	}
	s.mu.Unlock()
	var wg sync.WaitGroup
	for _, name := range names {
		wg.Add(1)
		go func(n string) { defer wg.Done(); s.stop(n) }(name)
	}
	wg.Wait()
}

func (s *Supervisor) EnsureUser(name, home string) (int, int, error) { return ensureUser(name, home) }
func (s *Supervisor) RemoveUser(name string) error                   { return removeUser(name) }

func (s *Supervisor) WriteUnit(name, content string) (bool, error) {
	path := filepath.Join(s.unitDir(), name)
	if old, err := os.ReadFile(path); err == nil && string(old) == content {
		return false, nil
	}
	if _, err := parseUnit(content); err != nil {
		return false, err
	}
	if err := writeAtomic(path, []byte(content), 0o600); err != nil {
		return false, err
	}
	s.load(name, content)
	return true, nil
}

func (s *Supervisor) RemoveUnit(name string) error {
	s.stop(name)
	s.mu.Lock()
	delete(s.units, name)
	s.mu.Unlock()
	os.Remove(filepath.Join(s.unitDir(), name+".enabled"))
	err := os.Remove(filepath.Join(s.unitDir(), name))
	if errors.Is(err, os.ErrNotExist) {
		return nil
	}
	return err
}

func (s *Supervisor) Reload() error { return nil }

func (s *Supervisor) Systemctl(action, name string) error {
	marker := filepath.Join(s.unitDir(), name+".enabled")
	switch action {
	case "enable":
		return os.WriteFile(marker, nil, 0o600)
	case "disable":
		if err := os.Remove(marker); err != nil && !errors.Is(err, os.ErrNotExist) {
			return err
		}
		return nil
	case "reset-failed":
		s.mu.Lock()
		if u := s.units[name]; u != nil {
			u.policy.Reset()
			if u.state == "failed" {
				u.state = "inactive"
			}
		}
		s.mu.Unlock()
		return nil
	case "stop":
		s.stop(name)
		return nil
	case "restart":
		s.stop(name)
		return s.start(name)
	case "start":
		return s.start(name)
	}
	return errors.New("unsupported action")
}

func (s *Supervisor) start(name string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	u := s.units[name]
	if u == nil || u.spec.ExecStart == "" {
		return fmt.Errorf("unit %s is not installed", name)
	}
	if u.pid != 0 || u.timer != nil {
		return nil // already running or about to restart
	}
	u.restarts = 0
	u.policy.Reset()
	return s.spawn(u)
}

// spawn starts the unit process; s.mu is held.
func (s *Supervisor) spawn(u *supUnit) error {
	cmd, cg, err := s.command(u.spec, u.name, u.book)
	if err != nil {
		u.state = "failed"
		u.book.Add("disdockd: " + err.Error())
		return err
	}
	if err := cmd.Start(); err != nil {
		if cg != nil {
			cg.Close()
		}
		u.state = "failed"
		u.book.Add("disdockd: cannot start: " + err.Error())
		return err
	}
	if cg != nil {
		cg.Close()
	}
	u.pid, u.state, u.stopping, u.done = cmd.Process.Pid, "active", false, make(chan struct{})
	os.WriteFile(filepath.Join(s.unitDir(), u.name+".pid"), []byte(strconv.Itoa(u.pid)), 0o600)
	go s.watch(u, cmd, u.done)
	return nil
}

// command prepares the sandboxed process of a unit (bot or install).
func (s *Supervisor) command(spec unitSpec, name string, book *logBook) (*exec.Cmd, *os.File, error) {
	usr, err := user.Lookup(spec.User)
	if err != nil {
		return nil, nil, fmt.Errorf("user %s: %w", spec.User, err)
	}
	args := spec.Command()
	if len(args) == 0 {
		return nil, nil, errors.New("empty ExecStart")
	}
	cmd := exec.Command(s.self, append([]string{"sandbox-exec", usr.Uid, usr.Gid, "--"}, args...)...)
	cmd.Dir = spec.WorkDir
	cmd.Env = append([]string{}, spec.Env...)
	if spec.EnvFile != "" {
		if raw, err := os.ReadFile(spec.EnvFile); err == nil {
			cmd.Env = append(cmd.Env, parseEnvFile(raw)...)
		}
	}
	out := &lineWriter{book: book}
	cmd.Stdout, cmd.Stderr = out, out
	cmd.WaitDelay = 5 * time.Second // a child that keeps the output open must not block Wait
	cmd.SysProcAttr = &syscall.SysProcAttr{Setpgid: true}
	var cg *os.File
	if s.cgroup != "" {
		if f, err := unitCgroup(s.cgroup, name, spec); err == nil {
			killCgroup(f.Name()) // nothing may survive from a previous run
			cg = f
			cmd.SysProcAttr.UseCgroupFD = true
			cmd.SysProcAttr.CgroupFD = int(f.Fd())
		} else {
			book.Add("disdockd: limits not applied: " + err.Error())
		}
	}
	return cmd, cg, nil
}

func (s *Supervisor) watch(u *supUnit, cmd *exec.Cmd, done chan struct{}) {
	err := cmd.Wait()
	if w, ok := cmd.Stdout.(*lineWriter); ok {
		w.Flush()
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	close(done)
	os.Remove(filepath.Join(s.unitDir(), u.name+".pid"))
	if cmd.ProcessState != nil {
		u.cpuDone += uint64(cmd.ProcessState.UserTime() + cmd.ProcessState.SystemTime())
	}
	u.pid = 0
	if u.stopping {
		u.state = "inactive"
		return
	}
	if err == nil { // clean exit: like Restart=on-failure, not restarted
		u.state = "inactive"
		u.book.Add("disdockd: process exited")
		return
	}
	u.book.Add("disdockd: process failed: " + err.Error())
	if u.policy.Fail(time.Now()) {
		u.state = "failed"
		u.book.Add("disdockd: too many failures in 5 minutes, not restarting")
		return
	}
	u.state = "activating"
	u.timer = time.AfterFunc(u.spec.RestartSec, func() {
		s.mu.Lock()
		defer s.mu.Unlock()
		if u.timer == nil || u.stopping {
			return
		}
		u.timer = nil
		u.restarts++
		s.spawn(u)
	})
}

// stop sends SIGTERM to the process group, then SIGKILL after 10 seconds, and waits.
func (s *Supervisor) stop(name string) {
	s.mu.Lock()
	u := s.units[name]
	if u == nil {
		s.mu.Unlock()
		return
	}
	if u.timer != nil {
		u.timer.Stop()
		u.timer = nil
		if u.pid == 0 {
			u.state = "inactive"
		}
	}
	pid, done := u.pid, u.done
	u.stopping = true
	s.mu.Unlock()
	if pid == 0 {
		return
	}
	syscall.Kill(-pid, syscall.SIGTERM)
	select {
	case <-done:
	case <-time.After(10 * time.Second):
		syscall.Kill(-pid, syscall.SIGKILL)
		<-done
	}
	if s.cgroup != "" { // children that left the process group
		killCgroup(filepath.Join(s.cgroup, cgroupName(name)))
	}
}

func (s *Supervisor) Show(name string) (UnitState, error) {
	s.mu.Lock()
	u := s.units[name]
	if u == nil {
		s.mu.Unlock()
		return UnitState{Active: "inactive"}, nil
	}
	st := UnitState{Active: u.state, NRestarts: u.restarts}
	pid, cpuDone := u.pid, u.cpuDone
	s.mu.Unlock()
	if pid == 0 {
		return st, nil
	}
	if s.cgroup != "" {
		dir := filepath.Join(s.cgroup, cgroupName(name))
		if mem, cpu, ok := cgroupUsage(dir); ok {
			st.Memory, st.CPUNSec = mem, cpu
			return st, nil
		}
	}
	mem, cpu := groupUsage(pid)
	st.Memory, st.CPUNSec = mem, cpu+cpuDone
	return st, nil
}

func (s *Supervisor) Logs(units []string, afterMicros int64, limit int) ([]LogLine, error) {
	var groups [][]LogLine
	for _, name := range units {
		s.mu.Lock()
		book := s.unit(name).book
		s.mu.Unlock()
		groups = append(groups, book.Read(afterMicros, limit))
	}
	return mergeLogs(groups, limit), nil
}

// RunBuild runs install.sh as the bot user and waits; its output goes to the build log.
func (s *Supervisor) RunBuild(b Bot, st *Store) error {
	name := BuildUnit(b.ID) + ".service"
	spec := unitSpec{User: UserName(b.ID), WorkDir: st.AppDir(b.ID), EnvFile: st.EnvFile(b.ID), MemoryMax: "2G",
		ExecStart: "/bin/sh " + filepath.Join(st.BotDir(b.ID), "install.sh"),
		Env:       []string{"HOME=" + st.HomeDir(b.ID), "PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"}}
	s.mu.Lock()
	book := s.unit(name).book
	s.mu.Unlock()
	cmd, cg, err := s.command(spec, name, book)
	if err != nil {
		return err
	}
	err = cmd.Start()
	if cg != nil {
		cg.Close()
	}
	if err != nil {
		return err
	}
	timer := time.AfterFunc(30*time.Minute, func() { syscall.Kill(-cmd.Process.Pid, syscall.SIGKILL) })
	err = cmd.Wait()
	timer.Stop()
	cmd.Stdout.(*lineWriter).Flush()
	if err != nil {
		book.Add("disdockd: install failed: " + err.Error())
	} else {
		book.Add("disdockd: install finished")
	}
	return err
}

// cmdSandboxExec is the first program of every bot process: still root, it forbids gaining
// privileges again (setuid binaries), drops to the bot user and runs the command.
func cmdSandboxExec(args []string) error {
	if len(args) < 4 || args[2] != "--" {
		return errors.New("usage: disdockd sandbox-exec UID GID -- COMMAND…")
	}
	uid, err1 := strconv.Atoi(args[0])
	gid, err2 := strconv.Atoi(args[1])
	if err1 != nil || err2 != nil || uid <= 0 || gid <= 0 {
		return errors.New("sandbox-exec: refusing to run as root")
	}
	const prSetNoNewPrivs = 38
	if _, _, e := syscall.RawSyscall6(syscall.SYS_PRCTL, prSetNoNewPrivs, 1, 0, 0, 0, 0); e != 0 {
		return fmt.Errorf("no_new_privs: %v", e)
	}
	syscall.Umask(0o027)
	if err := syscall.Setgroups([]int{}); err != nil {
		return fmt.Errorf("setgroups: %w", err)
	}
	if err := syscall.Setgid(gid); err != nil {
		return fmt.Errorf("setgid: %w", err)
	}
	if err := syscall.Setuid(uid); err != nil {
		return fmt.Errorf("setuid: %w", err)
	}
	// Changing user clears the parent-death signal: set it again so the bot stops if the agent dies.
	const prSetPdeathsig = 1
	syscall.RawSyscall6(syscall.SYS_PRCTL, prSetPdeathsig, uintptr(syscall.SIGTERM), 0, 0, 0, 0)
	cmd := args[3:]
	path, err := exec.LookPath(cmd[0])
	if err != nil {
		return err
	}
	return syscall.Exec(path, cmd, os.Environ())
}

// ---- cgroup v2 ----

const cgroupRoot = "/sys/fs/cgroup"

// setupCgroup prepares /sys/fs/cgroup/disdock with the memory and cpu controllers.
func setupCgroup() string {
	if _, err := os.Stat(filepath.Join(cgroupRoot, "cgroup.controllers")); err != nil {
		return "" // cgroup v1 or no cgroups
	}
	base := filepath.Join(cgroupRoot, "disdock")
	if err := os.MkdirAll(base, 0o755); err != nil {
		return ""
	}
	os.WriteFile(filepath.Join(cgroupRoot, "cgroup.subtree_control"), []byte("+memory +cpu"), 0o644)
	if err := os.WriteFile(filepath.Join(base, "cgroup.subtree_control"), []byte("+memory +cpu"), 0o644); err != nil {
		return ""
	}
	ctl, err := os.ReadFile(filepath.Join(base, "cgroup.subtree_control"))
	if err != nil || !strings.Contains(string(ctl), "memory") {
		return ""
	}
	return base
}

func cgroupName(unit string) string { return strings.TrimSuffix(unit, ".service") }

// unitCgroup creates the cgroup of a unit with its limits and returns it open (for CgroupFD).
func unitCgroup(base, unit string, spec unitSpec) (*os.File, error) {
	dir := filepath.Join(base, cgroupName(unit))
	if err := os.MkdirAll(dir, 0o755); err != nil {
		return nil, err
	}
	if spec.MemoryMax != "" {
		n, err := memoryBytes(spec.MemoryMax)
		if err != nil {
			return nil, err
		}
		if err := os.WriteFile(filepath.Join(dir, "memory.max"), []byte(strconv.FormatInt(n, 10)), 0o644); err != nil {
			return nil, err
		}
	}
	if spec.CPUQuota != "" {
		v, err := cpuMax(spec.CPUQuota)
		if err != nil {
			return nil, err
		}
		if err := os.WriteFile(filepath.Join(dir, "cpu.max"), []byte(v), 0o644); err != nil {
			return nil, err
		}
	}
	return os.Open(dir)
}

func cgroupUsage(dir string) (mem, cpu uint64, ok bool) {
	raw, err := os.ReadFile(filepath.Join(dir, "memory.current"))
	if err != nil {
		return 0, 0, false
	}
	mem, _ = strconv.ParseUint(strings.TrimSpace(string(raw)), 10, 64)
	if stat, err := os.ReadFile(filepath.Join(dir, "cpu.stat")); err == nil {
		for _, line := range strings.Split(string(stat), "\n") {
			if v, found := strings.CutPrefix(line, "usage_usec "); found {
				us, _ := strconv.ParseUint(strings.TrimSpace(v), 10, 64)
				cpu = us * 1000
			}
		}
	}
	return mem, cpu, true
}

func killCgroup(dir string) {
	if err := os.WriteFile(filepath.Join(dir, "cgroup.kill"), []byte("1"), 0o644); err != nil {
		raw, _ := os.ReadFile(filepath.Join(dir, "cgroup.procs"))
		for _, f := range strings.Fields(string(raw)) {
			if pid, err := strconv.Atoi(f); err == nil {
				syscall.Kill(pid, syscall.SIGKILL)
			}
		}
	}
}

// groupUsage adds up memory (RSS) and CPU time of the processes of a process group, from /proc.
func groupUsage(pgid int) (mem, cpu uint64) {
	entries, _ := os.ReadDir("/proc")
	page := uint64(os.Getpagesize())
	for _, e := range entries {
		if _, err := strconv.Atoi(e.Name()); err != nil {
			continue
		}
		raw, err := os.ReadFile(filepath.Join("/proc", e.Name(), "stat"))
		if err != nil {
			continue
		}
		f := procStatFields(string(raw))
		if len(f) < 22 {
			continue
		}
		// After the command name: f[0]=state, f[2]=pgrp, f[11]=utime, f[12]=stime, f[21]=rss.
		if g, _ := strconv.Atoi(f[2]); g != pgid {
			continue
		}
		ut, _ := strconv.ParseUint(f[11], 10, 64)
		stt, _ := strconv.ParseUint(f[12], 10, 64)
		rss, _ := strconv.ParseUint(f[21], 10, 64)
		cpu += (ut + stt) * uint64(10*time.Millisecond) // USER_HZ is 100 on Linux
		mem += rss * page
	}
	return mem, cpu
}

// procStatFields returns the fields of /proc/<pid>/stat that follow "(command name)".
func procStatFields(stat string) []string {
	i := strings.LastIndexByte(stat, ')')
	if i < 0 {
		return nil
	}
	return strings.Fields(stat[i+1:])
}
