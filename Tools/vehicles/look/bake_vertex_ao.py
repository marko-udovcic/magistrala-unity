"""Bakes ambient occlusion (+ cavity dirt) of the player vans into the GLBs' vertex colours (COLOR_0). Own work, no textures.

Why vertex colours: the vans' source UVs are unusable (VehicleLook.Detail: a third of the paint / plastic triangles have zero UV
area, others span hundreds of units), a proper unwrap + texture bake would need a 2K atlas per van and LOD and a new material
contract. The meshes are dense (LOD0 60-140k vertices), the glTFast shaders already multiply the base colour by COLOR_0, so the
AO costs no texture, no sampler and no shader change; LOD1/LOD2 get their own bake from their own geometry.

What it bakes, per vertex (glTF space, every node's world matrix applied):
  - AO: cosine-weighted hemisphere rays (fixed spiral set, rotated per vertex) against the whole van – body, doors, steering,
    interior – but not the glass, lamp lenses, decals (livery, lettering, wear overlays, plates) or the cab-view rain skin.
    Wheels (wheel_N_mesh) only see their own wheel (they spin; the arch above them is not part of their colour).
    Exterior rays reach .35 m (panel gaps, grille depth, lamp surrounds, arches, door seams, under mirrors), interior .6 m.
  - the result as a multiplier: c = 1 - strength * (1 - ao), floored; on the Galeb a warm dirt tint in the cavities (old van).
  - lamps (reflector bowls, bulbs, lenses), glass, mirrors, gauges, needles, plates and decals stay white (TruckLights / the
    authored textures read as before).

Idempotent: the colour accessors are named "vao"; a second run overwrites them in place (same size), never appends twice.
Run AFTER every other GLB pass (Tools/kombi-l4h1/finish_glb.py, Tools/vehicles/galeb/*.py, livery) – primitives appended
later would have no COLOR_0. See docs/kombiji-realizam.md for the whole order.

usage: Blender -b --factory-startup -P bake_vertex_ao.py -- <van id> <file.glb> [more.glb ...]
       van id: galebl3h2 | sprinter | mali | l4h1  (selects the dirt tint / strength)
"""
import json, math, struct, sys, time
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
VAN, FILES = argv[0], argv[1:]

# materials that neither occlude nor get AO (transparent, emissive-lit, textured overlays the AO would muddy)
SKIP = {"Glass", "Glass_Dark", "Lamp_Lens", "Lamp_Reflector", "Lights_Front", "Lights_Brake", "Lights_Reverse", "Lights_Indicator",
        "Lights_Marker", "Lights_Fog", "Reflector_Red", "Mirror_Glass", "Gauges", "Needle", "Plate", "Firm_Livery", "Galeb_Lettering",
        "Galeb_Wear_Side", "Galeb_Wear_Rear", "Cluster_Glass", "Cluster_Lamp"}
# receive AO, but are no occluders (decals sit 4 mm over the paint; their own AO is that of the paint below)
NO_OCCLUDE = SKIP
INTERIOR = {"Interior_Dash", "Interior_Seat", "Interior_Trim", "Gauges"}
SKIP_NODES = {"windscreen_fx"}

# per van: AO strength exterior / interior, floor, dirt tint in the cavities (linear RGB)
PROFILE = {
    "galebl3h2": dict(ext=.95, int=.7, floor=.28, tint=(.78, .68, .55), tintAmt=.55),
    "sprinter": dict(ext=.85, int=.65, floor=.3, tint=(.9, .88, .85), tintAmt=.2),
    "mali": dict(ext=.85, int=.65, floor=.3, tint=(.9, .88, .85), tintAmt=.2),
    "l4h1": dict(ext=.85, int=.65, floor=.3, tint=(.9, .88, .85), tintAmt=.2),
}[VAN]

N_RAYS = 40
EXT_DIST, INT_DIST = .35, .6


def read(path):
    raw = open(path, "rb").read()
    magic, ver, total = struct.unpack_from("<III", raw)
    assert magic == 0x46546C67 and ver == 2
    n, kind = struct.unpack_from("<II", raw, 12); doc = json.loads(raw[20:20 + n])
    size, kind = struct.unpack_from("<II", raw, 20 + n)
    return doc, bytearray(raw[28 + n:28 + n + size])


