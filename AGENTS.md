# Offline DAoC — instructions for AI assistants and developers

> ## ⚠️ ABSOLUTE RULE — AUTHORIZATION BEFORE EVERY CHANGE (owner 2026-11-25)
>
> **Before changing anything** — code, tests, documents, configuration, database, memory, commits, builds, installation,
> server start/stop, push — **always ask the owner for explicit authorization**, explaining briefly:
> 1. what you want to change;
> 2. what changes and why;
> 3. what risks or side effects there are.
>
> Without an **explicit "sì"** make **no** change, not even one line. An "ok", a "va bene", a choice in a question or the
> approval of a plan are **not** authorization. This rule applies to **every session** and must be **read again after every
> compaction**: it is never optional and must never be forgotten. If the owner has not authorized, stop and ask.
>
> **Exceptions (owner 2026-11-25).**
> 1. **During an "installa" already authorized:** a compile/build error that stops the build is fixed minimally and the work
> resumes; a test that needs adjusting (old expectation, count, setup) is adjusted and the work resumes, without asking. If the
> test shows that the work done is wrong or breaks the requested behaviour, stop and discuss it.
> 2. **Outside the installation:** writing or adjusting tests needs no authorization; if a test invalidates the work done, stop
> and discuss it. Never weaken a test to hide a defect. Running the tests stays subject to the build / stopped-server rules.
> 3. Every other change outside the installation needs the "sì".
> 4. **Commit (owner 2026-11-25):** a commit is always part of the agreed change and is made **at the end of the change**,
> without asking for a separate permission. Changes that were not agreed are never committed.
>
> **Build and tests are part of "installa".** Outside the installation flow do not run `dotnet build` or `dotnet test` on the
> server. A commit request ("committa") authorizes only the commit: it does not authorize build, tests, server stop/start,
> copying the build or push. "procedi", "completa" and "fai" are not "installa". The dashboard/client-only exception is the
> only one.
>
> **This rule is the first one to read.**

Read this first, then [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) and, for the day-to-day commands (build, test, install,
stop/start the server, dashboard, logs, Git), [docs/WORKFLOW-AND-COMMANDS.md](docs/WORKFLOW-AND-COMMANDS.md). This file is also loaded by
Claude Code as `CLAUDE.md`.

## What this is

Offline DAoC Crown is a single-player DAoC server (OpenDAoC fork, .NET 10, SQLite) with autonomous
gamebots, companion bots and a Windows dashboard. It continues on its own from the original Offline DAoC
(`zomboden/OfflineDAoC-Original`, formerly `shadowofze/OfflineDAoC`) and takes nothing more from it. There is no public release and no release system yet: the current
development base is in `VERSION` (the closed bases are tagged `v0.1`, `v0.2`). Releases 0.3 to 0.37c belong to the original
project. The game plays with the original DAoC client.

## Layout

| Path | What it is |
|---|---|
| `source/server` | Game server, all bot AI, tests (`Tests/`). The solution is `Dawn of Light.sln`. |
| `source/server/GameServer/bots` | Companion bots, class AI, bot brains |
| `source/server/GameServer/bots/autonomous` | Autonomous gamebots: goals, camps, groups, travel, watchdog |
| `source/tools/OfflineDaoc.Dashboard.Desktop` | The dashboard (server control, bots, RvR views, ENTER REALM). It replaced the old launcher on 2026-11-11 (the in-game version label is `MainWindow.VersionLabel`) |
| `source/tools/OfflineDaoc.Dashboard.Client` | The client-only program: the small window of a computer that only plays, with its own .NET; the dashboard serves it as a zip |
| `source/tools/OfflineDaoc.ArmorSets` | Armor Set Studio: the owner's own Catacombs armor sets (own component `studio`); see [docs/ARMOR-SET-STUDIO.md](docs/ARMOR-SET-STUDIO.md) |
| `source/tools/progress-policy.json` | The tables that hold a player's saved progress (a release empties them) |
| `source/tools/release-world-defaults.json` | The default keep owners, levels and doors a clean world starts with |
| `source/tools/*_035.py`, `*_02.py` | Earlier releases' pipelines, kept for reference |
| `tools/pet-art` | Art pipeline for the private pet models and skins, pet weapons and spell effects. Each install step has a rollback. |
| `docs/` | Player and developer guides |

In a playable folder:
- `runtime/server`: the server binaries and navigation meshes
- `runtime/data/opendaoc.sqlite3.db`: world data plus the player's saves
- `runtime/client-opendaoc/app`: the original game client

## Rules

