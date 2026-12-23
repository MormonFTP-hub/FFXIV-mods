"""Build a player's own FFXIV character as a .glb for the Raid Night site, from their Lodestone page (and a Glamourer
design when they gave one).

The Lodestone page gives race, clan, gender and the gear each slot shows (the glamour when there is one, and the dye
names). Item names map to model set / variant through PMP Viewer's item table (the --find-items lookup), and the
character is exported the way export_glb.py exports the site's vanilla figures: "my collection" off, skinned, with the
game's idle animation, textures capped at 512 px. A Glamourer design (the clipboard code a member pasted, or a file)
wins for everything it applies: race, clan, face, hair, colours, height, gear; the Lodestone page fills the rest.

    python -P -E characters.py h8b23z3p https://raid-night.lack-age-im.workers.dev/g/abcd2345   group ids or links
    python -P -E characters.py --lodestone 54599348 [more ids] [--design design.json]          straight from Lodestone
      --site http://localhost:8831   origin for group ids      --out <dir>   default site/models/chars
      --force   rebuild even when the gear hash is unchanged   --dry-run   read the pages, print the gear, build nothing
      --accessories   also ear / neck / wrist / ring pieces (one more page request each)

Known limits: without a design, face, hair and colours are the race's defaults. Dyes are read and kept in the gear
hash, but the bake that makes the web textures has no dye step (only PMP Viewer's game-shader renderer dyes), so
pieces show their undyed colours; a design's face paint isn't drawn either. Weapons are never drawn on the character.
The Lodestone page doesn't say whether the player hides their headgear, so a worn head piece is always drawn.
The page loads each item's tooltip (name, glamour, dyes) separately: one request for the page plus one per armour slot
(five more with --accessories), at most one a second, all cached for six hours under work/lodestone.
"""
import argparse
import datetime
import hashlib
import html
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import export_glb as E  # noqa: E402  (imports PMP Viewer's server modules with the collection switched off)
import dyes  # noqa: E402  (the bake dyes gear like the game)
import customize as C  # noqa: E402
import meta as M  # noqa: E402

SITE = "https://raid-night.lack-age-im.workers.dev"
LODESTONE = "https://na.finalfantasyxiv.com"
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36"
CACHE = os.path.join(E.WORK, "lodestone")
CACHE_HOURS = 6
OUT = os.path.join(E.SITE_MODELS, "chars")
FIT_DEFAULT = "hair-colour,hat"  # what the Lodestone picture may change by default (measured rates: fit.py synth / real)
BUILD = 3                  # bump when the export itself changes, so every character rebuilds once
ARMOUR = {2: "met", 3: "top", 4: "glv", 6: "dwn", 7: "sho"}         # the game's equipped-item container indices
ACCESSORIES = {8: "ear", 9: "nek", 10: "wrs", 11: "rir", 12: "ril"}
RACES = {"hyur": None, "elezen": "Elezen", "lalafell": "Lalafell", "miqo'te": "Miqote", "roegadyn": "Roegadyn",
         "au ra": "AuRa", "hrothgar": "Hrothgar", "viera": "Viera"}

# ------------------------------------------------------------------------------------------------ fetching
_last = [0.0]


def fetch(url, cache=None, max_age=CACHE_HOURS * 3600, as_json=False):
    """GET with a browser User-Agent, at most one request a second; Lodestone pages are cached under work/lodestone."""
    if cache:
        path = os.path.join(CACHE, cache)
        if os.path.exists(path) and time.time() - os.path.getmtime(path) < max_age:
            return open(path, encoding="utf-8").read()
    wait = 1.0 - (time.time() - _last[0])
    if wait > 0:
        time.sleep(wait)
    req = urllib.request.Request(url, headers={"User-Agent": UA, "Accept-Language": "en-US,en;q=0.8"})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            body = r.read().decode("utf-8", "replace")
    finally:
        _last[0] = time.time()
    if cache:
        os.makedirs(CACHE, exist_ok=True)
        tmp = os.path.join(CACHE, cache + ".part")
        with open(tmp, "w", encoding="utf-8") as f:
            f.write(body)
        os.replace(tmp, os.path.join(CACHE, cache))
    return json.loads(body) if as_json else body


