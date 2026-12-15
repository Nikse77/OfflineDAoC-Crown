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
| `source/tools/OfflineDaoc.Dashboard.Tests` | Tests of the desktop and web dashboard and of the client-only program |
| `source/tools/OfflineDaoc.ArmorSets*` | Armor Set Studio (own component `studio`) and its tests; see [ARMOR-SET-STUDIO.md](ARMOR-SET-STUDIO.md) |
| `source/tools/progress-policy.json` | The tables that hold a player's saved progress (a release empties them) |
| `source/tools/release-world-defaults.json` | Default owner and level of every keep and the state of every keep door, applied to every release world |
| `source/development-tools` | Navigation mesh builder and pathing source |
| `tools/pet-art`, `tools/asset-tool` | Client art pipeline and the MPK and texture helpers |
| `tools/claude-version` | World database scripts (run with the server stopped; `--db <path>` from the repository) |
| `tools/dev-workflow` | The installer (`install.ps1`), the version counters (`version.ps1`) and the server stop/start scripts |

A playable folder has:
- `runtime/server`: server binaries plus `navmesh/`
- `runtime/data/opendaoc.sqlite3.db`: world plus saves
- `runtime/client-opendaoc/app`: the original game client
- `runtime/dashboard`: the dashboard (`OfflineDaoc.Dashboard.Desktop.exe`)
- `runtime/account.txt`: the local account (made on the first ENTER REALM)

## Build and test

You need the **.NET 10 SDK** on Windows. The playable download bundles only the runtime. **Compile and run the tests only inside
`installa`, with the server stopped** (it holds about 6.5 GB; a build started beside it was killed for lack of memory on the 15 GB server PC).

> Build and tests are run by `install.ps1` on `installa`. Do not run them for a commit-only request; a commit authorizes only the
> commit. The dashboard/client-only tests are the only exception.

```bash
# one-time on a fresh checkout: the build only needs this file to exist
cp source/server/CoreServer/config/serverconfig.example.xml source/server/CoreServer/config/serverconfig.xml

cd source/server
dotnet build Tests/Tests.csproj -c Release --nologo -v q     # want "Errori: 0"
dotnet test  Tests/Tests.csproj -c Release --no-build --nologo   # want "Non superati: 0"
```

- The Tests project builds `GameServer` and the other server projects. The product that gets installed is
  `source/server/build/Tests/Release/lib/GameServer.dll` (and its `.pdb`). The solution `Dawn of Light.sln` also builds, but the
  workflow always uses `Tests.csproj` so the installed file and the tested file are the same.
- The dashboards and the client-only program have their own tests (`source/tools/OfflineDaoc.Dashboard.Tests`), and so has
  Armor Set Studio (`source/tools/OfflineDaoc.ArmorSets.Tests`); the studio's may run while the server runs.

## Install into a playable folder

The only supported path is `tools/dev-workflow/install.ps1` (owner 2026-11-23). When the owner says **"installa"**, the assistant
first runs the read-only detection, decides which components changed, then runs the installer from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Detect
# then one of:
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components server
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components dashboard
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components client
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components studio
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components both
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components all
```

The script:

1. bumps and commits the version (`VERSION` plus `VERSION.SERVER`/`VERSION.DASHBOARD`/`VERSION.CLIENT`/`VERSION.STUDIO`; see
   [WORKFLOW-AND-COMMANDS.md](WORKFLOW-AND-COMMANDS.md), section 5.1);
2. stops the server when it is installed and closes the dashboard when it is installed; a client-only install leaves both running;
3. builds and tests the server, or builds the dashboard and/or the client-only program;
4. copies with SHA-256 checks (no backup copies: owner decision), including `CoreBase`/`CoreDatabase`/`CoreServer` when their source
   changed;
5. reopens the dashboard and starts the server for a server/dashboard install (unless the owner said "non avviare") and pushes (unless
   "non pushare").

Do **not** run `version.ps1 bump` before `install.ps1`: the script bumps the counters itself. Do not copy `GameServer.dll` over a
running server. The full procedure, the decision table, the exit codes and the manual fallback are in
[WORKFLOW-AND-COMMANDS.md](WORKFLOW-AND-COMMANDS.md), section 6.

**Test in game.** Automated tests are not a substitute for an in-game check.

## The Sluaghbinder (discontinued)

The original project's custom Hibernian class was discontinued on 2026-10-30: no generator, `/spawn` menu, dashboard batch or
character creation offers it, whatever the server setting `classes / enable_sluaghbinder` says, and its quest line does not start;
its trainer and wisp were removed from the world. The details are in [AGENTS.md](../AGENTS.md). (The original project's 0.36 and
0.36b editions, with and without the class, are in the Git history.)

## Releases

This project has no release yet and no release system: the first release will be **0.1**, with its own system to be
written. The plan is a fixed clean world database (the first base: the owner's own game database with his progress
removed) plus numbered world SQL scripts kept in Git. The tables that hold a player's saves are listed in
`source/tools/progress-policy.json`, and the default keep owners, levels and doors of a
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
- **Database backups** go in `runtime/backups/`, never in the repository. A raw file copy needs the server stopped and its
  `.db` + `-wal`/`-shm` kept together; the SQLite backup API, `.backup` or `VACUUM INTO` produce a single consistent file.
- **Review before pushing.** Run `git diff --cached` before every push; `.gitignore` is a safety
  net only.
- **Local only:** the default setup is for one PC. Don't expose it to the internet as-is.
