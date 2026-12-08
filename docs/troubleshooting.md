# Troubleshooting

## Connecting

| Symptom | Cause and fix |
|---|---|
| *Windows lets other accounts read the .pem key* / `UNPROTECTED PRIVATE KEY FILE` | Use **Fix key permissions** in the setup guide, or run `icacls key.pem /inheritance:r /grant:r "%USERNAME%:R"`. |
| *The server refuses the key* / `Permission denied (publickey)` | Wrong user (`ubuntu` on Ubuntu, `admin` on Debian, `ec2-user` on Amazon Linux) or a key from another instance. |
| *Cannot connect* / timeout / *Your current public IP address is …* | Instance stopped, wrong IP, or the security group does not allow SSH from your current IP. Home IPs change: the setup guide shows your current IP; in [Security groups](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#SecurityGroups:) edit the SSH inbound rule to "My IP". Without an Elastic IP, the server IP changes after a stop/start. Full walkthrough: [AWS server guide](aws-ec2-guide.md). |
| *The server identity changed* | You recreated the instance at the same address: remove its old line from `%USERPROFILE%\.ssh\known_hosts`, then connect again. If you did not recreate it, stop and investigate. |
| *The tunnel is open, but the agent does not answer* | `sudo systemctl status disdockd` on the server; check the agent port in Settings (7745 by default). |
| *Authentication refused by the agent* | The id/secret in Settings do not match an access on the server. Create one: `sudo disdockd client add -name "My PC" && sudo systemctl restart disdockd`, or run the setup guide again. |

## Bots

| Symptom | Cause and fix |
|---|---|
| `DISCORD_TOKEN is not set` | Paste the token in **Configuration**, then restart. |
| `Login failed` / `Authentication failed` / `Improper token` | Reset the token in the Discord Developer Portal (your application → Bot → Reset Token) and save it again. |
| Slash commands do not appear | Global commands can take a while. Set `GUILD_ID` to a test server ID in Configuration for instant registration, then restart. |
| `node: not found`, `cargo: not found`… | The language is missing on the server. The New bot form and `disdockd template list` say what to install. |
| `python3 -m venv` fails | `sudo apt install python3-venv`. |
| Rust build killed or very slow | The first `cargo build` needs time and memory; use at least a 2 GB instance (t3.small). |
| The bot restarts in a loop | Read the console: the bot crashes on start. systemd retries every 5 seconds, up to 10 times in 5 minutes. |

## Deployments

| Symptom | Cause and fix |
|---|---|
| *repository or branch not found, or private without a valid token* | Check `owner/name` and the branch; for a private repository, a fine-grained token with Contents: read on that repository. |
| *Last commit rejected* | The install failed or the bot crashed after the restart: the error is in the history, details in the console. Push a fix; the previous version stays online meanwhile. |
| *git is not installed on the server* | `sudo apt install git`. |

## Logs on the server

```sh
journalctl -u disdockd -n 100            # the agent
journalctl -u disdock-bot-<id> -n 100    # a bot (the id is in the bot list of the API)
journalctl -u disdock-build-<id> -n 100  # its last install command
disdockd template list                    # runtimes present on the server
```

## Removing the agent

```sh
sudo sh install.sh --uninstall           # keeps bot files in /var/lib/disdock and settings in /etc/disdock
sudo sh install.sh --uninstall --purge   # deletes everything, including bot users
```
