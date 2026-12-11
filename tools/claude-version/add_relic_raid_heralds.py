"""Owner 2026-12-07 (relic raid plan, C7): puts a Relic Raid Herald (DOL.GS.Scripts.RelicRaidHerald) beside the porter of each
realm's portal keep in the two enemy frontiers - six heralds. Through it the realm's High King calls a relic raid. Each is a copy of
that porter's row (Master Visur, Stor Gothi, Glasny: same model, size, equipment, realm) with its own name and class, 200 units to
one side of the porter (a quarter turn from its facing), facing as the porter does. The spots are not checked against the navmesh: look at them in game.

    python -I add_relic_raid_heralds.py            (server must be stopped)
    python -I add_relic_raid_heralds.py restore    (removes the rows it added)
    python -I add_relic_raid_heralds.py --db PATH  (another database file)
"""
import json, math, os, sqlite3, subprocess, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'add_relic_raid_heralds.backup.json')
CLASS = 'DOL.GS.Scripts.RelicRaidHerald'
PORTER = 'DOL.GS.Scripts.OFTeleporter'
NAME = 'Relic Raid Herald'
OFFSET = 200
# (realm, frontier region, porter name, porter x, porter y): the porters of the portal keeps in the enemy frontiers.
PORTERS = [
    (1, 100, 'Master Visur', 596870, 631142),  # Albion in Midgard
    (1, 200, 'Master Visur', 475766, 343201),  # Albion in Hibernia
    (2, 1, 'Stor Gothi', 655515, 293302),      # Midgard in Albion
    (2, 200, 'Stor Gothi', 474223, 295273),    # Midgard in Hibernia
    (3, 1, 'Glasny', 605728, 293691),          # Hibernia in Albion
    (3, 100, 'Glasny', 596114, 581431),        # Hibernia in Midgard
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
        sys.exit('Relic Raid Heralds are already there.')
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    rows = []
    for realm, region, porter_name, x, y in PORTERS:
        porter = con.execute('SELECT * FROM Mob WHERE ClassType=? AND Realm=? AND Region=? AND Name=? AND X=? AND Y=?',
                             (PORTER, realm, region, porter_name, x, y)).fetchone()
        if porter is None:
            sys.exit(f'{porter_name} at {region}:{x},{y} not found.')
        row = dict(zip(cols, porter))
        # DOL heading: 4096 per turn; the point in front at distance d is (X - sin(h) * d, Y + cos(h) * d). A quarter turn off it.
        angle = (row['Heading'] - 1024) * 2 * math.pi / 4096
        # Owner 2026-12-08: no porter brain (MainTeleporterBrain casts its body to OFTeleporter and the NPC was removed from the
        # world) and level 100 for every herald (the Midgard porters are level 1, so their heralds showed grey).
        # Owner 2026-12-12: every raid herald shows <Herald of the High King> under its name.
        row.update(Name=NAME, ClassType=CLASS, Flags=(row['Flags'] or 0) | 16, Mob_ID=str(uuid.uuid4()), Brain='', Level=100,
                   Guild='Herald of the High King',
                   X=int(round(x - math.sin(angle) * OFFSET)), Y=int(round(y + math.cos(angle) * OFFSET)),
                   LastTimeRowUpdated='2026-12-07 00:00:00')
        rows.append(row)
    with con:
        for row in rows:
            con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
    json.dump([row['Mob_ID'] for row in rows], open(BACKUP, 'w', encoding='utf-8'), indent=1)
    for row in rows:
        print(f"added {row['Name']} (realm {row['Realm']}) at {row['X']},{row['Y']},{row['Z']} in region {row['Region']}")
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
