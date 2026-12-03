# Offline DAoC · World Dashboard (WPF)

The dashboard of the game, a native WPF window. It controls the server, shows the bot roster and the RvR
state, creates and deletes bots and starts the game (ENTER REALM). It replaced the old launcher on 2026-11-11
and is the only program of its kind: the launcher is gone, together with its tests.

Run it from `runtime\dashboard\OfflineDaoc.Dashboard.Desktop.exe` (or `START DASHBOARD.cmd` in the
source folder, which builds on first run). It finds the installation by walking up from its own
folder; `--runtime=<folder>` or the `OFFLINEDAOC_RUNTIME` variable override that. `--tab=<name>`
opens a tab (`population`, `groups`, `rvr`, `battlegrounds`, `events`, `records`, `options`,
`goals`, `exchange`, `log`).

## The client-only program (`OfflineDaoc.Dashboard.Client`)

A program of its own (`source/tools/OfflineDaoc.Dashboard.Client`, `OfflineDaoc.Dashboard.Desktop.Client.exe`), since 2026-11-18; it replaced
the `--client` mode of this dashboard. It carries its own .NET (self-contained, Windows x64: nothing to install), has no web service, no database
and no server code. The dashboard offers it as a zip (**DOWNLOAD CLIENT** in the web dashboard, from `runtime\dashboard-client`).
For a computer that only plays (the server runs on another one). A small window with the server address, the account
and the password, **CHECK** (tries the server's port 10300, answers reachable or not), whether the game is already running,
and **ENTER REALM**. It needs only the game client (`runtime\client-opendaoc\app\game.dll`): no database, no server files.
The address is kept in `runtime\server-address.txt` and the account in `runtime\account.txt` (the server creates the
account at the first login). Nothing refreshes by itself. The normal dashboard reads the same `server-address.txt`
for its own ENTER REALM; without the file both use `127.0.0.1`.

An optional **ENTER AS GM** box calls the server dashboard's web service (port 10350) before launching: it can turn GM on or off for the
one account named by "GM ACCOUNT (CLIENT)" in the dashboard's Options (empty means the server's own account), and only while that
account is offline. The server may keep running. The client still has no service, key or database; it sends only its account and the
flag, never the game password. If the server's web dashboard is off, the box stays disabled and ENTER REALM works as before.

## What it shows, tab by tab

| Tab | Content |
|---|---|
| Active Population | A summary by Bot Goals band and active goal (Solo PvE, Group PvE, RvR, BG, parked, offline, other) for the selected realm, then every character of the roster, online or not: race, gender, class, level, zone, task clock, activity, state. Realm filter, search, "online only", "parked only", create (Lv.1 / Lv.50 per realm, Shift = 10, Control = 100), delete one or all, teleport to a bot |
| Active Groups | Every playerbot party (PvE and RvR): phase, shared goal, status, leader and leader zone in the title, puller, town, roles, meet-up and task clocks; the member table is hidden behind SHOW MEMBERS; search by bot, zone or faction |
| Active RvR | Roaming bots and warbands with formation, phase and task clock; **Reset Keeps & Relics** (server stopped, with a row backup) |
| Battlegrounds | Level bracket, central keep, holder, bots inside and on their way |
| Realm Events | Keeps, relics, dragons, epic dungeons and neutral raids with readiness, cooldown and stage; the bots assigned to the selected event; START EVENT / RESET COOLDOWN / STOP EVENT through `realm-events.request.json` |
| Realm Records | The event ledger (`realm-event-records.sqlite3`), filterable, paged, with DELETE ALL RECORDS |
| Options | Player and bot XP, GM access, the client GM account (saved at once, server running or not), announcements, bot login level range, startup ramp, mana and endurance regen multipliers; the other options are saved only with the server fully stopped |
| Bot Goals Setting | The twelve goal percentages (`bot-goals.json`) and the dashboard-owned AUTO POPULATION parameters (target, caps, total cap, cycles and batch); a start is refused while there are unsaved edits |
| Realm Exchange | What is for sale, by realm, plus the 50 most recent sales |
| Server Log | The tail of `runtime\logs\server-console.log` |

Header and footer: START SERVER, STOP SERVER, ENTER REALM,
the six cards (server, online bots, the three realms with their create buttons, bot AI delay),
and DELETE ALL BOTS.

**Deleting bots** (one, or all) with the server running queues a `Delete` command per bot: the server takes each one out of the world and
deletes its saved data, and the guilds the gamebots founded disappear when their last member goes. With the server stopped the dashboard
deletes the data itself, in one transaction: the bots' items and Realm Exchange records, and also the guilds the bots founded (their
`Guild` and `GuildRank` rows, their marks, and their keeps go back unclaimed at the starting keep level); every bot membership is cleared,
including a bot's place in a player's guild. Player guilds and players are never touched.

## How it works

