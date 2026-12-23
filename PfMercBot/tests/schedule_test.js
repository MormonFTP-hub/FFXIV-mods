// How the checks are triggered (plan_): the every-minute trigger while the budget has room, a booked
// one-off trigger (plus a backstop) while it paces the checks. node schedule_test.js
const gas = require('./gas');

let fails = 0;
const ok = (cond, what) => {
  console.log(`${cond ? 'PASS' : 'FAIL'} ${what}`);
  if (!cond) fails++;
};

const logs = [];
const clock = {now: Date.parse('2026-12-04T20:00:00Z')};
const ctx = gas.load({
  fetch: url => { throw new Error('no network in this test: ' + url); },  // a check that runs fails at its first fetch
  clock,
  console: {log: (...a) => logs.push(a.join(' ')), warn: (...a) => logs.push(a.join(' '))},
});
const T = ctx.triggers;
const sched = () => JSON.parse(ctx.props.sched || '{}');
const ev = (ms, uid) => {
  const d = new Date(ms);
  return {year: d.getUTCFullYear(), month: d.getUTCMonth() + 1, 'day-of-month': d.getUTCDate(), hour: d.getUTCHours(),
          minute: d.getUTCMinutes(), second: d.getUTCSeconds(), timezone: 'UTC', triggerUid: uid};
};
const fire = (uid, startupMs = 2000) => { const at = clock.now; clock.now += startupMs; ctx.poll(ev(at, uid)); };
const used = min => { ctx.props.budget = JSON.stringify({day: '2026-12-04', ms: min * 60000}); delete ctx.props.budgetSkipped; };
const describe = () => T.map(t => t.every ? `every ${t.every} min` : `once ${new Date(t.at).toISOString().slice(11, 19)}`).join(', ');

// As setup leaves it: the every-minute trigger, no plan yet.
T.push({fn: 'poll', id: 'setup', every: 1});

// 20:00 UTC: the line is 5 + 80 * 20/24 = 71.7 min. Used 30 min: lots to spare, every minute it is.
used(30);
fire('setup');
ok(sched().mode === 'minute' && T.length === 1 && T[0].every === 1, `room to spare: every minute (${describe()})`);
const minuteId = T[0].id;
fire(minuteId);
ok(T.length === 1 && T[0].id === minuteId, 'nothing changes while it stays every minute');

// Used 72 min: the budget opens again at 20:06 (+ this run). Book it, plus a 15-minute backstop.
used(72);
fire(minuteId);
let s = sched();
ok(s.mode === 'once' && T.length === 2, `paced: booked (${describe()})`);
ok(T.some(t => t.every === 15 && t.id === s.backstopId), 'backstop every 15 min');
const booked = T.find(t => t.at);
ok(booked && booked.id === s.onceId && booked.at === s.onceAt, 'booking saved');
ok(booked.at > Date.parse('2026-12-04T20:06:00Z') && booked.at < Date.parse('2026-12-04T20:08:00Z'),
   `booked for when the budget opens: ${new Date(booked.at).toISOString()}`);
ok(!T.some(t => t.every === 1), 'every-minute trigger gone');

// The backstop fires before the booking (budget closed): the booking stays, nothing else changes.
const before = describe();
const budgetBefore = ctx.props.budget;
fire(s.backstopId);
ok(describe() === before && sched().onceId === s.onceId, 'backstop leaves the booking alone');
ok(ctx.props.budget !== budgetBefore, 'the backstop run still counts');

// The booking fires 20 s late, a bit before the budget opens (the backstop's run moved it): it runs anyway,
// learns the lateness, and books the next one; the backstop stays.
clock.now = s.onceAt + 20000;
used(72);  // as if nothing ran since
logs.length = 0;
fire(s.onceId);
const s2 = sched();
ok(logs.some(l => l.includes('Check failed')), 'the booked check ran: ' + logs.join(' | '));
ok(s2.late === 20000, `lateness learned: ${s2.late} ms`);
ok(s2.onceId !== s.onceId && T.length === 2 && T.some(t => t.id === s2.onceId) && !T.some(t => t.id === s.onceId),
   `next one booked, the fired one deleted (${describe()})`);
ok(s2.backstopId === s.backstopId && T.some(t => t.id === s.backstopId), 'same backstop');
ok(s2.onceAt >= clock.now + 60000, 'never booked sooner than a minute out');

