"""Makes timed lyrics files for songs the plugin can't time by itself.

    python align.py --heard <folder> --survey <folder> --out <Lyrics folder> [--dry] [ids ...]

For every song listen.py has heard (heard/<id>.json) it looks at what "scdtest survey" found on the lyrics site:

  words on the site, sung in this file   -> the site's words, each line timed to where it was heard
  the site's pick is another song's words -> the words as heard (the plugin would have shown the wrong ones)
  no words on the site, singing heard     -> the words as heard (can have wrong words)
  the site's timed pick fits              -> nothing: the plugin already shows it
  no singing heard                        -> nothing

Files are written as <song number>.lrc, which the plugin uses for exactly that version of the song. A file that is
there and was not made by this tool is left alone. Prints one line per song; never the words.
"""
import argparse
import difflib
import json
import re
import unicodedata
from pathlib import Path

from make_lrc import NOISE, TAG, build as heard_lines, clock

RELATED = re.compile(
    r'soken|uematsu|primals|final\s*fantasy|ff\s*xiv|ff\s*14|square\s*enix|endwalker|shadowbringers|stormblood|'
    r'heavensward|dawntrail|realm\s*reborn|eorzea|祖堅|植松|ファイナルファンタジー', re.I)
TIME = re.compile(r'\[\d+:\d+(?:[.:]\d+)?\]|<\d+:\d+(?:[.:]\d+)?>')
CJK = re.compile(r'[\u3040-\u30ff\u3400-\u9fff]')


def safe_name(title):
    name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', '_', title).strip().rstrip('.')
    return name[:80].lower()


def tokens(text):
    """Words in lower case without marks; Japanese and Chinese go letter by letter."""
    text = unicodedata.normalize('NFKC', text).lower()
    out = []
    for word in re.findall(r"[^\W_]+(?:'[^\W_]+)?", text):
        word = word.replace("'", '')
        if CJK.search(word):
            out.extend(word)
        elif word:
            out.append(word)
    return out


def lyric_lines(candidate):
    """The entry's lines of words, without times, credits or empty lines."""
    text = candidate.get('Plain') or candidate.get('Synced') or ''
    lines = []
    for raw in text.splitlines():
        line = TIME.sub('', raw).strip()
        if not line or re.match(r'^\[\w+:.*\]$', line) or not tokens(line):
            continue
        lines.append(line)
    return lines


def heard_words(heard):
    """Every word heard with its time, leaving out what is clearly the model filling silence."""
    words = []
    for line in heard['lines']:
        if line['no_speech'] >= 0.7 or line['compression'] >= 2.6 or NOISE.search(line['text']):
            continue
        for w in line.get('words', []):
            for token in tokens(w['w']):
                words.append((token, w['t']))
    return words


def match(lines, words):
    """Finds the lyric lines in what was heard. Returns (matched words, [(line, time or None)])."""
    lyric = []            # (token, line index)
    for i, line in enumerate(lines):
        lyric.extend((t, i) for t in tokens(line))
    a = [t for t, _ in lyric]
    b = [t for t, _ in words]
    if not a or not b:
        return 0, []

    blocks = difflib.SequenceMatcher(None, a, b, autojunk=False).get_matching_blocks()
    matched = sum(m.size for m in blocks)

    # Per line: the time of its first word that was heard, moved back a little for each word before it.
    first = {}
    start_of = {}
    for pos, (_, i) in enumerate(lyric):
        start_of.setdefault(i, pos)
    for m in blocks:
        for k in range(m.size):
            i = lyric[m.a + k][1]
            if i not in first:
                before = (m.a + k) - start_of[i]
                first[i] = max(0.0, words[m.b + k][1] - 0.35 * before)

    timed = [(line, first.get(i)) for i, line in enumerate(lines)]
    return matched, timed


def fill(timed, song_seconds):
    """Lines nobody heard between two heard ones get a time in between; the rest (not in this cut) are dropped."""
    known = [i for i, (_, t) in enumerate(timed) if t is not None]
    if not known:
        return []
    out = []
    for i in range(known[0], known[-1] + 1):
        line, t = timed[i]
        if t is None:
            before = max(k for k in known if k < i)
            after = min(k for k in known if k > i)
            t0, t1 = timed[before][1], timed[after][1]
            if t1 - t0 > 40 * (after - before):
                continue        # a long stretch without words: this line isn't sung here
            t = t0 + (t1 - t0) * (i - before) / (after - before)
        out.append((t, line))
    # Times must go forward; a line that would go back is where the song came round again.
    result = []
    for t, line in out:
        if result and t <= result[-1][0]:
            t = result[-1][0] + 0.5
        if song_seconds and t > song_seconds + 5:
            break
        result.append((t, line))
    return result


