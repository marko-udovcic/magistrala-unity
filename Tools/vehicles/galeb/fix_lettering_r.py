"""Galeb L3H2: put the missing R of "GALEB TRANSPORT" back into the lettering texture embedded in the GLBs.

The source lettering (BalkanDriver assets-src/galeb-l3h2 g_tex.py) left the R as a faint glue ghost ("TRANSPO T");
Marko 28. 11.: the R must be there. The R of "TR" (same font, same fading / cracks) is copied over the ghost.
The image is replaced in place: the BIN chunk is rebuilt with every later bufferView shifted (4-byte aligned).
Idempotent: a GLB whose lettering already has the R (alpha inside the gap) is left untouched.

usage: PYTHONPATH=<dir with Pillow+numpy> python3 fix_lettering_r.py [glb ...]   (default: the three Galeb GLBs)
"""
import io, json, os, struct, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
RES = os.path.join(HERE, "..", "..", "..", "Assets", "Resources", "Vehicles", "GalebL3H2")
SRC = (1188, 1284, 120, 280)      # x0, x1, y0, y1 of the first R (in "TR") on the 2048x512 sheet
DST_X = 1817                      # left edge of the ghost R between "O" (ends 1800) and "T" (starts 1915)
CLEAR = (1803, 1913)              # the gap: ghost removed before the paste


def fix_png(data):
    im = np.array(Image.open(io.BytesIO(data)).convert("RGBA"))
    if im.shape[:2] != (512, 2048):
        raise SystemExit("unexpected lettering size %s" % (im.shape,))
    x0, x1, y0, y1 = SRC
    gap = im[y0:y1, CLEAR[0]:CLEAR[1], 3]
    if (gap > 150).sum() > 1500:   # the ghost is faint (< ~0.8 alpha in few px); a real R has thousands of strong px
        return None
    im[y0:y1, CLEAR[0]:CLEAR[1]] = 0
    im[y0:y1, DST_X:DST_X + (x1 - x0)] = im[y0:y1, x0:x1]
    out = io.BytesIO(); Image.fromarray(im, "RGBA").save(out, "PNG", optimize=True)
    return out.getvalue()


def patch(path):
    b = open(path, "rb").read()
    magic, ver, total = struct.unpack("<4sII", b[:12])
    jl, jt = struct.unpack("<II", b[12:20]); j = json.loads(b[20:20 + jl])
    bo = 20 + jl; bl, bt = struct.unpack("<II", b[bo:bo + 8]); binc = b[bo + 8:bo + 8 + bl]
    idx = [i for i, im in enumerate(j.get("images", [])) if im.get("name") == "galeb-lettering"]
    if not idx:
        print(path, ": no galeb-lettering image"); return
    iv = j["images"][idx[0]]["bufferView"]; v = j["bufferViews"][iv]
    o = v.get("byteOffset", 0); new = fix_png(binc[o:o + v["byteLength"]])
    if new is None:
        print(path, ": R already present"); return
    # rebuild BIN: views in offset order, the lettering view gets the new bytes, every view keeps 4-byte alignment
    order = sorted(range(len(j["bufferViews"])), key=lambda k: j["bufferViews"][k].get("byteOffset", 0))
    out = bytearray(); done = {}
    for k in order:
        bv = j["bufferViews"][k]; so = bv.get("byteOffset", 0)
        chunk = new if k == iv else binc[so:so + bv["byteLength"]]
        while len(out) % 4: out.append(0)
        bv["byteOffset"] = len(out); bv["byteLength"] = len(chunk); out += chunk
    while len(out) % 4: out.append(0)
    j["buffers"][0]["byteLength"] = len(out)
    js = json.dumps(j, separators=(",", ":")).encode()
    js += b" " * ((4 - len(js) % 4) % 4)
    res = struct.pack("<4sII", magic, ver, 12 + 8 + len(js) + 8 + len(out)) + struct.pack("<II", len(js), jt) + js \
        + struct.pack("<II", len(out), bt) + bytes(out)
    open(path, "wb").write(res)
    print(path, ": R restored (%d -> %d bytes)" % (len(b), len(res)))


if __name__ == "__main__":
    files = sys.argv[1:] or [os.path.join(RES, f) for f in ("galeb.glb", "galeb_lod1.glb", "galeb_lod2.glb")]
    for f in files: patch(os.path.normpath(f))
