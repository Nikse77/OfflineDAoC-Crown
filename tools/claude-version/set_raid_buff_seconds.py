"""raid_front_buff_seconds 120 -> 60 and raid_inner_buff_seconds 30 -> 15 (owner 2026-12-15).

The dragon raid holds at the marker before the lair and at the marker inside it to renew buffs. The owner shortened both waits;
the code defaults are now 60 and 15, but an existing database keeps its stored rows, so this updates each row that still has the
old value; any other value (or no row) is left alone.

  python -I set_raid_buff_seconds.py              # server stopped; backs up the DB, sets 60 and 15
  python -I set_raid_buff_seconds.py rollback     # back to 120 and 30
  python -I set_raid_buff_seconds.py --db PATH    # another database file

The backup goes to runtime/backups (SQLite backup API), never beside the database.
"""
import datetime, os, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, "..", "..", "runtime", "data", "opendaoc.sqlite3.db"))
if "--db" in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index("--db") + 1])
CHANGES = {"raid_front_buff_seconds": ("120", "60"), "raid_inner_buff_seconds": ("30", "15")}


def main():
    if "coreserver" in subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower():
        sys.exit("CoreServer is running; stop the server first.")
    if not os.path.isfile(DB):
        sys.exit(f"Database not found: {DB}")
    rollback = "rollback" in sys.argv
    con = sqlite3.connect(DB)
    try:
        todo = []
        for key, (old, new) in CHANGES.items():
            if rollback:
                old, new = new, old
            row = con.execute('select Value from ServerProperty where "Key"=?', (key,)).fetchone()
            if row is None or str(row[0]).strip() != old:
                print(f"{key}: {row[0] if row else 'no row'}; nothing to change")
            else:
                todo.append((key, row[0], new))
        if not todo:
            return
        backups = os.path.normpath(os.path.join(os.path.dirname(DB), "..", "backups"))
        os.makedirs(backups, exist_ok=True)
        backup = os.path.join(backups, f"before-raid-buff-seconds-{datetime.datetime.now():%Y%m%d-%H%M%S}.db")
        copy = sqlite3.connect(backup)
        try:
            con.backup(copy)
        finally:
            copy.close()
        print("backup", backup)
        for key, was, new in todo:
            cur = con.execute('update ServerProperty set Value=?, DefaultValue=? where "Key"=?', (new, new, key))
            assert cur.rowcount == 1, cur.rowcount
            print(f"{key}: {was} -> {new}")
        con.commit()
    finally:
        con.close()


if __name__ == "__main__":
    main()
