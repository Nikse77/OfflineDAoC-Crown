# Server

This folder holds the game server of Offline DAoC Crown: a Dark Age of Camelot (1.65, Classic + Shrouded Isles) server
emulator for one player, with autonomous gamebots and companion bots. It runs on .NET 10 and SQLite.

It is built on [OpenDAoC](https://github.com/OpenDAoC/OpenDAoC-Core), an ECS rewrite of
[DOLSharp](https://github.com/Dawn-of-Light/DOLSharp) (Dawn of Light), through the original
[Offline DAoC](https://github.com/zomboden/OfflineDAoC-Original) project, and it keeps their licenses and notices.

## Projects

| Folder | What it is |
|---|---|
| `CoreBase/` | Shared utilities: logging (log4net), networking, threading, MPK file handling |
| `CoreDatabase/` | The ORM layer (`DataObject`, attributes) with MySQL and SQLite support |
| `CoreServer/` | The entry point (`MainClass.cs`) |
| `GameServer/` | All the game logic: ECS services, spells, quests, keeps, and the bots (`bots/`, `bots/autonomous/`) |
| `Pathing/` | The Detour-based pathfinding library |
| `Tests/` | NUnit tests (`UnitTests/`, `IntegrationTests/`) |

## Build and test

```bash
cd source/server
# one time on a fresh checkout: the build needs CoreServer/config/serverconfig.xml to exist (it is local and git-ignored)
cp -n CoreServer/config/serverconfig.example.xml CoreServer/config/serverconfig.xml

dotnet build Tests/Tests.csproj -c Release
dotnet test  Tests/Tests.csproj -c Release --no-build
```

The server is played through the project's dashboard; how to install a build into the game and read its logs is in
[docs/WORKFLOW-AND-COMMANDS.md](../../docs/WORKFLOW-AND-COMMANDS.md). The project rules are in the root
[AGENTS.md](../../AGENTS.md).

## License

GNU General Public License: the text is in [LICENSE](LICENSE) (version 3). The source headers inherited from Dawn of Light
([gplheader.txt](gplheader.txt)) allow version 2 or, at your option, any later version. Keep the license texts and the
notices in the source files. Third-party components are listed in the root [THIRD_PARTY.md](../../THIRD_PARTY.md).
