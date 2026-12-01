# Disdock

**Manage, deploy and monitor your Discord bots on your own server, from one Windows app.**

*[Version française plus bas](#français)*

Disdock is a native Windows app (WPF, no Electron) that connects to your own Linux server (an AWS EC2 instance, a VPS…) over SSH and lets you run your Discord bots there: start/stop, live console, files, configuration, server monitoring, and an activity log. Secrets stay on your machine, encrypted for your Windows account.

> **Status: early development (0.1).** The app works today with a server running [PufferPanel](https://www.pufferpanel.com/). The roadmap below replaces that dependency with `disdockd`, a small open-source agent that Disdock installs on your server.

## Features (today)

- **Private SSH tunnel** to your server: nothing is exposed to the internet.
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
| 2 | `disdockd`: Go agent on the server (systemd), one isolated service per bot, logs, metrics |
| 3 | Bot templates: Node.js, TypeScript, Python, Go, Rust |
| 4 | GitHub integration: link a repo/branch, automatic deploy on push (agent polls GitHub), rollback |
| 5 | First-run guide: create/connect the EC2 instance, SSH key, install `disdockd`, first bot |
| 6 | Polish, docs, 1.0 |

## Install

1. Download `Disdock-Windows-x64.zip` from the [latest release](https://github.com/fpvs60/disdock/releases/latest).
2. Extract it anywhere (for example `%LOCALAPPDATA%\Programs\Disdock`) and run `Disdock.exe`.
3. Requires Windows 10/11 with .NET Framework 4.8 (built in).

## Build from source

No SDK needed: Disdock compiles with the C# compiler shipped with Windows.

```powershell
cd app
.\build.ps1        # → app\dist\Disdock.exe
.\test.ps1         # logic suites + WPF self-test at 4 window sizes
```

## Publishing a release (maintainers)

1. Bump `AssemblyVersion` / `AssemblyFileVersion` in `app/Program.cs` (for example `0.2.0.0`).
2. Push a tag with the same version: `git tag v0.2.0 && git push origin v0.2.0`.
3. The release workflow builds, tests, packages `Disdock-Windows-x64.zip` (with a SHA-256 manifest) and publishes the release. Users get the update banner the next time they open Disdock.

## Security

- Disdock only talks to your server through the SSH tunnel and to `api.github.com` for updates.
- Never commit tokens, `.env` files or `.pem` keys; the `.gitignore` blocks the usual ones.
- Found a vulnerability? Please open a private security advisory on GitHub instead of a public issue.

## License

[MIT](LICENSE)

---

## Français

**Gérez, déployez et surveillez vos bots Discord sur votre propre serveur, depuis une seule application Windows.**

Disdock est une application Windows native (WPF, sans Electron) qui se connecte en SSH à votre serveur Linux (instance AWS EC2, VPS…) pour y faire tourner vos bots Discord : démarrage/arrêt, console en direct, fichiers, configuration, supervision du serveur et journal d'activité. Les secrets restent sur votre machine, chiffrés pour votre compte Windows.

> **État : développement initial (0.1).** L'application fonctionne aujourd'hui avec un serveur équipé de [PufferPanel](https://www.pufferpanel.com/). La feuille de route remplace cette dépendance par `disdockd`, un petit agent open source que Disdock installe sur votre serveur.

### Fonctionnalités (aujourd'hui)

- **Tunnel SSH privé** vers votre serveur : rien n'est exposé sur internet.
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

### Compiler

```powershell
cd app
.\build.ps1
.\test.ps1
```

### Licence

[MIT](LICENSE)
