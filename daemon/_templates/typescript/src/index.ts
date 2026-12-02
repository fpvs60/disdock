// Discord bot created with Disdock (TypeScript + discord.js).
// The token comes from the DISCORD_TOKEN variable: set it in Disdock > Configuration.
import { Client, Events, GatewayIntentBits, MessageFlags, REST, Routes, SlashCommandBuilder } from 'discord.js';

const token = process.env.DISCORD_TOKEN;
if (!token) {
  console.error('DISCORD_TOKEN is not set: add it in Disdock > Configuration.');
  process.exit(1);
}

const commands = [
  new SlashCommandBuilder().setName('ping').setDescription('Check that the bot answers'),
  new SlashCommandBuilder().setName('about').setDescription('About this bot'),
];

const client = new Client({ intents: [GatewayIntentBits.Guilds] });

client.once(Events.ClientReady, async (ready) => {
  console.log(`Logged in as ${ready.user.tag} in ${ready.guilds.cache.size} server(s)`);
  // GUILD_ID (optional) registers the commands instantly in one test server.
  const guild = process.env.GUILD_ID;
  const route = guild
    ? Routes.applicationGuildCommands(ready.application.id, guild)
    : Routes.applicationCommands(ready.application.id);
  try {
    await new REST().setToken(token).put(route, { body: commands.map((c) => c.toJSON()) });
    console.log(`Slash commands registered ${guild ? `in server ${guild}` : 'globally'}`);
  } catch (err) {
    console.error('Could not register slash commands:', (err as Error).message);
  }
});

client.on(Events.InteractionCreate, async (interaction) => {
  if (!interaction.isChatInputCommand()) return;
  try {
    if (interaction.commandName === 'ping') {
      await interaction.reply({ content: `Pong! ${Math.max(0, Math.round(client.ws.ping))} ms`, flags: MessageFlags.Ephemeral });
    } else if (interaction.commandName === 'about') {
      await interaction.reply(`${client.user?.username} runs on Node.js ${process.version} (TypeScript), hosted with Disdock. Up for ${uptime()}.`);
    }
  } catch (err) {
    console.error(`/${interaction.commandName} failed:`, err);
  }
});

function uptime(): string {
  const s = Math.floor(process.uptime());
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  return h ? `${h} h ${m} min` : `${m} min`;
}

// Disdock stops the bot with SIGTERM: disconnect cleanly.
for (const signal of ['SIGTERM', 'SIGINT'] as const) {
  process.once(signal, async () => {
    console.log(`${signal} received, disconnecting`);
    await client.destroy();
    process.exit(0);
  });
}

client.login(token).catch((err: Error) => {
  console.error('Login failed:', err.message);
  process.exit(1);
});
