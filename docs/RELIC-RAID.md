# Relic raids

A relic raid is a realm's army of autonomous bots that takes an enemy relic from its relic keep and mounts it in its own shrine.
Written on 2026-12-07 with the code (commits a295835d to 6f8844aa on `main`); **not built, tested or played yet**. Read it as the
intended behaviour until a run confirms it.

## 1. Rules of the game

- **One raid at a time on the whole server**, of any kind. Keep sieges are not raids and do not count. After a raid the slot
  waits 30 minutes after a success and 10 after a failure.
- **Who starts it:** only the realm's **High King** (a player), at the **Relic Raid Herald** that stands beside the porter of the
  realm's portal keep in each enemy frontier. The dashboard can start one as a test (section 4). The King (bot) does not start
  raids yet.
- **The army:** whole level-50 groups of the realm, whatever their task, the King's group first (only when the King is in a group: a King with no group stays out of the army
  and no group is formed around him) and then the nearest, until
  `relic_raid_attackers` bots (80) are reserved. "Nearest" is the distance to the muster for a group in the muster's region;
  any other group is ranked after them by its distance to its realm's porter in its own region, the home frontier before an
  enemy frontier, and groups in no frontier or with no porter of their realm last. With fewer available the raid does not start. Players are not part of the army:
  they may follow it and fight, and a player who carries the relic leads it.
- **Defenders:** the relic's realm defends the siege with at most `relic_raid_defenders` bots (32); the third realm sends
  `relic_raid_third_realm` (0: none).

### 1.1 The phases

1. **Opening muster** at the realm's portal keep in the enemy frontier, under the army's leader: `raid_muster_minutes` (20), extended by
   `raid_muster_extensions` (10, 10, 5) while groups keep arriving. At each deadline: every assigned group there -> march; at most
   `raid_muster_missing_groups` (2) missing and at least one present -> march with those present, and the missing groups leave the raid
   (released to ordinary RvR); a larger shortfall -> extend only after a new arrival, else the raid fails. `0` keeps the old all-groups rule.
   Before the deadline, a muster that has missed at least one and at most `raid_muster_missing_groups` groups (with at least one
   present) for 3 minutes in a row marches with those present in the same way; a larger shortfall restarts the 3 minutes.
2. **March** to the relic keep's army muster point (the same placeholder as the regroup, 2,000 units outside gate 1), at most
   `raid_march_minutes` (60) before the battle starts. The army has arrived when its leader is within 600 units of it; there
   it waits for most of the column (60%, at most 12 minutes) and the siege starts.
3. **Siege**, as at any keep, at most `relic_raid_siege_minutes` (120) from the start of the battle. In a relic keep only gate 1
   and then one of the inner doors 10 or 11 are rammed (never 7-9; door 2 is always open; `relic_doors_health`, 33,333, is the
   doors' health). With the gates open the army goes to the shrine. Once gate 1 and door 10 or 11 are open, the other inner door
   opens too and so does every other door (posterns 3-6, doors 7-9), also when they were already open at server start or at the
   raid's start; when the condition stops holding every door that follows the rule closes again, except a door still broken
   (10% or less).
4. **Pickup:** the first bot of the raiding realm to reach the relic (within 600 units) takes it up, if it has two free backpack
   slots, in the raid or not. A bot from outside the raid brings its whole group into the raid (it leads it), unless the group
   has a player or is in another raid; the carrier then leads the army. A player may take it first. The native rules still
   apply: the realm keeps its own relic of the same type at home. A relic stolen by another realm and held on an enemy pad is
   a valid target too, as in the original game. No count of attackers near the pad is required (removed 2026-12-09).
5. **Regroup** 2,500 units outside gate 1, at most `relic_raid_regroup_minutes` (2). A group counts as present when its
   living leader is within 4,000 units of the carrier (the carrier's own group always counts); the army leaves as soon as every
   group is around the carrier, or at the limit with those around it; the others stay in the raid and follow the march.
6. **March back** to the portal keep, the carrier at the head of the column (a player carrier is escorted wherever they go). A bot
   carrier waits only for its own group and for a column fighting (a quarter of it): no hold for the column closing up, no
   detour to help a fight, no wait at the arrival. Within 3,000 units of its realm's porter it leaves the keep's exterior road and
   walks the ordinary path to the porter.
7. **Porter:** the carrier's group crosses first, then the carrier (it waits at most one minute for every living member still
   on the near side, not for one waiting at its frontier keep after a release). A member that crosses after the carrier does not stop the carrier's march home: it chases it.
8. **Home muster** at the realm's border keep, `relic_raid_home_muster_minutes` (20). The army leaves as soon as 4 groups (all of
   them, when fewer survive) are at the muster point, or at the deadline with those present; the others stay in the raid and follow the march.
