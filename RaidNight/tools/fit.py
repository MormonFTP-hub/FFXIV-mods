"""Fit a character's look to their Lodestone full-body picture: hair and skin colour, hairstyle, and whether the head
piece is hidden. Used by characters.py; run on its own to measure it:

    python -P -E fit.py synth            stand-in pictures rendered from the owner's Glamourer designs (exact truth)
    python -P -E fit.py real <id> ...    real Lodestone characters -> work/fit/real.json (the sheet is made from it)

How: the Lodestone picture is a standard render (same pose, camera fitted to the body, same backdrop for everyone).
The character is rendered with PMP Viewer's game-shader renderer in the idle pose from a fixed front camera (the
"canonical" frame); the picture's figure (found against the shared backdrop) is fitted onto the render's body below
the neck (scale + shift), so the head region lines up. Then:
  - head piece: the head region of the picture against the render with and without the head piece (shape and colour)
  - colours: the picture's pixels under the render's hair and face masks, mapped from Lodestone's lighting to the
    renderer's with a fixed per-channel gain (measured once on gear, whose colours are known), divided by the
    renderer's shading of the palette colour, and matched to the clan's palette in Lab
  - hairstyle: every hairstyle of the race rendered once (cached), its hair mask compared with the picture's
    hair-coloured pixels around the head
Each result carries a confidence (margin between the best and second-best candidate).
"""
import json
import math
import os
import re
import subprocess
import sys
import time
import urllib.request

import numpy as np
from PIL import Image, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import characters as K  # noqa: E402

E, C, M, dyes = K.E, K.C, K.M, K.dyes
FIT = os.path.join(E.WORK, "fit")
CANDS = os.path.join(FIT, "cands")
W, H = 440, 600                     # canonical frame (Lodestone's 880 x 1200 halved)
BG = [1.0, 0.0, 1.0]                # magenta backdrop: exact figure masks
FOV = 20.0
# Lodestone lighting -> renderer lighting, per channel in linear light (measured on gear by `fit.py calib`)
GAIN = np.array([1.095, 1.057, 0.975])    # median of 7 real characters (fit.py real), 2026-11-29
_gs = None


def gs():
    global _gs
    if _gs is None:
        _gs = E._gs_render_module()
    return _gs

# ------------------------------------------------------------------------------------------------ pictures


def portrait(cid):
    """The Lodestone full-body picture (880 x 1200), cached next to the page."""
    path = os.path.join(K.CACHE, f"{cid}_portrait.jpg")
    if os.path.exists(path) and time.time() - os.path.getmtime(path) < K.CACHE_HOURS * 3600:
        return path
    page = K.fetch(f"{K.LODESTONE}/lodestone/character/{cid}/", f"{cid}.html")
    m = re.search(r'character__detail__image"><a href="([^"]+)"', page)
    if not m:
        raise ValueError("no full-body picture on the Lodestone page")
    wait = 1.0 - (time.time() - K._last[0])
    if wait > 0:
        time.sleep(wait)
    req = urllib.request.Request(m.group(1), headers={"User-Agent": K.UA})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            data = r.read()
    finally:
        K._last[0] = time.time()
    with open(path + ".part", "wb") as f:
        f.write(data)
    os.replace(path + ".part", path)
    return path


def lin(a):
    a = np.asarray(a, np.float64)
    return np.where(a <= 0.04045, a / 12.92, ((a + 0.055) / 1.055) ** 2.4)


def lab(rgb_lin):
    x = np.asarray(rgb_lin, np.float64) @ np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722],
                                                     [0.0193, 0.1192, 0.9505]]).T / np.array([0.9505, 1.0, 1.089])
    f = np.where(x > 0.008856, np.cbrt(x), 7.787 * x + 16 / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)


_plate = None


