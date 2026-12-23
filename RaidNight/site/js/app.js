// Raid Night: start-up, addresses, the page frame, and the look (theme, background, 3D stage).

import { h, $, $$, icon, toast, copyText, modalOpen, closeModal, closePop, plural, store } from './util.js';
import { S, TABS, setRender, render, loadGroup, refresh, me, isAdmin, theme, themeId, flagId, deviceDiffers, setTz, settings } from './state.js';
import { FLAGS, EMBLEMS } from './data.js';
import { fmtTime, zoneAbbr, countdownParts } from './tz.js';
import { setFx, fxEnabled } from './fx.js';
import { Stage } from './stage.js';
import { avatar } from './parts.js';
import { zonePicker, themePicker, joinDialog, profileDialog, takeKeysFromHash, zoneName, stripes } from './dialogs.js';
import { homeView } from './view-home.js';
import { togetherView } from './view-together.js';
import { hoursView } from './view-hours.js';
import { nightsView } from './view-nights.js';
import { rosterView } from './view-roster.js';
import { boardView } from './view-board.js';
import { settingsView, partyName } from './view-settings.js';
import { pitchDialog } from './ideas.js';

const stage = new Stage();
const stageSwap = h('button.stage-swap', { hidden: true, onclick: () => { S.stageMine = !S.stageMine; store.set('stageMine', S.stageMine); mountStage(); } });
const stageHost = h('div.stage', { 'aria-label': '3D figure. Drag to turn it.' }, h('div.stage-glow'), h('div.stage-hint', 'drag to turn'), stageSwap);

// ---------- addresses ----------
function readRoute() {
  const p = location.pathname.split('/').filter(Boolean);
  if (p[0] === 'g' && /^[a-z0-9]{6,16}$/.test(p[1] || '')) return { page: 'group', id: p[1], tab: TABS.some((x) => x[0] === p[2]) ? p[2] : 'together' };
  return { page: 'home', id: null, tab: 'together' };
}
export function nav(path, replace) {
  history[replace ? 'replaceState' : 'pushState'](null, '', path);
  route();
}
export const go = (tab) => nav(`/g/${S.route.id}${tab === 'together' ? '' : '/' + tab}`);
function route() {
  const prev = S.route;
  S.route = readRoute();
  closeModal(); closePop();
  if (S.route.page === 'group') {
    takeKeysFromHash(S.route.id);
    if (!S.g || S.g.group.id !== S.route.id) { S.g = null; S.weekOffset = 0; S.want = ''; S.pickDay = null; S.pickWin = 0; loadGroup(S.route.id); return; }
  } else { S.g = null; S.error = null; }
  render();
  if (prev.page !== S.route.page || prev.tab !== S.route.tab) scrollTo({ top: 0 });
}

// ---------- look ----------
let lookKey = '';
function applyLook() {
  const th = theme(), flag = FLAGS[flagId()];
  const key = `${th.id}|${flagId()}|${S.fx}`;
  if (key === lookKey) return;
  lookKey = key;
  const root = document.documentElement;
  root.dataset.theme = th.id;
  root.style.setProperty('--flag', stripes(flag.c, '90deg'));
  root.style.setProperty('--flag-soft', `linear-gradient(90deg, ${flag.c.join(', ')})`);
  document.querySelector('meta[name=theme-color]').content = th.sw[0];
  fxEnabled(S.fx);
  setFx(th.fx, th.id === 'pride' ? flag.c.filter((c) => c !== '#000000') : null);
  stage.setRim(th.rim);
}
async function mountStage() {
  if (!stageHost.isConnected) return;
  const th = theme();
  const slug = (S.route.page === 'group' && S.g && S.g.group.data.fig) || th.fig;
  // Someone who linked their character sees it on the stage, as a card dressed in the theme; everyone else sees the
  // theme's own avatar. The button on the stage switches between the two.
  const mine = S.route.page === 'group' ? me() : null, ch = mine && mine.data.char;
  const built = ch && ch.id ? (await characters())[ch.id] : null;
  if (!stageHost.isConnected) return;
  const linked = !!(ch && (ch.portrait || built));
  stageSwap.hidden = !linked;
  stageSwap.textContent = S.stageMine ? `${th.name} avatar` : 'My character';
  stageSwap.title = S.stageMine ? "Show the theme's avatar instead" : 'Show my character instead';
  let what = slug;
  if (linked && S.stageMine) {
    const css = getComputedStyle(document.documentElement), v = (n) => css.getPropertyValue(n).trim();
    what = {
      glb: built ? `/models/chars/${built.file}?v=${built.gear || ''}` : null,
      src: ch.portrait, name: ch.name, sub: ch.world, fallback: slug,
      look: {
        id: th.id, themeName: th.name, shape: th.shape, emblem: EMBLEMS[th.em], poster: `/models/${th.fig}.webp`,
        bg: th.card[0], ink: th.card[1], frame: th.card[2],
        fontD: v('--font-d') || 'serif', fontB: v('--font-b') || 'sans-serif', upper: v('--d-case') === 'uppercase',
      },
    };
  }
  stage.mount(stageHost, what, th.rim);
}

