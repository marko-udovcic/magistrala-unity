"""Cab kit for the four player vans (kabina, 28. 11. 2026): a real instrument cluster and a head unit, written straight into the
final GLBs. Own work, no brands. Run BEFORE bake_vertex_ao.py (that one must stay the last GLB step).

What was wrong: the build scripts (BalkanDriver assets-src/*/scripts/vlib.build_gauges, k2_build.py) put the dials on ONE flat quad
facing the eye, 12 mm in front of the dash at its centre ray, with a thin visor plate floating above it. The quad's top half stood
above the dash top and its edges in the air (Marko: "ispadaju iz okvira oni brojčanici").

What this pass does (per GLB, LOD0 / LOD1 / LOD2):
  - removes the old "Gauges" quad's geometry and the old visor (the Interior_Dash triangles inside the visor's box);
  - builds a binnacle: a rounded tube (outer wall reaching 6 cm back into the dash, rim, inner wall) whose top runs out into a
    hood over the face; the face (2:1, the quad's width) sits flush inside it, behind a slightly tilted dark cover glass;
  - face = a 32 x 16 grid textured from the van's atlas (cab_textures.py, region A) – material "Gauges", image "gauges" replaced;
  - chrome bezel rings round both big dials, dark hub caps;
  - needles: needle_speed / needle_rpm moved to the printed dial centres (same node frame as before, so CabinRig's rotation
    convention holds), tapered ridged needles with a tail; LOD0 also gets needle_fuel / needle_temp (mini gauges) and the lamp
    overlays arrow_left / arrow_right (TurnSignals lights them) and lamp_beam (CabinRig, dipped beam on);
  - a head unit (single module 190 x 95 mm) on the centre stack: textured face (region B), black bezel box reaching back into
    the dash, two knobs with chrome rims. The display region (atlas B) is where an in-game radio can draw later.
Idempotent guard: a processed file carries asset.extras.cab_kit and is skipped (restore the GLB from git to re-run).

usage: Blender -b --factory-startup -P Tools/vehicles/look/cab_kit.py -- <van id> <atlas.png> <lod0.glb> [lod1.glb lod2.glb]
       van id: l4h1 | galebl3h2 | sprinter | mali
"""
import json, math, os, struct, sys
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cab_layout as LY

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
VAN, ATLAS, FILES = argv[0], argv[1], argv[2:]
V = LY.VANS[VAN]
VERSION = 1
TEX = [0]
DEBUG = os.environ.get("CAB_DEBUG") == "1"
FRAME = {}  # the LOD0 cluster frame, reused for LOD1 / LOD2   # texture index of the atlas in the file being processed

# head unit: approximate centre on the centre stack (glTF metres: +X driver side / left, +Y up, +Z forward) and the
# stack's facing (towards the cab); found with ray probes along the centre line (docs/kombiji-realizam.md, "cab kit")
RADIO = {
    "l4h1": dict(c=(0.0, 1.315, 1.85), n=(0.0, .42, -.91)),
    "galebl3h2": dict(c=(0.0, 1.315, 1.67), n=(0.0, .42, -.91)),
    "sprinter": dict(c=(0.0, 1.385, 1.905), n=(0.0, .40, -.92)),
    "mali": dict(c=(0.0, 1.035, .72), n=(0.0, .2, -.98)),
}[VAN]

# ------------------------------------------------------------------ GLB io (same conventions as bake_vertex_ao.py)
CT = {5126: ("<f4", 4), 5125: ("<u4", 4), 5123: ("<u2", 2), 5121: ("u1", 1)}
NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def read(path):
    raw = open(path, "rb").read()
    magic, ver, total = struct.unpack_from("<III", raw); assert magic == 0x46546C67 and ver == 2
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


def acc_read(doc, binary, i):
    a = doc["accessors"][i]; bv = doc["bufferViews"][a["bufferView"]]
    dt, sz = CT[a["componentType"]]; nc = NC[a["type"]]
    off = bv.get("byteOffset", 0) + a.get("byteOffset", 0); stride = bv.get("byteStride", sz * nc)
    if stride == sz * nc:
        arr = np.frombuffer(binary, dtype=dt, count=a["count"] * nc, offset=off).reshape(a["count"], nc)
    else:
        arr = np.stack([np.frombuffer(binary, dtype=dt, count=nc, offset=off + k * stride) for k in range(a["count"])])
    if a.get("normalized") and dt != "<f4": arr = arr / float(np.iinfo(np.dtype(dt)).max)
    return arr.astype(np.float64 if dt == "<f4" else np.int64)


def blob(binary, data, target=None):
    off = len(binary) + (-len(binary) % 4)
    binary += b"\0" * (off - len(binary)) + data
    bv = {"buffer": 0, "byteOffset": off, "byteLength": len(data)}
    if target: bv["target"] = target
    return bv


