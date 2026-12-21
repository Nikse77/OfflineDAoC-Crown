"""Resurrection spells cost 20% power in the database (owner 2026-12-21).

The resurrection power cost is computed by ResurrectSpellHandler (20% of maximum power for a target of the caster's level,
scaled by the target's level); the tooltip shows the Spell table's Power value, which said 25% (Power -25) on every
resurrection spell but Reincarnate (1441, Power 0, no cost shown). This sets Power -20 on every Resurrect spell that still
has -25 or 0, so the tooltips show 20%; bots also estimate their resurrection cost from this value. Any other value is left alone.

  python -I set_resurrect_power_cost.py --db PATH             # server stopped; backs up the DB, sets -20
  python -I set_resurrect_power_cost.py rollback --db PATH    # back to -25 (0 for Reincarnate)

The backup goes to runtime/backups (SQLite backup API), never beside the database.
"""
import datetime, os, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, "..", "..", "runtime", "data", "opendaoc.sqlite3.db"))
if "--db" in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index("--db") + 1])
NEW = -20
OLD = (-25, 0)
# The value each spell had before, for rollback: Reincarnate had 0, every other resurrection spell -25.
ORIGINAL = {1441: 0}
DEFAULT_ORIGINAL = -25


def main():
    if "coreserver" in subprocess.run(["tasklist"], capture_output=True, text=True).stdout.lower():
        sys.exit("CoreServer is running; stop the server first.")
    if not os.path.isfile(DB):
        sys.exit(f"Database not found: {DB}")
    rollback = "rollback" in sys.argv
    con = sqlite3.connect(DB)
    try:
        rows = con.execute("select SpellID, Name, Power from Spell where Type = 'Resurrect' order by SpellID").fetchall()
        todo = []
        for spell_id, name, power in rows:
            power = int(power)
            if rollback:
                target = ORIGINAL.get(spell_id, DEFAULT_ORIGINAL)
                change = power == NEW
            else:
                target = NEW
                change = power in OLD
            if change:
                todo.append((spell_id, name, power, target))
            else:
                print(f"{spell_id} {name}: Power {power}; nothing to change")
        if not todo:
            return
        backups = os.path.normpath(os.path.join(os.path.dirname(DB), "..", "backups"))
        os.makedirs(backups, exist_ok=True)
        backup = os.path.join(backups, f"before-resurrect-power-cost-{datetime.datetime.now():%Y%m%d-%H%M%S}.db")
        copy = sqlite3.connect(backup)
        try:
            con.backup(copy)
        finally:
            copy.close()
        print("backup", backup)
        for spell_id, name, was, new in todo:
            cur = con.execute("update Spell set Power = ? where SpellID = ? and Type = 'Resurrect'", (new, spell_id))
            assert cur.rowcount == 1, cur.rowcount
            print(f"{spell_id} {name}: Power {was} -> {new}")
        con.commit()
    finally:
        con.close()


if __name__ == "__main__":
    main()
