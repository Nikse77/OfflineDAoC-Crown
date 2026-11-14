"""Owner 2026-11-14: the charged effects of the Realm Enchanter (DOL.GS.RealmEnchanter) last 60 minutes. They use spells the world's
own items carry, shared with those items and the elixirs, so this adds copies of the seven timed ones with ids of their own and a
duration of 3,600 seconds; the Enchanter points to the copies and nothing else in the world changes. The three instant effects (heal,
power restore, endurance restore) have no duration and stay as they are.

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
# (the world's spell, the copy): magic shield, acuity 75, dex/qui 63, str/con 75, combat speed, power regen, endurance regen
COPIES = [(2665, 995001), (31130, 995002), (31132, 995003), (3537, 995004), (31022, 995005), (31034, 995006), (31030, 995007)]


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        ids = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            n = con.execute(f"DELETE FROM Spell WHERE SpellID IN ({','.join('?' * len(ids))})", ids).rowcount
        os.remove(BACKUP)
        print(f'removed {n}')
        return
    if os.path.exists(BACKUP) or con.execute(f"SELECT 1 FROM Spell WHERE SpellID IN ({','.join('?' * len(COPIES))})",
                                              [new for _, new in COPIES]).fetchone():
        sys.exit('Already there.')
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
    with con:
        for row in rows:
            con.execute(f"INSERT INTO Spell ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
    json.dump([new for _, new in COPIES], open(BACKUP, 'w', encoding='utf-8'))
    print(f'added {len(rows)} spells of {DURATION // 60} minutes')


if __name__ == '__main__':
    main()
