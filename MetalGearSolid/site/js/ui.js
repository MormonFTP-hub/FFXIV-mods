// Everything you see: Browse, Series and Watch, the control dock, search and the dialogs.
import {
  FAST, KIND, S, SAGAS, chapterAt, chapterName, chosenVersion, clock, finished, findVideo, following, hooks, inPlay, isDone,
  namesHidden, nextUp, orderMatters, ordered, playable, rough, sagaProgress, savedPos, seenPos, showId, startPoint, store, unfinished, wallLeft,
} from "./core.js";
import { art } from "./art.js";
import * as sync from "./sync.js";

const { net, P } = sync;
const $ = (id) => document.getElementById(id);

/** h("button.big", { onclick }, "text", child): text is always text, never markup. */
function h(spec, props, ...kids) {
  const [tag, ...classes] = spec.split(".");
  const el = document.createElement(tag || "div");
  if (classes.length) el.className = classes.join(" ");
  for (const [k, v] of Object.entries(props || {})) {
    if (v === null || v === undefined || v === false) continue;
    if (k.startsWith("on")) el.addEventListener(k.slice(2), v);
    else if (k === "style") for (const [p, x] of Object.entries(v)) el.style.setProperty(p, x);
    else el.setAttribute(k, v === true ? "" : v);
  }
  el.append(...kids.flat().filter((k) => k !== null && k !== undefined && k !== false && k !== ""));
  return el;
}
function picture(theme, entry) { const box = h("span.pic"); box.innerHTML = art(theme, entry); return box; }
const ICONS = {
  play: "M8 5.2v13.6L19 12z", pause: "M7 5h3.6v14H7zM13.4 5H17v14h-3.6z", next: "M6 6l8 6-8 6zM15.5 6H18v12h-2.5z", prev: "M18 6l-8 6 8 6zM6 6h2.5v12H6z",
  search: "M10.5 4a6.5 6.5 0 1 0 4 11.6l4.7 4.7 1.5-1.5-4.7-4.7A6.5 6.5 0 0 0 10.5 4zm0 2.2a4.3 4.3 0 1 1 0 8.6 4.3 4.3 0 0 1 0-8.6z",
  people: "M9 5a3.4 3.4 0 1 1 0 6.8A3.4 3.4 0 0 1 9 5zm-6.5 13.5c0-3.3 2.9-5 6.5-5s6.5 1.7 6.5 5V20h-13zM16 6.2a2.8 2.8 0 1 1 0 5.6zM17.3 13.6c2.6.3 4.4 1.9 4.4 4.6V20h-4.2v-1.6c0-1.900-.7-3.500-1.900-4.600z",
  full: "M4 4h6v2.200H6.200V10H4zM14 4h6v6h-2.200V6.200H14zM4 14h2.200v3.800H10V20H4zM17.800 14H20v6h-6v-2.200h3.800z",
  help: "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zm-1.200 13.200h2.300v2.200h-2.300zm1.200-10c2.200 0 3.700 1.300 3.700 3.200 0 1.500-.8 2.300-1.700 3-.8.6-1 .9-1 1.700v.5h-2.100v-.7c0-1.500.6-2.200 1.600-3 .7-.5 1.100-.8 1.100-1.500 0-.8-.6-1.300-1.600-1.300s-1.700.6-1.800 1.700H8c.1-2.200 1.700-3.600 4-3.600z",
  close: "M6.500 5L12 10.500 17.500 5 19 6.500 13.500 12l5.500 5.500-1.500 1.500-5.500-5.500L6.500 19 5 17.500l5.500-5.500L5 6.500z",
  check: "M9.600 17.600L4 12l1.700-1.700 3.900 3.900 8.700-8.700L20 7.200z", back: "M14.800 5.200L8 12l6.800 6.800 1.600-1.600L11.200 12l5.200-5.200z",
  wide: "M3 6h18v12H3zm2 2v8h14V8z", out: "M13 4h7v7h-2.200V7.800l-7.300 7.300-1.600-1.600 7.300-7.300H13zM5 6h5v2.200H6.200v9.600h9.600V14H18v6H4V6z",
};
function icon(name) {
  const box = h("span.icon", { "aria-hidden": "true" });
  box.innerHTML = `<svg viewBox="0 0 24 24" focusable="false"><path d="${ICONS[name]}"/></svg>`;
  return box;
}

