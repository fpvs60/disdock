package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
	"unicode/utf8"
)

// Bot is what disdockd knows about one Discord bot. Files live in <data>/bots/<id>/app.
type Bot struct {
	ID      string    `json:"id"`
	Name    string    `json:"name"`
	Runtime string    `json:"runtime"` // node, typescript, python, go, rust or custom
	Start   string    `json:"start"`   // shell command run from the app folder
	Install string    `json:"install"` // optional build/install command (npm ci, pip install…)
	Created time.Time `json:"created"`
	UID     int       `json:"uid"`
	GID     int       `json:"gid"`
}

// Variable mirrors the "data" entries the app already understands.
type Variable struct {
	Value        any    `json:"value"`
	Display      string `json:"display,omitempty"`
	Type         string `json:"type,omitempty"`
	UserEditable bool   `json:"userEditable"`
}

var (
	idPattern      = regexp.MustCompile(`^[a-z0-9]{8}$`)
	varNamePattern = regexp.MustCompile(`^[A-Za-z_][A-Za-z0-9_]{0,63}$`)
	secretName     = regexp.MustCompile(`(?i)token|secret|password|key`)
	runtimes       = map[string]bool{"node": true, "typescript": true, "python": true, "go": true, "rust": true, "custom": true}
	ErrNotFound    = errors.New("not found")
)

type Store struct {
	dir string
	mu  sync.Mutex
}

func NewStore(dataDir string) (*Store, error) {
	if err := os.MkdirAll(filepath.Join(dataDir, "bots"), 0o711); err != nil {
		return nil, err
	}
	return &Store{dir: dataDir}, nil
}

func (s *Store) BotDir(id string) string  { return filepath.Join(s.dir, "bots", id) }
func (s *Store) AppDir(id string) string  { return filepath.Join(s.BotDir(id), "app") }
func (s *Store) HomeDir(id string) string { return filepath.Join(s.BotDir(id), "home") }
func (s *Store) EnvFile(id string) string { return filepath.Join(s.BotDir(id), "env") }

func UnitName(id string) string  { return "disdock-bot-" + id + ".service" }
func BuildUnit(id string) string { return "disdock-build-" + id }
func UserName(id string) string  { return "dd-" + id }

func (b *Bot) validate() error {
	b.Name = strings.TrimSpace(b.Name)
	if b.Name == "" || utf8.RuneCountInString(b.Name) > 64 || strings.ContainsAny(b.Name, "\x00\r\n") {
		return errors.New("name must be 1 to 64 characters on one line")
	}
	if b.Runtime == "" {
		b.Runtime = "custom"
	}
	if !runtimes[b.Runtime] {
		return fmt.Errorf("unknown runtime %q", b.Runtime)
	}
	if strings.TrimSpace(b.Start) == "" || len(b.Start) > 2000 || strings.ContainsAny(b.Start, "\x00\r\n") {
		return errors.New("start command is required, on one line, at most 2000 characters")
	}
	if len(b.Install) > 4000 || strings.ContainsRune(b.Install, 0) {
		return errors.New("install command is too long")
	}
	return nil
}

func (s *Store) List() ([]Bot, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	entries, err := os.ReadDir(filepath.Join(s.dir, "bots"))
	if err != nil {
		return nil, err
	}
	bots := []Bot{}
	for _, e := range entries {
		if !e.IsDir() || !idPattern.MatchString(e.Name()) {
			continue
		}
		if b, err := s.read(e.Name()); err == nil {
			bots = append(bots, b)
		}
	}
	sort.Slice(bots, func(i, j int) bool {
		a, c := strings.ToLower(bots[i].Name), strings.ToLower(bots[j].Name)
		if a == c {
			return bots[i].ID < bots[j].ID
		}
		return a < c
	})
	return bots, nil
}

