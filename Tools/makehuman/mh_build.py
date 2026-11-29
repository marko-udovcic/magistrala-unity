# MakeHuman (MPFB2) likovi za rivu: Blender --background --python mh_build.py -- <likovi.json> <izlazna mapa> [ime ...] [--render <mapa>]
#   Po liku: MPFB human (fenotip, koža, kosa, obrve, trepavice, oči, odjeća iz MakeHuman asset paketa, CC0 / CC-BY, CREDITS.md)
#   + rig "game_engine" (UE imena kostiju -> Unity Humanoid automatski). Sve se peče u JEDAN skinned mesh:
#     oblici (targets) primijenjeni, pomoćna geometrija i koža ispod odjeće obrisani, mesh po predmetu po potrebi
#     decimiran do proračuna trokuta (TRIS), predmeti iste vrste materijala spojeni u jedan submesh.
#   Teksture: iz mhmat-a (diffuse, normal), prebojane prema likovima (ton tkanine zadržava nabore), 1024 (koža 2048:
#   lice je na istoj teksturi kao tijelo), PNG. <ime>.json kaže Unityju koji submesh je koža / kosa (alpha clip) / tkanina.
#   Asseti: ~/Documents/makehuman-assets/data (MPFB user data je simbolička veza na tu mapu).
import bpy, bmesh, sys, os, json, math
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:]
RENDER = None
if "--render" in argv: i = argv.index("--render"); RENDER = argv[i + 1]; del argv[i:i + 2]
SPEC, OUT = argv[0], argv[1]; ONLY = argv[2:]
DATA = os.path.expanduser("~/Documents/makehuman-assets/data")

from bl_ext.blender_org.mpfb.services.humanservice import HumanService
from bl_ext.blender_org.mpfb.services.objectservice import ObjectService
from bl_ext.blender_org.mpfb.entities.clothes.mhclo import Mhclo

def log(*a): print("[mh]", *a, flush=True)

# ------------------------------------------------------------------ mhmat
def mhmat(path):
    d = {"dir": os.path.dirname(path)}
    if not path or not os.path.exists(path): return d
    for ln in open(path, encoding="utf-8", errors="replace"):
        p = ln.strip().split(None, 1)
        if len(p) == 2: d[p[0]] = p[1].strip()
    return d
def tex(m, key):
    t = m.get(key)
    if not t: return None
    for c in (os.path.join(m["dir"], t), os.path.join(m["dir"], os.path.basename(t))):
        if os.path.exists(c): return c
    return None

# ------------------------------------------------------------------ images (numpy)
def load_px(path):
    im = bpy.data.images.load(path, check_existing=False); im.colorspace_settings.name = "Non-Color"
    w, h = im.size; px = np.array(im.pixels[:], np.float32).reshape(h, w, 4); bpy.data.images.remove(im)
    return px
def resize(px, size):
    h, w = px.shape[:2]
    if max(h, w) <= size: return px
    s = size / max(h, w); nw, nh = max(1, int(w * s)), max(1, int(h * s))
    # box filter by integer factor where possible, else nearest of a supersampled box
    fy, fx = h // nh, w // nw
    if fy * nh == h and fx * nw == w: return px.reshape(nh, fy, nw, fx, 4).mean(axis=(1, 3))
    ys = (np.arange(nh) * h / nh).astype(int); xs = (np.arange(nw) * w / nw).astype(int)
    return px[ys][:, xs]
def save_px(px, path):
    h, w = px.shape[:2]
    im = bpy.data.images.new(os.path.basename(path), w, h, alpha=True); im.colorspace_settings.name = "Non-Color"
    im.pixels = np.clip(px, 0, 1).ravel(); im.filepath_raw = path
    if path.endswith(".jpg"):
        sc = bpy.context.scene
        sc.render.image_settings.file_format = "JPEG"; sc.render.image_settings.color_mode = "RGB"; sc.render.image_settings.quality = 92
        im.save_render(path, scene=sc)
    else: im.file_format = "PNG"; im.save()
    bpy.data.images.remove(im)
def srgb2lin(c): c = np.asarray(c, np.float32); return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)

