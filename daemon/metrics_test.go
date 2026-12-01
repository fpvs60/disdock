package main

import (
	"encoding/json"
	"os"
	"path/filepath"
	"testing"
	"time"
)

func writeProc(t *testing.T, dir string, files map[string]string) {
	t.Helper()
	for name, content := range files {
		p := filepath.Join(dir, filepath.FromSlash(name))
		os.MkdirAll(filepath.Dir(p), 0o755)
		if err := os.WriteFile(p, []byte(content), 0o644); err != nil {
			t.Fatal(err)
		}
	}
}

func TestSampler(t *testing.T) {
	dir := t.TempDir()
	stat := func(user, idle int) string {
		return "cpu  " + itoa(user) + " 0 0 " + itoa(idle) + " 0 0 0 0 0 0\ncpu0 1 2 3\n"
	}
	proc := func(utime int) string {
		return "42 (node index.js) S 1 42 42 0 -1 4194560 100 0 0 0 " + itoa(utime) + " 0 0 0 20 0 1 0 5000 1000000 2560 0 0"
	}
	writeProc(t, dir, map[string]string{
		"stat":      stat(100, 900),
		"meminfo":   "MemTotal:        2048 kB\nMemFree:          512 kB\nMemAvailable:    1024 kB\nSwapTotal: 100 kB\nSwapFree: 40 kB\n",
		"net/dev":   "Inter-|\n face |\n    lo: 999 0 0 0 0 0 0 0 999 0 0 0 0 0 0 0\n  eth0: 1000 0 0 0 0 0 0 0 2000 0 0 0 0 0 0 0\n",
		"uptime":    "1234.5 100.0\n",
		"42/stat":   proc(10),
		"42/status": "Name:\tnode\nUid:\t998\t998\t998\t998\n",
		"self/stat": "not a pid",
	})
	now := time.Unix(1000, 0)
	s := &Sampler{Proc: dir, Now: func() time.Time { return now }, PageSize: 4096,
		Disk: func(string) (uint64, uint64, uint64, bool) { return 100, 40, 30, true }}
	first := s.Sample()
	if first["cpu"] != nil || first["network_receive"] != nil {
		t.Fatalf("first sample must not invent rates: %v", first)
	}
	writeProc(t, dir, map[string]string{
		"stat":    stat(150, 950),
		"net/dev": "Inter-|\n face |\n  eth0: 4000 0 0 0 0 0 0 0 2600 0 0 0 0 0 0 0\n",
		"42/stat": proc(35),
	})
	now = now.Add(2 * time.Second)
	out := s.Sample()
	if out["cpu"].(float64) != 50 {
		t.Fatalf("cpu %v", out["cpu"])
	}
	if out["memory_total"].(uint64) != 2048*1024 || out["memory_used"].(uint64) != 1024*1024 || out["swap_used"].(uint64) != 60*1024 {
		t.Fatalf("memory %v", out)
	}
	if out["network_receive"].(float64) != 1500 || out["network_send"].(float64) != 300 {
		t.Fatalf("network %v %v", out["network_receive"], out["network_send"])
	}
	if out["disk_used"].(uint64) != 60 || out["disk_available"].(uint64) != 30 {
		t.Fatalf("disk %v", out)
	}
	procs := out["processes"].([]Process)
	if len(procs) != 1 || procs[0].Name != "node index.js" || *procs[0].CPU != 25 || procs[0].Memory != 2560*4096 || *procs[0].UID != "998" {
		t.Fatalf("processes %+v", procs)
	}
	// The JSON keeps the schema the app validates.
	raw, _ := json.Marshal(out)
	var back map[string]any
	json.Unmarshal(raw, &back)
	for _, k := range []string{"schema", "time", "cores", "memory_total", "memory_used", "processes", "uptime"} {
		if back[k] == nil {
			t.Fatalf("missing %s in %s", k, raw)
		}
	}
}

func itoa(i int) string { b, _ := json.Marshal(i); return string(b) }
