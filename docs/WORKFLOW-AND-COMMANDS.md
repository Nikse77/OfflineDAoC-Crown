# Working on Offline DAoC Crown: every command, from zero

This is the hand-over document. It assumes nothing: a person or an AI agent that has never seen the project should be able to
start a session, change the code, build it, install it and check the logs by following it.
It complements [AGENTS.md](../AGENTS.md) (the rules) and [DEVELOPMENT.md](DEVELOPMENT.md) (the layout).
It was written during the sessions of 2026-10-26 .. 2026-11-01 for the previous setup and brought to the new one (the repository
`OfflineDAoC-Crown`, no new client, no release system yet) on 2026-11-05; a step that was *not* run again in the new layout says so.

---------------------------------------------------------------------------------------------------

## 0. Read this first: the owner and the working agreement

- The owner is the only person who plays the game. They write in **Italian**: answer in Italian, but keep code, comments, commit
  messages and documents in **English**.
- They play the **original client** (`game.dll`, the DAoC 1.65 client). This project has no other client.
- They run the server through the dashboard. **Never start or stop the server, and never copy a build over a running server, unless
  asked**; the one standing exception is the word **"installa"** (rule 8). **Compile and run the tests only with the server stopped**
  (2026-11-11): the running server holds about 6.5 GB, and a build started beside it was killed for lack of memory on the 15 GB server PC.
  If the server is running and a build is needed, ask the owner to stop it. **Exception (2026-11-24):** the dashboard, the client-only
  program and the dashboard's own tests (`source/tools/OfflineDaoc.Dashboard.Tests`) are small and build nothing of the server: a
  dashboard-only install builds and tests them beside a running server. Only one server can use port 10300.
- Standing rules of the owner (each one was a correction at some point):
  1. **One commit per change**, with its test, an English message and the attribution lines, in a new commit rather than an amend,
     never skipping the hooks. **Push only when the owner says "push", or as the last step of "installa"** (2026-11-11; it replaces the
     rule of 2026-11-05, "non pushare niente di niente"): to `origin`, branch `main`, no tags. Respect each file's line endings
     (many are CRLF, some with a BOM: edit with a tool or a script that keeps them, not `sed -i`). Never commit the played database,
     `account.txt`, logs, bot rosters, backups or credentials.
  2. **A check or an investigation is read-only.** When asked "controlla i log" / "come sta andando" / "controlla che..." you report
     what you found, the cause and a proposal, and you change nothing until the owner says "fix it". (Changes the owner explicitly
     asked for are made at once.)
  3. **No backup copies when installing** `GameServer.dll` / `.pdb` ("non servono a niente"). Verify the hash after copying: `install.ps1`
     does both. It also copies `CoreBase`/`CoreDatabase`/`CoreServer` when their source changed (the 2026-11-19 rule for a `CoreDatabase`
     table-column change). Install only in the dedicated folder `playable\` of this project (2026-11-05), never in the old `playable-v0.37c-classic`.
  4. **This project takes nothing more from the original project** (see section 4.4): no merges, no cherry-picks, no world updates.
  5. **Be honest in reports:** say which results are automated tests and which were seen in the game. Say what you did not check.
  6. **Never invent a rule and attribute it to the owner.** If you are unsure whether the owner said something, say so.
  7. Do not ask permission for things that have a conventional default; do ask before anything hard to undo (installing over the
     running server, deleting, changing the world database).
  8. **"installa"** (2026-11-11; automated 2026-11-23) means: the assistant decides which components changed (`install.ps1 -Detect`),
     then runs `tools/dev-workflow/install.ps1` with `-Components server`, `dashboard`, `client`, `studio` (Armor Set Studio), `both` (server+dashboard)
     or `all` (server+dashboard+client+studio). The script bumps the counters and commits the version,
     stops the server when it is installed, closes the dashboard when it is installed (a client-only or studio-only install leaves both running),
     builds and tests, copies `GameServer.dll`/`.pdb` to `runtime/server`,
     `runtime/server/lib` and `runtime/server/win-x64` (no backup, hashes checked) plus `CoreBase`/`CoreDatabase`/`CoreServer` when their
     source changed (and the four text files of the repository root: quick and full command lists, third-party notices, licence),
     installs the dashboard (exe, dll, pdb, deps and runtimeconfig, `Web/app`, runtimes), the client-only program
     and/or Armor Set Studio (robocopy /MIR), reopens the dashboard and starts the server for a server/dashboard install (unless the owner said "non avviare"),
     and pushes. Only in the `playable` folder of the PC where the server runs.
  9. **"controlla i log"** means: read `server/logs` (`error.log`, `warn.log`, `server.log`) from the last
     start, and report the state, the errors that are new against the known ones, the new warnings, the stalls (`SERVER_STALL`) and the RvR
     markers, telling known noise from new problems. Report only: no fix, commit or revert until the owner says so. Any check or question
     that starts with "perché" is the same.
  10. **One question at a time.** If the owner asks for a plan, ask the questions first, one at a time, then give the plan. Before touching
     data (the database, the world, templates, spawns) propose what changes and wait for the go; a script that changes the database makes a
     backup first and has a restore. If you see something else to fix, say so and wait.
  11. **Look into the problem itself:** do not assume the last changes caused it. Read the code before stating how it works; when the owner
     corrects you, check again. Do not rebuild or replace navmeshes globally without evidence.
- The owner's gameplay rules (from AGENTS.md; keep them unless asked): real loot, inventories, coins and equipment upgrades; the Realm
  Exchange; stablemaster routes; selling only at natural task breaks; gamebots start without armor and earn it; Darkness Falls is
  open to solo bots; do not describe Darkness Falls raid AI, Legion or the hardest level 70+ encounters as implemented.
- Three kinds of bots are different, check which one a change touches: **real players**, **companions** (`/spawn`, owned by a
  player), **autonomous gamebots** (the `bots/autonomous` code; the ones that live in the world on their own).

---------------------------------------------------------------------------------------------------

## 1. The machine, the tools, the folders

### 1.1 Tools (Windows 11)

| Tool | Version used | Notes |
|---|---|---|
| .NET SDK | 10.0.403 (`dotnet --version`) | builds the server and the dashboard |
| Python | 3.13 | all helper scripts. **Always run them as `python -I script.py`** (isolated mode: no stray modules from the current directory) |
| Git | any recent | remotes below. `gh` (GitHub CLI) is **not** installed |
| Shells | Git Bash (POSIX) and PowerShell 5.1 | see the pitfalls in 1.4 |

`dotnet` prints its messages **in Italian** on this machine ("Errori", "Avvisi", "Superato!", "Non superato"). Grep for those words.

### 1.2 The two folders (do not confuse them)

Everything lives in one project folder (on the owner's machine `D:\Giochi\OfflineDAoC-Crown\`) with two folders in it. The commands below never write that path: they use two variables, set once per shell from any folder inside the repository.

```bash
# Git Bash
export REPO=$(git rev-parse --show-toplevel)     # the repository
export PLAY="$REPO/../playable"                  # the playable install, next to it
```

```powershell
# PowerShell
$Repo = git rev-parse --show-toplevel
$Play = Join-Path $Repo '..\playable'
```

| What | Path | Role |
|---|---|---|
| **The repository** `$REPO` | `repo\` | where you edit, build and commit. Branch `main`, remote `origin` = `Nikse77/OfflineDAoC-Crown` |
| **The playable install** `$PLAY` | `playable\` | the game the owner plays. You only *copy tested builds into it* and read its logs/database |

The install contains its own `source\`, `tools\`, `docs\` copies (they came with the first download). **Ignore them; edit only the repository.**
The old setup (`D:\Giochi\OfflineDAoC\svil`, `playable-v0.37c-classic`, `playable-test`, the backup
`backup-playable-v0.37c-2026-11-05`) is not used any more; do not touch it unless asked.

### 1.3 What is inside the install

```
playable\
  START OFFLINE DAOC.cmd                 starts runtime\dashboard\OfflineDaoc.Dashboard.Desktop.exe with the bundled .NET (tools\dotnet)
  START CLIENT ONLY.cmd                  starts runtime\dashboard-client\OfflineDaoc.Dashboard.Desktop.Client.exe (the small window for a computer that only plays)
  runtime\
    server\                              CoreServer.exe, GameServer.dll (+ .pdb), all server libraries, navmesh\, bot-goals.json,
                                         rvr-world.json (written by the server every 30 s), logs\
    server\lib\ and server\win-x64\      two more copies of GameServer.dll/.pdb (AGENTS.md requires all three to be updated together)
    data\opendaoc.sqlite3.db             THE WORLD AND THE SAVES (never commit it, never overwrite it)
    account.txt                          the local account (never commit)
    client-opendaoc\app\                 the original game client (5 GB; never edit)
    dashboard\                           the WPF dashboard (OfflineDaoc.Dashboard.Desktop.exe), and web\ (the web dashboard)
    dashboard-client\                    the client-only program (self-contained .NET); the dashboard serves it as a zip (DOWNLOAD CLIENT)
    armor-set-studio\                    Armor Set Studio (ArmorSetStudio.exe), the owner's own armor sets
    server-address.txt                   the address ENTER REALM connects to (default 127.0.0.1); account.txt is the login
  tools\dotnet\                          the bundled .NET runtime for the other tools
