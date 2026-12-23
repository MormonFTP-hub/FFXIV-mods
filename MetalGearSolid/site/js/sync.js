// The YouTube player, and keeping it in step with everyone else in the room.
//
// Rules that must hold (each was once a bug):
//  - Only this page's own controls may MOVE the group. What the player reports about itself is sent
//    as an "event", which may start or stop the group but never move it.
//  - Seeking, loading and changing speed make the player report a short pause. busy() marks that
//    time, so it is never passed on as somebody pausing.
//  - Looking around the site moves nobody else, and nobody else moves you while you do.
import { FAST, PAGE, S, advance, chapterAt, findVideo, following as after, hooks, inPlay, seenPos, startPoint, store } from "./core.js";

export const P = { player: null, ready: false, asked: false, failed: "" };
const PLAYING = 1, PAUSED = 2, BUFFERING = 3, CUED = 5, ENDED = 0;
let loaded = "", wantPlay = false, wantAt = null;

export const net = {
  ws: null, on: false, everOn: false, tries: 0, room: roomFromAddress(),
  together: store.get("together", "1") === "1",
  shared: null, offset: 0, viewers: 0, stale: false,
  cid: Math.random().toString(36).slice(2, 12),
  browsing: true,                   // on a video of my own choosing; the group does not pull me off it
  inSync: false, solo: false, lastCatchUp: 0, quietUntil: 0, busyUntil: 0, pausedAt: 0,
};
function roomFromAddress() {
  return (new URLSearchParams(location.search).get("room") || "main").toLowerCase().replace(/[^a-z0-9-]/g, "").slice(0, 40) || "main";
}

const busy = (ms = 4000) => { net.busyUntil = Math.max(net.busyUntil, Date.now() + ms); };
const serverNow = () => Date.now() + net.offset;
export const linked = () => net.on && net.together;
export const sharedVideo = () => linked() && net.shared && net.shared.video ? findVideo(net.shared.video) : null;
export const sharedHere = () => !!(net.shared && S.version && net.shared.video === S.version.id);
export const fastOn = () => linked() && net.shared ? !!net.shared.fast : S.fast;
const engaged = () => S.view === "watch" || S.mini;

export function target() {
  const s = net.shared;
  if (!s) return 0;
  if (!s.playing) return s.pos;
  const f = findVideo(s.video);
  return advance(f && f.version.play, s.pos, (serverNow() - s.at) / 1000, s.rate || 1, s.fast);
}
/** Is the group playing something right now (anything, not only what is open here)? */
export function groupPlaying() {
  const f = sharedVideo();
  return !!f && net.shared.playing && target() < f.version.length - 1;
}
export const othersPlaying = () => sharedHere() && groupPlaying();
/** Where the group is, safe to seek to: never the very end, where a video finishes at once. */
export function groupPlace() {
  const f = net.shared && findVideo(net.shared.video);
  if (!f) return 0;
  return Math.max(0, groupPlaying() ? target() : Math.min(net.shared.pos, f.version.length - 30));
}

export const playerState = () => P.ready ? P.player.getPlayerState() : -1;
export const isPlaying = () => { const s = playerState(); return s === PLAYING || s === BUFFERING; };
export function nowTime() {
  const t = P.ready && loaded === S.version.id ? P.player.getCurrentTime() || 0 : 0;
  return t > 0 ? t : playerState() === CUED || !P.ready ? wantAt ?? startPoint(S.version) : 0;
}

function send(o) {
  if (!net.on) return;
  try { net.ws.send(JSON.stringify({ ...o, cid: net.cid, v: PAGE })); } catch { /* closing */ }
}
/** Tell everyone "this video, this second". why: button | jump | open | end | event */
function control(type, t, why) {
  if (!linked()) return;
  t = Math.max(0, t || 0);
  const s = net.shared || (net.shared = { spot: {}, seen: {}, rate: S.speed, fast: S.fast });
  Object.assign(s, { game: S.game.key, ver: S.version.key, video: S.version.id, playing: type === "play", pos: t, at: serverNow() });
  net.browsing = false;
  net.solo = false;
  send({ type, why, game: s.game, ver: s.ver, video: s.video, t });
}

