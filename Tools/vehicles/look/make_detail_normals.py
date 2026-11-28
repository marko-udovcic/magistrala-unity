"""Procedural, tileable detail normal maps for the player vans (VehicleLook.Detail). No external textures (own work, CC0).

  paint_detail_n.png   1024², one tile = 1 m of panel: orange peel (2-6 mm bumps, very low), a few soft dings / dents
                       (3-8 cm, shallow), faint long-wave panel waviness
  plastic_grain_n.png   512², one tile = 0.2 m: the stippled grain of unpainted bumper / trim plastic (≈1 mm pits)
  tyre_grain_n.png      512², one tile = 0.25 m: rubber: fine grain + faint radial-ish moulding streaks

Heights are made in the frequency domain (periodic → seamless), normals by central differences with wrap.
usage: PYTHONPATH=<dir with numpy+Pillow> python3 make_detail_normals.py [out_dir]   (default Assets/Resources/Vehicles/Look)
"""
import os, sys
import numpy as np
from PIL import Image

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
    return Image.fromarray(np.clip((n * .5 + .5) * 255 + .5, 0, 255).astype(np.uint8), "RGB")


def main():
    os.makedirs(OUT, exist_ok=True); rng = np.random.default_rng(1128)
    n = 1024  # 1 m → ~1 mm / px
    peel = band_noise(n, 7, 2.2, rng) * .035
    wave = band_noise(n, 400, 120, rng) * .35          # long panel waviness (only visible in reflections)
    ding = dents(n, 7, 14, 40, rng) * .9             # a few shallow dings per m²
    to_normal(peel + wave + ding, 1.0).save(os.path.join(OUT, "paint_detail_n.png"))
    n = 512   # 0.2 m → .4 mm / px
    grain = band_noise(n, 5, 1.6, rng) * .25 + band_noise(n, 30, 10, rng) * .1
    to_normal(grain, 1.0).save(os.path.join(OUT, "plastic_grain_n.png"))
    tyre = band_noise(n, 4, 1.5, rng) * .18 + band_noise(n, 160, 20, rng, aniso=6.0) * .5
    to_normal(tyre, 1.0).save(os.path.join(OUT, "tyre_grain_n.png"))
    print("written to", os.path.normpath(OUT))


if __name__ == "__main__":
    main()
