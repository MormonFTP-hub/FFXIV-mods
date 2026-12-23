// Checks the built catalogue: run tools/build_data.js first (publish.ps1 does).
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { SHOWS, VIDEOS } from "../src/videos.gen.js";

const window = {};
new Function("window", readFileSync(new URL("../site/data.js", import.meta.url), "utf8"))(window);
const sagas = window.SAGAS;
const versions = sagas.flatMap((s) => s.entries.flatMap((e) => e.versions.map((v) => ({ where: `${s.key}/${e.key}/${v.key}`, ...v }))));

test("the page and the room know the same videos", () => {
  assert.deepEqual(versions.map((v) => v.id).sort(), Object.keys(VIDEOS).sort());
  for (const v of versions) assert.deepEqual(VIDEOS[v.id].play || null, v.play || null, v.where);
  const cards = sagas.flatMap((s) => s.entries.filter((e) => e.show).map((e) => `show-${s.key}-${e.key}`));
  assert.deepEqual(cards.sort(), Object.keys(SHOWS).sort());
});

test("addresses are unique", () => {
  assert.equal(new Set(sagas.map((s) => s.key)).size, sagas.length);
  for (const s of sagas) assert.equal(new Set(s.entries.map((e) => e.key)).size, s.entries.length, s.key);
  assert.equal(new Set(versions.map((v) => v.id)).size, versions.length);
});

test("every video has chapters in order, inside the video", () => {
  for (const v of versions) {
    assert.ok(v.chapters.length >= 3 && v.chapters[0][0] === 0, v.where);
    v.chapters.forEach(([t, name], i) => {
      assert.ok(name && name.trim(), `${v.where} chapter ${i + 1} has no name`);
      assert.ok(t < v.length && (i === 0 || t > v.chapters[i - 1][0]), `${v.where} chapter ${i + 1}`);
    });
  }
});

test("gameplay stretches are sorted, separate and inside the video", () => {
  for (const v of versions) (v.play || []).forEach(([a, b], i) => {
    assert.ok(b > a && a >= 0 && b <= v.length && (i === 0 || a >= v.play[i - 1][1]), `${v.where} stretch ${i + 1}`);
  });
});

test("every entry has something to show", () => {
  for (const s of sagas) for (const e of s.entries) {
    assert.ok(e.title && e.blurb && e.year, `${s.key}/${e.key}`);
    if (e.show) assert.ok(e.links.length && e.links.every((l) => /^https:\/\//.test(l.url)), `${s.key}/${e.key} links`);
    else assert.ok(e.versions.length, `${s.key}/${e.key} has no video`);
  }
});