def acc_add(doc, binary, arr, kind):
    """append an accessor: kind 'pos' / 'vec3' / 'vec2' (float) or 'idx' (uint32)"""
    if kind == "idx":
        data = np.ascontiguousarray(arr, dtype="<u4").ravel(); doc["bufferViews"].append(blob(binary, data.tobytes(), 34963))
        doc["accessors"].append({"bufferView": len(doc["bufferViews"]) - 1, "componentType": 5125, "count": int(len(data)), "type": "SCALAR"})
    else:
        data = np.ascontiguousarray(arr, dtype="<f4"); doc["bufferViews"].append(blob(binary, data.tobytes(), 34962))
        a = {"bufferView": len(doc["bufferViews"]) - 1, "componentType": 5126, "count": int(len(data)), "type": "VEC3" if data.shape[1] == 3 else "VEC2"}
        if kind == "pos": a["min"] = [float(x) for x in data.min(0)]; a["max"] = [float(x) for x in data.max(0)]
        doc["accessors"].append(a)
    return len(doc["accessors"]) - 1


def node_matrix(n):
    if "matrix" in n: return np.array(n["matrix"], dtype=np.float64).reshape(4, 4).T
    t = n.get("translation", [0, 0, 0]); r = n.get("rotation", [0, 0, 0, 1]); s = n.get("scale", [1, 1, 1])
    x, y, z, w = r
    R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    M = np.eye(4); M[:3, :3] = R * np.array(s)[None, :]; M[:3, 3] = t; return M


# ------------------------------------------------------------------ geometry builder (model space, glTF axes)
class Geo:
    """triangle soup with per-vertex normals / uvs, grouped by material name"""
    def __init__(self): self.parts = {}

    def add(self, mat, P, N, UV, T):
        p = self.parts.setdefault(mat, [[], [], [], [], 0])
        p[0].append(np.asarray(P, float)); p[1].append(np.asarray(N, float)); p[2].append(np.asarray(UV, float))
        p[3].append(np.asarray(T, np.int64) + p[4]); p[4] += len(P)

    def get(self, mat):
        p = self.parts.get(mat)
        if not p: return None
        return np.concatenate(p[0]), np.concatenate(p[1]), np.concatenate(p[2]), np.concatenate(p[3])


def norm(v):
    v = np.asarray(v, float); return v / max(np.linalg.norm(v), 1e-12)


def strip(rows, closed, smooth_toward=None):
    """quads between consecutive rows of points (rows: list of (k,3) arrays, same k). Returns P, N, T.
    Normals: averaged face normals within this strip; flipped to point away from `smooth_toward(point)` hint fn if given."""
    R = len(rows); K = len(rows[0]); P = np.concatenate(rows)
    T = []
    kk = K if closed else K - 1
    for r in range(R - 1):
        for k in range(kk):
            a = r * K + k; b = r * K + (k + 1) % K; c = (r + 1) * K + (k + 1) % K; d = (r + 1) * K + k
            T += [(a, b, c), (a, c, d)]
    T = np.array(T, np.int64)
    N = np.zeros_like(P)
    fn = np.cross(P[T[:, 1]] - P[T[:, 0]], P[T[:, 2]] - P[T[:, 0]])
    for j in range(3): np.add.at(N, T[:, j], fn)
    N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-12)
    if smooth_toward is not None:
        ref = smooth_toward(P)  # desired outward direction per vertex
        if np.sum(np.einsum("ij,ij->i", N, ref)) < 0: N = -N; T = T[:, ::-1]
    return P, N, T


def grid(o, ax, ay, w, h, nx, ny, uv_rect, normal):
    """flat grid centred at o spanning w along ax and h along ay; uv_rect = (u0, v0, u1, v1) glTF (v0 = top row)"""
    P, UV = [], []
    for j in range(ny + 1):
        for i in range(nx + 1):
            fx, fy = i / nx, j / ny
            P.append(o + ax * (fx - .5) * w + ay * (fy - .5) * h)
            UV.append((uv_rect[0] + (uv_rect[2] - uv_rect[0]) * fx, uv_rect[3] + (uv_rect[1] - uv_rect[3]) * fy))
    T = []
    for j in range(ny):
        for i in range(nx):
            a = j * (nx + 1) + i; b = a + 1; c = a + nx + 2; d = a + nx + 1
            T += [(a, b, c), (a, c, d)]
    P = np.array(P); T = np.array(T, np.int64)
    if np.dot(np.cross(P[T[0, 1]] - P[T[0, 0]], P[T[0, 2]] - P[T[0, 0]]), normal) < 0: T = T[:, ::-1]
    return P, np.tile(normal, (len(P), 1)), np.array(UV), T


def rounded_rect(w, h, r, n=6):
    """counter-clockwise outline (x right, y up), with outward normals"""
    pts, nrm = [], []
    for cx, cy, a0 in ((w / 2 - r, -h / 2 + r, -90), (w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90), (-w / 2 + r, -h / 2 + r, 180)):
        for i in range(n + 1):
            a = math.radians(a0 + 90 * i / n); pts.append((cx + r * math.cos(a), cy + r * math.sin(a))); nrm.append((math.cos(a), math.sin(a)))
    return np.array(pts), np.array(nrm)


