// From the rendered stones (../film/run.sh stones): the pictures that lie over the live water, and the 3D icons with
// transparent corners. node icons.mjs [outdir]
import fs from 'fs'; import { createRequire } from 'module';
const here = import.meta.dirname + '/', out = process.argv[2] || here + '../../logo', { chromium } = createRequire(new URL('../../../../tests/e2e/package.json', import.meta.url))('@playwright/test');
const rd = f => fs.readFileSync(here + f, 'utf8'), marks = JSON.parse(rd('marks.json')), bytes = u => Buffer.from(u.split(',')[1], 'base64');
const stones = Object.fromEntries(['fors', 'kalla'].map(k => [k, 'data:image/png;base64,' + fs.readFileSync(`${here}../film/out/stones-${k}.png`).toString('base64')]));
const browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
// scales in halves, for clean edges
const scale = (page, src, sizes, type, quality) => page.evaluate(async ([src, sizes, type, quality]) => {
  const img = new Image(); img.src = src; await img.decode();
  return sizes.map(size => { let from = img, w = img.naturalWidth; do { const n = Math.max(size, w / 2), c = Object.assign(document.createElement('canvas'), { width: n, height: n }), g = c.getContext('2d'); g.imageSmoothingQuality = 'high'; g.drawImage(from, 0, 0, n, n); from = c; w = n; } while (w > size); return from.toDataURL(type, quality); });
}, [src, sizes, type, quality]);
await Promise.all(['fors', 'kalla'].map(async k => {
  const page = await browser.newPage({ viewport: { width: 1024, height: 1024 } });
  fs.writeFileSync(`${here}../assets/stones-${k}.webp`, bytes((await scale(page, stones[k], [1000], 'image/webp', .86))[0]));
  await page.setContent(`<!doctype html><style>html,body{margin:0;background:transparent;overflow:hidden}.live{position:absolute;left:0;top:0;width:1024px;height:1024px}.live canvas{position:absolute;inset:0;width:100%;height:100%;clip-path:url(#sq)}.live img{position:absolute;left:-4.6875%;top:-4.6875%;width:109.375%}</style>
<svg width="0" height="0" style="position:absolute"><clipPath id="sq" clipPathUnits="objectBoundingBox"><path transform="scale(.015625)" d="${marks.squircle}"/></clipPath></svg><div class="live" data-mark="${k}"></div>
<script>const ASSETS=${JSON.stringify({ fields: JSON.parse(rd('fields.json')), img: { ['stones-' + k]: stones[k] } })};${rd('../deck/mark.js')};window.mark=new LiveMark(document.querySelector('.live'))</script>`);
  await page.evaluate(async () => { await document.querySelector('.live img').decode(); for (let i = 0; i < 3; i++) { mark.t = 27.4; mark.draw(0); await new Promise(requestAnimationFrame); } });
  const full = 'data:image/png;base64,' + (await page.screenshot({ omitBackground: true })).toString('base64'), sizes = [1024, 512, 180]; fs.mkdirSync(`${out}/${k}`, { recursive: true });
  (await scale(page, full, sizes, 'image/png')).forEach((u, i) => fs.writeFileSync(`${out}/${k}/${k}-icon-${sizes[i]}.png`, bytes(u))); console.log(k, sizes.join(', '));
}));
await browser.close();
