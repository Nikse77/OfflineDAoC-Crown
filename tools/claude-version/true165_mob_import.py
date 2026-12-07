"""Import into the world the monsters of the "True 1.65" sibling database that ours lacks. Default is a read-only dry run.

    python true165_mob_import.py --sibling <opendaoc-165.sqlite3.db>              dry run: the list and the checks, nothing written
    python true165_mob_import.py --sibling <db> --apply                           write (server and launcher closed): backup first
    python true165_mob_import.py --restore                                        take away exactly what --apply added
    python true165_mob_import.py --sibling <db> --ids-out <file>                  also write the ids of the monsters outside dungeons, for the camp planner
    python true165_mob_import.py --sibling <db> --scope frontiers                 the old frontier zones too (own migration)
    python true165_mob_import.py --restore --scope frontiers                      take away exactly what the frontier import added

Owner 2026-11-22. Only monsters that can be fought for experience, in PvE zones: by default no frontier zone (the old frontiers of
the three realms: 11, 12, 14, 15, 111, 112, 113, 115, 210, 211, 212, 214); --scope frontiers adds them, under its own migration.
No battleground (regions 250 to 253), nothing that is a
merchant, a guard, a trainer or a script. The same test as /mobs (PlayerMobNavigator.IsExperienceMonster): neutral (realm 0),
level above 0, plain DOL.GS.GameNPC, none of the flags STEALTH, CANTTARGET, PEACE, STATUE or SWIMMING (a ghost or a flier is taken), no merchant list, no guild title, no special brain. A monster
is taken only when it is missing from our Mob table and from our archive of removed spawns (offline_classic165_removed_mobs: a
removal is not undone here), lies inside a zone of our world, and has its NPC template and equipment either in our database or
in the sibling's (the missing ones are copied). With the Detour library and the navmeshes, one that is not within 40 units of the
mesh, or that cannot be walked to from the nearest of our own spawns in its zone, is left out.

Loot follows the rule "real loot": a monster's drops (MobXLootTemplate, LootTemplate and the items they name) are copied only
when our database has no loot for that monster's name. Nothing of ours is changed or replaced.

The rows that --apply adds are listed in offline_true165_import_log (migration id below), so --restore removes exactly them. Run
it only with the server closed; a backup of the database goes to runtime/backups first.
"""
import argparse
import collections
import ctypes
import datetime
import sqlite3
import subprocess
from ctypes import POINTER, byref, c_bool, c_char_p, c_float, c_uint, c_ushort, c_void_p
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]  # <playable>/tools/claude-version/
DB = ROOT / 'runtime/data/opendaoc.sqlite3.db'
MIGRATION = 'true165-pve-mobs-v1'
DESCRIPTION = ('True 1.65 PvE monsters our world lacked: fightable neutral spawns outside the old frontiers and the battlegrounds, from '
               'period sources (CapnBry radar, Uthgard map dots, Prima guides), with the loot of the names that had none.')
FRONTIER_MIGRATION = 'true165-frontier-mobs-v1'
FRONTIER_DESCRIPTION = ('True 1.65 frontier monsters our world lacked: fightable neutral spawns in the old frontier zones, from period '
                        'sources (CapnBry radar, Uthgard map dots, Prima guides), with the loot of the names that had none.')
INCLUDE_FRONTIERS = False
FRONTIER = {1: {11, 12, 14, 15}, 100: {111, 112, 113, 115}, 200: {210, 211, 212, 214}}
BATTLEGROUNDS = range(250, 254)
# NPC flags (GameNPC.eFlags) that keep a monster out: stealth (0x02), cannot be targeted (0x08), peaceful (0x10), a statue (0x80),
# swimming (0x100; owner 2026-11-22). A ghost (0x01) and a flying monster (0x20) are fought as usual.
STEALTH, CANTTARGET, PEACE, STATUE, SWIMMING = 0x02, 0x08, 0x10, 0x80, 0x100
FLAG_MASK = STEALTH | CANTTARGET | PEACE | STATUE | SWIMMING
NAV_SNAP_UNITS = 40
ROUTE_END_UNITS = 150
# The regions that are dungeons (GameServer/world/Zone.cs, IsDungeon) and any region with a single zone at offset 1, 1 (Region.IsDungeon).
DUNGEON_REGIONS = frozenset([20, 21, 22, 23, 24, 50, 60, 61, 65, 66, 67, 68, 69, 92, 93, 98, 109, 125, 126, 127, 128, 129, 149, 150, 160,
    161, 180, 188, 190, 191, 196, 220, 221, 222, 223, 224, 227, 228, 229, 244, 245, 246, 247, 248, 249, 276, 277, 296, 297, 298, 326, 340,
    352, 356, 376, 377, 379, 382, 383, 386, 387, 388, 390, 395, 396, 397, 415, 443, 489])