def write(target, header, lines, dry):
    text = [f'[re:{TAG}]'] + header
    for i, (t, words) in enumerate(lines):
        text.append(f'{clock(t)}{words}')
        if i + 1 < len(lines) and lines[i + 1][0] - t > 25:
            text.append(clock(t + 12))
    if not dry:
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text('\n'.join(text) + '\n', encoding='utf-8')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('ids', nargs='*')
    ap.add_argument('--heard', required=True)
    ap.add_argument('--survey', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--dry', action='store_true')
    ap.add_argument('--min-words', type=int, default=14, help='words of an entry that must be heard to trust it')
    ap.add_argument('--min-share', type=float, default=0.45, help='share of the heard words the entry must explain')
    args = ap.parse_args()

    survey = Path(args.survey)
    rows = {str(r['Id']): r for r in json.loads((survey / 'survey.json').read_text(encoding='utf-8'))}
    out = Path(args.out)
    counts = {}

    def say(song, kind, detail=''):
        counts[kind] = counts.get(kind, 0) + 1
        row = rows.get(song)
        print(f'{song:>5}  {kind:<22} {(row["Title"] if row else "?")[:40]:<40} {detail}')

    files = sorted(Path(args.heard).glob('[0-9]*.json'), key=lambda p: int(p.stem))
    for path in files:
        song = path.stem
        if args.ids and song not in args.ids:
            continue
        row = rows.get(song)
        if row is None:
            continue
        heard = json.loads(path.read_text(encoding='utf-8'))
        words = heard_words(heard)
        own = heard_lines(heard)

        cache = survey / 'cache' / (safe_name(row['Title']) + '.json')
        candidates = json.loads(cache.read_text(encoding='utf-8'))['Candidates'] if cache.exists() else []
        candidates = [c for c in candidates if RELATED.search(c['Artist'] or '') or RELATED.search(c['Album'] or '')]

        best = None
        for c in candidates:
            lines = lyric_lines(c)
            if not lines:
                continue
            matched, timed = match(lines, words)
            share = matched / max(1, len(words))
            if best is None or matched > best[0]:
                best = (matched, share, c, timed)

        target = out / f'{song}.lrc'
        if target.exists() and TAG not in target.read_text(encoding='utf-8', errors='replace')[:300]:
            say(song, 'your own file kept')
            continue

        trusted = best is not None and best[0] >= args.min_words and best[1] >= args.min_share
        if trusted:
            matched, share, c, timed = best
            detail = f'entry {c["Id"]}: {matched} words heard ({share:.0%} of what was heard)'
            if row['Status'] == 'Synced' and row['PickId'] == c['Id']:
                say(song, 'site pick fits', detail)
                continue
            lines = fill(timed, row['Seconds'])
            if len(lines) < 3:
                say(song, 'too little matched', detail)
                continue
            write(target, [f'[by:words from lrclib.net entry {c["Id"]}, timed by listening to the game\'s file]'], lines, args.dry)
            say(song, 'site words, timed here', detail + f', {len(lines)} lines')
            continue

        detail = f'best entry explains {best[0]} words ({best[1]:.0%})' if best else 'no entry'
        if len(own) >= 6:
            write(target, ['[by:words as heard by a speech model, so some can be wrong]',
                           f'[la:{heard.get("language") or ""}]'], [(s, w) for s, _, w in own], args.dry)
            kind = 'heard, site pick wrong' if row['Status'] == 'Synced' else 'heard words'
            say(song, kind, detail + f', {len(own)} lines heard')
        elif row['Status'] == 'Synced':
            say(song, 'site pick unchecked', detail + f', {len(own)} sure lines heard')
        else:
            say(song, 'no singing heard', detail)

    print()
    for kind, n in sorted(counts.items(), key=lambda kv: -kv[1]):
        print(f'{n:>4}  {kind}')


if __name__ == '__main__':
    main()
