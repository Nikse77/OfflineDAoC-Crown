# Playing over the LAN: a server PC and one or more client PCs

The server can run on one PC (always on) while the game is played from others on the same network. Set up on 2026-11-11 with one
server PC and one client PC; a second client PC and a second account are described below but were **not** tried with two real players.

## The server PC

- It holds `playable\` (server, database, client), the repository and the work with the AI agent. The dashboard and the scripts
  `tools\dev-workflow\start_server.ps1` / `stop_server.ps1` need an interactive Windows session that stays open and unlocked.
- **A fixed address.** Give the server PC a fixed LAN address in the router. Put it in the three address lines of **both**
  `runtime\server\config\serverconfig.xml` and `runtime\server\win-x64\config\serverconfig.xml`: `IP`, `RegionIP` and `UdpIP`
  (they are `127.0.0.1` in a fresh copy). If the address changes, the server cannot bind: update the three lines.
- **Ports:** TCP **10300** (the game) and UDP **10400** (`RegionPort` = `UdpPort`). UPnP is off. Allow them in Windows Firewall:
  an inbound rule for each, Private profile, remote address limited to your LAN (for example `192.168.1.0/24`).
- **Power:** sleep and hibernate off on AC; no automatic restart with a user logged in (`NoAutoRebootWithLoggedOnUsers`), so an update
  does not stop the server while the session is open.
- **Memory:** the running server holds about 6.5 GB. Compile and run the tests only with the server stopped (see
  [WORKFLOW-AND-COMMANDS.md](WORKFLOW-AND-COMMANDS.md), section 0).
- Only one server can use port 10300 on the network. Check that the server of another PC is stopped before starting this one.

## A client PC

A client PC needs only the game client and the client-only program (no database, no server files, nothing else to install: the program carries its own .NET).

1. Copy `runtime\client-opendaoc` from `playable\` (5 GB, once).
2. On the client PC open the web dashboard of the server PC (`http://192.168.1.68:10350`, the dashboard must be running with its web service on) and press **DOWNLOAD CLIENT**.
   Unzip it next to `client-opendaoc`: the zip holds the folder `dashboard` and `server-address.txt` with the server PC's address (write that file by hand if you do not use the download: one line, for example `192.168.1.68`; without it the program uses `127.0.0.1`).
3. `runtime\account.txt`:
   ```
   Account: <name>
   Password: <password>
   ```
4. Start `START CLIENT ONLY.cmd` (or `dashboard\OfflineDaoc.Dashboard.Desktop.Client.exe`). To have a shortcut with the program's icon on the desktop, run
   `CREATE DESKTOP SHORTCUT.cmd` once (both files are in the zip, next to `dashboard`). **CHECK** tries port 10300 and says whether the server is reachable;
   **ENTER REALM** starts the game.
5. The client's own settings live in the user folder of the Windows account (copy them from another PC to keep the same look and keys).

## A second account (a second player)

- Accounts are created at the first login (`AutoAccountCreation` = True, and `allow_auto_account_creation`). A new `Account:` name in
  `account.txt` is enough; then the character is created in the game.
- `allow_dual_logins` is True. The server limits account creation from one address (`total_accounts_allowed_sameip` 20,
  `time_between_account_creation_sameip` 15), which a second PC does not reach.
- Use a **different account name on each PC**: two PCs with the same `account.txt` would take each other's session.
- **Not tried with two real players.** The game was built around one player. Per-player state (companion modes and orders, groups,
  assists, the opt-in `/bot` pilot) is kept per character in the code, but these are open:
  - two players in the **same group** (a group has one leader and one companion-raid owner): keep separate groups;
  - the load of two players and their companions (a `/raid 80` is 80 more real bots) on the server PC;
  - more database writes ("database is locked" in batch saves is a known issue).
  Check `error.log`, `SERVER_STALL` and the memory of `CoreServer` after the first session with two players.
