// The rules of a shared room, without any Cloudflare in them so they can be tested.
//
// The one that matters most: only a deliberate action on the page may MOVE the group. What a
// viewer's player reports about itself ("event") may start or stop the group, never move it back
// and never change the video. Breaking that rule is what once kept sending everyone to 0:00.
import { advance } from "../site/js/time.js";

export const LATEST_PAGE = 4;     // pages older than this are asked to reload
export const TRUSTED_PAGE = 3;    // pages older than this may not move the group
export const RATES = [1, 1.25, 1.5, 2];

const KEY = /^[a-z0-9]{1,12}$/;
const own = (o, k) => typeof k === "string" && Object.prototype.hasOwnProperty.call(o, k);

export function fresh() {
  return { game: "", ver: "", video: "", playing: false, pos: 0, at: 0, rate: 1, fast: false, spot: {}, seen: {} };
}

export function roomName(text) {
  return String(text || "main").toLowerCase().replace(/[^a-z0-9-]/g, "").slice(0, 40) || "main";
}

function seconds(v) {
  if (typeof v !== "number" || !Number.isFinite(v) || v < 0 || v >= 400000) return null;
  return Math.round(v * 10) / 10;
}

/** Where the group is at this moment. videos = { id: { length, play } } */
export function place(s, now, videos) {
  const v = own(videos, s.video) ? videos[s.video] : null;
  if (!s.playing) return s.pos;
  const t = advance(v && v.play, s.pos, (now - s.at) / 1000, s.rate || 1, s.fast);
  return v ? Math.min(t, v.length) : t;
}

/** Stop the shared clock because nobody is watching. */
export function freeze(s, now, videos, abandoned) {
  if (!s.playing) return false;
  const here = place(s, now, videos), spot = s.spot[s.video];
  // A clock found running in an empty room ran on by itself: go back to the last place reported.
  // When the last viewer has just left, trust the clock unless it is far from what they reported.
  s.pos = spot > 0 && (abandoned || Math.abs(here - spot) > 30) ? spot : here;
  s.at = now;
  s.playing = false;
  if (s.video) s.spot[s.video] = s.pos;
  return true;
}

/**
 * Apply one message to the room. Returns what to do next:
 *   null        ignore it
 *   "tick"      progress changed: save when convenient
 *   "progress"  progress changed: save now and send the progress to the others
 *   "state"     the group changed: save now and send the state to everyone
 *   "hello"     answer the sender with the state
 */
export function apply(s, m, now, videos, shows) {
  if (!m || typeof m !== "object") return null;
  const t = seconds(m.t);

  if (m.type === "hello") return "hello";

  if (m.type === "tick") {
    if (own(shows, m.video)) { s.seen[m.video] = t ? 1 : 0; return "progress"; }
    if (!own(videos, m.video) || t === null) return null;
    const at = Math.min(t, videos[m.video].length);
    s.spot[m.video] = at;
    if (!(s.seen[m.video] >= at)) s.seen[m.video] = at;
    return "tick";
  }

  if (m.type === "play" || m.type === "pause") {
    if (!own(videos, m.video) || t === null) return null;
    const at = Math.min(t, videos[m.video].length);
    const event = !(Number(m.v) >= TRUSTED_PAGE) || m.why === "event";
    if (event) {
      if (m.video !== s.video) return null;
      const here = place(s, now, videos);
      s.pos = at >= here - 30 ? at : here;
    } else {
      if (typeof m.game === "string" && KEY.test(m.game)) s.game = m.game;
      if (typeof m.ver === "string" && KEY.test(m.ver)) s.ver = m.ver;
      s.video = m.video;
      s.pos = at;
    }
    s.playing = m.type === "play";
    s.at = now;
    s.spot[s.video] = s.pos;
    if (!(s.seen[s.video] >= s.pos)) s.seen[s.video] = s.pos;
    return "state";
  }

  if (m.type === "rate" || m.type === "fast") {
    if (m.type === "rate" && !RATES.includes(m.rate)) return null;
    // Settle the clock under the old speed before changing it, or the group jumps.
    s.pos = place(s, now, videos);
    s.at = now;
    if (m.type === "rate") s.rate = m.rate; else s.fast = !!m.on;
    return "state";
  }
  return null;
}
