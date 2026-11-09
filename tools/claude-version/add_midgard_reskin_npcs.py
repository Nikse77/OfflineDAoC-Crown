"""Owner 2026-11-09: puts the two looks services of Camelot in Jordheim as well, beside Fenrir (the Effect Master): the Master of
Looks (weapon models, DOL.GS.WeaponReskinMaster) 150 units east of Fenrir, and a Reskin NPC (DOL.GS.ItemModel, armour and
melee-weapon skins) another 150 units east. The Master of Looks is a copy of Fenrir's row with its own name, guild and class; the
Reskin NPC is a copy of Midgard's Lalitia of region 334, moved to Jordheim (region 101, same height and heading as Fenrir).

    python -I add_midgard_reskin_npcs.py            (server must be stopped)
    python -I add_midgard_reskin_npcs.py restore    (removes the rows it added)
    python -I add_midgard_reskin_npcs.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'add_midgard_reskin_npcs.backup.json')
REGION = 101
STEP = 150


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
    if con.execute("SELECT 1 FROM Mob WHERE Region=? AND ClassType IN ('DOL.GS.WeaponReskinMaster','DOL.GS.ItemModel')",
                   (REGION,)).fetchone():
        sys.exit('Already there.')
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    fenrir = con.execute("SELECT * FROM Mob WHERE Name='Fenrir' AND Region=?", (REGION,)).fetchone()
    lalitia = con.execute("SELECT * FROM Mob WHERE Name='Lalitia' AND ClassType='DOL.GS.ItemModel' AND Region=334").fetchone()
    if fenrir is None or lalitia is None:
        sys.exit('Fenrir of Jordheim or Lalitia of region 334 not found.')
    base = dict(zip(cols, fenrir))

    master = dict(base)
    master.update(ClassType='DOL.GS.WeaponReskinMaster', Name='Master of Looks', Guild='Weapon Reskin', X=base['X'] + STEP,
                  Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-09 00:00:00')
    skins = dict(zip(cols, lalitia))
    skins.update(Region=REGION, X=base['X'] + 2 * STEP, Y=base['Y'], Z=base['Z'], Heading=base['Heading'],
                 Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-09 00:00:00')
    rows = [master, skins]
    with con:
        for row in rows:
            con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
    existing = json.load(open(BACKUP, encoding='utf-8')) if os.path.exists(BACKUP) else []
    json.dump(existing + [row['Mob_ID'] for row in rows], open(BACKUP, 'w', encoding='utf-8'), indent=1)
    for row in rows:
        print(f"added {row['Name']} at {row['X']},{row['Y']},{row['Z']} in region {row['Region']}")
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
