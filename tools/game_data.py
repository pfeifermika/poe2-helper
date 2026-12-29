"""Baut Poe2Helper/Assistant/game.json aus den Spieldaten von RePoE: Regeltexte, Beschreibungen von Currency und Omen,
Runen und andere Augments, Mods von Flasks und Charms, Grundwerte von Waffen und Rüstung. Nur der Server für Claude liest die Datei.

Aufruf: python tools/game_data.py [--force]
--force schreibt die Datei auch, wenn gegenüber der alten auffällig viel fehlt.
"""
import json
import re
import sys
from collections import defaultdict
from pathlib import Path

from affix_pools import label
from well_mods import KINDS, MAX_LOSS, can_spawn, load, read_text

TARGET = Path(__file__).resolve().parent.parent / "Poe2Helper" / "Assistant" / "game.json"

ITEM_KINDS = {"StackableCurrency": "Currency", "Omen": "Omen"}
FLASKS = {"LifeFlask": "Life Flask", "ManaFlask": "Mana Flask", "UtilityFlask": "Charm"}

# Grundwerte einer Basis: Schaden, Millisekunden je Angriff, Crit in Hundertstel Prozent, Defences
VALUES = {"physical_damage_min": "Min", "physical_damage_max": "Max", "attack_time": "AttackTime", "critical_strike_chance": "Crit",
          "armour": "Armour", "evasion": "Evasion", "energy_shield": "EnergyShield", "ward": "Ward"}

# Reste aus PoE 1, die in den Daten noch als veröffentlicht gelten
LEFTOVERS = re.compile(
    r"Fossil$|Sextant$|Eldritch|^Tainted |Scouting Report$|(Crusader|Redeemer|Hunter|Warlord)'s Exalted Orb|^Blessing of "
    r"| Net$|Regrading Lens$|Cartographer's|DNT|Surveyor's Compass|Oil Extractor|Rogue's Marker|Mark of Silas|Red Packet"
    r"|^(Deregulation|Electroshock|Fragmentation|Haemocombustion|Portal|Specularity|Time-light) Scroll$"
    r"|^Orb of (Alteration|Binding|Conflict|Dominance|Fusing|Horizons|Regret|Scouring|Unmaking)$"
    r"|^(Ancient|Awakener's|Bestiary|Blessed|Chromatic|Engineer's|Infused Engineer's|Enkindling|Harbinger's|Instilling"
    r"|Sacred|Tailoring|Tempering|Unshaping) Orb$|^Facetor's Lens$|^Ritual Vessel$")


def clean(text):
    text = re.sub(r"\[(?:[^|\]]*\|)?([^\]]*)\]", r"\1", text or "")
    text = re.sub(r"<<[^<>]*>>", "", text)
    while (plain := re.sub(r"<[^<>]*>\{([^{}]*)\}", r"\1", text)) != text:
        text = plain
    return re.sub(r"\s+", " ", text).strip()


def build_texts(keywords, bases):
    entries = [("Keyword", clean(word["term"]), clean(word["definition"])) for word in keywords.values()]
    for base in bases:
        if base["item_class"] in ITEM_KINDS and not LEFTOVERS.search(base["name"]):
            properties = base["properties"]
            # Der Hinweis auf Rechts- und Linksklick sagt nichts über die Wirkung
            notes = [line for line in (properties.get("directions") or "").splitlines()
                     if not re.match(r"(Right|Shift) click", line) or "Cannot" in line or "not retained" in line]
            notes = [re.sub(r"^Right click this item then left click .*? to apply it\. ?", "", line) for line in notes]
            description = properties.get("description")
            if description:
                entries.append((ITEM_KINDS[base["item_class"]], clean(base["name"]), " / ".join(filter(None, map(clean, [description, *notes])))))

    # Gleiche Texte wie bei Lesser und Greater Essences nur einmal
    names = defaultdict(list)
    for kind, name, text in entries:
        if name and text and name not in names[kind, text]:
            names[kind, text].append(name)
    return [{"Kind": kind, "Names": known, "Text": text} for (kind, text), known in names.items() if known]


def build_augments(augments, by_id):
    result = []
    for key, augment in augments.items():
        base = by_id[key]
        if base["release_state"] != "released":
            continue
        effects = []
        for effect in augment["categories"].values():
            target = effect["target"]
            effects.append({
                "Slot": clean(target if isinstance(target, str) else ", ".join(target)),
                "Text": clean(" / ".join(effect.get("stat_text") or [])),
                "Bonded": clean(" / ".join(effect.get("bonded_stat_text") or [])) or None,
            })
        result.append({"Name": base["name"], "Type": clean(augment["type_name"]), "Level": augment.get("required_level"),
                       "Limit": clean(augment.get("limit")) or None, "Effects": effects})
    return sorted(result, key=lambda augment: augment["Name"])


