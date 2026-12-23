"""Joins fights/*.json into the plugin's strategies.json. Refuses when check.py finds something wrong."""
import glob, json, os, sys
from check import HERE, action_names, check

names, out, bad = action_names(), {}, 0
for path in sorted(glob.glob(os.path.join(HERE, "fights", "*.json"))):
    wrong, d = check(path, names)
    for w in wrong:
        print(os.path.basename(path), w)
    bad += len(wrong)
    if d["territory"] in out:
        sys.exit(f"territory {d['territory']} twice")
    # Sources are listed in NOTICE.txt; the plugin does not need them.
    out[d["territory"]] = {k: v for k, v in d.items() if k not in ("territory", "sources")}
if bad:
    sys.exit(f"{bad} wrong, nothing written")
target = os.path.join(HERE, "..", "..", "WipeTally", "Data", "strategies.json")
with open(target, "w", encoding="utf-8", newline="\n") as f:
    json.dump(out, f, ensure_ascii=False, separators=(",", ":"))
print(f"{len(out)} fights, {sum(len(f['attacks']) for f in out.values())} attacks, {sum(len(f.get('plan', [])) for f in out.values())} planned hits, {os.path.getsize(target):,} bytes")
