"""Owner 2026-11-10: removes the item effects that point to spells missing from the Spell table.

The world database the project inherited has items (charges, procs, potions) and spell-line rows that name spells which are not in
the Spell table (318 ids, 2389 item templates, 240 line rows at the time of writing). The server loads them anyway and logs one
error per line row at every start; the effects never worked. This script clears the spell reference of each such item (and the
charges that went with it) and deletes the line rows, so the log is clean and the item shows no effect it cannot give. The items
keep their name, look and every other bonus.

    python -I remove_broken_item_spells.py            (server must be stopped)
    python -I remove_broken_item_spells.py restore    (puts the references and the line rows back)
    python -I remove_broken_item_spells.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'remove_broken_item_spells.backup.json')

# spell column -> the columns that go with it
SPELL_COLUMNS = {
    'SpellID': ['Charges', 'MaxCharges'],
    'SpellID1': ['Charges1', 'MaxCharges1'],
    'ProcSpellID': [],
    'ProcSpellID1': [],
    'PoisonSpellID': ['PoisonCharges', 'PoisonMaxCharges'],
}


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for item_id, values in saved['items'].items():
                sets = ', '.join(f'{col}=?' for col in values)
                con.execute(f'UPDATE ItemTemplate SET {sets} WHERE Id_nb=?', [*values.values(), item_id])
            for row in saved['lines']:
                cols = list(row)
                con.execute(f"INSERT INTO LineXSpell ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
        os.remove(BACKUP)
        print(f"restored {len(saved['items'])} items and {len(saved['lines'])} line rows")
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')

    missing = set()
    for col in SPELL_COLUMNS:
        for (value,) in con.execute(f'SELECT DISTINCT {col} FROM ItemTemplate WHERE {col} > 0 AND {col} NOT IN (SELECT SpellID FROM Spell)'):
            missing.add(value)
    for (value,) in con.execute('SELECT DISTINCT SpellID FROM LineXSpell WHERE SpellID NOT IN (SELECT SpellID FROM Spell)'):
        missing.add(value)

    saved_items = {}
    for col, extra in SPELL_COLUMNS.items():
        for row in con.execute(f'SELECT Id_nb, {col} FROM ItemTemplate WHERE {col} > 0 AND {col} NOT IN (SELECT SpellID FROM Spell)').fetchall():
            item_id = row[0]
            keep = saved_items.setdefault(item_id, {})
            for name in [col, *extra]:
                keep.setdefault(name, con.execute(f'SELECT {name} FROM ItemTemplate WHERE Id_nb=?', (item_id,)).fetchone()[0])

    line_cols = [r[1] for r in con.execute('PRAGMA table_info(LineXSpell)')]
    saved_lines = [dict(zip(line_cols, row)) for row in
                   con.execute('SELECT * FROM LineXSpell WHERE SpellID NOT IN (SELECT SpellID FROM Spell)')]

    # The backup first: a half-applied change must be undoable.
    json.dump({'items': saved_items, 'lines': saved_lines}, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for item_id, values in saved_items.items():
            sets = ', '.join(f'{col}=0' for col in values)
            con.execute(f'UPDATE ItemTemplate SET {sets} WHERE Id_nb=?', (item_id,))
        con.execute('DELETE FROM LineXSpell WHERE SpellID NOT IN (SELECT SpellID FROM Spell)')
    print(f'{len(missing)} missing spell ids; cleared the effects of {len(saved_items)} items; removed {len(saved_lines)} line rows')
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
