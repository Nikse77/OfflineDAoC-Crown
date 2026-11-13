"""Owner 2026-11-13: puts the two looks services of Camelot and Jordheim in Tir na nOg as well, after the Sentinel that closes the
row of the Master Trainer, the Level 50 Equipment quartermaster and the Weapon and Armor Effects enchanter: the Master of Looks
(weapon models, DOL.GS.WeaponReskinMaster) and a Reskin NPC (DOL.GS.ItemModel, armour and melee-weapon skins), 125 units apart on the
Sentinel's line (same height and heading as the Sentinel). The Master of Looks is a copy of Callaghan's row (the Effect Master of
Tir na nOg) with its own name, guild and class; the Reskin NPC is a copy of Hibernia's Corinn of region 335, moved to Tir na nOg.
The height is an estimate from the Sentinel next to it: if one of them stands under the ground or in the air, adjust Z below.

    python -I add_hibernia_reskin_npcs.py            (server must be stopped)
    python -I add_hibernia_reskin_npcs.py restore    (removes the rows it added)
    python -I add_hibernia_reskin_npcs.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'add_hibernia_reskin_npcs.backup.json')
REGION = 201
STEP = 125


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
    callaghan = con.execute("SELECT * FROM Mob WHERE Name='Callaghan' AND ClassType='DOL.GS.EffectNPC' AND Region=?", (REGION,)).fetchone()
    corinn = con.execute("SELECT * FROM Mob WHERE Name='Corinn' AND ClassType='DOL.GS.ItemModel' AND Region=335").fetchone()
    sentinel = con.execute("SELECT X, Y, Z, Heading FROM Mob WHERE Name='Sentinel' AND Region=? AND ABS(X - 31535) < 5 AND ABS(Y - 33190) < 5",
                           (REGION,)).fetchone()
    if callaghan is None or corinn is None or sentinel is None:
        sys.exit('Callaghan of Tir na nOg, Corinn of region 335 or the Sentinel at 31535,33190 not found.')
    x, y, z, heading = sentinel

    master = dict(zip(cols, callaghan))
    master.update(ClassType='DOL.GS.WeaponReskinMaster', Name='Master of Looks', Guild='Weapon Reskin', X=x + STEP, Y=y, Z=z, Heading=heading,
                  Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-13 00:00:00')
    skins = dict(zip(cols, corinn))
    skins.update(Region=REGION, X=x + 2 * STEP, Y=y, Z=z, Heading=heading,
                 Mob_ID=str(uuid.uuid4()), LastTimeRowUpdated='2026-11-13 00:00:00')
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