// ---------------------------------------------------------------- progress
export function remember() {
  if (!P.ready || loaded !== S.version.id) return;
  const t = P.player.getCurrentTime();
  if (!(t > 0) || playerState() === CUED) return;
  store.set("pos." + S.version.id, t.toFixed(1));
  store.set("last." + S.version.id, Date.now());
  if (t > seenPos(S.version)) store.set("seen." + S.version.id, t.toFixed(1));
  send({ type: "tick", video: S.version.id, t: Math.round(t * 10) / 10 });
}
function takeProgress(s) {
  const mine = isPlaying() ? S.version.id : "";
  for (const [id, t] of Object.entries(s.spot || {})) if (id !== mine && findVideo(id)) store.set("pos." + id, t);
  for (const [id, t] of Object.entries(s.seen || {})) {
    if (id.startsWith("show-") || t > store.num("seen." + id)) store.set("seen." + id, t);
  }
}
export function markShow(id, on) {
  store.set("seen." + id, on ? 1 : 0);
  send({ type: "tick", video: id, t: on ? 1 : 0 });
}

// ---------------------------------------------------------------- driving the player
function load(t, play) {
  busy();
  loaded = S.version.id;
  wantAt = play ? null : t;
  const at = { videoId: S.version.id, startSeconds: t };
  if (play) P.player.loadVideoById(at); else P.player.cueVideoById(at);
}
/** Go to a time and play or pause there, whatever the player is doing now. */
function goTo(t, play) {
  const st = playerState();
  if (loaded !== S.version.id || st === CUED || st === -1) { load(t, play); return; }
  busy();
  if (Math.abs((P.player.getCurrentTime() || 0) - t) > 1.5) P.player.seekTo(t, true);
  if (play) P.player.playVideo(); else if (st !== PAUSED) P.player.pauseVideo();
}
function catchUp() {
  if (Date.now() - net.lastCatchUp < 6000) return;
  net.lastCatchUp = Date.now();
  busy();
  P.player.seekTo(groupPlace(), true);
}

/** Bring this viewer to where the group is. Someone looking around is left alone unless force. */
export function applyShared(force) {
  const found = sharedVideo();
  if (!found || !P.ready) return hooks.status();
  if (!force && (!engaged() || net.solo || (found.version !== S.version && net.browsing))) return hooks.status();
  net.browsing = false;
  net.solo = false;
  net.quietUntil = Date.now() + 3000;
  if (net.shared.rate) S.speed = net.shared.rate;
  if (found.version !== S.version) {
    remember();
    Object.assign(S, found);
    net.inSync = false;
    hooks.opened();
  }
  const playing = groupPlaying(), t = groupPlace();
  if (playing && isPlaying() && loaded === S.version.id) { if (Math.abs(P.player.getCurrentTime() - t) > 2) { busy(); P.player.seekTo(t, true); } }
  else goTo(t, playing);
  setTimeout(hooks.status, 2500);     // still not playing by then: the browser blocked it, so offer Join
  hooks.status();
  hooks.tick();
}

function onPlaying() {
  net.pausedAt = 0;
  net.solo = false;
  wantAt = null;
  if (linked()) {
    const t = P.player.getCurrentTime() || 0;
    if (othersPlaying()) { if (Math.abs(t - target()) > 2) catchUp(); }
    else if (sharedHere()) {
      if (Date.now() < net.quietUntil && Date.now() > net.busyUntil) { busy(1500); P.player.pauseVideo(); return; }
      // Play pressed inside YouTube's own player while the group was paused: carry on from the group's place.
      const at = groupPlace();
      if (Math.abs(t - at) > 2) { busy(); P.player.seekTo(at, true); }
      control("play", at, "event");
    } else if (!sharedVideo()) control("play", t, "button");       // nothing shared yet: this starts it
  }
  net.inSync = true;
}
function onEnded() {
  net.inSync = false;
  const v = S.version;
  if ((P.player.getCurrentTime() || 0) < v.length - 30) { if (othersPlaying()) catchUp(); return; }   // stopped early by itself
  store.set("seen." + v.id, v.length);
  store.set("pos." + v.id, v.length);
  send({ type: "tick", video: v.id, t: v.length });
  if (othersPlaying() || (linked() && sharedHere() && net.shared.playing)) control("pause", v.length, "end");
  hooks.progress();
}

