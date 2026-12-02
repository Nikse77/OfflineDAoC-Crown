"""Move the four central battleground keep lords and the guards on their floor to the courtyard (owner 2026-12-02).

The live battleground lords and guards are rows of the `Mob` table, not `KeepPosition`: the four keeps are built from
`Mob` rows named like `caledon-guard-19` or with a GUID.  The lord and the guards standing with him are on the upper
floor (Z 4592-4937); the `KeepPosition` rows with the same names are not used for the battleground keeps and are only
restored by this script to their original values.

The lord moves to the keep centre, on the courtyard floor (33089,38271,3722; Abermenai's centre floor is 3734).  The
guards of his floor move to a 220-unit ring at safe angles around him.  The installed navmesh was probed on the centre
and the ring; the nearest other guard is at least 100 units from every new spot.

    python move_bg_keep_lord_and_guards.py --dry-run   # read-only, can run with the server up
    python move_bg_keep_lord_and_guards.py             # server stopped; backs up the DB and applies
    python move_bg_keep_lord_and_guards.py rollback    # server stopped; restores the Mob rows from the snapshot

The script refuses to run while CoreServer is up unless --dry-run is used.
"""

import argparse
import datetime
import json
import math
import sqlite3
import subprocess
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
PLAYABLE = REPO.parent / "playable"
DB = PLAYABLE / "runtime" / "data" / "opendaoc.sqlite3.db"
BACKUPS = PLAYABLE / "runtime" / "backups"

# region: (keep, lord target, four safe ring slots on the courtyard floor)
KEEPS = {
    250: ("Caer Caledon", (33089, 38271, 3722), [
        (33089, 38491, 3722), (32898, 38381, 3722), (32979, 38080, 3722), (33199, 38080, 3722)]),
    251: ("Dun Murdaigean", (33089, 38271, 3722), [
        (33089, 38491, 3722), (32898, 38381, 3722), (32979, 38080, 3722), (33199, 38080, 3722)]),
    252: ("Thidranki Faste", (33089, 38271, 3722), [
        (33089, 38491, 3722), (32898, 38381, 3722), (32979, 38080, 3722), (33199, 38080, 3722)]),
    253: ("Dun Abermenai", (33089, 38271, 3734), [
        (33089, 38491, 3723), (32898, 38381, 3724), (32963, 38085, 3722), (33199, 38080, 3724)]),
}
MIN_OTHER_GUARD_DISTANCE = 100

# The previous attempt changed these shared KeepPosition rows; the battleground keeps do not read them.  Restore them
# to their original values when applying this script.
KEEP_POSITION_CLEANUP = [
    ("62c7a904-d3fd-46d1-91d4-3c3e05c37e2a", (0, 0, 0), (386, -903, 577)),
    ("a4116103-c052-4589-9c7d-21c2d52b1640", (-150, 0, 0), (757, -894, 578)),
    ("57f54aa5-a5bd-4040-90c2-77af2130f6b4", (150, 0, 0), (757, -894, 578)),
]


def server_running():
    output = subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower()
    return "coreserver" in output


