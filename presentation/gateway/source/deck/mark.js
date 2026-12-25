// A live mark: 3D stones (rendered in Blender) over water that follows the solved flow through the mark.
class LiveMark {
  static FS = `#version 300 es
precision highp float; precision highp sampler2D; in vec2 uv; out vec4 o;
uniform sampler2D F; uniform vec4 m; uniform float t, fine; uniform vec3 c0,c1,c2,c3,c4;
float h(vec2 p){ p = fract(p*vec2(.1031,.1030)); p += dot(p, p.yx+33.33); return fract((p.x+p.y)*p.x); }
float n(vec2 p){ vec2 i = floor(p), f = fract(p); f = f*f*f*(f*(f*6.-15.)+10.); return mix(mix(h(i),h(i+vec2(1,0)),f.x), mix(h(i+vec2(0,1)),h(i+vec2(1,1)),f.x), f.y); }
float f2(vec2 p){ return (n(p)*.62 + n(p*2.03+17.)*.38); }
float s(float a, float b, float x){ x = clamp((x-a)/(b-a),0.,1.); return x*x*(3.-2.*x); }
// cubic sampling: the flow map is small, and straight interpolation would show as steps along the banks
vec2 map(vec2 u){ vec2 N = vec2(textureSize(F,0)); u = u*N - .5; vec2 i = floor(u), f = u-i, a = 1.-f; vec2 w0 = a*a*a/6., w1 = (4.-6.*f*f+3.*f*f*f)/6., w3 = f*f*f/6., w2 = 1.-w0-w1-w3, g0 = w0+w1, g1 = w2+w3; vec4 h = vec4(i-.5+w1/g0, i+1.5+w3/g1)/N.xyxy;
  return g0.y*(g0.x*texture(F,h.xy).rg + g1.x*texture(F,h.zy).rg) + g1.y*(g0.x*texture(F,h.xw).rg + g1.x*texture(F,h.zw).rg); }
void main(){
  vec2 q = map((uv*64.-m.x)/(m.y-m.x)); float P = q.x*m.z, S = q.y*m.w, x = P - t*1.5;
  // streaks keep their width in pixels: coarser on a small mark, and they melt together where the flow is squeezed below a pixel
  float d = clamp(fine*1.05, .3, 1.), g = length(vec2(dFdx(S), dFdy(S))), a1 = 1.-s(.42,1.1,g*19.*d), a2 = 1.-s(.42,1.1,g*42.*d);
  float silk = mix(.5, f2(vec2(x*.42, S*17.*d+3.1)), a1), silk2 = mix(.5, n(vec2(x*.9, S*40.*d+9.4)), fine*a2), swell = f2(vec2(x*1.7+t*.2, S*3.4+6.6));
  float w1 = mix(.7, f2(vec2(x*.75, S*19.*d+21.7)), a1), w2 = mix(.5, n(vec2(x*1.5, S*44.*d+15.4)), a2);
  float mid = mix(.8, 1. - s(.16, .5, abs(fract(S)-.5)), 1.-s(.08,.4,g*4.));
  float foam = clamp(s(.60,.80,w1)*.95 + s(.72,.92,w2)*.55*fine, 0., 1.);
  float k = mid*.34 + (silk-.28)*1.0 + (silk2-.5)*.4 + (swell-.5)*.22;
  vec3 c = k < .26 ? mix(c0,c1,clamp(k/.26,0.,1.)) : k < .56 ? mix(c1,c2,(k-.26)/.3) : k < .8 ? mix(c2,c3,(k-.56)/.24) : mix(c3,c4,clamp((k-.8)/.2,0.,1.));
  o = vec4(mix(c, vec3(.95,.96,1.), foam*.85), 1.);
}`;
  static TINT = { fors: ['#0A1046', '#1C2A96', '#3446DB', '#5A6DF5', '#B4BEFF'], kalla: ['#03201F', '#0A4F4C', '#0F827C', '#35BDB2', '#B2F2EA'] };
  constructor(el) {
    this.el = el; const k = this.k = el.dataset.mark, f = this.f = ASSETS.fields[k], c = this.c = document.createElement('canvas'), i = new Image(); i.src = ASSETS.img['stones-' + k]; i.alt = '';
    el.append(c, i); this.t = 20 + Math.random() * 9; const gl = this.gl = c.getContext('webgl2', { alpha: false, antialias: false }); if (!gl) { c.style.background = `linear-gradient(200deg, ${LiveMark.TINT[k][3]}, ${LiveMark.TINT[k][1]})`; return; }
    const sh = (t, s) => { const o = gl.createShader(t); gl.shaderSource(o, s); gl.compileShader(o); if (!gl.getShaderParameter(o, gl.COMPILE_STATUS)) console.error(gl.getShaderInfoLog(o)); return o; }, p = gl.createProgram();
    gl.attachShader(p, sh(gl.VERTEX_SHADER, `#version 300 es\nout vec2 uv; void main(){ uv = vec2(gl_VertexID & 1, gl_VertexID >> 1); gl_Position = vec4(uv*2.-1., 0, 1); uv.y = 1.-uv.y; }`)); gl.attachShader(p, sh(gl.FRAGMENT_SHADER, LiveMark.FS)); gl.linkProgram(p); gl.useProgram(p);
    this.u = n => gl.getUniformLocation(p, n); const raw = Uint8Array.from(atob(f.d), x => x.charCodeAt(0)), a = new Uint16Array(raw.buffer), fl = Float32Array.from(a, v => v / 65535);
    gl.bindTexture(gl.TEXTURE_2D, gl.createTexture()); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RG16F, f.n, f.n, 0, gl.RG, gl.FLOAT, fl); for (const [a, b] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, a, b);
    gl.uniform4f(this.u('m'), f.a, f.b, f.tm, f.pm); LiveMark.TINT[k].forEach((h, i) => gl.uniform3f(this.u('c' + i), ...[1, 3, 5].map(j => parseInt(h.slice(j, j + 2), 16) / 255))); this.ut = this.u('t'); this.uf = this.u('fine');
  }
  draw(dt) {
    const { gl, c } = this; if (!gl) return; const w = this.el.clientWidth, s = Math.max(1, Math.round(w * Math.min(devicePixelRatio || 1, 2))); if (!w) return;
    if (c.width !== s) { c.width = c.height = s; gl.viewport(0, 0, s, s); } this.t += dt; gl.uniform1f(this.ut, this.t); gl.uniform1f(this.uf, Math.min(1, s / 520)); gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
  }
}
