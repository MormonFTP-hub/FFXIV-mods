// The "Board" tab: what the group is working on, how far along, and the links everyone keeps asking for.

import { h, icon, toast, plural } from './util.js';
import { S, render, api, act, refresh, me, isAdmin, memberById } from './state.js';
import { TIERS } from './data.js';
import { avatar, empty, seg } from './parts.js';
import { joinDialog } from './dialogs.js';
import { pitchDialog } from './ideas.js';

const STATUS = [[0, 'Not started'], [1, 'Progging'], [2, 'Cleared']];

export function boardView() {
  const g = S.g, board = g.group.board, wants = board.wants || [], linksL = board.links || [];
  const can = !!(me() || isAdmin());
  const put = async (patch, msg) => { if (!can) return joinDialog(); if (await act(() => api(`/g/${g.group.id}/board`, { method: 'PATCH', body: patch }), msg)) { await refresh(); render(); } };
  const setWant = (id, patch) => put({ wants: wants.map((w) => (w.id === id ? { ...w, ...patch } : w)) });

  const cleared = wants.filter((w) => w.status === 2).length;
  const tierSel = h('select.input', h('option', { value: '' }, 'Add a whole tier…'), TIERS.filter((x) => x.fights.length).map((x) => h('option', { value: x.id }, x.name)));
  tierSel.onchange = () => {
    const tier = TIERS.find((x) => x.id === tierSel.value);
    if (!tier) return;
    const have = new Set(wants.map((w) => w.name));
    put({ wants: [...wants, ...tier.fights.filter((f) => !have.has(f)).map((name) => ({ name, who: [] }))] }, `${tier.name} added`);
  };
  const newName = h('input.input', { placeholder: 'A fight or anything else to run', maxlength: 60 });

  const fights = h('section',
    h('div.toolbar', h('h2.section-title', 'Progress'), wants.length ? h('span.muted', `${cleared} of ${wants.length} cleared`) : null, h('span.grow'), can ? h('button.btn.primary', { onclick: pitchDialog }, icon('plus'), 'Pick from the list') : null, can ? tierSel : null),
    wants.length ? h('div.progress-bar', h('i', { style: { width: (cleared / wants.length) * 100 + '%' } })) : null,
    wants.length ? h('div.fight-list', wants.map((w) => {
      const mine = me() && w.who.includes(me().id);
      return h('article.fight.s' + w.status,
        h('div.fight-top',
          h('input.input.fight-name', { value: w.name, maxlength: 60, readonly: !can, 'aria-label': 'Name', onchange: (e) => setWant(w.id, { name: e.target.value || w.name }) }),
          seg(STATUS, w.status, (v) => setWant(w.id, { status: v }), 'small'),
          can ? h('button.icon-btn', { title: 'Remove', 'aria-label': `Remove ${w.name}`, onclick: () => put({ wants: wants.filter((x) => x.id !== w.id) }) }, icon('trash')) : null),
        h('div.fight-row',
          h('label.mini', h('span', 'Prog point'), h('input.input', { value: w.prog, maxlength: 80, readonly: !can, placeholder: 'e.g. P2 enrage', onchange: (e) => setWant(w.id, { prog: e.target.value }) })),
          h('label.mini.narrow', h('span', 'Best (boss HP %)'), h('input.input', { type: 'number', min: 0, max: 100, value: w.best, readonly: !can, onchange: (e) => setWant(w.id, { best: e.target.value }) })),
          h('div.mini.narrow', h('span', 'Pulls'), h('div.stepper',
            h('button.icon-btn', { onclick: () => setWant(w.id, { pulls: Math.max(0, w.pulls - 1) }), 'aria-label': 'One fewer pull' }, '−'),
            h('b', w.pulls), h('button.icon-btn', { onclick: () => setWant(w.id, { pulls: w.pulls + 1 }), 'aria-label': 'One more pull' }, '+')))),
        w.status === 1 ? h('div.hp', { title: `Best pull: boss at ${w.best}%` }, h('i', { style: { width: 100 - w.best + '%' } })) : null,
        h('div.fight-who', h('span.muted', 'Up for it:'), w.who.map(memberById).filter(Boolean).map((m) => avatar(m, 'xs')), w.who.length ? null : h('span.muted', 'nobody yet'),
          me() ? h('button.btn.small', { onclick: () => setWant(w.id, { who: mine ? w.who.filter((x) => x !== me().id) : [...w.who, me().id] }) }, mine ? 'Count me out' : 'Count me in') : null));
    })) : h('div.panel.soft', empty('flag', 'Nothing on the board', 'Add the fights you are working on, or anything people might want to run. Everyone can say what they are up for.')),
    can ? h('form.row', { onsubmit: (e) => { e.preventDefault(); if (newName.value.trim()) put({ wants: [...wants, { name: newName.value.trim(), who: [] }] }); } }, newName, h('button.btn', { type: 'submit' }, icon('plus'), 'Add')) : null);

  const label = h('input.input', { placeholder: 'Label: "M9S raidplan"', maxlength: 40 }), url = h('input.input', { placeholder: 'https://…', type: 'url', maxlength: 300 });
  const goals = h('textarea.input', { rows: 4, maxlength: 600, readonly: !can, placeholder: 'What the group is aiming for: clear by week 4, parse night on Sundays, no-stress reclears…', onchange: () => put({ goals: goals.value }, 'Saved') }, board.goals || '');
  const side = h('aside',
    h('h2.section-title', 'Links'),
    h('div.panel',
      linksL.length ? h('ul.links', linksL.map((l, i) => h('li', h('a.ext', { href: l.url, target: '_blank', rel: 'noopener noreferrer' }, l.label || new URL(l.url).hostname, icon('ext')),
        can ? h('button.icon-btn', { title: 'Remove', 'aria-label': 'Remove link', onclick: () => put({ links: linksL.filter((_, j) => j !== i) }) }, icon('x')) : null))) : h('p.muted', 'Raid plans, strat videos, the loot sheet.'),
      can ? h('form.stack', { onsubmit: (e) => { e.preventDefault(); if (!/^https?:\/\//.test(url.value)) { toast('The address should start with https://', 'bad'); return; } put({ links: [...linksL, { label: label.value, url: url.value }] }); } },
        label, h('div.row', url, h('button.btn', { type: 'submit' }, 'Add'))) : null),
    h('h2.section-title', 'Goals'),
    h('div.panel', goals));
  return h('div.board', fights, side);
}