// The 3D characters built on the owner's PC (tools/characters.py): { "<Lodestone id>": { file, gear, ... } }.
let builtChars = null;
function characters() {
  if (!builtChars) builtChars = fetch('/models/chars/index.json').then((r) => r.json()).then((j) => (j && typeof j === 'object' ? j : {})).catch(() => ({}));
  return builtChars;
}

// ---------- frame ----------
function topBar() {
  const g = S.route.page === 'group' ? S.g : null, mine = me();
  const zoneBtn = h('button.top-btn.zone', { onclick: (e) => zonePicker(e.currentTarget), title: 'Time zone: all times on the page use it' },
    icon('globe'), h('span.zone-abbr', zoneAbbr(S.now, S.tz)), h('span.zone-clock', { data: { clock: '1' } }, fmtTime(S.now, S.tz, S.h24)));
  return h('div.top-in',
    h('a.brand', { href: '/', onclick: (e) => { e.preventDefault(); nav('/'); } },
      h('span.logo', { svg: '<svg viewBox="0 0 32 32" aria-hidden="true"><path class="l-moon" d="M22.500 19.800A9.500 9.500 0 0 1 12.200 6.500 10 10 0 1 0 25.500 19.800a9.600 9.600 0 0 1-3 0z"/><path class="l-star" d="M21 5.500l1.300 3.200 3.200 1.300-3.200 1.300L21 14.500l-1.300-3.200-3.200-1.300 3.200-1.300z"/></svg>' }),
      h('span.brand-name', 'Raid Night')),
    g ? h('span.crumb', icon('right'), h('span', g.group.name)) : null,
    h('span.grow'),
    zoneBtn,
    h('button.top-btn', { onclick: (e) => themePicker(e.currentTarget), title: 'Theme', 'aria-label': 'Theme' }, icon('palette'), h('span.hide-s', theme().name)),
    g ? (mine ? h('button.top-btn.me', { onclick: () => profileDialog(), title: 'Your profile' }, avatar(mine, 'xs'), h('span.hide-s', mine.name))
      : h('button.btn.primary.small', { onclick: joinDialog }, 'Join')) : null);
}

