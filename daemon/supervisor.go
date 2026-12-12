package main

import (
	"bufio"
	"bytes"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
)

// Built-in supervisor: on Linux servers without systemd (Alpine with OpenRC, containers…), disdockd
// starts, watches and restarts the bots itself. It reads the same unit files the systemd backend
// writes, so the API does not know which one runs.

// unitSpec is the part of a bot unit file the built-in supervisor uses.
type unitSpec struct {
	User, WorkDir, ExecStart, EnvFile string
	Env                               []string
	MemoryMax, CPUQuota               string
	RestartSec                        time.Duration
}

func parseUnit(content string) (unitSpec, error) {
	spec := unitSpec{RestartSec: 5 * time.Second}
	for _, raw := range strings.Split(content, "\n") {
		line := strings.TrimSpace(raw)
		if line == "" || line[0] == '#' || line[0] == ';' || line[0] == '[' {
			continue
		}
		k, v, ok := strings.Cut(line, "=")
		if !ok {
			continue
		}
		switch k {
		case "User":
			spec.User = v
		case "WorkingDirectory":
			spec.WorkDir = v
		case "Environment":
			spec.Env = append(spec.Env, v)
		case "EnvironmentFile":
			spec.EnvFile = strings.TrimPrefix(v, "-")
		case "ExecStart":
			spec.ExecStart = v
		case "MemoryMax":
			spec.MemoryMax = v
		case "CPUQuota":
			spec.CPUQuota = v
		case "RestartSec":
			if n, err := strconv.Atoi(v); err == nil && n >= 0 && n <= 3600 {
				spec.RestartSec = time.Duration(n) * time.Second
			}
		}
	}
	if spec.User == "" || spec.WorkDir == "" || spec.ExecStart == "" {
		return spec, errors.New("unit file without User, WorkingDirectory or ExecStart")
	}
	return spec, nil
}

// Command splits ExecStart ("/bin/sh /var/lib/disdock/bots/<id>/start.sh"): disdockd writes it
// without quotes or spaces inside arguments.
func (u unitSpec) Command() []string { return strings.Fields(u.ExecStart) }

// parseEnvFile reads the systemd EnvironmentFile syntax disdockd writes (KEY="value" with \" and \\),
// plus unquoted values. A quoted value may span several lines.
func parseEnvFile(data []byte) []string {
	var env []string
	s := string(data)
	for len(s) > 0 {
		line, rest, _ := strings.Cut(s, "\n")
		trimmed := strings.TrimSpace(line)
		if trimmed == "" || trimmed[0] == '#' || trimmed[0] == ';' {
			s = rest
			continue
		}
		k, v, ok := strings.Cut(strings.TrimLeft(s, " \t"), "=")
		if !ok || !varNamePattern.MatchString(strings.TrimSpace(k)) {
			s = rest
			continue
		}
		k = strings.TrimSpace(k)
		if strings.HasPrefix(v, `"`) {
			var b strings.Builder
			i, closed := 1, false
			for ; i < len(v); i++ {
				c := v[i]
				if c == '\\' && i+1 < len(v) {
					i++
					b.WriteByte(v[i])
					continue
				}
				if c == '"' {
					closed = true
					break
				}
				b.WriteByte(c)
			}
			if !closed { // unterminated quote: ignore the rest of the file
				break
			}
			env = append(env, k+"="+b.String())
			_, s, _ = strings.Cut(v[i+1:], "\n")
			continue
		}
		value, _, _ := strings.Cut(v, "\n")
		env = append(env, k+"="+strings.TrimSpace(value))
		s = rest
	}
	return env
}

// memoryBytes converts "512M" (the config syntax) to bytes for cgroup memory.max.
func memoryBytes(v string) (int64, error) {
	if !memoryPattern.MatchString(v) {
		return 0, fmt.Errorf("invalid memory limit %q", v)
	}
	n, _ := strconv.ParseInt(v[:len(v)-1], 10, 64)
	switch v[len(v)-1] {
	case 'K':
		n <<= 10
	case 'M':
		n <<= 20
	case 'G':
		n <<= 30
	}
	return n, nil
}