9. **March to the home shrine** of the relic's type; a bot carrier waits only for its own group and a fighting column; within 3,000 units of the pad it leaves the keep's exterior road, walks onto the pad and mounts the relic.

### 1.2 Carrier, theft and the porter

- The relic falls when its carrier (a player or a bot) dies, logs out, stealths or leaves the world, and goes back to its own shrine after 20 minutes
  on the ground. A fallen relic draws the army to it; the first bot of the raid to reach it takes it, and whoever of the realm picks it up leads.
- **Thieves are hunted by the robbed realm only:** every relic theft, in a raid or not, by a player or a bot, opens a hunt for
  the realm whose shrine was robbed, with at most `relic_raid_defenders` bots. Nobody escorts the thief and the third realm stays
  out. The hunt ends when the relic is mounted, when the robbed realm takes it back, when the thief leaves the region (through
  its portal) or after two hours.
- **Porter:** a relic carrier, player or bot, may take only the passage home (`home_necklace`), and only from a porter outside
  its home frontier. Any other passage is refused; a player keeps the medallion.
- **Frontier dungeons:** no RvR group ever enters Dodens Gruva, Marfach Caverns or the Hall of the Corrupt, relic raids and
  hunts included.

### 1.3 Success and failure

- **Success:** the relic is mounted on a shrine of the raiding realm.
- **Failure:** after the pickup the relic is mounted by any other realm (it went home after 20 minutes on the ground, or another
  realm took it), or the opening muster fails (too many groups missing at a deadline), the march or the siege runs out of
  time. While the carrier lives the raid goes on, even with the army gone.
- The relic keep never changes owner.

## 2. Settings

Server properties, category `autonomous_rvr`; read at startup.

| Property | Default | Meaning |
|---|---|---|
| `relic_raid_attackers` | 80 | bots of the raiding realm; the raid starts only with all of them |
| `relic_raid_defenders` | 32 | bots of the relic's realm in the siege, and the cap of a thief hunt |
| `relic_raid_third_realm` | 0 | bots of the third realm in the siege |
| `raid_muster_minutes` | 20 | opening muster |
| `raid_muster_extensions` | 10,10,5 | extensions of the opening muster while groups arrive |
| `raid_muster_missing_groups` | 2 | groups that may be missing when the opening muster marches (0 to 10); the missing groups leave the raid. 0 keeps the old all-groups rule |
| `raid_march_minutes` | 60 | march to the relic keep before the battle |
| `relic_raid_siege_minutes` | 120 | siege without a pickup |
| `relic_raid_regroup_minutes` | 2 | longest regroup around the carrier outside the relic keep |
| `relic_raid_home_muster_minutes` | 20 | muster at the home border keep |
| `raid_cooldown_success_minutes` | 30 | wait after a success |
| `raid_cooldown_failure_minutes` | 10 | wait after a failure |
| `relic_doors_health` | 33333 | health of relic keep doors |

The first three and `raid_muster_missing_groups` are in the desktop dashboard's Options tab, section "Realm raids" (server stopped).

## 3. The Relic Raid Herald

`DOL.GS.Scripts.RelicRaidHerald`, a copy of the realm's porter (Master Visur, Stor Gothi, Glasny) beside it in the six portal
keeps of the enemy frontiers.

- Players of other realms get no answer; players of the realm who are not the High King hear "Only the High King may call a
  relic raid."
- The High King sees the relics mounted in that frontier: "[name] - type - takeable", or "not takeable" with the reason. A click
  asks for a confirmation ("[Call the raid on ...]"); the second click starts the raid and the herald answers with the outcome.

## 4. Starting a test raid from the dashboard

