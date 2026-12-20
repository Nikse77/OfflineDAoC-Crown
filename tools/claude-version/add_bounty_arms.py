"""Owner 2026-11-19: the Bounty Armsmaster (DOL.GS.BountyArmsMaster) sells, for bounty points, a set of arms for every class the server
handles: one-handed weapons (right and left hand), two-handed weapons, staffs, bows, instruments and shields, named
bp_<class>_<kind> (bp_<class>_<kind>_left for the left hand). They are free for now: Price is 0 (bounty points), so charging one day
is a change of data. Each player is offered the items of their own class only (the item list bounty_arms_<class id>).

Every item is a copy of the best level 50 item of its kind in the database (no spell, no proc, quality 100: the same damage and
speed as the real ones), renamed and given the bonuses below. The bonuses come in pairs (a stat and the cap bonus of that stat, the
same value), five pairs to an item (ten bonus slots):
  * alone in the hand set (two-handed, staff, bow, instrument): three attributes of the class at +26, hits +200, power +50
    (a class that uses power) or one resist +5;
  * the right hand of a pair: three attributes at +13, hits +200, power +50 or one resist +5;
  * the left hand or the shield of a pair: three attributes at +13 and two resists +5 that the right hand does not have, so the
    caps of the two do not add.
The attributes are the three of the class (primary, secondary, tertiary); Acuity stands for the casting stat of a class an Acuity
bonus works for. Physical resists (slash, crush, thrust) for the classes whose first stat is not their casting stat, magical ones
(body, spirit, energy) for the others.

    python -I add_bounty_arms.py                    (preview only: prints the summary, writes nothing; the server may run)
    python -I add_bounty_arms.py --csv FILE         (also writes every item and its bonuses to FILE)
    python -I add_bounty_arms.py apply              (server must be stopped)
    python -I add_bounty_arms.py restore            (removes what apply added)
    python -I add_bounty_arms.py --db PATH          (another database file)

The spots of the masters are not checked against the navmesh or the buildings: look at them in game.
"""
import csv, glob, json, math, os, re, sqlite3, subprocess, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..', '..'))
SERVER = os.path.join(ROOT, 'source', 'server', 'GameServer')
DB = os.path.normpath(os.path.join(ROOT, '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if not os.path.exists(DB):
    DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
BACKUP = os.path.join(os.path.dirname(DB), 'add_bounty_arms.backup.json')
PACKAGE = 'bounty_arms'
NPC_CLASS = 'DOL.GS.BountyArmsMaster'
NPC_NAME = 'Bounty Armsmaster'
NPC_MODEL = 1741
REALM_OF = {}  # filled from the identity generator
NOW = '2026-11-19 00:00:00'
ITEM_BONUS = 35  # the item bonus ("Bonus: 35%"): owner 2026-11-19; 2,282 of the real level 50 items of quality 100 have it

# The Bounty Reskin Master spot of each capital (add_bounty_reskin_master.py); the armsmaster stands this far to its right.
SIDE_OFFSET = 150

# eProperty values
STAT = {'STR': 1, 'DEX': 2, 'CON': 3, 'QUI': 4, 'INT': 5, 'PIE': 6, 'EMP': 7, 'CHR': 8}
STAT_CAP = {k: 200 + v for k, v in STAT.items()}  # StrCapBonus 201 .. ChaCapBonus 208
ACUITY, ACUITY_CAP = 156, 209
HITS, HITS_CAP = 10, 210
POWER, POWER_CAP = 196, 211
RESIST = {'body': 11, 'cold': 12, 'crush': 13, 'energy': 14, 'heat': 15, 'matter': 16, 'slash': 17, 'spirit': 18, 'thrust': 19}
NO_ACUITY = {'Scout', 'Hunter', 'Ranger', 'Nightshade'}
NO_POWER = {'Scout'}  # a casting stat in the class file, but no spell line in the database

# kind -> (Object_Type, Item_Type, Hand, preferred Type_Damage values)
RIGHT, LEFT, TWO, RANGED = 10, 11, 12, 13
KINDS = {
    'crush': (2, RIGHT, 0, (1,)), 'slash': (3, RIGHT, 0, (2,)), 'thrust': (4, RIGHT, 0, (3,)),
    'flex': (24, RIGHT, 0, (1, 2)), 'sword': (11, RIGHT, 0, (2,)), 'hammer': (12, RIGHT, 0, (1,)), 'axe': (13, RIGHT, 0, (2,)),
    'blades': (19, RIGHT, 0, (2,)), 'blunt': (20, RIGHT, 0, (1,)), 'piercing': (21, RIGHT, 0, (3,)), 'h2h': (25, RIGHT, 0, (2, 3)),
    '2h': (6, TWO, 1, (2,)), 'polearm': (7, TWO, 1, (2,)), 'staff': (8, TWO, 1, (1,)), 'large': (22, TWO, 1, (2,)),
    'cspear': (23, TWO, 1, (3,)), 'scythe': (26, TWO, 1, (2,)), 'spear': (14, TWO, 1, (3,)),
    'crossbow': (10, RANGED, 1, (3,)), 'longbow': (9, RANGED, 1, (3,)), 'composite': (15, RANGED, 1, (3,)), 'recurve': (18, RANGED, 1, (3,)),
    'instrument': (45, TWO, 1, (0,)), 'leftaxe': (17, LEFT, 2, (2,)),
    # Midgard has no two-handed specialization: its two-handed swords, axes and hammers are the Sword, Axe and Hammer ones with Item_Type 12.
    'sword2h': (11, TWO, 1, (2,)), 'axe2h': (13, TWO, 1, (2,)), 'hammer2h': (12, TWO, 1, (1,)),
}
TWO_HANDED_OF = {'sword': 'sword2h', 'axe': 'axe2h', 'hammer': 'hammer2h'}  # right-hand kind -> its two-handed kind (a class that has the first has the second)
LEFT_OF = {'crush': (2, 1), 'slash': (3, 2), 'thrust': (4, 3), 'blades': (19, 2), 'blunt': (20, 1), 'piercing': (21, 3), 'h2h': (25, 2)}
RIGHT_KINDS = ['crush', 'slash', 'thrust', 'flex', 'axe', 'hammer', 'sword', 'blades', 'blunt', 'piercing', 'h2h']
TWO_KINDS = ['2h', 'polearm', 'staff', 'large', 'cspear', 'scythe', 'spear']
RANGED_KINDS = ['crossbow', 'longbow', 'composite', 'recurve']

SPEC_KIND = {
    'Crush': 'crush', 'Slash': 'slash', 'Thrust': 'thrust', 'Two Handed': '2h', 'Polearm': 'polearm', 'Flexible': 'flex',
    'Crossbows': 'crossbow', 'Longbows': 'longbow', 'Staff': 'staff', 'Instruments': 'instrument', 'Axe': 'axe', 'Hammer': 'hammer',
    'Sword': 'sword', 'Left Axe': 'leftaxe', 'Hand to Hand': 'h2h', 'Spear': 'spear', 'Composite Bow': 'composite',
    'Blades': 'blades', 'Blunt': 'blunt', 'Piercing': 'piercing', 'Large Weapons': 'large', 'Celtic Spear': 'cspear',
    'Scythe': 'scythe', 'Recurve Bow': 'recurve', 'Dual Wield': 'dualwield', 'Celtic Dual': 'celticdual',
}
ABILITY_KIND = {
    'Weaponry: Crushing': 'crush', 'Weaponry: Slashing': 'slash', 'Weaponry: Thrusting': 'thrust', 'Weaponry: Two Handed': '2h',
    'Weaponry: Polearms': 'polearm', 'Weaponry: Crossbow': 'crossbow', 'Weaponry: Longbows': 'longbow', 'Weaponry: Staves': 'staff',
    'Weaponry: Instruments': 'instrument', 'Weaponry: Axes': 'axe', 'Weaponry: Hammers': 'hammer', 'Weaponry: Swords': 'sword',
    'Weaponry: Left Axes': 'leftaxe', 'Weaponry: Hand to Hand': 'h2h', 'Weaponry: Spears': 'spear',
    'Weaponry: Composite Bows': 'composite', 'Weaponry: Blades': 'blades', 'Weaponry: Blunt': 'blunt',
    'Weaponry: Piercing': 'piercing', 'Weaponry: Large Weapons': 'large', 'Weaponry: Celtic Spears': 'cspear',
    'Weaponry: Scythe': 'scythe', 'Weaponry: Recurved Bows': 'recurve', 'Weaponry: Flexible': 'flex',
}
SPOTS = {  # region -> (x, y, z, heading) of the Bounty Reskin Master (add_bounty_reskin_master.py)
    10: (36310, 29565, 7999, 4091),  # Owner 2026-11-24: moved 100 east
    101: (33174, 29429, 8763, 939),
    201: (32004, 33631, 7971, 1212),
}


def read(path):
    with open(path, encoding='utf-8') as f:
        return f.read()


def handled_classes():
    """The classes the server creates: the ones the bot generator rolls (disabled_classes excludes the rest)."""
    gen = read(os.path.join(SERVER, 'bots', 'autonomous', 'AutonomousBotIdentityGenerator.cs'))
    enum = read(os.path.join(SERVER, 'Enums', 'eCharacterClass.cs'))
    ids = {m.group(1): int(m.group(2)) for m in re.finditer(r'\b(\w+)\s*=\s*(\d+),', enum)}
    out = []
    realm = None
    for line in gen.splitlines():
        m = re.search(r'\[eRealm\.(\w+)\]', line)
        if m:
            realm = {'Albion': 1, 'Midgard': 2, 'Hibernia': 3}[m.group(1)]
        m = re.search(r'new\(eCharacterClass\.(\w+),', line)
        if m and realm:
            out.append((m.group(1), ids[m.group(1)], realm))
    return out


def class_stats(name):
    text = read(glob.glob(os.path.join(SERVER, 'playerclasses', '*', 'Class' + name + '.cs'))[0])
    d = {}
    for key in ('primary', 'secondary', 'tertiary', 'mana'):
        m = re.search(r'm_' + key + r'Stat\s*=\s*eStat\.(\w+)', text)
        d[key] = m.group(1) if m else None
    return d


def class_kinds(con, class_id):
    """What the class can use, from its specialization lines and the weapon abilities of its careers."""
    specs = [r[0] for r in con.execute('SELECT SpecKeyName FROM ClassXSpecialization WHERE ClassID=? ORDER BY LevelAcquired', (class_id,))]
    kinds, shield = [], 0
    for spec in specs:
        if spec in SPEC_KIND and SPEC_KIND[spec] not in kinds:
            kinds.append(SPEC_KIND[spec])
        for key, level, spec_level in con.execute('SELECT AbilityKey,AbilityLevel,SpecLevel FROM SpecXAbility WHERE Spec=?', (spec,)):
            if key in ABILITY_KIND and ABILITY_KIND[key] not in kinds:
                kinds.append(ABILITY_KIND[key])
            if key == 'Shield' and spec_level <= 50:
                shield = max(shield, min(level, 3))
    return kinds, shield


# Owner 2026-12-20: the Cleric, Druid, Healer and Shaman arms give Dexterity instead of their tertiary Strength.
ATTRIBUTE_OVERRIDE = {name: {'STR': 'DEX'} for name in ('Cleric', 'Druid', 'Healer', 'Shaman')}


def attributes(name, stats):
    """The three attributes of a class as (stat property, cap property) pairs; Acuity for its casting stat when that works."""
    out = []
    for key in ('primary', 'secondary', 'tertiary'):
        stat = ATTRIBUTE_OVERRIDE.get(name, {}).get(stats[key], stats[key])
        if stat == stats['mana'] and name not in NO_ACUITY and stat in ('INT', 'PIE', 'EMP', 'CHR'):
            pair = (ACUITY, ACUITY_CAP)
        else:
            pair = (STAT[stat], STAT_CAP[stat])
        if pair not in out:
            out.append(pair)
    return out


def bonuses(pairs):
    """Bonus1..Bonus10 and their types from a list of (type, value) pairs (two slots each: the stat, then its cap)."""
    rows = []
    for (stat, cap), value in pairs:
        rows.append((stat, value))
        rows.append((cap, value))
    assert len(rows) <= 10, rows
    return rows


def item_plans(name, class_id, realm, stats, kinds, shield):
    """The items of a class: (item name, kind, hand, base spec (object, item type, hand, damages), bonus pairs)."""
    uses_power = stats['mana'] is not None and name not in NO_POWER
    caster = stats['mana'] is not None and stats['primary'] == stats['mana']
    r1, r2, r3 = ('body', 'spirit', 'energy') if caster else ('slash', 'crush', 'thrust')
    attrs = attributes(name, stats)
    low = name.lower()
    plans = []

    def bonus_list(attr_value, extra):
        return [(a, attr_value) for a in attrs] + extra

    hits = [((HITS, HITS_CAP), 200)]
    power_or_resist = [((POWER, POWER_CAP), 50)] if uses_power else [((RESIST[r1], RESIST[r1] + 210), 5)]
    right_extra = hits + power_or_resist
    left_extra = [((RESIST[r2], RESIST[r2] + 210), 5), ((RESIST[r3], RESIST[r3] + 210), 5)] if uses_power else \
                 [((RESIST[r2], RESIST[r2] + 210), 5), ((RESIST[r3], RESIST[r3] + 210), 5)]
    rights = [k for k in RIGHT_KINDS if k in kinds]
    lefts = []
    if 'dualwield' in kinds:
        lefts += [k for k in rights if k in ('crush', 'slash', 'thrust')]
    if 'celticdual' in kinds:
        lefts += [k for k in rights if k in ('blades', 'blunt', 'piercing')]
    if 'h2h' in kinds:
        lefts.append('h2h')
    has_left_side = bool(lefts) or 'leftaxe' in kinds or shield > 0
    for kind in rights:
        plans.append((f'bp_{low}_{kind}', kind, KINDS[kind], bonus_list(13 if has_left_side else 26, right_extra)))
    for kind in lefts:
        obj, dmg = LEFT_OF[kind]
        plans.append((f'bp_{low}_{kind}_left', kind + ' (left)', (obj, LEFT, 2, (dmg,)), bonus_list(13, left_extra)))
    if 'leftaxe' in kinds:
        plans.append((f'bp_{low}_leftaxe', 'leftaxe', KINDS['leftaxe'], bonus_list(13, left_extra)))
    for kind in TWO_KINDS + RANGED_KINDS:
        if kind in kinds:
            plans.append((f'bp_{low}_{kind}', kind, KINDS[kind], bonus_list(26, right_extra)))
    for kind, two in TWO_HANDED_OF.items():
        if kind in kinds:
            plans.append((f'bp_{low}_{kind}_2h', two, KINDS[two], bonus_list(26, right_extra)))
    if 'instrument' in kinds:
        plans.append((f'bp_{low}_instrument', 'instrument', KINDS['instrument'], bonus_list(26, right_extra)))
    if shield == 3:
        # A class that can use every shield is offered the medium and the large one (owner 2026-11-19).
        plans.append((f'bp_{low}_shield_medium', 'shield medium', (42, LEFT, 2, (2,)), bonus_list(13, left_extra)))
        plans.append((f'bp_{low}_shield_large', 'shield large', (42, LEFT, 2, (3,)), bonus_list(13, left_extra)))
    elif shield:
        plans.append((f'bp_{low}_shield', f'shield {shield}', (42, LEFT, 2, (shield,)), bonus_list(13, left_extra)))
    return plans


INSTRUMENT_OF_REALM = {1: 2, 3: 4}
SHIELD_SPEED = {2: 30, 3: 35}  # by size: medium 3.0, large 3.5 (owner 2026-11-19); the small shield keeps the speed of its item
# A speed the owner asked for, in tenths of a second, by (object type, item type); the item of that speed (or the nearest) is taken.
WANTED_SPEED = {(3, RIGHT): 33, (4, RIGHT): 32}  # slashing one-handed 3.3, thrusting 3.2 (owner 2026-11-19)
WANTED_SPEED.update({(11, RIGHT): 32, (13, RIGHT): 34, (12, RIGHT): 33})  # Midgard sword 3.2, axe 3.4, hammer 3.3 (owner 2026-11-19)
# Midgard two-handed sword, axe and hammer: 4.3 like the Albion two-handed (the owner gave no figure for them; the fastest of the kind is 4.2)
WANTED_SPEED.update({(11, TWO): 43, (13, TWO): 43, (12, TWO): 43})
WANTED_SPEED.update({(24, RIGHT): 32, (19, RIGHT): 31, (20, RIGHT): 34})  # flexible 3.2, Hibernia blades 3.1, blunt 3.4 (owner 2026-11-19)
# Two-handed weapons, staffs and bows (owner 2026-11-19): two-handed 4.3, polearm 4.8, large weapons 5.0, Celtic spear 4.5, spear 4.0,
# scythe 3.9, staff 3.0, longbow 5.0, composite bow 4.4, recurve bow 4.2. The crossbow keeps the speed of its item.
WANTED_SPEED.update({(6, TWO): 43, (7, TWO): 48, (22, TWO): 50, (23, TWO): 45, (14, TWO): 40, (26, TWO): 39, (8, TWO): 30,
                     (9, RANGED): 50, (15, RANGED): 44, (18, RANGED): 42})
for _left_object in (2, 3, 4, 17, 19, 20, 21, 25):
    WANTED_SPEED[(_left_object, LEFT)] = 30  # every left-hand weapon: 3.0 (owner 2026-11-19)
FAST_SHARE = 0.25  # owner 2026-11-19: a medium speed that leans to the fastest: the speed a quarter of the items of the kind are as fast as


def base_item(con, spec, realm):
    """
    The level 50 item of the kind (no spell, no proc, quality 100; the class's realm first, then any) whose speed is the
    FAST_SHARE quantile of the speeds of those items, so the weapon is of a medium speed leaning to the fastest, and the best damage
    among those of that speed. A shield or an instrument has no speed to pick: the best one.
    """
    obj, item_type, hand, damages = spec
    marks = ','.join('?' * len(damages))
    cols = [r[1] for r in con.execute('PRAGMA table_info(ItemTemplate)')]
    speed, dps = cols.index('SPD_ABS'), cols.index('DPS_AF')
    # A kind with no clean item of quality 100 (the left axe) falls back to the best of quality 85; the copy is made quality 100.
    for min_quality, realm_filter in ((99, ' AND Realm=?'), (99, ''), (85, ' AND Realm=?'), (85, '')):
        params = [obj, item_type, hand] + list(damages) + [min_quality] + ([realm] if realm_filter else [])
        rows = con.execute(
            "SELECT * FROM ItemTemplate WHERE Object_Type=? AND Item_Type=? AND Hand=? AND Type_Damage IN (" + marks + ") AND Level>=50 "
            "AND Quality>=? AND IFNULL(SpellID,0)=0 AND IFNULL(SpellID1,0)=0 AND IFNULL(ProcSpellID,0)=0 AND IFNULL(ProcSpellID1,0)=0 "
            "AND IFNULL(PoisonSpellID,0)=0 AND IFNULL(Charges,0)=0 AND Id_nb NOT LIKE 'offline50!_%' ESCAPE '!' "
            "AND IFNULL(PackageID,'')<>'" + PACKAGE + "'" + realm_filter, params).fetchall()
        if not rows:
            continue
        if obj == 45:
            # An instrument's DPS_AF is its kind (1 drum, 2 lute, 3 flute, 4 harp), not damage: the Minstrel's lute, the Bard's harp.
            wanted = INSTRUMENT_OF_REALM.get(realm)
            rows = [r for r in rows if r[dps] == wanted and r[speed] == 0] or rows
            return min(rows, key=lambda r: (-r[cols.index('Level')], r[cols.index('Id_nb')]))
        if obj == 42:
            return max(rows, key=lambda r: (r[dps], r[cols.index('Level')]))
        speeds = sorted(r[speed] for r in rows)
        target = WANTED_SPEED.get((obj, item_type), speeds[min(len(speeds) - 1, int(len(speeds) * FAST_SHARE))])
        return min(rows, key=lambda r: (abs(r[speed] - target), -r[dps], -r[cols.index('Level')]))
    return None


def build(con):
    cols = [r[1] for r in con.execute('PRAGMA table_info(ItemTemplate)')]
    items, lists, skipped = [], {}, []
    for name, class_id, realm in handled_classes():
        stats = class_stats(name)
        kinds, shield = class_kinds(con, class_id)
        for slot, (item_id, label, spec, pairs) in enumerate(item_plans(name, class_id, realm, stats, kinds, shield)):
            base = base_item(con, spec, realm)
            if base is None:
                skipped.append((item_id, spec))
                continue
            row = dict(zip(cols, base))
            wanted = SHIELD_SPEED.get(spec[3][0]) if spec[0] == 42 else WANTED_SPEED.get((spec[0], spec[1]))
            if wanted is not None:
                # The copy takes exactly the speed asked for, at the standard damage of a level 50 weapon.
                row['SPD_ABS'] = wanted
                row['DPS_AF'] = max(row['DPS_AF'], 165)
            rows = bonuses(pairs)
            for n in range(1, 11):
                row[f'Bonus{n}'] = rows[n - 1][1] if n <= len(rows) else 0
                row[f'Bonus{n}Type'] = rows[n - 1][0] if n <= len(rows) else 0
            row.update(Id_nb=item_id, Name=item_id, Level=50, Quality=100, Bonus=ITEM_BONUS, ExtraBonus=0, ExtraBonusType=0, Price=0,
                       Realm=realm, AllowedClasses=str(class_id), PackageID=PACKAGE, IsTradable=0, IsDropable=0, CanDropAsLoot=0,
                       ItemTemplate_ID=str(uuid.uuid4()), LastTimeRowUpdated=NOW)
            items.append((name, class_id, label, row, base[cols.index('Id_nb')]))
            lists.setdefault(class_id, []).append(item_id)
    return cols, items, lists, skipped


def main():
    write = 'apply' in sys.argv
    if (write or 'restore' in sys.argv) and 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB if write or 'restore' in sys.argv else 'file:' + DB.replace('\\', '/') + '?mode=ro', uri=not (write or 'restore' in sys.argv))
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            n = con.execute(f"DELETE FROM ItemTemplate WHERE Id_nb IN ({','.join('?' * len(saved['items']))})", saved['items']).rowcount
            con.execute(f"DELETE FROM MerchantItem WHERE ItemListID LIKE 'bounty_arms_%'")
            if saved['mobs']:
                con.execute(f"DELETE FROM Mob WHERE Mob_ID IN ({','.join('?' * len(saved['mobs']))})", saved['mobs'])
        os.remove(BACKUP)
        print(f"removed {n} items, their lists and {len(saved['mobs'])} masters")
        return

    cols, items, lists, skipped = build(con)
    print(f'{len(items)} items for {len(lists)} classes; {len(skipped)} without a base item')
    for item_id, spec in skipped:
        print('  NO BASE ITEM', item_id, spec)
    per_class = {}
    for name, class_id, label, row, base in items:
        per_class.setdefault(name, []).append(label)
    for name, labels in per_class.items():
        print(f'  {name:12} {len(labels):2}  {", ".join(labels)}')
    if '--csv' in sys.argv:
        path = sys.argv[sys.argv.index('--csv') + 1]
        with open(path, 'w', newline='', encoding='utf-8') as f:
            w = csv.writer(f, delimiter=';')
            w.writerow(['item', 'class', 'kind', 'base item', 'dps_af', 'spd', 'bonuses'])
            for name, class_id, label, row, base in items:
                bon = ' '.join(f"{row[f'Bonus{n}Type']}:{row[f'Bonus{n}']}" for n in range(1, 11) if row[f'Bonus{n}'])
                w.writerow([row['Id_nb'], name, label, base, row['DPS_AF'], row['SPD_ABS'], bon])
        print('written', path)
    if not write:
        print('preview only: nothing was written (run with "apply" to write)')
        return

    added_items, added_mobs = [], []
    with con:
        existing = {r[0] for r in con.execute("SELECT Id_nb FROM ItemTemplate WHERE PackageID=?", (PACKAGE,))}
        for name, class_id, label, row, base in items:
            if row['Id_nb'] in existing:
                continue
            con.execute(f"INSERT INTO ItemTemplate ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
            added_items.append(row['Id_nb'])
        # An item added by an earlier run takes the item bonus too.
        con.execute("UPDATE ItemTemplate SET Bonus=? WHERE PackageID=? AND Bonus<>?", (ITEM_BONUS, PACKAGE, ITEM_BONUS))
        con.execute("DELETE FROM MerchantItem WHERE ItemListID LIKE 'bounty_arms_%'")
        for class_id, ids in lists.items():
            for slot, item_id in enumerate(ids):
                con.execute('INSERT INTO MerchantItem (ItemListID,ItemTemplateID,PageNumber,SlotPosition,LastTimeRowUpdated,MerchantItem_ID) VALUES (?,?,?,?,?,?)',
                            (f'bounty_arms_{class_id}', item_id, slot // 30, slot % 30, NOW, str(uuid.uuid4())))
        mob_cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
        for region, (x, y, z, heading) in SPOTS.items():
            if con.execute('SELECT 1 FROM Mob WHERE ClassType=? AND Region=?', (NPC_CLASS, region)).fetchone():
                print(f'region {region}: master already there')
                continue
            source = con.execute("SELECT * FROM Mob WHERE ClassType='DOL.GS.BountyReskinMaster' AND Region=?", (region,)).fetchone()
            if source is None:
                sys.exit(f'The Bounty Reskin Master of region {region} was not found.')
            row = dict(zip(mob_cols, source))
            angle = (heading + 1024) * (360.0 / 4096.0) * math.pi / 180.0
            row.update(ClassType=NPC_CLASS, Name=NPC_NAME, Guild='Bounty Arms', Model=NPC_MODEL, Mob_ID=str(uuid.uuid4()),
                       X=int(x - math.sin(angle) * SIDE_OFFSET), Y=int(y + math.cos(angle) * SIDE_OFFSET), Z=z, Heading=heading,
                       LastTimeRowUpdated=NOW)
            con.execute(f"INSERT INTO Mob ({','.join(mob_cols)}) VALUES ({','.join('?' * len(mob_cols))})", [row[c] for c in mob_cols])
            added_mobs.append(row['Mob_ID'])
            print(f"added {NPC_NAME} at {row['X']},{row['Y']},{z} in region {region}")
    previous = json.load(open(BACKUP, encoding='utf-8')) if os.path.exists(BACKUP) else {'items': [], 'mobs': []}
    json.dump({'items': previous['items'] + added_items, 'mobs': previous['mobs'] + added_mobs}, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    print(f'added {len(added_items)} items and {len(added_mobs)} masters (backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
