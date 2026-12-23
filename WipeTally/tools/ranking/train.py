"""Learns how much each fact about a person counts (WipeTally/Data/ranking.json) from wipes with a known answer.

    python train.py <facts.jsonl> <labels folder> [--write ranking.json] [--final]

The labels folder holds pairs index_<n>.txt (written by `replay evidence`) and verdicts for it, v_<n>_<reader>.json, from people or
models who judged the wipes without seeing the plugin's answer. Wipes somebody owned up to are in facts.jsonl itself.

Wipes from the last sample are split by a fixed rule: 4 in 10 are kept apart and only looked at with --final.
A wipe judged twice counts by how far both agree. Everything reported is on wipes left out of the learning (by evening).
"""
import glob, hashlib, json, os, re, sys
import numpy as np

SURE = {"high": 1.0, "medium": 0.6, "low": 0.25}


def load(facts_file, labels):
    with open(facts_file, encoding="utf-8") as f:
        names = json.loads(f.readline())["names"]
        wipes = [json.loads(line) for line in f]
    by_start = {w["start"][:23]: w for w in wipes}
    for w in wipes:
        w["judged"], w["apart"] = [], False
    last = max((re.search(r"index_(\w+)", p).group(1) for p in glob.glob(os.path.join(labels, "index_*.txt"))), default="")
    for index in sorted(glob.glob(os.path.join(labels, "index_*.txt"))):
        sample = re.search(r"index_(\w+)", index).group(1)
        which = {}
        for line in open(index, encoding="utf-8-sig"):
            tag, start, _ = line.strip().split("|")
            which[int(tag[4:])] = start[:23]
        for path in sorted(glob.glob(os.path.join(labels, f"v_{sample}_*.json"))):
            for v in json.load(open(path, encoding="utf-8")):
                w = by_start.get(which.get(v["wipe"], ""))
                if w is None:
                    continue
                w["judged"].append(({c["who"]: c["share"] for c in v["culprits"]}, SURE[v["sure"]], v["sure"]))
                w.setdefault("why", []).append(f"{v['sure']} at {v['at']}: {v['why']}")
                if sample == last and not w["answer"]:
                    w["apart"] = int(hashlib.sha256(w["start"].encode()).hexdigest(), 16) % 10 < 4
    return names, wipes


def label(w):
    """Shares of the blame as somebody else saw it, how much to trust them, and who counts as right."""
    if w["answer"]:
        return {a: 1 / len(w["answer"]) for a in w["answer"]}, 1.5, set(w["answer"]), "answer"
    if not w["judged"]:
        return None
    mean = {}
    for shares, trust, _ in w["judged"]:
        for who, s in shares.items():
            mean[who] = mean.get(who, 0) + s * trust
    total = sum(mean.values())
    mean = {k: v / total for k, v in mean.items()}
    top = max(mean.values())
    firsts = [max(s, key=s.get) for s, _, _ in w["judged"]]
    agree = len(set(firsts)) == 1
    trust = np.mean([t for _, t, _ in w["judged"]]) * (1 if agree or len(firsts) == 1 else 0.5)
    kind = "both agree" if agree and len(firsts) > 1 else "one judge" if len(firsts) == 1 else "they differ"
    if agree and all(s == "high" for _, _, s in w["judged"]) and len(firsts) > 1:
        kind = "both sure"
    return mean, trust, {k for k, v in mean.items() if v >= top * 0.85}, kind


def table(w, names):
    people = list(w["facts"])
    return people, np.array([w["facts"][p] for p in people], float)


def fit(wipes, names, strength, keep=None):
    """Softmax over the people of a wipe, with a pull towards the plain rules (share only)."""
    n = len(names)
    prior = np.zeros(n)
    prior[names.index("logshare")] = 1.0
    w = prior.copy()
    data = []
    for x in wipes:
        shares, trust, _, _ = label(x)
        people, X = table(x, names)
        y = np.array([shares.get(p, 0) for p in people])
        if y.sum() > 0:
            data.append((X, y / y.sum(), trust))
    mask = np.ones(n) if keep is None else np.array([1.0 if k in keep else 0.0 for k in names])
    m = v = np.zeros(n)
    for step in range(1, 900):
        g = strength * (w - prior)
        for X, y, t in data:
            s = X @ w
            p = np.exp(s - s.max()); p /= p.sum()
            g += t * (X.T @ (p - y))
        g *= mask
        m, v = 0.9 * m + 0.1 * g, 0.999 * v + 0.001 * g * g
        w = w - 0.03 * (m / (1 - 0.9 ** step)) / (np.sqrt(v / (1 - 0.999 ** step)) + 1e-8)
    return w


def chances(x, w, names):
    people, X = table(x, names)
    s = X @ w
    p = np.exp(s - s.max()); p /= p.sum()
    return dict(zip(people, p))