def recolor(px, rc):
    """rc: {"color": [r,g,b] (sRGB 0..1), "detail": 0..1.5 (how much of the original light/dark folds stay), "mix": 0..1}
       or {"mul": [r,g,b]} (tint the original, skin tan) or {"sat": s, "bright": b}"""
    rgb = px[..., :3]
    if "mul" in rc: rgb = rgb * np.array(rc["mul"], np.float32)
    if "sat" in rc or "bright" in rc:
        L = (rgb * [.2126, .7152, .0722]).sum(-1, keepdims=True)
        rgb = (L + (rgb - L) * rc.get("sat", 1)) * rc.get("bright", 1)
    if "target" in rc:
        # per-channel scale so the skin's mean (skin pixels only: not the dark background / lips) matches a measured real-skin
        # albedo: MakeHuman's skins are ~50 % saturated orange, real light Mediterranean skin ~35 %
        L = (rgb * [.2126, .7152, .0722]).sum(-1)
        sel = (px[..., 3] > .5) & (L > .25)
        mean = rgb[sel].mean(0) if sel.any() else rgb.reshape(-1, 3).mean(0)
        rgb = rgb * (np.array(rc["target"], np.float32) / np.maximum(mean, 1e-3))
    if "color" in rc:
        a = px[..., 3] > .5
        L = (rgb * [.2126, .7152, .0722]).sum(-1)
        m = float(np.median(L[a])) if a.any() else float(L.mean()); m = max(m, 1e-3)
        rel = (L / m)[..., None]
        det = rc.get("detail", .8)
        lo, hi = rc.get("clamp", [.15, 1.8])
        shade = np.clip(1 + (np.clip(rel, lo, hi) - 1) * det, .15, 1.8)
        col = np.array(rc["color"], np.float32) * shade
        mix = rc.get("mix", 1.0)
        rgb = rgb * (1 - mix) + col * mix
    out = px.copy(); out[..., :3] = np.clip(rgb, 0, 1); return out

def box(a, r):
    """separable box blur (edge-clamped), radius r px"""
    if r < 1: return a
    for ax in (0, 1):
        n = a.shape[ax]; pad = [(0, 0)] * a.ndim; pad[ax] = (r + 1, r); b = np.pad(a, pad, mode="edge")
        c = np.cumsum(b, axis=ax)
        a = (np.take(c, np.arange(2 * r + 1, n + 2 * r + 1), axis=ax) - np.take(c, np.arange(0, n), axis=ax)) / (2 * r + 1)
    return a
