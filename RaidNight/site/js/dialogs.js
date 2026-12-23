// Pop-ups: the time zone and theme pickers, joining, your profile, scheduling a raid night, picking a figure.

import { h, icon, modal, closeModal, popover, closePop, popOpenFor, toast, copyText, confirmBox, store } from './util.js';
import { S, render, api, act, refresh, me, isAdmin, ident, saveIdent, forgetGroup, setTz, deviceDiffers, themeId, flagId, settings, takeState } from './state.js';
import { THEMES, FLAGS, ZONES, JOBS, JOB_GROUPS, WORLDS, worldInfo, jobRole } from './data.js';
import { fmtTime, zoneAbbr, zoneOffsetLabel, allZones, parts, wallToUtc, dateKey, dateAdd, deviceZone } from './tz.js';
import { avatar, field, seg, jobBadge, t, abbr } from './parts.js';
import { figures } from './stage.js';
import { whenDialog } from './ideas.js';

// ---------- time zone ----------
export function zoneName(zone) {
  const z = ZONES.find((x) => x[0] === zone);
  return z ? z[1] : zone.split('/').pop().replace(/_/g, ' ');
}
export function zonePicker(anchor) {
  if (popOpenFor(anchor)) return closePop();
  const list = h('div.zone-list');
  const search = h('input.input', { type: 'search', placeholder: 'Search a city or zone…', 'aria-label': 'Search time zones', oninput: () => fill(search.value) });
  const row = (zone, name, sub) => h('button.zone-row' + (zone === S.tz ? '.on' : ''), { onclick: () => { closePop(); setTz(zone); } },
    h('span.zone-name', h('b', name), sub ? h('small', sub) : null),
    h('span.zone-now', fmtTime(S.now, zone, S.h24), h('small', `${zoneAbbr(S.now, zone)} · ${zoneOffsetLabel(S.now, zone)}`)));
  function fill(q) {
    q = q.trim().toLowerCase();
    list.replaceChildren();
    const dev = deviceZone();
    if (!q && dev) list.append(h('div.zone-head', 'This device'), row(dev, zoneName(dev), 'what your phone or computer is set to'));
    const common = ZONES.filter((z) => !q || z.join(' ').toLowerCase().includes(q));
    if (common.length) list.append(h('div.zone-head', 'Common'), ...common.map((z) => row(z[0], z[1], z[2])));
    if (q.length >= 2) {
      const more = allZones().filter((z) => z.toLowerCase().replace(/_/g, ' ').includes(q) && !ZONES.some((c) => c[0] === z)).slice(0, 40);
      if (more.length) list.append(h('div.zone-head', 'All time zones'), ...more.map((z) => row(z, z.split('/').pop().replace(/_/g, ' '), z.split('/')[0])));
      if (!more.length && !common.length) list.append(h('p.muted.pad', 'No zone matches that.'));
    } else if (!q) list.append(h('p.muted.pad', 'Type a city to search every time zone.'));
  }
  fill('');
  popover(anchor, [
    h('div.pop-head', h('b', 'Show times in'), seg([[false, '12 h'], [true, '24 h']], S.h24, (v) => { S.h24 = v; store.set('h24', v); closePop(); render(); }, 'small')),
    search, list,
    h('p.pop-foot', 'Everyone sees the same raid nights, each in their own time. Daylight time is handled for you.'),
  ], { cls: 'zone-pop' });
  search.focus();
}

