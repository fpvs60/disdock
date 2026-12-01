package main

import "syscall"

func diskUsage(path string) (total, free, avail uint64, ok bool) {
	var st syscall.Statfs_t
	if syscall.Statfs(path, &st) != nil {
		return 0, 0, 0, false
	}
	bs := uint64(st.Frsize)
	return st.Blocks * bs, st.Bfree * bs, st.Bavail * bs, true
}
