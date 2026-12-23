// Lists the merc parties in the saved snapshot: fight | pay | data center | minutes since seen.
const gas = require('./gas');
const fs = require('fs');
const vm = require('vm');
const ctx = gas.load({fetch: () => { throw new Error('no fetch'); }, clock: {now: Date.now()}, console: {log() {}, warn() {}}});
ctx.__html = fs.readFileSync(__dirname + '/samples/listings_1204.html', 'utf8');
console.log(vm.runInContext(
    "parseListings(__html, DATA_CENTRES).filter(isMerc).map(l => [fightName_(l), maxPay(l), l.dc, l.seenAgo].join(' | ')).join('\\n')", ctx));
