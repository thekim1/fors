// Shared geometry for the Fors family marks. Runs in the browser with paper.js (paper-core).
// The mark: a squircle of bedrock (64 x 64) with a river cut through it, edge to edge. What is left are the stones.
const G = {};
G.setup = () => { paper.setup(new paper.Size(64, 64)); paper.settings.insertItems = false; };

// iOS-style continuous corner rounded rect (Bezier constants from the published analysis of UIBezierPath).
G.squircle = (s = 64, r = 15.5) => {
  const p = new paper.Path();
  const a = 1.528665 * r, k = [1.08849296, .86840694, .63149379, .37282383, .16905956, .07491139].map(v => v * r), m = .07491139 * r;
  const T = (x, y) => [x, y];
  const corner = (f) => { // top right corner in local coords (distance from right edge, distance from top)
    p.cubicCurveTo(f(k[0], 0), f(k[1], 0), f(k[2], k[5]));
    p.cubicCurveTo(f(k[3], k[4]), f(k[4], k[3]), f(k[5], k[2]));
    p.cubicCurveTo(f(0, k[1]), f(0, k[0]), f(0, a));
  };
  p.moveTo(a, 0); p.lineTo(s - a, 0); corner((dx, dy) => T(s - dx, dy));
  p.lineTo(s, s - a); corner((dx, dy) => T(s - dy, s - dx));
  p.lineTo(a, s); corner((dx, dy) => T(dx, s - dy));
  p.lineTo(0, a); corner((dx, dy) => T(dy, dx));
  p.closePath(); return p;
};

// A channel: centreline (SVG path) with a width that varies along its length. width = f(point, t) in units.
G.channel = (d, width, n = 90) => {
  const c = new paper.Path(d), L = c.length, left = [], right = [];
  for (let i = 0; i <= n; i++) {
    const o = Math.min(L * i / n, L - 1e-4), q = c.getPointAt(o), nn = c.getNormalAt(o), w = (typeof width === 'function' ? width(q, i / n) : width) / 2;
    left.push(q.add(nn.multiply(w))); right.unshift(q.subtract(nn.multiply(w)));
  }
  const l = new paper.Path(left), r = new paper.Path(right);
  l.simplify(.0008); r.simplify(.0008);
  l.join(r); l.closePath(); return l;
};

// Round the sharp corners of a path with radius-like distance d (curvature-aware, keeps smooth joints).
G.round = (path, d, pick = () => d) => {
  const out = new paper.Path(), segs = path.segments, N = segs.length;
  const sharp = segs.map(s => {
    const i = s.previous.curve ? s.previous.curve.getTangentAtTime(1) : null, o = s.curve.getTangentAtTime(0);
    return Math.abs(i.getDirectedAngle(o)) > 14;
  });
  const curves = path.curves.map(c => c.clone ? new paper.Curve(c.segment1.clone(), c.segment2.clone()) : c);
  for (let i = 0; i < N; i++) { // curve i goes from segment i to i+1
    const c = path.curves[i], len = c.length;
    const d0 = sharp[i] ? Math.min(pick(segs[i].point), len * .48) : 0, d1 = sharp[(i + 1) % N] ? Math.min(pick(segs[(i + 1) % N].point), len * .48) : 0;
    const t0 = d0 ? c.getTimeAt(d0) : 0, t1 = d1 ? c.getTimeAt(len - d1) : 1;
    const v = paper.Curve.getPart(c.getValues(), t0, t1);
    const A = new paper.Point(v[0], v[1]), B = new paper.Point(v[2], v[3]), C = new paper.Point(v[4], v[5]), D = new paper.Point(v[6], v[7]);
    if (!out.segments.length) out.moveTo(A);
    else if (d0) { // fillet from the last point to A through the corner
      const last = out.lastSegment.point, k = segs[i].point, h = .6;
      out.cubicCurveTo(last.add(k.subtract(last).multiply(h)), A.add(k.subtract(A).multiply(h)), A);
    }
    out.cubicCurveTo(B, C, D);
  }
  if (sharp[0]) { const last = out.lastSegment.point, f = out.firstSegment.point, k = segs[0].point, h = .6;
    out.cubicCurveTo(last.add(k.subtract(last).multiply(h)), f.add(k.subtract(f).multiply(h)), f); }
  out.closePath(); return out;
};

G.cut = (channels, { r = 15.5, corner = 1.6 } = {}) => {
  let rock = G.squircle(64, r), river = channels[0];
  for (const c of channels.slice(1)) river = river.unite(c);
  const left = rock.subtract(river), parts = (left.children ? [...left.children] : [left]).filter(p => Math.abs(p.area) > 2);
  parts.sort((a, b) => a.bounds.x - b.bounds.x || a.bounds.y - b.bounds.y);
  const stones = parts.map(p => { p = p.clone(); if (p.area < 0) p.reverse(); return corner ? G.round(p, corner) : p; });
  return { stones, river: river.intersect(rock) };
};