def plate():
    """The Lodestone backdrop (same for everyone): per pixel, the median of the cached pictures where that pixel is
    plainly backdrop (blue). NaN where no picture shows it."""
    global _plate
    if _plate is not None:
        return _plate
    p = os.path.join(FIT, "plate.npy")
    files = sorted(f for f in os.listdir(K.CACHE) if f.endswith("_portrait.jpg"))
    if os.path.exists(p) and len(files) <= int(np.load(p + ".n.npy")):
        _plate = np.load(p)
        return _plate
    stack = []
    for f in files:
        a = np.asarray(Image.open(os.path.join(K.CACHE, f)).convert("RGB").resize((880, 1200)), np.float32)
        bg = (a[..., 2] > a[..., 0] + 30) & (a[..., 2] > a[..., 1] + 6)
        stack.append(np.where(bg[..., None], a, np.nan))
    _plate = np.nanmedian(np.stack(stack), 0) if stack else np.full((1200, 880, 3), np.nan, np.float32)
    os.makedirs(FIT, exist_ok=True)
    np.save(p, _plate)
    np.save(p + ".n.npy", np.array(len(files)))
    return _plate


def figure_mask(img):
    """Figure pixels of an 880 x 1200 Lodestone picture: far from the backdrop plate (or not backdrop-blue where the
    plate is unknown), opened and closed to drop stars and specks."""
    a = np.asarray(img, np.float32)
    pl = plate()
    known = ~np.isnan(pl[..., 0])
    diff = np.abs(a - np.nan_to_num(pl)).max(2)
    blue = (a[..., 2] > a[..., 0] + 30) & (a[..., 2] > a[..., 1] + 6)
    fg = np.where(known, diff > 30, ~blue)
    m = Image.fromarray(fg.astype(np.uint8) * 255)
    m = m.filter(ImageFilter.MinFilter(3)).filter(ImageFilter.MaxFilter(3))      # open: stars
    m = m.filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.MinFilter(5))      # close: holes
    return np.asarray(m) > 127

# ------------------------------------------------------------------------------------------------ rendering


def resolve(spec):
    """The scene for the game-shader renderer only: no texture bake (fast); dyed gear materials written as files and
    redirected, so the renderer shows the dyes (its own dye call misses Dawntrail's staining templates)."""
    with dyes.slots({s: g[2:4] for s, g in (spec.get("gear") or {}).items() if g and len(g) > 2}):
        E._CAPTURE.clear()
        sc, _ = E.resolve.character(None, dict(spec, collection=False), dry=True)
        applied = list(dyes.APPLIED)
    sc["_dyed"] = {gp: f for gp, st, ok, local in applied if ok and (f := dyes.dyed_file(local, st))}
    return sc


def camera(sc, size=(W, H), fov=FOV, zoom=1.0, shift=(0.0, 0.0)):
    """Front camera fitted to the base skeleton (hair, hat and face skeletons left out, so every hairstyle and head
    piece of a race is framed the same)."""
    sk = sc["skeleton"]
    world = [E.colmajor(w) for w, src in zip(sk["world"], sk["source"]) if src == "base"]
    top = max(w[1, 3] for w in world) * (sc.get("scale") or 1.0)
    cy = top * 0.53 + shift[1]
    half = top * 0.62 / zoom
    dist = half / math.tan(math.radians(fov / 2))
    return dict(Eye=[shift[0], cy, dist], Target=[shift[0], cy, 0.0], FovY=fov), top


