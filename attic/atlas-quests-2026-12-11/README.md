# Atlas daily quests - removed 2026-12-11

These 60 files are the custom Atlas daily/weekly/monthly quests removed from the server build on 2026-12-11 at the owner's request. They are kept here, uncompiled, so they can be restored or reactivated later.

- Original path: `source/server/GameServer/scripts/quests/AtlasQuests/DailyQuests/`
- Kept path: `repo/attic/atlas-quests-2026-12-11/DailyQuests/`
- Groups: Realm Logistics, Bone Collector, Advisor to the King, Spectre of Death, Atlas Logistics.
- The three `[Memorial]` quests (`HelpSirLukas.cs`, `PlayTheLastSong.cs`, `PowerOfNature.cs`) were not moved; they remain in `AtlasQuests/`.

## Restore or reactivate

1. Copy the wanted file(s), or the whole `DailyQuests` folder, back to
   `source/server/GameServer/scripts/quests/AtlasQuests/DailyQuests/`.
2. Rebuild/install the server. The project uses SDK globbing, so no `.csproj` edit is needed; the `.cs` files are compiled into `GameServer.dll`.
3. Restart the server.

Restore only the wanted files to reactivate only those quests.

## Database

No database rows need to be restored for these 60 quests: their quest NPCs are script-created and were not saved, and there were no active `Quest` rows for them at removal. The quest givers reappear at their scripted coordinates when their scripts are restored.
