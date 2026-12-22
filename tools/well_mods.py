"""Baut Poe2Helper/WellOfSouls/mods.json aus den Spieldaten von RePoE.

Aufruf: python tools/well_mods.py [--force]
--force schreibt die Datei auch, wenn gegenüber der alten auffällig viel fehlt.
"""
import json
import re
import sys
import urllib.request
from collections import defaultdict
from itertools import permutations
from pathlib import Path

SOURCE = "https://repoe-fork.github.io/poe2/"
TARGET = Path(__file__).resolve().parent.parent / "Poe2Helper" / "WellOfSouls" / "mods.json"

# So viel darf gegenüber der alten Datei höchstens fehlen
MAX_LOSS = 0.1
# Kleine Klassen fallen in der Summe nicht auf, deshalb zählt auch jeder Pool für sich
MAX_POOL_LOSS = 0.5

KINDS = ("Prefix", "Suffix")
# Ausrüstung, Juwelen und Waystones. Flasks, Charms, Tablets und Relics haben eigene Domains.
DOMAINS = {"item", "misc", "area"}
OTHER_CLASSES = {"HiddenItem", "MiscMapItem", "ExpeditionLogbook", "FishingRod"}
# "conquerors" heißen in den Daten die Bloodmark-Mods
DESECRATED = ("desecrated", "conquerors")
BREACH_TAG = "breach_desecration"
BREACH_ITEMS = {"ring", "amulet", "belt"}

# Uniques mit eigenen Desecrated Mods: Tags je Art
UNIQUES = {
    "Heart of the Well": {"Prefix": ["heart_unique_jewel_prefix"], "Suffix": ["heart_unique_jewel_suffix"]},
    "The Unborn Lich": {"Prefix": ["kulemak_abyss_prefix", "kulemak_abyss_special_prefix"]},
    # Die Daten nennen hier keine Art
    "Undying Hate": {kind: ["historic_abyss_jewel_1", "historic_abyss_jewel_2"] for kind in KINDS},
}
# Dazu die nur durch Desecration möglichen Mods dieser Itemklasse
UNIQUE_CLASSES = {"The Unborn Lich": "Staff"}

# Belohnungen der Waystone-Mods. Ob sie bei der Option stehen, ist nicht bekannt.
REWARD = re.compile(r"more (Waystones|Rarity|Pack size|Magic and Rare|Effectiveness|chance of Monster Modifiers)")

# Diese Zeile fehlt in den Daten im Text des Mods
MISSING_LINES = {"minion_area_of_effect_+%": "Minions have ({min}-{max})% increased Area of Effect"}

# Bei Time-Lost-Juwelen fehlt in den Daten der Anfang, und welcher es ist
RADIUS_TAG = "radius_jewel"
RADIUS_STARTS = ("Small Passive Skills in Radius also grant ", "Notable Passive Skills in Radius also grant ")


def load(name):
    request = urllib.request.Request(SOURCE + name, headers={"User-Agent": "Poe2Helper/1.0"})
    with urllib.request.urlopen(request, timeout=120) as response:
        return response.read().decode("utf-8")


def read_text(mod):
    lines = [mod["text"], *(MISSING_LINES[stat["id"]].format(**stat) for stat in mod["stats"] if stat["id"] in MISSING_LINES)]
    return re.sub(r"\[(?:[^|\]]*\|)?([^\]]*)\]", r"\1", "\n".join(lines)).replace("\n", " / ")


def can_spawn(mod, tags):
    return next((entry["weight"] > 0 for entry in mod["spawn_weights"] if entry["tag"] in tags), False)


def describe(mod, tags):
    text = mod["Text"]
    if RADIUS_TAG in tags and "Radius" not in text:
        return [start + text for start in RADIUS_STARTS]
    if "map" in tags:
        return [" / ".join(part for part in text.split(" / ") if not REWARD.search(part)), text]
    return [text]


# Die Reihenfolge der Zeilen weicht in den Daten teils vom Spiel ab
def arrange(text):
    parts = text.split(" / ")
    return [" / ".join(order) for order in permutations(parts)] if len(parts) <= 3 else [text]


def add(pool, kind, texts, tier=None):
    for text in texts:
        for variant in arrange(text):
            entry = {"Kind": kind, "Text": variant, "Tier": tier}
            if text and entry not in pool:
                pool.append(entry)