// A little room (under a minute's worth): stays booked, no flip-flopping to every minute for one quick run.
clock.now = Date.parse('2026-12-04T20:10:00Z');  // the line: 5 + 80 * 20.17/24 = 72.2 min
used(71.8);
fire(sched().onceId);
ok(sched().mode === 'once' && sched().onceAt >= clock.now + 60000, 'a little room keeps booking, a minute out');

// The countdown on the board says the booked time.
const n = ctx.nextCheck_({budget: ctx.props.budget}, 0, 'once');
ok(n.mode === 'once' && Math.abs(n.at - sched().onceAt) < 5000, 'nextCheck_ gives the booking time');

// Google fires the booking 6 s early, and the event's trigger id doesn't match: it still counts as booked.
{
  used(73.5);  // the line at 20:30 is 73.3 min: a little over, so it stays booked
  clock.now = Date.parse('2026-12-04T20:30:00Z');
  ctx.props.sched = JSON.stringify(Object.assign(sched(), {onceAt: clock.now + 6000}));
  logs.length = 0;
  const lateBefore = sched().late;
  fire('some-other-id', 1000);
  ok(logs.some(l => l.includes('Check failed')), 'early booked check ran');
  ok(sched().late < lateBefore, `early firing pulls the learned lateness down (${lateBefore} -> ${sched().late} ms)`);
  ok(logs.some(l => l.includes('Booked check fired by trigger some-other-id')), 'id mismatch logged');
}

// A booked check that fires far ahead of the budget (over 5 min) doesn't run.
used(85);
clock.now = sched().onceAt;
logs.length = 0;
fire(sched().onceId);
ok(!logs.some(l => l.includes('Check failed')), 'a booking far ahead of the budget is skipped');
ok(T.length === 2 && sched().onceAt > clock.now + 5 * 60000, `re-booked for later: ${new Date(sched().onceAt).toISOString()}`);

// A new UTC day: 5 min to spare, back to every minute.
clock.now = Date.parse('2026-12-05T00:01:00Z');
fire(sched().backstopId);
ok(sched().mode === 'minute' && T.length === 1 && T[0].every === 1, `new day: every minute again (${describe()})`);

// The trigger service failing: old triggers stay, it's logged, and it tries again next run.
const failing = gas.load({
  fetch: () => { throw new Error('no network'); },
  clock,
  console: {log: (...a) => logs.push(a.join(' ')), warn: (...a) => logs.push(a.join(' '))},
  triggerFails: true,
  triggers: [{fn: 'poll', id: 'm', every: 1}],
  props: {budget: JSON.stringify({day: '2026-12-05', ms: 30 * 60000})},
});
logs.length = 0;
failing.poll(ev(clock.now, 'm'));
ok(failing.triggers.length === 1 && failing.triggers[0].id === 'm', 'trigger service down: every-minute trigger kept');
ok(logs.some(l => l.includes("Couldn't set up the next check's trigger")), 'logged');
ok(!failing.props.sched, 'no plan saved, so the next run tries again');

// stop() while a check is running: that check doesn't book another.
const stopped = gas.load({
  fetch: () => { throw new Error('no network'); },
  clock,
  console: {log: () => {}, warn: () => {}},
  triggers: [],
  props: {budget: JSON.stringify({day: '2026-12-05', ms: 30 * 60000}), stopped: '1'},
});
stopped.poll(ev(clock.now, 'x'));
ok(stopped.triggers.length === 0, 'stopped: nothing booked');

// With BOOK_CHECKS off, a booked setup goes back to every minute.
const off = gas.load({
  fetch: () => { throw new Error('no network'); },
  clock,
  console: {log: () => {}, warn: () => {}},
  replace: [['const BOOK_CHECKS = true;', 'const BOOK_CHECKS = false;']],
  triggers: [{fn: 'poll', id: 'b', every: 15}, {fn: 'poll', id: 'o', at: clock.now + 300000}, {fn: 'other', id: 'z', every: 5}],
  props: {budget: JSON.stringify({day: '2026-12-05', ms: 30 * 60000}),
          sched: JSON.stringify({mode: 'once', onceId: 'o', onceAt: clock.now + 300000, backstopId: 'b'})},
});
off.poll(ev(clock.now, 'b'));
ok(off.triggers.filter(t => t.fn === 'poll').length === 1 && off.triggers.find(t => t.fn === 'poll').every === 1,
   'BOOK_CHECKS off: back to every minute');
ok(off.triggers.some(t => t.fn === 'other'), "other functions' triggers left alone");

console.log(fails ? `${fails} FAILED` : 'all passed');
process.exit(fails ? 1 : 0);
