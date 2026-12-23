"""
Times song words against the game's own audio, with no listening by a person.

For each job (a text file of lines, an .ogg of the game's song) it:
  1. separates the singing from the instruments (Demucs),
  2. lines the given words up with the singing (Whisper, through stable-ts),
  3. writes one start time per line.

The words are read from files and never printed: only counts, times and scores go to the screen.

    python timing.py vocals  <ogg folder> <work folder> <id> [<id> ...]   how much singing each song has
    python timing.py align   <jobs.json> <ogg folder> <work folder> <out.json>
    python timing.py score   <truth.json> <out.json>                      compare with known times

jobs.json: [{ "key": "...", "ogg": 725, "lines": "path to a text file", "language": "en" }, ...]
"""
import contextlib
import hashlib
import json
import os
import sys

import numpy as np
import soundfile as sf
import torch
import torchaudio

DEVICE = "cuda" if torch.cuda.is_available() else "cpu"
# TIMING_THREADS caps how many processor threads are used, so a run can sit quietly beside a game.
if os.environ.get("TIMING_THREADS"):
    torch.set_num_threads(int(os.environ["TIMING_THREADS"]))
_demucs = None
_whisper = None


def demucs_model():
    global _demucs
    if _demucs is None:
        from demucs.pretrained import get_model
        _demucs = get_model("htdemucs").to(DEVICE).eval()
    return _demucs


def release_models(keep=None):
    """Only one model in memory at a time: drops the others ("demucs", "whisper", "ctc") before the next loads."""
    import gc
    global _demucs, _whisper, _ctc
    if keep != "demucs":
        _demucs = None
    if keep != "whisper":
        _whisper = None
    if keep != "ctc":
        _ctc = None
    gc.collect()


@contextlib.contextmanager
def lean_loading():
    """
    A model is normally built full of random numbers, and the real weights are then copied over them: twice
    the model in memory while it loads. In here the random fill is left out (memory that is never written
    is never taken) and the weights read from the file become the model's own, with no copy.
    """
    init = torch.nn.init
    names = ("kaiming_uniform_", "kaiming_normal_", "xavier_uniform_", "xavier_normal_", "uniform_", "normal_", "trunc_normal_")
    kept = {n: getattr(init, n) for n in names}
    load = torch.nn.Module.load_state_dict

    def as_they_are(self, state_dict, strict=True, assign=False):
        return load(self, state_dict, strict=strict, assign=True)

    for n in names:
        setattr(init, n, lambda tensor, *a, **k: tensor)
    torch.nn.Module.load_state_dict = as_they_are
    try:
        yield
    finally:
        for n in names:
            setattr(init, n, kept[n])
        torch.nn.Module.load_state_dict = load


def to_8bit(module):
    """Every Linear layer under this module becomes an 8-bit one (a quarter of the memory), one at a time."""
    from torch.ao.nn.quantized import dynamic
    from torch.ao.quantization import default_dynamic_qconfig
    for name, child in list(module.named_children()):
        if isinstance(child, torch.nn.Linear):
            with lean_loading():
                plain = torch.nn.Linear(child.in_features, child.out_features, bias=child.bias is not None)
            plain.weight = torch.nn.Parameter(child.weight.detach().float(), requires_grad=False)
            if child.bias is not None:
                plain.bias = torch.nn.Parameter(child.bias.detach().float(), requires_grad=False)
            plain.qconfig = default_dynamic_qconfig
            setattr(module, name, dynamic.Linear.from_float(plain))
        else:
            to_8bit(child)


def lean_whisper(name, listening):
    """
    Whisper in half the memory, on the processor. Its file holds 16-bit weights; the usual way makes a model
    of 32-bit ones (3 GB for "medium") and has the file's 1.5 GB beside it while loading. Here the file's
    weights are the model: every layer widens its own to 32 bits for the moment it works (Whisper's layers
    are written to do that), so the numbers that come out are the same.

    For listening the decoder works once per word piece, and widening it every time would cost seconds each:
    there its layers become 8-bit ones instead, which is also less memory. That is a slightly different model,
    used only where the words heard are matched loosely to the text anyway.
    """
    import whisper
    import stable_whisper
    from whisper.model import ModelDimensions, Whisper
    path = name
    if not os.path.isfile(path):
        root = os.path.join(os.getenv("XDG_CACHE_HOME", os.path.join(os.path.expanduser("~"), ".cache")), "whisper")
        path = os.path.join(root, os.path.basename(whisper._MODELS[name]))
        if not os.path.isfile(path):
            path = whisper._download(whisper._MODELS[name], root, False)
    with open(path, "rb") as f:
        checkpoint = torch.load(f, map_location="cpu", weights_only=True)
    with lean_loading():
        model = Whisper(ModelDimensions(**checkpoint["dims"]))
        model.load_state_dict(checkpoint["model_state_dict"])
    del checkpoint
    for part in model.modules():
        if isinstance(part, torch.nn.LayerNorm):
            part.float()                     # small, and worked with in 32 bits always
    # The decoder adds these two together before anything widens them: kept wide, so that sum is not rounded.
    model.decoder.token_embedding.float()
    model.decoder.positional_embedding.data = model.decoder.positional_embedding.data.float()
    for p in model.parameters():
        p.requires_grad_(False)
    if name in whisper._ALIGNMENT_HEADS:
        model.set_alignment_heads(whisper._ALIGNMENT_HEADS[name])
    if listening:
        if torch.backends.quantized.engine == "none":
            engines = [e for e in torch.backends.quantized.supported_engines if e != "none"]
            torch.backends.quantized.engine = engines[-1]
        to_8bit(model.decoder)
        model.dq = True
    stable_whisper.modify_model(model)
    import gc
    gc.collect()
    return model


