"""Turns cactbot's "oopsyraidsy" lists (attacks that are a mistake to be hit by) into WipeTally/Data/mistakes.json.

usage: python extract.py <cactbot checkout>
cactbot is Apache-2.0 (https://github.com/OverlayPlugin/cactbot); see WipeTally/Data/NOTICE.txt.
Only the plain lists are read; the scripted triggers of some fights are not.
"""
import json
import pathlib
import re
import sys

KINDS = {
    "damageWarn": "avoid", "damageFail": "fail",      # should not be hit at all / only exists when something failed
    "shareWarn": "single", "shareFail": "single",     # meant for one person
    "soloWarn": "stack", "soloFail": "stack",         # meant to be shared
    "gainsEffectWarn": "effect", "gainsEffectFail": "effect",
}

root = pathlib.Path(sys.argv[1])
zones = {m[1]: int(m[2]) for m in re.finditer(r"'(\w+)': (\d+)", (root / "resources/zone_id.ts").read_text(encoding="utf-8"))}
out = {}
files = 0
for path in sorted((root / "ui/oopsyraidsy/data").rglob("*.ts")):
    text = re.sub(r"^\s*//.*$", "", path.read_text(encoding="utf-8"), flags=re.M)
    zone = re.search(r"zoneId:\s*(\[[^\]]*\]|ZoneId\.\w+)", text)
    ids = [zones[z] for z in re.findall(r"ZoneId\.(\w+)", zone[1]) if z in zones] if zone else []
    if not ids:
        continue
    fight = {}
    for block, kind in KINDS.items():
        found = re.search(r"\n  %s: \{(.*?)\n  \}" % block, text, re.S)
        if not found:
            continue
        for hexid in re.findall(r"'([0-9A-Fa-f]{2,5})'\s*,", found[1]):
            fight.setdefault("effects" if kind == "effect" else "actions", {})[str(int(hexid, 16))] = kind
    if fight:
        files += 1
        for z in ids:
            for part, entries in fight.items():
                out.setdefault(str(z), {}).setdefault(part, {}).update(entries)
target = pathlib.Path(__file__).resolve().parents[2] / "WipeTally/Data/mistakes.json"
target.write_text(json.dumps(out, separators=(",", ":"), sort_keys=True), encoding="utf-8")
print(files, "fights,", sum(len(f.get("actions", {})) + len(f.get("effects", {})) for f in out.values()), "entries,", target.stat().st_size, "bytes")
print("ultimates:", {n: sum(map(len, out.get(str(zones[n]), {}).values())) for n in zones if "Ultimate" in n and str(zones[n]) in out or n == "TheOmegaProtocolUltimate"})
