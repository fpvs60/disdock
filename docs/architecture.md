# Architecture

Disdock has two parts: a Windows app and a small agent on your Linux server. They talk over an SSH tunnel, so the agent never listens on the internet.

```
 Windows PC                                   Linux server (EC2, VPS…)
┌──────────────────────┐   SSH (port 22)    ┌───────────────────────────────────────────┐
│ Disdock.exe (WPF)    │ ═════════════════▶ │ sshd                                      │
│  · settings + secrets│   tunnel to        │   │                                       │
│    encrypted (DPAPI) │   127.0.0.1:7745   │   ▼                                       │
│  · encrypted backups │ ─────────────────▶ │ disdockd (root, 127.0.0.1:7745)           │
│  · activity log      │   HTTP + OAuth2    │   ├─ systemd: disdock-bot-<id>.service    │
└──────────────────────┘   bearer token     │   │     one Linux user per bot (dd-<id>)  │
                                            │   ├─ journald: bot and build logs         │
                                            │   └─ git: followed GitHub branches        │
                                            └───────────────────────────────────────────┘
```

## The app (`app/`)

- Native WPF, C# 5, compiled with the `csc.exe` shipped with Windows: no SDK, no runtime to install.
- Opens the tunnel with the Windows OpenSSH client (`ssh -L`), with `StrictHostKeyChecking=yes`, `BatchMode=yes` and the `.pem` key only.
- Settings, the agent secret, update preferences, file backups and the activity log are encrypted with Windows DPAPI for the current user, in `%LOCALAPPDATA%\Disdock`.
- Every text is written in both languages next to each other: `L.T("français","English")`.
- Self-updates from GitHub releases: the archive is checked against the SHA-256 digest GitHub publishes and against a manifest, installed by `Apply-Update.ps1`, and rolled back if the new version does not start.

## The agent (`daemon/`)

- Go, standard library only, one static binary for `linux/amd64` and `linux/arm64`.
- Runs as root under systemd (`disdockd.service`) because it creates bot users and services. It only listens on a loopback address and refuses requests whose `Host` header is not local.
- Authentication: OAuth2 client credentials. `disdockd init` / `disdockd client add` print a client id and secret once; only the SHA-256 of the secret is stored. Tokens live one hour, in memory.
- The HTTP protocol is a small subset compatible with what PufferPanel exposes (servers, status, stats, power actions, console, files, variables), plus disdockd extensions (bot creation, templates, install command, GitHub source and deployments). See [agent-api.md](agent-api.md).

### On the server

```
/usr/local/bin/disdockd
/etc/disdock/disdockd.json            agent settings and app accesses (root, 0600)
/etc/systemd/system/disdockd.service
/etc/systemd/system/disdock-bot-<id>.service
/var/lib/disdock/bots/<id>/
    bot.json         name, runtime, start and install commands        (root, 0600)
    variables.json   variables, including DISCORD_TOKEN               (root, 0600)
    env              systemd EnvironmentFile rendered from variables  (root, 0600)
    start.sh         start command                                    (root, 0755)
    install.sh       install command                                  (root, 0755)
    source.json      followed GitHub branch and deployment history    (root, 0600)
    github-token     token for a private repository                   (root, 0600)
    src.git/         bare Git repository used for deployments         (root)
    app/             the bot files                                    (dd-<id>)
    home/            the bot HOME: npm/pip/go/cargo caches            (dd-<id>)
```

### Isolation of a bot

Each bot runs as its own system user `dd-<id>` in a hardened unit: `ProtectSystem=strict` (read-only system), `ProtectHome`, `PrivateTmp`, `PrivateDevices`, `NoNewPrivileges`, kernel and cgroup protections, `RestrictAddressFamilies`, `MemoryMax` and `CPUQuota` (defaults 512M and 100% in `disdockd.json`). It can only write to its `app/` and `home/` folders.

The bot never reads its secrets from disk: systemd reads `env` as root and passes the variables to the process. The bot user cannot read `env`, `variables.json`, the agent settings or another bot's files.

File access from the app goes through Go's `os.Root`, which refuses `..`, absolute paths and symbolic links that leave the bot folder, even links the bot created itself.

The install command (`npm ci`, `pip install`, `go build`, `cargo build`…) runs through `systemd-run` as the bot user with the same sandbox; its output goes to journald and shows in the app console.

### Logs and metrics

- Console: `journalctl -u disdock-bot-<id> -u disdock-build-<id>`, read incrementally with a microsecond cursor.
- Bot CPU and memory: `systemctl show` (`CPUUsageNSec`, `MemoryCurrent`).
- Server metrics: `disdockd metrics` streams `/proc` samples as JSON lines over a separate SSH session.

### GitHub deployment

See [github-deploy.md](github-deploy.md).
