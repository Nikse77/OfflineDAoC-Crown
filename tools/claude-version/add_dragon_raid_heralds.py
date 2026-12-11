"""Owner 2026-12-11 (dragon raid plan, C6): puts a Dragon Raid Herald (DOL.GS.Scripts.DragonRaidHerald) beside the town teleporter of
each realm's dragon raid hub - three heralds, at the owner's coordinates (/gloc in game). Through it the realm's High King calls
the raid on the realm's own dragon. Each is a copy of a guard row of its realm (Veteran Guardsman, Sentry, Celtic Guardian: model,
size and equipment), with its own name and class, no NPC template (it would rename it), no brain and no aggro, level 100.

    python -I add_dragon_raid_heralds.py            (server must be stopped)
    python -I add_dragon_raid_heralds.py restore    (removes the rows it added)
    python -I add_dragon_raid_heralds.py --db PATH  (another database file)
"""
import json, os, sqlite3, subprocess, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'add_dragon_raid_heralds.backup.json')
CLASS = 'DOL.GS.Scripts.DragonRaidHerald'
GUARD = 'DOL.GS.GameGuard'
NAME = 'Dragon Raid Herald'
# (realm, guard name, guard model, guard equipment template, region, x, y, z, heading): the owner's spots (2026-12-11).
HERALDS = [
    (1, 'Veteran Guardsman', 28, '3c54f3be-84fa-4384-bc42-9e7a7afb3a8a', 1, 369510, 680068, 5500, 2451),   # Yarley's Farm
    (2, 'Sentry', 156, 'MidSentry3', 100, 712538, 924001, 5037, 1179),                                    # West Skona
    (3, 'Celtic Guardian', 308, 'ea13620b-650c-4763-90f2-664eb858f233', 200, 334820, 720069, 4296, 21),   # Innis Carthaig
]


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        if not os.path.exists(BACKUP):
            sys.exit('Nothing to restore.')
        ids = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            n = con.execute(f"DELETE FROM Mob WHERE Mob_ID IN ({','.join('?' * len(ids))})", ids).rowcount
        os.remove(BACKUP)
        print(f'removed {n}')
        return
    if con.execute('SELECT 1 FROM Mob WHERE ClassType=?', (CLASS,)).fetchone():
        sys.exit('Dragon Raid Heralds are already there.')
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    rows = []
    for realm, guard_name, model, equipment, region, x, y, z, heading in HERALDS:
        guard = con.execute('SELECT * FROM Mob WHERE ClassType=? AND Realm=? AND Name=? AND Model=? AND EquipmentTemplateID=? '
                            'ORDER BY Mob_ID LIMIT 1', (GUARD, realm, guard_name, model, equipment)).fetchone()
        if guard is None:
            sys.exit(f'{guard_name} (realm {realm}, model {model}) not found.')
        row = dict(zip(cols, guard))
        row.update(Name=NAME, ClassType=CLASS, Flags=(row['Flags'] or 0) | 16, Mob_ID=str(uuid.uuid4()), Brain='', Level=100,
                   NPCTemplateID=-1, AggroLevel=0, AggroRange=0, RoamingRange=0, PathID='', PackageID='', Guild='Herald of the High King',
                   Region=region, X=x, Y=y, Z=z, Heading=heading, LastTimeRowUpdated='2026-12-11 00:00:00')
        rows.append(row)
    with con:
        for row in rows:
            con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
    json.dump([row['Mob_ID'] for row in rows], open(BACKUP, 'w', encoding='utf-8'), indent=1)
    for row in rows:
        print(f"added {row['Name']} (realm {row['Realm']}, model {row['Model']}) at {row['X']},{row['Y']},{row['Z']} "
              f"heading {row['Heading']} in region {row['Region']}")
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
