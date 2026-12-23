"""Dyes for the exporter's texture bake: importing this module makes PMP Viewer's material bake (shade.py, reached
through resolve.character) dye each gear material's colour table with the slot's stains, the way the game and PMP
Viewer's game-shader renderer do: Penumbra's own MtrlFile.ApplyDye with the game's stainingtemplate(_gud).stm, run by
the small helper tools/dyetool (built to tools/work/dyetool).

    import dyes                      # after export_glb (which imports PMP Viewer's server modules)
    dyes.stain_id("Dalamud Red")     # -> Stain row id
    with dyes.slots({"top": (36, 0)}):   # dye 1 / dye 2 per gear slot while a scene resolves
        sc = app.api_scene(...)
"""
import contextlib
import json
import os
import subprocess
import threading

import game
import resolve

HERE = os.path.dirname(os.path.abspath(__file__))
TOOL = os.path.join(HERE, "work", "dyetool", "dyetool.exe")
PROJECT = os.path.join(HERE, "dyetool")


class _Tool:
    def __init__(self):
        self.proc, self.lock, self._stains, self._cache = None, threading.Lock(), None, {}

    def call(self, **req):
        with self.lock:
            if self.proc is None or self.proc.poll() is not None:
                if not os.path.exists(TOOL):
                    raise RuntimeError(f"dyetool isn't built: dotnet build -c Release -o work/dyetool in {PROJECT}")
                self.proc = subprocess.Popen([TOOL, game.sqpack()], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                             stderr=subprocess.DEVNULL, text=True, encoding="utf-8", bufsize=1,
                                             creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                if "ready" not in self.proc.stdout.readline():
                    raise RuntimeError("dyetool did not start")
            self.proc.stdin.write(json.dumps(req) + "\n")
            self.proc.stdin.flush()
            out = json.loads(self.proc.stdout.readline())
        if isinstance(out, dict) and "error" in out:
            raise RuntimeError("dyetool: " + out["error"])
        return out

    def stains(self):
        if self._stains is None:
            self._stains = self.call(op="stains")["stains"]
        return self._stains

    def dye(self, local, stains):
        key = (game.file_hash(local), tuple(stains))
        if key not in self._cache:
            self._cache[key] = self.call(op="dye", file=os.path.abspath(local), stains=list(stains))
        return self._cache[key]

    def close(self):
        if self.proc and self.proc.poll() is None:
            try:
                self.proc.stdin.close()
                self.proc.wait(5)
            except Exception:      # noqa: BLE001
                self.proc.kill()


TOOLS = _Tool()
DYED = os.path.join(HERE, "work", "dyed")


def dyed_file(local, stains):
    """The material dyed with these stains, written as a .mtrl the game-shader renderer can load (or None)."""
    os.makedirs(DYED, exist_ok=True)
    out = os.path.join(DYED, f"{game.file_hash(local)}_{'_'.join(str(int(x)) for x in stains)}.mtrl")
    if not os.path.exists(out):
        r = TOOLS.call(op="dye", file=os.path.abspath(local), stains=list(stains), out=out)
        if not r.get("applied"):
            return None
    return out


def _key(name):
    return " ".join(name.lower().replace("’", "'").replace(" dye", "").split())


def stain_id(name):
    """Stain row for a dye name as the Lodestone writes it ("Dalamud Red", "Jet Black"), or 0."""
    if not name:
        return 0
    want = _key(name)
    return next((int(s["id"]) for s in TOOLS.stains() if _key(s["name"]) == want), 0)


def stain_name(sid):
    return next((s["name"] for s in TOOLS.stains() if int(s["id"]) == int(sid)), str(sid))


# ------------------------------------------------------------------------------------------------ the bake patch
_state = threading.local()
_SLOTS = {}                         # gear slot -> (dye 1, dye 2) for the scene being resolved
APPLIED = []                        # (material game path, stains, applied) of the last scene


@contextlib.contextmanager
def slots(stains_by_slot):
    _SLOTS.clear()
    _SLOTS.update({s: tuple(int(x or 0) for x in v) for s, v in (stains_by_slot or {}).items() if v and any(v)})
    APPLIED.clear()
    try:
        yield
    finally:
        _SLOTS.clear()


_orig_loader_material = resolve.Loader.material
_orig_game_material = game.material


def _loader_material(self, gp, parent):
    slot = self.trace[parent].get("slot") if parent is not None and parent < len(self.trace) else None
    _state.stains, _state.gp = _SLOTS.get(slot), gp
    try:
        return _orig_loader_material(self, gp, parent)
    finally:
        _state.stains = None


def _game_material(local):
    mt = _orig_game_material(local)
    stains = getattr(_state, "stains", None)
    if not stains or not mt.get("hasDyeTable"):
        return mt
    d = TOOLS.dye(local, stains)
    APPLIED.append((getattr(_state, "gp", local), stains, bool(d.get("applied")), local))
    if not d.get("applied"):
        return mt
    return dict(mt, rows=d["rows"], table=d["table"], dyed=list(stains))


resolve.Loader.material = _loader_material
game.material = _game_material
