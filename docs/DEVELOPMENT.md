# Developing Offline DAoC

This guide is for people (and AI assistants) who change the code.

## The most important rule: PvE changes never touch the RvR

A change made for a PvE situation (leveling groups, camps, pulls, level windows, solo grinding) must never change how the bots
behave in RvR (owner 2026-11-17). Many paths are shared: the camp planner (`SelectCamp`) serves every dynamic group, RvR parties
included. Gate the PvE rule on the objective, keep the RvR branch exactly as it was in its own function, and pin the old RvR result
with a test (`UT_AutonomousGroupTargetPolicy` does it for the level windows). The full rule is in [AGENTS.md](../AGENTS.md).

## Layout

| Where | What |
|---|---|
| `source/server` | OpenDAoC-based server (`Dawn of Light.sln`): game logic, companion bots, autonomous gamebots, tests |
| `source/tools/OfflineDaoc.Dashboard.Desktop` | Windows dashboard (server control, bot creation, RvR views, ENTER REALM). The old launcher was removed on 2026-11-11. |
| `source/tools/OfflineDaoc.Dashboard.Client` | The client-only program for a computer that only plays (own .NET, offered by the web dashboard as a zip) |
| `source/tools/OfflineDaoc.ProgressImport` | Progress transfer tool |
| `source/tools/release-world-defaults.json` | Default owner and level of every keep and the state of every keep door, applied to every release world |
| `source/development-tools` | Navigation mesh builder and pathing source |
| `tools/pet-art`, `tools/asset-tool` | Client art pipeline and the MPK and texture helpers |
| `tools/claude-version` | Small database and client helpers used since 0.33 |

A playable folder has:
- `runtime/server`: server binaries plus `navmesh/`
- `runtime/data/opendaoc.sqlite3.db`: world plus saves
- `runtime/client-opendaoc/app`: the original game client
- `runtime/dashboard`: the dashboard (`OfflineDaoc.Dashboard.Desktop.exe`)
- `runtime/account.txt`: the local account (made on the first ENTER REALM)

## Build and test

You need the **.NET 10 SDK** on Windows. The playable download bundles only the runtime.

```bash
cp source/server/CoreServer/config/serverconfig.example.xml source/server/CoreServer/config/serverconfig.xml
dotnet build "source/server/Dawn of Light.sln" -c Release
dotnet test source/server/Tests/Tests.csproj -c Release
```

- `serverconfig.xml` is local and ignored by git. The build only needs it to exist.
- The dashboard has no automated tests (the launcher's tests were removed with it on 2026-11-11).
- At 0.1 development (2026-11-16): 4,288 server tests passed, 0 failed. (The original project's 0.37 shipped with 2,790.)

## Deploy a build into a playable folder

1. **Stop everything:** the dashboard, the game and the server.
2. **Back up the files you'll replace.**
3. **Copy the server build:** `source/server/Release/lib/GameServer.dll` (and its `.pdb`) goes to
   `runtime/server`, `runtime/server/lib` and `runtime/server/win-x64`.
4. **Copy the dashboard build** if you changed it: the files from
   `source/tools/OfflineDaoc.Dashboard.Desktop/bin/Release/net10.0-windows` go to `runtime/dashboard`.
   The web pages (`Web/app`) are copied to `runtime/dashboard/web`; they need no stop, a page reload shows them. The client-only program
   (`source/tools/OfflineDaoc.Dashboard.Client`, built with `dotnet build -c Release`) is mirrored from `bin/Release/net10.0-windows/win-x64` to `runtime/dashboard-client`.
5. **Test in game.** Automated tests are not a substitute for an in-game check.

## Editions and the custom class

- **The switch:** the server setting `classes / enable_sluaghbinder`
  (`ServerProperties.Properties.ENABLE_SLUAGHBINDER`) is on by default.
- **When it's off:**
  - `AutonomousBotIdentityGenerator` never rolls or lists the Sluaghbinder.
  - The dashboard's bot batches skip class 63.
  - Character creation treats the Hibernian Mauler slot as the disabled native class again.
- **The 0.36 database** sets the switch off and removes the Sluaghbinder trainer, the wisp and the
  class's skill rows. The 0.36 client (SHA-256 `f55ed6b0…`, unchanged since 0.35) is the 0.36b client
  without its two Sluaghbinder patches: the normal v0.32 `game.dll` (`67dcf68a…`) with
  `patch_bounty_map_client.py`, `patch_quest_marker_range_client.py`, `patch_classic_warmap_client.py`
  and `patch_quest_journal_button_client.py` applied, in that order.
- **0.36b** uses the Sluaghbinder client `game.dll` (`e1d471bb…`), which relabels the Mauler slot.
- **The dashboard** reads the same switch and shows VERSION 0.36b or VERSION 0.36.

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
