//go:build !linux

package main

import "errors"

// disdockd runs on Linux; this file only lets the tests build on a developer's Windows or macOS PC.

func newManager(cfg *Config) (Manager, func(), error) {
	return System{UnitDir: cfg.UnitDir}, func() {}, nil
}

func cmdSandboxExec(args []string) error { return errors.New("sandbox-exec only runs on Linux") }
