"""Trains on every judged wipe at once and says honestly what it is worth: always tested on evenings (own logs) or groups it never saw.

    python train_all.py <facts.jsonl>=<labels folder> [more pairs...] [--rounds 5]

Two things are learned: who it was (a small network over the facts of each person, against the plain rules), and when the first
name can be trusted (the share of wipes it may speak about at a given rate of being right).
"""
import hashlib, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np, torch
import train

torch.set_num_threads(4)
CAUSES = ["AvoidableHit", "MarkerOverlap", "FailedMechanic", "StackShort", "LowHp", "LowMitigation", "FellOrWall", "CarriedDebuff", "TankSwap", "TankBuster", "LostAggro", "AddLeftAlive", "NotCleansed", "KnockOn", "Enrage", "DebuffRanOut"]


def gather(pairs):
    """Each judged wipe once: facts per person (with "nobody"), the share each reader gave, who counts as right, and its group."""
    out, seen = [], set()
    for pair in pairs:
        facts, labels = pair.split("=", 1)
        names, wipes = train.load(facts, labels)
        own = {l.split("|")[1][:23] for f in os.listdir(labels) if f.startswith("index_") for l in open(os.path.join(labels, f), encoding="utf-8-sig")}
        for w in wipes:
            lab = train.label(w)
            if not lab or not lab[2] - {"nobody"} or w["start"] in seen or (not w["judged"] and "labels_" in os.path.basename(labels) and w["start"][:23] not in own):
                continue
            seen.add(w["start"])
            people = list(w["facts"])
            x = np.array([w["facts"][p] for p in people], np.float32)
            shares, trust, right, kind = lab
            y = np.array([shares.get(p, 0) for p in people], np.float32)
            if y.sum() <= 0:
                continue
            party = "|".join(sorted(people))
            out.append(dict(start=w["start"], people=people, x=x, y=y / y.sum(), trust=min(trust, 1.0), right=right, cause=w["cause"], certain=bool(w.get("certain")), zone=w["territory"], kind=kind,
                            # the same party on the same evening is one group: it is never on both sides of a test
                            group=hashlib.md5((w["start"][:10] + party).encode()).hexdigest() if "own" in facts or facts.endswith("facts.jsonl") else hashlib.md5(party.encode()).hexdigest()))
    return names, out


class Net(torch.nn.Module):
    """Scores each person from their facts, those of the whole party around them, and the cause; starts from the plain rules."""
    def __init__(self, n, hidden=24, drop=0.4):
        super().__init__()
        self.body = torch.nn.Sequential(torch.nn.Linear(n * 2 + len(CAUSES), hidden), torch.nn.GELU(), torch.nn.Dropout(drop), torch.nn.Linear(hidden, 1))
        torch.nn.init.zeros_(self.body[-1].weight); torch.nn.init.zeros_(self.body[-1].bias)
        self.scale = torch.nn.Parameter(torch.tensor(1.0))

    def forward(self, x, cause, base):
        party = x.mean(0, keepdim=True).expand_as(x)
        return base * self.scale + self.body(torch.cat([x, party, cause.expand(len(x), -1)], 1)).squeeze(1)


def tensors(w, mean, std, ls):
    x = torch.tensor((w["x"] - mean) / std)
    c = torch.zeros(1, len(CAUSES))
    if w["cause"] in CAUSES:
        c[0, CAUSES.index(w["cause"])] = 1
    return x, c, torch.tensor(w["x"][:, ls]), torch.tensor(w["y"]), w["trust"]


def fit(data, names, seed, epochs=60):
    torch.manual_seed(seed)
    allx = np.concatenate([w["x"] for w in data]); mean, std = allx.mean(0), allx.std(0) + 1e-3
    ls = names.index("logshare")
    t = [tensors(w, mean, std, ls) for w in data]
    net = Net(len(names)); opt = torch.optim.AdamW(net.parameters(), lr=2e-3, weight_decay=0.08)
    rng = np.random.default_rng(seed)
    for _ in range(epochs):
        net.train()
        for batch in np.array_split(rng.permutation(len(t)), max(1, len(t) // 16)):
            loss = 0
            for i in batch:
                x, c, b, y, trust = t[i]
                loss = loss - trust * (y * torch.log_softmax(net(x, c, b), 0)).sum()
            opt.zero_grad(); (loss / len(batch)).backward(); opt.step()
    net.eval()
    return net, mean, std, ls


def rate(rows):
    return f"{100 * np.mean(rows):.1f}%" if len(rows) else "-"


if __name__ == "__main__":
    pairs = [a for a in sys.argv[1:] if "=" in a]
    names, data = gather(pairs)
    share = names.index("share")
    groups = sorted({w["group"] for w in data})
    print(f"{len(data)} judged wipes from {len(groups)} groups and evenings")
    first = lambda w, s: max((p for p in w["people"] if p != "nobody"), key=lambda p: s[w["people"].index(p)])
    rules = [first(w, w["x"][:, share]) in w["right"] for w in data]
    rounds = int(sys.argv[sys.argv.index("--rounds") + 1]) if "--rounds" in sys.argv else 3
    chance = np.zeros((len(data), 12)); hits = []
    preds = [np.zeros(len(w["people"])) for w in data]
    for r in range(rounds):
        order = np.random.default_rng(100 + r).permutation(len(groups)); fold = {groups[g]: i % 6 for i, g in enumerate(order)}
        got = np.zeros(len(data), bool)
        for k in range(6):
            learn = [w for w in data if fold[w["group"]] != k]
            net, mean, std, ls = fit(learn, names, 1000 * r + k)
            for i, w in enumerate(data):
                if fold[w["group"]] == k:
                    with torch.no_grad():
                        x, c, b, _, _ = tensors(w, mean, std, ls)
                        p = torch.softmax(net(x, c, b), 0).numpy()
                    preds[i] += p / rounds; got[i] = first(w, p) in w["right"]
        hits.append(got.mean()); print(f"  round {r + 1}: trained model {100 * got.mean():.1f}%, rules {rate(rules)}", flush=True)
    model = [first(w, p) in w["right"] for w, p in zip(data, preds)]
    print(f"right first, unseen groups: rules {rate(rules)}, trained model {rate(model)}; model fixes {sum(m and not r for m, r in zip(model, rules))}, breaks {sum(r and not m for m, r in zip(model, rules))}")
    np.savez(os.path.join(os.path.dirname(pairs[0].split("=", 1)[0]) or ".", "trained_all.npz"), model=np.array(model), rules=np.array(rules), preds=np.array([p.max() for p in preds]))
    import pickle
    pickle.dump((names, data, preds, rules, model), open(os.path.join(os.path.dirname(pairs[0].split("=", 1)[0]) or ".", "trained_all.pkl"), "wb"))
