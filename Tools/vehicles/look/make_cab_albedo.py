"""Tileable albedo (colour) detail for the player vans' cab cloth (VehicleLook.Detail). Own work, CC0.

  fabric_a.png   512², one tile = 0.1 m (the same box-projected UVs and weave period as fabric_n.png): a melange seat cloth –
                 the 2/1 twill's warp / weft threads in slightly different greys, single threads a touch bluer / lighter,
                 slubs, and a soft large-scale mottle (wear). Mean ~0.85 so the material's own colour (baseColorFactor) stays
                 the seat colour; the texture only adds the weave.
usage: python3 make_cab_albedo.py [out_dir]   (numpy; Blender's bundled python3.13 works)
"""
import os, sys
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_detail_normals import band_noise, Png

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "Assets", "Resources", "Vehicles", "Look")


def main():
    rng = np.random.default_rng(2811); n = 512
    yy, xx = np.mgrid[0:n, 0:n].astype(float)
    per = n / 50.0
    twill = np.sin(2 * np.pi * (xx + yy) / (per * 3)) > 0
    ti = (xx // per).astype(int) % 50; tj = (yy // per).astype(int) % 50
    warp_shade = rng.normal(0, .035, 50)[ti]; weft_shade = rng.normal(0, .035, 50)[tj]
    warp_blue = (rng.random(50) < .18)[ti]; weft_light = (rng.random(50) < .12)[tj]
    on_warp = twill
    shade = np.where(on_warp, -.035 + warp_shade, .03 + weft_shade)
    thread = np.where(on_warp, np.abs(np.sin(np.pi * xx / per)), np.abs(np.sin(np.pi * yy / per)))   # thread crowns lighter
    lum = .85 + shade + (thread - .6) * .12 + band_noise(n, 3, 1.4, rng) * .03 + band_noise(n, 200, 60, rng) * .03
    slub = np.clip(band_noise(n, 40, 12, rng, aniso=4.0) - 1.8, 0, None) * .25
    lum = lum + slub
    rgb = np.stack([lum, lum, lum], -1)
    blue = np.where(on_warp, warp_blue, False)[..., None]
    rgb = np.where(blue, rgb * np.array([.9, .95, 1.06]), rgb)
    light = np.where(~on_warp, weft_light, False)[..., None]
    rgb = np.where(light, rgb * 1.08, rgb)
    a = np.clip(rgb * 255 + .5, 0, 255).astype(np.uint8)
    os.makedirs(OUT, exist_ok=True)
    Png(a).save(os.path.join(OUT, "fabric_a.png"))
    print("fabric_a mean", round(float(rgb.mean()), 3), "->", os.path.normpath(OUT))


if __name__ == "__main__":
    main()