# What each kind of added row is, for --restore: (table, key column)
KINDS = {
    'Mob': ('Mob', 'Mob_ID'),
    'NpcTemplate': ('NpcTemplate', 'NpcTemplate_ID'),
    'NpcEquipment': ('NpcEquipment', 'NPCEquipment_ID'),
    'MobXLoot': ('MobXLootTemplate', 'MobXLootTemplate_ID'),
    'LootTemplate': ('LootTemplate', 'LootTemplate_ID'),
    'Item': ('ItemTemplate', 'Id_nb'),
}


def zone_of(zones, region, x, y):
    for zone_id, name, ox, oy, width, height in zones.get(region, ()):
        if ox * 8192 <= x < (ox + width) * 8192 and oy * 8192 <= y < (oy + height) * 8192:
            return zone_id, name
    return None, None


def is_dungeon(zones, region):
    if region in DUNGEON_REGIONS:
        return True
    only = zones.get(region, ())
    return len(only) == 1 and only[0][2] == 1 and only[0][3] == 1  # the single zone at offset 1, 1


def why_not(row, zone_id):
    """The reason a monster is not a fightable PvE one, or None."""
    if not INCLUDE_FRONTIERS and zone_id in FRONTIER.get(row['Region'], ()):
        return 'frontier zone'
    if row['Region'] in BATTLEGROUNDS:
        return 'battleground'
    if row['Realm'] != 0:
        return 'not neutral'
    if not row['Level'] or row['Level'] <= 0:
        return 'level 0'
    if row['ClassType'] != 'DOL.GS.GameNPC':
        return 'class ' + row['ClassType'].rsplit('.', 1)[-1]
    if (row['Flags'] or 0) & FLAG_MASK:
        return 'stealth, peaceful, untargetable, statue or swimming flag'
    if row['ItemsListTemplateID']:
        return 'merchant list'
    if row['Guild']:
        return 'guild title'
    if row['Brain']:
        return 'special brain'
    return None


