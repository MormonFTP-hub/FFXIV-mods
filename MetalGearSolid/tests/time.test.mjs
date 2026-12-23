import test from "node:test";
import assert from "node:assert/strict";
import { advance, clock, inPlay, rough, wallLeft } from "../site/js/time.js";

const play = [[10, 20], [40, 60]];

test("inPlay: start counts, end does not", () => {
  assert.deepEqual([0, 10, 19.9, 20, 39, 40, 60].map((t) => inPlay(play, t)), [false, true, true, false, false, true, false]);
  assert.equal(inPlay(undefined, 5), false);
});

test("advance: normal speed, and 2x only inside gameplay", () => {
  assert.equal(advance(play, 0, 30, 1, false), 30);
  assert.equal(advance(play, 0, 10, 1, true), 10);
  assert.equal(advance(play, 0, 15, 1, true), 20);     // 10 s of story, then 10 s of play in 5
  assert.equal(advance(play, 0, 20, 1, true), 25);
  assert.equal(advance(play, 50, 10, 1, true), 65);
  assert.equal(advance(play, 5, 0, 1, true), 5);
  assert.equal(advance(play, 5, -3, 1, true), 5);
});

test("advance and wallLeft agree with each other", () => {
  for (const rate of [1, 1.25, 1.5, 2]) for (const from of [0, 12, 33, 59, 80]) {
    const left = wallLeft(play, 100, from, rate, true);
    assert.ok(Math.abs(advance(play, from, left, rate, true) - 100) < 1e-6, `rate ${rate} from ${from}`);
  }
});

test("labels", () => {
  assert.equal(clock(3754), "1:02:34");
  assert.equal(rough(20), "under a minute");
  assert.equal(rough(3600), "1 h");
  assert.equal(rough(3754), "1 h 3 min");
});
