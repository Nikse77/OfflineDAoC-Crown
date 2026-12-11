# Midwinter festival

Upstream: [joej/opendaoc-seasonal](https://github.com/joej/opendaoc-seasonal/tree/main/midwinter),
`midwinter/Midwinter.cs`. Author: joej. Licence: GPL-2.0-or-later, see the header of `Midwinter.cs`.

In Offline DAoC Crown this file is compiled into `GameServer` from this folder. Do **not** copy it
into `runtime/server/scripts` as well: the event would load twice. The season starts on **8 December**
(this fork; upstream starts 15 December) and ends on 6 January.

From 8 December to 6 January each capital gets a decorated tree, a Yule fire and Jack Frost. Every
account can take one gift a day; a gift opens into a housing decoration (wall, floor or garden), a
keepsake ornament or a little money. A gift on every day the server was up during the season earns a
gold ornament. It is cosmetic: no stats, combat, XP or loot changes, and no client patch. The models
are already in the 1.127/1.130 client.

The first start creates item templates with ids starting `midwinter_` and claim rows in the
account/character custom params; tree placements and the days the server was up are kept in
`config/midwinter-state.txt`. Back up the database before the first start.

GM commands:
- `/midwinter status`
- `/midwinter tree here [alb|mid|hib]`
- `/midwinter remove <alb|mid|hib>`
- `/midwinter date <yyyy-mm-dd|clear>` (preview/testing)
- `/midwinter reset` (forget your claims this season)

The trees use retail's capital spots. If a capital differs, stand where the tree should be and use
`/midwinter tree here`.
