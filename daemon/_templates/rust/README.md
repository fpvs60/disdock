# Discord bot (Rust)

Created with [Disdock](https://github.com/fpvs60/disdock).

- `src/main.rs`: the bot (serenity 0.12), with `/ping` and `/about`.
- **Install dependencies** runs `cargo build --release`: the first build downloads and compiles the dependencies and can take several minutes on a small server. Run it again after each code change, then **Restart**.
- Variables (Disdock → Configuration): `DISCORD_TOKEN` (required), `GUILD_ID` (optional: test server where slash commands appear instantly; without it they are global).
