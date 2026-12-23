"""Compact details for saved watch pages: writes meta.json and prints a summary.
usage: ytmeta.py <dir>
"""
import json, re, sys, os
sys.stdout.reconfigure(encoding='utf-8', errors='replace')

def grab(html, marker):
    i = html.find(marker)
    if i < 0:
        return None
    i = html.find('{', i)
    depth = 0; instr = False; esc = False
    for j in range(i, len(html)):
        c = html[j]
        if instr:
            if esc: esc = False
            elif c == '\\': esc = True
            elif c == '"': instr = False
        else:
            if c == '"': instr = True
            elif c == '{': depth += 1
            elif c == '}':
                depth -= 1
                if depth == 0:
                    return json.loads(html[i:j + 1])
    return None

def walk(o, key, out):
    if isinstance(o, dict):
        for k, v in o.items():
            if k == key: out.append(v)
            walk(v, key, out)
    elif isinstance(o, list):
        for v in o: walk(v, key, out)

d = sys.argv[1]
meta = {}
for fn in sorted(os.listdir(d)):
    if not fn.endswith('.html'):
        continue
    vid = fn[:-5]
    html = open(os.path.join(d, fn), encoding='utf-8', errors='replace').read()
    pr = grab(html, 'ytInitialPlayerResponse = ') or {}
    data = grab(html, 'ytInitialData = ') or {}
    vd = pr.get('videoDetails', {})
    ps = pr.get('playabilityStatus', {})
    out = []
    walk(data, 'chapterRenderer', out)
    chapters = [[int(c.get('timeRangeStartMillis', 0) / 1000), c.get('title', {}).get('simpleText', '')] for c in out]
    desc = vd.get('shortDescription', '')
    stamps = re.findall(r'^.*\b\d{1,2}:\d{2}(?::\d{2})?\b.*$', desc, re.M)
    quals = sorted({f.get('qualityLabel') for f in pr.get('streamingData', {}).get('adaptiveFormats', []) if f.get('qualityLabel')},
                   key=lambda q: int(re.match(r'\d+', q).group()))
    meta[vid] = {
        'title': vd.get('title'), 'author': vd.get('author'), 'length': int(vd.get('lengthSeconds', 0)),
        'status': ps.get('status'), 'embed': ps.get('playableInEmbed'), 'top': quals[-1] if quals else None,
        'chapters': chapters, 'descStamps': stamps,
        'storyboard': pr.get('storyboards', {}).get('playerStoryboardSpecRenderer', {}).get('spec'),
    }
    m = meta[vid]
    s = m['length']
    print('=' * 60)
    print(vid, '|', m['title'], '|', m['author'], '| %d:%02d:%02d' % (s // 3600, s % 3600 // 60, s % 60),
          '|', m['status'], 'embed', m['embed'], '| top', m['top'], '| chapters', len(chapters), '| desc stamps', len(stamps))
    for c in chapters:
        print('   %6d  %s' % (c[0], c[1]))
    if not chapters:
        for line in stamps[:40]:
            print('   D ', line[:100])
json.dump(meta, open(os.path.join(d, 'meta.json'), 'w', encoding='utf-8'), indent=1)