def whisper_model(listening=False):
    """The Whisper model: `listening` for writing down what is heard, otherwise for lining given words up."""
    global _whisper
    form = "listen" if listening else "exact"
    if _whisper is None or _whisper[0] != form:
        release_models()
        name = os.environ.get("TIMING_MODEL", "large-v3")
        if DEVICE == "cpu":
            model = lean_whisper(name, listening)
        else:
            import stable_whisper
            model = stable_whisper.load_model(name, device=DEVICE)
        _whisper = (form, model)
    return _whisper[1]


def load_stereo(path):
    """The first two channels (the song itself; later pairs are the game's extra layers), as a tensor."""
    data, rate = sf.read(path, dtype="float32", always_2d=True)
    wav = torch.from_numpy(data.T.copy())
    if wav.shape[0] == 1:
        wav = wav.repeat(2, 1)
    return wav, rate, data.shape[1]


def vocals_16k(ogg, work, pair=0):
    """The singing alone, mono at 16 kHz. Kept in the work folder: separating is the slow part."""
    name = os.path.splitext(os.path.basename(ogg))[0] + (f"_p{pair}" if pair else "")
    cache = os.path.join(work, name + ".vocals.npy")
    meta = os.path.join(work, name + ".vocals.json")
    if os.path.exists(cache) and os.path.exists(meta):
        return np.load(cache), json.load(open(meta))

    # Read in blocks, keeping two channels: a game file can hold a dozen, and all of them at once is a lot.
    kept = []
    with sf.SoundFile(ogg) as f:
        rate, channels, frames = f.samplerate, f.channels, 0
        first = min(pair * 2, max(0, channels - 2))
        for block in f.blocks(blocksize=rate * 20, dtype="float32", always_2d=True):
            frames += block.shape[0]
            kept.append(block[:, first:first + 2].copy())
    wav = torch.from_numpy(np.concatenate(kept).T.copy())
    del kept
    if wav.shape[0] == 1:
        wav = wav.repeat(2, 1)

    release_models("demucs")
    model = demucs_model()
    if rate != model.samplerate:
        wav = torchaudio.functional.resample(wav, rate, model.samplerate)
    ref = wav.mean(0)
    mean, std = ref.mean(), ref.std() + 1e-8
    from demucs.apply import apply_model
    # In pieces of two and a half minutes that overlap by twelve seconds and fade into each other: the model
    # works in windows of a few seconds anyway, and a whole long song at once takes four times its size.
    rate_m = model.samplerate
    step, lap, length = 150 * rate_m, 6 * rate_m, wav.shape[1]
    index = model.sources.index("vocals")
    vocals = torch.zeros(length)
    weight = torch.zeros(length)
    for at in range(0, length, step):
        a, b = max(0, at - lap), min(length, at + step + lap)
        with torch.no_grad():
            got = apply_model(model, ((wav[:, a:b] - mean) / std)[None], device=DEVICE, split=True, overlap=0.25, progress=False)[0]
        piece = (got[index] * std + mean).mean(0).cpu()
        del got
        w = torch.ones(b - a)
        ramp = min(2 * lap, b - a)
        if a > 0:
            w[:ramp] = torch.linspace(0, 1, ramp + 2)[1:-1]
        if b < length:
            w[-ramp:] = torch.minimum(w[-ramp:], torch.linspace(1, 0, ramp + 2)[1:-1])
        vocals[a:b] += piece * w
        weight[a:b] += w
    vocals /= weight.clamp_min(1e-6)
    whole = wav.mean(0)

    # How much of the song is singing: the share of seconds in which the voice part is clearly there.
    hop = model.samplerate
    n = vocals.shape[0] // hop
    if n > 0:
        v = vocals[: n * hop].reshape(n, hop).pow(2).mean(1).sqrt()
        w = whole[: n * hop].reshape(n, hop).pow(2).mean(1).sqrt()
        loud = (v > 0.02) & (v > 0.15 * (w + 1e-6))
        share = float(loud.float().mean())
        level = float(v.mean() / (w.mean() + 1e-8))
    else:
        share, level = 0.0, 0.0

    out = torchaudio.functional.resample(vocals, model.samplerate, 16000).cpu().numpy().astype(np.float32)
    info = {"seconds": frames / rate, "channels": channels, "rate": rate, "voice_share": share, "voice_level": level}
    np.save(cache, out)
    json.dump(info, open(meta, "w"))
    del wav, ref, vocals, weight, whole
    release_models()
    return out, info


def loop_points(oggs, song):
    """Loop start and end in seconds, from the list the export tool writes (0, 0 when the song does not loop)."""
    path = os.path.join(oggs, "loops.tsv")
    if os.path.exists(path):
        for row in open(path):
            cells = row.split("\t")
            if cells[0] == str(song):
                return float(cells[2]), float(cells[3])
    return 0.0, 0.0


