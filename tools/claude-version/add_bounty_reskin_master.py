"""Owner 2026-11-19: puts the Bounty Reskin Master (DOL.GS.BountyReskinMaster) in the three capitals: Camelot, Jordheim and Tir na nOg.
It changes the look of a weapon, a shield, a helm or a cloak to one of a fixed list of rare looks. It is free for now; the owner wants
it paid in bounty points one day. Each new row is a copy of the Master of Looks of its realm, with model 583 (Stag Man, NIF 291),
its own name, class and the spot the owner read with /gloc in game. A realm that has the master already is left alone (Camelot's
was added on 2026-11-19 from a copy of Lady Senia's row).

    python -I add_bounty_reskin_master.py            (server must be stopped)
    python -I add_bounty_reskin_master.py restore    (removes the rows it added)
    python -I add_bounty_reskin_master.py --db PATH  (another database file)

The spots are not checked against the navmesh or the buildings: look at them in game.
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
# region: (x, y, z, heading), as read with /gloc
SPOTS = {
    10: (36310, 29565, 7999, 4091),     # Camelot (zone 26), moved 100 east 2026-11-24
    101: (33174, 29429, 8763, 939),     # Jordheim (zone 120)
    201: (32004, 33631, 7971, 1212),    # Tir na nOg (zone 209)
}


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
    added = []
    with con:
        for region, (x, y, z, heading) in SPOTS.items():
            if con.execute('SELECT 1 FROM Mob WHERE ClassType=? AND Region=?', (CLASS_TYPE, region)).fetchone():
                print(f'region {region}: already there')
                continue
            source = con.execute("SELECT * FROM Mob WHERE ClassType='DOL.GS.WeaponReskinMaster' AND Region=?", (region,)).fetchone()
            if source is None:
                sys.exit(f'The Master of Looks of region {region} was not found.')
            row = dict(zip(cols, source))
            row.update(ClassType=CLASS_TYPE, Name=NAME, Guild='Bounty Reskin', Model=MODEL, X=x, Y=y, Z=z, Heading=heading,
                       Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-19 00:00:00')
            con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
            added.append(row['Mob_ID'])
            print(f"added {NAME} at {x},{y},{z} in region {region}")
    if added:
        existing = json.load(open(BACKUP, encoding='utf-8')) if os.path.exists(BACKUP) else []
        json.dump(existing + added, open(BACKUP, 'w', encoding='utf-8'), indent=1)
        print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
