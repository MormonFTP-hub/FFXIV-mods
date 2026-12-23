"""Export FFXIV characters from PMP Viewer as web-ready glTF binaries (.glb) for three.js.

Resolves a Penumbra mod pack (.pmp) on top of the game data exactly like PMP Viewer's page (E:\\FFXIV-mods\\PmpViewer,
imported from its server folder, never edited) and writes:
  - the character as the viewer's preview draws it: hidden submeshes (EQP / IMC / attributes) left out, shape keys
    applied, the racial deformer folded into each model's inverse bind matrices
  - a skinned mesh on the merged skeleton, with the game's idle animation as a looping glTF clip ("idle"); or with
    --static, the idle pose baked into the vertices
  - metallic-roughness materials from the viewer's baked maps (shade.py): base colour (sRGB), normal, roughness/metal,
    emissive; MASK for cut-outs, BLEND only for glass and see-through materials
  - textures at most 1024 px, JPEG where opaque, PNG where alpha is needed, shrunk until the file fits the budget

"my collection" is always off: nothing is read from the owner's Penumbra collection. Where a mod leans on a skin
material from another mod (Bibo+ skin), the game's own skin material for that race is used instead.

    python -P -E export_glb.py --all                      every character below, posters and manifest.json
    python -P -E export_glb.py --only gregor cloud        some of them
    python -P -E export_glb.py <mod.pmp | vanilla> <out.glb> [--race c0201] [--gear top=6148.1] [--set "Group=Option"]
                               [--face N] [--hair N] [--static] [--poster out.webp]
    python -P -E export_glb.py --find-items "Edenmorn"    item names -> slot, set, variant (for --gear)
"""
import argparse
import importlib.util
import json
import math
import os
import re
import subprocess
import sys
import time
from io import BytesIO

import numpy as np
from PIL import Image

PMPV = r"E:\FFXIV-mods\PmpViewer"
MODS = r"E:\FFXIV-mods"
HERE = os.path.dirname(os.path.abspath(__file__))
SITE_MODELS = os.path.join(os.path.dirname(HERE), "site", "models")
WORK = os.path.join(HERE, "work")

sys.path.insert(0, os.path.join(PMPV, "server"))
import collection  # noqa: E402
import app  # noqa: E402
import anim  # noqa: E402
import game  # noqa: E402
import resolve  # noqa: E402
import shade  # noqa: E402
import targets  # noqa: E402

# ------------------------------------------------------------------------------------------------ the characters
# race codes: c0101 Midlander man, c0201 Midlander woman, c0301/c0401 Highlander, c0501/c0601 Elezen, c0701/c0801 Miqo'te,
# c0901/c1001 Roegadyn, c1101 Lalafell, c1301/c1401 Au Ra, c1501/c1601 Hrothgar, c1701/c1801 Viera
CHARACTERS = [
    dict(slug="gregor", title="Gregor (Limbus Company)", kind="mod",
         mod=r"Gregor\out\Gregor AEDD (Limbus Company).pmp", race="c0101"),
    dict(slug="cloud", title="Cloud Strife (FF7 Remake)", kind="mod",
         mod=r"CloudFF7R\out\Cloud Strife (FF7R) - Strife Set.pmp", race="c0101"),
    dict(slug="aerith", title="Aerith Gainsborough (FF7 Remake)", kind="mod",
         mod=r"Aerith\out\Aerith Gainsborough (FF7R).pmp", race="c0201", set=["Face=Aerith's face"], eyeIndex=36),
    # hold=True: the owner does not want this one on the site, so --all skips it (name it with --only to export anyway)
    dict(slug="sailor-moon", title="Sailor Moon", kind="mod", hold=True,
         mod=r"SailorMoon\out\Sailor Moon (figure).pmp", race="c0201",
         set=["Hide your own face=Hide every player face"]),      # her head replaces yours; drop the face inside it
    dict(slug="lich-king", title="The Lich King (World of Warcraft)", kind="mod",
         mod=r"LichKing\out\The Lich King (WoW).pmp", race="c0101"),
    # vanilla FFXIV: gear = slot -> [set, variant(, dye1, dye2)]
    # the "of Light" set (Helm / Armor / Gauntlets / Breeches / Sabatons of Light, e0095 v1): the Warrior of Light's look
    dict(slug="warrior-of-light", title="Warrior of Light", kind="vanilla", race="c0101", face=1, hair=5,
         gear={s: [95, 1] for s in ("met", "top", "glv", "dwn", "sho")}),
    # themed glamours (picked from game-shader renders of candidates; dyes aren't baked, so undyed colours only)
    dict(slug="farmer", title="Farmer", kind="vanilla", race="c0101",       # Straw Hat, Minekeep's Overalls, Harvester's
         gear={"met": [6, 1], "top": [217, 1], "dwn": [303, 3], "sho": [262, 7]}),
    dict(slug="wanderer", title="Wanderer", kind="vanilla", race="c0101",   # Wizard's Petasos, Aoidos' Cloak, Harvester's
         gear={"met": [40, 1], "top": [164, 1], "dwn": [303, 3], "sho": [262, 7]}),
    dict(slug="nahobino", title="Nahobino", kind="vanilla", race="c0101",   # Ascension ... of Fending, bare head
         gear={s: [826, 1] for s in ("top", "glv", "dwn", "sho")}),
    dict(slug="popstar", title="Pop Star", kind="vanilla", race="c0201",    # Faerie Tale Princess's set (pink gown)
         gear={s: [6039, 1] for s in ("met", "top", "glv", "dwn", "sho")}),
    dict(slug="pride", title="Pride", kind="vanilla", race="c0201",         # Thavnairian Headdress/Bustier/Armlets/Sarouel
         gear={"met": [205, 1], "top": [205, 1], "glv": [205, 1], "dwn": [204, 1], "sho": [204, 1]}),
    dict(slug="sinner", title="Sinner", kind="vanilla", race="c0101",       # Best Man's Jacket / Slacks / Gaiters (black suit)
         gear={"top": [234, 1], "dwn": [200, 2], "sho": [38, 135]}),
    dict(slug="sailor", title="Sailor", kind="vanilla", race="c0201",       # Schoolgirl's Hair Ribbon, Educand's Sailor Top / Skirt, Collegiate Shoes
         gear={"met": [6085, 1], "top": [6162, 1], "dwn": [6162, 1], "sho": [6119, 1]}),
    dict(slug="reaper", title="Reaper", kind="vanilla", race="c0101",       # the Reaper's artifact set (Chapeau, Corselet, ...)
         gear={s: [695, 1] for s in ("met", "top", "glv", "dwn", "sho")}),
]
BY_SLUG = {c["slug"]: c for c in CHARACTERS}

# ------------------------------------------------------------------------------------------------ no collection
NOTES = {"substituted": [], "missing": []}