```

### 1.4 Shell pitfalls (these cost time; read them)

- **Git Bash:** neither `cd` nor variables persist between calls of a tool-driven shell: begin each call with the two `export` lines of section 1.2
  (from a folder inside the repository) and use `"$REPO"` / `"$PLAY"`. Windows switches like `/s` are turned into
  paths: `shutdown /s /t 60` **fails in Git Bash** ("Sintassi: shutdown.exe ..."). Run such commands in **PowerShell**.
- **Heredocs with apostrophes** inside a tool-driven bash command can break. For anything non-trivial write the script to a file
  (a scratch folder), then run `python -I that_file.py`.
- **Line endings:** most `.cs` files are **CRLF** (some are mixed). When you edit with a script, detect and keep the file's own ending
  (`'\r\n' in text`). A new file written with LF is converted by Git ("LF will be replaced by CRLF"); that warning is harmless.
- **Timestamps in logs** are local time, `MM/DD HH:MM:SS`. The JSON the server writes is UTC (`UpdatedUtc`).
- **Encoding:** the server writes UTF-8 without BOM; the Italian console may show `?` for characters such as the dash; that is the display only.

---------------------------------------------------------------------------------------------------

## 2. Starting a session: the checklist

Run these in order and read the output before touching anything.

```bash
cd "$REPO"
git status --short                    # must be empty, otherwise find out whose changes these are before editing
git branch --show-current             # main
git log --oneline -15                 # what was done last
git remote -v                         # origin = Nikse77/OfflineDAoC-Crown; base = zomboden/OfflineDAoC-Original (read only, push disabled)
cat AGENTS.md docs/DEVELOPMENT.md docs/WORKFLOW-AND-COMMANDS.md   # the rules, the layout, this file
```

Then find out the state of the running game (read-only):

```powershell
Get-Process CoreServer -ErrorAction SilentlyContinue | Select-Object Id,StartTime      # is the server running, since when
Get-Process OfflineDaoc.Dashboard.Desktop -ErrorAction SilentlyContinue | Select-Object Name,Id,StartTime   # is the dashboard open (it must be, to start/stop)
Get-NetTCPConnection -State Listen -LocalPort 10300 -ErrorAction SilentlyContinue       # the game port
```

```powershell
# from the repository root (the folder with AGENTS.md); a full path to the script works too
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Detect
# The same information without the script (the playable folder defaults to ..\playable):
(Get-Item "..\playable\runtime\server\GameServer.dll").VersionInfo.ProductVersion
(Get-Item "..\playable\runtime\dashboard\OfflineDaoc.Dashboard.Desktop.dll").VersionInfo.ProductVersion
```

`-Detect` is read-only. It compares the commit inside each installed DLL with `HEAD` and prints `INSTALL` or `up to date` for the server and
the dashboard (section 6.2 explains how to choose).

A session's first message from the owner usually continues earlier work. If an AI agent has a memory directory, read its index; this
document is written so that nothing in it is required, but it records rules the owner gave.

---------------------------------------------------------------------------------------------------

## 3. Where the code is

| To change... | Look in |
|---|---|
| Autonomous gamebot goals, camps, groups, travel, RvR | `source/server/GameServer/bots/autonomous/` |
| RvR planning (event layer, campaign, patrol zones, formation, login, dashboard data) | `AutonomousRvr*.cs` in that folder |
| Companion bots, class combat AI, bot casting | `source/server/GameServer/bots/` (`BotBrain.cs`, `GameBot.cs`, ...) |
| Keeps, doors, claims | `source/server/GameServer/keeps/` and `.../gameobjects/GameKeep*.cs` |
| Server tests | `source/server/Tests/UnitTests/` (NUnit) |
| Armor Set Studio tests | `source/tools/OfflineDaoc.ArmorSets.Tests/` (NUnit; DXT1, the list of the sets, the owner's sets read-only on the install's client files, install and restore on a temporary folder). Run with the studio install, or `dotnet test -c Release` in that folder. See [ARMOR-SET-STUDIO.md](ARMOR-SET-STUDIO.md) |
| Dashboard tests | `source/tools/OfflineDaoc.Dashboard.Tests/` (NUnit; the web service's pure parts, the client package and self-update, bot class choice, maps). Run: `dotnet test -c Release` in that folder |
| The WPF dashboard (the old launcher is gone) | `source/tools/OfflineDaoc.Dashboard.Desktop/` (`MainWindow.*.cs` per tab, `Core/`, `Shared/`) |
| The client-only program | `source/tools/OfflineDaoc.Dashboard.Client/` (`ClientWindow.*`, shares files of the dashboard) |
| The product version | the `VERSION` base plus the component build counters in `VERSION.SERVER`, `VERSION.DASHBOARD` and `VERSION.CLIENT` (read by `Version.props`); never write a version number in the code |
| Database helper scripts (world changes) | `tools/claude-version/` |
| Settings stored in the database | tables `offline_population_settings`, `offline_local_options`; file `runtime/server/bot-goals.json` |

Useful facts about the structure: `GameBot` is both a companion and a gamebot; `IsAutonomousWorldBot` tells them apart. The per-bot
controller is `AutonomousWorldBotController` (partial class in many files). Group formation and tenure are in
`AutonomousBotGroupCoordinator`. Everything RvR-related is described in `docs/` notes and in the class comments, which say *why*
(run numbers and owner decisions with dates).

---------------------------------------------------------------------------------------------------

## 4. Git

### 4.1 Remotes and branches

- `origin` = `https://github.com/Nikse77/OfflineDAoC-Crown.git` (this project; public since 2026-12-19).
- `base` = `https://github.com/zomboden/OfflineDAoC-Original.git` (the original project this one came from, formerly
  `shadowofze/OfflineDAoC`, deleted and restored by its author; **read only**: its push address
  is disabled on purpose). Nothing is fetched from it unless the owner asks to look at something.
