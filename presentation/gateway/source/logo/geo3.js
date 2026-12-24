// Final pipeline: dense polygons -> exact booleans and constant-radius rounding (Clipper) -> curvature smoothing -> compact Bezier fit.
const CL = ClipperLib, area = p => CL.Clipper.Area(p);
const G3 = {};
G3.toClip = pts => pts.map(p => ({ X: Math.round(p.x * SC), Y: Math.round(p.y * SC) }));
G3.channel = (d, width, sig) => { // polygon of a channel with varying width, dense
  const c = new paper.Path(sig ? G.smooth(d, sig) : d), L = c.length, n = Math.round(L / .1), l = [], r = [];
  for (let i = 0; i <= n; i++) { const o = Math.min(L * i / n, L - 1e-4), q = c.getPointAt(o), m = c.getNormalAt(o), w = width(q, i / n) / 2; l.push(q.add(m.multiply(w))); r.unshift(q.subtract(m.multiply(w))); }
  return G3.toClip(l.concat(r));
};
G3.bool = (type, subj, clip) => { const c = new CL.Clipper(), out = new CL.Paths(); c.AddPaths(subj, CL.PolyType.ptSubject, true); if (clip) c.AddPaths(clip, CL.PolyType.ptClip, true); c.Execute(type, out, CL.PolyFillType.pftNonZero, CL.PolyFillType.pftNonZero); return out; };
G3.even = (pts, st) => { // resample a closed polygon evenly
  const n0 = pts.length, cum = [0]; for (let i = 0; i < n0; i++) { const a = pts[i], b = pts[(i + 1) % n0]; cum.push(cum[i] + Math.hypot(b.x - a.x, b.y - a.y)); }
  const L = cum[n0], n = Math.round(L / st), out = []; let j = 0;
  for (let i = 0; i < n; i++) { const o = L * i / n; while (cum[j + 1] < o) j++; const a = pts[j], b = pts[(j + 1) % n0], t = (o - cum[j]) / (cum[j + 1] - cum[j] || 1); out.push({ x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t }); }
  return out;
};
G3.soften = (pts, sig, st) => { const R = Math.ceil(3 * sig / st), k = []; let s = 0; for (let j = -R; j <= R; j++) { const w = Math.exp(-.5 * (j * st / sig) ** 2); k.push(w); s += w; }
  const n = pts.length; return pts.map((_, i) => { let x = 0, y = 0; for (let j = -R; j <= R; j++) { const p = pts[(i + j + n * 9) % n], w = k[j + R] / s; x += p.x * w; y += p.y * w; } return { x, y }; }); };
G3.fit = (pts, tol) => { // start in the middle of the flattest stretch so the seam is invisible
  const n = pts.length, turn = i => { const a = pts[(i - 8 + n) % n], b = pts[i], c = pts[(i + 8) % n]; return Math.abs(Math.atan2(c.y - b.y, c.x - b.x) - Math.atan2(b.y - a.y, b.x - a.x)); };
  let best = 0, bv = 9; for (let i = 0; i < n; i++) { const v = turn(i) + turn((i + 12) % n) + turn((i - 12 + n) % n); if (v < bv) { bv = v; best = i; } }
  const seg = []; for (let i = 0; i <= n; i += 2) seg.push(new paper.Point(pts[(best + i) % n].x, pts[(best + i) % n].y));
  if (seg[seg.length - 1].getDistance(seg[0]) > 1e-6) seg.push(seg[0].clone());
  const p = new paper.Path({ segments: seg, closed: false }); p.simplify(tol);
  const f = p.firstSegment, l = p.lastSegment; f.handleIn = l.handleIn; p.removeSegment(p.segments.length - 1); p.closed = true;
  // make the seam smooth
  const dir = f.handleOut.subtract(f.handleIn).normalize(); f.handleOut = dir.multiply(f.handleOut.length); f.handleIn = dir.multiply(-f.handleIn.length);
  return p;
};
G3.mark = (chs, o) => {
  const rock = [G.poly(G.squircle(64, o.r), .1)];
  let river = G3.bool(CL.ClipType.ctUnion, chs.map(([d, w]) => { const p = G3.channel(d, w, o.sig); return area(p) < 0 ? p.reverse() : p; }));
  river = G.offset(G.offset(river, o.inner), -o.inner); // round the inner corners where streams meet (stone tips are rounded below)
  const parts = G3.bool(CL.ClipType.ctDifference, rock, river).filter(p => Math.abs(area(p)) > 3 * SC * SC);
  const st = .06, polys = parts.map(p => { if (area(p) < 0) p.reverse(); const op = G.offset(G.offset([p], -o.round), o.round).sort((a, b) => Math.abs(area(b)) - Math.abs(area(a)))[0]; return G3.soften(G3.even(op.map(q => ({ x: q.X / SC, y: q.Y / SC })), st), o.soft, st); });
  polys.sort((a, b) => Math.min(...a.map(p => p.x)) - Math.min(...b.map(p => p.x)) || Math.min(...a.map(p => p.y)) - Math.min(...b.map(p => p.y)));
  return { polys, paths: polys.map(p => G3.fit(p, o.tol)) };
};
