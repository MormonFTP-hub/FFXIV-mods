"""Listens to game songs with a speech model on this PC and notes what is sung, and when.

    python listen.py --out <folder> <song.ogg> [<song.ogg> ...]

For each <id>.ogg (made by "scdtest export") it writes <id>.json into the folder: the sung lines with their times
and how sure the model is. Prints one line per song (how much of it is singing); never the words.
Nothing is sent anywhere: the model (Whisper "medium") runs on this PC. --device cuda uses the graphics card.
"""
import argparse
import hashlib
import json
import sys
import time
from pathlib import Path


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('files', nargs='+')
    ap.add_argument('--out', required=True)
    ap.add_argument('--model', default='medium')
    ap.add_argument('--device', default='cpu')
    ap.add_argument('--threads', type=int, default=12)
    ap.add_argument('--language', default=None, help='leave out to let the model tell (songs are en, ja, fr, la...)')
    args = ap.parse_args()

    import torch
    import whisper

    torch.set_num_threads(args.threads)
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    model = whisper.load_model(args.model, device=args.device)

    # Many songs are in the game twice under two numbers: the same audio is listened to once.
    index_path = out / '_same_audio.json'
    index = json.loads(index_path.read_text(encoding='utf-8')) if index_path.exists() else {}

    files = list(args.files)
    if len(files) == 1 and files[0].endswith('.txt'):
        # A list file: the folder of .ogg files on the first line, then song numbers.
        parts = Path(files[0]).read_text(encoding='utf-8-sig').split('\n', 1)
        files = [str(Path(parts[0].strip()) / f'{n}.ogg') for n in parts[1].split()]

    for name in files:
        src = Path(name)
        target = out / (src.stem + '.json')
        if target.exists():
            continue
        if not src.exists():
            print(f'{src.stem}: no audio file', flush=True)
            continue
        digest = hashlib.sha1(src.read_bytes()).hexdigest()
        twin = index.get(digest)
        if twin and (out / f'{twin}.json').exists():
            heard = json.loads((out / f'{twin}.json').read_text(encoding='utf-8'))
            heard['song'] = src.stem
            heard['same_as'] = twin
            target.write_text(json.dumps(heard, ensure_ascii=False, indent=1), encoding='utf-8')
            print(f'{src.stem}: same audio as {twin}', flush=True)
            continue
        index[digest] = src.stem
        index_path.write_text(json.dumps(index), encoding='utf-8')
        started = time.time()
        result = model.transcribe(
            str(src), language=args.language, word_timestamps=True, condition_on_previous_text=False,
            fp16=args.device != 'cpu', temperature=0.0, no_speech_threshold=0.6, logprob_threshold=-1.0,
            compression_ratio_threshold=2.2)
        lines = []
        for seg in result['segments']:
            text = seg['text'].strip()
            if not text:
                continue
            lines.append({
                'start': round(seg['start'], 2), 'end': round(seg['end'], 2), 'text': text,
                'logprob': round(seg['avg_logprob'], 3), 'no_speech': round(seg['no_speech_prob'], 3),
                'compression': round(seg['compression_ratio'], 2),
                'words': [{'t': round(w['start'], 2), 'e': round(w['end'], 2), 'w': w['word'].strip(),
                           'p': round(w.get('probability', 0), 2)} for w in seg.get('words', [])],
            })
        target.write_text(json.dumps({'song': src.stem, 'language': result.get('language'), 'lines': lines},
                                     ensure_ascii=False, indent=1), encoding='utf-8')

        sure = [l for l in lines if l['logprob'] > -0.7 and l['no_speech'] < 0.5]
        sung = sum(l['end'] - l['start'] for l in sure)
        words = sum(len(l['words']) for l in sure)
        repeats = len(sure) - len({l['text'].lower() for l in sure})
        print(f'{src.stem}: language {result.get("language")}, {len(lines)} lines heard, {len(sure)} sure '
              f'({sung:.0f} s, {words} words, {repeats} repeats), took {time.time() - started:.0f} s', flush=True)


if __name__ == '__main__':
    sys.exit(main())
