"""Owner 2026-11-14: the charged effects of the Realm Enchanter (DOL.GS.RealmEnchanter) last 60 minutes. They use spells the world's
own items carry, shared with those items and the elixirs, so this adds copies of the seven timed ones with ids of their own and a
duration of 3,600 seconds; the Enchanter points to the copies and nothing else in the world changes. The three instant effects (heal,
power restore, endurance restore) have no duration and stay as they are.

The server lists the charges of an item (and so shows the icon to drag to a quickbar) only from the spells of the line "Item Effects":
the copies are put in that line, and so are the Enchanter's power restore (33034, in no line) and endurance restore (33100, only in
"Potions"), which showed no icon either.

    python -I add_enchanter_hour_charges.py            (server must be stopped; makes a backup of what it adds)
    python -I add_enchanter_hour_charges.py restore    (removes the rows it added)
    python -I add_enchanter_hour_charges.py --db PATH  (another database file)

Charges already on items keep the old spell (and its old duration) until they are cleared with "remove charges" and bought again.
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
BACKUP = os.path.join(os.path.dirname(DB), 'add_enchanter_hour_charges.backup.json')
DURATION = 3600
LINE = 'Item Effects'
# (the world's spell, the copy): magic shield, acuity 75, dex/qui 63, str/con 75, combat speed, power regen, endurance regen
COPIES = [(2665, 995001), (31130, 995002), (31132, 995003), (3537, 995004), (31022, 995005), (31034, 995006), (31030, 995007)]
# Spells of the world the Enchanter uses as they are, which the line "Item Effects" does not list.
IN_LINE_ONLY = [33034, 33100]


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        if isinstance(saved, list):  # the first version of this script saved only the spell ids
            saved = {'spells': saved, 'lines': []}
        with con:
            for line_id in saved['lines']:
                con.execute('DELETE FROM LineXSpell WHERE LineXSpell_ID=?', (line_id,))
            n = con.execute(f"DELETE FROM Spell WHERE SpellID IN ({','.join('?' * len(saved['spells']))})", saved['spells']).rowcount
        os.remove(BACKUP)
        print(f"removed {n} spells and {len(saved['lines'])} line rows")
        return
    if os.path.exists(BACKUP) or con.execute(f"SELECT 1 FROM Spell WHERE SpellID IN ({','.join('?' * len(COPIES))})",
                                              [new for _, new in COPIES]).fetchone():
        sys.exit('Already there (restore first).')
    cols = [r[1] for r in con.execute('PRAGMA table_info(Spell)')]
    rows = []
    for old, new in COPIES:
        row = con.execute('SELECT * FROM Spell WHERE SpellID=?', (old,)).fetchone()
        if row is None:
            sys.exit(f'Spell {old} not found.')
        copy = dict(zip(cols, row))
        copy.update(SpellID=new, Duration=DURATION)
        if 'Spell_ID' in copy:
            copy['Spell_ID'] = str(new)
        rows.append(copy)
    line_cols = [r[1] for r in con.execute('PRAGMA table_info(LineXSpell)')]
    template = con.execute('SELECT * FROM LineXSpell WHERE LineName=? LIMIT 1', (LINE,)).fetchone()
    if template is None:
        sys.exit(f'No spell of the line {LINE} to copy a row from.')
    template = dict(zip(line_cols, template))
    line_rows = []
    for spell_id in [new for _, new in COPIES] + IN_LINE_ONLY:
        if con.execute('SELECT 1 FROM LineXSpell WHERE LineName=? AND SpellID=?', (LINE, spell_id)).fetchone():
            continue
        line_rows.append(dict(template, SpellID=spell_id, Level=1, LineXSpell_ID=f'item_effects_{spell_id}'))
    with con:
        for row in rows:
            con.execute(f"INSERT INTO Spell ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
        for row in line_rows:
            con.execute(f"INSERT INTO LineXSpell ({','.join(line_cols)}) VALUES ({','.join('?' * len(line_cols))})",
                        [row[c] for c in line_cols])
    json.dump({'spells': [new for _, new in COPIES], 'lines': [row['LineXSpell_ID'] for row in line_rows]},
              open(BACKUP, 'w', encoding='utf-8'))
    print(f'added {len(rows)} spells of {DURATION // 60} minutes and {len(line_rows)} rows of the line {LINE}')


if __name__ == '__main__':
    main()
