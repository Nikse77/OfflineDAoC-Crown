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

### The client updates itself

From the build that carries the updater, the client-only program keeps itself equal to the one the server offers. At start it asks the server's web
service (`http://<server-address>:10350`, so the dashboard must be running there) for the list of files with their hashes. When its version differs it
downloads only the files that changed (the .NET files almost never do: about 2 MB instead of 140), checks every hash, keeps a backup of what it replaces,
and a small script copies the new files once the program has exited and starts it again.

- Nothing to do: it happens at start, with a small progress window. If the server or its web service is off, the program starts as it is.
  The web service lives in the dashboard on the server PC: with that dashboard closed (the server can keep running) the clients do not update.
- A failed download or a hash that does not match changes nothing; the reason is written to `dashboard-update\update.log` (next to `dashboard`).
- **UPDATE** (next to CHECK) does it on demand and checks the hash of every file, whatever the version: use it when a file was deleted or you
  suspect a damaged one. It says "All N files match the server's", or fetches what differs and restarts the program. A file the program needs
  to start cannot be restored this way if it is missing (the program does not start): download the zip again.
- The server PC's own client (server address `127.0.0.1`) does not update itself: the installation does it.
- `--no-update` starts the program without looking for an update. `account.txt`, `server-address.txt` and the user's settings are never touched.
- A client downloaded before this feature has no updater: download the zip once more, then it updates itself.

### The game client files

The same UPDATE also keeps the game client files listed on the server in
`runtime\client-opendaoc\client-sync-files.txt` equal to the server's. The paths in the list are relative to
`runtime\client-opendaoc` (for example `app/game.dll` and `tools/READ.ME`); comment lines start with `#`, Windows separators are accepted,
and a directory entry (`tools/`) includes its files recursively. The list itself is never copied.

- The base game client (about 5 GB) is still copied once; the updater only replaces the listed files. It cannot create a missing
  `client-opendaoc`.
- The check at start only reads the list and says in the window whether an update is needed ("Game client update available — press UPDATE").
  Nothing is downloaded until UPDATE is pressed.
- The game must be closed: while `connect.exe` or `game.exe` of this installation runs, UPDATE leaves the game client alone and says so.
  The client-only program's own files still update.
- Files removed from the server's list are left on the client, never deleted. Only the files in the list are compared.
- The server PC's own client (server address `127.0.0.1`) does not update itself: the installation and the client patch tools update it.
- A file whose hash does not match the server's stops the game client update and restores what was replaced. `game.dll` must be the
  already patched file on the server; the client only verifies its hash, it never patches the DLL.

### The new client

**NEW CLIENT** (under ENTER REALM) is one button for the new client (Crown Client), the program that will replace the original game client.
It lives in `runtime\client-opendaoc\crown-client`, listed in `client-sync-files.txt` like the game client files.

- Pressing it fetches the files of the new client that differ from the server's (only those: the original game may be running), checks every
  hash, and starts `CrownClient.exe`. If a download fails, the version already there stays and the window says why.
- It logs in with the server, the account and the password of this window. They are handed over on the program's standard input, never on
  its command line, and its log (`crown-client\crown-client.log`) holds neither of them.
- For now it logs in and shows the account's characters; it does not enter the world. An account can be in the game only once: close the
  original client first when it uses the same account.
- On the server PC it is started as it is, without looking for an update.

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
