"""Owner 2026-11-11: removes region 233, a second "Summoner's Hall" that cannot be entered.

Region 233 has a Regions row and 111 Mob rows but no Zones row, no passage into it (ZonePoint, Teleport), no area and no world
object, and no navmesh: the server prints "Couldn't find a zone for ..." for each of its 111 mobs at every start and none of them
ever spawns. The Summoner's Hall that is played is region 248 (zone 248, entered from regions 246, 276 and 277).

Deletes the 111 Mob rows of region 233 and the Regions row 233. Nothing else is touched (the loot rows named like those mobs also
belong to mobs of other regions and stay). Refuses to run if something else turns out to use region 233.

    python -I remove_region_233.py            (dry run: prints what would be deleted, writes nothing)
    python -I remove_region_233.py --apply    (server must be stopped; writes a backup next to the database)
    python -I remove_region_233.py restore    (server must be stopped; puts the rows back)
    python -I remove_region_233.py --db PATH  (another database file; combine with the commands above)
"""
import json, os, sqlite3, subprocess, sys
from collections import Counter

REGION = 233
HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'remove_region_233.backup.json')
KEYS = {'Mob': 'Mob_ID', 'Regions': 'Regions_ID'}


def server_running():
    return 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower()


def other_users(con):
    """Rows outside Mob and Regions that mention region 233: there must be none."""
    found = {}
    checks = {'Zones': 'RegionID', 'ZonePoint': 'TargetRegion', 'Teleport': 'RegionID', 'Area': 'Region', 'WorldObject': 'Region'}
    for table, column in checks.items():
        if con.execute('SELECT 1 FROM sqlite_master WHERE type=? AND name=?', ('table', table)).fetchone() is None:
            continue
        if column not in [r[1] for r in con.execute(f'PRAGMA table_info({table})')]:
            continue
        n = con.execute(f'SELECT COUNT(*) FROM {table} WHERE {column}=?', (REGION,)).fetchone()[0]
        if n:
            found[table] = n
    if con.execute('SELECT COUNT(*) FROM ZonePoint WHERE SourceRegion=?', (REGION,)).fetchone()[0]:
        found['ZonePoint (source)'] = 1
    return found


def main():
    dry = '--apply' not in sys.argv and 'restore' not in sys.argv
    if not dry and server_running():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(f'file:{DB}?mode=ro', uri=True) if dry else sqlite3.connect(DB)
    cols = {t: [r[1] for r in con.execute(f'PRAGMA table_info({t})')] for t in KEYS}

    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for table in ('Regions', 'Mob'):
                for row in saved[table]:
                    con.execute(f"INSERT INTO {table} ({','.join(cols[table])}) VALUES ({','.join('?' * len(cols[table]))})",
                                [row[c] for c in cols[table]])
        os.remove(BACKUP)
        print(f"restored {len(saved['Mob'])} mobs and {len(saved['Regions'])} region row")
        return

    if not dry and os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')
    used = other_users(con)
    if used:
        sys.exit(f'Region {REGION} is used elsewhere, nothing done: {used}')
    saved = {t: [dict(zip(cols[t], r)) for r in con.execute(
        f'SELECT * FROM {t} WHERE {"Region" if t == "Mob" else "RegionID"}=?', (REGION,))] for t in KEYS}
    names = Counter(r['Name'] for r in saved['Mob'])
    print(f"{len(saved['Regions'])} Regions row ({', '.join(r['Description'] for r in saved['Regions'])}) and {len(saved['Mob'])} Mob rows "
          f"({len(names)} names):")
    print(', '.join(f'{n} x{c}' for n, c in names.most_common()))
    if dry:
        print('Dry run: nothing written. Use --apply to change the database.')
        return

    json.dump(saved, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for table, rows in saved.items():
            for row in rows:
                con.execute(f'DELETE FROM {table} WHERE {KEYS[table]}=?', (row[KEYS[table]],))
    left = (con.execute('SELECT COUNT(*) FROM Mob WHERE Region=?', (REGION,)).fetchone()[0] +
            con.execute('SELECT COUNT(*) FROM Regions WHERE RegionID=?', (REGION,)).fetchone()[0])
    print(f"deleted {len(saved['Mob'])} mobs and {len(saved['Regions'])} region row (backup {os.path.basename(BACKUP)}); rows left for region {REGION}: {left}")


if __name__ == '__main__':
    main()
