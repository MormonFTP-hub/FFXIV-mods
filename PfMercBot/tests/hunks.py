"""Hunks between two versions of Code.gs, for typing a deploy into the Apps Script editor.

python hunks.py <out dir> <old file> <new file>  ->  <out dir>/hunks_payload.json (the new text of each
hunk, joined by //@@HUNK@@ lines) and prints the old line ranges [from, to) to replace, in order.
A hunk that only deletes lines is widened by one unchanged line so every hunk has text to type.
"""
import difflib
import hashlib
import json
import sys

out, old_path, new_path = sys.argv[1], sys.argv[2], sys.argv[3]
old = open(old_path, encoding='utf-8', newline='').read()
new = open(new_path, encoding='utf-8', newline='').read()
sha = lambda s: hashlib.sha256(s.encode()).hexdigest()[:16]
print('old sha16', sha(old), 'new sha16', sha(new))
a, b = old.split('\n'), new.split('\n')
merged = []
for tag, i1, i2, j1, j2 in difflib.SequenceMatcher(None, a, b, autojunk=False).get_opcodes():
    if tag == 'equal':
        continue
    if j1 == j2:  # pure deletion: take the next unchanged line along
        i2 += 1
        j2 += 1
    if merged and i1 - merged[-1]['to'] <= 3:
        m = merged[-1]
        m['new'] = b[m['j']:j2]  # the unchanged lines between the two hunks come along
        m['to'] = i2
        m['jto'] = j2
    else:
        merged.append({'from': i1, 'to': i2, 'j': j1, 'jto': j2, 'new': b[j1:j2]})
lines = a[:]
for h in reversed(merged):
    lines[h['from']:h['to']] = h['new']
assert '\n'.join(lines) == new, 'hunks do not rebuild the new file'
payload = '\n//@@HUNK@@\n'.join('\n'.join(h['new']) for h in merged)
open(f'{out}/hunks_payload.json', 'w', encoding='utf-8').write(json.dumps(payload))
print('ranges', json.dumps([[h['from'], h['to']] for h in merged]))
print('payload lines', payload.count('\n') + 1, 'chars', len(payload), 'sha16', sha(payload))