def mix_16k(ogg, pair=0):
    """The song as it is (singing and instruments), mono at 16 kHz."""
    data, rate = sf.read(ogg, dtype="float32", always_2d=True)
    first = min(pair * 2, max(0, data.shape[1] - 2))
    wav = torch.from_numpy(data[:, first:first + 2].mean(1).copy())
    return torchaudio.functional.resample(wav, rate, 16000).numpy().astype(np.float32)


def read_lines(path):
    return [l.strip() for l in open(path, encoding="utf-8").read().split("\n") if l.strip()]


def line_hash(text):
    """Sixteen bits of a line's letters: enough to tell the plugin "this is line 7", says nothing of the words."""
    # Plain a-z and 0-9 only, so the plugin (C#) and this tool always agree on it.
    letters = "".join(ch.lower() for ch in text if ch.isascii() and ch.isalnum())
    return int.from_bytes(hashlib.sha1(letters.encode("ascii")).digest()[:2], "big")


def align_lines(audio, lines, language):
    """One (start, end, score) per line; score is how sure the model is of the words, 0..1."""
    model = whisper_model()
    result = model.align(audio, "\n".join(lines), language=language, original_split=True, verbose=None)
    out = []
    segments = result.segments
    if len(segments) != len(lines):
        # stable-ts drops lines it could not place at all; match what is left by order of text.
        placed = {}
        j = 0
        for seg in segments:
            text = seg.text.strip()
            while j < len(lines) and lines[j].strip() != text:
                j += 1
            if j < len(lines):
                placed[j] = seg
                j += 1
        segments = [placed.get(i) for i in range(len(lines))]
    for seg in segments:
        if seg is None:
            out.append((-1.0, -1.0, 0.0))
            continue
        probs = [w.probability for w in (seg.words or []) if w.probability is not None]
        out.append((float(seg.start), float(seg.end), float(np.mean(probs)) if probs else 0.0))
    return out


_ctc = None


def ctc_model():
    global _ctc
    if _ctc is None:
        release_models()
        bundle = torchaudio.pipelines.MMS_FA
        if DEVICE == "cpu":
            with lean_loading():
                model = bundle.get_model(with_star=True)
        else:
            model = bundle.get_model(with_star=True)
        _ctc = (model.to(DEVICE).eval(), bundle.get_dict(star="*"))
    return _ctc


def romanize(text):
    """Lower-case letters a-z and the apostrophe: what the alignment model knows."""
    import unicodedata
    flat = unicodedata.normalize("NFKD", text.lower().replace("\u2019", "'").replace("\u00e6", "ae").replace("\u0153", "oe"))
    out = []
    for ch in flat:
        if "a" <= ch <= "z" or ch == "'":
            out.append(ch)
        elif ch.isspace() or ch in "-/":
            out.append(" ")
    return "".join(out).split()


def align_lines_ctc(audio, lines, star_between):
    """
    One (start, end, score) per line by the classic way: a model says which letter it hears in every 20 ms,
    and the one best in-order path through all the letters of the text is found. With star_between, anything
    may sit between two lines (humming, a choir's "aah", a verse the text leaves out).
    """
    model, dictionary = ctc_model()
    wave = torch.from_numpy(audio)
    chunks = []
    step = 16000 * 30
    with torch.inference_mode():
        for at in range(0, len(wave), step):
            piece = wave[at: at + step]
            if len(piece) < 400:
                break
            emission, _ = model(piece[None].to(DEVICE))
            chunks.append(emission[0].float().cpu())
    emission = torch.cat(chunks)                       # frames x symbols, log-probabilities
    seconds_per_frame = len(audio) / 16000 / emission.shape[0]

    star = dictionary["*"]
    tokens, owner = [], []                             # owner: which line a token belongs to (-1: a star)
    for i, line in enumerate(lines):
        words = romanize(line)
        if star_between and tokens and words:
            tokens.append(star)
            owner.append(-1)
        for word in words:
            for ch in word:
                if ch in dictionary:
                    tokens.append(dictionary[ch])
                    owner.append(i)
    if not tokens or len(tokens) >= emission.shape[0]:
        return [(-1.0, -1.0, 0.0)] * len(lines)

    targets = torch.tensor([tokens], dtype=torch.int32)
    path, scores = torchaudio.functional.forced_align(emission[None], targets, blank=0)
    spans = torchaudio.functional.merge_tokens(path[0], scores[0].exp())   # one span per token, in order

    first, last, total, count = {}, {}, {}, {}
    for span, line in zip(spans, owner):
        if line < 0:
            continue
        first.setdefault(line, span.start)
        last[line] = span.end - 1
        total[line] = total.get(line, 0.0) + float(span.score)
        count[line] = count.get(line, 0) + 1
    out = []
    for i in range(len(lines)):
        if i in first:
            out.append((first[i] * seconds_per_frame, (last[i] + 1) * seconds_per_frame, total[i] / count[i]))
        else:
            out.append((-1.0, -1.0, 0.0))
    return out


def hear_words(audio, language):
    """What the model hears, written down by itself: (word, start, end) for every word, in order."""
    model = whisper_model(listening=True)
    result = model.transcribe(audio, language=language, word_timestamps=True, vad=False, verbose=None,
                              condition_on_previous_text=False, regroup=False)
    heard = []
    for seg in result.segments:
        for w in seg.words or []:
            for part in romanize(w.word):
                heard.append((part, float(w.start), float(w.end)))
    return heard


