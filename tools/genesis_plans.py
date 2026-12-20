"""Übernimmt die Setups aus genesis-tree.html (Projekt poe2-crafting) nach Poe2Helper/Genesis/plans.json.

Aufruf: python tools/genesis_plans.py [Pfad zur HTML-Datei]
"""
import html
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SOURCE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT.parent / "poe2-crafting" / "genesis-tree.html"
TARGET = ROOT / "Poe2Helper" / "Genesis" / "plans.json"


def find(pattern, text):
    match = re.search(pattern, text, re.S)
    return html.unescape(match.group(1)) if match else None


def read_plan(section):
    nodes = {
        node: (int(x), int(y), int(number), kind == "x")
        for node, kind, x, y, number in re.findall(
            r'<g id="([^"]+)" class="(\w)"><circle cx="(\d+)" cy="(\d+)"[^>]*/><text[^>]*>(\d+)</text>', section)
    }
    points = []
    for node, item in re.findall(r'<li[^>]*><button[^>]*data-n="([^"]+)">(.*?)</li>', section, re.S):
        x, y, number, is_extra = nodes[node]
        points.append({
            "X": x, "Y": y, "Number": number, "Name": find(r"<b>(.*?)</b>", item),
            "Effect": find(r"<em>(.*?)</em>", item), "Choice": find(r"<strong>(.*?)</strong>", item), "IsExtra": is_extra,
        })
    assert len(points) == len(nodes) > 0

    start = re.search(r'<circle class="w" cx="(\d+)" cy="(\d+)"', section)
    return {
        "Name": find(r"<h2>(.*?)</h2>", section),
        "ExtraTitle": find(r"<h3>(.*?)</h3>", section),
        "Start": {
            "X": int(start[1]), "Y": int(start[2]),
            "Name": find(r'<text class="l"[^>]*>([^<]* Womb)</text>', section),
        },
        "Points": points,
        "Dots": [{"X": int(x), "Y": int(y)} for x, y in re.findall(r'<circle class="o" cx="(\d+)" cy="(\d+)"', section)],
        "Edges": [
            {"X1": int(x1), "Y1": int(y1), "X2": int(x2), "Y2": int(y2), "IsOn": kind == "e on"}
            for kind, x1, y1, x2, y2 in re.findall(
                r'<line class="([^"]+)" x1="(\d+)" y1="(\d+)" x2="(\d+)" y2="(\d+)"', section)
        ],
    }


plans = [read_plan(section) for section in re.findall(r"<section.*?</section>", SOURCE.read_text("utf-8"), re.S)]
lines = ",\n".join(json.dumps(plan, ensure_ascii=False) for plan in plans)
TARGET.write_text(f"[\n{lines}\n]\n", "utf-8", newline="\n")
for plan in plans:
    print(plan["Name"], len(plan["Points"]), "Punkte")
