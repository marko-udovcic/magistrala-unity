"""Procedural, tileable detail normal maps for the player vans (VehicleLook.Detail). No external textures (own work, CC0).

  paint_detail_n.png   1024², one tile = 1 m of panel: orange peel (2-6 mm bumps, very low), a few soft dings / dents
                       (3-8 cm, shallow), faint long-wave panel waviness
  plastic_grain_n.png   512², one tile = 0.2 m: the stippled grain of unpainted bumper / trim plastic (≈1 mm pits)
  tyre_grain_n.png      512², one tile = 0.25 m: rubber: fine grain + faint radial-ish moulding streaks
  fabric_n.png          512², one tile = 0.1 m: seat cloth, a fine twill weave (≈2 mm) + slubs (kombi3, 29. 11.)
  leather_n.png         512², one tile = 0.1 m: pebbled leather / soft-touch grain (steering wheel rim, gear knob)

kombi3 (29. 11.): the paint's long panel waviness and dings are much weaker (Marko: dark blotches on the slanted bonnets –
the waviness reflected the pine crowns as patches); the orange peel stays.

Heights are made in the frequency domain (periodic → seamless), normals by central differences with wrap.
usage: python3 make_detail_normals.py [out_dir]   (numpy; Pillow optional – Blender's bundled python3.13 works)   (default Assets/Resources/Vehicles/Look)
"""
import os, sys
import struct, zlib
import numpy as np
try:
    from PIL import Image
except ImportError:  # Blender's bundled python has numpy only: a minimal PNG writer
    Image = None

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "Assets", "Resources", "Vehicles", "Look")


def band_noise(n, lo, hi, rng, aniso=1.0):
    """periodic noise with energy between wavelengths hi..lo pixels (lo > hi)"""
    fx = np.fft.fftfreq(n)[None, :] * aniso; fy = np.fft.fftfreq(n)[:, None]
    f = np.sqrt(fx * fx + fy * fy); f[0, 0] = 1
    w = ((f >= 1.0 / lo) & (f <= 1.0 / hi)).astype(float) / f
    ph = rng.standard_normal((n, n)) + 1j * rng.standard_normal((n, n))
    h = np.real(np.fft.ifft2(ph * w)); h -= h.mean(); return h / (h.std() + 1e-9)


def dents(n, count, rmin, rmax, rng):
    h = np.zeros((n, n)); yy, xx = np.mgrid[0:n, 0:n]
    for _ in range(count):
        cx, cy = rng.uniform(0, n, 2); r = rng.uniform(rmin, rmax); d = rng.uniform(.4, 1.0)
        dx = (xx - cx + n / 2) % n - n / 2; dy = (yy - cy + n / 2) % n - n / 2
        e = rng.uniform(.6, 1.0)  # slightly elongated
        q = (dx * dx * e + dy * dy / e) / (r * r)
        h -= d * np.exp(-q * 2.5)
    return h


def to_normal(h, strength):
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * .5 * strength
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * .5 * strength
    nz = np.ones_like(h); l = np.sqrt(gx * gx + gy * gy + 1)
    # tangent space, +Y up in the image (OpenGL convention, as Unity expects)
    n = np.stack([-gx / l, gy / l, nz / l], -1)
    return Png(np.clip((n * .5 + .5) * 255 + .5, 0, 255).astype(np.uint8))


class Png:
    def __init__(self, a): self.a = a
    def save(self, path):
        if Image is not None: Image.fromarray(self.a, "RGB").save(path); return
        h, w, _ = self.a.shape
        raw = b"".join(b"\0" + self.a[y].tobytes() for y in range(h))
        def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
        open(path, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
                               + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def main():
    os.makedirs(OUT, exist_ok=True); rng = np.random.default_rng(1128)
    n = 1024  # 1 m → ~1 mm / px
    peel = band_noise(n, 7, 2.2, rng) * .035
    wave = band_noise(n, 400, 120, rng) * .1           # long panel waviness (only visible in reflections; was .35)
    ding = dents(n, 7, 14, 40, rng) * .35            # a few shallow dings per m² (was .9)
    to_normal(peel + wave + ding, 1.0).save(os.path.join(OUT, "paint_detail_n.png"))
    n = 512   # 0.2 m → .4 mm / px
    grain = band_noise(n, 5, 1.6, rng) * .25 + band_noise(n, 30, 10, rng) * .1
    to_normal(grain, 1.0).save(os.path.join(OUT, "plastic_grain_n.png"))
    tyre = band_noise(n, 4, 1.5, rng) * .18 + band_noise(n, 160, 20, rng, aniso=6.0) * .5
    to_normal(tyre, 1.0).save(os.path.join(OUT, "tyre_grain_n.png"))
    # seat cloth: 0.1 m / 512 px; a 2/1 twill (period 10 px ≈ 2 mm, diagonal ribs) + thread noise + slubs
    yy, xx = np.mgrid[0:n, 0:n].astype(float)
    per = n / 50.0  # 50 threads per tile (exact → seamless)
    warp = np.abs(np.sin(np.pi * xx / per)); weft = np.abs(np.sin(np.pi * yy / per))
    twill = np.sin(2 * np.pi * (xx + yy) / (per * 3))
    cloth = (np.where(twill > 0, warp, weft) * .5 + twill * .25 + band_noise(n, 3, 1.4, rng) * .12
             + band_noise(n, 60, 20, rng) * .15)
    to_normal(cloth, 1.0).save(os.path.join(OUT, "fabric_n.png"))
    # leather: pebbles ≈1.5-3 mm (8-15 px at 0.1 m / 512) with soft creases
    peb = band_noise(n, 16, 7, rng); peb = np.sign(peb) * np.abs(peb) ** .6 * .35
    crease = -np.abs(band_noise(n, 90, 30, rng)) * .12
    to_normal(peb + crease + band_noise(n, 3, 1.5, rng) * .05, 1.0).save(os.path.join(OUT, "leather_n.png"))
    print("written to", os.path.normpath(OUT))


if __name__ == "__main__":
    main()
