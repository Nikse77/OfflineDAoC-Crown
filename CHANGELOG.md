# Changelog

The newest version is first. The history of the original project, up to its release 0.37c, is in
[CHANGELOG-ORIGINAL-PROJECT.md](CHANGELOG-ORIGINAL-PROJECT.md).

## 0.2 (not released yet)

- Relic raids: the home muster ends only once the relic carrier is there (in the region of the border keep's muster, within 4,000 units of it); then it leaves with 4 groups or at its deadline as before. Groups already at home ended it before the carrier crossed, and the carrier marched to the pad with its own group alone. RvR impact: the march to the home shrine leaves with the carrier and the groups mustered with it; the home muster waits for the carrier with no time limit.
- Relic raid regroup after the pickup: at most 2 minutes instead of 3; fewer groups may leave with the carrier, the others stay in the raid and follow the march. RvR impact: relic raids after the pickup.
- Relic raids: the bot carrying a relic home walks onto the pad also when the pad stands above the road. Its walk stopped 150 units from the pad on the map, while the deposit needs 250 units height included: Yselisbeth stood on the stairs 541 units under the Castle Excalibur pad and never mounted the relic. RvR impact: a relic carried home by a bot is mounted on any shrine pad the bot can reach.
- Relics: a player can pick a relic up again. The relic looked a player's inventory up as an IGamePlayer, which GamePlayer is not, so every pickup by a player stopped at once without a message (since the source was published). The carrier timer no longer drops a bot carrier's relic as "left-world" while the bot is out of the world for its own move: the porter crossing runs in a timer parallel to the relic's. RvR impact: a player may carry a relic as the native rules allow; a bot carrier crosses the porter with the relic.
- Relics: a bot that picks a relic up no longer vanishes 4 seconds later. The relic's packets to a real player went through a lookup that returned nothing for a GamePlayer; once the carrier timer ran for bots (0.2.77) its glow to the players nearby threw, and the timer service took the carrier bot out of the world, dropping the relic for the next bot (2026-12-09, six carriers in a minute). A player carrier's pickup messages are fixed by the same change. RvR impact: a raid's bot carrier keeps the relic again until it dies.
- Relic raid recruitment: the King's group joins the army only when the King is already in a group. A King with no group stays out of the raid and no group is formed around him any more; the first group recruited leads the army. The call, the herald and the docs no longer say the army gathers "under the King". RvR impact: a groupless King no longer pulls up to seven free level-50 bots out of their tasks into a new group for the raid.
- Relic raid recruitment: a group whose leader is outside the muster's region is no longer "infinitely far" and tied with every other such group (2026-12-09: a group in Odin's Gate was taken before groups at the Albion porter). After the groups in the muster's region, the groups in the realm's home frontier come by their distance to the realm's porter there, then the groups in an enemy frontier by their distance to their realm's porter there, then the rest. The King's group and free-before-busy keep their precedence. RvR impact: the raid draws its army from the home frontier near the porter first, leaving fewer groups away from their patrols in enemy frontiers.
- Relics: the pad requirement is removed. A relic is taken from its pad with no count of attackers around it (it took `relic_players_required_on_pad`, 8, of another realm within 500 units); the native rule that a realm must keep its own relic of the same type at home stays. The server property and its test are removed; the database row is no longer read. RvR impact: one enemy, player or bot, inside a breached relic keep can take the relic; autonomous bots within 600 units of a reachable enemy relic take it, raid or not.
- Relics: a bot carrier drops the relic when it dies, as a player does. Picking a relic up hooked player-only events on the bot, which threw, so neither the death hook nor the carrier timer was set and a bot carrier kept the relic through death and resurrection (2026-12-09, Berifrey). Only the events that apply to the carrier are hooked now. RvR impact: a raid that loses its bot carrier now has the relic on the ground; the army goes to it and a bot of the raid picks it up, and the enemy can take it too.
- Desktop and web dashboards: the REALM EXCHANGE tab, the 50 MOST RECENTLY SOLD window, the web exchange page and the `/exchange` routes are removed. The Realm Exchange in play (NPCs, listings, sales, bot economy and database tables) is unchanged. REFRESH no longer reads the exchange listings, so it no longer runs their full inventory scan (about 10 seconds; with it the whole refresh took 13–14 seconds and the client-only GM status, which waits 10 seconds, timed out).
- Relic raid porter: the carrier does not wait for a released member waiting at its frontier keep, and a late crosser's mark ends once the carrier no longer leads (relic mounted or raid over). RvR impact: relic raids.
- Relic raid porter: the carrier waits (at most one minute, as before) for every living member of its group still on the near side, not only those already at the porter. A member that crosses after the carrier no longer stops the carrier's march home (it chases it), and the carrier's crossing logs the members left behind and their state (RELIC_CARRIER_CROSSED). On 2026-12-09 a member crossed 90 seconds late and the carrier waited two minutes in the home frontier. RvR impact: relic raids.
- Relic raid march home: within 3,000 units of the home shrine's pad the carrier leaves the keep's exterior road and walks the ordinary path to the pad. On 2026-12-09 the road ended outside the walls, 1,800 units from the pad, and the carrier stood still. RvR impact: relic raids.
- Army marches: the ban on buffs (speed excepted) lasts for the whole march. The march mark no longer lapses after 5 seconds without march turns (a fight, a help detour, a recovery beside the leader); it ends when the bot reaches the target's camp or leaves that army's column. RvR impact: army marches.
- Desktop REALM EVENTS: the event members table is hidden until an event is selected; a second click on the selected row deselects it and hides the table again, and the event grid fills the tab. Web, server and bots unchanged.
- Desktop and web REALM EVENTS: the types are grouped under headers in the order Relic keep, Keep, Dragon, Epic dungeon, Relic, Patrol, Neutral raid; the desktop shows the group name and count in the grid and keeps the kind filter in the same order, the web shows the same header rows in one table. Server and bots unchanged.
- Desktop dashboard REALM EVENTS: one filterable grid replaces the six stacked lists and the outer ScrollViewer, so the tab has a single event scroll; the kind filter now includes Patrol. Web, server and bots unchanged.
- Desktop dashboard REALM EVENTS: the server's answer to START, RESET COOLDOWN and STOP EVENT appears in a colored banner at the top of the tab (green applied, red refused, amber no answer) for 12 seconds instead of the muted line at the bottom; the web dashboard keeps its toast. Server and bots unchanged.
- Army marches (sieges and raids): the speed is mandatory. An enemy kept only in the aggro list (up to 6,000 units) no longer stops the speed songs or the casters' speed pulses (Sorcerer, Theurgist and the like); only a real fight (combat flag or attacking) does. Off the march nothing changes. RvR impact: army marches.
- Relic raid home muster: it leaves as soon as 4 groups are present (all of them when fewer survive), or at the deadline (20 minutes) as before. RvR impact: relic raids.
- Relic raid march to the portal keep: within 3,000 units of its realm's porter the carrier leaves the keep's exterior road and walks the ordinary path to the porter. On 2026-12-08 the exterior road ended outside the walls, 1,800 units from the leg point, and the raid stood still. RvR impact: relic raids.
- Relic raid carrier on the marches after the pickup: it waits again for its own group (600/300) and holds for a fighting column (a quarter of it); it still skips the raid column hold, the help detours and the arrival wait. On 2026-12-08 the carrier walked away from its group and its minstrel and marched without speed. RvR impact: relic raids.
- Relic raid carrier from outside the raid: a bot outside the raid that takes the raid's relic brings its whole group into the raid, with itself as the group's leader (a new raid session added to the raid's attackers), so it follows the regroup, the porter order and the musters and leads the army; not a group with a player or already in a raid (`RELIC_RAID_CARRIER_GROUP_JOINED` / `_NOT_JOINED`). Before, such a carrier walked home alone with its group. RvR impact: relic raids.
- Relic raid pickup and relic keep doors: during a relic raid the first bot of the raiding realm to reach the relic takes it (two free backpack slots), in the raid or not, and becomes the carrier. The relic keep's all-doors rule (gate 1 and door 10 or 11 open open every other door) is also applied once after server start and at a relic raid's start, for doors loaded open; when it stops holding every other door closes (not only those it opened), except a door still at 10% health or less. On 2026-12-08 at Dun Lamfhota gate 1 and door 10 were loaded open from an earlier raid, the posterns stayed shut, the raid had no path to the pad, and a party outside the raid stood on the relic and could not take it. RvR impact: relic raids and relic keep sieges.
- Relic raid march: the army marches to the relic keep's army muster point (the regroup placeholder, 2,000 units outside gate 1) and has arrived when its leader is within 600 units of it; there it waits for the column as before and the siege starts. Before, it arrived 11,500 units from the keep's centre: on 2026-12-08 the siege on Dun Lamfhota opened with the King 12,000 units out and no attacker at the keep. Without the placeholder the old arrival stays. RvR impact: relic raids; ordinary sieges unchanged.
- Keep doors: a broken keep door repairs 5% every 5 minutes (was every 30) and closes again above 10% health (was 15%); still no repair while the keep is in combat or an enemy is within 3,000 units. A broken door now closes after 15 minutes without enemies near and is whole in about 100 minutes. The relic keep's all-doors rule uses the same 10%. On 2026-12-08 Dun Lamfhota's gate 1 and door 10, broken by one relic raid, still stood open at 14.98% when the next raid came two hours later. RvR impact: every keep siege (frontier, relic and battleground keeps).
- Relic raid carrier: the first bot of the raid to reach the relic (within 600 units) takes it up, if it has two free backpack slots; the raid no longer chooses one carrier that alone may take it, and the King's group is no longer passed over. A fallen relic is taken the same way by the first raid bot within 600 units. On 2026-12-08 a group stood on the relic for five minutes while the chosen carrier, 830 units below the pad, had no path up. `RELIC_RAID_CARRIER_CHOSEN` is gone. RvR impact: relic raids.
- Relic raid after the pickup: no group is released any more at the end of the regroup or of the home muster; the army leaves with those present and the others stay in the raid and follow the march (log `RELIC_RAID_HOME_MUSTER_LEAVES`). On the march to the portal keep and on the march home the bot carrier waits for nobody: no hold for its group or for the column (fighting behind it or under 60% around it), no detour to help or defend a fight of the column, no wait for the column at the arrival; it still defends itself, and its group still crosses the porter first. On 2026-12-08 the carrier's own group was released at the regroup. RvR impact: relic raids after the pickup.
- Relic raid regroup after the pickup: the groups around the carrier (their living leader within 4,000 units of it, and the carrier's own group) leave with it at the latest after 3 minutes, earlier when every group is around; the others stay in the raid and follow the march. The regroup counted only leaders within 600 units of a fixed point that had reported in the last 15 seconds, so leaders fighting near the keep never counted: on 2026-12-08 the raid waited ten minutes, released nine of ten groups and the carrier's group marched alone. The limit is the server property `relic_raid_regroup_minutes`, now 3 (its database row is set to 3 at the install). Log `RELIC_RAID_REGROUP_LEAVES`. RvR impact: relic raids after the pickup.
- In a relic keep, once gate 1 and one of the inner doors 10 and 11 are open, every other door of the keep opens too (posterns 3-6 and doors 7-9), for bots and players of every realm. On 2026-12-08 the raid at Dun Lamfhota had both open, yet its bots massed at the east posterns and below the shrine with no path to the relic pad. When the condition stops holding (a repaired gate, a keep reset or retaken) the doors opened by the rule close again unless really broken. Logs `RELIC_KEEP_DOORS_OPENED` and `RELIC_KEEP_DOORS_CLOSED`. RvR impact: every relic keep siege.
- Before an event army marches, the leader of each of its groups now goes, with the party behind it, to fetch comrades waiting at a frontier keep after a release, as an ordinary RvR party does; once the march order is given or the battle begins, nobody leaves the army. Event groups never fetched their waiting comrades: on 2026-12-08 a relic raid failed its muster at 10 of 11 groups because one released member waited 3,000 units from her leader, whose frontier transport was refused while she waited. Only comrades really waiting are fetched, not dead ones yet to release. RvR impact: raid and siege groups during the muster.
- Solved zone crossings are now kept for good and shared by every autonomous bot, instead of for two minutes. Up to 200,000 (about 25 MB) stay in memory; past that the least recently used tenth is dropped, never the whole table (it used to be cleared at 50,000 entries, and held 14,949 three hours after a start on 2026-12-08). Expired failed searches are now removed instead of filling the table. The crossings are saved every 30 minutes to `navmesh/zonesteps.cache` (log `AUTONOMOUS_ZONE_STEPS_SAVED` with the count) and read back at start (`AUTONOMOUS_ZONE_STEPS_LOADED`); the file carries a fingerprint of the navmesh folder and is ignored when the meshes change. RvR impact: every autonomous bot; fewer border searches after the first crossing of a place, also across restarts.
- Autonomous bots now cross zone borders by themselves wherever they walk. Paths are planned inside one zone, and the movement service used to stop a bot told to walk to a point in another zone; only some behaviours planned the border crossing, so formation followers, chasers and engine crews stood at the border until their next AI turn (on 2026-12-08, of 2,052 formation checks with the place over a border in five minutes, 857 walked over it). The movement service now takes the next verified crossing toward the destination's zone (the zone itinerary and seams.json), walks to it, steps over the border and goes on; a found crossing is kept while the bot heads for the same place, a search split over several turns resumes after 250 ms, and a border with no crossing is logged as `AUTONOMOUS_ZONE_CROSSING_NONE` (the bot then waits as before). Mobs, pets and companions are unchanged. RvR impact: every autonomous bot in every region; marching columns, parties and siege crews no longer halt at zone borders.
- Carrying a relic no longer limits the speed: players and bots keep their speed buffs, and players their horse. In the relic raid of 2026-12-08 the bot carrier walked at 195 while its army ran at 488. RvR impact: every relic carrier (raids and thefts outside raids, players and bots) moves at full speed, so the defenders have a harder time catching it.
- In every keep siege the siege operator now goes to its engine with its whole party behind it: the party leader walks to the operator while it walks to its engine spot or works the engine, and the party stays by it (status "Escorting the siege engine"); with no engine operator the party goes back to its place in front of the door. A party mans one or both rams, or a single engine of another kind (trebuchet, catapult or ballista), never a mix. At Dun Lamfhota on 2026-12-08 the first ram hit the gate 54 seconds after the siege opened with no party beside it. RvR impact: all keep sieges (automatic, forced and relic raids); a party escorting a catapult or trebuchet stands back from the door with it.
- Party members no longer stand stuck on steep slopes. On steep ground the navmesh breaks into small cut-off pieces (the Emain Macha slope by the Breifine border has one): a member standing on one found no path anywhere and waited 45-50 seconds for the stall recovery, six times on 2026-12-08. After two follow checks standing with a failed path it now steps straight onto the nearest joined floor (within 300 units, searched at most every 5 seconds), logged as `AUTONOMOUS_FORMATION_SCRAP_STEP`. A member that cannot reach its formation slot also walks behind its leader while the leader stands waiting, not only while it walks. RvR impact: every travelling party, army march and raid march loses these halts on slopes; no raid or siege rule changes.
- Army march: no buffs between departure and arrival, the speed spell excepted, on every army march (sieges and raids). Outside the target's camp radius no party waits for its buffs at a halt any more and no marcher keeps up any buff but speed; at the muster before departure and inside the camp radius the buffs are as before. On the second relic raid on Dun Lamfhota its 10 parties began 27 waits for their buffs at a halt in the first five minutes of the march, and the march leader stood five minutes at its first halt while a Theurgist of its party recast a bladeturn without end and the wait ran to its cap. RvR impact: siege and raid armies march without stopping for buffs and reach the keep with only what is left of the buffs cast at the muster; a fight on the march is fought without renewing them.

- Relic raid march: the column now stays with its leader. When a group leader's place beside the march leader was marked out of reach it walked the keep route alone: on the second raid on Dun Lamfhota 9 of 11 groups did, one to 3,368 units from the keep while the leader stood 93,000 units away, and the leader held for them or ran back and forth to their fights. A raid's group leader in that case now walks to the march leader itself (whoever leads the march, the King or not); only from another zone, while still farther from the keep than the march leader, does it keep the keep route, and it never passes the march leader. The raid march leader's push out of a stuck fight now counts progress toward the target instead of any movement (the fight counted is still the one near the march leader, so a march leader waiting for a group fighting far away never pushes): the same raid fought Midgard groups that kept coming back for more than 20 minutes and followed the fight 28,000 units away from the keep, and because the fight moved a few thousand units every few minutes the push never began. After six minutes of fighting without getting 2,000 units closer the column pushes on for two minutes as before; a bot that changes role between group leader and march leader starts that clock anew. Ordinary marches are unchanged. RvR impact: relic raid armies only; a long fight on a raid's march is now left after six minutes without progress.

- Army march: a keep route planned afresh no longer keeps the shorter leg of the old one. On the first relic raid's march on Dun Lamfhota the leader walked the detour round Dun Bolg, replanned toward the same seam point, took the old leg 4,000 units past where the detour began and led the whole army back east to it; the detour then began again (three times in four minutes). A read-only navmesh probe shows the ground route from the detour point runs straight west. RvR impact: yes, every army march and keep traveller after a detour or another route reset.

- Keep doors on bot routes: a closed door now blocks a bot's walk toward a frontier keep only when the route passes within 200 units of the door's height (was 400, the tolerance for sight over a gate). At Dun Lamfhota the closed upper door 9, 368 units above the gatehouse passage, refused every route from the broken main gate to the courtyard: the army massed outside and no ram reached the inner doors. Castle Excalibur, Castle Myrddin and Dun Dagda have the same upper door. Read-only probes over the installed navmeshes of the 33 frontier keeps: real door crossings stay within 67 units, the upper-floor ones start at 365. Sight, attacks and battlegrounds keep 400. RvR impact: yes, bot routes toward every frontier keep; in practice only the four relic keeps with an upper door 9 change.

- Relic raid groups: before the raid leaves its muster no rule puts an assigned group out of it. A group read as wiped (all dead, or waiting at the portal keep) or left with no living leader stays in the raid and its members rise and come back; before, two groups waiting at the Emain Macha portal keep were recruited and withdrawn in the same second. After the march order the usual rules apply. The recruitment takes the free groups first (no member fighting, not in a siege or defense) and the busy ones only when the free ones are not enough. RvR impact: yes (which groups a relic raid takes and keeps; ordinary sieges unchanged).

- Relic raids on the dashboards: STOP EVENT now stops a running relic raid (desktop and web, with confirmation). The raid ends as failed through its usual end, its groups are released, and no wait is set before the next raid; a relic already taken stays with its carrier. The relic keep's row shows the raid's own phase and time left (Muster, Marching, Battle, Regroup, Home muster with their deadlines; the march legs have none), and a raid's event stays listed past its clock during long legs, so the row keeps its forces. RvR impact: yes (only the dashboard STOP ends a relic raid early; the published phase changes nothing in game).

- RvR musters: every RvR army now musters round a placeholder NPC outside a keep (owner 2026-12-08). The opening muster of sieges and relic raids lies outside the realm's portal keep (enemy frontier) or border keep (home frontier, on the frontier side; Druim Ligen straight north), and the relic raid's regroup and home muster use the relic keep's and the border keep's placeholders. Each place is computed once, 2000 units out from the keep's outer gate, put on reachable ground and saved as an "Army muster point" NPC (15 in all: 6 portal keeps, 3 border keeps, 6 relic keeps); a GM moves it with /mob movehere and the next muster uses the new place. Players never see it (stealthed and hidden in CanDetect), it cannot be attacked and has no AI. The groups stand on a tight spiral round it by their order in the event (posts at least 208 units apart; 10 groups within 411 units): before, the first slot of each eight-slot block put ten groups on half a ring up to 1,470 units out, and at a raid leg's muster every bot stopped wherever it came within 600 units. RvR impact: yes - where and how armies muster before the first departure, and the relic raid's regroup and home muster; camps, marches and other raids are unchanged.

- Zone borders: groups and armies no longer stop and walk back and forth at a zone border (owner 2026-12-08, Emain Macha / Breifine). The crossing planner took the goal's height from the leader or a formation slot, which drifts 300-1,100 units off the ground on hills, and its corridor proof needs the end within 48 units: the crossing failed (NoSafeZoneSeam) and the failure was remembered for the whole group for 90 s. A failed plan is now tried once more from and to the floor in the same XY column (up to 1,536 units above or below); planning only, no actor is moved and every leg is still proven. RvR impact: yes - every zone crossing (marches, RvR groups, PvE travel) that failed this way now plans; crossings that planned before are unchanged.

- Dashboard: a relic keep under a relic raid stays in the active events list in every phase of the raid, and its type column reads Battle. Its state "Relic raid - <phase>" was unknown to the active filter, so the raid vanished as soon as its army marched. RvR impact: none (display only).

- Relic raid: the march leader keeps the column together on the road. It does not walk on while fewer than 60% of the column is around it, and it holds for (and goes back to help) a fight of its column anywhere in the region, not only within 8,000 units. In the first relic raid the leader ran 28,000 units in a minute while the other groups were still buffing at the muster, and seven of ten groups then fought Midgard 90,000 units behind. Stuck fights still end through the army push (six minutes), and the raid's march deadline ends a march that never closes up. RvR impact: only the marches of a relic raid; ordinary siege marches are unchanged.

- Relic raid: the army stays with its march leader until the siege battle starts. Inside the keep's arrival radius the raiders keep their column places around the leader instead of taking siege-camp posts, and their siege operators no longer set up rams or engines before the battle (two raiders died to the gate guards while the leader waited for the column 16,000 units away). The battle still starts when 60% of the column has closed up or after the leader's 12-minute wait. RvR impact: only the siege of a relic raid; ordinary sieges keep their camp posts and early siege jobs.

- Relic raid: the raid's defender and third-realm caps (relic_raid_defenders, relic_raid_third_realm) now apply on every join path. Before, only the defense redirect used them: defenders joining directly took the ordinary relic-keep cap, and the third realm joined even with relic_raid_third_realm = 0. RvR impact: only the siege of a relic raid; ordinary sieges are unchanged.

**Relic raid documentation** (owner 2026-12-07)
- New `docs/RELIC-RAID.md`: the rules, phases, carrier, thief hunt and porter rules, settings, the Relic Raid Herald, the dashboard test start, the database scripts, the log markers and the known limits. `docs/WORKFLOW-AND-COMMANDS.md` and `README.md` point to it.
- RvR impact: none (documentation).

**Dashboard: relic raids as tests, and their numbers in the Options** (owner 2026-12-07)
- START on a relic keep no longer forces a free siege: it starts a relic raid (test) of the acting realm on the keep realm's own relic, through every raid rule (one raid at a time, the wait between raids, the full army). The desktop dashboard asks first; the web admin needs the confirmation `RELIC-RAID`. The relic keep row shows the raid's phase ("Relic raid - Regroup").
- The siege of a relic raid now uses the raid's own caps: at most `relic_raid_defenders` (32) bots of the relic's realm and `relic_raid_third_realm` (0: none) of the third realm. Until now it used the ordinary relic keep caps.
- New Options section "Realm raids": attackers (8-240, default 80), defenders (0-240, 32), third realm (0-240, 0). Saved with the server stopped, used from the next startup.
- RvR impact: no more forced free sieges of relic keeps from the dashboard, only relic raid tests; a relic raid's siege has at most 32 defenders and no third realm by default.

**Relic Raid Herald** (owner 2026-12-07)
- New NPC `RelicRaidHerald`, beside the porter of each realm's portal keep in the enemy frontiers. Only the realm's High King may call a relic raid through it: it lists the relics mounted in that frontier ("[name] - type - takeable", or why not), asks to confirm ("[Call the raid on ...]") and then starts the raid, answering with its outcome (started, a raid under way, the wait between raids, not enough warriors). Other players of the realm hear "Only the High King may call a relic raid."; other realms get no answer.
- New `tools/claude-version/add_relic_raid_heralds.py` adds the six heralds as copies of the porters, 200 units to one side (server stopped; `restore` removes them). Not run yet.
- RvR impact: none until the script adds the heralds; then the High King can start relic raids in game.

**Relic carriers at the frontier porter** (owner 2026-12-07)
- A relic carrier, player or bot, may take only the passage home, and only from a porter outside its home frontier (from the enemy frontier to its own border keep). Players get "You cannot take this passage while carrying a relic. Only the passage home is open to you." and keep their medallion; before, a player carrier could port anywhere.
- A bot carrier, until now never allowed to board, takes that passage after the rest of its group (waiting at most one minute for them), so its escort is already on the far side.
- A relic raid's army may take the passage its current leg leads to (home after the relic); before, a siege force could only cross towards the besieged keep's region and the raid could not come home.
- RvR impact: relic carriers lose every porter passage except the one home from an enemy frontier; bot carriers can now use that one. Nothing changes for anyone not carrying a relic.

**Frontier dungeons: closed to every RvR group, relic duty included** (owner 2026-12-07)
- The 2026-11-01 exception that let a group on relic duty (relic keep siege, relic carrier) into Dodens Gruva, Marfach Caverns and the Hall of the Corrupt is gone: no RvR group ever enters a frontier dungeon, as a destination, a waypoint or a crossing. Relic raids, relic keep sieges and relic hunts stay on the surface. PvE groups are unchanged.
- RvR impact: relic keep armies and relic hunters no longer route through the frontier dungeons; a march that used one now takes the surface road.

**Relic thefts: only the robbed realm hunts the thief** (owner 2026-12-07)
- A relic leaving a shrine in a thief's hands no longer turns the siege into a four-hour road battle of all three realms (240 bots each). Only the realm whose shrine was robbed hunts the carrier, with at most `relic_raid_defenders` bots (32): the defenders of a siege at that relic keep join at once, other groups of that realm through their objective menu. Nobody escorts the thief and the third realm stays out.
- The hunt ends when the relic is mounted, when the robbed realm takes it back, when the thief leaves the region (through its portal) or after two hours; its groups are released. A dropped relic keeps the hunt going and the hunters go and take it back.
- A relic raid keeps its own event through the theft; any other siege of the relic keep ends with it. The dashboard shows the relic as "CARRIED - interception" with the hunt's remaining time.
- RvR impact: every relic theft, by players or bots, in a raid or not: no escort for the thief, no third realm, at most 32 hunters of the robbed realm, released when the thief crosses its portal. A forced relic keep siege ends when the relic is taken.

**Relic keep sieges: gate 1, then door 10 or 11, then the shrine; the raid chooses its carrier** (owner 2026-12-07)
- In a relic keep the bots need only gate 1 and then one of the inner doors 10 and 11 (once one is open the other no longer counts); doors 7-9 are never rammed and no longer block the pickup, which they did before (a closed door near the shrine stopped every bot from taking the relic). Ordinary keeps are unchanged.
- With its gates open a relic keep has no lord to go to: the army goes to the shrine.
- During a relic raid the raid chooses the bot that takes its relic up: a living raid bot within 1,500 units with two free backpack slots, outside the King's group when possible, the nearest first; the other bots of the realm leave it. A new one is chosen if it falls or leaves, and when the relic lies on the ground during the return. A player may still take it first.
- RvR impact: every relic keep siege (including those forced from the dashboard): no more rams on doors 7-9 or on the second inner door, and the bots now reach the shrine and can take the relic.

**Relic raid: the phases** (owner 2026-12-07)
- New `RelicRaid`: `Start(realm, relic, starter)` checks the raid slot, that the relic lies on its own shrine and that the realm keeps its own relic of the same type at home, recruits the army (80) and opens its siege event; answers are English for the coming NPC.
- Phases after the opening muster: siege (at most `relic_raid_siege_minutes`, 120, from the battle; the outbound march at most `raid_march_minutes`, 60); pickup (the carrier heads the army, a player carrier is escorted); regroup 2,500 units outside gate 1 (`relic_raid_regroup_minutes`, 10, early when every surviving group is there; absent groups leave); march to the origin portal keep; muster at the home border keep (`relic_raid_home_muster_minutes`, 20, same rule); march to the home shrine, where a bot carrier walks onto the pad and mounts the relic.
- A dropped relic sends the army to it and whoever of the realm picks it up leads on. The raid succeeds when the relic is mounted at home and fails when it is mounted by any other realm, or the siege or the march runs out of time. The slot waits 30 minutes after a success, 10 after a failure.
- Nothing starts a relic raid yet (NPC and dashboard come next). Known gaps until the next steps: a bot carrier cannot use the porter yet, the first bot at the shrine picks the relic up, and doors 7-9 are still in the siege order.
- RvR impact: none yet.

**Raid core: who leads the army** (owner 2026-12-07)
- The King leads his group when the raid takes it, so he heads the army from the start (his group is the coalition organizer); dead or absent, the usual succession applies.
- The raid can set the head of its column (the bot carrying the relic): it leads while alive and in the world, whatever its silence; when it falls the usual succession takes over.
- A player carrying the relic leads as the one escorted: a march leg can follow a person, its point moving with them every 500 units, and the column (headed by its elected bot) keeps with them. Players are still never counted, awaited or elected.
- Nothing uses these yet: the relic raid arrives in a later step.
- RvR impact: none yet.

**Raid core: raid legs, marches and musters at any point** (owner 2026-12-07)
- A raid event can be given a leg: a march (the army walks in column behind its march leader) or a muster (groups gather within 600 units of the point) at any place. While it has a leg its groups get that order even after the siege battle has started, run no siege jobs, and the siege's repel and four-hour rules leave the event to the raid core.
- The army march no longer needs a keep: it walks to a point. For ordinary sieges the point is the keep with the same arrival radius, so they march as before. A march leg is reached within 1,500 units and reported to the raid core instead of opening a battle; a march leg skips the detour around enemy keeps.
- The raid core reads each leg's state: march arrived, groups whose leader is at the muster.
- Nothing gives a leg yet: the relic raid arrives in a later step.
- RvR impact: none yet; ordinary siege marches keep their rules.

**Raid core: the raid army is a siege event with its opening muster** (owner 2026-12-07)
- A raid opens a siege event on its relic keep whose attackers are exactly the groups the raid reserved, the King's group first (the coalition organizer). The roster is closed from the start and stays closed after the march order.
- The opening muster at the realm's portal keep uses the siege muster as it is (posts, followers, snaps, attendance) and lasts `raid_muster_minutes` (20). The army marches as soon as the leader of every assigned group is there. At the deadline a missing group earns the next extension of `raid_muster_extensions` (10, 10, 5) only if a group arrived since the last deadline; otherwise the raid fails.
- When a raid event ends, its groups are released by the raid core (not disbanded, fresh RvR task) and the raid slot starts its wait; this runs on the coordinator pulse, outside the siege lock.
- Nothing starts a raid yet: the relic raid arrives in a later step. Ordinary sieges are unchanged; every new rule applies only to a raid event.
- RvR impact: none yet.

**Raid core: recruitment of whole groups** (owner 2026-12-07)
- A raid takes whole existing bot groups of its realm (at least four members, all level-50 bots, no player, outside battlegrounds and PvE expeditions) whatever they are doing: the King's group first, then the groups closest to the muster, until the wanted number is reached (groups are never split, so 80 may become up to 87). With too few, the planner reports how many bots could answer.
- A King without a group gets one formed around him from the free level-50 bots closest to him (usual roles when possible).
- A taken group is not disbanded: it keeps its members and leader, leaves its PvE task, patrol or siege and gets a fresh RvR task held by the raid. While held it has no task deadline and no RvR minimum size, and forced PvE expeditions cannot take its bots; it leaves the raid only if it falls apart. On release it goes back to an ordinary RvR tour with a fresh task, still not disbanded.
- Nothing calls the recruitment yet: the relic raid arrives in a later step.
- RvR impact: none yet.

**Raid core: one raid at a time on the server, waits and settings** (owner 2026-12-07)
- New raid slot (`RaidSlot`): only one raid can run on the whole server. A start is refused, with the reason, while another raid or a PvE expedition runs or during the wait after the last raid: 30 minutes after a success, 10 after a failure.
- New server settings in `autonomous_rvr` for the relic raid: attackers 80, defenders 32, third realm 0, opening muster 20 minutes with extensions 10,10,5, regroup at the relic keep 10, home muster 20, siege 120, outbound march 60, waits 30/10.
- A PvE expedition is refused while a relic raid runs. Nothing uses the slot yet: the relic raid arrives in a later step.
- RvR impact: none yet.

**Relic keep doors: door 2 always open, Myrddin gate blocks the bots, relic keeps never change realm** (owner 2026-12-07)
- Door 2 of the six relic keeps (about 400 units behind the gate) is always open for everyone and cannot be attacked. The navmesh has no door polygon there, so the bots walked through it closed while players met it shut; the siege order now goes gate 1, then door 10 or 11.
- Relic keep doors register their navmesh door polygons in a 96-unit box instead of 64 (every other door keeps 64). Castle Myrddin's gate has six door polygons, two of them 64-96 units from the door point, so the closed gate did not stop the bots; checked on all six relic keeps.
- A relic keep reset (a lord kill, which relic keeps do not have, or the GM `/keep reset`) keeps its original realm and its level 10; doors and components are still repaired.
- RvR impact: relic keeps only. Door 2 becomes an open passage for attackers and defenders; Castle Myrddin's closed gate now stops enemy bots until it is broken; a relic keep can no longer change hands through a reset.

**Dead relic code removed** (owner 2026-12-07)
- Removed code that never runs: the `relics/` folder (`DOL.GS.Relics`: Relic, RelicGate, RelicMgr, RelicPad, RelicPillar), the old relic-wall gates `GameRelicDoor` and their manager `RelicGateMgr` (never created), the `GameRelicDoor` checks in the ram, the trebuchet and the summoned ram, and the never-read `SelectedRelics` set of the RvR event layer.
- The relic carrier handling of today's relic-keep sieges stays until the relic raid replaces it.
- RvR impact: none; the removed code was unreachable and rams and trebuchets still target keep doors as before.

**Relic keep gates as hard as a level-5 keep door** (owner 2026-12-07)
- The server property `relic_doors_health` defaults to 33333 instead of 180000. Relic keeps are level 10, so every hit on their gates is halved; 33333 at -50% needs the same raw damage (66,667) as a level-5 keep door with 50000 health at -25%. Before, a relic gate was about 5.4 times harder.
- An existing database keeps its stored value: `tools/claude-version/set_relic_door_health.py` sets 33333 (server stopped; backup in `runtime/backups`; `rollback` restores 180000). A gate's current health is rescaled with its maximum, so an intact gate stays intact.
- First step of the relic raid plan (raid core shared by all raids).
- RvR impact: relic keep gates break faster for every attacker (players, forced relic-keep sieges); nothing else changes.

**Legendary Afanc lake throw chooses among the player-led party** (owner 2026-12-07)
- The Legendary Afanc now rebuilds the throw candidates every cycle: non-GM players and every bot in a player-led group (temporary companions, persistent bots and autonomous gamebots grouped with the player) within 2,500 units. It picks one at random.
- Only a player is displaced: a chosen bot makes the turn be skipped, with no fallback to the player and no falling damage. The next throw can still be scheduled. Pets and ungrouped autonomous gamebots are not candidates.
- RvR impact: none; this is a PvE encounter only.

**Non-tank companions never use taunt styles** (owner 2026-12-07)
- A temporary companion whose class is not a tank no longer selects a melee style whose proc is StyleTaunt (the taunt styles a tank uses deliberately), including a taunt style already queued. It falls back to its best non-taunt style or a normal swing.
- Tanks keep their deliberate taunt. Autonomous gamebots (including RvR groups) and persistent player-led bots are unchanged. Temporary companions in RvR also follow the new rule.
- RvR impact: temporary player-led companions only; autonomous RvR bots are untouched. Combat, statistics and realm points are otherwise unchanged.

**Legendary Afanc melee reach widened** (owner 2026-12-07)
- The Legendary Afanc's body reach is now 300 units (from 200): a player's melee reach against it becomes 500, and companions stop at 300 from its center instead of inside the model. Its own attack reach, damage and bow/spell ranges are unchanged.
- Its lake throw still moves only the player, never the companions or pets, which stay at the fight; the player still takes the falling damage.
- RvR impact: none; this is a PvE encounter only.

**Six more Catacombs armor sets for the Bounty Reskin Master and companions** (owner 2026-12-06)
- The Bounty Reskin Master offers six more armor looks (Royal Guard Plate, Chain and Cloth; Royal Studded Leather; Royal Reinforced Leather; Royal Scale Armor), visible on Catacombs figure models.
- Companions show the set of their armor material.
- RvR impact: none; presentation only. Combat, statistics and realm points are unchanged.

**Bard companions and bots keep endurance regeneration** (owner 2026-12-06)
- While the owner moves out of combat, a temporary Bard companion alternates its speed song with its endurance regeneration song instead of keeping speed alone. A stationary Bard companion, Minstrel and Skald companions and autonomous gamebots keep the old travel rule.
- In combat, a Bard in a group (companion or autonomous gamebot) now keeps the endurance regeneration song for the whole fight, even when a monster is in melee reach; it holds its instrument and fights with its spells. Solo Bards, Minstrels and Skalds are unchanged.
- RvR impact: only the Bard's songs change; combat, statistics and realm points are unaffected.

**Battleground level cap on arrival follows the bracket** (owner 2026-12-06)
- On entering a battleground, a player is sent to the bind point only when above the battleground's level bracket, the same rule the teleporters and the bots use. The old check used the keeps' BaseLevel: Dun Orseo's 39 sent every level 40-49 player out of Cathal Valley (levels 36-49) right after loading.
- The other battlegrounds now cap at their bracket too (Abermenai 19, Thidranki 24, Murdaigean 29, Caledonia 35 instead of 21, 26, 31 and 46). Players below a bracket, game masters and the other RvR regions are unchanged.
- RvR impact: only who may stay in a battleground after arriving changes; level 40-49 players can now fight in Cathal Valley. Combat, statistics and realm points are unchanged.

**Companions wear the Bounty Reskin armor looks** (owner 2026-12-06)
- A temporary companion (`/spawn` and `/raid` helpers) shows the Bounty Reskin set of its material on torso, arms, hands, legs and feet: Plate takes the Silver Armor, Chain, Reinforced and Scale take the Royal Chain, Leather and Studded take the Royal Leather, and Cloth takes the Regal Mage Cloth. The realm tiara (Albion 1290, Midgard 1291, Hibernia 1292) replaces the helmet unless the Yule hat is on, a cloth caster's wizard hat applies, or a healer's cloak hood is up.
- These pieces and the tiara send no colour or emblem. The rule is presentation only: the worn items, their statistics and the inventory are unchanged. Player characters, autonomous gamebots, the King's royal set and reskin previews are untouched. RvR impact: none.

**Reskin helmet previews keep their own look under Yule helmets** (owner 2026-12-06)
- The reflection used by the reskin masters is exempt from the Yule helmet presentation: previewing a helmet look shows that look, not the realm Yule hat, and keeps the item's colour. Other bots, companions and NPCs are unchanged.
- RvR impact: none; presentation only.

**Legendary Afanc melee reach and lake teleport** (owner 2026-12-06)
- The Legendary Afanc now has a conservative 200-unit body reach: players and companions can hit it at the edge of the model instead of standing inside it. Bow and spell ranges are unchanged.
- Its lake teleport is now a hostile encounter displacement, like the dragon throws: companions and pets stay at the fight instead of being moved into the lake and stuck there. The player still takes the falling damage.
- RvR impact: none; this is a PvE encounter only. Combat against the Afanc, its damage and the falling damage are otherwise unchanged.

**Keep roam points on the floor beyond the gate** (owner 2026-12-06)
- A keep roam point now comes from the navmesh floor at the established distance beyond the outer gate, even when the keep stands on a hill, and only when that floor reaches the gate. At Dun Bolg the third realm received a point in the air: the groups did not start and their leaders were released one after another.
- The chosen floor must have a local exit, stay outside the gate, and have a complete default-filter route from a floor 200-400 units outside the gate on the same line. If the gate line has no such floor, the third realm tries eight directions with the same checks; otherwise it gets no plan. The raw gate-height fallback is gone.
- Other keep destinations that already snap to a floor and prove a route (siege approaches, rally posts, regroup points, keep resolution) are unchanged.
- RvR impact: only the height and connectivity of the roam point change, and points not connected to the gate are discarded. Combat, statistics and realm points are unchanged.

**Autonomous bot realm point rate in the dashboards** (owner 2026-12-06)
- The Options tab of the desktop dashboard shows AUTONOMOUS BOT RP (3L0+) (server property `rates/bot_rr3_rp_rate`, default 0.25, range 0 to 1). It is saved with the server stopped and used at the next start.
- The web dashboard's Options page shows the same value, and the options API accepts it when saving. Players, companions and bots below 3L0 are unaffected.

**Realm ruler zones and clickable population bands** (owner 2026-12-06)
- The REALM RULERS box on both dashboards shows the zone where each High King and King is.
- In ACTIVE POPULATION, clicking a band row filters the roster to that band and the selected realm; the TOTAL row clears the band filter. The summary counts stay for the whole realm.
- RvR impact: none; display and filtering only.

**Realm crowns on the minimap and realm map** (owner 2026-12-06)
- On a patched client the King shows a silver crown and the High King a gold crown on the minimap and realm map, for all three realms and always in the viewer's zone. Crowns ignore `bot_map_allied` and `bot_map_enemy`; the viewer never gets their own High King crown. A King's normal dot is replaced, not doubled. The client patch is required; unpatched clients show the usual yellow dot.
- RvR rule: this shows the position of enemy rulers in the viewer's zone even with enemy bot dots disabled. It is extra map information only; combat, statistics and realm points are unchanged.

**A solo RvR bot stays seated while it recovers** (owner 2026-12-06)
- The generic recovery wake stood a solo RvR bot up every AI turn; the next turn sat it down again and restarted the regeneration timers before they could tick. The solo RvR rest now has its own wake exemption while the bot is still in its realm, alone, stationary and out of combat; enemies, aggro, real casts and movement still wake it. The dungeon arrival hold, the only other post-wake recovery without an exemption, now uses the current-camp exemption.
- RvR rule: only the resting regeneration of solo RvR bots out of combat changes; combat, statistics and realm points are unaffected.

**Realm crowns: a High King for players and a King for autonomous bots** (owner 2026-12-06)
- A normal player who enters a realm with a vacant High King throne becomes its High King; a later login does not displace the current one. A linkdead player keeps the crown while the linkdead timer runs, so a reconnect keeps it; logout, quit, character change or the end of the linkdead timeout elects the best online normal player of the realm by level, realm points and name. If none remain the throne is vacant. GM/admin accounts and bots are excluded.
- Once the login ramp has finished, each realm's autonomous bots elect a King by the same ranking. The King is re-ranked when its objective, assignment or phase changes, and a successor is appointed when the outgoing King leaves the world; death does not remove it. Before the ramp the throne is vacant; an empty realm stays vacant and the reason is logged once.
- Presence is judged by the game session: the reigning High King is checked against his own client, so a region change or the WorldEnter phase of the loading screen does not change the crown; a bot counts while it remains in the autonomous registry. RvR impact: none.
- The King wears the Royal gold crown and armor; when his realm has a High King, the set becomes silver. Only the model written in the packet changes, as for the cloaks, and the original colours are kept: his items, statistics and database are unchanged. Empty slots are not filled. RvR impact: none.
- Equipment packets read the crowns from an immutable snapshot published on every change, without taking the tracker lock. RvR impact: none; this is performance only and changes no appearance, appointment, combat, statistics or realm points.
- Crowns are memory-only and reset at every restart; they are not saved in the database. The WANTED tab shows a **REALM RULERS** box on the desktop and web dashboards, with one row per realm (High King | King) and **Vacant** for an empty office; snapshots from older servers without the field also show Vacant. New logs: `REALM_HIGH_KING_CROWNED`, `REALM_HIGH_KING_VACANT`, `REALM_KING_APPOINTED`, `REALM_KING_VACANT`.
- RvR impact: none. The crowns are titles only; they do not change combat, statistics, realm points or AI behavior.

**A bot keep siege rolls its defenders** (owner 2026-12-06)
- The fixed defender cap is replaced by a per-siege roll: 75% 16 (two groups), 22% 24 (three), 3% 32 (four). The roll happens once when the assault opens and is stored on the event, so every recruitment path uses the same cap for that siege. The third realm stays at 8 and the attackers at 40; player-started defense helpers and relic defenders are unchanged. `RVR_KEEP_DEFENDER_CAP` records the roll.
- RvR rule: only the size of a bot keep siege's defender force changes; combat, statistics and realm points are unaffected.

**Attackers on the flanks of a keep walk round to the gate front again** (owner 2026-12-06)
- At Caer Boldiam about ten Midgard attackers stood still for minutes 700-1800 units from their siege spots in front of the closed gate, with a valid route (`RVR_KEEP_TRAVEL_STALL` with `moving=False`; the stall back-off then released their siege jobs for "no progress toward an engine"). The closed-gate rule of `19544cc3` measures the side of a plane through the gate: beside a protruding gatehouse the ground outside the walls lies on its inner side, so the walk from either flank to the gate front read as a move out through the gate. The rule also judged the straight line to the final destination, not the route, which goes round outside.
- A move is now refused only when it crosses a closed gate's plane inward, the jamb bypass of a gate under a ram that the 640-unit match was made for; that match is unchanged. Line of sight is still blocked both ways. The rule judges the path (the bot's door-aware view) and each leg the mover walks, no longer the line to the final destination. A bot really inside that walks out past a closed gate is not stopped by the plane, but a closed door polygon on its path still is. Known limit: where the navmesh path misses the gate polygon (the jamb case), a bot really inside the keep (an attacker in through a broken postern, a pet, a third-realm bot) can leave past the closed gate; a defender passes its own door anyway. Closing it needs a real inside-the-keep test (door-free reach of the courtyard on the navmesh) in place of the plane side; it is not done. Tests in `UT_AutonomousBattlegroundDoors`.
- RvR rule: only the movement of attackers outside a closed keep gate changes; no closed door can be crossed inward, and combat, statistics and realm points are unaffected.

**A siege operator is not chosen as the successor of a fallen RvR leader** (owner 2026-12-06)
- The RvR succession (`ChooseRvrSuccessor`, for a death and for a stranded release) took the living member nearest to the death point, which at the wall is the siege operator; a leader leaves its engine ("group leader cannot operate a siege engine"). On Dun nGed (`rvr-keep-103`) the door stood at 16% when the leader of `midgard-06f74b-321` fell at 05:28: the role went to Finnununsten and then to Freidis, both left their engines, nobody hit the door again and the siege was declared defended 16 minutes later. A comrade who works no engine is now preferred; an operator takes the role only when nobody else qualifies, as in `ChooseLeader`.
- RvR rule: only who inherits the leader role changes, with no effect on combat, statistics or realm points.

**An RvR pocket escape is a release, and a cut-off regroup point moves** (owner 2026-12-06)
- The last step of the terminal route recovery (`AUTONOMOUS_ROUTE_POCKET_ESCAPE`) no longer moves an RvR bot to a rally point as a plain move: it is released as a casualty (`as=release`), with the succession of a fallen leader first (the same recovery as `RVR_STRANDED_RELEASED`). Ferginorron, leader of `hibernia-06f74b-370`, was thrown to Druim Ligen as a plain move while the regroup point stayed in Breifine; from the keep he cycled on the 207/211 border (`AUTONOMOUS_ZONE_SEAM_CYCLE`) and was thrown back, for 45 minutes. A released leader waiting at its keep moves the regroup there (`RVR_REGROUP_AT_BORDER_KEEP`).
- An RvR regroup point standing on a patch of mesh cut off from the ground around it (slot failure "no ground between the center and the slot") is moved to the nearest floor on main ground where every slot can be built, else to the gate of the realm's border keep (`RVR_RENDEZVOUS_CUT_OFF`). The `hibernia-06f74b-370` point at 396692,373628 stayed on such a patch for 1 h 45: nobody could walk there, members were teleported onto it among the enemy.
- The release clears the seam quarantine of the zone it left, as the plain escape does. The search for a replacement point tries at most four floors (each may build the slots of the whole party) before the border keep.
- RvR rule: only the recovery of a stranded bot and the place of a regroup point change, with no effect on combat, statistics or realm points.

**A stranded bot is released as a casualty, and a stranded leader hands the role on** (owner 2026-12-06)
- A bot that failed to plan its keep route three times in a row from the same spot (within 800 units of where the series began, so the floor steps between failures do not reset it; a search stopped by its work limit is not counted) is now released as a casualty would be: same release point (the border keep of that frontier, a siege force's muster...) and same waiting state. Maela, leader of `hibernia-06f74b-293`, retried `rvr-roam-103` from one spot west of Dun nGed for good (`No connected exterior route`, `queries=2`); Deirininrin did so 58 times in two hours on 2026-12-03. After the first and the second failure, keep travel steps onto floor within 300 and then 768 units; the release comes only after both steps have failed. New marker `RVR_STRANDED_RELEASED`.
- If the stranded bot leads its RvR party, the succession of a fallen leader runs once the bot has been moved (a failed move changes nothing): the spot counts as its death point, and the role goes to a living comrade in that region, not waiting at a keep, nearest to it. With nobody to succeed, the bot keeps the role and the regroup moves to its keep (`RVR_REGROUP_AT_BORDER_KEEP`), as for a leader that fell last.
- The watchdog's off-mesh return (`RVR_OFF_MESH_RETURNED`) uses the same recovery. It used to keep a leader as leader at the keep, far from its party, and did nothing for event and siege forces.
- Nothing of a real death happens: the bot is not killed, nobody is credited, no realm points, no death count, no corpse; health, mana and endurance are unchanged. RvR rule: only the recovery of a stranded bot changes, with no effect on combat, statistics or realm points.

**Frontier siege hold and inner-door ram placement** (owner 2026-12-05)
- At Caer Benowyc the ordinary 600/300 march hold stopped and restarted the attacking groups in front of the keep while the rams worked (`waiting farthest=732`, `going on farthest=101`, `waiting farthest=887` in one minute). From 3,500 units of an enemy assault keep the keep-approach post now owns the halt; the march hold is skipped, so the group walks to its post and waits there for the stragglers. PvE, battlegrounds and own-keep defenses keep the old hold. The pure rule and its cases are in `UT_AutonomousGroupTravelPolicy`.
- The 640-unit frontier door match is now scoped to the outer main gate (door number 1). Caer Benowyc's courtyard ramp legally passes about 220 units from the closed second door; the wide match treated that ramp as a through-door crossing and rejected all 35 ram spots (`unconnected=35`). Inner doors keep the 128-unit door-polygon match, battlegrounds keep 256. Tests in `UT_AutonomousBattlegroundDoors`.

**Frontier keep door rule follows the objective keep** (owner 2026-12-04)
- `19544cc3` applied the frontier closed-door rule to every door polygon in the region from the moment a force was committed. An army mustering at its own portal keep therefore could not path through the generic gate, and failed the rally with zero attackers at the target (Castle Sauvage, 2026-12-03/04). The rule now resolves the `rvr-keep-<id>` target keep and uses only that keep's doors; a Door/BlockingDoor polygon with no keep door is left to the shared route unless it is within 3,500 units of the objective. The target gate, postern, wall and recovery-teleport protections remain; battleground and PvE behavior is unchanged. Tests in `UT_AutonomousBattlegroundDoors`.

**Frontier keep assaults respect closed doors** (owner 2026-12-03)
- A bot whose objective is a frontier keep now uses the same closed-door rule as a battleground: pathfinding, a direct walk or follow, attack line of sight and recovery teleports cannot cross a closed enemy gate or postern. The frontier gate uses a wider (640-unit) door match so the side/jamb of a gate being hit by a ram can no longer be crossed while the gate is closed; the battleground keeps its 256-unit match. A closed postern is no longer treated as a broken door by the keep-approach planner. Ordinary frontier patrols and travel keep the shared routes. Tests in `UT_AutonomousBattlegroundDoors`.

**Resting recovery accelerates after the first three ticks** (owner 2026-12-03)
- Every resting actor now takes the first three 7.5% steps at 3-second intervals (3, 6 and 9 seconds), then the remaining steps at 1-second intervals; the amount stays 7.5% of the maximum and native buffs or items do not increase it. The per-resource count resets when the actor stands or enters rest again. A bot at 20% health reaches full in about 17 seconds instead of about 33. The schedule is shared by seated players, resting companions and autonomous bots; tests are in `UT_SittingHealthRegeneration` and `UT_BotSpellPower`.

**Seated autonomous bots use the three-second recovery tick** (owner 2026-12-03)
- A bot drawn seated by the autonomous recovery window (idle, out of combat, with a health/mana/endurance deficit) still regenerated on the native six-second timer because the fast rule was tied only to the explicit recovery lock. The fast rule now follows the same `IsEnhancedResting` state as the seated visual, and the brain re-arms the three timers at 3 seconds when that window opens. Standing, moving, casting, combat, real players and ordinary NPCs are unchanged. This fixes the slow recovery seen in group `hibernia-dfbc54-097` (Caoese: health 88% to 89% in nine seconds while seated). Tests in `UT_BotSpellPower`.

**Necromancer servants count only a real fight** (owner 2026-12-03)
- A servant that kept a living target — often itself after a self-buff — made `BotBrain.HasAggro` true while the bot was idle, so the autonomous controller returned before movement, recovery and group follow. The servant now counts only when it is in combat, attacking, or targeting a living hostile in its own region; self, owner, friendly and other-region targets are not a fight. This unblocks the Necromancer Edoward and the Albion group `albion-dfbc54-074`. The pure rule and its cases are in `UT_BotPetState`.

**Joining an autonomous group resets the solo task** (owner 2026-12-03)
- When an autonomous bot enters an RvR or PvE group, it now forgets its solo task before the group pulse chooses the new one: RvR destination, ambush pause, solo camp, route, porter and recovery state are cleared, and a hidden stealth class is taken out of stealth. The group's task is authoritative. States that belong to the group or the character (dead/released, waiting at the frontier keep, relic duty, duel, combat, resources and inventory) are kept. This fixes the Nightshade that kept its solo Odin's Gate ambush destination and stealth speed in the Hadrian group. The guard and the pure group-stealth rule are in `UT_GroupJoinReset` and `UT_GroupStealth`.

**Solo RvR bots recover while they wait** (owner 2026-12-03)
- A solo RvR bot waiting for an ambush point or the next frontier review used to stay in the autonomous recovery window without the recovery lock: it was drawn seated but received only the native slow health regeneration. It now enters the real recovery rest when it is stationary, out of combat and below the rest thresholds, and keeps it until every used pool is full; enemies, casts and movement wake it. The Shadowblade health-only cases are in `UT_BotResting`.

**Chunked JSON bodies in the web actions** (owner 2026-12-03)
- The web service reads a JSON request body even when it arrives chunked without `Content-Length`, as `HttpClient.PostAsJsonAsync` sends it. Before, the client window's ENTER AS GM request was refused with "Send the account and the GM flag."; the body is now read and the account/offline checks run. Tests in `UT_WebBody`.

**ENTER AS GM in the client window** (owner 2026-12-03)
- The client-only window has an ENTER AS GM box. It calls the server dashboard's web service (`GET`/`POST /api/v1/gm-access`) before launching; the dashboard changes `Account.PrivLevel` (2 on, 1 off) for the one account named by "GM ACCOUNT (CLIENT)" in its Options (empty means the server's own account), and only while that account is offline. The server may stay running; the account row is read again at the login. The client still has no service, key or database and sends only its account and the flag, never the password. When the client changes the server account, the dashboard's own Make Me a GM option is kept in step. The route is not one of the key-protected admin actions: it can change only that one account and needs the web actions switch on. The dashboard tests cover the account limit and a temporary database; the played database is not touched.

**Resting bots seated on patched clients** (owner 2026-12-02)
- A resting GameBot can be drawn seated on clients with the sit patch. The server sets bit 0x80 of the health byte in ObjectUpdate (0xA1); the low seven bits remain the normal 0..100 health value and NPC create (0xDA) is untouched. The bot stands immediately before movement, follow/path, attack, cast, mount, teleport, death or despawn. The switch `bot_client_sit_visual` is enabled by default for this server and must be turned off if a client without the patch connects. A bot sits only while it has health or power to recover; endurance is deliberately excluded so walking and sprinting do not trigger a sit at every stop. At full health and power it stays standing, including during waiting and regrouping. A bot with a target, aggro or in combat never sits, in duels, PvE and RvR alike. A duelling bot or a companion whose owner is duelling stands for the whole duel, including between attacks. The pose is refreshed when a client first sees a bot and forced to standing at duel start, so a client that missed an earlier stand update cannot keep a stale seated pose. After a duel defeat a player-led companion returns to FOLLOW, restoring its normal rest and seated pose; challenging a bot no longer throws on its dummy client. `/checkbot` now shows the real client seated flag. Recovery timing now follows the unified rest rule below; `GameLiving.IsSitting` is unchanged.

**Unified resting recovery** (owner 2026-12-03)
- Resting/sitting out of combat uses one fixed tick for players, companions and autonomous bots: every 3 seconds, 7.5% of maximum health, power and endurance, with the first tick after 3 seconds. Native buffs, items and regeneration properties do not increase it; disease and bleed still stop health recovery. Standing keeps the player's 6-second timing, combat keeps 14 seconds (10 seconds if seated in combat), and endurance keeps its 1-second standing/combat timing. The old bot-only 1-second/10% fast rest and the player-only 10% seated health tick are gone. The cadence was later ramped: the first three ticks remain 3 seconds apart, then the rest are 1 second apart (owner 2026-12-03).

**Pets do not hold a bot or its group** (owner 2026-12-02)
- A pet's optional fight no longer makes its bot or party "in combat": the bot keeps its route, regroup and group decisions, and a pet that keeps an unreachable target while the owner is idle is disengaged and follows again. The necromancer's servant is the exception, because it is the necromancer's body.

**Duels with the bots** (owner 2026-12-02)
- `/duel challenge` now works on a targeted `GameBot`: a companion accepts for its owner, an autonomous bot only while idle and solo. No bot accepts in RvR, battlegrounds or sieges. The duel is the existing one (no realm points, experience or loot, no realm timer), the bot fights only its partner, and a defeated bot lies for 16.5 seconds and is restored where it fell instead of releasing.
- Pets fight in the duel: a bot no longer releases its pet at the start, and the duel resolves each pet to the bot that controls it, so a companion's pet fights the player instead of being mistaken for the player's own pet. Pets are disengaged when the duel ends.
- A player may duel their own companion when the group holds exactly the player and that companion; every other group, and every autonomous bot group, still refuses.
- Duel messages and the player's duel state work again for real players: `GamePlayer` is handled explicitly, because only `GameBot` implements `IGamePlayer`; `IsDuelPartner` now resolves a pet to the side that controls it, so a companion's pet does not stop the duel when it hits the player.

**The dashboard client has its own version** (owner 2026-12-02)
- The client-only program (`OfflineDaoc.Dashboard.Client`) is now a separate versioning and install component: its own `VERSION.CLIENT` counter, `-Components client` for a client-only install and `-Components all` for server, dashboard and client together. A dashboard install no longer replaces it. The web dashboard's update manifest already reads the product version of the client's own DLL, so the client compares itself with its own version; the client window shows its version beside the dashboard and server versions, and the desktop dashboard shows the client-only version too.

## 0.1 (not released yet)

**Line of sight and closed keep doors** (owner 2026-12-02)
- The keep lord's door-based immunity (`ShieldedFromBots`) is gone, together with the special ignores in the bot brains. A bot, pet or mob now needs a server-side line of sight for a harmful spell or a ranged attack, against a player or anything else: a wall or a closed door refuses the shot. Players keep the client line-of-sight check. A closed, standing door blocks sight for every bot, pet and mob, whatever the realm or region (`DoorBlocksSight`); an open or destroyed door passes. The shared `CombatLineOfSight` is used by `BotLineOfSight`, `SpellHandler` and `NpcAttackAction`; NPC ranged attacks check the line on every shot, not only when the target changes.
- A lord in the courtyard now takes damage normally once the attackers are in line, instead of staying at 100% behind an upper door that the bots cannot reach.

**Battleground lords in the courtyard** (owner 2026-12-02)
- The four central battleground lords and the guards on their floor (two at Caer Caledon, four at Dun Murdaigean, three at Thidranki Faste and four at Dun Abermenai) move from the upper floor to the courtyard: the lord at the keep centre, the guards on a 220-unit ring around him, all at courtyard floor height. These are `Mob` rows, not `KeepPosition`; frontier keeps and players are untouched.
- `tools/claude-version/move_bg_keep_lord_and_guards.py` applies the change with a consistent SQLite backup and a `rollback` command; it refuses to run while CoreServer is up unless `--dry-run` is used, and checks that no other guard is within 100 units of the new spots. It also restores the unused `KeepPosition` rows changed by the first attempt.
- A new `BG_KEEP_COURTYARD` log gives the centre, the lord's position and distance to the centre, the guards on his floor with their positions and distances, and any other guard within 300 units. `BG_KEEP_STATUS` gains `lordToCenter`, and `BG_KEEP_COURTYARD_OFF_CENTER` / `BG_KEEP_COURTYARD_OVERLAP` warnings name a misplaced lord or a guard within 100 units.

**Frontier bot rams** (owner 2026-12-02)
- Bot-operated siege rams in the frontier now fight with four crew places: 600 damage every 14,667 ms instead of 1,400 every 8,000 ms. Player rams and battleground bot rams keep the full twelve places.

**Active Population on a phone** (owner 2026-12-02)
- The web dashboard's phone menu now includes ACTIVE POPULATION as its first entry. On a phone the tab shows only the realm filter and the first table, the roster by Bot Goals band and active goal; the search, the roster list and the paging stay on the desktop, where the tab is unchanged.

**Companion healers and combat mode** (owner 2026-11-29)
- Drawing the sword in combat mode without a target used to count as fighting, so the healer companions held their position with no enemy around. `CompanionHealerCombatHold` now counts `IsAttacking` only when it is aimed at a living hostile target; a real combat action still counts through `InCombatInLast`, and a fighting pet keeps its own check.

**Quiet-party top-up in shared support** (owner 2026-11-29)
- A support healer's quiet-party top-up (members below 99%) was discarded by the shared heal reservation, which only considered targets below 80%; in a frontier event every group has shared support, so the healer stood still with full power and never cast. The reservation now uses the 99% threshold for a top-up and keeps the 80% combat triage unchanged.
- The top-up also runs while the healer stands at its station in the aggro state when nobody in the party fights, not only in the idle state and the waiting-party hold.
- Companions: a healer standing in the follow state with a quiet player-led party tops up too, temporary companions and bots invited into the player's group alike; a companion that is resting to recover is left alone.
- The top-up reservation also includes the healer's own group members, so a player in a shared-support warband is not excluded by the bots-only roster.
- Each top-up cast is logged as `AUTONOMOUS_PARTY_TOP_UP`.

**A percentage for each battleground** (owner 2026-11-24)
- Bot Goals Setting now has one row per level band: 1–14, 15–19 (Abermenai), 20–24 (Thidranki), 25–29 (Murdaigean), 30–35 (Caledonia), 36–49, level 50. Every row keeps its own Solo PvE / Group PvE / RvR / Battlegrounds percentages and must total 100, so each battleground's share is independent (before, one "Battlegrounds %" covered all four). Levels 1–14 cannot do RvR or battlegrounds, levels 15–19 cannot do RvR, and levels 36–49 and 50 cannot do battlegrounds.
- `bot-goals.json` becomes version 2. A version 1 file still loads: 1–19 becomes 1–14 and 15–19, 20–49 becomes the four rows 20–24, 25–29, 30–35 and 36–49 with the same values, and a battleground share in a band with no bracket is spread over its PvE goals as before. An old server build cannot read a version 2 file.
- The population allocator works per goal band (one bucket per row instead of 1–19 / 20–49 / 50), so a battleground percentage set for one bracket cannot send a bot of another bracket there.
- Desktop and web dashboards show and save the seven rows. The dashboard tests pass; the server code is not compiled or tested yet (it needs the server stopped).

**Dashboard tests moved out of the server's** (owner 2026-11-24)
- The tests of the dashboard's own code (`UT_DashboardWeb`, `UT_DashboardWebActions`, `UT_DashboardSorting`, `UT_DashboardMaps`, `UT_ClassSkills`, `UT_BotCharacterGenerator`, `UT_ClientPackage`, `UT_ClientUpdate`) are now the project `source/tools/OfflineDaoc.Dashboard.Tests`, which builds nothing of the server. A dashboard install runs them first (before closing anything) and needs no stopped server; a server install no longer builds or runs them. `-Detect` ignores that project and the server's `Tests` folder. Not compiled or run yet in the new place.

**Dashboard detached from the server** (owner 2026-11-24)
- The dashboard can be closed and reopened with the server running. The server is no longer a child with the dashboard's pipes: it is started without redirected input or output, writes its own console to `runtime\logs\server-console.log` (a bounded rolling file, `ConsoleFileLog`; the dashboard tells it where with `OFFLINEDAOC_CONSOLE_LOG`), and listens on a local named pipe (`ServerControlChannel`, same Windows user only, named after its folder) where `exit` starts the normal shutdown and `ping` answers `pong`. Any dashboard stops the server through that pipe; a server that does not answer (a build from before the pipe, or one still loading) is force-closed only after the usual confirmation. Closing the dashboard with the server running is no longer refused and asks nothing; `install.ps1` therefore stops the server only when the server is installed, and a dashboard-only install replaces the dashboard and leaves the running server alone. A reopened dashboard follows a server that is still loading. The web action keeps its `not-started-here` code, now meaning "no control pipe". Server console input still works for a server run by hand.
- Not tried yet with a real close and reopen. The first start after this installation needs the server stopped with the old dashboard (it has no pipe).

**Client-only self-update** (owner 2026-11-24)
- The client-only program on a computer that only plays updates itself from the server: at start it reads `GET /api/v1/client-manifest` (files, sizes, SHA-256 and the product version), downloads only the files that differ with `GET /api/v1/client-file?path=…`, checks every hash, backs up what it replaces and hands over to a script (`cmd`, `robocopy`, PowerShell) that copies the files after the program exits, puts the backup back if the copy fails, and restarts the program. A server that does not answer never blocks the start; failures go to `dashboard-update\update.log`. `--no-update` skips the check. The UPDATE button of the client window does the same on demand and checks the hash of every file whatever the version (so a deleted or damaged file is brought back); it says if everything matches. Code in `Shared\ClientUpdate.cs`, `ClientUpdater.cs`, tests in `UT_ClientUpdate`; not yet tried on a second PC.
- `install.ps1` runs only the server tests the changed files can affect (types declared by the changed `.cs` files, matched by name against `Tests/UnitTests`), and all of them with `-AllTests` or when the mapping cannot be trusted (project/props/resource change, foundation project, deleted file, many files, unknown installed build); `-Detect` prints the choice.
- `install.ps1 -Detect` counts `VERSION.SERVER` only for the server and `VERSION.DASHBOARD` only for the dashboard, and no longer reports "commit not in this history" when the installed build is `HEAD`.

**Versions and build information** (owner 2026-11-23)
- The server and dashboard versions are the `0.1` base plus independent build counters (`VERSION.SERVER`, `VERSION.DASHBOARD`); each installation bumps the installed component's counter. The desktop and web dashboards show the dashboard build and the server build (version, commit and build time); the server writes `server-build.json` at start-up. Closing a version creates the `v<base>` tag and resets both counters.
- `tools/dev-workflow/install.ps1` performs a whole installation in one command: bump and commit the version, stop, build and test, copy with hash checks, reopen/start and push. `-Detect` reports which components changed since the installed builds; a failed build keeps the bumped number.

**Player-led support** (owner 2026-11-23)
- In a player-led group every human player is top priority for a companion or an invited persistent bot: heals, cures, resurrection and tank protection no longer put the creator/inviter first. Between players the one with less health (or the closer corpse or attacker) is chosen. Autonomous RvR groups are unchanged.

**Parthanan farm controller compatibility** (owner 2026-11-23)
- The three Hibernia database rows that reference `DOL.GS.ParthananFarmController` now load an inert compatibility controller and brain. The startup error is gone, but the Parthanan farm event stays disabled and the parthanan remain normal PvE mobs.

**Orphan unique items** (owner 2026-11-23)
- At every start, before the world and the bots load, `ItemUnique` rows that no `Inventory` row references are deleted. A full database backup is kept from before the first cleanup; there is no archive table. The deletion and the resulting counts are logged.

**RvR groups** (owner 2026-11-23)
- A group forms at once with eight members; with only seven it waits forty-five minutes for an eighth and then forms with seven. Six or fewer never form, and a group that falls below seven is dissolved. The five-minute delay after the server start remains. PvE formation is unchanged.
- Roles: one speed (maximum one), one or two healers, one controller in Albion and Hibernia (minimum one, maximum one) or one or two in Midgard (minimum one), and two to four attackers and tanks together in Albion and Hibernia (two to three in Midgard). A party that cannot meet the minima is not formed; the selection enforces the maxima. A Warrior counts once as a fighter.
- A released RvR member waiting at the frontier keep is no longer removed at the meetup deadline: it is teleported to the rendezvous, stays in the party and gets a fresh attendance window; a failed teleport is retried after thirty seconds. The state is logged (`AUTONOMOUS_GROUP_NO_SHOW_TELEPORTED`, `RVR_MEMBER_TELEPORTED_TO_RENDEZVOUS` or `RVR_MEMBER_TELEPORT_FAILED`).
- A party does not change frontier while a released comrade waits elsewhere: it may cross only to that comrade's region to fetch it, and the other crossings wait (`RVR_FRONTIER_TRANSPORT_REFUSED reason=released-member-waiting`).

**Route recovery** (owner 2026-11-23)
- A bot whose route is `PathFound` but whose first leg is blocked by a wall or a ledge now gets a bounded along-the-path nudge before the terminal relocation: 200, 400, 600, 800 and 1024 units ahead, one per minute, each followed by a fresh path from the new point. Combat, aggro, casting, a stable route and the existing intentional holds wait; the short hops and the relocation are unchanged when the nudge does not apply. `AUTONOMOUS_ROUTE_NODE_NUDGE`.

**Muster snap** (owner 2026-11-23)
- A leader is no longer put on the muster post from far away. The snap is a local recovery: it requires the leader within 2,500 units of the post, the living group within 1,500 units of the leader and everyone out of combat, and it moves the whole group, not just the leader. A far or separated group keeps travelling. This fixes the Tadelron muster: the leader was snapped from 100,809 units and seven members stayed in Mount Collory, 1/8 at the muster.

**Dashboard build label** (owner 2026-11-23)
- The desktop and web dashboards show the product version together with the short source revision and the local build date and time (`VERSION 0.1 · commit 9fe1f73 · build 23/11/2026 12:34`). The web `/capabilities` answer carries `version`, `commit` and `buildTime`.

**Class skills** (owner 2026-11-23)
- The CLASS SKILLS tab shows, under the class name, the builds of the class's level-50 bots (their saved specs, grouped, with the bot count); bots below 50 are still levelling and are not shown. The hint of a weapon style carries its name and line, endurance, growth, and bonuses to hit and defense. `GET /classes/{id}` carries `builds`.

**RvR dashboard forces** (owner 2026-11-23)
- Before a siege battle, the dashboard's PRESENT / ASSIGNED column shows the mustered count at the realm's border keep (or the count that marched while the army is on the road); after `BattleStarted` it shows the attendance at the target. The phase reads `Marching` while a muster or defense march is on the road. The same snapshot feeds the desktop and web dashboards.

**Midgard RvR** (owner 2026-11-22)
- A Midgard party of eight is two Healers (one Mending, one Augmentation), two controllers (Spiritmaster and Shaman), one tank (Thane, or Warrior), one Skald for speed and two attackers (one caster, one melee). Albion and Hibernia keep their compositions.
- Builds: the Mending Healer has Mending 45 / Augmentation 28 / Pacification 10, the Aug Healer Mending 33 / Augmentation 42 / Pacification 7; the Spiritmaster Darkness 40 / Suppression 26 / Summoning 25; the Shaman Augmentation 39 / Subterranean 37 / Mending 4. The older Spiritmaster and Shaman builds stay for the bots already saved with them; new bots take the new builds.
- The roster generator (`BotCharacterGenerator`) rolls the normal part of a Midgard roster of 280 as 70 Healers (35 Mending, 35 Augmentation), 35 Spiritmasters, 35 Shamans, 35 tanks (about 18 Thane and 17 Warrior), 35 Skalds, 35 caster attackers (about 28 Runemaster and 7 Bonedancer, the Bonedancer capped at 2%) and 35 melee attackers (about 20 Berserker and 15 Savage); the 3% stealth quota is added on top (see below). Albion and Hibernia keep their party templates and builds. Existing bots keep their class: it takes a new roster to see it.
- The builds of a new Midgard Healer are assigned in balance (Mending against Aug) instead of the `BotId` hash, which left 44 Aug and 27 Mending for 71 Healers; a saved build counts towards the balance. The one-bot rounding of the 280 roster (71 Healers and 69 attackers in Albion and Midgard) is corrected by `tools/claude-version/fix_roster_healer_offset.py`: one Cleric becomes an Armsman and one Healer a Berserker, with the level-50 gear of the new class; `restore` puts the old bots and gear back. Hibernia was exact.
- `/spawn shaman` has a single build now, so it offers no build options; the Shaman takes the Controller build.

**Roles and parties** (owner 2026-11-22)
- The Spiritmaster and the Shaman fill the control place only: `Control | Caster`, never `Attacker`, and the Shaman is no longer a healer. The Runemaster is an attacker only.
- A tank class (Paladin, Thane, Hero, Champion, Sluaghbinder) never fills a control or speed place; the Warrior remains the one tank that can also attack.
- A stealth class (Minstrel excluded) can fill at most one attacker place in a group, last, and only when no other attacker is available; a solo stealth bot is unchanged.
- The stealth classes are 3% of the realm's normal bots, created in addition to the requested batch (owner 2026-11-22): a request of 100 bots on an empty realm makes 100 normal bots and 3 stealth (103 in all). The normal party roster has no stealth class; the two stealth classes of the realm take turns. The stealth already in the realm count towards the share, and a realm at or above it gets none, so pressing +8 ten times does not multiply the quota. The party fallback for a stealth bot is unchanged.
- `Caster` and `Melee` are damage and weapon types, not places: Theurgist, Sorcerer, Enchanter and Mentalist gained `Caster`; Thane, Hero, Champion and Paladin gained `Melee`; none of them gained `Attacker`. The old Albion healer markers `Cleric` and `Friar` are now the realm-neutral `MainHealer` and `SecondHealer` (Cleric and Druid main, Friar and Warden second).

**Zone crossings** (owner 2026-11-22)
- A party crossing from one zone to the next now prefers the middle half of the shared border, at every seam of a multi-zone trip; the outer quarters remain a fallback when no central crossing is walkable.

**PvE camps** (owner 2026-11-22)
- The camp crowding count counts a PvE group's members at their leader's camp. Only the leader plans a group's camp and had it in its record, so a group of eight counted as one bot and five groups (about 37 bots) stood at one camp of 36 monsters that the count held to be quiet (a camp is crowded above half its monsters). Solo bots and the RvR groups are counted as before.

**World** (owner 2026-11-22)
- New script `tools/claude-version/true165_mob_import.py` (dry run by default, `--apply`, `--restore`) that adds from the True 1.65 database the fightable PvE monsters our world lacks (582 by the dry run, 38 of them in dungeons: no frontier zone or battleground; reachable on foot), and the ids of the 544 outside dungeons are in a third list of the camp planner (`true165_pve_spawn_ids.txt`), so that the bots use them as camps once the script is applied (the planner makes no camp in a dungeon). Nothing changes in the world until then.

**Bots' spec points** (owner 2026-11-21)
- A bot that levels one level at a time gets the half levels above 40 too, as a player does: it had 220 points fewer than a player (1,274 against 1,494 for a multiplier of 10) because the half levels were given only to a bot made at once at a high level. It applies to every class; a bot that already has its points keeps them and gets the half levels it earns from now on.

**Healer** (owner 2026-11-21)
- One build for the Healer: Mending 45, Augmentation 28 and Pacification 10 (1,493 of its 1,494 points; the group speed is 138%, the Power Regen build and the Pacification family are gone). The unused `PacHealer` and `MendHealer` build types are gone. Only new Healers get it: a bot that already has its build keeps it.

**Spiritmaster** (owner 2026-11-21)
- Two builds for the Spiritmaster: Darkness 46 and Suppression 26 with the rest in Summoning (10), or Suppression 41 and Darkness 35 with the rest in Summoning (3): of its 1,494 points, 10 or none stay unspent (they were five builds). The unused `SummSpirit` build type is gone. Only new Spiritmasters get them: a bot that already has its build keeps it.

**Runemaster** (owner 2026-11-21)
- Two builds for the Runemaster: Runecarving 47 with everything else in Suppression, or Darkness 50 with everything else in Suppression, plus a few points in the third line (Darkness 5 or Runecarving 4) so that almost no point is left unspent: of the 1,494 points of a Runemaster, 3 or 2 stay unspent (they were three builds, with the points shared among the three lines). The unused `SuppRune` build type is gone. Only new Runemasters get them: a bot that already has its build keeps it.

**Crowd control** (owner 2026-11-21)
- A bot is equal to a player for the mez: a spell with no damage that is not of the listed kinds (stun, root, nearsight, amnesia, disease, resist debuffs) wakes it only when it resists it. Before, any such spell woke it, as it does a wild monster.
- A bot is equal to a player for the length of a mez, a root, a stun and a nearsight too: its resist to the spell's damage type shortens them, as it does a player's (it did not for a bot).
- Amnesia on a bot clears the style it has queued, as it does on a player (it did not).

**Buffs** (owner 2026-11-21)
- The attack speed buffs of a realm (the Theurgist's Bolstering Gust and Storm, the Shaman's and Healer's Purity of Attack, the Druid's, Warden's and Bard's Hunter's) are cast now: the bots found no target for them and never cast them. They go to the members who swing a weapon, not to the pure casters, and not during a fight; for every bot, RvR too.
- Only the owner buffs the Animist's turrets (the shrooms), the Bonedancer's pets (commander and sub-pets) and the Theurgist's elementals: in a party nobody else picks them as the target of a shared buff (owner 2026-11-21; the owner's own buffs on them are as before).

**Web-dashboard** (owner 2026-11-21)
- New CLASS SKILLS tab (not on a phone): choose a realm, then a class, and see its spell lines with what each spell does (never its name) and the levels it is got at; the levels of a base line (no points needed) have their own background. The data is read from the server's world database (`GET /api/v1/classes`, `/classes/{id}`). The weapon lines are in too: the styles of each specialization (Slash, Crush, Thrust, Shields and the others), shown by when they can be used (anytime, after a style, after the enemy's evade, parry or block, from the back, the side or the front), never by name (no bonuses and no spell effects).

