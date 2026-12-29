"""Baut Poe2Helper/Affixes/pools.json: welche Mods auf welche Basis können, mit Tiers und Gewichten.

Aufruf: python tools/affix_pools.py [--force]
Die Mods kommen von RePoE, nur Gewichte, Essenzen und Liquid Emotions von poe2db (Schätzungen der Community).
--force schreibt die Datei auch, wenn gegenüber der alten auffällig viel fehlt.
"""
import html
import json
import re
import sys
import time
import urllib.error
import urllib.request
from collections import defaultdict
from pathlib import Path

from well_mods import BREACH_ITEMS, BREACH_TAG, MAX_LOSS, can_spawn, load, lost_pools, read_text

WEIGHTS_URL = "https://poe2db.tw/us/"
# Verlangt die Lizenz
CREDIT = "Gewichte und Essenzen: poe2db.tw, CC BY-NC-SA 3.0"
TARGET = Path(__file__).resolve().parent.parent / "Poe2Helper" / "Affixes" / "pools.json"

KINDS = ("Prefix", "Suffix")
PAGES = {
    "Amulet": "Amulets", "Ring": "Rings", "Belt": "Belts", "Quiver": "Quivers", "Focus": "Foci", "Bow": "Bows",
    "Crossbow": "Crossbows", "Claw": "Claws", "Dagger": "Daggers", "Flail": "Flails", "Spear": "Spears",
    "Warstaff": "Quarterstaves", "Talisman": "Talismans", "TrapTool": "Traps", "One Hand Axe": "One_Hand_Axes",
    "One Hand Mace": "One_Hand_Maces", "One Hand Sword": "One_Hand_Swords", "Two Hand Axe": "Two_Hand_Axes",
    "Two Hand Mace": "Two_Hand_Maces", "Two Hand Sword": "Two_Hand_Swords", "Sceptre": "Sceptres",
    "Staff": "Staves", "Wand": "Wands", "Buckler": "Bucklers", "CrestShield": "Crest_Shields", "Targe": "Targes",
    "TowerShield": "Tower_Shields",
}
ARMOUR_PAGES = {"Body Armour": "Body_Armours", "Helmet": "Helmets", "Gloves": "Gloves", "Boots": "Boots"}
ATTRIBUTE_TAG = re.compile(r"(str|dex|int)(_(dex|int))*_armour")
# Mods vom Genesis Tree rollen nicht normal
GENESIS_TAGS = ("genesis_tree_minion", "genesis_tree_caster")
GENESIS_ITEMS = {"ring", "belt"}

# Welches Bloodvial einen Mod bringt, steht nur in den Tags: Ringe haben nur "maraketh", Gürtel nur "vampire", Amulette beide
VIALS = {"conquerors_karui_mod": "Komaki", "conquerors_ezomyte_mod": "Eldra",
         "conquerors_maraketh_mod": "Rithva", "conquerors_vampire_mod": "Sevira"}

# Quality von Catalysts verstärkt Mods mit diesen Tags, nur auf Ringen, Amuletten und Juwelen
CATALYST_TAGS = ("life", "mana", "defences", "physical", "fire", "cold", "lightning", "chaos", "attack", "caster",
                 "speed", "attribute", "minion")
CATALYST_CLASSES = {"Ring", "Amulet", "Jewel"}

# poe2db schreibt 1, wenn das Gewicht nicht bekannt ist
UNKNOWN_WEIGHT = 1


def page_of(base):
    item_class = base["item_class"]
    if item_class == "Jewel":
        return base["name"].replace(" ", "_")
    if item_class in ARMOUR_PAGES:
        kind = next((tag.removesuffix("_armour") for tag in base["tags"] if ATTRIBUTE_TAG.fullmatch(tag)), None)
        return f"{ARMOUR_PAGES[item_class]}_{kind}" if kind else None
    return PAGES.get(item_class)


def clean(text):
    text = re.sub(r"<br\s*/?>", " / ", text or "")
    text = html.unescape(re.sub(r"<[^>]+>", " ", text)).replace("—", "-")
    text = re.sub(r"\s+", " ", text).replace("( ", "(").replace(" )", ")").replace(" ,", ",")
    text = re.sub(r"(\d) - (\d)", r"\1-\2", text)
    # Interner Wert bei "Upgrades Radius to Large"
    text = re.sub(r" / local jewel effect base radius \[\d+\]", "", text)
    return re.sub(r"(\S) %", r"\1%", text).strip()


def letters(text):
    return tuple(sorted(re.sub(r"[^a-z]", "", line.lower()) for line in text.split(" / ")))


