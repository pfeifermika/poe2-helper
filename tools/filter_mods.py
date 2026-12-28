"""Baut Poe2Helper/Filters/mods.json aus den Spieldaten von RePoE.

Aufruf: python tools/filter_mods.py [--force]
--force schreibt die Datei auch, wenn gegenüber der alten auffällig viel fehlt.
"""
import json
import re
import sys
from pathlib import Path

from well_mods import MAX_LOSS, can_spawn, load

TARGET = Path(__file__).resolve().parent.parent / "Poe2Helper" / "Filters" / "mods.json"

WAYSTONE, TABLET = "Waystone", "Tablet"
CLASSES = {"Map": WAYSTONE, "TowerAugmentation": TABLET}
KINDS = ("prefix", "suffix")
DESECRATED = ("desecrated", "conquerors")
TRANSLATIONS = ("map_stat_descriptions", "tablet_stat_descriptions")
PICTURES, PICTURE_ENDING = "Art/2DItems/", ".dds"

# Kürzere Kürzel treffen zu leicht die Zufallsnamen von Rares, die stehen nicht in den Daten
SHORTEST = 5

TYPES = ("Irradiated", "Ritual", "Delirium", "Breach", "Abyss", "Temple", "Overseer", "Expedition")
GROUPS = {
    WAYSTONE: ("Item", "Player", "Curses", "Ground", "Damage", "Defences", "Desecrated", "Other"),
    TABLET: (*TYPES, "Loot", "Monsters", "Content", "Other"),
}

