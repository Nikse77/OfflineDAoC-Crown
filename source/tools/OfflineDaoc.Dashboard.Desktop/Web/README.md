# Dashboard web service (contract of 2026-11-18)

`openapi.yaml` is the contract of a service the dashboard hosts, so that a web app on the local network can show what the
dashboard shows and run what its buttons run. Phase 1 (the reads, the page and the switch in the OPTIONS tab) and phase 2 (the actions) are written.

## Rules

- **Not in the client-only program.** The small program of a computer that only plays (`OfflineDaoc.Dashboard.Client`) has no service, reads
  no settings and has no key. The service is created only by the dashboard, and only if the option is on.
- **Off by default.** Two switches in the dashboard's options: the web dashboard (reading) and *Web actions*. The actions never work with the web dashboard off.
- **Local network only.** It listens on the computer's own LAN address, on its own port (default 10350; the game uses 10300 and 10400), not
  on every interface. The Windows firewall rule is the owner's to add.
- **One key**, in `X-Admin-Key`, for the actions only; reading needs none (owner 2026-11-18). The dashboard makes it (random, 43 characters), shows it in the OPTIONS tab with COPY and REGENERATE, and five wrong keys from one address block it for five minutes. It is kept in the dashboard's own settings file, never in the
  repository, never in a response, never in the log. A key is compared in constant time.
- **Reading is open to the local network**: anybody on it can see the bots, the groups and the rest of the dashboard's data. There is no server log in the web dashboard (owner 2026-11-18): it may hold account names.
- **No personal data in answers:** no account names, passwords or keys. The teleport action uses the dashboard's own account (never sent in a request).

## The picture and REFRESH

The dashboard does not refresh by itself (owner 2026-11-11), and neither does the service.

- `GET` calls return the last picture with its time (`updatedUtc`). They never read the server.
- `POST /refresh` is the REFRESH button: it runs `SnapshotReader.ReadDashboard()` (writes `bot-world.request`, waits for the matching
  `bot-world.json`). Calls that arrive while a reading runs share its result.
- The picture is one for every browser. The desktop window keeps its own copy.
- The clocks (`task`) are deadlines: the app computes the time left, as the dashboard does every second.

## Maps

`GET /maps` gives the realm maps and who stands on each, from the last picture (positions as of the last refresh, nothing live). For each
realm: a frontier map (the four zones of the realm's region that hold keeps), a classic zones map (the other zones of the region) and a
Shrouded Isles map; then one map per other region (dungeon, city) that has a bot or a player in it. A map is the game client's zone pictures
side by side (`GET /maps/zones/{zoneId}.png`, converted from `ui\custom\Maps\zNNN.dds` the first time and kept in memory; the client's files
are only read). A zone is 8 by 8 blocks of 8,192 units and its picture is 256 pixels, so a point's `column` and `row` (blocks from the
drawing's corner) become pixels at 32 per block. The server publishes each bot's and each player's region, X and Y in `bot-world.json`.

## Class skills

`GET /classes` gives the classes of each realm and `GET /classes/{id}` the spells of one (owner 2026-11-21, the CLASS SKILLS tab, not on a phone). Unlike
the rest they read the world database (read only) and not the picture, so they work with no REFRESH. The lines of a class are the ones the game
gives it (`ClassSkills.LinesOfClass`: the base lines and the spec lines of the class hint, or those with no hint); a base line is got without points
(its levels are character levels, drawn on their own background), the others are levels of the specialization. A spell shows what it does
(`ClassSkills.Effect`: the type, the element of a damage spell, who it reaches), never its name; the spells with the same effect share a row.
The weapon lines (owner 2026-11-21) are the styles of a specialization (`ClassSkills.StyleEffect`: anytime, after a style, after the enemy's evade, from the back..., from stealth; no bonuses and no spell effects), at the levels of the specialization.

## Actions

Each action is the dashboard's button, through the same code and the same checks (the options only with the server fully stopped, a bot
deleted with the server running becomes a `Delete` command, and so on). They run one at a time; a second one is refused with `busy`.
Long ones answer `202` with a job (`GET /jobs/{id}`).

`GET /bot-classes` gives the classes ADD BOTS offers, with their realm, for the web class picker.

| Request | The dashboard's button | Confirm text |
|---|---|---|
| `POST /server/start` | START SERVER | – |
| `POST /server/stop` | STOP SERVER | `STOP-SERVER` (and `FORCE-CLOSE-SERVER` to close a server it did not start) |
| `POST /bots` | the realm's CREATE, and ADD BOTS with a chosen class | – |
| `DELETE /bots/{id}` | DELETE (one bot) | – |
| `POST /bots/delete-all` | DELETE ALL BOTS | `DELETE-ALL-BOTS` |
| `POST /bots/delete-matching` | DELETE MATCHING | `DELETE-MATCHING-BOTS` |
| `POST /bots/{id}/teleport` | Teleport to bot | – |
| `POST /events/{id}/start`, `/reset-cooldown`, `/stop` | START EVENT, RESET COOLDOWN, STOP EVENT | – |
| `PUT /options`, `PUT /goals` | the Options and Bot Goals tabs | – |
| `POST /keeps/reset` | Reset Keeps & Relics | `RESET-KEEPS-RELICS` |
| `POST /records/delete-all` | DELETE ALL RECORDS | `DELETE-ALL-RECORDS` |

Not offered: ENTER REALM (it starts the client on the dashboard's own computer).

Every action is appended to `dashboard-web-actions.log` (time, address, action, outcome), without accounts or keys.

## Client GM access

The client-only window's ENTER AS GM uses `GET /gm-access?account=...` and `POST /gm-access` with `{account, enabled}`. It is not one
of the key-protected actions: it can change only the account named by "GM ACCOUNT (CLIENT)" in the dashboard's Options (empty means the
server's own account), and only while that account is offline. The server may keep running; the account row is read again at the next
login. The GET answer has `allowed`, `enabled`, `online` and a `reason`; the POST writes `Account.PrivLevel` 2 or 1 and, for the server
account, keeps the Make Me a GM option in step. Without the web actions switch the route refuses. No account name, password or key
appears in an answer or the action log, and the client sends only the account and the flag, never the game password.

## What is still to decide

- Decided 2026-11-18: the port is 10350; the dashboard serves the web app (its files, from a `web` folder next to the dashboard) and the
  services on the same port, so there is no CORS; the web app is written in plain HTML, CSS and JavaScript, in English like the dashboard.
- Decided: the dashboard makes the one key (random and long), shows it in its options with COPY and REGENERATE, and keeps it in its own
  settings file, never in the repository.
- Decided: the actions are in; the web dashboard asks for the key once per browser session (kept in `sessionStorage`).
- Still open: real time (server-sent events) after the first version, only if the app asks for it.

## Tests (planned)

The pieces that have no WPF in them are compiled into the server's test project, as `BotCharacterGenerator` is:
the policy (the listening addresses), the client zip (`ClientPackage`), the sort of the paged lists, the key check, the confirm texts, the job registry, the paging and the filters.
The glue to Kestrel stays thin and is checked by hand. The actions are not tested against the played database.