def _skin_substitute(game_path, exclude=None):
    """Stands in for collection.lookup: never reads the owner's Penumbra collection. A body (skin) material that only
    another mod provides (Bibo+'s mt_c0201b0001_bibo.mtrl) becomes the game's own skin material for that race."""
    gp = game_path.lower()
    m = re.match(r"chara/human/(c\d{4})/obj/body/b(\d{4})/material/v0001/mt_c\d{4}b\d{4}_(.+)\.mtrl$", gp)
    if m:
        race, body = m.group(1), m.group(2)
        for cand in (f"chara/human/{race}/obj/body/b{body}/material/v0001/mt_{race}b{body}_a.mtrl",
                     f"chara/human/{race}/obj/body/b0001/material/v0001/mt_{race}b0001_a.mtrl"):
            local = game.game_file(cand)
            if local:
                NOTES["substituted"].append(f"{gp} -> {cand}")
                return local, "game skin (export stand-in)", cand
    NOTES["missing"].append(gp)
    return None


collection.lookup = _skin_substitute
collection.layered = lambda primary, primary_path=None: None

_CAPTURE = {}
_orig_finish = resolve.finish


def _finish(L, sk, models, race, extra):        # keep the parsed models: full index counts, mesh offsets
    _CAPTURE["models"] = models
    return _orig_finish(L, sk, models, race, extra)


resolve.finish = _finish

# ------------------------------------------------------------------------------------------------ maths


def quat_from_mat(r):
    t = np.trace(r)
    if t > 0:
        s = math.sqrt(t + 1.0) * 2
        q = [(r[2, 1] - r[1, 2]) / s, (r[0, 2] - r[2, 0]) / s, (r[1, 0] - r[0, 1]) / s, 0.25 * s]
    elif r[0, 0] > r[1, 1] and r[0, 0] > r[2, 2]:
        s = math.sqrt(1.0 + r[0, 0] - r[1, 1] - r[2, 2]) * 2
        q = [0.25 * s, (r[0, 1] + r[1, 0]) / s, (r[0, 2] + r[2, 0]) / s, (r[2, 1] - r[1, 2]) / s]
    elif r[1, 1] > r[2, 2]:
        s = math.sqrt(1.0 + r[1, 1] - r[0, 0] - r[2, 2]) * 2
        q = [(r[0, 1] + r[1, 0]) / s, 0.25 * s, (r[1, 2] + r[2, 1]) / s, (r[0, 2] - r[2, 0]) / s]
    else:
        s = math.sqrt(1.0 + r[2, 2] - r[0, 0] - r[1, 1]) * 2
        q = [(r[0, 2] + r[2, 0]) / s, (r[1, 2] + r[2, 1]) / s, 0.25 * s, (r[1, 0] - r[0, 1]) / s]
    q = np.array(q)
    return q / np.linalg.norm(q)


def decompose(m):
    t = m[:3, 3].copy()
    s = np.linalg.norm(m[:3, :3], axis=0)
    r = m[:3, :3] / np.where(s > 1e-12, s, 1)
    if np.linalg.det(r) < 0:
        s[0], r[:, 0] = -s[0], -r[:, 0]
    return t, quat_from_mat(r), s


def compose(t, q, s):
    x, y, z, w = q
    m = np.eye(4)
    m[:3, :3] = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                          [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                          [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]) * np.asarray(s)[None, :]
    m[:3, 3] = t
    return m


def colmajor(a):
    return np.array(a, float).reshape(4, 4).T

# ------------------------------------------------------------------------------------------------ glTF writer


class Gltf:
    def __init__(self):
        self.j = {"asset": {"version": "2.0", "generator": "RaidNight export_glb.py (PMP Viewer scene)"},
                  "scene": 0, "scenes": [{"nodes": []}], "nodes": [], "meshes": [], "materials": [], "accessors": [],
                  "bufferViews": [], "buffers": [], "images": [], "textures": [], "samplers": [], "skins": [],
                  "animations": []}
        self.bin = bytearray()
        self._samplers = {}

    def view(self, data, target=None):
        while len(self.bin) % 4:
            self.bin.append(0)
        v = {"buffer": 0, "byteOffset": len(self.bin), "byteLength": len(data)}
        if target:
            v["target"] = target
        self.bin.extend(data)
        self.j["bufferViews"].append(v)
        return len(self.j["bufferViews"]) - 1

    def accessor(self, arr, ctype, atype, target=None, normalized=False, minmax=False):
        arr = np.ascontiguousarray(arr)
        count = arr.shape[0]
        a = {"bufferView": self.view(arr.tobytes(), target), "componentType": ctype, "count": int(count), "type": atype}
        if normalized:
            a["normalized"] = True
        if minmax:
            flat = arr.reshape(count, -1)
            a["min"] = [float(x) for x in flat.min(0)]
            a["max"] = [float(x) for x in flat.max(0)]
            if ctype != 5126:
                a["min"], a["max"] = [int(x) for x in a["min"]], [int(x) for x in a["max"]]
        self.j["accessors"].append(a)
        return len(self.j["accessors"]) - 1

    def sampler(self, wrap_s, wrap_t):
        k = (wrap_s, wrap_t)
        if k not in self._samplers:
            self.j["samplers"].append({"magFilter": 9729, "minFilter": 9987, "wrapS": wrap_s, "wrapT": wrap_t})
            self._samplers[k] = len(self.j["samplers"]) - 1
        return self._samplers[k]

    def node(self, **kw):
        self.j["nodes"].append(kw)
        return len(self.j["nodes"]) - 1

    def write(self, path):
        j = {k: v for k, v in self.j.items() if v != []}
        while len(self.bin) % 4:
            self.bin.append(0)
        j["buffers"] = [{"byteLength": len(self.bin)}]
        js = json.dumps(j, separators=(",", ":")).encode()
        js += b" " * (-len(js) % 4)
        total = 12 + 8 + len(js) + 8 + len(self.bin)
        out = bytearray(b"glTF") + (2).to_bytes(4, "little") + total.to_bytes(4, "little")
        out += len(js).to_bytes(4, "little") + b"JSON" + js
        out += len(self.bin).to_bytes(4, "little") + b"BIN\0" + self.bin
        tmp = path + ".part"
        with open(tmp, "wb") as f:
            f.write(out)
        os.replace(tmp, path)
        return total


WRAP = {0: 10497, 1: 33648, 2: 33071, 3: 33071}      # the game's wrap / mirror / clamp / border

# ------------------------------------------------------------------------------------------------ resolve


def settings_from(opened, picks):
    if not opened:
        return {}
    settings = {int(k): v for k, v in opened["settings"].items()}
    groups = {g["name"].lower(): g for g in opened["mod"].get("groups", [])}
    for s in picks:
        gname, opts = s.split("=", 1)
        g = groups.get(gname.strip().lower())
        if g is None:
            sys.exit(f"no option group {gname!r}; groups: {', '.join(x['name'] for x in groups.values())}")
        names = [o["name"].lower() for o in g["options"]]
        chosen = [names.index(o.strip().lower()) for o in opts.split("+") if o.strip()]
        settings[g["index"]] = chosen[0] if g["type"] == "Single" else sum(1 << i for i in chosen)
    return settings


SUBJECT_KEYS = ("race", "clan", "face", "hair", "tail", "ear", "height", "bust", "skinIndex", "hairIndex",
                "highlightIndex", "eyeIndex", "lipstick", "lipColor", "facePaint", "facePaintIndex")