def build_pool(mods, base):
    tags = set(base["tags"])
    desecrated_tags = tags | {BREACH_TAG} if tags & BREACH_ITEMS else tags
    groups = defaultdict(list)
    for mod in mods:
        if mod["domain"] == base["domain"] and can_spawn(mod, tags):
            groups[mod["Kind"], mod["type"]].append(mod)

    pool = []
    has_tiers = base["item_class"] != "Map"
    for (kind, _), group in sorted(groups.items()):
        for tier, mod in enumerate(sorted(group, key=lambda mod: -mod["required_level"]), 1):
            add(pool, kind, describe(mod, tags), tier if has_tiers else None)
    for mod in mods:
        if mod["domain"] in DESECRATED and can_spawn(mod, desecrated_tags):
            add(pool, mod["Kind"], describe(mod, tags))
    return pool


def build():
    version = load("exported-version.txt").strip()
    mods = [
        mod | {"Kind": mod["generation_type"].capitalize(), "Text": read_text(mod)}
        for _, mod in sorted(json.loads(load("mods.min.json")).items()) if mod.get("text")
    ]
    normal = [mod for mod in mods if mod["Kind"] in KINDS]
    bases = sorted(
        (base for base in json.loads(load("base_items.min.json")).values()
         if base["release_state"] == "released" and base["name"]
         and base["domain"] in DOMAINS and base["item_class"] not in OTHER_CLASSES),
        key=lambda base: (base["item_class"], base["name"]))

    names, pools, known = {}, {}, {}
    for base in bases:
        key = (base["domain"], base["item_class"] == "Map", frozenset(base["tags"]))
        if key not in known:
            pool = build_pool(normal, base)
            same = next((name for name, other in pools.items() if other == pool), None)
            known[key] = same or (base["name"] if pool else None)
            if pool and not same:
                pools[base["name"]] = pool
        if known[key]:
            names.setdefault(base["name"], known[key])

    for name, kinds in UNIQUES.items():
        pool = pools[name] = []
        for kind, tags in kinds.items():
            for mod in mods:
                if mod["domain"] == "desecrated" and any(entry["tag"] in tags for entry in mod["spawn_weights"]):
                    add(pool, kind, [mod["Text"]])
        assert pool, f"Keine Mods für {name}"
        for base in bases:
            if base["item_class"] == UNIQUE_CLASSES.get(name):
                for mod in normal:
                    if mod["domain"] == "desecrated" and can_spawn(mod, set(base["tags"])):
                        add(pool, mod["Kind"], [mod["Text"]])
    return {"Version": version, "Bases": names, "Uniques": list(UNIQUES), "Pools": pools}


def lost_pools(new, old, count):
    """Pools, von denen zu viel fehlt. count nennt die Zahlen, die je Pool verglichen werden."""
    lost = []
    for name, pool in old["Pools"].items():
        bases = [base for base, other in old["Bases"].items() if other == name]
        # Uniques stehen nicht bei den Basen
        names = {new["Bases"][base] for base in bases if base in new["Bases"]} if bases else {name}
        before = count(pool)
        found = [count(new["Pools"][other]) for other in names if other in new["Pools"]] or [[0] * len(before)]
        after = [max(numbers) for numbers in zip(*found)]
        if any(now < number * (1 - MAX_POOL_LOSS) for now, number in zip(after, before)):
            lost.append(name)
    return lost


def check(new, old):
    def count(catalog):
        return {"Basen": len(catalog["Bases"]), "Mods": sum(map(len, catalog["Pools"].values()))}

    before, after = count(old), count(new)
    print(f"{old.get('Version', '?')}: {before}\n{new['Version']}: {after}")
    for name, number in before.items():
        if after[name] < number * (1 - MAX_LOSS):
            sys.exit(f"Zu wenige {name}. Nach Prüfung mit --force schreiben.")
    if lost := lost_pools(new, old, lambda pool: [len(pool)]):
        sys.exit(f"Zu viel fehlt bei {', '.join(lost)}. Nach Prüfung mit --force schreiben.")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    catalog = build()
    if TARGET.exists() and "--force" not in sys.argv:
        check(catalog, json.loads(TARGET.read_text("utf-8")))
    lines = ",\n".join(
        f"{json.dumps(name, ensure_ascii=False)}: {json.dumps(pool, ensure_ascii=False)}"
        for name, pool in catalog["Pools"].items())
    head = ",\n".join(f'"{key}": {json.dumps(catalog[key], ensure_ascii=False)}' for key in ("Version", "Bases", "Uniques"))
    TARGET.write_text(f'{{{head},\n"Pools": {{\n{lines}\n}}}}\n', "utf-8", newline="\n")


if __name__ == "__main__":
    main()