**Healers** (owner 2026-11-21)
- A Realm buff (the Sorcerer's power regeneration and the like) cast on the caster or on a member of its group reaches the whole group and its pets within range, for every caster, players and bots (RvR too); before, only a cast on the caster did, so a bot cast it once for every member. A Realm Bladeturn (the Theurgist's Skin of Sand and the like) is no longer left out of this: it protects the whole group too.
- Support healers (Cleric, Druid, Healer) of a PvE group, and companions outside the 12 frontier zones, stand 100 units (50 to 150) from the middle of the party instead of 600 (500 to 700), inside the group's cohesion radius. RvR and battleground groups keep the ring of 600.

**Dashboard and web-dashboard** (owner 2026-11-20)
- WANTED tab, dashboard and web-dashboard: a realm filter (All realms, Albion, Midgard, Hibernia) for the three lists. Each realm has its own top: the most wanted (10), the streak records (10) and the realm points (30 bots) of that realm, numbered by it, not the rows of the overall top that happen to be of that realm (owner 2026-11-20). The dashboard reads up to 30 rows of the realm points and 10 of each other list for every realm.
- WANTED tab: a third list, the 30 gamebots with most realm points (players left out), under the most wanted and the streak records. The realm points list left the FRONTIERS tab (it was the 20 players and bots with most points).
- FRONTIERS tab: the frontier keeps come first; the battleground keeps have a list of their own, and the two battleground lists (the battlegrounds, then their keeps) come last.
- REALM EVENTS tab: "Active events only" is on at first. The patrols, the relics (with the relic keeps), the dragons, the epic dungeons and the neutral raids have a list each, in this order, under the keeps; picking a row in any list shows its bots. For an active keep siege or a carried relic the OWNER column also names the attacker ("Midgard (attacked by Albion)"). A patrol with a group on it counts as an active event (it never did, so the filter would have hidden every patrol).
- REALM EVENTS tab: the forces column is only the numbers, present / assigned for each realm ("Albion 5/12 · Midgard 3/8 · Hibernia 0/0"; a raid: "5/12 · start at 200"). The coalition line, the gathering and attack window texts and the cap are gone from it; the clocks are in the PHASE LEFT column.
- Web-dashboard on a phone: the menu shows only Maps, Frontiers, Wanted, Realm events and Realm records, in this order.
- Web-dashboard on a phone: in the REALM EVENTS records, the three filters (realm, event, outcome) share one row; the search box stays below (owner 2026-11-20).

