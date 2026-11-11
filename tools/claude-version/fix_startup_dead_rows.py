"""Owner 2026-11-11: two kinds of rows that the server can never use and that warn at every start or whenever an NPC is created.

 - NPCEquipment rows with an inventory slot the server rejects ("Error adding NPC equipment for templateID ..., slot=0"):
   slot 0 (eInventorySlot.Invalid). A slot is accepted when it is 1 (ground), 7-9 (horse), 10-17 (weapons and quivers),
   21-29 (armour, cloak, jewelry, neck), 32-37 (waist, bracers, rings, mythical) or 80-95 (horse bags): the same test as
   GameLivingInventory.GetValidInventorySlot. The other rows of the same template are not touched.
   (Several rows for one valid slot are NOT dead: the server picks one at random, on purpose.)
 - StarterEquipment rows whose item is in no ItemTemplate row ("Cannot Find Item Template for Record - ID: ..."): the server
   gives a new character nothing for them today. Class lists that already have the numbered item (leaf_tacuil_*3) keep it.

Only these rows are deleted; nothing is relinked, so the game behaves as before.

    python -I fix_startup_dead_rows.py            (dry run: prints what would be deleted, writes nothing)
    python -I fix_startup_dead_rows.py --apply    (server must be stopped; writes a backup next to the database)
    python -I fix_startup_dead_rows.py restore    (server must be stopped; puts the rows back)
    python -I fix_startup_dead_rows.py --db PATH  (another database file; combine with the commands above)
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
BACKUP = os.path.join(os.path.dirname(DB), 'fix_startup_dead_rows.backup.json')
KEYS = {'NPCEquipment': 'NPCEquipment_ID', 'StarterEquipment': 'StarterEquipmentID'}
VALID_SLOTS = {1, *range(7, 10), *range(10, 18), *range(21, 30), *range(32, 38), *range(80, 96)}


def server_running():
    return 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower()


def dead_rows(con):
    cols = {t: [r[1] for r in con.execute(f'PRAGMA table_info({t})')] for t in KEYS}
    items = {r[0].lower() for r in con.execute('SELECT Id_nb FROM ItemTemplate')}  # the server compares without case
    dead = {
        'NPCEquipment': [dict(zip(cols['NPCEquipment'], r)) for r in con.execute('SELECT * FROM NPCEquipment')
                         if r[cols['NPCEquipment'].index('Slot')] not in VALID_SLOTS],
        'StarterEquipment': [dict(zip(cols['StarterEquipment'], r)) for r in con.execute('SELECT * FROM StarterEquipment')
                             if r[cols['StarterEquipment'].index('TemplateID')].lower() not in items],
    }
    return cols, dead


def main():
    dry = '--apply' not in sys.argv and 'restore' not in sys.argv
    if not dry and server_running():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(f'file:{DB}?mode=ro', uri=True) if dry else sqlite3.connect(DB)

    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        cols = saved['columns']
        with con:
            for table, rows in saved['rows'].items():
                for row in rows:
                    con.execute(f"INSERT INTO {table} ({','.join(cols[table])}) VALUES ({','.join('?' * len(cols[table]))})",
                                [row[c] for c in cols[table]])
        os.remove(BACKUP)
        print(f"restored {sum(len(r) for r in saved['rows'].values())} rows")
        return

    if not dry and os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')
    cols, dead = dead_rows(con)
    for row in dead['NPCEquipment']:
        print(f"NPCEquipment {row['TemplateID']}: slot {row['Slot']} model {row['Model']}")
    for row in dead['StarterEquipment']:
        print(f"StarterEquipment {row['StarterEquipmentID']}: classes {row['Class']} item {row['TemplateID']}")
    print(f"{len(dead['NPCEquipment'])} NPCEquipment rows and {len(dead['StarterEquipment'])} StarterEquipment rows")
    if dry:
        print('Dry run: nothing written. Use --apply to change the database.')
        return

    json.dump({'columns': cols, 'rows': dead}, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for table, rows in dead.items():
            for row in rows:
                con.execute(f'DELETE FROM {table} WHERE {KEYS[table]}=?', (row[KEYS[table]],))
    left = sum(len(r) for r in dead_rows(con)[1].values())
    print(f"deleted {sum(len(r) for r in dead.values())} rows (backup {os.path.basename(BACKUP)}); dead rows left: {left}")


if __name__ == '__main__':
    main()
