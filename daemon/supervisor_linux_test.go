package main

import (
	"os"
	"os/exec"
	"os/user"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

// TestSupervisorRealProcesses drives the built-in supervisor with real processes. It needs root
// (bot users, setuid) and runs in the Alpine CI job; elsewhere it is skipped.
func TestSupervisorRealProcesses(t *testing.T) {
	if os.Geteuid() != 0 {
		t.Skip("needs root")
	}
	// The supervisor re-executes its own binary as "sandbox-exec": build disdockd for it.
	bin := filepath.Join(t.TempDir(), "disdockd")
	if out, err := exec.Command("go", "build", "-o", bin, ".").CombinedOutput(); err != nil {
		t.Fatalf("build: %v %s", err, out)
	}
	data, err := os.MkdirTemp("/var/tmp", "disdock-sup-") // traversable by the bot users, unlike t.TempDir
	if err != nil {
		t.Fatal(err)
	}
	defer os.RemoveAll(data)
	os.Chmod(data, 0o711)
	store, err := NewStore(data)
	if err != nil {
		t.Fatal(err)
	}
	sup, err := NewSupervisor(data)
	if err != nil {
		t.Fatal(err)
	}
	sup.self = bin
	defer sup.StopAll()

	b := Bot{Name: "Supervised", Runtime: "custom", Start: "echo started as $(id -un) token=$DISCORD_TOKEN; sleep 300"}
	b, err = store.Create(b)
	if err != nil {
		t.Fatal(err)
	}
	uid, gid, err := sup.EnsureUser(UserName(b.ID), store.HomeDir(b.ID))
	if err != nil {
		t.Fatal(err)
	}
	defer sup.RemoveUser(UserName(b.ID))
	b.UID, b.GID = uid, gid
	if err := store.Save(b); err != nil {
		t.Fatal(err)
	}
	if err := chownTree(b, store); err != nil {
		t.Fatal(err)
	}
	store.SetVariables(b.ID, map[string]any{"DISCORD_TOKEN": "sup-token"})
	unit := UnitName(b.ID)
	cfg := DefaultConfig()
	if _, err := sup.WriteUnit(unit, UnitFile(b, store, cfg)); err != nil {
		t.Fatal(err)
	}

	logs := func() string {
		lines, _ := sup.Logs([]string{unit}, 0, 0)
		var sb strings.Builder
		for _, l := range lines {
			sb.WriteString(l.Text + "\n")
		}
		return sb.String()
	}
	waitFor := func(what string, ok func() bool) {
		t.Helper()
		for i := 0; i < 100; i++ {
			if ok() {
				return
			}
			time.Sleep(100 * time.Millisecond)
		}
		t.Fatalf("timeout waiting for %s; logs:\n%s", what, logs())
	}

	if err := sup.Systemctl("start", unit); err != nil {
		t.Fatal(err)
	}
	waitFor("start line", func() bool { return strings.Contains(logs(), "started as "+UserName(b.ID)+" token=sup-token") })
	st, _ := sup.Show(unit)
	if st.Active != "active" || st.Memory == 0 {
		t.Fatalf("state after start: %+v", st)
	}
	usr, _ := user.Lookup(UserName(b.ID))
	sup.mu.Lock()
	pid := sup.units[unit].pid
	sup.mu.Unlock()
	if procUID(pid) != usr.Uid {
		t.Fatalf("bot runs as uid %s, want %s", procUID(pid), usr.Uid)
	}

	// Stop is synchronous and the bot does not come back.
	sup.Systemctl("stop", unit)
	if st, _ := sup.Show(unit); st.Active != "inactive" {
		t.Fatalf("after stop: %+v", st)
	}
	time.Sleep(300 * time.Millisecond)
	if procUID(pid) != "" {
		t.Fatal("bot process still alive after stop")
	}

	// A crashing bot is restarted, counted, then given up.
	b.Start = "echo crash; exit 3"
	store.Save(b)
	spec := UnitFile(b, store, cfg)
	sup.WriteUnit(unit, strings.Replace(spec, "RestartSec=5", "RestartSec=0", 1))
	sup.Systemctl("start", unit)
	waitFor("restart", func() bool { st, _ := sup.Show(unit); return st.NRestarts > 0 })
	waitFor("give up", func() bool { st, _ := sup.Show(unit); return st.Active == "failed" })
	if !strings.Contains(logs(), "too many failures") {
		t.Fatalf("no give-up line:\n%s", logs())
	}
	sup.Systemctl("reset-failed", unit)
	if st, _ := sup.Show(unit); st.Active != "inactive" {
		t.Fatalf("after reset-failed: %+v", st)
	}

	// Enabled units start again with a new supervisor (agent restart or reboot).
	b.Start = "echo back; sleep 300"
	store.Save(b)
	sup.WriteUnit(unit, UnitFile(b, store, cfg))
	sup.Systemctl("enable", unit)
	sup.Systemctl("start", unit)
	waitFor("running", func() bool { st, _ := sup.Show(unit); return st.Active == "active" })
	sup.mu.Lock()
	oldPid := sup.units[unit].pid
	sup.mu.Unlock()
	// Simulate an agent killed without cleanup: a new supervisor kills the leftover, then restarts it.
	again, err := NewSupervisor(data)
	if err != nil {
		t.Fatal(err)
	}
	again.self = bin
	time.Sleep(300 * time.Millisecond)
	if procUID(oldPid) != "" {
		t.Fatal("leftover bot from the previous agent still running")
	}
	again.StartEnabled()
	defer again.StopAll()
	waitFor("restarted by the new agent", func() bool { st, _ := again.Show(unit); return st.Active == "active" })

	// The install command runs as the bot user too.
	b.Install = "id -un > who.txt"
	store.Save(b)
	if err := again.RunBuild(b, store); err != nil {
		t.Fatal(err)
	}
	who, _ := os.ReadFile(filepath.Join(store.AppDir(b.ID), "who.txt"))
	if strings.TrimSpace(string(who)) != UserName(b.ID) {
		t.Fatalf("install ran as %q", who)
	}
	if err := again.RemoveUnit(unit); err != nil {
		t.Fatal(err)
	}
}
