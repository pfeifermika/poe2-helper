"""Baut Poe2Helper/Tree/tree.json und icons.webp aus dem offiziellen Export des Passive Tree von GGG.

Aufruf: python tools/tree_data.py [--force]
--force schreibt die Dateien auch, wenn gegenüber den alten auffällig viel fehlt.
"""
import json
import re
import sys
import urllib.request
from pathlib import Path

REPO = "grindinggear/poe2-skilltree-export"
TARGET = Path(__file__).resolve().parent.parent / "Poe2Helper" / "Tree" / "tree.json"
ICONS = TARGET.with_name("icons.webp")

# So viel darf gegenüber der alten Datei höchstens fehlen
MAX_LOSS = 0.1

# Die Bilder liegen je nach Größe des Punkts unter einem anderen Namen
ICON_KINDS = {"Keystone": ("keystoneActive", "notableActive", "normalActive"), "Notable": ("notableActive", "normalActive")}


def load(url):
    request = urllib.request.Request(url, headers={"User-Agent": "Poe2Helper/1.0"})
    with urllib.request.urlopen(request, timeout=120) as response:
        return response.read()


def clean(text):
    return re.sub(r"\[(?:[^|\]]*\|)?([^\]]*)\]", r"\1", text).replace("\n", " ")


def kind_of(node):
    if node.get("classStartIndex") is not None or node.get("isAscendancyStart"):
        return "Start"
    if node.get("isKeystone"):
        return "Keystone"
    if node.get("isJewelSocket"):
        return "Jewel"
    return "Notable" if node.get("isNotable") else "Small"


def find_icon(node, kind, frames):
    for prefix in ICON_KINDS.get(kind, ("normalActive", "notableActive")):
        if entry := frames.get(f"{prefix}:{node.get('icon')}"):
            frame = entry["frame"]
            return [frame["x"], frame["y"], frame["w"], frame["h"]]
    return None


def build_line(first, second, indexes, groups):
    line = {"From": indexes[first["skill"]], "To": indexes[second["skill"]]}
    connection = next((entry for entry in first.get("connections", []) if entry["to"] == str(second["skill"])), None)
    if connection and connection.get("orbit") and "orbitX" in connection:
        line |= {"CenterX": round(connection["orbitX"]), "CenterY": round(connection["orbitY"])}
    elif first["group"] == second["group"] and first["orbit"] == second["orbit"] and first["orbit"]:
        group = groups[str(first["group"])]
        line |= {"CenterX": round(group["x"]), "CenterY": round(group["y"])}
    return line


def build(version):
    base = f"https://raw.githubusercontent.com/{REPO}/{version}/"
    data = json.loads(load(base + "data.json"))
    frames = json.loads(load(base + "assets/skills.json"))["frames"]
    nodes = data["nodes"]
    shown = [node for node in nodes.values() if node.get("id") and node.get("name") and not node.get("isMastery")]
    indexes = {node["skill"]: index for index, node in enumerate(shown)}

    points = []
    for node in shown:
        kind = kind_of(node)
        points.append({
            "Id": node["id"], "X": round(node["x"]), "Y": round(node["y"]), "Kind": kind, "Name": clean(node["name"]),
            "Stats": [clean(stat) for stat in node["stats"]], "Icon": find_icon(node, kind, frames),
            "IsAscendancy": bool(node.get("ascendancyId")), "CanAnoint": bool(node.get("recipe") or node.get("isBlighted")),
        })

    lines = {}
    for node in shown:
        for other in node.get("out", []):
            # Vom Start der Klasse führen Linien quer über den Baum zu den Ascendancies
            if nodes[other].get("skill") in indexes and node.get("ascendancyId") == nodes[other].get("ascendancyId"):
                line = build_line(node, nodes[other], indexes, data["groups"])
                lines[tuple(sorted((line["From"], line["To"])))] = line

    # Am Start mancher Klassen stehen andere Punkte an derselben Stelle
    owners = [*data["classes"], *(ascendancy for entry in data["classes"] for ascendancy in entry.get("ascendancies", []))]
    aliases = {}
    for owner in owners:
        for original, replacement in (owner.get("overridePairs") or {}).items():
            node, other = nodes.get(original), data["skillOverrides"].get(str(replacement))
            if node and other and node.get("skill") in indexes:
                aliases[other["id"]] = node["id"]
    known = {point["Id"] for point in points}
    aliases = {alias: node for alias, node in aliases.items() if alias not in known}

    return {"Version": version, "Aliases": aliases, "Points": points, "Lines": list(lines.values())}, load(base + "assets/skills.webp")


def check(new, old):
    for name in ("Points", "Lines", "Aliases"):
        print(name, len(old[name]) if old else "-", "->", len(new[name]))
        if old and len(new[name]) < len(old[name]) * (1 - MAX_LOSS):
            sys.exit(f"Zu wenige {name}. Nach Prüfung mit --force schreiben.")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    version = json.loads(load(f"https://api.github.com/repos/{REPO}/releases/latest"))["tag_name"]
    print(version)
    data, icons = build(version)
    check(data, json.loads(TARGET.read_text("utf-8")) if TARGET.exists() and "--force" not in sys.argv else None)

    def dump(value):
        return json.dumps(value, ensure_ascii=False, separators=(",", ":"))

    points = ",\n".join(map(dump, data["Points"]))
    lines = ",\n".join(map(dump, data["Lines"]))
    TARGET.write_text(
        f'{{"Version":{dump(version)},\n"Aliases":{dump(data["Aliases"])},\n"Points":[\n{points}\n],\n"Lines":[\n{lines}\n]}}\n',
        "utf-8", newline="\n")
    ICONS.write_bytes(icons)


if __name__ == "__main__":
    main()
