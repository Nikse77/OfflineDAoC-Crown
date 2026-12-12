> **Disclaimer.** Dark Age of Camelot is the intellectual property of Electronic Arts and Broadsword
> Online Games. Offline DAoC is not affiliated with, endorsed by, or connected to either company. The
> game client, textures, models and other assets it uses belong to them, and this project is built on
> top of that copyrighted work.
>
> This is a free, non-commercial fan project. It is not a product and it is not for sale. No donations
> are accepted, and the project owner has not made, and will not make, any money from it. The client
> files are the same publicly available ones every free shard uses; the work original to this
> repository is the bot system, the server customizations. Because the code is open source, the
> owner cannot control what forks or other people do with it.
>
> This "time capsule" of the 2002-2003 game was never meant to compete with the current retail Dark Age
> of Camelot, which is a very different, modern experience. If that interests you, please visit the
> official site: [darkageofcamelot.com](https://www.darkageofcamelot.com/).

# Offline DAoC — single-player Dark Age of Camelot with bots

Offline DAoC is a local, single-player Dark Age of Camelot (Classic + Shrouded Isles, 1.65 rules)
that runs entirely on your own PC. The world is filled with autonomous gamebots that level,
group, trade and fight on their own, and you can recruit companion bots to adventure with you.

It is a community project built on the open-source [OpenDAoC](https://github.com/OpenDAoC/OpenDAoC-Core)
server. The customizations were developed with AI tools (Codex, then Claude) and directed and
play-tested by the project owner. It is not an official DAoC product and is not for sale.

## Status: no release yet

This project starts from zero. There is no downloadable release yet: the first one, **0.1**, is being prepared, and
this page will link to it when it exists. Until then the project is built from its source code; see
[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

**Handy commands:** [QUICK COMMANDS.txt](QUICK%20COMMANDS.txt) lists the in-game commands and dashboard shortcuts: teleport to a bot (`/tele`), find monsters of a level (`/mobs`), add 8 or 80 bots at once (a click, or Shift or Ctrl + click), and more. Every command is in [ALL SERVER COMMANDS.txt](ALL%20SERVER%20COMMANDS.txt), and both files are in your game folder too.

## Earlier versions of the original project

The releases 0.3 to 0.37c belong to the original project, [Offline DAoC](https://github.com/shadowofze/OfflineDAoC)
by `shadowofze`, and are published on its
[Releases page](https://github.com/shadowofze/OfflineDAoC/releases). They are not releases of this project and are
not maintained here.

## For developers and AI assistants

- **Where to start:** [AGENTS.md](AGENTS.md) (also read by Claude as [CLAUDE.md](CLAUDE.md)) has
  the project rules.
- **Guides:** [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) covers building, testing and installing, and
  [docs/LLM-QUICKSTART.md](docs/LLM-QUICKSTART.md) covers customizing with your own AI. The exact installation procedure
  (`tools/dev-workflow/install.ps1`), the versions and the failure codes are in
  [docs/WORKFLOW-AND-COMMANDS.md](docs/WORKFLOW-AND-COMMANDS.md), sections 5.1 and 6. How relic raids work:
  [docs/RELIC-RAID.md](docs/RELIC-RAID.md); dragon raids: [docs/DRAGON-RAID.md](docs/DRAGON-RAID.md);
  the owner's own armor sets (Armor Set Studio): [docs/ARMOR-SET-STUDIO.md](docs/ARMOR-SET-STUDIO.md).
- **Where the code is:**
  - `source/server`: the game server and all bot AI.
  - `source/tools`: the dashboard, the progress importer and the release tools.
  - `tools/pet-art`: the art pipeline used for the custom pets, weapons and spell effects.
- **Forking:** you don't need permission to fork this repository and make it your own. Keep the
  existing licenses and credits ([THIRD_PARTY.md](THIRD_PARTY.md)).

## Good to know

- **What the download includes:**
  - the full game client (0.36c: both clients)
  - clean world data and navigation meshes
  - the dashboard and server
  - the progress import tool
  - the bundled .NET runtime
  - the source code

  It does **not** include anyone's account, characters, bots or settings. Every install makes its
  own.
- **Raids are still being tuned.** Bot raids have finished Darkness Falls, Summoner's Hall and
  Tuscaran Glacier, but not yet every epic dungeon to its last boss, and no relic has been captured
  by a bot army yet.
- **AI-written code can have bugs.** Keep a backup of your save before installing a new build or
  mod. There's no guarantee against regressions.
- **Licensing:** the original game client is a binary dependency. This repository has the server,
  tools and customization source, not the original client's source code. The server's license doesn't
  relicense third-party client assets or dependencies. See [THIRD_PARTY.md](THIRD_PARTY.md).
- **Local only:** the default setup is for one PC. Running a public multiplayer server would need
  its own security work.

## Origin and license

This project continues on its own from [Offline DAoC](https://github.com/shadowofze/OfflineDAoC) by
`shadowofze`, which is built on [OpenDAoC](https://github.com/OpenDAoC/OpenDAoC-Core) and, before it,
Dawn of Light. It began as a fork of that project and keeps its full commit history, with its authors,
up to the point where it went its own way; it no longer takes anything from it. Releases up to 0.36c
remain on the original project's Releases page.

The server and its tools are licensed under the **GNU General Public License v3**: see [LICENSE](LICENSE) and
[source/server/LICENSE](source/server/LICENSE). Keep the license texts and the notices in the source files
whenever you copy or change this code. Third-party components and their licenses are listed in
[THIRD_PARTY.md](THIRD_PARTY.md).

## Videos

[![Optional Hibernian Sluaghbinder class](https://i.ytimg.com/vi/EowrCcjigBY/hqdefault.jpg)](https://www.youtube.com/watch?v=EowrCcjigBY)
[![Raids and realm events](https://i.ytimg.com/vi/zmh7YkajRx0/hqdefault.jpg)](https://www.youtube.com/watch?v=zmh7YkajRx0)

## Changes

See the [changelog](CHANGELOG.md).
