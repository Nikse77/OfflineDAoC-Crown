# RvR fight module

The class rules of an RvR fight live in their own module, `source/server/GameServer/bots/rvrfight/`, built like the epic
boss module (`bots/bossfight`, see [DRAGON-RAID.md](DRAGON-RAID.md) 1.4):

- `RvrFightMode`: when a bot fights by these rules, and every threshold;
- `RvrFightTactics`: the rules, pure and tested (`UT_RvrFightTactics`);
- `BotBrain.RvrFight.cs`: the brain's side.

The ordinary brain asks the module at fixed points; when the module has nothing to say the ordinary rules apply.

## 1. Who

An autonomous gamebot, not led by a player, in the frontier, a battleground or a battle region
(`RvrFightMode.Applies`). Player-led companions and PvE keep the ordinary rules.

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

## 3. Log markers

| Marker | Meaning |
|---|---|
| `RVR_TANK_PROTECT action=peel` | a tank targets the enemy on a protected member; `rank` 0 melee, 1 closing, 2 ranged |
| `RVR_TANK_PROTECT action=guard` | a tank put Guard on a protected member hit in melee |
| `RVR_TANK_PROTECT action=intercept` | a tank intercepted for a protected member below 50% |

Each action is logged at most once every 10 seconds per tank, with its own clock.
