"""Move Camelot's four upper-platform dyemasters onto the street (2026-11-09).

Dyemaster Kael, Mara, Lendand and Emma stand at height 8208 on a platform that is a navmesh island of its own (joined to nothing):
from the street (height 7904) every path toward them stops 227-328 units short, so bots sent to dye their gear could not reach
them (Dyemaster Kael: 18 route failures for 6 bots in ten hours, AUTONOMOUS_SERVICE_UNREACHABLE for Kael and Mara). The new spots are on
the connected street, each with a complete path from the street, at least 110 units from each other and from the other
street dyers (Edare, Vandras) and NPCs. Heading unchanged.

  python move_camelot_dyemasters.py            # server stopped; backs up the DB, moves the four rows, asserts each
  python move_camelot_dyemasters.py rollback   # puts them back on the platform
"""
import datetime, os, shutil, sqlite3, subprocess, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
# Run from an install (tools/claude-version inside it) or from the repository next to a "playable" install.
DB = next(path for path in (os.path.join(ROOT, "runtime", "data", "opendaoc.sqlite3.db"),
                            os.path.join(ROOT, "..", "playable", "runtime", "data", "opendaoc.sqlite3.db")) if os.path.exists(path))
# Mob_ID, name, platform (x, y, z), street (x, y, z)
MOVES = [
    ("5a487df7-13a8-4bcc-95fa-f802008f8605", "Dyemaster Kael", (35531, 31173, 8208), (35550, 31200, 7904)),
    ("7bc1d9e7-a75b-489b-be69-519070bd9a9b", "Dyemaster Mara", (35671, 31141, 8208), (35700, 31200, 7904)),
    ("9de7f8f3-37ea-4c7d-8aef-7befe7336739", "Dyemaster Lendand", (35450, 31118, 8208), (35500, 31100, 7904)),
    ("ccc6d762-fa76-4ba0-b389-278fa860f36b", "Dyemaster Emma", (35400, 31029, 8208), (35300, 31150, 7904)),
]

if "coreserver" in subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower():
    sys.exit("CoreServer is running; stop the server first.")
back = len(sys.argv) > 1 and sys.argv[1] == "rollback"
backup = DB.replace(".db", f".before-dyemaster-move-{datetime.datetime.now():%Y%m%d-%H%M%S}.db")
shutil.copy2(DB, backup)
print("backup", backup)
con = sqlite3.connect(DB)
try:
    for mob_id, name, platform, street in MOVES:
        src, dst = (street, platform) if back else (platform, street)
        row = con.execute("select Name, Region, X, Y, Z from Mob where Mob_ID=?", (mob_id,)).fetchone()
        assert row and row[0] == name and row[1] == 10 and tuple(row[2:]) == src, row
        cur = con.execute("update Mob set X=?, Y=?, Z=? where Mob_ID=?", (*dst, mob_id))
        assert cur.rowcount == 1, cur.rowcount
        print(name, src, "->", dst)
    con.commit()
finally:
    con.close()