- `main` is the working branch. A version is closed with `tools/dev-workflow/version.ps1` (it creates `v<base>`); the tag is pushed with the branch. The full history of the original project is part of `main`.

### 4.2 Commit (one commit per change; push only on "push" or inside "installa")

```bash
cd "$REPO"
git add <only the files of this change, with their test>
git commit -F - <<'E'
Short imperative title that says what the bot/system does now

Why (owner request with date, the symptom seen), what changed, what was not verified.

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>
Claude-Session: https://claude.ai/code/session_<id of the current session>
E
```

- The two trailer lines are given by the tool for the current session; use the ones the harness shows. Another agent uses its own.
- **Push only** when the owner says "push" or as the last step of "installa" (see section 0): `GIT_TERMINAL_PROMPT=0 timeout 100 git push origin main 2>&1 | tail -1`
  (`GIT_TERMINAL_PROMPT=0` makes a missing credential fail instead of hanging; `timeout 100` bounds the push).
- Never commit: a played database, `account.txt`, logs, rosters, backups, credentials, dumps (`.gitignore` is only a safety net).
  Run `git diff --cached --stat` before committing.

### 4.3 Not on this machine

`gh` is not installed. Repositories and pull requests are made by the owner on the web.

### 4.4 The original project

The owner decided on 2026-11-05 that this project goes its own way and **inherits nothing more** from the original project (the
repository was created with its history, and that is all). Do not merge, cherry-pick or compare worlds with it. The `base` remote exists
only to read its history if the owner asks.

The database is not in Git: the world is a fixed base plus numbered world SQL scripts (see section 13).

---------------------------------------------------------------------------------------------------

## 5. Build and test the server

All commands from `source/server`. The build writes into `source/server/build/...` (ignored by Git).

> **Build and tests are part of `installa`.** Do not run these commands for a commit-only request. `installa` stops the server, builds, tests, installs, restarts and pushes; the dashboard/client-only tests are the only exception.

```bash
cd "$REPO/source/server"
# one-time on a fresh checkout: the build needs CoreServer/config/serverconfig.xml to exist (it is local and git-ignored)
cp -n CoreServer/config/serverconfig.example.xml CoreServer/config/serverconfig.xml

dotnet build Tests/Tests.csproj -c Release --nologo -v q 2>&1 | grep -E "error|Errori"      # want "Errori: 0"
dotnet test  Tests/Tests.csproj -c Release --no-build --nologo 2>&1 | tail -3               # want "Superato! ... Non superati: 0"
```

- Building `Tests.csproj` also builds `GameServer` and the other server projects. The product of the build that gets installed is
  **`source/server/build/Tests/Release/lib/GameServer.dll`** and its `.pdb`. (DEVELOPMENT.md also describes building the whole
  solution `"Dawn of Light.sln"`; in this workflow the Tests project is always the one built, so the installed file and the tested file are the same.)
- The build prints several hundred warnings (about 640). That is normal; only errors matter.
- At the time of writing (2026-11-16): **4,387 server tests pass**, 0 fail. The count grows with every change.
- A failing test after your change means either you broke something or the test documented the behaviour you changed on purpose. In the
  second case update the test to the new rule and say so in the commit message (an example: the old "the army marches at the deadline"
  test became "a rally under the army minimum fails" plus "the minimum gathered march"; the minimum was 16 and is 20
  since 2026-11-03, `AutonomousRvrEventLayer.MinimumArmy`).
- Run one test: `dotnet test Tests/Tests.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~UT_RvrPatrolLock"`.
- Test state is global (static): tests of the RVR event layer reset it with `RvrEventTestState.Clear()` (in `Tests/UnitTests`), which
  also turns off the siege scheduling that is on in production. A new static dictionary in the event layer must be added to that list if
  tests would otherwise share it.
- The first build after a clean checkout downloads NuGet packages and is slow; later builds take about 40 s, the tests about 25 s.

### 5.1 Version and build counters

The version is the base in `VERSION` (for example `0.3`) plus the component's build counter:

- **server**: `VERSION.SERVER` → `<base>.<server counter>`
- **dashboard**: `VERSION.DASHBOARD` → `<base>.<dashboard counter>`; the desktop and web dashboard share it.
- **client**: `VERSION.CLIENT` → `<base>.<client counter>`; the client-only program has its own counter (owner 2026-12-02). The dashboard serves it, but its version is independent and comes from the client's own DLL.
- **studio**: `VERSION.STUDIO` → `<base>.<studio counter>`; Armor Set Studio has its own counter and component (owner 2026-12-12), see [ARMOR-SET-STUDIO.md](ARMOR-SET-STUDIO.md).