class Navmesh:
    """The Detour library through ctypes, only to ask whether a point is on the walkable ground of a zone."""

    def __init__(self, dll_path, nav_dir):
        self.nav_dir = nav_dir
        self.dll = ctypes.CDLL(str(dll_path))
        d = self.dll
        d.LoadNavMesh.argtypes = [c_char_p, POINTER(c_void_p)]
        d.LoadNavMesh.restype = c_bool
        d.CreateNavMeshQuery.argtypes = [c_void_p, POINTER(c_void_p)]
        d.CreateNavMeshQuery.restype = c_bool
        d.FindClosestPoint.argtypes = [c_void_p, POINTER(c_float), POINTER(c_float), POINTER(c_ushort), POINTER(c_float)]
        d.FindClosestPoint.restype = c_uint
        d.PathStraight.argtypes = [c_void_p, POINTER(c_float), POINTER(c_float), POINTER(c_float), POINTER(c_ushort),
                                   c_uint, POINTER(ctypes.c_int), POINTER(c_float), POINTER(c_ushort)]
        d.PathStraight.restype = c_uint
        self.zones = {}

    def _open(self, zone_id):
        path = self.nav_dir / f'zone{zone_id:03d}.nav'
        if not path.exists():
            return None
        mesh, query = c_void_p(), c_void_p()
        if not self.dll.LoadNavMesh(str(path).encode(), byref(mesh)) or not self.dll.CreateNavMeshQuery(mesh, byref(query)):
            return None
        return query

    @staticmethod
    def _vec(x, y, z):
        return (c_float * 3)(x / 32.0, z / 32.0, y / 32.0)

    def _snap(self, query, x, y, z):
        flt = (c_ushort * 2)(0xFFFF ^ 0x10, 0)
        out = (c_float * 3)()
        status = self.dll.FindClosestPoint(query, self._vec(x, y, z), self._vec(32, 32, 12000), flt, out)
        if not status & (1 << 30):
            return None
        return out[0] * 32.0, out[2] * 32.0, out[1] * 32.0

    def reachable(self, zone_id, start, goal):
        """True when a whole path leads from one point to the other on the zone's mesh (end within ROUTE_END_UNITS of the goal);
        None when the zone has no mesh."""
        if zone_id not in self.zones:
            self.zones[zone_id] = self._open(zone_id)
        query = self.zones[zone_id]
        if query is None:
            return None
        a, b = self._snap(query, *start), self._snap(query, *goal)
        if a is None or b is None:
            return False
        flt = (c_ushort * 2)(0xFFFF ^ 0x10, 0)
        count, points, flags = ctypes.c_int(0), (c_float * 12288)(), (c_ushort * 4096)()
        status = self.dll.PathStraight(query, self._vec(*a), self._vec(*b), self._vec(32, 32, 64), flt, 2, byref(count), points, flags)
        if not status & (1 << 30) or status & (1 << 6) or count.value == 0:  # failed, or only a partial path
            return False
        last = count.value - 1
        gx, gy = points[last * 3] * 32.0, points[last * 3 + 2] * 32.0
        return abs(gx - b[0]) <= ROUTE_END_UNITS and abs(gy - b[1]) <= ROUTE_END_UNITS

    def on_mesh(self, zone_id, x, y):
        """True or False; None when the zone has no mesh."""
        if zone_id not in self.zones:
            self.zones[zone_id] = self._open(zone_id)
        query = self.zones[zone_id]
        if query is None:
            return None
        flt = (c_ushort * 2)(0xFFFF ^ 0x10, 0)
        out = (c_float * 3)()
        status = self.dll.FindClosestPoint(query, self._vec(x, y, 5000), self._vec(32, 32, 12000), flt, out)
        if not status & (1 << 30):
            return False
        gx, gy = out[0] * 32.0, out[2] * 32.0
        return abs(gx - x) <= NAV_SNAP_UNITS and abs(gy - y) <= NAV_SNAP_UNITS


def build(db, sibling, nav):
    """The monsters to add and the rows they need, from the two databases (nothing is written)."""
    mob_columns = [r[1] for r in db.execute('PRAGMA table_info(Mob)')]
    zones = collections.defaultdict(list)
    for region, zone_id, name, ox, oy, width, height in db.execute(
            'SELECT RegionID, ZoneID, Name, OffsetX, OffsetY, Width, Height FROM Zones'):
        zones[region].append((zone_id, name, ox, oy, width, height))
    ours = {r[0] for r in db.execute('SELECT Mob_ID FROM Mob')}
    archived = {r[0] for r in db.execute('SELECT Mob_ID FROM offline_classic165_removed_mobs')}
    templates = {str(r[0]) for r in db.execute('SELECT TemplateId FROM NpcTemplate')}
    equipment = {r[0] for r in db.execute('SELECT DISTINCT TemplateID FROM NpcEquipment')}
    sibling_templates = {str(r[0]) for r in sibling.execute('SELECT TemplateId FROM NpcTemplate')}
    sibling_equipment = {r[0] for r in sibling.execute('SELECT DISTINCT TemplateID FROM NpcEquipment')}

    # Our own neutral spawns by zone: the places a bot already walks to; a new monster must be reachable from the nearest of them.
    seeds = collections.defaultdict(list)
    if nav is not None:
        for region, x, y, z in db.execute('SELECT Region, X, Y, Z FROM Mob WHERE Realm = 0'):
            zone_id, _ = zone_of(zones, region, x, y)
            if zone_id is not None:
                seeds[zone_id].append((x, y, z))

    chosen, left_out = [], collections.Counter()
    for values in sibling.execute('SELECT ' + ','.join('"' + c + '"' for c in mob_columns) + ' FROM Mob'):
        row = dict(zip(mob_columns, values))
        if row['Mob_ID'] in ours or row['Mob_ID'] in archived:
            continue
        zone_id, zone_name = zone_of(zones, row['Region'], row['X'], row['Y'])
        reason = None
        if zone_id is None:
            reason = 'outside every zone of our world'
        else:
            reason = why_not(row, zone_id)
        if reason is None:
            template = row['NPCTemplateID']
            if template not in (-1, None) and str(template) not in templates and str(template) not in sibling_templates:
                reason = 'template in neither database'
            elif row['EquipmentTemplateID'] and row['EquipmentTemplateID'] not in equipment and row['EquipmentTemplateID'] not in sibling_equipment:
                reason = 'equipment in neither database'
        if reason is None and nav is not None:
            on_mesh = nav.on_mesh(zone_id, row['X'], row['Y'])
            if on_mesh is False:
                reason = 'off the navmesh'
            elif on_mesh and seeds.get(zone_id):
                near = min(seeds[zone_id], key=lambda p: (p[0] - row['X']) ** 2 + (p[1] - row['Y']) ** 2)
                if nav.reachable(zone_id, near, (row['X'], row['Y'], row['Z'])) is False:
                    reason = 'no route from our nearest spawn'
        if reason:
            left_out[reason] += 1
        else:
            row['_zone'] = zone_name
            row['_dungeon'] = is_dungeon(zones, row['Region'])
            chosen.append(row)
    return mob_columns, chosen, left_out, templates, equipment


