// Builds site/data.js (window.SAGAS) from:
//   mgs.js       the Metal Gear list, with hand-written chapter names
//   catalog.js   the other series
//   videos.json  per video: length, the chapter marks YouTube shows for it, and its gameplay stretches
// Run:  node MetalGearSolid/tools/build_data.js
const fs = require('fs');
const path = require('path');

const videos = JSON.parse(fs.readFileSync(path.join(__dirname, 'videos.json'), 'utf8'));
const mgs = require('./mgs.js');
const rest = require('./catalog.js');
const PART = 900;   // plain parts are 15 minutes long

function rough(s) {
  const m = Math.round(s / 60);
  if (m < 60) return m + ' min';
  const h = Math.floor(m / 60), r = m % 60;
  return h + ' h' + (r ? ' ' + r + ' min' : '');
}

function plainParts(length, from, firstNumber) {
  const out = [];
  let n = firstNumber;
  for (let t = from; t < length - 120; t += PART) out.push([t, 'Part ' + n++]);
  return out;
}

function version(v, where) {
  const info = videos[v.id];
  if (!info || !info.length) throw new Error('no details for video ' + v.id + ' (' + where + ')');
  const out = { key: v.key, id: v.id, name: v.name, length: info.length, detail: v.detail || rough(info.length), note: v.note };
  if (v.chapters) {
    out.chapters = v.chapters;                    // written by hand: safe to show
    if (v.approx) out.approx = true;
  } else if (info.hand && info.hand.length >= 2) {
    out.chapters = info.hand;                     // written from the preview frames by tools/chapters.js: safe names
    out.approx = true;                            // ...placed by eye from frames, to about a minute
  } else {
    let ch = info.badChapters ? [] : (info.chapters || []).filter((c) => c[0] >= 0 && c[0] < info.length && c[1]);
    if (ch.length >= 3) {
      if (ch[0][0] > 0) ch.unshift([0, 'Start']);
      const last = ch[ch.length - 1][0];
      // Some uploads only have marks for the first stretch: carry on with plain parts after them.
      if (last < info.length * 0.6) ch = ch.concat(plainParts(info.length, last + PART, ch.length + 1));
      out.chapters = ch;
      out.spoilers = true;                        // the uploader's own names: hidden until asked for
    } else {
      out.chapters = plainParts(info.length, 0, 1);
      if (!out.chapters.length) out.chapters = [[0, 'Part 1']];
      out.parts = true;
    }
  }
  if (info.play && info.play.length) out.play = info.play;
  return out;
}

function entry(e, saga) {
  const out = { key: e.key, title: e.title, year: e.year, rank: e.rank, blurb: e.blurb };
  if (e.story) out.story = String(e.story);
  if (e.kind && e.kind !== 'main') out.kind = e.kind;
  if (e.show) { out.show = e.show; out.links = e.links || []; }
  out.versions = (e.versions || []).map((v) => version(v, saga + '/' + e.key));
  if (!out.show && !out.versions.length) throw new Error(saga + '/' + e.key + ' has neither a video nor a card');
  return out;
}

const sagas = [{
  key: 'mgs', name: 'Metal Gear', theme: 'mgs',
  about: 'The whole saga, 1987 to 2015. Release order is best for a first watch; story order starts in 1964.',
  entries: mgs.map((g) => entry({ key: g.key, title: g.title, year: g.year, story: g.story, rank: g.story, kind: g.kind, blurb: g.blurb, versions: g.versions }, 'mgs')),
}].concat(rest.map((s) => ({ key: s.key, name: s.name, theme: s.theme, about: s.about, entries: s.entries.map((e) => entry(e, s.key)) })));

const seen = {};
let count = 0, seconds = 0, withPlay = 0;
for (const s of sagas) for (const e of s.entries) for (const v of e.versions) {
  if (seen[v.id]) throw new Error('video ' + v.id + ' is used twice (' + seen[v.id] + ' and ' + s.key + '/' + e.key + ')');
  seen[v.id] = s.key + '/' + e.key;
  count++; seconds += v.length; if (v.play) withPlay++;
}
const text = '// Built by tools/build_data.js. Do not edit by hand.\nwindow.SAGAS = [\n' + sagas.map((s) => JSON.stringify(s)).join(',\n') + '\n];\n';
fs.writeFileSync(path.join(__dirname, '..', 'site', 'data.js'), text);
// The room on Cloudflare only accepts these ids, and needs the same gameplay stretches to keep time.
const known = {}, shows = {};
for (const s of sagas) for (const e of s.entries) {
  if (e.show) shows['show-' + s.key + '-' + e.key] = 1;
  for (const v of e.versions) known[v.id] = v.play ? { length: v.length, play: v.play } : { length: v.length };
}
fs.writeFileSync(path.join(__dirname, '..', 'src', 'videos.gen.js'),
  '// Built by tools/build_data.js. Do not edit by hand.\nexport const VIDEOS = ' + JSON.stringify(known) + ';\nexport const SHOWS = ' + JSON.stringify(shows) + ';\n');
console.log(sagas.length + ' series, ' + sagas.reduce((n, s) => n + s.entries.length, 0) + ' entries, ' + count + ' videos, ' +
  Math.round(seconds / 3600) + ' hours, ' + withPlay + ' with gameplay stretches, data.js ' + Math.round(text.length / 1024) + ' KB');
