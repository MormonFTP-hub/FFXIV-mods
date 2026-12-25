"""Checks one strategy file, or all of them: shape, words used, and that every attack number exists with that name."""
import glob, json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROLES = {"", "nobody", "tank", "healer", "support", "dps", "melee", "ranged"}
MOVES = {"", "tank", "healer", "support", "dps"}
BLAME = {"tank", "healer", "dps", "melee", "ranged", "hit", "aimed", "missing", "near", "nobody"}
PRESS = {"Reprisal", "Feint", "Addle", "Tank party", "Ranged party", "Healer", "Tank invulnerability", "Tank cooldown"}


def action_names():
    """Action number -> English name, written by `tools/replay names`."""
    with open(os.path.join(HERE, "names.json"), encoding="utf-8") as f:
        return json.load(f)


def check(path, names):
    wrong = []
    with open(path, encoding="utf-8") as f:
        d = json.load(f)
    for key in ("territory", "fight", "sources", "attacks"):
        if key not in d:
            wrong.append(f"{key} is missing")
    if not isinstance(d.get("territory"), int):
        wrong.append("territory must be a number")

    def ident(i, where):
        if not re.fullmatch(r"[1-9A-F][0-9A-F]*", i):
            wrong.append(f"{where}: {i} is not a hex number in capitals")
        elif i not in names:
            wrong.append(f"{where}: no action {i} in the game")
        else:
            return names[i]
        return ""

    def blame(b, where):
        for k in b:
            if k not in BLAME and not re.fullmatch(r"mark:[0-9A-F]+", k):
                wrong.append(f"{where}: blame {k}?")
        if b and abs(sum(b.values()) - 1) > 0.01:
            wrong.append(f"{where}: blame adds up to {sum(b.values()):.2f}")

    for i, a in d.get("attacks", {}).items():
        real = ident(i, "attacks")
        # The names of the newest fights only come with the fight itself; the game's files hold a placeholder.
        if real and not real.startswith("_rsv_") and a.get("name", "").lower() != real.lower():
            wrong.append(f"{i}: the game calls it {real!r}, not {a.get('name')!r}")
        if a.get("name", "").startswith("_rsv_"):
            wrong.append(f"{i}: write the real name, not the placeholder")
        extra = set(a) - {"name", "for", "share", "moves", "means", "blame", "say", "without", "carrier", "marked", "kind", "turns", "twice", "turn", "after", "outer", "ring", "nearest", "below"}
        if extra:
            wrong.append(f"{i}: unknown {extra}")
        if a.get("for", "") not in ROLES:
            wrong.append(f"{i}: for {a['for']!r}?")
        if a.get("moves", "") not in MOVES:
            wrong.append(f"{i}: moves {a['moves']!r}?")
        if not 0 <= a.get("share", 0) <= 8:
            wrong.append(f"{i}: share {a['share']}?")
        if bool(a.get("means")) != bool(a.get("blame")):
            wrong.append(f"{i}: means and blame belong together")
        blame(a.get("blame", {}), i)
        if not 0 <= a.get("below", 0) <= 100:
            wrong.append(f"{i}: below {a['below']}?")
        if len(a.get("say", "")) > 90:
            wrong.append(f"{i}: say is {len(a['say'])} characters")
        if not (a.get("for") or a.get("share") or a.get("moves") or a.get("means") or a.get("say") or a.get("marked") or a.get("kind") or a.get("twice")):
            wrong.append(f"{i}: says nothing")
    for e in d.get("enraged", []):
        if not e.get("source") or not e.get("means"):
            wrong.append("enraged: source and means are needed")
        blame(e.get("blame", {}), f"enraged {e.get('source')}")
    for c in d.get("carried", []):
        ident(c.get("attack", ""), "carried")
        if not re.fullmatch(r"[1-9A-F][0-9A-F]*", c.get("effect", "")):
            wrong.append("carried: effect must be a hex number in capitals")
    for p in d.get("pairs", []):
        ident(p.get("attack", ""), "pairs")
        if not p.get("effect") or p.get("want", "far") not in {"far", "near"}:
            wrong.append("pairs: effect is needed, want is far or near")
        if not 0 <= p.get("min", 0) <= 50 or p.get("max", 0) and p["max"] <= p.get("min", 0):
            wrong.append("pairs: min and max?")
        if bool(p.get("like")) != bool(p.get("spot")):
            wrong.append("pairs: like and spot belong together")
    for r in d.get("rings", []):
        ident(r.get("attack", ""), "rings")
        if not r.get("effect"):
            wrong.append("rings: effect is needed")
    for r in d.get("rows", []):
        for i in r.get("attacks", []):
            ident(i, "rows")
        if not r.get("effect") or not r.get("within"):
            wrong.append("rows: effect and within are needed")
    for t in d.get("inTurn", []):
        for i in [t.get("attack", ""), *t.get("also", [])]:
            ident(i, "inTurn")
        if not t.get("order") or not t.get("what"):
            wrong.append("inTurn: order and what are needed")
    for t in d.get("trails", []):
        for i in (t.get("attack", ""), t.get("failed", "")):
            ident(i, "trails")
    for t in d.get("teams", []):
        for i in (t.get("attack", ""), t.get("failed", "")):
            ident(i, "teams")
        if not re.fullmatch(r"[AB]{2,}", t.get("order", "")) or not t.get("what"):
            wrong.append("teams: order is made of A and B, and what is needed")
    for c in d.get("cones", []):
        for i in [c.get("attack", ""), c.get("tower", ""), *c.get("others", [])]:
            ident(i, "cones")
        if c.get("odd", "") not in {"", "left", "right"} or not set(c.get("baitOdd", []) + c.get("baitEven", [])) <= ROLES - {"", "nobody"}:
            wrong.append("cones: odd is left or right, the baits are roles")
    for p in d.get("plan", []):
        for i in p.get("ids", []):
            ident(i, f"plan {p.get('name')}")
        if not p.get("ids"):
            wrong.append(f"plan {p.get('name')}: no ids")
        for k, n in p.get("press", {}).items():
            if k not in PRESS or not isinstance(n, int) or not 1 <= n <= 4:
                wrong.append(f"plan {p.get('name')}: press {k}: {n}?")
    return wrong, d


if __name__ == "__main__":
    names = action_names()
    bad = 0
    for path in sys.argv[1:] or sorted(glob.glob(os.path.join(HERE, "fights", "*.json"))):
        wrong, d = check(path, names)
        bad += len(wrong)
        print(f"{os.path.basename(path)}: {len(d.get('attacks', {}))} attacks, {len(d.get('plan', []))} planned hits, {len(wrong)} wrong")
        for w in wrong:
            print("   " + w)
    sys.exit(1 if bad else 0)