# Kurznamen je Mod-Art. Fehlt eine, steht dort der ganze Text.
NAMES = {
    WAYSTONE: {
        "Player": {
            "maximum Player Resistances": "Max Resistances", "reduced Flask Charges": "Flask Charges",
            "less Recovery Rate of Life": "Recovery Rate", "less Cooldown Recovery": "Cooldown Recovery",
        },
        "Curses": {
            "Cursed with Enfeeble": "Enfeeble", "Cursed with Temporal Chains": "Temporal Chains",
            "Cursed with Elemental Weakness": "Elemental Weakness",
        },
        "Ground": {
            "patches of Ignited Ground": "Ignited Ground", "patches of Chilled Ground": "Chilled Ground",
            "patches of Shocked Ground": "Shocked Ground",
        },
        "Damage": {
            "Extra Fire": "Extra Fire", "Extra Cold": "Extra Cold", "Extra Lightning": "Extra Lightning", "Extra Chaos": "Extra Chaos",
            "increased Monster Damage": "Monster Damage", "Damage Penetrates": "Penetration",
            "increased Attack, Cast and Movement Speed": "Monster Speed", "increased Critical Hit Chance": "Crit",
            "increased Accuracy Rating": "Accuracy", "Break Armour": "Armour Break", "chance to Poison": "Poison",
            "inflict Bleeding": "Bleeding", "increased Stun Buildup": "Stun Buildup", "Elemental Ailment Application": "Elemental Ailments",
        },
        "Defences": {
            "more Monster Life": "Monster Life", "Monster Elemental Resistances": "Elemental Resistances", "are Armoured": "Armoured",
            "are Evasive": "Evasive", "Extra maximum Energy Shield": "Extra Energy Shield",
            "increased Stun Threshold": "Stun & Ailment Threshold", "Extra Damage from Critical Hits": "Less Crit Damage",
            "less effect of Curses": "Less Curse Effect",
        },
        "Desecrated": {
            "overrun by the Abyssal": "Abyssal Overrun", "additional Abysses": "Extra Abysses", "Abysses spawn": "Abyss Monsters",
            "Abyssal Monsters grant": "Abyss Experience", "lead to an Abyssal Depths": "Abyssal Depths",
            "lead to an Abyssal Boss": "Abyssal Boss", "as at least Magic": "Magic Abyss Monsters",
            "increased Difficulty and Reward": "Difficulty per Pit", "Incubator Queen": "Incubator Queen",
            "Mana Siphoning Ground": "Mana Siphoning Ground", "extra Abyssal Modifier": "Abyssal Modifier",
            "Eat the Souls": "Soul Eater", "always have Rewards": "Pit Rewards", "Grasping Vine": "Grasping Vines",
            "less Movement and Skill Speed": "Skill Slowdown", "deal no damage": "No Damage Cycle", "Marked for Death": "Marked for Death",
        },
    },
    TABLET: {
        "Ritual": {
            "allow rerolling Favours": "Extra Rerolls", "chance to be Omens": "Omens", "Deferring Favours": "Cheaper Defer",
            "Rerolling Favours": "Cheaper Rerolls", "increased Tribute": "More Tribute", "Favours Deferred": "Deferred Sooner",
            "cost no Tribute": "Free Rerolls", "chance to be Magic": "Magic Revived", "chance to be Rare": "Rare Revived",
        },
        "Delirium": {
            "Simulacrum Splinters": "Simulacrum Splinters", "Fracturing Mirrors": "Fracturing Mirrors", "Mirror Shards": "Mirror Shards",
            "Unique Bosses": "Unique Bosses", "Delirium Monsters": "Delirium Pack Size", "increased Deliriousness": "Deliriousness",
            "additional seconds before dissipating": "Fog Duration", "slower": "Slower Fog", "pauses the Delirium": "Timer Pause",
        },
        "Breach": {
            "when Stabilised": "Extra Rares", "Hiveblood": "Hiveblood", "Quantity of Wombgifts": "Wombgifts",
            "one Level higher": "Wombgift Level", "Effectiveness of Rare Breach": "Rare Effectiveness", "Vruun": "Vruun",
            "Breaches in Map have": "Breach Pack Size",
        },
        "Abyss": {
            "lead to an Abyssal Depths": "Abyssal Depths", "for each closed Pit": "Effectiveness per Pit",
            "four additional Abysses": "Four Abysses", "contains an additional Abyss": "Extra Abyss",
            "likely to have Rewards": "Pit Rewards", "are spawned from Abysses": "Extra Abyss Rares", "Abysses in Map spawn": "Abyss Monsters",
            "have Abyssal Modifiers": "Abyssal Modifiers", "Desecrated Currency": "Desecrated Currency",
        },
        "Temple": {
            "additional Crystal": "Extra Crystal", "Vaal Beacon Unique": "Beacon Unique", "Beacon Chests": "Rare Beacon Chests",
            "summon additional Monsters": "Beacon Reinforcements", "increased Pack Size for Monsters around": "Beacon Pack Size",
            "extra pack of Monsters": "Extra Pack", "extra packs of Monsters": "Extra Pack Chance",
        },
        "Overseer": {
            "Rarity of Items dropped by Map Bosses": "Boss Rarity", "Quantity of Items dropped by Map Bosses": "Boss Quantity",
            "Quantity of Waystones dropped by Map Bosses": "Boss Waystones", "Map Bosses grant": "Boss Experience",
            "contains (1-2) additional Strongboxes": "1–2 Strongboxes", "contains (1-2) additional Shrines": "1–2 Shrines",
            "contains (1-2) additional Essences": "1–2 Essences", "contains (1-2) additional Azmeri Spirits": "1–2 Azmeri Spirits",
        },
        "Expedition": {
            "additional Verisium Remnant": "Extra Remnant", "additional Runic Modifier": "Extra Runic Modifier", "encased in ice": "Ice Boss",
            "Duplicate Runic Monsters": "Duplicate Runic Monsters", "Expedition Logbooks": "Logbooks", "increased Verisium": "Verisium",
            "Runic Monster Markers": "Runic Markers", "unearthed Runic Monsters": "Rare Runic Monsters",
            "Verisium Sentries": "Verisium Sentries", "Vaal Relics": "Vaal Relics", "buried Strongboxes": "Buried Strongboxes",
            "Expedition Monster Rarity": "Expedition Rarity", "Expedition Explosive": "Explosive Area",
        },
        "Loot": {
            "Quantity of Waystones found": "Waystones", "Rarity of Items found": "Item Rarity", "additional random Modifier": "Extra Map Modifier",
            "increased Gold": "Gold", "increased Experience gain": "Experience", "additional Rare Chests": "Rare Chests",
        },
        "Monsters": {
            "Monsters have (10-15)% increased Effectiveness": "Effectiveness", "increased number of Rare Monsters": "Rare Monsters",
            "increased Monster Rarity": "Monster Rarity", "increased Magic Monsters": "Magic Monsters", "increased Pack Size in Map": "Pack Size",
            "additional Rare Modifier": "Unique Monster Modifier",
        },
        "Content": {
            "contain Shrines": "Shrine Chance", "an additional Shrine": "Extra Shrine", "contain Strongboxes": "Strongbox Chance",
            "an additional Strongbox": "Extra Strongbox", "contain Essences": "Essence Chance", "an additional Essence": "Extra Essence",
            "contain Azmeri Spirits": "Azmeri Spirit Chance", "1 additional Azmeri Spirit": "Extra Azmeri Spirit",
            "contain Rogue Exiles": "Rogue Exile Chance", "additional Rogue Exile": "Extra Rogue Exile",
            "contain a Summoning Circle": "Summoning Circle Chance", "an additional Summoning Circle": "Extra Summoning Circle",
        },
    },
}

