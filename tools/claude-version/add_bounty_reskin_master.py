"""Owner 2026-11-19: puts the Bounty Reskin Master (DOL.GS.BountyReskinMaster) in Camelot, beside the Weapon Reskin Master of
Lady Senia, the Effect Master. It changes the look of a weapon, a shield, a helm or a cloak to one of a fixed list of rare looks.
It is free for now; the owner wants it paid in bounty points one day. The new row is a copy of Lady Senia's, with model 583 (Stag
Man, NIF 291), its own name and class, and the spot the owner gave (a /gloc: X 36210, Y 29565, Z 7999, heading 4091).

    python -I add_bounty_reskin_master.py            (server must be stopped)
    python -I add_bounty_reskin_master.py restore    (removes the row it added)
    python -I add_bounty_reskin_master.py --db PATH  (another database file)

The spot is the one the owner read with /gloc in game, in Camelot (region 10, zone 26). It is not checked against the navmesh or the buildings: look at it in game.
"""
import json, os, sqlite3, subprocess, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
BACKUP = os.path.join(os.path.dirname(DB), 'add_bounty_reskin_master.backup.json')
CLASS_TYPE = 'DOL.GS.BountyReskinMaster'
NAME = 'Bounty Reskin Master'
MODEL = 583
SPOT = dict(X=36210, Y=29565, Z=7999, Heading=4091)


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
    if con.execute('SELECT 1 FROM Mob WHERE ClassType=? AND Region=10', (CLASS_TYPE,)).fetchone():
        sys.exit('Already there.')
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    senia = con.execute("SELECT * FROM Mob WHERE Name='Lady Senia' AND Region=10").fetchone()
    if senia is None:
        sys.exit('Lady Senia not found in Camelot.')
    row = dict(zip(cols, senia))
    row.update(ClassType=CLASS_TYPE, Name=NAME, Guild='Bounty Reskin', Model=MODEL, **SPOT,
               Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-19 00:00:00')
    with con:
        con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
    existing = json.load(open(BACKUP, encoding='utf-8')) if os.path.exists(BACKUP) else []
    json.dump(existing + [row['Mob_ID']], open(BACKUP, 'w', encoding='utf-8'), indent=1)
    print(f"added {NAME} at {row['X']},{row['Y']},{row['Z']} in region {row['Region']} (backup {os.path.basename(BACKUP)})")


if __name__ == '__main__':
    main()