/** YouTube is only loaded once somebody opens a video. */
export function ensurePlayer() {
  if (P.asked) return;
  P.asked = true;
  const slow = setTimeout(() => { if (!P.ready) hooks.playerError("The player is taking a long time to load."); }, 12000);
  window.onYouTubeIframeAPIReady = () => {
    const first = S.version.id;
    P.player = new YT.Player("player", {
      videoId: first,
      playerVars: { start: Math.floor(wantAt ?? startPoint(S.version)), rel: 0, playsinline: 1, origin: location.origin },
      events: {
        onReady() {
          clearTimeout(slow);
          P.ready = true;
          loaded = first;
          hooks.playerError("");
          const play = wantPlay, at = wantAt;
          wantPlay = false;
          if (sharedHere() && at === null) applyShared(true);
          else if (loaded !== S.version.id) load(at ?? startPoint(S.version), false);
          if (play) pressPlay();
          hooks.tick();
        },
        onStateChange(e) {
          if (e.data === PLAYING) { hooks.playerError(""); onPlaying(); }
          if (e.data === PAUSED) net.pausedAt = Date.now();
          if (e.data === PAUSED || e.data === ENDED) remember();
          if (e.data === ENDED) onEnded();
          hooks.status();
          hooks.tick();
        },
        onError() { hooks.playerError("YouTube would not play this video here."); },
      },
    });
  };
  const script = document.createElement("script");
  script.src = "https://www.youtube.com/iframe_api";
  script.onerror = () => { clearTimeout(slow); P.asked = false; script.remove(); hooks.playerError("YouTube could not be reached. Check the connection, then reload."); };
  document.head.append(script);
}

// ---------------------------------------------------------------- what the page's controls do
/** Show a video. Moves nobody else. play: start it (unless the others are busy with something else). */
export function open(hit, { play = false, at = null } = {}) {
  const same = S.version === hit.version && P.ready && loaded === hit.version.id;
  if (!same) remember();
  Object.assign(S, { saga: hit.saga, game: hit.game, version: hit.version });
  store.set("saga", hit.saga.key);
  store.set("game." + hit.saga.key, hit.game.key);
  store.set("ver." + hit.saga.key + "." + hit.game.key, hit.version.key);
  ensurePlayer();
  const elsewhere = groupPlaying() && net.viewers > 1 && !sharedHere();
  play = play && !elsewhere;
  if (!same) {
    net.inSync = false;
    net.browsing = !sharedHere();
    wantAt = at;
    if (P.ready && !(sharedHere() && at === null)) load(at ?? startPoint(S.version), false);
  }
  if (!P.ready) wantPlay = play;
  else {
    if (!same && sharedHere() && at === null) applyShared(true);
    if (same && at !== null) jump(at);
    else if (play) pressPlay();
  }
  hooks.status();
}
function pressPlay() { if (!isPlaying()) toggle(); }

export function toggle() {
  if (!P.ready) { wantPlay = true; return; }
  const t = nowTime();
  if (isPlaying()) {
    const where = othersPlaying() && Math.abs(t - target()) > 3 ? groupPlace() : t;
    P.player.pauseVideo();
    net.inSync = false;
    if (!sharedVideo() || sharedHere()) control("pause", where, "button");
  } else if (othersPlaying()) applyShared(true);
  else {
    // Play here plays it for everyone. On the group's own video, carry on from the group's place.
    const from = wantAt ?? (linked() && sharedHere() ? groupPlace() : t >= S.version.length - 5 ? 0 : t);
    goTo(from, true);
    control("play", from, "button");
  }
  hooks.status();
}
export function jump(t, play) {
  if (!P.ready) return;
  t = Math.max(0, Math.min(S.version.length - 1, t));
  const go = play || playerState() !== PAUSED;
  goTo(t, go);
  control(go ? "play" : "pause", t, "jump");
  hooks.status();
  setTimeout(hooks.tick, 150);
}
export const skip = (by) => jump(nowTime() + by);
export function stepChapter(by) {
  const v = S.version, t = nowTime(), i = chapterAt(v, t);
  if (by > 0) { if (v.chapters[i + 1]) jump(v.chapters[i + 1][0]); }
  else jump(v.chapters[t - v.chapters[i][0] > 5 || i === 0 ? i : i - 1][0]);
}
export function playForEveryone() { control("play", nowTime(), "button"); hooks.status(); }
export function openNext() {
  const g = after(S.saga, S.game);
  if (!g) return null;
  const hit = { saga: S.saga, game: g, version: g.versions.find((v) => v.key === store.get("ver." + S.saga.key + "." + g.key, "")) || g.versions[0] };
  open(hit);
  const t = startPoint(hit.version);
  if (P.ready) { goTo(t, true); control("play", t, "open"); }
  return hit;
}
export function setSpeed(rate) {
  if (linked() && net.shared) { net.shared.pos = target(); net.shared.at = serverNow(); net.shared.rate = rate; send({ type: "rate", rate }); }
  S.speed = rate;
  store.set("speed", rate);
  hooks.tick();
}
export function setFast(on) {
  S.fast = on;
  store.set("fast", on ? "1" : "0");
  if (linked()) {
    if (net.shared) { net.shared.pos = target(); net.shared.at = serverNow(); net.shared.fast = on; }
    send({ type: "fast", on });
  }
  hooks.tick();
}
export function setTogether(on) {
  net.together = on;
  store.set("together", on ? "1" : "0");
  if (on) send({ type: "hello" });
  hooks.party();
  hooks.status();
  hooks.tick();
}
/** Stop here without stopping anyone else (closing the corner player, leaving the page). */
export function stopHere() {
  if (P.ready && isPlaying()) P.player.pauseVideo();
  net.inSync = false;
  net.solo = true;
  S.mini = false;
  hooks.layout();
}

