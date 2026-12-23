import test from "node:test";
import assert from "node:assert/strict";
import { apply, freeze, fresh, place, roomName } from "../src/rules.js";

const A = "aaaaaaaaaaa", B = "bbbbbbbbbbb";
const videos = { [A]: { length: 6000, play: [[100, 200]] }, [B]: { length: 1000 } };
const shows = { "show-zoe-idolo": 1 };
const say = (s, m, now) => apply(s, m, now, videos, shows);
const watching = (pos = 2990) => {
  const s = fresh();
  say(s, { type: "play", why: "jump", v: 4, video: A, game: "g", ver: "v", t: pos }, 0);
  return s;
};

test("a player that restarts at 0 cannot send the group back to the start", () => {
  const s = watching();
  assert.equal(say(s, { type: "play", why: "event", v: 4, video: A, t: 0 }, 10000), "state");
  assert.equal(s.pos, 3000);
});

test("a page running old code cannot move the group", () => {
  const s = watching();
  say(s, { type: "play", why: "jump", video: A, t: 0 }, 10000);
  assert.equal(s.pos, 3000);
  assert.equal(say(s, { type: "play", video: B, t: 0 }, 10000), null);
  assert.equal(s.video, A);
});

test("a deliberate jump back works, and is limited to the video", () => {
  const s = watching();
  say(s, { type: "play", why: "jump", v: 4, video: A, t: 600 }, 1000);
  assert.equal(s.pos, 600);
  say(s, { type: "pause", why: "jump", v: 4, video: A, t: 99999 }, 1000);
  assert.equal(s.pos, 6000);
});

test("changing speed with fast gameplay on does not make the group jump", () => {
  const s = watching(100);
  say(s, { type: "fast", on: true, v: 4 }, 0);
  assert.equal(place(s, 30000, videos), 160);           // 30 s inside gameplay at 2x
  say(s, { type: "rate", rate: 1.5, v: 4 }, 30000);
  assert.equal(s.pos, 160);
  assert.equal(say(s, { type: "rate", rate: 16, v: 4 }, 30000), null);
});

test("unknown videos, shows and junk are not stored", () => {
  const s = fresh();
  for (const m of [null, 5, {}, { type: "tick", video: "zzzzzzzzzzz", t: 5 }, { type: "tick", video: "__proto__", t: 5 },
    { type: "play", v: 4, video: "constructor", t: 1 }, { type: "tick", video: A, t: -4 }, { type: "tick", video: A, t: "9" },
    { type: "tick", video: "show-made-up", t: 1 }]) assert.equal(say(s, m, 0), null);
  assert.deepEqual(s, fresh());
});

test("progress: the place follows the viewer, the furthest point only grows", () => {
  const s = fresh();
  assert.equal(say(s, { type: "tick", video: A, t: 500 }, 0), "tick");
  say(s, { type: "tick", video: A, t: 200 }, 0);
  assert.equal(s.spot[A], 200);
  assert.equal(s.seen[A], 500);
  assert.equal(say(s, { type: "tick", video: "show-zoe-idolo", t: 1 }, 0), "progress");
  assert.equal(s.seen["show-zoe-idolo"], 1);
});

test("an empty room stops its clock at the last real place", () => {
  const left = watching(1000);
  say(left, { type: "tick", video: A, t: 1058 }, 58000);
  freeze(left, 60000, videos, false);
  assert.deepEqual([left.playing, left.pos], [false, 1060]);

  const abandoned = watching(1000);
  say(abandoned, { type: "tick", video: A, t: 1058 }, 58000);
  freeze(abandoned, 3600000, videos, true);
  assert.equal(abandoned.pos, 1058);
  assert.equal(freeze(abandoned, 1, videos, true), false);
});

test("the shared clock stops at the end of the video", () => {
  assert.equal(place(watching(5990), 3600000, videos), 6000);
});

test("room names", () => {
  assert.equal(roomName(null), "main");
  assert.equal(roomName("Friday Night!"), "fridaynight");
  assert.equal(roomName("///"), "main");
});
