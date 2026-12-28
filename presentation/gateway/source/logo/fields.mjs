// packs the solved flow (travel time, stream function, water mask) into small binary fields for the live marks
import fs from 'fs'; const d = import.meta.dirname, F = JSON.parse(fs.readFileSync(d + '/flow.json')), out = {};
for (const k of ['fors', 'kalla']) { const f = F[k], N = f.N, M = N / 2, tm = Math.max(...f.tau), pm = Math.max(...f.psi), a = new Uint16Array(M * M * 2);
  for (let j = 0; j < M; j++) for (let i = 0; i < M; i++) { let t = 0, p = 0; for (const [x, y] of [[0, 0], [1, 0], [0, 1], [1, 1]]) { const s = (2 * j + y) * N + 2 * i + x; t += f.tau[s] / 4; p += f.psi[s] / 4; } a[(j * M + i) * 2] = Math.round(t / tm * 65535); a[(j * M + i) * 2 + 1] = Math.round(p / pm * 65535); }
  out[k] = { n: M, a: f.A, b: f.B, tm, pm, d: Buffer.from(a.buffer).toString('base64') }; console.log(k, 'tau', tm.toFixed(2), 'psi', pm, (out[k].d.length / 1024).toFixed(0) + ' KB'); }
fs.writeFileSync(d + '/fields.json', JSON.stringify(out));
