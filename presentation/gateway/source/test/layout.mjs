// Every slide as a picture, plus checks for text that is cut off, too small or overlapping:
// node layout.mjs <outdir> <width> <height> "still&nofilm&lang=sv&theme=dark" [slide,slide|all] [wait]
import { createRequire } from 'module'; import fs from 'fs';
const require = createRequire(new URL('../../../../tests/e2e/package.json', import.meta.url)); const { chromium } = require('@playwright/test');
const [, , dir, w, h, query = 'still&nofilm&lang=en&theme=light', ids = 'all', wait = '500'] = process.argv; fs.mkdirSync(dir, { recursive: true });
const b = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const url = new URL('../../fors-gateway.html', import.meta.url).href + '?' + query; const all = ids === 'all' ? null : ids.split(',');
const ctx = await b.newContext({ viewport: { width: +w, height: +h }, reducedMotion: 'no-preference', hasTouch: +w < 700, isMobile: false });
const net = []; ctx.on('request', r => { if (!/^(file|data|blob):/.test(r.url())) net.push(r.url()); });
const probe = await ctx.newPage(); await probe.goto(url); await probe.waitForTimeout(400); const list = (await probe.evaluate(() => deck.scenes.map(s => s.id))).filter(i => !all || all.includes(i)); await probe.close();
const N = Math.min(4, list.length), jobs = [...list]; const rep = [];
await Promise.all(Array.from({ length: N }, async () => {
  const p = await ctx.newPage(); p.on('console', m => { if (['error', 'warning'].includes(m.type()) && !/GPU stall|swiftshader|Automatic fallback/i.test(m.text())) rep.push('CONSOLE ' + m.text().slice(0, 300)); }); p.on('pageerror', e => rep.push('ERROR ' + e.message));
  await p.goto(url);
  while (jobs.length) {
    const id = jobs.shift(); await p.evaluate(i => deck.show(deck.scenes.findIndex(s => s.id === i)), id); await p.waitForTimeout(+wait); await p.screenshot({ path: `${dir}/${id}.png` });
    const r = await p.evaluate(() => {
      const s = document.querySelector('.scene.on'), out = [], vw = innerWidth, vh = innerHeight, bar = document.querySelector('#bar').getBoundingClientRect(); const scrolls = s.scrollHeight > s.clientHeight + 2;
      for (const e of s.querySelectorAll('[data-stone]')) { const q = e.getBoundingClientRect(); if (q.left < -1 || q.right > vw + 1) out.push(`${e.id || e.className} x ${Math.round(q.left)}..${Math.round(q.right)}`); if (!scrolls && innerWidth > 820 && innerWidth > innerHeight) { if (q.top < 0 || q.bottom > vh) out.push(`${e.id || e.className} y ${Math.round(q.top)}..${Math.round(q.bottom)}`); if (q.bottom > bar.top - 2 && q.right > bar.left && q.left < bar.right) out.push(`${e.id || e.className} under bar ${Math.round(q.bottom)} > ${Math.round(bar.top)}`); } }
      for (const e of s.querySelectorAll('*')) { if (e.scrollWidth > e.clientWidth + 2 && getComputedStyle(e).overflowX !== 'visible' && e.clientWidth && !e.closest('svg')) out.push(`cut x ${e.id || e.className || e.tagName} ${e.scrollWidth}>${e.clientWidth}`); }
      const small = new Set(); for (const e of s.querySelectorAll('*')) if ([...e.childNodes].some(n => n.nodeType === 3 && n.textContent.trim())) { const f = parseFloat(getComputedStyle(e).fontSize); if (f < 12.4) small.add(`${e.className || e.tagName}:${f.toFixed(1)}`); } if (small.size) out.push('small ' + [...small].join(' '));
      const st = [...s.querySelectorAll('[data-stone]')].map(e => [e, e.getBoundingClientRect()]).filter(x => x[1].width); for (let i = 0; i < st.length; i++) for (let j = i + 1; j < st.length; j++) { const [a, A] = st[i], [c, C] = st[j]; if (a.contains(c) || c.contains(a)) continue; if (A.left < C.right - 1 && C.left < A.right - 1 && A.top < C.bottom - 1 && C.top < A.bottom - 1) out.push(`overlap ${a.id || a.className} / ${c.id || c.className}`); }
      return { h: scrolls ? `scroll ${s.scrollHeight}/${s.clientHeight}` : '', out };
    }); if (r.out.length || (r.h && +w > 820)) rep.push(id + ' ' + r.h + ' ' + r.out.join(' | '));
  } await p.close();
}));
console.log(query, w + 'x' + h, rep.length ? '\n  ' + [...new Set(rep)].join('\n  ') : 'ok', net.length ? 'NETWORK ' + net.join() : ''); await b.close();
