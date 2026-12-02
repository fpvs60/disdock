# Contributing to Disdock

Thanks for helping! Bug reports, fixes, templates, translations and docs are all welcome.

## Layout

```
app/        Windows app (WPF, C# 5, compiled by the csc.exe shipped with Windows)
daemon/     disdockd, the Linux agent (Go, standard library only)
  _templates/   bot templates embedded in the agent
docs/       architecture, agent API, deployment, troubleshooting
```

See [docs/architecture.md](docs/architecture.md) first.

## App

```powershell
cd app
.\build.ps1          # → dist\Disdock.exe
.\test.ps1           # logic suites + WPF self-test in French and English at 4 window sizes
.\test.ps1 -SkipUi   # logic only
```

- No NuGet package, no SDK: the code must compile with `csc.exe` from .NET Framework 4.8 (C# 5: no `$""`, no `?.`, no `nameof`).
- **Every visible text is bilingual**, side by side: `L.T("Texte français","English text")`. Keep spaces and punctuation consistent between both.
- The self-test (`SelfTest.cs`) renders every screen with sample data and fails on buttons that overflow; screenshots go to `app\checks` and `app\checks\en`. Add your screen to its list.
- Secrets never reach the UI state, logs or exceptions.

## Agent

```sh
cd daemon
go vet ./... && go test ./...          # unit tests run on any OS; deployment tests need git
sudo sh e2e.sh ./disdockd             # end-to-end on a throwaway Linux VM with systemd (CI does this)
```

- Standard library only. Keep the binary static (`CGO_ENABLED=0`).
- Anything touching the OS goes through the `Manager` interface (`systemd.go`) so it can be faked in tests.
- Bot files are always accessed through `BotFiles` (`os.Root`); never build paths into a bot folder by hand.

## Templates

A template is a folder in `daemon/_templates/<id>` with a `template.json` (`name`, `description`, `runtime`, `start`, `install`, `requires`, `hint`, `variables`) and the bot files, including a lockfile. Rules:

- read the token from `DISCORD_TOKEN`; print `DISCORD_TOKEN is not set: add it in Disdock > Configuration.` and exit 1 when it is missing;
- print `Logged in as <name>` when connected (the app watches for it);
- support `GUILD_ID` and stop cleanly on SIGTERM;
- work with the toolchain of the current Ubuntu LTS. CI installs and starts every template with that version.

`go.mod` must be named `go.mod.tmpl` (a nested module cannot be embedded).

## Pull requests

- One topic per PR, with tests. CI must pass (Windows app, agent unit tests, end-to-end on systemd, every template).
- Describe user-visible changes in [CHANGELOG.md](CHANGELOG.md) under *Unreleased*.

## Releases (maintainers)

1. Set `AssemblyVersion`/`AssemblyFileVersion` in `app/Program.cs` (e.g. `1.1.0.0`) and move *Unreleased* to the new version in the changelog.
2. Tag and push: `git tag -a v1.1.0 -m "Disdock 1.1.0" && git push origin main v1.1.0`.
3. The release workflow tests again, builds the app archive (with its SHA-256 manifest) and the agent for amd64/arm64 with checksums, and publishes the release. Users see the update banner when they open Disdock.
