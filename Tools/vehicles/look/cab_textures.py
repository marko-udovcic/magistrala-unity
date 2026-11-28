"""Draws the cab atlas of each player van (instrument cluster face, head unit face, lamp icons): flat vector art rendered with
Blender Workbench (orthographic, 32x AA), fonts D-DIN (SIL OFL, Tools/vehicles/fonts). Own work, no brands. Layout: cab_layout.py.

usage: Blender -b --factory-startup -P Tools/vehicles/look/cab_textures.py -- <out dir> [van ...]
       writes <out dir>/cab_<van>.png (2048 x 2048) for l4h1 / galebl3h2 / sprinter / mali (default: all four)
"""
import math, os, sys
import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cab_layout as L

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = argv[0] if argv else os.path.join(os.path.dirname(os.path.abspath(__file__)), "cab")
VANS = argv[1:] or list(L.VANS)
FONTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "fonts")
Z = [0.0]


def lin(c):
    """sRGB -> linear (Workbench + Standard view transform writes sRGB)"""
    return tuple(x / 12.92 if x <= .04045 else ((x + .055) / 1.055) ** 2.4 for x in c)


_mats = {}


def mat(col):
    key = tuple(round(x, 4) for x in col)
    if key not in _mats:
        m = bpy.data.materials.new("m"); m.diffuse_color = (*lin(col), 1); _mats[key] = m
    return _mats[key]


def put(me, col):
    Z[0] += 1e-4
    o = bpy.data.objects.new("o", me); bpy.context.scene.collection.objects.link(o)
    o.data.materials.append(mat(col)); o.location.z = Z[0]; return o


def poly(pts, col):
    me = bpy.data.meshes.new("p"); me.from_pydata([(x, y, 0) for x, y in pts], [], [tuple(range(len(pts)))]); return put(me, col)


def rect(x0, y0, x1, y1, col):
    return poly([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], col)


def rrect(x0, y0, x1, y1, r, col, n=8):
    pts = []
    for cx, cy, a0 in ((x1 - r, y0 + r, -90), (x1 - r, y1 - r, 0), (x0 + r, y1 - r, 90), (x0 + r, y0 + r, 180)):
        for i in range(n + 1):
            a = math.radians(a0 + 90 * i / n); pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return poly(pts, col)


def arc(cx, cy, r0, r1, a0, a1, col, n=None):
    """annulus segment, angles in degrees counter-clockwise from +x"""
    n = n or max(8, int(abs(a1 - a0) / 2))
    vs, fs = [], []
    for i in range(n + 1):
        a = math.radians(a0 + (a1 - a0) * i / n)
        vs += [(cx + r0 * math.cos(a), cy + r0 * math.sin(a), 0), (cx + r1 * math.cos(a), cy + r1 * math.sin(a), 0)]
    for i in range(n): fs.append((2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2))
    me = bpy.data.meshes.new("a"); me.from_pydata(vs, [], fs); return put(me, col)


def disc(cx, cy, r, col, n=96):
    return arc(cx, cy, 0, r, 0, 360, col, n)


def seg(x0, y0, x1, y1, w, col):
    dx, dy = x1 - x0, y1 - y0; l = math.hypot(dx, dy) or 1; nx, ny = -dy / l * w / 2, dx / l * w / 2
    return poly([(x0 - nx, y0 - ny), (x1 - nx, y1 - ny), (x1 + nx, y1 + ny), (x0 + nx, y0 + ny)], col)


def text(s, size, x, y, col, font="D-DIN-Bold.otf", align="CENTER", width=None, rot=0.0):
    cu = bpy.data.curves.new("t", "FONT"); cu.body = s; cu.font = bpy.data.fonts.load(os.path.join(FONTS, font), check_existing=True)
    cu.size = size; cu.align_x = align; cu.align_y = "CENTER"
    o = bpy.data.objects.new("t", cu); bpy.context.scene.collection.objects.link(o)
    Z[0] += 1e-4; o.location = (x, y, Z[0]); o.rotation_euler.z = rot; o.data.materials.append(mat(col))
    if width:
        bpy.context.view_layer.update()
        if o.dimensions.x > width: o.scale.x = width / o.dimensions.x
    return o


def mix(a, b, t): return tuple(x + (y - x) * t for x, y in zip(a, b))