- **Protect player data.**
  - Never commit or publish a played database, `account.txt`, logs, bot rosters, backups or
    credentials.
  - Public packages are built only by the project's release system (not written yet), which must empty every
    saved-progress table (`progress-policy.json`), restore the default world (keeps, doors, relics) and verify it.
    No account ships; automatic account creation is on.
  - **Database backups go in `playable/runtime/backups/`**, never in the repository or `runtime/server`. For a consistent copy use the
    SQLite backup API, `.backup` or `VACUUM INTO`; if you copy files by hand, stop the server and keep `.db` + `-wal`/`-shm` together.
  - Never ship DXVK (`d3d9.dll`, `dxvk.conf`) or diagnostics switches.
- **Keep the owner's gameplay rules.** Preserve these unless the owner asks otherwise:
  - real loot, inventories, coins and equipment upgrades
  - the Realm Exchange
  - stablemaster routes
  - selling only at natural task breaks
  - gamebots start without armor and earn it
  - Darkness Falls is open to solo bots
- **Pets in PvP (owner 2026-11-25).** A player or bot is always chosen before a pet; every controlled pet is ignored except the necromancer's
  servant, which is its owner's body and is attacked normally. A pet that attacks a healer of the group (Cleric, Friar, Druid, Warden, Healer,
  Shaman) is controlled (mez, root, stun) by a member that can, within 2,000 units of the healer, never attacked. A melee stun style is
  allowed too: the bot stuns the pet and leaves it at once (at most two swings), it never stays on the pet. Without a control spell or stun
  style the pet is ignored. An explicit player order to a companion wins.
- **Fairplay Mode (owner 2026-11-25).** Server property `pvp/fairplay_mode`, on by default, set in the dashboard Options tab with the server
  stopped. While it is on: a party ignores a solo player or bot, a solo ignores a party that is not in combat, and a solo that attacks a party
  in combat may then be attacked by anyone; and (owner 2026-12-19) no bot picks a player or bot that is grey to it, nor one it is grey to, at
  every level (a pet counts as its owner; a grey that attacks is fought back, group defence, assists and orders still apply). It governs the
  bots' choice of target (`AutonomousFairplay`, used by the frontier threat scan, the battleground hunt and the PvP crowd control; the grey
  rule alone also by the companions' own pick near their player and the shared frontier dungeon's opponent pick).
- **Tell bot types apart.** Real players, companion bots and autonomous gamebots are different.
  Check which one a change affects.
- **PvE changes never touch the RvR (owner 2026-11-17, the most important rule).** Any change made for a PvE situation (leveling
  groups, camps, pulls, level windows, solo grinding) must NEVER alter how the bots behave in RvR (frontier, battlegrounds,
  sieges, relic duty, the level 50 parties). Many paths are shared (the camp planner `SelectCamp` serves every dynamic group, RvR
  included): gate the new rule on the objective (`eAutonomousObjectiveKind.GroupPve` and the solo PvE ones), keep the RvR branch
  exactly as it was in its own function, and prove it (`git diff` shows no old RvR line removed, a test pins the old RvR result).
  Say in the report which paths a change reaches. If it cannot avoid reaching the RvR, ask first.
- **Don't start, stop or deploy without permission.**
  - Never start or stop a server, or copy builds over a running install, without asking. The word "installa" is the standing permission:
    it covers stopping the server, building and testing, installing, starting (unless "non avviare") and pushing.
  - **A commit is not an install.** "committa" authorizes only the commit; it never authorizes `dotnet build`, `dotnet test`,
    stopping/starting the server, copying a build or pushing. Build and tests are part of `installa`.
  - **Every other change too:** source, tests, docs, configuration, database and memory edits need the owner's explicit "sì" first (the
    absolute rule at the top). "Installa" authorizes the install flow, never an unapproved code or content change.
  - Selecting an option in a question, saying "prova", "fai", "sistemalo" or approving a plan is **not** permission. Only an explicit
    "installa" (or a direct "ferma il server" / "avvia il server") authorizes those actions.
  - The only supported install path is `tools/dev-workflow/install.ps1`: on "installa" run `install.ps1 -Detect` (read-only), decide
    the components from what changed, then run it with `-Components server`, `dashboard`, `client`, `studio`, `both` or `all`. It bumps
    the counters itself; never run `version.ps1 bump` before it. The exact procedure, decision table and failure codes are in
    [docs/WORKFLOW-AND-COMMANDS.md](docs/WORKFLOW-AND-COMMANDS.md), section 6.
  - Compile and run the tests only inside the `installa` flow, with the server stopped. Exception (owner 2026-11-24): the dashboard, the client-only program and the
    dashboard's own tests (`source/tools/OfflineDaoc.Dashboard.Tests`) are small and build nothing of the server, so a dashboard-only
    install builds and tests them beside a running server.
  - Only one server can use port 10300 at a time.
