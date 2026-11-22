"""Owner 2026-11-22: the 280-bot roster of each realm came out with one Healer too many and one melee attacker too few:
Albion had 71 healers and 104 attackers, Midgard 71 healers and 69 attackers; Hibernia was exact. This changes one Cleric
of Albion into an Armsman and one Healer of Midgard into a Berserker, with the level-50 loadout of the new class; the name,
race and BotId stay. The old bot row and inventory are kept in a small json beside the database, not a copy of the database.

    python -I fix_roster_healer_offset.py            (server must be stopped; applies)
    python -I fix_roster_healer_offset.py restore    (puts the old bots and gear back)
    python -I fix_roster_healer_offset.py --db PATH  (another database file)
"""
import datetime
import json
import os
import sqlite3
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
BACKUP = os.path.join(os.path.dirname(DB), 'fix_roster_healer_offset.old.json')

# (realm, source class, target class, target name, valid target races, healers before, target bots before)
TARGETS = [
    (1, 6, 2, 'Armsman', {1, 2, 3, 4, 13}, 71, 23),
    (2, 26, 31, 'Berserker', {5, 6, 7, 14}, 71, 17),
]
HEALER_CLASSES = {1: (6, 10), 2: (26,), 3: (47, 46)}


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    if not os.path.exists(DB):
        sys.exit(f'Database not found: {DB}')

    con = sqlite3.connect(DB, timeout=10)
    con.row_factory = sqlite3.Row
    if 'restore' in sys.argv:
        restore(con)
        return
    apply(con)


def restore(con):
    if not os.path.exists(BACKUP):
        sys.exit(f'No backup to restore: {BACKUP}')
    old = json.load(open(BACKUP, encoding='utf-8'))
    with con:
        for entry in old['bots']:
            bot = entry['bot']
            con.execute(
                '''UPDATE offline_world_bots
                   SET ClassId=?, ClassName=?, InventoryRevision=?, LastUpdateUtc=?,
                       SerializedSpecs=?, SerializedBuildPlan=?, UnspentSpecPoints=?,
                       SerializedAbilities=?, SerializedCraftingSkills=?
                   WHERE BotId=?''',
                (bot['ClassId'], bot['ClassName'], bot['InventoryRevision'], bot['LastUpdateUtc'],
                 bot['SerializedSpecs'], bot['SerializedBuildPlan'], bot['UnspentSpecPoints'],
                 bot['SerializedAbilities'], bot['SerializedCraftingSkills'], bot['BotId']))
            owner = f"offlinebot:{bot['BotId']}"
            con.execute('DELETE FROM Inventory WHERE OwnerID=?', (owner,))
            for item in entry['inventory']:
                columns = ','.join(item.keys())
                marks = ','.join('?' * len(item))
                con.execute(f'INSERT INTO Inventory ({columns}) VALUES ({marks})', tuple(item.values()))
            print(f"restored {bot['Name']} (BotId {bot['BotId']}) to {bot['ClassName']}")
    os.remove(BACKUP)
    print(f'restored {len(old["bots"])} bots; backup removed')


def apply(con):
    if os.path.exists(BACKUP):
        sys.exit(f'A previous change is recorded in {BACKUP}; run restore first.')
    now = datetime.datetime.now(datetime.timezone.utc).strftime('%Y-%m-%d %H:%M:%S')
    backup = {'bots': []}
    with con:
        for realm, source, target, target_name, races, expected_healers, expected_target in TARGETS:
            healer_marks = ','.join('?' * len(HEALER_CLASSES[realm]))
            healers = con.execute(
                f'SELECT COUNT(*) FROM offline_world_bots WHERE IsRetired=0 AND Realm=? AND ClassId IN ({healer_marks})',
                (realm, *HEALER_CLASSES[realm])).fetchone()[0]
            target_count = con.execute(
                'SELECT COUNT(*) FROM offline_world_bots WHERE IsRetired=0 AND Realm=? AND ClassId=?',
                (realm, target)).fetchone()[0]
            if healers != expected_healers or target_count != expected_target:
                sys.exit(f'Realm {realm}: expected {expected_healers} healers and {expected_target} target bots, '
                         f'found {healers} and {target_count}; nothing changed.')

            race_marks = ','.join('?' * len(races))
            row = con.execute(
                f'''SELECT * FROM offline_world_bots
                    WHERE IsRetired=0 AND Realm=? AND ClassId=? AND Level=50 AND RaceId IN ({race_marks})
                    ORDER BY BotId LIMIT 1''',
                (realm, source, *sorted(races))).fetchone()
            if row is None:
                sys.exit(f'Realm {realm}: no level-50 {row_name(source)} with a race valid for {target_name}.')

            bot = dict(row)
            owner = f"offlinebot:{bot['BotId']}"
            inventory = [dict(item) for item in con.execute('SELECT * FROM Inventory WHERE OwnerID=?', (owner,))]
            backup['bots'].append({'bot': bot, 'inventory': inventory})
            json.dump(backup, open(BACKUP, 'w', encoding='utf-8'), indent=1)

            con.execute('DELETE FROM Inventory WHERE OwnerID=?', (owner,))
            con.execute(
                'UPDATE offline_world_bots SET ClassId=?, ClassName=?, InventoryRevision=InventoryRevision+1, LastUpdateUtc=? WHERE BotId=?',
                (target, target_name, now, bot['BotId']))
            cur = con.execute(
                '''INSERT INTO Inventory
                       (Inventory_ID,OwnerID,ITemplate_Id,SlotPosition,Count,Condition,Durability,LastTimeRowUpdated)
                   SELECT lower(hex(randomblob(16))),?,l.TemplateId,l.SlotPosition,1,t.MaxCondition,t.MaxDurability,?
                   FROM offline_level50_loadouts l JOIN ItemTemplate t ON t.Id_nb=l.TemplateId WHERE l.ClassId=?''',
                (owner, now, target))
            if cur.rowcount < 15:
                sys.exit(f'Realm {realm}: the level-50 {target_name} loadout is missing or incomplete; nothing changed.')
            print(f"realm {realm}: {bot['Name']} (BotId {bot['BotId']}, {bot['RaceName']}) {bot['ClassName']} -> {target_name}; "
                  f"inventory {len(inventory)} -> {cur.rowcount} items")
    json.dump(backup, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    print(f'backup in {BACKUP}')


def row_name(class_id):
    return {6: 'Cleric', 26: 'Healer'}.get(class_id, f'class {class_id}')


if __name__ == '__main__':
    main()
