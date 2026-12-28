// Potential flow through the marks. psi = stream function (constant on every stone), phi = potential (its conjugate).
import fs from 'fs';
const dir = import.meta.dirname, M = JSON.parse(fs.readFileSync(dir + '/marks.json'));
const N = 256, A = -6, B = 70, h = (B - A) / N; // cell centres
const inside = (poly, x, y) => { let c = false; for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) { const [xi, yi] = poly[i], [xj, yj] = poly[j]; if ((yi > y) !== (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) c = !c; } return c; };
function solve(name, rivers, stoneValue) {
  const id = (i, j) => j * N + i, X = i => A + (i + .5) * h, wet = new Uint8Array(N * N);
  for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) wet[id(i, j)] = rivers.reduce((a, r) => a ^ inside(r, X(i), X(j)), 0) ? 1 : 0;
  // label land components
  const lab = new Int16Array(N * N).fill(-1); let L = 0; const comps = [];
  for (let s = 0; s < N * N; s++) if (!wet[s] && lab[s] < 0) { const st = [s]; lab[s] = L; let n = 0, sx = 0, sy = 0; while (st.length) { const c = st.pop(), i = c % N, j = (c / N) | 0; n++; sx += X(i); sy += X(j); for (const [a, b] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) { const k = i + a, l = j + b; if (k < 0 || l < 0 || k >= N || l >= N) continue; const q = id(k, l); if (!wet[q] && lab[q] < 0) { lab[q] = L; st.push(q); } } } comps.push({ n, x: sx / n, y: sy / n }); L++; }
  const val = comps.map(stoneValue); console.log(name, 'land', comps.map((c, i) => `(${c.x.toFixed(0)},${c.y.toFixed(0)}) n=${c.n} -> ${typeof val[i] === 'function' ? 'f(y)' : val[i]}`).join('  '));
  const psi = new Float64Array(N * N); for (let s = 0; s < N * N; s++) { if (wet[s]) psi[s] = 1; else { const v = val[lab[s]]; psi[s] = typeof v === 'function' ? v(X((s / N) | 0)) : v; } }
  for (let it = 0; it < 6000; it++) { let mx = 0; for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) { const s = id(i, j); if (!wet[s]) continue; let sum = 0, c = 0; if (i > 0) { sum += psi[s - 1]; c++; } if (i < N - 1) { sum += psi[s + 1]; c++; } if (j > 0) { sum += psi[s - N]; c++; } if (j < N - 1) { sum += psi[s + N]; c++; } const d = 1.9 * (sum / c - psi[s]); psi[s] += d; if (Math.abs(d) > mx) mx = Math.abs(d); } if (mx < 1e-7) { console.log('psi iterations', it); break; } }
  // velocity on edges between wet cells, from psi at cell corners (averages): u = dpsi/dy, v = -dpsi/dx
  const P = (i, j) => psi[id(Math.max(0, Math.min(N - 1, i)), Math.max(0, Math.min(N - 1, j)))];
  const ue = (i, j) => (P(i, j + 1) + P(i + 1, j + 1) - P(i, j - 1) - P(i + 1, j - 1)) / 4, ve = (i, j) => -(P(i + 1, j) + P(i + 1, j + 1) - P(i - 1, j) - P(i - 1, j + 1)) / 4;
  // least squares: phi(i+1)-phi(i) = ue, conjugate gradient on the graph Laplacian
  const idx = []; const map = new Int32Array(N * N).fill(-1); for (let s = 0; s < N * N; s++) if (wet[s]) { map[s] = idx.length; idx.push(s); }
  const n = idx.length, bvec = new Float64Array(n), nb = []; for (let q = 0; q < n; q++) { const s = idx[q], i = s % N, j = (s / N) | 0, l = []; if (i < N - 1 && wet[s + 1]) { l.push(map[s + 1]); bvec[q] -= ue(i, j); } if (i > 0 && wet[s - 1]) { l.push(map[s - 1]); bvec[q] += ue(i - 1, j); } if (j < N - 1 && wet[s + N]) { l.push(map[s + N]); bvec[q] -= ve(i, j); } if (j > 0 && wet[s - N]) { l.push(map[s - N]); bvec[q] += ve(i, j - 1); } nb.push(l); }
  const Ax = (x, y) => { for (let q = 0; q < n; q++) { let a = nb[q].length * x[q]; for (const k of nb[q]) a -= x[k]; y[q] = a; } };
  let x = new Float64Array(n), r = bvec.slice(), p = r.slice(), Ap = new Float64Array(n), rs = r.reduce((a, v) => a + v * v, 0), it = 0; const rs0 = rs;
  for (; it < 8000 && rs > 1e-16 * rs0; it++) { Ax(p, Ap); let pa = 0; for (let q = 0; q < n; q++) pa += p[q] * Ap[q]; const al = rs / pa; let rn = 0; for (let q = 0; q < n; q++) { x[q] += al * p[q]; r[q] -= al * Ap[q]; rn += r[q] * r[q]; } const be = rn / rs; rs = rn; for (let q = 0; q < n; q++) p[q] = r[q] + be * p[q]; }
  const phi = new Float64Array(N * N), known = wet.slice(); for (let q = 0; q < n; q++) phi[idx[q]] = x[q];
  for (let e = 0; e < 14; e++) { const add = []; for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) { const s = id(i, j); if (known[s]) continue; let sm = 0, c = 0; for (let a = -1; a <= 1; a++) for (let b = -1; b <= 1; b++) { const k = i + a, l = j + b; if (k < 0 || l < 0 || k >= N || l >= N) continue; const q = id(k, l); if (known[q]) { sm += phi[q]; c++; } } if (c) add.push([s, sm / c]); } for (const [s, v] of add) { phi[s] = v; known[s] = 1; } }
  let lo = 1e9, hi = -1e9; for (const s of idx) { lo = Math.min(lo, phi[s]); hi = Math.max(hi, phi[s]); }
  for (let s = 0; s < N * N; s++) phi[s] = Math.max(lo, Math.min(hi, known[s] ? phi[s] : lo)) - lo;
  console.log('cg', it, 'wet', n, 'phi range', (hi - lo).toFixed(3));
  // travel time along each streamline: the pattern then moves with the real speed (faster where the streams have joined)
  const U = new Float64Array(N * N), V = new Float64Array(N * N); for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) { const s = id(i, j); U[s] = (P(i, j + 1) - P(i, j - 1)) / (2 * h) * 9; V[s] = -(P(i + 1, j) - P(i - 1, j)) / (2 * h) * 9; }
  const bil = (f, x, y) => { let a = (x - A) / h - .5, b = (y - A) / h - .5; a = Math.min(Math.max(a, 0), N - 1.001); b = Math.min(Math.max(b, 0), N - 1.001); const i = a | 0, j = b | 0, u = a - i, v = b - j; return (f[id(i, j)] * (1 - u) + f[id(i + 1, j)] * u) * (1 - v) + (f[id(i, j + 1)] * (1 - u) + f[id(i + 1, j + 1)] * u) * v; };
  // the direction in which phi grows is upstream or downstream depending on the sign convention: flow goes along (U,V)
  const tau = new Float64Array(N * N), okT = new Uint8Array(N * N); const src = name === 'kalla' ? [18.6, 32] : null;
  for (const s of idx) { let x = X(s % N), y = X((s / N) | 0), T = 0, st = .12, ended = false; for (let e = 0; e < 2600; e++) { const u = bil(U, x, y), v = bil(V, x, y), m = Math.max(.12, Math.hypot(u, v)); const xm = x - u / m * st / 2, ym = y - v / m * st / 2; const u2 = bil(U, xm, ym), v2 = bil(V, xm, ym), m2 = Math.max(.12, Math.hypot(u2, v2)); x -= u2 / m2 * st; y -= v2 / m2 * st; T += st / 9 / Math.min(m2, 3.2); if (x < A + h || y < A + h || x > B - h || y > B - h || (src && Math.hypot(x - src[0], y - src[1]) < 2.6)) { ended = true; break; } } tau[s] = T; okT[s] = ended ? 1 : 0; }
  const bad = idx.filter(s => !okT[s]).length; const kn = okT.slice(); for (let e = 0; e < 30; e++) { const add = []; for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) { const s = id(i, j); if (kn[s]) continue; let sm = 0, c = 0; for (let a = -1; a <= 1; a++) for (let b = -1; b <= 1; b++) { const k = i + a, l = j + b; if (k < 0 || l < 0 || k >= N || l >= N) continue; const q = id(k, l); if (kn[q]) { sm += tau[q]; c++; } } if (c) add.push([s, sm / c]); } for (const [s, v] of add) { tau[s] = v; kn[s] = 1; } }
  let tm = 0; for (const s of idx) if (okT[s]) tm = Math.max(tm, tau[s]); for (let s = 0; s < N * N; s++) if (!kn[s]) tau[s] = tm;
  const at = (x, y) => Math.hypot(bil(U, x, y), bil(V, x, y)).toFixed(2); console.log('tau max', tm.toFixed(2), 'unfinished', bad, name === 'fors' ? `speed: top inlet ${at(58, 10)}, middle inlet ${at(58, 32.5)}, bend ${at(24, 24)}, stem ${at(19, 57)}` : `speed: stem up ${at(22, 8)}, arm ${at(48, 15)}, stem down ${at(18.5, 58)}`);
  return { psi, phi, tau, wet, range: hi - lo };
}
const f = solve('fors', M.riverF, c => c.x < 30 ? 0 : c.y < 32 ? 1 : 2);
const k = solve('kalla', M.riverK, c => c.x < 18 ? (y => 4 * Math.min(1, Math.max(0, (y - 29.5) / 5))) : c.x > 50 && Math.abs(c.y - 32) < 9 ? 2 : c.y < 32 ? 1 : 3);
const out = {}; for (const [n, q] of [['fors', f], ['kalla', k]]) out[n] = { N, A, B, range: q.range, psi: Array.from(q.psi, v => +v.toFixed(5)), phi: Array.from(q.phi, v => +v.toFixed(5)), tau: Array.from(q.tau, v => +v.toFixed(5)), wet: Array.from(q.wet).join('') };
fs.writeFileSync(dir + '/flow.json', JSON.stringify(out)); console.log('flow.json', (fs.statSync(dir + '/flow.json').size / 1e6).toFixed(2), 'MB');
