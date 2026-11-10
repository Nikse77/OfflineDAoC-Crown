"""Owner 2026-11-10: points the loot rows that name an item by its display name ("Defiled Cowl") at the item's real id ("Defiled_Cowl").

The server logs "ItemTemplate: X is not found, it is referenced from loottemplate: Y" for each such row and the boss never drops
the piece. A row is fixed when exactly one item matches its text once case, spaces, underscores and apostrophes are ignored; when
two match, the one with underscores and no backtick is taken (the spelling most items use); a row that matches nothing is left.

    python -I fix_loot_item_names.py            (server must be stopped)
    python -I fix_loot_item_names.py restore    (puts the original item ids back)
    python -I fix_loot_item_names.py --db PATH  (another database file)
"""
import collections, json, os, re, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'fix_loot_item_names.backup.json')


def norm(text):
    return re.sub(r'[^a-z0-9]', '', text.lower())


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for row_id, old in saved.items():
                con.execute('UPDATE LootTemplate SET ItemTemplateID=? WHERE LootTemplate_ID=?', (old, row_id))
        os.remove(BACKUP)
        print(f'restored {len(saved)} loot rows')
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')

    index = collections.defaultdict(set)
    for item_id, name in con.execute('SELECT Id_nb, Name FROM ItemTemplate'):
        index[norm(name)].add(item_id)
        index[norm(item_id)].add(item_id)
    unique_ids = {r[0] for r in con.execute('SELECT Id_nb FROM ItemUnique')}
    known = {r[0] for r in con.execute('SELECT Id_nb FROM ItemTemplate')} | unique_ids

    changes = {}
    for row_id, boss, item_id in con.execute('SELECT LootTemplate_ID, TemplateName, ItemTemplateID FROM LootTemplate').fetchall():
        if item_id in known:
            continue
        candidates = sorted(index.get(norm(item_id), []))
        if len(candidates) > 1:
            candidates = [c for c in candidates if '_' in c and '`' not in c] or candidates
        if len(candidates) == 1:
            changes[row_id] = (boss, item_id, candidates[0])

    json.dump({row_id: old for row_id, (_, old, _) in changes.items()}, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for row_id, (_, _, new) in changes.items():
            con.execute('UPDATE LootTemplate SET ItemTemplateID=? WHERE LootTemplate_ID=?', (new, row_id))
    for boss, old, new in changes.values():
        print(f'{boss}: {old} -> {new}')
    print(f'fixed {len(changes)} loot rows (backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
