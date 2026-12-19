# RvR fight module

The class rules of an RvR fight live in their own module, `source/server/GameServer/bots/rvrfight/`, built like the epic
boss module (`bots/bossfight`, see [DRAGON-RAID.md](DRAGON-RAID.md) 1.4):

- `RvrFightMode`: when a bot fights by these rules, and every threshold;
- `RvrFightTactics`: the rules, pure and tested (`UT_RvrFightTactics`);
- `BotBrain.RvrFight.cs`: the brain's side.

The ordinary brain asks the module at fixed points; when the module has nothing to say the ordinary rules apply.

## 1. Who

In the frontier, a battleground or a battle region (`RvrFightMode.Applies`): every autonomous gamebot and, since
2026-12-18, every companion in a player's group (the temporary helpers included). PvE keeps the ordinary rules.

Companions follow every rule below, like the autonomous bots (owner: "vorrei che i companion si comportassero come i
bot"). The player's orders still come first: the forced assist when the player attacks an enemy character, `/engage`,
and `/defensive`, which limits whom protection and assist may pick. The player is protected like a caster or healer. The tank assist counts only
the bot attackers of the group, not the player's target.

## 2. Tanks: protect first, then assist (owner 2026-12-17)

Tanks are Armsman, Paladin, Reaver, Warrior, Thane, Hero, Champion and Sluaghbinder.

- **Protection** (hook: `BotBrain.FindProtectionTarget`):
  - A tank peels only for casters (spell-range classes), healers (Cleric, Friar, Druid, Warden, Healer, Shaman) and
    players. It never peels for another melee member.
  - Among the enemies that target such a member, it picks the most urgent:
    1. one in melee reach of the member;
    2. one closing within 500 units of it;
    3. one hitting it from farther away, but only within 1,000 units of the tank.
  - Ties go to a player first, then a healer, then a caster, then the nearest.
- **Guard and Intercept** (hook: `BotBrain.MaintainTankPeel`):
  - In RvR they cover only those members.
  - Enemy players, bots and monsters in melee reach count as hitting them.
  - Guard needs a shield. Intercept is used for a member below 50% health.
- **Assist** (hook: `BotBrain.AttackMostWanted`):
  - With nobody to protect, the tank takes the enemy most of its group's attackers are on, within 1,500 units. On a tie
    it takes the nearest.
  - Enemy players and bots come first. A door, keep guard or monster only when no enemy player or bot is within
    1,500 units of the tank.
  - The target joins the tank's aggro list.

## 3. Casters and healers: escape melee (owner 2026-12-18)

Who (`RvrFightMode.KeepsDistance`): the classes that keep away from an epic boss (spell-range casters, grouped Bards,
Clerics, Druids, Healers) plus, in RvR only, every Shaman and every Bard (owner 2026-12-18). Friars, Wardens and the other
melee hybrids keep their ordinary rules. Outside RvR the Shaman keeps its hybrid melee (`ShamanBotCombatPolicy`).

Hook: the aggro turn, right after the boss fight module (`BotBrain.TryRvrFightTurn`).

- **When:**
  - An enemy (player, bot or monster; not a pet, not mezzed or stunned) targets the bot.
  - That enemy fights in melee: its attack is on, it is not casting and it holds no ranged weapon. A caster casting from
    near the bot and an archer do not start an escape.
  - That enemy is within its melee reach plus 150 units.
  - The bot is not casting, is not mezzed or stunned, and can move.
  - The bot has at least one group-mate (owner 2026-12-19: "un bot senza gruppo non deve scappare";
    `RvrFightTactics.EscapesFromMelee`). A bot alone - no group, or the only member - never escapes and fights by the
    ordinary rules: solo healers and Shamans levelling in the frontier zones kept running from the monster they had pulled.
- **Where:**
  - Away from the enemy, never to a tank (owner 2026-12-18: "eliminiamo la fuga verso il tank, lasciamo solo la fuga
    normale ma in una direzione casuale nei 180 gradi opposti a da dove arriva l'attaccante"; the escape behind or beside
    a tank led the caster into the tank's melee). Each escape turns at random up to 90 degrees either side of straight
    away, so it never goes towards the attacker, and goes 400 to 600 units. A random spot with no navmesh floor within
    150 units falls back to 500 units straight away. The tanks still peel the chaser (section 2).
  - The spot is put on the navmesh floor, as for the boss step back.
  - Owner 2026-12-18 ("uso di sprint nelle fughe"): the bot sprints when it has more than 20% endurance, in 65% of
    the escapes (owner 2026-12-19: "nel 65% delle volte anziché sempre"), and stops
    sprinting when the escape ends. A sprinting bot runs 30% faster and pays 5 endurance per tick while it moves, like a
    player without Long Wind.
- **Limits:**
  - At most one escape every 4 seconds, each walked for at most 3 seconds. The RvR controller does not stop that walk.
  - After 3 escapes within 20 seconds with an enemy still on it, the bot stops escaping. For 15 seconds it fights back
    as before (instant spells, weapon).
- **Healers first heal an emergency** (owner 2026-12-18):
  - When the most hurt member of its group (itself included) is below 40%, a healer tries to heal before escaping.
    With an enemy on it, only an instant heal may go off. If a heal goes off, the escape waits for the next turn.
  - During an escape walk, the same emergency makes it stop and heal.

## 4. Casters: Quickcast for control spells (owner 2026-12-18)

Bots never quickcast, except here (`RvrQuickCast`, hook: `BotBrain.PvpCrowdControl`).

- **When:** the bot fights by the RvR rules. A control spell (mezz, or a root of 99% or more: the bot's crowd control list has no stuns) with a cast time would be skipped
  because the bot is being interrupted. The bot has Quickcast, its 30-second wait is over, and it has the power for
  twice the cost.
- **What:** the bot stops swinging its weapon, arms Quickcast for that spell only and casts it. The spell handler takes
  the Quickcast for that cast (`RvrQuickCast.Take`). The cast cannot be interrupted and costs twice the power. Quickcast
  then waits 30 seconds. A cast that does not start spends nothing.
- **Who:** the classes with the Quickcast ability in the database (Theurgist, Wizard, Sorcerer, Cabalist, Spiritmaster,
  Runemaster, Bonedancer, Bainshee, Eldritch, Enchanter, Mentalist, Animist). Healers have no Quickcast.

## 3b. Casters: open up at the start of an inc (owner 2026-12-18)

"il gruppo quando inizia l'inc non restasse nella linea di intercettazione ma si allargasse un po'". The travel formation
is a tight ring of about 90 units around the leader; at the first contact the casters used to stay in that heap, in the
enemy's line.

Hook: the same aggro turn as the escape (`BotBrain.TryRvrIncSpread`), when there is no melee enemy to escape.

- **Who:** a bot that keeps its distance (section 3), not a healer (healers keep their station), in a group.
- **When:** its target is an enemy character within 5,000 units (the bots' frontier enemy search radius) and a member of its
  group stands within 150 units. At most once every 30 seconds (one look per fight, crowded or not); not while casting,
  mezzed or stunned.
- **Control first** (owner 2026-12-18: "mezz e root devono venire prima dello spostamento, ma di solito ci si vede da
  lontano"): only while every enemy character is farther than the caster's control range (its longest mezz or root, 1,500
  for a caster with none) plus 200 units. An enemy already in range means no step: the caster casts. An enemy entering
  the control range during the step ends it at once, so mezz and root go off first.
- **Where:** 250 to 350 units sideways, across the line from the enemy to the middle of its group (the members within
  1,500 units). Neighbours in the group (by object id) go to opposite sides, so the group opens like a fan. A spot with no
  navmesh floor within 150 units is skipped.
- **Limits:** walked for at most 2.5 seconds; the RvR controller does not stop that walk. A melee enemy on the bot still
  starts the escape.

## 4b. Melee attackers: behind or beside a busy enemy (owner 2026-12-18)

Bots use positional styles since 2026-12-18 (`BotMeleeStylePolicy.IsEligible`; `CanUseStyle` checks the real angle).
Since 2026-12-19 every bot and companion, everywhere, picks its style in this order (owner: "se ho uno stile combo a
disposizione uso quello", then "prima di tutto posizionale", then "un anytime", "a caso con maggiore probabilità
all'aumento danno"): a combo follow-up or a reaction usable now (after a parry, block or evade, or the enemy's attack);
else a positional style it is placed for; else an anytime style, combo openers included. Within the group the pick is
random, each style as likely as its growth rate; one with no growth only when none has any, picked anew at every swing.
A queued stealth opener, taunt or stun keeps its place, even over a combo (`BotMeleeStylePolicy.Select`); a taunt or stun
for one swing only (the brain queues it again while needed), a stun only on a target it can still stun. Shield styles
serve only to stun (owner 2026-12-19): before any other pick, on a target that is not stunned, not mezzed and not stun
immune, Slam when usable, else the usable shield style with the longest stun; never for damage. A bot
that is not a tank uses no taunt style while it is in a group (owner 2026-12-19); alone it still may. In
RvR a melee attacker also moves to where they work (`BotBrain.TryRvrFlankTurn`, the aggro turn right after the escape),
and since 2026-12-19 an autonomous bot or companion does so round a monster as well, in PvE and in the frontier, epic
bosses and dragons included (owner: "esteso anche al pve per bot e companion", "includerei anche i boss epici";
`RvrFightTactics.FlankMode`):

- **Who:** a bot of the damage role (fighting by the RvR rules against an enemy character; any autonomous bot or companion
  against a monster), not one that keeps its distance, not fighting at range and not hidden, with a back or side style.
- **When:** its target is an enemy character or a monster (not a bot, not a pet) that fights someone else and stands still, and the bot is in melee (its melee
  reach plus 50). With a back style it goes behind unless already there; with only side styles it goes beside.
- **Where:** 120 units from the target (from its body for a dragon or an epic boss with a body reach:
  `DragonCombatGeometry.TargetReach`, 320 for a dragon), behind it or on its near side. Starting in the target's front half it first steps
  to the near side and then at once to the back, so it walks round the target instead of through it. A spot with no navmesh
  floor within 150 units is skipped.
- **Limits:** one flank every 6 seconds (the near-side step on the way to the back is not counted), each walked for at most
  1.5 seconds; then the bot faces its target. The RvR controller does not stop that walk.

## 5. Log markers

| Marker | Meaning |
|---|---|
| `RVR_TANK_PROTECT action=peel` | a tank targets the enemy on a protected member; `rank` 0 melee, 1 closing, 2 ranged |
| `RVR_TANK_PROTECT action=guard` | a tank put Guard on a protected member hit in melee |
| `RVR_TANK_PROTECT action=intercept` | a tank intercepted for a protected member below 50% |

| `RVR_POSITIONAL_STYLE` | a bot's positional style landed on an enemy character in RvR (`style`, `position` back/side/front, `target`, `targetMoving`, `angle`, `count` landed since the bot's last line); at most once every 30 seconds per bot |
| `PVE_POSITIONAL_STYLE` | the same, on a monster (PvE or frontier), with its own count and 30-second clock |
| `PVE_FLANK` | as `RVR_FLANK`, a melee attacker stepping round a monster |
| `RVR_MELEE_ESCAPE action=away` | a caster or healer stepped away (`to`, random `turn` in degrees off straight away, 0 for the straight fallback; `sprint`) |
| `RVR_MELEE_ESCAPE action=hold` | three escapes in 20 s: the bot fights back for 15 s |
| `RVR_QUICKCAST_CONTROL` | a caster quickcast a control spell (`spell`, `type`, `target`, `started`); a failed start at most once every 30 s per bot |
| `RVR_INC_SPREAD` | a caster stepped aside at the start of an inc (`controlRange`, `side` right or left, `step` in units, `to`) |
| `RVR_FLANK` | a melee attacker stepped round its target (`targetOn` whom the target fights, `angle` from the target's front, `to` back or side); at most once every 30 s per bot |
| `RVR_MELEE_ESCAPE action=heal` | a healer healed an emergency of its group (below 40%) before or during an escape |

Each tank action is logged at most once every 10 seconds per tank, with its own clock. `RVR_MELEE_ESCAPE` is logged at most
once every 30 seconds per bot, with one clock each for escapes, holds and heals.
