"""Owner 2026-11-14: every piece the Realm Quartermaster sells has the "% bonus" of the level 50 Enchanter, 35 (DOL.GS.QuartermasterPlan.PieceBonus).
The pieces are copied from items of the world, and a copy kept the copied item's bonus: 0% on some, 25-35% on others, and the bonus makes
the enemy miss more. This sets 35 on the pieces already sold (the unique items named "Quartermaster's ...", which the inventories point to);
new pieces get it from the code.

    python -I fix_quartermaster_piece_bonus.py            (server must be stopped; makes a backup of what it changes)
    python -I fix_quartermaster_piece_bonus.py restore    (puts the old values back)
    python -I fix_quartermaster_piece_bonus.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'fix_quartermaster_piece_bonus.backup.json')
BONUS = 35
PREFIX = "Quartermaster's "


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        old = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for unique_id, bonus in old.items():
                con.execute('UPDATE ItemUnique SET Bonus=? WHERE ItemUnique_ID=?', (bonus, unique_id))
        os.remove(BACKUP)
        print(f'restored {len(old)}')
        return
    if os.path.exists(BACKUP):
        sys.exit('Already done (restore first).')
    rows = con.execute("SELECT ItemUnique_ID, Bonus FROM ItemUnique WHERE substr(Name, 1, ?) = ? AND Bonus <> ?",
                       (len(PREFIX), PREFIX, BONUS)).fetchall()
    if not rows:
        print('Nothing to change.')
        return
    json.dump({unique_id: bonus for unique_id, bonus in rows}, open(BACKUP, 'w', encoding='utf-8'))
    with con:
        for unique_id, _ in rows:
            con.execute('UPDATE ItemUnique SET Bonus=? WHERE ItemUnique_ID=?', (BONUS, unique_id))
    print(f'set {BONUS}% on {len(rows)} pieces')


if __name__ == '__main__':
    main()