**Commands**
- /mobs: every `/whisper` a player sends while a /mobs list is open is logged as `MOBS_LINK_CLICK` (player, text, whether it is a name of the list), to find why a second player's click on a name did nothing (owner 2026-11-20). No behavior change.
- RvR party member taken back to the keep by the watchdog (it stood where no mesh exists, `RVR_OFF_MESH_RETURNED`): it now goes where a release goes and waits there for its leader, as a casualty that released (`WaitingAtFrontierKeep`); it no longer walks back to the party's rendezvous. When the leader is the one that waits, the regroup moves to the keep (`RVR_REGROUP_AT_BORDER_KEEP`, the existing rule). A bot out of a party, or one whose party is still meeting up, is put back as before (owner 2026-11-20: Caoelelse walked for 20 minutes toward a rendezvous on a ledge off the mesh).
- RvR regroup point: it is never off the mesh. The point is the leader's position; when no floor lies under it at about its height (a leader on a ledge, Breifine z 6995, whose party tried 20 minutes to reach it), it stays where it is when the mesh is within 768 units of it (the watchdog's own definition of off the mesh; a leader on a rampart or a slope is not), else it moves to the nearest main ground around it (up to 800 units), and when there is none, to the gate of the realm's border keep, as when the leader releases (`RVR_RENDEZVOUS_OFF_MESH`). A zone with no mesh is left as it was (owner 2026-11-20).
- Support healers (Cleric, Druid, Healer) in a fight, new station (owner 2026-11-20): the party's core is the members within 2,000 units of one another (was 1,200), and its middle the center of the smallest circle that holds them. The healer stands on a ring of 600 units around that middle (1,500 on the first install, then 1,000, reduced the same day by the owner), plus or minus 100 (500 to 700, measured on the ground), on the point of the ring farthest from the enemies (the distance to the nearest enemy; the enemies are its target and aggro and the targets of its group, so a companion knows where the fight begins; of the points about as far as the best, the nearest to the healer, so it crosses as little of the fight as it can); with no enemy known, on the side where it already is, and at the middle itself behind the group (opposite to where its leader and the healer itself face, the two directions added). It walks when it is outside the ring or a member is more than 2,400 units away (was: a member over 2,000, or over 1,200 from the middle), and stops as soon as it is inside. It now applies also to the companions of a player's group in a fight (they used to follow the formation); and the top-up of a quiet party (below 99%) applies to them too. For the companions of a player's group the core is anchored to the player: the members within 2,000 units of the player, not the biggest cluster (the healers stayed 2,500 to 2,700 units from the player, around the companions). When the fight is over (the state leaves Aggro) a healer drops its walk to the station and goes back to the formation (owner 2026-11-20).
- Frontier and battlegrounds: a bot picks its enemy by the sight of the battleground hunt: 4,000 units in the 120 degree arc ahead, 800 in the rest of the circle (it was a full circle of 5,000), still needing the line of sight; an enemy firing at a realm-mate near the bot is seen from anywhere in the search radius. A bot is still pulled in when it is hit and when a member of its group is attacked within 2,000 units (owner 2026-11-20).
- Midgard roster and parties (owner 2026-11-20, to balance the realms: over 8 days Albion killed 1.27 per death, Hibernia 0.97, Midgard 0.80, and the casters among the attackers were 43% in Albion, 27% in Hibernia and 5% in Midgard): the Spiritmaster and the Runemaster count as control and as attackers (as the Warrior counts as tank and as attacker). The roster generator (dashboard, `ChooseBalancedClass`) fills the control share (1/8) with them and takes the ones beyond it as attackers with the Berserker, the Savage and the Warrior: about a quarter of a new Midgard roster is Spiritmaster and Runemaster (it was 1/8) and the Berserkers and Savages fall to about 6% each; the party selection (`AutonomousRvrRoster.RolesOf`) counts them as attackers too. Existing bots keep their class: it takes a new roster to see it (the owner deletes all the bots and starts again). The Bonedancer cap (2%) is unchanged.
- Healer station: the spot of the ring is put on the mesh floor under it (it had the height of the party); with no floor within 400 units it is left as it was (owner 2026-11-20).
- Companions: a companion of a player's group more than 650 units from its leader does not run the buff pass before the Follow state: it walks back to the formation first and buffs from there (owner 2026-11-20: the healers stood still after a fight, facing the player, with no enemy around; the buff pass returns from the turn each time it casts, every 1.75 seconds, before the Follow state, and the log shows `casting` going on and off at that pace with an empty target).
- Companions: a line `COMPANION_BUFF` for the buff casts of the companions of a player's group (spell, its target type and range, target, distances to the target and to the leader, whether the cast was issued; or a walk toward a member out of range), when it changes or every 10 seconds, to see which buff a stuck healer repeats.
- Stealth classes in a group (owner 2026-11-20): a stealth class in a group plays as an attacker without stealth; it may use its stealth only when every member of the group can stealth too. Gamebots (the approach to an enemy, `BotRvrAmbush.CanApproach`, which had no condition on the group: a Scout, an Infiltrator, a Hunter or a Minstrel of a group of eight hid and left it to ambush) and the companions of a player's group (`CompanionStealth`: they no longer hide with their player unless the whole group can stealth, and come out of stealth when the group can no longer; the player counts as a member). A stealth class with no group is unchanged.
- Healer (Midgard) specs (owner 2026-11-20): Mending at least 41 in both builds (it was 29 to 31): Greater Reconstruction (549, the old best direct heal was 419), the second group heal (Ancestor's Favor, 39) and Remigration from Valhalla (40), which no Healer had. Two thirds of the new Healers take Augmentation 35 and Pacification 3 (group speed 146%, Amplified Celerity 31%), a third Pacification 35 and Augmentation 3 (the power regeneration up to Purity of Contemplation, Harmonize Area, Interrupt Charge); both spend the whole 1,494 points. Only Healers created after this change have it: the existing ones keep their build.
- Shaman specs (owner 2026-11-20): three builds, a third each, all with Augmentation at 22 or more (group endurance regeneration, Earth Invigoration value 3 from 22) and Mending at 33 or more (Major Reconstruction 307 from 33; Major Emendation 387 from 42): Mending 33 / Augmentation 22 / Subterranean 36 (Fungal Barb 201, Fungal Scum 128, Spore Storm); Mending 33 / Augmentation 32 / Subterranean 28 (the build the Augmentation family already had); Mending 42 / Augmentation 22 / Subterranean 25. They were four builds with Mending 33 or 43, Augmentation 28 to 42 and Subterranean 6 to 32 (11 of 25 level 50 Shamans had Subterranean 6 or 7). Only Shamans created after this change have it: the existing ones keep their build.
- `/spawn healer <spec>` and `/spawn shaman <spec>` keep their choices (owner 2026-11-20): the catalog named a build after the line it trains highest, and the new Healer builds (and two of the three Shaman builds) all train Mending highest, so the Healer's two options would have disappeared. The Healer's options are Augmentation and Pacification, the Shaman's Subterranean, Augmentation and Mending, each one build family; the other classes are unchanged.
- Companions: a line `COMPANION_FOLLOW_CHECK` every 5 seconds while a support companion of a player's group is in the Follow state more than 400 units from its leader (distance, moving, casting, whether the healer hold applies, who counts as fighting for it, the walk to the station, the formation order), to find why the healers did not come back to the formation after a fight (owner 2026-11-20). Log only.
- Companions: a line `COMPANION_STATE` is logged whenever the state, the aggro, the combat flag, the ordered pull target, the rest or the casting of a companion of a player's group changes, to find why companions did not follow after a fight (owner 2026-11-20). It only reads; no behavior change.
- Frontier and battlegrounds: a bot drops a target it cannot walk to (`AUTONOMOUS_UNREACHABLE_TARGET`, after two failed checks four seconds apart, ignored for two minutes) only when the target is inside a keep's area (3,000 units around a keep, 1,500 around a tower), where the rule was made for (a bot shot from a wall). In the open field it no longer drops it: 70% of the 1,900 drops of one night were on slopes and ridges of Odin's Gate, Hadrian's Wall and the Pennine Mountains, 18,000 to 24,000 units from any keep (owner 2026-11-21). A ranged class was already left out.
- Healer (Midgard) family of the gamebots (owner 2026-11-21): two thirds of the Healers a gamebot gets take the Augmentation family and a third the Pacification one (`ChoosePersistentSpecialization` chose half and half, so 18 of 33 level 50 Healers had Pacification). Only new Healers; the existing ones keep their build.
- Roster of classes, every realm (dashboard `ChooseBalancedClass`, owner 2026-11-21): the attackers' share is two thirds melee and a third casters, as the three attacker places of a party are two melee and one caster; each part is cut in equal parts between its classes (the pure attackers and the ones with a place of their own first: the Warrior, the Spiritmaster, the Runemaster, the Shaman), so no class gets more by the order the roster is built in. Melee: Armsman, Mercenary, Reaver, Warrior, Berserker, Savage, Blademaster, Valewalker. Casters: Wizard, Cabalist, Necromancer, Spiritmaster, Runemaster, Bonedancer, Shaman, Eldritch, Animist (the capped ones count in the casters' part). The stealth classes are neither. Midgard: the healers' share is two thirds Healer and a third Shaman; the Shamans beyond that third are casters among the attackers. For a roster of 304 Midgard bots (simulated outside the repository): Healer 50, Shaman 36, Warrior 40, Berserker 21, Savage 21, Spiritmaster 29, Runemaster 29, Thane 19, Skald 38. Existing bots keep their class: it takes a new roster to see it.
- Parties (`AutonomousRvrRoster`, owner 2026-11-21): the two healer places of a Midgard party are two Healers, or a Healer and a Shaman, never two Shamans, the Healers first (a party takes a second Healer only when the free Healers outnumber the parties still to form); the Shaman also attacks (a caster), but only when enough Shamans are left for the healer places of the parties to come. The three attacker places of every party (Albion, Midgard, Hibernia and the battleground squads) are two melee and one caster: the attackers beyond the fixed places are counted by type (a Spiritmaster in the control place is not one), a missing caster, then the missing melee, are taken first, and the casters and melee the next parties need are left for last. Simulated outside the repository (30 rosters of 304 per realm): 91% of the Albion parties, 95% of the Midgard ones and 91% of the Hibernia ones have exactly two melee and a caster among the attackers, and 96 to 100% have all their places. The stealth classes stay out of the party's pool and fill what is left, and never lead one (unchanged).
- Route margin from the borders (owner 2026-11-21): the margin of 600 units from the outer edge of the map (2026-11-02, every zone) is gone, with its code. In the 12 frontier zones the route of an RvR party stays at least 1,000 units (from the band of ground within 300 units of a border, so about 1,300 from the border itself) from the big borders of the walkable ground wherever the ground allows it: the outer sides of the zone and the long contours inside it (ridges, cliff lines), not the small holes (trees, rocks), the keeps or the stretches where the zone joins another one. Nothing is moved: the polygons within the margin get a flag (`NearBorder`, set once per zone when its mesh is loaded, as the door flags are) and the route is asked of Detour again with that flag left out. The ordinary Detour path is the guide: its first and last nodes on allowed ground are where the route enters and leaves the margin ground, the part between them is the new path, and the start and the goal join it with ordinary paths; when there is no complete path (fewer than two allowed nodes on the guide, the allowed ground cut in two) the ordinary route stays, so a bottleneck or a start next to a wall is still crossed. Owner 2026-11-22: the 1.6x length cap is gone; a complete margin route is used even when it is longer than the ordinary one. Inside the 13 ellipses the owner drew on the maps (a wall with a forced passage in the middle, which the bots already handle: Emain Macha, Odin's Gate, Hadrian's Wall, Forest Sauvage, Snowdonia, Uppland, Yggdra Forest, Mount Collory and Cruachan Gorge) there is no margin and they join the ground on both sides. Outside the 12 zones, and for PvE, companions and NPCs, there is no margin. The first version of the day (4f9c085) moved every waypoint of the Detour path by itself and made the party zigzag (the owner saw a group going back and forth between two trees; 346 turns of more than 100 degrees in 40 test routes, 24% longer): replaced. On the installed mesh, with the real code (`UT_FrontierBorderRoutes`, 80 random goals per zone): Odin's Gate 33 of 51 routes keep the margin, 1.4% longer, the share of the route within 1,000 units of a border 38% to 27%, no turns; Emain Macha 13 of 16 (5% to 2%); Hadrian's Wall 13 of 13 (7% to 1%). The data is `navmesh/border-field.json`, made by `tools/navmesh_splice/borderfield.py` (regenerate it after rebuilding meshes; without it nothing changes); `AutonomousFrontierBorder` reads it and logs `FRONTIER_BORDER_LOADED` and, for each zone, `FRONTIER_BORDER_MARKED` (cells and polygons flagged). Not seen in the game yet.
- PvE groups: a member whose comrade fights within its assist range (2,000 units) but at a target beyond it now walks toward that comrade (`AutonomousGroupCombat.NeedsHelpWalkPve`, `MemberToWalkToPve`, used only by the PvE group handler; the battlegrounds keep `MemberToHelp`; nothing changes in the RvR). Before, the assist rule needed the target within 2,000 of the member and the walk-over rule needed the comrade beyond 2,000, so a Thane and a Healer standing behind a leader that pulls at range (710 + 1,425 units) fell between the two and stood still ("Defending traveling group"): at Aegir's Landing (group midgard-8efa9a-046, 11:58-13:25, level 5 to 6) 21 `AUTONOMOUS_GROUP_MEMBER_STALLED` for two members, each moved to the leader and back to the same spot every four minutes (owner 2026-11-21).
- Zone crossings in the frontier (owner 2026-11-21): the planner of the zone crossings (`AutonomousZoneItinerary`, `TryEdgeStep`) adds a penalty of 1e11 to the score of a crossing that is not on allowed ground on both sides (`AutonomousFrontierBorder.SeamPenalty`: the margin of 1,000 units from the big borders kept, or inside an exempt ellipse; a zone the file does not list allows everything), so a crossing on the green ground comes first and one at a corner of the zone, next to an outer side, only when no other one can be used. The first listed crossing of Breifine and Emain Macha (x 417,888, 96 units from Emain's west side, on a ledge about 8,140 high) was the one the planner chose for a goal to the west and sent two bots back and forth (`AUTONOMOUS_ZONE_SEAM_CYCLE`: Yrea three times in two minutes, then a pocket escape to the Midgard Portal Keep; Arnunildulf the same at 03:01). Not yet seen in the game.
- The wait of a party for its buffs (at the muster, on patrol and on the march; RvR and PvE groups) goes up from 180 to 300 seconds at most (`BuffHoldCapMilliseconds`, owner 2026-11-21): at 17:08 two parties of an army of 36 at the Hibernia Portal Keep (Odin's Gate) left after 187 and 253 seconds with the Warden, the Druids, an Enchanter and the Mentalists still casting, mostly on the pets of the party (Nature's Fend on an underhill zealot, Might of the Redwood on a lynx adolescent). The wait still ends when nobody has a buff left or someone fights; the pause of a minute after a wait that ran out is unchanged. The first muster of the PvE groups waits at most five minutes too.

**Spells**
- Mesmerize: the Z's over the head of a mesmerized target now stay for the whole mesmerize. The client plays that effect for 10 seconds only, so the server sends it again every 10.1 seconds (owner 2026-11-20: the 9.5 s repeat did not show, so it now waits for the first to end; the 10.1 s repeat sent without the sound did not show either, so it is now sent exactly as the first, sound included; each repeat a player receives is logged as `MEZ_ANIMATION_REPEAT`) while the mesmerize lasts, to the players nearby. The interval is a guess, not yet seen in the game. Roots are not changed.

**War map**
- Keep routes: the ring of approach points around a keep (same zone) and the march leader's detour point are now searched at the keep's height, not at the bot's. A bot high on a mountain (Jamtland and Uppland, z 9,000-12,000, keeps at 4,400-7,400) found no ground within the vertical range and logged `RVR_KEEP_ROUTE_FAILED` again and again (47 in 3.8 hours; navmesh check: 0 candidates before, 111-119 reachable of 120 after); half of the detour points were skipped for the same reason.
- Keep routes: a bot standing above the floor (a steep slope, 60-130 units off the mesh: Eirikarrik, Sigearulf) could not start any route, so the keep planning failed at its first query and retried from the same spot for minutes. It now steps onto the nearest real floor (the same `AUTONOMOUS_FLOOR_STEP` the route recovery uses, new field `caller=KeepTravel`) and plans again at once.
- Army march, the shared road: the groups follow it only up to the last point the march leader passed, so none crowds on its first point (the zone border slope of Druim Ligen, z 6561); a marcher never walks back to a point it overshot; a marcher with no progress toward a point for 40 seconds leaves the road for 90 seconds and keeps its place beside the leader (new log `RVR_MARCH_ROAD_BLOCKED`).
- Army march: the march leader no longer stops to regroup the column (45 seconds every 165, it never closed the gap). It holds for as long as a quarter of the column fights within 8,000 units, with no time limit (the army push, six minutes without progress, is the way out), and it helps a fighting member as far as 8,000 units: beyond 2,500 it walks to the fighter first. The other marchers still help within 2,500. The wait at the keep for the column stays.
- Army march: a member stalled where it stands is brought beside its own leader after 45 seconds also in the march leader's own group. Only the code that follows the group leader asked for it, so the march leader waited five minutes (the last-resort release) for two members stuck at the Druim Ligen muster.
- The monsters of the frontier zones (the four zones of each realm's frontier) are neutral: they never attack first, players or bots, and fight back (and bring their friends) when attacked. Keep guards, pets and monsters elsewhere are unchanged; the bots' route-threat checks no longer count frontier monsters as threats.
- Army march: the groups walk the march leader's own road. The march leader shares the keep road it planned (validated points, zone-border crossings included); a marcher more than 2,500 units from its place walks that road point by point up to the last point the leader passed, then takes its place beside the leader. Chasing that moving place planned a fresh path every few seconds, and across a zone border the planner chose crossings far away (four group leaders walked 22,000 units north from the Connacht muster and back while the march leader crossed straight below it). A road replanned mid-march keeps the walked part in front. New log `RVR_MARCH_ROAD`, field `roadPoint` in `RVR_MARCH_CATCHUP`.
- RvR groups (march, patrol, walk to the frontier teleporter): a member that does not move and stands more than 300 units from its waiting leader is now brought to the leader after 45 seconds. It used to count as stalled only beyond 600 (500 on patrol) while the leader goes on only when everyone is within 300, so a member stuck in between held its leader for good (a Friar against the north wall of the Albion portal keep in Odin's Gate held its group at the muster until the siege began without it).
- Army march: a casualty that released and waits at its keep for the fetch is no longer counted in the marching column. It used to hold the leader's regroup stops and the twelve-minute wait at the camp edge, and could be chosen to lead the army from the keep.
- Army march: a group stuck in a fight of its own more than 8,000 units from the march leader (out of sight of the army push) pushes on with the same rule (six minutes without moving while a member fights, then two minutes of march; new log `RVR_MARCH_GROUP_PUSH`). A push now runs out by itself when its leader stops leading.
- Army march: a group is all in a fight or all out of it. When a member fights, every other member of its group (the leader included) goes to help it instead of waiting or walking on (new log `RVR_MARCH_GROUP_HELP`). The army push now starts only for a fight that is stuck (the leader or the column near it fighting, without moving, for six minutes), never for a column that stands for another reason.
- A group leader that survives a wipe while every other member waits alive at the frontier keep no longer stands at the rendezvous for the rest of the task: the regroup closes with the leader alone (RvR groups of three or more) and the leader then goes to fetch them, as it does after any regroup. A dead comrade, a party of two and a group that is not RvR still wait as before.
- The cure of a mezz is now cast by the classes that have it on a line with no heal (Minstrel, Sorcerer, Bard, Spiritmaster): their cure pass used to be skipped because the cures are not counted among the heal spells.
- Army march: a group leader (the march leader included) waits for the members of its own group as a party on patrol does (waits at 600 units behind, goes on at 300, holds while a member near it fights; no time limit, a member making no progress is released by the stall rule), so no member falls out of the 2,000 units of the group speed song and runs alone. New log `RVR_MARCH_GROUP_HOLD`.
- Diagnostics for the army march (no behaviour change): `RVR_MARCH_CATCHUP` now names the march leader and the group leader and why the bot is not following its own leader, `RVR_MARCH_LEADER_STATE` (once a minute) shows what the march leader is doing and how far the column is, `RVR_MARCH_GROUP_FOLLOW` shows members following their own leader; the catch-up and leader lines also give health, power and endurance, the catch-up line the harmful effects (what slows a marcher) and where the bot is being sent (slot, destination, last route order).
- The realm war map shows only the keeps with a valid slot while the new frontiers are not loaded: Albion's seven (50-56),
  Midgard's seven (75-81) and Hibernia's seven (100-106), each always on the same slot. The relic keeps are no longer sent: their
  computed slot fell outside the page (Castle Myrddin was read as Bledmeer and overwrote its state, Dun Dagda and Dun Lamfhota
  landed on the Agramon page), and the relics' owners already travel in the map's relic bytes. The keep counts follow the keeps
  sent. The war map teleport is off (it landed in region 163), so the teleport request only refreshes the map. The server property
  `warmap_map_of_to_nf` (default on) controls this and switches itself off when keeps exist in region 163.

**Realm Enchanter**
- Besides the effects that go off on a blow, it now sets charged effects (used with the right click) on weapons, armour and shields: 
  magic shield, acuity 75, dex/qui 63, str/con 75, combat speed, power regen, endurance regen, heal 254, power restore and endurance 
  restore, all effects the world's own items carry. 50 charges each, one gold; two charge places per item, kept apart from the two effect places. 
  `remove charges` clears them. The charged effects are listed in a message of their own, opened with the `[charges]` link of the first 
  one: a weapon's two lists together were over the 2,048 bytes the server accepts in a packet and the menu never reached the player.
- The charged effects of an item (every charge, not only the Enchanter's) now coexist with a better buff of the same type that the
  wearer casts on itself, as a potion does: the weaker one is paused and comes back when the better one ends. Before, a Bard's
  regeneration song ended the Strong Elixir of Invigoration of a charge for good.
- The effects it sets go off 17% of the time per blow (a weapon's chance is scaled by its speed; before, the server's default of 10%).
- The charged effects with a duration (magic shield, acuity, dex/qui, str/con, combat speed, power and endurance regen) now last 60 minutes, as copies of the world's spells with ids of their own (995001-995007; `tools/claude-version/add_enchanter_hour_charges.py`, server stopped, `restore` removes them). Charges already on items keep the old spell until cleared and bought again. The script also lists the copies, and the Enchanter's power restore and endurance restore, in the spell line "Item Effects": the item window shows (and lets you drag to a quickbar) only the charges of that line, so they had no icon.
**Realm Quartermaster**
- No longer sells weapons or shields: only the six armour pieces and eight jewelry pieces remain (owner 2026-11-22). The Bounty Armsmaster supplies arms and shields.
- Every piece it sells has the 35% bonus of the level 50 Enchanter. A piece copied from an item that was never enchanted showed 0% (the others 35%, or 25-30% on jewelry); the bonus makes the enemy miss more. Pieces already sold are set by `tools/claude-version/fix_quartermaster_piece_bonus.py` (server stopped, `restore` puts the old values back).


**Reskin NPC preview**
- Bounty Reskin Master in the three capitals (Camelot 36210,29565,7999; Jordheim 33174,29429,8763; Tir na nOg 32004,33631,7971; owner 2026-11-19; model 583): changes the look of a weapon, a shield, a helm or a cloak to one of 268 rare looks no item uses yet (140 `<class> Epic ...` weapons, 16 shields, 66 helms, 46 cloaks), previewed on a reflection like the other reskin masters. A weapon takes the looks of its own kind whatever the hand and the realm: one-handed slash (Albion slashing, Midgard sword, Hibernia blades), crush (crushing, hammer, blunt) and thrust (thrust, piercing) share their looks, the two-handed ones too (two-handed, large weapons) by damage, an axe sees only axes, a left-hand axe sees the axes; a shield, a helm and a cloak take every look of their category. Free for now, to be paid in bounty points later. The list comes from `tools/pet-art/export_armory_reskins.py` (embedded in `GameServer.dll`); `tools/claude-version/add_bounty_reskin_master.py` adds the NPC row (`restore` removes it). The Master of Forms group list was too big for one popup (74 groups, 2,188 bytes, discarded by the server): races with fewer than 10 bodies now share the group "other". `WeaponReskinMaster` got overridable texts and rules; its behaviour is unchanged.
- Two model showcase NPCs in Snowdonia Fortress (Albion, 529290, 359042 and 358842, 8320, facing west; owner 2026-11-19): the Master of Forms shows the 1,031 body models of the client's monsters.csv (nothing worn) and the Master of Gear shows the 3,938 weapon, shield and armor models of objects.csv on a reflection of the player, a model at a time for two minutes, grouped (race / kind of gear) with pages, a filter for the models nothing uses and a name search. Each preview says the model id to write in a mob, an NPC template or an item template and how many already use it (read once after a server start). The lists come from the client catalogs through `tools/pet-art/export_model_showcase.py` (embedded in `GameServer.dll`); `tools/claude-version/add_model_showcase_masters.py` adds the two NPC rows (`restore` removes them). The slot of a model no item uses is a guess, and says so. The reskin NPCs share the preview placement code (`DisplayModel.PlaceBeside`, `ShowDrawn`), unchanged in behaviour. The preview now stands a quarter turn from where the NPC looks, not always 50 units east of it (it stood behind the Midgard and Hibernia masters).
- Bounty Armsmaster in the three capitals (150 units to the side of the Bounty Reskin Master; model 583; owner 2026-11-19): sells, free for now (Price 0 bounty points, to be charged later by changing the data), 181 arms made for the 39 classes the server handles (not the disabled Heretic, Valkyrie, Bainshee, Vampiir, Warlock, Mauler and Sluaghbinder): one-handed weapons of every kind the class uses, the left-hand ones for the classes that dual wield, two-handed weapons (for Midgard the two-handed sword, axe and hammer of the classes that have those specializations, `bp_<class>_<kind>_2h`), staffs, bows, instruments and a shield of the class's size (the six classes that can use every shield, Paladin, Armsman, Reaver, Warrior, Hero and Champion, get the medium and the large one), named `bp_<class>_<kind>` (`_left` for the left hand). Each player is offered the list of their own class only. Each item is a copy of a real level 50 item of its kind (no spell, no proc) with the bonuses in pairs, a stat and its cap bonus of the same value: three attributes of the class (+13 for the pieces of a one-handed pair, +26 for a weapon alone), hits +200 and power +50 (or a resist +5 for a class that uses no power) on the right hand or the weapon alone, two other resists +5 on the left hand and the shield, so that the caps of the two do not add. Each weapon has the speed the owner chose by kind (one-handed from 3.1 to 3.4, every left hand 3.0, two-handed 4.3 to 5.0, staffs 3.0, bows 4.2 to 5.0; medium shield 3.0, large 3.5) at the standard 16.5 damage. The items are bound to their class and not tradable; they cannot be dropped or sold (a merchant pays nothing for them), so the way to be rid of one is to hand it back to the Armsmaster, who takes it. `tools/claude-version/add_bounty_arms.py` writes them (preview without arguments, `apply`, `restore`).
- The preview ("your reflection") that the Reskin NPC shows when you try a skin or armour pad was never drawn: the reflection never got an object id, and the client ignores an object with id 0. It now takes one from the region, is sent only to its player, goes after 120 seconds, and a new preview removes the one still on show. Not checked in game.
- The Reskin NPC answers when you pick an armour pad type ("Pad type N chosen ... [confirm model]"): it said nothing before. Each preview logs `RESKIN_PREVIEW` (object id, model, position, whether the player detects it).
- The preview was made at position 0, 0, 0, far from the player, so it was never seen (the log showed it). The reflection now takes its position from its X, Y and Z, beside the Reskin NPC, facing the way the Reskin NPC faces (owner 2026-11-15). The preview works in game. The Effect Master and the Master of Looks (weapons) use the same preview: it now faces the way they face, and one preview shows at a time for all three.
- Reskin NPCs: the armour preview stands at rest, the weapon preview holds the weapon in combat (owner 2026-11-15).
- Reskin NPCs: trying an armour skin, a weapon look or an effect changed the real item before you pressed confirm (the preview's copy of the item shared its template, and Model and Effect are written to the template). The preview now works on a copy of the template: the item changes only on confirm.
- Reskin NPC (weapons): the "confirm look" line shows again with the first preview of each new page (owner 2026-11-16).
- Reskin NPC (armour): a new "ordinary look" for helms, torsos, arms, legs, gloves and boots: [Normal Albion], [Normal Midgard], [Normal Hibernia], the model of the highest crafted piece of that realm for the armour type and slot of the item (where the realm has that type; a helm with several shapes or a vest shared with another realm gets the model no other realm uses, then the lowest id). Price 450 (owner 2026-11-16).
- Reskin NPCs: the "confirm" line appears only once, with the first preview of a look, an effect or a colour, and no new message follows later previews; handing over a new item starts the prompts again (owner 2026-11-16).
- The Paladin's chants (Chant of Endurance to Chant of Perseverance) are sent to the spell list and the quick bar with their own icon number: the song icon mapping gave them numbers (330-334) the client has no row for, so Chant of Perseverance had no icon there.

**Hibernia services**
- Tir na nOg now has a Master of Looks (weapon models) and a Reskin NPC (armour and melee-weapon skins) after the Sentinel, as Camelot
  and Jordheim have. They are added to an existing world with `tools/claude-version/add_hibernia_reskin_npcs.py` (server stopped;
  `restore` removes them).

**Guilds of the gamebots**
- The gamebots now found guilds of their own. When a party of exactly eight gamebots forms, all of one realm, level 20 or
  more and in no guild, the eight join a guild together: the realm's automatic guild with the fewest members that has eight
  free places (a guild holds 64), or a new one with a generated English name (like "Order of the Silver Hawk" or
  "Clan Ironfang") and a random emblem no other guild has. A smaller party waits and a party never splits. A guild left
  without members is deleted.
- These guilds show only from outside: the guild name under the bot's name (own realm), the emblem on its cloak and
  shield, and the name on the keeps it claims. They have no guild chat, no join or leave messages, and no member list or
  ranks for you. You cannot join one. A bot of such a guild that you invite into your own guild moves to it.
- Their guilds claim keeps. A keep taken from its lord is claimed, at least 30 seconds after the lord falls and within
  twenty minutes, by an automatic guild of the realm that took it that has a living bot within 4,500 units of the keep,
  picked at random among those under the server's keeps-per-guild limit. The keep's guards become level 5, as for any claimed
  keep. You can still claim a keep with your own guild before they do.
- These guilds give their bots no realm points, merit or guild bonuses: a bot's membership stays outside the real guild
- Groups: a party takes attackers only up to their proportion of the free bots of the realm (the pool and the leader), so the first parties no longer take every attacker (the last eight Hibernian parties had none: Bards, Druids, Wardens, Enchanters, Mentalists and a tank); when attackers are plenty nothing changes. Logged by `AUTONOMOUS_RVR_ROSTER`.
- Hibernia is treated like Albion (owner 2026-11-16): the Druid is the Cleric (main healer), the Warden the Friar, the Bard the Minstrel (speed only), and control is the Enchanter and the Mentalist (as the Sorcerer and the Theurgist). The two healer places of a party are a Druid and a Warden first. The dashboard's roster keeps two Druids for every Warden, one Bard in eight, and creates Enchanters and Mentalists to fill the control place.
- Who counts as crowd control in a party and in the dashboard's roster (owner 2026-11-16): the Druid, the Bard and the Skald do not, and in Midgard only the Runemaster and the Spiritmaster do (not the Healer and the Shaman); Albion keeps the Sorcerer and the Theurgist, Hibernia the Enchanter and the Mentalist.
- The Warrior tanks or attacks (owner 2026-11-16): in a party the tank place takes a Thane if there is one in the pool and a Warrior otherwise, a Warrior picked for it does not count as an attacker, and a second Warrior is taken as an attacker (at most one Warrior attacks in a party); in Midgard the dashboard's roster shares the tank place half Thane, half Warrior, and the Warriors beyond their half count as attackers (one bot counts in one role only: counted in two it left a slack that went to the control classes, 18.9% instead of 12.5%).
- Stealth classes (Scout, Infiltrator, Shadowblade, Hunter, Nightshade, Ranger) are no longer counted as attackers in the dashboard's roster and are at most 5% of a realm together.
- Bard: a gamebot Bard in a group keeps its instrument in a fight and sings the endurance regeneration song, fighting with its spells (direct damage, mesmerize) instead of its weapon; a monster in melee reach sends it back to the weapon. Builds: Nurture 43 / Music 44 / Regrowth 18 / weapon 15 and Nurture 43 / Music 40 / Regrowth 25 / weapon 16.
- Crowd control: the reservations a bot made on the target it was about to mesmerize are gone. They kept every other bot of the realm (and their pets) from attacking a target whose mesmerize did not land: a comrade's Armsman hit a Druid for minutes while the Hibernian group beside it stood by.
- A party with no objective (no patrol zone free, nothing to join) goes back to its home border keep and waits there; a bot standing beside a fighting comrade with no enemy of its own logs `AUTONOMOUS_SUPPORT_WITHOUT_TARGET` (diagnostics only).
- A companion Wizard crashed the bot service in `ChooseAreaDamage` ("Collection was modified"): the area lookup copies its lists first and the candidates are local to the call (not proven to be the cause).
- Specializations of the Sorcerer, Theurgist, Runemaster, Healer, Cabalist, Mercenary (Dual Wield only) and Bard rebuilt; the Warden and Druid reviewed.
- Guild emblems of the gamebots: never the pattern of the player's plain one-colour cloak (pattern 3), no violet or purple primary, and the two colours go together (a pale neutral with any dark colour, a coloured light one only with its own family of hues).
  member list, as for the bots you invite.
- The stealth classes (Scout, Infiltrator, Shadowblade, Hunter, Nightshade, Ranger) roam alone, so the dashboard's bot generator no longer counts them as attackers of the party of eight and makes at most 5% of a realm's roster of them together (owner 2026-11-16). Only new bots follow it; the Minstrel is not one of them.

**Bots and raids**
- A party that changes frontier now walks to the porter together (owner 2026-11-19): its leader used to write the rendezvous on the far side at the first turn, five minutes from the porter, which put the party back to "Leader staging" (the phase where a member may cross alone) and every member walked there by itself in single file. The leader writes it only once it stands within 2,000 units of the porter, where the party's walk already ended; before that the walk-together code applies and each member still buys its medallion and crosses alone at the porter. RvR only.
- `/wanted` also opens the list in the Info text window (title WANTED: a header, one line per entry with its place under it, and a note on where the player stands); `/wanted chat` writes only in the chat (owner 2026-11-19).
- The Bounty Armsmaster's items have the item bonus 35 like the real level 50 items (the generator set 0), the ones already bought included.
- Bounty points and the most wanted (owner 2026-11-19): a level 50 who gives the deathblow to a level 50 of another realm, outside the battlegrounds, earns the bounty points of the victim, whole (no sharing), players and gamebots alike (the pet or companion of a player counts for its owner). A victim is worth `1 + level / 5` (11 at level 50), or, from a streak of 2 deathblows, that value plus the value for each deathblow of the streak (no ceiling: streak 10 is 121, streak 20 is 231); the keep outposts' +3% and +5% bonus still applies, cut to whole points. The streak grows with each valid deathblow, is cleared by the death of its owner (in play or not) and is saved with the character (`KillStreak` of `DOLCharacters`) and the bot (`KillStreak` and `BountyPoints` of `offline_world_bots`). A victim killed again within the realm point window (5 minutes) is worth nothing and does not grow the streak. The old payment between players (a share of `1 + level * 0.6` by damage, the `allow_bps_in_bgs` property) is gone; bounty points of monsters, quests and keep lords are unchanged. The new WANTED tab of the dashboard and of the web-dashboard (`/wanted`) and the `/wanted` command in game list the ten most valuable level 50s on a streak of at least 2 (players offline stay on the list), with class, streak, bounty points, state and zone. Each player and bot also keeps its longest streak and when it first reached it (`BestKillStreak`, `BestKillStreakUtc`); the WANTED tab of both dashboards ends with the ten longest streaks ever (a retired bot stays, a tie goes to who got there first). The server adds the new columns itself at the first start.
- The "X(Alb) killed by Y(Mid) - Zone" message of an RvR bot death (owner 2026-11-19) now goes where the deaths of other players are shown: the system window, with the chat type of the killer's realm (colored by realm), and only to the players in the zone where the bot fell. It used to go to the broadcast chat of the whole region.
- Faction chat lines of the realm event notices and of the group leaders' announcements start with the local time of the server PC (`08:05 (Leader) <Faction> ...`); the faction chat written by players and the bots' answers do not. A patrol is no longer announced ("We are setting out on patrol around ..."). Removed the unused `AutonomousRvrDirector` (an old objective selector no code called) and its tests.
- Log `AUTONOMOUS_GROUP_RENDEZVOUS_SLOTS_FAILED` (group regroup, RvR) now says why: `reason="..."` names the check that refused the slot (no navmesh in the zone, no ground between the center and the slot, ground ending N units from the slot, slot N units from the height of the center, no corridor to or from the slot) with the zone, whether it is a dungeon and the ring radius; a rendezvous outside every zone says so. Log only: no rule changed (2026-11-19 log: 51 failed slot builds in 3 hours, a different member each time).
- Ranged pull of a PvE party (owner 2026-11-19, log of the night): a shooter that stopped short of its firing point (a ledge 150-185 units away and 45-85 higher: a hero failed 15 pulls on one monster) shoots from where it stands when the monster is inside the range and in sight, 2 seconds after it was sent. Only the party's own attempt, as the fix of 2026-11-18; a group in the RvR never pulls this way.
- An RvR group whose time runs out while it is still regrouping now goes to the border keep and dissolves: its leader looked for a regroup point it could not reach (every three minutes for four and a half hours, hibernia-f14609-090) and never took the way to the keep. Only a group that is disbanding; the PvE is not reached.
- RvR regroup: when the slots around the new regroup point cannot be built, the slots of the earlier meeting are dropped (the leader walked toward them: five groups of the night, 1.2-3.8 thousand units along the line to the old meeting) and each member takes the formation point around the new one. New log `AUTONOMOUS_GROUP_RENDEZVOUS_SLOTS_FAILED`, and `AUTONOMOUS_GROUP_UNREACHABLE_RENDEZVOUS` now says the slot, its distance from the rendezvous, the phase and whether the group is disbanding.
- Ranged pull of a PvE party (owner 2026-11-18, from the new log fields): a shooter that was sent to its firing point and has stopped within 150 units of it counts as arrived (the mover ends a walk 47-79 units short and the old test wanted 45: 18 of 26 failed pulls by melee classes with a distance weapon never shot); a shooter out of reach of its monster, or without a line of sight, takes a new firing point from where it stands, 160 units deeper than the range, every 2 seconds (8 of the 26: the monster had moved). Only the party's own attempt: a flying handoff or a companion's pull is as before, and a group in the RvR never pulls this way.
- A camp monster that a party's puller (or a solo bot) did not reach because the walk found no path to it (`NoPathFound`) is set aside for 15 minutes instead of 90 seconds, in PvE camps only (2026-11-18: one puller tried the same monster, on a ledge 200-300 units higher, 30 times in two hours; a group does not give up the camp as a solo bot does).
- Log only: `BOT_REALM_ABILITY_TRAINED` says the real old level of an ability that was raised (it read the level after the raise and wrote `AugAcuity:3->3` for an upgrade from 2).
- Log only: `AUTONOMOUS_DEFENSIVE_PULL_FAILED` also says the horizontal distance and the height difference to the firing point and to the target, whether the shooter moves or attacks, its endurance and speed (2026-11-18: 5 level 1-2 warriors stopped 75-101 units short of the firing point, whose arrival test is 45 units in three dimensions, and never shot).
- Log only: `AUTONOMOUS_PULL_TIMEOUT` also says the horizontal distance, the last path status, the mover's state and how long ago the approach started and last progressed (2026-11-18: a solo Eldritch stood still for 8 minutes picking spawns 3,800-4,300 units away).
- Logs (owner 2026-11-18): `AUTONOMOUS_RESURRECTION_BLOCKED` reports only a refused cast now; the normal waits of a resurrector (busy, interrupted, attacked, out of power, no line of sight, crowd controlled, on recast, another resurrector on the corpse) are no longer logged. `AUTONOMOUS_DEFENSIVE_PULL_UNREACHABLE` names the check that failed (`because=`), the target's position, the distance, the range and whether a spell or a reserve puller shot. Logs only, no change to how the bots play.
- `/checkbot` (owner 2026-11-17): `/checkbot` on your target, or `/checkbot <name>` for any bot of any realm, opens a window with what the bot is doing: who it is, where and its health, mana and endurance, held by crowd control, action and target, pet, group (members, roles, plan and task time), saved objective, and what the autonomous controller is working on. Read only.
- `/checkbot` saves its last ten results (newest first, with time, asker and bot) in `logs/checkbot-last10.txt` next to the server logs (owner 2026-11-17).
- `/checkbot` shows the objective's times (assigned, expires, last progress) in the local time, like its title, instead of UTC (owner 2026-11-17).
- Support healers in the parties of the gamebots (Cleric, Druid, Healer; owner 2026-11-17: they stood too far from the fight and did not move): heals first (an offensive cast is cut for them); offensive spells only above 75% mana; they walk to the point equidistant from the closest members of the party (within 1,200 of each other: the center of the smallest circle that holds them) when a member is more than 2,000 units away or they are more than 1,200 from that point, and stop within 500 of it (they stop walking to heal, and cast their offensive spells standing); hit in melee they cannot finish a cast, so they heal only with an instant spell, and when none goes off they draw the weapon against the attacker (it is put away when nobody hits them); standing still, not buffing, with a party that does not fight, they heal every member below 99% (not 65%). The same holds while a frontier party waits before a new pull (owner 2026-11-20: that wait returned before the idle state, so a Druid with full power rose from 60% to 77% by itself while the party stood six minutes waiting for every member to be at 100%). Shaman, Friar, Warden and Bard are unchanged, and so are the companions of a player.
- Order of the bots' buffs (owner 2026-11-17; it matters most for the classes with the double buffs: Cleric, Druid, Shaman): 1. its Dexterity and Dexterity/Quickness on itself (only the one it has); 2. the speed, when the bot holds it; 3. the Shaman's endurance regeneration, on everyone; 4. Dexterity/Quickness, Strength/Constitution and acuity (for itself, its realm or its group, not a pet's), in that order, on everyone; then the single stat buffs in the order Constitution, Dexterity, Strength; 5. everything else, the highest value first, on everyone; the armor factor buffs last. The first step is the caster alone: the round of the members starts with step 3. Before, Strength/Constitution had no place of its own and could be left out when the concentration ran short. The idle buff pick follows the same order (it was random).
- PvE groups pick their monsters by the group's average level (owner 2026-11-17): up to level 10 the group fights monsters of its own level, then the difference grows evenly to level 30, where the old window applies (`+3` up to `+bonus`, the bonus rolled from 3 to 10 by group size and lowered after a wipe). Before, a group of level 1 could take monsters of level 4 to 11 (a party of six died to level 4 cutpurses and the beetles of level 7-8 were never pulled). At level 20 the window is `+2…+5` (bonus 10), at 25 `+2…+8`. When no camp of the window exists, one level above it is taken before the group is disbanded. It applies to the PvE group objective only (`GroupPve`): the RvR parties, which go through the same camp planner, keep their window (`+3` up to `+bonus`, no level above it) exactly as before.
- PvE groups of average level 1 to 5 fight monsters one level below their average, level 0 included (owner 2026-11-17); with none of that level in any reachable camp they take their own level. From 6 to 10 the monsters have the group's level as before. A group of level 1 now takes level 0 monsters (the starter camps around the home towns). Same scope as the line above: `GroupPve` only, the RvR parties are unchanged.
- `/emotelist` opens a window with every emote (55) as clickable links, in pages that fit one packet; a click makes the character do the emote like the typed command. Each emote also has a `[/macro name /name]` link (an experiment: `/macro` is a client command, so the server only answers with the line to type).
- Companions (`/spawn`) are born with the realm level of the character who called them and the realm abilities those points buy (the build of their class, as the bots buy at a trainer). The level 50 Sorcerer and Minstrel companions charm only a naburite drinker (never the autonomous bots).
- A change of frontier is always one passage (owner 2026-11-17): the old rule "a third frontier is two passages, home first" (`NeedsHomeHop`, `AnchorsTheTargetNow`, the home detour) is gone, because the medallion merchant of every foreign frontier sells the home medallion and the one of the third frontier. The leader now writes the party's rendezvous on the far side at once; the party still walks to the teleporter together and every member buys its own medallion. RvR only.
- Each realm has one border keep for waiting, staging, disbanding and mustering (owner 2026-11-17): the one with the frontier porter (Castle Sauvage, Svasud Faste, Druim Ligen). Snowdonia Fortress, Vindsaul Faste and Druim Cain are no longer chosen. RvR only; a death in a frontier already released at the porter keep.
- PvE group, dead members (owner 2026-11-18): the wait for a resurrection no longer lasts as long as a living member of the group is "in combat". An aggro or an auto-attack with no real blow counts for 60 seconds only, as in the group's own fights; a survivor stuck on a monster it could not reach had held the corpses of a whole party for 53 minutes. RvR groups and solo bots are not touched.
- PvE group formation (owner 2026-11-18): the distance within which a group recruits a member starts at 30,000 units and grows by 30,000 for each minute the bot has waited for a group; after ten minutes there is no limit. Before, 30,000 units (the continents are about 820,000 wide) left a pool of 0 candidates in 99% of the passes (`smallPool`): 21 groups formed in seven hours. The minimum stays five.
- PvE group on the road and camps (owner 2026-11-18): a monster met on the way is measured against the weakest member of the party, not its average (a level 8 pixie scout wiped a party whose cleric was level 4); and a PvE group's camp is never more than 3 levels above the group's average, whatever the rolled bonus (the one-above fallback too). RvR parties and solo bots are not touched.
- PvE group, wipe (owner 2026-11-18): when every member of a PvE group died in the same episode (one that has already released and walks back counts), at its camp or on the way to it, the camp is set aside for that group for 30 minutes and the leader chooses another one (`AUTONOMOUS_GROUP_WIPED`). Before, the camp was dropped but could be drawn again at once.
- PvE ranged pull, reserve pullers (owner 2026-11-18): after two failed attempts (`AUTONOMOUS_DEFENSIVE_PULL_FAILED`) of the designated puller the highest level member with a single-target spell from a distance (damage or taunt, range 1,000 or more) shoots; after two more failures the party goes on as before (targets set aside, then the ordinary pull). `AUTONOMOUS_PULL_TIMEOUT` now says solo or group, the monster's position, the brain state and the camp, to find why 2,000 pulls in eight hours never started.
- Monsters and bots (owner 2026-11-18): a monster attacks of its own accord an autonomous PvE bot below level 50 only if the bot is not grey for it (a level 31 monster no longer attacks a level 5 bot walking past); players, companions, RvR, battleground and raid bots, level 50 bots and the realm's NPCs are not covered. The monster is not woken by such a bot either, as it already was not by a bot it cannot attack.
- PvE pulls wake their target (owner 2026-11-18): a monster's brain thinks only while a player, or a bot it could attack, is near it, so a monster shot from a distance did not react (70 of 80 failed ranged pulls an hour were hits, 77 with the monster out of combat). The autonomous PvE bots (solo and group, never RvR) now wake the monster they pull, and keep it awake while the shooter waits. `AUTONOMOUS_PULL_TIMEOUT` and `AUTONOMOUS_DEFENSIVE_PULL_FAILED` report the monster's brain (`targetBrain`, `targetBrainRunning`, `targetBrainActive`) to confirm it.
- PvE pulls from far away are no longer dropped half way (owner 2026-11-18): the aggro state returns a bot to IDLE after six seconds out of combat (target and aggro list cleared), and only a dungeon committed the pull for thirty seconds, so a bot that pulled a monster more than about a thousand units away in the open world stopped on the road (144 of 147 `AUTONOMOUS_PULL_TIMEOUT` an hour: IDLE, no target, not moving; 93 of them at more than 1,500 units). The autonomous bots on a solo or group PvE task now commit the pull outdoors too; dungeons and the RvR, battleground and raid bots are unchanged.
- An RvR leader that must go back to its realm border keep from another frontier now walks to its own realm teleporter there, takes the medallion with its party and crosses (as every other change of frontier), instead of searching a road that does not exist, failing three times and being moved 100,000 units away from its party (seen 2026-11-17 on two groups of Albion in Midgard; four members died). RvR only; PvE groups are not touched.
- Announcements of keeps taken (owner 2026-11-17): only the frontier keeps are announced to every player; the capture of a battleground keep (regions 250-253) no longer is. The news entry and the Discord post of a capture are unchanged. The announcements of rallies and sieges concerned the frontier keeps only (battleground keeps have no planned event), so they stay.
- Level 50 companions (the `/spawn` helpers; owner 2026-11-17) carry what the Realm Quartermaster sells: the bonuses of their class at the item caps over their 14 pieces of armour and jewelry (the stats of the class and of its power, constitution, dexterity and quickness at 75, hit points 200, power 26, the nine resists 26, all skills 11, strength for the classes that do not use it), the "% bonus" of 35 on each piece, +11 to the skill of the weapon's kind (and the focus on a caster's staff), weapons at DPS 16.5 (it was at least 16.2), and everything at quality 100 (it was 99). Before, the bonuses were random.
- Companion assist (owner 2026-11-17): when you go from one enemy character to another while a companion is in assist (the forced target), that same companion follows your new target, the order moving to it with its 30 seconds renewed; before, it stayed on the old one until the order ran out. An attack on a monster still changes nothing.
- `/spawn` and `/spawn specs` (owner 2026-11-17): a click on a class no longer sends the whole menu text again (the window stays open on the owner's client, and each click rewrote it). Only the helper is added.
- Healers in RvR, measure only (owner 2026-11-17: they stand too far from the fight and too still): every 30 seconds a healing class in an RvR fight logs `AUTONOMOUS_HEALER_STATION` with its distance from the enemy, the leader and the party's center, how many members are out of heal reach, its most hurt member (distance, in sight or not), mana and whether it casts or attacks. Nothing changes in how they play yet.
- Realm abilities of the bots, Melee build (owner 2026-11-17): Tireless 1, Determination 2, the reduced Purge, Avoidance of Magic 2, Determination 3, Avoidance of Magic 3, the full Purge (for the classes that have it instead of the reduced one), then the stats (AugCon, AugDex, AugStr, AugQui together up to level 3), then the masteries (Pain, Arms, Parrying, Blocking), then the rest cheapest first. Friar, Warden and Bard now follow the healer's build. The other builds are unchanged. Bots already trained rebuild their abilities from their points, so they get the new order too.
- Realm abilities of the bots, Healer build (owner 2026-11-17; Cleric, Healer, Shaman, Mentalist, Druid and now Friar, Warden and Bard): AugAcuity 2, Serenity 1, Mastery of Healing 1, Purge, Serenity 2, AugDex 2, AugAcuity 3, Mastery of the Art 3, then Mastery of Healing and Wild Healing, hit points and magic resistance, Ethereal Bond, Mastery of the Arcane and higher levels. Serenity now needs AugAcuity 2 and Ethereal Bond needs Serenity 2, as in the game (the bots ignored both; this also shifts Ethereal Bond in the caster build).
- Realm abilities of the bots, Caster build (owner 2026-11-17; Wizard, Sorcerer, Theurgist, Necromancer, Cabalist, Spiritmaster, Runemaster, Bonedancer, Eldritch, Enchanter, Animist): AugAcuity 2, Serenity 1, the Purge, AugAcuity 3, Mastery of the Art 2, Wild Power 2, AugDex 2, Mastery of Magery 2, then hit points and magic resistance, Serenity 2 and Ethereal Bond, Wild Minion, Mastery of the Arcane, Wild Arcana and higher levels.
- Realm abilities of the bots, Archer build (Scout, Hunter, Ranger; owner 2026-11-17): the earlier build, with Tireless 1 right after Falcon's Eye 1 and Avoidance of Magic 2 after Falcon's Eye 2 (it was Avoidance of Magic 1 at the end); Mastery of Archery 3 now comes before Mastery of Pain 1. No archer has Determination.
- Companion looks (owner 2026-11-17): the Minstrel is a Briton female and the Sorcerer an Inconnu male; every companion, of any class, is small: Size 45 to 50 instead of 45 to 60. The autonomous gamebots are unchanged.
- Attribute points of the levels (owner 2026-11-17): a level 50 Paladin made with /level50 had only its creation points (CON 70 instead of 115). Whatever the road of a level raise (XP, trainer, /level50, /setlevel, a GM command), the points of the levels passed (primary +1 a level, secondary +1 every 2, tertiary +1 every 3, from level 6) are now checked right after it and the missing ones given (log `PLAYER_LEVEL_STATS_REPAIRED`). The cause (owner 2026-11-17): /level50 and /setlevel used on a character still at level 1 took its base class (Fighter and the like, which has no stats to raise) past level 5, so the levels gave no points and the promotion did not give them back; the two commands now stop a base class at level 5 until its trainer advances it, as the normal game does. `tools/claude-version/repair_level_stats.py` repairs the characters already made this way (Ducyn, Cuail, Ykav) and can restore them.
- Patrols and the march wait for the buffs on the road (owner 2026-11-17): when the leader of an RvR party has stood for a second (after a fight, for a straggler, in a stopped column) it does not go on while a member that is there (alive, within 1,500 units, not waiting at the border keep) still has buffs to cast, for 180 seconds at most (the muster's wait too) and with a minute's pause after one that ran out. The same wait as at the muster; the followers may cast their cast-time buffs during it. A battle ends it.
- Specializations of the bots reviewed class by class (owner 2026-11-16): identical copies fused into one build, builds the points could not pay or that made no sense dropped (Mercenary: only Dual Wield; Savage: Hand to Hand; Hero: one hand and shield or two hands; Healer, Runemaster, Spiritmaster and others with fewer families), leftover spec points spent on the line where a level can be bought. Builds are made on the quality of the attacks and not on the speed when it is free on a base line tied to the character level (Enchanter, Runemaster, Sorcerer, Theurgist); the Sorcerer always has a good area mesmerize; the Bard keeps its top speed song, a regen song and a weapon style; the Druid always has its heals. Saved builds are untouched.
- A bot necromancer whose servant dies in RvR (the frontier zones and the battlegrounds) dies with it (owner 2026-11-16, bots only). The kill goes to whoever killed the servant (to the owner of a pet that did), so the points and the `RVR_BOT_KILLED` line are theirs; with no killer (the tether cut) it has none. Elsewhere it is left with 1 health as before. Players are not touched.
- When a necromancer's servant dies, the gamebots of another realm that were hitting it take the necromancer as target at once, with the aggro they held for the servant (owner 2026-11-16). Before, each waited for its next scan of the area.
- PvP stalemate: a target whose health has not fallen for 10 seconds, while the bot fights it, makes the bot go for the nearest living healer of the target's group within 2,000 units (Cleric, Friar, Druid, Warden, Healer, Shaman), if there is one and the target is not a healer itself. The healer becomes the bot's forced target (`BotBrain.ForceTarget`, the same variable as the companion's order to assist): it goes before the aggro list, the pet's target and whoever attacks the bot, because the healer heals the most dangerous of its enemies. It has no time limit: it ends with the healer's death or when the bot drops the healer as unreachable or stalemated. The target stays on the aggro list; the bot does it only when it is in a fight, never a class with heal lines (Cleric, Friar, Druid, Warden, Healer, Shaman, Bard: they heal instead of doing damage, and a third of the first 767 switches were theirs) and once per target in 90 seconds; a new log line `AUTONOMOUS_PVP_HEALER_SWITCH` says it (owner 2026-11-16). At 90 seconds without progress the bot goes for the healer in the same way, without removing the target from the list; with no healer it drops and ignores the target for five minutes as before. The log line of the stalemate ends with `healer=`.
- `AUTONOMOUS_PVP_STALEMATE` now also says what the bot and its target were doing: classes, distance, health and mana, casting, attacking, shade and the state of the servant (owner 2026-11-16, to find why Necromancers give up most often). Log only.
- New bots made by the dashboard: the Necromancer, the Bonedancer and the Animist are at most 2% of a realm's roster each (owner 2026-11-16). The bots already made stay as they are. It needs the rebuilt dashboard.
- Bot specs reviewed (owner 2026-11-15; the points are the ones of a level 50 bot, each build now reaches its caps and the leftover goes to Parry, Stealth or Dual Wield): Albion and Midgard and Hibernia healers keep their healing line at 33 or more and every group speed class its speed line at 36 or more (43 for the songs). Cleric: the Smite builds are gone. Paladin, Armsman, Mercenary, Reaver and Scout: a weapon with a shield or a two-hander (a two-hander also trains the one-hand line of its damage type: Albion's advanced weapon spec takes its damage variance from it), Shields 42 for the Slam stun, the Armsman and the Reaver with their crossbow at 15 and Soulrending 44-50, the Scout one archer build (Longbow 50). Minstrel, Infiltrator, Wizard (Ice at Cold 50), Theurgist (Wind 36 or more; Air at Wind 49), Sorcerer (Mind 36 or more) and Necromancer (two builds: Greater Necroservant with Deathsight 43, or the Abomination with Deathsight 29) rebuilt the same way. Midgard and Hibernia: only the healer and speed classes changed (Healer, Shaman, Runemaster, Druid, Warden, Enchanter, Bard). A saved build is never changed: bots already in the database keep theirs.
- A Bard, Minstrel or Skald companion out of combat keeps only its speed song too, no twist (it twisted all its songs, only the gamebots held the speed).
- A Warden's group speed (a spell cast in three seconds, not an instant chant) is now cast: the chant code never cast it and the generic upkeep skipped it, so a group whose only speed class was a Warden walked without speed. The Theurgist and the Warden companions also stop for it while the player walks, as the Enchanter, Sorcerer, Healer and Runemaster did.
- A necromancer's servant is targeted by the opposing bots like a bot of another realm: they no longer hold back from it while a player is in view, and no longer swap it for its owner (the shade cannot be attacked while the servant lives, so a bot could stand "fighting" it for good).
- The army push (the column goes on after a fight with no progress) waits six minutes instead of four.
- Group speed: an autonomous bot that knows a group speed spell (a Bard, Minstrel, Skald, Warden, Theurgist, Sorcerer, Healer, Runemaster, Enchanter) keeps it fixed whenever it is not fighting, standing or walking, and no other helpful pulse replaces it out of combat.
- The stun of a summoned pet (a Theurgist's air pet) now gives the stun immunity to a player or bot, as any other stun: the 2026-11-12 change set the flag, but `TryApplyImmunity` still skipped a pet's stun. The immunity lasts six times the stun, 60 seconds at most.
- An RvR group whose task time is up no longer dissolves where it stands. Its new destination is the nearest border keep (in its own frontier the nearer of its realm's keeps there, in an enemy frontier its portal keep there): the leader
  decides it like any other destination (the party follows, fights and supports as on any march), and the group dissolves when the leader
  is at the keep and every living member is there (a member waiting at the keep after a release counts as there, a dead one does not hold
  the group). A siege the group is committed to still delays the end. The log says `AUTONOMOUS_GROUP_DISBAND_STARTED` and, at the end,
  `Task ended at the border keep`. PvE groups and the forced endings are unchanged.
- A group member whose route to its leader fails for good (as on the ledge at 387000,387000 in Breifine, 15 failures in one run, with the leader
  2,200 units below) is now put beside its leader with a move, instead of being thrown to a keep far from its group. Not while the leader rides a
  stablemaster route or stands in a known pocket of the navigation mesh; a member in a fight is still never moved. The log says
  `AUTONOMOUS_GROUP_MEMBER_JOINED_LEADER`.
- The stall check of the group members no longer reads dead members, or members waiting at their keep after a release, as stalled for the whole
  time: their clock is dropped, so a member back from the keep is no longer moved to its leader at once and the log no longer reports stalls of
  3,069 or 2,456 seconds that were not.
- `AUTONOMOUS_ROUTE_TERMINAL_FAILURE` and `AUTONOMOUS_ROUTE_POCKET_ESCAPE` now say `site` (which of the five callers failed), `destination` and,
  in the first, the zones; diagnostics only, to find why bots dissolved at a portal keep in an enemy frontier loop on pocket escapes.
- A gamebot with no party now waits for one at a place of its own inside the keep of Svasud Faste, in the area the owner marked with four 
  points (the same place every time for the same bot, on floor the navmesh accepts and that joins the keep), and not on the porter's pad. 
  Castle Sauvage (Albion, Forest Sauvage) and Druim Ligen (Hibernia, Connacht) have theirs too, from the owner's four points; the other keeps keep the usual waiting point.
  Each bot waiting in an area also stands facing a direction of its own (the same one every time), not all the same way.
- A group that joins an assault after the army has set out, or comes back from a wipe, no longer marches as lone bots: its members follow
  their own leader even when the group never stood in the muster list (before, each chased the march leader's place on its own, 76,000-99,000
  units behind, and the group leader walked on without them).
- The place where Midgard's gamebots log in, wait and are reborn at Svasud Faste (the point in front of the gate) moved to 
  766979,667458,5736 (it was 766219,667345,5736), 768 units away. The fan around it is on floor the navmesh accepts: 120 of 120 sample places.
- A new line of the log, `RVR_RELEASED_MEMBER_PICKED_UP`, says when the wait of a released member at its keep ends: how long it waited, 
  what ended it (the leader came, the party stopped being an RvR one, the bot left the party) and how far the leader was.
- Nothing about a companion reaches the owner's combat log any more: what the companion hits and with what, what hits it, its critical 
  hits, damage over time, damage adds and shields. The pets of the player keep their messages.
- A gamebot reborn in a frontier no longer appears on the one coordinate of the gate: each stands at a place of its own in the open 
  ground in front of it (the fan the login and the waiting parties use, checked on the navmesh; the gate itself when none fits). 
  Checked on the installed navmesh at the nine gates: 120 of 120 sample places for seven of them, 115 for Hibernia in Odin's Gate, 83 for Hibernia in Hadrian's Wall.
- A party member whose leader is across a zone border, between 600 and 2,500 units away, no longer stands at the edge of its zone 
  until it is moved to the leader (420 of the 423 stalls between two zones of one day were in that band): it plans the crossing 
  itself, as it already did beyond 2,500 units.
- The `RVR_RALLY_DELAY` line of the log tells the released members that wait at their keep for the leader from the ones that made no 
  progress on the road, and gives where they stand now (it used to repeat, every eight minutes, the position they had before they died).
- The place where Albion's gamebots log in, wait and are reborn at Castle Sauvage (the point in front of the gate) moved to
  585093,474802,2600 (it was 585685,475450,2602). They are still spread 30 to 650 units out and 400 to the sides.
- Every realm point of a PvP kill now comes with 100 copper, for the players and for the gamebots (a solo kill of an equal 
  level 50 is 900 points, nine gold). The keep captures, the player-against-player kills and the quests pay no money.
- A gamebot that dies before its RvR party has met up for the first time no longer waits at its keep for a leader who cannot fetch it: 
  it goes on to the rendezvous as it did when the party formed. Before, two such members held a party for twenty minutes at the 
  meetup (17 bots in 7 parties in half an hour). After the meetup nothing changes: the casualty waits and the leader fetches it. 
  The release line of the log now says `groupAssembling`.
- A gamebot in an RvR party that releases in a frontier only waits at the keep for its leader. It no longer gets the walk-back flag 
  that belongs to PvE, raids and solo bots, so it cannot leave the keep on its own when the wait is cleared (a bot was seen standing 
  in the meadows after being reborn at the Emain border keep). The party still counts it as a casualty until the leader fetches it.
- A siege muster no longer loses its army after ten minutes. The muster post of a group was remembered for ten minutes and its
  members counted as present only while it was remembered, so a muster that took longer (groups reach the frontier one by one
  through the transport) fell to one bot per group and never marched. The group's leader now renews it every turn.
- `RVR_RALLY_DELAY` no longer names bots that are already at the muster: the bots at the muster now report their progress toward
  the post, so the line appears only for a bot that is really not approaching. Log only, no behaviour change.
- New command `/setlevel <level>` (owner 2026-11-15): like `/level50` for any level from 1 to 50 (`/setlevel 12`). It only raises a level; `/level50` now uses the same code.
- New command `/level50`: it takes your character to level 50 at once, with the skill points of every level passed. It needs no
  trainer and no level 50 on the account; a character already at 50 is told so. Advance the class and train at your trainer after.
- The log now shows why an army does not gather. While a siege musters, `RVR_MUSTER_STATUS` (once a minute) lists each group as
  mustered/assigned and the regions its members are in, and `RVR_RALLY_DELAY` gives for each stalled member the region, the
  position it last moved to and its best distance (or "never-reported"). Diagnostics only: no behaviour changes.
- The Friar counts as a healer. For Albion, the dashboard's new bots now come two Clerics for every Friar (one third of
  the healers are Friars), and the autonomous RvR parties use a Friar for the healer place of eight. Albion's existing
  roster keeps its bots; new ones are Friars until the split is reached.
- A frontier party's leader that is gathering the party (holding before a pull, at the rendezvous, regrouping) while a
  member is still in a fight now walks to the member in a fight nearest to it and helps, and the party follows. A member
  counts for help while it is in real combat, or engaged without a real blow for less than two minutes.
- A bot of a gamebot group going through its buffs thinks every second, instead of every 4 to 10 seconds at the current
  population, for six seconds after each cast. A priest buffing eight members no longer takes about twice as long as a
  companion does.
- A buff that costs the caster concentration goes on a pet of the group only when no player, bot or companion is left to
  receive a buff the caster can cast now: the target choice takes a humanoid first, and the buff upkeep runs two passes.
  Buffs that cost no concentration and a caster's own pet buffs are unchanged.
- The dashboard's DELETE ALL BOTS and the delete of one bot, with the server stopped, also remove the guilds the gamebots
  founded (their keeps go back unclaimed) and every bot membership; player guilds and players are never touched.
- The dashboard's Options tab has two new boxes, MANA REGEN × and ENDURANCE REGEN × (0.1 to 50, decimals allowed, 1 is the
  original rate). They write the server properties mana_regen_amount_modifier and endurance_regen_amount_modifier, saved
  with the server fully stopped and used from the next startup.
- Quieter warn.log: eleven state notes that resolve on their own (PULL_HOLD, the RVR_STRAGGLER lines, RVR_RALLY_DELAY,
  RVR_MEMBER_TELEPORTED_TO_RENDEZVOUS, DEATH_ROUTE_REPLAN, CAPITAL_EGRESS_RECOVERY, ROUTE_POCKET_ESCAPE, GROUP_MEMBER_RECOVERED,
  GROUP_NO_SHOW, SIEGE_RAM_CREW) are now info lines in server.log; warn.log keeps what needs a look.
- The muster post of each rally group is proven once and kept in navmesh/muster-posts.json, read back at startup. Proving a
  post took 0.4-0.8 s of one game tick (it tests the post against every border point of its zone); a post already known now
  costs nothing. The file is used only if the navmesh folder and the algorithm version are the ones that wrote it, otherwise
  it is rewritten; deleting it is always safe.
- Your /spawn companions come back faster. When you release after dying, every dead companion of yours is released at once,
  without the 20 or 90 second wait and without waiting for the fighting to stop. A companion that dies while you are far away
  (another region, or more than 3,000 units) is released at once too, also while you are fighting. Gamebots are unchanged.
- A party no longer sets out while a member still has buffs to cast. At the muster, and when a regroup is over, the leader waits
  until every member has done a full buff scan with nothing left (3 minutes at most, and not at all once anyone fights). The caster-pet
  classes (Spiritmaster, Bonedancer, Enchanter, Cabalist, Sorcerer, Mentalist, Minstrel), which skipped the buff pass in every RvR party,
  now run it, and their pet upkeep, while their party waits. Log lines AUTONOMOUS_GROUP_BUFF_HOLD and AUTONOMOUS_GROUP_BUFF_HOLD_DONE
  (with the state of the members still buffing). A member standing still at the muster is no longer counted as travelling because of
  its activity text ("Traveling in group formation"), which skipped its cast-time buffs and kept the wait from ever ending before its cap.
  The wait is logged once, an empty scan counts for a minute, and the Minstrel and the Skald, who have no buffs to cast, never count.
- The Bard casts its concentration buffs: the song twist ran ahead of the buff pass on almost every turn, so it never reached them. For a
  gamebot of a song class (Bard, Minstrel, Skald), out of a fight, standing or walking, the twist is gone and only the speed song is kept;
  the twist is for fights.
- A Bonedancer's pets and its army (the commander and its sub-pets) are buffed by the Bonedancer alone: the healers and buffers of its
  party no longer cast their group and realm buffs on them. They spent minutes on a dozen pets and held the party at its muster.
- A Master Trainer (it teaches every class) stands at each realm's home border keep - Castle Sauvage, Svasud Faste and Druim Ligen -
  between the NPCs of the keep, facing the arrival pad. A level-50 bot trains at the Master Trainer of its own region first, then in the
  capital: a new bot trains where it enters the frontier instead of riding and teleporting to the capital and back, on a trip that
  eight of 660 gave up. The rows come from `tools/claude-version/add_border_keep_master_trainers.py` (server stopped, `restore` removes them).
- The unbuffed run speed of players and gamebots is 195 (it was 191), to see whether the client then shows a run and not a fast walk.
  `GamePlayer.BASE_RUN_SPEED` holds it; the client's 100% stays 191, so a player is sent 102%. A character saved with 191 runs at 195
  without its saved value being rewritten. Put 191 in the constant to undo it.
- Idle emotes: each bot waits 17 to 23 seconds standing still before it fidgets (it was a fixed 20), so bots that stopped together at a
  muster point no longer all fidget at the same moment.
- A bot can cross any door of its own realm's keeps, as a player can; before, only a bot with an RvR task could. About 20 Midgard bots whose
  task had just expired stayed shut inside Nottmoor Faste after it was retaken (108 route give-ups).
- Every gamebot and companion shows the same cloak model (557, the owner's Quartermaster's Ailin Cloak), whatever cloak it wears or buys; only
  what the client is sent changes, not the item. `AutonomousBotGuilds.BotCloakModel` holds it.
- ENTER REALM starts the client as `game.exe`, a copy of `game.dll` it keeps beside it, so AMD Adrenalin (which only takes a `.exe`) can hold a
  profile for the game. The copy is made again when `game.dll` changes; if it cannot be made, `game.dll` is started as before. The local
  travel input accepts both names.
- Removed the siege start roll (`SiegeStartChancePerMinute` and `SiegeStartAllowed`): nothing called it, so its numbers changed no siege. The pace of
  sieges is set by the patrol lock, the conquest gap and the spacing between openings.
- The pause between a realm's automatic assaults is 25 to 45 minutes (it was 25 to 70) and counts after any of them, a retake of its own frontier
  included, which now waits for it too (it went ahead at once, so a keep that changed hands was attacked again and again).
- Removed the extra 30 minutes a group wiped out in a siege stayed out of every event (`WipedWithdrawMilliseconds`): it still goes back to patrol,
  which lasts 20 to 45 minutes and already keeps it from opening an assault.
- Every stun gives the stun immunity, a summoned pet's too (it gave none, so a Theurgist's air pet could stun the same target again and again).
- `BOT_RELEASE` and `BOT_RELEASE_WALK` log lines say, for each release of a world bot, which conditions held it at the frontier keep and why it walked.
- The message sent to the guild when a keep guard dies counts the enemy bots in the area, not only the players (it said 0 with an army there).
- A bot on its own that releases in a frontier picks its next task from the keep, whatever its objective at that moment; it no longer walks to
  where it fell (Astra stood for good on the way). Between two RvR tasks the objective is not RvR, so 120 casualties in six hours still walked.
- A party whose leader stands inside a keep of its realm (a keep just taken) regroups on safe ground just outside the main gate, not on the leader near the
  lord: two parties stayed regrouping for one and two hours at Dun Crimthain and Caer Benowyc because the slots around the leader were not connected to its ground
  (`AutonomousKeepRegroupPoint`). If no connected point is found the regroup stays on the leader as before.
- A bot on its own takes no part in an assault, a defense or a relic escort (attack, third realm, defense, reinforcements): only a group formed
  beforehand does. The coordinator no longer forms parties of three or more from bots that answered a siege alone (`RVR_SIEGE_PARTY_FORMED`),
  since there are none.
- A bot lets go of a keep archer on the wall that it cannot hurt (no health lost for 90 seconds while it has not moved; ignored for 5
  minutes), like it already did with players and bots, and its pets drop the target with it. A group stood eight minutes under Caer
  Boldiam because its casters, leader included, kept fighting such an archer.
- The two healer places of an Albion party are filled in this order: Cleric + Friar, Cleric + Cleric, Friar + Friar, then a single Cleric,
  then a single Friar (the last two only when no second healer is found). AUTONOMOUS_RVR_ROSTER also reports clerics and friars.
- Friar builds: Rejuvenation 25 at least (it was 2 to 24 in five builds of nine), so every new Friar has the heal-over-time, the cures of
  poison and disease and a 235 heal; the Staff, Enhancement and Parry caps give up the points. The build that had no Staff gets 13. Friars
  that already exist keep their saved build.
- A level-50 bot made by the dashboard goes to its class trainer before its first objective. It had trained nothing and went into RvR
  first, with no spells or skills for its first two to three hours, until its first task boundary. It now spends its points at the
  trainer first (no town break on top of it; 30 minutes at most), then takes its objective from the goal settings. Log line
  AUTONOMOUS_FIRST_TRAINING. It is decided when the bot enters the world, so that it is not taken into a party first (87 of 660 were).
- Hibernian bots no longer get stuck at the door of their portal keep in Odin's Gate. Once out of the keep's
  inner door, the route they planned led back in to the keep yard and then out again, over and over, until they
  gave up and went home (47 bots and 292 give-ups in one test run). A planned route no longer starts by going back
  through a door the bot has just come out of when that leads no nearer its goal.
- Bots no longer fight things a player can't target. In Galladoria the Corrupt Primal of Fire leaves short-lived
  patches of fire behind it (they can't be targeted, resist nearly everything and burn out in six seconds), and
  nearly the whole raid by the Earthmenders was swinging at them instead of the Earthmenders and the primal; the
  Fire primal was given up at 99%.
- When only a handful of a raid fight its current target while many stand around it, up to a third of those already
  busy with something else now switch to it as well. Before, only idle raiders were called over until the target had
  gone untouched for three minutes, which never happens while a few keep chipping at it (Galladoria's Magical
  Earthmender: 2 of 207 raiders on it).
- The patches of fire Galladoria's Corrupt Primal of Fire leaves behind hit for less: 120 heat damage in a 300 radius
  every 2 seconds (was 220 in a 450 radius).
- Siege armies' healers go out to their dead. A fallen attacker now waits for a raise while one of its army's healers
  is within 5,000 (it was 2,000; with nobody that close it released after 20 seconds and walked back from its portal
  keep, about 185,000 units at Dun Dagda), healers out of the fight walk out to the dead on the field, and the realm's
  other RvR healers at the battle raise them too. At Dun Dagda most attackers fall on the slopes 3,000 to 4,500 below
  the keep, out of reach of the healers at the gate.
- Albion bots no longer get sent home to Camelot from beside their portal keep in Odin's Gate. A walled-in floor just
  south of the keep joins nothing; bots that ended up on it now step back into the keep yard and go on.
- Bots can now finish Caer Sidi: a bot raid killed the four horsemen and Apocalypse for the first time. The hidden
  controller that starts the horsemen's challenge only woke up for players, so it never noticed the raid waiting at
  its trigger (over a hundred bots stood there for half an hour with nothing happening). Hidden encounter controllers
  now always run, whoever is near.
- Galladoria's Olcasgean wakes for a bot raid once all four primals are dead. He slept on as a statue, because only his
  own brain starts the timer that wakes him, and bots never woke a monster that couldn't attack them. Raid bots now
  wake any scripted encounter boss near them, as a player would.
- A relic or keep army stays together on the march. When its leader stopped leading, the next one was simply the first
  marcher on the list, wherever it was; a straggler 64,000 units behind could take over, and the front of the army
  walked back to it (at Dun Dagda the siege then opened with 62 of 170 attackers there). The new leader is the marcher
  with most of the army around it. In the next test the army marched in 22 minutes and opened the siege with 161 at
  the keep.
- A siege army's healers stay behind the line. Those that can raise the dead no longer pick fights of their own in the
  melee: they step back from an enemy close to them and heal and raise their army from behind, and fight back only
  when they are hit. They used to fight in the front with everyone else and were always under attack or dead when
  their army fell, so no fallen attacker was ever raised at Dun Dagda.
- A group member that dies three times on its way to the group's meetup point counts as a no-show at once, and
  the group goes on without it, instead of waiting the full fifteen minutes (a low-level group was seen dying
  about 70 times near its meetup during one wait and then being dropped anyway). (From the
  chris4aker/OfflineDAoC-SocialExpansion fork.)
- Bots and companions use their area spells on two or more monsters (GitHub issue #17). Point blank spells (centred on
  the caster) were never cast at all, because of a range check that could not pass. Now:
  - Thanes, Reavers, Clerics and Shamans use their instant point blank spells when two or more monsters already in the
    fight are around them.
  - Wizards, Theurgists, Eldritches, Enchanters, Mentalists, Spiritmasters, Runemasters and Bonedancers cast theirs
    where they stand, or walk a short way in (up to 700 units) to reach two or more while their group holds the
    monsters and nothing is hitting them. A caster that is hit or interrupted waits 15 seconds, and two failures end
    it for that fight, so it never walks in and out in a loop.
  - An area nuke is chosen over a single nuke when its total over the monsters it hits is bigger.
  - No area spell is cast when it would also hit a mesmerized monster (waking it) or one not in the fight yet (pulling
    it).
  - Ground-targeted area spells land on the target; bots never set a ground target, so these always failed.
- Every class with a mesmerize or stun now controls adds, not only Bards: a monster attacking the group that nobody
  is killing gets mesmerized (an area mez only where it cannot reach the monster being killed), and a stun protects
  someone an add is hitting while they fight something else. The instant mez and stun with a ten-minute reuse are kept
  for three or more adds. Healers, Clerics and Druids in a group never did this, because their support turn cancelled
  any harmful spell; they now do, after heals, and keep a quarter of their power for healing.
- Augmentation Healers cast Celerity while a melee groupmate is fighting in melee without it. The buff choice had no
  place for it, so it was never cast.
- Cabalist, Enchanter and Spiritmaster bots and companions use their pet focus damage shield again. It had been
  turned off because a bot shielding its pet stood still for good: every later spell was queued behind the shield's
  channel. Now a bot's next spell ends the channel, as a player's does, and the shield is used as a player uses it:
  only while a monster is hitting the pet (the pet tanking, as when soloing), in a fight that will last, with nothing
  hitting the caster and power to save. It is dropped two seconds after nobody hits the pet any more (and so when the
  fight ends), when the caster has to move or is hit, and for heals or a mez, and the bot carries on.
- A monster's area spell that recasts itself from each target it lands on (Lydsyg's disease in Iarnvidiur's Lair)
  could fill the server's memory against a large raid until it stopped. A monster can no longer ask for the same
  instant spell on the same target within a second, queue it twice, or hold more than 16 casts. (From the
  chris4aker/OfflineDAoC-LivingServer fork.)
- Reaver bots no longer stand in place. Starting a pulsing spell ends the others, so a Reaver's three auras (damage,
  armor and melee curse) cancelled each other every turn; a Reaver now runs one aura at a time, and ends it when it
  would hit a mesmerized monster or one not in the fight, or three seconds after nothing in the fight is in reach.
- Bots leave mesmerized and rooted monsters alone while something else is fighting them: a mesmerized monster, or one
  held by a root that damage breaks, is not chosen as a target and a bot's pet is moved off it; area spells will not
  reach one either. When every monster left is held, the bots break one and carry on. Single-target fights are as
  before.
- Bot raids no longer stall on a scripted boss that is immune outside its tether. On Albion's way to Summoner's Hall,
  Lieutenant Meade in the Hall of the Corrupt takes no damage once pulled away from his spot, and the raid fought him
  until its four hours ran out; bots now stop and lead such a boss home, as they already did for the epic bosses.
- A raid rally no longer gives up while its bots are still arriving: someone arriving with less than ten minutes left
  gives the rally ten more minutes, up to thirty minutes past its deadline. The 200 needed to start are unchanged.
- Bots spread over a zone's camps instead of crowding a few (84 level 19 to 23 bots shared four brown bear and moor
  wolf camps in Cornwall while other camps stood empty). A camp now counts as crowded when its bots outnumber half its
  live monsters (two bots always fit); bots choose among the uncrowded camps while any is left, and only then the
  least crowded ones. No monster was added or moved.
- Tank bots look after their group the way players do. Protect sits on the group's healer (or on the squishy member
  being hit), Guard covers the squishiest member a monster is hitting in melee while the tank has a shield up, and
  Intercept takes the blows for one below half health next to the tank, on its one-minute reuse. Taunting is as before.
- Siege weapons can be summoned in the battlegrounds as well as the Frontiers, and bots attack an enemy realm's keep
  doors, so battleground keeps can be taken.
- Siege results say how a siege ended. Sieges that ended any other way than captured, defended or a failed rally were
  all logged as "Ended (unconfirmed)"; they now show "Timed out", "Ended: keep no longer a target" or the reason given.
- A Necromancer bot's servant no longer stands still forever on a command that never finished. Out of combat, a
  servant command still waiting after ten seconds is dropped and the servant carries on.
- Bots can list up to three items on the Realm Exchange at a time (was one).
- Siege musters, marches, repels and the four-hour cap now run on the live clock. The first time check overflowed and
  stopped every later one from running. (Found by the stefanrows/OfflineDAoC fork; from the
  chris4aker/OfflineDAoC-LivingServer fork.)
- Long runs no longer slow down from effects that never end: an effect that ended before it started, an ending effect
  its owner had already dropped, and effects on deleted monsters or pets (a deleted Sluaghbinder pet's Cairn Boneplate
  kept pulsing) are now removed. (From the rambodolphin13/OfflineDAoC and chris4aker/OfflineDAoC-LivingServer forks.)
- The server no longer leaks memory on pathfinding (about 250 MB an hour on the fork's runs): route queries are now
  shared per zone instead of kept forever for every thread, and freed when a zone unloads. Bot logins no longer leak
  a system handle each (about 1,500 an hour). (From the chris4aker/OfflineDAoC-LivingServer fork.)
- No more lag spikes near medallion merchants ([issue #25](https://github.com/shadowofze/OfflineDAoC/issues/25)). A
  bot far from its merchant ran up to 18 failing route searches every 15 seconds; it now searches only within 2,000
  units of the merchant, walks toward it from farther away, and waits 30 seconds after a failed search. (From the
  chris4aker/OfflineDAoC-LivingServer fork.)
- Torst no longer disappears when he summons his eddies (the summon threw an error and the server removed him), and
  a bot letting go of a siege weapon no longer throws an error in the siege timer. (From the
  chris4aker/OfflineDAoC-LivingServer fork.)
- Bots no longer buy Darkness Falls seal gear with coin, and spend their seals instead. A bot shopping at the nearest
  merchant could pick a seal merchant and pay the seal price in copper (15 to 51 copper for seal gear), while the
  seals it looted sat unused in its bags. Bots now only buy with coin from merchants that sell for coin (never seal,
  Atlantean glass, aurulite or bounty point merchants). In Darkness Falls a bot that isn't grouped walks to its own
  realm's seal merchant and pays in seals for an upgrade it can afford, and wears it; while a dearer upgrade is still
  ahead it saves for it, and with nothing left to save for it buys the most valuable seal item it can and sells it or
  posts it on the Realm Exchange like any other loot. Applies to every server (normal mode).

**Dashboard**
- Web dashboard on a phone (owner 2026-11-18): under 700 pixels the tabs are a menu behind a button fixed at the top (it shows the open tab); the header is compact (REFRESH beside the name, the cards in three columns); the choices of the maps share the width of a row (short labels) and the places scroll sideways; UNLOCK ACTIONS and the actions are not shown; DOWNLOAD CLIENT is hidden; a tap on a dot of the map or on a cut Activity text shows the whole text (a phone has no mouse pop-up). The desktop is unchanged.
- Web dashboard, maps: no black frame (the zone pictures stand on the page); one scale for every map on a computer, the zone size of Albion's frontier in the window, so the maps can be compared (a larger map scrolls sideways); on a phone each map fits the screen width; more space above the map and between the map and the legend.
- Web dashboard, Realm Events: the Forces column keeps its lines and wraps, so the table is not wider than the page.
- Web dashboard as an app on the iOS (and Android) home screen: icon (`apple-touch-icon.png`, `icon-192.png`, `icon-512.png`), `manifest.webmanifest` and the meta tags (name, full screen, theme colour). The files are never cached (`no-store`); an app kept in the background loads them again when it comes back after 5 minutes.
- Client zip: `CREATE DESKTOP SHORTCUT.cmd` next to `START CLIENT ONLY.cmd` makes the shortcut "Offline DAoC" on the desktop of whoever runs it, with the program's own icon.
- Client-only program (owner 2026-11-18): the small window of a computer that only plays is now a program of its own, `OfflineDaoc.Dashboard.Desktop.Client.exe` (project `OfflineDaoc.Dashboard.Client`), with its own .NET (self-contained, Windows x64: nothing to install; no web service, no database, no server code). It replaced the `--client` mode of the dashboard. The dashboard serves it to the local network as a zip: **DOWNLOAD CLIENT** in the web dashboard (`GET /api/v1/client-package.zip`, no key, read only) gives the folder `dashboard` to put next to `client-opendaoc`, a `START CLIENT ONLY.cmd` next to it, and a `server-address.txt` with the address the browser used. The install builds it and mirrors it to `runtime\dashboard-client`.
- Dashboard: the window cannot be closed while the server is running or loading (a message asks to stop it first with STOP SERVER): the server writes into the window's pipes and only the dashboard can stop it cleanly.
- Dashboard: closing the window with the web service on no longer leaves the process hanging. The close waited for the service to stop on the window's own thread, and the stop needed that thread to finish; it now stops the service on another thread and waits at most 5 seconds.
- Web dashboard, MAPS tab (owner 2026-11-18), refinements: a bot is orange with the colour of its realm as the border; bots close together (0.4 of a block) are one marker with their number, and a marker that mixes realms shows crossed swords (a fight) with the names in its pop-up; players close together are one gold marker with their number and a list of names, realms, classes and levels in its pop-up. The legend is aligned (a clash with the `group` class of the Groups tab made the markers oval).
- Web dashboard, lists with pages (Active Population, Active RvR, Realm Records, Realm Exchange): the sort of a column now runs in the dashboard on the whole list, before it is cut into pages (owner 2026-11-18). Before, a click on LVL only reordered the 200 bots on screen, so new level 1 bots seemed to be missing. `sort` and `desc` are new parameters of `/population`, `/rvr`, `/records` and `/exchange/listings`; the records store takes them too, from a fixed list of columns.
- Web dashboard: the search of every list runs when SEARCH or Enter is pressed, not while typing (the list was redrawn after 0.3 seconds and the cursor left the box). The Activity column of Active Population and the Current objective column of Active RvR are narrow, wrap, and show only what comes before the first colon, the whole text in the mouse pop-up.
- Web dashboard, ACTIONS: START SERVER and STOP SERVER follow the state of the server (start only when stopped, stop only when it runs or starts, both off during a start or stop asked from the page). In OPTIONS and GOALS the numbers are read-only while the server runs (the lists and boxes are greyed out, the save buttons off), and the number fields use the page's colours.
- Web dashboard, MAPS tab (owner 2026-11-18): where the bots and the players were at the last refresh, on the game client's own zone maps. One tab per realm, and in each a choice of frontier, classic zones or Shrouded Isles (the frontier is the four zones that hold keeps), plus the dungeons and other places that have somebody in them. The server's bot snapshot now carries each bot's and each player's region and position. The maps are converted from the client's files (`ui\custom\Maps`, read only) when first asked for; nothing is copied into the project.
- Web dashboard, phase 1 (owner 2026-11-18): the dashboard can serve its tabs to a browser on the local network, read only (port 10350, off by default,
  never in `--client`; the OPTIONS tab has the box). Population, groups, RvR, frontiers, events, records, exchange, options and goals, with REFRESH
  as a button of the page; no server log. The services and the page are in the dashboard (`Web\`, contract in `openapi.yaml`). The dashboard now needs
  the ASP.NET Core Runtime on every computer that starts it.
- Web dashboard, phase 2 (owner 2026-11-18): the actions of the dashboard's buttons, off until the OPTIONS tab's "Web actions" box is ticked: start and stop
  the server, create bots (8 or 80), delete one bot or all, teleport to a bot, start, reset and stop events, save the options and the bot goals, reset keeps
  and relics, delete the records. One random key made by the dashboard (COPY and REGENERATE in the OPTIONS tab), a typed confirmation for the destructive
  ones, five wrong keys block an address for five minutes, one action at a time, a log of the actions. The events tab sends through one shared piece of
  code (`RealmEventCommands`). The web dashboard also has the logo and the icon of the dashboard.
- Creating bots (owner 2026-11-18): a click of a realm's + button makes 8 bots (a full party; it was 5) and Shift or Ctrl + click makes 80 (it was 10 and 100).

**World**
- The 13 bounty point merchants are gone (Albion 5, Midgard 3, Hibernia 5): this server gives no bounty points, since a
  gamebot kill pays realm points only and a keep lord's bounty value is zero. Their NPC templates, item lists and items
  stay. Script: `tools/claude-version/remove_bounty_merchants.py`; it changes the database it is run on and has a restore.
- Fewer warnings at every start (692 down to about 520), by scripts that each take a backup and have a restore:
  `fix_merchant_item_orphans.py` (merchant rows pointing at items that do not exist: 1,885 relinked, 1,251 removed),
  `fix_startup_dead_rows.py` (21 equipment rows with an invalid slot and 7 starter items that do not exist) and
  `remove_region_233.py` (a second Summoner's Hall that could not be entered: 111 mobs; the one played is region 248).
- Bring A Friend reaches as far as on Dawn of Light, and only monsters in sight come. Friends came from up to 1,500
  units for a full group (450 plus 150 for each other member), through walls and from the next room; in Cardova's
  first room they came from other rooms and hallways. Now friends come from within 2/5 of the pulled monster's aggro
  range (200 units for most monsters), in a dungeon from 250 units for one attacker plus 150 for each other (up to
  1,000) with the nearest first, and only if they can see the pulled monster. How many come still depends on the size
  of the group. A monster that came as a friend, or one already in that fight, brings no friends of its own for two
  minutes, so a pull brings one round of adds instead of a chain across the room.
- Monsters with no faction bring friends again: their own kind. Bring A Friend only counted monsters of the same or an
  allied faction, and two thirds of the aggressive monsters in the game have no faction, so they never brought anyone,
  whatever the size of the group (Midgard's frore liches, windswept wraiths and chillsome wights, for example). A
  monster with no faction now brings others of the same name that have no faction either, the way wraiths brought
  wraiths; monsters with a faction work as before. The server setting baf_same_name_without_faction turns it off.
- The Huntsmen and Woodsmen of Campacorentin Forest patrol the roads in pairs again instead of standing still. Period
  sightings show a Huntsman and a Woodsman together all along the forest's main roads; each Huntsman now walks one
  stretch of road up and down with a Woodsman at his side, along the same road the horse routes take.
- Helmets that showed nothing on the head now look like a normal helm. Fifteen helmet looks have no head model in the
  game client at all, so the client drew nothing when one was worn; the commonest was the Albion cloth cap (most random
  Albion cloth caps rolled it), along with crowns, circlets, a leather cap and the Dragonsworn full helms. Every such
  helmet now uses its realm's usual helm for its armour type (Albion cloth caps the plain Albion cloth helm), random
  helmets no longer roll them, and the ones already in the game were changed.
- A door the server has no record of opens again when you use it. Such a door is opened by a stand-in that the
  server makes on the spot, but the stand-in started out already open, so opening it changed nothing and the
  door stayed shut. The server log now also names any door it doesn't know (DOOR_NOT_IN_DATABASE), so missing
  ones can be found and added.
- NPCs no longer flicker twice after every teleport. The server resent everything in sight twice after a teleport or
  region change; it now resends once, and only what it sent while your client was still loading.
- More Albion helmets that showed no face now show one: the chain coif family (11 looks, for example the alloy mail
  coif) and the leather helm family (16 looks, for example the cured siluric leather helm, with the cloth helm and
  chain helm stand-ins). Only how they are drawn changes.
- Ten Minstrel songs show their own icons. The speed songs (Motivational Chant to Motivational Anthem) carried the
  Skald's Song of Travel icons and the power songs (Song of Power to Song of Empowering) the Bard's Rhyme icons.
- Ordinary bounties no longer send you after named monsters.
- A second resurrection offer no longer cancels the first. Accepting it said "No one is currently trying to resurrect
  you" (a Druid gamebot cast ten rezzes with no result), and an offer that ran out was later taken as a decline. Now
  one offer is open at a time, and only the one you are looking at can be accepted or declined. (From the
  chris4aker/OfflineDAoC-LivingServer fork.)
- Clicking PLAY twice no longer drops you at "Entering the world": a second world entry while the first is still
  loading is ignored. (From the chris4aker/OfflineDAoC-LivingServer fork.)
- "You must wait 0 seconds" now shows the real wait, rounded up to whole seconds. (From the
  chris4aker/OfflineDAoC-LivingServer fork.)
- Quest names match whatever their case, so a quest whose name is written differently in two places still starts and
  finishes. (From the lometur/HearthDAoC fork.)
- Trials of Atlantis regions are switched off as the server settings always meant. disabled_expansions is written in
  the client's expansion numbers (Trials of Atlantis 3, Catacombs 4...), but the region check compared it with the
  Regions table's own numbers (Trials of Atlantis 2), so the Trials of Atlantis regions, and the Atlas event regions
  filed under it, stayed loaded; only Catacombs and Darkness Rising were off. Nothing reachable is lost: no zone line
  leads there and no player or bot was in them. Applies to every server (normal mode).
- Necromancers can be created again. The disabled_classes setting held the Disciple, the class a new Necromancer
  starts as, so the server refused new Necromancers (any race; Britons were the ones reported) for normal accounts,
  while GM accounts, which skip that check, could still make one. Necromancer is a Shrouded Isles class. This is a
  setting in the game database: new release databases carry the fix, and an existing install can run
  tools/claude-version/enable_necromancer_creation.py once with the server stopped (it backs up the database first).
  Applies to every server (normal mode).
- The classes and races the server settings switch off are refused on the original client too. Ranges in the
  disabled lists (Catacombs classes "58-62", races "16-21": Half Ogre, Frostalf, Shar and the Minotaurs) were never
  read as ranges at character creation or by trainers, so the original client could still make them while the new
  client already hid them. Characters that already exist are unchanged. Applies to every server (normal mode).
- Salvaging a jewellery-type (magical) item no longer turns it into a cloth item. Its type was changed for the
  salvage calculation and never changed back, so an item whose salvage was cancelled stayed cloth. Applies to every
  server (normal mode).
- 68 classic quest rewards now carry real 1.65 stats. When the classic quest rewards were added, 53 got made-up stats
  because no period page was found, and others lost bonuses the item builder couldn't read. Fixed:
  - 20 made-up rewards have a real Allakhazam page under another spelling and now use it: level, armour or damage and
    speed, and bonuses (for example Gurz, Avalon's Defender Boots, Devastation, the Viraniel's belts).
  - 23 more made-up rewards take the bonuses of a real sibling (another piece of the same set, or the same reward
    made for another class), with the item's own weapon skill (for example Kiss of Death, now Thrust +5, Parry +4;
    the Stoneheart weapons from the Troll's weapons).
  - 2 made-up belts that were stronger than any real reward of their level were brought down to the period range.
  - 23 rewards get back real 1.65 bonuses that were lost: Smiting, Soulrending, Arboreal Path, Light and Mana skills,
    and the staves' elemental, Body, Mind and Spirit focus levels.
  - Later bonus forms were turned back into the 1.65 ones (Power Pool % into Power, All Archery into the realm's bow
    skill); Catacombs class bonuses were not added.
  - Existing installs: run tools/claude-version/fix_quest_reward_stats.py once with the server stopped (it backs up
    the database and only changes rows that still hold the old values). Applies to every server (normal mode).

**Companions and commands**
- `/mobs`: the monster names are links (owner 2026-11-16). The list opens as a popup message instead of the detail window, which has no links; a click on a name is answered by the same code as `/tele mob <name>`. Not checked in game: whether the client sends the click with no target selected.
- When you attack an enemy player or gamebot (not a monster or a pet) and none of your attacking companions is fighting
  it, the one nearest to it joins you, whatever /defensive says, and stays on your target for as long as you keep
  attacking it, over its own aggro, whoever attacks it and group protection; its pet follows. A companion that is not in a
  fight is chosen first. Healers and buffers never are.
- The /cpassist, /cpstop and /cpbuff commands are gone (the assist above replaces /cpassist; the retreat and the fast
  buff round of the other two went with them).
- /spawn specs opens a menu like /spawn that lists every class of your realm with its builds, such as
  [Healer (Mending)] [Healer (Augmentation)] [Healer (Pacification)]; click one to add that companion. /spawn healer
  augmentation does the same from a macro, and /spawn healer still picks a build at random. Each build is named after
  the spec line it really trains highest; melee builds are named by their weapon setup (One Handed and Shield, Two
  Handed, Celtic Dual, Hand to Hand, Left Axe).
- Companions with Stealth hide when you stealth and come out when you do, or when they are drawn into a fight. They
  follow the same rules you do (not in combat or casting, not too close to an enemy), a Minstrel stops its songs first,
  and while hidden they cast nothing but heals.
- /tc always takes you to your capital's Realm Exchange. /transfercorpse also claimed /tc, so the server reported an
  error at every start and the two could swap. /transfercorpse keeps its full name. (From the lometur/HearthDAoC
  fork; Nikse77 and chris4aker found the same clash.)
- /spawn Clerics, Druids and Healers stand and heal during a fight instead of walking back to their place in the
  formation between heals, follow you again three seconds after it, or at once if you get more than 1,500 units away,
  and no longer walk away from you to heal or buff someone. (From the Nikse77/OfflineDAoC fork, branch mod-0.37.)
- Companions' pets follow their own owner's target. When you sent your pet in, every companion's pet switched to your
  pet's target; now your pet attacking starts the fight for companions not yet in one, as a damage spell does, and a
  companion already fighting keeps its own target, and so does its pet.
- Companions and their pets leave your crowd control alone. Your mesmerize, stun or root no longer sends the group at
  that monster: they join the fight on another monster that is fighting the group, and the one you are holding is
  left alone even before the spell lands.
- Spell casters' builds are named after the class's own spell line, for example Sorcerer Telekinesis, Disorientation
  and Domination, Theurgist Abrasion, Refrigeration and Vapormancy, Cleric Rebirth, Guardian Angel and Terrible Hammer.
  The trainer's name (Matter Magic and so on) still works when typed.
- /spawn specs now offers builds for the classes that had only one. Their existing variants are listed by the line
  they train highest (Infiltrator Critical Strike, Dual Wield, Slash, Thrust; Nightshade Critical Strike, Celtic Dual,
  Blades, Piercing; Ranger Pathfinding, Recurve Bow, Celtic Dual; Berserker Left Axe or a weapon; and the same for
  Minstrel, Scout and Valewalker), and four builds were added: Death Servant Necromancer, Soulrending Reaver (flail
  and shield), Regrowth Bard and Spear Hunter. Existing builds and the bots already playing them are unchanged.

**The original client**
- The character creation screen no longer shows the Atlas freeshard's "Class / Race Combination:
  https://planner.atlasfreeshard.com" line across its top; that strip is now the same plain stone as the other
  pregame screens. Only the creation screen's picture in `pregame/pregame.mpk` changed; the original is kept in
  `runtime/client-opendaoc/app/backups/no-atlas-planner-text-20261030/` (tool: `source/tools/remove_atlas_planner_line.py`).

**Credits**
- Thanks to chris4aker's Living Server fork
  ([chris4aker/OfflineDAoC-LivingServer](https://github.com/chris4aker/OfflineDAoC-LivingServer), formerly
  OfflineDAoC-SocialExpansion) for the fix for groups waiting on members that keep dying on the way to their meetup,
  the boss recast guard, and three new-client fixes: the FACE / FOLLOW / STICK buttons, the server's target changes
  (/target, /assist) and abilities on the quickbar.
- Thanks to the [Nikse77/OfflineDAoC](https://github.com/Nikse77/OfflineDAoC) fork (branch mod-0.37) for the /spawn
  healer fixes.
- Thanks to lometur's [HearthDAoC](https://github.com/lometur/HearthDAoC) fork (Thomas Farral) for the /tc fix and
  the quest names that match whatever their case; Nikse77 and chris4aker found the same /tc clash.
- Thanks to chris4aker's Living Server fork (release v1.1-beta) for the memory and handle leak fixes, the issue #25
  merchant lag fix, the resurrection offer fixes, the world-entry guard and the new client's one-click PLAY, and the
  Torst, wait seconds and siege weapon fixes.
- Thanks to [stefanrows/OfflineDAoC](https://github.com/stefanrows/OfflineDAoC) for finding the siege timer overflow.
- Thanks to [rambodolphin13/OfflineDAoC](https://github.com/rambodolphin13/OfflineDAoC) for the effect leak fix.
