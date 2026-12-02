# Discord bot (Python)

Created with [Disdock](https://github.com/fpvs60/disdock).

- `main.py`: the bot (discord.py 2), with `/ping` and `/about`.
- `requirements.txt`: dependencies, installed in `.venv/` by **Install dependencies**.
- Variables (Disdock → Configuration): `DISCORD_TOKEN` (required), `GUILD_ID` (optional: test server where slash commands appear instantly; without it they are global).

On Debian/Ubuntu servers the virtual environment needs the `python3-venv` package (`sudo apt install python3-venv`).
