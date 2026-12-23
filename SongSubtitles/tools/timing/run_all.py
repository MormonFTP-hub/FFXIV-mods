"""
Runs the whole timing job quietly in the background, and can be stopped and started again at any point.

    python run_all.py <scratch folder with the model cache> [stage ...]

It is made to sit beside a game without being felt:
  - one worker, on the processor only (never the graphics card), at idle priority, on six efficiency cores;
  - one step (one song by one method) per worker: the worker loads the one model the step needs, does it,
    saves, and ends, giving all its memory back. About 2 GB while it works;
  - the owner's limit: everything Claude runs on this PC (the app, every chat, their helpers and tools) stays
    under LIMIT_GB together. A step starts only if it fits under that with what is in use at the moment, and
    a watchdog ends the worker at once if the total gets near the limit anyway;
  - it also starts a step only when at least START_FREE_GB of the PC's memory are free;
  - one heavy job at a time on this PC: while a step runs, the run holds the same lock the other project's
    heavy commands take (C:/gt5work/ram.lock), and between steps it lets go and waits its turn: longer when
    somebody else was working;
  - every step's result is saved as soon as it is done, so nothing but the step in hand is ever lost. A step
    that fails twice is left out.

Before anything else a run checks itself once ("check"): one song already measured is done again by both
methods and must come out the same, and the listening method must place its lines near them.

Songs named in first.json are done before anything else, whatever the stages.

Stages (the first two and the last by default, in this order):
  timed    songs the lyrics site has timed words for: two methods each, to measure how far those times are
           off the game's own audio (timed_jobs.json, made by jobs.py)
  hear     songs without times: a third method, listening freely and matching what it hears to the words
           (untimed_jobs.json)
  again    the third method for site-timed songs the first two gave no correction for
  extra    songs whose entry on the site is for another cut or arrangement (extra_jobs.json): listened to first,
           to find which lines of the words the game's file holds, then lined up over those lines only
  second   a second try, over the lines heard only, for songs without times that the methods did not agree on
  voices   every other file of a site-timed song whose measured file has no singing: is there singing in it?
  tables   no model: works the results into runs/shifts_new.json, runs/timings_new.json and
           runs/silent_new.json for a person to look at before they go into the plugin

"wait" among the stages: if a run is going already, start when it has finished instead of giving up.

Never prints words: song numbers, counts and times only. The log is runs/run_all.log.
"""
import ctypes
import json
import os
import subprocess
import sys
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
WORK = os.path.join(ROOT, "work", "timing")
RUNS = os.path.join(HERE, "runs")
LOG = os.path.join(RUNS, "run_all.log")

LIMIT_GB = 6.0           # the owner's limit (23 Dec 2026): all of Claude on this PC together, in private memory
MARGIN_GB = 0.3          # a step starts only if it fits this far under the limit
NEED_GB = {"vocals": 1.6, "ctc": 2.3, "ctcstar": 2.3, "whisper": 2.5, "hear": 2.3}   # one step, at most
START_FREE_GB = 8.5      # the PC's free memory needed to start a step: what it takes and 6 GB left over
PANIC_FREE_GB = 3.0      # below this the worker ends at once, in the middle of a song
CORES = 0xFC000000       # processors 26-31: six efficiency cores
THREADS = "6"
NO_ROOM = 75             # the worker's exit code for "ended to give memory back"
MORE = 76                # the worker's exit code for "one step done, there is more"
SHARED_LOCK = r"C:\gt5work\ram.lock"                          # one heavy job at a time on this PC
OTHER_TOOLS = ("\\gt5work\\", "\\gt5build\\", "\\gt5-recomp\\")   # the other project counts its tools by folder
QUIET_AFTER_OTHERS_S = 180   # after somebody else held the lock: this long with nobody on it before going on


class MemoryStatus(ctypes.Structure):
    _fields_ = [("length", ctypes.c_ulong), ("load", ctypes.c_ulong), ("total", ctypes.c_ulonglong),
                ("free", ctypes.c_ulonglong), ("page_total", ctypes.c_ulonglong), ("page_free", ctypes.c_ulonglong),
                ("virtual_total", ctypes.c_ulonglong), ("virtual_free", ctypes.c_ulonglong), ("extended", ctypes.c_ulonglong)]


def free_gb():
    status = MemoryStatus()
    status.length = ctypes.sizeof(MemoryStatus)
    ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status))
    return status.free / 2 ** 30


