// Draws the marks from marks.js and writes marks.json: npm install, then node export.mjs
import { createRequire } from 'module'; import fs from 'fs';
const require = createRequire(new URL('../../../../tests/e2e/package.json', import.meta.url)), { chromium } = require('@playwright/test');
const b = await chromium.launch(), p = await b.newPage(); p.on('pageerror', e => console.log(e.message));
await p.goto('file://' + import.meta.dirname + '/export.html'); const r = await p.evaluate(() => window.RESULT); await b.close();
fs.writeFileSync(import.meta.dirname + '/marks.json', JSON.stringify(r));
for (const k of ['fors', 'kalla', 'forsSmall', 'kallaSmall']) console.log(k, r[k].d.length, 'stones', r[k].nodes, 'nodes', r[k].d.join('').length, 'chars', r[k].polys.map(p => p.length).join('/'));
console.log('river', r.riverF.map(p => p.length), r.riverK.map(p => p.length));
