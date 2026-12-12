<div align="center">

<a href="https://fpvs60.github.io/disdock/"><img src="https://fpvs60.github.io/disdock/favicon.svg" width="88" height="88" alt="Disdock logo"></a>

# Disdock

**Run, deploy and monitor your Discord bots on your own server — from one Windows app.**

[![Latest release](https://img.shields.io/github/v/release/fpvs60/disdock?color=087F6B&label=release)](https://github.com/fpvs60/disdock/releases/latest)
[![CI](https://github.com/fpvs60/disdock/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/fpvs60/disdock/actions/workflows/ci.yml)
[![Downloads](https://img.shields.io/github/downloads/fpvs60/disdock/total?color=087F6B)](https://github.com/fpvs60/disdock/releases)
[![License: MIT](https://img.shields.io/github/license/fpvs60/disdock?color=087F6B)](LICENSE)
![App: Windows 10/11](https://img.shields.io/badge/app-Windows%2010%20%7C%2011-182B2A)
![Server: Linux x64 / ARM64](https://img.shields.io/badge/server-Linux%20x64%20%7C%20ARM64-182B2A)

[**Website**](https://fpvs60.github.io/disdock/) · [**Download**](https://github.com/fpvs60/disdock/releases/latest/download/Disdock-Windows-x64.zip) · [Docs](docs/) · [Changelog](CHANGELOG.md) · [Français](#français)

<br>

<img src="https://fpvs60.github.io/disdock/assets/en/console.png" width="880" alt="Disdock: your bots with memory and CPU, and the live console of the selected bot">

</div>

<br>

Disdock is a native Windows app that connects to your own Linux server over SSH and runs your Discord bots there. A small open-source agent, **`disdockd`**, keeps every bot in its own sandbox; the app gives you the console, the files, the token, ready-made templates and automatic deployments from GitHub. No web panel to expose, no Docker to learn, and your secrets stay encrypted on your PC.

## ✨ Highlights

<table>
<tr>
<td width="33%" valign="top">

**🔒 Sandboxed bots**<br>
Each bot runs as its own Linux user in a hardened service: read-only system, memory and CPU caps, no access to other bots. Its token sits in a root-only file.

</td>
<td width="33%" valign="top">

**🧩 Templates in 5 languages**<br>
Node.js, TypeScript, Python, Go and Rust bots with slash commands, ready to start. Disdock tells you when a language is missing on the server.

</td>
<td width="33%" valign="top">

**🚀 Deploy from GitHub**<br>
Link a branch: every new commit — yours or a coding agent's — is installed and restarted, and a failed install or a crash rolls back automatically.

</td>
</tr>
<tr>
<td valign="top">

**🧭 Guided setup**<br>
A step-by-step guide creates your AWS server (or uses yours), checks its SSH identity, installs the agent and the languages in one click.

</td>
<td valign="top">

**📟 Console, files, monitoring**<br>
Live logs with filters, a file explorer with automatic backups, server CPU, memory, disk, network and processes in real time.

</td>
<td valign="top">

**🔁 Self-checking updates**<br>
New versions show up in the app; each download is verified against GitHub's SHA-256, and the previous version comes back if the new one fails to start.

</td>
</tr>
</table>

## ⚙️ How it works

```mermaid
flowchart LR
  pc["💻 Disdock.exe<br/>your Windows PC"] -- "SSH tunnel" --> agent["🛰️ disdockd<br/>127.0.0.1:7745 on your server"]
  agent --> a["🤖 bot A<br/>own user + sandbox"]
  agent --> b["🤖 bot B"]
  agent --> c["🤖 bot C"]
  gh[("GitHub<br/>your repository")] -. "checked every 20 s" .-> agent
```

The agent only listens on `127.0.0.1`: nothing is open to the internet except SSH. Details in [docs/architecture.md](docs/architecture.md).

## 🏁 Quick start

1. **Download** [`Disdock-Windows-x64.zip`](https://github.com/fpvs60/disdock/releases/latest/download/Disdock-Windows-x64.zip), unzip it anywhere and run `Disdock.exe` (Windows 10/11, nothing else to install).
2. **Follow the setup guide**: create an AWS server step by step ([written guide](docs/aws-ec2-guide.md)) or use your own Linux server (Ubuntu, Debian, Amazon Linux… with systemd, x86-64 or ARM64). Disdock connects over SSH, shows the server fingerprint for you to check, and installs its agent.
3. **Add a bot**: pick a template, paste your bot token, click **Start**. Link a GitHub branch whenever you want automatic deployments.

> [!NOTE]
> The executable is not code-signed yet: Windows SmartScreen may say *"Windows protected your PC"*. Click **More info → Run anyway**, or compare the download with the SHA-256 shown on the release page.

<details>
<summary><b>📸 More screenshots</b></summary>
<br>

| New bot from a template | Deploy from GitHub |
|---|---|
| <img src="https://fpvs60.github.io/disdock/assets/en/new-bot.png" alt="New bot form with templates"> | <img src="https://fpvs60.github.io/disdock/assets/en/deploy-panel.png" alt="GitHub deploy tab with history and rollback"> |
| **Files** | **Server monitoring** |
| <img src="https://fpvs60.github.io/disdock/assets/en/files.png" alt="File explorer"> | <img src="https://fpvs60.github.io/disdock/assets/en/monitor.png" alt="Server CPU, memory, disk and network"> |

</details>

## 🧩 Bot templates

Every template has `/ping` and `/about`, reads `DISCORD_TOKEN` (and optionally `GUILD_ID`, a test server where commands appear instantly) and stops cleanly when Disdock stops it.

| Template | Library | Server needs |
|---|---|---|
| Node.js | discord.js 14 | Node.js 18+ |
| TypeScript | discord.js 14 | Node.js 18+ |
| Python | discord.py 2 | Python 3.8+ with `python3-venv` |
| Go | discordgo | Go 1.22+ |
| Rust | serenity 0.12 | Rust 1.75+ (first build takes minutes) |

CI installs and starts every template with the oldest supported toolchain. Bring your own code instead with a `disdock.json` at the root of your repository:

```json
{ "install": "npm ci && npm run build", "start": "node dist/index.js" }
```

## 🚀 Deploy from GitHub

In a bot's **GitHub deploy** tab, link a repository and a branch. On each new commit the agent fetches it, writes the files into the bot folder (your data, `.env` and installed dependencies stay), runs the install command as the bot user and restarts the bot if it was running. If the install fails or the bot crashes within 20 seconds, the **previous version is put back** and that commit is not retried. Any successful version can be restored from the history.

Private repositories use a fine-grained token limited to that repository (Contents: read-only), stored root-only on the server and never shown again. Full guide: [docs/github-deploy.md](docs/github-deploy.md).

## 🛰️ Server agent

`disdockd` is a single static Go binary for Linux x86-64 and ARM64. The setup guide installs it for you; to install or update it by hand:

```sh
curl -fsSLO https://github.com/fpvs60/disdock/releases/latest/download/install.sh
sudo sh install.sh                              # add --runtimes git,node,python,go,rust for the languages
```

The first install prints `DISDOCK_CLIENT_ID` and `DISDOCK_CLIENT_SECRET` for **Disdock → Settings** (agent port `7745`). Servers running [PufferPanel](https://www.pufferpanel.com/) work too. API reference: [docs/agent-api.md](docs/agent-api.md).

## 🔐 Security

- Private SSH tunnel with strict host-key checking; the agent never listens on the internet.
- Settings, tokens and backups encrypted with Windows DPAPI for your account, never displayed.
- Bots isolated from each other and from their own secrets file; file access confined to each bot folder.
- Updates verified by SHA-256, with automatic rollback.

Found a vulnerability? Please report it privately: see [SECURITY.md](SECURITY.md).

## 📚 Documentation

| | |
|---|---|
| [AWS server guide](docs/aws-ec2-guide.md) | Create a server for beginners, and how to stop paying |
| [Architecture](docs/architecture.md) | Components, server layout, sandboxing |
| [GitHub deployment](docs/github-deploy.md) | Branches, `disdock.json`, rollback, private repositories |
| [Agent API](docs/agent-api.md) | HTTP endpoints and command line |
| [Troubleshooting](docs/troubleshooting.md) | SSH, bots, deployments, logs |
| [Contributing](CONTRIBUTING.md) | Build, conventions, templates, releases |

## 🛠️ Build from source

```powershell
cd app
.\build.ps1        # → app\dist\Disdock.exe, compiled by the csc.exe shipped with Windows (no SDK)
.\test.ps1         # logic suites + UI self-test in French and English at 4 window sizes
```

```sh
cd daemon
go test ./...                  # agent unit tests (Go 1.25+)
sudo sh e2e.sh ./disdockd      # end-to-end test, only on a throwaway Linux VM with systemd
```

## 🧹 Uninstall

- **App:** delete its folder and `%LOCALAPPDATA%\Disdock`.
- **Agent:** `sudo sh install.sh --uninstall` keeps bot files and settings; add `--purge` to delete everything, including bot users.

## 📄 License

[MIT](LICENSE) © fpvs60 and Disdock contributors. Disdock is not affiliated with Discord Inc.

---

## Français

**Gérez, déployez et surveillez vos bots Discord sur votre propre serveur, depuis une seule application Windows.**

Disdock est une application Windows native qui se connecte en SSH à votre serveur Linux et y fait tourner vos bots Discord. Un petit agent open source, **`disdockd`**, isole chaque bot ; l'application vous donne la console, les fichiers, le token, des modèles prêts à l'emploi et le déploiement automatique depuis GitHub. L'interface est entièrement en français et en anglais.

- 🔒 **Bots isolés** : un utilisateur Linux et un service verrouillé par bot, secrets lisibles par root seulement.
- 🧩 **Modèles** Node.js, TypeScript, Python, Go et Rust, avec commandes slash.
- 🚀 **Déploiement GitHub** avec retour automatique à la version précédente en cas d'échec.
- 🧭 **Guide d'installation** : serveur AWS pas à pas ([guide écrit](docs/fr/guide-aws-ec2.md)) ou votre serveur, empreinte SSH vérifiée, agent installé en un clic.
- 📟 **Console, fichiers, supervision** du serveur en temps réel ; secrets chiffrés sur votre PC.

**Démarrer :** téléchargez [`Disdock-Windows-x64.zip`](https://github.com/fpvs60/disdock/releases/latest/download/Disdock-Windows-x64.zip), décompressez-le, lancez `Disdock.exe` et suivez le guide. Site : **[fpvs60.github.io/disdock](https://fpvs60.github.io/disdock/)**.

**Désinstaller :** supprimez le dossier de l'application et `%LOCALAPPDATA%\Disdock` ; sur le serveur, `sudo sh install.sh --uninstall` (ajoutez `--purge` pour tout effacer).

La documentation détaillée est en anglais dans [docs/](docs/). Licence [MIT](LICENSE).
