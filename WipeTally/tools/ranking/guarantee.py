"""Three claims that could carry a guarantee, tested on every judged wipe.   python guarantee.py <facts=labels> [...]
1 odd one out: only one person was away from their usual place   2 a set that holds the right person at a chosen rate (split
conformal: the bar is set on other evenings and groups)   3 who has the most over an evening"""
import collections, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from train_all import gather

pairs = [a for a in sys.argv[1:] if "=" in a]
names, data = gather(pairs); ix = {n: i for i, n in enumerate(names)}
col = lambda w, n: dict(zip(w["people"], w["x"][:, ix[n]]))
own = np.array([w["zone"] in (887, 1238, 1122, 777) and w["start"] >= "2026-12-18" for w in data])

print("1. ODD ONE OUT")
for low, high in ((0.05, 0.25), (0.05, 0.5), (0.1, 0.75), (0.1, 1.0)):
    n = ok = agree = agree_ok = 0
    for w in data:
        off = {p: max(col(w, "off")[p], col(w, "offbefore")[p]) for p in w["people"] if p != "nobody"}
        far = [p for p, v in off.items() if v >= high]
        if len(far) == 1 and all(v <= low for p, v in off.items() if p != far[0]):
            n += 1; ok += far[0] in w["right"]
            s = col(w, "share"); top = max(off, key=lambda p: s[p])
            if top == far[0]: agree += 1; agree_ok += top in w["right"]
    print(f"  one person {high * 6:.1f}+ yalms off, the others within {low * 6:.1f}: {ok} of {n} right; and the rules name them too: {agree_ok} of {agree}")

print("2. CLEAR THE INNOCENT")
def need(w):
    """How far down the shares one has to go to reach somebody who was right (as summed share before them)."""
    s = {p: v for p, v in col(w, "share").items() if p != "nobody"}; t = sum(s.values()) or 1
    order = sorted(s, key=s.get, reverse=True); total = 0
    for k, p in enumerate(order):
        if p in w["right"]: return total / t, k + 1
        total += s[p]
    return 1.0, len(order)
score = np.array([need(w)[0] for w in data]); place = np.array([need(w)[1] for w in data])
print("  place of the right person:", {k: int((place == k).sum()) for k in range(1, 9)})
groups = np.array([w["group"] for w in data]); G = sorted(set(groups))
def sets(rate, which):
    hit, size, cleared = [], [], []
    for r in range(20):
        o = np.random.default_rng(r).permutation(len(G)); half = {G[g] for g in o[:len(G) // 2]}; cal = np.array([g in half for g in groups])
        for a, b in ((cal, ~cal), (~cal, cal)):
            c = np.sort(score[a & which]); q = c[min(len(c) - 1, int(np.ceil((len(c) + 1) * rate)) - 1)]
            for i in np.where(b & which)[0]:
                w = data[i]; s = {p: v for p, v in col(w, "share").items() if p != "nobody"}; t = sum(s.values()) or 1; total = 0; chosen = []
                for p in sorted(s, key=s.get, reverse=True):
                    if total / t > q: break
                    chosen.append(p); total += s[p]
                hit.append(bool(set(chosen) & w["right"])); size.append(len(chosen)); cleared.append(len(s) - len(chosen))
    return np.mean(hit), np.mean(size), np.mean(np.array(size) == 1), np.mean(cleared)
for title, which in (("every fight", np.ones(len(data), bool)), ("your own fights", own)):
    for rate in (0.8, 0.9, 0.95, 0.99):
        h, z, one, c = sets(rate, which); print(f"  {title}, aimed at {rate:.0%}: held {h:.1%}; {z:.1f} names on average, {c:.1f} people cleared, a single name in {one:.0%}")

print("3. ADD UP THE NIGHT")
nights = collections.defaultdict(list)
for w, o in zip(data, own):
    if o: nights[w["start"][:10] + str(w["zone"])].append(w)
for k, ws in sorted(nights.items()):
    if len(ws) < 10: continue
    truth, said, soft = collections.Counter(), collections.Counter(), collections.Counter()
    for w in ws:
        for p in w["right"] - {"nobody"}: truth[p] += 1 / len(w["right"])
        s = {p: v for p, v in col(w, "share").items() if p != "nobody"}; said[max(s, key=s.get)] += 1
        for p, v in s.items(): soft[p] += v
    print(f"  {k[:10]} {len(ws):3} wipes: most by the judges {truth.most_common(3)}, by the plugin {said.most_common(3)}, same person first: {truth.most_common(1)[0][0] == said.most_common(1)[0][0]}")
