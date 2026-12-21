# Dragon raids

A dragon raid is a realm's army of autonomous bots that hunts its own realm's dragon (Golestandt in Albion, Gjalpinulva in
Midgard, Cuuldurach in Hibernia). It runs on the relic raid's core: the same slot, recruitment, opening muster and legs
([RELIC-RAID.md](RELIC-RAID.md)). Written on 2026-12-11 with the code (commits 3d206f19 to aac00378 on `main`); **not built,
tested or played yet**. Read it as the intended behaviour until a run confirms it.

## 1. Rules of the game

- **One raid at a time on the whole server**, relic raids included. After a raid the slot waits 30 minutes after a success and
  10 after a failure; a raid stopped from the dashboard leaves no wait.
- **Who starts it:** only the realm's **High King** (a player), at the **Dragon Raid Herald** of the realm's dragon hub
  (section 3), and only on the realm's own dragon. The dragon must be alive. The dashboard can start one as a test (section 4).
  The King (bot) does not start raids.
- **The army:** whole level-50 groups of the realm, the King's group first and then the nearest, until `dragon_raid_attackers`
  bots (80) are reserved, as for a relic raid. With fewer available the raid does not start ("Not enough warriors").
- **No defenders and no third realm:** the dragon is the only enemy.

### 1.1 The phases

1. **Muster** at the realm's inland hub: Yarley's Farm (Albion), West Skona (Midgard), Innis Carthaig (Hibernia). The groups use
   the opening muster of the raid core: `raid_muster_minutes` with its extensions, and it may march with at most
   `raid_muster_missing_groups` groups missing, at the deadline or once that shortfall has lasted 3 minutes. On the way, a group
   leader in the hub's region may take a town teleporter.
2. **March** to the post before the lair ("before Golestandt's lair", and so on). The march fails after `raid_march_minutes`.
   The army holds there `raid_front_buff_seconds` (60) to renew its buffs, then walks to the marker inside the lair and holds
   there `raid_inner_buff_seconds` (15) before the first attack (owner 2026-12-15: they were 120 and 30).
3. **Wait** before the lair until the dragon has landed: not flying, and at its lair (within 2,000 units) or fighting.
4. **Fight:** the army gets an engage leg on the dragon and attacks it. Its casters and healers first walk (at most 20 seconds)
   to their own places on an arc of 140 degrees on the army's side of the dragon, on two rows at 1,150 and 1,400 units,
   150 units apart, each on the navmesh and in line of sight of the dragon (owner 2026-12-14, `BossFightMode`); a bot without
   a valid place fights from where it stands. Nobody attacks before they stand in their places (owner 2026-12-15): the army
   waits until every living bot with a place has reached it or its 20 seconds have run out, unless the dragon is already
   fighting (`DRAGON_RAID_POSITIONED`). A healer holds its place for the whole fight instead of its healer station. The casters
   and healers then fight by the epic boss rules (below). If the dragon takes off again (flying and out of combat),
   the army goes back to the post before the lair and waits for the next landing.

The muster and the post before the lair are invisible placeholders (`ArmyMusterMarker`, saved in the database at the owner's
coordinates at the first start); a GM may move them with `/mob movehere`, and the moved place is kept.

### 1.2 Success and failure

