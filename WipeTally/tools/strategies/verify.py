"""Holds the strategy files against what real pulls that went well look like (WipeTally/Data/fights.json, or another file made by
`replay learn`). Says where a rule and the pulls disagree."""
import json, os, sys, glob
HERE = os.path.dirname(os.path.abspath(__file__))
learned = json.load(open(sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "..", "..", "WipeTally", "Data", "fights.json"), encoding="utf-8"))
ROLES = {"tank": ["Tank"], "healer": ["Healer"], "support": ["Tank", "Healer"], "dps": ["Melee", "Ranged", "Caster"], "melee": ["Melee"], "ranged": ["Ranged", "Caster"]}
good = bad = unseen = 0
for path in sorted(glob.glob(os.path.join(HERE, "fights", "*.json"))):
    d = json.load(open(path, encoding="utf-8"))
    facts = learned["Fights"].get(str(d["territory"]))
    moments = learned["Moments"].get(str(d["territory"]), {})
    if not facts:
        continue
    for i, a in d["attacks"].items():
        f = facts.get(str(int(i, 16)))
        say = []
        if not f or f["Clean"] < 4:
            unseen += 1
            continue
        per = f["PerHit"]
        n = sum(per)
        if a.get("share") and n >= 4:
            fits = sum(per[a["share"]:]) / n
            if fits < 0.85:
                say.append(f"share {a['share']}, but good pulls had {[(k, c) for k, c in enumerate(per) if c]}")
        if a.get("for") == "tank" and not a.get("share") and f["Hits"] >= 6 and f["OnTanks"] / f["Hits"] < 0.85:
            say.append(f"for tanks, but {f['OnTanks']} of {f['Hits']} hits were on tanks")
        if a.get("for") == "nobody" and f["Clean"] >= 6:
            say.append(f"for nobody, but it hit people in {f['Clean']} good pulls")
        for role in ("healer", "dps", "melee", "ranged", "support"):
            if a.get("for") == role:
                hit = {k[2:]: v for m, x in moments.items() if m.startswith(i + "#") for k, v in x["Hit"].items() if k.startswith("r:")}
                total = sum(hit.values())
                if total >= 6 and sum(hit.get(r, 0) for r in ROLES[role]) / total < (0.6 if a.get("share", 0) > 1 else 0.85):
                    say.append(f"for {role}, but good pulls had {hit}")
        if a.get("means") and f["Clean"] >= 6 and f["Damage"] and sorted(f["Damage"])[len(f["Damage"]) // 2] > 60:
            say.append(f"means something went wrong, but it came in {f['Clean']} good pulls with {sorted(f['Damage'])[len(f['Damage']) // 2]}% damage")
        for nth, mark in enumerate(a.get("marked", []), 1):
            m = moments.get(f"{i}#{nth}")
            if m and m["Clean"] >= 5 and mark not in ("none", "own"):
                rate = m["Hit"].get("m:" + mark, 0) / m["Clean"]
                if rate < 0.8:
                    say.append(f"time {nth} is for mark {mark}, but it hit that one in {rate:.0%} of good pulls")
        good += not say
        bad += bool(say)
        for s in say:
            print(f"{d['fight'][:28]:<30}{i:>6} {a['name']}: {s}")
print(f"{good} rules fit the pulls, {bad} do not, {unseen} attacks not seen often enough")