# ------------------------------------------------------------------ the limit for everything Claude runs

class ProcessEntry(ctypes.Structure):
    _fields_ = [("size", ctypes.c_ulong), ("usage", ctypes.c_ulong), ("pid", ctypes.c_ulong), ("heap", ctypes.c_size_t),
                ("module", ctypes.c_ulong), ("threads", ctypes.c_ulong), ("parent", ctypes.c_ulong),
                ("priority", ctypes.c_long), ("flags", ctypes.c_ulong), ("exe", ctypes.c_wchar * 260)]


class MemoryCounters(ctypes.Structure):
    _fields_ = [("cb", ctypes.c_ulong), ("faults", ctypes.c_ulong)] + [(n, ctypes.c_size_t) for n in (
        "peak_ws", "ws", "qpp", "qp", "qpnp", "qnp", "pagefile", "peak_pagefile", "private", "private_ws")] + [("shared", ctypes.c_uint64)]


K = ctypes.WinDLL("kernel32", use_last_error=True)
K.CreateToolhelp32Snapshot.restype = ctypes.c_void_p
K.CreateToolhelp32Snapshot.argtypes = [ctypes.c_ulong, ctypes.c_ulong]
K.Process32FirstW.argtypes = K.Process32NextW.argtypes = [ctypes.c_void_p, ctypes.POINTER(ProcessEntry)]
K.OpenProcess.restype = ctypes.c_void_p
K.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
K.GetCurrentProcess.restype = ctypes.c_void_p
K.CloseHandle.argtypes = [ctypes.c_void_p]
K.K32GetProcessMemoryInfo.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong]
K.GetProcessTimes.argtypes = [ctypes.c_void_p] + [ctypes.POINTER(ctypes.c_uint64)] * 4
K.QueryFullProcessImageNameW.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_wchar_p, ctypes.POINTER(ctypes.c_ulong)]


def memory_of(handle):
    m = MemoryCounters()
    m.cb = ctypes.sizeof(MemoryCounters)
    if K.K32GetProcessMemoryInfo(handle, ctypes.byref(m), ctypes.sizeof(m)):
        return m.private_ws / 2 ** 30, m.peak_ws / 2 ** 30
    return 0.0, 0.0


def claude_gb():
    """
    Private memory (what Task Manager shows) of everything Claude runs on this PC, in GB, and this process's
    own part of it. Counted the way the other project's C:/gt5work/ram.py counts it, so both agree: every
    process started, however far down, by the Claude app; that project's tools by their folder; and this
    run's own processes whatever started them.
    """
    root = int(os.environ.get("RUN_ALL_ROOT") or os.getpid())
    snap = K.CreateToolhelp32Snapshot(2, 0)
    entry = ProcessEntry()
    entry.size = ctypes.sizeof(ProcessEntry)
    procs = {}
    ok = K.Process32FirstW(snap, ctypes.byref(entry))
    while ok:
        procs[entry.pid] = {"parent": entry.parent, "exe": entry.exe.lower(), "gb": 0.0, "made": 0, "path": ""}
        ok = K.Process32NextW(snap, ctypes.byref(entry))
    K.CloseHandle(snap)
    for pid, p in procs.items():
        handle = K.OpenProcess(0x1000, False, pid)
        if not handle:
            continue
        p["gb"] = memory_of(handle)[0]
        times = [ctypes.c_uint64() for _ in range(4)]
        if K.GetProcessTimes(handle, *[ctypes.byref(t) for t in times]):
            p["made"] = times[0].value
        size = ctypes.c_ulong(1024)
        name = ctypes.create_unicode_buffer(1024)
        if K.QueryFullProcessImageNameW(handle, 0, name, ctypes.byref(size)):
            p["path"] = name.value.lower()
        K.CloseHandle(handle)
    total = 0.0
    for pid, p in procs.items():
        mine = any(folder in p["path"] for folder in OTHER_TOOLS)
        at, q, steps = pid, p, 0
        while q and steps < 30 and not mine:
            mine = q["exe"] == "claude.exe" or at == root
            up = procs.get(q["parent"])
            # A parent is older than its child: a number reused by a newer process is not the parent.
            at, q = q["parent"], (up if up and up is not q and up["made"] <= q["made"] else None)
            steps += 1
        if mine:
            total += p["gb"]
    return total, procs.get(os.getpid(), {"gb": 0.0})["gb"]