def render(sc, out, skip=(), size=(W, H), fov=FOV, zoom=1.0, shift=(0.0, 0.0)):
    """The scene in the idle pose from the canonical front camera on the magenta backdrop -> (RGB float array, mask)."""
    g = gs()
    world, deltas = g.pose_deltas(sc, "idle", 0.0)
    G = np.diag([sc.get("scale") or 1.0] * 3 + [1.0])
    models = []
    for m, r in zip(sc["models"], sc["render"]["models"]):
        if m["hidden"] or m["slot"] in skip:
            continue
        deform = [E.colmajor(d) for d in m["deform"]] if m.get("deform") else None
        bones = []
        for i, gi in enumerate(m["bones"]):
            pal = G @ (deltas[gi] if gi >= 0 else np.eye(4))
            if deform:
                pal = pal @ deform[i]
            bones.append(pal.T.ravel().tolist())
        desc = dict(Id=m["slot"], Mdl=r["mdl"], Materials=r["materials"], Stains=r.get("stains") or [], Bones=bones,
                    HiddenAttributes=[a for a, v in m["attrs"].items() if v.get("show") is False], Shapes=m.get("shapesOn") or [])
        if r.get("decal"):
            desc.update(Decal=r["decal"], DecalColor=r["decalColor"])
        models.append(desc)
    if sc.get("_dyed"):                         # dyed materials come from files; don't let the renderer dye again
        for d in models:
            d["Stains"] = []
    cam, _ = camera(sc, size, fov, zoom, shift)
    az, el = math.radians(31), math.radians(46)
    env = dict(g.ENVS["day"], LightDir=[math.sin(az) * math.cos(el), math.sin(el), math.cos(az) * math.cos(el)],
               Ao=True, AoSamples=8, Background=BG)
    scene = dict(Width=size[0], Height=size[1], Camera=cam, Env=env, Redirects=dict(sc["render"]["redirects"], **sc.get("_dyed", {})),
                 Models=models, Customize=sc["render"].get("customize") or {}, Output="final", OutFile=out)
    a = _serve(scene)
    if a is None:                                # no renderer server: one process per frame
        sp = out + ".json"
        with open(sp, "w") as f:
            json.dump(scene, f)
        if os.path.exists(out):
            os.remove(out)
        subprocess.run([g.XIVRENDER, E.game.sqpack(), "--scene", sp], capture_output=True, text=True)
        os.remove(sp)
        a = np.asarray(Image.open(out).convert("RGB"), np.float32) / 255
    elif out:
        Image.fromarray((a * 255).round().astype(np.uint8)).save(out)
    bgc = a[0, 0]
    return a, np.abs(a - bgc).max(2) > 0.02

_port = [None]


def _serve(scene):
    """One frame from a long-running renderer (PMP Viewer's xivrender --serve, started once): POST /scene, then
    /frame. Returns RGB floats, or None if the server can't be used."""
    import struct
    import urllib.error
    try:
        if _port[0] is None:
            _port[0] = E.game.RENDER.ensure()
        base = f"http://127.0.0.1:{_port[0]}"
        req = urllib.request.Request(base + "/scene", data=json.dumps(scene).encode(), method="POST")
        urllib.request.urlopen(req, timeout=120).read()
        j = json.dumps({"width": scene["Width"], "height": scene["Height"], "camera": scene["Camera"], "env": scene["Env"],
                        "format": "rgba"}).encode()
        req = urllib.request.Request(base + "/frame", data=struct.pack("<i", len(j)) + j, method="POST")
        with urllib.request.urlopen(req, timeout=120) as r:
            w, h = int(r.headers["X-Width"]), int(r.headers["X-Height"])
            rgba = np.frombuffer(r.read(), np.uint8).reshape(h, w, 4)
        return rgba[..., :3].astype(np.float32) / 255
    except (OSError, urllib.error.URLError, RuntimeError, KeyError, ValueError):
        _port[0] = None
        return None


# ------------------------------------------------------------------------------------------------ alignment


def bbox(mask):
    ys, xs = np.nonzero(mask)
    return xs.min(), ys.min(), xs.max(), ys.max()


def align(pmask, rmask, neck_row):
    """Affine (scale s, shift) taking picture pixels (880 x 1200) to canonical pixels (440 x 600), fitted on the body
    below the neck at 1/4 resolution. Returns (s, tx, ty) for canonical = s * picture + t, and the body IoU."""
    ps = np.asarray(Image.fromarray(pmask.astype(np.uint8) * 255).resize((220, 300), Image.BILINEAR)) > 127
    rs = np.asarray(Image.fromarray(rmask.astype(np.uint8) * 255).resize((220, 300), Image.BILINEAR)) > 127
    body = np.zeros_like(rs)
    body[int(neck_row / 2) + 4:, :] = True
    px0, _, px1, py1 = bbox(ps)
    rx0, _, rx1, ry1 = bbox(rs & body)
    pcx, rcx = (ps[int(py1 * 0.7):].nonzero()[1]).mean(), (rs[int(ry1 * 0.7):].nonzero()[1]).mean()
    best = (-1, None)
    target = rs & body
    for s in np.linspace(0.8, 1.25, 46):
        a, c = 1 / s, pcx - rcx / s
        f = py1 - ry1 / s
        warped = np.asarray(Image.fromarray(ps.astype(np.uint8) * 255).transform(
            (220, 300), Image.AFFINE, (a, 0, c, 0, a, f), Image.NEAREST)) > 127
        for dy in range(-6, 7, 2):
            for dx in range(-6, 7, 2):
                w = np.roll(np.roll(warped, dy, 0), dx, 1) & body
                iou = (w & target).sum() / max(1, (w | target).sum())
                if iou > best[0]:
                    best = (iou, (s, dx, dy, a, c, f))
    iou, (s, dx, dy, a, c, f) = best
    # picture (880) -> small (/4) -> canonical small: x_s = s * (x/4 - c... ) ; written as canonical(440) = S * picture + T
    S = s / 2
    tx = 2 * (dx - s * c)
    ty = 2 * (dy - s * f)
    return (S, tx, ty), float(iou)


