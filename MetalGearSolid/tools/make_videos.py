"""Collect per-video details into MetalGearSolid/tools/videos.json (the durable copy).
usage: mkvideos.py <scratch dir> <out videos.json>
Sources: yt2/meta.json, yt3/meta.json (length, chapters), seg/<id>.json (gameplay stretches).
"""
import json, os, sys
scratch, out = sys.argv[1], sys.argv[2]
videos = {}
if os.path.exists(out):
    videos = json.load(open(out, encoding='utf-8'))
for d in ('yt2', 'yt3', 'yt4'):
    p = os.path.join(scratch, d, 'meta.json')
    if not os.path.exists(p):
        continue
    for vid, m in json.load(open(p, encoding='utf-8')).items():
        if not m.get('length'):
            continue
        v = videos.setdefault(vid, {})
        v.update({'title': m.get('title'), 'author': m.get('author'), 'length': m['length'], 'chapters': m.get('chapters') or []})
# the two Metal Gear Solid videos were looked up in the very first round, before meta.json existed
videos.setdefault('MeYbHWQrM9A', {}).update({'title': 'Metal Gear Solid - The Movie [HD] Full Story', 'author': 'KefkaProduction', 'length': 14406})
videos.setdefault('PiDPxyMa_A4', {}).update({'title': 'Metal Gear Solid PS1 Emulator - Full Game (All Cutscenes + Bosses | 4K Duckstation)', 'author': 'Oddman Games', 'length': 25608})
# chapter marks that YouTube made up and that mean nothing
for bad in ('STYPVr8IQj4',):
    if bad in videos:
        videos[bad]['badChapters'] = True
seg = os.path.join(scratch, 'seg')
n = 0
for vid, v in videos.items():
    p = os.path.join(seg, vid + '.json')
    if os.path.exists(p):
        r = json.load(open(p, encoding='utf-8'))
        v['play'] = r.get('segments') or []
        v['playShare'] = r.get('frac', 0)
        if v['play']:
            n += 1
json.dump(videos, open(out, 'w', encoding='utf-8'), ensure_ascii=False, indent=0, sort_keys=True)
print(len(videos), 'videos,', n, 'with gameplay stretches ->', out)