def take_lock():
    """The lock for "one heavy job at a time on this PC": a file handle, False when somebody holds it, None when this PC has no such lock."""
    import msvcrt
    if not os.path.isdir(os.path.dirname(SHARED_LOCK)):
        return None
    try:
        f = open(SHARED_LOCK, "a+")
    except OSError:
        return False
    try:
        f.seek(0)
        msvcrt.locking(f.fileno(), msvcrt.LK_NBLCK, 1)
        return f
    except OSError:
        f.close()
        return False


def drop_lock(f):
    import msvcrt
    if not f:
        return
    try:
        f.seek(0)
        msvcrt.locking(f.fileno(), msvcrt.LK_UNLCK, 1)
    except OSError:
        pass
    f.close()


def gentle():
    """This process: idle priority, six efficiency cores."""
    kernel = ctypes.windll.kernel32
    kernel.GetCurrentProcess.restype = ctypes.c_void_p
    kernel.SetPriorityClass.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
    kernel.SetProcessAffinityMask.argtypes = [ctypes.c_void_p, ctypes.c_size_t]
    me = kernel.GetCurrentProcess()
    kernel.SetPriorityClass(me, 0x40)            # IDLE_PRIORITY_CLASS
    kernel.SetProcessAffinityMask(me, CORES)


def running(pid):
    """Is this process still there?"""
    kernel = ctypes.windll.kernel32
    kernel.OpenProcess.restype = ctypes.c_void_p
    kernel.GetExitCodeProcess.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_ulong)]
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    handle = kernel.OpenProcess(0x1000, False, pid)
    if not handle:
        return False
    code = ctypes.c_ulong()
    alive = bool(kernel.GetExitCodeProcess(handle, ctypes.byref(code))) and code.value == 259   # STILL_ACTIVE
    kernel.CloseHandle(handle)
    return alive


def say(text):
    line = f"{time.strftime('%Y-%m-%d %H:%M:%S')}  {text}"
    print(line, flush=True)
    with open(LOG, "a", encoding="utf-8") as f:
        f.write(line + "\n")


SAID = os.path.join(RUNS, "said.json")


def say_once(text, what=None):
    """Says it once in a run: every step is a new worker that walks the whole list again."""
    try:
        said = json.load(open(SAID, encoding="utf-8"))
    except (OSError, ValueError):
        said = []
    if (what or text) in said:
        return
    json.dump(said + [what or text], open(SAID, "w", encoding="utf-8"))
    say(text)


# ------------------------------------------------------------------ the supervisor: waits for room, starts the worker

def supervise(scratch, stages):
    os.makedirs(RUNS, exist_ok=True)
    gentle()
    lock = os.path.join(RUNS, "run_all.pid")
    wait = "wait" in stages
    stages = [x for x in stages if x != "wait"]
    told = False
    while os.path.exists(lock):
        try:
            other = int(open(lock).read().strip())
        except (ValueError, OSError):
            break
        if not running(other):
            break
        if not wait:
            print(f"already running (process {other})")
            return 1
        if not told:
            print(f"waiting for the run in progress (process {other}) to finish", flush=True)
            told = True
        time.sleep(60)
    open(lock, "w").write(str(os.getpid()))
    try:
        say(f"run started: stages {' '.join(stages)}")
        forget_single_tries()
        if os.path.exists(SAID):
            os.remove(SAID)
        smallest = min(NEED_GB.values())
        told = ""
        cramped = False            # the last worker ended for want of room (said once, not every two minutes)
        others_at = 0.0            # when somebody else was last seen holding the lock
        step_at = 0.0              # when this run's last step ended
        while True:
            # Its turn? Nobody else on the lock (and, if somebody was, not for a while), memory free on the
            # PC, and room under the limit for all of Claude.
            held = take_lock()
            why = ""
            if held is False:
                others_at = time.time()
                why = "another heavy job is running"
            elif others_at > step_at and time.time() - others_at < QUIET_AFTER_OTHERS_S:
                why = "another heavy job has just run: leaving it room for its next one"
            else:
                room, used = free_gb(), claude_gb()[0]
                if room < START_FREE_GB:
                    why = f"{START_FREE_GB:.1f} GB of free memory needed to start a step"
                    detail = f" ({room:.1f} GB free)"
                elif used + smallest > LIMIT_GB - MARGIN_GB:
                    why = f"no room under the {LIMIT_GB:.0f} GB limit for all of Claude"
                    detail = f" ({used:.1f} GB in use)"
            if why:
                drop_lock(held)
                if why != told:
                    say("waiting: " + why + (detail if "GB" in why else ""))
                    told = why
                time.sleep(20 if "heavy job" in why else 60)
                continue
            told = ""
            env = dict(os.environ)
            env.update({
                "CUDA_VISIBLE_DEVICES": "-1", "TIMING_THREADS": THREADS, "TIMING_MODEL": "medium",
                "OMP_NUM_THREADS": THREADS, "MKL_NUM_THREADS": THREADS, "RUN_ALL_ROOT": str(os.getpid()),
                "XDG_CACHE_HOME": os.path.join(scratch, "cache"), "TORCH_HOME": os.path.join(scratch, "cache", "torch"),
                "HF_HOME": os.path.join(scratch, "cache", "hf"), "HF_HUB_OFFLINE": "1",
            })
            try:
                code = subprocess.call([sys.executable, "-I", "-X", "utf8", "-W", "ignore", os.path.abspath(__file__), "--worker", scratch] + stages,
                                       env=env, cwd=HERE, creationflags=0x40)
            finally:
                drop_lock(held)
            step_at = time.time()
            if code == MORE:
                cramped = False
                time.sleep(20)       # the lock is free meanwhile: a waiting job of somebody else gets in here
                continue
            if code == NO_ROOM:
                if not cramped:
                    say("the step did not fit under the limit (or memory ran short): waiting for room")
                    cramped = True
                time.sleep(120)
                continue
            say("run finished" if code == 0 else f"worker stopped with code {code}")
            return code
    finally:
        try:
            os.remove(lock)
        except OSError:
            pass


