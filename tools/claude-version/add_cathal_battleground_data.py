"""Add the world data that Cathal Valley (region 165) needs to be a battleground.

Cathal Valley is region 165. The code side is in BattlegroundBrackets; the
world database still lacks the ordinary rows that the other four battlegrounds
have:

  * one ZonePoint per realm from the Cathal portal keep to that realm's home
    frontier (regions 1, 100 and 200);
  * the two doors of each portal keep and the two doors of the central keep
    Dun Orseo. The client/navmesh door dump from the client session supplies
    their exact positions and headings.

The source points of the exits are 400 units outside the Cathal portal-keep
gates, derived from the gate door midpoints; they must not coincide with the
player entry inside the keep, or the arrival could trigger the exit at once.
The targets are the same destinations the four classic battlegrounds already
use.

The script is a dry run unless --apply is given; --apply makes a SQLite backup
first. It deliberately does not add a Teleport row: entry to Cathal is handled
by BattlegroundBrackets.Entry in the server code.

Usage:
    python -I add_cathal_battleground_data.py
    python -I add_cathal_battleground_data.py --apply

Do not run --apply as part of the code install; the owner applies this
world-data migration separately.
"""

from __future__ import annotations

import argparse
import datetime as dt
import sqlite3
import uuid
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
DEFAULT_DB = REPO.parent / "playable" / "runtime" / "data" / "opendaoc.sqlite3.db"
BACKUP_DIR = REPO.parent / "playable" / "runtime" / "backups"

# (realm, target region, target x/y/z, target heading, source x/y/z)
EXITS = (
    (1, 1, 585039, 477305, 2600, 2990, 582851, 583787, 4896),
    (2, 100, 766160, 669487, 5736, 0, 573785, 538703, 4832),
    (3, 200, 334435, 419941, 5184, 405, 535785, 583881, 5800),
)

# The portal-keep and Dun Orseo doors from the client/navmesh dump. InternalID,
# X, Y, Z, Heading, Health. All are ordinary attackable keep doors (Type 2,
# Level 20, Realm 6 in the database; GameKeepDoor takes the real realm from the
# Keep row). Portal keep doors use the classic 51,000 health; the central keep
# doors use 46,000, like the other battleground central keeps.
DOORS = (
    (165015601, 583127, 583911, 4963, 1024, 51000),  # Albion portal keep
    (165015602, 583127, 584243, 4963, 1024, 51000),
    (165015701, 574000, 538532, 4826, 2624, 51000),  # Midgard portal keep
    (165015702, 574194, 538373, 4826, 2624, 51000),
    (165094901, 535847, 584028, 5798, 766, 51000),   # Hibernia portal keep
    (165094902, 536032, 584471, 5798, 766, 51000),
    (165181101, 584483, 557538, 5670, 3072, 46000),  # Dun Orseo
    (165181102, 584963, 557538, 5670, 3072, 46000),
)

ZONE_COLUMNS = ("Id", "TargetX", "TargetY", "TargetZ", "TargetRegion", "TargetHeading",
                "SourceX", "SourceY", "SourceZ", "SourceRegion", "Realm", "ClassType",
                "LastTimeRowUpdated", "ZonePoint_ID")
DOOR_COLUMNS = ("Name", "Type", "Z", "Y", "X", "Heading", "InternalID", "Guild", "Level",
                "Realm", "Flags", "Locked", "Health", "IsPostern", "State",
                "LastTimeRowUpdated", "Door_ID")


def rows_for(database: Path) -> tuple[list[tuple], list[tuple]]:
    connection = sqlite3.connect(f"file:{database}?mode=ro", uri=True)
    try:
        existing_exits = {
            (realm, target_region)
            for realm, target_region in connection.execute(
                "SELECT Realm, TargetRegion FROM ZonePoint WHERE SourceRegion=165"
            )
        }
        existing_doors = {
            row[0] for row in connection.execute("SELECT InternalID FROM Door")
        }
        max_zone_id = connection.execute("SELECT COALESCE(MAX(Id), 0) FROM ZonePoint").fetchone()[0]
    finally:
        connection.close()

    next_id = max(166000, max_zone_id + 1)
    stamp = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d %H:%M:%S")
    zones = []
    for realm, target_region, tx, ty, tz, heading, sx, sy, sz in EXITS:
        if (realm, target_region) in existing_exits:
            continue
        zones.append(
            (
                next_id,
                tx,
                ty,
                tz,
                target_region,
                heading,
                sx,
                sy,
                sz,
                165,
                realm,
                "",
                stamp,
                str(uuid.uuid5(uuid.NAMESPACE_URL, f"cathal-exit-{realm}")),
            )
        )
        next_id += 1

    doors = []
    for internal_id, x, y, z, heading, health in DOORS:
        if internal_id in existing_doors:
            continue
        doors.append(
            (
                "door",
                2,
                z,
                y,
                x,
                heading,
                internal_id,
                None,
                20,
                6,
                0,
                0,
                health,
                0,
                1,
                stamp,
                str(uuid.uuid5(uuid.NAMESPACE_URL, f"cathal-door-{internal_id}")),
            )
        )
    return zones, doors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--database", type=Path, default=DEFAULT_DB)
    parser.add_argument("--apply", action="store_true",
                        help="write the rows after making a SQLite backup")
    args = parser.parse_args()

    zones, doors = rows_for(args.database)
    if not zones and not doors:
        print("Cathal Valley exits and keep doors already present; nothing to do.")
        return 0

    print(f"Database: {args.database}")
    print(f"ZonePoint rows to add: {len(zones)}")
    for row in zones:
        print("  " + ", ".join(f"{name}={value}" for name, value in zip(ZONE_COLUMNS, row)))
    print(f"Door rows to add: {len(doors)}")
    for row in doors:
        print("  " + ", ".join(f"{name}={value}" for name, value in zip(DOOR_COLUMNS, row)))

    if not args.apply:
        print("Dry run only. Re-run with --apply to write these rows.")
        return 0

    BACKUP_DIR.mkdir(parents=True, exist_ok=True)
    backup = BACKUP_DIR / f"cathal-data-{dt.datetime.now().strftime('%Y%m%d-%H%M%S')}.sqlite3"
    source = sqlite3.connect(f"file:{args.database}?mode=ro", uri=True)
    target = sqlite3.connect(backup)
    try:
        source.backup(target)
    finally:
        target.close()
        source.close()
    print(f"Backup: {backup}")

    connection = sqlite3.connect(args.database)
    try:
        if zones:
            placeholders = ", ".join("?" for _ in ZONE_COLUMNS)
            connection.executemany(
                f"INSERT INTO ZonePoint ({', '.join(ZONE_COLUMNS)}) VALUES ({placeholders})", zones
            )
        if doors:
            placeholders = ", ".join("?" for _ in DOOR_COLUMNS)
            connection.executemany(
                f"INSERT INTO Door ({', '.join(DOOR_COLUMNS)}) VALUES ({placeholders})", doors
            )
        connection.commit()
    finally:
        connection.close()
    print(f"Inserted {len(zones)} Cathal Valley exit row(s) and {len(doors)} door row(s).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
