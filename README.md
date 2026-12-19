> **Disclaimer.** Dark Age of Camelot is the intellectual property of Electronic Arts and Broadsword
> Online Games. Offline DAoC Crown is not affiliated with, endorsed by, or connected to either company. The
> game client, textures, models and other assets it uses belong to them, and this project is built on
> top of that copyrighted work.
>
> This is a free, non-commercial fan project. It is not a product and it is not for sale. No donations
> are accepted, and the project owner has not made, and will not make, any money from it. The client
> files are the same publicly available ones every free shard uses; the work original to this
> repository is the bot system, the server customizations and the tools around them. Because the code is
> open source, the owner cannot control what forks or other people do with it.
>
> This "time capsule" of the 2002-2003 game was never meant to compete with the current retail Dark Age
> of Camelot, which is a very different, modern experience. If that interests you, please visit the
> official site: [darkageofcamelot.com](https://www.darkageofcamelot.com/).

# Offline DAoC Crown — single-player Dark Age of Camelot with bots

Offline DAoC Crown is a local, single-player Dark Age of Camelot (Classic + Shrouded Isles, 1.65 rules)
that runs entirely on your own PC. The three realms are filled with autonomous gamebots that level,
group, found guilds, trade and fight on their own, and you can recruit companion bots to adventure with you.

It is built on the open-source [OpenDAoC](https://github.com/OpenDAoC/OpenDAoC-Core) server and continues on
its own from the original [Offline DAoC](https://github.com/zomboden/OfflineDAoC-Original) project (see
[Origin and credits](#origin-and-credits)). The customizations were developed with AI tools (Codex, then
Claude) and directed and play-tested by the project owner.

## What it does

- **Autonomous gamebots.** Thousands of bots of every class live in the world: they level solo and in
  PvE parties at period camps, march to the frontiers in RvR parties, siege and claim keeps, found their own
  guilds and chat. Each realm has a ruler: you are the **High King** of yours, the bots crown a **King** in
  the others.
- **Companion bots.** Recruit bots into your group and lead them with commands (`/pull`, `/engage`,
  `/defensive`, `/aggressive` and more); healers and support classes keep the group alive.
- **Realm events and raids.**
  - Relic raids: a realm's army marches to an enemy relic keep, sieges it and carries its relic home
    ([docs/RELIC-RAID.md](docs/RELIC-RAID.md)).
  - Dragon raids: an army of bots musters and attacks Golestandt, Gjalpinulva or Cuuldurach
    ([docs/DRAGON-RAID.md](docs/DRAGON-RAID.md)).
  - Against an epic boss the bots fight by their own rules: casters and healers keep their distance and
    spare their mana, and the healers heal the tanks first.
  - The bots react in chat to the realm's events ([docs/REALM-EVENTS.md](docs/REALM-EVENTS.md)), and every
    event is kept in the **Realm Records**.
- **Dashboards.** A Windows dashboard starts and stops the server, creates and manages bots and shows the
  RvR, the realm events and the records; a web dashboard shows the same on another PC or a phone.
- **Play on a LAN.** One PC runs the server; other PCs play through a small client-only program that also
  keeps their game client up to date ([docs/LAN-PLAY.md](docs/LAN-PLAY.md)).
- **The game client.** The original DAoC client with this project's patches. Each patch is a script that
  rebuilds `game.dll` from the previous one; the list and the order are in the client's `tools/READ.ME`.
  - *Combat and interface*
    - Floating combat numbers: damage dealt and taken, heals, pet damage, misses and resists, in two
      columns that fade out.
    - SEQ window and `/seq`: sequences of styles and spells, with a backup style and the weapon to use.
    - SKILLS window: styles shown as a tree by weapon line, and the spell lines.
    - Three extra quickbars (QBAR1+, QBAR2+, QBAR3+) with keys, tooltips and rotation.
    - Cast bar, and a bigger centre-screen message.
    - Name categories for `/hidenames` and `/shownames`: bots count as players, companions as group.
    - Enemy realm NPC names in red.
  - *Map*
    - The rulers' crowns: the High King in gold, the Kings in silver.
    - Enemy realm bots as coloured dots.
  - *Skin and windows*
    - "bysanUI for Crown" skin: logo, version, release window, TTF fonts, a wider target bar and a
      rebuilt summary window.
    - Unused buttons removed (CL XP, Find, Set LFG), an Options menu without graphics presets, and
      default window positions for new characters.
  - *Graphics*
    - Longer view distance outdoors (an "Extended" choice), camera zoom up to 1000, denser grass.
    - HD splash screens, HD zone loading screens and HD textures for keeps, capitals and Darkness Falls.
  - *Characters and animations*
    - Character creation shows only the races and classes the server accepts.
    - Fast NPCs run instead of walking; bots and companions sit when the server says so.
    - The owner's crowns and armor sets as new wearable models.
  - *Inherited from Offline DAoC*: the native raid window, the bounty map and quest markers, the Quest
    Journal button, bot markers on the map, the classic war map and observer flight.
- **Armor Set Studio.** A separate program to make the owner's own armor sets and helms from your own
  paintings ([docs/ARMOR-SET-STUDIO.md](docs/ARMOR-SET-STUDIO.md)).
- **Seasons.** The Midwinter festival decorates the capitals from 8 December to 6 January.

**Handy commands:** [QUICK COMMANDS.txt](QUICK%20COMMANDS.txt) lists the in-game commands and dashboard
shortcuts: teleport to a bot (`/tele`), find monsters of a level (`/mobs`), add 8 or 80 bots at once (a
click, or Shift or Ctrl + click), and more. Every command is in
[ALL SERVER COMMANDS.txt](ALL%20SERVER%20COMMANDS.txt), and both files are in your game folder too.

## Status

The project is in development: the current base is **0.3** (see [VERSION](VERSION)); the bases 0.1 and 0.2
are closed development steps (tags `v0.1` and `v0.2`), not public releases. There is no downloadable release
and no release system yet, so the game is built from its source code and installed into a playable folder;
see [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

- **Raids are still being tuned.** The dragon and relic raids work, but their tactics are still being
  adjusted after every test.
- **AI-written code can have bugs.** Keep a backup of your save before installing a new build or
  mod. There's no guarantee against regressions.
- **Local only:** the default setup is for one PC or a home LAN. Running a public multiplayer server would
  need its own security work.

## For developers and AI assistants

- **Where to start:** [AGENTS.md](AGENTS.md) (also read by Claude as [CLAUDE.md](CLAUDE.md)) has
  the project rules.
- **Guides:**
  - [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md): building, testing and installing;
  - [docs/WORKFLOW-AND-COMMANDS.md](docs/WORKFLOW-AND-COMMANDS.md): every day-to-day command; section 6 is the
    installation procedure (`tools/dev-workflow/install.ps1`) and section 5.1 the versions;
  - [docs/LLM-QUICKSTART.md](docs/LLM-QUICKSTART.md): customizing with your own AI assistant;
  - [docs/CLIENT-MODDING-GUIDE.txt](docs/CLIENT-MODDING-GUIDE.txt): changing client files and the world database.
- **Where the code is:**
  - `source/server`: the game server and all the bot AI;
  - `source/tools`: the desktop and web dashboard, the client-only program, Armor Set Studio and the release files;
  - `source/development-tools`: the navigation mesh builder;
  - `tools`: the installer (`dev-workflow`), the world database scripts (`claude-version`), the art
    pipeline for pets, weapons and spell effects (`pet-art`) and the MPK and texture helpers (`asset-tool`);
  - `world`: the convention for the world database scripts of future releases.
- **Forking:** you don't need permission to fork this repository and make it your own. Keep the
  existing licenses and credits ([THIRD_PARTY.md](THIRD_PARTY.md)).

## Origin and credits

- **[Offline DAoC](https://github.com/zomboden/OfflineDAoC-Original)** by `zomboden` (published as `shadowofze`): this project began as a fork
  of it and keeps its full commit history, with its authors, up to the point where it went its own way; it no
  longer takes anything from it. The original repository was deleted and restored by its author as a source archive; its
  releases 0.3 to 0.37c are [its tags](https://github.com/zomboden/OfflineDAoC-Original/tags); they are not releases of this
  project and are not maintained here. Its own history is in
  [CHANGELOG-ORIGINAL-PROJECT.md](CHANGELOG-ORIGINAL-PROJECT.md).
- **[OpenDAoC](https://github.com/OpenDAoC/OpenDAoC-Core)**, an ECS rewrite of
  **[Dawn of Light](https://github.com/Dawn-of-Light/DOLSharp)** (DOLSharp): the server emulator this is built
  on, and the navigation mesh builder.
- **DAoC - Living Server** (`chris4aker/OfflineDAoC-LivingServer`): the RvR kill-order table
  the bots use is adapted from theirs.
- **opendaoc-seasonal** by joej (`joej/opendaoc-seasonal`): the Midwinter festival.
- **Allakhazam** and its contributors (quest walkthroughs of 2001-2004), **CapnBry**'s DAoC radar sightings
  and the **Uthgard** bestiary: period references for quests, monster placement and levels.

Details and the licenses of every component are in [THIRD_PARTY.md](THIRD_PARTY.md).

## License

The server and its tools are licensed under the **GNU General Public License v3**: see [LICENSE](LICENSE) and
[source/server/LICENSE](source/server/LICENSE). Keep the license texts and the notices in the source files
whenever you copy or change this code. The original game client is a binary dependency: this repository has
the server, tools and customization source, not the client's source code, and the server's license doesn't
relicense third-party client assets or dependencies.

## Changes

See the [changelog](CHANGELOG.md).
