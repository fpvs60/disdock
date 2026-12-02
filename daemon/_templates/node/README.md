# Discord bot (Node.js)

Created with [Disdock](https://github.com/fpvs60/disdock).

- `index.js`: the bot (discord.js 14), with `/ping` and `/about`.
- Variables (Disdock → Configuration): `DISCORD_TOKEN` (required), `GUILD_ID` (optional: test server where slash commands appear instantly; without it they are global).
- Disdock runs `npm ci --omit=dev` when you click **Install dependencies**, then `node index.js` on **Start**.

Add a command: add a `SlashCommandBuilder` to `commands` and handle its name in the `InteractionCreate` listener.