In the realm events tab, select a relic keep, choose the acting realm and press START. Instead of a free siege this starts a
relic raid of that realm on the keep realm's own relic (or, when that relic is not there, on a relic stolen from a third realm
and held on its pad), with every rule of section 1 (the slot, the wait, the whole army). The
desktop dashboard asks first; the web admin needs the confirmation `RELIC-RAID`. The relic keep row shows the raid's phase
("Relic raid - Regroup"). STOP EVENT ends a running expedition (dragon, epic dungeon, neutral raid) and a running relic raid; a
stopped relic raid is aborted, its groups are released, and the next raid may start at once. Keep sieges end on their own.

A dragon row starts the dragon raid of the dragon's own realm (whatever realm acts), as a test without the High King's call; the
desktop dashboard asks first and the web admin needs `DRAGON-RAID`. The row shows "Dragon raid - <phase>" with the muster or march
deadline (no limit while waiting for the landing and in battle), else Available, Respawning (with its time) or Encounter
unavailable; STOP EVENT aborts it like a relic raid. The army size is DRAGON ATTACKERS in the Options tab (`dragon_raid_attackers`).

## 5. Database scripts

Both need the server stopped and are run once, on the owner's word:

```bash
python -I tools/claude-version/set_relic_door_health.py      # relic keep doors to relic_doors_health
python -I tools/claude-version/add_relic_raid_heralds.py     # the six heralds; 'restore' removes them
```

The herald spots (200 units to one side of each porter) are not checked against the navmesh: look at them in game.

## 6. Log markers

| Marker | Meaning |
|---|---|
| `RELIC_RAID_STARTED` | a relic raid started: realm, relic, keep, who called it, groups, the King |
| `RAID_GROUP_RECRUITED` / `RAID_GROUP_RELEASED` / `RAID_GROUP_LOST` | a group joined the raid / was given back to ordinary RvR / broke up during it |
| `RAID_EVENT_STARTED` | the raid's siege event opened its muster |
| `RAID_MUSTER_EXTENDED` | the opening muster got an extension |
| `RAID_MUSTER_LEAVES_WITHOUT` | the opening muster marched with at most `raid_muster_missing_groups` groups missing: present/assigned, the forces left behind and `reason` (`deadline`, or `tolerance-3min` before it) |
| `RAID_ARMY_LEADER`, `RAID_ARMY_LEADER_LOST` | the head of the army changed (the King, then the carrier) |
| `RAID_LEG`, `RAID_LEG_ARRIVED` | the army got a new leg (march, muster point, or engage: attack the boss the leg follows) / reached it |
| `RELIC_RAID_PHASE` | the raid entered a phase (Regroup, MarchToPortal, MusterHome, MarchHome) |
| `RELIC_RAID_REGROUP_LEAVES`, `RELIC_RAID_HOME_MUSTER_LEAVES` | the regroup / home muster ended: groups present / groups of the raid |
| `RELIC_RAID_CARRIER` | who carries the relic now |
| `RELIC_RAID_CARRIER_GROUP_JOINED`, `RELIC_RAID_CARRIER_GROUP_NOT_JOINED` | the group of a carrier from outside the raid joined it / could not (reason) |
| `RELIC_CARRIER_CROSSED` | the carrier took the porter: the members of its group left on the near side and their state (distance to the porter, passage request, combat, aggro, moving) |
| `RELIC_RAID_RELIC_DROPPED` | the relic is on the ground, where |
| `RELIC_RAID_ENDED`, `RAID_ENDED` | the raid ended (success and reason) / its groups were released and the slot waits |

## 7. Known limits

- Nothing of this has been built or played yet.
- The King (bot) does not call raids; epic dungeons, Darkness Falls and Summoner's Hall still run on the old PvE system.
- The dragon raid runs on this core ([DRAGON-RAID.md](DRAGON-RAID.md); its own muster site, the march to the post before the lair, an engage leg that attacks the
  dragon; `RAID_EVENT_STARTED` then ends with `boss=True`). The old dragon expeditions were removed (C8): AutonomousRealmRaid now runs only
  dungeons (epic dungeons, Darkness Falls, Summoner's Hall).
- A defender already in the siege before the raid caps applied is not removed.
