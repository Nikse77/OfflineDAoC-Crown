"""Move the Cathal Valley central-keep lord to the owner's position.

Dun Orseo's GuardLord is the Mob row "Renegade Jarl Orseo"
(Mob_ID ea084e7d-7166-43ec-90db-362ef7d8c5f6), not a KeepPosition template:
the keep has no KeepComponent rows, so this Mob is the lord that loads in the
world.  The new position is inside Dun Orseo's 3,000-unit KeepArea.

Owner position (2026-12-04):
    X 586650, Y 557270, Z 5720, Heading 1016, region 165.

The script is a dry run unless --apply is given; --apply makes a SQLite backup
first.  Stop the server before applying.
"""

from __future__ import annotations

import argparse
import datetime as dt
import sqlite3
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
DEFAULT_DB = REPO.parent / "playable" / "runtime" / "data" / "opendaoc.sqlite3.db"
BACKUP_DIR = REPO.parent / "playable" / "runtime" / "backups"

LORD_ID = "ea084e7d-7166-43ec-90db-362ef7d8c5f6"
LORD_NAME = "Renegade Jarl Orseo"
TARGET = (586650, 557270, 5720, 1016)


def read_lord(database: Path) -> tuple:
    connection = sqlite3.connect(f"file:{database}?mode=ro", uri=True)
    try:
        row = connection.execute(
            "SELECT Name, Region, ClassType, X, Y, Z, Heading FROM Mob WHERE Mob_ID=?",
            (LORD_ID,),
        ).fetchone()
    finally:
        connection.close()
    if row is None:
        raise SystemExit(f"Lord row {LORD_ID} was not found.")
    if row[0] != LORD_NAME or "GuardLord" not in (row[2] or ""):
        raise SystemExit(f"Unexpected row for {LORD_ID}: {row!r}")
    return row


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--database", type=Path, default=DEFAULT_DB)
    parser.add_argument("--apply", action="store_true",
                        help="write the new position after making a SQLite backup")
    args = parser.parse_args()

    name, region, class_type, x, y, z, heading = read_lord(args.database)
    print(f"Database: {args.database}")
    print(f"Lord: {name} ({class_type}), region {region}")
    print(f"Current: X={x}, Y={y}, Z={z}, Heading={heading}")
    print(f"Target:  X={TARGET[0]}, Y={TARGET[1]}, Z={TARGET[2]}, Heading={TARGET[3]}")
    if (x, y, z, heading) == TARGET:
        print("The lord is already at the target position; nothing to do.")
        return 0

    if not args.apply:
        print("Dry run only. Re-run with --apply to move the lord.")
        return 0

    BACKUP_DIR.mkdir(parents=True, exist_ok=True)
    backup = BACKUP_DIR / f"cathal-lord-{dt.datetime.now().strftime('%Y%m%d-%H%M%S')}.sqlite3"
    source = sqlite3.connect(f"file:{args.database}?mode=ro", uri=True)
    target = sqlite3.connect(backup)
    try:
        source.backup(target)
    finally:
        target.close()
        source.close()
    print(f"Backup: {backup}")

    stamp = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d %H:%M:%S")
    connection = sqlite3.connect(args.database)
    try:
        changed = connection.execute(
            "UPDATE Mob SET X=?, Y=?, Z=?, Heading=?, LastTimeRowUpdated=? WHERE Mob_ID=?",
            (TARGET[0], TARGET[1], TARGET[2], TARGET[3], stamp, LORD_ID),
        ).rowcount
        connection.commit()
    finally:
        connection.close()
    if changed != 1:
        raise SystemExit(f"Expected one row to change, changed {changed}.")
    print("Lord moved.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
