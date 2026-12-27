"""Holt den Temple Solver (github.com/HonorCodes/a-temple-solver, MPL-2.0) unverändert nach Poe2Helper/Temple/web/solver.

Aufruf: python tools/temple_solver.py [Commit]
Vor einem neuen Stand die Änderungen im Repo lesen, der Code läuft in der App.
"""
import re
import shutil
import sys
import urllib.request
from pathlib import Path

COMMIT = sys.argv[1] if len(sys.argv) > 1 else "63bb0df6ef61e9158def983aee2452c5ef5eff15"
SOURCE = f"https://raw.githubusercontent.com/HonorCodes/a-temple-solver/{COMMIT}/"
TARGET = Path(__file__).resolve().parent.parent / "Poe2Helper" / "Temple" / "web" / "solver"
# Was bridge.mjs einbindet, der Rest folgt aus den Importen
MODULES = ["capture-board.mjs", "capture-match.mjs", "capture-state.mjs", "capture-trays.mjs", "blueprint.mjs", "state.mjs"]


def load(name):
    request = urllib.request.Request(SOURCE + name, headers={"User-Agent": "Poe2Helper/1.0"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return response.read()


files = {"LICENSE": load("LICENSE")}
missing = list(MODULES)
while missing:
    name = missing.pop()
    if name in files:
        continue
    files[name] = load(name)
    missing += re.findall(r"from '\./([^']+)'", files[name].decode())

icons = files["icons.mjs"].decode()
art = set(re.findall(r"'((?:Icon|Medallion|SacrificeRoom)\w*)'", icons)) - {"IconBiome"}
art |= {"IconBiome" + biome for biome in re.findall(r"'(\w+)'", re.search(r"biomes = \[(.*?)\]", files["rooms.mjs"].decode()).group(1))}
for name in sorted(art):
    files[f"assets/{name}.webp"] = load(f"assets/{name}.webp")

shutil.rmtree(TARGET, ignore_errors=True)
for name, content in files.items():
    path = TARGET / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(content)
(TARGET / "STAND.txt").write_text(f"https://github.com/HonorCodes/a-temple-solver/tree/{COMMIT}\n", encoding="utf-8")
print(f"{len(files)} Dateien, Stand {COMMIT[:7]}")
