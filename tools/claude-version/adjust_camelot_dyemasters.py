"""Second adjustment of Camelot's dyemasters after the owner looked at them in game (2026-11-09).

After move_camelot_dyemasters.py: Emma and Kael stood well but faced the wall, and Mara stood too close to a door. Their headings
now point to the open side of the street (line of sight on the installed mesh), and Mara moves to the open plaza south of the
dyer row, 160 units from her first street spot (a reachable point with every neighbour at 50 units reachable, at least 110 from
the other NPCs). Lendand is unchanged.

  python adjust_camelot_dyemasters.py            # server stopped; backs up the DB, changes the three rows, asserts each
  python adjust_camelot_dyemasters.py rollback   # puts them back as move_camelot_dyemasters.py left them
"""
import datetime, os, shutil, sqlite3, subprocess, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DB = next(path for path in (os.path.join(ROOT, "runtime", "data", "opendaoc.sqlite3.db"),
                            os.path.join(ROOT, "..", "playable", "runtime", "data", "opendaoc.sqlite3.db")) if os.path.exists(path))
# Mob_ID, name, before (x, y, z, heading), after (x, y, z, heading)
CHANGES = [
    ("5a487df7-13a8-4bcc-95fa-f802008f8605", "Dyemaster Kael", (35550, 31200, 7904, 2108), (35550, 31200, 7904, 0)),
    ("ccc6d762-fa76-4ba0-b389-278fa860f36b", "Dyemaster Emma", (35300, 31150, 7904, 3129), (35300, 31150, 7904, 1024)),
    ("7bc1d9e7-a75b-489b-be69-519070bd9a9b", "Dyemaster Mara", (35700, 31200, 7904, 1459), (35650, 31350, 7904, 1024)),
]

if "coreserver" in subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower():
    sys.exit("CoreServer is running; stop the server first.")
back = len(sys.argv) > 1 and sys.argv[1] == "rollback"
backup = DB.replace(".db", f".before-dyemaster-adjust-{datetime.datetime.now():%Y%m%d-%H%M%S}.db")
shutil.copy2(DB, backup)
print("backup", backup)
con = sqlite3.connect(DB)
try:
    for mob_id, name, before, after in CHANGES:
        src, dst = (after, before) if back else (before, after)
        row = con.execute("select Name, Region, X, Y, Z, Heading from Mob where Mob_ID=?", (mob_id,)).fetchone()
        assert row and row[0] == name and row[1] == 10 and tuple(row[2:]) == src, row
        cur = con.execute("update Mob set X=?, Y=?, Z=?, Heading=? where Mob_ID=?", (*dst, mob_id))
        assert cur.rowcount == 1, cur.rowcount
        print(name, src, "->", dst)
    con.commit()
finally:
    con.close()