def lathe(c, ax, ay, az, profile, seg=64, a0=0.0, a1=360.0, out_from=-.02):
    """revolve (radius, height) profile about az through c; returns P, N, T (smooth)"""
    rows = []
    closed = abs(a1 - a0) >= 359.9
    nseg = seg if closed else seg + 1
    for (rad, hz) in profile:
        row = []
        for i in range(nseg):
            a = math.radians(a0 + (a1 - a0) * i / seg)
            row.append(c + ax * rad * math.cos(a) + ay * rad * math.sin(a) + az * hz)
        rows.append(np.array(row))
    # transpose: strip runs along the profile; build quads row by row
    o = c + az * out_from
    return strip(rows, closed, lambda P: P - o)


# ------------------------------------------------------------------ the pass
def world_mats(doc):
    nodes = doc["nodes"]; W, parent = {}, {}
    def walk(i, M):
        W[i] = M @ node_matrix(nodes[i])
        for c in nodes[i].get("children", []): parent[c] = i; walk(c, W[i])
    for sc in doc.get("scenes", [{"nodes": list(range(len(nodes)))}]):
        for r in sc["nodes"]: walk(r, np.eye(4))
    return W, parent


def find(doc, name):
    for i, n in enumerate(doc["nodes"]):
        if n.get("name") == name: return i
    return None


def mat_index(doc, name):
    for i, m in enumerate(doc["materials"]):
        if m.get("name") == name: return i
    return None


