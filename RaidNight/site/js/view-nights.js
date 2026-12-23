// The "Raid nights" tab: what is scheduled, who is coming, and getting it into calendars and Discord.

import { h, icon, copyText, download, confirmBox, plural, popover, closePop, toast } from './util.js';
import { S, render, api, act, refresh, me, isAdmin, settings, memberById } from './state.js';
import { icsFor, googleCalUrl, memberWeek, weekOf, weekSlots, HALF, N } from './sched.js';
import { avatar, chip, t, abbr, when, partyLine, empty, memberRoles } from './parts.js';
import { fmtUntil, fmtDayLong, fmtDay, parts as tzParts, countdownParts, dateAdd } from './tz.js';
import { joinDialog, sessionDialog } from './dialogs.js';

export const upcoming = () => S.g.sessions.filter((s) => s.start + s.dur * 60000 > S.now);
export const past = () => S.g.sessions.filter((s) => s.start + s.dur * 60000 <= S.now).reverse();
const answers = (s) => S.g.rsvps.filter((r) => r.s === s.id);
const LABEL = { in: "I'm in", late: 'Late', maybe: 'Maybe', out: "Can't" };

/** Does this person's painted availability cover the whole raid night? (used as a hint for people who have not answered) */
function usuallyFree(m, s) {
  const st = settings();
  const week = weekOf(s.start, S.tz, st.weekStart), slots = weekSlots(week, S.tz), w = memberWeek(m, week, S.tz);
  let any = false;
  for (let i = 0; i < N; i++) if (slots[i] + HALF > s.start && slots[i] < s.start + s.dur * 60000) { if (!w[i]) return false; any = true; }
  return any;
}

export function nightCard(s, opts = {}) {
  const g = S.g, mine = me(), end = s.start + s.dur * 60000;
  const rs = answers(s), by = (st) => rs.filter((r) => r.status === st).map((r) => memberById(r.m)).filter(Boolean);
  const going = [...by('in'), ...by('late')], maybe = by('maybe'), out = by('out');
  const answered = new Set(rs.map((r) => r.m));
  const silent = g.members.filter((m) => !answered.has(m.id));
  const my = mine ? (rs.find((r) => r.m === mine.id) || {}).status : null;
  const live = S.now >= s.start && S.now < end, over = S.now >= end;
  const idea = (g.group.board.wants || []).find((w) => w.name === s.data.want);
  const line = partyLine(going, idea && idea.size != null ? idea.size : undefined);
  const p = tzParts(s.start, S.tz);
  const canEdit = isAdmin() || (mine && s.data.by === mine.id && settings().openSched !== false);

  const answer = async (status) => {
    if (!mine) return joinDialog();
    const next = my === status ? null : status;
    // Show the answer at once; the server confirms a moment later.
    S.g.rsvps = S.g.rsvps.filter((r) => !(r.s === s.id && r.m === mine.id)).concat(next ? [{ s: s.id, m: mine.id, status: next, note: '' }] : []);
    render();
    await act(() => api(`/g/${g.group.id}/sessions/${s.id}/rsvp`, { method: 'PUT', body: { status: next } }));
    refresh();
  };
  const stamp = Math.floor(s.start / 1000);
  const more = (e) => popover(e.currentTarget, h('div.menu',
    h('a.menu-item', { href: googleCalUrl(g.group, s), target: '_blank', rel: 'noopener', onclick: closePop }, icon('calendar'), 'Add to Google Calendar'),
    h('button.menu-item', { onclick: () => { closePop(); download(`raid-night-${p.y}-${p.m}-${p.d}.ics`, icsFor(g.group, [s]), 'text/calendar'); } }, icon('download'), 'Download for Apple / Outlook (.ics)'),
    h('button.menu-item', { onclick: () => { closePop(); copyText(`**${g.group.name}: ${s.data.title}**${s.data.want ? ` · ${s.data.want}` : ''}\n<t:${stamp}:F> (<t:${stamp}:R>)`, 'Copied. Discord shows it in each reader’s own time.'); } }, icon('copy'), 'Copy Discord time stamp'),
    isAdmin() && g.group.hasWebhook ? h('button.menu-item', { onclick: async () => { closePop(); await act(() => api(`/g/${g.group.id}/discord`, { body: { session: s.id } }), 'Posted to Discord'); } }, icon('send'), 'Post to the Discord channel') : null,
    canEdit ? h('button.menu-item', { onclick: () => { closePop(); sessionDialog(s); } }, icon('edit'), 'Edit') : null,
    canEdit ? h('button.menu-item.danger', { onclick: async () => { closePop(); if (await confirmBox('Cancel this raid night?', `${s.data.title}, ${when(s.start, end)}. Everyone's answers are deleted with it.`, 'Cancel raid night', true) && await act(() => api(`/g/${g.group.id}/sessions/${s.id}`, { method: 'DELETE' }))) { await refresh(); render(); } } }, icon('trash'), 'Cancel raid night') : null), { cls: 'menu-pop' });

  const cd = countdownParts(s.start, S.now);
  return h('article.night' + (opts.hero ? '.hero' : '') + (live ? '.live' : '') + (over ? '.over' : ''),
    h('div.night-date', h('span.nd-dow', fmtDay(s.start, S.tz).split(',')[0]), h('span.nd-day', p.d), h('span.nd-mon', new Intl.DateTimeFormat('en-US', { month: 'short', timeZone: S.tz }).format(s.start))),
    h('div.night-main',
      h('div.night-top',
        h('div', h('h3', s.data.title), s.data.want ? h('span.tag', s.data.want) : null),
        h('button.icon-btn', { onclick: more, title: 'Calendar, Discord and more', 'aria-label': 'More' }, icon('down'))),
      h('p.night-when', h('b', `${t(s.start)} – ${t(end)}`), h('span', abbr(s.start)), h('span.muted', `· ${s.dur / 60} h`),
        live ? h('span.tag.live', 'Happening now') : over ? h('span.muted', `· ${fmtUntil(end, S.now)}`) : h('span.muted', `· ${fmtUntil(s.start, S.now)}`)),
      opts.hero && !over && !live ? h('div.countdown', { 'aria-label': `Starts ${fmtUntil(s.start, S.now)}` },
        [['d', 'days'], ['h', 'hrs'], ['m', 'min'], ['s', 'sec']].map(([k, label]) => h('span.cd', h('b', { data: { cd: k, t: s.start } }, String(cd[k]).padStart(2, '0')), h('small', label)))) : null,
      s.data.notes ? h('p.night-notes', s.data.notes) : null,
      over ? null : h('div.rsvp', ['in', 'late', 'maybe', 'out'].map((st) => h('button.rsvp-btn.' + st + (my === st ? '.on' : ''), { onclick: () => answer(st), 'aria-pressed': String(my === st) }, LABEL[st]))),
      h('div.night-who',
        whoRow('Going', going, line.fit && line.fit.seatOf),
        maybe.length ? whoRow('Maybe', maybe) : null,
        out.length ? whoRow("Can't", out, null, 'out') : null,
        !over && silent.length ? h('div.who-row', h('span.who-label', `No answer (${silent.length})`), h('div.who-list', silent.map((m) => chip(m, { cls: usuallyFree(m, s) ? 'likely' : 'quiet', title: usuallyFree(m, s) ? `${m.name}: usually free then` : `${m.name}: no answer yet` })))) : null),
      over ? null : h('p.night-line' + (line.ok ? '.ok' : '.warn'), icon(line.ok ? 'check' : 'users'), going.length ? line.text : 'Nobody has answered yet')));
}
function whoRow(label, list, seatOf, cls = '') {
  return h('div.who-row' + (cls ? '.' + cls : ''), h('span.who-label', `${label} (${list.length})`),
    h('div.who-list', list.length ? list.map((m) => chip(m, { role: (seatOf && seatOf[m.id]) || memberRoles(m)[0] })) : h('span.muted', 'nobody yet')));
}

