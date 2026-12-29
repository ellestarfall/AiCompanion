# AI Companion

A companion for Final Fantasy XIV who follows you around, reacts to your emotes, and talks to you by tell. She only exists on your screen, unless you share a sync code with friends who have the plugin too.

## Install

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this, press **+**, then save:

   ```
   https://raw.githubusercontent.com/ellestarfall/AiCompanion/main/repo.json
   ```
3. Type `/xlplugins`, search for **AI Companion** and install it.
4. Open its window and press **Spawn**.

Glamourer is recommended for her look, and needed to see friends' companions as they really look. Penumbra is needed for mods.

## Talking

Send her a tell. For real conversation, paste your own AI key into the window: Muse (Meta), Groq or Gemini. Without one she still understands simple requests. What you say to her is sent to the AI service whose key you use. Never share your keys.

## Seeing each other's companions

Paste the same **Sync Code** as your friends. You'll see their companions whenever those friends are near you.

- Works for: where she is, how she moves, her emotes, and her Glamourer look.
- Doesn't work for: Penumbra mods, and what she says.
- Everything is encrypted with your code before it leaves your PC. The server can't read it and stores nothing. Anyone with the code can join, so keep it between friends.

## Running the sync server

One person per group of friends needs to do this once. It runs on Cloudflare's free plan.

[![Deploy to Cloudflare](https://deploy.workers.cloudflare.com/button)](https://deploy.workers.cloudflare.com/?url=https://github.com/ellestarfall/AiCompanion/tree/main/server)

When it's done, open the address it gives you (it ends in `workers.dev`), copy it, and paste it into the **Sync Code** box. That makes a new code and copies it, ready to send to your friends.

## Good to know

This is an unofficial plugin made with a lot of help from AI. It isn't connected to Square Enix. Third-party tools are against the game's terms of service, so use it at your own risk.
