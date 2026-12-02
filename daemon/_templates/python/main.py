# Discord bot created with Disdock (Python + discord.py).
# The token comes from the DISCORD_TOKEN variable: set it in Disdock > Configuration.
import logging
import os
import platform
import sys
import time

import discord
from discord import app_commands

TOKEN = os.environ.get("DISCORD_TOKEN")
if not TOKEN:
    print("DISCORD_TOKEN is not set: add it in Disdock > Configuration.", file=sys.stderr)
    sys.exit(1)

GUILD_ID = os.environ.get("GUILD_ID", "").strip()
STARTED = time.monotonic()


class Bot(discord.Client):
    def __init__(self) -> None:
        super().__init__(intents=discord.Intents.default())
        self.tree = app_commands.CommandTree(self)

    async def setup_hook(self) -> None:
        # GUILD_ID (optional) registers the commands instantly in one test server.
        try:
            if GUILD_ID:
                guild = discord.Object(id=int(GUILD_ID))
                self.tree.copy_global_to(guild=guild)
                await self.tree.sync(guild=guild)
                print(f"Slash commands registered in server {GUILD_ID}", flush=True)
            else:
                await self.tree.sync()
                print("Slash commands registered globally", flush=True)
        except Exception as error:  # a wrong GUILD_ID must not stop the bot
            print(f"Could not register slash commands: {error}", file=sys.stderr, flush=True)


bot = Bot()


@bot.event
async def on_ready() -> None:
    print(f"Logged in as {bot.user} in {len(bot.guilds)} server(s)", flush=True)


@bot.tree.command(description="Check that the bot answers")
async def ping(interaction: discord.Interaction) -> None:
    await interaction.response.send_message(f"Pong! {round(bot.latency * 1000)} ms", ephemeral=True)


@bot.tree.command(description="About this bot")
async def about(interaction: discord.Interaction) -> None:
    minutes = int(time.monotonic() - STARTED) // 60
    uptime = f"{minutes // 60} h {minutes % 60} min" if minutes >= 60 else f"{minutes} min"
    await interaction.response.send_message(
        f"{bot.user.name} runs on Python {platform.python_version()} (discord.py {discord.__version__}), "
        f"hosted with Disdock. Up for {uptime}."
    )


if __name__ == "__main__":
    try:
        bot.run(TOKEN, log_level=logging.INFO)
    except discord.LoginFailure as error:
        print(f"Login failed: {error} Check DISCORD_TOKEN in Disdock > Configuration.", file=sys.stderr)
        sys.exit(1)
