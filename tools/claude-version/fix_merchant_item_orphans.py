"""Owner 2026-11-11: merchant list rows that point at an item that does not exist (one warning per list and item the first time
a merchant is opened: "Item template with ID = ... not found for merchant item list ...; it is not offered").

 - A row whose item has exactly one existing counterpart with a numeric suffix 1-5 (dolomite_short_spear ->
   dolomite_short_spear3) is pointed at that item: the merchant now sells it.
 - A row with no such counterpart is deleted: the server already never offered it.
 - A row with more than one counterpart (runewood_recurve_bow2..5) is left alone and reported.
 Only MerchantItem.ItemTemplateID changes (relinked rows) or the row goes (deleted rows). Nothing else is touched.

    python -I fix_merchant_item_orphans.py            (dry run: prints what would change, writes nothing)
    python -I fix_merchant_item_orphans.py --apply    (server must be stopped; writes a backup next to the database)
    python -I fix_merchant_item_orphans.py restore    (server must be stopped; undoes --apply from the backup)
    python -I fix_merchant_item_orphans.py --db PATH  (another database file; combine with the commands above)
"""
import json, os, sqlite3, subprocess, sys
from collections import Counter

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'fix_merchant_item_orphans.backup.json')
SUFFIXES = '12345'


def server_running():
    return 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower()


def plan(con):
    """Returns (relink, delete, ambiguous): lists of (row dict, new item id or None, candidates)."""
    cols = [r[1] for r in con.execute('PRAGMA table_info(MerchantItem)')]
    known = {r[0].lower(): r[0] for r in con.execute('SELECT Id_nb FROM ItemTemplate')}  # the server compares without case
    relink, delete, ambiguous = [], [], []
    for values in con.execute('SELECT * FROM MerchantItem'):
        row = dict(zip(cols, values))
        item = row['ItemTemplateID']
        if item.lower() in known:
            continue
        candidates = [known[item.lower() + s] for s in SUFFIXES if item.lower() + s in known]
        if len(candidates) == 1:
            relink.append((row, candidates[0], candidates))
        elif not candidates:
            delete.append((row, None, candidates))
        else:
            ambiguous.append((row, None, candidates))
    return cols, relink, delete, ambiguous


def report(relink, delete, ambiguous):
    by_list = Counter(r['ItemListID'] for r, _, _ in relink + delete + ambiguous)
    print(f'{len(relink) + len(delete) + len(ambiguous)} orphan rows in {len(by_list)} lists:')
    print(f'  relink  {len(relink):5d}  (one counterpart with a numeric suffix)')
    print(f'  delete  {len(delete):5d}  (no counterpart)')
    print(f'  skipped {len(ambiguous):5d}  (several counterparts, left alone)')
    for row, _, candidates in ambiguous:
        print(f"    {row['ItemListID']}: {row['ItemTemplateID']} -> {', '.join(candidates)}")
    print('largest lists:', ', '.join(f'{name} {n}' for name, n in by_list.most_common(6)))


def main():
    dry = '--apply' not in sys.argv and 'restore' not in sys.argv
    if not dry and server_running():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(f'file:{DB}?mode=ro', uri=True) if dry else sqlite3.connect(DB)

    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        cols = saved['columns']
        with con:
            for row in saved['relinked']:
                con.execute('UPDATE MerchantItem SET ItemTemplateID=? WHERE MerchantItem_ID=?', (row['OldItemTemplateID'], row['MerchantItem_ID']))
            for row in saved['deleted']:
                con.execute(f"INSERT INTO MerchantItem ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
        os.remove(BACKUP)
        print(f"restored {len(saved['relinked'])} relinked rows and {len(saved['deleted'])} deleted rows")
        return

    if not dry and os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')
    cols, relink, delete, ambiguous = plan(con)
    report(relink, delete, ambiguous)
    if dry:
        print('Dry run: nothing written. Use --apply to change the database.')
        return

    saved = {'columns': cols,
             'relinked': [{'MerchantItem_ID': r['MerchantItem_ID'], 'OldItemTemplateID': r['ItemTemplateID'], 'NewItemTemplateID': new}
                          for r, new, _ in relink],
             'deleted': [r for r, _, _ in delete]}
    json.dump(saved, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for r, new, _ in relink:
            con.execute('UPDATE MerchantItem SET ItemTemplateID=? WHERE MerchantItem_ID=?', (new, r['MerchantItem_ID']))
        for r, _, _ in delete:
            con.execute('DELETE FROM MerchantItem WHERE MerchantItem_ID=?', (r['MerchantItem_ID'],))
    _, again_relink, again_delete, again_ambiguous = plan(con)
    left = len(again_relink) + len(again_delete) + len(again_ambiguous)
    print(f"relinked {len(relink)}, deleted {len(delete)} (backup {os.path.basename(BACKUP)}); orphan rows left: {left}")


if __name__ == '__main__':
    main()
