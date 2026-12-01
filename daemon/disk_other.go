//go:build !linux

package main

// disdockd only runs on Linux; this stub lets the tests build on Windows and macOS.
func diskUsage(path string) (total, free, avail uint64, ok bool) { return 0, 0, 0, false }
