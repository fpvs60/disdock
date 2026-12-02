# disdockd HTTP API

The agent listens on a loopback address only (default `127.0.0.1:7745`); clients reach it through an SSH tunnel. Requests whose `Host` header is not local get `403`. Bodies are JSON unless stated otherwise. Errors look like `{"error": "message"}`.

| Code | Meaning |
|---|---|
| 400 | Invalid input (the message says what) |
| 401 | Missing, wrong or expired token |
| 404 | Unknown bot, file or template |
| 409 | Another action, install or deployment is running for this bot |
| 501 | Not supported by disdockd (console input) |

## Authentication

```http
POST /oauth2/token
Content-Type: application/x-www-form-urlencoded

grant_type=client_credentials&client_id=dd_…&client_secret=…
```

```json
{"access_token": "…", "token_type": "Bearer", "expires_in": 3600}
```

Send `Authorization: Bearer <access_token>` on every `/api/…` request. Create accesses on the server with `sudo disdockd client add -name "My PC"` (the secret is printed once), then `sudo systemctl restart disdockd`.

`GET /` needs no token and returns `{"name": "disdockd", "version": "v1.0.0"}`.

## Bots

| Method and path | Description |
|---|---|
| `GET /api/servers` | List: `{"servers": [{"id", "name", "runtime", "start", "install", "created"}], "metadata": {"paging": {"total"}}}` |
| `POST /api/servers` | Create. Body: `{"name", "runtime", "start", "install"}` or `{"template": "node", "name"}` (template defaults, overridable). Returns `201` with the bot. |
| `GET /api/servers/{id}` | One bot |
| `PUT /api/servers/{id}` | Change `name`, `runtime`, `start`, `install` (any subset) |
| `DELETE /api/servers/{id}` | Stop, remove the service, the files and the bot user. `204` |
| `GET /api/servers/{id}/status` | `{"running": bool, "installing": bool, "state": "active"}` |
| `GET /api/servers/{id}/stats` | `{"memory": bytes, "cpu": percent}` (CPU since the previous call) |
| `POST /api/servers/{id}/start` | Write the unit, enable it at boot, start. `204` |
| `POST /api/servers/{id}/restart` | Same, with restart. `204` |
| `POST /api/servers/{id}/stop` | Stop and disable at boot. `204` |
| `POST /api/servers/{id}/install` | Run the install command as the bot user, in the background. `202` |

`runtime` is one of `node`, `typescript`, `python`, `go`, `rust`, `custom`. `start` is one line run with `/bin/sh` from the bot folder.

## Console

`GET /api/servers/{id}/console?time=<cursor>` returns the bot and install logs written after the cursor (microseconds, opaque): `{"logs": ["line", …], "epoch": <next cursor>}`. `time=0` returns the last 300 lines. `POST …/console` returns `501`: bots read their settings from variables.

## Variables

- `GET /api/servers/{id}/data` → `{"data": {"DISCORD_TOKEN": {"value": "…", "display": "…", "type": "password", "userEditable": true}, …}}`
- `POST /api/servers/{id}/data` with `{"KEY": value, …}` (text on one line, number or boolean). Unknown keys are added. The environment file is rewritten; restart the bot to apply.

## Files

Paths are relative to the bot folder, each segment URL-encoded.

| Method and path | Description |
|---|---|
| `GET /api/servers/{id}/file/{path}` | Folder: JSON list `[{"name", "isFile", "size", "modifyTime", "extension"}]`. File: its bytes. |
| `PUT /api/servers/{id}/file/{path}` | Write the request body (64 MiB max), atomically. `?folder=true` creates a folder. |
| `DELETE /api/servers/{id}/file/{path}` | Delete a file or a folder and its content. The bot root cannot be deleted. |

## Templates

`GET /api/templates` → `{"templates": [{"id", "name", "description", "runtime", "start", "install", "requires", "hint", "variables", "available", "missing"}]}`. `available` is false when a required command (`node`, `python3`, `go`, `cargo`…) is missing on the server; `hint` says how to install it.

## GitHub source and deployments

| Method and path | Description |
|---|---|
| `GET /api/servers/{id}/source` | `{"linked": false, "git": bool}` or the link: `repo`, `branch`, `auto`, `hasToken`, `deployed`, `failed`, `deploying`, `lastCheck`, `remote`, `checkError`, `history` |
| `PUT /api/servers/{id}/source` | `{"repo": "owner/name", "branch": "main", "auto": true, "token": "…", "clearToken": false}`. The token is never returned. |
| `DELETE /api/servers/{id}/source` | Unlink; files stay. `204` |
| `POST /api/servers/{id}/deploy` | Deploy the branch head, or `{"sha": "<40 hex>"}` to put back a version that succeeded before. `202` |

History entries: `{"sha", "message", "author", "at", "trigger": "push|manual|rollback", "status": "running|success|failed", "error"}`.

## Command line

```
disdockd serve [-config PATH]
disdockd init [-config PATH] [-listen ADDR] [-name NAME]
disdockd client add [-name NAME] | disdockd client list
disdockd metrics [-once]
disdockd template list | disdockd template export ID DIR
disdockd version
```