# ------------------------------------------------------------------ the worker

TRIES = os.path.join(RUNS, "tries.json")
_step = None       # the step this worker is doing: (result file, key)


def tries():
    try:
        return json.load(open(TRIES, encoding="utf-8"))
    except (OSError, ValueError):
        return {}


def keep_tries(found):
    with open(TRIES + ".new", "w", encoding="utf-8") as f:
        json.dump(found, f)
    os.replace(TRIES + ".new", TRIES)


def forget_single_tries():
    """At a run's start: a step tried once (stopped by hand, perhaps) gets its tries back; one that failed twice stays out."""
    found = {k: v for k, v in tries().items() if v >= 2}
    if found or os.path.exists(TRIES):
        keep_tries(found)


def saved(step):
    try:
        return step[1] in json.load(open(step[0], encoding="utf-8"))
    except (OSError, ValueError):
        return False


def close_step():
    """The step in hand is over: say what it took, and forget its try if its result is there."""
    global _step
    if _step is None:
        return
    peak = memory_of(K.GetCurrentProcess())[1]
    name = f"{os.path.basename(_step[0])}:{_step[1]}"
    found = tries()
    if saved(_step):
        found.pop(name, None)
        keep_tries(found)
    say(f"  step took at most {peak:.1f} GB" + ("" if saved(_step) else "; no result"))
    _step = None


def before_song(out, key, method):
    """
    Called before every piece of work that needs a model. One step per worker: at the second call the worker
    ends, and the next one carries on from there. False: leave this one out (it failed twice already).
    """
    global _step
    if _step is not None:
        close_step()
        os._exit(MORE)
    name = f"{os.path.basename(out)}:{key}"
    found = tries()
    if found.get(name, 0) >= 2:
        if found[name] == 2:
            say(f"{name}\tfailed twice: left out")
            found[name] = 3
            keep_tries(found)
        return False
    used, own = claude_gb()
    need = NEED_GB.get(method, max(NEED_GB.values()))
    if used - own + need > LIMIT_GB - MARGIN_GB:
        os._exit(NO_ROOM)
    found[name] = found.get(name, 0) + 1
    keep_tries(found)
    _step = (out, key)
    return True


def give_way(why):
    """Ends the worker in the middle of a step, which then does not count as a try."""
    say(why)
    if _step is not None:
        name = f"{os.path.basename(_step[0])}:{_step[1]}"
        found = tries()
        if found.get(name, 0) > 0:
            found[name] -= 1
            keep_tries(found)
    os._exit(NO_ROOM)


