"""Owner 2026-11-10: removes the spell 14800 "Comforting Flames" from the Spell table.

Its target is "ground", which the server does not have (eSpellTarget), so it fails to read the spell at every start ("Requested
value 'ground' was not found"); no item uses it and no code runs its type, so nothing is lost.

    python -I remove_ground_target_spell.py            (server must be stopped)
    python -I remove_ground_target_spell.py restore    (puts the row back)
    python -I remove_ground_target_spell.py --db PATH  (another database file)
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
BACKUP = os.path.join(os.path.dirname(DB), 'remove_ground_target_spell.backup.json')
SPELL_ID = 14800


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    cols = [r[1] for r in con.execute('PRAGMA table_info(Spell)')]
    if 'restore' in sys.argv:
        row = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            con.execute(f"INSERT INTO Spell ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
        os.remove(BACKUP)
        print('restored spell', SPELL_ID)
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')
    row = con.execute('SELECT * FROM Spell WHERE SpellID=? AND Target=?', (SPELL_ID, 'ground')).fetchone()
    if row is None:
        sys.exit('The spell is not there (or its target is not "ground").')
    json.dump(dict(zip(cols, row)), open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        con.execute('DELETE FROM Spell WHERE SpellID=?', (SPELL_ID,))
    print(f'removed spell {SPELL_ID} (backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