def warp(img, T, size=(W, H), resample=Image.BILINEAR):
    S, tx, ty = T
    return img.transform(size, Image.AFFINE, (1 / S, 0, -tx / S, 0, 1 / S, -ty / S), resample)

# ------------------------------------------------------------------------------------------------ the fit


def neck_row(sc):
    """Canonical row of the neck (j_kubi), from the skeleton and the camera."""
    names = sc["skeleton"]["names"]
    world = [E.colmajor(w) for w in sc["skeleton"]["world"]]
    y = world[names.index("j_kubi")][1, 3] * (sc.get("scale") or 1.0) if "j_kubi" in names else None
    cam, top = camera(sc)
    if y is None:
        y = top * 0.85
    half = cam["Eye"][2] * math.tan(math.radians(FOV / 2))
    return int(round(H / 2 - (y - cam["Eye"][1]) / half * (H / 2)))


def erode(mask, n):
    return np.asarray(Image.fromarray(mask.astype(np.uint8) * 255).filter(ImageFilter.MinFilter(2 * n + 1))) > 127


def robust_colour(px):
    """Median colour of the middle half by brightness (drops shine and deep shadow)."""
    if len(px) < 8:
        return None
    l = px.mean(1)
    lo, hi = np.percentile(l, 25), np.percentile(l, 75)
    sel = px[(l >= lo) & (l <= hi)]
    return np.median(sel if len(sel) else px, 0)


def nearest(kind, clan, female, observed_gs_lin, shading):
    """Palette index whose colour, shaded like the renderer shades that part, is nearest the observation (Lab)."""
    render, _ = C._part(kind, clan, female)
    pal = lin(render.astype(np.float64) / 255)
    d = np.linalg.norm(lab(pal * shading) - lab(observed_gs_lin), axis=1)
    order = np.argsort(d)
    return int(order[0]), float(d[order[0]]), float(d[order[1]] - d[order[0]]), d


def hair_candidates(race):
    paths = [f"chara/human/{race}/obj/hair/h{i:04d}/model/{race}h{i:04d}_hir.mdl" for i in range(1, 300)]
    return [i for i, ok in zip(range(1, 300), E.game.exists(*paths)) if ok]


def candidate_masks(race, clan):
    """Hair mask (canonical frame, no head piece, smallclothes) of every hairstyle of the race, cached on disk."""
    path = os.path.join(CANDS, f"{race}.npz")                    # hair shapes don't depend on the clan
    if os.path.exists(path):
        z = np.load(path)
        return {int(k[1:]): z[k] for k in z.files}
    os.makedirs(CANDS, exist_ok=True)
    out = {}
    base = {"subject": "character", "race": race, "clan": clan, "face": 1, "gear": {}}
    _, ref_mask = render(resolve(dict(base, hair=1)), os.path.join(CANDS, "tmp_nohair.png"), skip=("hair",))
    for h in hair_candidates(race):
        sc = resolve(dict(base, hair=h))
        if sc.get("hairId") != h:
            continue
        _, m = render(sc, os.path.join(CANDS, "tmp.png"))
        out[h] = m & ~ref_mask
    np.savez_compressed(path, **{f"h{k}": v for k, v in out.items()})
    return out