Every installation increments the counter of the component being installed, **before the build**, and the counter change is committed with the installation. The normal path is `install.ps1` (section 6), which runs the bump itself: do not bump by hand before it, or the number counts twice. Use `version.ps1 bump` alone only when preparing a build without installing it:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$REPO/tools/dev-workflow/version.ps1" bump -Component server
powershell -NoProfile -ExecutionPolicy Bypass -File "$REPO/tools/dev-workflow/version.ps1" bump -Component dashboard
powershell -NoProfile -ExecutionPolicy Bypass -File "$REPO/tools/dev-workflow/version.ps1" bump -Component client
powershell -NoProfile -ExecutionPolicy Bypass -File "$REPO/tools/dev-workflow/version.ps1" bump -Component both
powershell -NoProfile -ExecutionPolicy Bypass -File "$REPO/tools/dev-workflow/version.ps1" bump -Component all
```

`GameServer.dll` writes `server-build.json` at start-up; the desktop dashboard and the web dashboard read it and show the server's version, commit and build time beside their own. The client window shows its own version plus the dashboard and server versions it reaches.

**The assembly version stays `1.0.0.0`** (`AssemblyVersion` in `Version.props`); only the product version changes. `CoreServer.deps.json` binds `GameServer, Version=1.0.0.0`, and a `GameServer.dll` with a different assembly version makes `CoreServer.exe` fail at start-up with `System.IO.FileNotFoundException` (2026-11-23). Never remove that pin when changing the version.

When the owner says to increase or set the version to a different number, close the current base:

```powershell
# next minor, e.g. 0.1 -> 0.2
... version.ps1 increase
# or an explicit new base
... version.ps1 set -Next 0.3
```

The close creates the annotated tag `v<current base>` at HEAD (the last commit of the closed version), resets all four counters to 0 and writes the new base. Commit the version change, then push the branch and the tag (`git push origin main --tags`).

---------------------------------------------------------------------------------------------------

## 6. Install a build into the game

### 6.1 The rule

"installa" is the owner's standing permission for the whole sequence: stop the server when installing it, build and test, copy the build,
reopen the dashboard for a dashboard install, start the server, and push. It allows nothing else. Without that word (or an explicit
request to install), do not start, stop or copy a build. The change must be committed and the working tree clean; `install.ps1` refuses
to run otherwise.

A commit is not an install. "committa" authorizes only the commit; it does not authorize `dotnet build`, `dotnet test`, stopping/starting
the server, copying a build or pushing. Build and tests run inside `installa`, with the server stopped.

The owner does **not** choose the components. The assistant decides them from what changed, says which ones, then runs one command.

### 6.2 Decide what to install

Run the read-only detection first, from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Detect
```

It prints, for the server, the dashboard and the client: installed version, installed commit, source version, and `INSTALL` or `up to date`.
Choose with this table:

| What changed since the installed build | Install |
|---|---|
| anything under `source/server/` except `source/server/Tests/` and `*.md` (tests and text files are not installed; `-Detect` ignores them) | server |
| anything under `source/tools/OfflineDaoc.Dashboard.Desktop/` (including `Web/app`) | dashboard |
| anything under `source/tools/OfflineDaoc.Dashboard.Client/` | client |
| one of the files of `OfflineDaoc.Dashboard.Desktop/` that the client compiles or embeds (the list is `$ClientSharedDesktopPaths` in `install.ps1`) | dashboard and client |
| `Version.props`, `VERSION` | all |
| anything under `source/tools/OfflineDaoc.ArmorSets/` or `OfflineDaoc.ArmorSets.Core/` | studio |
| `VERSION.SERVER` / `VERSION.DASHBOARD` / `VERSION.CLIENT` / `VERSION.STUDIO` | server / dashboard / client / studio |
| only `docs/`, `CHANGELOG.md`, `tools/dev-workflow/` | nothing: tell the owner, do not install |
| anything else not copied into `playable\` (for example `source/development-tools/`) | nothing |
| installed commit unknown or not in the history | install that component (conservative) |

A server-only install does not touch the dashboard or the client and does not need the dashboard closed; the dashboard stays open (or is
started if it was closed) to start the server. A dashboard-only install does not touch the server or the client: it keeps running while
the dashboard is replaced. A **client-only** install replaces `runtime/dashboard-client` and leaves the server and the dashboard running;
the dashboard serves the new files on the next request. A dashboard install no longer installs the client: the two have separate
versions since 2026-12-02.

### 6.3 Run it

From the repository root (or give the full path to the script):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components server
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components dashboard
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components client
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components both
powershell -NoProfile -ExecutionPolicy Bypass -File ".\tools\dev-workflow\install.ps1" -Components all
```

- `-NoStart` — install and push but leave the server stopped (the owner said "non avviare"); it applies to server, dashboard and all installs.
- `-NoPush` — do not push (the owner said "non pushare").
- `-AllTests` — run every server test instead of the ones the changed files can affect (see 6.4.1).
- `-Playable <path>` — only when the playable folder is not the default `..\playable` beside the repository; normally omit it.

**Do not run `version.ps1 bump` before `install.ps1`**: the script bumps the counters itself, and a manual bump would count twice.

### 6.4 What the script does, in this exact order

1. Refuses a dirty working tree (exit 10).
2. Bumps `VERSION.SERVER`, `VERSION.DASHBOARD`, `VERSION.CLIENT` and/or `VERSION.STUDIO` with `version.ps1`, and commits the version change.
3. Server install (`server`, `both` or `all`): stops the server with `stop_server.ps1` if it is running. Dashboard install (`dashboard`,
   `both` or `all`): closes the dashboard. Since 2026-11-24 the server is detached from the dashboard (it is stopped through its own
   control pipe), so a **dashboard-only install leaves a running server alone**: the dashboard closes without asking anything, is replaced
   and reopened, and finds the server running. A **client-only install** does not stop or close anything: it replaces the files under
   `runtime/dashboard-client`, and the dashboard serves them on the next request.
4. Server: builds `source/server/Tests/Tests.csproj -c Release` and runs `dotnet test --no-build` **for the tests the changed files can
   affect** (owner 2026-11-24, see 6.4.1). Dashboard or client: runs the dashboard's own tests first, then builds the dashboard and/or
   `OfflineDaoc.Dashboard.Client`.
5. Checks that the built DLLs report the expected product version (`<base>.<counter>+<commit>`); a mismatch stops before copying.
6. Copies `GameServer.dll`/`.pdb` to `runtime/server`, `runtime/server/lib` and `runtime/server/win-x64`. It also copies `CoreBase.dll`,
   `CoreDatabase.dll` or `CoreServer.dll` (and PDBs) when the source under the matching folder changed since the installed build.
   A server install also copies `QUICK COMMANDS.txt`, `ALL SERVER COMMANDS.txt`, `THIRD_PARTY.md` and `LICENSE` from the repository root to
   the root of `playable` (owner 2026-11-25; the repository copy is the current one). A change to these files alone does not call for an
   install, they travel with the next server install.
   Dashboard: exe, dll, pdb, deps and runtimeconfig, `System.Data.SQLite.dll`, `runtimes/win-x64` and `win-x86`, `Web/app` to `web`,
   `START DASHBOARD.cmd`. Client: mirror of `bin/Release/net10.0-windows/win-x64` to `runtime/dashboard-client`.
7. Verifies SHA-256 of every copy and stops on a mismatch (exit 15).
8. For a server, dashboard or all install: starts the dashboard if it is closed and waits for its window; starts the server with
   `start_server.ps1` unless it is already running (a dashboard-only install) or `-NoStart` is given. A client-only install leaves both as
   they are.
9. When the server is installed, waits for `server-build.json` to report the new server version; then pushes `main` unless `-NoPush`.

#### 6.4.1 Which tests run

The server build is always complete; only the test run is narrowed. `Get-TestSelection` looks at the files changed between the installed
server build and `HEAD`: it takes the type names every changed `.cs` file declares (and its file name), finds the test files under
`Tests/UnitTests` that mention one of them, and runs their `UT_*` classes with `--filter`. `-Detect` prints the choice (`tests: …`) when the
server is to be installed; the install prints it again before running.