// ---------- themes ----------
export function themePicker(anchor) {
  if (popOpenFor(anchor)) return closePop();
  const cur = themeId();
  const inGroup = S.route.page === 'group' && S.g;
  const pickTheme = (id) => { S.theme = id; store.set('theme', id); closePop(); render(); };
  popover(anchor, [
    h('div.pop-head', h('b', 'Theme'), h('label.switch', h('input', { type: 'checkbox', checked: S.fx, onchange: (e) => { S.fx = e.target.checked; store.set('fx', S.fx); render(); } }), h('span', 'Background motion'))),
    h('div.theme-grid', THEMES.map((th) => h('button.theme-card' + (th.id === cur ? '.on' : ''), { onclick: () => pickTheme(th.id), 'aria-pressed': String(th.id === cur) },
      h('span.theme-sw', { style: { '--a': th.sw[0], '--b': th.sw[1], '--c': th.sw[2] } }, h('i'), h('i'), h('i')),
      h('span.theme-name', th.name), h('span.theme-from', th.from)))),
    cur === 'pride' ? h('div.flag-row', h('span.muted', 'Flag'), Object.entries(FLAGS).map(([id, f]) =>
      h('button.flag' + (id === flagId() ? '.on' : ''), { title: f.name, 'aria-label': f.name, style: { background: stripes(f.c) }, onclick: () => { S.flag = id; store.set('flag', id); closePop(); render(); } }))) : null,
    inGroup && S.theme ? h('button.btn.small.wide', { onclick: () => { S.theme = null; store.set('theme', null); closePop(); render(); } }, `Use the group's theme (${THEMES.find((x) => x.id === S.g.group.data.theme)?.name || 'Eorzea'})`) : null,
    h('p.pop-foot', 'Your pick is saved on this device only. Friends keep their own.'),
  ], { cls: 'theme-pop' });
}
export const stripes = (c, dir = '180deg') => `linear-gradient(${dir}, ${c.map((x, i) => `${x} ${(i * 100) / c.length}% ${((i + 1) * 100) / c.length}%`).join(', ')})`;

// ---------- joining ----------
/** `then`: what to do once they are in (default: ask when they could go). */
export function joinDialog(then) {
  const g = S.g, after = typeof then === 'function' ? then : null;
  const name = h('input.input', { placeholder: 'Your name or nickname', maxlength: 40, autofocus: true });
  const zone = S.tzChosen ? S.tz : deviceZone();
  const join = async () => {
    const n = name.value.trim();
    if (!n) { name.focus(); return; }
    const r = await act(() => api(`/g/${g.group.id}/members`, { body: { name: n, data: { tz: zone, hue: nextHue() } } }));
    if (!r) return;
    saveIdent(g.group.id, { member: r.id, token: r.token });
    closeModal();
    await refresh();
    render();
    if (after) after(); else whenDialog();
  };
  const claim = async (m) => {
    let pin = '';
    if (m.hasPin) { pin = prompt(`PIN for ${m.name}`); if (pin == null) return; }
    const r = await act(() => api(`/g/${g.group.id}/members/${m.id}/claim`, { body: { pin } }));
    if (!r) return;
    saveIdent(g.group.id, { member: r.id, token: r.token });
    closeModal(); await refresh(); render();
    toast(`Welcome back, ${m.name}.`, 'good');
    if (after) after();
  };
  modal(`Join ${g.group.name}`, [
    h('p.lead', 'No account needed. Say who you are, then tap when you could go.'),
    h('form.row', { onsubmit: (e) => { e.preventDefault(); join(); } }, name, h('button.btn.primary', { type: 'submit' }, 'Join')),
    h('p.field-hint', `Times show in ${zoneName(S.tz)} (${zoneAbbr(S.now, S.tz)}) unless you pick another zone at the top of the page.`),
    g.members.length ? [
      h('div.divider', h('span', 'already on the list?')),
      h('div.claim-list', g.members.map((m) => h('button.claim', { onclick: () => claim(m) }, avatar(m, 'sm'), h('span', m.name), m.hasPin ? icon('lock') : null, h('small', "That's me")))),
    ] : null,
  ]);
}
function nextHue() {
  const used = S.g ? S.g.members.length : 0;
  return Math.round((205 + used * 137.5) % 360);
}

