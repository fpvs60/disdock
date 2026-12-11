# Run your bots on this Windows PC (WSL2)

No Linux server? Disdock can host your bots on the Windows PC it runs on. It creates a small Ubuntu 24.04 LTS machine inside Windows with WSL2 (Windows Subsystem for Linux), installs the `disdockd` agent in it, and connects to it locally, without SSH. Everything else (templates, console, files, token, GitHub deploy, rollback) works exactly as on a server.

*Français : [guide en français](fr/windows-wsl.md).*

## When to choose it

| | This PC (WSL2) | Linux server (EC2, VPS…) |
|---|---|---|
| Cost | Free | Hourly or monthly rent |
| Bots online | While the PC is on, awake and you are signed in | 24/7 |
| Setup | One button | 10-step AWS guide or your own server |

Good for trying Disdock, developing a bot, or a PC that stays on. For a bot that must never go offline, use a server.

## Requirements

- Windows 10 version 2004 or later, or Windows 11.
- Virtualization turned on in the BIOS/UEFI (Intel VT-x, AMD-V or SVM). Most recent PCs have it on.
- About 2 GB of free disk space for Ubuntu, plus your languages and bots (Disdock asks for 4 GB free).
- An administrator account, only if WSL is not installed yet.

## Steps

1. In the setup guide, choose **On this Windows PC (WSL2)**.
2. Optionally pick another folder for the machine (for example on a drive with more space), then click **Prepare this PC**:
   - if WSL is missing, Disdock runs `wsl --install --no-distribution` in an administrator window. Restart Windows when asked, open Disdock again and click **Prepare this PC** again;
   - Disdock looks up Ubuntu 24.04 in Microsoft's official WSL catalog, downloads it from ubuntu.com and checks its SHA-256 before using it;
   - it creates the `Disdock` WSL machine (`wsl --import`), turns on systemd and starts it.
3. **Install the agent** with the languages your bots need, as for a server. The agent id and secret are saved in Disdock, encrypted for your Windows account.
4. Create your first bot.

## How it works

- The machine is a separate WSL distribution named `Disdock`; your other WSL distributions are not touched.
- `disdockd` listens on `127.0.0.1:7745` inside the machine. WSL2 forwards it to `localhost` on Windows, so Disdock reaches it directly. Nothing is opened on your network.
- WSL stops a distribution when no Windows program uses it. Disdock keeps it running with a hidden `sleep` process, even when the app is closed. With **Start my bots when I sign in to Windows** (on by default), a `Disdock WSL` entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` starts it again at sign-in.
- Its `/etc/wsl.conf` turns on systemd, makes root the default user and **cuts the bridges to Windows**: your drives are not mounted (`[automount] enabled=false`) and Windows programs cannot be started from Linux (`[interop] enabled=false`). A bot cannot read your files or run programs on your PC. Each bot also keeps its own Linux user and systemd sandbox, as on a server.
- The **Root terminal** runs commands in the machine as root, through `wsl.exe`.

## Uninstall

**Settings → Remove the WSL machine…** deletes the `Disdock` machine with every bot, its files, tokens and the agent (`wsl --unregister Disdock`), and removes the sign-in entry. Download what you want to keep first. WSL itself stays installed; remove it from Windows **Settings → Apps** if you no longer need it.

## Troubleshooting

| Problem | Fix |
|---|---|
| “Virtualization is not available” | Turn on Intel VT-x / AMD-V / SVM in the BIOS/UEFI, check that the Windows feature **Virtual Machine Platform** is on, restart. |
| “systemd does not start in WSL” | Update WSL: `wsl --update` in an administrator terminal, then **Prepare this PC** again. |
| The agent does not answer on `localhost:7745` | In the Root terminal: `systemctl status disdockd`. If you set `localhostForwarding=false` in `%USERPROFILE%\.wslconfig`, remove it and run `wsl --shutdown`. |
| Bots stopped after a restart | Open Disdock (it starts the machine), or tick **Start my bots when I sign in to Windows** in Settings. |
| Not enough space on C: | Choose a folder on another drive in the guide. To move an existing machine: `wsl --export Disdock D:\disdock.tar`, `wsl --unregister Disdock`, `wsl --import Disdock D:\Disdock-WSL D:\disdock.tar`. |
