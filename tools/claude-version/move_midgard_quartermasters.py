"""Owner 2026-11-10: moves the Realm Quartermaster and the Realm Enchanter of Jordheim (region 101): they stood partly inside a column.

The Quartermaster goes a little south-west (X -35, Y +35, about a metre), the Enchanter south-east (X +53, Y +53, about one and a half
metres). In the game's coordinates X grows to the east and Y to the south; about 50 units are a metre.

    python -I move_midgard_quartermasters.py            (server must be stopped)
    python -I move_midgard_quartermasters.py restore    (puts them back where they were)
    python -I move_midgard_quartermasters.py --db PATH  (another database file)
"""
import json, os, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'move_midgard_quartermasters.backup.json')
REGION = 101
# class -> (dx, dy)
MOVES = {'DOL.GS.RealmQuartermaster': (-35, 35), 'DOL.GS.RealmEnchanter': (53, 53)}


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for key, (x, y) in saved.items():
                con.execute('UPDATE Mob SET X=?, Y=? WHERE Mob_ID=?', (x, y, key))
        os.remove(BACKUP)
        print(f'restored {len(saved)} NPCs')
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')
    saved = {}
    with con:
        for cls, (dx, dy) in MOVES.items():
            for key, name, x, y in con.execute('SELECT Mob_ID, Name, X, Y FROM Mob WHERE ClassType=? AND Region=?', (cls, REGION)).fetchall():
                saved[key] = (x, y)
                con.execute('UPDATE Mob SET X=?, Y=? WHERE Mob_ID=?', (x + dx, y + dy, key))
                print(f'{name}: {x},{y} -> {x + dx},{y + dy}')
    json.dump(saved, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
