# Developing Offline DAoC

This guide is for people (and AI assistants) who change the code. Players only need
[PLAY.md](PLAY.md).

## Layout

| Where | What |
|---|---|
| `source/server` | OpenDAoC-based server (`Dawn of Light.sln`): game logic, companion bots, autonomous gamebots, tests |
| `source/tools/OfflineDaoc.Launcher` | Windows launcher (server control, bot creation, dashboards) with tests in `OfflineDaoc.Launcher.Tests`. The same program is the new client's launcher in 0.36c. |
| `source/tools/OfflineDaoc.ProgressImport` | Progress transfer tool |
| `source/tools/release-world-defaults.json` | Default owner and level of every keep and the state of every keep door, applied to every release world |
| `source/new-client` | The new client (Godot 4, C#) and its content pipeline. See its [README](../source/new-client/README.md). |
| `source/development-tools` | Navigation mesh builder and pathing source |
| `tools/pet-art`, `tools/asset-tool` | Client art pipeline and the MPK and texture helpers |
| `tools/claude-version` | Small database and client helpers used since 0.33 |

A playable folder has:
- `runtime/server`: server binaries plus `navmesh/`
- `runtime/data/opendaoc.sqlite3.db`: world plus saves
- `runtime/client-opendaoc/app`: the original game client
- `runtime/OfflineDAoC.exe`: the launcher
- `runtime/account.txt`: the local account (made on the first ENTER REALM)
- in 0.36c, `new-client/`: the new client, its engine, its launcher and its settings (see below)

## Build and test

You need the **.NET 10 SDK** on Windows. The playable download bundles only the runtime.

```bash
cp source/server/CoreServer/config/serverconfig.example.xml source/server/CoreServer/config/serverconfig.xml
dotnet build "source/server/Dawn of Light.sln" -c Release
dotnet test source/server/Tests/Tests.csproj -c Release
dotnet test source/tools/OfflineDaoc.Launcher.Tests/OfflineDaoc.Launcher.Tests.csproj -c Release
```

- `serverconfig.xml` is local and ignored by git. The build only needs it to exist.
- Some launcher tests expect that no local DAoC server is running.
- At 0.38 development (2026-11-01): 3,328 server tests and 114 launcher tests pass, 0 fail in both.
  (0.37 shipped with 2,790 server and 107 launcher tests; see [RELEASE VERIFICATION.txt](../RELEASE%20VERIFICATION.txt).)

The new client builds separately; see [source/new-client/README.md](../source/new-client/README.md).

## Deploy a build into a playable folder

1. **Stop everything:** the launcher, the game and the server.
2. **Back up the files you'll replace.**
3. **Copy the server build:** `source/server/Release/lib/GameServer.dll` (and its `.pdb`) goes to
   `runtime/server`, `runtime/server/lib` and `runtime/server/win-x64`.
4. **Copy the launcher build** if you changed it: the `OfflineDAoC.*` files from
   `source/tools/OfflineDaoc.Launcher/bin/Release/net10.0-windows` go to `runtime/` (and, in 0.36c, to
   `new-client/runtime/`).
5. **Test in game.** Automated tests are not a substitute for an in-game check.

## Editions and the custom class

- **The switch:** the server setting `classes / enable_sluaghbinder`
  (`ServerProperties.Properties.ENABLE_SLUAGHBINDER`) is on by default.
- **When it's off:**
  - `AutonomousBotIdentityGenerator` never rolls or lists the Sluaghbinder.
  - The launcher's bot batches skip class 63.
  - Character creation treats the Hibernian Mauler slot as the disabled native class again.
- **The 0.36 database** sets the switch off and removes the Sluaghbinder trainer, the wisp and the
  class's skill rows. The 0.36 client (SHA-256 `f55ed6b0…`, unchanged since 0.35) is the 0.36b client
  without its two Sluaghbinder patches: the normal v0.32 `game.dll` (`67dcf68a…`) with
  `patch_bounty_map_client.py`, `patch_quest_marker_range_client.py`, `patch_classic_warmap_client.py`
  and `patch_quest_journal_button_client.py` applied, in that order.
- **0.36b** uses the Sluaghbinder client `game.dll` (`e1d471bb…`), which relabels the Mauler slot.
- **The launcher** reads the same switch and shows VERSION 0.36b or VERSION 0.36.

## The new client and the shared server (0.36c)

- A 0.36c folder is a 0.36b or 0.36 folder plus `new-client\`:
  - `godot\` (the Godot project with converted content and the built C# network client)
  - `tools\godot_net\` (the Godot .NET engine)
  - `runtime\` (the launcher, plus `server_root.txt` = `..\..\runtime`)
  - `save\` (the new client's settings, keybinds and logs; the engine's `APPDATA`)
- The launcher switches to its new-client mode when `..\godot\project.godot` exists beside it. In that
  mode it runs the server named in `server_root.txt`, reads that folder's `account.txt`, and starts
  the engine with `--path godot -- --server=127.0.0.1 --account=… --password=…` on the game's bundled
  .NET (`tools\dotnet`).
- So both launchers use one server, one database and one account: a character, bot roster and world
  continue from one client to the other. Only one launcher may run at a time (one server, port 10300).
- On a 0.36 game (`classes / enable_sluaghbinder` = `False`) the launcher adds `--custom-class=off`, and the
  new client leaves the Sluaghbinder (class 63) out of character creation (`game/net/server.gd`). The server is
  the same program in both editions, so nothing else differs.
- The progress importer also checks that the new client is closed before it changes a save.

## Releases

This project has no release yet and no release system: the first release will be **0.1**, with its own system to be
written. The plan is a fixed clean world database (the first base: the owner's own game database with his progress
removed) plus numbered world SQL scripts kept in Git. The tables that hold a player's saves are listed in
`source/tools/OfflineDaoc.ProgressImport/progress-policy.json`, and the default keep owners, levels and doors of a
clean world in `source/tools/release-world-defaults.json`. The old builders, patcher and downloader of the original
project's releases (0.2 to 0.37) were removed; they are in the Git history.

## Gamebot guilds

The gamebots found guilds on their own (owner 2026-11-04). The code is in `source/server/GameServer/bots/autonomous`:

| File | What it does |
|---|---|
| `AutonomousGuildFounding.cs` | When a party of eight autonomous bots forms (hooked in `AutonomousBotGroupCoordinator`, after `AUTONOMOUS_GROUP_FORMED`) and all are one realm, level 20+, in no guild, they join the automatic guild of the realm with the fewest members and eight free places (`Capacity` 64), or a new one is founded. `PartyQualifies` and `ChooseGuild` are pure and tested. |
| `AutonomousGuildNames.cs` | Standalone name generator per realm (`Generate(realm, isTaken, random)`): letters and spaces only, at most 30 characters, a numeral is added as a last resort. |
| `AutonomousGuildEmblems.cs` | Standalone emblem generator (`Generate(realm, isTaken, random)`): logo << 9 \| pattern << 7 \| primary << 3 \| secondary, the realm's own logos, a minimum brightness contrast between the two colours, never 0 and never an emblem another guild has. |
| `AutonomousKeepClaims.cs` | Claims keeps for automatic guilds: 30 seconds to 20 minutes after `KeepEvent.KeepTaken`, a guild of the keep's realm with a live bot within 4,500 units, picked at random among those `AbstractGameKeep.GuildClaimRefusal` accepts. |
| `AutonomousBotGuilds.cs` | Membership (a bot is a member in `offline_world_bot_guild`, not in `IGamePlayer.Guild`, so no realm points, merit or guild buffs), `IsAutomatic` / `MarkAutomatic` (table `offline_world_auto_guild`), the join rule for a player's invite, silence in guild chat, deletion of an automatic guild left empty. |

- `Guild.AddPlayer` refuses a player for an automatic guild. A bot of an automatic guild that a player invites moves to the player's guild.
- `AbstractGameKeep.ClaimForGuild(guild)` is the claim without a player; `Claim(player)` calls it.
- The tables `offline_world_bot_guild` and `offline_world_auto_guild` are saved progress (`progress-policy.json`).
- Log lines: `BOT_GUILD_FOUNDED`, `BOT_GUILD_PARTY_JOINED`, `BOT_GUILD_DELETED`, `BOT_GUILD_AUTOMATIC`, `BOT_GUILD_KEEP_CLAIMED`,
  `BOT_GUILD_KEEP_UNCLAIMED`, `BOT_GUILD_KEEP_CLAIM_DROPPED`, and `BOT_GUILDS loaded ... automaticGuilds=N` at startup.
- To see what the generators make: `dotnet test Tests/Tests.csproj -c Release --filter "FullyQualifiedName~ShowSomeGeneratedGuilds" --logger "console;verbosity=detailed"` (an `[Explicit]` test).

## Sharing safely

- **Never commit a played database.** It contains accounts, characters, bot rosters, inventories
  and economy history. Also keep `account.txt`, logs, dumps and backups out of commits.
- **Review before pushing.** Run `git diff --cached` before every push; `.gitignore` is a safety
  net only.
- **Local only:** the default setup is for one PC. Don't expose it to the internet as-is.