_alike = {}


def alike(a, b):
    """How much two words are the same word, 0..1 (singing gets misheard by a letter or two)."""
    if a == b:
        return 1.0
    if abs(len(a) - len(b)) > 3 or min(len(a), len(b)) < 3:
        return 0.0
    got = _alike.get((a, b))
    if got is None:
        import difflib
        got = difflib.SequenceMatcher(None, a, b).ratio()
        got = got if got >= 0.75 else 0.0
        _alike[(a, b)] = got
    return got


def match_heard(heard, lines):
    """
    One (start, end, score) per line from the heard words: the given text and the heard text are laid side by
    side in order (the longest run of shared words wins), and a line is placed where most of its letters were
    heard close together. Score is the share of the line's letters that were heard. Lines not heard get -1.
    """
    text = []                                           # (word, line)
    for i, line in enumerate(lines):
        for word in romanize(line):
            text.append((word, i))
    n, m = len(text), len(heard)
    if n == 0 or m == 0:
        return [(-1.0, -1.0, 0.0)] * len(lines)
    # Worked from the end backwards, so that where a line is sung more than once its first singing is the one found.
    best = [[0.0] * (m + 1) for _ in range(n + 1)]
    gain = [[0.0] * m for _ in range(n)]
    heard_words = [h[0] for h in heard]
    for i in range(n - 1, -1, -1):
        a = text[i][0]
        size = len(a)
        row, below, grow = best[i], best[i + 1], gain[i]
        for j in range(m - 1, -1, -1):
            b = heard_words[j]
            g = size if a == b else alike(a, b) * size
            v = below[j]
            if g > 0:
                grow[j] = g
                if below[j + 1] + g > v:
                    v = below[j + 1] + g
            if row[j + 1] > v:
                v = row[j + 1]
            row[j] = v
    pairs = {}                                          # line -> [(text index, heard index)]
    i, j = 0, 0
    while i < n and j < m:
        if gain[i][j] > 0 and abs(best[i][j] - (best[i + 1][j + 1] + gain[i][j])) < 1e-6:
            pairs.setdefault(text[i][1], []).append((i, j))
            i, j = i + 1, j + 1
        elif best[i + 1][j] >= best[i][j + 1]:
            i += 1
        else:
            j += 1
    first_word = {}
    letters = {}
    words = {}
    for index, (word, line) in enumerate(text):
        first_word.setdefault(line, index)
        letters[line] = letters.get(line, 0) + len(word)
        words[line] = words.get(line, 0) + 1
    out = []
    for line in range(len(lines)):
        got = sorted(pairs.get(line, []))
        if not got:
            out.append((-1.0, -1.0, 0.0))
            continue
        # The tightest stretch of heard words that holds the matches: stray far-off matches of small words go.
        room = 2 * words[line] + 2
        keep = max(([p for p in got if q[1] <= p[1] < q[1] + room] for q in got),
                   key=lambda group: sum(gain[a][b] for a, b in group))
        share = sum(gain[a][b] for a, b in keep) / max(1, letters[line])
        if share < 0.6 or len(keep) < min(2, words[line]):
            out.append((-1.0, -1.0, round(float(share), 3)))
            continue
        a, b = keep[0]
        start = heard[b][1]
        missing = a - first_word[line]                  # the line's first words were not heard: start a bit earlier
        if missing > 0:
            start = max(0.0, start - 0.4 * missing)
        out.append((start, heard[keep[-1][1]][2], float(share)))
    return out


def place(audio, lines, language, method):
    if method == "hear":
        return match_heard(hear_words(audio, language), lines)
    if method == "ctc":
        return align_lines_ctc(audio, lines, False)
    if method == "ctcstar":
        return align_lines_ctc(audio, lines, True)
    return align_lines(audio, lines, language)


def cmd_vocals(args):
    oggs, work = args[0], args[1]
    os.makedirs(work, exist_ok=True)
    for song in args[2:]:
        path = os.path.join(oggs, f"{song}.ogg")
        if not os.path.exists(path):
            print(f"{song}\tmissing")
            continue
        try:
            _, info = vocals_16k(path, work)
            print(f"{song}\t{info['seconds']:.0f}s\tch {info['channels']}\tvoice share {info['voice_share']:.2f}\tlevel {info['voice_level']:.2f}", flush=True)
        except Exception as e:
            print(f"{song}\terror {type(e).__name__}: {e}", flush=True)


def cmd_align(args):
    jobs = json.load(open(args[0], encoding="utf-8"))
    align_jobs(jobs, args[1], args[2], args[3], os.environ.get("TIMING_METHOD", "whisper"),
               once=bool(os.environ.get("TIMING_ONCE")))


