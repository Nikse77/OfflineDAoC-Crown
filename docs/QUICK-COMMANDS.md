# Offline DAoC quick commands

These are the everyday Offline DAoC commands, not the exhaustive list of every
inherited game/server command. They are registered for normal players in this
release; some still have level, target, party or state requirements.

## Dashboard bot generation

Click **+ Lv.1** or **+ Lv.50** under a faction to create bots for that faction.
Hold **Ctrl** or **Shift** for **+80 bots** per click. Without a modifier, create
eight bots (a full party). Start small and increase population for your PC's capacity.

## Travel and finding mobs

| Command | What it does |
|---|---|
| `/tele X` | Teleport to a gamebot; replace X with its name. You can also right-click bot names in the dashboard to teleport. |
| `/mobs X` | List mob names at a level; replace X with the level number. |
| `/tele mob X` | Teleport to a mob spawn; use the mob's exact name for X. Dungeon targets use the configured entrance approach where applicable. |
| `/tc` | Teleport to your realm's Realm Exchange NPC. |
| `/tbk` | Teleport to your realm's border keep (Castle Sauvage, Svasud Faste or Druim Ligen). |
| `/stables` | List every stablemaster horse route in your realm, one page at a time, including the neutral dragonfly, gryphon and wyvern routes. `/stables X` shows page X. |
| `/stables classic` | Jump to your realm's Classic stable routes. |
| `/stables si` | Jump to your realm's Shrouded Isles stable routes. |

## Companion groups, grinding, and raids

| Command | What it does |
|---|---|
| `/grind` | Start automated grinding with a companion-bot group, including for AFK use. |
| `/pull` | Order your companion group and pets to engage your selected enemy. When possible, a tank makes first contact before the rest of the group joins the fight. |
| `/train <line> <level>` | Train a specialization to the chosen level using your available specialization points. Select a valid trainer for your class first. |
| `/spawn` | Open the menu of valid companion bots to summon. |
| `/spawn X` | Summon a companion by class name instead of using the menu; useful for macros. Its build (spec) is random. |
| `/spawn specs` | Open a menu of every class of your realm with its builds, for example Healer (Mending), Healer (Augmentation), Healer (Pacification). Each build is named after the spec line it trains highest. |
| `/spawn X Y` | Summon class X with spec Y, written in full as `/spawn specs` shows it, for example `/spawn healer augmentation`; useful for macros (`/macro aug /spawn healer augmentation`). |
| `/raid 40` | Enable a 40-member companion raid. Use **before** `/spawn`. Requires level 50; the total includes you. |
| `/raid 80` | Enable an 80-member companion raid. Use **before** `/spawn`. Requires level 50; the total includes you. |
| `/aggressive` | Companions automatically engage what you attack, while retaining defensive reactions. |
| `/defensive` | Companions stay near you and engage nearby threats, letting you pull mobs back to the group; useful for harder content. |
| `/autoface` | Show, or with `on` / `off` change, whether your spells and arrows turn your character to the target first when it is not in front (like `/face`). Players only; off by default. Also an option of the dashboard Options tab. |

`/spawn 40` and `/spawn 80` are **not** the raid-size commands. Use `/raid` first.
The aggressive/defensive commands control your companions, not autonomous gamebots.
When you attack an enemy player or gamebot (not a monster or a pet) and none of your attacking companions is fighting it,
the one nearest to it joins you and stays on your target, in `/defensive` too. Healers and buffers never do.
The `/raid` command does not implement Darkness Falls raid AI. In the v0.32/
v0.32b Darkness Falls Beta, Legion, the hardest level-70+ encounters,
unreachable flying targets, and unverified routes are excluded from ordinary
autonomous bot goals.

For the complete advanced reference, see **ALL SERVER COMMANDS.txt** inside the
download. That file separates normal-player, GM and administrator registrations.
