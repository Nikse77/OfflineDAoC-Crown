"""bot_goal_attempt_tracking True -> False (owner 2026-12-15).

AUTONOMOUS_GOAL_ATTEMPT wrote a JSON summary (~950 bytes) of every PvE camp attempt of every autonomous bot: 7,584 lines,
about 7.4 MB of server.log in 2.5 hours, read by no tool. The code default is now False, but an existing database keeps its
stored row, so this sets it to False when it is True; any other value (or no row) is left alone.

  python -I set_goal_attempt_tracking.py              # server stopped; backs up the DB, sets False
  python -I set_goal_attempt_tracking.py rollback     # back to True
  python -I set_goal_attempt_tracking.py --db PATH    # another database file

The backup goes to runtime/backups (SQLite backup API), never beside the database.
"""
import datetime, os, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, "..", "..", "runtime", "data", "opendaoc.sqlite3.db"))
if "--db" in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index("--db") + 1])
KEY = "bot_goal_attempt_tracking"
OLD, NEW = "True", "False"


def main():
    if "coreserver" in subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower():
        sys.exit("CoreServer is running; stop the server first.")
    if not os.path.isfile(DB):
        sys.exit(f"Database not found: {DB}")
    old, new = (NEW, OLD) if "rollback" in sys.argv else (OLD, NEW)
    con = sqlite3.connect(DB)
    try:
        row = con.execute('select Value from ServerProperty where "Key"=?', (KEY,)).fetchone()
        if row is None or str(row[0]).strip().lower() != old.lower():
            print(f"{KEY}: {row[0] if row else 'no row'}; nothing to change")
            return
        backups = os.path.normpath(os.path.join(os.path.dirname(DB), "..", "backups"))
        os.makedirs(backups, exist_ok=True)
        backup = os.path.join(backups, f"before-goal-attempt-tracking-{datetime.datetime.now():%Y%m%d-%H%M%S}.db")
        copy = sqlite3.connect(backup)
        try:
            con.backup(copy)
        finally:
            copy.close()
        print("backup", backup)
        cur = con.execute('update ServerProperty set Value=?, DefaultValue=? where "Key"=?', (new, new, KEY))
        assert cur.rowcount == 1, cur.rowcount
        con.commit()
        print(f"{KEY}: {row[0]} -> {new}")
    finally:
        con.close()


if __name__ == "__main__":
    main()
