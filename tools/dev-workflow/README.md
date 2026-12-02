# Development workflow scripts

PowerShell scripts that install builds and press the dashboard's buttons through Windows UI Automation, so that an AI agent or a
developer can do the same steps as the owner. See [docs/WORKFLOW-AND-COMMANDS.md](../../docs/WORKFLOW-AND-COMMANDS.md): section 5.1
for versions, section 6 for the installation procedure, section 7 for stop and start.

Only run them when the owner asked. The word **"installa"** is the standing permission for the whole `install.ps1` sequence (stop,
build and test, install, start unless "non avviare", push). Never start, stop or copy a build otherwise.

## install.ps1

The only supported installation path (owner 2026-11-23). It installs the server, the dashboard (with the web pages), the client-only
program (since 2026-12-02 a component of its own), `both` (server and dashboard) or `all` (server, dashboard and client), and it bumps
the build counters itself.

Run from the repository root:

```powershell
# read-only: installed versions and commits, source version, INSTALL or up to date
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\install.ps1 -Detect

# install (the assistant decides the component from what changed)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\install.ps1 -Components server
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\install.ps1 -Components dashboard
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\install.ps1 -Components client
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\install.ps1 -Components both
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\install.ps1 -Components all
```

Flags:

- `-Detect` — read-only; exits 0. It reads the product version of the installed `GameServer.dll`,
  `OfflineDaoc.Dashboard.Desktop.dll` and `OfflineDaoc.Dashboard.Desktop.Client.dll` (`0.2.<counter>+<commit>`), diffs that commit
  against `HEAD`, and recommends a component. An unknown installed commit or one not in the history recommends installing that
  component.
- `-NoStart` — install and push but leave the server stopped (owner said "non avviare").
- `-NoPush` — do not push (owner said "non pushare").
- `-Playable <path>` — only when the playable folder is not the default `..\playable` beside the repository.

What it does, in order:

1. requires a clean working tree;
2. bumps `VERSION.SERVER`, `VERSION.DASHBOARD` and/or `VERSION.CLIENT` with `version.ps1` and commits the version;
3. stops the server with `stop_server.ps1` for a server install, closes the dashboard for a dashboard install; a client-only install
   leaves both running;
4. builds `source/server/Tests/Tests.csproj` and runs the tests, or builds the dashboard and/or the client (the dashboard's own tests run
   first for a dashboard or client install);
5. checks that the built DLLs report the expected product version;
6. copies `GameServer.dll`/`.pdb` to `runtime/server`, `runtime/server/lib` and `runtime/server/win-x64`; copies
   `CoreBase`/`CoreDatabase`/`CoreServer` too when their source changed, and the four text files of the repository root
   (`QUICK COMMANDS.txt`, `ALL SERVER COMMANDS.txt`, `THIRD_PARTY.md`, `LICENSE`) to the root of `playable`; installs the dashboard
   files and `Web/app` and/or the client mirror;
7. verifies the SHA-256 of every copy;
8. reopens the dashboard, starts the server with `start_server.ps1` for a server/dashboard install unless `-NoStart`, and pushes `main`
   unless `-NoPush`.

No backup copies are made (owner decision); the hash check is the safety net. The script never kills a process and never copies over a
running install. **Do not run `version.ps1 bump` before it**: the counters would be bumped twice.

Exit codes: 0 ok; 2 usage; 10 dirty tree; 11 process state or git step; 12 build; 13 tests; 14 wrong product version; 15 copy or hash;
16 dashboard; 17 server start; 18 push. A failed build or test keeps the bumped number (owner 2026-11-23: skipped numbers are accepted).

## version.ps1

The product version is the base in `VERSION` plus the component's counter, `0.2.<counter>`. The server uses `VERSION.SERVER`; the
dashboard and web dashboard use `VERSION.DASHBOARD`; the client-only program has its own `VERSION.CLIENT` counter (owner 2026-12-02).

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 show
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 bump -Component server
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 bump -Component dashboard
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 bump -Component client
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 bump -Component both
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 bump -Component all
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 increase     # next minor
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev-workflow\version.ps1 set -Next 0.3
```

- `bump` adds one to the chosen counter. `install.ps1` calls it; run it alone only to prepare a build that will not be installed.
- `increase` and `set` close the current version: they require a clean tree, create the annotated tag `v<current base>` at `HEAD` (the last
  commit of the closed version), reset all three counters to 0 and write the new base. They do not commit: commit the version change,
  then push the branch and the tag.

`Version.props` composes the product version. The assembly version stays `1.0.0.0`: `CoreServer.deps.json` binds
`GameServer, Version=1.0.0.0`, and any other assembly version makes `CoreServer.exe` fail at start-up with `FileNotFoundException`.

## stop_server.ps1 and start_server.ps1

They drive the dashboard's **STOP SERVER** / **START SERVER** buttons, exactly as the owner would.

- `stop_server.ps1`: needs exactly one dashboard and one `CoreServer`; clicks STOP SERVER, answers the "Shutdown pending" box, waits up to
  240 s for `CoreServer` to exit and reports whether port 10300 still listens. It never kills anything.
- `start_server.ps1`: needs one dashboard and no `CoreServer`; clicks START SERVER, answers "Low available memory" with Yes, stops with exit 7
  when a dialog needs a person ("Unsaved bot goals", "Invalid bot goals", "Cannot start", "Unable to start server"), and waits up to 480 s
  for port 10300.

Exit codes: 0 ok; 2 wrong process count; 3 or 5 button missing or disabled; 4 server still running after 240 s; 6 port not listening; 7
dialog needs a person; 8 the dashboard asks to force-close a server it did not start.
