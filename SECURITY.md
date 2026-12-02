# Security

## Reporting a vulnerability

Please **do not open a public issue**. Use GitHub's private reporting: *Security → Report a vulnerability* on this repository. Include the version, what an attacker can do and how to reproduce it. You will get an answer as soon as possible; fixes are released with a note in the changelog.

## Security model

- **Network**: the agent listens on `127.0.0.1` only and rejects non-local `Host` headers. The app reaches it through SSH with strict host key checking; nothing else needs to be open on the server.
- **First SSH connection**: the setup guide shows the server key fingerprints so you can compare them with the EC2 system log before trusting them.
- **App secrets**: settings, the agent secret, GitHub tokens for updates, file backups and the activity log are encrypted with Windows DPAPI for your Windows account.
- **Agent access**: OAuth2 client credentials; only a SHA-256 of each secret is stored, access tokens expire after one hour.
- **Bots**: one Linux user and one hardened systemd service per bot (read-only system, private `/tmp`, no new privileges, resource caps). A bot cannot read its own secrets file, other bots or the agent settings.
- **Files**: every file access from the app is confined to the bot folder with Go's `os.Root` (no `..`, no symbolic link escape).
- **Deployments**: Git runs as root on a root-only repository; files are written through the same confinement; symbolic links are not deployed; private repository tokens are root-only and passed to Git through the environment.
- **Updates**: the app archive is checked against the SHA-256 digest published by GitHub and its manifest; the agent installer checks the binary checksum.

## Out of scope

- A compromised Windows account or server root.
- Code you deploy as a bot: it runs with that bot's user and network access.
