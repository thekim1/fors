import bpy, json, math, sys, os, numpy as np
from mathutils import Vector, Matrix, geometry
a = sys.argv[sys.argv.index('--') + 1:]
opt = dict(x.split('=', 1) for x in a)
DATA, OUT = opt['data'], opt['out']
W, H, SPP = int(opt.get('w', 640)), int(opt.get('h', 360)), int(opt.get('spp', 32))
MARK = opt.get('mark', 'fors'); FPS = 30; N = int(opt.get('n', 210))
rings = json.load(open(os.path.join(DATA, 'rings.json')))[MARK]; flow = json.load(open(os.path.join(DATA, 'flow.json')))[MARK]
bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
STONE_TOP, WATER = 0.0, -3.4

def cdt(points2, edges):
    r = geometry.delaunay_2d_cdt([Vector(p) for p in points2], edges, [], 1, 1e-5, True)
    return r[0], r[2], r[3]
def mesh(name, verts, faces, mat):
    me = bpy.data.meshes.new(name); me.from_pydata(verts, [], faces); me.materials.append(mat); me.shade_smooth()
    o = bpy.data.objects.new(name, me); sc.collection.objects.link(o); return o
def mat(name):
    m = bpy.data.materials.new(name); 
    if not m.node_tree: m.use_nodes = True
    nt = m.node_tree; nt.nodes.clear(); return m, nt
def lin(h): 
    c = [int(h[i:i+2], 16) / 255 for i in (1, 3, 5)]; return tuple((v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4) for v in c) + (1,)
class NT:
    def __init__(s, nt): s.nt = nt
    def __call__(s, t, _v=None, **inp):
        n = s.nt.nodes.new(t)
        for k, v in (_v or {}).items(): setattr(n, k, v)
        for k, v in inp.items():
            k2 = int(k[1:]) if k[0] == '_' and k[1:].isdigit() else k.replace('_', ' ')
            sock = n.inputs[k2]
            if isinstance(v, bpy.types.NodeSocket): s.nt.links.new(v, sock)
            else: sock.default_value = v
        return n
    def math(s, op, x, y=0.0, z=0.0, clamp=False): return s('ShaderNodeMath', {'operation': op, 'use_clamp': clamp}, _0=x, _1=y, _2=z).outputs[0]
    def ramp(s, x, stops, interp='EASE'):
        n = s.nt.nodes.new('ShaderNodeValToRGB'); s.nt.links.new(x, n.inputs[0]); r = n.color_ramp; r.interpolation = interp
        while len(r.elements) < len(stops): r.elements.new(.5)
        for e, (p, c) in zip(r.elements, stops): e.position = p; e.color = c if len(c) == 4 else (*c, 1)
        return n.outputs[0]

# stones -----------------------------------------------------------------
ms, nt = mat('stone'); n = NT(nt)
geo = n('ShaderNodeNewGeometry'); pos = geo.outputs['Position']; z = n('ShaderNodeSeparateXYZ', _0=pos).outputs['Z']
big = n('ShaderNodeTexNoise', _v={'noise_dimensions': '3D'}, Vector=pos, Scale=.11, Detail=3.0, Roughness=.5).outputs[0]
fine = n('ShaderNodeTexNoise', _v={'noise_dimensions': '3D'}, Vector=pos, Scale=2.6, Detail=6.0, Roughness=.62).outputs[0]
wet = n('ShaderNodeMapRange', _v={'interpolation_type': 'SMOOTHSTEP'}, Value=z, _1=WATER + 2.4, _2=WATER + .1, _3=0.0, _4=1.0).outputs[0]
rough = n.math('SUBTRACT', n.math('ADD', .40, n.math('MULTIPLY', n.math('SUBTRACT', fine, .5), .16)), n.math('MULTIPLY', wet, .24))
col = n.ramp(big, [(0.3, (.0085, .0085, .011)), (.7, (.021, .021, .026))])
bump = n('ShaderNodeBump', Strength=float(opt.get('sb', .05)), Distance=.3, Height=fine)
pb = n('ShaderNodeBsdfPrincipled', Base_Color=col, Roughness=rough, Normal=bump.outputs[0]); pb.inputs['Specular IOR Level'].default_value = .5
nt.links.new(pb.outputs[0], n('ShaderNodeOutputMaterial').inputs[0])
R = 2.7
def height(d): 
    k = min(d / R, 1.0); return STONE_TOP - R + R * math.sqrt(max(0, 1 - (1 - k) ** 2)) + .55 * (1 - math.exp(-max(0, d) / 7))