# Zeilen, die unabhängig von den Mods auf einem Item stehen
LINES = {
    WAYSTONE: (
        "Item Class: Waystones", "Monster Level: 79", "Revives Available: 0 (augmented)", "Item Rarity: +37% (augmented)",
        "Pack Size: +9% (augmented)", "Monster Rarity: +23% (augmented)", "Monster Effectiveness: +44% (augmented)",
        "Waystone Drop Chance: +125% (augmented)", "Players in Area are 10% Delirious",
        "Can be used in a Map Device, allowing you to enter a Map. Waystones can only be used once.",
    ),
    TABLET: ("Item Class: Tablet", "Can be used in a personal Map Device to add modifiers to a Map."),
}
COMMON_LINES = ("Rarity: Normal", "Rarity: Magic", "Rarity: Rare", "Item Level: 80", "Corrupted", "Unidentified", "{ Implicit Modifier }")

# Keine Mods, aber genauso gesucht
STATES = {WAYSTONE: ("Corrupted", "Delirious"), TABLET: ()}

# Diese Zeilen der Waystone-Mods zeigt das Spiel nur als Summe oben
REWARD = re.compile(
    r"\d+% more (Waystones|Rarity|Pack size|Magic and Rare)|have \d+% more (Effectiveness|chance of Monster Modifiers)")

RANGE = re.compile(r"\((-?\d+)-(-?\d+)\)")
NUMBER = re.compile(r"[+-]?\(?-?\d+(?:-+\d+)?\)?|\{\d\}")
# Zahlen sind je Item verschieden, ein Kürzel darf keine enthalten
GAP = "\0"


def read(text):
    return re.sub(r"\[(?:[^|\]]*\|)?([^\]]*)\]", r"\1", text)


def literal(line):
    return NUMBER.sub(GAP, line).lower()


def shape(line):
    # „an additional“ ist je nach Mod nur eine andere Form von „1 additional“
    return re.sub(r"\ban additional", f"{GAP} additional", literal(line))


def load_singulars():
    """Text je Stat für den Wert 1, wo er anders lautet."""
    singulars = {}
    for name in TRANSLATIONS:
        for entry in json.loads(load(f"stat_translations/{name}.min.json")):
            if len(entry["ids"]) != 1:
                continue
            for form in entry["English"]:
                if form["condition"][0].get("min") == 1 and form["condition"][0].get("max") == 1:
                    singulars[entry["ids"][0]] = read(form["string"])
    return singulars


