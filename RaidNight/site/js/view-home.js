// The front page: start a group, open one you already have, and a look at what the site does.

import { h, icon, toast } from './util.js';
import { S, api, act, saveIdent, forgetGroup, themeId, render } from './state.js';
import { deviceZone, fmtUntil, nextWeeklyReset } from './tz.js';
import { field } from './parts.js';
import { nav } from './app.js';

const SAMPLE = [                       // [name, hue, bars as [start %, width %, soft?]]
  ['Mira', 205, [[8, 30], [52, 40]]],
  ['Kai', 340, [[38, 54]]],
  ['Juno', 45, [[22, 18, true], [46, 46]]],
  ['Theo', 150, [[50, 38]]],
  ['Wren', 275, [[4, 26], [54, 30], [84, 12, true]]],
  ['Sol', 20, [[44, 50]]],
];

export function homeView(stageHost) {
  const name = h('input.input.big', { placeholder: 'Friday Night Wipes', maxlength: 60, required: true, 'aria-label': 'Group name' });
  const you = h('input.input', { placeholder: 'Your name', maxlength: 40, required: true });
  const size = h('select.input', [[8, 'Full party (8)'], [4, 'Light party (4)'], [24, 'Alliance (24)'], [0, 'Any number']].map(([v, l]) => h('option', { value: v }, l)));
  const link = h('input.input', { placeholder: 'Paste a group link or code', 'aria-label': 'Group link or code' });
  const create = async (e) => {
    e.preventDefault();
    const zone = S.tzChosen ? S.tz : deviceZone();
    const r = await act(() => api('/groups', { body: { name: name.value, you: you.value, tz: zone, hue: 205, data: { tz: zone, size: +size.value, theme: themeId() } } }));
    if (!r) return;
    saveIdent(r.id, { admin: r.adminKey, member: r.member && r.member.id, token: r.member && r.member.token, name: name.value });
    S.pitchOnLoad = true;
    nav(`/g/${r.id}`);
  };
  const open = (e) => {
    e.preventDefault();
    const m = /(?:\/g\/)?([a-z0-9]{6,16})\/?(?:[#?].*)?$/i.exec(link.value.trim());
    if (!m) { toast('That does not look like a group link.', 'bad'); return; }
    nav(`/g/${m[1].toLowerCase()}`);
  };
  const mine = Object.entries(S.ids).filter(([, v]) => v && v.name).sort((a, b) => (b[1].seen || 0) - (a[1].seen || 0));

  return h('div.home',
    h('section.hero',
      h('div.hero-copy',
        h('span.eyebrow', 'For statics, pick-up groups and "we should raid sometime"'),
        h('h1', 'Find the night ', h('em', 'everyone'), ' can raid.'),
        h('p.lead', 'Got something you feel like running this week? Pick it, tap when you could go, and share one link. Friends add themselves in their own time zone, and the page shows the time everyone is converging on.'),
        h('form.create.panel', { onsubmit: create },
          h('label.field', h('span.field-label', 'Name your group'), name),
          h('div.row.wrap', field('You are', you), field('Party', size)),
          h('button.btn.primary.big', { type: 'submit' }, icon('spark'), 'Start a group'),
          h('p.field-hint', 'Free, no account. You get a link to share and an admin key that stays on this device.')),
        h('form.row.open', { onsubmit: open }, link, h('button.btn', { type: 'submit' }, 'Open'))),
      h('div.hero-stage', stageHost)),

    mine.length ? h('section', h('h2.section-title', 'Your groups'),
      h('div.group-list', mine.map(([id, v]) => h('a.group-card.panel', { href: `/g/${id}`, onclick: (e) => { e.preventDefault(); nav(`/g/${id}`); } },
        h('b', v.name), h('span.muted', v.admin ? 'admin' : v.member ? 'member' : 'visited'),
        h('button.icon-btn', { title: 'Forget on this device', 'aria-label': `Forget ${v.name} on this device`, onclick: (e) => { e.preventDefault(); e.stopPropagation(); forgetGroup(id); render(); } }, icon('x')))))) : null,

    h('section.demo',
      h('div.demo-copy',
        h('span.eyebrow', 'The part you came for'),
        h('h2', 'Watch the hours line up'),
        h('p', 'Every person is a lane. Where the bars stack, the page draws a band and tells you who is in, who is a maybe, and whether the party has its tanks and healers.'),
        h('ul.ticks',
          h('li', icon('check'), 'Times shown in Eastern to start; pick any zone and everything shifts, daylight time included'),
          h('li', icon('check'), 'Made for spur-of-the-moment plans: tap the next few days, nothing repeats unless you want it to'),
          h('li', icon('check'), 'Tag what you want to run and filter the overlap by it'))),
      h('div.panel.demo-card',
        h('div.pick.mini', h('div.pick-when', h('span.pick-day', 'Thursday')), h('div.pick-time', '8:00 – 11:00 PM', h('small', 'EST')), h('div.pick-count', h('b', '6'), h('span', 'of 6 can make it'))),
        h('div.lanes-grid.sample',
          SAMPLE.map(([n, hue, bars], li) => h('div.lane.in', { style: { '--h': hue } },
            h('span.lane-who', h('span.av.xs', { style: { '--h': hue } }, n[0]), h('span', n)),
            h('span.lane-track', bars.map(([l, w, soft]) => h('span.bar' + (soft ? '.soft' : ''), { style: { left: l + '%', width: w + '%', '--d': li * 60 + 'ms' } }))))),
          h('div.overlay', h('span.lane-who'), h('span.lane-track', h('div.band', { style: { left: '54%', width: '30%' } }, h('span.band-label', '8–11 PM'))))))),

    h('section.features',
      [['grid', 'Paint your hours', 'Drag across a week grid. Mark hours as free or "only if needed". Ten seconds, phone or desktop.'],
        ['globe', 'Every time zone', 'Hours are stored against each person’s own clock, so a raid at 8 Eastern is 5 Pacific for the friend who lives there, all year.'],
        ['users', 'Party check', 'Jobs and flex picks decide whether a time really has two tanks, two healers and four DPS.'],
        ['calendar', 'Raid nights', 'RSVP with one tap, countdowns, Google and Apple calendar, and Discord time stamps.'],
        ['flag', 'Pitch an idea', 'Savage, ultimates, extremes, mount farms, maps, alliance raids, deep dungeons and more: pick from the list or type your own, and see who is in.'],
        ['palette', 'Ten themes', 'From Eorzea to Girly Pop. Each friend picks their own look; the schedule stays the same.']]
        .map(([ic, t, d]) => h('article.feature.panel', icon(ic, 'big'), h('h3', t), h('p', d)))),

    h('p.reset-strip', icon('clock'), `Weekly reset ${fmtUntil(nextWeeklyReset(S.now), S.now)}`));
}