def text_of(fragment):
    return html.unescape(re.sub(r"<[^>]+>", "", fragment or "")).strip()


def norm(name):
    """Item names as compared: entities decoded, curly apostrophes straightened, the HQ glyph and tags dropped."""
    s = text_of(name).replace("’", "'").replace("‘", "'")
    s = "".join(ch for ch in s if not 0xE000 <= ord(ch) <= 0xF8FF)
    return re.sub(r"\s+", " ", s).strip().lower()

# ------------------------------------------------------------------------------------------------ Lodestone


def race_of(block):
    """'Miqo'te<br />Seeker of the Sun / ♀' -> (race code, clan id, label)."""
    parts = re.split(r"<br\s*/?>", block)
    race_name = text_of(parts[0]).lower()
    rest = text_of(parts[1]) if len(parts) > 1 else ""
    clan_name, _, gender_sym = rest.rpartition("/")
    clan_name, gender_sym = clan_name.strip(), gender_sym.strip()
    female = "♀" in gender_sym
    key = lambda s: re.sub(r"^the ", "", s.lower()).rstrip("s").replace(" ", "")   # noqa: E731  ("Helions", "Hellion")
    clan = next((k for k, v in C.CLANS.items() if key(v) == key(clan_name)), None)
    if clan is None:
        raise ValueError(f"unknown clan {clan_name!r}")
    race = next(r for r, cs in C.RACE_CLANS.items() if clan in cs)
    if race_name in RACES and RACES[race_name] and RACES[race_name] != race:
        raise ValueError(f"race {race_name!r} and clan {clan_name!r} disagree")
    code = M.RACE_OF[("Female" if female else "Male", race)]
    return code, clan, f"{text_of(parts[0])} / {clan_name} / {'female' if female else 'male'}"


def tooltip(html_text):
    name = re.search(r'db-tooltip__item__name[^"]*">(.*?)</h2>', html_text, re.S)
    mirage = re.search(r'db-tooltip__item__mirage[^"]*">.*?<p>(.*?)(?:<a |</p>)', html_text, re.S)
    cat = re.search(r'db-tooltip__item__category">([^<]*)<', html_text)
    dyes = [text_of(x) for x in re.findall(r'class="stain">[^<]*<a[^>]*>([^<]*)</a>', html_text)]
    return {"name": text_of(name.group(1)) if name else "", "glamour": text_of(mirage.group(1)) if mirage else "",
            "category": text_of(cat.group(1)) if cat else "", "dyes": dyes}


def lodestone(cid, accessories=False):
    """{name, race, clan, label, slots: {slot: {item, glamour, shown, dyes}}} from the character's Lodestone page."""
    page = fetch(f"{LODESTONE}/lodestone/character/{cid}/", f"{cid}.html")
    block = re.search(r'character-block__name">(.*?)</p>', page, re.S)
    if not block or "<br" not in block.group(1):
        raise ValueError("the Lodestone page has no race / clan block (wrong id, or the page changed)")
    race, clan, label = race_of(block.group(1))
    name = re.search(r'frame__chara__name">([^<]*)<', page)
    want = {**ARMOUR, **(ACCESSORIES if accessories else {})}
    slots = {}
    for idx, url in re.findall(r'icon-c--(\d+) ic_reflection_box js__db_tooltip" data-lazy_load_url="([^"]+)"', page):
        idx = int(idx)
        if idx not in want:
            continue
        tt = tooltip(fetch(LODESTONE + url, f"{cid}_tooltip_{idx}.html"))
        slots[want[idx]] = dict(tt, shown=tt["glamour"] or tt["name"])
    return {"name": text_of(name.group(1)) if name else "", "race": race, "clan": clan, "label": label, "slots": slots}


_items = None