- **Success:** the dragon dies during the fight.
  - **Loot** (owner 2026-12-19, "dividere i drop del drago tra i giocatori presenti prima che tra i bot"): the realm's players within
    visibility range of the dragon receive its items first, in turn, the one with the fewest items so far first (whatever their
    autoloot setting). A raid bot near the dragon gets an item only when no player can take it (a full backpack). The money is
    shared by the raid's bots as before. The roster that killed it keeps the loot for one minute after the end.
  - **Celebration** (owner 2026-12-19, "festeggiassero per 20 secondi con emote festose e balletti rimanendo sparpagliati"): the
    raid does not end at once. Its engage leg stays on the slain dragon, so every raider stays where it fought (nobody gathers);
    each raider alive and done fighting shows a festive emote every 4-6 seconds (Dance, Cheer, Victory, Clap; Midgard also
    BangOnShield). The raid ends after 20 seconds once no raider fights any more, and in any case one minute after the death.
    The dashboard shows the phase as "Celebration"; its STOP then ends the raid as the success it is (the wait after a
    success applies).
  - **Adds after the death** (owner 2026-12-21): when the dragon dies, all its messengers and every add they summoned leave
    the world at once, fighting or not (the dragon's own adds already did). Before, messengers on the road kept summoning
    adds up to 40 seconds after the death, so the celebration always ran to its one-minute cap.
- **Failure:**
  - the army does not reach the post before the lair within `raid_march_minutes`;
  - the dragon dies before the fight (killed by someone else);
  - the army falls: after the first 2 minutes of the fight, fewer than 25% of the army that marched are alive within 7,000 units
    of the dragon, for 60 seconds in a row.
- The realm's players hear the call, the attack and the end ("... is slain! Our army returns in triumph." or "The dragon raid has
  failed. ... still rules its lair."). The groups are then released to their own tasks. After the end, the realm's bots and King
  also react in faction chat with the texts of `dragon-chat.json` (pools `victory`, `defeat`, `king_victory`, `king_defeat`; switch
  `autonomous.dragon_chat_enabled`), like `keep-chat.json` and `relic-chat.json`.

## 2. Settings

Server properties, category `autonomous_rvr`; read at startup.

| Property | Default | Meaning |
|---|---|---|
| `dragon_raid_attackers` | 80 | bots of the realm; the raid starts only with all of them |
| `raid_muster_minutes` | 20 | opening muster (shared with relic raids) |
| `raid_muster_extensions` | 10,10,5 | extensions of the opening muster while groups arrive (shared) |
| `raid_muster_missing_groups` | 2 | groups that may be missing when the opening muster marches (shared) |
| `raid_march_minutes` | 60 | march to the post before the lair (shared) |
| `raid_cooldown_success_minutes` | 30 | wait after a success (shared) |
| `raid_cooldown_failure_minutes` | 10 | wait after a failure (shared) |

`dragon_raid_attackers` (DRAGON ATTACKERS) and `raid_muster_missing_groups` are in the desktop dashboard's Options tab, section
"Realm raids" (server stopped). The fight rules of section 1.2 (25%, 7,000 units, 60 seconds, 2 minutes) are constants in
`DragonRaid`.

## 3. The Dragon Raid Herald

`DOL.GS.Scripts.DragonRaidHerald`, dressed as a guard of its realm (Veteran Guardsman, Sentry, Celtic Guardian), beside the town
teleporter of each dragon hub. It cannot be attacked and has no AI.

- Players of other realms get no answer; players of the realm who are not the High King hear "Only the High King may call a
  dragon raid."
- The High King hears "[Cuuldurach] awaits in its lair. Shall our army hunt it, my liege?" with "[Call the raid on Cuuldurach]",
  or "Cuuldurach is not in its lair. No raid can be called now." while it is dead. The confirmation starts the raid and the
  herald answers with the outcome (started, slot busy, wait, not enough warriors).

## 4. Starting a test raid from the dashboard

In the realm events tab, select a dragon row and press START: the dragon's own realm hunts it, whatever realm acts, without the
High King's call. The desktop dashboard asks first; the web admin needs the confirmation `DRAGON-RAID`. The row shows "Dragon
raid - <phase>" with the muster or march deadline (no limit while waiting for the landing and in battle) and the size of the
army, else Available, Respawning (with its time) or Encounter unavailable; the raid's bots are listed under it. STOP EVENT aborts
the raid: its groups are released and the next raid may start at once. The cooldown reset is refused (the raid has no cooldown
of its own). In the Records tab the raid is of the kind "Raid".

## 5. Database script

It needs the server stopped and is run once, on the owner's word:

```bash
python -I tools/claude-version/add_dragon_raid_heralds.py     # the three heralds; 'restore' removes them
```

The herald spots are the owner's coordinates (taken in game with `/gloc`).

### 1.3 Boss fight mode (owner 2026-12-14)

Against any `GameEpicBoss` in combat within 7,000 units (the dragons, King Barfog, Legion and the Darkness Falls lords...), a
healer bot (autonomous or companion) spares its mana: instant heals only for a patient below 25% and at most one every 15
seconds; raid members outside its group healed below 60% (80% otherwise); no big heal below 50% mana; below 25% mana only its
own group, and only an emergency (below 40%). The thresholds are in `BossFightMode`. The spread-out places are given only in
the dragon raid.

### 1.4 Epic boss fight module (owner 2026-12-15)

The class rules against an epic boss live in their own module, `source/server/GameServer/bots/bossfight/` (`BossFightMode`:
places and mana thrift; `BossFightTactics`: the rules below; `BotBrain.BossFight.cs`: the brain's side). The ordinary brain asks
it at fixed points (the aggro turn, the melee start, the healer station, the heal choice and reservation); when it has nothing
to say the ordinary rules apply, and outside an epic boss fight nothing changes.

- **Casters and healers** (the spell-range casters, grouped Bards, Clerics, Druids, Healers) never fight in melee: no staff
  when out of power or hit in melee, and no weapon from any other rule. Nearer the boss than 500 units and not casting, one
  steps back to 800 units, straight away from the boss, onto the navmesh floor (at most once every 3 s, walked for at most
  6 s; `BOSS_FIGHT_STEP_BACK`). They walk to their place also while they fight; a healer stops on the way to heal a member
  of its group below 40%. Friars, Wardens and Shamans are melee hybrids
  and keep their ordinary rules.
- **Main healers** (Cleric, Healer, Druid) cast no attack spell, at their healer station too. They heal the tanks first (Armsman, Paladin, Reaver, Warrior,
  Thane, Hero, Champion, Sluaghbinder), then the others, the most hurt first; they choose the group heal when at least 3 of
  their group need healing, else the smallest single heal that covers the wound (the big heal and the instant heal only when
  the mana thrift allows them).
- **Heal reservation:** every healer reserves its patient, in a raid across the army and outside one within its group, for
  every single-target heal (instants too). A patient whose coming heals (reserved heals and heals over time already on it)
  lift it above the threshold is left to them, and a heal over time goes to nobody who already has one. A main healer's
  reservation puts the tanks first.
- The melee classes keep their ordinary rules for now.

## 6. Log markers

| Marker | Meaning |
|---|---|
| `DRAGON_RAID_STARTED` | a dragon raid started: realm, dragon, who called it, groups, available bots, the King, muster and front |
| `DRAGON_RAID_PHASE` | the raid entered a phase (Wait, Fight) and why (before the lair, landed, took off) |
| `DRAGON_RAID_ARMY_FALLING` | fewer than 25% of the army are near the dragon: the 60-second count started |
| `DRAGON_RAID_CELEBRATION` | `state=start` when the dragon is slain (raiders alive); `state=end` with its seconds and `stillFighting` |
| `DRAGON_RAID_ENDED` | the raid ended: success, phase, reason |
| `BOSS_FIGHT_SPREAD` | at the attack: casters and healers of the army, how many got a place, places rejected with no floor (`rejectedNoFloor`) or no line of sight from the cast check's height (`rejectedNoSight`) |
| `BOSS_FIGHT_HEAL` | every 30 s per healer in a boss fight: mana, instant heals, outside-group heals and big heals held back; `cast=` the heals cast (instant/big/efficient/group/over time), `onTanks`, `coveredSkipped` (own choice left to another healer's reserved heal) |
| `BOSS_FIGHT_STEP_BACK` | a caster or healer nearer an epic boss than 500 units steps back to 800 (at most every 30 s per bot) |
| `DRAGON_RAID_POSITIONED` | the army's casters and healers stand in their places (or 20 s passed, or the dragon fights): the attack begins; `seconds` waited |
| `RAID_EVENT_STARTED` ... `boss=True` | the raid core opened the muster of a raid on a boss |
| `RAID_GROUP_*`, `RAID_MUSTER_*`, `RAID_LEG*`, `RAID_ENDED` | the raid core's markers, as for relic raids ([RELIC-RAID.md](RELIC-RAID.md), section 6) |
| `AUTONOMOUS_TOWN_TELEPORT` | a group leader took a town teleporter on the way to the muster |
| `ARMY_MUSTER_MARKER_PLACED` ... `gate=fixed point` | a dragon muster or front placeholder was created at the owner's point |
| `RAID_LEG_POINT_UNREACHABLE` | the march leader cannot reach the floor on a leg's point (the front before the lair); it tries the keep rings instead |

## 7. Known limits

- The march to the front goes to the exact point of the front placeholder, and the attack leg walks toward the dragon itself
  (owner 2026-12-12): every raider attacks it once within 2,500 units. Legs at a keep keep the keep approach, which stops on a
  ring 1,800 units out.
- Whether dead raiders are released and rejoin as in a siege is to be checked in the first run.
- Epic dungeons, Darkness Falls and Summoner's Hall still run on the old PvE expeditions (`AutonomousRealmRaid`); the old dragon
  expeditions were removed.