# ------------------------------------------------------------------ icons (drawn in a box of half size h around c)
def icon_arrow(cx, cy, h, col, left):
    s = -1 if left else 1
    poly([(cx + s * h, cy), (cx + s * .05 * h, cy + .8 * h), (cx + s * .05 * h, cy + .32 * h), (cx - s * .9 * h, cy + .32 * h),
          (cx - s * .9 * h, cy - .32 * h), (cx + s * .05 * h, cy - .32 * h), (cx + s * .05 * h, cy - .8 * h)][::s], col)


def icon_beam(cx, cy, h, col, bg):
    # dipped beam: a lamp "D" facing left, rays slanting down
    x0 = cx + .05 * h
    arc(x0, cy, 0, .62 * h, -90, 90, col, 24); rect(x0 - .12 * h, cy - .62 * h, x0, cy + .62 * h, col)
    for k in range(4):
        y = cy + (.45 - .3 * k) * h
        seg(x0 - .3 * h, y, x0 - .95 * h, y - .3 * h, .12 * h, col)


def icon_battery(cx, cy, h, col, bg):
    rect(cx - .8 * h, cy - .5 * h, cx + .8 * h, cy + .45 * h, col); rect(cx - .65 * h, cy - .35 * h, cx + .65 * h, cy + .3 * h, bg)
    rect(cx - .6 * h, cy + .45 * h, cx - .3 * h, cy + .65 * h, col); rect(cx + .3 * h, cy + .45 * h, cx + .6 * h, cy + .65 * h, col)
    seg(cx - .55 * h, cy, cx - .2 * h, cy, .12 * h, col); seg(cx + .2 * h, cy, cx + .55 * h, cy, .12 * h, col)
    seg(cx + .375 * h, cy - .17 * h, cx + .375 * h, cy + .17 * h, .12 * h, col)


def icon_oil(cx, cy, h, col, bg):
    # oil can with a drop
    poly([(cx - .7 * h, cy - .4 * h), (cx + .35 * h, cy - .4 * h), (cx + .8 * h, cy + .15 * h), (cx + .2 * h, cy + .1 * h),
          (cx - .05 * h, cy + .3 * h), (cx - .7 * h, cy + .3 * h)], col)
    rect(cx - .5 * h, cy + .3 * h, cx - .25 * h, cy + .5 * h, col); seg(cx - .9 * h, cy + .25 * h, cx - .7 * h, cy + .05 * h, .14 * h, col)
    disc(cx + .85 * h, cy - .45 * h, .13 * h, col, 16)


def icon_glow(cx, cy, h, col, bg):
    # glow plug coil
    for k in range(3):
        arc(cx - .45 * h + k * .45 * h, cy - .1 * h, .14 * h, .3 * h, 0, 180, col, 16)
    seg(cx - .9 * h, cy - .1 * h, cx - .75 * h, cy - .1 * h, .16 * h, col); seg(cx + .75 * h, cy - .1 * h, cx + .9 * h, cy - .1 * h, .16 * h, col)


def icon_brake(cx, cy, h, col, bg, font):
    arc(cx, cy, .52 * h, .66 * h, 0, 360, col, 40)
    arc(cx, cy, .76 * h, .88 * h, 125, 235, col, 16); arc(cx, cy, .76 * h, .88 * h, -55, 55, col, 16)
    text("P", .85 * h, cx, cy - .02 * h, col, font)


def icon_belt(cx, cy, h, col, bg):
    disc(cx, cy + .62 * h, .2 * h, col, 20)
    poly([(cx - .45 * h, cy + .35 * h), (cx + .45 * h, cy + .35 * h), (cx + .38 * h, cy - .3 * h), (cx - .38 * h, cy - .3 * h)], col)
    rect(cx - .3 * h, cy - .85 * h, cx + .3 * h, cy - .3 * h, col)
    seg(cx + .5 * h, cy + .4 * h, cx - .35 * h, cy - .6 * h, .16 * h, bg)


def icon_fuel(cx, cy, h, col, bg):
    rect(cx - .55 * h, cy - .7 * h, cx + .25 * h, cy + .6 * h, col); rect(cx - .4 * h, cy + .1 * h, cx + .1 * h, cy + .45 * h, bg)
    seg(cx + .25 * h, cy + .35 * h, cx + .55 * h, cy + .2 * h, .12 * h, col); seg(cx + .55 * h, cy + .2 * h, cx + .55 * h, cy - .45 * h, .12 * h, col)