- **Live roster.** A running server only publishes who is online and what each bot is doing when asked, so
  every refresh writes `bot-world.request` and waits for the matching `bot-world.json`. Without it the
  roster would show everybody as parked.
- **Refresh rhythm (owner 2026-11-11).** No automatic refresh: the whole picture is read on opening, on REFRESH,
  when the server exits and after an event command; the server log has its own REFRESH button and the Bot Goals
  tab is repainted with the picture. Only the clocks tick every second, from the published deadlines, with no database read.
- **The server.** `CoreServer.exe` of this installation (found by its
  full path), console in a bounded rolling `server-console.log`, "exit" on its console to stop a server this
  program started, a confirmation before force-closing one it did not. Ready when it listens on port 10300.
- **Locks.** Options, Bot Goals, keep and relic reset and the XP/GM/announcement/login/ramp writes all refuse to
  run while any server of this installation is starting, running or stopping.
- **Shared source.** The files of `Shared\` (`AppVersion`, `BotCharacterGenerator`, `ClientSessionDiagnostics`, `KeepRelicReset`,
  `PortableCredentials`, `RollingServerLog`, `TaskTimerDisplay`) belong to the dashboard. The csproj also compiles three server files
  instead of copying them: `BotGoalSettings`, `RealmEventRecordStore` and `BotAiDelayReport`. The server's test project compiles
  `Shared\BotCharacterGenerator.cs`, which is how the class choice for new bots is tested (`UT_BotCharacterGenerator`).

## Web dashboard (owner 2026-11-18)

The normal window can also serve the dashboard to a browser on the local network, read only. It is **off** until the OPTIONS tab's
"Web dashboard" box is ticked (saved in `runtime\dashboard-web.json`), (the client-only program is a separate one and has none). It listens on port 10350, on this computer and its private network addresses only, and serves two things:

- the files of the web dashboard (`web\`, next to the program; plain HTML, CSS and JavaScript, copied from `Web\app\`), at `/`;
- the services of the contract in `Web\openapi.yaml`, at `/api/v1/...`: the data the tabs show (population, groups, RvR, frontiers,
  events, records, exchange, options, goals, and the realm maps of the MAPS tab with the bots and players as of the last refresh; no server log). They return the last picture; `POST /api/v1/refresh` is the REFRESH button.

Reading needs no key. The actions (start and stop the server, create and delete bots, events, options, goals, keeps and relics, records) are
off until the OPTIONS tab's "Web actions" box is ticked; the dashboard then makes one random key (shown there with COPY and REGENERATE) that
the page asks for once per browser session. Destructive actions also ask for a typed confirmation, five wrong keys from an address block it
for five minutes, one action runs at a time, and each is written to `dashboard-web-actions.log` next to `dashboard-web.json`.
Every computer that starts the dashboard needs the ASP.NET Core Runtime (Kestrel is part of it); the client-only program needs nothing.
The client-only program is offered at `GET /api/v1/client-package.zip` (`Web\ClientPackage.cs`): the folder `dashboard` and a `server-address.txt`
with the address the browser used, read only, no key.
The client program updates itself from `GET /api/v1/client-manifest` (every file with size and SHA-256, plus the product version of the main library) and
`GET /api/v1/client-file?path=<relative path>` (one file of the client folder, never outside it); see `Shared\ClientUpdate.cs`, `docs/LAN-PLAY.md` and `UT_ClientUpdate`.
The pure parts (policy, saved switch, single reading, paging) are compiled into the server's test project (`UT_DashboardWeb`).

## Layout

```
Core/Install.cs            the installation's folders and how they are found
Core/Sql.cs                database helpers and the ServerProperty readers
Core/Text.cs               wording and number formats
Core/ServerAddress.cs      runtime\server-address.txt
Core/ClientCredentials.cs  runtime\account.txt
Core/Models.cs             the roster row (with its clocks), groups, events, objectives, snapshots
Web/                       the web service (Kestrel), its contract (openapi.yaml) and the web dashboard files (app/)
Core/SnapshotReader.cs     the roster, the live snapshot request, the realm-at-war file, the exchange
Core/ServerControl.cs      start, stop and recognise the server
Core/ServerSettings.cs     the options written to the world database
Core/RosterAdmin.cs        create, delete and teleport characters
Core/ClientLauncher.cs     ENTER REALM for the classic client
MainWindow.xaml            the window; MainWindow.*.cs one partial per tab, plus the shell
(the small client-only window is in `../OfflineDaoc.Dashboard.Client`, which shares Install, ClientLauncher, ServerAddress, ClientCredentials and the theme with this program)
Shared/                    code shared inside the program and with the tests (see above)
SalesWindow.xaml           the 50 most recent sales
Theme.xaml                 palette and control styles
```

Requires the .NET 10 SDK to build (the runtime to run). No network access; the only package is
`System.Data.SQLite.Core`.
