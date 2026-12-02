// Discord bot created with Disdock (Rust + serenity).
// The token comes from the DISCORD_TOKEN variable: set it in Disdock > Configuration.
use std::time::Instant;

use serenity::all::{
    Command, Context, CreateCommand, CreateInteractionResponse, CreateInteractionResponseMessage, EventHandler,
    GatewayIntents, GuildId, Interaction, Ready,
};
use serenity::{async_trait, Client};

struct Handler {
    started: Instant,
}

fn commands() -> Vec<CreateCommand> {
    vec![
        CreateCommand::new("ping").description("Check that the bot answers"),
        CreateCommand::new("about").description("About this bot"),
    ]
}

#[async_trait]
impl EventHandler for Handler {
    async fn ready(&self, ctx: Context, ready: Ready) {
        println!("Logged in as {} in {} server(s)", ready.user.tag(), ready.guilds.len());
        // GUILD_ID (optional) registers the commands instantly in one test server.
        let guild = std::env::var("GUILD_ID").ok().and_then(|g| g.trim().parse::<u64>().ok());
        let result = match guild {
            Some(id) => GuildId::new(id).set_commands(&ctx.http, commands()).await.map(|_| format!("in server {id}")),
            None => Command::set_global_commands(&ctx.http, commands()).await.map(|_| "globally".to_string()),
        };
        match result {
            Ok(where_) => println!("Slash commands registered {where_}"),
            Err(err) => eprintln!("Could not register slash commands: {err}"),
        }
    }

    async fn interaction_create(&self, ctx: Context, interaction: Interaction) {
        let Interaction::Command(command) = interaction else { return };
        let message = match command.data.name.as_str() {
            "ping" => CreateInteractionResponseMessage::new().content("Pong!").ephemeral(true),
            "about" => {
                let minutes = self.started.elapsed().as_secs() / 60;
                let name = ctx.cache.current_user().name.clone();
                CreateInteractionResponseMessage::new()
                    .content(format!("{name} runs on Rust (serenity), hosted with Disdock. Up for {minutes} min."))
            }
            _ => return,
        };
        if let Err(err) = command.create_response(&ctx.http, CreateInteractionResponse::Message(message)).await {
            eprintln!("/{} failed: {err}", command.data.name);
        }
    }
}

// Disdock stops the bot with SIGTERM: disconnect cleanly.
async fn shutdown_signal() {
    #[cfg(unix)]
    {
        let mut term = tokio::signal::unix::signal(tokio::signal::unix::SignalKind::terminate()).expect("signal handler");
        tokio::select! {
            _ = term.recv() => {},
            _ = tokio::signal::ctrl_c() => {},
        }
    }
    #[cfg(not(unix))]
    {
        let _ = tokio::signal::ctrl_c().await;
    }
}

#[tokio::main]
async fn main() {
    let token = match std::env::var("DISCORD_TOKEN") {
        Ok(token) if !token.trim().is_empty() => token,
        _ => {
            eprintln!("DISCORD_TOKEN is not set: add it in Disdock > Configuration.");
            std::process::exit(1);
        }
    };
    let mut client = match Client::builder(&token, GatewayIntents::GUILDS)
        .event_handler(Handler { started: Instant::now() })
        .await
    {
        Ok(client) => client,
        Err(err) => {
            eprintln!("Invalid token: {err}");
            std::process::exit(1);
        }
    };
    let shards = client.shard_manager.clone();
    tokio::spawn(async move {
        shutdown_signal().await;
        println!("Stop requested, disconnecting");
        shards.shutdown_all().await;
    });
    if let Err(err) = client.start().await {
        eprintln!("Login failed: {err}");
        std::process::exit(1);
    }
}
