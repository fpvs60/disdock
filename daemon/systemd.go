package main

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"os/exec"
	"os/user"
	"path/filepath"
	"strconv"
	"strings"
	"time"
)

// UnitState is the part of `systemctl show` that Disdock needs.
type UnitState struct {
	Active    string // active, activating, inactive, failed…
	Memory    uint64 // bytes, 0 when unknown
	CPUNSec   uint64 // cumulated CPU time, 0 when unknown
	NRestarts uint64 // automatic restarts since the last start (crash loop detection)
}

type LogLine struct {
	Micros int64
	Text   string
}

// Manager isolates every call to the operating system so the API can be tested without systemd.
type Manager interface {
	EnsureUser(name, home string) (uid, gid int, err error)
	RemoveUser(name string) error
	WriteUnit(name, content string) (changed bool, err error)
	RemoveUnit(name string) error
	Reload() error
	Systemctl(action, unit string) error
	Show(unit string) (UnitState, error)
	Logs(units []string, afterMicros int64, limit int) ([]LogLine, error)
	RunBuild(b Bot, s *Store) error
}

// UnitFile renders the hardened systemd service of one bot.
func UnitFile(b Bot, s *Store, c *Config) string {
	app, home := s.AppDir(b.ID), s.HomeDir(b.ID)
	return fmt.Sprintf(`# Managed by disdockd: changes are overwritten.
[Unit]
Description=Disdock bot %s (%s)
After=network-online.target
Wants=network-online.target
StartLimitIntervalSec=300
StartLimitBurst=10

[Service]
Type=simple
User=%s
Group=%s
WorkingDirectory=%s
Environment=HOME=%s
Environment=PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
Environment=NODE_ENV=production
EnvironmentFile=-%s
ExecStart=/bin/sh %s
Restart=on-failure
RestartSec=5
MemoryMax=%s
CPUQuota=%s
TasksMax=512
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
ReadWritePaths=%s %s
PrivateTmp=yes
PrivateDevices=yes
ProtectKernelTunables=yes
ProtectKernelModules=yes
ProtectKernelLogs=yes
ProtectControlGroups=yes
ProtectClock=yes
ProtectHostname=yes
RestrictSUIDSGID=yes
RestrictRealtime=yes
RestrictNamespaces=yes
LockPersonality=yes
RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX
UMask=0027

[Install]
WantedBy=multi-user.target
`, unitText(b.Name), b.ID, UserName(b.ID), UserName(b.ID), app, home, s.EnvFile(b.ID),
		filepath.Join(s.BotDir(b.ID), "start.sh"), c.MemoryMax, c.CPUQuota, app, home)
}

// unitText keeps a bot name safe inside a unit file (one line, no specifiers).
func unitText(s string) string {
	s = strings.Map(func(r rune) rune {
		if r < 32 || r == 127 {
			return ' '
		}
		return r
	}, s)
	return strings.ReplaceAll(s, "%", "%%")
}

// System is the real Linux implementation.
type System struct{ UnitDir string }

func run(timeout time.Duration, name string, args ...string) ([]byte, error) {
	ctx, cancel := context.WithTimeout(context.Background(), timeout)
	defer cancel()
	cmd := exec.CommandContext(ctx, name, args...)
	var stderr bytes.Buffer
	cmd.Stderr = &stderr
	out, err := cmd.Output()
	if err != nil {
		msg := strings.TrimSpace(stderr.String())
		if len(msg) > 400 {
			msg = msg[:400]
		}
		return out, fmt.Errorf("%s %s: %v %s", name, strings.Join(args, " "), err, msg)
	}
	return out, nil
}

func (System) EnsureUser(name, home string) (int, int, error) { return ensureUser(name, home) }
func (System) RemoveUser(name string) error                   { return removeUser(name) }

// nologin is the login shell of bot users (its path differs between distributions).
func nologin() string {
	for _, p := range []string{"/usr/sbin/nologin", "/sbin/nologin", "/usr/bin/nologin"} {
		if _, err := os.Stat(p); err == nil {
			return p
		}
	}
	return "/bin/false"
}

// ensureUser creates the system user of a bot with useradd (most distributions) or with BusyBox
// addgroup/adduser (Alpine and small images).
func ensureUser(name, home string) (int, int, error) {
	if _, err := user.Lookup(name); err != nil {
		if _, lookErr := exec.LookPath("useradd"); lookErr == nil {
			_, err = run(30*time.Second, "useradd", "--system", "--user-group", "--no-create-home", "--home-dir", home, "--shell", nologin(), name)
		} else {
			if _, gerr := user.LookupGroup(name); gerr != nil {
				if _, err = run(30*time.Second, "addgroup", "-S", name); err != nil {
					return -1, -1, err
				}
			}
			_, err = run(30*time.Second, "adduser", "-S", "-D", "-H", "-h", home, "-s", nologin(), "-G", name, name)
		}
		if err != nil {
			return -1, -1, err
		}
	}
	u, err := user.Lookup(name)
	if err != nil {
		return -1, -1, err
	}
	uid, err1 := strconv.Atoi(u.Uid)
	gid, err2 := strconv.Atoi(u.Gid)
	if err1 != nil || err2 != nil {
		return -1, -1, errors.New("unexpected uid/gid for " + name)
	}
	return uid, gid, nil
}