// ---------------------------------------------------------------- the room
export function connect() {
  let ws;
  try { ws = new WebSocket((location.protocol === "https:" ? "wss://" : "ws://") + location.host + "/ws?room=" + encodeURIComponent(net.room)); } catch { return; }
  net.ws = ws;
  ws.onopen = () => { net.on = net.everOn = true; net.tries = 0; hooks.party(); };
  ws.onmessage = (ev) => {
    let m;
    try { m = JSON.parse(ev.data); } catch { return; }
    if (typeof m.viewers === "number") net.viewers = m.viewers;
    if (m.page > PAGE) net.stale = true;
    if (m.type === "state" && m.state) {
      net.offset = m.now - Date.now();
      net.shared = m.state;
      takeProgress(m.state);
      if (m.from !== net.cid) applyShared();
      hooks.progress();
    } else if (m.type === "progress") {
      takeProgress(m);
      if (net.shared) Object.assign(net.shared, { spot: m.spot, seen: m.seen });
      hooks.progress();
    }
    hooks.party();
    hooks.status();
  };
  ws.onclose = () => {
    net.on = false;
    hooks.party();
    hooks.status();
    // The local launcher has no room: give up after two tries there, never on the shared site.
    if (net.everOn || net.tries < 2) setTimeout(connect, Math.min(30000, 2000 * ++net.tries));
  };
  ws.onerror = () => { try { ws.close(); } catch { /* already closed */ } };
}

export function start() {
  connect();
  setInterval(() => {
    if (P.ready && engaged()) {
      const want = fastOn() && inPlay(S.version.play, nowTime()) ? Math.max(S.speed, FAST) : S.speed;
      try { if (Math.abs(P.player.getPlaybackRate() - want) > 0.01) { busy(3000); P.player.setPlaybackRate(want); } } catch { /* not started */ }
    }
    hooks.tick();
  }, 500);
  setInterval(() => { if (playerState() === PLAYING) remember(); }, 3000);
  setInterval(() => {
    if (!P.ready || !linked() || !sharedHere() || !engaged() || net.solo) return;
    const st = playerState(), t = P.player.getCurrentTime() || 0, now = Date.now();
    if (groupPlaying()) {
      if (st === PAUSED && net.inSync && net.pausedAt) {
        if (now <= net.busyUntil) {
          if (now - net.pausedAt > 2500) { busy(2000); P.player.playVideo(); }          // a stuck start, not a choice
        } else if (now - net.pausedAt > 1500) { net.inSync = false; control("pause", groupPlace(), "event"); }   // paused in YouTube's own player
      } else if (st === PLAYING && net.inSync && now > net.quietUntil && Math.abs(t - target()) > 3) catchUp();
    } else if (st === PAUSED && now > net.quietUntil && now > net.busyUntil && Math.abs(t - groupPlace()) > 1.5) {
      busy(2000);
      P.player.seekTo(groupPlace(), true);
    }
  }, 1000);
  addEventListener("pagehide", remember);
  document.addEventListener("visibilitychange", () => { if (document.hidden) remember(); });
  setInterval(() => { fetch("/ping").catch(() => {}); }, 30000);     // keeps the local launcher's little server alive
}
