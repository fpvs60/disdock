# Changelog

## Unreleased

### Added
- **Any Linux machine over SSH**: the agent is now published for x86-64, ARM64, ARMv7, ARMv6 (Raspberry Pi), x86 and RISC-V, and runs with systemd or OpenRC (Alpine). The setup guide detects the system, processor, init and root access (root, `sudo` or `doas` without a password) and tells what is missing. `install.sh` picks the right build, downloads with curl or wget, creates bot users with `useradd` or BusyBox `adduser`, and installs languages with apt, dnf, apk, pacman or zypper.
- **Built-in supervisor** for servers without systemd: each bot runs as its own user with `no_new_privs`, is restarted after a crash (10 failures in 5 minutes stop it), keeps its memory and CPU caps through cgroup v2 when available, and logs to files shown in the console. Bots running before an agent restart or a reboot start again. CI runs it on Alpine with OpenRC.
- **Root terminal** in a new Hosting section: run commands on the server over SSH, as root (sudo) by default, with live output, exit code and duration, the current folder kept between commands, history (Up/Down), Stop (Ctrl+C) and shortcuts (bot status, agent log, memory and disk, top processes, PufferPanel). Risky commands (reboot or shutdown, deleting system folders, writing to disks, stopping SSH or the agent) ask for confirmation. Plain commands only: no full-screen programs.

## 1.1.0 — 2026-12-08

### Added
- Beginner walkthrough to create the AWS server in North Virginia (us-east-1), in 10 steps inside the setup guide: account and MFA, budget alert, region, Ubuntu instance, size, `.pem` key, security group limited to your IP, disk, Elastic IP, address and fingerprint. Every button opens the right AWS console page, already in us-east-1. Written version in English and French (`docs/aws-ec2-guide.md`, `docs/fr/guide-aws-ec2.md`).
- Automatic SSH connection in the setup guide: the `.pem` key you just downloaded is found in Downloads and copied to `%USERPROFILE%\.ssh\disdock` with owner-only permissions; the guide waits up to 3 minutes for a booting instance, shows your current public IP when the security group blocks you, and moves on to the agent install by itself.

## 1.0.0 — 2026-12-02

### Added
- Full English interface: every screen, message and dialog is available in English and French (Settings → Preferences).
- `install.sh --uninstall` removes the agent and the bot services and keeps bot files; `--uninstall --purge` also deletes bot files, bot users and settings.
- Documentation: architecture, agent API, GitHub deployment, troubleshooting, contributing and security policy.

### Changed
- The interface self-test runs in both languages.

## 0.5.0
### Added
- First-run setup guide: existing server or AWS EC2 walkthrough, SSH connection with server fingerprint check, `.pem` permission fix, one-click agent install with languages, first bot.
- `install.sh --runtimes git,node,python,go,rust` (apt or dnf).

## 0.4.0
### Added
- GitHub deployment: follow a branch, deploy each new commit, `disdock.json`, automatic rollback on failed installs or crashes, deployment history with restore, private repositories with a fine-grained token.

## 0.3.0
### Added
- Bot templates embedded in the agent: Node.js, TypeScript (discord.js 14), Python (discord.py 2), Go (discordgo), Rust (serenity), each tested in CI with the Ubuntu LTS toolchain.
- New bot form with templates and missing-runtime hints.

## 0.2.0
### Added
- `disdockd`, the Linux agent: one sandboxed systemd service and Linux user per bot, journald console, confined file access, root-only secrets, install command, server metrics.
- Bot creation and "Install dependencies" from the app.

## 0.1.0
### Added
- First public version: bots-only Windows app, SSH tunnel, console, files, token check, server monitoring, activity log, encrypted secrets, self-updates from GitHub releases with a startup banner, English and French base.
