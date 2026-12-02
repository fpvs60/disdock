// Discord bot created with Disdock (Go + discordgo).
// The token comes from the DISCORD_TOKEN variable: set it in Disdock > Configuration.
package main

import (
	"fmt"
	"log"
	"os"
	"os/signal"
	"runtime"
	"syscall"
	"time"

	"github.com/bwmarrin/discordgo"
)

var commands = []*discordgo.ApplicationCommand{
	{Name: "ping", Description: "Check that the bot answers"},
	{Name: "about", Description: "About this bot"},
}

func main() {
	log.SetFlags(0)
	token := os.Getenv("DISCORD_TOKEN")
	if token == "" {
		fmt.Fprintln(os.Stderr, "DISCORD_TOKEN is not set: add it in Disdock > Configuration.")
		os.Exit(1)
	}
	started := time.Now()

	s, err := discordgo.New("Bot " + token)
	if err != nil {
		log.Fatalf("Invalid token: %v", err)
	}
	s.Identify.Intents = discordgo.IntentsGuilds

	s.AddHandler(func(s *discordgo.Session, r *discordgo.Ready) {
		log.Printf("Logged in as %s in %d server(s)", r.User.String(), len(r.Guilds))
		// GUILD_ID (optional) registers the commands instantly in one test server.
		guild := os.Getenv("GUILD_ID")
		if _, err := s.ApplicationCommandBulkOverwrite(r.User.ID, guild, commands); err != nil {
			log.Printf("Could not register slash commands: %v", err)
		} else if guild != "" {
			log.Printf("Slash commands registered in server %s", guild)
		} else {
			log.Print("Slash commands registered globally")
		}
	})

	s.AddHandler(func(s *discordgo.Session, i *discordgo.InteractionCreate) {
		if i.Type != discordgo.InteractionApplicationCommand {
			return
		}
		var data discordgo.InteractionResponseData
		switch name := i.ApplicationCommandData().Name; name {
		case "ping":
			data = discordgo.InteractionResponseData{
				Content: fmt.Sprintf("Pong! %d ms", s.HeartbeatLatency().Milliseconds()),
				Flags:   discordgo.MessageFlagsEphemeral,
			}
		case "about":
			up := time.Since(started).Round(time.Minute)
			data = discordgo.InteractionResponseData{
				Content: fmt.Sprintf("%s runs on %s (discordgo), hosted with Disdock. Up for %s.", s.State.User.Username, runtime.Version(), up),
			}
		default:
			return
		}
		err := s.InteractionRespond(i.Interaction, &discordgo.InteractionResponse{Type: discordgo.InteractionResponseChannelMessageWithSource, Data: &data})
		if err != nil {
			log.Printf("/%s failed: %v", i.ApplicationCommandData().Name, err)
		}
	})

	if err := s.Open(); err != nil {
		log.Fatalf("Login failed: %v", err)
	}

	// Disdock stops the bot with SIGTERM: disconnect cleanly.
	stop := make(chan os.Signal, 1)
	signal.Notify(stop, syscall.SIGTERM, os.Interrupt)
	sig := <-stop
	log.Printf("%s received, disconnecting", sig)
	s.Close()
}
