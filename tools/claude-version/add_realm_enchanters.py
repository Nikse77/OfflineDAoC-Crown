"""Owner 2026-11-10: puts a Realm Enchanter (DOL.GS.RealmEnchanter, sets a proc or reactive effect on a weapon, armor or shield for one gold) in each capital: Camelot (region 10), Jordheim (101) and Tir na Nog (201). It stands STEP units east of the Realm Quartermaster (so
the two are side by side); each row is a copy of the Quartermaster's row with its own name and guild.

    python -I add_realm_enchanters.py            (server must be stopped)
    python -I add_realm_enchanters.py restore    (removes the rows it added)
    python -I add_realm_enchanters.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'add_realm_enchanters.backup.json')
CLASS = 'DOL.GS.RealmEnchanter'
STEP = 120
# regions of the three capitals
CAPITALS = [10, 101, 201]
# Owner 2026-11-24: one model per realm.
MODELS = {10: 2136, 101: 2138, 201: 2144}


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
    for region in CAPITALS:
        base = con.execute('SELECT * FROM Mob WHERE ClassType=? AND Region=?', ('DOL.GS.RealmQuartermaster', region)).fetchone()
        if base is None:
            sys.exit(f'No Realm Quartermaster in region {region}; add it first.')
        row = dict(zip(cols, base))
        row.update(ClassType=CLASS, Name='Realm Enchanter', Guild='Weapon and Armor Effects', Model=MODELS[region],
                   X=row['X'] + STEP, Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-10 00:00:00')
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