stones = []
for si, st in enumerate(rings):
    pts, edges, zs = [], [], []
    for r in st:
        for lp in r['loops']:
            b = len(pts); pts += [(p[0] - 32, 32 - p[1]) for p in lp]; zs += [height(r['d'])] * len(lp); edges += [(b + i, b + (i + 1) % len(lp)) for i in range(len(lp))]
    outer = len(st[0]['loops'][0])
    v2, faces, orig = cdt(pts, edges)
    zz = [zs[o[0]] if o else height(9) for o in orig]
    verts = [(v[0], v[1], q) for v, q in zip(v2, zz)]
    inv = {o: i for i, os_ in enumerate(orig) for o in os_}
    base = len(verts); ring = [inv[i] for i in range(outer)]
    verts += [(verts[i][0], verts[i][1], WATER - 3) for i in ring]
    faces = [tuple(f) for f in faces] + [(ring[i], ring[(i + 1) % outer], base + (i + 1) % outer, base + i) for i in range(outer)]
    o = mesh(f'stone{si}', verts, faces, ms); bpy.context.view_layer.objects.active = o; o.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT'); bpy.ops.mesh.normals_make_consistent(inside=False); bpy.ops.object.mode_set(mode='OBJECT'); o.select_set(False)
    stones.append(o)

# water ------------------------------------------------------------------
GN, A0, B0 = flow['N'], flow['A'], flow['B']; psi = np.array(flow['psi']).reshape(GN, GN); phi = np.array(flow['tau']).reshape(GN, GN)
def samp(f, x, y):
    u = (x - A0) / (B0 - A0) * GN - .5; v = (y - A0) / (B0 - A0) * GN - .5; u = min(max(u, 0), GN - 1.001); v = min(max(v, 0), GN - 1.001); i, j = int(u), int(v); fx, fy = u - i, v - j
    return (f[j, i] * (1 - fx) + f[j, i + 1] * fx) * (1 - fy) + (f[j + 1, i] * (1 - fx) + f[j + 1, i + 1] * fx) * fy
def sq(s=64, r=15.5, k=24):
    c = [v * r for v in (1.08849296, .86840694, .63149379, .37282383, .16905956, .07491139)]; e = 1.528665 * r
    segs = [((e, 0), (c[0], 0), (c[1], 0), (c[2], c[5])), ((c[2], c[5]), (c[3], c[4]), (c[4], c[3]), (c[5], c[2])), ((c[5], c[2]), (0, c[1]), (0, c[0]), (0, e))]
    q = []
    for g in segs:
        for i in range(k):
            t = i / k; q.append(tuple(sum(b * p[ax] for b, p in zip(((1-t)**3, 3*t*(1-t)**2, 3*t*t*(1-t), t**3), g)) for ax in (0, 1)))
    q.append((0, e)); tl = q[::-1]; out = []
    for f in (lambda p: (s - p[0], p[1]), lambda p: (s - p[1], s - p[0]), lambda p: (p[0], s - p[1]), lambda p: (p[1], p[0])): out += [f(p) for p in q]
    return out
edge = sq(); base_pts = [(p[0] - 32, 32 - p[1]) for p in edge]; ne = len(base_pts)
clean = [base_pts[0]]
for p in base_pts[1:]:
    if math.dist(p, clean[-1]) > .02: clean.append(p)
if math.dist(clean[0], clean[-1]) < .02: clean.pop()
ne = len(clean); g = [(x, y) for x in np.arange(-32, 32.01, .36) for y in np.arange(-32, 32.01, .36)]
cx, cy = np.array([p[0] for p in clean]), np.array([p[1] for p in clean])
def inside(x, y):
    x2, y2 = np.roll(cx, -1), np.roll(cy, -1); c = ((cy > y) != (y2 > y)) & (x < (x2 - cx) * (y - cy) / (y2 - cy + 1e-12) + cx); return c.sum() % 2 == 1