def item_model(name, slot):
    """(set, variant) for an item name (exact name, case and apostrophes aside), or None."""
    global _items
    if _items is None:
        _items = {}
        for it in E.game.items():
            _items.setdefault(norm(it["name"]), []).append(it)
    hits = _items.get(norm(name)) or []
    for it in sorted(hits, key=lambda it: slot not in (E.targets.SLOT_CAT.get(it["slot"]) or [])):
        if E.targets.SLOT_CAT.get(it["slot"]):
            return it["model"] & 0xFFFF, (it["model"] >> 16) & 0xFFFF
    return None

# ------------------------------------------------------------------------------------------------ designs


def design_spec(text):
    """A viewer subject from a Glamourer design (clipboard code, URL-safe base64 too, or JSON)."""
    t = text.strip()
    if not t.startswith("{"):
        t = t.replace("-", "+").replace("_", "/")
    spec = C.from_glamourer(t)
    spec.pop("name", None)
    return spec, spec.pop("notes", [])


def subject(info, design=None):
    """The subject to resolve, the gear record (for the hash and the report) and what could not be drawn."""
    spec = {"subject": "character", "race": info["race"], "clan": info["clan"], "face": 1, "hair": 1, "gear": {}}
    missing, record = [], {}
    for slot, s in info["slots"].items():
        model = item_model(s["shown"], slot)
        record[slot] = {"item": s["shown"], "dyes": s["dyes"]}
        if model is None:
            missing.append(f"{slot}: {s['shown']}")
            continue
        stains = [dyes.stain_id(d) for d in s["dyes"][:2]]
        spec["gear"][slot] = list(model) + stains + [0] * (2 - len(stains))
        record[slot]["model"] = list(model)
        if any(x == 0 for x, d in zip(stains, s["dyes"])):
            missing.append(f"{slot}: dye {', '.join(d for x, d in zip(stains, s['dyes']) if x == 0)}")
    notes = []
    if design:
        dspec, notes = design_spec(design)
        gear = dict(spec["gear"])
        for slot, g in (dspec.pop("gear", None) or {}).items():
            gear[slot] = g
            record[slot] = {"design": g}
            missing[:] = [m for m in missing if not m.startswith(slot + ":")]
        spec.update(dspec)
        spec["gear"] = gear
    return spec, record, missing, notes


def design_gear(design):
    try:
        return design_spec(design)[0].get("gear")
    except Exception:      # noqa: BLE001
        return None


def gear_hash(spec, record, design, opts):
    key = {"build": BUILD, "race": spec.get("race"), "clan": spec.get("clan"), "gear": record, "opts": opts,
           "design": hashlib.sha1(design.strip().encode()).hexdigest() if design else None}
    return hashlib.sha1(json.dumps(key, sort_keys=True).encode()).hexdigest()[:12]

# ------------------------------------------------------------------------------------------------ export


def resolve_spec(spec):
    """export_glb.resolve_character for a whole subject (designs carry more than its SUBJECT_KEYS)."""
    E.NOTES["substituted"].clear()
    E.NOTES["missing"].clear()
    spec = dict(spec, collection=False)              # never the owner's Penumbra collection
    E._CAPTURE.clear()
    sc = E.app.api_scene({"path": "", "settings": {}, "subject": spec})
    if any(t.get("source") == "collection" and "export stand-in" not in str(t.get("file")) for t in sc["trace"]):
        raise RuntimeError("a file came from the Penumbra collection although it is off")
    return sc, E._CAPTURE["models"]


