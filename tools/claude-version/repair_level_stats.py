"""Repairs characters that reached their level without the attribute points of the levels (owner 2026-11-17: a level 50 Paladin
had only its 30 creation points, CON 70 instead of 115).

The rule (GamePlayer.OnLevelUp): from level 6 on, +1 per level to the class's primary stat, +1 every 2 levels to the secondary and +1
every 3 levels to the tertiary. A character is broken when its stats are exactly "race base + creation points" with the creation
budget spent to the point (30, CharacterStatValidator) and nothing from the levels. A character that already has the level points, or
anything that fits neither case, is left alone and listed.

    python -I repair_level_stats.py            (dry run: lists what it would change; the DB is not touched)
    python -I repair_level_stats.py apply      (server must be stopped; writes a backup file first)
    python -I repair_level_stats.py restore    (puts the stats back from the backup)
"""
import json, os, re, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
SERVER = os.path.join(REPO, 'source', 'server', 'GameServer')
DB = os.path.normpath(os.path.join(REPO, '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
BACKUP = os.path.join(HERE, 'repair_level_stats.backup.json')
STATS = ['STR', 'CON', 'DEX', 'QUI', 'INT', 'PIE', 'EMP', 'CHR']
COLUMN = {'STR': 'Strength', 'CON': 'Constitution', 'DEX': 'Dexterity', 'QUI': 'Quickness', 'INT': 'Intelligence',
          'PIE': 'Piety', 'EMP': 'Empathy', 'CHR': 'Charisma'}
BUDGET = 30


def read(path):
    return open(path, encoding='utf-8-sig').read()


def enum(path, name):
    body = read(path)
    body = body[body.index('enum ' + name):]
    return {m.group(1): int(m.group(2)) for m in re.finditer(r'(\w+)\s*=\s*(\d+)', body[:body.index('}')])}


def races():
    ids = enum(os.path.join(SERVER, 'Enums', 'eRace.cs'), 'eRace')
    text = read(os.path.join(SERVER, 'GlobalConstants.cs'))
    text = text[text.index('STARTING_STATS_DICT'):]
    out = {}
    for m in re.finditer(r'eRace\.(\w+),\s*new Dictionary<eStat, int>\(\)\s*\{(.*?)\}\},', text, re.S):
        out[ids[m.group(1)]] = {s: int(v) for s, v in re.findall(r'eStat\.(\w+)\}?,\s*(\d+)', m.group(2))}
    return out


def roles():
    ids = enum(os.path.join(SERVER, 'Enums', 'eCharacterClass.cs'), 'eCharacterClass')
    out = {}
    for folder in ('albion', 'midgard', 'hibernia', 'base'):
        base = os.path.join(SERVER, 'playerclasses', folder)
        for name in os.listdir(base):
            text = read(os.path.join(base, name))
            m = re.search(r'\[CharacterClass\(\(int\)eCharacterClass\.(\w+)', text)
            if not m or m.group(1) not in ids:
                continue
            found = {k: re.search(r'm_%sStat\s*=\s*eStat\.(\w+)' % k, text) for k in ('primary', 'secondary', 'tertiary')}
            out[ids[m.group(1)]] = tuple(found[k].group(1) if found[k] else None for k in ('primary', 'secondary', 'tertiary'))
    return out


def gains(level, role):
    primary, secondary, tertiary = role
    out = {s: 0 for s in STATS}
    for lvl in range(level, 5, -1):
        if primary: out[primary] += 1
        if secondary and (lvl - 6) % 2 == 0: out[secondary] += 1
        if tertiary and (lvl - 6) % 3 == 0: out[tertiary] += 1
    return out


def cost(above):
    return above + max(0, above - 10) + max(0, above - 15)


def spent(stats, base):
    """The creation budget a set of stats uses over a base, or None when a stat is below its base."""
    above = [stats[s] - base[s] for s in STATS]
    return None if min(above) < 0 else sum(cost(a) for a in above)


def classify(row, race_table, role_table):
    stats = {s: row[COLUMN[s]] for s in STATS}
    race, role = race_table.get(row['Race']), role_table.get(row['Class'])
    if race is None or role is None:
        return 'unknown', None
    due = gains(row['Level'], role)
    if not any(due.values()):
        return 'nothing due', None
    with_gains = {s: race[s] + due[s] for s in STATS}
    if spent(stats, with_gains) == BUDGET:
        return 'ok', due
    if spent(stats, race) == BUDGET:
        return 'missing', due
    return 'unclear', due


def main():
    mode = sys.argv[1] if len(sys.argv) > 1 else 'dry'
    if mode in ('apply', 'restore') and 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB if mode != 'dry' else 'file:%s?mode=ro' % DB.replace('\\', '/'), uri=(mode == 'dry'))
    if mode == 'restore':
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for char_id, stats in saved.items():
                con.execute('UPDATE DOLCharacters SET %s WHERE DOLCharacters_ID=?' % ','.join('%s=?' % COLUMN[s] for s in STATS),
                            [stats[s] for s in STATS] + [char_id])
        print('restored', len(saved))
        return
    race_table, role_table = races(), roles()
    con.row_factory = sqlite3.Row
    fixes, backup = [], {}
    for row in con.execute('SELECT * FROM DOLCharacters ORDER BY Level DESC'):
        verdict, due = classify(row, race_table, role_table)
        stats = {s: row[COLUMN[s]] for s in STATS}
        if verdict in ('missing', 'unclear'):
            print(f"{verdict:8} {row['Name']:12} class={row['Class']} race={row['Race']} level={row['Level']} stats={stats}"
                  + (f" due={ {s: n for s, n in due.items() if n} }" if due else ''))
        if verdict == 'missing':
            fixes.append((row['DOLCharacters_ID'], row['Name'], stats, {s: stats[s] + due[s] for s in STATS}))
            backup[row['DOLCharacters_ID']] = stats
    print(f'{len(fixes)} to repair')
    if mode == 'apply' and fixes:
        json.dump(backup, open(BACKUP, 'w', encoding='utf-8'), indent=1)
        with con:
            for char_id, name, _, new in fixes:
                con.execute('UPDATE DOLCharacters SET %s WHERE DOLCharacters_ID=?' % ','.join('%s=?' % COLUMN[s] for s in STATS),
                            [new[s] for s in STATS] + [char_id])
                print('repaired', name, {s: new[s] for s in STATS})
        print('backup', os.path.basename(BACKUP))


if __name__ == '__main__':
    main()