func (s *Store) Get(id string) (Bot, error) {
	if !idPattern.MatchString(id) {
		return Bot{}, ErrNotFound
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.read(id)
}

func (s *Store) read(id string) (Bot, error) {
	raw, err := os.ReadFile(filepath.Join(s.BotDir(id), "bot.json"))
	if errors.Is(err, os.ErrNotExist) {
		return Bot{}, ErrNotFound
	}
	if err != nil {
		return Bot{}, err
	}
	var b Bot
	if err := json.Unmarshal(raw, &b); err != nil {
		return Bot{}, err
	}
	if b.ID != id {
		return Bot{}, ErrNotFound
	}
	return b, nil
}

// Create writes the bot folders; the caller then creates the Linux user and stores UID/GID with Save.
func (s *Store) Create(b Bot) (Bot, error) {
	if err := b.validate(); err != nil {
		return Bot{}, err
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	for i := 0; ; i++ {
		id, err := randomHex(4)
		if err != nil {
			return Bot{}, err
		}
		err = os.Mkdir(s.BotDir(id), 0o711)
		if err == nil {
			b.ID = id
			break
		}
		if !errors.Is(err, os.ErrExist) || i > 20 {
			return Bot{}, err
		}
	}
	b.Created = time.Now().UTC().Truncate(time.Second)
	b.UID, b.GID = -1, -1
	for _, d := range []string{s.AppDir(b.ID), s.HomeDir(b.ID)} {
		if err := os.Mkdir(d, 0o750); err != nil {
			return Bot{}, err
		}
	}
	vars := map[string]Variable{"DISCORD_TOKEN": {Value: "", Display: "Discord bot token", Type: "password", UserEditable: true}}
	if err := s.writeVariables(b.ID, vars); err != nil {
		return Bot{}, err
	}
	return b, s.write(b)
}

func (s *Store) Save(b Bot) error {
	if err := b.validate(); err != nil {
		return err
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	if _, err := s.read(b.ID); err != nil {
		return err
	}
	return s.write(b)
}

func (s *Store) write(b Bot) error {
	raw, err := json.MarshalIndent(b, "", "  ")
	if err != nil {
		return err
	}
	if err := writeAtomic(filepath.Join(s.BotDir(b.ID), "bot.json"), raw, 0o600); err != nil {
		return err
	}
	// Scripts belong to root: the bot can run them but cannot change them. No "exec": the command may
	// chain several steps (a && b); systemd stops the whole control group anyway.
	if err := writeAtomic(filepath.Join(s.BotDir(b.ID), "start.sh"), []byte("#!/bin/sh\n"+b.Start+"\n"), 0o755); err != nil {
		return err
	}
	install := "#!/bin/sh\nset -e\n" + strings.ReplaceAll(b.Install, "\r\n", "\n") + "\n"
	return writeAtomic(filepath.Join(s.BotDir(b.ID), "install.sh"), []byte(install), 0o755)
}

func (s *Store) Delete(id string) error {
	if !idPattern.MatchString(id) {
		return ErrNotFound
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	return os.RemoveAll(s.BotDir(id))
}

func (s *Store) Variables(id string) (map[string]Variable, error) {
	if !idPattern.MatchString(id) {
		return nil, ErrNotFound
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.readVariables(id)
}

func (s *Store) readVariables(id string) (map[string]Variable, error) {
	raw, err := os.ReadFile(filepath.Join(s.BotDir(id), "variables.json"))
	if errors.Is(err, os.ErrNotExist) {
		return nil, ErrNotFound
	}
	if err != nil {
		return nil, err
	}
	vars := map[string]Variable{}
	return vars, json.Unmarshal(raw, &vars)
}

// SetVariables updates values (adding new keys), then rewrites the systemd environment file.
func (s *Store) SetVariables(id string, values map[string]any) (map[string]Variable, error) {
	if !idPattern.MatchString(id) {
		return nil, ErrNotFound
	}
	if len(values) > 200 {
		return nil, errors.New("too many variables")
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	vars, err := s.readVariables(id)
	if err != nil {
		return nil, err
	}
	for k, v := range values {
		if !varNamePattern.MatchString(k) {
			return nil, fmt.Errorf("invalid variable name %q", k)
		}
		switch x := v.(type) {
		case string:
			if len(x) > 8192 || strings.ContainsAny(x, "\x00\r\n") {
				return nil, fmt.Errorf("variable %s must be one line of at most 8192 bytes", k)
			}
		case bool, float64:
		case json.Number:
			f, err := x.Float64()
			if err != nil {
				return nil, fmt.Errorf("variable %s: invalid number", k)
			}
			v = f
		default:
			return nil, fmt.Errorf("variable %s must be text, a number or true/false", k)
		}
		cur, ok := vars[k]
		if ok && !cur.UserEditable {
			return nil, fmt.Errorf("variable %s is read-only", k)
		}
		if !ok {
			cur = Variable{Display: k, UserEditable: true}
			if secretName.MatchString(k) {
				cur.Type = "password"
			}
		}
		cur.Value = v
		vars[k] = cur
	}
	return vars, s.writeVariables(id, vars)
}

// DefineVariables declares variables (with their label and type) without overwriting existing ones.
func (s *Store) DefineVariables(id string, defs map[string]Variable) error {
	if !idPattern.MatchString(id) {
		return ErrNotFound
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	vars, err := s.readVariables(id)
	if err != nil {
		return err
	}
	for k, v := range defs {
		if !varNamePattern.MatchString(k) {
			return fmt.Errorf("invalid variable name %q", k)
		}
		if _, exists := vars[k]; !exists {
			if v.Value == nil {
				v.Value = ""
			}
			vars[k] = v
		}
	}
	return s.writeVariables(id, vars)
}

func (s *Store) writeVariables(id string, vars map[string]Variable) error {
	raw, err := json.MarshalIndent(vars, "", "  ")
	if err != nil {
		return err
	}
	if err := writeAtomic(filepath.Join(s.BotDir(id), "variables.json"), raw, 0o600); err != nil {
		return err
	}
	// Read by systemd (as root) before the bot starts; the bot user cannot read the file itself.
	return writeAtomic(s.EnvFile(id), []byte(EnvironmentFile(vars)), 0o600)
}

// EnvironmentFile renders variables in systemd EnvironmentFile syntax (quoted, no expansion).
func EnvironmentFile(vars map[string]Variable) string {
	keys := make([]string, 0, len(vars))
	for k := range vars {
		keys = append(keys, k)
	}
	sort.Strings(keys)
	var b strings.Builder
	b.WriteString("# Managed by disdockd. Edit variables from Disdock.\n")
	for _, k := range keys {
		var v string
		switch x := vars[k].Value.(type) {
		case string:
			v = x
		case bool:
			v = strconv.FormatBool(x)
		case float64:
			v = strconv.FormatFloat(x, 'f', -1, 64)
		case nil:
		default:
			continue
		}
		v = strings.NewReplacer(`\`, `\\`, `"`, `\"`).Replace(v)
		fmt.Fprintf(&b, "%s=\"%s\"\n", k, v)
	}
	return b.String()
}