def fit(spec, picture_path, hairstyles=True, gain=None):
    """spec: the Lodestone build (race, clan, gear with dyes; default face and hair). Returns a dict with the fitted
    look and confidences, plus debug arrays."""
    gain = GAIN if gain is None else np.asarray(gain)
    race, clan = spec["race"], spec["clan"]
    female = M.GENDER_RACE[race][0] == "Female"
    known = dict(spec, hairIndex=50, skinIndex=20)          # render with known palette entries to measure shading
    nohat = dict(known, gear={k: v for k, v in (spec.get("gear") or {}).items() if k != "met"})
    sc_full = resolve(known)
    sc_nohat = resolve(nohat)
    tmp = os.path.join(FIT, "tmp")
    os.makedirs(tmp, exist_ok=True)
    full, m_full = render(sc_full, os.path.join(tmp, "full.png"))
    bare, m_bare = render(sc_nohat, os.path.join(tmp, "nohat.png"))
    nohair, m_nohair = render(sc_nohat, os.path.join(tmp, "nohair.png"), skip=("hair",))
    noface, m_noface = render(sc_nohat, os.path.join(tmp, "noface.png"), skip=("face",))
    hair_m = m_bare & (np.abs(bare - nohair).max(2) > 0.03)
    face_m = m_bare & (np.abs(bare - noface).max(2) > 0.03) & ~hair_m
    hat_m = m_full & (np.abs(full - bare).max(2) > 0.03)
    nk = neck_row(sc_nohat)

    pic = Image.open(picture_path).convert("RGB").resize((880, 1200))
    pmask = figure_mask(pic)
    T, body_iou = align(pmask, m_nohair, nk)
    pa = np.asarray(warp(pic, T), np.float32) / 255
    pm = np.asarray(warp(Image.fromarray(pmask.astype(np.uint8) * 255), T, resample=Image.NEAREST)) > 127
    res = {"bodyIoU": round(body_iou, 3), "neck": nk}
    # light calibration sample: gear pixels below the neck, renderer / picture per channel (linear)
    gear_px = erode(m_full & ~hair_m & ~face_m & ~hat_m & pm, 3)
    gear_px[:nk + 10, :] = False
    a, b = lin(full)[gear_px], lin(pa)[gear_px]
    ok = (a.min(1) > 0.01) & (b.min(1) > 0.01)
    if ok.sum() > 200:
        res["gain"] = [round(float(x), 3) for x in np.median(a[ok] / b[ok], 0)]

    # head piece shown or hidden: the head region (above the neck) against both renders
    head = np.zeros_like(pm)
    head[:nk + 4, :] = True
    has_hat = "met" in (spec.get("gear") or {}) and hat_m.sum() > 30
    show_hat = has_hat
    if has_hat:
        def iou(a, b):
            return (a & b & head).sum() / max(1, ((a | b) & head).sum())
        only = hat_m & ~m_bare                                  # where only the head piece would be
        pl = lin(pa) * gain
        cdiff = lambda img: float(np.abs(lab(pl[only]) - lab(lin(img[only]))).mean()) if only.sum() > 20 else 0.0  # noqa: E731
        s_with, s_without = iou(pm, m_full), iou(pm, m_bare)
        # outside the bare head the head piece adds figure pixels: does the picture have figure there?
        cover = float(pm[only].mean()) if only.sum() > 20 else 0.5
        show_hat = bool(s_with >= s_without - 0.01 and cover > 0.45) or (cover > 0.7)
        res["hat"] = {"show": show_hat, "iouWith": round(float(s_with), 3), "iouWithout": round(float(s_without), 3),
                      "cover": round(cover, 3), "confidence": round(abs(cover - 0.5) * 2, 3)}

    # colours: the picture's pixels under the render's hair / face masks (Lodestone light -> renderer light by the
    # gain), matched by re-rendering: start from known palette entries, take the renderer's shading of the current
    # entry (rendered / palette colour, same pixels, same statistic), pick the entry that shading maps nearest the
    # observation, render that one, repeat until it settles
    pl = lin(pa) * gain
    no_hat = np.zeros_like(hat_m)

    def colours(spec_bare, hair_mask, face_mask, start):
        idx = dict(start)
        out = {}
        for _ in range(4):
            img, _m = render(resolve(dict(spec_bare, hairIndex=idx["hair"], skinIndex=idx["skin"])), None)
            rl = lin(img)
            changed = False
            for kind, mask in (("hair", hair_mask), ("skin", face_mask)):
                if mask.sum() <= 12:
                    out[kind] = None
                    continue
                obs, ren = robust_colour(pl[mask]), robust_colour(rl[mask])
                render_pal, _ = C._part(kind, clan, female)
                shading = ren / np.maximum(lin(render_pal[idx[kind]] / 255.0), 1e-4)
                i, d, margin, _ = nearest(kind, clan, female, obs, shading)
                out[kind] = {"index": i, "dE": round(d, 1), "margin": round(margin, 2), "pixels": int(mask.sum()),
                             "shading": shading}
                changed |= i != idx[kind]
                idx[kind] = i
            if not changed:
                break
        return out, idx

    visible_hair = erode(hair_m & pm & ~(hat_m if show_hat else no_hat), 1)
    face_px = erode(face_m & pm, 2)
    out, idx = colours(nohat, visible_hair, face_px, {"hair": 50, "skin": 20})

    # hairstyle: hair-coloured pixels of the picture around the head against each candidate's hair mask
    if hairstyles and out.get("hair") and not show_hat:
        cands = candidate_masks(race, clan)
        render_pal, _ = C._part("hair", clan, female)
        ref = lab(lin(render_pal[out["hair"]["index"]] / 255.0) * out["hair"]["shading"])
        region = np.zeros_like(pm)
        region[:min(H, nk + 110), :] = True
        hairish = pm & region & (np.linalg.norm(lab(pl) - ref, axis=-1) < 22) & ~(face_m & ~hair_m)
        sil_p = pm & region
        scores = {}
        for h, cm in cands.items():
            c = cm & region
            col = (hairish & c).sum() / max(1, (hairish | c).sum())          # hair-coloured pixels vs its hair
            sil = (((m_nohair & region) | c) & sil_p).sum() / max(1, (((m_nohair & region) | c) | sil_p).sum())  # outline
            scores[h] = 0.5 * col + 0.5 * sil
        order = sorted(scores, key=lambda h: -scores[h])
        # several hair ids share one shape: the margin is to the best candidate that looks different
        best = cands[order[0]] & region
        rival = next((h for h in order[1:] if ((cands[h] & region) ^ best).sum() > 0.04 * max(1, best.sum())), None)
        res["hairstyle"] = {"id": order[0], "iou": round(float(scores[order[0]]), 3),
                            "margin": round(float(scores[order[0]] - scores[rival]), 3) if rival is not None else 0.0,
                            "top": [(h, round(float(scores[h]), 3)) for h in order[:5]]}
        # colours again under the fitted hairstyle's own hair mask
        styled = dict(nohat, hair=order[0])
        b2, m2 = render(resolve(dict(styled, hairIndex=idx["hair"], skinIndex=idx["skin"])), None)
        n2, _ = render(resolve(dict(styled, hairIndex=idx["hair"], skinIndex=idx["skin"])), None, skip=("hair",))
        hair2 = erode(m2 & (np.abs(b2 - n2).max(2) > 0.03) & pm, 1)
        if hair2.sum() > 12:
            out2, idx = colours(styled, hair2, face_px, idx)
            out["hair"] = out2.get("hair") or out["hair"]
    for k in ("hair", "skin"):
        if out.get(k):
            out[k].pop("shading", None)
    res.update(out)

    res["_debug"] = {"aligned": pa, "pmask": pm, "hair": visible_hair, "face": face_px, "T": T}
    return res


