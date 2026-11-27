"""Owner 2026-11-27: the level-50 class templates give every trained skill the same +11.

The old templates carried one AllMeleeWeaponSkills and one AllMagicSkills line. Those two do not cover Stealth,
Shield, Parry, Archery, Dual Wield/Left Axe/Celtic Dual or Critical Strike. This script replaces them with one
AllSkills +11 line and clears the other, leaving every statistic, resist, hit point and power line untouched.

    python -I set_level50_allskills.py --dry-run       (read-only; can run beside the server)
    python -I set_level50_allskills.py                 (server must be stopped; applies and backs up)
    python -I set_level50_allskills.py restore         (puts the old skill lines back)
    python -I set_level50_allskills.py --db PATH       (another database file)
    python -I set_level50_allskills.py --allow-running (only for a test copy, never the live database)

The old values are kept in a small json beside the database. A full SQLite backup is also written to the
runtime/backups folder before the first change.
"""
import argparse
import json
import os
import re
import sqlite3
import subprocess
import sys
from datetime import datetime

HERE = os.path.dirname(os.path.abspath(__file__))

# The repository copy and the playable copy of this tool resolve the database in different ways. Try both.
DB_CANDIDATES = (
    os.path.normpath(os.path.join(HERE, "..", "..", "runtime", "data", "opendaoc.sqlite3.db")),
    os.path.normpath(os.path.join(HERE, "..", "..", "..", "playable", "runtime", "data", "opendaoc.sqlite3.db")),
)
DEFAULT_DB = next((path for path in DB_CANDIDATES if os.path.exists(path)), DB_CANDIDATES[0])

SKILL_MELEE = 164       # eProperty.AllMeleeWeaponSkills
SKILL_MAGIC = 163       # eProperty.AllMagicSkills
SKILL_ALL = 213         # eProperty.AllSkills
SKILL_VALUE = 11        # level-50 item skill cap
TEMPLATE_PREFIX = "offline50_"
TEMPLATE_CLASS = re.compile(r"offline50_\d+_c(\d+)_s\d+_t\d+")
STATE_NAME = "set_level50_allskills.old_values.json"

LINE_COLUMNS = [(f"Bonus{i}Type", f"Bonus{i}") for i in range(1, 11)] + [("ExtraBonusType", "ExtraBonus")]
STAT_TYPES = set(range(1, 9)) | {9, 10}       # attributes, power, hit points
RESIST_TYPES = set(range(11, 20))             # the nine resists
NON_SKILL_TYPES = STAT_TYPES | RESIST_TYPES


def server_running():
    try:
        return "coreserver" in subprocess.run(
            ["tasklist"], capture_output=True, text=True, check=False
        ).stdout.lower()
    except OSError:
        return False


def default_backup_dir(db):
    return os.path.normpath(os.path.join(os.path.dirname(db), "..", "backups"))


def backup_database(db, backup_dir):
    os.makedirs(backup_dir, exist_ok=True)
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    path = os.path.join(backup_dir, f"opendaoc-{stamp}-before-level50-allskills.db")
    source = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
    target = sqlite3.connect(path)
    try:
        source.backup(target)
    finally:
        target.close()
        source.close()
    check = sqlite3.connect(f"file:{path}?mode=ro", uri=True)
    try:
        if check.execute("PRAGMA integrity_check").fetchone()[0] != "ok":
            raise SystemExit(f"Backup integrity check failed: {path}")
    finally:
        check.close()
    return path


def line_of(row, column):
    return row[column[0]], row[column[1]]


def find_lines_for_rows(rows, property_type):
    found = []
    for row in rows:
        for column in LINE_COLUMNS:
            value = line_of(row, column)
            if value[0] == property_type and value[1] > 0:
                found.append((row, column))
    return found


def class_templates(connection):
    connection.row_factory = sqlite3.Row
    rows = connection.execute(
        "SELECT * FROM ItemTemplate WHERE Id_nb LIKE ? ESCAPE '!'",
        (TEMPLATE_PREFIX.replace("_", "!_") + "%",),
    ).fetchall()
    classes = {}
    for row in rows:
        match = TEMPLATE_CLASS.match(row["Id_nb"] or "")
        if match:
            classes.setdefault(int(match.group(1)), []).append(row)
    return rows, classes


def non_skill_totals(rows):
    totals = {}
    for row in rows:
        for column in LINE_COLUMNS:
            property_type, value = line_of(row, column)
            if property_type in NON_SKILL_TYPES and value:
                totals[property_type] = totals.get(property_type, 0) + value
    return totals