def backup_database():
    BACKUPS.mkdir(parents=True, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    target = BACKUPS / f"opendaoc-before-bg-courtyard-{stamp}.db"
    source = sqlite3.connect(DB)
    destination = sqlite3.connect(target)
    try:
        source.backup(destination)
    finally:
        destination.close()
        source.close()
    print("backup", target)
    return stamp


def dist2(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


def group_rows(con, region):
    rows = con.execute(
        "SELECT Mob_ID,Name,ClassType,X,Y,Z,Level FROM Mob "
        "WHERE Region=? AND (ClassType LIKE '%Guard%' OR ClassType LIKE '%Lord%')",
        (region,),
    ).fetchall()
    lords = [row for row in rows if row[2].endswith("GuardLord")]
    if len(lords) != 1:
        raise SystemExit(f"region {region}: expected one GuardLord, found {len(lords)}")
    lord = lords[0]
    floor = [row for row in rows if row[0] != lord[0]
             and abs(row[5] - lord[5]) <= 200
             and dist2(row[3:5], lord[3:5]) <= 600]
    floor.sort(key=lambda row: row[0])
    if not 1 <= len(floor) <= 4:
        raise SystemExit(f"region {region}: expected 1-4 guards on the lord's floor, found {len(floor)}")
    return rows, lord, floor


def clearance(con, region, selected_ids, targets):
    rows = con.execute(
        "SELECT Mob_ID,Name,ClassType,X,Y,Z FROM Mob "
        "WHERE Region=? AND (ClassType LIKE '%Guard%' OR ClassType LIKE '%Lord%')",
        (region,),
    ).fetchall()
    other = [row for row in rows if row[0] not in selected_ids]
    for target in targets:
        nearest = min((dist2(target, (row[3], row[4])), row) for row in other)
        if nearest[0] < MIN_OTHER_GUARD_DISTANCE:
            raise SystemExit(
                f"region {region}: target {target} is {nearest[0]:.0f} units from {nearest[1][1]} ({nearest[1][0]})"
            )
        print(f"  target {target}: nearest other {nearest[1][1]} {nearest[0]:.0f} units")
    for index, first in enumerate(targets):
        for second in targets[index + 1:]:
            if dist2(first, second) < MIN_OTHER_GUARD_DISTANCE:
                raise SystemExit(f"region {region}: targets {first} and {second} are too close")


def restore_keep_positions(con):
    for row_id, expected_new, original in KEEP_POSITION_CLEANUP:
        current = con.execute(
            "SELECT XOff,YOff,ZOff FROM KeepPosition WHERE KeepPosition_ID=?", (row_id,)
        ).fetchone()
        if current is None:
            raise SystemExit(f"missing KeepPosition row {row_id}")
        if tuple(current) == original:
            continue
        if tuple(current) != expected_new:
            raise SystemExit(f"unexpected KeepPosition row {row_id}: {current}")
        con.execute(
            "UPDATE KeepPosition SET XOff=?,YOff=?,ZOff=? WHERE KeepPosition_ID=?",
            (*original, row_id),
        )
        print(f"restored unused KeepPosition {row_id}: {expected_new} -> {original}")


def build_moves(con):
    moves = []
    for region, (keep, lord_target, slots) in KEEPS.items():
        rows, lord, floor = group_rows(con, region)
        targets = [lord_target] + slots[:len(floor)]
        selected_ids = {lord[0]} | {row[0] for row in floor}
        print(f"\nregion {region} {keep}: lord={lord[1]} at={lord[3]},{lord[4]},{lord[5]}")
        for row in floor:
            print(f"  floor guard {row[1]} ({row[2]}) at={row[3]},{row[4]},{row[5]}")
        clearance(con, region, selected_ids, targets)
        moves.append((lord, lord_target))
        for row, target in zip(floor, slots):
            moves.append((row, target))
    return moves


def apply(con, moves, stamp):
    snapshot = {"created": datetime.datetime.now().isoformat(), "rows": []}
    for row, target in moves:
        old = (row[3], row[4], row[5])
        snapshot["rows"].append({
            "Mob_ID": row[0], "Name": row[1], "ClassType": row[2],
            "old": list(old), "new": list(target),
        })
        cursor = con.execute("UPDATE Mob SET X=?,Y=?,Z=? WHERE Mob_ID=?", (*target, row[0]))
        if cursor.rowcount != 1:
            raise SystemExit(f"Mob {row[0]} updated {cursor.rowcount} times")
        print(f"{row[1]} ({row[2]}): {old} -> {target}")
    restore_keep_positions(con)
    path = BACKUPS / f"bg-courtyard-{stamp}.json"
    path.write_text(json.dumps(snapshot, indent=2), encoding="utf-8")
    print("snapshot", path)
    con.commit()


def rollback(con):
    snapshots = sorted(BACKUPS.glob("bg-courtyard-*.json"))
    if not snapshots:
        raise SystemExit("no bg-courtyard snapshot found")
    path = snapshots[-1]
    snapshot = json.loads(path.read_text(encoding="utf-8"))
    print("snapshot", path)
    for row in snapshot["rows"]:
        current = con.execute(
            "SELECT X,Y,Z FROM Mob WHERE Mob_ID=?", (row["Mob_ID"],)
        ).fetchone()
        expected = tuple(row["new"])
        if current is None or tuple(current) != expected:
            raise SystemExit(f"unexpected Mob {row['Mob_ID']}: {current}, expected {expected}")
        cursor = con.execute(
            "UPDATE Mob SET X=?,Y=?,Z=? WHERE Mob_ID=?", (*row["old"], row["Mob_ID"])
        )
        if cursor.rowcount != 1:
            raise SystemExit(f"Mob {row['Mob_ID']} updated {cursor.rowcount} times")
        print(f"{row['Name']}: {expected} -> {tuple(row['old'])}")
    con.commit()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", nargs="?", choices=("apply", "rollback"), default="apply")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    if not DB.exists():
        raise SystemExit(f"database not found: {DB}")
    if not args.dry_run and server_running():
        raise SystemExit("CoreServer is running; stop the server first (or use --dry-run)")

    if args.dry_run:
        con = sqlite3.connect(f"file:{DB.as_posix()}?mode=ro", uri=True)
    else:
        stamp = backup_database()
        con = sqlite3.connect(DB)
    try:
        if args.mode == "rollback":
            if args.dry_run:
                raise SystemExit("rollback cannot be combined with --dry-run")
            rollback(con)
            return
        moves = build_moves(con)
        if args.dry_run:
            print("\ndry run: no rows changed")
            return
        apply(con, moves, stamp)
    finally:
        con.close()


if __name__ == "__main__":
    main()
