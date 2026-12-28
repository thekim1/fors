// The river behind every scene. It solves the flow of water around the elements on the page (the stones) on a coarse grid
// and lets particles with long trails follow it. Nothing is prerendered: move or resize an element and the water finds a new way.
class River {
  static K = 52; // points per trail
  constructor(canvas) {
    this.c = canvas; this.gl = canvas.getContext('webgl2', { alpha: true, antialias: false, premultipliedAlpha: true, powerPreference: 'low-power' });
    this.speed = 2.1; this.turb = .5; this.dir = 1; this.push = 0; this.t = 0; this.stones = []; this.density = 1; this.fade = 1;
    this.ink = [.09, .09, .1]; this.accent = [.2, .27, .86]; this.glow = 0; this.level = 1;
    if (this.gl) this.#init(); this.resize();
  }
  get ok() { return !!this.gl; }
  #init() {
    const gl = this.gl, sh = (t, s) => { const o = gl.createShader(t); gl.shaderSource(o, s); gl.compileShader(o); if (!gl.getShaderParameter(o, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(o)); return o; };
    const p = this.p = gl.createProgram();
    gl.attachShader(p, sh(gl.VERTEX_SHADER, `#version 300 es
precision highp float; precision highp sampler2D;
uniform sampler2D H; uniform vec2 R; uniform int K, head; uniform float px;
out vec2 q; flat out vec4 s; flat out float w; out float v;
vec4 at(int k){ return texelFetch(H, ivec2(gl_InstanceID, (head - clamp(k,0,K-1) + K) % K), 0); }
void main(){
  int k = gl_VertexID >> 1; float side = float(gl_VertexID & 1)*2.-1.;
  s = texelFetch(H, ivec2(gl_InstanceID, K), 0);
  vec4 a = at(k); vec2 d = at(k-1).xy - at(k+1).xy; float l = length(d); d = l > 1e-4 ? d/l : vec2(1,0);
  float f = float(k)/float(K-1); bool silk = s.x < .1;
  w = (silk ? mix(10., 34., s.y) : mix(.9, 2.3, s.y*s.y)) * mix(1., .4, f);
  float half_ = w*.5 + 1./px; q = vec2(f, side*half_); v = a.z;
  vec2 pos = a.xy + vec2(-d.y, d.x)*side*half_;
  gl_Position = vec4(pos/R*2.-1., 0, 1); gl_Position.y *= -1.;
}`));
    gl.attachShader(p, sh(gl.FRAGMENT_SHADER, `#version 300 es
precision highp float; in vec2 q; flat in vec4 s; flat in float w; in float v; out vec4 o;
uniform vec3 ink, accent; uniform float px, level, glow;
void main(){
  float f = q.x, e = clamp((w*.5 - abs(q.y))*px + .5, 0., 1.); bool silk = s.x < .1;
  if (silk) e = pow(clamp(1. - abs(q.y)/(w*.5), 0., 1.), 1.4);
  float fast = smoothstep(1.05, 3.1, v), hue = clamp(step(.74, s.z)*.9 + fast, 0., 1.);
  float a = e * smoothstep(0., silk ? .42 : .05, f) * pow(1.-f, silk ? 1.7 : 1.3) * (silk ? 1.7 : 1.) * s.w * (silk ? mix(.035, .16, fast) : mix(.2, .8, max(fast, hue*.4)));
  vec3 c = mix(ink, accent, hue); c = mix(c, vec3(1), glow*fast*.35);
  a *= level; o = vec4(c*a, a);
}`));
    gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
    this.u = Object.fromEntries(['H', 'R', 'K', 'head', 'px', 'ink', 'accent', 'level', 'glow'].map(n => [n, gl.getUniformLocation(p, n)]));
    this.tex = gl.createTexture(); this.vao = gl.createVertexArray(); gl.enable(gl.BLEND);
  }
  resize() {
    const r = this.c.getBoundingClientRect(), z = this.z = Math.max(1, Math.min(r.width / 1600, r.height / 900)), W = this.W = Math.max(1, r.width / z), H = this.H = Math.max(1, r.height / z); this.px = Math.min(devicePixelRatio || 1, 2) * z; // z: the same river, larger, on a large screen
    this.c.width = Math.round(W * this.px); this.c.height = Math.round(H * this.px);
    this.s = Math.min(15, Math.max(7, Math.sqrt(W * H / 15000))); const nx = this.nx = Math.ceil(W / this.s), ny = this.ny = Math.ceil(H / this.s);
    this.psi = new Float32Array(nx * ny); this.lab = new Int16Array(nx * ny).fill(-1); this.U = new Float32Array(nx * ny); this.V = new Float32Array(nx * ny);
    for (let j = 0; j < ny; j++) this.psi.fill((j + .5) / ny, j * nx, j * nx + nx);
    const N = this.N = Math.round(Math.min(1700, Math.max(300, W * H / 1250)) * this.density), K = River.K; this.h = new Float32Array(N * (K + 1) * 4); this.age = new Float32Array(N); this.life = new Float32Array(N); this.head = 0;
    for (let i = 0; i < N; i++) { const o = (N * K + i) * 4; this.h[o] = Math.random(); this.h[o + 1] = Math.random(); this.h[o + 2] = Math.random(); this.#born(i, true); }
    if (this.gl) { const gl = this.gl; gl.bindTexture(gl.TEXTURE_2D, this.tex); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, N, K + 1, 0, gl.RGBA, gl.FLOAT, null); for (const k of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, k, gl.NEAREST); }
    this.settle = 90; this.cp = []; this.nc = 0; this.lk = []; this.key = null;
  }
  #born(i, any) {
    const { N, h, W, H } = this, K = River.K; let x = 0, y = 0;
    for (let k = 0; k < 6; k++) { x = Math.random() * (W + 260); y = Math.random() * H; if (!this.#solid(x, y)) break; }
    for (let k = 0; k < K; k++) { const o = (k * N + i) * 4; h[o] = x; h[o + 1] = y; h[o + 2] = 0; }
    this.age[i] = any ? Math.random() * 260 : 0; this.life[i] = 170 + Math.random() * 260;
  }
  #solid(x, y) { const i = Math.min(this.nx - 1, Math.max(0, (x / this.s) | 0)), j = Math.min(this.ny - 1, Math.max(0, (y / this.s) | 0)); return this.lab[j * this.nx + i] >= 0; }
  /** stones: [x, y, w, h, radius] in CSS pixels */
  setStones(css) { const list = css.map(r => r.map(v => v / this.z)), key = list.map(r => r.map(Math.round).join()).join(';'); if (key === this.key) return; this.key = key; this.stones = list; this.#raster(); this.settle = 90; }
  #raster() {
    const { nx, ny, s, lab } = this; lab.fill(-1);
    for (const [x, y, w, h, r] of this.stones) { const cx = x + w / 2, cy = y + h / 2, hw = w / 2, hh = h / 2, rr = Math.min(r, hw, hh);
      for (let j = Math.max(0, Math.floor(y / s)); j <= Math.min(ny - 1, Math.floor((y + h) / s)); j++) for (let i = Math.max(0, Math.floor(x / s)); i <= Math.min(nx - 1, Math.floor((x + w) / s)); i++) {
        const dx = Math.max(Math.abs((i + .5) * s - cx) - hw + rr, 0), dy = Math.max(Math.abs((j + .5) * s - cy) - hh + rr, 0); if (dx * dx + dy * dy <= rr * rr + 1e-3) lab[j * nx + i] = 0; } }
    const st = []; let n = 0; const fix = []; // each group of touching stones has one value of psi; NaN = floating
    const seen = this.seen && this.seen.length === lab.length ? this.seen.fill(0) : (this.seen = new Uint8Array(lab.length));
    for (let k = 0; k < lab.length; k++) if (lab[k] >= 0 && !seen[k]) { let top = false, bot = false, sum = 0, c = 0; st.push(k); seen[k] = 1;
      while (st.length) { const q = st.pop(), i = q % nx, j = (q / nx) | 0; lab[q] = n; sum += this.psi[q]; c++; if (j === 0) top = true; if (j === ny - 1) bot = true;
        if (i > 0 && lab[q - 1] >= 0 && !seen[q - 1]) { seen[q - 1] = 1; st.push(q - 1); } if (i < nx - 1 && lab[q + 1] >= 0 && !seen[q + 1]) { seen[q + 1] = 1; st.push(q + 1); }
        if (j > 0 && lab[q - nx] >= 0 && !seen[q - nx]) { seen[q - nx] = 1; st.push(q - nx); } if (j < ny - 1 && lab[q + nx] >= 0 && !seen[q + nx]) { seen[q + nx] = 1; st.push(q + nx); } }
      fix[n] = top && !bot ? 0 : bot && !top ? 1 : NaN; this.cp[n] = Number.isNaN(fix[n]) ? sum / c : fix[n]; n++; }
    this.nc = n; this.fix = fix;
    const lk = this.lk = []; for (let j = 0; j < ny; j++) for (let i = 0; i < nx; i++) { const k = j * nx + i, l = lab[k]; if (l < 0 || !Number.isNaN(fix[l])) continue; // water cells that touch a floating stone
      if (i > 0 && lab[k - 1] < 0) lk.push(k - 1, l); if (i < nx - 1 && lab[k + 1] < 0) lk.push(k + 1, l); if (j > 0 && lab[k - nx] < 0) lk.push(k - nx, l); if (j < ny - 1 && lab[k + nx] < 0) lk.push(k + nx, l); }
  }
  #solve(iter) {
    const { nx, ny, psi, lab, nc, cp, lk } = this, om = 1.86, sum = new Float64Array(nc), cnt = new Int32Array(nc);
    for (let it = 0; it < iter; it++) {
      for (let j = 0; j < ny; j++) for (let i = 0, k = j * nx; i < nx; i++, k++) { if (lab[k] >= 0) continue; const c = psi[k]; let a = 0, l;
        if (i > 0) { l = lab[k - 1]; if (l >= 0) a += cp[l]; else a += psi[k - 1]; } else a += c;
        if (i < nx - 1) { l = lab[k + 1]; if (l >= 0) a += cp[l]; else a += psi[k + 1]; } else a += c;
        if (j > 0) { l = lab[k - nx]; if (l >= 0) a += cp[l]; else a += psi[k - nx]; }
        if (j < ny - 1) { l = lab[k + nx]; if (l >= 0) a += cp[l]; else a += psi[k + nx]; } else a += 1;
        psi[k] = c + om * (a * .25 - c); }
      sum.fill(0); cnt.fill(0); for (let q = 0; q < lk.length; q += 2) { sum[lk[q + 1]] += psi[lk[q]]; cnt[lk[q + 1]]++; } // a stone takes the mean of the water around it: no net circulation
      for (let n = 0; n < nc; n++) if (cnt[n]) cp[n] += (sum[n] / cnt[n] - cp[n]) * 1.7; }
    for (let k = 0; k < psi.length; k++) if (lab[k] >= 0) psi[k] = cp[lab[k]];
    const { U, V } = this, q = ny; // open water has speed 1
    for (let j = 0; j < ny; j++) for (let i = 0, k = j * nx; i < nx; i++, k++) { const u = j > 0 ? psi[k - nx] : 0, d = j < ny - 1 ? psi[k + nx] : 1, l = i > 0 ? psi[k - 1] : psi[k], r = i < nx - 1 ? psi[k + 1] : psi[k];
      U[k] = -(d - u) * q * (j > 0 && j < ny - 1 ? .5 : 1 / 1.5); V[k] = (r - l) * q * .5; }
  }
  #vel(x, y, o) {
    const { nx, ny, s, U, V } = this; let a = x / s - .5, b = y / s - .5; a = a < 0 ? 0 : a > nx - 1.01 ? nx - 1.01 : a; b = b < 0 ? 0 : b > ny - 1.01 ? ny - 1.01 : b; const i = a | 0, j = b | 0, u = a - i, v = b - j, k = j * nx + i, w0 = (1 - u) * (1 - v), w1 = u * (1 - v), w2 = (1 - u) * v, w3 = u * v;
    o[0] = U[k] * w0 + U[k + 1] * w1 + U[k + nx] * w2 + U[k + nx + 1] * w3; o[1] = V[k] * w0 + V[k + 1] * w1 + V[k + nx] * w2 + V[k + nx + 1] * w3;
  }
  step(dt = 1) {
    if (this.settle > 0) { this.#solve(this.settle > 60 ? 26 : 12); this.settle--; }
    const { N, h, W, H, age, life } = this, K = River.K, prev = this.head, head = this.head = (this.head + 1) % K, o = this.o ??= [0, 0], t = (this.t += dt / 60);
    this.push *= Math.pow(.955, dt); const sp = this.speed * (this.dir + this.push) * dt, tb = this.turb * .55, L = 1 / 130;
    for (let i = 0; i < N; i++) {
      const a = (prev * N + i) * 4, b = (head * N + i) * 4; let x = h[a], y = h[a + 1]; age[i] += dt;
      this.#vel(x, y, o); let m = Math.hypot(o[0], o[1]), u = o[0], v = o[1];
      if (tb) { const c1 = Math.sin(x * L + t * .9 + Math.sin(y * L * 1.7 - t * .5) * 1.3), c2 = Math.cos(y * L * 1.3 + t * .7 + Math.sin(x * L * .9 + t * .4)), g = Math.min(1, m * 1.2) * tb; u += c2 * g; v += c1 * g; }
      const lim = m > 5 ? 5 / m : 1; this.#vel(x + u * sp * lim * .5, y + v * sp * lim * .5, o); u += (o[0] - u) * .5; v += (o[1] - v) * .5; x += u * sp * lim; y += v * sp * lim;
      h[b] = x; h[b + 1] = y; h[b + 2] = m * Math.abs(this.dir + this.push * .5); const f = Math.min(1, age[i] / 40, Math.max(0, (life[i] - age[i]) / 50)); h[(K * N + i) * 4 + 3] = f;
      if (age[i] > life[i] || x < -260 || x > W + 300 || y < -30 || y > H + 30 || (m < .02 && this.#solid(x, y))) this.#born(i);
    }
  }
  draw() {
    const gl = this.gl; if (!gl) return; const { u, N, W, H } = this, K = River.K;
    gl.viewport(0, 0, this.c.width, this.c.height); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); gl.useProgram(this.p); gl.bindVertexArray(this.vao);
    gl.bindTexture(gl.TEXTURE_2D, this.tex); gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, N, K + 1, gl.RGBA, gl.FLOAT, this.h);
    gl.uniform1i(u.H, 0); gl.uniform2f(u.R, W, H); gl.uniform1i(u.K, K); gl.uniform1i(u.head, this.head); gl.uniform1f(u.px, this.px); gl.uniform3fv(u.ink, this.ink); gl.uniform3fv(u.accent, this.accent); gl.uniform1f(u.level, this.level * this.fade); gl.uniform1f(u.glow, this.glow);
    gl.blendFunc(gl.ONE, this.glow ? gl.ONE_MINUS_SRC_ALPHA : gl.ONE_MINUS_SRC_ALPHA); gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, K * 2, N);
  }
  /** Jump ahead without drawing: for a still picture, or so the first frame already has trails. */
  warm(n = 60) { for (let i = 0; i < n; i++) this.step(1); }
}
