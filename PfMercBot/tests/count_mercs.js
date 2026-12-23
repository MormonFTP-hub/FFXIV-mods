const gas = require('./gas');
const fs = require('fs');
const ctx = gas.load({fetch: () => { throw new Error('no net'); }});
const html = fs.readFileSync(__dirname + '/samples/listings_1204.html', 'utf8');
const ls = ctx.parseListings(html, ['Aether','Crystal','Dynamis','Primal','Chaos','Light']);
for (const l of ls.filter(ctx.isMerc)) console.log(`${l.dc} | ${l.duty.slice(0,30)} | ${ctx.maxPay(l)} | ${l.seenAgo}m | ${l.description.slice(0,80)}`);