def icon_temp(cx, cy, h, col, bg):
    seg(cx, cy - .35 * h, cx, cy + .75 * h, .22 * h, col); disc(cx, cy - .45 * h, .25 * h, col, 20)
    for k in range(3): seg(cx + .12 * h, cy + (.55 - .25 * k) * h, cx + .4 * h, cy + (.55 - .25 * k) * h, .1 * h, col)
    for s in (-1, 1): arc(cx + s * .55 * h, cy - .75 * h, 0, .001, 0, 1, col, 1)
    seg(cx - .75 * h, cy - .82 * h, cx + .75 * h, cy - .82 * h, .1 * h, col)


# ------------------------------------------------------------------ dials
def big_dial(v, cx, cy, kind):
    R = v["dial_r"]; ink, acc, face = v["ink"], v["accent"], v["face"]
    vmax, step, every = v["speed"] if kind == "speed" else v["rpm"]
    a0 = L.scale_start(v["sweep"]); sw = v["sweep"]
    disc(cx, cy, R, mix(face, (.1, .105, .115), .55), 128)                 # dial plate a touch lighter than the face
    arc(cx, cy, R - .25, R + .05, 0, 360, mix(v["ring"], face, .3), 180)  # printed edge under the chrome ring
    ang = lambda x: a0 - sw * x / vmax
    if kind == "rpm":
        arc(cx, cy, R - 2.1, R - .7, ang(vmax), ang(v["red"]), acc)        # red band
    n = int(round(vmax / step))
    for i in range(n + 1):
        x = i * step; a = math.radians(ang(x))
        major = abs(x / every - round(x / every)) < 1e-6
        half = (not major) and abs((x * 2) / every - round((x * 2) / every)) < 1e-6
        ln = 2.1 if major else (1.5 if half else 1.0); w = .42 if major else (.26 if half else .2)
        col = acc if (kind == "rpm" and x >= v["red"] - 1e-6) else ink
        r1 = R - .7
        seg(cx + r1 * math.cos(a), cy + r1 * math.sin(a), cx + (r1 - ln) * math.cos(a), cy + (r1 - ln) * math.sin(a), w, col)
        if major:
            rt = R - 5.1
            lab = str(int(round(x)))
            text(lab, 2.7 if kind == "speed" else 3.1, cx + rt * math.cos(a), cy + rt * math.sin(a) - .05, col, v["font"])
    if kind == "speed":
        text("km/h", 1.5, cx, cy + 5.4, mix(ink, face, .25), v["font"])
    else:
        text("x1000/min", 1.35, cx, cy + 5.4, mix(ink, face, .25), v["font"])
    # mini gauge in the bottom gap: coolant (speedo) / fuel (tacho)
    mx, my, r = cx, cy + L.MINI_DY, L.MINI_R
    m0 = L.scale_start(L.MINI_SWEEP)
    for k in range(5):
        a = math.radians(m0 - L.MINI_SWEEP * k / 4); major = k in (0, 2, 4)
        col = acc if (kind == "speed" and k == 4) or (kind == "rpm" and k == 0) else ink
        seg(mx + r * math.cos(a), my + r * math.sin(a), mx + (r - (1.1 if major else .7)) * math.cos(a), my + (r - (1.1 if major else .7)) * math.sin(a), .3 if major else .2, col)
    if kind == "speed":
        arc(mx, my, r - .5, r, m0 - L.MINI_SWEEP * .82, m0 - L.MINI_SWEEP, acc)
        text("C", 1.2, mx - r * .72, my + r * .42, ink, v["font"]); text("H", 1.2, mx + r * .72, my + r * .42, acc, v["font"])
        icon_temp(mx, my + .6, 1.2, mix(ink, face, .2), face)
    else:
        arc(mx, my, r - .5, r, m0, m0 - L.MINI_SWEEP * .12, acc)
        text("E", 1.2, mx - r * .72, my + r * .42, acc, v["font"]); text("F", 1.2, mx + r * .72, my + r * .42, ink, v["font"])
        icon_fuel(mx, my + .6, 1.2, mix(ink, face, .2), face)