def label(text):
    """Text ohne Zahlen, so wie der Mod in der Liste heißt."""
    names = []
    for line in text.split(" / "):
        line = re.sub(r"\(-?[\d.]+ ?- ?-?[\d.]+\)", "#", line)
        line = re.sub(r"(?<!\w)[\d.]+(?=%| )", "#", line)
        line = re.sub(r"^Adds # to # |^Gain # ", "", line).replace("#% of ", "% of ")
        line = re.sub(r"^[+-]?#%? (to )?", "", line)
        line = re.sub(r"[+-]?#%? ", "", line).replace("Minions have to ", "Minions have ")
        names.append(line[:1].upper() + line[1:])
    return ", ".join(names)


def load_weights(page):
    request = urllib.request.Request(WEIGHTS_URL + page, headers={"User-Agent": "Poe2Helper/1.0"})
    try:
        with urllib.request.urlopen(request, timeout=60) as response:
            text = response.read().decode("utf-8")
    except urllib.error.HTTPError as error:
        if error.code != 404:
            raise
        print(f"Keine Seite {page}, Mods bleiben ohne Gewichte")
        return {}, [], []
    start = text.find("new ModsView(")
    if start < 0:
        sys.exit(f"Keine Mods auf {page}")
    view = json.JSONDecoder().raw_decode(text[start + len("new ModsView("):])[0]
    kinds = view.get("gen") or {"1": "Prefix", "2": "Suffix"}

    def rows(section):
        for mod in view.get(section) or []:
            yield (kinds.get(str(mod.get("ModGenerationTypeID")), ""), clean(mod.get("Name")),
                   int(float(mod.get("Level") or 0)), clean(mod.get("str")), mod)

    weights = defaultdict(dict)
    for kind, name, level, text, mod in rows("normal"):
        weights[kind, name, level][letters(text)] = int(float(mod.get("DropChance") or 0))
    crafted = {section: [
        {"Kind": kind, "Groups": mod.get("ModFamilyList") or [], "Name": label(text), "Level": level, "Text": text, "Source": name,
         "OnRare": section != "essence"}
        for kind, name, level, text, mod in rows(section)
        if kind in KINDS
    ] for section in ("essence", "perfect_essence", "liquid")}
    return weights, crafted["essence"] + crafted["perfect_essence"], crafted["liquid"]


LORDS = ("Amanamu", "Kurgal", "Ulaman")


def weight_of(weights, mod):
    found = weights.get((mod["Kind"], mod["name"], mod["required_level"]), {})
    weight = found.get(letters(mod["Text"]))
    if weight is None and len(found) == 1:
        weight = next(iter(found.values()))
    return None if weight == UNKNOWN_WEIGHT else weight


def special(mod, source):
    return {"Kind": mod["Kind"], "Groups": mod["groups"], "Name": label(mod["Text"]), "Level": mod["required_level"],
            "Text": mod["Text"], "Source": source, "Lord": next((lord for lord in LORDS if lord in mod["name"]), None)}


def catalysts(ladder):
    tags = {tag for mod in ladder for tag in mod["implicit_tags"]}
    return [tag.capitalize() for tag in CATALYST_TAGS if tag in tags]


def build_pool(mods, base, weights, essences, liquids):
    tags = set(base["tags"])
    ladders = defaultdict(list)
    specials = []
    for mod in mods:
        if mod["Kind"] not in KINDS:
            continue
        if mod["domain"] == base["domain"] and can_spawn(mod, tags):
            ladders[mod["Kind"], mod["type"]].append(mod)
        elif mod["domain"] == "desecrated" and can_spawn(mod, tags):
            specials.append(special(mod, "Bone"))
        elif mod["domain"] == "conquerors" and can_spawn(mod, tags):
            specials.append(special(mod, "Blood") | {"Vials": [VIALS[tag] for tag in mod["implicit_tags"] if tag in VIALS]})
        elif (mod["domain"] == base["domain"] and tags & GENESIS_ITEMS and can_spawn(mod, tags.union(GENESIS_TAGS))
              or mod["domain"] == "desecrated" and tags & BREACH_ITEMS and can_spawn(mod, tags | {BREACH_TAG})):
            specials.append(special(mod, "Other"))

    pool, tier_of = [], {}
    for (kind, name), ladder in sorted(ladders.items()):
        tiers = []
        for tier, mod in enumerate(sorted(ladder, key=lambda mod: -mod["required_level"]), 1):
            tier_of[kind, mod["Text"]] = tier
            weight = weight_of(weights, mod)
            if weight != 0:
                tiers.append({"Tier": tier, "Level": mod["required_level"], "Weight": weight, "Text": mod["Text"]})
        if tiers:
            entry = {"Id": name, "Kind": kind, "Groups": sorted({group for mod in ladder for group in mod["groups"]}),
                     "Name": label(tiers[0]["Text"]), "Tiers": tiers}
            if base["item_class"] in CATALYST_CLASSES:
                entry["Tags"] = catalysts(ladder)
            pool.append(entry)

    seen = set()
    for essence in essences:
        key = (essence["Source"], essence["Text"])
        if key in seen:
            continue
        seen.add(key)
        # "+(25-27) to Strength, Dexterity or Intelligence" hat dieselben Werte wie der Mod für eines davon
        text = essence["Text"].replace("Strength, Dexterity or Intelligence", "Strength")
        same = [other["Groups"] for other in essences if (other["Source"], other["Text"]) == key]
        specials.append(essence | {
            "Groups": sorted({group for groups in same for group in groups}), "Tier": tier_of.get((essence["Kind"], text)),
            "IsChoice": any(groups != same[0] for groups in same)})
    vaal = [mod["Text"] for mod in mods
            if mod["Kind"] == "Corrupted" and mod["domain"] == base["domain"] and can_spawn(mod, tags)]
    result = {"Class": base["item_class"], "Mods": pool, "Specials": specials, "Vaal": vaal}
    if liquids:
        sources = [liquid["Source"] for liquid in liquids]
        result["Liquids"] = [
            liquid | {"Tier": tier_of.get((liquid["Kind"], liquid["Text"])), "IsChoice": sources.count(liquid["Source"]) > 1}
            for liquid in liquids]
    return result


