// disdockd is the Disdock agent: it runs on your Linux server, keeps each Discord bot in its own
// sandboxed service (systemd, or its own supervisor without systemd) and answers the Disdock app
// through an SSH tunnel (loopback only).
package main

import (
	"context"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"log"
	"net/http"
	"os"
	"os/signal"
	"strings"
	"syscall"
	"time"
)

const usage = `disdockd — Disdock agent

Usage:
  disdockd serve   [-config PATH]          run the agent (systemd or OpenRC service)
  disdockd init    [-config PATH] [-listen ADDR] [-name NAME]
                                           create the configuration and a first app access
  disdockd client add [-config PATH] [-name NAME]
                                           create another app access (prints its secret once)
  disdockd client list [-config PATH]
  disdockd metrics [-once]                 print server metrics as JSON lines (used by the app)
  disdockd template list                   bot templates and the runtimes this server is missing
  disdockd template export ID DIR          write a template to a folder
  disdockd version
`

func main() {
	if len(os.Args) < 2 {
		fmt.Fprint(os.Stderr, usage)
		os.Exit(2)
	}
	var err error
	switch os.Args[1] {
	case "serve":
		err = cmdServe(os.Args[2:])
	case "init":
		err = cmdInit(os.Args[2:])
	case "client":
		err = cmdClient(os.Args[2:])
	case "metrics":
		err = cmdMetrics(os.Args[2:])
	case "sandbox-exec": // internal: first step of every bot process under the built-in supervisor
		err = cmdSandboxExec(os.Args[2:])
	case "template":
		err = cmdTemplate(os.Args[2:])
	case "version", "--version", "-v":
		fmt.Println("disdockd", Version)
	case "help", "-h", "--help":
		fmt.Print(usage)
	default:
		fmt.Fprint(os.Stderr, usage)
		os.Exit(2)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, "disdockd:", err)
		os.Exit(1)
	}
}

func cmdServe(args []string) error {
	fs := flag.NewFlagSet("serve", flag.ExitOnError)
	path := fs.String("config", DefaultConfigPath, "configuration file")
	fs.Parse(args)
	cfg, err := LoadConfig(*path)
	if err != nil {
		return err
	}
	if len(cfg.Clients) == 0 {
		return errors.New("no app access configured: run disdockd init")
	}
	store, err := NewStore(cfg.DataDir)
	if err != nil {
		return err
	}
	sys, stopBots, err := newManager(cfg)
	if err != nil {
		return err
	}
	defer stopBots()
	agent := NewServer(cfg, store, sys)
	srv := &http.Server{
		Addr:              cfg.Listen,
		Handler:           agent.Handler(),
		ReadHeaderTimeout: 10 * time.Second,
		ReadTimeout:       10 * time.Minute, // file uploads through a slow tunnel
		IdleTimeout:       2 * time.Minute,
		MaxHeaderBytes:    64 << 10,
	}
	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGINT, syscall.SIGTERM)
	defer stop()
	go func() {
		<-ctx.Done()
		shutdown, cancel := context.WithTimeout(context.Background(), 10*time.Second)
		defer cancel()
		srv.Shutdown(shutdown)
	}()
	go agent.Poll(ctx, 20*time.Second) // GitHub branches followed by bots
	log.Printf("disdockd %s listening on %s (data in %s)", Version, cfg.Listen, cfg.DataDir)
	if err := srv.ListenAndServe(); !errors.Is(err, http.ErrServerClosed) {
		return err
	}
	return nil
}

func printClient(c Client, secret string) {
	// Machine-readable lines: the Disdock setup guide reads them over SSH.
	fmt.Printf("DISDOCK_CLIENT_ID=%s\nDISDOCK_CLIENT_SECRET=%s\n", c.ID, secret)
	fmt.Fprintln(os.Stderr, "Keep this secret: it is shown only once. Paste both values in Disdock → Settings.")
}

func cmdInit(args []string) error {
	fs := flag.NewFlagSet("init", flag.ExitOnError)
	path := fs.String("config", DefaultConfigPath, "configuration file")
	listen := fs.String("listen", DefaultListen, "loopback address to listen on")
	name := fs.String("name", "Disdock app", "label of the first app access")
	fs.Parse(args)
	if _, err := os.Stat(*path); err == nil {
		return fmt.Errorf("%s already exists: use \"disdockd client add\" for a new access", *path)
	}
	cfg := DefaultConfig()
	cfg.Listen = *listen
	client, secret, err := cfg.AddClient(*name)
	if err != nil {
		return err
	}
	if err := cfg.Save(*path); err != nil {
		return err
	}
	if _, err := NewStore(cfg.DataDir); err != nil {
		return err
	}
	printClient(client, secret)
	return nil
}

func cmdClient(args []string) error {
	if len(args) == 0 {
		return errors.New("expected: client add | client list")
	}
	fs := flag.NewFlagSet("client", flag.ExitOnError)
	path := fs.String("config", DefaultConfigPath, "configuration file")
	name := fs.String("name", "Disdock app", "label of the access")
	fs.Parse(args[1:])
	cfg, err := LoadConfig(*path)
	if err != nil {
		return err
	}
	switch args[0] {
	case "add":
		client, secret, err := cfg.AddClient(*name)
		if err != nil {
			return err
		}
		if err := cfg.Save(*path); err != nil {
			return err
		}
		printClient(client, secret)
		fmt.Fprintln(os.Stderr, "Restart the agent to use it: systemctl restart disdockd (or rc-service disdockd restart)")
	case "list":
		for _, c := range cfg.Clients {
			fmt.Printf("%s\t%s\n", c.ID, c.Name)
		}
	default:
		return errors.New("expected: client add | client list")
	}
	return nil
}

func cmdTemplate(args []string) error {
	switch {
	case len(args) == 1 && args[0] == "list":
		list, err := Templates()
		if err != nil {
			return err
		}
		for _, t := range list {
			st := t.Status()
			state := "ready"
			if !st.Available {
				state = "missing " + strings.Join(st.Missing, ", ") + " — " + t.Hint
			}
			fmt.Printf("%-11s %-11s %s\n", t.ID, t.Name, state)
		}
		return nil
	case len(args) == 3 && args[0] == "export":
		return ExportTemplate(args[1], args[2])
	}
	return errors.New("expected: template list | template export ID DIR")
}

func cmdMetrics(args []string) error {
	fs := flag.NewFlagSet("metrics", flag.ExitOnError)
	once := fs.Bool("once", false, "print one sample and exit")
	fs.Parse(args)
	s := NewSampler()
	enc := json.NewEncoder(os.Stdout)
	if *once {
		s.Sample()
		time.Sleep(time.Second)
		return enc.Encode(s.Sample())
	}
	for {
		if err := enc.Encode(s.Sample()); err != nil {
			return err // the SSH session closed
		}
		time.Sleep(3 * time.Second)
	}
}
