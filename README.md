# Disdock

**Manage, deploy and monitor your Discord bots on your own server, from one Windows app.**

*[Version française plus bas](#français)*

Disdock is a native Windows app (WPF, no Electron) that connects to your own Linux server (an AWS EC2 instance, a VPS…) over SSH and lets you run your Discord bots there: start/stop, live console, files, configuration, server monitoring, and an activity log. Secrets stay on your machine, encrypted for your Windows account. No server? Disdock can also host your bots **on this Windows PC**, in a WSL2 machine it sets up for you ([guide](docs/windows-wsl.md)).

On the server, Disdock talks to **`disdockd`**, a small open-source Go agent from this repository (servers running [PufferPanel](https://www.pufferpanel.com/) still work too).

**Documentation:** [AWS server guide for beginners](docs/aws-ec2-guide.md) · [bots on this Windows PC (WSL2)](docs/windows-wsl.md) · [architecture](docs/architecture.md) · [agent API](docs/agent-api.md) · [GitHub deployment](docs/github-deploy.md) · [troubleshooting](docs/troubleshooting.md) · [contributing](CONTRIBUTING.md) · [security](SECURITY.md) · [changelog](CHANGELOG.md)

## Features

- **Private SSH tunnel** to your server: nothing is exposed to the internet.
- **Or no server at all**: run your bots on this Windows PC in an isolated WSL2 Ubuntu machine (free; bots run while the PC is on).
- **Bots**: start, stop, restart, live console with level filters and search.
- **Files**: browse, edit, import files with conflict handling and automatic backups.
- **Bot token check**: verifies a Discord token before saving it, never displays it again.
- **Server monitoring**: CPU, memory, disk, network and processes, in real time.
- **Activity log**: encrypted history of every action.
- **Secrets**: OAuth secrets, tokens and keys are encrypted with Windows DPAPI and never shown in the UI.
- **Self-updating**: when a new version is published, every user sees a banner when they open the app. Each download is checked against the SHA-256 digest published by GitHub, and the previous version is restored automatically if the new one fails to start.
- **English and French** interface (Settings → Preferences).

## Roadmap

| Phase | Content |
|---|---|
| 1 | Foundations: bots-only app, public repo, update notifications, EN/FR ✅ |
| 2 | `disdockd`: Go agent on the server (systemd), one isolated service per bot, logs, metrics ✅ |
| 3 | Bot templates: Node.js, TypeScript, Python, Go, Rust ✅ |
| 4 | GitHub integration: link a repo/branch, automatic deploy on push (agent polls GitHub), rollback ✅ |
| 5 | First-run guide: create/connect the EC2 instance, SSH key, install `disdockd`, first bot ✅ |
| 6 | Polish, full English interface, docs, uninstall, 1.0 ✅ |

## Install

1. Download `Disdock-Windows-x64.zip` from the [latest release](https://github.com/fpvs60/disdock/releases/latest).
2. Extract it anywhere (for example `%LOCALAPPDATA%\Programs\Disdock`) and run `Disdock.exe`.
3. Requires Windows 10/11 with .NET Framework 4.8 and the OpenSSH client (both built in).

On first launch, the **setup guide** walks you through it:

1. **Server**: use a Linux server you already have, or follow the 10-step beginner walkthrough that creates an AWS EC2 instance in North Virginia (us-east-1): account and MFA, budget alert, Ubuntu 24.04, `.pem` key, SSH open to your IP only, Elastic IP. Each button opens the right AWS console page. Also available as a [written guide](docs/aws-ec2-guide.md).
   Or choose **On this Windows PC (WSL2)**: Disdock installs WSL if needed, downloads Ubuntu 24.04 (checked by SHA-256) and creates an isolated `Disdock` machine with systemd. See [bots on this Windows PC](docs/windows-wsl.md).
2. **SSH connection**: address, user and `.pem` key. On the first connection Disdock shows the server fingerprint so you can compare it with the EC2 system log before trusting it, and can fix the Windows permissions of the key file if SSH refuses it.
3. **Agent**: one click installs `disdockd` over SSH, optionally with Git, Node.js, Python, Go and Rust from the server packages, and saves the agent credentials in Disdock (the secret is never displayed).
4. **First bot**: connect, pick a template, paste the token, start.

You can reopen the guide from **Settings**.

## Server agent: disdockd

`disdockd` runs on your Linux server (Ubuntu, Debian, Amazon Linux… with systemd, x86-64 or ARM64) and only listens on `127.0.0.1`: Disdock reaches it through your SSH tunnel.

- **One isolated service per bot**: its own Linux user, read-only system, private `/tmp`, no access to other bots or to the agent configuration, memory and CPU caps.
- **Secrets** (bot token, variables) are kept in a root-only file that systemd hands to the bot when it starts.
- **Files** are confined to the bot folder (no `../`, no symbolic-link escape).
- **Install command** (`npm ci`, `pip install -r requirements.txt`, `go build`, `cargo build`…) runs as the bot user; its output shows in the console.
- **Started bots come back after a reboot**; stopped bots stay stopped.

Install or update it on the server:

```sh
curl -fsSLO https://github.com/fpvs60/disdock/releases/latest/download/install.sh
sudo sh install.sh
```

The first install prints `DISDOCK_CLIENT_ID` and `DISDOCK_CLIENT_SECRET`: paste them in **Disdock → Settings** (agent port `7745`). Install the language runtimes your bots need (Node.js, Python, Go, Rust) on the server.

## Bot templates

**Add a bot** offers ready-to-run templates, embedded in `disdockd` (`daemon/_templates`). Each one has `/ping` and `/about` slash commands, reads `DISCORD_TOKEN` (and optionally `GUILD_ID`, a test server where commands appear instantly), and stops cleanly when Disdock stops it.

| Template | Library | Install command | Server needs |
|---|---|---|---|
| Node.js | discord.js 14 | `npm ci --omit=dev` | Node.js 18+ |
| TypeScript | discord.js 14 | `npm ci`, `npm run build`, `npm prune --omit=dev` | Node.js 18+ |
| Python | discord.py 2 | virtual env + `pip install -r requirements.txt` | Python 3.8+ with `python3-venv` |
| Go | discordgo | `go build -o bot .` | Go 1.22+ |
| Rust | serenity 0.12 | `cargo build --release --locked` | Rust 1.75+ (first build takes minutes) |

The form tells you when a runtime is missing on the server and how to install it. CI installs and starts every template with the oldest supported toolchain. To try one locally: `disdockd template export node ./my-bot`.

## Deploy from GitHub

In a bot's **GitHub deploy** tab, link a repository and a branch. The agent checks the branch every 20 seconds (`git ls-remote`, no API rate limit) and, on each new commit — yours or one pushed by a coding agent:

1. fetches it into a root-only Git repository on the server and writes the files into the bot folder (files deleted in the commit are removed; installed dependencies, data and `.env` stay);
2. applies `disdock.json` at the repository root if present, e.g. `{"start": "node dist/index.js", "install": "npm ci && npm run build"}`;
3. runs the install command as the bot user, then restarts the bot if it was running;
4. **rolls back** to the previous version if the install fails or the bot crashes within 20 seconds, and does not retry that commit until a newer one arrives.

The tab shows the live commit, the last check and the history of the last 30 deployments; any successful version can be put back with one click. Public repositories need no token. For a private one, create a [fine-grained token](https://github.com/settings/personal-access-tokens/new) limited to that repository with **Contents: read-only**: Disdock sends it once to the server, where only root can read it, and never shows it again. The server needs `git` (`sudo apt install git`).

## Build from source

No SDK needed for the app: it compiles with the C# compiler shipped with Windows.

```powershell
cd app
.\build.ps1        # → app\dist\Disdock.exe
.\test.ps1         # logic suites + WPF self-test in French and English at 4 window sizes
```

The agent needs Go 1.25+:

```sh
cd daemon
go test ./...                  # unit tests (any OS)
sudo sh e2e.sh ./disdockd      # end-to-end test, only on a throwaway Linux VM with systemd
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for conventions, templates and the release process.

## Uninstall

- App: delete its folder, and `%LOCALAPPDATA%\Disdock` for its settings.
- Agent: `sudo sh install.sh --uninstall` keeps bot files and settings; `--uninstall --purge` deletes everything, including bot users.

## Security

Disdock only talks to your server through the SSH tunnel and to `api.github.com` for updates. Please report vulnerabilities privately: see [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE)

---

## Français

**Gérez, déployez et surveillez vos bots Discord sur votre propre serveur, depuis une seule application Windows.**

Disdock est une application Windows native (WPF, sans Electron) qui se connecte en SSH à votre serveur Linux (instance AWS EC2, VPS…) pour y faire tourner vos bots Discord : démarrage/arrêt, console en direct, fichiers, configuration, supervision du serveur et journal d'activité. Les secrets restent sur votre machine, chiffrés pour votre compte Windows. Pas de serveur ? Disdock peut aussi héberger vos bots **sur ce PC Windows**, dans une machine WSL2 qu'il prépare pour vous ([guide](docs/fr/windows-wsl.md)).

Sur le serveur, Disdock dialogue avec **`disdockd`**, un petit agent open source en Go fourni dans ce dépôt (les serveurs équipés de [PufferPanel](https://www.pufferpanel.com/) restent pris en charge). L'interface est entièrement disponible en français et en anglais. La documentation détaillée (en anglais) est dans [docs/](docs/).

### Fonctionnalités (aujourd'hui)

- **Tunnel SSH privé** vers votre serveur : rien n'est exposé sur internet.
- **Ou sans serveur** : vos bots tournent sur ce PC Windows dans une machine Ubuntu WSL2 isolée (gratuit ; tant que le PC est allumé).
- **Bots** : démarrer, arrêter, redémarrer, console en direct avec filtres et recherche.
- **Fichiers** : parcourir, modifier, importer avec gestion des conflits et sauvegardes automatiques.
- **Vérification du token** du bot avant enregistrement, jamais réaffiché.
- **Supervision** : processeur, mémoire, disque, réseau et processus en temps réel.
- **Journal d'activité** chiffré.
- **Secrets** chiffrés avec DPAPI, jamais affichés.
- **Mises à jour** : à chaque nouvelle version publiée, tous les utilisateurs voient un bandeau à l'ouverture. Chaque archive est vérifiée par son empreinte SHA-256 publiée par GitHub ; en cas d'échec au démarrage, la version précédente est restaurée.
- Interface **français / anglais** (Réglages → Préférences).

### Installer

1. Téléchargez `Disdock-Windows-x64.zip` depuis la [dernière publication](https://github.com/fpvs60/disdock/releases/latest).
2. Décompressez-le (par exemple dans `%LOCALAPPDATA%\Programs\Disdock`) et lancez `Disdock.exe`.
3. Au premier lancement, le **guide d'installation** vous accompagne : choix ou création du serveur (instance AWS EC2 en Virginie du Nord, pas à pas pour débutant, aussi en [guide écrit](docs/fr/guide-aws-ec2.md)) ou hébergement **sur ce PC** avec WSL2 ([guide](docs/fr/windows-wsl.md)), connexion SSH avec vérification de l'empreinte du serveur, installation de l'agent et des langages en un clic, puis premier bot. Il reste accessible depuis **Réglages**.

### Agent serveur : disdockd

Il tourne sur votre serveur Linux (systemd) et n'écoute que sur `127.0.0.1` : Disdock l'atteint par le tunnel SSH. Chaque bot a son propre utilisateur Linux et un service isolé (système en lecture seule, plafonds mémoire et CPU) ; ses secrets sont dans un fichier lisible par root seulement ; ses fichiers restent confinés à son dossier.

```sh
curl -fsSLO https://github.com/fpvs60/disdock/releases/latest/download/install.sh
sudo sh install.sh
```

La première installation affiche `DISDOCK_CLIENT_ID` et `DISDOCK_CLIENT_SECRET` : collez-les dans **Disdock → Réglages** (port de l'agent `7745`).

### Modèles de bots

**Ajouter un bot** propose des modèles prêts à démarrer : Node.js et TypeScript (discord.js 14), Python (discord.py 2), Go (discordgo) et Rust (serenity). Chacun a les commandes `/ping` et `/about`, lit `DISCORD_TOKEN` (et `GUILD_ID`, facultatif : serveur de test où les commandes apparaissent tout de suite). Le formulaire signale si le langage manque sur le serveur et comment l'installer.

### Déploiement depuis GitHub

Dans l'onglet **Déploiement GitHub** d'un bot, liez un dépôt et une branche. L'agent contrôle la branche toutes les 20 secondes ; à chaque nouveau commit (le vôtre ou celui d'un agent de code), il récupère le code, applique `disdock.json` s'il existe, lance l'installation sous l'utilisateur du bot et redémarre le bot s'il tournait. Si l'installation échoue ou si le bot plante dans les 20 secondes, il **revient automatiquement à la version précédente**. L'historique permet de remettre n'importe quelle version réussie. Dépôt privé : jeton GitHub « fine-grained » limité à ce dépôt, **Contents en lecture seule**, envoyé une fois au serveur (lisible par root seulement).

### Compiler

```powershell
cd app
.\build.ps1
.\test.ps1
```

### Désinstaller

- Application : supprimez son dossier, et `%LOCALAPPDATA%\Disdock` pour ses réglages.
- Agent : `sudo sh install.sh --uninstall` garde les fichiers des bots et les réglages ; `--uninstall --purge` supprime tout, utilisateurs des bots compris.

### Licence

[MIT](LICENSE)