// ---------- your profile ----------
export function profileDialog(member = me()) {
  if (!member) return joinDialog();
  const g = S.g, mine = me() && me().id === member.id;
  const d = JSON.parse(JSON.stringify(member.data));
  d.jobs = d.jobs || []; d.away = d.away || [];
  let name = member.name;
  const body = h('div.profile');

  const zones = [...new Set([d.tz, S.tz, deviceZone(), ...ZONES.map((z) => z[0])])].filter(Boolean);
  const jobsBox = h('div.jobs-pick');
  const drawJobs = () => jobsBox.replaceChildren(...JOB_GROUPS.map(([label, list]) => h('div.jobs-group', h('span.jobs-label', label),
    list.map((j) => {
      const i = d.jobs.indexOf(j);
      return h('button.job-btn.r-' + jobRole(j) + (i >= 0 ? '.on' : '') + (i === 0 ? '.main' : ''), { type: 'button', title: JOBS[j][0], onclick: () => { if (i >= 0) d.jobs.splice(i, 1); else d.jobs.push(j); drawJobs(); } }, j, i === 0 ? h('i', 'main') : null);
    }))));
  drawJobs();

  // Character lookup (the Lodestone; needs no key).
  const charBox = h('div.char-box');
  const cname = h('input.input', { placeholder: 'Character name', value: d.char ? d.char.name : '', maxlength: 40 });
  const cworld = h('select.input', h('option', { value: '' }, 'World…'), Object.entries(WORLDS).map(([region, dcs]) => Object.entries(dcs).map(([dc, ws]) =>
    h('optgroup', { label: `${dc} (${region})` }, ws.map((w) => h('option', { value: w, selected: d.char && d.char.world === w }, w))))));
  const results = h('div.char-results');
  const drawChar = () => charBox.replaceChildren(d.char && d.char.id ? h('div.char-picked',
    d.char.avatar ? h('img', { src: d.char.avatar, alt: '', referrerpolicy: 'no-referrer' }) : null,
    h('div', h('b', d.char.name), h('small', `${d.char.world}${d.char.dc ? ' · ' + d.char.dc : ''}`)),
    h('button.btn.small', { type: 'button', onclick: () => { d.char = null; cname.value = ''; drawChar(); } }, 'Remove')) : '');
  drawChar();
  const find = async () => {
    const n = cname.value.trim(), w = cworld.value;
    if (n.length < 3 || !w) { toast('Type the full character name and pick the world.', 'bad'); return; }
    results.replaceChildren(h('p.muted', 'Asking the Lodestone…'));
    try {
      const r = await api(`/lookup/character?name=${encodeURIComponent(n)}&world=${encodeURIComponent(w)}`);
      if (!r.results.length) { results.replaceChildren(h('p.muted', 'Nobody by that name on that world. You can still save the name as typed.')); d.char = { name: n, world: w, dc: (worldInfo(w) || {}).dc || '' }; return; }
      results.replaceChildren(...r.results.map((c) => h('button.claim', { type: 'button', onclick: () => pickChar(c) },
        c.avatar ? h('img.av.sm', { src: c.avatar, alt: '', referrerpolicy: 'no-referrer' }) : null, h('span', c.name), h('small', `${c.world} · ${c.dc}`))));
    } catch (e) { results.replaceChildren(h('p.muted', e.message)); }
  };
  const pickChar = async (c) => {
    d.char = { id: c.id, name: c.name, world: c.world, dc: c.dc, avatar: c.avatar, portrait: '' };
    results.replaceChildren(); drawChar();
    try {
      const p = await api(`/lookup/character/${c.id}`);
      d.char.portrait = p.portrait || ''; d.char.avatar = p.avatar || d.char.avatar;
      const top = p.jobs.length ? p.jobs[0].level : 0;
      const capped = p.jobs.filter((j) => j.level === top).map((j) => j.job);
      if (capped.length && !d.jobs.length) {
        results.replaceChildren(h('div.char-jobs', h('span.muted', `Level ${top} jobs:`), capped.map((j) => jobBadge(j)),
          h('span.muted', 'Tick the ones you raid on, above.')));
      }
      drawChar();
    } catch { /* the name and picture are enough */ }
  };

  const on = g.integrations;
  const awayBox = h('div.away-list');
  const drawAway = () => awayBox.replaceChildren(...d.away.map((a, i) => h('div.away', h('span', `${a.from} → ${a.to}`), a.note ? h('small', a.note) : null,
    h('button.icon-btn', { type: 'button', title: 'Remove', 'aria-label': 'Remove', onclick: () => { d.away.splice(i, 1); drawAway(); } }, icon('x')))));
  drawAway();
  const today = dateKey(parts(S.now, S.tz));
  const af = h('input.input', { type: 'date', value: today, min: today }), at = h('input.input', { type: 'date', value: today, min: today }), an = h('input.input', { placeholder: 'Note (optional)', maxlength: 60 });

  const figSel = h('select.input', h('option', { value: '' }, "Group's figure"));
  figures().then((list) => { for (const f of list) figSel.append(h('option', { value: f.slug, selected: d.fig === f.slug }, f.title)); if (!list.length) figSel.closest('.field')?.remove(); });
  const pin = h('input.input', { type: 'password', inputmode: 'numeric', autocomplete: 'off', placeholder: member.hasPin ? 'PIN is set. Type a new one to change it' : 'Optional PIN', maxlength: 32 });

  const save = async () => {
    const patch = { name: nameIn.value.trim() || name, data: { ...d, fig: figSel.value, tz: tzSel.value, hue: +hue.value, sub: sub.checked, note: note.value, logs: logs.checked, tome: tome.checked, design: design.value.trim() } };
    if (pin.value) patch.pin = pin.value;
    if (!(await act(() => api(`/g/${g.group.id}/members/${member.id}`, { method: 'PATCH', body: patch }), 'Saved'))) return;
    closeModal();
    await refresh();
    const fresh = S.g.members.find((x) => x.id === member.id);
    if (fresh && fresh.data.char && ((fresh.data.logs && on.fflogs) || (fresh.data.tome && on.tomestone)))
      api(`/g/${g.group.id}/members/${member.id}/refresh`, { method: 'POST', body: {} }).then(refresh).catch(() => {});
    render();
  };

  const nameIn = h('input.input', { value: name, maxlength: 40 });
  const tzSel = h('select.input', zones.map((z) => h('option', { value: z, selected: z === d.tz }, `${zoneName(z)} (${zoneAbbr(S.now, z)})`)));
  const hue = h('input.hue', { type: 'range', min: 0, max: 359, value: d.hue ?? 210, 'aria-label': 'Colour', oninput: () => preview.style.setProperty('--h', hue.value) });
  const preview = avatar({ name, data: d }, 'lg');
  const sub = h('input', { type: 'checkbox', checked: !!d.sub });
  const note = h('input.input', { value: d.note || '', maxlength: 140, placeholder: 'e.g. "can flex to healer", "phone only on Fridays"' });
  const logs = h('input', { type: 'checkbox', checked: !!d.logs }), tome = h('input', { type: 'checkbox', checked: !!d.tome });
  const design = h('textarea.input.mono', { rows: 2, maxlength: 16000, placeholder: 'Paste a Glamourer design', spellcheck: 'false' }, d.design || '');

  body.append(...[
    h('section', h('div.row', preview, h('div.grow', field('Name', nameIn), field('Colour', hue)))),
    h('section', h('h3', 'Jobs you would bring'), h('p.field-hint', 'Pick any number. The first one you pick is your main; the rest say what you can flex to.'), jobsBox),
    h('section', h('h3', 'Your time zone'), field('Your usual hours follow this clock', tzSel, 'Raid nights still show in whatever zone each person picks at the top of the page.')),
    h('section', h('h3', 'Character ', h('small.muted', 'optional')),
      h('p.field-hint', 'Link your character and it takes the place of the theme\u2019s avatar at the top of the page: first as a card with your Lodestone picture, then as a 3D model of your character in the gear you are wearing, once the site\u2019s owner has built it.'),
      h('div.row.wrap.fill', cname, cworld, h('button.btn', { type: 'button', onclick: find }, 'Find')), results, charBox,
      field('Exact look for your 3D model (optional)', design, 'The Lodestone tells the site your race and gear, not your face, hair or colours. For those, copy your character in Glamourer (Actors tab, "Copy to clipboard") and paste it here.'),
      h('label.check', logs, h('span', h('b', 'FF Logs'), h('small', on.fflogs ? 'show my current-tier parses on my card' : 'add a link to my FF Logs page'))),
      h('label.check', tome, h('span', h('b', 'Tomestone'), h('small', on.tomestone ? 'show my clears and prog point on my card' : 'add a link to my Tomestone page')))),
    h('section', h('h3', 'More'),
      field('Figure on your card', figSel),
      field('Note', note),
      h('label.check', sub, h('span', h('b', 'I am a substitute'), h('small', 'counted only when "core only" is off')))),
    h('section', h('h3', 'Days away'), h('p.field-hint', 'Trips, exams, holidays. You count as unavailable on those dates.'), awayBox,
      h('div.row.wrap', af, h('span.muted', 'to'), at, an, h('button.btn', { type: 'button', onclick: () => { if (af.value && at.value && af.value <= at.value) { d.away.push({ from: af.value, to: at.value, note: an.value }); an.value = ''; drawAway(); } else toast('The end date is before the start date.', 'bad'); } }, 'Add'))),
    mine ? h('section', h('h3', 'Other devices'),
      h('p.field-hint', 'Open your personal link on another phone or computer to be yourself there. A PIN stops friends picking your name by mistake.'),
      h('div.row.wrap', pin, h('button.btn', { type: 'button', onclick: () => copyText(`${location.origin}/g/${g.group.id}#me=${member.id}.${ident().token}`, 'Personal link copied. Keep it to yourself.') }, icon('link'), 'Copy my personal link'))) : null,
    h('div.row.end.sticky-foot',
      h('button.btn.danger.ghost', { type: 'button', onclick: async () => {
        if (!(await confirmBox(mine ? 'Leave this group?' : `Remove ${member.name}?`, 'Their hours and answers are deleted. This cannot be undone.', mine ? 'Leave' : 'Remove', true))) return;
        if (await act(() => api(`/g/${g.group.id}/members/${member.id}`, { method: 'DELETE' }))) { if (mine) saveIdent(g.group.id, { member: null, token: null }); await refresh(); render(); }
      } }, mine ? 'Leave group' : 'Remove'),
      h('span.grow'), h('button.btn', { type: 'button', onclick: () => closeModal() }, 'Cancel'), h('button.btn.primary', { type: 'button', onclick: save }, 'Save'))].filter(Boolean));
  modal(mine ? 'Your profile' : member.name, body, { wide: true });
}