def watchdog():
    while True:
        time.sleep(3)
        if free_gb() < PANIC_FREE_GB:
            give_way("memory nearly full: stopping at once")
        used = claude_gb()[0]
        if used > LIMIT_GB - 0.1:
            give_way(f"all of Claude at {used:.1f} GB, the limit is {LIMIT_GB:.0f}: stopping at once")


def seed(timing, jobs, out_path, known_jobs, known_out):
    """Results of an earlier run of the same method on the same file and the same lines are taken over."""
    if not os.path.exists(known_out):
        return 0
    done = json.load(open(out_path, encoding="utf-8")) if os.path.exists(out_path) else {}
    known = json.load(open(known_out, encoding="utf-8"))
    by_file = {(int(j["ogg"]), int(j.get("lrclib") or 0), float(j.get("unroll") or 0)): j["key"] for j in known_jobs}
    taken = 0
    for job in jobs:
        if job["key"] in done:
            continue
        old = by_file.get((int(job["ogg"]), int(job.get("lrclib") or 0), float(job.get("unroll") or 0)))
        if old is None or old not in known:
            continue
        hashes = [timing.line_hash(t) for t in timing.read_lines(job["lines"])]
        if hashes != [line[3] for line in known[old]["lines"]]:
            continue
        done[job["key"]] = dict(known[old], ogg=job["ogg"])
        taken += 1
    if taken:
        with open(out_path + ".new", "w", encoding="utf-8") as f:
            json.dump(done, f)
        os.replace(out_path + ".new", out_path)
    return taken