def plan_changes(classes):
    changes = []
    problems = []
    already = 0
    for class_id in sorted(classes):
        rows = classes[class_id]
        all_skills = find_lines_for_rows(rows, SKILL_ALL)
        melee = find_lines_for_rows(rows, SKILL_MELEE)
        magic = find_lines_for_rows(rows, SKILL_MAGIC)

        if not melee and not magic and len(all_skills) == 1:
            already += 1
            continue
        if len(melee) != 1 or len(magic) != 1 or all_skills:
            problems.append(
                f"class {class_id}: all={len(all_skills)} melee={len(melee)} magic={len(magic)}"
            )
            continue

        target_row, target_column = melee[0]
        clear_row, clear_column = magic[0]
        changes.append(
            {
                "class_id": class_id,
                "template_id": target_row["ItemTemplate_ID"],
                "id_nb": target_row["Id_nb"],
                "line": target_column[0],
                "old_type": target_row[target_column[0]],
                "old_value": target_row[target_column[1]],
                "new_type": SKILL_ALL,
                "new_value": SKILL_VALUE,
            }
        )
        changes.append(
            {
                "class_id": class_id,
                "template_id": clear_row["ItemTemplate_ID"],
                "id_nb": clear_row["Id_nb"],
                "line": clear_column[0],
                "old_type": clear_row[clear_column[0]],
                "old_value": clear_row[clear_column[1]],
                "new_type": 0,
                "new_value": 0,
            }
        )
    return changes, problems, already


def describe(classes, changes, problems, already):
    print(f"classes: {len(classes)}")
    print(f"classes already converted: {already}")
    print(f"lines to change: {len(changes)}")
    for change in changes:
        print(
            f"  c{change['class_id']:>2} {change['id_nb']} {change['line']}: "
            f"{change['old_type']}/{change['old_value']} -> {change['new_type']}/{change['new_value']}"
        )
    if problems:
        print("problems:")
        for problem in problems:
            print("  " + problem)
    return not problems


def apply_changes(connection, changes):
    connection.execute("BEGIN IMMEDIATE")
    try:
        for change in changes:
            value_column = change["line"].replace("Type", "")
            connection.execute(
                f'UPDATE ItemTemplate SET "{change["line"]}"=?, "{value_column}"=? WHERE ItemTemplate_ID=?',
                (change["new_type"], change["new_value"], change["template_id"]),
            )
        connection.commit()
    except Exception:
        connection.rollback()
        raise


def restore_changes(connection, changes):
    connection.execute("BEGIN IMMEDIATE")
    try:
        for change in changes:
            value_column = change["line"].replace("Type", "")
            connection.execute(
                f'UPDATE ItemTemplate SET "{change["line"]}"=?, "{value_column}"=? WHERE ItemTemplate_ID=?',
                (change["old_type"], change["old_value"], change["template_id"]),
            )
        connection.commit()
    except Exception:
        connection.rollback()
        raise


def validate(connection, expected_totals):
    _, classes = class_templates(connection)
    problems = []
    for class_id in sorted(classes):
        rows = classes[class_id]
        all_skills = find_lines_for_rows(rows, SKILL_ALL)
        melee = find_lines_for_rows(rows, SKILL_MELEE)
        magic = find_lines_for_rows(rows, SKILL_MAGIC)
        if len(all_skills) != 1 or melee or magic:
            problems.append(
                f"class {class_id}: all={len(all_skills)} melee={len(melee)} magic={len(magic)}"
            )
        totals = non_skill_totals(rows)
        if totals != expected_totals.get(class_id, totals):
            problems.append(f"class {class_id}: stat/resist totals changed: {totals}")
    return problems


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--db", default=DEFAULT_DB)
    parser.add_argument("--backup-dir", default=None)
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--allow-running", action="store_true", help="only for a test copy")
    parser.add_argument("command", nargs="?", default="apply", choices=("apply", "restore"))
    args = parser.parse_args()

    db = os.path.abspath(args.db)
    if not os.path.exists(db):
        raise SystemExit(f"Database not found: {db}")
    if server_running() and not args.dry_run and not args.allow_running:
        raise SystemExit("Stop the server first (or use --dry-run).")

    connection = sqlite3.connect(db)
    connection.row_factory = sqlite3.Row
    try:
        _, classes = class_templates(connection)
        state_path = os.path.join(os.path.dirname(db), STATE_NAME)

        if args.command == "restore":
            if not os.path.exists(state_path):
                raise SystemExit(f"Nothing to restore: {state_path} not found.")
            changes = json.load(open(state_path, encoding="utf-8"))
            restore_changes(connection, changes)
            os.remove(state_path)
            print(f"restored {len(changes)} lines from {os.path.basename(state_path)}")
            return

        changes, problems, already = plan_changes(classes)
        if not describe(classes, changes, problems, already):
            raise SystemExit("Refusing to change templates with an unexpected layout.")
        if not changes:
            print("already converted; nothing to do")
            return
        totals = {class_id: non_skill_totals(rows) for class_id, rows in classes.items()}
        if args.dry_run:
            print("dry run: no database change")
            return

        backup_dir = args.backup_dir or default_backup_dir(db)
        backup = backup_database(db, backup_dir)
        print(f"backup: {backup}")

        # Keep the very first old values if the script is run more than once.
        old = json.load(open(state_path, encoding="utf-8")) if os.path.exists(state_path) else []
        known = {(item["template_id"], item["line"]) for item in old}
        for change in changes:
            if (change["template_id"], change["line"]) not in known:
                old.append(change)
        json.dump(old, open(state_path, "w", encoding="utf-8"), indent=1)

        apply_changes(connection, changes)
        problems = validate(connection, totals)
        if problems:
            restore_changes(connection, changes)
            raise SystemExit("Validation failed after the change; rolled back:\n  " + "\n  ".join(problems))
        print(f"applied {len(changes)} lines; stat/resist totals unchanged")
    finally:
        connection.close()


if __name__ == "__main__":
    main()