- **Deploy only tested outputs.** Build and test inside the `installa` flow, then deploy only tested outputs, with no backup copy of `GameServer.dll`/`.pdb` (owner decision):
  `GameServer.dll` goes to `runtime/server`, `runtime/server/lib` and `runtime/server/win-x64`. `install.ps1` does the copies and the
  hash check; it also copies `CoreBase`/`CoreDatabase`/`CoreServer` when their source changed.
- **Client files:**
  - Keep hash guards on any binary patch; never patch an unverified `game.dll`.
  - Private art is added under new IDs; stock models, skins and effects are never edited in place.
  - `tools/pet-art` shows the pattern: byte copies of NIFs with same-length texture renames, and
    new catalog rows.
- **Navigation:** don't rebuild or replace navmeshes globally to fix one route without evidence.
- **Learn from tool and workflow failures.** When a tool, a command, an encoding or a way of working turns out wrong here (a failed
  commit, a mangled edit, a shell quirk, a step done in the wrong order), say so, fix it, and write the lesson into your persistent
  memory (Claude Code: the project's memory folder) the same day: what failed, why, and what to do instead. Update an existing note
  instead of adding a duplicate. A lesson that stays in the conversation is lost at the next compaction and the mistake comes back.
- **Be honest in reports.** Report automated tests separately from real in-game checks. Don't
  describe Darkness Falls raid AI, Legion or the hardest level 70+ encounters as implemented.
- **Keep the old releases.** v0.3–v0.36c stay available as legacy releases, and their branches
  and tags are not rewritten.

## Useful facts

- **Versions (owner 2026-11-23; client counter 2026-12-02):** the product version is the base in `VERSION` plus the component's counter
  in `VERSION.SERVER`, `VERSION.DASHBOARD`, `VERSION.CLIENT` or `VERSION.STUDIO` (`0.2.<n>`); each installation bumps its component. The client-only program
  is independent of the dashboard and has its own counter; so has Armor Set Studio (component `studio`, 2026-12-12). The assembly version stays `1.0.0.0` because `CoreServer.deps.json` binds it.
  Closing a version with `version.ps1 increase` or `set -Next X.Y` tags `v<base>` at the last commit of the closed version and resets all
  three counters. The desktop dashboard shows the dashboard, server and client-only builds; the web dashboard shows them too (the server
  writes `server-build.json` at start-up); the client shows its own build and those it reaches. Full procedure:
  `docs/WORKFLOW-AND-COMMANDS.md`, sections 5.1 and 6.
- **Sluaghbinder discontinued (owner 2026-10-30):** no generator, `/spawn` menu, dashboard batch or character
  creation offers it any more, whatever `ENABLE_SLUAGHBINDER` says, and its quest line does not start
  (`SluaghbinderEpicQuestRuntime.Discontinued`). Its trainer and wisp were removed from the
  world on 2026-10-30. The notes
  below describe the old edition switch.
- **Edition switch:**
  - The switch is `ServerProperties.Properties.ENABLE_SLUAGHBINDER`. It defaults to on, is read
    from the database and is honored by the bot generator, character creation and dashboard bot
    batches.
  - The Sluaghbinder uses the client's Hibernian Mauler slot (class 62), and the novice is stored
    as Acolyte (16) until promotion to class 63.
- **Item model chain:** `objects.csv` model ID → `items.csv` row → `items/<nif>`.
  - Shields that carry an emblem take their base texture from a `pskins.csv` override.
  - `tools/pet-art/nif4_geom.py` reads the old 4.x item NIFs that pyffi can't.
- **Client art, spells and sounds:** read [docs/CLIENT-MODDING-GUIDE.txt](docs/CLIENT-MODDING-GUIDE.txt)
  before changing models, meshes, skins, spell effects, icons or NPC sounds. It lists the client's
  catalog rules (no blank lines, terminators, Expansion Only, ID order), confirmed and unconfirmed
  limits, every tool, and past mistakes.
- **Helmets with no face:** see [docs/HELMET-FACE-FIX.md](docs/HELMET-FACE-FIX.md) and
  `tools/claude-version/helmet_face_check.py`.
- **Frontier gates (owner 2026-11-25):** the six walls that close the portal-keep entry areas of Emain Macha, Odin's Gate and Hadrian's Wall,
  with the world position of the gate in the middle of each: [docs/FRONTIER-GATES.md](docs/FRONTIER-GATES.md).
- **Server PC and client PCs on a LAN:** [docs/LAN-PLAY.md](docs/LAN-PLAY.md) (fixed address, ports, firewall, a client PC, a second account).
- **Server settings:** Offline-specific settings are in the database tables
  `offline_population_settings` and `offline_local_options`, and in `runtime/server/bot-goals.json`.

The owner may customize their fork's rules. These are safety defaults, not a ban on changes the
owner asks for.
