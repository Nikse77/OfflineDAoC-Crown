"""Owner 2026-11-19: writes the two data files of the model showcase NPCs (Master of Forms and Master of Gear) from the
client catalogs (gamedata.mpk). The server cannot read gamedata.mpk, so the files are embedded in GameServer.dll.

    python -I export_model_showcase.py [--client PATH] [--out PATH]

--client  the client's app folder (default: OFFLINE_DAOC_CLIENT, else runtime/client-opendaoc/app of the playable folder)
--out     the folder to write into (default: source/server/GameServer/scripts/customnpc/data of this repo)

Read-only on the client. Run it again when the client catalogs change, then rebuild the server.

bodies : id;name;nif;fem                  the monsters.csv rows that look like people (a model id is Model of a Mob or NpcTemplate)
gear   : id;name;nif_name;slot;kind       the objects.csv rows that are weapons, shields or armor (an id is Model of an item)
         slot = the inventory slot the model is guessed to fill (10 weapon, 21 helm, 22 hands, 23 feet, 25 torso,
         26 cloak, 27 legs, 28 arms; shields 11); kind = weapon, shield or armor. A guess: items that already use the
         model give the server the real values.
"""
import os
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))


def argument(name, default):
    return Path(sys.argv[sys.argv.index(name) + 1]) if name in sys.argv else default


if "--client" in sys.argv:
    os.environ["OFFLINE_DAOC_CLIENT"] = str(argument("--client", None))
import daoc_catalog as catalog  # noqa: E402  (reads OFFLINE_DAOC_CLIENT when imported)

OUT = argument("--out", HERE.parents[1] / "source" / "server" / "GameServer" / "scripts" / "customnpc" / "data")

PERSON = re.compile(r"(shop|merchant|male|female|keeper|vendor|trainer|guard|peasant|villager|noble|child|boy|girl|man|woman)", re.I)
SHIELD = re.compile(r"shield|buckler|aegis|targe", re.I)
HELM = re.compile(r"helm|cap\b|coif|hood|crown|mask|circlet|\bhat\b|barbute|sallet", re.I)
CLOAK = re.compile(r"cloak|cape|mantle", re.I)
NOT_WEARABLE = re.compile(r"necklace|\bring\b|bracer|\bbelt\b|potion|flask|meat|\bgem\b|scroll|\bbag\b|coin|book|food|bread|fish|"
                          r"poison|tincture|crystal|rune|letter|loot|animal skin", re.I)

# objects.csv skin columns (0-based) that say which part of the body a piece covers (classic and Catacombs).
PARTS = {"torso": (4, 5, 8, 66, 67), "arms": (6, 68), "hands": (7, 69), "legs": (9, 70), "feet": (10, 71),
         "cloak": (11, 72), "helm": (12,)}
SLOT = {"helm": 21, "hands": 22, "feet": 23, "torso": 25, "cloak": 26, "legs": 27, "arms": 28}


def filled(row, column):
    return len(row) > column and row[column].strip() not in ("", "0")


def armor_slot(row):
    """One covered part gives that part; several give the torso (a hauberk fills body and arms)."""
    covered = [part for part, columns in PARTS.items() if any(filled(row, c) for c in columns)]
    if len(covered) == 1:
        return SLOT[covered[0]]
    return SLOT["torso"] if "torso" in covered else 0


def clean(text):
    return text.strip().replace(";", ",")


def main():
    files = catalog.gamedata()
    bodies = []
    seen = set()
    for row in catalog.csv_rows(files, "monsters.csv")[2:]:
        # The catalog repeats a row now and then (2375 "Snow Pict Male 1" twice): one line per model id.
        if row and row[0].strip().isdigit() and PERSON.search(row[1]) and int(row[0]) not in seen:
            seen.add(int(row[0]))
            bodies.append((int(row[0]), clean(row[1]), row[2].strip(), 1 if filled(row, 22) else 0))

    items = {int(r[0]): r for r in catalog.csv_rows(files, "items.csv")[2:] if r and r[0].strip().isdigit()}
    gear = []
    for row in catalog.csv_rows(files, "objects.csv")[2:]:
        if not row or not row[0].strip().isdigit():
            continue
        name = clean(row[1])
        nif = int(row[2]) if row[2].strip().isdigit() else 0
        nif_name = clean(items[nif][2]) if nif in items and len(items[nif]) > 2 else ""
        if SHIELD.search(name) or nif_name.lower().startswith("sh_") or "shield" in nif_name.lower() or "buckler" in nif_name.lower():
            gear.append((int(row[0]), name, nif_name, 11, "shield"))
        elif CLOAK.search(name):
            gear.append((int(row[0]), name, nif_name, SLOT["cloak"], "armor"))
        elif HELM.search(name):
            gear.append((int(row[0]), name, nif_name, SLOT["helm"], "armor"))
        elif nif == 1:
            slot = 0 if NOT_WEARABLE.search(name) else armor_slot(row)
            if slot:
                gear.append((int(row[0]), name, nif_name, slot, "armor"))
        else:
            gear.append((int(row[0]), name, nif_name, 10, "weapon"))

    OUT.mkdir(parents=True, exist_ok=True)
    write(OUT / "model_showcase_bodies.csv", "id;name;nif;fem", bodies)
    write(OUT / "model_showcase_gear.csv", "id;name;nif_name;slot;kind", gear)
    print(f"bodies: {len(bodies)}  gear: {len(gear)} (weapon {sum(g[4] == 'weapon' for g in gear)}, "
          f"shield {sum(g[4] == 'shield' for g in gear)}, armor {sum(g[4] == 'armor' for g in gear)})  -> {OUT}")


def write(path, header, rows):
    # UTF-8 without BOM, CRLF like the other data files of the repo.
    text = header + "\r\n" + "".join(";".join(map(str, r)) + "\r\n" for r in rows)
    path.write_bytes(text.encode("utf-8"))


if __name__ == "__main__":
    main()