def process(path, lod):
    doc, binary = read(path)
    if doc.get("asset", {}).get("extras", {}).get("cab_kit"):
        print(f"  {os.path.basename(path)}: already has the cab kit, skipped"); return
    W, parent = world_mats(doc)
    nodes, meshes = doc["nodes"], doc["meshes"]
    ib = find(doc, "body"); body = nodes[ib]; Wb = W[ib]; Wbi = np.linalg.inv(Wb)
    prims = meshes[body["mesh"]]["primitives"]
    gi = mat_index(doc, "Gauges")
    TEX[0] = doc["materials"][gi]["pbrMetallicRoughness"]["baseColorTexture"]["index"]
    gp = next(p for p in prims if p.get("material") == gi)
    q = (np.c_[acc_read(doc, binary, gp["attributes"]["POSITION"]), np.ones(4)] @ Wb.T)[:, :3]
    quv = acc_read(doc, binary, gp["attributes"]["TEXCOORD_0"])
    eye = W[find(doc, "a_eye")][:3, 3]
    # frame of the old quad: r = +u of its texture, up = -v (glTF v runs down), n towards the eye
    c0 = q.mean(0)
    A = np.c_[quv - quv.mean(0)]; sol = np.linalg.lstsq(A, q - c0, rcond=None)[0]   # d(pos)/d(u), d(pos)/d(v)
    r = norm(sol[0]); up = norm(-sol[1]); GW = np.linalg.norm(sol[0]); GH = np.linalg.norm(sol[1])
    n = norm(np.cross(r, up))
    if np.dot(n, eye - c0) < 0: n = -n
    up = norm(np.cross(n, r))
    if np.dot(up, (0, 1, 0)) < 0: up = -up
    print(f"  {os.path.basename(path)}: old quad {GW:.3f} x {GH:.3f} m at {np.round(c0, 3)}, n {np.round(n, 2)}")

    # ---- remove the old visor: Interior_Dash triangles inside its box (local frame of the quad)
    di = mat_index(doc, "Interior_Dash")
    removed = 0
    for p in prims:
        if p.get("material") != di: continue
        v = acc_read(doc, binary, p["attributes"]["POSITION"]); v = (np.c_[v, np.ones(len(v))] @ Wb.T)[:, :3] - c0
        lx, ly, lz = v @ r, v @ up, v @ n
        inside = (np.abs(lx) <= GW * .575 + .004) & (ly >= GH / 2 - .002) & (ly <= GH / 2 + .03) & (lz >= -.006) & (lz <= .085)
        t = acc_read(doc, binary, p["indices"]).reshape(-1, 3)
        keep = ~(inside[t[:, 0]] & inside[t[:, 1]] & inside[t[:, 2]])
        removed += int((~keep).sum())
        if (~keep).any(): p["indices"] = acc_add(doc, binary, t[keep], "idx")
    print(f"    old visor: {removed} triangles removed")

    # occluders for the line-of-sight / head-unit probes (body + doors, no glass / gauges / steering)
    skipm = {mat_index(doc, m) for m in ("Glass", "Glass_Dark", "Gauges", "Needle", "Mirror_Glass")}
    Vs, Ts, off = [], [], 0
    for ni, nd in enumerate(nodes):
        if "mesh" not in nd or ni not in W: continue
        if nd.get("name", "").startswith(("steering", "needle", "wheel", "windscreen", "plate", "firm_marking", "mglass")): continue
        for p in meshes[nd["mesh"]]["primitives"]:
            if p.get("material") in skipm or p.get("mode", 4) != 4: continue
            v = acc_read(doc, binary, p["attributes"]["POSITION"]); v = (np.c_[v, np.ones(len(v))] @ W[ni].T)[:, :3]
            t = acc_read(doc, binary, p["indices"]).reshape(-1, 3)
            Vs.append(v); Ts.append(t + off); off += len(v)
    Vall = np.concatenate(Vs); Tall = np.concatenate(Ts)

    # ---- cluster frame. The source dashboards have a cluster recess under a cowl lip; the old quad stood behind and above
    # that lip (the lip crossed the dials, the quad's top stood out above it). Scan the eye's view in the vertical plane
    # through the old quad: the recess is the band of directions that reach deep (at most 10 cm short of the old quad);
    # the face is centred in that band, sized to fit it (2:1, at most the old width), and pushed towards the eye until no
    # dash surface covers any part of it.
    tree = BVHTree.FromPolygons([Vector(x) for x in Vall], [tuple(int(a) for a in t) for t in Tall], epsilon=0.0)
    d0 = c0 - eye; D0 = np.linalg.norm(d0); hz = norm(np.array((d0[0], 0, d0[2]))); p0 = math.degrees(math.asin(d0[1] / D0))
    def cast(dirv, maxd=3.0):
        h = tree.ray_cast(Vector(eye), Vector(norm(dirv)), maxd); return h[3] if h[0] is not None else maxd
    def pdir(pdeg, ydeg=0.0):
        side = norm(np.cross(hz, (0, 1, 0)))
        q = math.radians(pdeg); yv = math.radians(ydeg)
        f = hz * math.cos(yv) + side * math.sin(yv)
        return f * math.cos(q) + np.array((0, 1, 0)) * math.sin(q)
    deep = lambda pd, yd=0.0: cast(pdir(pd, yd)) >= D0 - .1
    lo = hi = p0
    if deep(p0):
        while hi < p0 + 15 and deep(hi + .25): hi += .25
        while lo > p0 - 20 and deep(lo - .25): lo -= .25
    lip = hi < p0 + 14.9 and cast(pdir(hi + .5)) < D0 - .05     # a cowl lip above the band
    pc = (lo + hi) / 2; dc = norm(pdir(pc)); Dc = min(cast(dc), D0 + .05)
    # lateral room at the band centre
    yl = yr = 0.0
    while yl < 20 and deep(pc, yl + .25): yl += .25
    while yr > -20 and deep(pc, yr - .25): yr -= .25
    ang_h = max(hi - lo - 1.6, 4.0); ang_w = (yl - yr) - 2.0
    Hi = min(2 * Dc * math.tan(math.radians(ang_h / 2)), GW / 2 * 1.05)
    Wi = min(2 * Hi, 2 * Dc * math.tan(math.radians(ang_w / 2)) * .94, GW * 1.05); Hi = Wi / 2; s = Wi / LY.UNITS_W
    pcy = (yl + yr) / 2; dc = norm(pdir(pc, pcy))
    n = -dc; r = norm(np.cross(dc, (0, 1, 0))); r = r if np.dot(r, sol[0]) > 0 else -r; up = norm(np.cross(n, r))
    if up[1] < 0: up = -up
    def clear(c, w, h):
        for fx in np.linspace(-.5, .5, 9):
            for fy in np.linspace(-.5, .5, 5):
                pt = c + r * fx * w + up * fy * h; d = pt - eye; L = np.linalg.norm(d)
                if tree.ray_cast(Vector(eye), Vector(d / L), L - .002)[0] is not None: return False
        return True
    # the steering wheel (rim + hub) only scores: prefer the place / size it covers least
    SV, ST, o2 = [], [], 0
    for ni, nd in enumerate(nodes):
        if ni in W and "mesh" in nd and nd.get("name", "").startswith("steering"):
            for p in meshes[nd["mesh"]]["primitives"]:
                v = acc_read(doc, binary, p["attributes"]["POSITION"]); SV.append((np.c_[v, np.ones(len(v))] @ W[ni].T)[:, :3])
                ST.append(acc_read(doc, binary, p["indices"]).reshape(-1, 3) + o2); o2 += len(v)
    stree = BVHTree.FromPolygons([Vector(x) for x in np.concatenate(SV)], [tuple(int(a) for a in t) for t in np.concatenate(ST)], epsilon=0.0) if SV else None
    def seen(c, w, h):
        if stree is None: return 1.0
        k = t = 0
        for fx in np.linspace(-.45, .45, 9):
            for fy in np.linspace(-.45, .45, 5):
                pt = c + r * fx * w + up * fy * h; d = pt - eye; L = np.linalg.norm(d); wgt = .3 if fy < -.4 else (1.0 if fy > .4 else 2.0 - abs(fy) * 2.2); t += wgt   # bottom row: the dials' empty gap; the middle (needles, numbers) counts most
                if stree.ray_cast(Vector(eye), Vector(d / L), L)[0] is None: k += wgt
        return k / t
    best = None
    pushes = (.012, .02, .03, .04) if lip else (-.004, .004, .012, .02, .03, .045, .06)
    base_p, base_d = (pc, Dc) if lip else (p0, D0)
    for push in pushes:
        for k in np.arange(1.0, .59, -.02):
            for sh in np.arange(-4, 6.01, .5):
                dd = norm(pdir(base_p + sh, pcy)); c = eye + dd * (base_d - push)
                if not clear(c, Wi * k, Hi * k): continue
                sc = k ** 3 * seen(c, Wi * k, Hi * k) ** 4
                if DEBUG and k == 1.0: print(f"      cand push {push} sh {sh}: seen {seen(c, Wi, Hi):.2f}")
                if best is None or sc > best[0] + 1e-6: best = (sc, k, push, sh, c)
        if lip and best and best[1] > .9: break
    sc, k, push, sh, fc = best if best else (0, 1.0, .012, 0, eye + dc * (base_d - .012))
    print(f"    steering leaves {seen(fc, Wi * k, Hi * k) * 100:.0f} % of the face in sight (shift {sh} deg, push {push * 1000:.0f} mm)")
    n = norm(eye - fc); r = norm(np.cross(-n, (0, 1, 0))); r = r if np.dot(r, sol[0]) > 0 else -r; up = norm(np.cross(n, r))
    if up[1] < 0: up = -up
    Wi *= k; Hi *= k; s = Wi / LY.UNITS_W; blocked = 0 if best else -1
    print(f"    recess band {lo:.1f}..{hi:.1f} deg (old quad at {p0:.1f}), yaw {yr:.1f}..{yl:.1f}, lip {lip}; "
          f"face {Wi * 1000:.0f} x {Hi * 1000:.0f} mm at {np.round(fc, 3)}, {np.linalg.norm(fc - eye) * 1000:.0f} mm from the eye, {blocked} rays blocked")
    # LOD1 / LOD2: the very same cluster as LOD0 (their needles hang under LOD0's pivots, PlayerTruck.AddLods)
    if lod == 0: FRAME.update(fc=fc, r=r, up=up, n=n, Wi=Wi, Hi=Hi, lip=lip)
    elif FRAME: fc, r, up, n, Wi, Hi, lip = (FRAME[k_] for k_ in ("fc", "r", "up", "n", "Wi", "Hi", "lip")); s = Wi / LY.UNITS_W
    HOOD = (.016, .03) if lip else (.018, .066)   # bottom / top rim depth: a slim bezel under a source cowl, else a hood
    geo = Geo()
    def F(x, y, z=0.0): return fc + r * x + up * y + n * z   # face frame -> model
    # face grid (atlas region A)
    u0, v0 = LY.canvas_uv(-40, 40); u1, v1 = LY.canvas_uv(40, 0)
    geo.add("Gauges", *grid(fc, r, up, Wi, Hi, 32 if lod < 2 else 4, 16 if lod < 2 else 2, (u0, v0, u1, v1), n))
    # binnacle tube: rounded rect, inner opening Wi x Hi, wall .011, depth: bottom lip 18 mm, hood 66 mm
    rc, wall, zb = .022, .011, -.065
    io, inn = rounded_rect(Wi, Hi, rc, 6 if lod < 2 else 2)
    oo = io + inn * wall
    def zf(y):
        t = np.clip((y + Hi / 2) / Hi, 0, 1); t = t * t * (3 - 2 * t)
        return HOOD[0] + (HOOD[1] - HOOD[0]) * t ** 1.4
    zfi = zf(io[:, 1])
    lip = .004  # rounded front lip: one extra row
    rows_outer = [np.array([F(x, y, zb) for x, y in oo]), np.array([F(x, y, z - lip) for (x, y), z in zip(oo, zfi)])]
    rim_mid = io + inn * wall * .5
    rows_rim = [rows_outer[1], np.array([F(x, y, z) for (x, y), z in zip(rim_mid, zfi + .0015)]), np.array([F(x, y, z - .001) for (x, y), z in zip(io, zfi)])]
    rows_inner = [rows_rim[2], np.array([F(x, y, -.003) for x, y in io])]
    ctr = lambda P: P - (fc + n * ((P - fc) @ n)[:, None])     # away from the tube axis
    for rows, hint in ((rows_outer, lambda P: ctr(P)), (rows_rim, lambda P: np.tile(n, (len(P), 1)) + ctr(P) * 3), (rows_inner, lambda P: -ctr(P))):
        P, N, T = strip(rows, True, hint); geo.add("Interior_Dash", P, N, np.zeros((len(P), 2)), T)
    # the hood's back: close the tube behind the face (a cap at zb), hidden in the dash / seen through gaps from above
    capP = np.vstack([F(0, 0, zb)[None, :], rows_outer[0]]); K = len(oo)
    capT = np.array([(0, 1 + (k + 1) % K, 1 + k) for k in range(K)], np.int64)
    if np.dot(np.cross(capP[capT[0, 1]] - capP[0], capP[capT[0, 2]] - capP[0]), -n) < 0: capT = capT[:, ::-1]
    geo.add("Interior_Dash", capP, np.tile(-n, (len(capP), 1)), np.zeros((len(capP), 2)), capT)

    dials = LY.dial_centres(V)
    centres = [F(ux * s, (uy - LY.FACE_CY) * s) for ux, uy in dials]
    R = V["dial_r"] * s
    if lod < 2:
        # chrome bezel rings (half-round, 2.4 mm) and hub caps
        for cc in centres:
            prof = [(R + .0002 + .0024 * math.cos(a), .0024 * math.sin(a)) for a in np.linspace(math.pi, 0, 7)]
            P, N, T = lathe(cc, r, up, n, prof, 72)
            geo.add("Chrome", P, N, np.zeros((len(P), 2)), T)
        hubs = [(cc, .0085) for cc in centres] + [(F(ux * s, (uy + LY.MINI_DY - LY.FACE_CY) * s), .0042) for ux, uy in dials]
        for cc, hr in hubs:
            prof = [(0, .0085), (hr * .6, .0083), (hr * .95, .007), (hr, .0055)]
            P, N, T = lathe(cc, r, up, n, prof, 24)
            geo.add("Interior_Dash", P, N, np.zeros((len(P), 2)), T)
        # cover glass: inside the tube, tilted (top further out) and bowed, 3 x 2 cells
        gP, gUV = [], []
        for j in range(5):
            for i in range(9):
                fx, fy = i / 8 - .5, j / 4 - .5
                gP.append(F(fx * (Wi + .006), fy * (Hi + .006), .0105 + .008 * (fy + .5) + .002 * (1 - (2 * fx) ** 2)))
        gT = []
        for j in range(4):
            for i in range(8):
                a = j * 9 + i; gT += [(a, a + 1, a + 10), (a, a + 10, a + 9)]
        gP = np.array(gP); gT = np.array(gT, np.int64)
        gN = np.zeros_like(gP); fn = np.cross(gP[gT[:, 1]] - gP[gT[:, 0]], gP[gT[:, 2]] - gP[gT[:, 0]])
        for k in range(3): np.add.at(gN, gT[:, k], fn)
        gN /= np.linalg.norm(gN, axis=1, keepdims=True)
        if np.sum(gN @ n) < 0: gN = -gN; gT = gT[:, ::-1]
        geo.add("Cluster_Glass", gP, gN, np.zeros((len(gP), 2)), gT)

    # ---- head unit
    if lod < 2:
        hn = norm(RADIO["n"]); hup = norm(np.array((0, 1, 0)) - hn * hn[1]); hr = norm(np.cross(hup, hn))   # right as seen from the cab
        hc0 = np.array(RADIO["c"])
        # front-most dash point under the unit's footprint -> the face 9 mm in front of it
        dmin, dmax = 9, 0
        for fx in np.linspace(-.5, .5, 7):
            for fy in np.linspace(-.5, .5, 5):
                o = hc0 + hr * fx * LY.RADIO_W + hup * fy * LY.RADIO_H + hn * .35
                h = tree.ray_cast(Vector(o), Vector(-hn), .8)
                if h[0] is not None: dmin = min(dmin, h[3]); dmax = max(dmax, h[3])
        if dmin > 8: dmin = dmax = .35
        hc = hc0 + hn * (.35 - dmin + .009); depth = (dmax - dmin) + .04
        print(f"    head unit at {np.round(hc, 3)}, stack depth spread {(dmax - dmin) * 1000:.0f} mm")
        def Hf(x, y, z=0.0): return hc + hr * x + hup * y + hn * z
        ub0 = LY.canvas_uv(-40, 0); ub1 = LY.canvas_uv(0, -20)
        geo.add("Gauges", *grid(hc, hr, hup, LY.RADIO_W, LY.RADIO_H, 4, 2, (ub0[0], ub0[1], ub1[0], ub1[1]), hn))
        # bezel: rounded box around the face, 6 mm proud frame, back into the dash
        bi, bnr = rounded_rect(LY.RADIO_W, LY.RADIO_H, .006, 3); bo = bi + bnr * .007
        rows = [np.array([Hf(x, y, -depth) for x, y in bo]), np.array([Hf(x, y, .002) for x, y in bo]),
                np.array([Hf(x, y, .004) for x, y in (bi + bnr * .0035)]), np.array([Hf(x, y, .001) for x, y in bi])]
        hctr = lambda P: P - (hc + hn * ((P - hc) @ hn)[:, None])
        for a, b, hint in ((0, 2, lambda P: hctr(P)), (1, 4, lambda P: np.tile(hn, (len(P), 1)) + hctr(P) * 3)):
            P, N, T = strip(rows[a:b], True, hint); geo.add("Black_Plastic", P, N, np.zeros((len(P), 2)), T)
        # knobs: knurled black cylinders with a chrome ring at the front
        for (kx, ky, kr) in LY.RADIO_KNOBS:
            kc = Hf((kx + 20) * LY.RADIO_W / 40, (ky + 10) * LY.RADIO_H / 20)
            rad = kr * LY.RADIO_W / 40
            prof = [(rad * 1.05, 0), (rad, .004), (rad, .016), (rad * .92, .019), (rad * .5, .0195), (0, .0195)]
            P, N, T = lathe(kc, hr, hup, hn, prof, 28); geo.add("Black_Plastic", P, N, np.zeros((len(P), 2)), T)
            prof = [(rad * .93, .0188), (rad * .97, .0196), (rad * .87, .0198)]
            P, N, T = lathe(kc, hr, hup, hn, prof, 28); geo.add("Chrome", P, N, np.zeros((len(P), 2)), T)

    # ---- write the static parts into the body's primitives (append; COLOR_0 dropped -> bake_vertex_ao makes a new one)
    def to_body(P, N):
        return (np.c_[P, np.ones(len(P))] @ Wbi.T)[:, :3], norm_rows(N @ Wb[:3, :3])
    gauges_first = True
    for mname in list(geo.parts):
        P, N, UV, T = geo.get(mname)
        P, N = to_body(P, N)
        mi = mat_index(doc, mname)
        if mi is None:
            mi = len(doc["materials"]); doc["materials"].append(new_material(mname))
        prim = next((p for p in prims if p.get("material") == mi), None)
        if prim is None:
            prim = {"attributes": {}, "material": mi}; prims.append(prim); base = None
        elif mname == "Gauges" and gauges_first:
            base = None  # the old quad is replaced, not kept
        else:
            base = prim
        if base is not None:
            a = base["attributes"]
            P0 = acc_read(doc, binary, a["POSITION"]); N0 = acc_read(doc, binary, a["NORMAL"])
            UV0 = acc_read(doc, binary, a["TEXCOORD_0"]) if "TEXCOORD_0" in a else np.zeros((len(P0), 2))
            T0 = acc_read(doc, binary, base["indices"]).reshape(-1, 3)
            T = np.vstack([T0, T + len(P0)]); P = np.vstack([P0, P]); N = np.vstack([N0, N]); UV = np.vstack([UV0, UV])
        prim["attributes"] = {"POSITION": acc_add(doc, binary, P, "pos"), "NORMAL": acc_add(doc, binary, N, "vec3"),
                              "TEXCOORD_0": acc_add(doc, binary, UV, "vec2")}
        prim["indices"] = acc_add(doc, binary, T, "idx")
        print(f"    {mname}: +{len(geo.get(mname)[0])} vertices")

    # ---- needles (rotating nodes keep the old node frame: CabinRig turns them about local Z)
    old = find(doc, "needle_speed")
    if old is not None:
        Wn = W[old]; R3 = Wn[:3, :3]
        a_rest = LY.scale_start(V["sweep"])
        specs = [("needle_speed", centres[0], R - 1.5 * s, a_rest, .0042), ("needle_rpm", centres[1], R - 1.5 * s, a_rest, .0042)]
        if lod == 0:
            m_rest = LY.scale_start(LY.MINI_SWEEP)
            specs += [("needle_temp", F(dials[0][0] * s, (dials[0][1] + LY.MINI_DY - LY.FACE_CY) * s), (LY.MINI_R - .5) * s, m_rest, .0024),
                      ("needle_fuel", F(dials[1][0] * s, (dials[1][1] + LY.MINI_DY - LY.FACE_CY) * s), (LY.MINI_R - .5) * s, m_rest, .0024)]
        root = parent[ib]
        for name, cc, length, a_deg, wdt in specs:
            pivot = cc + n * .005
            ni = find(doc, name)
            if ni is None:
                ni = len(nodes); nodes.append({"name": name, "rotation": nodes[old].get("rotation", [0, 0, 0, 1]), "scale": nodes[old].get("scale", [1, 1, 1])})
                nodes[root].setdefault("children", []).append(ni)
                mi = len(nodes); nodes.append({"name": name + "_m"}); nodes[ni]["children"] = [mi]
                meshes.append({"name": name + "_m", "primitives": [{"attributes": {}, "material": mat_index(doc, "Needle")}]})
                nodes[mi]["mesh"] = len(meshes) - 1
            Mp = np.linalg.inv(W[root]) if root in W else np.eye(4)
            nodes[ni]["translation"] = [float(x) for x in (Mp @ np.r_[pivot, 1])[:3]]
            if not nodes[ni].get("children"): continue   # LOD2: the pivots stay, the needle meshes were left out
            # needle mesh in the node's local frame
            a = math.radians(a_deg); dl = r * math.cos(a) + up * math.sin(a); pl = up * math.cos(a) - r * math.sin(a)
            tail = -.22 * length
            pts = [dl * tail - pl * wdt * .8, dl * tail + pl * wdt * .8, dl * length + pl * wdt * .22, dl * length - pl * wdt * .22,
                   dl * tail + n * .0012, dl * length + n * .0006]
            pts = np.array(pts)
            T = np.array([(0, 3, 5), (0, 5, 4), (1, 4, 5), (1, 5, 2), (4, 1, 0)], np.int64)  # two slopes + a nub at the tail
            P = []; N = []; Tn = []
            for tri in T:   # flat-shaded ridge: own vertices per face
                a3 = pts[list(tri)]; fn = norm(np.cross(a3[1] - a3[0], a3[2] - a3[0]))
                if np.dot(fn, n) < 0: a3 = a3[::-1]; fn = -fn
                k = len(P); P += list(a3); N += [fn] * 3; Tn.append((k, k + 1, k + 2))
            P = np.array(P); N = np.array(N)
            R3n = R3 / np.linalg.norm(R3, axis=0)
            Wnode = (W[root] if root in W else np.eye(4)) @ node_matrix(nodes[ni])
            Pl = (np.c_[P + pivot, np.ones(len(P))] @ np.linalg.inv(Wnode).T)[:, :3]
            Nl = norm_rows(N @ Wnode[:3, :3])
            mesh = meshes[nodes[nodes[ni]["children"][0]]["mesh"]]
            pr = mesh["primitives"][0]
            pr["attributes"] = {"POSITION": acc_add(doc, binary, Pl, "pos"), "NORMAL": acc_add(doc, binary, Nl, "vec3"),
                                "TEXCOORD_0": acc_add(doc, binary, np.zeros((len(Pl), 2)), "vec2")}
            Tn = np.array(Tn)
            if np.linalg.det(Wnode[:3, :3]) < 0: Tn = Tn[:, ::-1]   # the needle nodes carry scale (-1, -1, -1): mirrored winding
            pr["indices"] = acc_add(doc, binary, Tn, "idx")
        nmi = mat_index(doc, "Needle")
        if nmi is not None:
            nm = doc["materials"][nmi]; nm["pbrMetallicRoughness"]["baseColorFactor"] = [*V["needle"], 1]; nm["emissiveFactor"] = list(V["needle"])

    # ---- lamp overlays (LOD0): own nodes so TurnSignals / CabinRig can light them
    if lod == 0:
        li = mat_index(doc, "Cluster_Lamp")
        if li is None: li = len(doc["materials"]); doc["materials"].append(new_material("Cluster_Lamp"))
        root = parent[ib]
        for name, d in LY.LAMPS.items():
            (ux, uy), h = d["c"], d["h"]
            cc = F(ux * s, (uy - LY.FACE_CY) * s, .0007)
            u0_, v0_, u1_, v1_ = LY.cell_uv(d["cell"])
            # the icon is drawn h=4.2 in a 5-unit half cell: scale the quad so the drawn icon matches the printed one
            hs = h * s * 5 / 4.2
            P, N, UV, T = grid(cc, r, up, 2 * hs, 2 * hs, 1, 1, (u0_, v1_, u1_, v0_), n)
            P, N = to_body(P, N)
            ni = len(nodes); nodes.append({"name": name, "mesh": len(meshes)})
            meshes.append({"name": name, "primitives": [{"attributes": {"POSITION": acc_add(doc, binary, P, "pos"), "NORMAL": acc_add(doc, binary, N, "vec3"),
                                                                       "TEXCOORD_0": acc_add(doc, binary, UV, "vec2")},
                                                         "indices": acc_add(doc, binary, T, "idx"), "material": li}]})
            # parented like body (same frame)
            nodes[root].setdefault("children", []).append(ni)
            if "translation" in body or "rotation" in body or "scale" in body or "matrix" in body:
                for k in ("translation", "rotation", "scale", "matrix"):
                    if k in body: nodes[ni][k] = body[k]

    # ---- the atlas replaces the image "gauges"; sharper sampling (trilinear; Unity's import sets aniso)
    img = next(i for i in doc["images"] if i.get("name") == "gauges")
    png = open(ATLAS, "rb").read()
    doc["bufferViews"].append(blob(binary, png)); img["bufferView"] = len(doc["bufferViews"]) - 1; img["mimeType"] = "image/png"
    gm = doc["materials"][gi]; gm["pbrMetallicRoughness"]["roughnessFactor"] = .45
    doc.setdefault("asset", {}).setdefault("extras", {})["cab_kit"] = VERSION
    binary = compact(doc, binary)
    write(path, doc, binary)
    print(f"  {os.path.basename(path)}: written, {os.path.getsize(path) / 1e6:.1f} MB")


