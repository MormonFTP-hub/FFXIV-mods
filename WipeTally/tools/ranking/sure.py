"""Looks for when the first pick can be called certain: sure.py <facts.jsonl> <labels>. Uses chances of wipes left out of the learning."""
import collections, hashlib, itertools, sys
import numpy as np, train

names, wipes = train.load(sys.argv[1], sys.argv[2])
known = [w for w in wipes if train.label(w) and not w["apart"]]
STRENGTH = 16
rows = []
for fold in range(8):
    test = [w for w in known if int(hashlib.md5(w["start"].encode()).hexdigest(), 16) % 8 == fold]
    weights = train.fit([w for w in known if w not in test], names, STRENGTH)
    for w in test:
        shares, trust, right, kind = train.label(w)
        if kind == "they differ":
            continue
        rules = {p: f[0] for p, f in w["facts"].items()}
        learned = train.chances(w, weights, names)
        a, b = max(rules, key=rules.get), max(learned, key=learned.get)
        order = sorted(rules.values(), reverse=True)
        rows.append(dict(cause=w["cause"], same=a == b, person=a != "nobody", share=rules[a], learned=learned[a], lead=order[0] - order[1], right=a in right, kind=kind, start=w["start"], text=w["text"]))
print(len(rows), "wipes")
for share, learned, lead in itertools.product((0.45, 0.5, 0.55, 0.6), (0.0, 0.5, 0.6, 0.7), (0.0, 0.3, 0.4)):
    r = [x for x in rows if x["person"] and x["same"] and x["share"] >= share and x["learned"] >= learned and x["lead"] >= lead]
    if len(r) >= 15:
        print(f"share {share:.2f} learned {learned:.1f} lead {lead:.1f}: {len(r):>3} wipes ({len(r) / len(rows):.0%})  right {np.mean([x['right'] for x in r]):.0%}   wrong: {collections.Counter(x['cause'] for x in r if not x['right'])}")
print()
by = collections.defaultdict(list)
for x in rows:
    if x["person"] and x["share"] >= 0.45:
        by[x["cause"]].append(x["right"])
for c, r in sorted(by.items(), key=lambda x: -len(x[1])):
    print(f"{c:<16}{len(r):>4} with 45%+   right {np.mean(r):.0%}")
