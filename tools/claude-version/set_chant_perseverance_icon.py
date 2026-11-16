"""Owner 2026-11-16: the Paladin's Chant of Perseverance (SpellID 1085, level 42) showed a question mark on the spell bar while its
effect icon at the top of the screen was right. Its bar icon (Spell.Icon) goes from 1085 to 5165, the icon of the Bard's endurance
regeneration song of the same rank (Rhythm of the Cosmos, 5165). A trial, easy to undo: the old value is kept in a small json
beside the database, not a copy of the database.

    python -I set_chant_perseverance_icon.py            (server must be stopped; sets 5165)
    python -I set_chant_perseverance_icon.py restore    (puts the old value back)
    python -I set_chant_perseverance_icon.py --db PATH  (another database file)
"""
import json, os, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
BACKUP = os.path.join(os.path.dirname(DB), 'set_chant_perseverance_icon.old_values.json')
SPELL = 1085
NEW_ICON = 5165


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        old = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            con.execute('UPDATE Spell SET Icon=? WHERE SpellID=?', (old['Icon'], SPELL))
        os.remove(BACKUP)
        print(f'restored Icon {old["Icon"]} on spell {SPELL}')
        return
    row = con.execute('SELECT Name, Icon FROM Spell WHERE SpellID=? AND Type=?', (SPELL, 'EnduranceRegenBuff')).fetchone()
    if row is None:
        sys.exit(f'Spell {SPELL} (EnduranceRegenBuff) not found.')
    old = json.load(open(BACKUP, encoding='utf-8')) if os.path.exists(BACKUP) else {'Icon': row[1]}
    json.dump(old, open(BACKUP, 'w', encoding='utf-8'), indent=1)    # the very first value is kept, whatever the number of runs
    with con:
        con.execute('UPDATE Spell SET Icon=? WHERE SpellID=?', (NEW_ICON, SPELL))
    print(f'{row[0]}: Icon {row[1]} -> {NEW_ICON}; old value {old["Icon"]} in {os.path.basename(BACKUP)}')


if __name__ == '__main__':
    main()