g = [p for p in g if inside(*p) and np.min((cx - p[0]) ** 2 + (cy - p[1]) ** 2) > .03]
v2, faces, orig = cdt(clean + g, [(i, (i + 1) % ne) for i in range(ne)])
verts = [(v[0], v[1], WATER) for v in v2]; inv = {o: i for i, os_ in enumerate(orig) for o in os_}; ring = [inv[i] for i in range(ne)]; b = len(verts); top = b
verts += [(verts[i][0], verts[i][1], WATER - 3) for i in ring]; faces = [tuple(f) for f in faces] + [(ring[i], ring[(i + 1) % ne], b + (i + 1) % ne, b + i) for i in range(ne)]
mw, nt = mat('water'); water = mesh('water', verts, faces, mw)
at = water.data.attributes.new('flow', 'FLOAT_VECTOR', 'POINT')
for i, v in enumerate(verts): at.data[i].vector = (samp(phi, v[0] + 32, 32 - v[1]), samp(psi, v[0] + 32, 32 - v[1]), 0)
n = NT(nt); fl = n('ShaderNodeSeparateXYZ', _0=n('ShaderNodeAttribute', {'attribute_name': 'flow'}).outputs['Vector'])
P, S = fl.outputs[0], fl.outputs[1]
T = nt.nodes.new('ShaderNodeValue'); T.name = 'time'; t = T.outputs[0]
def tex(kp, ks, speed, seed, detail=3.0, rough=.55, kt=.25):
    v = n('ShaderNodeCombineXYZ', X=n.math('SUBTRACT', n.math('MULTIPLY', P, kp), n.math('MULTIPLY', t, speed * kp)), Y=n.math('MULTIPLY', S, ks), Z=seed)
    return n('ShaderNodeTexNoise', {'noise_dimensions': '4D'}, Vector=v.outputs[0], W=n.math('MULTIPLY', t, kt), Scale=1.0, Detail=detail, Roughness=rough).outputs[0]
SPD = float(opt.get('speed', 1.5))
def band(x, lo, hi): return n('ShaderNodeMapRange', {'interpolation_type': 'SMOOTHSTEP'}, Value=x, _1=lo, _2=hi, _3=0.0, _4=1.0).outputs[0]
silk, silk2, swell, ripple = tex(.42, 17, SPD, 3.1, 2.5, .55, .10), tex(.9, 40, SPD, 9.4, 2.0, .5, .15), tex(1.7, 3.4, SPD, 6.6, 2.0, .5, .3), tex(3.6, 12, SPD, 7.7, 3.0, .5, .5)
white, white2 = tex(.75, 19, SPD, 21.7, 2.0, .45, .10), tex(1.5, 44, SPD, 15.4, 1.5, .5, .2)
h = n.math('ADD', n.math('ADD', n.math('MULTIPLY', swell, 1.0), n.math('MULTIPLY', ripple, .30)), n.math('MULTIPLY', silk, .34))
wall = n.math('ABSOLUTE', n.math('SUBTRACT', n.math('FRACT', S), .5))           # 0 mid-stream, .5 at a stone
mid = band(wall, .5, .16)
foam = n.math('ADD', n.math('MULTIPLY', band(white, .60, .76), .95), n.math('MULTIPLY', band(white2, .64, .80), .6), clamp=True)
tone = n.math('ADD', n.math('ADD', n.math('MULTIPLY', mid, .34), n.math('MULTIPLY', n.math('SUBTRACT', silk, .28), 1.05)), n.math('MULTIPLY', n.math('SUBTRACT', silk2, .5), .5))
TINT = {'blue': ('#05082B', '#141E78', '#3143DA', '#5468F2', '#A9B5FF'), 'teal': ('#03201F', '#0A4F4C', '#0F827C', '#2BB5AB', '#A6EFE6')}[opt.get('tint', 'blue')]
deep = n.ramp(tone, [(p, lin(c)) for p, c in zip((0.0, .26, .56, .8, 1.0), TINT)], 'LINEAR')
colr = n('ShaderNodeMix', {'data_type': 'RGBA'}); nt.links.new(foam, colr.inputs[0]); nt.links.new(deep, colr.inputs[6]); colr.inputs[7].default_value = lin('#F2F4FF')
bmp = n('ShaderNodeBump', Strength=float(opt.get('wb', .42)), Distance=.8, Height=h)
pb = n('ShaderNodeBsdfPrincipled', Base_Color=colr.outputs[2], Roughness=n.math('ADD', .12, n.math('MULTIPLY', foam, .4)), Normal=bmp.outputs[0], Emission_Color=colr.outputs[2])
pb.inputs['Emission Strength'].default_value = float(opt.get('em', .5)); pb.inputs['IOR'].default_value = 1.33
nt.links.new(pb.outputs[0], n('ShaderNodeOutputMaterial').inputs[0])
bpy.context.preferences.edit.keyframe_new_interpolation_type = 'LINEAR'
t.default_value = 0; t.keyframe_insert('default_value', frame=0); t.default_value = 20; t.keyframe_insert('default_value', frame=600)