def build_flasks(mods, bases):
    pools = {}
    for item_class, name in FLASKS.items():
        tags = set(next(base for base in bases if base["item_class"] == item_class)["tags"])
        ladders = defaultdict(list)
        for mod in mods:
            if mod["domain"] == "flask" and mod["Kind"] in KINDS and can_spawn(mod, tags):
                ladders[mod["Kind"], mod["type"]].append(mod)
        pools[name] = {"Class": name, "Specials": [], "Mods": [
            {"Kind": kind, "Groups": sorted({group for mod in ladder for group in mod["groups"]}), "Name": label(ladder[0]["Text"]),
             "Tiers": [{"Tier": tier, "Level": mod["required_level"], "Weight": None, "Text": mod["Text"]}
                       for tier, mod in enumerate(ladder, 1)]}
            for (kind, _), ladder in sorted((key, sorted(ladder, key=lambda mod: -mod["required_level"])) for key, ladder in ladders.items())]}
    return pools


def build_bases(bases):
    result = {}
    ambiguous = set()
    for base in bases:
        values = {VALUES[key]: value for key, value in base["properties"].items() if key in VALUES}
        for name, value in values.items():
            if isinstance(value, dict):
                if value["min"] != value["max"]:
                    sys.exit(f"{base['name']}: {name} ist nicht fest, der Rechner kennt nur feste Werte.")
                values[name] = value["max"]
        # Manche Namen tragen mehrere Basen mit verschiedenen Werten, welche gemeint ist, sagt der Name nicht
        if values and result.setdefault(base["name"], values) != values:
            ambiguous.add(base["name"])
    return {name: values for name, values in sorted(result.items()) if name not in ambiguous}


def build():
    by_id = json.loads(load("base_items.min.json"))
    bases = [base for base in by_id.values() if base["release_state"] == "released" and base["name"]]
    mods = [mod | {"Kind": mod["generation_type"].capitalize(), "Text": read_text(mod)}
            for _, mod in sorted(json.loads(load("mods.min.json")).items()) if mod.get("text")]
    return {
        "Version": load("exported-version.txt").strip(),
        "Texts": build_texts(json.loads(load("keywords.min.json")), bases),
        "Augments": build_augments(json.loads(load("augments.min.json")), by_id),
        "Flasks": build_flasks(mods, bases),
        "Bases": build_bases(bases),
    }


def count(data):
    kinds = defaultdict(int)
    for text in data["Texts"]:
        kinds[f"Texte {text['Kind']}"] += len(text["Names"])
    return kinds | {
        "Augments": len(data["Augments"]),
        "Wirkungen": sum(len(augment["Effects"]) for augment in data["Augments"]),
        "Grundwerte": len(data.get("Bases", {})),
    } | {name: sum(len(mod["Tiers"]) for mod in pool["Mods"]) for name, pool in data["Flasks"].items()}


def check(new, old):
    after = count(new)
    print(f"{new['Version']}: {dict(after)}")
    if not old:
        return
    before = count(old)
    print(f"Vorher {old['Version']}: {dict(before)}")
    for name, number in before.items():
        if after.get(name, 0) < number * (1 - MAX_LOSS):
            sys.exit(f"Zu wenige {name}. Nach Prüfung mit --force schreiben.")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    data = build()
    check(data, json.loads(TARGET.read_text("utf-8")) if TARGET.exists() and "--force" not in sys.argv else None)

    def dump(value):
        return json.dumps(value, ensure_ascii=False, separators=(",", ":"))

    def lines(values):
        return ",\n".join(values)

    TARGET.write_text(
        f'{{"Version":{dump(data["Version"])},\n"Texts":[\n{lines(map(dump, data["Texts"]))}\n],\n'
        f'"Augments":[\n{lines(map(dump, data["Augments"]))}\n],\n'
        f'"Flasks":{{\n{lines(f"{dump(name)}:{dump(pool)}" for name, pool in data["Flasks"].items())}\n}},\n'
        f'"Bases":{{\n{lines(f"{dump(name)}:{dump(values)}" for name, values in data["Bases"].items())}\n}}}}\n',
        "utf-8", newline="\n")


if __name__ == "__main__":
    main()