def compact(doc, binary):
    """drop the buffer views nothing references any more (the replaced attribute / index arrays)"""
    used = sorted({a["bufferView"] for a in doc["accessors"] if "bufferView" in a} | {i["bufferView"] for i in doc.get("images", []) if "bufferView" in i})
    remap, out = {}, bytearray()
    for old in used:
        bv = doc["bufferViews"][old]; o = bv.get("byteOffset", 0)
        data = bytes(binary[o:o + bv["byteLength"]])
        out += b"\0" * (-len(out) % 4); nb = dict(bv); nb["byteOffset"] = len(out); out += data
        remap[old] = len(remap); doc["bufferViews"][old] = nb
    doc["bufferViews"] = [doc["bufferViews"][o] for o in used]
    for a in doc["accessors"]:
        if "bufferView" in a: a["bufferView"] = remap[a["bufferView"]]
    for i in doc.get("images", []):
        if "bufferView" in i: i["bufferView"] = remap[i["bufferView"]]
    # accessors nothing references are harmless; keep indices stable
    return out


def norm_rows(N):
    return N / np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-12)


def new_material(name):
    if name == "Cluster_Glass":
        # dark smoked cover glass: mostly see-through, a faint soft gloss (a mirror-sharp one greyed the dials by day)
        return {"name": name, "alphaMode": "BLEND", "pbrMetallicRoughness": {"baseColorFactor": [.006, .007, .009, .14], "metallicFactor": 0, "roughnessFactor": .22}}
    if name == "Cluster_Lamp":
        # the atlas icons, dim when off; emission (texture x factor) is driven at runtime (TurnSignals arrows, CabinRig beam).
        # A tiny emissive factor keeps the emissive shader variant in the build.
        return {"name": name, "alphaMode": "MASK", "alphaCutoff": .5, "pbrMetallicRoughness": {"baseColorTexture": {"index": TEX[0]}, "baseColorFactor": [.05, .05, .05, 1], "metallicFactor": 0, "roughnessFactor": .5},
                "emissiveTexture": {"index": TEX[0]}, "emissiveFactor": [.001, .001, .001]}
    raise KeyError(name)


for i, f in enumerate(FILES):
    process(f, i)
