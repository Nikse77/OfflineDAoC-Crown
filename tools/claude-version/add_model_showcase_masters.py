"""Owner 2026-11-19: puts the two model showcase NPCs in the middle of Snowdonia Fortress (Albion, region 1, the Area "Snowdonia
Fortress" centered on 528451, 358290, 8320): the Master of Forms (DOL.GS.MasterOfForms, the bodies) and the Master of Gear
(DOL.GS.MasterOfGear, weapons, shields and armor). Each new row is a copy of Lady Senia's (Camelot) with its own name, class
and spot, 200 units apart on the courtyard floor (Z 8320). The nearest NPC is Rhuz, the merchant, 394 and 558 units away; the
guards and wizards stand on the walls, 700 units and more away.

    python -I add_model_showcase_masters.py            (server must be stopped)
    python -I add_model_showcase_masters.py restore    (removes the rows it added)
    python -I add_model_showcase_masters.py --db PATH  (another database file)

The spots are not checked against the navmesh or the buildings: look at them in game.
"""
import json, os, sqlite3, subprocess, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
BACKUP = os.path.join(os.path.dirname(DB), 'add_model_showcase_masters.backup.json')
REGION = 1
MASTERS = [
    # class, name, guild, x, y, z, heading
    ('DOL.GS.MasterOfForms', 'Master of Forms', 'Body Models', 529290, 359042, 8320, 3072),
    ('DOL.GS.MasterOfGear', 'Master of Gear', 'Weapon and Armor Models', 529290, 358842, 8320, 3072),
]


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        ids = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            n = con.execute(f"DELETE FROM Mob WHERE Mob_ID IN ({','.join('?' * len(ids))})", ids).rowcount
        os.remove(BACKUP)
        print(f'removed {n}')
        return
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    senia = con.execute("SELECT * FROM Mob WHERE Name='Lady Senia' AND Region=10").fetchone()
    if senia is None:
        sys.exit('Lady Senia not found in Camelot.')
    base = dict(zip(cols, senia))
    added = []
    with con:
        for class_type, name, guild, x, y, z, heading in MASTERS:
            if con.execute('SELECT 1 FROM Mob WHERE ClassType=? AND Region=?', (class_type, REGION)).fetchone():
                print(f'{name}: already there')
                continue
            row = dict(base, ClassType=class_type, Name=name, Guild=guild, Region=REGION, X=x, Y=y, Z=z, Heading=heading,
                       Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-19 00:00:00')
            con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
            added.append(row['Mob_ID'])
            print(f"added {name} at {row['X']},{row['Y']},{row['Z']} in region {row['Region']}")
    if added:
        existing = json.load(open(BACKUP, encoding='utf-8')) if os.path.exists(BACKUP) else []
        json.dump(existing + added, open(BACKUP, 'w', encoding='utf-8'), indent=1)
        print(f'backup {os.path.basename(BACKUP)}')


if __name__ == '__main__':
    main()
