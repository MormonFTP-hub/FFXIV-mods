// What the page knows: the catalogue, what is remembered on this device, and what is open now.
export { FAST, advance, clock, inPlay, rough, wallLeft } from "./time.js";

export const PAGE = 4;              // LATEST_PAGE in src/rules.js; raise both when the sync rules change
export const SAGAS = window.SAGAS || [];
export const KIND = { partly: "Partly canon", side: "Side story" };

// Kept under the names the first version used, so nobody loses their place.
export const store = {
  get(k, fallback) {
    try { const v = localStorage.getItem("mgs." + k); return v === null ? fallback : v; } catch { return fallback; }
  },
  num(k) { return parseFloat(store.get(k, "0")) || 0; },
  set(k, v) { try { localStorage.setItem("mgs." + k, String(v)); } catch { /* private window */ } },
};

const byId = new Map();
for (const saga of SAGAS) for (const game of saga.entries) for (const version of game.versions) byId.set(version.id, { saga, game, version });
export const findVideo = (id) => byId.get(id) || null;

export const S = {
  view: "home",                     // home | series | watch
  saga: null, game: null, version: null,
  order: store.get("order", "release") === "story" ? "story" : "release",
  names: store.get("names", "0") === "1",
  fast: store.get("fast", "0") === "1",
  speed: [1, 1.25, 1.5, 2].includes(store.num("speed")) ? store.num("speed") : 1,
  mini: false,                      // the video goes on in a corner while you look around
};

export const playable = (g) => g.versions.length > 0;
export const showId = (saga, g) => "show-" + saga.key + "-" + g.key;
export const savedPos = (v) => store.num("pos." + v.id);
export const seenPos = (v) => Math.min(v.length, store.num("seen." + v.id));
export const finished = (v) => seenPos(v) >= v.length - 30;
export const isDone = (saga, g) => playable(g) ? finished(chosenVersion(saga, g)) : store.num("seen." + showId(saga, g)) >= 1;

export function ordered(saga, order = S.order) {
  return saga.entries.map((g, i) => [g, i])
    .sort(([a, i], [b, j]) => (order === "story" ? a.rank - b.rank : a.year - b.year) || i - j)
    .map(([g]) => g);
}
export const orderMatters = (saga) => ordered(saga, "release").some((g, i) => g !== ordered(saga, "story")[i]);

export function chosenVersion(saga, g) {
  const want = store.get("ver." + saga.key + "." + g.key, "");
  return g.versions.find((v) => v.key === want) || g.versions[0];
}
export function startPoint(v) {
  const p = savedPos(v);
  return p > 30 && p < v.length - 20 ? Math.max(0, Math.floor(p) - 4) : 0;
}
export function sagaProgress(saga) {
  let sum = 0, all = 0;
  for (const g of saga.entries) if (playable(g)) {
    const v = chosenVersion(saga, g);
    sum += seenPos(v); all += v.length;
  }
  return { sum, all, share: all ? sum / all : 0 };
}
/** What to watch next in a series: the entry you are in the middle of, else the first unfinished one. */
export function nextUp(saga) {
  const list = ordered(saga).filter(playable);
  const last = list.find((g) => g.key === store.get("game." + saga.key, ""));
  if (last && !finished(chosenVersion(saga, last))) return last;
  return list.find((g) => !finished(chosenVersion(saga, g))) || list[0];
}
export function following(saga, g) {
  const list = ordered(saga).filter(playable);
  return list[list.indexOf(g) + 1] || null;
}
export function chapterAt(v, t) {
  let c = 0;
  while (c + 1 < v.chapters.length && v.chapters[c + 1][0] <= t + 0.5) c++;
  return c;
}
export const namesHidden = (v) => !!v.spoilers && !S.names;
export const chapterName = (v, i) => namesHidden(v) ? "Chapter " + (i + 1) : v.chapters[i][1];

/** Videos started but not finished, most recent first. */
export function unfinished() {
  const out = [];
  for (const hit of byId.values()) {
    const p = savedPos(hit.version);
    if (p > 30 && p < hit.version.length - 60) out.push({ ...hit, at: store.num("last." + hit.version.id) });
  }
  return out.sort((a, b) => b.at - a.at);
}

// Filled in by ui.js, called by sync.js when something changed.
export const hooks = { tick() {}, status() {}, party() {}, progress() {}, opened() {}, layout() {}, playerError() {}, say() {} };