def normal_from_albedo(px, strength=2.5, fine=1, coarse=10):
    """skin has no MakeHuman normal map: a detail normal from the albedo's high-pass (pores, wrinkles, lip / eyelid edges read
       darker = lower). OpenGL convention (green = +V), Blender rows go up in V."""
    L = (px[..., :3] * [.2126, .7152, .0722]).sum(-1)
    h = box(L, fine) - box(L, coarse)
    dv, du = np.gradient(h)
    n = np.stack([-du * strength * 10, -dv * strength * 10, np.ones_like(h)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    out = np.ones(px.shape[:2] + (4,), np.float32); out[..., :3] = n * .5 + .5; return out

AO_SAMPLES = int(os.environ.get("MH_AO_SAMPLES", "24"))
def bake_ao(groups_list, hide, dist=.09):
    """Cycles AO per material (objects in their A-pose rest; hair / brow / lash cards hidden so they do not shade the scalp):
       returns {material key: AO array (h, w) 0..1}"""
    sc = bpy.context.scene; sc.render.engine = "CYCLES"; sc.cycles.samples = AO_SAMPLES; sc.cycles.device = "CPU"
    try: sc.cycles.use_denoising = False
    except Exception: pass
    if not sc.world: sc.world = bpy.data.worlds.new("aow")
    sc.world.light_settings.distance = dist
    for o in hide: o.hide_render = True
    res = {}
    for key, obs, size in groups_list:
        img = bpy.data.images.new("ao_" + key, size, size, alpha=False); img.generated_color = (1, 1, 1, 1)
        for o in bpy.data.objects: o.select_set(False)
        mat = obs[0].data.materials[0]; nt = mat.node_tree
        nd = nt.nodes.new("ShaderNodeTexImage"); nd.image = img; nt.nodes.active = nd
        for o in obs: o.select_set(True)
        bpy.context.view_layer.objects.active = obs[0]
        bpy.ops.object.bake(type="AO", margin=8, use_clear=False)  # unbaked texels stay white (the generated colour)
        a = np.array(img.pixels[:], np.float32).reshape(size, size, 4)[..., 0]
        res[key] = box(a, 2)
        nt.nodes.remove(nd); bpy.data.images.remove(img)
    for o in hide: o.hide_render = False
    return res
def upsample(a, h, w):
    if a.shape == (h, w): return a
    ys = np.clip((np.arange(h) + .5) * a.shape[0] / h - .5, 0, a.shape[0] - 1); xs = np.clip((np.arange(w) + .5) * a.shape[1] / w - .5, 0, a.shape[1] - 1)
    y0 = ys.astype(int); x0 = xs.astype(int); y1 = np.minimum(y0 + 1, a.shape[0] - 1); x1 = np.minimum(x0 + 1, a.shape[1] - 1)
    fy = (ys - y0)[:, None]; fx = (xs - x0)[None, :]
    return (a[y0][:, x0] * (1 - fy) * (1 - fx) + a[y0][:, x1] * (1 - fy) * fx + a[y1][:, x0] * fy * (1 - fx) + a[y1][:, x1] * fy * fx)

# ------------------------------------------------------------------ build one
def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)

def bake_object(ob, keep_groups=True):
    """modifiers except Armature applied (shape keys, masks, subdiv off), vertex groups kept"""
    arm = [m for m in ob.modifiers if m.type == "ARMATURE"]
    for m in arm: m.show_viewport = False
    for m in ob.modifiers:
        if m.type == "SUBSURF": m.show_viewport = False
    dg = bpy.context.evaluated_depsgraph_get(); ev = ob.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
    old = ob.data
    if ob.data.shape_keys: ob.shape_key_clear()
    ob.data = me
    for m in list(ob.modifiers):
        if m.type != "ARMATURE": ob.modifiers.remove(m)
    for m in arm: m.show_viewport = True
    return ob

def delete_verts_in_groups(ob, names, invert_group=None):
    me = ob.data; bm = bmesh.new(); bm.from_mesh(me)
    dl = bm.verts.layers.deform.active
    idx = {ob.vertex_groups[n].index for n in names if n in ob.vertex_groups}
    keep = ob.vertex_groups[invert_group].index if invert_group and invert_group in ob.vertex_groups else None
    kill = []
    for v in bm.verts:
        w = v[dl] if dl else {}
        if any(w.get(i, 0) > .5 for i in idx): kill.append(v); continue
        if keep is not None and w.get(keep, 0) < .5: kill.append(v)
    bmesh.ops.delete(bm, geom=kill, context="VERTS"); bm.to_mesh(me); bm.free()
    return len(kill)

def kind_of_name(nm, info):
    nm = nm.lower()
    if "eyebrow" in nm or "eyelash" in nm or ".low-poly" in nm: return "card"
    if info["hair"] and os.path.basename(info["hair"]).replace(".mhclo", "").lower() in nm: return "hair"
    return "cloth"

def delete_covered(body, clothes, reach=.05):
    """body vertices whose outward normal ray meets clothing within `reach` (and so do all their neighbours) are deleted:
       the skin under trousers / sleeves never shows and would poke through in motion. Head and hands stay."""
    from mathutils.bvhtree import BVHTree
    if not clothes: return 0
    bms = []
    for c in clothes:
        b = bmesh.new(); b.from_mesh(c.data); b.transform(c.matrix_world); bms.append(b)
    big = bmesh.new()
    for b in bms:
        tmp = bpy.data.meshes.new("t"); b.to_mesh(tmp); big.from_mesh(tmp); bpy.data.meshes.remove(tmp); b.free()
    tree = BVHTree.FromBMesh(big); big.free()
    keep = {body.vertex_groups[n].index for n in ("head", "neck_01") if n in body.vertex_groups}
    keep |= {g.index for g in body.vertex_groups if any(s in g.name for s in ("hand_", "thumb_", "index_", "middle_", "ring_", "pinky_"))}
    me = body.data; mw = body.matrix_world
    cov = np.zeros(len(me.vertices), bool)
    for v in me.vertices:
        if sum(e.weight for e in v.groups if e.group in keep) > .2: continue
        p = mw @ v.co; nrm = (mw.to_3x3() @ v.normal).normalized()
        hit = tree.ray_cast(p - nrm * .002, nrm, reach)
        if hit[0] is None: continue
        # and from slightly sideways (a vertex near a cuff / hem stays when a tilted ray escapes)
        cov[v.index] = True
    # erode: a vertex is deleted only when all its edge neighbours are covered too
    nb = [[] for _ in me.vertices]
    for e in me.edges: a, b = e.vertices; nb[a].append(b); nb[b].append(a)
    kill = [i for i in range(len(cov)) if cov[i] and all(cov[j] for j in nb[i])]
    kill2 = [i for i in kill if all(cov[j] and all(cov[k] for k in nb[j]) for j in nb[i])]  # two rings in from any visible skin
    bm = bmesh.new(); bm.from_mesh(me); bm.verts.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[bm.verts[i] for i in kill2], context="VERTS"); bm.to_mesh(me); bm.free()
    return len(kill2)

def tris(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)

def decimate(ob, target):
    t = tris(ob)
    if t <= target: return t
    m = ob.modifiers.new("dec", "DECIMATE"); m.ratio = target / t; m.use_collapse_triangulate = True
    ob.modifiers.move(ob.modifiers.find(m.name), 0)  # before the armature
    with bpy.context.temp_override(object=ob, active_object=ob):
        bpy.ops.object.modifier_apply(modifier=m.name)
    return tris(ob)

