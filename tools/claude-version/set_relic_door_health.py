"""relic_doors_health 180000 -> 33333 (owner 2026-12-07, relic raid plan).

A relic keep gate takes its health from this property (MaxHealthCalculator: RELIC_DOORS_HEALTH), and every hit on it is
reduced by 5% per keep level (GameKeepDoor.GetAdjustedDamage): the relic keeps are level 10, so -50%. A level-5 keep door
has 50000 health and -25%, i.e. 66667 raw damage to break; 33333 at -50% is the same. The code default
(ServerProperties.cs) is 33333 too, but an existing database keeps its stored value, so this updates the row.
GameKeepDoor rescales a door's current health when its maximum changes, so an intact gate stays intact.

  python -I set_relic_door_health.py              # server stopped; backs up the DB, sets 33333, asserts one row
  python -I set_relic_door_health.py rollback     # back to 180000
  python -I set_relic_door_health.py --db PATH    # another database file

The backup goes to runtime/backups (SQLite backup API), never beside the database.
"""
import datetime, os, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, "..", "..", "runtime", "data", "opendaoc.sqlite3.db"))
if "--db" in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index("--db") + 1])
KEY = "relic_doors_health"
OLD, NEW = "180000", "33333"


def main():
    if "coreserver" in subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower():
        sys.exit("CoreServer is running; stop the server first.")
    if not os.path.isfile(DB):
        sys.exit(f"Database not found: {DB}")
    old, new = (NEW, OLD) if "rollback" in sys.argv else (OLD, NEW)
    backups = os.path.normpath(os.path.join(os.path.dirname(DB), "..", "backups"))
    os.makedirs(backups, exist_ok=True)
    backup = os.path.join(backups, f"before-relic-door-health-{datetime.datetime.now():%Y%m%d-%H%M%S}.db")
    con = sqlite3.connect(DB)
    try:
        copy = sqlite3.connect(backup)
        try:
            con.backup(copy)
        finally:
            copy.close()
        print("backup", backup)
        row = con.execute('select Value, DefaultValue from ServerProperty where "Key"=?', (KEY,)).fetchone()
        assert row and row[0] == old, row
        cur = con.execute('update ServerProperty set Value=?, DefaultValue=? where "Key"=?', (new, new, KEY))
        assert cur.rowcount == 1, cur.rowcount
        con.commit()
        print(f"{KEY}: {old} -> {new}")
    finally:
        con.close()


if __name__ == "__main__":
    main()
