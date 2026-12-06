"""Owner 2026-11-19: writes the list of looks the Bounty Reskin Master offers, from the gear list of the model showcase
(model_showcase_gear.csv) and the item table of the played database (read only).

    python -I export_armory_reskins.py [--db PATH] [--out PATH]

--db   the database file (default: runtime/data/opendaoc.sqlite3.db of the playable folder)
--out  the folder with model_showcase_gear.csv, where armory_reskin_looks.csv is written (default: the customnpc data folder)

The looks are chosen by name (owner's rules):
  weapon  <class> Epic <description>          (the description gives the kind of weapon, see ArmoryReskinCatalog)
  shield  Dragonslayer, Egg shield, Tower, TOA_
  cloak   _Epic01
  helm    Dragonslayer, Yule Hat, mask
Owner 2026-11-24: every epic weapon without the DF copy is included, even when an item already uses it;
the other categories still use only models that no item template uses yet, plus the explicit owner lists.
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
    10: ("weapon", re.compile(r"^(?!Duplicate of).*\bEpic\b \S", re.I)),
    11: ("shield", re.compile(r"dragonslayer|egg shield|tower|TOA_", re.I)),
    21: ("helm", re.compile(r"dragonslayer|yule hat|mask", re.I)),
    26: ("cloak", re.compile(r"_Epic01", re.I)),
}
# Owner 2026-11-24: explicit looks, even when an item already uses the model.
EXTRA_SHIELDS = (4293, 4294, 4295, 1089, 1125, 1146, 1116, 1118, 1113, 1049)
EXTRA_HELMS = (1288, 1228, 2951, 1245, 3461, 1212, 1200, 2800, 4071, 4070, 4068, 1286, 1839, 1842)
# Owner 2026-12-05: the three realm crowns are client models, not rows of the gear list; keep their names explicit.
EXTRA_HELM_CHOICES = (
    (4836, "Royal Crown (Alb)"),
    (4837, "Royal Crown (Hib)"),
    (4838, "Royal Crown (Mid)"),
    (4839, "Silver Crown (Alb)"),
    (4840, "Silver Crown (Hib)"),
    (4841, "Silver Crown (Mid)"),
)
# Owner 2026-12-05: the Royal and Silver armor pieces are client models absent from the gear list.
EXTRA_ARMOR_CHOICES = (
    (4842, "Royal Armor Breast", "torso"),
    (4843, "Royal Armor Legs", "legs"),
    (4844, "Royal Armor Arms", "arms"),
    (4845, "Royal Armor Gloves", "hands"),
    (4846, "Royal Armor Boots", "feet"),
    (4847, "Silver Armor Breast", "torso"),
    (4848, "Silver Armor Legs", "legs"),
    (4849, "Silver Armor Arms", "arms"),
    (4850, "Silver Armor Gloves", "hands"),
    (4851, "Silver Armor Boots", "feet"),
    (4852, "Royal Chain Breast", "torso"),
    (4853, "Royal Chain Legs", "legs"),
    (4854, "Royal Chain Arms", "arms"),
    (4855, "Royal Chain Gloves", "hands"),
    (4856, "Royal Chain Boots", "feet"),
    (4857, "Royal Leather Breast", "torso"),
    (4858, "Royal Leather Legs", "legs"),
    (4859, "Royal Leather Arms", "arms"),
    (4860, "Royal Leather Gloves", "hands"),
    (4861, "Royal Leather Boots", "feet"),
    (4862, "Regal Mage Cloth Breast", "torso"),
    (4863, "Regal Mage Cloth Legs", "legs"),
    (4864, "Regal Mage Cloth Arms", "arms"),
    (4865, "Regal Mage Cloth Gloves", "hands"),
    (4866, "Regal Mage Cloth Boots", "feet"),
    # Owner 2026-12-06: six Catacombs-only sets, five pieces each (client models absent from the gear list).
    (4867, "Royal Guard Plate Breast", "torso"),
    (4868, "Royal Guard Plate Legs", "legs"),
    (4869, "Royal Guard Plate Arms", "arms"),
    (4870, "Royal Guard Plate Gloves", "hands"),
    (4871, "Royal Guard Plate Boots", "feet"),
    (4872, "Royal Guard Chain Breast", "torso"),
    (4873, "Royal Guard Chain Legs", "legs"),
    (4874, "Royal Guard Chain Arms", "arms"),
    (4875, "Royal Guard Chain Gloves", "hands"),
    (4876, "Royal Guard Chain Boots", "feet"),
    (4877, "Royal Guard Cloth Breast", "torso"),
    (4878, "Royal Guard Cloth Legs", "legs"),
    (4879, "Royal Guard Cloth Arms", "arms"),
    (4880, "Royal Guard Cloth Gloves", "hands"),
    (4881, "Royal Guard Cloth Boots", "feet"),
    (4882, "Royal Studded Leather Breast", "torso"),
    (4883, "Royal Studded Leather Legs", "legs"),
    (4884, "Royal Studded Leather Arms", "arms"),
    (4885, "Royal Studded Leather Gloves", "hands"),
    (4886, "Royal Studded Leather Boots", "feet"),
    (4887, "Royal Reinforced Leather Breast", "torso"),
    (4888, "Royal Reinforced Leather Legs", "legs"),
    (4889, "Royal Reinforced Leather Arms", "arms"),
    (4890, "Royal Reinforced Leather Gloves", "hands"),
    (4891, "Royal Reinforced Leather Boots", "feet"),
    (4892, "Royal Scale Armor Breast", "torso"),
    (4893, "Royal Scale Armor Legs", "legs"),
    (4894, "Royal Scale Armor Arms", "arms"),
    (4895, "Royal Scale Armor Gloves", "hands"),
    (4896, "Royal Scale Armor Boots", "feet"),
)
# Owner 2026-12-05: only the three realm eye masks stay; every other mask is no longer offered.
REMOVED_HELMS = re.compile(r"tentacled|^relic|^(?!eye\s*mask).*mask|eye\s*mask\s+minotaur", re.I)
DF_SUFFIX = re.compile(r"(?:^|[\s-])DF\s*$", re.I)


def main():
    connection = sqlite3.connect(f"file:{DB.as_posix()}?mode=ro", uri=True)
    used = {int(row[0]) for row in connection.execute("SELECT DISTINCT Model FROM ItemTemplate WHERE Model > 0")}
    gear = []
    for line in (OUT / "model_showcase_gear.csv").read_text(encoding="utf-8").splitlines()[1:]:
        parts = line.split(";")
        if len(parts) < 5 or not parts[0].strip().isdigit():
            continue
        gear.append((int(parts[0]), parts[1].strip(), int(parts[3]), parts[4].strip()))
    by_model = {model: (name, slot, kind) for model, name, slot, kind in gear}

    looks = {}
    for model, name, slot, kind in gear:
        rule = RULES.get(slot)
        # A model the gear list says is a weapon, shield or armor; the epic armor pieces share the word "Epic" with the weapons.
        if rule is None or not rule[1].search(name):
            continue
        if slot == 10 and kind != "weapon":
            continue
        if rule[0] == "helm" and REMOVED_HELMS.search(name):
            continue
        # Owner 2026-11-24: every epic weapon without the DF copy is a look, even when an item already uses it.
        epic_without_df = slot == 10 and "epic" in name.lower() and not DF_SUFFIX.search(name)
        if model in used and not epic_without_df:
            continue
        looks[model] = (name, rule[0])

    for model in EXTRA_SHIELDS:
        piece = by_model.get(model)
        if piece is None or piece[2] != "shield":
            print(f"warning: shield model {model} is not in the gear list")
            continue
        looks[model] = (piece[0], "shield")

    for model in EXTRA_HELMS:
        piece = by_model.get(model)
        if piece is None:
            print(f"warning: helm model {model} is not in the gear list")
            continue
        looks[model] = (piece[0], "helm")

    # Owner 2026-12-05: the realm crowns have no gear-list row; keep their explicit names.
    for model, name in EXTRA_HELM_CHOICES:
        looks[model] = (name, "helm")

    # Owner 2026-12-05: the Royal and Silver armor pieces have no gear-list row either.
    for model, name, category in EXTRA_ARMOR_CHOICES:
        looks[model] = (name, category)

    rows = sorted(((model, name, category) for model, (name, category) in looks.items()),
                  key=lambda look: (look[2], look[1].lower(), look[0]))
    with open(OUT / "armory_reskin_looks.csv", "w", encoding="utf-8", newline="\n") as file:
        file.write("id;name;category\n")
        for model, name, category in rows:
            file.write(f"{model};{name};{category}\n")
    counts = {}
    for _, _, category in rows:
        counts[category] = counts.get(category, 0) + 1
    print(f"{len(rows)} looks: {counts}")


if __name__ == "__main__":
    main()
