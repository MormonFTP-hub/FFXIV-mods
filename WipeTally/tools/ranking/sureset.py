"""The bars for "one of these" (WipeTally/SureSet.cs): how far down the shown percentages one has to go so that the right person is in
it 8, 9 or 19 out of 20 times. Set on all judged wipes, checked by setting it on half of the groups and trying the other half.
    python sureset.py <facts=labels> [...]"""
import hashlib, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import train

KNOWN = (887, 1238, 1122, 777)
rows, seen = [], set()
for pair in (a for a in sys.argv[1:] if "=" in a):
    facts, labels = pair.split("=", 1); names, wipes = train.load(facts, labels)
    index = {l.split("|")[1][:23] for f in os.listdir(labels) if f.startswith("index_") for l in open(os.path.join(labels, f), encoding="utf-8-sig")}
    for w in wipes:
        lab = train.label(w)
        if not lab or not lab[2] - {"nobody"} or w["start"] in seen or (not w["judged"] and w["start"][:23] not in index and not facts.endswith("facts.jsonl")): continue
        seen.add(w["start"]); shown = [(o["who"], o["percent"]) for o in w["order"] if o["who"] != "nobody"]
        total = sum(p for _, p in shown) or 1; before = 0; score = 2.0; place = 99
        for k, (who, p) in enumerate(shown):
            if who in lab[2]: score, place = before / total, k + 1; break
            before += p
        mine = w["territory"] in KNOWN and w["start"] >= "2026-12-18" and facts.endswith("facts.jsonl")
        party = "|".join(sorted(w["facts"]))
        rows.append((score, [p / total for _, p in shown], mine, hashlib.md5(((w["start"][:10] if mine else "") + party).encode()).hexdigest(), [bool(who in lab[2]) for who, _ in shown]))
score = np.array([r[0] for r in rows]); mine = np.array([r[2] for r in rows]); group = np.array([r[3] for r in rows]); G = sorted(set(group))
bar = lambda s, rate: np.sort(s)[min(len(s) - 1, int(np.ceil((len(s) + 1) * rate)) - 1)]
def chosen(shares, q):
    total, n = 0, 0
    for p in shares:
        if n and total > q + 1e-9: break
        total += p; n += 1
    return n
print(len(rows), "wipes; right person not among those shown:", int((score > 1).sum()))
for title, which in (("fights you have played", mine), ("others", ~mine)):
    for rate in (0.8, 0.9, 0.95):
        hits, sizes = [], []
        for r in range(40):
            o = np.random.default_rng(r).permutation(len(G)); half = {G[g] for g in o[:len(G) // 2]}; cal = np.array([g in half for g in group])
            for a, b in ((cal, ~cal), (~cal, cal)):
                q = bar(score[a & which], rate)
                for i in np.where(b & which)[0]:
                    n = chosen(rows[i][1], q) if q <= 1 else 8
                    hits.append(q > 1 or any(rows[i][4][:n])); sizes.append(n)
        q = bar(score[which], rate)
        print(f"{title} ({int(which.sum())}), {rate:.0%}: bar {q:.3f}; tried on the other half: held {np.mean(hits):.1%}, {np.mean(sizes):.1f} names, one name in {np.mean(np.array(sizes) == 1):.0%}")
    q = bar(score[which], 0.9 if title.startswith("fights") else 0.8); by = {}
    for i in np.where(which)[0]:
        n = chosen(rows[i][1], q); by.setdefault(n, []).append(any(rows[i][4][:n]))
    if title.startswith("fights"):
        ones = [i for i in np.where(which)[0] if chosen(rows[i][1], q) == 1]; two = [any(rows[i][4][:2]) for i in ones]
        every = [any(rows[i][4][:max(2, chosen(rows[i][1], q))]) for i in np.where(which)[0]]; size = [max(2, chosen(rows[i][1], q)) for i in np.where(which)[0]]
        print(f"   never fewer than two names: those that had one {sum(two)} of {len(two)} ({100 * np.mean(two):.0f}%), all {100 * np.mean(every):.1f}%, {np.mean(size):.1f} names")
    print("   by how many names it shows:", {n: f"{sum(v)} of {len(v)} ({100 * np.mean(v):.0f}%)" for n, v in sorted(by.items())})