const link = (saga, game, version, at) => "#/" + [saga.key, game && game.key, version && version.key].filter(Boolean).join("/") + (at ? "@" + Math.floor(at) : "");
const hitOf = (saga, game) => ({ saga, game, version: chosenVersion(saga, game) });
const percent = (v) => Math.round(seenPos(v) / v.length * 100);
const bar = (share, label) => h("span.bar", { role: "img", "aria-label": label || Math.round(share * 100) + "% watched" }, h("i", { style: { "--w": Math.min(100, share * 100) + "%" } }));
const facts = (...parts) => h("p.facts", null, parts.filter(Boolean).flatMap((p, i) => i ? [h("span.dot", { "aria-hidden": "true" }, "·"), p] : [p]));

let sayTimer;
export function say(text) {
  const el = $("toast");
  el.textContent = text;
  el.classList.add("show");
  clearTimeout(sayTimer);
  sayTimer = setTimeout(() => el.classList.remove("show"), 3200);
}

// ================================================================ routes
/** "#/jak/jak2/full@754" -> { saga, game, version, at } */
function parse() {
  const [route, at] = decodeURIComponent(location.hash.replace(/^#\/?/, "")).split("@");
  const [a, b, c] = route.split("/");
  const saga = SAGAS.find((s) => s.key === a);
  if (!saga) return {};
  const game = saga.entries.find((g) => g.key === b && playable(g));
  if (!game) return { saga };
  return { saga, game, version: game.versions.find((v) => v.key === c) || chosenVersion(saga, game), at: at ? Math.max(0, parseInt(at, 10) || 0) : null };
}
let playNext = false;
function go(hash, play) {
  playNext = !!play;
  if (location.hash === hash) route(); else location.hash = hash;
}
const pageTitle = ({ saga, game }) => [...new Set([game && game.title, saga && saga.name, "Story Watch"])].filter(Boolean).join(" · ");
let first = true;
export function route() {
  const r = parse(), before = S.view;
  S.view = r.version ? "watch" : r.saga ? "series" : "home";
  if (before === "watch" && S.view !== "watch") S.mini = sync.isPlaying();
  if (S.view === "watch") S.mini = false;
  if (before === "watch" && S.view !== "watch" && !S.mini) net.inSync = false;
  document.body.dataset.view = S.view;
  document.body.dataset.theme = r.saga ? r.saga.theme : "house";
  if (S.view === "watch") {
    S.fromLink = r.at;
    sync.open(r, { play: playNext, at: r.at });
    drawWatch();
    if (r.at !== null) history.replaceState(null, "", link(r.saga, r.game, r.version));
  } else if (S.view === "series") drawSeries(r.saga);
  else drawHome();
  playNext = false;
  document.title = pageTitle(r);
  layout();
  drawStatus();
  if (!first) { scrollTo(0, 0); document.querySelector("#" + S.view + " h1")?.focus({ preventScroll: true }); }
  first = false;
}
function layout() {
  document.body.classList.toggle("mini", S.mini && S.view !== "watch");
  if (S.version) $("miniTitle").textContent = S.game.title;
}
/** The group moved to another video while you follow it: show that one, without a new history step. */
function opened() {
  if (S.view === "watch") {
    history.replaceState(null, "", link(S.saga, S.game, S.version));
    document.body.dataset.theme = S.saga.theme;
    document.title = pageTitle(S);
    drawWatch();
  }
  layout();
  say("Now: " + S.game.title);
}

// ================================================================ Browse
let homeKey = "";
function feature() {
  const group = sync.sharedVideo();
  if (group && sync.groupPlaying() && net.viewers > 1) return { kind: "live", hit: group };
  const mine = unfinished()[0];
  if (mine) return { kind: "resume", hit: group && savedPos(group.version) > 30 && !finished(group.version) && !mine.at ? group : mine };
  return { kind: "new" };
}
function drawHome() {
  const f = feature(), shelf = unfinished().filter((u) => !f.hit || u.version !== f.hit.version).slice(0, 8);
  homeKey = f.kind + (f.hit ? f.hit.version.id : "") + shelf.map((u) => u.version.id);
  const hours = Math.round(SAGAS.flatMap((s) => s.entries).filter(playable).reduce((n, g) => n + g.versions[0].length, 0) / 3600);
  const theme = f.hit ? f.hit.saga.theme : "house";
  let words;
  if (f.kind === "new") {
    words = [h("h1", { tabindex: "-1" }, "The whole story. No controller."),
      h("p.lead", null, `${SAGAS.length} series and ${hours} hours of cutscenes, in order, with chapters that don’t give anything away. Watch alone or with friends.`),
      h("div.actions", null, h("a.btn.main", { href: link(SAGAS[0]) }, icon("play"), "Start with " + SAGAS[0].name), h("button.btn", { type: "button", onclick: openSearch }, icon("search"), "Find a game"))];
  } else {
    const { saga, game, version } = f.hit, t = f.kind === "live" ? sync.groupPlace() : startPoint(version);
    words = [
      f.kind === "live" ? h("p.live", null, h("i"), net.viewers - 1 === 1 ? "1 person is watching" : `${net.viewers - 1} people are watching`) : h("p.kicker", null, "Pick up where you left off"),
      h("h1", { tabindex: "-1" }, game.title),
      facts(saga.name === game.title ? null : saga.name, namesHidden(version) ? chapterName(version, chapterAt(version, t)) : version.chapters[chapterAt(version, t)][1], rough(version.length - t) + " left"),
      bar(t / version.length),
      h("div.actions", null,
        h("button.btn.main", { type: "button", onclick: () => go(link(saga, game, version), true) }, icon("play"), f.kind !== "live" ? "Continue" : S.mini && f.hit.version === S.version ? "Open" : "Join them"),
        h("a.btn", { href: link(saga) }, "All of " + saga.name))];
  }
  const hero = h("section.hero", { "data-theme": theme }, h("div.heroart", null, f.hit ? picture(theme, f.hit.game.key) : SAGAS.slice(0, 11).map((s) => picture(s.theme, ""))), h("div.wrap.herotext", null, words));
  $("home").replaceChildren(hero, h("div.wrap", null,
    shelf.length ? [h("h2", null, "Keep watching"), h("ul.shelf", null, shelf.map(({ saga, game, version }) => h("li", null,
      h("a.tile", { href: link(saga, game, version), "data-theme": saga.theme }, picture(saga.theme, game.key), bar(savedPos(version) / version.length), h("strong", null, game.title), h("span.sub", null, rough(version.length - savedPos(version)) + " left")))))] : null,
    h("h2", null, "All series"),
    h("ul.posters", null, SAGAS.map((s) => {
      const p = sagaProgress(s);
      return h("li", null, h("a.poster", { href: link(s), "data-theme": s.theme }, picture(s.theme, ""),
        h("span.postertext", null, h("strong", null, s.name), h("span", null, rough(p.all) + (p.share >= .01 ? " · " + Math.round(p.share * 100) + "% watched" : ""))), p.share >= .01 && bar(p.share)));
    }))));
}

// ================================================================ Series
function drawSeries(saga) {
  const p = sagaProgress(saga), up = nextUp(saga), upv = chosenVersion(saga, up), begun = savedPos(upv) > 30, list = ordered(saga), choice = orderMatters(saga);
  const orderButton = (key, label) => h("button", { type: "button", "aria-pressed": String(S.order === key), onclick: () => { S.order = key; store.set("order", key); drawSeries(saga); } }, label);
  $("series").replaceChildren(
    h("header.hero.small", null, h("div.heroart", null, picture(saga.theme, "")), h("div.wrap.herotext", null,
      h("h1", { tabindex: "-1" }, saga.name), h("p.lead", null, saga.about),
      facts(list.length === 1 ? "1 entry" : list.length + " entries", rough(p.all), p.share >= .01 && Math.round(p.share * 100) + "% watched"),
      h("div.actions", null, h("button.btn.main", { type: "button", onclick: () => go(link(saga, up, upv), true) }, icon("play"), (begun ? "Continue " : "Start ") + (up.title === saga.name ? "watching" : up.title))))),
    h("div.wrap", null,
      h("div.listhead", null, h("h2", null, "In order"), choice && h("div.segmented", { role: "group", "aria-label": "Order" }, orderButton("release", "As released"), orderButton("story", "As the story happens"))),
      choice && h("p.hint", null, S.order === "story" ? "Later games give away the surprises of earlier ones this way." : "Best for a first watch."),
      h("ol.entries", null, list.map((g, i) => entryRow(saga, g, i)))));
}
function entryRow(saga, g, i) {
  const done = isDone(saga, g), id = showId(saga, g);
  const head = (v) => [h("h3", null, v ? h("a", { href: link(saga, g, v) }, g.title) : g.title), facts(g.year, g.story && "Set in " + g.story, g.show ? g.show[0].toUpperCase() + g.show.slice(1) : null, KIND[g.kind], v && rough(v.length))];
  if (!playable(g)) {
    return h("li.entry" + (done ? ".done" : ""), null, h("span.num", null, i + 1), h("span.thumb", null, picture(saga.theme, g.key)),
      h("div.words", null, head(null), h("p", null, g.blurb), h("div.actions", null,
        g.links.map((l) => h("a.btn.slim", { href: l.url, target: "_blank", rel: "noopener" }, l.label, icon("out"))),
        h("button.btn.slim", { type: "button", "aria-pressed": String(done), onclick: () => { sync.markShow(id, !done); drawSeries(saga); say(done ? "Marked as not watched" : "Marked as watched"); } }, icon("check"), done ? "Watched" : "Mark as watched"))));
  }
  const v = chosenVersion(saga, g), pc = percent(v);
  return h("li.entry" + (done ? ".done" : ""), null, h("span.num", null, i + 1),
    h("a.thumb", { href: link(saga, g, v), tabindex: "-1", "aria-hidden": "true" }, picture(saga.theme, g.key), icon("play")),
    h("div.words", null, head(v), h("p", null, g.blurb), pc > 0 && h("div.watched", null, bar(seenPos(v) / v.length), h("span", null, done ? "Watched" : pc + "% watched")),
      h("div.actions", null, g.versions.map((x) => h("a.btn.slim", { href: link(saga, g, x), "aria-label": `Watch ${g.title}, ${x.name}` }, icon("play"), g.versions.length > 1 ? [x.name, h("small", null, rough(x.length))] : "Watch")))));
}

// ================================================================ Watch
let drawnChapter = -1, chapterButtons = [];
function drawWatch() {
  const { saga, game, version: v } = S;
  $("crumb").replaceChildren(h("a", { href: link(saga) }, icon("back"), saga.name));
  $("title").textContent = game.title;
  $("facts").replaceChildren(...facts("Released " + game.year, game.story && "Set in " + game.story, KIND[game.kind], rough(v.length)).childNodes);
  $("versions").replaceChildren(...(game.versions.length > 1 ? game.versions.map((x) => h("a", { href: link(saga, game, x), "aria-current": x === v ? "true" : null }, x.name, h("small", null, rough(x.length)))) : []));
  $("blurb").textContent = game.blurb;
  $("credit").textContent = v.note;
  $("youtube").href = "https://www.youtube.com/watch?v=" + v.id;

  $("marks").replaceChildren(
    ...(v.play || []).map(([a, b]) => h("i.fastpart", { style: { "--x": a / v.length * 100 + "%", "--w": (b - a) / v.length * 100 + "%" } })),
    ...v.chapters.slice(1).map(([t]) => h("i.mark", { style: { "--x": t / v.length * 100 + "%" } })));
  $("track").setAttribute("aria-valuemax", Math.floor(v.length));
  $("total").textContent = clock(v.length);

  $("names").hidden = !v.spoilers;
  $("names").textContent = S.names ? "Hide names" : "Show names";
  $("chapternote").textContent = v.spoilers ? (S.names ? "These names come from the uploader and may give things away." : "Names are hidden because the uploader’s give things away.")
    : v.approx ? "Vague on purpose. Marks can be up to a minute off." : "Vague on purpose, so they give nothing away.";
  chapterButtons = v.chapters.map(([t], i) => h("button", { type: "button", onclick: () => sync.jump(t, true) }, h("span.num", null, i + 1), h("span.name", null, chapterName(v, i)), h("time", null, clock(t))));
  $("chapterlist").replaceChildren(...chapterButtons.map((b) => h("li", null, b)));
  drawnChapter = -1;

  $("morelist").replaceChildren(...ordered(saga).map((g) => {
    const x = playable(g) && chosenVersion(saga, g);
    return h("li", null, h("a" + (isDone(saga, g) ? ".done" : ""), { href: x ? link(saga, g, x) : link(saga), "aria-current": g === game ? "true" : null },
      h("span.thumb", null, picture(saga.theme, g.key)), h("span.name", null, g.title, h("small", null, x ? rough(x.length) + (percent(x) ? " · " + percent(x) + "%" : "") : g.show))));
  }));
  const share = (v.play || []).reduce((n, [a, b]) => n + b - a, 0);
  $("fast").disabled = !share;
  $("fastnote").textContent = share
    ? `Fast gameplay plays about ${rough(share)} of this video at ${FAST}×, the most YouTube allows, and leaves the story alone. Found automatically, so a stretch can be missed.`
    : "Fast gameplay is off here: this video is story from start to finish, or its gameplay could not be told apart.";
  tick();
}
export function showPanel(which) {
  for (const name of ["chapters", "more"]) {
    $("tab-" + name).setAttribute("aria-selected", String(name === which));
    $("tab-" + name).tabIndex = name === which ? 0 : -1;
    $("panel-" + name).hidden = name !== which;
  }
}

const put = (id, text) => { const el = $(id); if (el.textContent !== text) el.textContent = text; };
/** Twice a second while a video is open. Only touches what changed. */
function tick() {
  if (!S.version || (S.view !== "watch" && !S.mini)) return;
  const v = S.version, t = Math.min(v.length, sync.nowTime()), playing = sync.isPlaying(), fast = sync.fastOn() && !!v.play;
  for (const id of ["play", "miniPlay"]) {
    const b = $(id);
    if (b.dataset.on !== String(playing)) { b.dataset.on = playing; b.replaceChildren(icon(playing ? "pause" : "play")); b.setAttribute("aria-label", playing ? "Pause" : "Play"); }
  }
  if (S.view !== "watch") return;
  const track = $("track"), i = chapterAt(v, t), name = chapterName(v, i);
  track.style.setProperty("--now", t / v.length * 100 + "%");
  track.style.setProperty("--seen", Math.max(t, seenPos(v)) / v.length * 100 + "%");
  put("now", clock(t));
  put("where", name);
  const rush = playing && fast && inPlay(v.play, t) && S.speed < FAST, left = v.length - t;
  put("left", rush ? `Gameplay, ${FAST}×` : left < 5 ? "Finished" : rough(wallLeft(v.play, v.length, t, S.speed, fast)) + " left");
  $("left").classList.toggle("rush", rush);
  if ($("speed").value !== String(S.speed)) $("speed").value = String(S.speed);
  $("fast").setAttribute("aria-checked", String(fast));
  if (i !== drawnChapter) {
    drawnChapter = i;
    track.setAttribute("aria-valuetext", `${clock(t)}, ${name}`);
    const seen = Math.max(seenPos(v), t);
    chapterButtons.forEach((b, k) => {
      if (k === i) b.setAttribute("aria-current", "true"); else b.removeAttribute("aria-current");
      b.classList.toggle("done", k !== i && seen >= (v.chapters[k + 1] ? v.chapters[k + 1][0] : v.length) - 2);
    });
    const box = $("chapterlist"), row = chapterButtons[i].parentElement, y = row.offsetTop - box.offsetTop;
    if (y < box.scrollTop || y + row.offsetHeight > box.scrollTop + box.clientHeight) box.scrollTop = Math.max(0, y - box.clientHeight / 3);
  }
  track.setAttribute("aria-valuenow", Math.floor(t));
}

// ---------------------------------------------------------------- the one message line
/** One message at a time, the most important first. */
function drawStatus() {
  let msg = null;
  const group = sync.sharedVideo(), v = S.version, live = sync.groupPlaying() && net.viewers > 1, watching = S.view === "watch" && !!v;
  if (net.stale) msg = ["Story Watch was updated. Reload so everyone stays in step.", ["Reload", () => location.reload()]];
  else if (group && live && S.view !== "home" && !(sync.sharedHere() && (sync.isPlaying() || !P.ready)))
    msg = [sync.sharedHere() ? "The others are watching right now." : `The others are watching ${group.game.title}.`, ["Join them", () => { net.solo = false; go(link(group.saga, group.game, group.version), true); if (sync.sharedHere()) sync.applyShared(true); }]];
  else if (watching && group && !sync.sharedHere() && sync.isPlaying() && net.viewers > 1) msg = ["Only you are watching this one.", ["Play it for everyone", sync.playForEveryone]];
  else if (watching && !sync.isPlaying()) {
    const next = following(S.saga, S.game), p = sync.nowTime();
    if (next && finished(v) && savedPos(v) >= v.length - 30) msg = ["Finished. Next up: " + next.title, ["Watch next", () => { const hit = sync.openNext(); if (hit) { history.pushState(null, "", link(hit.saga, hit.game, hit.version)); opened(); } }]];
    else if (P.ready && p > 60 && sync.playerState() === 5) msg = [S.fromLink !== null ? `This link starts at ${clock(p)}.` : `You stopped at ${clock(p)}.`, [S.fromLink !== null ? "Play" : "Continue", sync.toggle], ["Start over", () => sync.jump(0, true)]];
  }
  const el = $("status"), key = msg ? msg[0] + msg.slice(1).map((b) => b[0]) : "";
  if (el.dataset.key !== key) {
    el.dataset.key = key;
    el.replaceChildren(...(msg ? [h("span", null, msg[0]), ...msg.slice(1).map(([label, run], i) => h("button.btn.slim" + (i ? "" : ".main"), { type: "button", onclick: run }, label))] : []));
  }
  if (S.view === "home") {
    const f = feature();
    if (homeKey && !homeKey.startsWith(f.kind + (f.hit ? f.hit.version.id : "")) && !document.activeElement?.closest("#home")) drawHome();
  }
}
function drawParty() {
  const n = net.viewers, b = $("party");
  b.hidden = !net.everOn;
  b.classList.toggle("off", !net.on || !net.together);
  put("partytext", !net.on ? "Reconnecting" : !net.together ? "Watching solo" : n > 1 ? n + " together" : "Just you");
  put("roomcount", !net.on ? "Reconnecting to the room." : n > 1 ? `${n} people have this room open.` : "Nobody else has this room open yet.");
  put("roomname", net.room === "main" ? "This is the main room. Anyone with the site’s address is in it." : `This is the private room “${net.room}”. Only people with its link are in it.`);
  $("together").setAttribute("aria-checked", String(net.together));
}

// ================================================================ search
function matches(q) {
  const words = q.toLowerCase().split(/\s+/).filter(Boolean), out = [];
  if (!words.length) return SAGAS.map((s) => ({ title: s.name, sub: rough(sagaProgress(s).all), theme: s.theme, entry: "", href: link(s) }));
  const fits = (text) => words.every((w) => text.toLowerCase().includes(w));
  for (const s of SAGAS) if (fits(s.name)) out.push({ title: s.name, sub: "Series", theme: s.theme, entry: "", href: link(s) });
  for (const s of SAGAS) for (const g of s.entries) if (fits(g.title + " " + s.name + " " + g.year)) out.push({ title: g.title, sub: s.name + " · " + g.year, theme: s.theme, entry: g.key, href: playable(g) ? link(s, g, chosenVersion(s, g)) : link(s) });
  if (q.trim().length > 2) for (const s of SAGAS) for (const g of s.entries) for (const v of g.versions) if (!namesHidden(v)) v.chapters.forEach(([t, name]) => { if (fits(name)) out.push({ title: name, sub: `Chapter in ${g.title}${g.versions.length > 1 ? ", " + v.name.toLowerCase() : ""} · ${clock(t)}`, theme: s.theme, entry: g.key, href: link(s, g, v, t || 0) }); });
  return out.slice(0, 30);
}
function drawResults() {
  const list = matches($("query").value);
  $("results").replaceChildren(...list.map((r) => h("li", null, h("a", { href: r.href, onclick: () => $("search").close() }, h("span.thumb", null, picture(r.theme, r.entry)), h("span.name", null, r.title, h("small", null, r.sub))))));
  put("resultcount", list.length ? "" : "Nothing found. Try a game’s name or a year.");
}
export function openSearch() { $("query").value = ""; drawResults(); $("search").showModal(); $("query").focus(); }

// ================================================================ wiring
async function copy(text, said) {
  try { await navigator.clipboard.writeText(text); say(said); } catch { say("Your browser did not allow copying"); }
}
const base = () => location.origin + location.pathname + location.search;
function fullscreen() {
  if (document.fullscreenElement) document.exitFullscreen();
  else if ($("theatre").requestFullscreen) $("theatre").requestFullscreen().catch(() => say("Full screen is not available here"));
  else say("Use the full-screen button inside the video");
}
function wide() {
  const on = document.body.classList.toggle("wide");
  store.set("theater", on ? "1" : "0");
  $("wide").setAttribute("aria-pressed", String(on));
}

export function wire() {
  Object.assign(hooks, { tick, status: drawStatus, party: drawParty, opened, layout, say, progress() { if (S.view === "watch") drawnChapter = -1; },
    playerError(text) { $("problem").hidden = !text; if (text) $("problemtext").textContent = text; if (S.version) $("problemlink").href = `https://www.youtube.com/watch?v=${S.version.id}&t=${Math.floor(sync.nowTime())}s`; } });
  const on = (id, run) => $(id).addEventListener("click", run);
  on("play", sync.toggle); on("miniPlay", sync.toggle);
  on("back10", () => sync.skip(-10)); on("fwd10", () => sync.skip(10));
  on("prev", () => sync.stepChapter(-1)); on("next", () => sync.stepChapter(1));
  on("full", fullscreen); on("wide", wide);
  on("fast", () => { const x = !sync.fastOn(); sync.setFast(x); say(x ? `Gameplay now runs at ${FAST}×` : "Gameplay runs at normal speed"); });
  on("sharemoment", () => copy(base() + link(S.saga, S.game, S.version, sync.nowTime()), "Link to this moment copied"));
  on("names", () => { S.names = !S.names; store.set("names", S.names ? "1" : "0"); drawWatch(); });
  on("miniOpen", () => go(link(S.saga, S.game, S.version))); on("miniClose", sync.stopHere);
  on("searchopen", openSearch); on("helpopen", () => $("help").showModal()); on("party", () => $("room").showModal());
  on("together", () => { sync.setTogether(!net.together); say(net.together ? "Watching together" : "Watching on your own"); });
  on("copyroom", () => copy(base() + location.hash, "Room link copied"));
  on("newroom", () => {
    const name = Array.from(crypto.getRandomValues(new Uint8Array(6)), (b) => "abcdefghjkmnpqrstuvwxyz23456789"[b % 31]).join("");
    location.href = location.pathname + "?room=" + name + location.hash;
  });
  on("mainroom", () => { location.href = location.pathname + location.hash; });
  on("skip", (e) => { e.preventDefault(); $("main").focus(); });     // "#main" would look like a page address
  $("mainroom").hidden = net.room === "main";
  $("speed").addEventListener("change", (e) => sync.setSpeed(parseFloat(e.target.value)));
  $("query").addEventListener("input", drawResults);
  $("search").addEventListener("keydown", (e) => {
    const all = [...$("results").querySelectorAll("a")], i = all.indexOf(document.activeElement);
    if (e.key === "ArrowDown") { e.preventDefault(); all[Math.min(i + 1, all.length - 1)]?.focus(); }
    if (e.key === "ArrowUp") { e.preventDefault(); (i > 0 ? all[i - 1] : $("query")).focus(); }
    if (e.key === "Enter" && document.activeElement === $("query") && all[0]) { e.preventDefault(); all[0].click(); }
  });
  for (const d of document.querySelectorAll("dialog")) {
    d.addEventListener("click", (e) => { if (e.target === d) d.close(); });
    d.querySelector(".x").addEventListener("click", () => d.close());
  }
  for (const name of ["chapters", "more"]) {
    on("tab-" + name, () => showPanel(name));
    $("tab-" + name).addEventListener("keydown", (e) => { if (/^Arrow(Left|Right)$/.test(e.key)) { e.preventDefault(); e.stopPropagation(); const to = name === "chapters" ? "more" : "chapters"; showPanel(to); $("tab-" + to).focus(); } });
  }

  const track = $("track"), tip = $("tip");
  const timeAt = (e) => { const r = track.getBoundingClientRect(); return Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)) * S.version.length; };
  let dragging = false;
  const peek = (e) => {
    const t = timeAt(e), r = track.getBoundingClientRect();
    tip.replaceChildren(h("strong", null, chapterName(S.version, chapterAt(S.version, t))), clock(t) + (inPlay(S.version.play, t) ? " · gameplay" : ""));
    tip.hidden = false;
    const half = tip.offsetWidth / 2;
    tip.style.left = Math.min(r.width - half, Math.max(half, e.clientX - r.left)) + "px";
    if (dragging) track.style.setProperty("--now", t / S.version.length * 100 + "%");
  };
  track.addEventListener("pointermove", peek);
  track.addEventListener("pointerdown", (e) => { if (e.button) return; dragging = true; track.setPointerCapture(e.pointerId); peek(e); });
  track.addEventListener("pointerup", (e) => { if (!dragging) return; dragging = false; sync.jump(timeAt(e)); if (e.pointerType !== "mouse") tip.hidden = true; });
  track.addEventListener("pointercancel", () => { dragging = false; tip.hidden = true; });
  track.addEventListener("pointerleave", () => { if (!dragging) tip.hidden = true; });

  document.addEventListener("keydown", (e) => {
    if (e.ctrlKey || e.altKey || e.metaKey || document.querySelector("dialog[open]")) return;
    const el = e.target, k = e.key;
    if (el.matches("input, select, textarea")) return;
    if (k === "/") { e.preventDefault(); return openSearch(); }
    if (k === "?") return $("help").showModal();
    if (S.view !== "watch") return;
    if (k === " " && el.closest("button, a, [role=switch]")) return;            // Space belongs to the focused button
    const run = { " ": sync.toggle, k: sync.toggle, ArrowLeft: () => sync.skip(-10), j: () => sync.skip(-10), ArrowRight: () => sync.skip(10), l: () => sync.skip(10),
      "[": () => sync.stepChapter(-1), "]": () => sync.stepChapter(1), g: () => { if (!$("fast").disabled) $("fast").click(); }, f: fullscreen, t: wide }[k];
    if (run) { e.preventDefault(); run(); }
  });
  if (store.get("theater", "0") === "1") wide();
  addEventListener("hashchange", route);
  setInterval(drawStatus, 2000);
}
