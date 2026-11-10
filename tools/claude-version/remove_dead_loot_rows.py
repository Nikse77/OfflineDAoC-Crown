"""Owner 2026-11-10: removes the loot rows that can never give anything, one error per row at every start.

 - LootTemplate rows whose item is in no item table (after fix_loot_item_names.py): the boss would drop nothing.
 - LootOTD ("one time drop") rows whose mob is in no Mob row by that name (case ignored): nothing can ever drop it.

    python -I remove_dead_loot_rows.py            (server must be stopped)
    python -I remove_dead_loot_rows.py restore    (puts the rows back)
    python -I remove_dead_loot_rows.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'remove_dead_loot_rows.backup.json')
KEYS = {'LootTemplate': 'LootTemplate_ID', 'LootOTD': 'LootOTD_ID'}


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    cols = {t: [r[1] for r in con.execute(f'PRAGMA table_info({t})')] for t in KEYS}
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for table, rows in saved.items():
                for row in rows:
                    con.execute(f"INSERT INTO {table} ({','.join(cols[table])}) VALUES ({','.join('?' * len(cols[table]))})",
                                [row[c] for c in cols[table]])
        os.remove(BACKUP)
        print(f'restored {sum(len(r) for r in saved.values())} rows')
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')

    known = {r[0] for r in con.execute('SELECT Id_nb FROM ItemTemplate')} | {r[0] for r in con.execute('SELECT Id_nb FROM ItemUnique')}
    mobs = {r[0].lower() for r in con.execute('SELECT Name FROM Mob')}  # the server compares without case
    dead = {
        'LootTemplate': [dict(zip(cols['LootTemplate'], r)) for r in con.execute('SELECT * FROM LootTemplate')
                         if r[cols['LootTemplate'].index('ItemTemplateID')] not in known],
        'LootOTD': [dict(zip(cols['LootOTD'], r)) for r in con.execute('SELECT * FROM LootOTD')
                    if r[cols['LootOTD'].index('MobName')].lower() not in mobs],
    }
    json.dump(dead, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for table, rows in dead.items():
            for row in rows:
                con.execute(f'DELETE FROM {table} WHERE {KEYS[table]}=?', (row[KEYS[table]],))
    for row in dead['LootTemplate']:
        print(f"loot {row['TemplateName']}: {row['ItemTemplateID']}")
    for row in dead['LootOTD']:
        print(f"one-time drop {row['MobName']}: {row['ItemTemplateID']}")
    print(f"removed {len(dead['LootTemplate'])} loot rows and {len(dead['LootOTD'])} one-time drops (backup {os.path.basename(BACKUP)})")


if __name__ == '__main__':
    main()