def write(path, doc, binary):
    binary += b"\0" * (-len(binary) % 4)
    doc["buffers"][0]["byteLength"] = len(binary)
    text = json.dumps(doc, separators=(",", ":"), ensure_ascii=True).encode(); text += b" " * (-len(text) % 4)
    raw = struct.pack("<III", 0x46546C67, 2, 28 + len(text) + len(binary))
    raw += struct.pack("<II", len(text), 0x4E4F534A) + text + struct.pack("<II", len(binary), 0x004E4942) + binary
    open(path, "wb").write(raw)


CT = {5126: ("<f4", 4), 5125: ("<u4", 4), 5123: ("<u2", 2), 5121: ("u1", 1)}
NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def acc_read(doc, binary, i):
    a = doc["accessors"][i]; bv = doc["bufferViews"][a["bufferView"]]
    dt, sz = CT[a["componentType"]]; nc = NC[a["type"]]
    off = bv.get("byteOffset", 0) + a.get("byteOffset", 0); stride = bv.get("byteStride", sz * nc)
    if stride == sz * nc:
        arr = np.frombuffer(binary, dtype=dt, count=a["count"] * nc, offset=off).reshape(a["count"], nc)
    else:
        arr = np.stack([np.frombuffer(binary, dtype=dt, count=nc, offset=off + k * stride) for k in range(a["count"])])
    return arr.astype(np.float64 if dt == "<f4" else np.int64)


def node_matrix(n):
    if "matrix" in n: return np.array(n["matrix"], dtype=np.float64).reshape(4, 4).T
    t = n.get("translation", [0, 0, 0]); r = n.get("rotation", [0, 0, 0, 1]); s = n.get("scale", [1, 1, 1])
    x, y, z, w = r
    R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    M = np.eye(4); M[:3, :3] = R * np.array(s)[None, :]; M[:3, 3] = t; return M


def ray_set(n):
    """cosine-weighted hemisphere directions (z up), a golden-angle spiral: even, noise-free"""
    out = []
    for k in range(n):
        r = math.sqrt((k + .5) / n); phi = k * 2.399963229728653
        out.append((r * math.cos(phi), r * math.sin(phi), math.sqrt(max(0., 1 - r * r))))
    return np.array(out)


