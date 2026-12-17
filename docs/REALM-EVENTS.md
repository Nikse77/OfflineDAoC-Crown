# Event chat: adding bot reactions to a new event

This guide explains how to add a new **in-game bot/King chat reaction** to an event, using the relic
capture/loss chat (`AutonomousRelicChat` + `relic-chat.json`) as the reference.

This guide is about chat only. It does not add rows to `realm-event-records.sqlite3` and does not
change gameplay. A persistent event record is a separate system and a separate decision; chat never
requires it.

## 1. The reference: relic chat

`AutonomousRelicChat` reacts to `RelicPadEvent.RelicStolen` and `RelicPadEvent.RelicMounted`:

- it identifies the **capturer realm** and the **loser realm**;
- it loads texts from `relic-chat.json` in the server directory; if the file is missing, the
  embedded default is written first;
- for each interested realm it chooses 3-5 alive bots and, when present, the realm King;
- it schedules the lines with a small delay, a per-realm queue gap and a bounded pending list;
- `Pulse(now)` sends the due lines as **faction chat**;
- the server property `autonomous.relic_chat_enabled` (default true) switches it off;
- a missing or invalid JSON disables only these messages, never the rest of the server chat.

The JSON has a fixed shape:

```json
{
  "version": 1,
  "minBots": 3,
  "maxBots": 5,
  "minDelayMs": 1000,
  "maxDelayMs": 3000,
  "queueGapMs": 1500,
  "pools": {
    "capture_stolen": ["..."],
    "loss_stolen": ["..."],
    "observer_stolen": ["..."],
    "king_capture_stolen": ["..."],
    "king_loss_stolen": ["..."],
    "king_observer_stolen": ["..."]
  }
}
```

The pool name is `<perspective>_<moment>` for normal bots and `king_<perspective>_<moment>` for the
King. A new event does not have to copy the relic moments or the observer perspective; it copies the
**pattern**.

## 2. Step 1: define the trigger and the interested realms

Write down, before touching code:

- **when** the chat fires (capture, loss, defence, victory, failure, timeout, ...);
- **who** is interested: one realm, two realms, or all three;
- **who speaks**: normal bots only, King only, or both;
- **what context** the texts need: object name, winner realm, loser realm, actor name, location,
  outcome;
- **whether the message must be sent only once** per event.

For the keep event:

- trigger: a real lord-kill capture, not a GM reset;
- interested realms: the **winner** and the **loser** only;
- speakers: normal bots plus the King of each of those two realms;
- context: keep name, winner realm, loser realm;
- no third-realm observer pool.

## 3. Step 2: choose the hook and capture the context

Pick one hook and call it once after the state change has succeeded. Capture the old state **before**
the mutation.

For the keep event, use `NormalServerRules.ResetKeep` and `PvPServerRules.ResetKeep`:

```csharp
eRealm previousRealm = lord.Component.Keep.Realm;
lord.Component.Keep.Reset(realm);
KeepCaptureChat.Schedule(lord.Component.Keep, previousRealm, realm);
```

Filter inside the chat class, not in the capture code:

- only `GameKeep` (this server has no towers);
- not a battleground (`BattlegroundBrackets.IsBattlegroundRegion`);
- not a relic keep and not a portal keep;
- both realms are Albion, Midgard or Hibernia and are different;
- only a real capture path (the server rules above), never a GM reset.

Do not call `Schedule` from both the server rule and `KeepEvent.KeepTaken`: the capture would be
announced twice. Pick one hook and test the count.

## 4. Step 3: create the JSON file

Use a new file for the new event, for example `keep-chat.json`:

```json
{
  "version": 1,
  "minBots": 2,
  "maxBots": 4,
  "minDelayMs": 1000,
  "maxDelayMs": 3000,
  "queueGapMs": 1500,
  "pools": {
    "capture": [
      "{keep} is ours! The banners of {realm} fly over its walls.",
      "Word from the frontier: {keep} has fallen to us. Hold it!"
    ],
    "loss": [
      "{keep} has fallen to {winnerRealm}. We will take it back!",
      "We lost {keep}. Regroup and prepare the counterattack."
    ],
    "king_capture": [
      "People of {realm}, {keep} is ours. Let its walls stand as our shield."
    ],
    "king_loss": [
      "People of {realm}, we have lost {keep} to {winnerRealm}. Regroup and prepare to retake it."
    ]
  }
}
```

Rules for the file:

- `version` is checked; reject unknown versions;
- `minBots` >= 1 and `maxBots` >= `minBots`;
- delays are non-negative and `maxDelayMs` >= `minDelayMs`;
- empty pools are ignored;
- tokens are explicit (`{keep}`, `{realm}`, `{winnerRealm}`, `{loserRealm}`, ...);
- missing or invalid file: log, disable only this chat, keep the server running.

### 4.1 Deliver the JSON as an embedded default

Use the same pattern as `keep-chat.json` and `relic-chat.json`:

1. keep the editable JSON in the repository under `GameServer/bots/autonomous/data/<event>-chat.json`;
2. add it to `GameServer.csproj`:
   ```xml
   <EmbeddedResource Include=".\bots\autonomous\data\<event>-chat.json" />
   ```
