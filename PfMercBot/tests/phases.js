const gas = require('./gas');
const fs = require('fs');
const ctx = gas.load({fetch: () => { throw new Error('no net'); }});
const html = fs.readFileSync(__dirname + '/samples/listings_1204.html', 'utf8');
const ls = ctx.parseListings(html, ['Aether','Crystal','Dynamis','Primal','Chaos','Light']).filter(ctx.isUltimate_);
for (const l of ls.sort((a,b)=>a.duty.localeCompare(b.duty))) { const p = ctx.ultPhase_(l); console.log(`${l.duty.slice(0,6)} ${String(p.rank).padEnd(4)} ${p.label.padEnd(46)} | ${l.description.slice(0,90)}`); }
