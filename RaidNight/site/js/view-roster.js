// The "Roster" tab: who is in the group, what they play, their clock, and optional character details.

import { h, icon, plural, toast } from './util.js';
import { S, render, api, act, refresh, me, isAdmin, settings } from './state.js';
import { PARTY, jobRole, ROLES, worldInfo } from './data.js';
import { hasHours, fitParty, missingText } from './sched.js';
import { avatar, jobBadge, roleMark, empty, memberRoles } from './parts.js';
import { fmtTime, zoneAbbr } from './tz.js';
import { joinDialog, profileDialog, zoneName } from './dialogs.js';
import { attendance } from './view-nights.js';
import { figures } from './stage.js';

// FF Logs' own colour bands for a parse percentile.
const parseClass = (p) => (p == null ? '' : p >= 100 ? 'p100' : p >= 99 ? 'p99' : p >= 95 ? 'p95' : p >= 75 ? 'p75' : p >= 50 ? 'p50' : p >= 25 ? 'p25' : 'p0');
const slug = (s) => s.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');

function links(m) {
  const c = m.data.char;
  if (!c || !c.name) return [];
  const out = [];
  const info = worldInfo(c.world);
  if (c.id) out.push(['Lodestone', `https://na.finalfantasyxiv.com/lodestone/character/${c.id}/`]);
  if (m.data.logs && info) out.push(['FF Logs', `https://www.fflogs.com/character/${info.region.toLowerCase()}/${c.world.toLowerCase()}/${encodeURIComponent(c.name.toLowerCase())}`]);
  if (m.data.tome && c.id) out.push(['Tomestone', `https://tomestone.gg/character/${c.id}/${slug(c.name)}`]);
  return out;
}

