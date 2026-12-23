"""Builds deploy.js: JavaScript for the Apps Script editor page that turns the live Code.gs (live_base.gs plus
the user's pasted secret lines) into apps-script/Code.gs, keeping the secret lines as they are.

python gen_deploy.py  ->  deploy.js (run it in the editor tab; it checks hashes before and after, and
returns only hashes). Then save the project. Afterwards copy Code.gs over live_base.gs.
"""
import difflib
import hashlib
import json
import os

here = os.path.dirname(os.path.abspath(__file__))
old = open(os.path.join(here, 'live_base.gs'), encoding='utf-8', newline='').read()
new = open(os.path.join(here, '..', 'apps-script', 'Code.gs'), encoding='utf-8', newline='').read()
sha = lambda s: hashlib.sha256(s.encode()).hexdigest()[:16]
secrets = ['WEBHOOK_URL', 'FFLOGS_CLIENT_ID', 'FFLOGS_CLIENT_SECRET', 'DISCORD_BOT_TOKEN']
a, b = old.split('\n'), new.split('\n')
ph = {}
for k in secrets:
    pa = [l for l in a if l.startswith(f'const {k} = ')]
    pb = [l for l in b if l.startswith(f'const {k} = ')]
    assert len(pa) == 1 and pa == pb, (k, pa, pb)
    ph[k] = pa[0]
hunks = []
for tag, i1, i2, j1, j2 in difflib.SequenceMatcher(None, a, b, autojunk=False).get_opcodes():
    if tag != 'equal':
        assert not any(l.startswith(tuple(f'const {k} = ' for k in secrets)) for l in a[i1:i2]), 'a hunk touches a secret line'
        hunks.append([i1, i2, b[j1:j2]])
lines = a[:]
for i1, i2, nl in reversed(hunks):
    lines[i1:i2] = nl
assert '\n'.join(lines) == new
js = f"""(async () => {{
  const OLD = {json.dumps(sha(old))}, NEW = {json.dumps(sha(new))};
  const PH = {json.dumps(ph, ensure_ascii=False)};
  const HUNKS = {json.dumps(hunks, ensure_ascii=False)};
  const ed = monaco.editor.getEditors()[0];
  const model = ed.getModel();
  const sha = async s => [...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(s)))].map(b => b.toString(16).padStart(2, '0')).join('').slice(0, 16);
  const norm = t => t.split('\\n').map(l => {{ for (const [k, v] of Object.entries(PH)) if (l.startsWith('const ' + k + ' = ')) return v; return l; }}).join('\\n');
  const cur = model.getValue(1);
  const before = await sha(norm(cur));
  if (before !== OLD) return 'live is not the expected base: ' + before;
  const lines = cur.split('\\n');
  for (const [i1, i2, nl] of HUNKS.slice().reverse()) lines.splice(i1, i2 - i1, ...nl);
  ed.executeEdits('deploy', [{{range: model.getFullModelRange(), text: lines.join('\\n')}}]);
  const after = await sha(norm(model.getValue(1)));
  return {{before, after, ok: after === NEW, lines: model.getLineCount()}};
}})()"""
open(os.path.join(here, 'deploy.js'), 'w', encoding='utf-8').write(js)
print('old', sha(old), 'new', sha(new), 'hunks', len(hunks), 'js chars', len(js))