// cpuMax converts "150%" to cgroup cpu.max ("150000 100000": quota and period in microseconds).
func cpuMax(v string) (string, error) {
	if !quotaPattern.MatchString(v) {
		return "", fmt.Errorf("invalid CPU quota %q", v)
	}
	n, _ := strconv.Atoi(strings.TrimSuffix(v, "%"))
	if n <= 0 {
		return "max 100000", nil
	}
	return strconv.Itoa(n*1000) + " 100000", nil
}

// logBook keeps the output of one unit in <dir>/<unit>.log, one "micros<TAB>text" line per entry,
// with one rotated file (.1) so the console always has recent history.
type logBook struct {
	mu      sync.Mutex
	path    string
	maxSize int64
	last    int64
}

func newLogBook(dir, unit string) *logBook {
	return &logBook{path: filepath.Join(dir, unit+".log"), maxSize: 4 << 20}
}

func (l *logBook) Add(text string) {
	l.mu.Lock()
	defer l.mu.Unlock()
	now := time.Now().UnixMicro()
	if now <= l.last { // strictly increasing: the app uses the last time as its cursor
		now = l.last + 1
	}
	l.last = now
	if info, err := os.Stat(l.path); err == nil && info.Size() > l.maxSize {
		os.Rename(l.path, l.path+".1")
	}
	f, err := os.OpenFile(l.path, os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o600)
	if err != nil {
		return
	}
	text = strings.ToValidUTF8(strings.TrimRight(text, "\r\n"), "?")
	text = strings.ReplaceAll(text, "\n", " ")
	fmt.Fprintf(f, "%d\t%s\n", now, text)
	f.Close()
}

// Read returns lines newer than afterMicros, oldest first, at most limit (the most recent ones).
func (l *logBook) Read(afterMicros int64, limit int) []LogLine {
	l.mu.Lock()
	defer l.mu.Unlock()
	var lines []LogLine
	for _, p := range []string{l.path + ".1", l.path} {
		data, err := os.ReadFile(p)
		if err != nil {
			continue
		}
		sc := bufio.NewScanner(bytes.NewReader(data))
		sc.Buffer(make([]byte, 64*1024), 4*1024*1024)
		for sc.Scan() {
			ts, text, ok := strings.Cut(sc.Text(), "\t")
			if !ok {
				continue
			}
			n, err := strconv.ParseInt(ts, 10, 64)
			if err != nil || n <= afterMicros {
				continue
			}
			lines = append(lines, LogLine{Micros: n, Text: text})
		}
	}
	if limit > 0 && len(lines) > limit {
		lines = lines[len(lines)-limit:]
	}
	return lines
}

// mergeLogs combines several units (bot and its install) in time order.
func mergeLogs(groups [][]LogLine, limit int) []LogLine {
	var all []LogLine
	for _, g := range groups {
		all = append(all, g...)
	}
	sort.SliceStable(all, func(i, j int) bool { return all[i].Micros < all[j].Micros })
	if limit > 0 && len(all) > limit {
		all = all[len(all)-limit:]
	}
	return all
}

// lineWriter turns a process output stream into log lines.
type lineWriter struct {
	book *logBook
	buf  []byte
}

func (w *lineWriter) Write(p []byte) (int, error) {
	w.buf = append(w.buf, p...)
	for {
		i := bytes.IndexByte(w.buf, '\n')
		if i < 0 {
			break
		}
		w.book.Add(string(w.buf[:i]))
		w.buf = w.buf[i+1:]
	}
	if len(w.buf) > 64*1024 { // a very long line without newline
		w.book.Add(string(w.buf))
		w.buf = nil
	}
	return len(p), nil
}

func (w *lineWriter) Flush() {
	if len(w.buf) > 0 {
		w.book.Add(string(w.buf))
		w.buf = nil
	}
}

// restartPolicy mirrors the bot units: restart on failure, give up after 10 failures in 5 minutes.
type restartPolicy struct {
	failures []time.Time
}

func (p *restartPolicy) Fail(now time.Time) (giveUp bool) {
	keep := p.failures[:0]
	for _, t := range p.failures {
		if now.Sub(t) < 5*time.Minute {
			keep = append(keep, t)
		}
	}
	p.failures = append(keep, now)
	return len(p.failures) >= 10
}

func (p *restartPolicy) Reset() { p.failures = nil }