def align_jobs(jobs, oggs, work, out_path, method, once=False, only=None, say=print, before_song=None):
    """
    Runs one method over a list of jobs, saving after every song so a stopped run carries on where it was.
    `only`: just these keys. `before_song(result file, key, method)`: called before each song that needs
    work (the gentle runner checks memory there, and ends its worker after one song); False leaves the song out.
    """
    import time
    os.makedirs(work, exist_ok=True)
    done = json.load(open(out_path, encoding="utf-8")) if os.path.exists(out_path) else {}
    for job in jobs:
        key = job["key"]
        if key in done or (only is not None and key not in only):
            continue
        lines = read_lines(job["lines"])
        ogg = os.path.join(oggs, f"{job['ogg']}.ogg")
        if not lines or not os.path.exists(ogg):
            say(f"{key}\tskipped ({len(lines)} lines, audio {'ok' if os.path.exists(ogg) else 'missing'})")
            continue
        if before_song and before_song(out_path, key, method) is False:
            continue
        t0 = time.time()
        audio, info = vocals_16k(ogg, work, job.get("pair", 0))
        if method == "whispermix":
            audio = mix_16k(ogg, job.get("pair", 0))
        t1 = time.time()
        # "unroll": play it as an album does, through the loop again, up to that many seconds.
        unroll = job.get("unroll")
        # once: the file once through, as it is. Enough for "hear", which only places what it hears and so has
        # no need of audio for every repeat the text writes out.
        if job.get("passes") == 2 and not once:
            start, end = loop_points(oggs, job["ogg"])
            unroll = end + (end - start) if end > start + 1 else None
        if unroll:
            start, end = loop_points(oggs, job["ogg"])
            if end > start + 1:
                through = audio[: int(end * 16000)]
                again = audio[int(start * 16000): int(end * 16000)]
                parts = [through]
                while sum(len(p) for p in parts) < unroll * 16000:
                    parts.append(again)
                audio = np.concatenate(parts)[: int(unroll * 16000)]
        limit = job.get("seconds")
        if limit:
            audio = audio[: int(limit * 16000)]
        # "span": the game's cut holds only these lines of the text (found by listening first, heard_span):
        # the others get no time, and are not forced into audio they are not in.
        span = job.get("span")
        whole = lines
        if span:
            lines = whole[span[0]:span[1]]
        try:
            if method == "hear":
                # Listening is the slow part and does not depend on the words: keep what was heard, so the
                # matching can be redone (or a stopped run picked up) without listening again.
                name = f"{job['ogg']}" + (f"_p{job['pair']}" if job.get("pair") else "")
                model_name = os.environ.get("TIMING_MODEL", "large-v3")
                kept = os.path.join(work, f"{name}_{len(audio)}.heard.{model_name}.json")
                if os.path.exists(kept):
                    heard = [tuple(h) for h in json.load(open(kept, encoding="utf-8"))]
                else:
                    heard = hear_words(audio, job.get("language", "en"))
                    json.dump(heard, open(kept, "w", encoding="utf-8"))
                placed = match_heard(heard, lines)
            else:
                placed = place(audio, lines, job.get("language", "en"), method)
        except Exception as e:
            say(f"{key}\terror {type(e).__name__}: {e}")
            continue
        scores = [p for _, _, p in placed]
        part = ""
        if span:
            placed = [(-1.0, -1.0, 0.0)] * span[0] + list(placed) + [(-1.0, -1.0, 0.0)] * (len(whole) - span[1])
            part = f" (of them {span[0] + 1}-{span[1]})"
        lines = whole
        done[key] = {
            "ogg": job["ogg"],
            "voice_share": info["voice_share"],
            "lines": [[round(s, 2), round(e, 2), round(p, 3), line_hash(t)] for (s, e, p), t in zip(placed, lines)],
        }
        if span:
            done[key]["span"] = list(span)
        say(f"{key}\t{len(lines)} lines{part}\tmean score {np.mean(scores):.2f}\tlow (<0.3) {sum(1 for p in scores if p < 0.3)}\tvoice {info['voice_share']:.2f}\t(separate {t1 - t0:.0f}s, align {time.time() - t1:.0f}s)")
        # Written beside and moved into place, so a run stopped mid-write cannot leave half a file.
        with open(out_path + ".new", "w", encoding="utf-8") as f:
            json.dump(done, f)
        os.replace(out_path + ".new", out_path)


def cmd_score(args):
    truth = json.load(open(args[0], encoding="utf-8"))
    out = json.load(open(args[1], encoding="utf-8"))
    every = []
    for key, want in truth.items():
        got = out.get(key)
        if not got:
            continue
        errors = []
        for (t, limit), line in zip(want, got["lines"]):
            if t < 0 or t > limit or line[0] < 0:
                continue
            errors.append(line[0] - t)
        if not errors:
            continue
        e = np.array(errors)
        every.extend(errors)
        print(f"{key[:44]:44s} lines {len(e):3d}  median {np.median(e):+6.2f}s  |err| median {np.median(np.abs(e)):5.2f}s  within 1s {np.mean(np.abs(e) <= 1) * 100:3.0f}%  within 2s {np.mean(np.abs(e) <= 2) * 100:3.0f}%")
    if every:
        e = np.array(every)
        print(f"ALL: {len(e)} lines, |err| median {np.median(np.abs(e)):.2f}s, within 1s {np.mean(np.abs(e) <= 1) * 100:.0f}%, within 2s {np.mean(np.abs(e) <= 2) * 100:.0f}%")


