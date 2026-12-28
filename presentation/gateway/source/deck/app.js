{
const $ = (s, r = document) => r.querySelector(s), $$ = (s, r = document) => [...r.querySelectorAll(s)], html = document.documentElement;
const mem = { get(k) { try { return localStorage.getItem('fors-deck-' + k); } catch { return null; } }, set(k, v) { try { localStorage.setItem('fors-deck-' + k, v); } catch { } } };
const q = new URLSearchParams(location.search), calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
let lang = q.get('lang') || mem.get('lang') || (/^sv/i.test(navigator.language || '') ? 'sv' : 'en'), theme = q.get('theme') || mem.get('theme') || (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'), moving = !calm, cur = -1;
const sv = () => lang === 'sv', t = (k, v = {}) => (T[k] ? T[k][sv() ? 1 : 0] : k).replace(/\{(\w+)\}/g, (_, n) => v[n]);
const fmt = (n, d = 0) => n.toLocaleString(sv() ? 'sv-SE' : 'en-US', { minimumFractionDigits: d, maximumFractionDigits: d }), usd = (n, d = 0) => sv() ? fmt(n, d) + ' $' : '$' + fmt(n, d), pct = (n, d = 0) => fmt(n, d) + (sv() ? ' %' : '%');
const ico = (n, c = 'i') => `<svg class="${c}" aria-hidden="true"><use href="#i-${n}"/></svg>`, clamp = (v, a, b) => Math.min(b, Math.max(a, v)), sleep = ms => new Promise(r => setTimeout(r, moving ? ms : 0));
const esc = s => s.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
// a real spring as a CSS easing curve: bounce 0 = no overshoot
const spring = bounce => { const z = 1 - bounce, w = 9.2, wd = w * Math.sqrt(Math.max(1e-6, 1 - z * z)), p = []; for (let i = 0; i <= 48; i++) { const x = i / 48; p.push(i === 48 ? 1 : +(1 - Math.exp(-z * w * x) * (Math.cos(wd * x) + z * w / wd * Math.sin(wd * x))).toFixed(4)); } return `linear(${p.join()})`; };
const SPRING = CSS.supports('transition-timing-function', 'linear(0,1)') ? spring(.16) : 'cubic-bezier(.2,.9,.25,1.05)';
// runs f(0..1) with ease-out over ms; a new run with the same name replaces the old one
const runs = {}; const run = (name, ms, f) => { cancelAnimationFrame(runs[name]); if (!moving) return f(1); const s = performance.now(); const go = n => { const x = clamp((n - s) / ms, 0, 1); f(1 - (1 - x) ** 3); if (x < 1) runs[name] = requestAnimationFrame(go); }; runs[name] = requestAnimationFrame(go); };

/* ---------- the river ---------- */
const scenes = $$('.scene'), river = new River($('#river')), marks = $$('[data-mark]').map(e => new LiveMark(e)); let wet = 0, ptr = null, radius = new WeakMap();
const FLOW = { title: [2.3, .5, 1], close: [2.3, .5, 1], tangle: [1.7, .9, .75], kalla: [1.6, .4, .95] };
const paint = () => { const d = theme === 'dark', l = theme === 'lumen'; river.ink = d ? [.56, .58, .68] : l ? [.2, .2, .36] : [.3, .3, .34]; river.accent = d ? [.55, .6, 1] : l ? [.32, .21, .94] : [.204, .275, .859]; river.glow = d ? 1 : 0; };
const rad = e => { if (!radius.has(e)) { const b = e.getBoundingClientRect(); radius.set(e, e.dataset.round ? +e.dataset.round * Math.min(b.width, b.height) : Math.min(40, parseFloat(getComputedStyle(e).borderTopLeftRadius) || 18)); } return radius.get(e); };
function stones() {
  const out = []; for (const e of $$('.scene.on [data-stone], .scene.out [data-stone], #bar, #brand:not(.off)')) { const o = e.closest('.out') ? .35 : .12; if (e.id !== 'bar' && +getComputedStyle(e).opacity < o) continue; const b = e.getBoundingClientRect(); if (b.width < 2 || b.right < -50 || b.left > innerWidth + 50 || b.bottom < 0 || b.top > innerHeight) continue; const m = +e.dataset.stone || 14; out.push([b.x - m, b.y - m, b.width + 2 * m, b.height + 2 * m, rad(e) + m]); }
  if (ptr && moving) out.push([ptr[0] - 26, ptr[1] - 26, 52, 52, 26]); river.setStones(out);
}
const stir = (ms = 700) => { wet = Math.max(wet, performance.now() + ms); if (!moving) requestAnimationFrame(() => { stones(); river.warm(110); river.draw(); marks.forEach(m => m.draw(0)); }); };
let last = performance.now(), acc = 0, slow = 0;
function frame(now) {
  requestAnimationFrame(frame); const ms = Math.min(80, now - last); last = now; if (!moving || document.hidden) return; if (now < wet) stones();
  acc += ms / 16.667; let n = 0; while (acc >= 1 && n < 3) { river.step(1); acc--; n++; } if (acc > 3) acc = 0; if (n) river.draw(); for (const m of marks) if (m.el.closest('.on,.out')) m.draw(ms / 1000);
  slow = slow * .97 + (ms > 30 ? .03 : 0); if (slow > .6 && river.density > .4) { river.density *= .65; slow = 0; resize(); } // a slow machine gets a thinner river
}
function resize() { radius = new WeakMap(); river.resize(); stones(); if (!moving) stir(); hooks[scenes[cur]?.id]?.size?.(); wet = performance.now() + 600; }
new ResizeObserver(() => resize()).observe(document.body);
addEventListener('pointermove', e => { document.body.classList.remove('idle'); clearTimeout(addEventListener.t); addEventListener.t = setTimeout(() => document.body.classList.add('idle'), 2800); const on = e.pointerType === 'mouse' && !e.target.closest?.('[data-stone],#menu'); const p = on ? [e.clientX, e.clientY] : null; if (p || ptr) { ptr = p; stir(200); } });
document.addEventListener('pointerleave', () => { ptr = null; stir(200); }); document.addEventListener('scroll', () => { stir(200); brand(); }, { capture: true, passive: true });
for (const ev of ['click', 'input', 'keyup']) document.addEventListener(ev, e => { stir(800); if (e.target.closest?.('.scene') && hooks[scenes[cur]?.id]?.n) where(); });

/* ---------- moving between slides ---------- */
const parts = s => $$('[data-stone]', s);
function show(n, opt = {}) {
  if (n < 0 || n >= scenes.length || n === cur) return; const a = scenes[cur], b = scenes[n], dir = n > cur ? 1 : -1; cur = n; closeMenu();
  if (a) { hooks[a.id]?.leave?.(); a.classList.remove('on'); a.inert = true; if (!opt.instant && moving) { a.classList.add('out'); const an = parts(a).map((e, i) => e.animate([{ transform: 'none', opacity: 1 }, { transform: `translateX(${-dir * 24}vw)`, opacity: 0 }], { duration: 430, delay: i * 22, easing: 'cubic-bezier(.5,0,.85,.45)', fill: 'forwards' })); Promise.all(an.map(x => x.finished)).catch(() => { }).then(() => { a.classList.remove('out'); an.forEach(x => x.cancel()); stir(200); }); } }
  b.getAnimations({ subtree: true }).forEach(x => { if (!(x instanceof CSSAnimation)) x.cancel(); }); b.classList.remove('out'); b.classList.add('on'); b.inert = false; b.scrollTop = 0; const h = hooks[b.id]; h?.enter?.(); if (h?.n) h.go(opt.last ?? (dir < 0 && a && n === scenes.indexOf(a) - 1) ? h.n : 0, true);
  if (!opt.instant && moving) { river.push = dir * 3.3; parts(b).forEach((e, i) => e.animate([{ transform: `translateX(${dir * 34}vw)`, opacity: 0 }, { transform: 'none', opacity: 1 }], { duration: 1050, delay: 150 + i * 65, easing: SPRING, fill: 'backwards' })); } else if (!opt.instant) b.animate([{ opacity: 0 }, { opacity: 1 }], 160);
  const f = FLOW[b.id] || [1.9, .5, .8]; [river.speed, river.turb, river.level] = f; brand();
  try { history.replaceState(null, '', '#' + b.id); } catch { } where(); $('#live').textContent = `${n + 1} / ${scenes.length}. ${t(b.id + '.n')}`; if (!opt.quiet) $('h1,h2', b)?.focus({ preventScroll: true }); stir(1700);
}
// a slide may have steps of its own (n, at, go): next and previous walk through them first, so a clicker is enough to present
const brand = () => { const s = scenes[cur]; $('#brand').classList.toggle('off', !s || s.id === 'title' || s.id === 'close' || s.scrollTop > 20); };
const next = () => { const h = hooks[scenes[cur].id]; if (h?.n && h.at < h.n) { h.go(h.at + 1); where(); stir(900); } else show(cur + 1); }, prev = () => { const h = hooks[scenes[cur].id]; if (h?.n && h.at > 0) { h.go(h.at - 1); where(); stir(900); } else show(cur - 1); };
const pips = () => { const h = hooks[scenes[cur].id]; return h?.n ? `<span class="pips" aria-hidden="true">${Array.from({ length: h.n + 1 }, (_, i) => `<i${i === h.at ? ' class="at"' : ''}></i>`).join('')}</span>` : ''; };
function where() { $('#where').innerHTML = `<span class="num">${cur + 1} / ${scenes.length}</span><span>${t(scenes[cur].id + '.n')}</span>` + pips(); $('#prev').disabled = cur === 0; $('#next').disabled = cur === scenes.length - 1; $$('#menu button').forEach((b, i) => i === cur ? b.setAttribute('aria-current', 'page') : b.removeAttribute('aria-current')); }
function closeMenu() { $('#menu').classList.remove('open'); $('#where').setAttribute('aria-expanded', 'false'); }
$('#prev').onclick = prev; $('#next').onclick = next; $('#go').onclick = next; $('#again').onclick = () => film();
$('#where').onclick = () => $('#where').setAttribute('aria-expanded', $('#menu').classList.toggle('open')); document.addEventListener('pointerdown', e => { if (!e.target.closest('#menu,#where')) closeMenu(); });
$('#menu').innerHTML = scenes.map((s, i) => `<button data-i="${i}"><span class="num">${i + 1}</span><span data-t="${s.id}.n"></span></button>`).join(''); $('#menu').onclick = e => { const b = e.target.closest('button'); if (b) show(+b.dataset.i); };
addEventListener('keydown', e => {
  if ($('#film').classList.contains('on')) { if (e.key !== 'Tab' && !e.metaKey && !e.ctrlKey && !e.altKey) { e.preventDefault(); reveal(); } return; } if (e.metaKey || e.ctrlKey || e.altKey) return;
  const f = document.activeElement, typing = f && /TEXTAREA|INPUT/.test(f.tagName), k = e.key; if (k === 'Escape') { closeMenu(); f?.blur?.(); return; } if (typing && !['PageDown', 'PageUp'].includes(k)) return;
  if (['ArrowRight', 'ArrowDown', 'PageDown'].includes(k) || (k === ' ' && !e.shiftKey && f?.tagName !== 'BUTTON' && f?.tagName !== 'A')) { if (k !== 'ArrowDown' || !canScroll(1)) { e.preventDefault(); next(); } } else if (['ArrowLeft', 'ArrowUp', 'PageUp'].includes(k) || (k === ' ' && e.shiftKey)) { if (k !== 'ArrowUp' || !canScroll(-1)) { e.preventDefault(); prev(); } }
  else if (k === 'Home') show(0); else if (k === 'End') show(scenes.length - 1); else if (k === 't') $('#theme').click(); else if (k === 'l') $('#lang').click(); else if (k === 'f') $('#full')?.click(); else if (k === 'p') $('#motion').click();
});
const canScroll = d => { const s = scenes[cur]; return s.scrollHeight > s.clientHeight + 40 && (d > 0 ? s.scrollTop + s.clientHeight < s.scrollHeight - 4 : s.scrollTop > 4); };
let wheel = 0, lock = 0, coast = false, lastD = 0, lastT = 0; addEventListener('wheel', e => { // one step per gesture, also when a trackpad coasts
  if (e.ctrlKey || $('#film').classList.contains('on') || e.target.closest?.('#menu')) return; const d = Math.abs(e.deltaY) > Math.abs(e.deltaX) ? e.deltaY : e.deltaX, n = e.timeStamp, rest = n - lastT, rising = Math.abs(d) > Math.abs(lastD) * 1.4 + 4, gap = rest > 520 || (rest > 170 && Math.abs(d) >= Math.abs(lastD)); lastT = n; lastD = d;
  if (canScroll(d)) { wheel = 0; coast = true; return; } if (n < lock) return; if (coast && !gap && !rising) return; coast = false; wheel = gap || Math.sign(wheel) !== Math.sign(d) ? d : wheel + d; if (Math.abs(wheel) < 60) return; const g = wheel; wheel = 0; lock = n + 650; coast = true; g > 0 ? next() : prev();
}, { passive: true });
let tx = null; addEventListener('touchstart', e => { tx = e.target.closest('input,textarea,.code,#menu') ? null : [e.touches[0].clientX, e.touches[0].clientY]; }, { passive: true }); addEventListener('touchend', e => { if (!tx) return; const c = e.changedTouches[0], x = c.clientX - tx[0], y = c.clientY - tx[1]; tx = null; if (Math.abs(x) > 56 && Math.abs(x) > Math.abs(y) * 1.6) x < 0 ? next() : prev(); }, { passive: true });

/* ---------- language, theme, motion ---------- */
function words() {
  html.lang = lang; $$('[data-t]').forEach(e => { e.innerHTML = t(e.dataset.t); }); $$('[data-l]').forEach(e => { const s = t(e.dataset.l); e.setAttribute('aria-label', s); if (e.id !== 'where') e.title = s; }); $$('[data-pct]').forEach(e => { e.textContent = pct(+e.dataset.pct); });
  $$('[data-src]').forEach(e => { const k = e.dataset.src.split(' '); e.innerHTML = `${t(k.length > 1 ? 'ui.sources' : 'ui.source')}: ` + k.map(s => `<a href="${SRC[s][2]}" target="_blank" rel="noopener">${SRC[s][sv() ? 1 : 0]}</a>`).join(' · '); });
  $$('[data-list]').forEach(e => { e.innerHTML = t(e.dataset.list).split('|').map(x => `<li>${e.classList.contains('no') ? ico('cross') : ''}${x}</li>`).join(''); }); $('#lang').textContent = sv() ? 'EN' : 'SV'; motionButton(); for (const h of Object.values(hooks)) h.words?.(); if (cur >= 0) where(); radius = new WeakMap(); stir(400);
}
const motionButton = () => { const b = $('#motion'); b.innerHTML = ico(moving ? 'pause' : 'play'); b.setAttribute('aria-label', t(moving ? 'ui.pause' : 'ui.play')); b.title = t(moving ? 'ui.pause' : 'ui.play'); html.classList.toggle('still', !moving); };
function look() { html.dataset.theme = theme; paint(); hooks.console.shots?.(); stir(300); }
// a viewer such as claude.ai may set the theme from outside: the river and the pictures follow
new MutationObserver(() => { const o = html.dataset.theme; if (o === theme) return; if (['light', 'dark', 'lumen'].includes(o)) theme = o; look(); }).observe(html, { attributeFilter: ['data-theme'] });
$('#lang').onclick = () => { lang = sv() ? 'en' : 'sv'; mem.set('lang', lang); words(); }; $('#theme').onclick = () => { const o = ['light', 'dark', 'lumen']; theme = o[(o.indexOf(theme) + 1) % 3]; mem.set('theme', theme); look(); }; $('#motion').onclick = () => { moving = !moving; motionButton(); stir(); };
if (!document.fullscreenEnabled) $('#full').remove(); else $('#full').onclick = () => document.fullscreenElement ? document.exitFullscreen() : html.requestFullscreen().catch(() => { });
document.addEventListener('pointerup', e => { if (e.target.type === 'range') e.target.blur(); }); // so the arrow keys go on turning slides
const fill = r => r.style.setProperty('--p', (r.value - r.min) / (r.max - r.min) * 100 + '%');

/* ---------- each slide ---------- */
const hooks = {};
{ // share of companies that use AI
  const D = [[2024, 13.5], [2025, 20], [2026, 32.5]], box = $('#tanks'); let lv = [0, 0, 0]; box.innerHTML = D.map(([y]) => `<div class="tank"><div><svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true"><path fill="var(--accent)"/></svg><b></b></div><span class="num">${y}</span></div>`).join('');
  const P = $$('path', box), B = $$('b', box); let raf; const draw = now => { D.forEach((d, i) => { const h = 100 - lv[i] / 40 * 100, a = moving ? 1.1 : 0, s = now / 900 + i * 2; let p = `M0 100V${h}`; for (let x = 0; x <= 100; x += 10) p += `L${x} ${(h + Math.sin(x / 100 * 6.28 + s) * a + Math.sin(x / 100 * 11 - s * 1.4) * a * .5).toFixed(2)}`; P[i].setAttribute('d', p + 'V100Z'); B[i].style.top = `calc(${h}% - 1.45em)`; }); };
  const tick = n => { draw(n); if (moving) raf = requestAnimationFrame(tick); };
  hooks.already = { enter() { cancelAnimationFrame(raf); tick(performance.now()); run('tanks', 2100, x => { lv = D.map(d => d[1] * x); B.forEach((b, i) => { b.textContent = pct(lv[i], 1); }); if (!moving) draw(0); }); }, leave() { cancelAnimationFrame(raf); }, words() { B.forEach((b, i) => { b.textContent = pct(lv[i], 1); }); } };
}
{ // N x M connections, or N + M through a gateway
  const S = $('#net svg'), n = { a: 6, m: 4, g: 0 }, v = { a: 6, m: 4, g: 0 }, sw = $('#gw'), big = $('#net .big'), sub = $('#net .small'); let shown = 24;
  const stepper = (id, k, lo, hi, name) => { const e = $(id); e.innerHTML = `<button data-d="-1">${ico('minus')}</button><output></output><button data-d="1">${ico('plus')}</button>`; e.onclick = x => { const b = x.target.closest('button'); if (!b) return; n[k] = clamp(n[k] + +b.dataset.d, lo, hi); upd(); }; return () => { $('output', e).textContent = n[k]; const [m, p] = $$('button', e); m.disabled = n[k] === lo; p.disabled = n[k] === hi; m.setAttribute('aria-label', `${t('tangle.less')} ${t(name).toLowerCase()}`); p.setAttribute('aria-label', `${t('tangle.more')} ${t(name).toLowerCase()}`); }; };
  const s1 = stepper('#st-a', 'a', 1, 12, 'tangle.a'), s2 = stepper('#st-m', 'm', 1, 6, 'tangle.m'); sw.onclick = () => { n.g = 1 - n.g; upd(); };
  const mix = (a, b, x) => a + (b - a) * x;
  function draw() {
    const W = S.clientWidth, H = S.clientHeight; if (!W) return; const top = H * .15, bot = H * .74, xa = W * .13, xm = W * .87, gx = W / 2, gy = (top + bot) / 2, g = v.g, na = n.a, nm = n.m, fs = Math.max(13, Math.min(18, W / 48)), y = (i, c) => c < 2 ? gy : mix(top, bot, i / (c - 1)), r = Math.min(H * .052, (bot - top) / Math.max(na, nm, 5) * .42, 25);
    const curve = (y0, y1) => { const k = (xm - xa) * .5, d = [[xm, y0], [xm - k / 2, y0], [mix(xm - k / 2, gx, .5), mix(y0, y1, .25)], [gx, (y0 + y1) / 2], [mix(xa + k / 2, gx, .5), mix(y0, y1, .75)], [xa + k / 2, y1], [xa, y1]], c = [[xm, y0], [mix(xm, gx, .55), y0], [mix(gx, xm, .42), gy], [gx, gy], [mix(gx, xa, .42), gy], [mix(xa, gx, .55), y1], [xa, y1]]; const p = d.map((q, i) => q.map((z, j) => mix(z, c[i][j], g).toFixed(1)).join(' ')); return `M${p[0]}C${p[1]} ${p[2]} ${p[3]}C${p[4]} ${p[5]} ${p[6]}`; };
    let base = '', run = ''; for (let i = 0; i < na; i++) for (let j = 0; j < nm; j++) { const d = curve(y(j, nm), y(i, na)); if (g > .98 && i && j) continue; base += `<path d="${d}"/>`; run += `<path d="${d}" style="animation-delay:${-(i * 1.7 + j * 2.9) % 6}s"/>`; }
    const node = (x, y, ic) => `<g transform="translate(${x} ${y})"><circle r="${r}" fill="var(--surface-2)" stroke="var(--border-2)"/><use href="#i-${ic}" x="${-r * .58}" y="${-r * .58}" width="${r * 1.16}" height="${r * 1.16}" fill="none" stroke="var(--fg)" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/></g>`;
    const R = Math.min(W, H) * .085 * g; S.innerHTML = `<g fill="none" stroke="var(--border-2)" stroke-width="1.5">${base}</g><g class="go" fill="none" stroke="var(--accent)" stroke-width="${mix(1.9, 2.6, g)}" stroke-linecap="round">${run}</g>` + Array.from({ length: na }, (_, i) => node(xa, y(i, na), 'app')).join('') + Array.from({ length: nm }, (_, i) => node(xm, y(i, nm), 'model')).join('') + (g > .02 ? `<g transform="translate(${gx} ${gy})" opacity="${g}"><rect x="${-R * 1.28}" y="${-R * 1.28}" width="${R * 2.56}" height="${R * 2.56}" rx="${R * .7}" fill="var(--surface)"/><use href="#fors" x="${-R}" y="${-R}" width="${R * 2}" height="${R * 2}" color="var(--fg)"/></g>` : '') + `<g fill="var(--fg-3)" font-size="${fs}" font-weight="540" text-anchor="middle"><text x="${xa}" y="${H * .065}">${t('tangle.a')}</text><text x="${xm}" y="${H * .065}">${t('tangle.m')}</text></g>`;
  }
  const total = () => n.g ? n.a + n.m : n.a * n.m; function text() { sub.textContent = t(n.g ? 'tangle.on' : 'tangle.off', n); s1(); s2(); sw.setAttribute('aria-checked', !!n.g); big.innerHTML = `${Math.round(shown)} <span style="font-size:.42em;letter-spacing:-.02em;font-weight:560">${t('tangle.c')}</span>`; }
  function upd() { const g0 = v.g, c0 = shown; text(); run('net', 850, x => { v.g = mix(g0, n.g, x); shown = mix(c0, total(), x); draw(); text(); }); }
  hooks.tangle = { n: 1, get at() { return n.g; }, go(i, now) { n.g = i; if (now) { cancelAnimationFrame(runs.net); v.g = i; shown = total(); draw(); text(); } else upd(); }, enter() { draw(); text(); }, size: draw, words() { text(); draw(); } };
}
{ // the stolen key, with and without a budget
  const TOTAL = 82314, RATE = 82314.44 / 48, B = [50, 100, 200, 500, 1000, 2000, 5000, 10000, null], r = $('#budget'), big = $('#bill .big'), S = $('#bill svg'), line = $('#bill-t'), v = { x: 0, stop: 0 }; r.min = 0; r.max = B.length - 1; r.step = 1; r.value = B.length - 1;
  const span = h => h < 1.5 ? t('min', { n: fmt(Math.round(h * 60)) }) : t('hour', { n: fmt(h, 1) });
  function draw() {
    const W = S.clientWidth, H = S.clientHeight; if (!W) return; const b = B[r.value], pad = 26, X = h => h / 48 * W, Y = a => H - pad - a / TOTAL * (H - pad - 10), end = b == null ? v.x * 48 : b / RATE, fs = Math.max(13, Math.min(17, W / 48));
    S.innerHTML = `<path d="M0 ${H - pad}H${W}" stroke="var(--border-2)"/>` + (b == null ? '' : `<path d="M${X(end)} ${Y(end * RATE)}L${W} ${Y(TOTAL)}" stroke="var(--border-2)" stroke-width="2" stroke-dasharray="1 7" stroke-linecap="round"/>`) + `<path d="M0 ${H - pad}L${X(end)} ${Y(end * RATE)}V${H - pad}Z" fill="var(--accent)" opacity=".14"/><path d="M0 ${H - pad}L${X(end)} ${Y(end * RATE)}" stroke="var(--accent)" stroke-width="3" stroke-linecap="round"/>` + (b == null ? '' : `<path d="M0 ${Y(b)}H${W}" stroke="var(--ok)" stroke-width="1.5"/><text x="${W}" y="${Y(b) - 9}" text-anchor="end" font-size="${fs}" font-weight="560" fill="var(--fg)">${t('stolen.stop')} ${usd(b)}</text>`) + `<circle cx="${X(end)}" cy="${Y(end * RATE)}" r="6" fill="var(--${b == null ? 'accent' : 'ok'})" stroke="var(--surface)" stroke-width="2.5"/><g fill="var(--fg-3)" font-size="${fs}"><text x="0" y="${H - 4}">0</text><text x="${W}" y="${H - 4}" text-anchor="end">${t('stolen.x')}</text></g>`;
    big.textContent = usd(b == null ? Math.round(TOTAL * v.x) : b); big.classList.toggle('stopped', b != null); line.textContent = b == null ? t('stolen.in') : t('stolen.r', { t: span(b / RATE), b: usd(b) }); $('#budget-v').textContent = b == null ? t('stolen.no') : usd(b); fill(r); r.setAttribute('aria-valuetext', b == null ? t('stolen.no') : usd(b));
  }
  r.oninput = () => { cancelAnimationFrame(runs.bill); v.x = 1; goal = +r.value < none ? 1 : 0; draw(); }; const none = B.length - 1; let goal = 0; hooks.stolen = { n: 1, get at() { return goal; }, go(i, now) { goal = i; if (now && !i) { r.value = none; v.x = 0; run('bill', 3400, x => { v.x = x; draw(); }); return; } cancelAnimationFrame(runs.bill); v.x = 1; const from = +r.value, to = i ? 2 : none; if (now) { r.value = to; draw(); } else run('bill', 1100, x => { r.value = Math.round(from + (to - from) * x); draw(); }); }, size: draw, words: draw };
}
{ // end dates
  const M = [['Claude Sonnet 4, Opus 4', '2026-06-15'], ['Claude Opus 4.1', '2026-08-05'], ['gpt-4, gpt-3.5-turbo', '2026-10-23'], ['Claude Sonnet 4.5', '2026-11-30'], ['gpt-5', '2026-12-11'], ['gpt-4o, gpt-4.1', '2027-01-14'], ['Claude Opus 4.5', '2027-01-22']], day = s => Date.parse(s + 'T00:00Z') / 864e5, a = day('2026-01-01'), z = day('2027-02-28'), box = $('#time'), f = d => (d - a) / (z - a) * 100;
  const date = (d, y = true) => new Date(d * 864e5).toLocaleDateString(sv() ? 'sv-SE' : 'en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC', ...(y ? { year: 'numeric' } : {}) }).replace('.', '');
  box.innerHTML = `<div class="tr slide"><b class="nm num" id="when"></b><div class="bar"><input type="range" id="date" style="margin:0 -13px;width:calc(100% + 26px)"></div><span></span></div>` + M.map(([n, d]) => `<div class="tr" data-d="${day(d)}"><span class="nm">${n}</span><div class="bar"><span style="width:${f(day(d))}%"></span><i class="cut"></i></div><span class="st num"></span></div>`).join('') + `<div class="tr own"><span class="nm"><code>fors/chat-standard</code></span><div class="bar"><span style="width:100%"></span><i class="cut"></i></div><span class="st"></span></div><p class="small" data-t="retire.gw"></p>`;
  const r = $('#date'); r.min = a; r.max = z; r.step = 1; r.value = day('2026-12-24');
  function draw() { const d = +r.value; fill(r); $('#when').textContent = date(d); r.setAttribute('aria-label', t('retire.d')); r.setAttribute('aria-valuetext', date(d)); $$('.cut', box).forEach(c => { c.style.left = f(d) + '%'; }); $$('.tr[data-d]', box).forEach(e => { const x = +e.dataset.d, dead = d >= x; e.classList.toggle('dead', dead); $('.st', e).textContent = dead ? t('retire.x') : t('retire.u', { d: date(x) }); }); $('.own .st', box).textContent = t('retire.y'); }
  r.oninput = () => { cancelAnimationFrame(runs.date); draw(); }; hooks.retire = { enter() { const to = day('2026-12-24'); run('date', 3600, x => { r.value = Math.round(a + (to - a) * x); draw(); }); }, words: draw };
}
{ // price per question
  const M = [['gpt-6-astra', 10, 50], ['gpt-6.3-astra', 8, 40], ['gpt-6.2-sol', 2, 10], ['gpt-6.1-terra', 1, 5], ['gpt-6-luna', .1, .5]], r = $('#vol'), box = $('#bars'); r.min = 0; r.max = 60; r.step = 1; r.value = 40; let k = 1;
  box.innerHTML = M.map(([n]) => `<div class="pb"><div><span><span class="mono">${n}</span> <span class="small per"></span></span><span><b></b> <span class="small" data-t="price.u"></span></span></div><div class="tk"><span></span></div></div>`).join('');
  function draw() { const x = 10 ** (3 + r.value / 20), p = 10 ** (Math.floor(Math.log10(x)) - 1), n = Math.round(x / p) * p, c = M.map(m => n * (m[1] * 1000 + m[2] * 500) / 1e6); $('#vol-v').textContent = fmt(n); r.setAttribute('aria-valuetext', fmt(n)); fill(r); $$('.pb', box).forEach((e, i) => { $('b', e).textContent = usd(c[i], c[i] < 10 ? 2 : 0); $('.per', e).textContent = t('price.m', { i: usd(M[i][1], M[i][1] < 1 ? 2 : 0), o: usd(M[i][2], M[i][2] < 1 ? 2 : 0) }); $('.tk span', e).style.width = c[i] / c[0] * 100 * k + '%'; }); }
  r.oninput = draw; hooks.price = { enter() { run('price', 1500, x => { k = x; draw(); }); }, words: draw };
}
{ // personal data
  const find = PII.find;
  const P = ['Off', 'Allow', 'Redact', 'Block', 'On-prem'], seg = $('#pol'), say = $('#say'), got = $('#got'), hd = $('#got-h'); let pol = 'Off', mine = false; seg.innerHTML = P.map(p => `<button data-p="${p}">${p}</button>`).join('');
  function draw() {
    if (!mine) say.value = t('personal.sample'); const c = PII.canonical(say.value), h = find(c), s = h.length ? c : say.value, on = pol !== 'Off' && h.length; $$('button', seg).forEach(b => b.setAttribute('aria-pressed', b.dataset.p === pol)); $('#pol-t').textContent = pol !== 'Off' && !h.length ? t('personal.none') : t('pol.' + pol);
    let out = '', at = 0; for (const x of h) { out += esc(s.slice(at, x.a)); out += pol === 'Redact' ? `<mark>[${x.k}]</mark>` : on ? `<mark>${esc(s.slice(x.a, x.b))}</mark>` : esc(s.slice(x.a, x.b)); at = x.b; } out += esc(s.slice(at)); const no = on && pol === 'Block', op = on && pol === 'On-prem';
    got.classList.toggle('no', !!no); got.innerHTML = no ? t('pol.Block') : out; hd.innerHTML = (no ? '<b>400 pii_blocked</b>' : '<b>200 OK</b>') + (on ? `<span>x-fors-pii: ${{ Allow: 'detected', Redact: 'redacted', Block: 'blocked', 'On-prem': 'rerouted-onprem' }[pol]}</span>` : '') + (no ? '' : `<span>x-fors-provider: ${op ? 'onprem-gpu' : 'eu-cloud'}</span><span>x-fors-residency: ${op ? 'OnPrem' : 'Eu'}</span>`);
  }
  seg.onclick = e => { const b = e.target.closest('button'); if (b) { pol = b.dataset.p; draw(); } }; say.oninput = () => { mine = true; draw(); }; const Q = ['Off', 'Redact', 'On-prem']; hooks.personal = { n: 2, get at() { return { Off: 0, Allow: 0, Redact: 1, Block: 1, 'On-prem': 2 }[pol]; }, go(i) { pol = Q[i]; draw(); }, words: draw, find };
}
{ // who needs one
  const W = ['me', 'small', 'large', 'public'], seg = $('#who-s'), box = $('#whocard'); let w = 'me'; seg.innerHTML = W.map(k => `<button data-w="${k}" data-t="${k}.t"></button>`).join('');
  const draw = () => { $$('button', seg).forEach(b => b.setAttribute('aria-pressed', b.dataset.w === w)); box.innerHTML = `<p class="line">${t(w + '.l')}</p><div><h3>${t('who.g')}</h3><ul>${[1, 2, 3].map(i => `<li>${ico('check')}<span>${t(`${w}.${i}`)}</span></li>`).join('')}</ul></div><div><h3>${t('who.w')}</h3><p>${t(w + '.w')}</p></div><div><h3>${t('who.f')}</h3><p>${t(w + '.f')}</p></div>`; };
  const pick = (k, now) => { if (k === w && !now) return; const d = W.indexOf(k) > W.indexOf(w) ? 1 : -1; w = k; draw(); if (moving && !now) { river.push = d * 1.6; [...box.children].forEach((e, i) => e.animate([{ transform: `translateX(${d * 46}px)`, opacity: 0 }, { transform: 'none', opacity: 1 }], { duration: 620, delay: i * 45, easing: SPRING, fill: 'backwards' })); } }; seg.onclick = e => { const b = e.target.closest('button'); if (b) pick(b.dataset.w); }; hooks.who = { n: 3, get at() { return W.indexOf(w); }, go(i, now) { pick(W[i], now); }, words: draw };
}
{ // three lines of code
  const box = $('#code'); let after = false, own = false, tm; const L = () => [['<span class="k">from</span> openai <span class="k">import</span> OpenAI'], [''], ['client = OpenAI('], ['    base_url=<span class="s">"https://api.openai.com/v1"</span>,', '    base_url=<span class="s">"https://fors.example.se/v1"</span>,'], ['    api_key=<span class="s">"sk-…"</span>,', '    api_key=<span class="s">"fors-sk-…"</span>,'], [')'], ['answer = client.chat.completions.create('], ['    model=<span class="s">"gpt-6.2-sol"</span>,', '    model=<span class="s">"fors/chat-standard"</span>,'], [`    messages=[{<span class="s">"role"</span>: <span class="s">"user"</span>, <span class="s">"content"</span>: <span class="s">"${t('lines.msg')}"</span>}],`], [')']];
  box.innerHTML = '<div class="seg" role="group"><button data-a="0" data-t="lines.b"></button><button data-a="1" data-t="lines.a"></button></div><div class="body"></div>'; const body = $('.body', box);
  const draw = anim => { $$('.seg button', box).forEach(b => b.setAttribute('aria-pressed', !!+b.dataset.a === after)); body.innerHTML = L().map(l => `<span class="l${l[1] && after ? ' chg' : ''}"><span class="sw">${(l[1] && after ? l[1] : l[0]) || ' '}</span></span>`).join(''); if (anim && moving) $$('.l', body).forEach((e, i) => { if (L()[i][1]) $('.sw', e).animate([{ transform: `translateX(${after ? 60 : -60}px)`, opacity: 0 }, { transform: 'none', opacity: 1 }], { duration: 700, delay: i * 55, easing: SPRING, fill: 'backwards' }); }); };
  $('.seg', box).onclick = e => { const b = e.target.closest('button'); if (b) { own = true; after = !!+b.dataset.a; draw(true); } }; hooks.lines = { enter() { clearTimeout(tm); if (!own) { after = !moving; draw(); if (moving) tm = setTimeout(() => { if (!own) { after = true; draw(true); } }, 1900); } }, leave() { clearTimeout(tm); }, words: () => draw() };
}
{ // follow a request: every answer below was recorded from Fors 0.17.0
  const G = [['app', 'app'], ['key', 'key'], ['limit', 'gauge'], ['pii', 'person'], ['route', 'route'], ['budget', 'coin'], ['prov', 'model']], X = {
    ok: { g: ['ok keyok', 'ok limok', 'ok pno', 'ok std', 'ok bok', 'ok eu'], s: '200', h: ['x-fors-provider: eu-cloud', 'x-fors-residency: Eu', 'x-fors-fallbacks: 0', 'x-fors-budget-remaining-usd: 6.50', 'x-fors-cost-usd: 0.00002760'] },
    pii: { g: ['ok keyok', 'ok limok', 'act pyes', 'act onp', 'ok bok', 'ok op'], s: '200', h: ['x-fors-pii: rerouted-onprem', 'x-fors-provider: onprem-gpu', 'x-fors-residency: OnPrem', 'x-fors-fallbacks: 0', 'x-fors-cost-usd: 0.00000840'] },
    down: { g: ['ok keyok', 'ok limok', 'ok pno', 'ok fb', 'ok bok', 'act 503'], s: '200', h: ['x-fors-provider: eu-cloud', 'x-fors-residency: Eu', 'x-fors-fallbacks: 1', 'x-fors-budget-remaining-usd: 6.50', 'x-fors-cost-usd: 0.00002760'] },
    budget: { g: ['ok keyok', 'ok limok', 'ok off', 'ok ext', 'stop bno'], s: '402', h: ['budget_exceeded', 'The key\'s budget (USD 0.01 per month) is used up.', 'Contact the budget owner.'] },
    key: { g: ['stop keyno'], s: '401', h: ['invalid_api_key', 'The API key is missing or invalid.'] } };
  T['g.ext'] = ['External model', 'Extern modell']; const seg = $('#sc'), box = $('#gates'), rep = $('#reply'); let k = 'ok', id = 0; seg.innerHTML = Object.keys(X).map(n => `<button data-k="${n}" data-t="sc.${n}"></button>`).join('');
  box.innerHTML = G.map(([n, i]) => `<div class="gate" data-g="${n}"><span class="dot">${ico(i)}</span><b data-t="g.${n}"></b><span class="gt"></span></div>`).join(''); const E = $$('.gate', box);
  const answer = () => { $('.why', rep).textContent = t('w.' + k); $('.big', rep).textContent = X[k].s; $('.big', rep).style.color = X[k].s === '200' ? 'var(--ok)' : 'var(--danger)'; $('.hdr', rep).innerHTML = X[k].h.map((l, i) => i || X[k].s === '200' ? `<span>${l.replace(/^([\w-]+): (.*)/, '$1: <b>$2</b>')}</span>` : `<b>${l}</b>`).join(''); };
  const mark = () => $$('button', seg).forEach(b => b.setAttribute('aria-pressed', b.dataset.k === k)), reset = () => { E.forEach(e => { e.className = 'gate'; $('.gt', e).textContent = ''; }); rep.classList.add('wait'); };
  async function play() { const me = ++id; mark(); reset(); E[0].classList.add('ok'); await sleep(380); for (let i = 0; i < X[k].g.length; i++) { if (me !== id) return; const e = E[i + 1], [c, m] = X[k].g[i].split(' '); e.classList.add('fill'); await sleep(330); if (me !== id) return; e.classList.add(c); $('.gt', e).textContent = t('g.' + m); await sleep(c === 'ok' ? 230 : 700); } if (me !== id) return; answer(); rep.classList.remove('wait'); }
  seg.onclick = e => { const b = e.target.closest('button'); if (b) { k = b.dataset.k; play(); } }; const O = Object.keys(X); hooks.follow = { n: O.length - 1, get at() { return O.indexOf(k); }, go(i, now) { k = O[i]; const me = ++id; if (now && moving) { mark(); reset(); setTimeout(() => { if (me === id) play(); }, 900); } else play(); }, leave() { id++; }, words() { if (scenes[cur]?.id === 'follow') play(); } };
}
{ // the console
  const C = [['overview', 'Overview'], ['budgets', 'Budgets & alerts'], ['usage', 'Usage'], ['providers', 'Providers & models'], ['rules', 'Routing rules'], ['keys', 'Keys']], tabs = $('#tabs'), shot = $('#shot'); let c = 'overview'; tabs.innerHTML = C.map(([k, n]) => `<button data-c="${k}"><b>${n}</b><span><em data-t="c.${k}"></em></span></button>`).join('');
  const shots = () => { $$('button', tabs).forEach(b => b.setAttribute('aria-pressed', b.dataset.c === c)); const src = ASSETS.img[`${c}-${theme}`], old = $('img.on', shot); if (old?.dataset.k === c + theme) return; const i = new Image(); i.src = src; i.alt = C.find(x => x[0] === c)[1]; i.dataset.k = c + theme; shot.append(i); i.decode().catch(() => { }).then(() => { $$('img', shot).forEach(o => o.classList.toggle('on', o === i)); setTimeout(() => $$('img', shot).forEach(o => { if (!o.classList.contains('on')) o.remove(); }), 500); }); };
  tabs.onclick = e => { const b = e.target.closest('button'); if (b) { c = b.dataset.c; shots(); } }; hooks.console = { n: C.length - 1, get at() { return C.findIndex(x => x[0] === c); }, go(i) { c = C[i][0]; shots(); }, shots };
}
{ // is it for you
  const N = [['budget', 1], ['res', 1], ['pii', 1], ['self', 1], ['prov', 1], ['bed', 1], ['host', 0], ['mcp', 0], ['acc', 0]], on = new Set(), box = $('#needs');
  const draw = () => { box.innerHTML = N.map(([k, y]) => `<li><button data-k="${k}" aria-pressed="${on.has(k)}"><span class="tick">${ico('check')}</span><span><b>${t('n.' + k)}</b><span class="ex">${t(`n.${k}2`)}</span></span><span class="an ${y ? 'y' : 'n'}">${ico(y ? 'check' : 'cross')}${t(y ? 'fit.y' : 'fit.n2')}</span></button></li>`).join(''); const s = N.filter(n => on.has(n[0])), y = s.filter(n => n[1]).length, k = !s.length ? 0 : y === s.length ? 'all' : y * 2 < s.length ? 'no' : 'some'; $('#verdict').innerHTML = `<b>${t('fit.' + k, { y, s: s.length })}</b>` + (k ? `<span style="color:var(--fg-2)">${t(`fit.${k}2`)}</span>` : ''); };
  box.onclick = e => { const b = e.target.closest('button'); if (!b) return; const k = b.dataset.k; on.has(k) ? on.delete(k) : on.add(k); draw(); $(`[data-k=${k}]`, box).focus({ preventScroll: true }); }; hooks.fit = { words: draw };
}
{ // try it
  const cmd = 'curl -fsSLO https://github.com/thekim1/fors/releases/latest/download/compose.trial.yaml\ndocker compose -f compose.trial.yaml up -d --wait', b = $('#copy'); $('#cmd').textContent = cmd; let tm; const label = k => { b.textContent = t(k); };
  b.onclick = async () => { let ok = true; try { await navigator.clipboard.writeText(cmd); } catch { const a = document.createElement('textarea'); a.value = cmd; document.body.append(a); a.select(); ok = document.execCommand('copy'); a.remove(); } if (!ok) return getSelection().selectAllChildren($('#cmd')); label('start.cd'); // refused: the commands are marked, ready to copy by hand
  clearTimeout(tm); tm = setTimeout(() => label('start.c'), 1600); }; hooks.start = { words: () => label('start.c') };
}
hooks.sources = { words() { $('#srcs').innerHTML = Object.values(SRC).map(s => `<li class="card" data-stone="10"><a href="${s[2]}" target="_blank" rel="noopener">${s[sv() ? 1 : 0]}</a><span class="small">${s[sv() ? 4 : 3]}</span></li>`).join(''); } };

/* ---------- the film ---------- */
const FILM = $('#film'), vid = $('video', FILM); let blob;
function film() {
  if (!blob) { const s = atob(ASSETS.film.split(',')[1]), a = new Uint8Array(s.length); for (let i = 0; i < s.length; i++) a[i] = s.charCodeAt(i); blob = URL.createObjectURL(new Blob([a], { type: 'video/mp4' })); vid.src = blob; vid.onerror = () => { if (vid.src.startsWith('blob:')) { vid.src = ASSETS.film; vid.play().catch(reveal); } else reveal(); }; }
  FILM.getAnimations().forEach(a => a.cancel()); FILM.classList.add('on'); $('#deck').inert = $('#bar').inert = true; vid.currentTime = 0; const p = vid.play(); p?.catch(e => { if (e.name !== 'AbortError' && !vid.src.startsWith('data:')) reveal(); }); setTimeout(() => FILM.classList.add('say'), 300); $('button', FILM).focus({ preventScroll: true });
}
vid.ontimeupdate = () => { if (vid.currentTime > 4) FILM.classList.remove('say'); }; vid.onended = () => reveal(true); FILM.onclick = () => reveal();
function reveal(whole) {
  if (!FILM.classList.contains('on') || FILM.dataset.off) return; FILM.dataset.off = 1; $('#deck').inert = $('#bar').inert = false; FILM.classList.remove('say'); vid.pause(); if (cur !== 0) show(0, { instant: true, quiet: true });
  const hero = $('#hero'), r = hero.getBoundingClientRect(), s = 1920 * 64 / 227.43 * Math.max(innerWidth / 1920, innerHeight / 1080), text = parts(scenes[0]).filter(e => e !== hero); stir(2600); river.push = 2.6;
  const from = `translate(${innerWidth / 2 - r.x - r.width / 2}px,${innerHeight / 2 - r.y - r.height / 2}px) scale(${s / r.width})`; if (whole && moving) hero.animate([{ transform: from }, { transform: from, offset: .2, easing: SPRING }, { transform: 'none' }], { duration: 1900 });
  text.forEach((e, i) => e.animate([{ transform: 'translateX(30vw)', opacity: 0 }, { transform: 'none', opacity: 1 }], { duration: moving ? 1150 : 1, delay: whole && moving ? 720 : 60, easing: SPRING, fill: 'backwards' }));
  FILM.animate([{ opacity: 1 }, { opacity: 0 }], { duration: whole ? 380 : 260, fill: 'forwards' }).finished.then(() => { FILM.classList.remove('on'); delete FILM.dataset.off; $('#title h1').focus({ preventScroll: true }); });
}

/* ---------- on paper or as a PDF: every slide in its final state ---------- */
addEventListener('beforeprint', () => { const was = moving; moving = false; html.classList.add('paper'); for (const s of scenes) { const h = hooks[s.id]; h?.enter?.(); if (h?.n) h.go(s.id === 'who' ? 3 : s.id === 'personal' ? 1 : s.id === 'follow' ? 1 : s.id === 'console' ? 0 : h.n, true); h?.size?.(); } for (const m of marks) { m.draw(0); const i = m.shot ||= new Image(); i.className = 'still'; i.src = m.c.toDataURL('image/webp', .92); m.el.prepend(i); } moving = was; });
addEventListener('afterprint', () => { html.classList.remove('paper'); $$('.live .still').forEach(i => i.remove()); const n = cur; cur = -1; scenes.forEach(s => s.classList.remove('on')); show(n, { instant: true, quiet: true }); });

/* ---------- start ---------- */
if (q.has('still')) moving = false; const at = scenes.findIndex(s => s.id === location.hash.slice(1)); scenes.forEach(s => { s.inert = true; }); words(); look(); show(Math.max(0, at), { instant: true, quiet: true }); river.warm(moving ? 160 : 0); river.draw(); requestAnimationFrame(frame);
addEventListener('hashchange', () => { const i = scenes.findIndex(s => s.id === location.hash.slice(1)); if (i >= 0) show(i); }); if (at < 0 && moving && !q.has('nofilm')) film(); document.fonts?.ready.then(() => resize()); window.deck = { show, next, prev, hooks, river, scenes };
}
