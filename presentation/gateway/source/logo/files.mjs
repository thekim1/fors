// All SVG files of the logo from marks.json: node files.mjs [outdir]
import fs from 'fs'; import { createRequire } from 'module'; const require = createRequire(import.meta.url), ot = require('opentype.js'); const here = import.meta.dirname + '/', out = process.argv[2] || here + '../../logo', M = JSON.parse(fs.readFileSync(here + 'marks.json'));
const buf = fs.readFileSync(here + 'node_modules/@fontsource/geist/files/geist-latin-600-normal.woff'), font = ot.parse(buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength));
const R = d => d.replace(/-?\d*\.\d+/g, v => String(+(+v).toFixed(2))), save = (f, s) => { fs.mkdirSync(out + '/' + f.split('/')[0], { recursive: true }); fs.writeFileSync(out + '/' + f, s + '\n'); };
const WATER = { fors: ['#6F80FF', '#2A3BD0'], kalla: ['#35BDB2', '#0B6660'] }, NAME = { fors: 'Fors', kalla: 'Källa' }, INK = '#16161A';
for (const k of ['fors', 'kalla']) {
  const big = R(M[k].d.join('')), small = R(M[k + 'Small'].d.join('')), n = NAME[k], svg = (vb, body, w, h) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${vb}" width="${w}" height="${h}" role="img" aria-label="${n}">${body}</svg>`;
  save(`${k}/${k}-mark.svg`, svg('0 0 64 64', `<path fill="currentColor" d="${big}"/>`, 64, 64)); save(`${k}/${k}-mark-small.svg`, svg('0 0 64 64', `<path fill="currentColor" d="${small}"/>`, 20, 20));
  save(`${k}/${k}-favicon.svg`, svg('0 0 64 64', `<style>path{fill:${INK}}@media(prefers-color-scheme:dark){path{fill:#F3F3F1}}</style><path d="${small}"/>`, 32, 32));
  // the name: Geist 600 as outlines, tracking -0.035 em, capitals centred on the mark
  const size = 50, cap = font.tables.os2.sCapHeight / font.unitsPerEm * size, x = 64 + 19, p = font.getPath(n, x, 32 + cap / 2, size, { kerning: true, letterSpacing: -.035 }), b = p.getBoundingBox(), w = Math.ceil(b.x2), top = Math.min(0, Math.floor(b.y1)), text = R(p.toPathData(2));
  save(`${k}/${k}-logo.svg`, svg(`0 ${top} ${w} ${64 - top}`, `<path fill="currentColor" d="${big}"/><path fill="currentColor" d="${text}"/>`, w, 64 - top));
  save(`${k}/${k}-icon.svg`, svg('0 0 64 64', `<defs><linearGradient id="w" x1="1" y1="0" x2=".25" y2="1"><stop stop-color="${WATER[k][0]}"/><stop offset="1" stop-color="${WATER[k][1]}"/></linearGradient><clipPath id="t"><path d="${R(M.squircle)}"/></clipPath></defs><g clip-path="url(#t)"><path fill="url(#w)" d="M0 0h64v64H0z"/><path fill="${INK}" stroke="${INK}" stroke-width=".3" d="${big}"/></g>`, 512, 512));
}