It runs **all** the tests (and prints why) when: `-AllTests` is given; the installed build is unknown or not in the history; a project, props,
resource or other non-`.cs` file under `source/server/` changed, or a foundation project (`CoreBase`, `CoreDatabase`, `Pathing`); a `Tests`
file other than a `UnitTests/*.cs` changed; a source file was deleted or renamed; more than 60 C# files changed; or the changed names are used
by more than 80 test files. It runs **none** when no C# file under `source/` changed, or when no test mentions the changed files (the build
still has to pass).

The mapping is by name, so a behaviour that reaches a test only through a name the changed file does not declare is missed. After a change to
something that many systems share, or before closing a version, run `-AllTests`. The dashboard's code (`Web/`, `Shared/`) has its own test
project, `source/tools/OfflineDaoc.Dashboard.Tests` (since 2026-11-24): a dashboard or client install (`dashboard`, `client`, `both` or
`all`) runs all of it, first, before anything is closed, and it needs no stopped server. It is not narrowed by the changed files: it takes
seconds.

No backups are made (owner decision). The hash check is the safety net. The script never kills a process and never copies over a
running server.

### 6.5 If something fails

The script stops at the first failure and exits with one of these codes. Read the last lines before doing anything.

| Code | Meaning | What to do |
|---|---|---|
| 10 | dirty working tree | do not reset or clean; commit the change (or ask the owner), then run "installa" again |
| 11 | a process state or git step failed | read the message; the server may be stopped; do not kill anything |
| 12 | build failed | fix the code, commit, run "installa" again |
| 13 | tests failed | same; do not install an untested build |
| 14 | the built DLL has the wrong product version | do not copy by hand; check `Version.props` and the counters, then rebuild |
| 15 | copy or hash mismatch | do not start the server; find the locked file or the wrong folder, then ask |
| 16 | the dashboard did not close or open | close it manually; never kill it |
| 17 | the server did not start | the build is installed; read `server/logs` (section 11) |
| 18 | push failed | the installation is valid; report the exact git error; never force-push |

A failed build or test **keeps the bumped number** (owner 2026-11-23: skipped numbers are accepted). Do not revert the version commit
automatically.

### 6.6 Verify and report

After a successful run:

- `server-build.json` in `runtime/server` reports the new `Version` and `Commit`; the desktop dashboard shows `VERSION ...` (dashboard),
  `SERVER ...` and `CLIENT-ONLY ...`; the web `/api/v1/capabilities` has `serverVersion`, `serverCommit`, `serverBuildTime`,
  `clientVersion`, `clientCommit`, `clientBuildTime`.
- The client-only window shows its own `CLIENT ...` version plus the dashboard and server versions; the web client manifest reports the
  product version of `OfflineDaoc.Dashboard.Desktop.Client.dll`.
- `CoreServer` is running once, port 10300 listens, and the dashboard has one process (a client-only install leaves them as they were).
- The log's new errors and warnings are checked against the known ones (section 11): door/navmesh messages and
  `ParthananFarmController` are known start-up noise, not new.
- The report to the owner includes: the commit, the versions installed (server, dashboard and/or client), the SHA-256 of
  `GameServer.dll`, the PIDs, the test result, the push result, and what was not checked. Automated tests are not an in-game check.

### 6.7 Manual fallback (only when the script cannot do it)

The normal path is always `install.ps1`. If a manual copy is unavoidable, the server and the dashboard are stopped, no backup is made,
`GameServer.dll`/`.pdb` come from `source/server/build/Tests/Release/lib` (not `bin/`), the three folders are
`runtime/server`, `runtime/server/lib` and `runtime/server/win-x64`, the SHA-256 of all four copies must be identical, and the
dashboard files come from `bin/Release/net10.0-windows` with the dashboard closed. Never leave a half-copied install or a running
process with a replaced DLL.

---------------------------------------------------------------------------------------------------

## 7. Stop and start the server

The server is started and stopped with the buttons **START SERVER** / **STOP SERVER** of the dashboard (`runtime\dashboard\OfflineDaoc.Dashboard.Desktop.exe`). One server at a time: the game port is **10300** and a second server cannot use it. The
dashboard must be open on an interactive Windows desktop for the scripts below.

Two PowerShell scripts drive those buttons through Windows UI Automation (they click the buttons the owner would click):
`tools/dev-workflow/stop_server.ps1` and `tools/dev-workflow/start_server.ps1`. They drive the dashboard and refuse to run when there is not exactly one such process. Stop a server with the same program that started it: the dashboard
asks "Stop server" (force-close?) for a server started by another program, and the script never agrees to that.

```powershell
# stop (waits up to 240 s; presses OK on the "Shutdown pending" box; never kills anything; exit 8 if the dashboard asks "Stop server")
powershell -NoProfile -ExecutionPolicy Bypass -File "$Repo\tools\dev-workflow\stop_server.ps1"
# start (waits for port 10300 to listen, up to 480 s; answers "Yes" to the "Low available memory" box;
#        stops if a dialog needs a person: "Unsaved bot goals", "Invalid bot goals", "Cannot start")
powershell -NoProfile -ExecutionPolicy Bypass -File "$Repo\tools\dev-workflow\start_server.ps1"
```

- Exit codes: 0 ok, 2 wrong number of dashboard/server processes, 3/5 button missing or disabled, 4 server still running after 240 s,
  6 port not listening after 480 s, 7 a dialog needs the owner, 8 the dashboard asks to force-close a server it did not start.
- Only run them when the owner asked you to start/stop (or authorised a scheduled shutdown). Usually the owner says "avvio io".
- A server start takes about a minute for the world to load, then the bots enter in the **staggered login queue** (highest level first)
  over many minutes; groups of RvR bots do not form in the first 5 minutes.
- To stop in an emergency and shut the PC down (only when the owner authorised it): stop the server with the script; if it will not stop,
  `Stop-Process -Name CoreServer -Force`; then in **PowerShell** `shutdown.exe /s /t 90` (cancel with `shutdown /a`).

---------------------------------------------------------------------------------------------------

## 8. The dashboards

"The dashboard" has **two halves**:

1. **Server side:** `AutonomousRvrDashboard` (in `GameServer.dll`) writes `runtime/server/rvr-world.json` every 30 seconds: keeps
   (owner, state, forces), relics, raids, the "Patrol - <zone>" rows and the participants of each event, and the battleground
   summary. This part is installed with the server build (section 6).
2. **Dashboard side:** the tabs "Active RvR"/"Realm events" and "Battlegrounds" of the WPF dashboard read that file. The per-bot roster tab reads the
   saved bot rows from the database. This part is the dashboard program (section 9) and needs its own build and install.

START on a relic keep starts a relic raid as a test, not a free siege, and the Options tab has a "Realm raids" section (attackers,
defenders, third realm, dragon attackers). See [RELIC-RAID.md](RELIC-RAID.md). START on a dragon row starts a dragon raid
as a test; see [DRAGON-RAID.md](DRAGON-RAID.md).

Look at the data without the dashboard:

```bash
cd "$PLAY/runtime/server" && python -I - <<'E'
import json
d=json.load(open('rvr-world.json',encoding='utf-8'))
print(d['UpdatedUtc'], d['Running'])
for o in d['Objectives']: print(o['Kind'],'|',o['Name'],'|',o['Owner'],'|',o['State'],'|',o['Forces'].replace('\n',' / ')[:120])
print(len(d.get('Participants') or []),'participants')
E
```

---------------------------------------------------------------------------------------------------

---------------------------------------------------------------------------------------------------

## 9. The WPF dashboard

`source/tools/OfflineDaoc.Dashboard.Desktop` is the dashboard, a WPF window (see its README); it replaced the old launcher on 2026-11-11:
the live bot snapshot, server start and stop, the options (saved only with the server stopped), the groups, RvR and battleground views,
the event records and the bot goals, and ENTER REALM. It compiles three server files directly into itself
(`BotGoalSettings.cs`, `RealmEventRecordStore.cs`, `BotAiDelayReport.cs`, see the `.csproj`) and takes its version from `Version.props`
(the `VERSION` base plus the `VERSION.DASHBOARD` counter). The client-only program has its own `VERSION.CLIENT` counter and therefore its
own version, independent of the dashboard.
It never refreshes by itself (only its clocks tick): REFRESH reads everything again. The small window of a computer that only
plays is a program of its own, `source/tools/OfflineDaoc.Dashboard.Client` (server address in `runtime/server-address.txt`, account in `runtime/account.txt`,
CHECK, ENTER REALM): self-contained, nothing to install, offered by the web dashboard as a zip (DOWNLOAD CLIENT, from `runtime/dashboard-client`). The window has no automated tests; the pure
parts of its web service (`Web/`, see its README) are compiled into the server's test project (`UT_DashboardWeb`). The web service (read only, port 10350,
off until the OPTIONS tab's box is ticked) needs the ASP.NET Core Runtime on every computer that starts the dashboard, and the
install copies the `web` folder too.

```bash
cd "$REPO/source/tools/OfflineDaoc.Dashboard.Desktop"
dotnet build -c Release --nologo -v q -nodeReuse:false 2>&1 | grep -E "error|Errori|Avvisi"     # 0 and 0
# output: bin/Release/net10.0-windows
```

Install it with `install.ps1 -Components dashboard` (or `both`), which copies the exe, the dll, the `.deps.json`, the `.runtimeconfig.json`,
`System.Data.SQLite.dll`, the `runtimes\win-x64` and `win-x86` native files, `START DASHBOARD.cmd` and `Web/app`, with the dashboard closed. It decides that the server is
running by the game port (10300), so run it on a copy of the install if the real server must not be seen.
The owner's own test of it was still to come on 2026-11-05.

---------------------------------------------------------------------------------------------------

## 10. The world database

`runtime/data/opendaoc.sqlite3.db` holds the world (spawns, items, spells, keeps, NPCs) **and** the owner's saves (character, bots,
inventories, economy). It is not in Git and a played copy never leaves the machine.

- **Backups go in `playable/runtime/backups/`.** For a consistent copy use the SQLite backup API, `.backup` or `VACUUM INTO`; if you copy
  files by hand, stop the server and keep `.db` + `-wal`/`-shm` together. Never put backups in the repository or `runtime/server`.
- **Changes to the world are made only through scripts** in `tools/claude-version/`, each with a *restore*: look at an existing one
  (`set_raid_buff_seconds.py`, `add_dragon_raid_heralds.py`) and copy its pattern: refuse to run while
  `CoreServer` is running, write the old values to a small json beside the database (or take a copy), print what it changed, accept `restore`
  and `--db PATH`. Run: `python -I tools/claude-version/<script>.py [restore] [--db <path>]`, with the server **stopped**.
- **Orphan unique items** are cleaned by the server itself at every start, before the world and the bots load: every `ItemUnique` row
  that no `Inventory.UTemplate_Id` references is deleted. The only code path to an `ItemUnique` is that inventory relation. Before the
  first cleanup the owner keeps a full database backup in `runtime/backups/`; there is no archive table. Large cleanups also run
  `VACUUM` to compact the file.
- Settings the owner can change live in the dashboard and are stored in `offline_population_settings`, `offline_local_options` and
  `runtime/server/bot-goals.json` (the bot goals per level band; an old value there can override a code default).
- **Reading** the database while the server runs is fine if you open it read-only:

```bash
cd "$PLAY/runtime/data" && python -I - <<'E'
import sqlite3
c=sqlite3.connect('file:opendaoc.sqlite3.db?mode=ro',uri=True,timeout=5)
# the autonomous bots: one row each. Columns include Name, Realm (1 Alb, 2 Mid, 3 Hib), Level, Activity, ObjectiveKind (RvR, SoloPve, GroupPve...),
# ObjectivePhase, CurrentGoal, ObjectiveProgress, RegionId, ZoneName, X, Y, Z, IsOnline, IsAlive, LastUpdateUtc, DeathCount, MoneyCopper
print(c.execute("select ObjectiveKind,count(*) from offline_world_bots where IsRetired=0 and IsOnline=1 group by 1").fetchall())
E
```

  The saved activity is queued for saving by the controller whenever it changes (progress text changes are coalesced), so it is what the dashboard shows, a few seconds old.
- **Never** write to the database from outside while the server runs (SQLite is locked by the server; the symptom is "database is locked").

---------------------------------------------------------------------------------------------------

## 11. Reading the server logs (the check you will be asked for most)

Files in `runtime/server/logs/`: `server.log` (current, size-rotated into `server.YYYY-MM-DD.N.log`), `warn.log`, `error.log`.
A **run** is one server process: find its start with `grep -n "Current directory is" server.log | tail -1`; if the run is long
the early part is in the dated files, so concatenate: `cat server.2026-10-31.3.log server.log > /tmp/n.log`.

```bash
cd "$PLAY/runtime/server/logs"
S=$(grep -n "Current directory is" server.log | tail -1 | cut -d: -f1); tail -n +$S server.log > /tmp/run.log
grep -oE "RVR_[A-Z_]+" /tmp/run.log | sort | uniq -c | sort -rn | head -30         # what RvR did, by marker
grep -E "RVR_SIEGE_MARCH|RVR_SIEGE_STARTED|RVR_KEEP_TAKEN|RVR_EVENT_ENDED" /tmp/run.log | cut -c1-230
grep -c "database is locked" /tmp/run.log
grep -E "^[0-9/]+ [0-9:]+ \| (ERR|FATAL)" /tmp/run.log | cut -c16-130 | sed -E 's/[0-9]{3,}/N/g' | sort | uniq -c | sort -rn | head
```

Log line format: `MM/DD HH:MM:SS | LVL | Logger | message`. Markers worth knowing:

| Marker | Meaning |
|---|---|
| `RVR_BOT_KILLED` | a bot died in RvR: victim, killer and `killerType` (GameBot, GuardFighter, ...), region, zone |
| `RVR_SIEGE_MARCH` / `RVR_SIEGE_STARTED` / `RVR_KEEP_TAKEN` / `RVR_EVENT_ENDED` | the life of a siege (`mustered=N` = attackers at the border keep when the army marched) |
| `AUTONOMOUS_RVR_ROSTER` | an RvR group was formed, with its roles |
| `AUTONOMOUS_GROUP_TASK_ENDED` | a group ended: read its `reason`. An RvR group whose task time is up ends with "Task ended at the border keep": after `AUTONOMOUS_GROUP_DISBAND_STARTED` the leader takes the party to the nearest border keep and it dissolves there (a committed siege delays the end). "Shared group task expired" is the PvE ending |
| `AUTONOMOUS_GROUP_RVR_EVENT_OVER` | an RvR group left a finished siege and went back to patrol |
| `RVR_KEEP_ROUTE_FAILED`, `RVR_KEEP_UNREACHABLE` | no route to a keep; the force gives it up for 20 minutes |
| `RVR_STRANDED_RELEASED`, `RVR_OFF_MESH_RETURNED` | a stranded bot (three failed keep routes from one spot, or no mesh within 768 units) released as a casualty, without dying; `wasLeader=` / `successor=` say whether the leadership passed on |
| `RVR_RENDEZVOUS_CUT_OFF` | an RvR regroup point on a cut-off patch of mesh was moved: `moved=ground` (nearest usable main ground) or `moved=keep` (the border keep gate) |
| `RVR_KEEP_DEFENDER_CAP` | the per-siege defender cap rolled when a bot keep assault opens: `defenders=16`, `24` or `32` |
| `REALM_HIGH_KING_CROWNED`, `REALM_HIGH_KING_VACANT` | the player High King of a realm was crowned or the throne became vacant; `reason=` says why |
| `REALM_KING_APPOINTED`, `REALM_KING_VACANT` | the autonomous-bot King of a realm was appointed or the throne became vacant; `reason=` says why |
| `RVR_KEEP_TRAVEL_STALL`, `RVR_RALLY_DELAY` | a bot stuck on its way, a rally member with no progress for 8 minutes |
| `AUTONOMOUS_RVR_LOGIN_AT_KEEP` | a level-50 bot logged in at its frontier keep (`source=` says which point was used) |
| `RVR_MENU_DRAW` | what the leader's random menu gave a party, written when it changes: `granted=` is the entry that produced the plan (defense / assault / relic / open assault / patrol), `refusedBefore=` the entries tried first that had nothing to offer (e.g. `assault` with `events=0`); `locked=True` is the patrol (20 to 45 minutes; a party with no patrol zone is never locked) |
| `RVR_PATROL_POINT` | a party's patrol point changed: `reason=first` (first point, or the last patrol was interrupted by a defense / assault), `reached` (the leader came within 1,250 units), `expired` (5 minutes); `heldSeconds`, `leaderDistanceToPrevious` and the next point. A point that is kept is not written |
| `RVR_PARTY_FIGHT` | an RvR party starts (`state=start`: how many fight, where, the targets) or stops (`state=end`: seconds, how many are dead) fighting; read it with the patrol point and the regroup |
| `RVR_FRONTIER_TRANSPORT_REFUSED` | an RvR bot could not start a frontier crossing; `reason=` names the test (no passage, no porter, no merchant, no home hop) |
| `RVR_RELEASED_MEMBER_FREED` | a member waiting for a release pickup was freed because its new leader cannot come for it |
| `RVR_FRONTIER_DEPARTURE` | members boarded a frontier porter; `RVR_RENDEZVOUS_MOVED` the leader moved the rendezvous to another frontier |
| `RVR_COALITION_FORMED` / `RVR_COALITION_JOINED` / `RVR_COALITION_LEFT` / `RVR_COALITION_PROMOTED` | the attacking groups of one assault, in joining order (`groups=`, `bots=`, `leader=`): the organizer first, a group of four members or more only; when the leader leaves, the next group takes the command. The march follows `leader=` |
| `AUTONOMOUS_GROUP_RVR_WIPED` / `RVR_FORCE_WIPED_WITHDRAWN` | a group with every member dead or waiting at the portal keep left the siege and went back to patrol (it does not rejoin; it stays out of events for 30 minutes and its patrol starts again) |
| `RVR_CONQUEST_GAP_ROLL` | a realm ended an automatic assault, a retake included, and drew how long it waits for the next (`waitMinutes=`, 30 to 60; `region=` only for a conquest) |
| `RVR_OPEN_DEFERRED` | a realm that could open an assault did not, because another realm opened one less than 10 minutes ago (`openedBy=`, `minutesLeft=`) |
| `RVR_GROUP_LEADER_SUCCEEDED` | the party's leader fell and a successor took over where it fell |
| `RVR_LEADER_FETCHES_RELEASED_MEMBER` / `RVR_MEMBER_TELEPORTED_TO_RENDEZVOUS` | the leader goes for a casualty waiting at its border keep / a stranded member was put on the rendezvous |
| `AUTONOMOUS_GROUP_NO_SHOW` | a member missed the meetup; the JSON carries its slot, the distance to slot, rendezvous and leader |
| `RVR_DUNGEON_CROSSING_REFUSED`, `SIEGE_RAM_REFUSED` | an RvR bot was refused a frontier dungeon (they are excluded from RvR, relic raids and hunts included) / a siege ram summon was refused |
| `RELIC_RAID_*`, `RAID_*` | relic raids: start, groups, legs, phases, carrier, end; the full list is in [RELIC-RAID.md](RELIC-RAID.md), section 6 |
| `DRAGON_RAID_*` | dragon raids: start, phases, army falling, end; see [DRAGON-RAID.md](DRAGON-RAID.md), section 6 |

Fairplay Mode (server property `pvp/fairplay_mode`, on by default, set in the dashboard Options tab with the server stopped;
`AutonomousFairplay`): while it is on, a party ignores a solo player or bot, a solo ignores a party that is not in combat, and a solo that
attacks a party in combat may then be attacked by anyone (it is fighting a party); and no bot picks a player or bot that is grey to it, nor one
it is grey to, at every level (a grey that attacks is fought back). It governs the bots' target choice; players choose their own targets.

Pets in PvP (owner 2026-11-25): every controlled pet is ignored except the necromancer's servant (its owner's body); a player or a bot is
always chosen first and a pet is attacked only when no player or bot is available. A pet that attacks a healer of the group (Cleric, Friar,
Druid, Warden, Healer, Shaman) is controlled (mez, root, stun) by any member that can, within 2,000 units of the healer, never attacked. A
melee stun style is allowed too: the bot stuns the pet and leaves it at once (at most two swings), it never stays on the pet. Without a
control spell or stun style the pet is ignored. The explicit order of a player to a companion wins over this rule.

A stealth class on its own (Infiltrator, Shadowblade, Nightshade, Hunter, Scout, Ranger; not the Minstrel) is not a party and patrols no
zone (owner 2026-11-25): it is given one of six ambush rectangles (for the moment not the two in its own realm's frontier: Albion not
Hadrian's Wall, Midgard not Odin's Gate, Hibernia not Emain Macha), the one with the fewest bots of its realm, and patrols
random walkable points of it, both sides of the wall, each point for 25 minutes or until it is reached; inside any of the six
rectangles it is in stealth (`AutonomousRvrAmbushAreas`, `AutonomousAmbushStealth`; the rectangles in `docs/FRONTIER-GATES.md`; the points are
logged as `RVR_AMBUSH_POINTS`).

