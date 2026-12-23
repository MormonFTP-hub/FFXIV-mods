"""Turns what listen.py heard into timed lyrics files (.lrc) the plugin reads.

    python make_lrc.py --heard <folder of id.json> --out <Lyrics folder> [--min-lines 4] [ids ...]

Only lines the speech model was sure about are kept; a song with fewer than --min-lines such lines is taken to
have no singing and gets no file. Prints one line per song; never the words.
The files are named <song number>.lrc, which the plugin uses for exactly that version of the song.
A file that is already there and was not made by this tool (no "[re:" line naming it) is left alone.
"""
import argparse
import json
import re
from pathlib import Path

TAG = 'Song Subtitles listen tool'

# What speech models say when there is music and nobody sings.
NOISE = re.compile(
    r'thank(s| you) for (watching|listening)|subtitles? by|subscribe|amara\.org|www\.|\.com|'
    r'^\W*(music|applause|laughter|silence|bgm|instrumental)\W*$|ご視聴|字幕|チャンネル登録', re.I)


def clock(seconds):
    seconds = max(0.0, seconds)
    return f'[{int(seconds // 60):02d}:{seconds % 60:05.2f}]'


def sure(line):
    text = line['text'].strip()
    if not text or NOISE.search(text):
        return False
    if not re.search(r'\w', text):
        return False
    return line['logprob'] > -0.8 and line['no_speech'] < 0.5 and line['compression'] < 2.2


def split(line, max_words=10, gap=0.9):
    """A long line becomes several, broken where the singer pauses."""
    words = [w for w in line.get('words', []) if w['w']]
    if len(words) <= max_words:
        start = words[0]['t'] if words else line['start']
        return [(start, line['end'], line['text'].strip())]
    parts, current = [], [words[0]]
    for prev, word in zip(words, words[1:]):
        if (word['t'] - prev['e'] >= gap and len(current) >= 3) or len(current) >= max_words:
            parts.append(current)
            current = []
        current.append(word)
    parts.append(current)
    return [(p[0]['t'], p[-1]['e'], ' '.join(w['w'] for w in p)) for p in parts]


def build(heard):
    lines = []
    for line in heard['lines']:
        if sure(line):
            lines.extend(split(line))
    # The same words over and over with nothing between is the model stuck, not a chorus.
    kept, run = [], 0
    for start, end, text in lines:
        run = run + 1 if kept and kept[-1][2].lower() == text.lower() else 0
        if run < 2:
            kept.append((start, end, text))
    return kept


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('ids', nargs='*')
    ap.add_argument('--heard', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--min-lines', type=int, default=4)
    ap.add_argument('--dry', action='store_true', help='only say what would be written')
    args = ap.parse_args()

    out = Path(args.out)
    files = sorted(Path(args.heard).glob('*.json'), key=lambda p: int(p.stem) if p.stem.isdigit() else 0)
    made = none = kept_own = 0
    for path in files:
        if args.ids and path.stem not in args.ids:
            continue
        heard = json.loads(path.read_text(encoding='utf-8'))
        lines = build(heard)
        target = out / f'{path.stem}.lrc'
        if len(lines) < args.min_lines:
            none += 1
            print(f'{path.stem}: no singing found ({len(lines)} sure lines)')
            continue
        if target.exists() and TAG not in target.read_text(encoding='utf-8', errors='replace')[:300]:
            kept_own += 1
            print(f'{path.stem}: your own file is there, left alone')
            continue
        text = [f'[re:{TAG}]', f'[la:{heard.get("language") or ""}]']
        for i, (start, end, words) in enumerate(lines):
            text.append(f'{clock(start)}{words}')
            # A long silence after a line: an empty line takes the words off the screen.
            if i + 1 < len(lines) and lines[i + 1][0] - end > 6:
                text.append(clock(end + 1))
        made += 1
        print(f'{path.stem}: {len(lines)} lines, {clock(lines[0][0])} to {clock(lines[-1][0])}, language {heard.get("language")}')
        if not args.dry:
            out.mkdir(parents=True, exist_ok=True)
            target.write_text('\n'.join(text) + '\n', encoding='utf-8')
    print(f'{made} files {"would be " if args.dry else ""}written, {none} songs without singing, {kept_own} of your own files kept')


if __name__ == '__main__':
    main()