def rate(rows, what):
    """rows: (chances, right set, kind)"""
    rows = [r for r in rows if r[1] - {"nobody"}]
    if not rows:
        return f"{what}: none"
    def hits(k, row):
        named = [p for p in sorted(row[0], key=row[0].get, reverse=True) if p != "nobody"][:k]
        return any(p in row[1] for p in named)
    return f"{what:<34}{len(rows):>4}   first {100 * np.mean([hits(1, r) for r in rows]):3.0f}%   first two {100 * np.mean([hits(2, r) for r in rows]):3.0f}%   first three {100 * np.mean([hits(3, r) for r in rows]):3.0f}%"


def report(rows, plain, title):
    print(f"\n{title}")
    print("  " + rate(plain, "rules alone"))
    print("  " + rate(rows, "with the learned step"))
    for kind in ("answer", "both sure", "both agree", "one judge", "they differ"):
        some = [r for r in rows if r[2] == kind]
        if some:
            print("    " + rate([p for p in plain if p[2] == kind], f"{kind}, rules"))
            print("    " + rate(some, f"{kind}, learned"))


def certain(rows):
    """From which chance on the first pick is nearly always right."""
    print("\n  when it is this sure of a person:")
    for level in (0.4, 0.5, 0.6, 0.7, 0.75, 0.8, 0.85, 0.9, 0.95):
        some = []
        for c, right, kind in rows:
            best = max(c, key=c.get)
            if best != "nobody" and c[best] >= level and kind != "they differ":
                some.append(best in right)
        if some:
            print(f"    {level:.0%}+   {len(some):>3} wipes   right {100 * np.mean(some):3.0f}%")


def misses(wipes, names):
    """Where the rules name somebody else than the judges or the person who owned up; never the wipes kept apart."""
    i = names.index("share")
    for w in sorted(wipes, key=lambda w: (w["cause"], w["attack"])):
        if w["apart"] or not label(w):
            continue
        shares, _, right, kind = label(w)
        order = sorted(((p, f[i]) for p, f in w["facts"].items()), key=lambda x: -x[1])
        named = [p for p, _ in order if p != "nobody"]
        if not right - {"nobody"} or named[0] in right or kind == "they differ":
            continue
        print(f"\n{w['start'][5:16]} {w['zone'][4:20]} [{kind}] right: {' '.join(right)} | said {w['cause']}: {w['text']} -> {', '.join(f'{p} {v:.0%}' for p, v in order[:4])}")
        for why in w.get("why", []):
            print("     " + why)


if __name__ == "__main__":
    names, wipes = load(sys.argv[1], sys.argv[2])
    if "--misses" in sys.argv:
        misses(wipes, names)
        sys.exit()
    known = [w for w in wipes if label(w)]
    open_ = [w for w in known if not w["apart"]]
    apart = [w for w in known if w["apart"]]
    print(f"{len(known)} wipes with an answer: {sum(bool(w['answer']) for w in known)} owned up or picked, the rest judged; {len(apart)} kept apart")
    evening = lambda w: w["start"][:10]
    def plain(w):
        i = names.index("share")
        return {p: f[i] for p, f in w["facts"].items()}
    base = [(plain(w), label(w)[2], label(w)[3]) for w in open_]
    best = None
    for strength in (0.5, 1, 2, 4, 8, 16, 32):
        rows, loss = [], 0
        for fold in range(8):
            test = [w for i, w in enumerate(open_) if int(hashlib.md5(w["start"].encode()).hexdigest(), 16) % 8 == fold]
            learn = [w for w in open_ if w not in test]
            weights = fit(learn, names, strength)
            for w in test:
                c = chances(w, weights, names)
                shares, trust, right, kind = label(w)
                loss -= trust * sum(s * np.log(max(c.get(p, 1e-9), 1e-9)) for p, s in shares.items())
                rows.append((c, right, kind))
        print(f"strength {strength:>4}: loss {loss:7.1f}   " + rate(rows, "left out"))
        if best is None or loss < best[0]:
            best = (loss, strength, rows)
    _, strength, rows = best
    if "--strength" in sys.argv:
        strength = float(sys.argv[sys.argv.index("--strength") + 1])
    report(rows, base, f"left out of the learning, strength {strength}")
    certain(rows)
    weights = fit(open_, names, strength)
    print("\nweights: " + ", ".join(f"{n} {w:+.2f}" for n, w in sorted(zip(names, weights), key=lambda x: -abs(x[1])) if abs(w) > 0.05))
    if "--final" in sys.argv:
        rows = [(chances(w, weights, names), label(w)[2], label(w)[3]) for w in apart]
        report(rows, [(plain(w), label(w)[2], label(w)[3]) for w in apart], "KEPT APART")
        certain(rows)
    if "--write" in sys.argv:
        out = sys.argv[sys.argv.index("--write") + 1]
        with open(out, "w", encoding="utf-8", newline="\n") as f:
            json.dump({"weights": {n: round(float(w), 4) for n, w in zip(names, weights)}, "sure": 0.55}, f, indent=1)
        print("written:", out)
