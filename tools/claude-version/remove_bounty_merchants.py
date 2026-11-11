"""Owner 2026-11-11: removes the bounty point (BP) merchants, because this server gives no BP.

Killing a gamebot pays realm points only (AutonomousBotRealmPointRewards.Award), the keep lords' BP value is always 0
(AbstractServerRules.GetBountyPointsForKeep) and no quest rewards BP, so nobody can spend BP at a BP merchant. Every character in
the played database has 0 BP.

Deletes the Mob rows whose ClassType is DOL.GS.GameBountyMerchant (13 of them: 5 in Albion, 3 in Midgard, 5 in Hibernia). The NPC
templates, the merchant item lists and the items they sell are left alone (nothing else uses the lists, so they are inert).

    python -I remove_bounty_merchants.py            (dry run: prints what would be deleted, writes nothing)
    python -I remove_bounty_merchants.py --apply    (server must be stopped; writes a backup next to the database)
    python -I remove_bounty_merchants.py restore    (server must be stopped; puts the rows back)
    python -I remove_bounty_merchants.py --db PATH  (another database file; combine with the commands above)
"""
import json, os, sqlite3, subprocess, sys

CLASS_TYPE = 'DOL.GS.GameBountyMerchant'
HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'remove_bounty_merchants.backup.json')
REALMS = {0: 'None', 1: 'Albion', 2: 'Midgard', 3: 'Hibernia'}


def server_running():
    return 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower()


def main():
    dry = '--apply' not in sys.argv and 'restore' not in sys.argv
    if not dry and server_running():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(f'file:{DB}?mode=ro', uri=True) if dry else sqlite3.connect(DB)
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]

    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for row in saved:
                con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
        os.remove(BACKUP)
        print(f'restored {len(saved)} bounty merchants')
        return

    if not dry and os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')
    saved = [dict(zip(cols, r)) for r in con.execute('SELECT * FROM Mob WHERE ClassType=?', (CLASS_TYPE,))]
    print(f'{len(saved)} bounty merchants:')
    for row in sorted(saved, key=lambda r: (r['Realm'], r['Region'], r['Name'])):
        print(f"  {row['Name']} ({REALMS.get(row['Realm'], row['Realm'])}, region {row['Region']}, level {row['Level']})")
    if dry:
        print('Dry run: nothing written. Use --apply to change the database.')
        return

    json.dump(saved, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for row in saved:
            con.execute('DELETE FROM Mob WHERE Mob_ID=?', (row['Mob_ID'],))
    left = con.execute('SELECT COUNT(*) FROM Mob WHERE ClassType=?', (CLASS_TYPE,)).fetchone()[0]
    print(f'deleted {len(saved)} bounty merchants (backup {os.path.basename(BACKUP)}); left: {left}')


if __name__ == '__main__':
    main()