def bake(path):
    t0 = time.time()
    doc, binary = read(path)
    nodes, meshes, mats = doc["nodes"], doc["meshes"], doc.get("materials", [])
    # world matrices + which "group" (main body / one wheel) each mesh node belongs to
    world, group = {}, {}
    def walk(i, M, g):
        n = nodes[i]; W = M @ node_matrix(n); world[i] = W
        name = n.get("name", "")
        if name.startswith("wheel_") and len(name) == 7: g = name
        group[i] = g
        for c in n.get("children", []): walk(c, W, g)
    for sc in doc.get("scenes", [{"nodes": list(range(len(nodes)))}]):
        for r in sc["nodes"]: walk(r, np.eye(4), "main")
    # gather per POSITION accessor: owning node (first seen), material, whether it occludes
    owner = {}  # pos accessor -> (node, prim)
    occ_tris = {}  # group -> list of (Nx3 verts, Mx3 tris)
    for ni, n in enumerate(nodes):
        if "mesh" not in n or ni not in world: continue
        if n.get("name", "") in SKIP_NODES: continue
        W = world[ni]; g = group[ni]
        for p in meshes[n["mesh"]]["primitives"]:
            if p.get("mode", 4) != 4: continue
            mname = mats[p["material"]]["name"] if "material" in p else ""
            pa = p["attributes"]["POSITION"]
            owner.setdefault(pa, (ni, p, mname))
            if mname in NO_OCCLUDE: continue
            v = acc_read(doc, binary, pa); v = (np.c_[v, np.ones(len(v))] @ W.T)[:, :3]
            idx = acc_read(doc, binary, p["indices"]).reshape(-1, 3) if "indices" in p else np.arange(len(v)).reshape(-1, 3)
            occ_tris.setdefault(g, []).append((v, idx))
    trees = {}
    for g, parts in occ_tris.items():
        V, T, off = [], [], 0
        for v, idx in parts: V.append(v); T.append(idx + off); off += len(v)
        V = np.concatenate(V); T = np.concatenate(T)
        trees[g] = BVHTree.FromPolygons([Vector(x) for x in V], [tuple(int(a) for a in t) for t in T], epsilon=0.0)
    print(f"  {path.split('/')[-1]}: BVH {', '.join(f'{g}:{sum(len(i) for _, i in parts)}' for g, parts in occ_tris.items())} tri, {time.time() - t0:.1f}s")
    dirs = ray_set(N_RAYS)
    P = PROFILE; tint = np.array(P["tint"])
    colours = {}  # pos accessor -> uint8 Nx4
    nAO = 0
    for pa, (ni, p, mname) in owner.items():
        cnt = doc["accessors"][pa]["count"]
        col = np.full((cnt, 4), 255, np.uint8); colours[pa] = col
        if mname in SKIP or "NORMAL" not in p["attributes"]: continue
        tree = trees.get(group[ni]);
        if tree is None: continue
        W = world[ni]
        v = (np.c_[acc_read(doc, binary, pa), np.ones(cnt)] @ W.T)[:, :3]
        nrm = acc_read(doc, binary, p["attributes"]["NORMAL"]) @ np.linalg.inv(W[:3, :3])  # (inverse transpose, row vectors)
        nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-9)
        interior = mname in INTERIOR
        dist = INT_DIST if interior else EXT_DIST
        strength = P["int"] if interior else P["ext"]
        ao = np.ones(cnt)
        for k in range(cnt):
            nv = nrm[k]; o = v[k] + nv * .002
            a = np.array((1., 0, 0)) if abs(nv[0]) < .9 else np.array((0, 1., 0))
            t1 = np.cross(nv, a); t1 /= np.linalg.norm(t1); t2 = np.cross(nv, t1)
            rot = (k * 0.618034) % 1 * 6.2831853; cr, sr = math.cos(rot), math.sin(rot)
            u1 = t1 * cr + t2 * sr; u2 = -t1 * sr + t2 * cr
            ws = dirs[:, 0:1] * u1 + dirs[:, 1:2] * u2 + dirs[:, 2:3] * nv
            O = Vector(o); occ = 0.
            for d in ws:
                hit = tree.ray_cast(O, Vector(d), dist)
                if hit[0] is not None: occ += 1. - (hit[3] / dist) ** 1.5 * .7
            ao[k] = 1. - occ / N_RAYS
        nAO += cnt
        m = np.clip(1. - strength * (1. - ao), P["floor"], 1.)
        dirt = ((1. - ao) * P["tintAmt"])[:, None]
        rgb = m[:, None] * (1. - dirt + dirt * tint[None, :])
        col[:, :3] = np.clip(rgb * 255 + .5, 0, 255).astype(np.uint8)
    # write: one COLOR_0 accessor per POSITION accessor (shared by the primitives that share the positions)
    acc_of = {}
    for m in meshes:
        for p in m["primitives"]:
            pa = p["attributes"].get("POSITION")
            if pa is None or pa not in colours: continue
            if "COLOR_0" in p["attributes"]:
                ca = p["attributes"]["COLOR_0"]; a = doc["accessors"][ca]
                if a.get("name") != "vao": print("  ! foreign COLOR_0 kept on", m.get("name")); continue
                acc_of[pa] = ca
            if pa not in acc_of:
                data = colours[pa].tobytes(); off = len(binary) + (-len(binary) % 4)
                binary += b"\0" * (off - len(binary)) + data
                doc["bufferViews"].append({"buffer": 0, "byteOffset": off, "byteLength": len(data), "target": 34962})
                doc["accessors"].append({"bufferView": len(doc["bufferViews"]) - 1, "componentType": 5121, "normalized": True,
                                         "count": len(colours[pa]), "type": "VEC4", "name": "vao"})
                acc_of[pa] = len(doc["accessors"]) - 1
            else:
                a = doc["accessors"][acc_of[pa]]; bv = doc["bufferViews"][a["bufferView"]]
                off = bv.get("byteOffset", 0) + a.get("byteOffset", 0); data = colours[pa].tobytes()
                assert bv["byteLength"] >= len(data); binary[off:off + len(data)] = data
            p["attributes"]["COLOR_0"] = acc_of[pa]
    write(path, doc, binary)
    print(f"  {path.split('/')[-1]}: AO on {nAO} vertices, {time.time() - t0:.1f}s")


for f in FILES:
    bake(f)