def cluster(v):
    face = v["face"]; ink = v["ink"]
    rect(-40, 0, 40, 40, face)
    # soft graded face (darker to the edges): a few concentric rounded rects
    for k in range(6):
        t = k / 6; rrect(-40 + 3 * k, 0 + 1.6 * k, 40 - 3 * k, 40 - 1.6 * k, 6, mix(face, (.04, .042, .048), t * .5))
    (sx, sy), (rx, ry) = L.dial_centres(v)
    big_dial(v, sx, sy, "speed"); big_dial(v, rx, ry, "rpm")
    # centre column: LCD with odometer / clock / outside temperature / gear
    x0, y0, x1, y1 = L.LCD
    rrect(x0 - .35, y0 - .35, x1 + .35, y1 + .35, .9, mix(v["ring"], face, .55))
    rrect(x0, y0, x1, y1, .7, v["lcd_bg"])
    lc = v["lcd"]; dim = mix(lc, v["lcd_bg"], .55)
    text("12:45", 2.2, (x0 + x1) / 2, y1 - 2.0, lc, "D-DIN-Bold.otf")
    text("21°C", 1.6, (x0 + x1) / 2, y1 - 4.6, dim, "D-DIN-Bold.otf")
    text("TRIP A", 1.3, (x0 + x1) / 2, (y0 + y1) / 2 + 1.6, dim, "D-DIN-Bold.otf")
    text("238.4", 3.0, (x0 + x1) / 2, (y0 + y1) / 2 - 1.3, lc, "D-DIN-Bold.otf", width=x1 - x0 - 1.2)
    for k in range(6):  # segment bar (trip / economy)
        rect(x0 + 1 + k * 1.75, y0 + 3.4, x0 + 2.35 + k * 1.75, y0 + 4.2, lc if k < 4 else dim)
    text("148 213 km", 1.45, (x0 + x1) / 2, y0 + 1.6, lc, "D-DIN-Bold.otf", width=x1 - x0 - 1)
    # warning lamps that are off (printed dark, like a real unlit cluster): battery, oil, glow plug, parking brake, seat belt
    off = mix(face, (.3, .3, .3), .35)
    for k, f in enumerate((icon_battery, icon_oil, icon_glow, None, icon_belt)):
        cx = -9.6 + k * 4.8; cy = 4.2
        if f is None: icon_brake(cx, cy, 1.5, off, face, v["font"])
        else: f(cx, cy, 1.5, off, face)
    # the lamp overlays' places (arrows, dipped beam): printed faintly, the overlays light up on top
    for name, d in L.LAMPS.items():
        (cx, cy), h = d["c"], d["h"]
        if name == "lamp_beam": icon_beam(cx, cy, h, off, face)
        else: icon_arrow(cx, cy, h, off, name == "arrow_left")