// ---------- scheduling ----------
/** New raid night, or edit one. `preset` = { start, dur, want } (from a suggested time). */
export function sessionDialog(session, preset = {}) {
  const g = S.g, st = settings();
  const start = session ? session.start : preset.start || defaultStart();
  const p = parts(start, S.tz);
  const date = h('input.input', { type: 'date', value: dateKey(p) });
  const time = h('input.input', { type: 'time', value: `${String(p.h).padStart(2, '0')}:${String(p.mi).padStart(2, '0')}`, step: 900 });
  const durs = [60, 90, 120, 150, 180, 210, 240, 300, 360];
  const curDur = session ? session.dur : preset.dur || st.dur;
  const dur = h('select.input', [...new Set([...durs, curDur])].sort((a, b) => a - b).map((m) => h('option', { value: m, selected: m === curDur }, `${m / 60} h`)));
  const title = h('input.input', { value: session ? session.data.title : '', placeholder: 'Raid night', maxlength: 80 });
  const wants = g.group.board.wants || [];
  const curWant = session ? session.data.want : preset.want || '';
  const want = h('select.input', h('option', { value: '' }, 'Anything'), wants.map((w) => h('option', { value: w.name, selected: w.name === curWant }, w.name)));
  const notes = h('textarea.input', { rows: 2, maxlength: 400, placeholder: 'Goal, strat links, what to bring…' }, session ? session.data.notes : '');
  const repeat = h('select.input', [1, 2, 3, 4, 6, 8].map((n) => h('option', { value: n }, n === 1 ? 'Just this once' : `Weekly, ${n} weeks`)));
  const hint = h('p.field-hint');
  const startMs = (week = 0) => {
    const [y, m, d] = date.value.split('-').map(Number), [hh, mm] = time.value.split(':').map(Number);
    if (!y || Number.isNaN(hh)) return NaN;
    return wallToUtc(S.tz, y, m, d + week * 7, hh * 60 + mm);
  };
  const showHint = () => {
    const s = startMs();
    hint.textContent = Number.isNaN(s) ? '' : `${zoneName(S.tz)} time (${zoneAbbr(s, S.tz)}). Everyone else sees it in their own zone.`;
  };
  date.oninput = time.oninput = showHint; showHint();
  const save = async () => {
    const s = startMs();
    if (Number.isNaN(s)) { toast('Pick a date and a start time.', 'bad'); return; }
    const data = { title: title.value, want: want.value, notes: notes.value };
    const ok = session
      ? await act(() => api(`/g/${g.group.id}/sessions/${session.id}`, { method: 'PATCH', body: { start: s, dur: +dur.value, data } }), 'Raid night updated')
      : await act(() => api(`/g/${g.group.id}/sessions`, { body: { start: s, starts: Array.from({ length: +repeat.value }, (_, k) => startMs(k)), dur: +dur.value, data } }), 'Raid night scheduled');
    if (!ok) return;
    closeModal(); await refresh(); render();
  };
  modal(session ? 'Edit raid night' : 'Schedule a raid night', h('form.form', { onsubmit: (e) => { e.preventDefault(); save(); } },
    h('div.row.wrap', field('Date', date), field('Starts', time), field('Length', dur)), hint,
    field('Title', title),
    h('div.row.wrap', field('Running', want), session ? null : field('Repeat', repeat)),
    field('Notes', notes),
    h('div.row.end', h('button.btn', { type: 'button', onclick: () => closeModal() }, 'Cancel'), h('button.btn.primary', { type: 'submit' }, session ? 'Save' : 'Schedule'))));
}
function defaultStart() {
  // Tonight at 8 PM in the viewer's zone, or tomorrow if that has passed.
  const p = parts(S.now, S.tz);
  let s = wallToUtc(S.tz, p.y, p.m, p.d, 20 * 60);
  if (s < S.now) { const n = dateAdd(p, 1); s = wallToUtc(S.tz, n.y, n.m, n.d, 20 * 60); }
  return s;
}

