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

- Go, standard library only, one static binary per processor: `linux/amd64`, `arm64`, `armv7`, `armv6`, `386` and `riscv64` (`daemon/build-all.sh`; CI runs each one under QEMU).
- Runs as root under systemd (`disdockd.service`) or OpenRC (`/etc/init.d/disdockd`, supervise-daemon) because it creates bot users and services. It only listens on a loopback address and refuses requests whose `Host` header is not local.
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

### Without systemd: the built-in supervisor

When `/run/systemd/system` does not exist (Alpine with OpenRC, small images), `disdockd` uses its own supervisor (`supervisor.go`, `supervisor_linux.go`) behind the same `Manager` interface, so the API, the app and GitHub deployments do not change. `"supervisor": "systemd" | "builtin"` in `disdockd.json` forces a choice; the default is `auto`.

- It reads the unit files the systemd backend renders, stored in `/var/lib/disdock/supervisor/units/` (`<unit>.enabled` marks bots that start with the agent).
- Each bot process starts as `disdockd sandbox-exec UID GID -- /bin/sh start.sh`: still root, it sets `no_new_privs` (setuid programs cannot give root back), drops supplementary groups, switches to `dd-<id>` with umask 027 and runs the command in its own process group. The parent-death signal stops the bot if the agent dies.
- Limits: with cgroup v2 the bot starts directly inside `/sys/fs/cgroup/disdock/disdock-bot-<id>` with `memory.max` and `cpu.max` from the unit; memory and CPU figures come from the cgroup. Without cgroup v2 (OpenRC in hybrid mode) the limits are not enforced and figures come from `/proc`.
- Restart policy as in the units: restart 5 seconds after a failure, give up after 10 failures in 5 minutes (`failed`), no restart after a clean exit. Stopping sends SIGTERM to the process group, then SIGKILL after 10 seconds.
- Output goes to `/var/lib/disdock/supervisor/logs/<unit>.log` (one rotation at 4 MB) and shows in the console like journald lines.
- A pid file per running bot lets a restarted agent kill a bot left over by an agent that was killed without cleanup, so a Discord bot never runs twice.
- Isolation is weaker than the systemd sandbox: no read-only system, private `/tmp` or namespace restrictions. File permissions still keep each bot away from other bots, the secrets and the agent settings.

### Logs and metrics

- Console: `journalctl -u disdock-bot-<id> -u disdock-build-<id>`, read incrementally with a microsecond cursor.
- Bot CPU and memory: `systemctl show` (`CPUUsageNSec`, `MemoryCurrent`).
- Server metrics: `disdockd metrics` streams `/proc` samples as JSON lines over a separate SSH session.

### GitHub deployment

See [github-deploy.md](github-deploy.md).
