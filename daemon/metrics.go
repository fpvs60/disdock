package main

import (
	"os"
	"path/filepath"
	"runtime"
	"sort"
	"strconv"
	"strings"
	"time"
)

// Sampler reads /proc and produces the "schema 1" JSON that the app's server monitor understands
// (same fields as the former Python collector).
type Sampler struct {
	Proc     string
	Disk     func(path string) (total, free, avail uint64, ok bool)
	Now      func() time.Time
	PageSize int
	prev     *sample
}

type sample struct {
	time        time.Time
	total, idle uint64
	rx, tx      uint64
	ticks       map[[2]uint64]uint64
}

type Process struct {
	PID    int      `json:"pid"`
	Name   string   `json:"name"`
	State  string   `json:"state"`
	UID    *string  `json:"uid"`
	CPU    *float64 `json:"cpu"`
	Memory uint64   `json:"memory"`
}

func NewSampler() *Sampler {
	return &Sampler{Proc: "/proc", Disk: diskUsage, Now: time.Now, PageSize: os.Getpagesize()}
}

func (s *Sampler) read(name string) string {
	b, _ := os.ReadFile(filepath.Join(s.Proc, name))
	return string(b)
}

func (s *Sampler) Sample() map[string]any {
	now := s.Now()
	cur := &sample{time: now, ticks: map[[2]uint64]uint64{}}
	if lines := strings.SplitN(s.read("stat"), "\n", 2); len(lines) > 0 {
		f := strings.Fields(lines[0])
		for i := 1; i < len(f) && i <= 8; i++ {
			v, _ := strconv.ParseUint(f[i], 10, 64)
			cur.total += v
			if i == 4 || i == 5 { // idle + iowait
				cur.idle += v
			}
		}
	}
	mem := map[string]uint64{}
	for _, line := range strings.Split(s.read("meminfo"), "\n") {
		k, v, ok := strings.Cut(line, ":")
		if !ok {
			continue
		}
		if f := strings.Fields(v); len(f) > 0 {
			n, _ := strconv.ParseUint(f[0], 10, 64)
			mem[k] = n * 1024
		}
	}
	for i, line := range strings.Split(s.read("net/dev"), "\n") {
		name, fields, ok := strings.Cut(line, ":")
		if i < 2 || !ok || strings.TrimSpace(name) == "lo" {
			continue
		}
		f := strings.Fields(fields)
		if len(f) >= 9 {
			rx, _ := strconv.ParseUint(f[0], 10, 64)
			tx, _ := strconv.ParseUint(f[8], 10, 64)
			cur.rx += rx
			cur.tx += tx
		}
	}
	prev := s.prev
	var delta uint64
	var elapsed float64
	if prev != nil {
		if cur.total > prev.total {
			delta = cur.total - prev.total
		}
		elapsed = now.Sub(prev.time).Seconds()
	}
	processes, inaccessible := []Process{}, 0
	entries, _ := os.ReadDir(s.Proc)
	for _, e := range entries {
		pid, err := strconv.Atoi(e.Name())
		if err != nil {
			continue
		}
		raw := s.read(filepath.Join(e.Name(), "stat"))
		open, close := strings.IndexByte(raw, '('), strings.LastIndexByte(raw, ')')
		if open < 0 || close < open || close+2 > len(raw) {
			inaccessible++
			continue
		}
		f := strings.Fields(raw[close+2:])
		if len(f) < 22 {
			inaccessible++
			continue
		}
		utime, _ := strconv.ParseUint(f[11], 10, 64)
		stime, _ := strconv.ParseUint(f[12], 10, 64)
		start, _ := strconv.ParseUint(f[19], 10, 64)
		rss, _ := strconv.ParseInt(f[21], 10, 64)
		name := raw[open+1 : close]
		if len(name) > 128 {
			name = name[:128]
		}
		used := utime + stime
		key := [2]uint64{uint64(pid), start}
		cur.ticks[key] = used
		p := Process{PID: pid, Name: name, State: f[0], Memory: uint64(max(rss, 0)) * uint64(s.PageSize)}
		if prev != nil && delta > 0 {
			if old, ok := prev.ticks[key]; ok && used >= old {
				c := min(100, 100*float64(used-old)/float64(delta))
				p.CPU = &c
			}
		}
		for _, line := range strings.Split(s.read(filepath.Join(e.Name(), "status")), "\n") {
			if strings.HasPrefix(line, "Uid:") {
				if f := strings.Fields(line); len(f) > 1 {
					uid := f[1]
					p.UID = &uid
				}
				break
			}
		}
		processes = append(processes, p)
	}
	count := len(processes)
	sort.Slice(processes, func(i, j int) bool {
		ci, cj := 0.0, 0.0
		if processes[i].CPU != nil {
			ci = *processes[i].CPU
		}
		if processes[j].CPU != nil {
			cj = *processes[j].CPU
		}
		if ci != cj {
			return ci > cj
		}
		return processes[i].Memory > processes[j].Memory
	})
	if len(processes) > 500 {
		processes = processes[:500]
	}
	available, ok := mem["MemAvailable"]
	if !ok {
		available = mem["MemFree"]
	}
	host, _ := os.Hostname()
	if len(host) > 128 {
		host = host[:128]
	}
	uptime := 0.0
	if f := strings.Fields(s.read("uptime")); len(f) > 0 {
		uptime, _ = strconv.ParseFloat(f[0], 64)
	}
	out := map[string]any{
		"schema": 1, "time": float64(now.UnixNano()) / 1e9, "host": host, "cores": runtime.NumCPU(),
		"cpu": nil, "memory_total": mem["MemTotal"], "memory_available": available,
		"memory_used": sub(mem["MemTotal"], available), "swap_total": mem["SwapTotal"],
		"swap_used": sub(mem["SwapTotal"], mem["SwapFree"]), "network_receive": nil, "network_send": nil,
		"uptime": uptime, "process_count": count, "inaccessible": inaccessible, "processes": processes,
	}
	if prev != nil && delta > 0 {
		out["cpu"] = max(0, min(100, 100*(1-float64(sub(cur.idle, prev.idle))/float64(delta))))
	}
	if prev != nil && elapsed > 0 {
		out["network_receive"] = float64(sub(cur.rx, prev.rx)) / elapsed
		out["network_send"] = float64(sub(cur.tx, prev.tx)) / elapsed
	}
	if s.Disk != nil {
		if total, free, avail, ok := s.Disk("/"); ok {
			out["disk_total"], out["disk_available"], out["disk_used"] = total, avail, sub(total, free)
		}
	}
	s.prev = cur
	return out
}

func sub(a, b uint64) uint64 {
	if a > b {
		return a - b
	}
	return 0
}