def work(scratch, stages):
    gentle()
    threading.Thread(target=watchdog, daemon=True).start()
    sys.path.insert(0, HERE)
    import timing

    oggs, cache = os.path.join(WORK, "ogg"), os.path.join(WORK, "work")
    timed = json.load(open(os.path.join(HERE, "timed_jobs.json"), encoding="utf-8"))
    # Newest songs first: they are the ones in the fights people are doing now.
    timed.sort(key=lambda j: -int(j["timeline"]))
    methods = [("ctcstar", os.path.join(RUNS, "timed_ctcstar.json")), ("whisper", os.path.join(RUNS, "timed_whisper_medium.json"))]

    def tell(text):
        # A song that cannot be done (no words, no audio) says so at every walk of the list: once is enough.
        (say_once if "\tskipped (" in text else say)(text)

    if not self_check(timing, timed, oggs, cache):
        return 3

    # Songs to do before all others (first.json, song keys): the ones heard most on this PC. All three methods.
    wanted = os.path.join(HERE, "first.json")
    if os.path.exists(wanted):
        untimed = {j["key"]: j for j in json.load(open(os.path.join(HERE, "untimed_jobs.json"), encoding="utf-8"))}
        by_key = {j["key"]: j for j in timed}
        for key in json.load(open(wanted, encoding="utf-8")):
            if key in by_key:
                for method, out in methods + [("hear", os.path.join(RUNS, "timed_hear.json"))]:
                    timing.align_jobs([by_key[key]], oggs, cache, out, method,
                                      say=lambda t, m=method: tell(f"first {m}\t{t}"), before_song=before_song)
            elif key in untimed:
                timing.align_jobs([untimed[key]], oggs, cache, os.path.join(RUNS, "songs_hear.json"), "hear", once=True,
                                  say=lambda t: tell(f"first hear\t{t}"), before_song=before_song)

    if "timed" in stages:
        known_jobs = json.load(open(os.path.join(RUNS, "known_jobs.json"), encoding="utf-8"))
        for (method, out), old in zip(methods, ("known_ctcstar.json", "known_whisper_medium.json")):
            taken = seed(timing, timed, out, known_jobs, os.path.join(RUNS, old))
            if taken:
                say(f"{method}: {taken} songs taken over from the earlier run")
        for n, job in enumerate(timed):
            for method, out in methods:
                timing.align_jobs([job], oggs, cache, out, method, say=lambda t, m=method, i=n: tell(f"timed {i + 1}/{len(timed)} {m}\t{t}"),
                                  before_song=before_song)

    if "hear" in stages:
        untimed = json.load(open(os.path.join(HERE, "untimed_jobs.json"), encoding="utf-8"))
        out = os.path.join(RUNS, "songs_hear.json")
        for n, job in enumerate(untimed):
            timing.align_jobs([job], oggs, cache, out, "hear", once=True,
                              say=lambda t, i=n: tell(f"hear {i + 1}/{len(untimed)}\t{t}"), before_song=before_song)

    def load(name):
        path = os.path.join(RUNS, name)
        return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}

    def run(job, method, out, label, once=False):
        timing.align_jobs([job], oggs, cache, os.path.join(RUNS, out), method, once=once,
                          say=lambda t: tell(f"{label} {method}\t{t}"), before_song=before_song)

    if "again" in stages:
        truth = json.load(open(os.path.join(HERE, "timed_truth.json"), encoding="utf-8"))
        outs = [load("timed_ctcstar.json"), load("timed_whisper_medium.json")]
        todo = []
        for job in timed:
            key, want = job["key"], truth.get(job["key"])
            have = [o[key] for o in outs if key in o and want and len(o[key]["lines"]) == len(want)]
            if len(have) < 2 or max(h.get("voice_share", 0) for h in have) < 0.05:
                continue                      # not measured yet, or nothing to hear in the file
            gots = [h["lines"] for h in have]
            if timing.trusted_shifts(gots, want) or timing.stepped_shift(gots, want):
                continue
            todo.append(job)
        say_once(f"again: {len(todo)} site-timed songs without a correction get the third method", "again")
        for n, job in enumerate(todo):
            run(job, "hear", "timed_hear.json", f"again {n + 1}/{len(todo)}")

    if "extra" in stages:
        extra = json.load(open(os.path.join(HERE, "extra_jobs.json"), encoding="utf-8"))
        for n, job in enumerate(extra):
            run(job, "hear", "songs_hear.json", f"extra {n + 1}/{len(extra)}", once=True)
        heard = load("songs_hear.json")
        for n, job in enumerate(extra):
            got = heard.get(job["key"])
            if not got or got.get("voice_share", 0) < 0.03:
                say_once(f"extra {n + 1}/{len(extra)}\t{job['key']}\tno singing in the file" if got else f"extra {n + 1}/{len(extra)}\t{job['key']}\tnot heard")
                continue
            span = timing.heard_span(got["lines"])
            placed = sum(1 for line in got["lines"] if line[0] >= 0)
            if span:
                job = dict(job, span=span)
            elif placed < 4:
                say_once(f"extra {n + 1}/{len(extra)}\t{job['key']}\tonly {placed} lines heard: left out")
                continue
            for method, name in (("ctcstar", "ctcstar"), ("whisper", "whisper_medium")):
                run(job, method, f"{'span' if span else 'songs'}_{name}.json", f"extra {n + 1}/{len(extra)}")

    if "second" in stages:
        untimed = json.load(open(os.path.join(HERE, "untimed_jobs.json"), encoding="utf-8"))
        heard, first = load("songs_hear.json"), [load("songs_whisper_medium.json"), load("songs_ctcstar.json")]
        todo = []
        for job in untimed:
            key, got = job["key"], heard.get(job["key"])
            span = timing.heard_span(got["lines"]) if got else None
            if not span:
                continue
            have = [o[key]["lines"] for o in first if key in o] + [got["lines"]]
            start, end = timing.loop_points(oggs, job["ogg"])
            kept = timing.combine(have, start, end) if len(have) >= 2 else None
            if kept and kept["times"]:
                continue                      # the whole text was placed well enough the first time
            # The file once through, as it was listened to.
            todo.append({k: v for k, v in dict(job, span=span).items() if k != "passes"})
        say_once(f"second: {len(todo)} songs get a second try over the lines heard", "second")
        for n, job in enumerate(todo):
            for method, name in (("ctcstar", "ctcstar"), ("whisper", "whisper_medium")):
                run(job, method, f"span_{name}.json", f"second {n + 1}/{len(todo)}")

    if "voices" in stages:
        voices(timing, oggs, cache, load)

    close_step()
    if "tables" in stages:
        tables(timing, oggs)
    return 0


