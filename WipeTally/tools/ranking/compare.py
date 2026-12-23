"""An older version on the wipes kept apart: compare.py <facts.jsonl> <labels> (after `replay versus <last index> <old dll> <verdicts...>`)."""
import json, os, sys, tempfile
import train
names, wipes = train.load(sys.argv[1], sys.argv[2])
old = {}
for line in open(os.path.join(tempfile.gettempdir(), "wipetally_versus.jsonl"), encoding="utf-8"):
    r = json.loads(line)
    old[r["start"][:23]] = r["old"]
rows = []
for w in wipes:
    if train.label(w) and w["apart"] and w["start"][:23] in old:
        order = old[w["start"][:23]]
        rows.append(({p: 1 / (1 + i) for i, p in enumerate(order)}, train.label(w)[2], train.label(w)[3]))
print(train.rate(rows, "older version, kept apart"))
first = [({f: 1.0 for f in [min((p for p in w["facts"] if p != "nobody"), key=lambda p: -w["facts"][p][names.index("firstdeath")])]}, train.label(w)[2], "") for w in wipes if train.label(w) and w["apart"]]
print(train.rate(first, "whoever died first"))