class Mod:
    def __init__(self, kind, mod, singulars):
        self.kind, self.id = kind, mod["type"]
        self.names = {mod["name"]}
        self.affix = mod["generation_type"].capitalize()
        self.types = []
        self.lines = [line.strip() for line in read(mod["text"]).split("\n")]
        if kind == WAYSTONE and mod["domain"] not in DESECRATED or mod["domain"] == "desecrated":
            self.lines = [line for line in self.lines if not REWARD.search(line)]
        self.singulars = [singulars[stat["id"]] for stat in mod["stats"]
                          if stat["min"] == 1 and stat["max"] > 1 and stat["id"] in singulars]

    @property
    def shapes(self):
        return {shape(line) for line in (*self.lines, *self.singulars)}

    def texts(self, without=frozenset()):
        """Alles, was ein Kürzel eines anderen Mods hier treffen könnte."""
        lines = [line for line in (*self.lines, *self.singulars) if shape(line) not in without]
        return {form(line) for line in lines for form in (shape, literal)}

    # Dieselbe Art hat je Stufe der Waystone andere Werte
    def widen(self, other):
        self.names |= other.names
        assert [shape(line) for line in self.lines] == [shape(line) for line in other.lines], self.id
        self.lines = [self.widen_line(mine, theirs) for mine, theirs in zip(self.lines, other.lines)]

    @staticmethod
    def widen_line(mine, theirs):
        ranges = iter(RANGE.findall(theirs))

        def widen(match):
            numbers = [int(number) for number in (*match.groups(), *next(ranges, match.groups()))]
            low, high = min(numbers, key=abs), max(numbers, key=abs)
            return f"({low}-{high})"

        return RANGE.sub(widen, mine)

    def describe(self):
        for group, names in NAMES[self.kind].items():
            for part, name in names.items():
                if any(part in line for line in self.lines) and (self.kind == WAYSTONE or group not in TYPES or self.types == [group]):
                    return group, name
        return "Other", RANGE.sub("", self.lines[0]).replace("% ", "").strip()


def collect(kind, bases, mods, singulars):
    found = {}
    for base in bases:
        tags = set(base["tags"])
        variants = {}
        for mod in mods:
            if mod["domain"] not in (base["domain"], *DESECRATED) or not can_spawn(mod, tags):
                continue
            variant = Mod(kind, mod, singulars)
            if variant.id in variants:
                variants[variant.id].widen(variant)
            else:
                variants[variant.id] = variant
        for id, variant in variants.items():
            if id in found:
                found[id].widen(variant)
            else:
                found[id] = variant
            if kind == TABLET:
                found[id].types.append(base["name"].split()[0])
    return list(found.values())


def candidates(line):
    for start in range(len(line)):
        for end in range(start + SHORTEST, len(line) + 1):
            part = line[start:end]
            if re.fullmatch(r"[a-z][a-z ',]*[a-z,]", part):
                yield part, start
                if start == 0:
                    yield "^" + part, start
                if end == len(line):
                    yield part + "$", start


def matches(pattern, text):
    if pattern.startswith("^"):
        return text.startswith(pattern[1:])
    if pattern.endswith("$"):
        return text.endswith(pattern[:-1])
    return pattern in text


def find_pattern(mod, others, fixed):
    """Kürzestes Kürzel, das nur auf Zeilen dieses Mods passt. Dazu die Zeile und seine Stelle darin."""
    known = set().union(*(other.texts() for other in others))
    distinct = set().union(*(other.texts(without=mod.shapes) for other in others))
    ranged = [line for line in mod.lines if RANGE.search(line)][:1]
    # Steht dieselbe Zeile auch bei einem anderen Mod, geht es nur über eine andere oder gar nicht
    for foreign, lines in ((known, ranged), (known, mod.lines), (distinct, ranged or mod.lines)):
        options = [(pattern, line, start) for line in lines for pattern, start in candidates(shape(line))]
        for pattern, line, start in sorted(options, key=lambda option: len(option[0])):
            # Bei Wert 1 steht statt der Zeile die Einzahl da
            if (all(matches(pattern, shape(singular)) for singular in mod.singulars)
                    and not any(matches(pattern, text) for text in foreign | fixed)):
                return pattern, line, start
    sys.exit(f"Kein Kürzel für {mod.id}: {mod.lines}")