# light ------------------------------------------------------------------
w = bpy.data.worlds.new('w'); sc.world = w
if not w.node_tree: w.use_nodes = True
nt = w.node_tree; nt.nodes.clear(); n = NT(nt)
env = n('ShaderNodeTexEnvironment'); env.image = bpy.data.images.load(os.path.join(bpy.utils.resource_path('LOCAL'), 'datafiles', 'studiolights', 'world', opt.get('hdr', 'studio') + '.exr'))
mp = n('ShaderNodeMapping'); mp.inputs['Rotation'].default_value = (0, 0, math.radians(float(opt.get('rot', 200)))); nt.links.new(n('ShaderNodeTexCoord').outputs['Generated'], mp.inputs[0]); nt.links.new(mp.outputs[0], env.inputs[0])
e1 = n('ShaderNodeBackground', Color=env.outputs[0], Strength=float(opt.get('env', .35))); e2 = n('ShaderNodeBackground', Color=lin('#0D0D0F'), Strength=1.0)
mx = n('ShaderNodeMixShader'); nt.links.new(n('ShaderNodeLightPath').outputs['Is Camera Ray'], mx.inputs[0]); nt.links.new(e1.outputs[0], mx.inputs[1]); nt.links.new(e2.outputs[0], mx.inputs[2]); nt.links.new(mx.outputs[0], n('ShaderNodeOutputWorld').inputs[0])
def lamp(name, loc, target, size, power, color):
    l = bpy.data.lights.new(name, 'AREA'); l.shape = 'RECTANGLE'; l.size, l.size_y = size; l.energy = power; l.color = color; o = bpy.data.objects.new(name, l); o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler(); sc.collection.objects.link(o); o.visible_camera = False; return o
K = float(opt.get('key', 1))
lamp('key', (-46, 58, 52), (0, 0, 0), (60, 16), 42000 * K, (.93, .95, 1)); lamp('rim', (70, -30, 26), (0, 0, -1), (12, 60), 16000 * K, (.55, .64, 1)); lamp('top', (0, 10, 90), (0, 0, 0), (50, 50), 9000 * K, (1, 1, 1))

# camera -----------------------------------------------------------------
cd = bpy.data.cameras.new('c'); cam = bpy.data.objects.new('c', cd); sc.collection.objects.link(cam); sc.camera = cam; cd.sensor_width = 36
def spline(keys, f):  # Catmull-Rom through (frame, values)
    ks = keys; f = min(max(f, ks[0][0]), ks[-1][0]); i = max(k for k in range(len(ks)) if ks[k][0] <= f); i = min(i, len(ks) - 2); t0, t1 = ks[i][0], ks[i + 1][0]; u = (f - t0) / (t1 - t0)
    def tan(j):
        if j == 0 or j == len(ks) - 1: return np.zeros(len(ks[0][1])) if (j == len(ks) - 1 or opt.get('still')) else (np.array(ks[1][1]) - np.array(ks[0][1])) / (ks[1][0] - ks[0][0])
        return (np.array(ks[j + 1][1]) - np.array(ks[j - 1][1])) / (ks[j + 1][0] - ks[j - 1][0])
    p0, p1 = np.array(ks[i][1], float), np.array(ks[i + 1][1], float); m0, m1 = tan(i) * (t1 - t0), tan(i + 1) * (t1 - t0); u2, u3 = u * u, u ** 3
    return (2 * u3 - 3 * u2 + 1) * p0 + (u3 - 2 * u2 + u) * m0 + (-2 * u3 + 3 * u2) * p1 + (u3 - u2) * m1
#        frame  look-at x,y,z      ln(dist)       azimuth elev  ln(focal)
L = math.log
KEYS = [(0,   (13.0, 16.2, -2.4,  L(19),   26,  5.5,  L(20))),
        (45,  (-1.0, 13.6, -2.8,  L(17.5), 16,  10,   L(20))),
        (84,  (-10.0, 5.0, -3.0,  L(23),   8,   31,   L(21))),
        (126, (-5.0, .5, -2.0,    L(70),   -34, 60,   L(32))),
        (178, (0, 0, 0,           L(380),  -80, 85,   L(74))),
        (209, (0, 0, 0,           L(537),  -90, 90,   L(85)))]
