"""Move the battleground king and his two healers from the keep's upper floor to the courtyard centre (owner 2026-12-02).

The four central battleground keeps share the same `KeepPosition` rows: the lord at 386/-903/+577 and the two
GuardHealer rows at 757/-894/+578.  The +577/+578 height is the upper floor; it is why the stormers reach the keep
centre while the lord stays out of reach.  The new rows put the lord at the component centre, on the courtyard floor
(Z offset 0), and the two healers 150 units to either side.  Every other keep component, frontier keep and player
position is untouched.

The installed navmesh was probed around the centre (33089,38271,3722): the centre and the +/-300 area are walkable.

    python move_bg_keep_lord_and_guards.py --dry-run   # read-only, can run with the server up
    python move_bg_keep_lord_and_guards.py             # server stopped; backs up the DB and applies
    python move_bg_keep_lord_and_guards.py rollback    # server stopped; puts the three rows back

The script refuses to run while CoreServer is up unless --dry-run is used.  The backup is a consistent SQLite backup
under playable/runtime/backups.
"""

import argparse
import datetime
import sqlite3
import subprocess
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
PLAYABLE = REPO.parent / "playable"
DB = PLAYABLE / "runtime" / "data" / "opendaoc.sqlite3.db"
BACKUPS = PLAYABLE / "runtime" / "backups"

# (KeepPosition_ID, label, old (XOff,YOff,ZOff), new (XOff,YOff,ZOff))
MOVES = [
    ("62c7a904-d3fd-46d1-91d4-3c3e05c37e2a", "GuardLord", (386, -903, 577), (0, 0, 0)),
    ("a4116103-c052-4589-9c7d-21c2d52b1640", "GuardHealer 1", (757, -894, 578), (-150, 0, 0)),
    ("57f54aa5-a5bd-4040-90c2-77af2130f6b4", "GuardHealer 2", (757, -894, 578), (150, 0, 0)),
]
KEEP_COMPONENT_SKIN = 30
KEEP_COMPONENT_ROTATION = 0
MIN_OTHER_GUARD_DISTANCE = 300


def server_running():
    output = subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower()
    return "coreserver" in output


def backup_database():
    BACKUPS.mkdir(parents=True, exist_ok=True)
    target = BACKUPS / f"opendaoc-before-bg-courtyard-{datetime.datetime.now():%Y%m%d-%H%M%S}.db"
    source = sqlite3.connect(DB)
    destination = sqlite3.connect(target)
    try:
        source.backup(destination)
    finally:
        destination.close()
        source.close()
    print("backup", target)
    return target


def check_other_positions(con):
    """The new spots must be clear of every other Guard/Patrol row on the same keep component."""
    moved_ids = {move[0] for move in MOVES}
    rows = con.execute(
        "SELECT KeepPosition_ID, ClassType, XOff, YOff FROM KeepPosition "
        "WHERE ComponentSkin=? AND ComponentRotation=?",
        (KEEP_COMPONENT_SKIN, KEEP_COMPONENT_ROTATION),
    ).fetchall()
    for row_id, class_type, x, y in rows:
        if row_id in moved_ids:
            continue
        if "guard" not in (class_type or "").lower() and "patrol" not in (class_type or "").lower():
            continue
        for _, label, _, (nx, ny, _) in MOVES:
            distance = ((x - nx) ** 2 + (y - ny) ** 2) ** 0.5
            if distance < MIN_OTHER_GUARD_DISTANCE:
                raise SystemExit(
                    f"refusing: {class_type} {row_id} at {x},{y} is {distance:.0f} units from the new {label} spot"
                )
    print("other Guard/Patrol positions: clear (at least", MIN_OTHER_GUARD_DISTANCE, "units)")


def read_rows(con):
    result = {}
    for row_id, label, old, new in MOVES:
        row = con.execute(
            "SELECT ClassType, XOff, YOff, ZOff FROM KeepPosition WHERE KeepPosition_ID=?", (row_id,)
        ).fetchone()
        if row is None:
            raise SystemExit(f"missing KeepPosition row {row_id} ({label})")
        result[row_id] = row
    return result


def apply(con, rollback):
    for row_id, label, old, new in MOVES:
        source, target = (new, old) if rollback else (old, new)
        row = con.execute(
            "SELECT ClassType, XOff, YOff, ZOff FROM KeepPosition WHERE KeepPosition_ID=?", (row_id,)
        ).fetchone()
        expected_class = "DOL.GS.Keeps.GuardLord" if label == "GuardLord" else "DOL.GS.Keeps.GuardHealer"
        if row is None or row[0] != expected_class or tuple(row[1:]) != source:
            raise SystemExit(f"unexpected row {row_id} ({label}): {row}")
        cursor = con.execute(
            "UPDATE KeepPosition SET XOff=?, YOff=?, ZOff=? WHERE KeepPosition_ID=?",
            (*target, row_id),
        )
        if cursor.rowcount != 1:
            raise SystemExit(f"row {row_id} ({label}) updated {cursor.rowcount} times")
        print(f"{label}: {source} -> {target}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", nargs="?", choices=("apply", "rollback"), default="apply")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    if not DB.exists():
        raise SystemExit(f"database not found: {DB}")
    if not args.dry_run and server_running():
        raise SystemExit("CoreServer is running; stop the server first (or use --dry-run)")

    rollback = args.mode == "rollback"
    if args.dry_run:
        con = sqlite3.connect(f"file:{DB.as_posix()}?mode=ro", uri=True)
    else:
        backup_database()
        con = sqlite3.connect(DB)
    try:
        check_other_positions(con)
        print("before:")
        for row_id, label, old, new in MOVES:
            print(f"  {label}: {read_rows(con)[row_id]}")
        if not args.dry_run:
            apply(con, rollback)
            con.commit()
            print("after:")
            for row_id, label, old, new in MOVES:
                print(f"  {label}: {read_rows(con)[row_id]}")
        else:
            print("dry run: no rows changed")
    finally:
        con.close()


if __name__ == "__main__":
    main()
