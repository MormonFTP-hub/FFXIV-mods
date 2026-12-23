"""Turns the boss modules of BossMod Reborn into WipeTally/Data/attacks.json: what each enemy attack is for.

usage: python -I bossmod.py <BossmodReborn checkout> <out.json>

Reads only attack numbers and what the module says about them (its component, and the note next to the number).
Output: {"<number>": "<kind>"}. Kinds:
  avoid, maybe (looks avoidable: a cast with a shape), single, stackN, tank, tankshare, raid, near (worse up close),
  gaze, tower, fail, enrage
"""
import collections, json, pathlib, re, sys

root, out = pathlib.Path(sys.argv[1]) / "BossMod" / "Modules", pathlib.Path(sys.argv[2])

COMPONENT = [
    ("tankshare", r"CastSharedTankbuster|SharedTankbuster"),
    ("stack", r"StackWithCastTargets|StackWithIcon|LineStack|GenericBaitStack|DonutStack|IconStackSpread$"),
    ("single", r"SpreadFromCastTargets|SpreadFromIcon|BaitAway\w*"),
    ("tower", r"CastTowers|CastTowersOpenWorld"),
    ("tank", r"SingleTarget\w*|TankbusterTether|Cleave"),
    ("gaze", r"CastGaze\w*"),
    ("near", r"ProximityAOEs|GenericBaitProximity"),
    ("raid", r"Raidwide\w*"),
    ("avoid", r"SimpleAOE\w*|GenericAOEs|Exaflare|SimpleExaflare|Voidzone\w*|ConcentricAOEs|ChargeAOEs|SimpleChargeAOEGroups|"
              r"GenericRotatingAOE|StandardChasingAOEs|CastLineOfSightAOE\w*|PersistentVoidzone\w*"),
]
NOTE = [
    ("enrage", r"\benrage\b"),
    ("fail", r"\bfail|insta.?kill|if (?:not|nobody|no one|un)|unsoaked|not soaked|wipe\b"),
    ("tankshare", r"shared (?:tank)?.?buster|tank ?buster.{0,20}shared"),
    ("stack", r"\bstack\b|\bshared\b"),
    ("single", r"\bspread\b"),
    ("tank", r"tank ?buster|\bcleave\b"),
    ("tower", r"\btower\b"),
    ("near", r"proximity|\bfall.?off\b"),
    ("gaze", r"\bgaze\b"),
    ("raid", r"raid ?wide"),
    ("avoid", r"(?<!un)avoidable|\bkills? target\b|\bpuddle\b|\bexaflare\b|\bdonut\b"),
]
ORDER = ["enrage", "fail", "tankshare", "stack", "single", "tower", "tank", "gaze", "near", "raid", "avoid", "maybe"]
SHAPE = re.compile(r"->(?:self|location)[^,]*, ([\d.]+)(?:\+[\d.]+)?s cast.*?range ([\d.]+)\S*(?: ?width [\d.]+)? (?:[\d?]+-degree )?(cone|rect|cross|donut|circle)", re.I)
ENTRY = re.compile(r"^\s*(\w+) = (\d+|0x[0-9A-Fa-f]+),?\s*(?://\s*(.*))?$", re.M)


def enum(text, name):
    m = re.search(r"enum %s\b[^{]*\{(.*?)\n\}" % name, text, re.S)
    return {n: (int(v, 0), note or "") for n, v, note in ENTRY.findall(m[1])} if m else {}


def call(text, start):
    """The text of a call from its opening bracket to the closing one."""
    depth = 0
    for i in range(start, min(len(text), start + 3000)):
        depth += text[i] in "([{"
        depth -= text[i] in ")]}"
        if depth == 0:
            return text[start:i + 1]
    return ""


votes, people = collections.defaultdict(collections.Counter), {}
folders = collections.defaultdict(list)
for f in root.rglob("*.cs"):
    folders[f.parent].append(f.read_text("utf-8-sig", errors="replace"))

for folder, texts in folders.items():
    # Ultimates and savages keep the numbers in one file and the mechanics in others of the same folder.
    whole = {}
    for t in texts:
        whole.update({} if len(enum(t, "AID")) and len(texts) > 1 and any(t is not o and enum(o, "AID") for o in texts) else enum(t, "AID"))
    for t in texts:
        aid = enum(t, "AID") or whole
        for name, (number, note) in enum(t, "AID").items():
            note_l = note.lower()
            if re.search(r"->\w*player\w*, no cast, single-target$", note_l) and name.lower().startswith("autoattack"):
                continue
            if "visual" in note_l and "single-target" in note_l:
                continue
            for kind, pattern in NOTE:
                if re.search(pattern, note_l):
                    votes[number][kind] += 1
                    if kind == "stack" and (m := re.search(r"(\d)[- ](?:man|person|player)", note_l)):
                        people[number] = int(m[1])
                    break
            else:
                if "Enrage" in name:
                    votes[number]["enrage"] += 1
                elif m := SHAPE.search(note):
                    if float(m[1]) >= 2.4 and not (m[3].lower() == "circle" and float(m[2]) >= 30):
                        votes[number]["maybe"] += 1
        for m in re.finditer(r"Components\.(\w+)(\()", t):
            args = call(t, m.start(2))
            kind = next((k for k, p in COMPONENT if re.fullmatch(p, m[1])), None)
            if kind is None:
                continue
            for n in re.findall(r"AID\.(\w+)", args):
                if n not in aid:
                    continue
                number, note = aid[n]
                votes[number]["enrage" if "Enrage" in n else kind] += 2
                if kind == "stack" and (c := re.search(r"AID\.%s, *[\d.]+f?, *(?:[\d.]+d?, *)?(\d)\b" % n, args)):
                    people.setdefault(number, int(c[1]))

result = {}
for number, v in votes.items():
    best = max(v.values())
    # What the note says beats a guess from the shape; between equals, the more specific one.
    kind = next(k for k in ORDER if v[k] and (v[k] == best or k in ("enrage", "fail", "tankshare", "stack", "single") and v[k] >= best - 1))
    if kind == "stack":
        n = people.get(number, 0)
        kind = f"stack{n}" if 1 < n < 9 else "stack"
    result[str(number)] = kind

if len(result) < 5000:
    sys.exit(f"only {len(result)} attacks found in {root}; nothing written")
data = dict(sorted(result.items(), key=lambda x: int(x[0])))
out.write_text(json.dumps(data, separators=(",", ":")), "utf-8")
print(len(result), "attacks,", out.stat().st_size, "bytes")
print(collections.Counter(re.sub(r"\d", "N", k) for k in result.values()).most_common())