def build(cid, design, args, index):
    t0 = time.time()
    info = lodestone(cid, args.accessories)
    spec, record, missing, notes = subject(info, design)
    parts = set(args.fit_parts.split(",")) - {""} if args.fit_parts else set()
    if design:                                        # the design wins; only a hidden head piece can come from the picture
        parts &= {"hat"} if "met" not in (design_gear(design) or {}) else set()
    pic = None
    if parts:
        import fit                                    # here: fit imports this module
        try:
            pic = fit.portrait(cid)
        except Exception as e:      # noqa: BLE001
            notes.append(f"no portrait ({e}); default look")
            parts = set()
    opts = {"tex": args.tex_max, "mb": args.target_mb, "acc": bool(args.accessories), "fit": sorted(parts),
            "portrait": hashlib.sha1(open(pic, "rb").read()).hexdigest()[:12] if pic else None}
    h = gear_hash(spec, record, design, opts)
    out = os.path.join(args.out, f"{cid}.glb")
    label = f"{cid} {info['name'] or '?'} ({M.GENDER_RACE[spec['race']][1]} {M.GENDER_RACE[spec['race']][0].lower()})"
    if args.dry_run:
        print(f"{label}: dry run, gear {h}, source {'glamourer' if design else 'lodestone'}")
        for slot, r in record.items():
            print(f"    {slot}: {r}")
        for n in notes:
            print("    design:", n)
        return
    old = index.get(cid)
    if old and old.get("gear") == h and os.path.exists(out) and not args.force:
        print(f"{label}: unchanged ({h})")
        return
    os.makedirs(args.out, exist_ok=True)
    look = {"from": "design" if design else "default", "hair": spec.get("hair"), "face": spec.get("face"), "confidence": None}
    if parts:
        res = fit.fit(spec, pic, hairstyles="hairstyle" in parts)
        keys, applied = fit.look_from(res)
        if "hair-colour" not in parts:
            keys.pop("hairIndex", None)
        if "skin-colour" not in parts:
            keys.pop("skinIndex", None)
        if "hairstyle" not in parts:
            keys.pop("hair", None)
        spec.update(keys)
        conf = {k: res[k].get("margin") for k in ("hair", "skin", "hairstyle") if res.get(k)}
        if "hat" in parts and res.get("hat"):
            conf["hat"] = res["hat"]["confidence"]
            if not res["hat"]["show"]:
                spec["gear"] = {k: v for k, v in spec["gear"].items() if k != "met"}
                keys["hat"] = "hidden"
        look = {"from": "design" if design else ("portrait" if keys else "default"), "hair": spec.get("hair"),
                "face": spec.get("face"), "hairColor": spec.get("hairIndex"), "skinColor": spec.get("skinIndex"),
                "hat": "hidden" if keys.get("hat") else ("shown" if "met" in spec["gear"] else None),
                "applied": sorted(keys), "confidence": conf}
    with dyes.slots({s: g[2:4] for s, g in spec["gear"].items() if g and len(g) > 2}):
        sc, raw = resolve_spec(spec)
    dyed = [a[0] for a in dyes.APPLIED if a[2]]
    for p in sc["problems"]:
        if p["level"] in ("error", "warn") and "doesn't exist" in p["text"]:
            missing.append(p["text"].split(":")[0] + ": no model for this race")
    ex = E.Exporter(sc, raw, target_mb=args.target_mb, tex_max=args.tex_max)
    res = ex.run(out)
    lo, hi = ex.bbox
    animated = bool(ex.anim and ex.anim.get("channels"))
    index[cid] = {"file": f"{cid}.glb", "bytes": res["bytes"], "height": round(float(hi[1] - lo[1]), 3),
                  "animated": animated, "source": "glamourer" if design else "lodestone", "name": info["name"],
                  "built": datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).isoformat(),
                  "gear": h, "missing": missing, "look": look}
    write_index(args.out, index)
    extra = f"; missing: {', '.join(missing)}" if missing else ""
    print(f"{label}: built {res['bytes'] / 1e6:.2f} MB, {'animated' if animated else 'static'}, "
          f"{'design' if design else 'Lodestone gear'}, {len(dyed)} dyed materials, look {look['from']}"
          f"{' (' + ', '.join(look.get('applied') or []) + ')' if look.get('applied') else ''}, {time.time() - t0:.0f} s{extra}", flush=True)


def read_index(out):
    try:
        return json.load(open(os.path.join(out, "index.json"), encoding="utf-8"))
    except (OSError, ValueError):
        return {}


def write_index(out, index):
    os.makedirs(out, exist_ok=True)
    tmp = os.path.join(out, "index.json.part")
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(dict(sorted(index.items())), f, indent=2)
    os.replace(tmp, os.path.join(out, "index.json"))

