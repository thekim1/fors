// Final geometry: exact constant-radius rounding with Clipper, then a compact Bezier fit with paper.js.
const SC = 1e5;
G.poly = (p, step = .12) => { // flatten to a dense polygon, keep corners
  const pts = []; for (const c of p.curves) { const n = Math.max(2, Math.ceil(c.length / step)); for (let i = 0; i < n; i++) { const q = c.getPointAtTime(i / n); pts.push({ X: Math.round(q.x * SC), Y: Math.round(q.y * SC) }); } } return pts;
};
G.offset = (polys, d) => { const co = new ClipperLib.ClipperOffset(2, .0008 * SC), out = new ClipperLib.Paths(); co.AddPaths(polys, ClipperLib.JoinType.jtRound, ClipperLib.EndType.etClosedPolygon); co.Execute(out, d * SC); return out; };
G.fit = (poly, tol) => { // smooth closed curve through the polygon; the shape has no corners left, so a closed smooth fit works
  let pts = poly.map(p => new paper.Point(p.X / SC, p.Y / SC));
  // resample evenly
  const raw = new paper.Path({ segments: pts, closed: true }), L = raw.length, n = Math.round(L / .22), ev = [];
  for (let i = 0; i < n; i++) ev.push(raw.getPointAt(Math.min(L * i / n, L - 1e-4)));
  const s = new paper.Path({ segments: ev, closed: true }); s.simplify(tol); if (s.area < 0) s.reverse(); return s;
};
G.stones = (channels, { r = 15.5, round = 2, tol = .0006 } = {}) => {
  const { stones } = G.cut(channels, { r, corner: 0 });
  return stones.map(p => { const op = G.offset(G.offset([G.poly(p)], -round), round); op.sort((a, b) => Math.abs(ClipperLib.Clipper.Area(b)) - Math.abs(ClipperLib.Clipper.Area(a))); return G.fit(op[0], tol); });
};
G.data = (stones, dec = 2) => stones.map(p => {
  const f = v => +v.toFixed(dec); let d = `M${f(p.firstSegment.point.x)} ${f(p.firstSegment.point.y)}`;
  for (const c of p.curves) { const a = c.point1.add(c.handle1), b = c.point2.add(c.handle2), e = c.point2; d += `C${f(a.x)} ${f(a.y)} ${f(b.x)} ${f(b.y)} ${f(e.x)} ${f(e.y)}`; }
  return d + 'Z';
});
// Curvature-continuous centreline: sample, then smooth along the arc length with a Gaussian (sigma in units).
G.smooth = (d, sigma = 2.6) => {
  const c = new paper.Path(d), L = c.length, st = .25, n = Math.round(L / st), p = [];
  for (let i = 0; i <= n; i++) p.push(c.getPointAt(Math.min(L * i / n, L - 1e-4)));
  const R = Math.ceil(sigma * 3 / st), k = []; let sum = 0; for (let j = -R; j <= R; j++) { const w = Math.exp(-.5 * (j * st / sigma) ** 2); k.push(w); sum += w; }
  const at = i => i < 0 ? p[0].multiply(2).subtract(p[Math.min(n, -i)]) : i > n ? p[n].multiply(2).subtract(p[Math.max(0, 2 * n - i)]) : p[i];
  const q = p.map((_, i) => { let x = 0, y = 0; for (let j = -R; j <= R; j++) { const a = at(i + j), w = k[j + R] / sum; x += a.x * w; y += a.y * w; } return new paper.Point(x, y); });
  const s = new paper.Path(q); s.simplify(.0002); return s.pathData;
};
