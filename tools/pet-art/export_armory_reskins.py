"""Owner 2026-11-19: writes the list of looks the Bounty Reskin Master offers, from the gear list of the model showcase
(model_showcase_gear.csv) and the item table of the played database (read only).

    python -I export_armory_reskins.py [--db PATH] [--out PATH]

--db   the database file (default: runtime/data/opendaoc.sqlite3.db of the playable folder)
--out  the folder with model_showcase_gear.csv, where armory_reskin_looks.csv is written (default: the customnpc data folder)

The looks are the models that no item template uses yet and whose name is, by the owner's choice:
  weapon  <class> Epic <description>          (the description gives the kind of weapon, see ArmoryReskinCatalog)
  shield  Dragonslayer, Egg shield, Tower, TOA_
  cloak   _Epic01
  helm    Dragonslayer, Yule Hat, mask
Run it again when the item table or the client catalogs change, then rebuild the server.

armory_reskin_looks.csv : id;name;category      (category = weapon, shield, helm or cloak)
"""
import re
import sqlite3
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
DATA = ROOT / "source" / "server" / "GameServer" / "scripts" / "customnpc" / "data"


def argument(name, default):
    return Path(sys.argv[sys.argv.index(name) + 1]) if name in sys.argv else default


DB = argument("--db", ROOT.parent / "playable" / "runtime" / "data" / "opendaoc.sqlite3.db")
OUT = argument("--out", DATA)

# The gear list's slot: 10 weapon, 11 shield, 21 helm, 26 cloak.
RULES = {
    10: ("weapon", re.compile(r"^\S+ Epic \S", re.I)),
    11: ("shield", re.compile(r"dragonslayer|egg shield|tower|TOA_", re.I)),
    21: ("helm", re.compile(r"dragonslayer|yule hat|mask", re.I)),
    26: ("cloak", re.compile(r"_Epic01", re.I)),
}


def main():
    connection = sqlite3.connect(f"file:{DB.as_posix()}?mode=ro", uri=True)
    used = {int(row[0]) for row in connection.execute("SELECT DISTINCT Model FROM ItemTemplate WHERE Model > 0")}
    looks = []
    for line in (OUT / "model_showcase_gear.csv").read_text(encoding="utf-8").splitlines()[1:]:
        parts = line.split(";")
        if len(parts) < 5 or not parts[0].strip().isdigit():
            continue
        model, name, slot = int(parts[0]), parts[1].strip(), int(parts[3])
        rule = RULES.get(slot)
        # A model the gear list says is a weapon, shield or armor; the epic armor pieces share the word "Epic" with the weapons.
        if rule is None or model in used or not rule[1].search(name):
            continue
        if slot == 10 and parts[4].strip() != "weapon":
            continue
        looks.append((model, name, rule[0]))
    looks.sort(key=lambda look: (look[2], look[1].lower(), look[0]))
    with open(OUT / "armory_reskin_looks.csv", "w", encoding="utf-8", newline="\n") as file:
        file.write("id;name;category\n")
        for model, name, category in looks:
            file.write(f"{model};{name};{category}\n")
    counts = {}
    for _, _, category in looks:
        counts[category] = counts.get(category, 0) + 1
    print(f"{len(looks)} looks: {counts}")


if __name__ == "__main__":
    main()