RvR rules in force (2026-11-03, timings 2026-11-10; see the class comments for the owner's words): a party patrols 20 to 45 minutes (drawn each time) after it assembles and
after every objective, unless it has no patrol zone (every zone of its realm holds three groups), which leaves it free; the patrol is broken only to defend or to bring a mustering assault to its minimum army (two groups and 16 bots, `MinimumArmy`; groups smaller than four members cannot
aggregate, lone bots are recruited and merged into a party first); a keep muster (12 minutes) that is still thin at its deadline is extended up to three times (12, 6 and 6 minutes, 36 in all; `RVR_MUSTER_EXTENDED` says which) and then
cancelled and the parties go back to patrol; the march is led by the leader of the organizing group (the first in the coalition),
group leaders follow it and members follow their own leader; each attacking group takes its own block at the siege camp; a group
wiped out in a siege leaves it and returns to the border keep of its frontier; like every party at the end of an RvR event, it goes
back to patrol only after every member is back at that keep, released members included; defense and the third realm have no coalition: each group chooses alone, the defenders
gather at a friendly keep and march together, each group behind its own leader; an assault (conquest of another frontier or retake of the own) waits
30 to 60 minutes (drawn per realm) after the end of the previous attempt, and a realm opens no assault within 10 minutes of another realm's opening; a keep can be attacked again 5 minutes after its siege ended, and the retake after a player captured a keep musters 5 minutes plus up to five extensions of 5 (`RVR_MUSTER_EXTENDED`) and then marches with who is there; a party changes frontier on foot behind its leader to the realm's border keep and
through the portal.
| `BG_KEEP_STATUS` | every 5 minutes per battleground, the central keep's state |
| `AUTONOMOUS_DEATH_ROUTE_REPLAN`, `AUTONOMOUS_ROUTE_THREAT` | PvE bots re-planning after deaths / choosing to pull or avoid |
| `AUTONOMOUS_ROUTE_NODE_NUDGE` | a bot whose `PathFound` route was blocked by a wall/ledge was moved along its own path, after every short hop and before the relocation: `attempt=1..5` means 200/400/600/800/1024 units, one per minute; the path is rebuilt from the new point |

Normal noise at every start (not a problem): `No npctemplate with ID ... found`, `Failed to register door in pathfinding provider`,
`LineXSpell Spell Adding Error`, `Tried to load a null spell`. A real problem: an `ERR` with a stack trace in `AutonomousXxx`, repeated
`database is locked` (a couple per hour is the known low-rate issue), a `RVR_KEEP_TRAVEL_STALL` repeating for one bot.

**A log check is read-only.** Report: what happened (numbers), what looks wrong, the probable cause (say "from the code" or "from the log"),
a proposal, and what you could *not* verify. Do not fix until the owner says to.

---------------------------------------------------------------------------------------------------

## 12. Editing code safely (patterns that worked)

- Read the file around the change and the class comment first; the comments carry the owner's decisions with dates. Keep the owner's
  decisions: when you change a rule, write `Owner YYYY-MM-DD: ...` in the comment so the next person knows who decided.
- Make the edit with the editor tool, or with a small Python script that replaces an exact unique string and fails if it matches 0 or
  2 times, and that keeps CRLF. Then build; a green build is not a test of behaviour.
- Add or adapt a unit test for a rule that can be tested without a world (pure helpers such as `AutonomousRvrFormation`,
  `AutonomousGroupPace`, `AutonomousRvrPatrolLock`, `BotLineOfSight.ShouldCheck`). Behaviour inside the running world cannot be unit tested here:
  say "not tried in game".
- Do not widen a change: no cleanups of nearby code, no reformatting of whole files (it ruins the diff and the blame).
- Never start a server from a test or a tool. Never touch the original client files.

---------------------------------------------------------------------------------------------------

## 13. Releases (not written yet)

There is no release and no release system yet. The first release will be **0.1**. Versioning and tags are in section 5.1: each installation bumps the component's build counter, and closing a base creates the `v<base>` tag. The plan decided on 2026-11-05: the world database is a
fixed base (the owner's own game database with his progress removed) kept in the project's Releases, never in Git, plus numbered world SQL
scripts kept in Git; a ledger table in the database records which scripts were applied; a check proves that the base plus all the scripts
equals the clean world of a version; the convention for the scripts is in `world/README.md`. `source/tools/progress-policy.json` lists the tables that hold a player's
saves and `source/tools/release-world-defaults.json` the default keeps, doors and relics of a clean world. A public package must never ship
`account.txt`, a played database, DXVK or diagnostics. A normal change does not need any of this: it needs only sections 5 and 6.

---------------------------------------------------------------------------------------------------

## 14. When something goes wrong

| Symptom | Cause / action |
|---|---|
| `shutdown /s ...` prints the syntax help | Git Bash rewrote `/s`. Use PowerShell: `shutdown.exe /s /t 90` |
| The copy of `GameServer.dll` fails | the server or dashboard still runs. Ask the owner to stop it |
| Hash of an installed copy differs | rebuild and copy again; check that you copied `build/Tests/Release/lib`, not `bin/` |
| `database is locked` in the log | a background save collided with another writer; a few per hour are known. Do not edit the database while the server runs |
| `start_server.ps1` aborts with exit 7 | a dialog needs the owner (unsaved/invalid bot goals) |
| A scheduled job did not run | scheduled prompts live only while the Claude session is open and idle |
| Bots stand still / groups do not form | check the first 5 minutes after a start (RvR groups are held back by design) and the first 30 of a group (patrol), then the logs of section 11 |

---------------------------------------------------------------------------------------------------

## 15. Cheat sheet (the commands that matter)

```bash
# state
cd "$REPO" && git status --short && git log --oneline -5
# build + test (only with the server stopped)
cd source/server && dotnet build Tests/Tests.csproj -c Release --nologo -v q 2>&1 | grep -E "error|Errori" ; dotnet test Tests/Tests.csproj -c Release --no-build --nologo 2>&1 | tail -3
# install (on "installa"; -Detect is read-only and says what changed)
powershell -NoProfile -ExecutionPolicy Bypass -File "$REPO/tools/dev-workflow/install.ps1" -Detect
# then one of: -Components server, dashboard, client, studio, both (server+dashboard), all (server+dashboard+client+studio)
powershell -NoProfile -ExecutionPolicy Bypass -File "$REPO/tools/dev-workflow/install.ps1" -Components server
# commit (push only on "push" or inside "installa")
git add <files> && git commit -F - <<'E' ... E
# logs of the current run
cd $R/logs; S=$(grep -n "Current directory is" server.log | tail -1 | cut -d: -f1); tail -n +$S server.log > /tmp/run.log
```
