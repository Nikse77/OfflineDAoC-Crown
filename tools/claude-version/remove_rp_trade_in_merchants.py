"""Owner 2026-11-10: removes the three "Void Merchant" NPCs of class DOL.GS.Scripts.RPTradeInMerchant.

They come from Atlas (trading realm points for items). The class does not exist in this server, so they load as plain NPCs that
answer nothing and sell nothing (no item list is set), and the server logs an error for them at every start.

    python -I remove_rp_trade_in_merchants.py            (server must be stopped)
    python -I remove_rp_trade_in_merchants.py restore    (puts the rows back)
    python -I remove_rp_trade_in_merchants.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'remove_rp_trade_in_merchants.backup.json')
CLASS = 'DOL.GS.Scripts.RPTradeInMerchant'


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    if 'restore' in sys.argv:
        rows = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for row in rows:
                con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
        os.remove(BACKUP)
        print(f'restored {len(rows)} NPCs')
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')
    rows = [dict(zip(cols, r)) for r in con.execute('SELECT * FROM Mob WHERE ClassType=?', (CLASS,))]
    json.dump(rows, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        con.execute('DELETE FROM Mob WHERE ClassType=?', (CLASS,))
    for row in rows:
        print(f"removed {row['Name']} in region {row['Region']} at {row['X']},{row['Y']},{row['Z']}")
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