def copy_rows(db, sibling, table, key_column, values):
    """Copies the sibling's rows of a table whose lookup column is in values. Returns the primary keys that were added."""
    pk = dict(KINDS.values())[table]
    columns = [r[1] for r in sibling.execute(f'PRAGMA table_info({table})')]
    added = []
    for value in values:
        for row in sibling.execute(f'SELECT {",".join(chr(34) + c + chr(34) for c in columns)} FROM {table} WHERE "{key_column}"=?', (value,)):
            cursor = db.execute(f'INSERT OR IGNORE INTO {table} ({",".join(chr(34) + c + chr(34) for c in columns)}) '
                                f'VALUES ({",".join("?" * len(columns))})', row)
            if cursor.rowcount:
                added.append(row[columns.index(pk)])
    return added


def apply(db, sibling, mob_columns, chosen, templates, equipment):
    log = []  # (kind, key)
    stamp = datetime.datetime.now().strftime('%Y-%m-%d %H:%M:%S')
    needed_templates = {str(r['NPCTemplateID']) for r in chosen if r['NPCTemplateID'] not in (-1, None) and str(r['NPCTemplateID']) not in templates}
    needed_equipment = {r['EquipmentTemplateID'] for r in chosen if r['EquipmentTemplateID'] and r['EquipmentTemplateID'] not in equipment}
    for key in copy_rows(db, sibling, 'NpcTemplate', 'TemplateId', needed_templates): log.append(('NpcTemplate', key))
    for key in copy_rows(db, sibling, 'NpcEquipment', 'TemplateID', needed_equipment): log.append(('NpcEquipment', key))

    for row in chosen:
        cursor = db.execute('INSERT OR IGNORE INTO Mob (' + ','.join('"' + c + '"' for c in mob_columns) + ') VALUES (' +
                            ','.join('?' for _ in mob_columns) + ')', [row[c] for c in mob_columns])
        if cursor.rowcount:
            log.append(('Mob', row['Mob_ID']))

    # Loot, by the monster's name, only where our database has none for that name.
    names = {r['Name'] for r in chosen}
    ours = {r[0].lower() for r in db.execute('SELECT DISTINCT MobName FROM MobXLootTemplate')}
    links = collections.defaultdict(list)
    link_columns = [r[1] for r in sibling.execute('PRAGMA table_info(MobXLootTemplate)')]
    for row in sibling.execute('SELECT ' + ','.join('"' + c + '"' for c in link_columns) + ' FROM MobXLootTemplate'):
        links[row[0].lower()].append(row)
    loot_names, items = set(), set()
    for name in names:
        if name.lower() in ours or name.lower() not in links:
            continue
        for row in links[name.lower()]:
            cursor = db.execute('INSERT OR IGNORE INTO MobXLootTemplate (' + ','.join('"' + c + '"' for c in link_columns) + ') VALUES (' +
                                ','.join('?' * len(link_columns)) + ')', row)
            if cursor.rowcount:
                log.append(('MobXLoot', row[link_columns.index('MobXLootTemplate_ID')]))
            loot_names.add(row[link_columns.index('LootTemplateName')])
    loot_columns = [r[1] for r in sibling.execute('PRAGMA table_info(LootTemplate)')]
    for template in loot_names:
        for row in sibling.execute('SELECT ' + ','.join('"' + c + '"' for c in loot_columns) + ' FROM LootTemplate WHERE TemplateName=?', (template,)):
            cursor = db.execute('INSERT OR IGNORE INTO LootTemplate (' + ','.join('"' + c + '"' for c in loot_columns) + ') VALUES (' +
                                ','.join('?' * len(loot_columns)) + ')', row)
            if cursor.rowcount:
                log.append(('LootTemplate', row[loot_columns.index('LootTemplate_ID')]))
            items.add(row[loot_columns.index('ItemTemplateID')])
    have = {r[0] for r in db.execute('SELECT Id_nb FROM ItemTemplate')}
    item_columns = [r[1] for r in sibling.execute('PRAGMA table_info(ItemTemplate)')]
    for item in items:
        if item in have:
            continue
        for row in sibling.execute('SELECT ' + ','.join('"' + c + '"' for c in item_columns) + ' FROM ItemTemplate WHERE Id_nb=?', (item,)):
            cursor = db.execute('INSERT OR IGNORE INTO ItemTemplate (' + ','.join('"' + c + '"' for c in item_columns) + ') VALUES (' +
                                ','.join('?' * len(item_columns)) + ')', row)
            if cursor.rowcount:
                log.append(('Item', row[item_columns.index('Id_nb')]))

    db.execute('CREATE TABLE IF NOT EXISTS offline_true165_import_log (MigrationId TEXT NOT NULL, Kind TEXT NOT NULL, RowKey TEXT NOT NULL, '
               'PRIMARY KEY (MigrationId, Kind, RowKey))')
    db.executemany('INSERT OR IGNORE INTO offline_true165_import_log VALUES (?,?,?)', [(MIGRATION, k, str(v)) for k, v in log])
    db.execute('CREATE TABLE IF NOT EXISTS offline_world_migrations (MigrationId TEXT PRIMARY KEY, AppliedUtc TEXT NOT NULL, '
               'Description TEXT NOT NULL, ArchivedRows INTEGER NOT NULL)')
    archived_rows = db.execute('SELECT COUNT(*) FROM offline_true165_import_log WHERE MigrationId=? AND Kind=?',
                               (MIGRATION, 'Mob')).fetchone()[0]
    db.execute('INSERT OR REPLACE INTO offline_world_migrations VALUES (?,?,?,?)',
               (MIGRATION, datetime.datetime.now(datetime.timezone.utc).isoformat(), DESCRIPTION, archived_rows))
    without_loot = sorted(n for n in names if n.lower() not in ours and n.lower() not in links)
    return collections.Counter(k for k, _ in log), loot_names, without_loot