def resolve_character(ch):
    NOTES["substituted"].clear()
    NOTES["missing"].clear()
    path = os.path.join(MODS, ch["mod"]) if ch.get("mod") and not os.path.isabs(ch["mod"]) else ch.get("mod")
    opened = app.api_open({"path": path}) if path else None
    spec = dict(opened["subject"]) if opened else {"subject": "character", "race": "c0101", "gear": {}, "face": 1, "hair": 1}
    for k in SUBJECT_KEYS:
        if ch.get(k) is not None:
            spec[k] = ch[k]
    gear = dict(spec.get("gear") or {})
    gear.update(ch.get("gear") or {})
    spec["gear"] = gear
    spec["collection"] = False                       # never the owner's Penumbra collection
    _CAPTURE.clear()
    sc = app.api_scene({"path": path or "", "settings": settings_from(opened, ch.get("set") or []), "subject": spec})
    if any(t.get("source") == "collection" and "export stand-in" not in str(t.get("file")) for t in sc["trace"]):
        raise RuntimeError("a file came from the Penumbra collection although it is off")
    return sc, _CAPTURE["models"], spec

# ------------------------------------------------------------------------------------------------ export


def uv_coverage(uvtris, shape, addr):
    """Texels the mesh's triangles cover (bool H x W), triangles brought into the 0..1 tile the way the sampler's
    address mode reads them (wrap, mirror; clamp keeps them as they are)."""
    from PIL import ImageDraw
    h, w = shape
    img = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(img)
    t = np.concatenate(uvtris).astype(np.float64)          # (n, 3, 2)
    tile = np.floor(t.mean(1))                               # (n, 2)
    for ax in (0, 1):
        mode = (addr or [0, 0])[ax]
        if mode == 0:
            t[:, :, ax] -= tile[:, None, ax]
        elif mode == 1:
            odd = (tile[:, ax] % 2) != 0
            t[:, :, ax] -= tile[:, None, ax]
            t[odd, :, ax] = 1 - t[odd, :, ax]
    px = t * np.array([w, h])
    for tri in px:
        d.polygon([tuple(p) for p in tri], fill=255)
    return np.asarray(img) > 0


def decide_alpha(m, uvtris):
    """(alphaMode, cutoff, note) from the baked material, as the viewer's makeMaterial decides it, with two changes
    for the web: OPAQUE when no texel the mesh actually uses is cut away (alpha below the cut-off sits only in unused
    UV space), and MASK instead of BLEND unless the material really is see-through (glass, veils), because blending
    breaks depth sorting."""
    if not m.get("alphaUsed") or not m.get("color"):
        return "OPAQUE", None, ""
    if m.get("shader") == "characterglass.shpk":
        return "BLEND", None, "glass"
    cut = m.get("alphaTest") or 0
    cut = float(min(max(cut if cut > 0 else 0.5, 0.05), 0.95))
    try:
        a = np.asarray(Image.open(os.path.join(shade.BAKED, m["color"])).getchannel("A"), np.float32) / 255
        cov = uv_coverage(uvtris, a.shape, (m.get("address") or {}).get("color"))
        from PIL import ImageFilter
        inner = np.asarray(Image.fromarray(cov.astype(np.uint8) * 255).filter(ImageFilter.MinFilter(3))) > 0
        use = inner if inner.sum() > 64 else cov
        vals = a[use]
    except Exception as e:      # noqa: BLE001
        return "MASK", cut, f"coverage failed: {e}"
    if not vals.size:
        return "MASK", cut, "no coverage"
    below = float((vals < cut).mean())
    mid = float(((vals > 0.1) & (vals < 0.9)).mean())
    note = f"used texels: {below:.1%} below cut, {mid:.1%} partial"
    if below < 0.002 and mid < 0.01:
        return "OPAQUE", None, note
    if m.get("transparent") and mid > 0.3:
        return "BLEND", None, note
    return "MASK", cut, note


