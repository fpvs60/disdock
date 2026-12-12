package main

import (
	"crypto/rand"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path"
	"path/filepath"
	"regexp"
)

// Config lives in /etc/disdock/disdockd.json (root only, 0600).
type Config struct {
	Listen    string `json:"listen"`     // always a loopback address: the app reaches it through an SSH tunnel
	DataDir   string `json:"data_dir"`   // bots, variables and files
	UnitDir   string `json:"unit_dir"`   // where bot units are written
	MemoryMax string `json:"memory_max"` // default systemd MemoryMax for each bot
	CPUQuota  string `json:"cpu_quota"`  // default systemd CPUQuota for each bot
	// Supervisor: "" or "auto" (systemd when it runs the server, else built in), "systemd" or "builtin".
	Supervisor string   `json:"supervisor,omitempty"`
	Clients    []Client `json:"clients"`
}

// Client is an OAuth2 client-credentials pair. Only the SHA-256 of the secret is stored.
type Client struct {
	ID           string `json:"id"`
	Name         string `json:"name"`
	SecretSHA256 string `json:"secret_sha256"`
}

const (
	DefaultConfigPath = "/etc/disdock/disdockd.json"
	DefaultListen     = "127.0.0.1:7745"
)

var (
	quotaPattern  = regexp.MustCompile(`^[0-9]{1,4}%$`)
	memoryPattern = regexp.MustCompile(`^[0-9]{1,6}[KMG]$`)
)

func DefaultConfig() *Config {
	return &Config{Listen: DefaultListen, DataDir: "/var/lib/disdock", UnitDir: "/etc/systemd/system", MemoryMax: "512M", CPUQuota: "100%"}
}

func LoadConfig(path string) (*Config, error) {
	raw, err := os.ReadFile(path)
	if err != nil {
		return nil, err
	}
	c := DefaultConfig()
	if err := json.Unmarshal(raw, c); err != nil {
		return nil, fmt.Errorf("config %s: %w", path, err)
	}
	return c, c.Validate()
}

func (c *Config) Validate() error {
	if !isLoopback(c.Listen) {
		return errors.New("listen must be a loopback address such as 127.0.0.1:7745 (Disdock connects through SSH)")
	}
	if !absolute(c.DataDir) || !absolute(c.UnitDir) {
		return errors.New("data_dir and unit_dir must be absolute paths")
	}
	switch c.Supervisor {
	case "", "auto", "systemd", "builtin":
	default:
		return errors.New("supervisor must be auto, systemd or builtin")
	}
	if !memoryPattern.MatchString(c.MemoryMax) || !quotaPattern.MatchString(c.CPUQuota) {
		return errors.New("memory_max must look like 512M and cpu_quota like 100%")
	}
	return nil
}

func (c *Config) Save(path string) error {
	if err := c.Validate(); err != nil {
		return err
	}
	raw, err := json.MarshalIndent(c, "", "  ")
	if err != nil {
		return err
	}
	if err := os.MkdirAll(filepath.Dir(path), 0o700); err != nil {
		return err
	}
	return writeAtomic(path, append(raw, '\n'), 0o600)
}

// AddClient creates a new client and returns its secret, which is never stored in clear.
func (c *Config) AddClient(name string) (Client, string, error) {
	id, err := randomHex(12)
	if err != nil {
		return Client{}, "", err
	}
	secret, err := randomHex(32)
	if err != nil {
		return Client{}, "", err
	}
	client := Client{ID: "dd_" + id, Name: name, SecretSHA256: hashSecret(secret)}
	c.Clients = append(c.Clients, client)
	return client, secret, nil
}

func hashSecret(secret string) string {
	sum := sha256.Sum256([]byte(secret))
	return hex.EncodeToString(sum[:])
}

func randomHex(n int) (string, error) {
	b := make([]byte, n)
	if _, err := rand.Read(b); err != nil {
		return "", err
	}
	return hex.EncodeToString(b), nil
}

// writeAtomic writes through a temporary file in the same directory, then renames it.
func writeAtomic(path string, data []byte, mode os.FileMode) error {
	tmp, err := os.CreateTemp(filepath.Dir(path), "."+filepath.Base(path)+".*")
	if err != nil {
		return err
	}
	name := tmp.Name()
	defer os.Remove(name)
	if _, err := tmp.Write(data); err != nil {
		tmp.Close()
		return err
	}
	if err := tmp.Chmod(mode); err != nil {
		tmp.Close()
		return err
	}
	if err := tmp.Sync(); err != nil {
		tmp.Close()
		return err
	}
	if err := tmp.Close(); err != nil {
		return err
	}
	return os.Rename(name, path)
}

// absolute accepts Linux paths even when the tests run on Windows.
func absolute(p string) bool { return filepath.IsAbs(p) || path.IsAbs(p) }