def build_mods(kind, mods, bases, implicits):
    fixed = {shape(line) for line in (*LINES[kind], *COMMON_LINES, *implicits, *(base["name"] for base in bases))}
    fixed |= {shape(f'{{ {mod.affix} Modifier "{name}" (Tier: 1) }}') for mod in mods for name in mod.names}
    entries = [{"Kind": kind, "Id": state, "Name": state, "Group": "Item", "Text": state, "Pattern": state.lower()} for state in STATES[kind]]
    for mod in mods:
        pattern, line, start = find_pattern(mod, [other for other in mods if other is not mod], fixed)
        group, name = mod.describe()
        entry = {"Kind": kind, "Id": mod.id, "Name": name, "Group": group}
        if kind == TABLET and len(mod.types) < len(TYPES):
            entry["Types"] = mod.types
        entry["Text"] = " / ".join(
            RANGE.sub(lambda match: "–".join(map(str, sorted(abs(int(number)) for number in match.groups()))), text) for text in mod.lines)
        entry["Pattern"] = pattern
        if value := RANGE.search(line):
            entry["Min"], entry["Max"] = sorted(abs(int(number)) for number in value.groups())
            entry["IsPercent"] = line[value.end():].startswith("%")
            entry["IsValueFirst"] = shape(line).index(GAP) < start
        entries.append(entry)
    order = GROUPS[kind]
    names = [name for group in NAMES[kind].values() for name in group.values()]
    return sorted(entries, key=lambda entry: (
        order.index(entry["Group"]), names.index(entry["Name"]) if entry["Name"] in names else len(names), entry["Name"]))


def build():
    singulars = load_singulars()
    all_mods = json.loads(load("mods.min.json"))
    mods = [mod for _, mod in sorted(all_mods.items()) if mod["generation_type"] in KINDS and mod.get("text")]
    bases = [base for base in json.loads(load("base_items.min.json")).values()
             if base["item_class"] in CLASSES and base["release_state"] == "released"]
    pictures, entries = {WAYSTONE: {}, TABLET: {}}, []
    for item_class, kind in CLASSES.items():
        own = [base for base in bases if base["item_class"] == item_class]
        for base in own:
            path = base["visual_identity"]["dds_file"]
            key = re.search(r"\d+", base["name"])[0] if kind == WAYSTONE else base["name"].split()[0]
            pictures[kind][key] = path.removeprefix(PICTURES).removesuffix(PICTURE_ENDING)
        implicits = [line.strip() for base in own for id in base["implicits"] for line in read(all_mods[id]["text"]).split("\n")]
        entries += build_mods(kind, collect(kind, own, mods, singulars), own, implicits)
    if missing := set(pictures[TABLET]) ^ set(TYPES):
        sys.exit(f"Arten der Tablets passen nicht mehr: {', '.join(sorted(missing))}")
    return {"Version": load("exported-version.txt").strip(), "Pictures": pictures, "Mods": entries}


def check(new, old):
    for kind in CLASSES.values():
        before, after = (sum(mod["Kind"] == kind for mod in catalog["Mods"]) for catalog in (old, new))
        print(f"{kind}: {before} -> {after}")
        if after < before * (1 - MAX_LOSS):
            sys.exit(f"Zu wenige Mods für {kind}. Nach Prüfung mit --force schreiben.")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    catalog = build()
    if TARGET.exists() and "--force" not in sys.argv:
        check(catalog, json.loads(TARGET.read_text("utf-8")))
    for mod in catalog["Mods"]:
        if mod["Group"] == "Other":
            print(f"Ohne Kurznamen: {mod['Id']}: {mod['Text']}")
    lines = ",\n".join(json.dumps(mod, ensure_ascii=False) for mod in catalog["Mods"])
    TARGET.parent.mkdir(exist_ok=True)
    TARGET.write_text(
        f'{{"Version": {json.dumps(catalog["Version"])},\n"Pictures": {json.dumps(catalog["Pictures"], ensure_ascii=False)},\n'
        f'"Mods": [\n{lines}\n]}}\n', "utf-8", newline="\n")


if __name__ == "__main__":
    main()