def build():
    version = load("exported-version.txt").strip()
    mods = [
        mod | {"Kind": mod["generation_type"].capitalize(), "Text": read_text(mod)}
        for _, mod in sorted(json.loads(load("mods.min.json")).items()) if mod.get("text")
    ]
    mods = [mod for mod in mods if mod["Kind"] in (*KINDS, "Corrupted")]
    bases = sorted(
        (base for base in json.loads(load("base_items.min.json")).values()
         if base["release_state"] == "released" and base["name"] and page_of(base)),
        key=lambda base: (base["item_class"], base["name"]))

    pages = {}
    for page in sorted({page_of(base) for base in bases}):
        pages[page] = load_weights(page)
        time.sleep(2)

    names, pools, known = {}, {}, {}
    for base in bases:
        key = (page_of(base), frozenset(base["tags"]))
        if key not in known:
            pool = build_pool(mods, base, *pages[page_of(base)])
            known[key] = next((name for name, other in pools.items() if other == pool), base["name"])
            if pool["Mods"]:
                pools.setdefault(known[key], pool)
        if known[key] in pools:
            names.setdefault(base["name"], known[key])
    return {"Version": version, "Credit": CREDIT, "Bases": names, "Pools": pools}


def count_pool(pool):
    tiers = [tier for mod in pool["Mods"] for tier in mod["Tiers"]]
    return [len(tiers), sum(tier["Weight"] is not None for tier in tiers), len(pool["Specials"]),
            len(pool.get("Vaal", [])), len(pool.get("Liquids", []))]


def check(new, old):
    def count(catalog):
        tiers, weights, specials, vaal, liquids = map(sum, zip(*map(count_pool, catalog["Pools"].values())))
        return {"Basen": len(catalog["Bases"]), "Tiers": tiers, "Gewichte": weights, "Besondere": specials,
                "Vaal-Implicits": vaal, "Liquid Emotions": liquids}

    after = count(new)
    print(f"{new['Version']}: {after}")
    if old:
        before = count(old)
        print(f"Vorher {old['Version']}: {before}")
        for name, number in before.items():
            if after[name] < number * (1 - MAX_LOSS):
                sys.exit(f"Zu wenige {name}. Nach Prüfung mit --force schreiben.")
        if lost := lost_pools(new, old, count_pool):
            sys.exit(f"Zu viel fehlt bei {', '.join(lost)}. Nach Prüfung mit --force schreiben.")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    catalog = build()
    old = json.loads(TARGET.read_text("utf-8")) if TARGET.exists() and "--force" not in sys.argv else None
    check(catalog, old)

    def dump(value):
        return json.dumps(value, ensure_ascii=False, separators=(",", ":"))

    head = ",\n".join(f"{dump(key)}:{dump(catalog[key])}" for key in ("Version", "Credit", "Bases"))
    pools = ",\n".join(f"{dump(name)}:{dump(pool)}" for name, pool in catalog["Pools"].items())
    TARGET.parent.mkdir(exist_ok=True)
    TARGET.write_text(f'{{{head},\n"Pools":{{\n{pools}\n}}}}\n', "utf-8", newline="\n")


if __name__ == "__main__":
    main()
