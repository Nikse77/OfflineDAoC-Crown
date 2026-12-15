# Frontier gates: the walls of the portal-keep entry areas

Where each realm enters the three old frontiers, and where the gate is that leads out of its entry area. Saved on 2026-11-25 so that
a rule that needs the place (an ambush post, a patrol that must stay outside an entry area, a test) does not have to find it again.

## What it is

In each of the three portal zones - Emain Macha (region 200, zone 214), Odin's Gate (region 100, zone 115) and Hadrian's Wall
(region 1, zone 15) - two realms have their **portal keep**. Each portal keep stands in a basin closed by cliff lines. The only way out
of the basin is a **wall** with a **gate in the middle of it**; two `Hastener` NPCs (class `GameHastener`, realm 0) stand beside the
gate. The wall is a thin barrier (about 300 units thick), 5,000 to 5,500 units long, with a gatehouse in the centre; its two ends join the
cliff lines. The portal keep is 25,000 to 28,000 units behind the gate.

## The six gates

Coordinates are the world coordinates of the `Keep`, `Door` and `Mob` tables (X, Y, Z). **Centre** is the middle of the gate: the
midpoint of the two `Door` rows of the gate, or, where the gate has none, the midpoint of the wall. **Outward** is the unit vector in the
map's X,Y plane that points from the entry area out to the rest of the frontier (the side away from the portal keep, across the wall).

| Zone | Entry area of | Portal keep (id, X Y Z) | Gate centre (X Y Z) | Outward (x, y) |
|---|---|---|---|---|
| Emain Macha | Midgard | 25: 474129 295207 3871 | **448810 298626 4256** | (-1.00, 0.00) |
| Emain Macha | Albion | 24: 475844 343696 4080 | **448817 340604 3456** | (-1.00, 0.00) |
| Odin's Gate | Hibernia | 20: 596157 581610 6031 | **623459 584608 5464** | (+0.94, +0.34) |
| Odin's Gate | Albion | 21: 596372 631373 5968 | **622052 626564 5027** | (+1.00, -0.02) |
| Hadrian's Wall | Hibernia | 22: 605589 293789 4839 | **610032 319468 3872** | (0.00, +1.00) |
| Hadrian's Wall | Midgard | 23: 655269 293142 4879 | **652209 320672 4312** | (-0.42, +0.91) |

### The ends of each wall

The two ends of the wall, where it meets the cliff lines (X, Y from the navmesh; Z is the ground level beside the end, about 150
units either way, because the wall follows a slope and the cliffs rise close by). The gate sits near the middle of the wall (see the
limits below for how near).

| Gate | Length | End A (X Y Z) | End B (X Y Z) |
|---|---|---|---|
| Emain Midgard | 5,395 | 448790 295936 4468 | 448790 301331 4323 |
| Emain Albion | 5,424 | 448750 337821 3724 | 448750 343245 3582 |
| Odin Hibernia | 5,433 | 624388 582056 5650 | 622530 587161 5751 |
| Odin Albion | 5,442 | 622003 623886 5289 | 622098 629327 5224 |
| Hadrian Hibernia | 5,046 | 607274 319448 4503 | 612320 319448 4009 |
| Hadrian Midgard | 5,508 | 649674 319552 4852 | 654666 321879 5069 |

The doors and the hasteners of each gate, as the database has them:

| Gate | Doors (X Y Z) | Hasteners (X Y Z) |
|---|---|---|
| Emain Midgard | 448595 298626 4256, 449025 298626 4256 | 449072 298253 4256, 448507 298999 4256 |
| Emain Albion | 449026 340608 3456, 448608 340600 3456 | 449049 340234 3456, 448452 340222 3456 |
| Odin Hibernia | none within 2,500 units | 623323 584113 5464, 623629 585011 5464 |
| Odin Albion | 622243 626574 5027, 621861 626555 5028 | 622347 626991 5024, 621753 626174 5024 |
| Hadrian Hibernia | 610032 319259 3872, 610032 319678 3872 | 609665 319789 3869, 610393 319107 3877 |
| Hadrian Midgard | 652111 320874 4312, 652307 320470 4312 | 651667 320849 4312, 652625 320560 4312 |

A hastener pair does not give the direction of the wall (the two stand on either side of the gate, a few hundred units off the centre);
the wall ends above come from the navmesh.

## What it is used for

The ambush rectangles of the stealth classes that play on their own (owner 2026-11-25; code: `AutonomousRvrAmbushAreas`). One rectangle per
wall: as long as the wall, **4,000 units to each side of it**, centred on the gate and turned along the wall, so the wall cuts it in two halves
(the enemy entry area and the open frontier). The six rectangles are the patrol zones of those bots: each is given one, the one with the
fewest bots of its realm among the four that are not in its own realm's frontier (for the moment: Albion not Hadrian's Wall, Midgard not
Odin's Gate, Hibernia not Emain Macha; `AutonomousRvrAmbushAreas.ExcludeOwnFrontier`); it patrols random walkable points of it (both
halves, none within 500 units of the wall itself, each at least 2,500 units from the last one) and is in stealth whenever it is inside
any of the six.

