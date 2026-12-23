// The daily runtime budget counts a run from when Google fired its trigger, and runs that couldn't get
// the lock count too. node budget_test.js
const gas = require('./gas');

let fails = 0;
const ok = (cond, what) => {
  console.log(`${cond ? 'PASS' : 'FAIL'} ${what}`);
  if (!cond) fails++;
};

const logs = [];
const clock = {now: Date.parse('2026-12-04T20:00:00Z')};
const ctx = gas.load({
  fetch: url => { throw new Error('unexpected fetch ' + url); },
  clock,
  console: {log: (...a) => logs.push(a.join(' ')), warn: (...a) => logs.push(a.join(' '))},
});
const ev = (iso, tz = 'UTC') => {
  const d = new Date(iso);
  return {year: d.getUTCFullYear(), month: d.getUTCMonth() + 1, 'day-of-month': d.getUTCDate(), hour: d.getUTCHours(),
          minute: d.getUTCMinutes(), second: d.getUTCSeconds(), timezone: tz, triggerUid: '1'};
};
const ms = key => (JSON.parse(ctx.props[key] || '{"ms":0}')).ms;

ok(ctx.triggeredAt_(ev('2026-12-04T19:59:13Z')) === Date.parse('2026-12-04T19:59:13Z'), 'trigger time read from the event (UTC)');
ok(ctx.triggeredAt_(undefined) === clock.now, 'no event: now');
ok(ctx.triggeredAt_(ev('2026-12-04T19:59:13Z', 'America/Chicago')) === clock.now, 'not UTC: now');
ok(ctx.triggeredAt_(ev('2026-12-04T20:05:00Z')) === clock.now, 'in the future: now');
ok(ctx.triggeredAt_(ev('2026-12-04T19:40:00Z')) === clock.now, 'too long ago: now');

// The previous check still holds the lock: this run's time goes to budgetSkipped.
ctx.LockService = {getScriptLock: () => ({tryLock: () => false, releaseLock: () => {}})};
ctx.poll(ev('2026-12-04T19:59:30Z'));
ok(ms('budgetSkipped') === 30000, `skipped run counted from the trigger time (${ms('budgetSkipped')} ms)`);
ok(!ctx.props.budget, 'the main budget is left to the running check');

// Google's lock service throws: counted too, and logged.
ctx.LockService = {getScriptLock: () => ({tryLock: () => { throw new Error('server error'); }, releaseLock: () => {}})};
ctx.poll(ev('2026-12-04T19:59:50Z'));
ok(ms('budgetSkipped') === 40000, `lock hiccup counted (${ms('budgetSkipped')} ms)`);
ok(logs.some(l => l.includes("lock service had a hiccup")), 'lock hiccup logged');

// Skipped time pushes the next allowed check later.
const without = ctx.budgetOpensAt_({budget: JSON.stringify({day: '2026-12-04', ms: 40 * 60000})}, 0);
const withSkipped = ctx.budgetOpensAt_({budget: JSON.stringify({day: '2026-12-04', ms: 40 * 60000}), budgetSkipped: ctx.props.budgetSkipped}, 0);
ok(withSkipped > without, 'budgetSkipped counts in budgetOpensAt_');
ok(ctx.budgetOpensAt_({budgetSkipped: JSON.stringify({day: '2026-12-03', ms: 60 * 60000})}, 0) === Date.parse('2026-12-04T00:00:00Z'),
   "yesterday's skipped time doesn't count today");

// Lock OK, budget used up: no fetches, and the run's time counts from the trigger, with a slow-run log line.
ctx.LockService = {getScriptLock: () => ({tryLock: () => true, releaseLock: () => {}})};
ctx.props.budget = JSON.stringify({day: '2026-12-04', ms: 90 * 60000});
logs.length = 0;
ctx.poll(ev('2026-12-04T19:59:40Z'));
ok(ms('budget') === 90 * 60000 + 20000, `run counted from the trigger time (${ms('budget') - 90 * 60000} ms)`);
ok(logs.some(l => /^Slow check, 20\.0 s: Google starting the run 20\.0 · lock 0\.0/.test(l)), 'slow run logged: ' + logs.join(' | '));

// A quick run logs nothing.
logs.length = 0;
ctx.poll(ev("2026-12-04T20:00:00Z"));
ok(!logs.length, 'quick run: no log');

console.log(fails ? `${fails} failed` : 'all passed');
process.exit(fails ? 1 : 0);
