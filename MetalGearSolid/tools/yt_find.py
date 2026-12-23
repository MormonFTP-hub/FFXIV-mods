"""Search YouTube for each line of a spec file: key | min minutes | query. Prints the top results, compact.
usage: find.py <spec.txt> [top n]
"""
import json, sys, time, urllib.request, urllib.parse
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

def secs(s):
    try:
        p = [int(x) for x in s.split(':')]
    except Exception:
        return 0
    n = 0
    for x in p: n = n * 60 + x
    return n

top = int(sys.argv[2]) if len(sys.argv) > 2 else 6
for line in open(sys.argv[1], encoding='utf-8'):
    line = line.strip()
    if not line or line.startswith('#'):
        continue
    key, minmin, q = [x.strip() for x in line.split('|', 2)]
    url = 'https://www.youtube.com/results?search_query=' + urllib.parse.quote_plus(q)
    req = urllib.request.Request(url, headers={
        'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36',
        'Accept-Language': 'en-US,en;q=0.9', 'Cookie': 'CONSENT=YES+1'})
    try:
        html = urllib.request.urlopen(req, timeout=30).read().decode('utf-8', 'replace')
    except Exception as e:
        print('##', key, 'FAILED', e)
        continue
    out = []
    walk(grab(html, 'ytInitialData = '), 'videoRenderer', out)
    print('##', key, '|', q)
    n = 0
    for v in out:
        title = ''.join(r.get('text', '') for r in v.get('title', {}).get('runs', []))
        ch = ''.join(r.get('text', '') for r in v.get('ownerText', {}).get('runs', []))
        ln = v.get('lengthText', {}).get('simpleText', '')
        views = v.get('viewCountText', {}).get('simpleText', '').replace(' views', '')
        if secs(ln) >= int(minmin) * 60:
            print(' %s %8s %-18s %11s %s' % (v.get('videoId'), ln, ch[:18], views[:11], title[:70]))
            n += 1
            if n >= top:
                break
    time.sleep(0.4)
