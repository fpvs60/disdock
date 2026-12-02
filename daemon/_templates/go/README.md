# Discord bot (Go)

Created with [Disdock](https://github.com/fpvs60/disdock).

- `main.go`: the bot (discordgo), with `/ping` and `/about`.
- **Install dependencies** runs `go build -o bot .`; run it again after each code change, then **Restart**.
- Variables (Disdock → Configuration): `DISCORD_TOKEN` (required), `GUILD_ID` (optional: test server where slash commands appear instantly; without it they are global).