def heard_span(lines):
    """
    From what listening found (a "hear" result's lines): the stretch of the text the game's file holds, as
    [first line, one past the last], or None when it holds about all of it or too little was heard to say.
    A fight's cut is often one verse of the song, or starts at the second: the text has every line.
    """
    count = len(lines)
    heard = [i for i, line in enumerate(lines) if line[0] >= 0]
    # A stray match far from the rest (a common word heard elsewhere) does not stretch the span.
    while len(heard) > 4 and heard[1] - heard[0] > 4:
        heard = heard[1:]
    while len(heard) > 4 and heard[-1] - heard[-2] > 4:
        heard = heard[:-1]
    if len(heard) < 4:
        return None
    # One line of room each side: the first and last line of a cut are the ones most often misheard.
    first, last = max(0, heard[0] - 1), min(count, heard[-1] + 2)
    if last - first > 0.8 * count or len(heard) < 0.5 * (last - first):
        return None
    return [first, last]


def fold(t, start, end):
    """A time in the song played twice through, as a time in the file itself."""
    if t < 0 or end <= start + 1 or t < end:
        return t
    return start + (t - end) % (end - start)


def combine(results, start, end, span=None):
    """
    One time per line out of several methods' answers, or None when they do not back each other up.

    No single method can be trusted on its own (each is badly wrong on some songs, without knowing it), but two
    that work differently rarely make the same mistake. A line counts as confirmed when two methods put it within
    two seconds of each other; a song is kept when at least half its lines are confirmed. The method that agrees
    most with the others then gives the times, for its confirmed lines only: measured on songs with known times,
    confirmed lines were right nearly every time and the others about one time in three, whichever way they were
    filled in (the chosen method's own time, the other method's, or spread evenly between neighbours). A line
    left out just leaves a gap on screen.

    Lines a method piled onto one moment (it ran out of audio, or gave up) are not placed at all, so that two
    methods piling at the end of the file do not confirm each other.

    `span`: the game's cut holds only these lines of the text; half of those must be confirmed, not half of all.
    """
    count = len(results[0])
    inside = (span[1] - span[0]) if span else count
    if any(len(r) != count for r in results) or count == 0:
        return None
    times = [[fold(line[0], start, end) for line in r] for r in results]
    for t in times:
        piled = [i for i in range(count)
                 if (i > 0 and abs(t[i] - t[i - 1]) < 0.1) or (i + 1 < count and abs(t[i] - t[i + 1]) < 0.1)]
        for i in piled:
            t[i] = -1.0
    agree = [[False] * count for _ in results]
    for a in range(len(results)):
        for b in range(len(results)):
            if a == b:
                continue
            for i in range(count):
                if times[a][i] >= 0 and times[b][i] >= 0 and abs(times[a][i] - times[b][i]) <= 2.0:
                    agree[a][i] = True
    totals = [sum(x) for x in agree]
    best = max(range(len(results)), key=lambda m: totals[m])
    confirmed = agree[best]
    share = totals[best] / max(1, inside)
    if share < 0.5 or totals[best] < min(4, inside):
        return {"share": share, "best": best, "times": None}

    mine = times[best]
    out = [-1.0] * count
    # Confirmed lines, minus any that run backwards (a wrong pair, or the words of a second time through).
    last = -1.0
    kept = []
    for i in range(count):
        if not confirmed[i]:
            continue
        if mine[i] < last - 0.5:
            later = [mine[j] for j in range(i + 1, count) if confirmed[j]][:3]
            if later and all(x < last for x in later):
                break                      # the text starts over: the song's second time through
            continue
        out[i] = mine[i]
        last = mine[i]
        kept.append(i)
    if len(kept) < min(4, count):
        return {"share": share, "best": best, "times": None}
    return {"share": share, "best": best, "times": [round(t, 2) for t in out]}


def cmd_table(args):
    """
    table <songs.json> <ogg folder> <out timings.json> <method out.json> [<method out.json> ...]

    songs.json: [{ "key", "source", optional "timeline" (the table's key; the key itself otherwise), optional
    "skip": true (already served another way), "title" }]. The game file the times were made on is the one the
    methods' results name.
    """
    songs = json.load(open(args[0], encoding="utf-8"))
    oggs, out_path = args[1], args[2]
    outs = [json.load(open(p, encoding="utf-8")) for p in args[3:]]
    table = {}
    for song in songs:
        key = song["key"]
        if song.get("skip"):
            continue
        have = [o[key] for o in outs if key in o]
        got = [h["lines"] for h in have]
        if len(got) < 2:
            print(f"{key:>6}  not timed by two methods  {song.get('title', '')}")
            continue
        files = {int(h.get("ogg", key)) for h in have}
        if len(files) != 1:
            print(f"{key:>6}  the methods ran on different files  {song.get('title', '')}")
            continue
        file = files.pop()
        start, end = loop_points(oggs, file)
        span = next((h["span"] for h in have if h.get("span")), None)
        result = combine(got, start, end, span)
        if result is None:
            print(f"{key:>6}  methods disagree on the number of lines  {song.get('title', '')}")
            continue
        voice = max(o[key].get("voice_share", 0) for o in outs if key in o)
        if result["times"] is None:
            print(f"{key:>6}  NOT KEPT  agreement {result['share'] * 100:3.0f}%  voice {voice:.2f}  {song.get('title', '')}")
            continue
        shown = sum(1 for t in result["times"] if t >= 0)
        cut = f" (the cut holds lines {span[0] + 1}-{span[1]})" if span else ""
        print(f"{key:>6}  kept      agreement {result['share'] * 100:3.0f}%  voice {voice:.2f}  {shown}/{len(result['times'])} lines{cut}  {song.get('title', '')}")
        slot = str(song.get("timeline", key))
        if slot in table:
            print(f"{key:>6}  its song already has an entry in the table  {song.get('title', '')}")
            continue
        table[slot] = {"source": song["source"], "file": file, "times": result["times"], "hashes": [line[3] for line in got[0]]}
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n" + ",\n".join(f'  "{k}": ' + json.dumps(v, ensure_ascii=False) for k, v in table.items()) + "\n}\n")
    print(f"{len(table)} of {len(songs)} songs kept")