export function nightsView() {
  const g = S.g, up = upcoming(), old = past().slice(0, 12);
  const feed = `${location.origin}/api/g/${g.group.id}/calendar.ics`;
  const may = isAdmin() || (me() && settings().openSched !== false);
  return h('div.nights',
    h('div.toolbar',
      h('h2.section-title', `Upcoming (${up.length})`), h('span.grow'),
      h('button.btn', { onclick: (e) => popover(e.currentTarget, h('div.feed',
        h('b', 'Subscribe in your calendar'), h('p.muted', 'Paste this address into Google Calendar (Other calendars → From URL), Apple Calendar or Outlook. New raid nights then appear on their own.'),
        h('div.row', h('input.input.mono', { value: feed, readonly: true, onfocus: (ev) => ev.target.select() }), h('button.btn.primary', { onclick: () => { closePop(); copyText(feed, 'Calendar address copied'); } }, 'Copy')),
        up.length ? h('button.btn.wide', { onclick: () => { closePop(); download('raid-nights.ics', icsFor(g.group, up), 'text/calendar'); } }, icon('download'), 'Or download them all once (.ics)') : null), { cls: 'feed-pop' }) }, icon('calendar'), 'Calendar feed'),
      isAdmin() && g.group.hasWebhook && up.length ? h('button.btn', { onclick: () => act(() => api(`/g/${g.group.id}/discord`, { body: {} }), 'Schedule posted to Discord') }, icon('send'), 'Post schedule to Discord') : null,
      h('button.btn.primary', { onclick: () => (may ? sessionDialog() : me() ? toast('Only the admin schedules raid nights in this group.', 'bad') : joinDialog()) }, icon('plus'), 'Schedule a raid night')),
    up.length ? h('div.night-list', up.map((s) => nightCard(s))) : h('div.panel.soft', empty('calendar', 'No raid nights scheduled',
      'The Together tab suggests the times most people can make. Lock one in from there, or pick a time yourself.')),
    old.length ? [h('h2.section-title', 'Earlier'), h('div.night-list.past', old.map((s) => nightCard(s)))] : null);
}

/** Share of ended raid nights (since they joined) that a person came to: { came, of } or null. */
export function attendance(m) {
  const done = past().filter((s) => s.start >= m.created);
  if (!done.length) return null;
  const came = done.filter((s) => S.g.rsvps.some((r) => r.s === s.id && r.m === m.id && (r.status === 'in' || r.status === 'late'))).length;
  return { came, of: done.length };
}
