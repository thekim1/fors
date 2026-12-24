# Puts the rendered frames together to an H.264 film; run.sh calls it
import bpy, sys, os
a = dict(x.split('=', 1) for x in sys.argv[sys.argv.index('--') + 1:])
src, out, crf, w, h = a['src'], a['dst'], a.get('q', 'HIGH'), int(a.get('w', 1920)), int(a.get('h', 1080))
bpy.ops.wm.read_factory_settings(use_empty=True); sc = bpy.context.scene
fs = sorted(f for f in os.listdir(src) if f.startswith('f') and f.endswith('.png'))
ed = sc.sequence_editor_create(); col = ed.strips if hasattr(ed, 'strips') else ed.sequences
st = col.new_image('film', os.path.join(src, fs[0]), 1, 1)
for f in fs[1:]: st.elements.append(f)
r = sc.render; r.resolution_x, r.resolution_y, r.resolution_percentage, r.fps = w, h, 100, 30; sc.frame_start, sc.frame_end = 1, len(fs)
if st.elements[0].orig_width not in (0, w): st.transform.scale_x = st.transform.scale_y = w / st.elements[0].orig_width
sc.view_settings.view_transform = 'Standard'; r.use_sequencer = True
im = r.image_settings
if hasattr(im, 'media_type'): im.media_type = 'VIDEO'
im.file_format = 'FFMPEG'; ff = r.ffmpeg; ff.format = 'MPEG4'; ff.codec = 'H264'; ff.constant_rate_factor = crf; ff.ffmpeg_preset = 'BEST'; ff.gopsize = 30; ff.audio_codec = 'NONE'
r.filepath = out; bpy.ops.render.render(animation=True); print('ENCODED', len(fs), out)