def restore(db):
    exists = db.execute("SELECT 1 FROM sqlite_master WHERE name='offline_true165_import_log'").fetchone()
    if not exists:
        return collections.Counter()
    removed = collections.Counter()
    for kind, key in db.execute('SELECT Kind, RowKey FROM offline_true165_import_log WHERE MigrationId=?', (MIGRATION,)).fetchall():
        table, column = KINDS[kind]
        cursor = db.execute(f'DELETE FROM {table} WHERE "{column}"=?', (key,))
        removed[kind] += cursor.rowcount
    db.execute('DELETE FROM offline_true165_import_log WHERE MigrationId=?', (MIGRATION,))
    db.execute('DELETE FROM offline_world_migrations WHERE MigrationId=?', (MIGRATION,))
    return removed


def report(chosen, left_out):
    print(f'{len(chosen)} monsters to add ({sum(1 for r in chosen if r["_dungeon"])} of them in dungeons); left out: {sum(left_out.values())}')
    for reason, count in left_out.most_common():
        print(f'  left out {count:5d}  {reason}')
    by_zone = collections.Counter(r['_zone'] for r in chosen)
    print('by zone:', ', '.join(f'{z} {c}' for z, c in by_zone.most_common()))
    levels = collections.Counter(min(r['Level'] // 10 * 10, 90) for r in chosen)
    print('by level:', ', '.join(f'{lo}-{lo + 9}: {c}' for lo, c in sorted(levels.items())))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--sibling', type=Path, help='the True 1.65 database (opendaoc-165.sqlite3.db)')
    parser.add_argument('--apply', action='store_true')
    parser.add_argument('--restore', action='store_true')
    parser.add_argument('--scope', choices=('pve', 'frontiers'), default='pve',
                        help='pve (default): the old frontier zones and the battlegrounds are excluded; '
                             'frontiers: also the old frontier zones, under the true165-frontier-mobs-v1 migration')
    parser.add_argument('--include-frontiers', action='store_true', help='same as --scope frontiers')
    parser.add_argument('--db', type=Path, default=DB, help='our database (a copy for a test)')
    parser.add_argument('--ids-out', type=Path, help='write the Mob_ID of every monster outside a dungeon that would be added to this file (one per line)')
    parser.add_argument('--no-navmesh', action='store_true', help='skip the navmesh test')
    parser.add_argument('--navmesh-dir', type=Path, help='the zoneNNN.nav files (default: runtime/server/navmesh next to the database)')
    parser.add_argument('--detour', type=Path, help='Detour.dll (default: runtime/server/lib next to the database)')
    parser.add_argument('--backups', type=Path, help='where the backup goes (default: runtime/backups next to the database)')
    args = parser.parse_args()
    if args.restore and args.apply:
        parser.error('--apply and --restore do not go together')
    if not args.restore and args.sibling is None:
        parser.error('--sibling is required')

    global INCLUDE_FRONTIERS, MIGRATION, DESCRIPTION
    if args.include_frontiers or args.scope == 'frontiers':
        INCLUDE_FRONTIERS = True
        MIGRATION = FRONTIER_MIGRATION
        DESCRIPTION = FRONTIER_DESCRIPTION

    writing = args.apply or args.restore
    if writing and args.db == DB:
        running = subprocess.check_output(['powershell', '-NoProfile', '-Command',
            'Get-Process CoreServer,DOLServer,OfflineDAoC -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessName; exit 0'], text=True)
        if running.strip():
            raise RuntimeError('Close the server and the launcher before writing: ' + running.strip())
    db = sqlite3.connect(str(args.db) if writing else f'file:{args.db.as_posix()}?mode=ro', uri=not writing)
    db.row_factory = None

    if args.restore:
        label = 'true165-frontier-mobs-restore' if INCLUDE_FRONTIERS else 'true165-pve-mobs-restore'
        backup = backup_to(db, label, args.backups or args.db.resolve().parent.parent / 'backups')
        removed = restore(db)
        db.commit()
        print('Restored. Removed:', dict(removed), ' Backup:', backup)
        return

    sibling = sqlite3.connect(f'file:{args.sibling.as_posix()}?mode=ro', uri=True)
    runtime = args.db.resolve().parent.parent  # <playable>/runtime
    nav_dir = args.navmesh_dir or runtime / 'server/navmesh'
    detour = args.detour or runtime / 'server/lib/Detour.dll'
    nav = Navmesh(detour, nav_dir) if not args.no_navmesh and detour.exists() and nav_dir.exists() else None
    if nav is None:
        print('(no navmesh test: the Detour library or the navmeshes are not here)')
    mob_columns, chosen, left_out, templates, equipment = build(db, sibling, nav)
    report(chosen, left_out)
    if args.ids_out:
        camp_ids = sorted(r['Mob_ID'] for r in chosen if not r['_dungeon'])
        args.ids_out.write_text(''.join(i + '\n' for i in camp_ids), encoding='utf-8')
        print(f'{len(camp_ids)} ids written to {args.ids_out} (the monsters outside dungeons: the camp planner makes no camp in a dungeon)')
    if not args.apply:
        print('Dry run: nothing written. Use --apply with the server closed.')
        return
    label = 'true165-frontier-mobs' if INCLUDE_FRONTIERS else 'true165-pve-mobs'
    backup = backup_to(db, label, args.backups or runtime / 'backups')
    db.execute('BEGIN')
    added, loot_names, without_loot = apply(db, sibling, mob_columns, chosen, templates, equipment)
    db.commit()
    print('Applied. Added:', dict(added), ' Backup:', backup)
    print(f'loot copied from the sibling for {len(loot_names)} loot templates; {len(without_loot)} names have no loot in either database')


def backup_to(db, label, parent):
    stamp = datetime.datetime.now().strftime('%Y%m%d-%H%M%S')
    folder = parent / f'{label}-{stamp}'
    folder.mkdir(parents=True, exist_ok=False)
    with sqlite3.connect(folder / 'opendaoc.sqlite3.db') as copy:
        db.backup(copy)
    return folder


if __name__ == '__main__':
    main()