3. in the chat class, call `EnsureDefaultFile(path)` at the start of `Load`, inside the try:
   - if the runtime file exists, do nothing;
   - otherwise find the embedded resource by suffix, copy it to `AppContext.BaseDirectory`, and log;
   - never overwrite an existing file;
4. load the runtime file.

```csharp
private static void EnsureDefaultFile(string path)
{
    if (File.Exists(path))
        return;

    var assembly = typeof(MyEventChat).Assembly;
    string resource = assembly.GetManifestResourceNames()
        .FirstOrDefault(name => name.EndsWith(FileName, StringComparison.OrdinalIgnoreCase));
    if (resource == null)
        return;

    using Stream source = assembly.GetManifestResourceStream(resource);
    if (source == null)
        return;
    using FileStream destination = File.Create(path);
    source.CopyTo(destination);
}
```

Do **not** copy the JSON with `install.ps1`. When the repository file changes, the installer would
overwrite the owner's edited live file. The embedded default travels inside `GameServer.dll`; the
live file stays the owner's copy.

### 4.2 Updating a live JSON

- The loader reads the file at server start.
- An existing `relic-chat.json` or `keep-chat.json` is never overwritten.
- To change the default for future installs: edit the repository file, commit and install; the new
  DLL carries it.
- To apply a new default to an existing install: back up the live file, remove or rename it, and
  restart the server. The embedded default is written again.
- To keep local edits: edit the live file directly and restart; do not remove it.
- A missing or invalid file logs a warning/error and disables only that chat; the server keeps
  running.

## 5. Step 4: implement the chat class

Copy the shape of `AutonomousRelicChat`. A compact skeleton:

```csharp
public static class KeepCaptureChat
{
    public const string FileName = "keep-chat.json";
    private const int MaxPendingLines = 256;
    private static readonly object Sync = new();
    private static readonly Logger Log = LoggerManager.Create(typeof(KeepCaptureChat));
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [ServerProperty("autonomous", "keep_chat_enabled",
        "Keep capture and loss chat reactions (server property).", true)]
    public static bool Enabled = true;

    private sealed class ChatFile
    {
        public int Version { get; set; }
        public int MinBots { get; set; } = 2;
        public int MaxBots { get; set; } = 4;
        public int MinDelayMs { get; set; } = 1000;
        public int MaxDelayMs { get; set; } = 3000;
        public int QueueGapMs { get; set; } = 1500;
        public Dictionary<string, List<string>> Pools { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed record PendingLine(long DueAt, string Speaker, eRealm Realm, string Text);

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args) => Load();

    [GameServerStoppedEvent]
    public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
    {
        lock (Sync) Pending.Clear();
    }

    public static void Schedule(AbstractGameKeep keep, eRealm previousRealm, eRealm newRealm)
    {
        // validate: keep, realms, GameKeep, frontier, not relic/portal
        // choose capture/loss batches, tokens, speakers, delays
        // add to Pending under Sync; respect MaxPendingLines
    }

    public static void Pulse(long now)
    {
        // take due lines under Sync, then send outside the lock
        // if (AutonomousBotChatCoordinator.HasFactionAudience(line.Realm))
        //     AutonomousBotChatCoordinator.BroadcastFaction(line.Speaker, line.Realm, line.Text);
    }
}
```

Speaker selection is the same as the relic chat:

- normal pool: bots of the audience realm, `IsAutonomousWorldBot`, not a temporary group helper,
  not the King, alive and active;
- King pool: `RealmCrownTracker.Current?.King(realm)`, only if alive and active;
- no speaker: skip that line, do not fall back to another realm.

Scheduling:

- compute one batch for the winner (`capture`) and one for the loser (`loss`);
- append the King line after the normal lines when the King is available;
- use `Math.Max(now + 1000, _nextRealmDue[realm])`, then add `MinDelayMs`..`MaxDelayMs` per line;
- set `_nextRealmDue[realm] = last + QueueGapMs`;
- refuse the whole batch if `Pending.Count + total > MaxPendingLines`;
- never send packets while holding `Sync`.

Then add the pulse next to the relic chat in `AutonomousBotGroupCoordinator`:

```csharp
AutonomousRelicChat.Pulse(now);
KeepCaptureChat.Pulse(now);
```

`Pulse` runs on the coordinator cadence; the chat class must not create its own timer or do file I/O
on the game loop.

## 6. Step 5: add the switch

Add a server property, for example `autonomous.keep_chat_enabled`, default `true`. The chat class
checks it in `Schedule` and `Pulse`.

The relic chat switch is a `[ServerProperty]`; if the dashboard has no dedicated checkbox, the
property can be changed in the server properties. Add a dashboard checkbox only if the owner asks
for it; it is a separate UI change.

## 7. Step 6: tests

Test the parts that do not need a running world:

- file validation (version, bot counts, delays, empty pools);
- token replacement (`{keep}`, `{realm}`, `{winnerRealm}`, `{loserRealm}`);
- the decision to schedule or not (wrong realm, relic/portal, battleground, same realm);
- pool selection with a fixed set of names/messages;
- no message for an uninhabited realm (`HasFactionAudience`).