def look_from(res, hair_margin=0.03, colour_margin=2.0, min_pixels=150):
    """The subject keys to apply from a fit, keeping only confident results; plus what was applied. Colours need a
    clear winner (Lab margin) seen on enough pixels (a cap leaves only a fringe of hair to measure)."""
    keys, applied = {}, {}
    for kind, key in (("hair", "hairIndex"), ("skin", "skinIndex")):
        r = res.get(kind)
        if r and r["margin"] >= colour_margin and r["dE"] < 25 and r["pixels"] >= min_pixels:
            keys[key] = r["index"]
            applied[kind + "Color"] = r["index"]
    hs = res.get("hairstyle")
    if hs and hs["margin"] >= hair_margin and hs["iou"] >= 0.35:
        keys["hair"] = hs["id"]
        applied["hair"] = hs["id"]
    if res.get("hat") and not res["hat"]["show"]:
        applied["hat"] = "hidden"
    return keys, applied

# ------------------------------------------------------------------------------------------------ measuring
GLAM = os.path.join(os.environ.get("APPDATA", ""), "XIVLauncher", "pluginConfigs", "Glamourer", "designs")
SYNTH_DESIGNS = ["0568f1b0", "14e60238", "19263d4c", "57a18bd2", "6045d48a", "61d9deba", "afbdbb22", "f0d2a096", "1c1bdd86"]