def build(ch, out_root):
    reset()
    name = ch["name"]; log("==", name)
    info = HumanService._create_default_human_info_dict()
    ph = info["phenotype"]; ph.update({k: v for k, v in ch["phenotype"].items() if k != "race"})
    if "race" in ch["phenotype"]: ph["race"] = ch["phenotype"]["race"]
    info["rig"] = "game_engine"
    info["eyes"] = "low-poly/low-poly.mhclo"; info["eyes_material_type"] = "MAKESKIN"
    info["eyebrows"] = ch.get("eyebrows", "eyebrow001/eyebrow001.mhclo")
    info["eyelashes"] = ch.get("eyelashes", "eyelashes01/eyelashes01.mhclo")
    info["hair"] = ch.get("hair", "")
    info["clothes"] = [c["mhclo"] for c in ch["clothes"]]
    info["skin_mhmat"] = ch["skin"]; info["skin_material_type"] = "MAKESKIN"
    info["name"] = name
    st = HumanService.get_default_deserialization_settings(); st["subdiv_levels"] = 0; st["material_instances"] = "NEVER"
    st["detailed_helpers"] = True
    base = HumanService.deserialize_from_dict(info, st)
    rig = base.parent
    objs = [o for o in bpy.data.objects if o.type == "MESH"]
    log("objekti", [(o.name, tris(o)) for o in objs])

    # ---- bake every mesh (targets / masks), body: delete helpers + skin under clothes
    log("modifikatori tijela", [m.type + ":" + str(getattr(m, "vertex_group", "")) for m in base.modifiers])
    for o in objs: bake_object(o)
    dels = [g.name for g in base.vertex_groups if g.name.startswith("Delete")]; log("delete grupe", dels, [m.type + ":" + str(getattr(m, "vertex_group", "")) for m in base.modifiers])
    n = delete_verts_in_groups(base, dels, invert_group="body")
    n2 = delete_covered(base, [o for o in objs if o != base and kind_of_name(o.name, info) == "cloth"])
    log("tijelo: obrisano", n, "+", n2, "(pod odjećom) vrhova, ostaje", tris(base), "trokuta")

    # ---- material description per object
    def kind_of(o):
        if o == base: return "skin"
        nm = o.name.lower()
        for k in ("eyebrow", "eyelash"):
            if k in nm: return "card"
        if ".low-poly" in nm or nm.endswith("eyes"): return "eyes"
        if info["hair"] and os.path.basename(info["hair"]).replace(".mhclo", "") in nm: return "hair"
        return "cloth"
    clothes_by_obj = {}
    for c in ch["clothes"]:
        key = os.path.basename(c["mhclo"]).replace(".mhclo", "")
        for o in objs:
            if o.name.endswith("." + key): clothes_by_obj[o.name] = c

    # ---- outer layers pushed out a few mm (an open cardigan over a t-shirt: no inner cloth showing through)
    for o in objs:
        c = clothes_by_obj.get(o.name)
        if c and c.get("push"):
            for v in o.data.vertices: v.co += v.normal * c["push"]

    # ---- per-item budget
    budget = ch.get("tris", 22000)
    for o in objs:
        c = clothes_by_obj.get(o.name)
        if c and "maxTris" in c: decimate(o, c["maxTris"])
    total = sum(tris(o) for o in objs)
    if total > budget:
        # body + bigger clothes scaled down together (cards, eyes, hair, small items stay); the face and hands are protected
        cl = [o for o in objs if (kind_of(o) == "cloth" and tris(o) > 1500) or o == base]
        fixed = total - sum(tris(o) for o in cl)
        f = max(.25, (budget - fixed) / sum(tris(o) for o in cl))
        for o in cl:
            if o == base:
                g = base.vertex_groups.new(name="keep")
                hi = {base.vertex_groups[b].index for b in ("head", "neck_01", "hand_l", "hand_r") if b in base.vertex_groups}
                hi |= {g2.index for g2 in base.vertex_groups if any(s in g2.name for s in ("thumb_", "index_", "middle_", "ring_", "pinky_"))}
                for v in base.data.vertices:
                    w = sum(e.weight for e in v.groups if e.group in hi)
                    if w > .3: g.add([v.index], 1.0, "REPLACE")
                t = tris(o); m = o.modifiers.new("dec", "DECIMATE"); m.ratio = f; pf = float(ch.get("protectFace", 0))
                if pf > 0: m.vertex_group = "keep"; m.invert_vertex_group = True; m.vertex_group_factor = pf
                m.use_collapse_triangulate = True
                o.modifiers.move(o.modifiers.find("dec"), 0)
                with bpy.context.temp_override(object=o, active_object=o):
                    bpy.ops.object.modifier_apply(modifier="dec")
            else:
                decimate(o, int(tris(o) * f))
    # ---- a vest from the shirt (nono): the shirt's torso without sleeves / collar, pushed out a few mm, its own colour
    if ch.get("vest"):
        vs = ch["vest"]; src = next(o for o in objs if clothes_by_obj.get(o.name, {}).get("key") == vs["from"])
        v = src.copy(); v.data = src.data.copy(); v.name = name + ".prsluk"; bpy.context.scene.collection.objects.link(v)
        gi = {g.index for g in v.vertex_groups if any(g.name.startswith(b) for b in ("upperarm_", "lowerarm_", "hand_", "thumb_", "index_", "middle_", "ring_", "pinky_"))}
        ni = {g.index for g in v.vertex_groups if g.name in ("neck_01", "head")}
        me = v.data
        def w(vx, ids): return sum(e.weight for e in me.vertices[vx].groups if e.group in ids)
        bm = bmesh.new(); bm.from_mesh(me); bm.verts.ensure_lookup_table(); bm.faces.ensure_lookup_table()
        kill = [f for f in bm.faces if any(w(x.index, gi) > vs.get("arm", .35) or w(x.index, ni) > .3 for x in f.verts)]
        bmesh.ops.delete(bm, geom=kill, context="FACES")
        bm.normal_update()
        for x in bm.verts: x.co += x.normal * vs.get("offset", .006)
        bm.to_mesh(me); bm.free()
        objs.append(v)
        clothes_by_obj[v.name] = {"mhclo": clothes_by_obj[src.name]["mhclo"], "key": "prsluk", "recolor": {"color": vs["color"], "detail": vs.get("detail", .9)}, "fabric": vs.get("fabric", ""), "fabricTile": vs.get("fabricTile", 8)}
        log("prsluk", tris(v), "trokuta")

    log("trokuti po objektu", [(o.name, tris(o)) for o in objs])

    # ---- textures + materials
    od = os.path.join(out_root, name); os.makedirs(od, exist_ok=True)
    for f in os.listdir(od):
        if f.endswith((".png", ".jpg")): os.remove(os.path.join(od, f))
    mats = []
    tex_cache = {}
    def make_tex(src, rc, size, key, normal=False, use_alpha=True):
        if not src: return None
        k = (src, json.dumps(rc, sort_keys=True), size, use_alpha)
        if k in tex_cache: return tex_cache[k]
        px = load_px(src)
        if px.shape[0] > size * 2 and not rc: pass
        px = resize(px, size)
        if rc and not normal: px = recolor(px, rc)
        opaque = normal or not use_alpha or float(px[..., 3].min()) > .99
        if opaque and not normal and float(px[..., 3].min()) < .5:
            # an opaque material whose PNG had see-through texels (holes in a knitted hat showing white): filled with the cloth's median colour
            a = px[..., 3] > .5
            if a.any(): px = px.copy(); px[~a, :3] = np.median(px[a][:, :3], axis=0)
        fn = f"{name}_{key}." + ("jpg" if opaque else "png"); save_px(px, os.path.join(od, fn)); tex_cache[k] = fn; return fn

    def mat_for(o):
        kind = kind_of(o)
        mp = None
        if kind == "skin": mp = AssetPath("skins", info["skin_mhmat"])
        else:
            # the mhclo's own material (or the character's override)
            c = clothes_by_obj.get(o.name, {})
            mhclo = c.get("mhclo")
            if mhclo is None:
                for sub, rel in (("eyebrows", info["eyebrows"]), ("eyelashes", info["eyelashes"]), ("hair", info["hair"]), ("eyes", info["eyes"])):
                    if rel and os.path.basename(rel).replace(".mhclo", "") in o.name: mp = mhclo_material(AssetPath(sub, rel), ch.get(sub + "_material")); break
            else:
                mp = mhclo_material(AssetPath("clothes", mhclo), c.get("material"))
        m = mhmat(mp) if mp else {"dir": ""}
        c = clothes_by_obj.get(o.name, {})
        rc = c.get("recolor") or (ch.get("skin_recolor", {"mul": [.93, .84, .75]}) if kind == "skin" else ch.get("hair_recolor") if kind == "hair" else ch.get(kind + "_recolor"))
        if kind == "eyes" and not rc: rc = {"sat": .5}
        key = (c.get("key") or os.path.basename(c.get("mhclo", o.name)).replace(".mhclo", "")) if kind == "cloth" else kind if kind != "card" else ("brows" if "eyebrow" in o.name.lower() else "lashes")
        size = 2048 if kind == "skin" else 512 if kind in ("card", "eyes") else 1024
        alpha = c.get("alpha", kind in ("hair", "card") or (m.get("transparent", "False") == "True" and kind != "skin"))
        d = make_tex(tex(m, "diffuseTexture"), rc, size, key, use_alpha=bool(alpha) or kind in ("eyes",))
        nrm = None if kind in ("card", "eyes") else make_tex(tex(m, "normalmapTexture"), None, 1024 if kind != "skin" else 1024, key + "_normal", normal=True)
        if kind == "skin" and d and not nrm:
            px = load_px(os.path.join(od, d)); px = resize(px, 1024)
            nrm = f"{name}_skin_normal.jpg"; save_px(normal_from_albedo(px, ch.get("skinBump", 1.8)), os.path.join(od, nrm))
        cull = m.get("backfaceCull", "True") == "True"
        col = [float(x) for x in m.get("diffuseColor", "1 1 1").split()][:3] if not d else [1, 1, 1]
        if not d and rc and "color" in rc: col = rc["color"]
        smooth = c.get("smooth", .35 if kind == "skin" else .3 if kind == "hair" else .8 if kind == "eyes" else .12)
        return {"kind": kind, "albedo": d, "normal": nrm, "alpha": alpha, "fabric": c.get("fabric", ""), "fabricTile": float(c.get("fabricTile", 6)), "twoSided": not cull or kind in ("hair", "card") or c.get("twoSided", False),
                "color": col, "smooth": smooth, "key": key}

    # group objects by material description -> one blender material each
    desc_of = {}
    for o in objs: desc_of[o.name] = mat_for(o)
    groups = {}
    for o in objs:
        d = desc_of[o.name]; k = json.dumps(d, sort_keys=True)
        groups.setdefault(k, []).append(o)
    out_mats = []
    for k, obs in groups.items():
        d = json.loads(k); mname = f"{name}_{d['key']}"
        bm = bpy.data.materials.new(mname); bm.use_nodes = True
        bsdf = bm.node_tree.nodes.get("Principled BSDF")
        if d["albedo"]:
            im = bpy.data.images.load(os.path.join(od, d["albedo"])); tn = bm.node_tree.nodes.new("ShaderNodeTexImage"); tn.image = im
            bm.node_tree.links.new(tn.outputs["Color"], bsdf.inputs["Base Color"])
            if d["alpha"]: bm.node_tree.links.new(tn.outputs["Alpha"], bsdf.inputs["Alpha"]); bm.blend_method = "CLIP" if hasattr(bm, "blend_method") else None
        else: bsdf.inputs["Base Color"].default_value = (*srgb2lin(d["color"]).tolist(), 1)
        bsdf.inputs["Roughness"].default_value = 1 - d["smooth"]
        for o in obs:
            o.data.materials.clear(); o.data.materials.append(bm)
        d["material"] = mname; out_mats.append(d)

    # ---- ambient occlusion baked into the albedo (skin: eye sockets, nostrils, mouth, ears, under the collar; cloth: folds,
    #      under the collar / vest / cardigan, between the legs) -- the clothes and faces looked flat in the sun
    if os.environ.get("MH_AO", "1") == "1":
        import time; t0 = time.time()
        hide = [o for o in objs if desc_of[o.name]["kind"] in ("hair", "card")]
        jobs = []
        for d in out_mats:
            if d["kind"] not in ("skin", "cloth") or not d["albedo"]: continue
            obs = [o for o in objs if o.data.materials and o.data.materials[0].name == d["material"]]
            if obs: jobs.append((d["material"], obs, 1024 if d["kind"] == "skin" else 512))
        aos = bake_ao(jobs, hide, ch.get("aoDist", .08))
        for d in out_mats:
            a = aos.get(d["material"])
            if a is None: continue
            fp = os.path.join(od, d["albedo"]); px = load_px(fp)
            st = ch.get("aoSkin", .75) if d["kind"] == "skin" else ch.get("aoCloth", .65)
            ao = upsample(a, px.shape[0], px.shape[1]); ao = 1 - st * (1 - np.clip(ao, 0, 1) ** 1.3)
            px[..., :3] *= ao[..., None]; save_px(px, fp)
        log("AO", len(aos), "materijala", round(time.time() - t0, 1), "s")

    # ---- join into one mesh (body first)
    for o in objs: o.select_set(False)
    others = [o for o in objs if o != base]
    with bpy.context.temp_override(active_object=base, selected_editable_objects=[base] + others, selected_objects=[base] + others):
        bpy.ops.object.join()
    body = base; body.name = name + "_mesh"; body.data.name = name + "_mesh"
    # drop helper / delete vertex groups (only bone groups stay: the FBX exports deform groups only anyway)
    bones = {b.name for b in rig.data.bones}
    for g in list(body.vertex_groups):
        if g.name not in bones: body.vertex_groups.remove(g)
    # weights: at most 4 per vertex, normalised
    with bpy.context.temp_override(object=body, active_object=body, selected_editable_objects=[body]):
        bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
        bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
    T = tris(body)
    log("UKUPNO", T, "trokuta,", len(body.data.materials), "materijala")
    # face-forward check: MakeHuman faces -Y in Blender -> FBX forward -Z / Unity +Z (default axes)
    rig.name = name; rig.data.name = name + "_rig"
    # T-pose rest (MH_TPOSE=1): tried against the arms-forward retarget; Unity's Humanoid result does not depend on the rest pose
    # (measured), so the A-pose stays (less skinning distortion) and LjudiMH fixes the pose at runtime
    if os.environ.get("MH_TPOSE") == "1": tpose(rig, body)
    # ---- FBX
    fbx = os.path.join(od, name + ".fbx")
    for o in bpy.data.objects: o.select_set(o in (rig, body))
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"ARMATURE", "MESH"}, add_leaf_bones=False,
                             bake_anim=False, use_armature_deform_only=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             mesh_smooth_type="FACE", use_tspace=False, path_mode="STRIP", embed_textures=False, primary_bone_axis="Y", secondary_bone_axis="X")
    meta = {"name": name, "tris": T, "materials": out_mats, "height": float(max((rig.matrix_world @ v.co).z for v in body.data.vertices)),
            "role": ch.get("role", ""), "female": ch["phenotype"].get("gender", .5) < .5}
    json.dump(meta, open(os.path.join(od, name + ".json"), "w"), indent=1)
    log("FBX", fbx, "visina", round(meta["height"], 3))
    if RENDER: render(name, rig, body, RENDER)
    return meta