def self_check(timing, timed, oggs, cache):
    """
    Once, before a run does anything with the models as they are loaded now (one at a time, in half the
    memory): a song measured before is done again by both lining-up methods and must come out the same, and
    the listening method, whose model is a little different now, must place its lines near theirs.
    """
    passed = os.path.join(RUNS, "lean_check.json")
    if os.path.exists(passed):
        return json.load(open(passed, encoding="utf-8")).get("ok", False)

    def load(path):
        return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}

    truth = json.load(open(os.path.join(HERE, "timed_truth.json"), encoding="utf-8"))
    before = {"ctcstar": load(os.path.join(RUNS, "timed_ctcstar.json")), "whisper": load(os.path.join(RUNS, "timed_whisper_medium.json"))}
    # A song both methods placed well (each alone gives a steady correction), the shortest such: quick to redo.
    fit = []
    for job in timed:
        key, want = job["key"], truth.get(job["key"])
        if not want or not all(key in b and len(b[key]["lines"]) == len(want) for b in before.values()):
            continue
        if all(timing.steady_shift(b[key]["lines"], want) for b in before.values()):
            fit.append((len(want), key, job))
    if not fit:
        say_once("check: no song to check against; going on without")
        return True
    _, key, job = min(fit)
    outs = {m: os.path.join(RUNS, f"check_{m}.json") for m in ("ctcstar", "whisper", "hear")}
    for method, out in outs.items():
        timing.align_jobs([job], oggs, cache, out, method, say=lambda t, m=method: say(f"check {m}\t{t}"), before_song=before_song)
    close_step()
    now = {m: load(out).get(key) for m, out in outs.items()}
    if not all(now.values()):
        say("check: a method gave no result; stopping")
        return False
    notes, ok = [], True
    for method in ("ctcstar", "whisper"):
        old, new = before[method][key]["lines"], now[method]["lines"]
        apart = max(abs(a[0] - b[0]) for a, b in zip(old, new))
        same = len(old) == len(new) and apart <= 0.1
        ok = ok and same
        notes.append(f"{method} {'the same as before' if same else f'NOT the same: up to {apart:.2f} s apart'}")
    placed = [(h[0], w[0]) for h, w in zip(now["hear"]["lines"], now["whisper"]["lines"]) if h[0] >= 0 and w[0] >= 0]
    near = sum(1 for h, w in placed if abs(h - w) <= 1.5)
    lines = len(now["hear"]["lines"])
    heard_ok = len(placed) >= 0.5 * lines and near >= 0.7 * len(placed)
    ok = ok and heard_ok
    notes.append(f"listening placed {len(placed)} of {lines} lines, {near} of them within 1.5 s of the lined-up times" + ("" if heard_ok else ": NOT good enough"))
    say(f"check on song {key}: " + "; ".join(notes))
    json.dump({"ok": ok, "song": key, "notes": notes}, open(passed, "w", encoding="utf-8"))
    if not ok:
        say("check failed: stopping, nothing is used from this way of loading")
    return ok


def quiet(result):
    """A method's result for a song whose file it found nothing to line up with."""
    scores = [line[2] for line in result["lines"]]
    return result.get("voice_share", 1) < 0.03 and (sum(scores) / max(1, len(scores))) < 0.15


def voices(timing, oggs, cache, load):
    """
    A song's album version is sung, but the file the game plays may be the same tune without the singer. Where
    the measured file of a site-timed song has no singing, every other file of that song is separated too, and
    how much singing each holds is written to runs/voices.json.
    """
    songs = json.load(open(os.path.join(HERE, "timed_songs.json"), encoding="utf-8"))
    results = [load("timed_ctcstar.json"), load("timed_whisper_medium.json")]
    path = os.path.join(RUNS, "voices.json")
    found = load("voices.json")
    todo = []
    for song in songs:
        have = [o[song["key"]] for o in results if song["key"] in o]
        if len(have) < 2:
            continue
        for h in have:
            found[str(h["ogg"])] = {"share": round(h.get("voice_share", 0), 3), "quiet": all(quiet(x) for x in have)}
        if all(quiet(h) for h in have):
            todo += [i for i in song["ids"] if str(i) not in found]
    todo = sorted(set(todo))
    say_once(f"voices: {len(todo)} other files of songs whose measured file has no singing", "voices")
    for n, song_id in enumerate(todo):
        ogg = os.path.join(oggs, f"{song_id}.ogg")
        if not os.path.exists(ogg):
            say_once(f"voices\t{song_id}\tno audio")
            continue
        if before_song(path, str(song_id), "vocals") is False:
            continue
        try:
            _, info = timing.vocals_16k(ogg, cache)
        except Exception as e:
            say(f"voices {n + 1}/{len(todo)}\t{song_id}\terror {type(e).__name__}: {e}")
            continue
        found[str(song_id)] = {"share": round(info["voice_share"], 3), "quiet": info["voice_share"] < 0.02}
        say(f"voices {n + 1}/{len(todo)}\t{song_id}\tvoice {info['voice_share']:.2f}")
        with open(path + ".new", "w", encoding="utf-8") as f:
            json.dump(found, f)
        os.replace(path + ".new", path)
    with open(path + ".new", "w", encoding="utf-8") as f:
        json.dump(found, f)
    os.replace(path + ".new", path)