// ---------- figures ----------
export async function figureDialog(current, onpick) {
  const list = await figures();
  modal('Pick a figure', [
    h('p.lead', list.length ? 'Shown on the stage at the top of the group.' : 'No figures have been added to the site yet.'),
    h('div.fig-grid',
      h('button.fig-card' + (!current ? '.on' : ''), { onclick: () => { closeModal(); onpick(''); } }, h('span.fig-none', icon('spark', 'big')), h('b', "Theme's own")),
      list.map((f) => h('button.fig-card' + (current === f.slug ? '.on' : ''), { onclick: () => { closeModal(); onpick(f.slug); } },
        f.poster ? h('img', { src: '/models/' + f.poster, alt: '', loading: 'lazy' }) : h('span.fig-none', icon('cube', 'big')), h('b', f.title)))),
  ], { wide: true });
}

// The admin link and personal link carry their key after the # so it never reaches a server log.
export function takeKeysFromHash(gid) {
  const hsh = location.hash.slice(1);
  if (!hsh) return;
  const q = new URLSearchParams(hsh);
  if (q.get('admin')) saveIdent(gid, { admin: q.get('admin') });
  const mine = q.get('me');
  if (mine && mine.includes('.')) { const [member, token] = mine.split('.'); saveIdent(gid, { member, token }); }
  history.replaceState(null, '', location.pathname);
}
export { forgetGroup, takeState, isAdmin, t, abbr };