ARM_BACK = math.radians(float(os.environ.get("MH_ARM_BACK", "0")))
def tpose(rig, body):
    """MakeHuman's rest pose is an A-pose (arms ~45° down). Unity builds the Humanoid avatar from the bind pose as if it were a
       T-pose, so Rocketbox clips retargeted onto it lift the arms (a hand meant for the chest ends up at the mouth). The arms are
       turned out level here and that pose is applied as the new rest pose (mesh deformed with it, then re-bound)."""
    import mathutils
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="POSE")
    # the spine and neck upright first: Unity takes the chest's frame from them, and MakeHuman's natural forward curve would
    # tip every retargeted arm ~28° forward (measured on the walk / idle clips against Rocketbox)
    def align(pb, want, child=None):
        bpy.context.view_layer.update()
        to = rig.pose.bones[child].head if child and child in rig.pose.bones else pb.tail
        d = (to - pb.head).normalized(); q = d.rotation_difference(want)
        m = pb.matrix.copy(); head = m.to_translation()
        r = q.to_matrix().to_4x4() @ mathutils.Matrix(m.to_3x3()).to_4x4(); r.translation = head
        pb.matrix = r
    # by joint positions (spine_03's tail is not where the neck starts): each joint straight above the one below
    for bn, ch in (("spine_01", "spine_02"), ("spine_02", "spine_03"), ("spine_03", "neck_01"), ("neck_01", "head"), ("head", None)):
        pb = rig.pose.bones.get(bn)
        if pb: align(pb, mathutils.Vector((0.0, 0.0, 1.0)), ch)
    # Unity's avatar orientation comes from the shoulder and hip joints (AvatarSetupTool.AvatarComputeOrientation): MakeHuman's
    # shoulders sit ~9 cm in front of its hips, which tips the whole retargeted body back ~10° and the arms forward ~25°.
    # The upper body is leaned back round spine_01 until the shoulder joints are straight above the hip joints.
    bpy.context.view_layer.update()
    pbs = rig.pose.bones
    if all(n in pbs for n in ("upperarm_l", "upperarm_r", "thigh_l", "thigh_r", "spine_01")):
        for _ in range(3):
            bpy.context.view_layer.update()
            arm = (pbs["upperarm_l"].head + pbs["upperarm_r"].head) / 2; leg = (pbs["thigh_l"].head + pbs["thigh_r"].head) / 2
            piv = pbs["spine_01"].head; a = arm - piv
            want_y = leg.y  # MakeHuman faces -Y: depth is the y axis
            ang = math.atan2(a.y, a.z) - math.atan2(want_y - piv.y, math.sqrt(max(1e-6, a.length_squared - (want_y - piv.y) ** 2)))
            q = mathutils.Quaternion((1, 0, 0), ang)
            m = pbs["spine_01"].matrix.copy(); head = m.to_translation()
            r = q.to_matrix().to_4x4() @ mathutils.Matrix(m.to_3x3()).to_4x4(); r.translation = head
            pbs["spine_01"].matrix = r
        bpy.context.view_layer.update()
        arm = (pbs["upperarm_l"].head + pbs["upperarm_r"].head) / 2; leg = (pbs["thigh_l"].head + pbs["thigh_r"].head) / 2
        log("ramena iznad kukova: razlika dubine", round(arm.y - leg.y, 3), "m")
    # legs straight down (Unity takes the body's frame from hips + legs too)
    for side in ("l", "r"):
        for bn, ch in (("thigh_", "calf_"), ("calf_", "foot_")):
            pb = rig.pose.bones.get(bn + side)
            if pb: align(pb, mathutils.Vector((0.0, 0.0, -1.0)), ch + side)
    for side, sx in (("l", 1.0), ("r", -1.0)):
        for bn in ("upperarm_", "lowerarm_", "hand_"):
            pb = rig.pose.bones.get(bn + side)
            if not pb: continue
            bpy.context.view_layer.update()
            d = (pb.tail - pb.head).normalized()
            want = mathutils.Vector((sx * math.cos(ARM_BACK), math.sin(ARM_BACK), 0.0))
            q = d.rotation_difference(want)
            m = pb.matrix.copy(); head = m.to_translation()
            r = q.to_matrix().to_4x4() @ mathutils.Matrix(m.to_3x3()).to_4x4()
            r.translation = head
            pb.matrix = r
            bpy.context.view_layer.update()
    bpy.context.view_layer.update()
    bpy.ops.object.mode_set(mode="OBJECT")
    # bake the pose into the mesh, then make it the rest pose
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(body.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = body.data; body.data = me; me.name = old.name; bpy.data.meshes.remove(old)
    for m in list(body.modifiers):
        if m.type == "ARMATURE": body.modifiers.remove(m)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="POSE")
    bpy.ops.pose.armature_apply(selected=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    m = body.modifiers.new("Armature", "ARMATURE"); m.object = rig
    log("T-poza: ruke vodoravno, primijenjeno kao mirovanje")

def AssetPath(sub, rel):
    p = os.path.join(DATA, sub, rel)
    if os.path.exists(p): return p
    # fall back to searching
    b = os.path.basename(rel)
    for r, ds, fs in os.walk(os.path.join(DATA, sub)):
        if b in fs: return os.path.join(r, b)
    return None
def mhclo_material(mhclo_path, override=None):
    if override: return AssetPath(os.path.relpath(os.path.dirname(os.path.dirname(mhclo_path)), DATA), override) or os.path.join(os.path.dirname(mhclo_path), override)
    if not mhclo_path: return None
    for ln in open(mhclo_path, encoding="utf-8", errors="replace"):
        p = ln.strip().split(None, 1)
        if len(p) == 2 and p[0] == "material": return os.path.join(os.path.dirname(mhclo_path), p[1].strip())
    return None

# ------------------------------------------------------------------ preview render (Eevee, front + 3/4)
def render(name, rig, body, folder):
    os.makedirs(folder, exist_ok=True)
    sc = bpy.context.scene; sc.render.engine = "BLENDER_EEVEE" if "BLENDER_EEVEE" in [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items] else "BLENDER_EEVEE_NEXT"
    sc.render.resolution_x, sc.render.resolution_y = 640, 900
    for m in body.data.materials:
        if m.node_tree:
            for n in m.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image and not n.image.name.endswith("_normal.png"): n.image.colorspace_settings.name = "sRGB"
    w = bpy.data.worlds.new("w"); sc.world = w; w.use_nodes = True; w.node_tree.nodes["Background"].inputs[0].default_value = (.55, .62, .75, 1); w.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")); sun.data.energy = 3.5; sun.rotation_euler = (math.radians(50), 0, math.radians(30)); sc.collection.objects.link(sun)
    H = max((v.co.z) for v in body.data.vertices)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.lens = 50
    for tag, ang, r, zc in (("a", 0, max(2.6, H * 1.9), H * .5), ("b", 35, max(2.6, H * 1.9), H * .5), ("c", 25, .75, H - .12)):
        a = math.radians(ang)
        cam.location = (r * math.sin(a), -r * math.cos(a), zc + (H * .05 if tag != "c" else 0))
        d = (0 - cam.location.x, 0 - cam.location.y, zc - cam.location.z)
        import mathutils
        cam.rotation_euler = mathutils.Vector(d).to_track_quat("-Z", "Y").to_euler()
        sc.render.filepath = os.path.join(folder, f"{name}-{tag}.png"); bpy.ops.render.render(write_still=True)

spec = json.load(open(SPEC))
res = []
for ch in spec["likovi"]:
    if ONLY and ch["name"] not in ONLY: continue
    res.append(build(ch, OUT))
log("GOTOVO", [(r["name"], r["tris"]) for r in res])