def pose(f):
    v = spline(KEYS, f * 209 / (N - 1)); look, dist, az, el, foc = Vector(v[0:3]), math.exp(v[3]), math.radians(v[4]), math.radians(min(v[5], 90)), math.exp(v[6])
    o = Vector((math.cos(el) * math.cos(az), math.cos(el) * math.sin(az), math.sin(el))); u2 = Vector((-math.sin(el) * math.cos(az), -math.sin(el) * math.sin(az), math.cos(el))); r = u2.cross(o); eye = look + o * dist
    return Matrix(((r.x, u2.x, o.x, eye.x), (r.y, u2.y, o.y, eye.y), (r.z, u2.z, o.z, eye.z), (0, 0, 0, 1))), foc, dist
prev = None
for f in range(N):
    M, foc, dist = pose(f); cam.rotation_mode = 'QUATERNION'; q = M.to_quaternion()
    if prev and prev.dot(q) < 0: q.negate()
    prev = q.copy(); cam.location = M.to_translation(); cam.rotation_quaternion = q; cd.lens = foc; cd.clip_end = 2000; cd.dof.use_dof = True; cd.dof.focus_distance = dist; cd.dof.aperture_fstop = .36 if f < N * .45 else .36 + (f - N * .45) * .06
    for o, p in ((cam, 'location'), (cam, 'rotation_quaternion'), (cd, 'lens')): o.keyframe_insert(p, frame=f)
    cd.dof.keyframe_insert('focus_distance', frame=f); cd.dof.keyframe_insert('aperture_fstop', frame=f)

# render -----------------------------------------------------------------
r = sc.render; r.engine = 'CYCLES'; r.resolution_x, r.resolution_y, r.resolution_percentage, r.fps = W, H, 100, FPS
cp = bpy.context.preferences.addons['cycles'].preferences; cp.compute_device_type = 'OPTIX'; cp.get_devices()
for dv in cp.devices: dv.use = dv.type == 'OPTIX'
c = sc.cycles; c.device = 'GPU'; c.samples = SPP; c.use_adaptive_sampling = True; c.adaptive_threshold = .02; c.use_denoising = True; c.denoiser = 'OPTIX'; c.max_bounces = 5; c.diffuse_bounces = 2; c.glossy_bounces = 3; c.sample_clamp_indirect = 4; c.sample_clamp_direct = 5
r.use_motion_blur = opt.get('mb', '0') == '1'; r.motion_blur_shutter = .4; r.use_persistent_data = True
sc.view_settings.view_transform = opt.get('view', 'Standard'); sc.view_settings.look = 'None'
sc.frame_start, sc.frame_end = 0, N - 1
r.image_settings.file_format = 'PNG'; r.image_settings.color_depth = '8'
if opt.get('save'): bpy.ops.wm.save_as_mainfile(filepath=opt['save'])
if opt.get('stones'):  # the stones alone, seen exactly from above, with transparent channels: laid over the live water in the browser
    S = int(opt['stones']); cd.type = 'ORTHO'; cd.ortho_scale = 64 * 1.09375; cam.animation_data_clear(); cd.animation_data_clear(); cam.location = (0, 0, 300); cam.rotation_mode = 'QUATERNION'; cam.rotation_quaternion = (1, 0, 0, 0); cd.dof.use_dof = False
    r.resolution_x = r.resolution_y = S; r.film_transparent = True; water.is_holdout = True; r.image_settings.color_mode = 'RGBA'; r.use_motion_blur = False; c.samples = 256
    sc.frame_set(100); r.filepath = os.path.join(OUT, opt.get('tag', 'stones') + '.png'); bpy.ops.render.render(write_still=True); sys.exit(0)
fr = opt.get('frames')
if fr:
    for f in [int(x) for x in fr.split(',')]:
        sc.frame_set(f); r.filepath = os.path.join(OUT, f'{opt.get("tag", "t")}{f:04d}.png'); bpy.ops.render.render(write_still=True)
else:
    r.use_overwrite = False; r.filepath = os.path.join(OUT, 'f'); bpy.ops.render.render(animation=True)