def cmd_gate(args):
    """gate <truth.json> <method out.json> ... : how good the kept timings are on songs with known times."""
    truth = json.load(open(args[0], encoding="utf-8"))
    outs = [json.load(open(p, encoding="utf-8")) for p in args[1:]]
    every = []
    for key, want in truth.items():
        got = [o[key]["lines"] for o in outs if key in o]
        if len(got) < 2:
            continue
        result = combine(got, 0.0, 0.0)
        if result is None:
            continue
        if result["times"] is None:
            print(f"{key[:40]:40s} not kept (agreement {result['share'] * 100:3.0f}%)")
            continue
        errors = [t - w[0] for t, w in zip(result["times"], want) if t >= 0 and w[0] <= w[1]]
        e = np.array(errors)
        bias = float(np.median(e))
        every.extend(e - bias)
        print(f"{key[:40]:40s} kept, agreement {result['share'] * 100:3.0f}%, {len(e)}/{len(want)} lines, album offset {bias:+.2f}s, after it: within 1s {np.mean(np.abs(e - bias) <= 1) * 100:3.0f}%  within 2s {np.mean(np.abs(e - bias) <= 2) * 100:3.0f}%")
    if every:
        e = np.array(every)
        print(f"KEPT LINES: {len(e)}, within 1s {np.mean(np.abs(e) <= 1) * 100:.0f}%, within 2s {np.mean(np.abs(e) <= 2) * 100:.0f}%")


def steady_shift(got, want):
    """
    For words that already have times (from the lyrics site, timed to the soundtrack album): how far the game's
    own audio runs from those times, as one number, or None when there is no one number.

    Each line's difference (heard - album) is taken; when the album track is the game's file with a different
    lead-in, the differences cluster tightly around one value. When the album is another cut or recording they
    scatter or drift, and nothing is returned: a wrong line-up cannot fake a tight cluster against times it was
    never shown.
    """
    count = len(got)
    times = [line[0] for line in got]
    usable = [i for i in range(count) if times[i] >= 0 and want[i][0] <= want[i][1]
              and not ((i > 0 and abs(times[i] - times[i - 1]) < 0.1) or (i + 1 < count and abs(times[i] - times[i + 1]) < 0.1))]
    if len(usable) < 8:
        return None
    diff = np.array([times[i] - want[i][0] for i in usable])
    middle = float(np.median(diff))
    near = np.abs(diff - middle) <= 0.6
    if near.mean() < 0.5 or near.sum() < 8:
        return None
    tight = diff[near]
    # One number must hold from start to end of the song: the two halves may not sit apart.
    half = len(tight) // 2
    if abs(float(np.median(tight[:half])) - float(np.median(tight[half:]))) > 0.5:
        return None
    return {"shift": float(np.median(tight)), "share": float(near.mean()), "lines": int(near.sum())}


def trusted_shifts(gots, want):
    """
    steady_shift of every method, without the ones not to be believed.

    A difference of up to three seconds is what an album's lead-in makes, and one method finding it is enough.
    A bigger one can also come from a line-up that slipped by a whole verse (the chorus sung again 244 seconds
    later fits just as tightly): then a second method must put a quarter of the lines there too.
    """
    count = len(want)
    kept = []
    for n, got in enumerate(gots):
        found = steady_shift(got, want)
        if not found:
            continue
        if abs(found["shift"]) > 3:
            others = [sum(1 for i in range(count) if o[i][0] >= 0 and abs(o[i][0] - want[i][0] - found["shift"]) <= 1)
                      for m, o in enumerate(gots) if m != n]
            if not others or max(others) < 0.25 * count:
                continue
        kept.append(found)
    return kept


