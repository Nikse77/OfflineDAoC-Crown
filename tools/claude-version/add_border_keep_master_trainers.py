"""Owner 2026-11-12: puts a Master Trainer (DOL.GS.Scripts.AtlasTrainer, teaches every class) at each realm's home border keep, where the
level-50 bots enter the frontier: Castle Sauvage (Albion, region 1), Svasud Faste (Midgard, region 100) and Druim Ligen (Hibernia,
region 200). Until now a new bot rode and teleported to the capital's Master Trainer and back, and eight of 660 gave up on the way.
Each is a copy of the capital's Master Trainer row (same model, flags and guild) at a free spot between the NPCs of the keep, on the
floor of the keep (not on the arrival pad of the passage), facing the pad. The spots were picked at least 500 units from every NPC
of the same floor. The keeps cannot be taken, so the trainer is always the realm's.

    python -I add_border_keep_master_trainers.py            (server must be stopped)
    python -I add_border_keep_master_trainers.py restore    (removes the rows it added)
    python -I add_border_keep_master_trainers.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'add_border_keep_master_trainers.backup.json')
CLASS = 'DOL.GS.Scripts.AtlasTrainer'
# (keep region, capital region, capital trainer whose row is copied, x, y, z, heading)
KEEPS = [
    (1, 10, 'Albion Trainer', 584885, 477350, 2600, 1183),      # Castle Sauvage
    (100, 101, 'Midgard Trainer', 766561, 669655, 5736, 2943),  # Svasud Faste
    (200, 201, 'Hibernia Trainer', 334536, 420271, 5184, 1628),  # Druim Ligen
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
    for region, *_ in KEEPS:
        if con.execute('SELECT 1 FROM Mob WHERE ClassType=? AND Region=?', (CLASS, region)).fetchone():
            sys.exit(f'Region {region} already has a Master Trainer.')
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    rows = []
    for region, capital, trainer_name, x, y, z, heading in KEEPS:
        trainer = con.execute('SELECT * FROM Mob WHERE Name=? AND Region=? AND ClassType=?', (trainer_name, capital, CLASS)).fetchone()
        if trainer is None:
            sys.exit(f'{trainer_name} of region {capital} not found.')
        row = dict(zip(cols, trainer))
        row.update(Region=region, X=x, Y=y, Z=z, Heading=heading, Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-12 00:00:00')
        rows.append(row)
    with con:
        for row in rows:
            con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
    json.dump([row['Mob_ID'] for row in rows], open(BACKUP, 'w', encoding='utf-8'), indent=1)
    for row in rows:
        print(f"added {row['Name']} at {row['X']},{row['Y']},{row['Z']} in region {row['Region']}")
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
