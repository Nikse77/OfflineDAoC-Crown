"""Owner 2026-11-10: puts a Realm Quartermaster (DOL.GS.RealmQuartermaster, sells a level 50 set for the player's class, one gold a
piece) in each capital: Camelot (region 10), Jordheim (101) and Tir na Nog (201). Each is a copy of the trainer's row with its
own name and guild. In Jordheim and Tir na Nog it stands STEP units east of the trainer; in Camelot (owner 2026-11-10, the first
spot was inside a wall) it stands 150 units east of Lord Fusin, in line with him and the Master of Looks.

    python -I add_realm_quartermasters.py            (server must be stopped)
    python -I add_realm_quartermasters.py restore    (removes the rows it added)
    python -I add_realm_quartermasters.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'add_realm_quartermasters.backup.json')
CLASS = 'DOL.GS.RealmQuartermaster'
STEP = 120
# (region, trainer whose row is copied, NPC to stand beside, units east of it)
CAPITALS = [(10, 'Albion Trainer', 'Lord Fusin', 150), (101, 'Midgard Trainer', 'Midgard Trainer', STEP),
            (201, 'Hibernia Trainer', 'Hibernia Trainer', STEP)]
# Owner 2026-11-24: one model per realm.
MODELS = {10: 2137, 101: 2139, 201: 2145}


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
    if con.execute('SELECT 1 FROM Mob WHERE ClassType=?', (CLASS,)).fetchone():
        sys.exit('Already there.')
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    rows = []
    for region, trainer_name, anchor_name, step in CAPITALS:
        trainer = con.execute('SELECT * FROM Mob WHERE Name=? AND Region=?', (trainer_name, region)).fetchone()
        anchor = con.execute('SELECT * FROM Mob WHERE Name=? AND Region=?', (anchor_name, region)).fetchone()
        if trainer is None or anchor is None:
            sys.exit(f'{trainer_name} or {anchor_name} of region {region} not found.')
        row = dict(zip(cols, trainer))
        spot = dict(zip(cols, anchor))
        row.update(ClassType=CLASS, Name='Realm Quartermaster', Guild='Level 50 Equipment', Model=MODELS[region],
                   X=spot['X'] + step, Y=spot['Y'], Z=spot['Z'], Heading=spot['Heading'], Mob_ID=str(uuid.uuid4()),
                   LastTimeRowUpdated='2026-11-10 00:00:00')
        rows.append(row)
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
