package main

import (
	"bytes"
	"context"
	"embed"
	"encoding/json"
	"errors"
	"fmt"
	"io/fs"
	"os"
	"os/exec"
	"path"
	"path/filepath"
	"sort"
	"strings"
	"time"
)

// Bot templates are embedded in the agent, so creating a bot from one is a single request and works
// offline. Folders starting with "_" are ignored by the Go tooling; files ending in ".tmpl" are
// written without that suffix (go.mod cannot be embedded under its real name).
//
//go:embed all:_templates
var templateFS embed.FS

const templateRoot = "_templates"

type Template struct {
	ID          string              `json:"id"`
	Name        string              `json:"name"`
	Description string              `json:"description"`
	Runtime     string              `json:"runtime"`
	Start       string              `json:"start"`
	Install     string              `json:"install"`
	Requires    []string            `json:"requires"`
	Check       string              `json:"check,omitempty"` // extra shell probe (e.g. python3 -m venv support)
	Hint        string              `json:"hint"`
	Variables   map[string]Variable `json:"variables"`
}

// TemplateStatus adds what is missing on this server to run the template.
type TemplateStatus struct {
	Template
	Available bool     `json:"available"`
	Missing   []string `json:"missing"`
}

func Templates() ([]Template, error) {
	entries, err := fs.ReadDir(templateFS, templateRoot)
	if err != nil {
		return nil, err
	}
	var list []Template
	for _, e := range entries {
		if !e.IsDir() {
			continue
		}
		t, err := loadTemplate(e.Name())
		if err != nil {
			return nil, err
		}
		list = append(list, t)
	}
	order := map[string]int{"node": 0, "typescript": 1, "python": 2, "go": 3, "rust": 4}
	sort.Slice(list, func(i, j int) bool { return order[list[i].ID] < order[list[j].ID] })
	return list, nil
}

func loadTemplate(id string) (Template, error) {
	raw, err := fs.ReadFile(templateFS, path.Join(templateRoot, id, "template.json"))
	if err != nil {
		return Template{}, fmt.Errorf("template %s: %w", id, ErrNotFound)
	}
	var t Template
	if err := json.Unmarshal(raw, &t); err != nil {
		return Template{}, fmt.Errorf("template %s: %w", id, err)
	}
	t.ID = id
	b := Bot{Name: t.Name, Runtime: t.Runtime, Start: t.Start, Install: t.Install}
	if err := b.validate(); err != nil {
		return Template{}, fmt.Errorf("template %s: %w", id, err)
	}
	return t, nil
}

func GetTemplate(id string) (Template, error) {
	if !regexpTemplateID(id) {
		return Template{}, ErrNotFound
	}
	return loadTemplate(id)
}

func regexpTemplateID(id string) bool {
	if id == "" || len(id) > 32 {
		return false
	}
	for _, r := range id {
		if !(r >= 'a' && r <= 'z' || r >= '0' && r <= '9' || r == '-') {
			return false
		}
	}
	return true
}

// TemplateFiles lists the files to copy (slash paths relative to the bot folder).
func TemplateFiles(id string) (map[string][]byte, error) {
	root := path.Join(templateRoot, id)
	files := map[string][]byte{}
	err := fs.WalkDir(templateFS, root, func(p string, d fs.DirEntry, err error) error {
		if err != nil || d.IsDir() {
			return err
		}
		rel := strings.TrimPrefix(p, root+"/")
		if rel == "template.json" {
			return nil
		}
		data, err := fs.ReadFile(templateFS, p)
		if err != nil {
			return err
		}
		files[strings.TrimSuffix(rel, ".tmpl")] = data
		return nil
	})
	return files, err
}

// Status checks the commands a template needs, with the PATH bots get.
func (t Template) Status() TemplateStatus {
	st := TemplateStatus{Template: t, Missing: []string{}}
	for _, cmd := range t.Requires {
		if _, err := lookBotPath(cmd); err != nil {
			st.Missing = append(st.Missing, cmd)
		}
	}
	if len(st.Missing) == 0 && t.Check != "" {
		ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		cmd := exec.CommandContext(ctx, "/bin/sh", "-c", t.Check)
		cmd.Env = []string{"PATH=" + botPath}
		if err := cmd.Run(); err != nil {
			st.Missing = append(st.Missing, t.Check)
		}
	}
	st.Available = len(st.Missing) == 0
	return st
}

const botPath = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"

func lookBotPath(name string) (string, error) {
	for _, dir := range filepath.SplitList(botPath) {
		p := filepath.Join(dir, name)
		if info, err := os.Stat(p); err == nil && !info.IsDir() && info.Mode()&0o111 != 0 {
			return p, nil
		}
	}
	return "", errors.New("not found")
}

// ExportTemplate writes a template to a local folder (used by CI and by "disdockd template export").
func ExportTemplate(id, dir string) error {
	if _, err := GetTemplate(id); err != nil {
		return err
	}
	files, err := TemplateFiles(id)
	if err != nil {
		return err
	}
	for rel, data := range files {
		dest := filepath.Join(dir, filepath.FromSlash(rel))
		if err := os.MkdirAll(filepath.Dir(dest), 0o755); err != nil {
			return err
		}
		if err := os.WriteFile(dest, data, 0o644); err != nil {
			return err
		}
	}
	return nil
}

// applyTemplate copies the template files into a new bot and declares its variables.
func (s *Server) applyTemplate(b Bot, t Template) error {
	files, err := TemplateFiles(t.ID)
	if err != nil {
		return err
	}
	bf, err := OpenBotFiles(s.store.AppDir(b.ID), b.UID, b.GID)
	if err != nil {
		return err
	}
	defer bf.Close()
	names := make([]string, 0, len(files))
	for rel := range files {
		names = append(names, rel)
	}
	sort.Strings(names)
	for _, rel := range names {
		if _, err := bf.Write(rel, bytes.NewReader(files[rel])); err != nil {
			return fmt.Errorf("template file %s: %w", rel, err)
		}
	}
	return s.store.DefineVariables(b.ID, t.Variables)
}
