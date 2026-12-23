"""How often the rules name the right person: score.py <facts.jsonl> <labels folder> [--final] [--causes]. See train.py."""
import collections, sys
import train

names, wipes = train.load(sys.argv[1], sys.argv[2])
known = [w for w in wipes if train.label(w)]
if "--all-open" in sys.argv:
    for w in known:
        w["apart"] = False
some = [w for w in known if w["apart"] == ("--final" in sys.argv)]
# The order the plugin shows (with the learned last step when it was on), or the rules' shares with --rules.
rows = [({p: f[0] for p, f in w["facts"].items()} if "--rules" in sys.argv else {o["who"]: o["percent"] / 100 for o in w["order"]}, train.label(w)[2], train.label(w)[3]) for w in some]
print(train.rate(rows, f"{'KEPT APART' if '--final' in sys.argv else 'open'}, all"))
for kind in ("answer", "both sure", "both agree", "one judge", "they differ"):
    r = [x for x in rows if x[2] == kind]
    if r:
        print("   " + train.rate(r, kind))
if "--zones" in sys.argv:
    for zone in sorted({w["territory"] for w in some}):
        r = [x for w, x in zip(some, rows) if w["territory"] == zone]
        if len(r) > 3:
            print("   " + train.rate(r, next(w["zone"] for w in some if w["territory"] == zone)[:30]))
train.certain(rows)
sure = [(w, r) for w, r in zip(some, rows) if w["certain"] and r[2] != "they differ"]
hits = [max(r[0], key=r[0].get) in r[1] for _, r in sure]
print(f"\n  called certain: {len(sure)} of {len(some)}, right {sum(hits)} ({sum(hits) / max(1, len(hits)):.0%})")
for (w, r), ok in zip(sure, hits):
    if not ok and "--final" not in sys.argv:
        print(f"     wrong: {w['start'][5:16]} [{r[2]}] {w['cause']}: {w['text'][:120]} -> right {' '.join(r[1])}")
if "--causes" in sys.argv:
    c = collections.defaultdict(list)
    for w, (chances, right, kind) in zip(some, rows):
        if kind != "they differ" and right - {"nobody"}:
            c[w["cause"]].append(max((p for p in chances if p != "nobody"), key=chances.get) in right)
    for cause, hits in sorted(c.items(), key=lambda x: -len(x[1])):
        print(f"   {cause:<16}{len(hits):>4}  {sum(hits) / len(hits):.0%}")