Owner 2026-11-25: the skill level of a bot is computed like a player's (`SkillLevelCalculator`: item + buff + realm rank). Before that a
level-50 stealth bot ran on its base specialization alone (34 to 38; one of the 27 had a +2 item and realm ranks 19 to 25 added nothing).
With the level-50 kit every level-50 stealth bot carries an item with +11 AllSkills (the level-50 item-bonus cap), and its realm rank adds
RealmLevel / 10 (3 or 4 for the current bots, RealmLevel 36 to 47): its modified Stealth is therefore 48 to 53 (Infiltrator 48 to 50,
Shadowblade 50 to 53, Nightshade 51 to 52, Scout 49, Hunter and Ranger 49 to 50). The detection formula caps the target's Stealth at 50, so
50 or more counts as 50. The radius at which a bot (or a player) sees a hidden enemy is (level of the one looking minus its stealth) × 20 +
250, or × 50 + 500 with Detect Hidden when the target has neither Detect Hidden nor camouflage (owner 2026-12-15: the bases were 125 and
250): for a level 50 looking at a target with 50 composite that is 250 units normally and 500 with Detect Hidden; at 48 it is 290 and 600. A bot sees a hidden enemy
at full range inside the 120 degrees ahead, at half the range in the rest of the circle, and at no range at all in the 25 degree blind arc
behind it, whoever of the bots is looking (`BotRvrAmbush`; what a player's own client shows is left alone).

Owner 2026-12-15: the solo autonomous stealth bots now open from stealth against enemy-realm players and bots in RvR and
battleground tasks (`BotStealthOpeners`; companions and PvE enemies are unchanged). A hidden assassin (Infiltrator, Shadowblade,
Nightshade) tries `Perforate Artery` when the target is in its front half, otherwise `Backstab II` (or `Backstab` when it is not
learned), with the best anytime style as backup. It may take a short step (at most 1.5 seconds) inside the native arc of the chosen
opener, without crossing to the other half or circling the target; if it cannot, it attacks with the anytime style. A hidden archer
(Scout, Hunter, Ranger) opens with `Critical Shot` when the target satisfies the native conditions (not running, not swinging in
combat, not mezzed) and it has the ability and endurance. The native stealth opener bypasses the target's defences for a `GameBot`
attacker as it does for a player (never for ordinary NPCs); the native nocking chance to stay hidden (Stealth × 100 / level, −20 for
Critical Shot) applies to bots too.

## How it was found

Read only, nothing in the server or the database was changed.

- **Gate and wall:** the boundary edges of the navmesh polygons (`runtime/server/navmesh/zoneNNN.nav`, the Detour tile set the server
  loads) around each hastener pair. The wall is the longest straight run of edges through the pair; its ends are where that run stops.
- **Only way out:** on the polygon graph of the zone, blocking the polygons in a band around the gate centre (900 units across the wall,
  a given distance along it on each side) cuts the entry area off from the rest of the zone. Odin and Hadrian are already cut by the
  narrowest band tried (100 units along on each side of the centre); Emain needs 900 (Midgard) and 1,500 (Albion), so its gates are wider
  or have more structure. No other crossing was found along the walls or the cliff lines. One point on each side was tested, not every
  polygon.

## Limits

- The numbers come from the navmesh and the database; nobody has walked them in the game. The owner described the same thing: a wall that
  can be crossed only through a passage in its middle, with a hastener beside it.
- The Odin Hibernia gate has no `Door` row near it, so its centre is the midpoint of the wall, which agrees with its hastener pair within
  about 50 units. The other five centres come from their doors; the hastener midpoint of Emain Albion is 380 units off along the wall.
- The ground level of a gate is the Z of its doors and hasteners; the wall also has a walkway about 400 to 500 units higher. The Z of
  the wall ends is approximate (the lowest walkable ground within 500 units of the end, not a surveyed point); the X, Y are the reliable part.
- The midpoint of the two ends and the gate centre are not the same point: they are 21 (Emain Midgard), 98 (Emain Albion), 0 (Odin
  Hibernia, whose centre is that midpoint), 43 (Odin Albion), 236 (Hadrian Hibernia) and 58 (Hadrian Midgard) units apart. The gate centre
  is the one to use for the passage.
- A new map, or a navmesh rebuilt for these zones, makes the wall ends worth checking again. The positions of the doors and the
  hasteners are in `Door` and `Mob`.
