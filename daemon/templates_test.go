package main

import (
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestTemplatesCatalogue(t *testing.T) {
	list, err := Templates()
	if err != nil {
		t.Fatal(err)
	}
	var ids []string
	for _, tpl := range list {
		ids = append(ids, tpl.ID)
	}
	if strings.Join(ids, ",") != "node,typescript,python,go,rust" {
		t.Fatalf("templates: %v", ids)
	}
	required := map[string][]string{
		"node":       {"package.json", "package-lock.json", "index.js"},
		"typescript": {"package.json", "package-lock.json", "tsconfig.json", "src/index.ts"},
		"python":     {"requirements.txt", "main.py"},
		"go":         {"go.mod", "go.sum", "main.go"},
		"rust":       {"Cargo.toml", "Cargo.lock", "src/main.rs"},
	}
	for _, tpl := range list {
		files, err := TemplateFiles(tpl.ID)
		if err != nil {
			t.Fatal(err)
		}
		if _, ok := files["template.json"]; ok {
			t.Errorf("%s: template.json must not be copied", tpl.ID)
		}
		if _, ok := files["README.md"]; !ok {
			t.Errorf("%s: README.md missing", tpl.ID)
		}
		for name := range files {
			if strings.HasSuffix(name, ".tmpl") || strings.Contains(name, "node_modules") || strings.Contains(name, "target/") {
				t.Errorf("%s: unexpected file %s", tpl.ID, name)
			}
		}
		source := ""
		for _, name := range required[tpl.ID] {
			data, ok := files[name]
			if !ok {
				t.Errorf("%s: %s missing", tpl.ID, name)
			}
			source += string(data)
		}
		// Every bot reads its token from the environment and prints the line the app watches for
		// after a start ("logged in as").
		for _, want := range []string{"DISCORD_TOKEN", "Logged in as", "GUILD_ID", "Disdock > Configuration"} {
			if !strings.Contains(source, want) {
				t.Errorf("%s: source does not mention %q", tpl.ID, want)
			}
		}
		if tpl.Hint == "" || len(tpl.Requires) == 0 {
			t.Errorf("%s: hint and requires are needed for the missing-runtime message", tpl.ID)
		}
		if v, ok := tpl.Variables["GUILD_ID"]; !ok || !v.UserEditable || v.Display == "" {
			t.Errorf("%s: GUILD_ID variable not declared", tpl.ID)
		}
	}
	if _, err := GetTemplate("../node"); err == nil {
		t.Fatal("path in template id accepted")
	}
	if _, err := GetTemplate("cobol"); err == nil {
		t.Fatal("unknown template accepted")
	}
}

func TestExportTemplate(t *testing.T) {
	dir := t.TempDir()
	if err := ExportTemplate("go", dir); err != nil {
		t.Fatal(err)
	}
	mod, err := os.ReadFile(filepath.Join(dir, "go.mod"))
	if err != nil || !strings.Contains(string(mod), "github.com/bwmarrin/discordgo") {
		t.Fatalf("go.mod: %v %s", err, mod)
	}
	if _, err := os.Stat(filepath.Join(dir, "go.mod.tmpl")); !os.IsNotExist(err) {
		t.Fatal(".tmpl file exported under its embedded name")
	}
}

func TestCreateFromTemplate(t *testing.T) {
	h := setup(t)
	srv := NewServer(h.cfg, h.store, h.sys)
	srv.templateStatus = func(tpl Template) TemplateStatus {
		st := TemplateStatus{Template: tpl, Available: tpl.ID != "rust", Missing: []string{}}
		if tpl.ID == "rust" {
			st.Missing = []string{"cargo"}
		}
		return st
	}
	h.srv.Config.Handler = srv.Handler()
	// The test server keeps the token issued by the first handler: issue a new one.
	h.token, _ = srv.auth.Issue(h.cfg.Clients[0].ID, h.secret)

	code, body := h.do("GET", "/api/templates", nil, "")
	var cat struct {
		Templates []TemplateStatus `json:"templates"`
	}
	json.Unmarshal(body, &cat)
	if code != 200 || len(cat.Templates) != 5 || cat.Templates[4].Available || cat.Templates[4].Missing[0] != "cargo" || cat.Templates[0].Start != "node index.js" {
		t.Fatalf("catalogue: %d %s", code, body)
	}

	b := h.json("POST", "/api/servers", map[string]any{"template": "python", "name": "Snake"}, 201)
	id := b["id"].(string)
	if b["name"] != "Snake" || b["runtime"] != "python" || !strings.Contains(b["start"].(string), "main.py") || !strings.Contains(b["install"].(string), "requirements.txt") {
		t.Fatalf("bot: %v", b)
	}
	main, err := os.ReadFile(filepath.Join(h.store.AppDir(id), "main.py"))
	if err != nil || !strings.Contains(string(main), "discord.py") {
		t.Fatalf("main.py: %v", err)
	}
	data := h.json("GET", "/api/servers/"+id+"/data", nil, 200)["data"].(map[string]any)
	if _, ok := data["DISCORD_TOKEN"]; !ok || data["GUILD_ID"] == nil {
		t.Fatalf("variables: %v", data)
	}
	env, _ := os.ReadFile(h.store.EnvFile(id))
	if !strings.Contains(string(env), "GUILD_ID=\"\"") {
		t.Fatalf("env: %s", env)
	}

	// Defaults from the template, name from the template when none is given.
	b = h.json("POST", "/api/servers", map[string]any{"template": "go"}, 201)
	if b["name"] != "Go bot" || b["start"] != "./bot" {
		t.Fatalf("go bot: %v", b)
	}
	if _, err := os.Stat(filepath.Join(h.store.AppDir(b["id"].(string)), "go.mod")); err != nil {
		t.Fatal("go.mod not written")
	}
	h.json("POST", "/api/servers", map[string]any{"template": "cobol", "name": "x"}, 400)
	h.json("POST", "/api/servers", map[string]any{"template": "../../etc", "name": "x"}, 400)
}