def standin(spec, out, hide_hat=False):
    """A stand-in Lodestone picture: the true character rendered at 880 x 1200 from a slightly different camera,
    put on the Lodestone backdrop and saved as JPEG."""
    s = dict(spec, gear={k: v for k, v in spec["gear"].items() if not (hide_hat and k == "met")})
    img, m = render(resolve(s), out + ".png", size=(880, 1200), fov=24.0, zoom=0.96, shift=(0.01, -0.02))
    pl = plate()
    back = np.where(np.isnan(pl), np.array([53, 99, 174], np.float32), pl) / 255
    comp = np.where(m[..., None], img, back)
    Image.fromarray((comp * 255).round().astype(np.uint8)).save(out, quality=85)
    os.remove(out + ".png")
    return out


def palette_dE(kind, clan, female, i, j):
    render_pal, _ = C._part(kind, clan, female)
    a, b = lab(lin(render_pal[[i, j]] / 255.0))
    return float(np.linalg.norm(a - b))


def synth():
    rows = []
    os.makedirs(os.path.join(FIT, "synth"), exist_ok=True)
    for n, did in enumerate(SYNTH_DESIGNS):
        f = next((x for x in os.listdir(GLAM) if x.startswith(did) and x.endswith(".json")), None)
        if not f:
            continue
        truth = C.from_glamourer(open(os.path.join(GLAM, f), encoding="utf-8-sig").read())
        truth.pop("notes", None)
        name = truth.pop("name", did)
        gear = {k: v for k, v in truth.get("gear", {}).items() if v}
        truth["gear"] = gear
        hide = bool(gear.get("met")) and n % 2 == 1                 # every other one hides its head piece
        pic = standin(truth, os.path.join(FIT, "synth", f"{did}.jpg"), hide_hat=hide)
        lode = {"subject": "character", "race": truth["race"], "clan": truth["clan"], "face": 1, "hair": 1, "gear": gear}
        t0 = time.time()
        res = fit(lode, pic, gain=[1, 1, 1])
        female = M.GENDER_RACE[truth["race"]][0] == "Female"
        sc_true = resolve(dict(truth, gear={k: v for k, v in gear.items() if not (hide and k == "met")}))
        row = {"design": did, "race": truth["race"], "clan": truth["clan"], "seconds": round(time.time() - t0, 1),
               "bodyIoU": res["bodyIoU"]}
        for kind, key in (("hair", "hairIndex"), ("skin", "skinIndex")):
            if res.get(kind) and truth.get(key) is not None:
                row[kind] = {"truth": truth[key], "fit": res[kind]["index"], "margin": res[kind]["margin"],
                             "dE": round(palette_dE(kind, truth["clan"], female, truth[key], res[kind]["index"]), 1)}
        if res.get("hairstyle"):
            row["hairstyle"] = {"truth": sc_true.get("hairId"), "fit": res["hairstyle"]["id"],
                                "margin": res["hairstyle"]["margin"], "top": res["hairstyle"]["top"][:3]}
        if res.get("hat"):
            row["hat"] = {"truthShown": not hide, "fitShown": res["hat"]["show"], "cover": res["hat"]["cover"]}
        rows.append(row)
        print(json.dumps(row), flush=True)
    json.dump(rows, open(os.path.join(FIT, "synth.json"), "w"), indent=1)
    ok = lambda k, f: [f(r[k]) for r in rows if k in r]   # noqa: E731
    for k, f in (("hair", lambda x: x["dE"] < 5), ("skin", lambda x: x["dE"] < 5), ("hairstyle", lambda x: x["truth"] == x["fit"]),
                 ("hat", lambda x: x["truthShown"] == x["fitShown"])):
        v = ok(k, f)
        print(f"{k}: {sum(v)} of {len(v)} right")


