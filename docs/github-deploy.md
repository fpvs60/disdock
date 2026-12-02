# Deploying from GitHub

Link a bot to a repository and a branch in its **GitHub deploy** tab. From then on, pushing to that branch — yourself or through a coding agent — updates the bot.

## What happens on a new commit

1. Every 20 seconds the agent runs `git ls-remote` on the branch (this does not count against GitHub API limits).
2. A new commit is fetched into a root-only bare repository on the server (`src.git`).
3. Its files are written into the bot folder. Files deleted by the commit are removed; files that are not in the repository (installed dependencies, `.venv`, `node_modules`, data, `.env`) stay. Symbolic links in the repository are not deployed.
4. `disdock.json` is applied if the repository has one (see below).
5. The install command runs as the bot user; its output appears in the console.
6. If the bot was running, it is restarted and watched for 20 seconds.

If the install command fails, or the bot crashes or restarts in a loop during those 20 seconds, the **previous version is put back** (files, commands, install) and restarted. The failed commit is not retried until a newer commit arrives. Any version that succeeded before can be redeployed from the history.

A stopped bot is updated but not started.

## `disdock.json`

Optional, at the root of the repository:

```json
{
  "runtime": "typescript",
  "install": "npm ci && npm run build && npm prune --omit=dev",
  "start": "node dist/index.js"
}
```

Each field is optional and replaces the bot setting when present. `start` is one line run with `/bin/sh` from the bot folder; `install` may chain commands with `&&`.

## Private repositories

Create a [fine-grained personal access token](https://github.com/settings/personal-access-tokens/new):

- **Repository access**: only select the bot repository;
- **Permissions → Contents**: read-only;
- an expiration date you are comfortable with.

Paste it in the tab once. It is sent to the server, stored root-only next to the bot, passed to `git` through the environment (never on a command line or in a URL), and never shown again. Use **Clear the saved token** to remove it.

## Coding agents

A coding agent only needs push access to the branch. A common setup:

- the agent works on `main` (or opens pull requests that you merge into it);
- the bot follows `main` with automatic deployment;
- broken builds are rolled back automatically, and you can put back any successful version from the history.

For a staging bot, create a second bot that follows a `staging` branch.

## Requirements

`git` on the server (`sudo apt install git`, or tick Git in the setup guide).
