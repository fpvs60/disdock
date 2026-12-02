# Discord bot (TypeScript)

Created with [Disdock](https://github.com/fpvs60/disdock).

- `src/index.ts`: the bot (discord.js 14), with `/ping` and `/about`. Compiled to `dist/` by `npm run build`.
- Variables (Disdock → Configuration): `DISCORD_TOKEN` (required), `GUILD_ID` (optional: test server where slash commands appear instantly; without it they are global).
- **Install dependencies** runs `npm ci`, compiles, then removes development packages. Run it again after each code change, then **Restart**.