def head_unit(v):
    st = v["radio"]; bg = (.018, .019, .021) if st != "old" else (.03, .03, .03)
    rect(-40, -20, 0, 0, bg)
    rrect(-39.6, -19.6, -.4, -.4, 1.2, (.05, .052, .056)); rrect(-39.1, -19.1, -.9, -.9, 1.0, bg)
    # display
    lc = v["lcd"] if st != "firm" else (.75, .9, 1.0); dbg = (.01, .018, .028) if st != "old" else (.035, .02, .008)
    dx0, dy0, dx1, dy1 = -30.5, -13.8, -9.5, -3.2
    rrect(dx0 - .4, dy0 - .4, dx1 + .4, dy1 + .4, .8, (.1, .1, .11)); rrect(dx0, dy0, dx1, dy1, .6, dbg)
    dim = mix(lc, dbg, .55)
    text("FM 1", 1.5, dx0 + 1.0, dy1 - 1.4, dim, "D-DIN-Bold.otf", align="LEFT")
    text("12:45", 1.5, dx1 - 1.0, dy1 - 1.4, dim, "D-DIN-Bold.otf", align="RIGHT")
    text("98.5", 4.6, (dx0 + dx1) / 2 - 1.5, (dy0 + dy1) / 2 - .4, lc, "D-DIN-Bold.otf")
    text("MHz", 1.4, (dx0 + dx1) / 2 + 5.4, (dy0 + dy1) / 2 - 1.3, dim, "D-DIN-Bold.otf")
    text("MAGISTRALA FM", 1.4, (dx0 + dx1) / 2, dy0 + 1.3, dim, "D-DIN-Bold.otf", width=dx1 - dx0 - 2)
    # preset buttons 1..6 and the top row
    for k in range(6):
        x0 = dx0 + k * (dx1 - dx0) / 6 + .15; x1 = dx0 + (k + 1) * (dx1 - dx0) / 6 - .15
        rrect(x0, -18.2, x1, -15.6, .5, (.07, .072, .078)); text(str(k + 1), 1.3, (x0 + x1) / 2, -16.9, (.7, .72, .75), "D-DIN-Bold.otf")
    for k, lab in enumerate(("SRC", "BAND", "AS", "<<", ">>", "MENU")):
        x0 = dx0 + k * (dx1 - dx0) / 6 + .15; x1 = dx0 + (k + 1) * (dx1 - dx0) / 6 - .15
        rrect(x0, -2.6, x1, -1.1, .4, (.06, .062, .068)); text(lab, .95, (x0 + x1) / 2, -1.85, (.62, .64, .68), "D-DIN-Bold.otf")
    # knob places (the knobs are geometry; a ring + label under them)
    for (kx, ky, kr), lab in zip(L.RADIO_KNOBS, ("VOL", "TUNE")):
        arc(kx, ky, kr + .2, kr + .7, 0, 360, (.1, .1, .11), 64); disc(kx, ky, kr + .2, (.03, .03, .035), 64)
        text(lab, 1.0, kx, ky + kr + 2.0, (.6, .62, .66), "D-DIN-Bold.otf")
        text("PUSH" if lab == "VOL" else "OK", .85, kx, ky - kr - 1.6, (.45, .47, .5), "D-DIN-Bold.otf")
    if st == "old":  # Mate's old set: a cassette slot under the display
        rrect(dx0 + 2, -15.1, dx1 - 2, -14.3, .3, (.0, .0, .0))


def icons(v):
    for name, d in L.LAMPS.items():
        cx = d["cell"] * 10 + 5; cy = -5; h = 4.2
        if name == "lamp_beam": icon_beam(cx, cy, h, (1, 1, 1), (0, 0, 0))
        else: icon_arrow(cx, cy, h, (1, 1, 1), name == "arrow_left")


def render(path):
    sc = bpy.context.scene
    sc.render.resolution_x = sc.render.resolution_y = 2048; sc.render.resolution_percentage = 100
    sc.render.engine = "BLENDER_WORKBENCH"; sh = sc.display.shading; sh.light = "FLAT"; sh.color_type = "MATERIAL"
    sc.view_settings.view_transform = "Standard"; sc.render.image_settings.file_format = "PNG"; sc.render.image_settings.color_mode = "RGBA"; sc.render.film_transparent = True
    sc.render.dither_intensity = 0; sc.render.image_settings.color_depth = "8"; sc.render.image_settings.compression = 100
    sc.display.render_aa = "32"; sh.background_type = "VIEWPORT"; sh.background_color = (0, 0, 0)
    sc.world = bpy.data.worlds.new("w")
    cam = bpy.data.objects.new("c", bpy.data.cameras.new("c")); sc.collection.objects.link(cam)
    cam.data.type = "ORTHO"; cam.data.ortho_scale = 80; cam.location = (0, 0, 5); sc.camera = cam
    sc.render.filepath = path; bpy.ops.render.render(write_still=True)


os.makedirs(OUT, exist_ok=True)
for van in VANS:
    bpy.ops.wm.read_factory_settings(use_empty=True); _mats.clear(); Z[0] = 0
    v = L.VANS[van]
    # everything but the lamp icon cells is opaque; the cells stay transparent round the icons (Cluster_Lamp: alpha mask)
    rect(-40, -40, 40, -10, (.02, .02, .022)); rect(-40, -10, 0, 40, (.02, .02, .022)); rect(0, 0, 40, 40, (.02, .02, .022))
    rect(30, -10, 40, 0, (.02, .02, .022))
    cluster(v); head_unit(v); icons(v)
    render(os.path.join(OUT, f"cab_{van}.png"))
    print("TEX", van)