def real(ids):
    out = {}
    path = os.path.join(FIT, "real.json")
    if os.path.exists(path):
        out = json.load(open(path))
    for cid in ids:
        info = K.lodestone(cid)
        spec, record, missing, notes = K.subject(info)
        res = fit(spec, portrait(cid))
        res.pop("_debug", None)
        res.update(name=info["name"], label=info["label"])
        out[cid] = res
        print(cid, json.dumps(res), flush=True)
    json.dump(out, open(path, "w"), indent=1)
    gains = [r["gain"] for r in out.values() if r.get("gain")]
    if gains:
        print("gain (renderer / Lodestone, median over characters):", np.median(np.array(gains), 0).round(3).tolist())


def sheet(index_path, shots, out):
    """One image: per character the Lodestone picture next to a front render of the built .glb, with what was fitted."""
    from PIL import ImageDraw, ImageFont
    idx = json.load(open(index_path, encoding="utf-8"))
    real_fit = json.load(open(os.path.join(FIT, "real.json"))) if os.path.exists(os.path.join(FIT, "real.json")) else {}
    ids = [i for i in idx if os.path.exists(os.path.join(shots, f"{i}.png"))]
    cw, ch, th = 300, 410, 150
    img = Image.new("RGB", (2 * cw * min(3, len(ids)) + 20, (ch + th) * ((len(ids) + 2) // 3)), (24, 25, 30))
    d = ImageDraw.Draw(img)
    font = ImageFont.load_default(size=14)
    for n, cid in enumerate(ids):
        x, y = 2 * cw * (n % 3) + 10 * (n % 3 > 0), (ch + th) * (n // 3)
        pic = Image.open(os.path.join(K.CACHE, f"{cid}_portrait.jpg")).convert("RGB").resize((cw, ch))
        glb = Image.open(os.path.join(shots, f"{cid}.png")).convert("RGB")
        glb = glb.resize((cw, int(glb.height * cw / glb.width))).crop((0, 0, cw, ch))
        img.paste(pic, (x, y))
        img.paste(glb, (x + cw, y))
        e, f = idx[cid], real_fit.get(cid, {})
        lk = e.get("look") or {}
        conf = lk.get("confidence") or {}
        lines = [f"{e.get('name')}  [{cid}]  {f.get('label', '')}",
                 f"applied: {', '.join(lk.get('applied') or []) or 'nothing (default look)'}"]
        for k in ("hair", "skin"):
            if f.get(k):
                lines.append(f"{k} colour: #{f[k]['index']}  margin {f[k]['margin']}  dE {f[k]['dE']}"
                             f"{'' if (k + 'Color') in (lk.get('applied') or []) or (k == 'hair' and 'hairIndex' in (lk.get('applied') or [])) else ''}")
        if f.get("hairstyle"):
            hs = f["hairstyle"]
            lines.append(f"hairstyle: best h{hs['id']} iou {hs['iou']} margin {hs['margin']}")
        if f.get("hat"):
            lines.append(f"head piece: {'shown' if f['hat']['show'] else 'HIDDEN'} (cover {f['hat']['cover']})")
        lines.append(f"body fit IoU {f.get('bodyIoU')}   missing: {', '.join(e.get('missing') or []) or '-'}")
        for k, line in enumerate(lines):
            d.text((x + 4, y + ch + 4 + 17 * k), line[:80], fill=(230, 230, 235), font=font)
    img.save(out)
    return out


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(errors="replace")
        except (AttributeError, ValueError):
            pass
    try:
        if sys.argv[1] == "synth":
            synth()
        elif sys.argv[1] == "real":
            real(sys.argv[2:])
        elif sys.argv[1] == "sheet":     # fit.py sheet <index.json> <shots dir> <out.png>
            print(sheet(*sys.argv[2:5]))
    finally:
        for closer in (E.game.SERVE.close, dyes.TOOLS.close, E.game.RENDER.close):
            try:
                closer()
            except Exception:      # noqa: BLE001
                pass