func removeUser(name string) error {
	if _, err := user.Lookup(name); err != nil {
		return nil
	}
	if _, err := exec.LookPath("userdel"); err == nil {
		_, err = run(30*time.Second, "userdel", name)
		return err
	}
	_, err := run(30*time.Second, "deluser", name)
	if _, gerr := user.LookupGroup(name); gerr == nil {
		run(30*time.Second, "delgroup", name)
	}
	return err
}

func (s System) WriteUnit(name, content string) (bool, error) {
	path := filepath.Join(s.UnitDir, name)
	if old, err := os.ReadFile(path); err == nil && string(old) == content {
		return false, nil
	}
	return true, writeAtomic(path, []byte(content), 0o644)
}

func (s System) RemoveUnit(name string) error {
	err := os.Remove(filepath.Join(s.UnitDir, name))
	if errors.Is(err, os.ErrNotExist) {
		return nil
	}
	return err
}

func (System) Reload() error {
	_, err := run(60*time.Second, "systemctl", "daemon-reload")
	return err
}

func (System) Systemctl(action, unit string) error {
	switch action {
	case "start", "stop", "restart", "enable", "disable", "reset-failed":
	default:
		return errors.New("unsupported systemctl action")
	}
	args := []string{action, unit}
	if action == "start" || action == "stop" || action == "restart" {
		args = []string{"--no-block", action, unit} // the app polls the status afterwards
	}
	_, err := run(90*time.Second, "systemctl", args...)
	return err
}

func (System) Show(unit string) (UnitState, error) {
	out, err := run(10*time.Second, "systemctl", "show", unit, "-p", "ActiveState", "-p", "MemoryCurrent", "-p", "CPUUsageNSec", "-p", "NRestarts")
	if err != nil {
		return UnitState{}, err
	}
	return parseShow(string(out)), nil
}

func parseShow(out string) UnitState {
	var st UnitState
	for _, line := range strings.Split(out, "\n") {
		k, v, ok := strings.Cut(strings.TrimSpace(line), "=")
		if !ok {
			continue
		}
		n, err := strconv.ParseUint(v, 10, 64)
		if err != nil || n == ^uint64(0) { // systemd prints [not set] or UINT64_MAX when unknown
			n = 0
		}
		switch k {
		case "ActiveState":
			st.Active = v
		case "MemoryCurrent":
			st.Memory = n
		case "NRestarts":
			st.NRestarts = n
		case "CPUUsageNSec":
			st.CPUNSec = n
		}
	}
	return st
}

func (System) Logs(units []string, afterMicros int64, limit int) ([]LogLine, error) {
	args := []string{"-o", "json", "--no-pager", "--output-fields=MESSAGE", "-n", strconv.Itoa(limit)}
	for _, u := range units {
		args = append(args, "-u", u)
	}
	if afterMicros > 0 {
		args = append(args, "--since", "@"+strconv.FormatInt(afterMicros/1_000_000, 10))
	}
	out, err := run(15*time.Second, "journalctl", args...)
	if err != nil {
		return nil, err
	}
	return parseJournal(out, afterMicros), nil
}

// parseJournal reads `journalctl -o json`; MESSAGE may be a string or a byte array.
func parseJournal(out []byte, afterMicros int64) []LogLine {
	var lines []LogLine
	sc := bufio.NewScanner(bytes.NewReader(out))
	sc.Buffer(make([]byte, 64*1024), 4*1024*1024)
	for sc.Scan() {
		var e struct {
			Message   json.RawMessage `json:"MESSAGE"`
			Timestamp string          `json:"__REALTIME_TIMESTAMP"`
		}
		if json.Unmarshal(sc.Bytes(), &e) != nil {
			continue
		}
		ts, err := strconv.ParseInt(e.Timestamp, 10, 64)
		if err != nil || ts <= afterMicros {
			continue
		}
		var text string
		if json.Unmarshal(e.Message, &text) != nil {
			var raw []byte
			var ints []int
			if json.Unmarshal(e.Message, &ints) == nil {
				for _, i := range ints {
					raw = append(raw, byte(i))
				}
			}
			text = string(bytes.ToValidUTF8(raw, []byte("?")))
		}
		lines = append(lines, LogLine{Micros: ts, Text: text})
	}
	return lines
}

// RunBuild runs install.sh as the bot user in a transient, sandboxed unit; output goes to the journal
// under disdock-build-<id>, which the console shows next to the bot logs.
func (System) RunBuild(b Bot, s *Store) error {
	app, home := s.AppDir(b.ID), s.HomeDir(b.ID)
	_, err := run(30*time.Minute, "systemd-run", "--unit="+BuildUnit(b.ID), "--wait", "--collect", "--quiet",
		"-p", "User="+UserName(b.ID), "-p", "Group="+UserName(b.ID),
		"-p", "WorkingDirectory="+app, "-p", "Environment=HOME="+home,
		"-p", "EnvironmentFile=-"+s.EnvFile(b.ID),
		"-p", "NoNewPrivileges=yes", "-p", "ProtectSystem=strict", "-p", "ProtectHome=yes",
		"-p", "ReadWritePaths="+app+" "+home, "-p", "PrivateTmp=yes", "-p", "MemoryMax=2G",
		"/bin/sh", filepath.Join(s.BotDir(b.ID), "install.sh"))
	return err
}