def stepped_shift(gots, want):
    """
    The same question as steady_shift, for a song where the answer changes along the way: the game's cut has a
    few bars more or less than the album's somewhere, so the words run 0.1 s off up to there and 3.3 s after.

    Only lines that two methods of different kinds place within a second of each other are looked at (each
    method alone is wrong on whole stretches of such songs). Their differences from the album's times must
    form a few level stretches, at least four lines each, that start small, move one way only and never jump
    far: anything else is the methods being lost, not a property of the recording.
    Returns {"steps": [[album time from, difference], ...], "lines": n, "until": album time} or None.
    """
    count = len(want)
    per = []
    for got in gots:
        times = [line[0] for line in got]
        per.append({i: times[i] - want[i][0] for i in range(count)
                    if times[i] >= 0 and want[i][0] <= want[i][1]
                    and not ((i > 0 and abs(times[i] - times[i - 1]) < 0.1) or (i + 1 < count and abs(times[i] - times[i + 1]) < 0.1))})
    if len(per) < 2:
        return None
    sure = []
    for i in range(count):
        ds = sorted(p[i] for p in per if i in p)
        # The two closest answers: with three methods one may be off without spoiling the line.
        pairs = [(b - a, (a + b) / 2) for a, b in zip(ds, ds[1:])]
        if pairs and min(pairs)[0] <= 1.0:
            sure.append((i, want[i][0], min(pairs)[1]))

    runs, cur = [], []
    for n, item in enumerate(sure):
        if not cur:
            cur = [item]
            continue
        level = float(np.median([c[2] for c in cur]))
        if abs(item[2] - level) <= 0.6:
            cur.append(item)
            continue
        # Off the level: the start of a new one if the lines after it stay with it, a stray line otherwise.
        ahead = [x[2] for x in sure[n + 1:n + 4]]
        there = float(np.median([item[2]] + ahead))
        if sum(1 for d in ahead if abs(d - there) <= 0.6) >= 2 and abs(there - level) > 0.6:
            runs.append(cur)
            cur = [item]
    if cur:
        runs.append(cur)
    runs = [r for r in runs if len(r) >= 4]
    merged = []
    for r in runs:
        if merged and abs(np.median([c[2] for c in merged[-1]]) - np.median([c[2] for c in r])) <= 0.6:
            merged[-1] = merged[-1] + r
        else:
            merged.append(r)
    runs = merged
    inside = sum(len(r) for r in runs)
    if not runs or inside < 10:
        return None
    levels = [float(np.median([c[2] for c in r])) for r in runs]
    moves = [b - a for a, b in zip(levels, levels[1:])]
    if abs(levels[0]) > 3 or any(abs(m) > 8 for m in moves):
        return None
    if moves and not (all(m > 0 for m in moves) or all(m < 0 for m in moves)):
        return None
    # The stretches must cover most of the lines from the first to the last of them.
    first, last = runs[0][0][0], runs[-1][-1][0]
    if inside / (last - first + 1) < 0.6:
        return None
    steps = [[0.0, levels[0]]]
    for k in range(1, len(runs)):
        steps.append([round((runs[k - 1][-1][1] + runs[k][0][1]) / 2, 2), levels[k]])
    return {"steps": steps, "lines": inside, "until": runs[-1][-1][1]}


def cmd_calib(args):
    """calib <jobs.json> <truth.json> <out calibration.json> <method out.json> [<method out.json> ...]"""
    jobs = {j["key"]: j for j in json.load(open(args[0], encoding="utf-8"))}
    truth = json.load(open(args[1], encoding="utf-8"))
    outs = [json.load(open(p, encoding="utf-8")) for p in args[3:]]
    table = {}
    measured = 0
    for key, job in jobs.items():
        want = truth.get(key)
        if not want or not job.get("lrclib"):
            continue
        gots = [o[key]["lines"] for o in outs if key in o and len(o[key]["lines"]) == len(want)]
        if not gots:
            continue
        measured += 1
        file = {int(o[key].get("ogg", job["ogg"])) for o in outs if key in o}
        file = file.pop() if len(file) == 1 else int(job["ogg"])
        found = trusted_shifts(gots, want)
        label = f"{key[:40]:40s}"
        if not found:
            stepped = stepped_shift(gots, want)
            if not stepped:
                print(f"{label} no steady difference")
                continue
            # As for one number: the plugin adds the opposite of the difference to its clock.
            steps = [[at, round(-d, 2)] for at, d in stepped["steps"]]
            entry = {"lrclib": int(job["lrclib"]), "seconds": float(job.get("album", 0)), "file": file,
                     "shift": steps[0][1], "steps": steps[1:], "lines": stepped["lines"]}
            table.setdefault(str(job.get("timeline", job["ogg"])), []).append(entry)
            print(f"{label} words {steps[0][1]:+.2f}s, then " + ", ".join(f"{d:+.2f}s from {at:.0f}s" for at, d in steps[1:])
                  + f"  ({stepped['lines']} lines two methods agree on, up to {stepped['until']:.0f}s)")
            continue
        shifts = [f["shift"] for f in found]
        if max(shifts) - min(shifts) > 0.5:
            print(f"{label} the methods differ ({', '.join(f'{s:+.2f}' for s in shifts)})")
            continue
        best = max(found, key=lambda f: f["lines"])
        # The game's audio runs `shift` seconds from the album times; the plugin adds the opposite to its clock.
        entry = {"lrclib": int(job["lrclib"]), "seconds": float(job.get("album", 0)), "file": file,
                 "shift": round(-float(np.mean(shifts)), 2), "lines": best["lines"]}
        table.setdefault(str(job.get("timeline", job["ogg"])), []).append(entry)
        print(f"{label} words {entry['shift']:+.2f}s  ({len(found)} method(s), {best['lines']} lines, {best['share'] * 100:.0f}% of them steady)")
    with open(args[2], "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n" + ",\n".join(f'  "{k}": ' + json.dumps(v) for k, v in table.items()) + "\n}\n")
    print(f"{sum(len(v) for v in table.values())} of {measured} measured songs get a correction ({len(jobs)} on the list)")


if __name__ == "__main__":
    mode = sys.argv[1] if len(sys.argv) > 1 else ""
    {"vocals": cmd_vocals, "align": cmd_align, "score": cmd_score, "table": cmd_table, "gate": cmd_gate,
     "calib": cmd_calib}.get(mode, lambda a: print(__doc__))(sys.argv[2:])