function card(m, figs) {
  const g = S.g, mine = me() && me().id === m.id, d = m.data;
  const att = attendance(m), st = d.stats || {};
  const fig = d.fig && figs.find((f) => f.slug === d.fig);
  const fl = st.fflogs && !st.fflogs.error ? st.fflogs : null, tm = st.tome && !st.tome.error ? st.tome : null;
  return h('article.member' + (mine ? '.me' : '') + (d.sub ? '.sub' : ''), { style: { '--h': d.hue ?? 210 } },
    d.char && d.char.portrait ? h('img.member-art', { src: d.char.portrait, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' })
      : fig && fig.poster ? h('img.member-art.fig', { src: '/models/' + fig.poster, alt: '', loading: 'lazy' }) : null,
    h('div.member-body',
      h('header', avatar(m, 'lg'),
        h('div.grow', h('h3', m.name, mine ? h('span.tag', 'you') : null, d.sub ? h('span.tag', 'sub') : null),
          d.char && d.char.name ? h('p.muted', `${d.char.name}${d.char.world ? ' · ' + d.char.world : ''}`) : null),
        mine || isAdmin() ? h('button.icon-btn', { onclick: () => profileDialog(m), title: 'Edit', 'aria-label': `Edit ${m.name}` }, icon('edit')) : null),
      h('div.member-jobs', d.jobs && d.jobs.length ? d.jobs.map((j, i) => jobBadge(j, i === 0)) : h('span.muted', 'No jobs picked yet')),
      h('dl.member-facts',
        h('div', h('dt', 'Their time'), h('dd', `${fmtTime(S.now, d.tz, S.h24)} ${zoneAbbr(S.now, d.tz)}`, h('small', zoneName(d.tz)))),
        h('div', h('dt', 'Hours'), h('dd', hasHours(m) ? 'Marked' : h('span.warn-text', 'Not yet'))),
        att ? h('div', h('dt', 'Showed up'), h('dd', `${Math.round((att.came / att.of) * 100)}%`, h('small', `${att.came} of ${att.of}`))) : null),
      fl ? h('div.stat', h('span.stat-src', 'FF Logs', fl.zone ? '' : ''),
        h('span.parse.' + parseClass(fl.best), fl.best ?? '–'), h('small', 'best avg'),
        h('span.parse.' + parseClass(fl.median), fl.median ?? '–'), h('small', 'median'),
        h('div.stat-fights', fl.fights.map((f) => h('span', { title: `${f.name}: ${f.kills} kills` }, h('i.parse.' + parseClass(f.pct), f.pct == null ? '–' : Math.floor(f.pct)), f.name.split(' ')[0])))) : null,
      st.fflogs && st.fflogs.error ? h('p.muted.small', st.fflogs.error) : null,
      tm ? h('div.stat', h('span.stat-src', 'Tomestone'),
        tm.prog ? h('span', h('b', tm.prog.name), tm.prog.point ? ` ${tm.prog.point}` : '') : null,
        tm.savage.length ? h('small', `Savage cleared: ${tm.savage.join(', ')}`) : null,
        tm.ultimate.length ? h('small', `Ultimates: ${tm.ultimate.join(', ')}`) : null) : null,
      st.tome && st.tome.error ? h('p.muted.small', st.tome.error) : null,
      d.note ? h('p.member-note', d.note) : null,
      (d.away || []).filter((a) => a.to >= new Date(S.now).toISOString().slice(0, 10)).map((a) => h('p.member-away', icon('moon'), `Away ${a.from.slice(5)} → ${a.to.slice(5)}`, a.note ? ` · ${a.note}` : '')),
      h('footer', links(m).map(([label, url]) => h('a.ext', { href: url, target: '_blank', rel: 'noopener noreferrer' }, label, icon('ext'))),
        (mine || isAdmin()) && d.char && ((d.logs && g.integrations.fflogs) || (d.tome && g.integrations.tomestone)) ? h('button.link', { onclick: async () => { if (await act(() => api(`/g/${g.group.id}/members/${m.id}/refresh`, { method: 'POST', body: {} }), 'Character refreshed')) { await refresh(); render(); } } }, icon('refresh'), 'Refresh') : null)));
}

export function rosterView() {
  const g = S.g, st = settings();
  const core = g.members.filter((m) => !m.data.sub);
  const host = h('div.member-grid', g.members.map((m) => card(m, [])));
  figures().then((figs) => { if (figs.length && host.isConnected) host.replaceChildren(...g.members.map((m) => card(m, figs))); });

  let comp = null;
  if (st.size && st.size <= 8 && core.length) {
    const need = PARTY[st.size].need, fit = fitParty(core, st.size);
    const mains = { tank: 0, healer: 0, dps: 0 };
    for (const m of core) { const r = jobRole((m.data.jobs || [])[0]); if (r) mains[r]++; }
    comp = h('div.panel.comp',
      Object.entries(need).map(([role, n]) => h('div.comp-role.r-' + role + (mains[role] >= n ? '.ok' : ''), roleMark(role), h('b', `${mains[role]} / ${n}`), h('span', ROLES[role].name + (n > 1 && role !== 'dps' ? 's' : '')),
        h('div.comp-pips', Array.from({ length: n }, (_, i) => h('i' + (i < mains[role] ? '.on' : '')))))),
      h('p.comp-line' + (fit.ok ? '.ok' : '.warn'), fit.ok ? [icon('check'), 'This roster can field a full party, counting the jobs people can flex to.'] : [icon('users'), `Still missing ${missingText(fit.missing)}, even with flex jobs.`]));
  }
  return h('div.roster',
    h('div.toolbar', h('h2.section-title', `${plural(g.members.length, 'person', 'people')}`), h('span.grow'),
      me() ? h('button.btn', { onclick: () => profileDialog() }, icon('edit'), 'Edit my profile') : h('button.btn.primary', { onclick: joinDialog }, icon('plus'), 'Join the group')),
    comp,
    g.members.length ? host : h('div.panel.soft', empty('users', 'Nobody here yet', 'Share the link and people can add themselves.')));
}
