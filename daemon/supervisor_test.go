package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestParseUnitReadsGeneratedUnit(t *testing.T) {
	store := &Store{dir: "/var/lib/disdock"}
	cfg := DefaultConfig()
	b := Bot{ID: "abcd1234", Name: "My bot"}
	spec, err := parseUnit(UnitFile(b, store, cfg))
	if err != nil {
		t.Fatal(err)
	}
	if spec.User != "dd-abcd1234" || spec.WorkDir != filepath.Join("/var/lib/disdock", "bots", "abcd1234", "app") {
		t.Fatalf("user/workdir: %+v", spec)
	}
	if spec.MemoryMax != "512M" || spec.CPUQuota != "100%" || spec.RestartSec != 5*time.Second {
		t.Fatalf("limits: %+v", spec)
	}
	if got := spec.Command(); len(got) != 2 || got[0] != "/bin/sh" || !strings.HasSuffix(got[1], "start.sh") {
		t.Fatalf("command: %v", got)
	}
	if spec.EnvFile != store.EnvFile(b.ID) {
		t.Fatalf("env file: %q", spec.EnvFile)
	}
	var home bool
	for _, e := range spec.Env {
		home = home || strings.HasPrefix(e, "HOME=")
	}
	if !home {
		t.Fatalf("HOME missing: %v", spec.Env)
	}
	if _, err := parseUnit("[Service]\nUser=x\n"); err == nil {
		t.Fatal("incomplete unit accepted")
	}
}

func TestParseEnvFileRoundTrip(t *testing.T) {
	vars := map[string]Variable{
		"DISCORD_TOKEN": {Value: `a"b\c`},
		"MULTI":         {Value: "line1\nline2"},
		"PREFIX":        {Value: "!"},
		"COUNT":         {Value: float64(3)},
		"ON":            {Value: true},
	}
	env := parseEnvFile([]byte(EnvironmentFile(vars)))
	want := map[string]string{"DISCORD_TOKEN": `a"b\c`, "MULTI": "line1\nline2", "PREFIX": "!", "COUNT": "3", "ON": "true"}
	got := map[string]string{}
	for _, e := range env {
		k, v, _ := strings.Cut(e, "=")
		got[k] = v
	}
	for k, v := range want {
		if got[k] != v {
			t.Errorf("%s = %q, want %q", k, got[k], v)
		}
	}
	if len(got) != len(want) {
		t.Errorf("extra variables: %v", got)
	}
	plain := parseEnvFile([]byte("# comment\nA=1\n  B = two \nbad line\n1X=no\nC=\"unterminated\n"))
	if strings.Join(plain, "|") != "A=1|B=two" {
		t.Errorf("plain values: %v", plain)
	}
}

func TestLimitConversions(t *testing.T) {
	if n, err := memoryBytes("512M"); err != nil || n != 512<<20 {
		t.Fatal(n, err)
	}
	if n, err := memoryBytes("2G"); err != nil || n != 2<<30 {
		t.Fatal(n, err)
	}
	if _, err := memoryBytes("12X"); err == nil {
		t.Fatal("bad memory accepted")
	}
	for in, want := range map[string]string{"100%": "100000 100000", "250%": "250000 100000", "0%": "max 100000"} {
		if got, err := cpuMax(in); err != nil || got != want {
			t.Errorf("cpuMax(%s) = %q %v", in, got, err)
		}
	}
	if _, err := cpuMax("abc"); err == nil {
		t.Fatal("bad quota accepted")
	}
}

func TestLogBook(t *testing.T) {
	dir := t.TempDir()
	book := newLogBook(dir, "disdock-bot-x.service")
	w := &lineWriter{book: book}
	w.Write([]byte("hello\nwor"))
	w.Write([]byte("ld\r\npartial"))
	w.Flush()
	lines := book.Read(0, 0)
	if len(lines) != 3 || lines[0].Text != "hello" || lines[1].Text != "world" || lines[2].Text != "partial" {
		t.Fatalf("lines: %+v", lines)
	}
	if !(lines[0].Micros < lines[1].Micros && lines[1].Micros < lines[2].Micros) {
		t.Fatal("timestamps must strictly increase")
	}
	if got := book.Read(lines[1].Micros, 0); len(got) != 1 || got[0].Text != "partial" {
		t.Fatalf("cursor: %+v", got)
	}
	if got := book.Read(0, 2); len(got) != 2 || got[0].Text != "world" {
		t.Fatalf("limit keeps the newest: %+v", got)
	}
	// Rotation keeps the previous file readable.
	book.maxSize = 10
	book.Add("after rotation")
	if _, err := os.Stat(book.path + ".1"); err != nil {
		t.Fatal("no rotated file")
	}
	if got := book.Read(0, 0); len(got) != 4 || got[3].Text != "after rotation" {
		t.Fatalf("after rotation: %+v", got)
	}
	other := newLogBook(dir, "disdock-build-x.service")
	other.Add("build")
	merged := mergeLogs([][]LogLine{book.Read(0, 0), other.Read(0, 0)}, 0)
	if merged[len(merged)-1].Text != "build" {
		t.Fatalf("merge order: %+v", merged)
	}
}

func TestRestartPolicy(t *testing.T) {
	var p restartPolicy
	now := time.Now()
	for i := 0; i < 9; i++ {
		if p.Fail(now.Add(time.Duration(i) * time.Second)) {
			t.Fatalf("gave up after %d failures", i+1)
		}
	}
	if !p.Fail(now.Add(10 * time.Second)) {
		t.Fatal("10 failures in 5 minutes must give up")
	}
	p.Reset()
	for i := 0; i < 20; i++ { // one failure every minute never gives up
		if p.Fail(now.Add(time.Duration(i) * time.Minute)) {
			t.Fatal("spread failures gave up")
		}
	}
}

func TestConfigSupervisorChoice(t *testing.T) {
	c := DefaultConfig()
	for _, v := range []string{"", "auto", "systemd", "builtin"} {
		c.Supervisor = v
		if err := c.Validate(); err != nil {
			t.Errorf("%q refused: %v", v, err)
		}
	}
	c.Supervisor = "runit"
	if c.Validate() == nil {
		t.Error("unknown supervisor accepted")
	}
}
