# Customize Offline DAoC with your own AI assistant

You can make Offline DAoC your own with an AI coding assistant such as Claude Code or Codex. You
don't need the author's permission to fork it.

## 1. Get your own copy

1. **Fork it:** click **Fork** on this GitHub page, then clone your fork, or use **Code > Download
   ZIP**.
2. **Get a playable folder:** the source alone isn't the playable game. This project has no public release
   yet; until then you need a playable folder of your own.
3. **Keep two folders:** the source checkout, where you edit code, and a separate playable folder,
   where you test builds.

## 2. Start your assistant with this prompt

> This is my fork of Offline DAoC, a single-player DAoC server with autonomous gamebots and
> companion bots. Read AGENTS.md and docs/DEVELOPMENT.md first. My source checkout is this folder;
> my playable game is at [path to playable folder]. Look at the current code before changing it.
> Don't start the server or replace files in the playable folder without asking me. Follow the
> project's install procedure (AGENTS.md and docs/WORKFLOW-AND-COMMANDS.md, section 6) instead of
> copying files by hand. Protect my account, characters, bots, items, coins and saves. Build and run
> the tests separately, make only the change I ask for, and tell me exactly what changed and how it
> was verified. The change I want is: [describe it].

## 3. Where things live

| To change… | Look in |
|---|---|
| Autonomous gamebot goals, camps, groups, travel | `source/server/GameServer/bots/autonomous` |
| Companion bots and class combat AI | `source/server/GameServer/bots` |
| Commands, combat, spells, pets | `source/server/GameServer` |
| The desktop and web dashboard (it replaced the launcher) | `source/tools/OfflineDaoc.Dashboard.Desktop` (the web pages are in `Web/app`) |
| The client-only program of a PC that only plays | `source/tools/OfflineDaoc.Dashboard.Client` |
| Armor Set Studio | `source/tools/OfflineDaoc.ArmorSets`, `OfflineDaoc.ArmorSets.Core` |
| Pet art, weapons, spell effects | `tools/pet-art` (see its README) |
| World data (spawns, spells, items) | the playable folder's `runtime/data/opendaoc.sqlite3.db`. Write changes as a script with a backup, and never commit a played database |

## Good habits

- **Test on a copy.** Use a copy of your playable folder, or at least back up
  `runtime/data/opendaoc.sqlite3.db` first.
- **Install with the project's script.** If the checkout has `tools/dev-workflow/install.ps1`, use it as
  [docs/WORKFLOW-AND-COMMANDS.md](WORKFLOW-AND-COMMANDS.md) section 6 explains: it bumps the build counters, builds and tests, copies
  with SHA-256 checks, reopens the dashboard, starts the server and pushes. It never copies over a running server. This project keeps
  no backup copies of `GameServer.dll`/`.pdb` (owner decision); the hash check is the safety net.
- **Commit only source.** Commit source changes to your fork, not files from your playable folder.
- **Verify in game.** Say what was tested in game and what was only covered by automated tests.
- **Keep the licenses and credits** ([THIRD_PARTY.md](../THIRD_PARTY.md)). A pull request to this
  project is a proposal; it won't merge by itself.
