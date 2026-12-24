"""When can the first name be trusted? Learns the chance that the rules' first name is right, tested on evenings and groups never seen,
and shows how many wipes could be spoken about at which rate of being right.   python trust.py <trained_all.pkl>"""
import pickle, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from train_all import CAUSES  # noqa: F401  (the pickle needs the module)

names, data, preds, rules, model = pickle.load(open(sys.argv[1], "rb"))
ix = {n: i for i, n in enumerate(names)}


def describe(w, p):
    order = sorted((q for q in range(len(w["people"])) if w["people"][q] != "nobody"), key=lambda q: -w["x"][q, ix["share"]])
    a, b = w["x"][order[0]], w["x"][order[1]]
    none = w["x"][w["people"].index("nobody"), ix["share"]]
    f = [a[ix["share"]], a[ix["share"]] - b[ix["share"]], none, a[ix["share"]] ** 2, a[ix["firstdeath"]], a[ix["victim"]], a[ix["off"]], b[ix["off"]], a[ix["died"]], a[ix["avoided"]], a[ix["damagedown"]],
         p[order[0]], p[order[0]] - np.partition(p, -2)[-2] if len(p) > 1 else 0, float(np.argmax(p) == order[0]), float(w["certain"])]
    return np.array(f + [float(w["cause"] == c) for c in CAUSES[:9]], float)


X = np.array([describe(w, p) for w, p in zip(data, preds)]); y = np.array(rules, float)
clear = np.array([w["kind"] in ("both sure", "both agree", "answer") or w["trust"] >= 0.99 for w in data])
groups = np.array([w["group"] for w in data]); names_g = sorted(set(groups))


def logistic(X, y, l2=3.0, steps=1500):
    m, s = X.mean(0), X.std(0) + 1e-6; Z = np.c_[(X - m) / s, np.ones(len(X))]; w = np.zeros(Z.shape[1])
    for _ in range(steps):
        q = 1 / (1 + np.exp(-Z @ w)); g = Z.T @ (q - y) / len(y) + l2 / len(y) * np.r_[w[:-1], 0]; w -= 0.5 * g
    return lambda V: 1 / (1 + np.exp(-np.c_[(V - m) / s, np.ones(len(V))] @ w))


score = np.zeros(len(y)); R = 10
for r in range(R):
    o = np.random.default_rng(r).permutation(len(names_g)); fold = {names_g[g]: i % 8 for i, g in enumerate(o)}; f = np.array([fold[g] for g in groups])
    for k in range(8):
        score[f == k] += logistic(X[f != k], y[f != k])(X[f == k]) / R


def curve(what, s, mask):
    o = np.argsort(-s[mask]); ok = y[mask][o]; n = len(ok); print(f"\n{what} ({n} wipes, {100 * ok.mean():.0f}% right in all)")
    for share in (0.05, 0.1, 0.15, 0.2, 0.25, 0.3, 0.4, 0.5):
        k = int(n * share); print(f"  surest {share:4.0%} = {k:3} wipes: right {int(ok[:k].sum())} ({100 * ok[:k].mean():.0f}%)")
    miss = np.where(ok == 0)[0]; print(f"  before the first miss: {miss[0]} wipes; before the third: {miss[2]}")


every = np.ones(len(y), bool)
curve("trained trust", score, every); curve("trained trust, only where the judges were clear", score, clear)
curve("just the rules' share", X[:, 0], every)
c = X[:, 14] > 0; print(f"\n'Almost certain' as it is: {int(y[c].sum())} of {int(c.sum())} ({c.mean():.0%} of wipes); where the judges were clear {int(y[c & clear].sum())} of {int((c & clear).sum())}")
both = c & (score >= np.quantile(score, 0.7)); print(f"'Almost certain' and trusted: {int(y[both].sum())} of {int(both.sum())}")