function groupView() {
  const g = S.g, d = g.group.data, dev = deviceDiffers();
  const link = `${location.origin}/g/${g.group.id}`;
  const views = { together: togetherView, hours: hoursView, nights: nightsView, roster: rosterView, board: boardView, settings: settingsView };
  return h('div.group',
    h('section.g-hero',
      h('div.g-hero-copy',
        h('span.eyebrow', d.tier || 'Raid group'),
        h('h1', g.group.name),
        h('p.g-meta',
          h('span', icon('users'), plural(g.members.length, 'person', 'people')),
          h('span', icon('flag'), partyName(d)),
          h('span', icon('clock'), `${d.dur / 60} h raids`),
          h('button.link', { onclick: (e) => zonePicker(e.currentTarget) }, icon('globe'), `Times in ${zoneName(S.tz)} (${zoneAbbr(S.now, S.tz)})`)),
        dev && !S.tzChosen ? h('p.tz-hint', `Times are shown in Eastern. This device is set to ${zoneName(dev)}.`,
          h('button.btn.small', { onclick: () => setTz(dev) }, `Switch to ${zoneName(dev)}`), h('button.link', { onclick: () => setTz(S.tz) }, 'Keep Eastern')) : null,
        h('div.row.wrap',
          h('button.btn.primary', { onclick: () => copyText(link, 'Invite link copied. Send it to your friends.') }, icon('link'), 'Invite friends'),
          me() ? null : h('button.btn', { onclick: joinDialog }, icon('plus'), d.locked ? 'I am already on the list' : 'Join this group'),
          isAdmin() ? h('span.tag', icon('lock'), 'You are the admin') : null)),
      h('div.g-hero-stage', stageHost)),
    h('nav.tabs', { 'aria-label': 'Sections' }, TABS.map(([id, label, ic]) =>
      h('a.tab' + (S.route.tab === id ? '.on' : ''), { href: `/g/${g.group.id}${id === 'together' ? '' : '/' + id}`, 'aria-current': S.route.tab === id ? 'page' : null,
        onclick: (e) => { e.preventDefault(); go(id); } }, icon(ic), h('span', label)))),
    h('div.tab-body', (views[S.route.tab] || togetherView)()));
}

function draw() {
  S.now = Date.now() + (S.skew || 0);
  applyLook();
  $('#top').replaceChildren(topBar());
  const app = $('#app');
  let view;
  if (S.route.page === 'home') view = homeView(stageHost);
  else if (S.loading && !S.g) view = h('div.center', h('div.spinner'), h('p.muted', 'Opening the group…'));
  else if (S.error || !S.g) view = h('div.center', icon('moon', 'big'), h('h2', 'Could not open that group'), h('p.muted', S.error || 'Try the link again.'),
    h('button.btn.primary', { onclick: () => nav('/') }, 'Back to the front page'));
  else view = groupView();
  app.replaceChildren(view);
  document.title = S.route.page === 'group' && S.g ? `${S.g.group.name} · Raid Night` : 'Raid Night · find the night everyone can raid';
  mountStage();
  // A group that was just made opens on "what do you feel like running?".
  if (S.pitchOnLoad && S.route.page === 'group' && S.g && me()) { S.pitchOnLoad = false; setTimeout(pitchDialog, 120); }
}
/** A background update arrived: redraw unless the visitor is in the middle of something. */
let dirty = false;
function drawSoft() {
  const a = document.activeElement;
  const typing = a && /^(INPUT|TEXTAREA|SELECT)$/.test(a.tagName) && $('#app').contains(a);
  if (S.painting || typing || $('.wk.dragging')) { dirty = true; return; }
  dirty = false;
  draw();
}
document.addEventListener('focusout', () => { if (dirty) setTimeout(() => { if (dirty) drawSoft(); }, 150); });

// ---------- clocks ----------
function tick() {
  S.now = Date.now() + (S.skew || 0);
  for (const el of $$('[data-cd]')) el.textContent = String(countdownParts(+el.dataset.t, S.now)[el.dataset.cd]).padStart(2, '0');
  const c = $('[data-clock]');
  if (c) { const s = fmtTime(S.now, S.tz, S.h24); if (c.textContent !== s) c.textContent = s; }
}
setInterval(tick, 1000);
setInterval(() => { if (!document.hidden && !modalOpen()) drawSoft(); }, 60000);                       // "in 3 h" labels, the now line
setInterval(() => { if (!document.hidden && S.route.page === 'group' && S.g && !S.painting) refresh(); }, 20000);
document.addEventListener('visibilitychange', () => { if (!document.hidden && S.route.page === 'group' && S.g) refresh(); });

setRender(draw, drawSoft);
addEventListener('popstate', route);
route();