Do not start a server from a test. Do not test real packet delivery; that is an in-game check.

Build:

```powershell
cd <repo>\source\server
dotnet build Tests/Tests.csproj -c Release --nologo -v q
dotnet test Tests/Tests.csproj -c Release --no-build --nologo
```

Install the server when the chat code or the default JSON is installed. A dashboard install is
needed only if a dashboard switch or filter was added.

## 8. Worked example: keep capture/loss (chat only)

- Hook: `NormalServerRules.ResetKeep` and `PvPServerRules.ResetKeep`.
- Old realm captured before `Reset`; new realm passed after `Reset`.
- Filter: only `GameKeep`, frontier, real lord kill; no towers, battlegrounds, relic keeps, portal
  keeps or GM resets.
- JSON: `keep-chat.json` with `capture`, `loss`, `king_capture`, `king_loss`.
- Realms: winner and loser only. No observer, no third-realm message.
- Speakers: normal bots of each realm plus the King when online.
- Output: faction chat, delayed and rate-limited, like the relic chat.
- Ledger: **not touched**. No `Keep capture` rows, no filters, no `realm-event-records.sqlite3`
  change.

Expected in game:

- Albion captures a Midgard keep:
  - Albion bots/King: “Caer Benowyc is ours...”;
  - Midgard bots/King: “Caer Benowyc has fallen to Albion...”;
  - Hibernia: nothing.

## 9. Alternative: simple notices

If the reaction is a single line, `RealmEventNotices.Queue(id, realm, text)` is enough. It is
bounded and rate-limited (one line per realm per minute) and sends faction chat. Use
`QueueScreen` only for a screen-center announcement, and only when the announcement policy allows
it. Use a dedicated chat class when you need several lines, a King voice, per-line delays or a JSON
file the owner can edit.

## 10. Rules and anti-patterns

- **Chat only.** Do not change keep ownership, rewards, AI, events or the game database.
- **No I/O in the game loop.** Load the JSON at server start; queue lines in memory.
- **Only interested realms.** For a two-realm event, never send a third-realm line, not even an
  “observer” pool.
- **One hook.** Do not announce the same capture from both a server rule and a game event.
- **No duplicate King.** Exclude the King from the normal bot pool; use the King only for the
  `king_*` pool.
- **Bound and rate-limit.** Cap pending lines and keep a per-realm gap; a fast series of captures
  must not flood chat.
- **No packets under a lock.** Build the batch under `Sync`, send it in `Pulse` outside the lock.
- **Missing/invalid JSON disables only this chat.** The server and all other chat keep working.
- **Do not reuse the relic file or pools.** A new event gets its own file and pool names.
- **Do not write the Realm Records ledger for chat.** It is a separate system; chat does not need
  it.
- **Do not copy a chat JSON with `install.ps1`.** It can overwrite the owner's edited live file; embed
  the default and extract it only when the live file is missing.
- **Do not weaken a test** to hide a bad message. If the event changes a documented rule, update the
  test and say why.

## 11. File map

| Purpose | File |
|---|---|
| Reference chat class | `GameServer/bots/autonomous/AutonomousRelicChat.cs` |
| Reference chat JSON (default) | `GameServer/bots/autonomous/data/relic-chat.json` |
| Reference chat JSON (live) | `<server directory>/relic-chat.json` |
| Reference chat hook | `GameServer/keeps/Relics/GameRelicPad.cs`, `GameRelic.cs` |
| Chat delivery | `GameServer/bots/autonomous/AutonomousBotChatCoordinator.cs` |
| Pulse caller | `GameServer/bots/autonomous/AutonomousBotGroupCoordinator.cs` |
| Bot registry | `GameServer/bots/autonomous/AutonomousBotRegistry.cs` |
| King lookup | `GameServer/bots/autonomous/RealmCrownTracker.cs` |
| Keep capture hooks | `GameServer/serverrules/NormalServerRules.cs`, `PvPServerRules.cs` |
| Keep chat | `GameServer/bots/autonomous/KeepCaptureChat.cs`, `GameServer/bots/autonomous/data/keep-chat.json` |
| Dragon raid chat | `GameServer/bots/autonomous/DragonRaidChat.cs`, `GameServer/bots/autonomous/data/dragon-chat.json` |

## 12. Checklist

- [ ] Trigger and interested realms defined.
- [ ] One hook, called once after success, old/new context captured.
- [ ] New JSON file with version, bot counts, delays and pools.
- [ ] JSON embedded as `EmbeddedResource`; extracted only when missing; owner edits preserved.
- [ ] Chat class loads at start, clears at stop, checks `Enabled`.
- [ ] Normal bots and King selected correctly; King excluded from normal pool.
- [ ] Only interested realms; no observer unless intended.
- [ ] Delays, per-realm gap and pending cap.
- [ ] `Pulse` called from the coordinator; packets sent outside locks.
- [ ] Server property switch.
- [ ] Tests for validation/tokens/decision.
- [ ] Server build and tests; dashboard tests only if UI changed.
- [ ] In-game check: winner sees capture, loser sees loss, third realm sees nothing.
