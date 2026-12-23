// The "Settings" tab: how the group works. Only the admin can change it.

import { h, icon, copyText, confirmBox, toast } from './util.js';
import { S, render, api, act, refresh, isAdmin, ident, saveIdent, forgetGroup, takeState } from './state.js';
import { THEMES, ZONES, DAY_NAMES, FLAGS } from './data.js';
import { field, seg } from './parts.js';
import { zoneAbbr } from './tz.js';
import { figureDialog, zoneName } from './dialogs.js';
import { nav } from './app.js';
import { figures } from './stage.js';

export function settingsView() {
  const g = S.g, d = g.group.data;
  if (!isAdmin()) {
    const key = h('input.input.mono', { placeholder: 'Admin key', autocomplete: 'off' });
    return h('div.settings',
      h('section.panel', h('h2', 'Settings'), h('p.lead', 'Whoever made this group manages it. If that is you on another device, open your admin link here, or paste the key.'),
        h('form.row', { onsubmit: async (e) => {
          e.preventDefault();
          const k = key.value.trim();
          if (!k) return;
          saveIdent(g.group.id, { admin: k });
          const st = await act(() => api(`/g/${g.group.id}`));
          if (st && st.you && st.you.admin) { takeState(st); toast('Settings unlocked', 'good'); render(); }
          else { saveIdent(g.group.id, { admin: null }); toast('That key does not open this group.', 'bad'); }
        } }, key, h('button.btn', { type: 'submit' }, 'Unlock'))),
      h('section.panel', h('h2', 'This group'),
        h('dl.facts', h('div', h('dt', 'Party'), h('dd', partyName(d))), h('div', h('dt', 'Usual length'), h('dd', `${d.dur / 60} h`)), h('div', h('dt', 'Week starts'), h('dd', d.weekStart > 6 ? 'Today' : DAY_NAMES[d.weekStart])),
          h('div', h('dt', 'Who schedules'), h('dd', d.openSched ? 'Anyone in the group' : 'The admin')))));
  }
  const save = async (patch, msg = 'Saved') => { const st = await act(() => api(`/g/${g.group.id}`, { method: 'PATCH', body: patch }), msg); if (st && st.group) { takeState(st); render(); } };
  const set = (k, v) => save({ data: { [k]: v } });

  const name = h('input.input', { value: g.group.name, maxlength: 60, onchange: () => save({ name: name.value }) });
  const zones = [...new Set([d.tz, ...ZONES.map((z) => z[0])])];
  const hook = h('input.input.mono', { type: 'url', placeholder: g.group.hasWebhook ? 'A webhook is saved. Paste a new one to replace it.' : 'https://discord.com/api/webhooks/…', autocomplete: 'off' });
  const figName = h('span.muted', d.fig || "theme's own");
  figures().then((l) => { const f = l.find((x) => x.slug === d.fig); if (f) figName.textContent = f.title; });
  const adminLink = `${location.origin}/g/${g.group.id}#admin=${ident().admin}`;

  return h('div.settings',
    h('section.panel', h('h2', 'Group'),
      field('Name', name),
      h('div.row.wrap',
        field('Party', h('select.input', { onchange: (e) => set('size', +e.target.value) }, [[8, 'Full party (8): 2 tanks, 2 healers, 4 DPS'], [4, 'Light party (4): 1 tank, 1 healer, 2 DPS'], [24, 'Alliance (24)'], [0, 'Any number of people']].map(([v, l]) => h('option', { value: v, selected: d.size === v }, l)))),
        d.size === 0 ? field('People needed', h('input.input', { type: 'number', min: 2, max: 24, value: d.min, onchange: (e) => set('min', +e.target.value) })) : null,
        field('Usual raid length', h('select.input', { onchange: (e) => set('dur', +e.target.value) }, [60, 90, 120, 150, 180, 210, 240, 300, 360].map((m) => h('option', { value: m, selected: d.dur === m }, `${m / 60} h`))), 'The length of the times the site suggests.'),
        field('Week view starts on', h('select.input', { onchange: (e) => set('weekStart', +e.target.value) }, [[7, 'Today (always the next 7 days)'], ...DAY_NAMES.map((n, i) => [i, n + (i === 2 ? ' (weekly reset)' : '')])].map(([v, l]) => h('option', { value: v, selected: d.weekStart === v }, l))), 'What the first column of the week grids is.')),
      field("Group's home time zone", h('select.input', { onchange: (e) => set('tz', e.target.value) }, zones.map((z) => h('option', { value: z, selected: d.tz === z }, `${zoneName(z)} (${zoneAbbr(S.now, z)})`))), 'Used for Discord posts and as the starting zone for new people. Everyone can still view times in their own.')),

    h('section.panel', h('h2', 'Look'),
      h('p.field-hint', 'What visitors see until they pick a theme of their own.'),
      h('div.theme-grid', THEMES.map((th) => h('button.theme-card' + (th.id === d.theme ? '.on' : ''), { onclick: () => set('theme', th.id), 'aria-pressed': String(th.id === d.theme) },
        h('span.theme-sw', { style: { '--a': th.sw[0], '--b': th.sw[1], '--c': th.sw[2] } }, h('i'), h('i'), h('i')), h('span.theme-name', th.name), h('span.theme-from', th.from)))),
      d.theme === 'pride' ? field('Flag', h('select.input', { onchange: (e) => set('flag', e.target.value) }, Object.entries(FLAGS).map(([id, f]) => h('option', { value: id, selected: d.flag === id }, f.name)))) : null,
      h('div.row', h('span', 'Figure on the stage: '), figName, h('button.btn.small', { onclick: () => figureDialog(d.fig, (slug) => set('fig', slug)) }, icon('cube'), 'Choose'))),

    h('section.panel', h('h2', 'Who can do what'),
      h('label.check', h('input', { type: 'checkbox', checked: d.openSched, onchange: (e) => set('openSched', e.target.checked) }), h('span', h('b', 'Anyone in the group can schedule raid nights'), h('small', 'Off: only you can. Everyone can always answer.'))),
      h('label.check', h('input', { type: 'checkbox', checked: d.locked, onchange: (e) => set('locked', e.target.checked) }), h('span', h('b', 'Close the group to new people'), h('small', 'The link still shows the schedule; nobody new can add themselves.')))),

    h('section.panel', h('h2', 'Discord ', h('small.muted', 'optional')),
      h('p.field-hint', 'In your Discord server: channel settings → Integrations → Webhooks → New Webhook → Copy URL. Then you can post raid nights to that channel from here, with times each reader sees in their own zone.'),
      h('form.row', { onsubmit: (e) => { e.preventDefault(); save({ webhook: hook.value.trim() }, hook.value.trim() ? 'Webhook saved' : 'Webhook removed').then(() => { hook.value = ''; }); } }, hook, h('button.btn', { type: 'submit' }, 'Save')),
      g.group.hasWebhook ? h('div.row', h('button.btn.small', { onclick: () => act(() => api(`/g/${g.group.id}/discord`, { body: { test: true } }), 'Test message sent') }, icon('send'), 'Send a test message'),
        h('button.btn.small.ghost', { onclick: () => save({ webhook: '' }, 'Webhook removed') }, 'Remove webhook')) : null),

    h('section.panel', h('h2', 'Character lookups ', h('small.muted', 'optional')),
      h('ul.status-list',
        h('li.on', icon('check'), h('span', h('b', 'The Lodestone'), ' finds a character by name and world, with picture and job levels. Always on.')),
        h('li' + (g.integrations.fflogs ? '.on' : ''), icon(g.integrations.fflogs ? 'check' : 'link'), h('span', h('b', 'FF Logs'), g.integrations.fflogs ? ' is connected: cards can show current-tier parses.' : ' is not connected: cards link to the FF Logs page instead.')),
        h('li' + (g.integrations.tomestone ? '.on' : ''), icon(g.integrations.tomestone ? 'check' : 'link'), h('span', h('b', 'Tomestone'), g.integrations.tomestone ? ' is connected: cards can show clears and prog point.' : ' is not connected: cards link to the Tomestone page instead.'))),
      h('p.field-hint', 'Each person chooses in their own profile whether their logs show. Connecting FF Logs or Tomestone is done once by whoever runs this site (see the README).')),

    h('section.panel', h('h2', 'Keys'),
      h('p.field-hint', 'Your admin link opens these settings on another device. Anyone who has it can change or delete the group.'),
      h('div.row.wrap', h('button.btn', { onclick: () => copyText(adminLink, 'Admin link copied. Keep it private.') }, icon('lock'), 'Copy admin link'),
        h('button.btn', { onclick: () => copyText(`${location.origin}/g/${g.group.id}`, 'Invite link copied') }, icon('link'), 'Copy invite link'))),

    h('section.panel.danger-zone', h('h2', 'Delete'),
      h('div.row', h('p.grow', 'Deletes the group, its people, hours and raid nights for everyone.'),
        h('button.btn.danger', { onclick: async () => {
          if (!(await confirmBox(`Delete ${g.group.name}?`, 'Everything in this group is deleted for everyone. This cannot be undone.', 'Delete group', true))) return;
          if (await act(() => api(`/g/${g.group.id}`, { method: 'DELETE' }), 'Group deleted')) { forgetGroup(g.group.id); nav('/'); }
        } }, icon('trash'), 'Delete group'))));
}
export const partyName = (d) => (d.size === 8 ? 'Full party (8)' : d.size === 4 ? 'Light party (4)' : d.size === 24 ? 'Alliance (24)' : `${d.min}+ people`);