# ------------------------------------------------------------------------------------------------ groups


def group_members(ref, site):
    """[(lodestone id or '', name, design or None)] for a group id or link."""
    m = re.search(r"/g/([A-Za-z0-9_-]+)", ref)
    gid = m.group(1) if m else ref.strip()
    if m and not site:
        u = urllib.parse.urlparse(ref)
        site = f"{u.scheme}://{u.netloc}"
    site = (site or SITE).rstrip("/")
    try:
        data = fetch(f"{site}/api/g/{urllib.parse.quote(gid)}", as_json=True)
    except urllib.error.HTTPError as e:              # the site answers {"error": "..."} with the status
        try:
            msg = json.loads(e.read().decode("utf-8", "replace")).get("error")
        except ValueError:
            msg = None
        raise RuntimeError(f"{site}/api/g/{gid}: {msg or e}") from None
    out = []
    for mem in data.get("members") or []:
        d = mem.get("data") or {}
        ch = d.get("char") or {}
        cid = str(ch.get("id") or "")
        if not cid and ch.get("name") and ch.get("world"):        # linked by name only: ask the site's lookup
            try:
                q = urllib.parse.urlencode({"name": ch["name"], "world": ch["world"]})
                res = fetch(f"{site}/api/lookup/character?{q}", as_json=True).get("results") or []
                hit = next((r for r in res if r.get("name", "").lower() == ch["name"].lower()
                            and r.get("world", "").lower() == ch["world"].lower()), None)
                cid = str(hit["id"]) if hit else ""
            except (urllib.error.URLError, ValueError, KeyError):
                cid = ""
        out.append((cid, ch.get("name") or mem.get("name") or "?", d.get("design") or None))
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("groups", nargs="*", help="group ids or links")
    ap.add_argument("--lodestone", nargs="+", default=[])
    ap.add_argument("--design", help="a Glamourer design file (JSON or clipboard code) for the one --lodestone id")
    ap.add_argument("--site")
    ap.add_argument("--out", default=OUT)
    ap.add_argument("--force", action="store_true")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--accessories", action="store_true")
    ap.add_argument("--tex-max", type=int, default=512)
    ap.add_argument("--target-mb", type=float, default=3.6, help="size budget in MiB (3.6 MiB = 3.8 MB)")
    ap.add_argument("--fit-parts", default=FIT_DEFAULT,
                    help="what to fit from the Lodestone picture: hair-colour,skin-colour,hat,hairstyle ('' for none)")
    a = ap.parse_args()
    for stream in (sys.stdout, sys.stderr):          # names with characters the Windows console code page lacks
        try:
            stream.reconfigure(errors="replace")
        except (AttributeError, ValueError):
            pass
    a.out = os.path.abspath(a.out)
    sys.modules.setdefault("characters", sys.modules[__name__])      # fit.py imports this module by name
    if a.design and len(a.lodestone) != 1:
        ap.error("--design goes with exactly one --lodestone id")
    jobs = []                                         # (lodestone id, label, design)
    for cid in a.lodestone:
        jobs.append((cid, cid, open(a.design, encoding="utf-8-sig").read() if a.design else None))
    for ref in a.groups:
        try:
            for cid, name, design in group_members(ref, a.site):
                jobs.append((cid, name, design))
        except Exception as e:      # noqa: BLE001
            print(f"group {ref}: failed: {e}")
    index = read_index(a.out)
    seen = set()
    try:
        for cid, name, design in jobs:
            if not cid:
                print(f"- {name}: skipped, no character linked on the site")
                continue
            if cid in seen:
                continue
            seen.add(cid)
            try:
                build(cid, design, a, index)
            except Exception as e:      # noqa: BLE001
                print(f"{cid}{'' if name == cid else ' ' + name}: failed: {type(e).__name__}: {e}", flush=True)
    finally:
        for closer in (E.game.SERVE.close, dyes.TOOLS.close, E.game.RENDER.close):
            try:
                closer()
            except Exception:      # noqa: BLE001
                pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
