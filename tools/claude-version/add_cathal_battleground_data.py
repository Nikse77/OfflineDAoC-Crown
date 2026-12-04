"""Add the world data that Cathal Valley (region 165) needs to be a battleground.

Cathal Valley is region 165. The code side is in BattlegroundBrackets and
BattlegroundExitPortal; the world database still lacks:

  * one clickable exit portal per realm inside its own portal keep, as ordinary
    WorldObject rows using the BattlegroundExitPortal class;
  * the two doors of each portal keep, the two doors of the central keep
    Dun Orseo, and the six small side doors of the three mile gates. The
    client/navmesh door dump supplies their exact positions and headings. The
    main mile-gate leaves are already in the database; only the small ones are
    missing;
  * the Battleground row for region 165 must allow levels 36-49 (it still says
    45-49). The code bracket is 36-49, and the server reads the database row
    when it exists;
  * the twelve mile-gate leaves are kept open and locked. An ordinary GameDoor
    that can be opened by interaction is not registered with pathfinding, so
    its polygons stay BlockingDoor and the bots cannot cross.

The client has no ZONEJUMP.csv for zone 165, so no ZonePoint row can ever be
triggered there. This script adds no ZonePoint rows and no field exit points:
the old provisional ids 178/179/180 are gone. The portals use the same
destinations as the classic battleground exits (Castle Sauvage, Svasud Faste,
Druim Ligen).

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

# The clickable exit portal in each portal keep. 225 units from the player
# arrival, opposite the gate, on the flat keep floor.
# (realm, name, X, Y, Z, heading)
PORTALS = (
    (1, "Cathal Valley Exit Portal (Albion)", 583731, 584710, 4899, 0),
    (2, "Cathal Valley Exit Portal (Midgard)", 574561, 538079, 4835, 0),
    (3, "Cathal Valley Exit Portal (Hibernia)", 536274, 585043, 5802, 0),
)
PORTAL_CLASS = "DOL.GS.Keeps.BattlegroundExitPortal"
PORTAL_MODEL = 2603  # the Frontiers Portal Stone model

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

# The six small side doors of the three Cathal mile gates. The main leaves
# (…01/…02) are already in the database; these are the upper/lateral leaves
# from the same client dump. The same pattern (Type 1, Level 20, Realm 6,
# IsPostern 1, Health 2545, State 0 open) is used by the small mile-gate doors
# in zones 111, 112 and 113. InternalID, X, Y, Z, Heading, Health.
MILE_GATE_DOORS = (
    (165102303, 531272, 566390, 5127, 10, 2545),    # Hibernia mile gate
    (165102304, 530304, 566373, 5127, 10, 2545),
    (165102403, 555257, 577688, 3855, 2048, 2545),  # Albion mile gate
    (165102404, 555257, 578659, 3855, 2048, 2545),
    (165102503, 555257, 535707, 4655, 2048, 2545),  # Midgard mile gate
    (165102504, 555257, 536675, 4655, 2048, 2545),
)

# All twelve leaves of the three Cathal mile gates are kept open and locked:
# an ordinary GameDoor that can be opened by interaction is not registered with
# the pathfinding provider, so its navmesh polygons stay BlockingDoor and the
# bots cannot cross. Locked + State 0 makes RegisterDoor update them as open.
MILE_GATE_ALWAYS_OPEN = (
    165102301, 165102302, 165102303, 165102304,  # Hibernia mile gate
    165102401, 165102402, 165102403, 165102404,  # Albion mile gate
    165102501, 165102502, 165102503, 165102504,  # Midgard mile gate
)

DOOR_COLUMNS = ("Name", "Type", "Z", "Y", "X", "Heading", "InternalID", "Guild", "Level",
                "Realm", "Flags", "Locked", "Health", "IsPostern", "State",
                "LastTimeRowUpdated", "Door_ID")
WORLD_OBJECT_COLUMNS = ("ClassType", "TranslationId", "Name", "ExamineArticle", "X", "Y", "Z",
                        "Heading", "Region", "Model", "Emblem", "Realm", "RespawnInterval",
                        "LastTimeRowUpdated", "WorldObject_ID")
BATTLEGROUND_LABEL = "Cathal Valley (Level 36-49)"


def battleground_levels(database: Path) -> tuple[str, int, int, int, str] | None:
    """The Battleground row change that lets levels 36-49 into Cathal Valley."""
    connection = sqlite3.connect(f"file:{database}?mode=ro", uri=True)
    try:
        row = connection.execute(
            "SELECT MinLevel, MaxLevel, Battleground_ID FROM Battleground WHERE RegionID=165"
        ).fetchone()
    finally:
        connection.close()

    if row is None:
        return ("insert", 165, 36, 49, BATTLEGROUND_LABEL)
    if row[0] == 36 and row[1] == 49 and row[2] == BATTLEGROUND_LABEL:
        return None
    return ("update", 165, 36, 49, BATTLEGROUND_LABEL)


def mile_gates_to_lock(database: Path) -> list[int]:
    """Mile-gate leaves that are not already locked open."""
    placeholders = ", ".join("?" for _ in MILE_GATE_ALWAYS_OPEN)
    connection = sqlite3.connect(f"file:{database}?mode=ro", uri=True)
    try:
        rows = connection.execute(
            f"SELECT InternalID, Locked, State FROM Door WHERE InternalID IN ({placeholders})",
            MILE_GATE_ALWAYS_OPEN,
        ).fetchall()
    finally:
        connection.close()
    return [internal_id for internal_id, locked, state in rows if locked != 1 or state != 0]


def rows_for(database: Path) -> tuple[list[tuple], list[tuple]]:
    connection = sqlite3.connect(f"file:{database}?mode=ro", uri=True)
    try:
        existing_doors = {
            row[0] for row in connection.execute("SELECT InternalID FROM Door")
        }
        existing_portals = {
            row[0] for row in connection.execute("SELECT Name FROM WorldObject WHERE Region=165")
        }
    finally:
        connection.close()

    stamp = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d %H:%M:%S")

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

    for internal_id, x, y, z, heading, health in MILE_GATE_DOORS:
        if internal_id in existing_doors:
            continue
        doors.append(
            (
                "door",
                1,
                z,
                y,
                x,
                heading,
                internal_id,
                None,
                20,
                6,
                0,
                1,
                health,
                1,
                0,
                stamp,
                str(uuid.uuid5(uuid.NAMESPACE_URL, f"cathal-door-{internal_id}")),
            )
        )

    portals = []
    for realm, name, x, y, z, heading in PORTALS:
        if name in existing_portals:
            continue
        portals.append(
            (
                PORTAL_CLASS,
                None,
                name,
                None,
                x,
                y,
                z,
                heading,
                165,
                PORTAL_MODEL,
                0,
                realm,
                0,
                stamp,
                str(uuid.uuid5(uuid.NAMESPACE_URL, f"cathal-portal-{realm}")),
            )
        )
    return doors, portals


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--database", type=Path, default=DEFAULT_DB)
    parser.add_argument("--apply", action="store_true",
                        help="write the rows after making a SQLite backup")
    args = parser.parse_args()

    doors, portals = rows_for(args.database)
    levels = battleground_levels(args.database)
    open_ids = mile_gates_to_lock(args.database)
    if not doors and not portals and levels is None and not open_ids:
        print("Cathal Valley exits, portals, doors and level bracket already present; nothing to do.")
        return 0

    print(f"Database: {args.database}")
    if levels is not None:
        action, region, minimum, maximum, label = levels
        print(f"Battleground row to {action}: RegionID={region}, MinLevel={minimum}, MaxLevel={maximum}, Battleground_ID={label}")
    print(f"Door rows to add: {len(doors)}")
    for row in doors:
        print("  " + ", ".join(f"{name}={value}" for name, value in zip(DOOR_COLUMNS, row)))
    print(f"WorldObject rows to add: {len(portals)}")
    for row in portals:
        print("  " + ", ".join(f"{name}={value}" for name, value in zip(WORLD_OBJECT_COLUMNS, row)))
    if open_ids:
        print(f"Mile-gate leaves to lock open: {len(open_ids)} ({', '.join(str(i) for i in open_ids)})")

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
        if doors:
            placeholders = ", ".join("?" for _ in DOOR_COLUMNS)
            connection.executemany(
                f"INSERT INTO Door ({', '.join(DOOR_COLUMNS)}) VALUES ({placeholders})", doors
            )
        if portals:
            placeholders = ", ".join("?" for _ in WORLD_OBJECT_COLUMNS)
            connection.executemany(
                f"INSERT INTO WorldObject ({', '.join(WORLD_OBJECT_COLUMNS)}) VALUES ({placeholders})", portals
            )
        if levels is not None:
            action, region, minimum, maximum, label = levels
            stamp = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d %H:%M:%S")
            if action == "insert":
                connection.execute(
                    "INSERT INTO Battleground (RegionID, MinLevel, MaxLevel, MaxRealmLevel, LastTimeRowUpdated, Battleground_ID) "
                    "VALUES (?, ?, ?, ?, ?, ?)",
                    (region, minimum, maximum, 0, stamp, label),
                )
            else:
                connection.execute(
                    "UPDATE Battleground SET MinLevel=?, MaxLevel=?, Battleground_ID=?, LastTimeRowUpdated=? WHERE RegionID=?",
                    (minimum, maximum, label, stamp, region),
                )
        if open_ids:
            placeholders = ", ".join("?" for _ in open_ids)
            connection.execute(
                f"UPDATE Door SET Locked=1, State=0 WHERE InternalID IN ({placeholders})",
                open_ids,
            )
        connection.commit()
    finally:
        connection.close()
    print(f"Inserted {len(doors)} Cathal Valley door row(s) and {len(portals)} exit portal row(s).")
    if levels is not None:
        print(f"Battleground region {levels[1]} set to levels {levels[2]}-{levels[3]}.")
    if open_ids:
        print(f"Locked open {len(open_ids)} Cathal Valley mile-gate leaf/leaves.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