class Exporter:
    def __init__(self, sc, models_raw, static=False, target_mb=6.0, tex_max=1024):
        self.sc, self.raw, self.static = sc, models_raw, static
        self.target, self.tex_max = target_mb * 1024 * 1024, tex_max
        self.g = Gltf()
        self.log = []
        self.scale = float(sc.get("scale") or 1.0)
        sk = sc["skeleton"]
        self.names, self.parents = sk["names"], sk["parents"]
        self.bind = [colmajor(w) for w in sk["world"]]
        self.bind_inv = [np.linalg.inv(b) for b in self.bind]
        self.bind_local = [self.bind_inv[p] @ self.bind[i] if p >= 0 else self.bind[i] for i, p in enumerate(self.parents)]
        self.mat_index, self.tex_jobs, self.importance = {}, [], {}
        self.uvtris, self.alpha_notes, self.all_prims = {}, {}, []
        self.anim = None
        self.posed_pts = []

    # ---------------------------------------------------------------- skeleton and idle animation
    def pose_tracks(self):
        """Per bone: (translations, quaternions, scales) over the idle's frames, or None (bind local)."""
        sc = self.sc
        n = len(self.names)
        out = [None] * n
        if not sc.get("race"):
            return out, None
        a = anim.load(sc["race"], "idle")
        import skeleton as S
        tracks = [S.load_sklb(game.game_file(a["skeleton"]))[i][0] for i in a["bones"]]
        by_name = {nm: i for i, nm in enumerate(tracks)}
        frames = a["frames"].astype(np.float64)
        bust = np.array(sc["bust"], float) if sc.get("bust") else None
        for i, name in enumerate(self.names):
            tr = by_name.get(name)
            if tr is None:
                continue
            t, q, s = frames[:, tr, 0:3].copy(), frames[:, tr, 3:7].copy(), frames[:, tr, 7:10].copy()
            q /= np.linalg.norm(q, axis=1, keepdims=True)
            if bust is not None and name in ("j_mune_l", "j_mune_r"):
                s = s * bust[None, :]
            out[i] = (t, q, s)
        if bust is not None:      # bust scale on bones the idle doesn't animate
            for i, name in enumerate(self.names):
                if name in ("j_mune_l", "j_mune_r") and out[i] is None:
                    t, q, s = decompose(self.bind_local[i])
                    nf = frames.shape[0]
                    out[i] = (np.tile(t, (nf, 1)), np.tile(q, (nf, 1)), np.tile(s * bust, (nf, 1)))
        return out, {"fps": float(a["fps"]), "frames": int(frames.shape[0]), "name": a["name"], "race": a["race"]}

    def build_skeleton(self):
        g = self.g
        self.tracks, self.anim = self.pose_tracks()
        n = len(self.names)
        self.rest_local = []
        for i in range(n):
            if self.tracks[i] is not None:
                t, q, s = (x[0] for x in self.tracks[i])
                self.rest_local.append(compose(t, q, s))
            else:
                self.rest_local.append(self.bind_local[i])
        # world matrices of frame 0 (the rest pose of the nodes), model space before the height scale
        self.rest_world = [None] * n
        for i in range(n):
            p = self.parents[i]
            self.rest_world[i] = self.rest_world[p] @ self.rest_local[i] if p >= 0 else self.rest_local[i]
        if self.static:
            return
        self.root = g.node(name="Armature", scale=[self.scale] * 3)
        g.j["scenes"][0]["nodes"].append(self.root)
        self.bone_node = []
        for i in range(n):
            t, q, s = decompose(self.rest_local[i])
            chk = compose(t, q, s)
            if np.abs(chk - self.rest_local[i]).max() > 1e-4:
                self.log.append(f"bone {self.names[i]}: local matrix has shear ({np.abs(chk - self.rest_local[i]).max():.2e})")
            nd = {"name": self.names[i]}
            if np.abs(t).max() > 0:
                nd["translation"] = [float(x) for x in t]
            if abs(q[3] - 1) > 1e-9:
                nd["rotation"] = [float(x) for x in q]
            if np.abs(s - 1).max() > 1e-9:
                nd["scale"] = [float(x) for x in s]
            self.bone_node.append(g.node(**nd))
        for i in range(n):
            p = self.parents[i]
            parent = self.root if p < 0 else self.bone_node[p]
            g.j["nodes"][parent].setdefault("children", []).append(self.bone_node[i])
        self.anchor = g.node(name="unskinned")          # bind pose (the viewer's identity palette entry)
        g.j["nodes"][self.root].setdefault("children", []).append(self.anchor)
        self.twins = {}
        self.node_bone = {nd: i for i, nd in enumerate(self.bone_node)}
        self.node_bone[self.anchor] = -1

    def joint_for(self, node, ibm, used):
        """A joint node for (node, inverse bind matrix) unique within one skin (twin child nodes when needed)."""
        k = 0
        while True:
            nd = node if k == 0 else self.twins.get((node, k))
            if nd is None:
                nd = self.g.node(name=f"{self.g.j['nodes'][node]['name']}_twin{k}")
                self.g.j["nodes"][node].setdefault("children", []).append(nd)
                self.twins[(node, k)] = nd
                self.node_bone[nd] = self.node_bone.get(node, -1)
            if nd not in used:
                used[nd] = ibm
                return nd
            if np.abs(used[nd] - ibm).max() < 1e-9:
                return nd
            k += 1

    def build_animation(self):
        if self.static or self.anim is None:
            return
        g = self.g
        fps, nf = self.anim["fps"], self.anim["frames"]
        times = (np.arange(nf + 1) / fps).astype(np.float32)
        tin = g.accessor(times, 5126, "SCALAR", minmax=True)
        samplers, channels = [], []
        for i, tr in enumerate(self.tracks):
            if tr is None:
                continue
            t, q, s = tr
            q = q.copy()
            for f in range(1, nf):
                if np.dot(q[f], q[f - 1]) < 0:
                    q[f] = -q[f]
            t, s = np.vstack([t, t[:1]]), np.vstack([s, s[:1]])
            q0 = q[:1] if np.dot(q[0], q[-1]) >= 0 else -q[:1]
            q = np.vstack([q, q0])
            for path, v, tol, typ in (("translation", t, 1e-5, "VEC3"), ("rotation", q, 1e-5, "VEC4"),
                                      ("scale", s, 1e-5, "VEC3")):
                if np.abs(v - v[0]).max() <= tol:
                    continue
                out = g.accessor(v.astype(np.float32), 5126, typ)
                samplers.append({"input": tin, "output": out, "interpolation": "LINEAR"})
                channels.append({"sampler": len(samplers) - 1, "target": {"node": self.bone_node[i], "path": path}})
        if channels:
            g.j["animations"].append({"name": "idle", "samplers": samplers, "channels": channels})
            self.anim["channels"] = len(channels)
            self.anim["seconds"] = float(nf / fps)

    # ---------------------------------------------------------------- materials and textures
    def material(self, mi):
        if mi in self.mat_index:
            return self.mat_index[mi]
        m = self.sc["materials"][mi]
        mode, cutoff, note = decide_alpha(m, self.uvtris.get(mi) or [np.zeros((0, 3, 2), np.float32)])
        self.alpha_notes[mi] = note
        addr = m.get("address") or {}
        gm = {"name": os.path.basename(m["path"]), "doubleSided": bool(m.get("doubleSided")),
              "pbrMetallicRoughness": {"metallicFactor": 1.0, "roughnessFactor": 1.0}}
        if mode != "OPAQUE":
            gm["alphaMode"] = mode
            if cutoff is not None:
                gm["alphaCutoff"] = round(cutoff, 4)
        idx = len(self.g.j["materials"])
        self.g.j["materials"].append(gm)

        def job(slot, name, kind, a):
            self.tex_jobs.append({"material": idx, "mi": mi, "slot": slot, "file": name, "kind": kind,
                                  "wrap": (WRAP.get((a or [0, 0])[0], 10497), WRAP.get((a or [0, 0])[1], 10497))})
        if m.get("color"):
            job("baseColorTexture", m["color"], "rgba" if mode != "OPAQUE" else "rgb", addr.get("color"))
        if m.get("normal"):
            job("normalTexture", m["normal"], "normal", addr.get("normal"))
        if m.get("orm"):
            orm = np.asarray(Image.open(os.path.join(shade.BAKED, m["orm"])).convert("RGB"), np.float32) / 255
            r, mt = orm[..., 1], orm[..., 2]
            if r.std() < 0.01 and mt.std() < 0.01:
                gm["pbrMetallicRoughness"].update(roughnessFactor=round(float(r.mean()), 4),
                                                  metallicFactor=round(float(mt.mean()), 4))
            else:
                job("metallicRoughnessTexture", m["orm"], "orm", addr.get("orm"))
        if m.get("emissive"):
            # A colour-table glow over most of an opaque surface is the inverted-_id-green slip (G = 0 picks the
            # pair's glowing second row): the Lich King's whole armour came out ice-blue. Leave that glow out (the
            # game-shader renderer doesn't draw emissive either); keep real glows (eyes, runes, see-through cards).
            share = 0.0
            try:
                e = np.asarray(Image.open(os.path.join(shade.BAKED, m["emissive"])).convert("RGB"), np.float32).max(2) / 255
                cov = uv_coverage(self.uvtris.get(mi) or [np.zeros((0, 3, 2), np.float32)], e.shape, addr.get("emissive"))
                share = float((e[cov] > 0.05).mean()) if cov.any() else 0.0
            except Exception:      # noqa: BLE001
                pass
            if share > 0.5 and mode != "BLEND":
                self.alpha_notes[mi] = (self.alpha_notes.get(mi, "") + f"; glow on {share:.0%} of it left out").lstrip("; ")
                self.log.append(f"{gm['name']}: colour-table glow covers {share:.0%} of the surface (inverted _id green?); "
                                f"left out")
            else:
                gm["emissiveFactor"] = [1.0, 1.0, 1.0]
                job("emissiveTexture", m["emissive"], "emissive", addr.get("emissive"))
        self.mat_index[mi] = idx
        return idx

    def encode(self, img, kind, dim):
        w, h = img.size
        if max(w, h) > dim:
            s = dim / max(w, h)
            img = img.resize((max(1, round(w * s)), max(1, round(h * s))), Image.LANCZOS)
        buf = BytesIO()
        if kind == "rgba":
            img.convert("RGBA").save(buf, "PNG", optimize=True)
            return buf.getvalue(), "image/png", img.size
        sub = 2 if kind in ("rgb", "emissive") else 0           # 4:4:4 for data maps (normal XY, roughness/metal)
        img.convert("RGB").save(buf, "JPEG", quality=88 if kind != "normal" else 90, subsampling=sub, optimize=True)
        return buf.getvalue(), "image/jpeg", img.size

    def build_textures(self, other_bytes):
        jobs = {}
        need_alpha = {jb["file"] for jb in self.tex_jobs if jb["kind"] == "rgba"}
        for jb in self.tex_jobs:                 # one image per baked file (with alpha if any material cuts it)
            if jb["kind"] == "rgb" and jb["file"] in need_alpha:
                jb["kind"] = "rgba"
            jobs.setdefault((jb["file"], jb["kind"]), {"jobs": [], "mis": set()})
            jobs[(jb["file"], jb["kind"])]["jobs"].append(jb)
            jobs[(jb["file"], jb["kind"])]["mis"].add(jb["mi"])
        total_area = sum(self.importance.values()) or 1.0
        imgs = []
        for (file, kind), d in jobs.items():
            img = Image.open(os.path.join(shade.BAKED, file))
            img.load()
            if kind == "emissive" and img.mode not in ("RGB", "L"):
                img = img.convert("RGB")
            dim = min(self.tex_max, max(img.size))
            data, mime, size = self.encode(img, kind, dim)
            share = sum(self.importance.get(mi, 0) for mi in d["mis"]) / total_area
            imgs.append({"file": file, "kind": kind, "img": img, "dim": dim, "data": data, "mime": mime, "size": size,
                         "share": share, "jobs": d["jobs"]})
        budget = self.target - other_bytes
        floor = 256
        while sum(len(x["data"]) for x in imgs) > budget:
            cands = [x for x in imgs if x["dim"] > floor]
            if not cands:
                if floor > 128:
                    floor = 128
                    continue
                break
            x = max(cands, key=lambda x: len(x["data"]) / (x["share"] + 0.03))
            x["dim"] //= 2
            x["data"], x["mime"], x["size"] = self.encode(x["img"], x["kind"], x["dim"])
        g = self.g
        for x in imgs:
            bv = g.view(x["data"])
            g.j["images"].append({"bufferView": bv, "mimeType": x["mime"], "name": f"{os.path.splitext(x['file'])[0]}_{x['kind']}"})
            img_i = len(g.j["images"]) - 1
            tex_by_wrap = {}
            for jb in x["jobs"]:
                if jb["wrap"] not in tex_by_wrap:
                    g.j["textures"].append({"sampler": g.sampler(*jb["wrap"]), "source": img_i})
                    tex_by_wrap[jb["wrap"]] = len(g.j["textures"]) - 1
                ref = {"index": tex_by_wrap[jb["wrap"]]}
                mat = g.j["materials"][jb["material"]]
                if jb["slot"] in ("baseColorTexture", "metallicRoughnessTexture"):
                    mat["pbrMetallicRoughness"][jb["slot"]] = ref
                else:
                    mat[jb["slot"]] = ref
        self.tex_report = [(x["file"], x["kind"], x["size"], len(x["data"])) for x in imgs]
        return sum(len(x["data"]) for x in imgs)

    # ---------------------------------------------------------------- meshes
    def build_meshes(self):
        g, sc = self.g, self.sc
        self.stats = {"verts": 0, "tris": 0, "winding_flipped": [], "w8_err": 0.0, "dropped": []}
        for minfo, mraw in zip(sc["models"], self.raw):
            if minfo["hidden"]:
                self.stats["dropped"].append(f"{minfo['slot']} (hidden: {'; '.join(minfo['hidden'])})")
                continue
            mdl = mraw["mdl"]
            attrs, shapes_on = minfo["attrs"], set(minfo.get("shapesOn") or [])
            nb = len(minfo["bones"])
            deform = [colmajor(d) for d in minfo["deform"]] if minfo.get("deform") else None
            # palette per model bone (+ "no bone"): node and inverse bind matrix
            pal_node, pal_ibm = [], []
            for i, gi in enumerate(minfo["bones"]):
                ibm = self.bind_inv[gi].copy() if gi >= 0 else np.eye(4)
                if deform:
                    ibm = ibm @ deform[i]
                pal_node.append(gi)
                pal_ibm.append(ibm)
            pal_node.append(-1)
            pal_ibm.append(np.eye(4))
            M8 = np.stack([self.palette(pal_node[j], pal_ibm[j]) for j in range(nb + 1)])
            prims, used = [], {}
            for k, me in enumerate(mdl["meshes"]):
                info = minfo["meshes"][k]
                mi = info["material"]
                mat = sc["materials"][mi] if mi >= 0 else None
                if mat is None or mat.get("missing") or mat.get("visible") is False:
                    why = "no material" if mat is None else ("missing material" if mat.get("missing") else mat.get("shader"))
                    self.stats["dropped"].append(f"{minfo['slot']} mesh {k} ({info['materialName']}: {why})")
                    continue
                ni, nv = int(me["indexCount"]), int(me["vertexCount"])
                idx = np.array(me["idx"][:ni], np.int64)
                for s in mdl["shapes"]:
                    if s["name"] not in shapes_on:
                        continue
                    for p in s["parts"]:
                        if p["mesh"] == k and p["count"]:
                            vals = p["values"].astype(np.int64)
                            if vals[:, 0].max() >= ni:
                                vals = vals - np.array([me["startIndex"], 0])
                            ok = (vals[:, 0] >= 0) & (vals[:, 0] < ni) & (vals[:, 1] < nv)
                            idx[vals[ok, 0]] = vals[ok, 1]
                ranges = []
                subs = me["submeshes"]
                for sub in subs:
                    if any((attrs.get(a) or {}).get("show") is False for a in sub["attrs"]):
                        continue
                    st, cnt = int(sub["start"]), int(sub["count"])
                    if st + cnt > ni:
                        st -= int(me["startIndex"])
                    ranges.append((st, cnt))
                if not subs:
                    ranges = [(0, ni)]
                if not ranges:
                    continue
                tri = np.concatenate([idx[s:s + c] for s, c in ranges])
                tri = tri[: len(tri) // 3 * 3]
                if not len(tri):
                    continue
                vidx, tri = np.unique(tri, return_inverse=True)
                tri = tri.reshape(-1, 3)
                pos = np.asarray(me["pos"], np.float64)[vidx]
                nrm = np.asarray(me["nrm"], np.float64)[vidx]
                uv = np.asarray(me["uv"], np.float32)[vidx, :2]
                col = np.asarray(me["col"], np.uint8)[vidx]
                bi = np.asarray(me["bi"], np.int64)[vidx]
                bw = np.asarray(me["bw"], np.float64)[vidx]
                bi = np.where((bi == 0xFFFF) | (bi >= nb), nb, bi)
                ln = np.linalg.norm(nrm, axis=1, keepdims=True)
                nrm = np.where(ln > 1e-8, nrm / np.where(ln > 1e-8, ln, 1), np.array([0, 1, 0.0]))
                # winding: front faces counter-clockwise (face normal along the vertex normals)
                p0, p1, p2 = pos[tri[:, 0]], pos[tri[:, 1]], pos[tri[:, 2]]
                fn = np.cross(p1 - p0, p2 - p0)
                agree = np.einsum("ij,ij->i", fn, nrm[tri].sum(1))
                area = np.linalg.norm(fn, axis=1) / 2
                if area.sum() < 1e-8:              # an "empty" model (every triangle collapsed), as mods use to hide parts
                    self.stats["dropped"].append(f"{minfo['slot']} mesh {k} (empty: no triangle has area)")
                    continue
                if (area * (agree < 0)).sum() > 0.5 * area.sum():
                    tri = tri[:, [0, 2, 1]]
                    self.stats["winding_flipped"].append(f"{minfo['slot']} mesh {k}")
                self.importance[mi] = self.importance.get(mi, 0) + float(area.sum())
                # the idle's first frame, skinned on the CPU with all 8 weights (as the viewer does)
                wsum = bw.sum(1)
                ph = np.c_[pos, np.ones(len(pos))]
                posed8 = np.einsum("vk,vkij,vj->vi", bw, M8[bi], ph)[:, :3]
                posed8 = np.where(wsum[:, None] > 0, posed8 / np.where(wsum > 0, wsum, 1)[:, None], pos)
                prim = {"_mi": mi, "mode": 4}
                self.all_prims.append(prim)
                self.uvtris.setdefault(mi, []).append(uv[tri])
                attrs_out = {}
                if self.static:
                    nmat = M8[bi][:, :, :3, :3]
                    pn = np.einsum("vk,vkij,vj->vi", bw, nmat, nrm)
                    pn = np.where(wsum[:, None] > 0, pn, nrm)
                    pn /= np.maximum(np.linalg.norm(pn, axis=1, keepdims=True), 1e-8)
                    pos_out, nrm_out = posed8 * self.scale, pn
                    self.posed_pts.append(pos_out)
                else:
                    pos_out, nrm_out = pos, nrm
                    joints, weights, posed4 = self.skin4(bi, bw, pal_node, pal_ibm, used, ph, M8)
                    err = np.linalg.norm(posed4 - posed8, axis=1).max() if len(pos) else 0
                    self.stats["w8_err"] = max(self.stats["w8_err"], float(err))
                    self.posed_pts.append(posed4 * self.scale)
                    prim["_joints"], prim["_weights"] = joints, weights
                attrs_out["POSITION"] = g.accessor(pos_out.astype(np.float32), 5126, "VEC3", 34962, minmax=True)
                attrs_out["NORMAL"] = g.accessor(nrm_out.astype(np.float32), 5126, "VEC3", 34962)
                attrs_out["TEXCOORD_0"] = g.accessor(uv, 5126, "VEC2", 34962)
                if mat.get("shader") in ("character.shpk", "characterlegacy.shpk") and (col[:, :3] < 255).any():
                    c = col.copy()
                    c[:, 3] = 255
                    attrs_out["COLOR_0"] = g.accessor(c, 5121, "VEC4", 34962, normalized=True)
                prim["attributes"] = attrs_out
                itype = (5123, np.uint16) if len(vidx) < 65535 else (5125, np.uint32)
                prim["indices"] = g.accessor(tri.reshape(-1).astype(itype[1]), itype[0], "SCALAR", 34963)
                prims.append(prim)
                self.stats["verts"] += len(vidx)
                self.stats["tris"] += len(tri)
            if not prims:
                continue
            mesh = {"name": f"{minfo['slot']}:{os.path.basename(minfo['request'])}", "primitives": prims}
            if not self.static:
                order = list(used.keys())
                remap = {nd: i for i, nd in enumerate(order)}
                ctype = (5121, np.uint8) if len(order) <= 256 else (5123, np.uint16)
                lut = np.zeros(len(g.j["nodes"]) + 1, np.int64)      # node -> joint index; lut[-1] (unused slot) = 0
                for nd, i in remap.items():
                    lut[nd] = i
                for p in prims:
                    j = lut[p.pop("_joints")]
                    p["attributes"]["JOINTS_0"] = g.accessor(j.astype(ctype[1]), ctype[0], "VEC4", 34962)
                    p["attributes"]["WEIGHTS_0"] = g.accessor(p.pop("_weights"), 5121, "VEC4", 34962, normalized=True)
                ibms = np.stack([used[nd].T for nd in order]).astype(np.float32)   # column-major
                ibms[:, 0:3, 3] = 0                                                # exact affine last row
                ibms[:, 3, 3] = 1
                g.j["skins"].append({"name": minfo["slot"], "joints": order, "skeleton": self.root,
                                     "inverseBindMatrices": g.accessor(ibms.reshape(-1, 16), 5126, "MAT4")})
            g.j["meshes"].append(mesh)
            nd = {"name": minfo["slot"], "mesh": len(g.j["meshes"]) - 1}
            if not self.static:
                nd["skin"] = len(g.j["skins"]) - 1
            g.j["scenes"][0]["nodes"].append(g.node(**nd))

    def palette(self, gi, ibm):
        """The joint matrix at the idle's first frame (model space, before the height scale)."""
        return (self.rest_world[gi] if gi >= 0 else np.eye(4)) @ ibm

    def skin4(self, bi, bw, pal_node, pal_ibm, used, ph, M8):
        """The 4 strongest influences per vertex (three.js skins with 4), merged per joint, as UNSIGNED_BYTE weights
        summing to exactly 255. Returns (joint node per slot, weights, posed position at the idle's first frame)."""
        n = len(bi)
        node_of = []
        for j in range(len(pal_node)):
            node = self.bone_node[pal_node[j]] if pal_node[j] >= 0 else self.anchor
            node_of.append(self.joint_for(node, pal_ibm[j], used))
        J = np.array(node_of, np.int64)[bi]              # (n, 8) joint nodes
        W = bw.copy()
        W[W < 0] = 0
        for a in range(8):                               # the same joint twice in one vertex: add up
            for b in range(a + 1, 8):
                same = (J[:, a] == J[:, b]) & (W[:, b] > 0)
                W[same, a] += W[same, b]
                W[same, b] = 0
        order = np.argsort(-W, axis=1, kind="stable")[:, :4]
        J4 = np.take_along_axis(J, order, 1)
        W4 = np.take_along_axis(W, order, 1)
        s = W4.sum(1)
        empty = s <= 1e-8
        W4[empty] = [1, 0, 0, 0]
        J4[empty, 0] = self.joint_for(self.anchor, np.eye(4), used)
        W4 = W4 / W4.sum(1, keepdims=True)
        Q = np.floor(W4 * 255 + 0.5).astype(np.int64)
        Q[:, 0] += 255 - Q.sum(1)
        bad = Q[:, 0] < 0                                # rounding pushed the top weight negative (never in practice)
        if bad.any():
            Q[bad] = [255, 0, 0, 0]
        J4 = np.where(Q > 0, J4, -1)                     # unused slots: joint 0 of the skin after remapping
        # CPU check with the quantized 4 weights
        Mn = {nd: self.palette_node(nd, used[nd]) for nd in set(J4.reshape(-1).tolist()) if nd in used}
        posed = np.zeros((n, 3))
        for slot in range(4):
            w = Q[:, slot] / 255.0
            for nd in np.unique(J4[:, slot]):
                sel = (J4[:, slot] == nd) & (w > 0)
                if sel.any():
                    posed[sel] += w[sel, None] * (ph[sel] @ Mn[int(nd)].T)[:, :3]
        return J4, Q.astype(np.uint8), posed

    def palette_node(self, nd, ibm):
        gi = self.node_bone.get(nd, -1)
        return (self.rest_world[gi] if gi >= 0 else np.eye(4)) @ ibm

    def run(self, out):
        t0 = time.time()
        self.build_skeleton()
        self.build_meshes()
        for prim in self.all_prims:                      # materials once every mesh using them is known
            prim["material"] = self.material(prim.pop("_mi"))
        self.build_animation()
        other = len(self.g.bin) + 60000
        tex = self.build_textures(other)
        pts = np.vstack(self.posed_pts) if self.posed_pts else np.zeros((1, 3))
        self.bbox = (pts.min(0), pts.max(0))
        self.g.j["asset"]["extras"] = {"height": float(self.bbox[1][1] - self.bbox[0][1])}
        size = self.g.write(out)
        self.result = {"bytes": size, "textures": tex, "seconds": round(time.time() - t0, 1)}
        return self.result

# ------------------------------------------------------------------------------------------------ poster (game shaders)


def _gs_render_module():
    spec = importlib.util.spec_from_file_location("gs_render", os.path.join(PMPV, "tools", "gs_render.py"))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def poster(sc, bbox, out_webp, size=(480, 640), yaw=-35.0, ss=2):
    """Three-quarter front view in PMP Viewer's game-shader renderer (apps/xivrender), idle pose, rendered at ss x
    size over black and over white; alpha from the difference, so the background comes out transparent."""
    gs = _gs_render_module()
    world, deltas = gs.pose_deltas(sc, "idle", 0.0)
    G = np.diag([sc.get("scale") or 1.0] * 3 + [1.0])
    models = []
    for m, r in zip(sc["models"], sc["render"]["models"]):
        if m["hidden"]:
            continue
        deform = [colmajor(d) for d in m["deform"]] if m.get("deform") else None
        bones = []
        for i, gi in enumerate(m["bones"]):
            pal = G @ (deltas[gi] if gi >= 0 else np.eye(4))
            if deform:
                pal = pal @ deform[i]
            bones.append(pal.T.ravel().tolist())
        desc = dict(Id=f"{m['slot']}", Mdl=r["mdl"], Materials=r["materials"], Stains=r.get("stains") or [], Bones=bones,
                    HiddenAttributes=[a for a, v in m["attrs"].items() if v.get("show") is False], Shapes=m.get("shapesOn") or [])
        if r.get("decal"):
            desc.update(Decal=r["decal"], DecalColor=r["decalColor"])
        models.append(desc)
    lo, hi = bbox
    w, h = size[0] * ss, size[1] * ss
    fov = 30.0
    top, bottom = hi[1] + 0.02, min(0.0, lo[1])
    target = np.array([0.0, (top + bottom) / 2, 0.0])
    half_h = (top - bottom) / 2 * 1.04
    radius = float(max(np.abs(lo[[0, 2]]).max(), np.abs(hi[[0, 2]]).max()))
    tf = math.tan(math.radians(fov / 2))
    dist = max(half_h / tf, radius * 1.04 / (tf * w / h) + radius) * 0.8
    t = math.radians(yaw)
    corners = np.array([[x, y, z] for x in (lo[0], hi[0]) for y in (bottom, top) for z in (lo[2], hi[2])])
    for _ in range(60):          # back off until every corner of the posed bounds is inside 92% of the frame
        eye = target + np.array([math.sin(t) * dist, 0.04 * dist, math.cos(t) * dist])
        f = (target - eye) / np.linalg.norm(target - eye)
        r = np.cross(f, [0, 1, 0])
        r /= np.linalg.norm(r)
        u = np.cross(r, f)
        rel = corners - eye
        z = rel @ f
        ndc_x = (rel @ r) / z / (tf * w / h)
        ndc_y = (rel @ u) / z / tf
        if np.abs(ndc_x).max() < 0.92 and np.abs(ndc_y).max() < 0.94:
            break
        dist *= 1.03
    az, el = math.radians(31), math.radians(46)
    env = dict(gs.ENVS["day"], LightDir=[math.sin(az) * math.cos(el), math.sin(el), math.cos(az) * math.cos(el)],
               Ao=True, AoSamples=8)
    shots = []
    for name, bg in (("black", [0.0, 0.0, 0.0]), ("white", [1.0, 1.0, 1.0])):
        png = os.path.join(WORK, f"poster_{name}.png")
        scene = dict(Width=w, Height=h, Camera=dict(Eye=eye.tolist(), Target=target.tolist(), FovY=fov),
                     Env=dict(env, Background=bg), Redirects=dict(sc["render"]["redirects"]), Models=models,
                     Customize=sc["render"].get("customize") or {}, Output="final", OutFile=png)
        sp = os.path.join(WORK, f"poster_scene_{name}.json")
        with open(sp, "w") as f:
            json.dump(scene, f)
        if os.path.exists(png):
            os.remove(png)
        r = subprocess.run([gs.XIVRENDER, game.sqpack(), "--scene", sp], capture_output=True, text=True)
        if not os.path.exists(png):
            raise RuntimeError("xivrender wrote nothing: " + (r.stdout + r.stderr)[-800:])
        shots.append(np.asarray(Image.open(png).convert("RGB"), np.float32) / 255)
    b, wt = shots
    corner_px = lambda im: np.median(np.stack([im[0, 0], im[0, -1], im[-1, 0], im[-1, -1]]), 0)   # noqa: E731
    bb, bw = corner_px(b), corner_px(wt)             # the background as the renderer wrote it (white comes out grey)
    alpha = np.clip(1 - ((wt - b) / np.maximum(bw - bb, 1e-3)).mean(2), 0, 1)
    alpha[alpha < 3 / 255] = 0
    rgb = np.clip((b - (1 - alpha)[..., None] * bb) / np.maximum(alpha, 1e-4)[..., None], 0, 1)
    # downsample premultiplied
    pm = np.dstack([rgb * alpha[..., None], alpha])
    pm = pm.reshape(size[1], ss, size[0], ss, 4).mean((1, 3))
    a = pm[..., 3]
    rgb = np.where(a[..., None] > 0, pm[..., :3] / np.maximum(a, 1e-4)[..., None], 0)
    img = Image.fromarray(np.dstack([np.clip(rgb, 0, 1), a]).__mul__(255).round().astype(np.uint8), "RGBA")
    img.save(out_webp, "WEBP", quality=88, method=6)
    return out_webp

# ------------------------------------------------------------------------------------------------ driver


def export_one(ch, out_glb, poster_path=None, static=False, target_mb=6.0):
    print(f"== {ch['slug']}: resolving", flush=True)
    t0 = time.time()
    sc, raw, spec = resolve_character(ch)
    for p in sc["problems"]:
        if p["level"] in ("error", "warn"):
            print(f"   {p['level']:5} {p['text'][:200]}")
    ex = Exporter(sc, raw, static=static, target_mb=target_mb)
    res = ex.run(out_glb)
    lo, hi = ex.bbox
    st = ex.stats
    print(f"   {out_glb}: {res['bytes'] / 1048576:.2f} MB (textures {res['textures'] / 1048576:.2f} MB), "
          f"{st['verts']} vertices, {st['tris']} triangles, {len(ex.g.j['materials'])} materials, "
          f"height {hi[1] - lo[1]:.3f} m (y {lo[1]:.3f}..{hi[1]:.3f}), x {lo[0]:.2f}..{hi[0]:.2f}, z {lo[2]:.2f}..{hi[2]:.2f}")
    if not static:
        print(f"   idle: {ex.anim and ex.anim.get('name')} {ex.anim and ex.anim.get('frames')} frames "
              f"@ {ex.anim and ex.anim.get('fps'):.0f} fps, {ex.anim and ex.anim.get('channels')} channels; "
              f"4-weight vs 8-weight skinning, largest offset {st['w8_err'] * 1000:.1f} mm")
    if st["winding_flipped"]:
        print("   winding flipped:", ", ".join(st["winding_flipped"]))
    if st["dropped"]:
        print("   left out:", "; ".join(st["dropped"])[:600])
    for s in NOTES["substituted"]:
        print("   stand-in:", s)
    for s in sorted(set(NOTES["missing"])):
        print("   missing (not taken from the collection):", s)
    for line in ex.log[:10]:
        print("   note:", line)
    for mi, gi in ex.mat_index.items():
        m, gm = sc["materials"][mi], ex.g.j["materials"][gi]
        print(f"   mat {gm['name'][:44]:44} {m.get('shader', '')[:22]:22} {gm.get('alphaMode', 'OPAQUE'):6} "
              f"{gm.get('alphaCutoff', ''):<6} {'2s' if gm['doubleSided'] else '1s'} "
              f"{ex.alpha_notes.get(mi, '')}")
    for f, k, sz, nbytes in sorted(ex.tex_report, key=lambda x: -x[3])[:8]:
        print(f"   tex {k:8} {sz[0]}x{sz[1]} {nbytes / 1024:.0f} KB  {f}")
    entry = {"slug": ch["slug"], "title": ch.get("title") or ch["slug"], "kind": ch.get("kind", "mod"),
             "file": os.path.basename(out_glb), "poster": None, "bytes": res["bytes"],
             "height": round(float(hi[1] - lo[1]), 3), "animated": not static and bool(ex.anim and ex.anim.get("channels")),
             "animation": "idle" if (not static and ex.anim and ex.anim.get("channels")) else None}
    if poster_path:
        try:
            poster(sc, ex.bbox, poster_path)
            entry["poster"] = os.path.basename(poster_path)
            print(f"   poster {poster_path}")
        except Exception as e:      # noqa: BLE001
            print(f"   poster failed: {e}")
    print(f"   done in {time.time() - t0:.0f} s", flush=True)
    return entry


def write_manifest(entries):
    path = os.path.join(SITE_MODELS, "manifest.json")
    old = []
    if os.path.exists(path):
        try:
            old = json.load(open(path, encoding="utf-8"))
        except ValueError:
            old = []
    by = {e["slug"]: e for e in old}
    for e in entries:
        by[e["slug"]] = e
    order = [c["slug"] for c in CHARACTERS]
    out = sorted(by.values(), key=lambda e: order.index(e["slug"]) if e["slug"] in order else 99)
    out = [e for e in out if os.path.exists(os.path.join(SITE_MODELS, e["file"]))]
    with open(path, "w", encoding="utf-8") as f:
        json.dump(out, f, indent=2)
    print("manifest:", path, [e["slug"] for e in out])


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("mod", nargs="?")
    ap.add_argument("out", nargs="?")
    ap.add_argument("--all", action="store_true")
    ap.add_argument("--only", nargs="+")
    ap.add_argument("--no-poster", action="store_true")
    ap.add_argument("--poster")
    ap.add_argument("--static", action="store_true", help="bake the idle's first frame into the vertices")
    ap.add_argument("--target-mb", type=float, default=5.6, help="size budget in MiB (5.6 MiB = 5.9 MB)")
    ap.add_argument("--find-items")
    ap.add_argument("--race")
    ap.add_argument("--face", type=int)
    ap.add_argument("--hair", type=int)
    ap.add_argument("--gear", action="append", default=[])
    ap.add_argument("--set", action="append", default=[])
    a = ap.parse_args()
    os.makedirs(WORK, exist_ok=True)
    if a.find_items:
        for it in app.api_items({"q": a.find_items}):
            print(f"{it['slot']:4} {it['set']:5}.{it['variant']:<3} {it['name']}")
        return
    try:
        if a.all or a.only:
            os.makedirs(SITE_MODELS, exist_ok=True)
            entries = []
            for ch in CHARACTERS:
                if a.only and ch["slug"] not in a.only:
                    continue
                if not a.only and ch.get("hold"):
                    continue
                out = os.path.join(SITE_MODELS, ch["slug"] + ".glb")
                pp = None if a.no_poster else os.path.join(SITE_MODELS, ch["slug"] + ".webp")
                try:
                    e = export_one(ch, out, pp, static=a.static, target_mb=a.target_mb)
                    old_poster = os.path.join(SITE_MODELS, ch["slug"] + ".webp")
                    if e["poster"] is None and a.no_poster and os.path.exists(old_poster):
                        e["poster"] = os.path.basename(old_poster)      # keep the poster made earlier
                    entries.append(e)
                except Exception as e:      # noqa: BLE001
                    import traceback
                    traceback.print_exc()
                    print(f"!! {ch['slug']} failed: {e}")
            write_manifest(entries)
            return
        if not a.mod or not a.out:
            ap.error("give <mod.pmp | vanilla> <out.glb>, or --all / --only")
        ch = {"slug": os.path.splitext(os.path.basename(a.out))[0], "kind": "vanilla" if a.mod == "vanilla" else "mod",
              "mod": None if a.mod == "vanilla" else os.path.abspath(a.mod), "race": a.race, "face": a.face, "hair": a.hair,
              "set": a.set, "gear": {}}
        for gs_ in a.gear:
            slot, val = gs_.split("=", 1)
            ch["gear"][slot] = [int(x) for x in val.split(".")] if val not in ("", "none") else None
        export_one(ch, os.path.abspath(a.out), a.poster, static=a.static, target_mb=a.target_mb)
    finally:
        try:
            game.SERVE.close()
        except Exception:      # noqa: BLE001
            pass


if __name__ == "__main__":
    main()