def tables(timing, oggs):
    """Works the results into the two tables, beside the ones in use, and says what changed in numbers."""
    import contextlib
    import io

    def run(command, args):
        text = io.StringIO()
        with contextlib.redirect_stdout(text):
            command(args)
        for line in text.getvalue().splitlines():
            say("  " + line)

    shifts = os.path.join(RUNS, "shifts_new.json")
    timed_out = [os.path.join(RUNS, "timed_ctcstar.json"), os.path.join(RUNS, "timed_whisper_medium.json")]
    if all(os.path.exists(p) for p in timed_out):
        if os.path.exists(os.path.join(RUNS, "timed_hear.json")):
            timed_out.append(os.path.join(RUNS, "timed_hear.json"))
        say("corrections for songs with site-timed words:")
        run(timing.cmd_calib, [os.path.join(HERE, "timed_jobs.json"), os.path.join(HERE, "timed_truth.json"), shifts] + timed_out)

    # Line times for words without times, and for site-timed songs that got no correction.
    corrected = set(json.load(open(shifts, encoding="utf-8"))) if os.path.exists(shifts) else set()
    songs = json.load(open(os.path.join(HERE, "untimed_songs.json"), encoding="utf-8"))
    if os.path.exists(os.path.join(HERE, "extra_songs.json")):
        songs += json.load(open(os.path.join(HERE, "extra_songs.json"), encoding="utf-8"))
    for song in json.load(open(os.path.join(HERE, "timed_songs.json"), encoding="utf-8")):
        # Only a timeline's main entry, and only where no correction serves it.
        if "-" in song["key"] or str(song.get("timeline", song["key"])) in corrected:
            continue
        songs.append(song)
    listed = os.path.join(RUNS, "table_songs.json")
    json.dump(songs, open(listed, "w", encoding="utf-8"))
    merged = []
    # Of two methods that agree equally, the first gives the times: Whisper's, as in the table made before.
    for kind in ("whisper_medium", "ctcstar", "hear"):
        both = {}
        for name in (f"songs_{kind}.json", f"timed_{kind}.json"):
            path = os.path.join(RUNS, name)
            if os.path.exists(path):
                both.update(json.load(open(path, encoding="utf-8")))
        # A second try over the lines the cut holds replaces the first, where both methods made one.
        spans = [os.path.join(RUNS, f"span_{k}.json") for k in ("whisper_medium", "ctcstar")]
        if kind != "hear" and all(os.path.exists(p) for p in spans):
            common = set.intersection(*(set(json.load(open(p, encoding="utf-8"))) for p in spans))
            mine = json.load(open(os.path.join(RUNS, f"span_{kind}.json"), encoding="utf-8"))
            both.update({k: mine[k] for k in common})
        if both:
            path = os.path.join(RUNS, f"all_{kind}.json")
            json.dump(both, open(path, "w", encoding="utf-8"))
            merged.append(path)
    if len(merged) >= 2:
        say(f"line times ({len(merged)} methods):")
        run(timing.cmd_table, [listed, oggs, os.path.join(RUNS, "timings_new.json")] + merged)

    # Files measured to hold no singing: the plugin shows no words for them.
    heard = os.path.join(RUNS, "voices.json")
    if os.path.exists(heard):
        found = json.load(open(heard, encoding="utf-8"))
        silent = sorted(int(k) for k, v in found.items() if v.get("quiet"))
        with open(os.path.join(RUNS, "silent_new.json"), "w", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps(silent) + "\n")
        say(f"files without singing: {len(silent)} of {len(found)} looked at")


if __name__ == "__main__":
    if len(sys.argv) > 2 and sys.argv[1] == "--worker":
        try:
            sys.exit(work(sys.argv[2], sys.argv[3:] or ["timed", "hear", "tables"]))
        except SystemExit:
            raise
        except BaseException as e:   # the supervisor logs the code; say why here
            say(f"worker error {type(e).__name__}: {e}")
            sys.exit(1)
    elif len(sys.argv) > 1:
        sys.exit(supervise(sys.argv[1], sys.argv[2:] or ["timed", "hear", "tables"]))
    else:
        print(__doc__)
