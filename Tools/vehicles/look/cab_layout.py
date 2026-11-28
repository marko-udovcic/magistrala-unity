"""Shared layout of the player vans' cab kit (instrument cluster + head unit), used by cab_textures.py (draws the atlas) and
cab_kit.py (builds the geometry onto the GLBs). Own work, no brands.

Atlas (2048 x 2048, one image per van, replaces the GLB image "gauges"; material "Gauges" keeps using it), canvas units: the
image spans x -40..40 (left to right), y -40..40 (bottom to top), 1 unit = 25.6 px.
  A  cluster face    x -40..40, y   0..40   (80 x 40 units = the cluster opening, 2:1)
  B  head unit face  x -40..0,  y -20..0    (40 x 20, 2:1)
  C  lamp icons      x   0..40, y -10..0    four 10 x 10 cells: arrow left, arrow right, dipped beam, (spare)
Face units -> metres: s = opening width / 80; face point (ux, uy) -> (ux * s, (uy - 20) * s) from the opening centre.
"""
import math

FACE_CY = 20.0          # face centre in canvas units
UNITS_W = 80.0          # face width in units

# per van: cluster design. speed / rpm: max of the printed scale, the step of minor ticks, labels every N;
# sweep: degrees, clockwise; the scale starts at 90 + sweep / 2 (from +x, counter-clockwise), i.e. symmetric about the top.
VANS = {
    # the firm's big box van: crisp white on black, red-orange needles, white backlight, blue-white LCD
    "l4h1": dict(speed=(160, 5, 20), rpm=(5, .25, 1), red=4.2, sweep=260, face=(.012, .013, .015), ink=(.96, .96, .95),
                 accent=(.95, .18, .08), ring=(.55, .57, .6), lcd=(.55, .85, 1.0), lcd_bg=(.02, .035, .045), font="D-DIN-Bold.otf",
                 needle=(1.0, .22, .04), backlight=(1.0, 1.0, 1.0), dial_r=15.5, dial_dx=22.5, radio="firm"),
    # Mate's own old van: warm off-white print, orange needles, amber backlight + amber LCD, coarser 10s scale
    "galebl3h2": dict(speed=(160, 10, 20), rpm=(5, .5, 1), red=4.2, sweep=240, face=(.014, .014, .014), ink=(.93, .9, .82),
                      accent=(.95, .3, .05), ring=(.42, .42, .42), lcd=(1.0, .62, .18), lcd_bg=(.04, .025, .01),
                      font="D-DINCondensed-Bold.otf", needle=(1.0, .38, .05), backlight=(1.0, .72, .42), dial_r=15.5, dial_dx=22.5,
                      radio="old"),
    # the long firm van: graphite face, silver-white print, red needles, white LCD
    "sprinter": dict(speed=(180, 5, 20), rpm=(5, .25, 1), red=4.2, sweep=260, face=(.028, .03, .034), ink=(.93, .94, .95),
                     accent=(.92, .12, .08), ring=(.6, .62, .65), lcd=(.9, .93, 1.0), lcd_bg=(.025, .028, .035), font="D-DIN-Bold.otf",
                     needle=(.95, .1, .05), backlight=(1.0, 1.0, 1.0), dial_r=15.5, dial_dx=22.5, radio="firm"),
    # the small car-derived van: car-like 200 km/h scale and 0-6 tacho, red needles, white backlight
    "mali": dict(speed=(200, 10, 20), rpm=(6, .5, 1), red=4.5, sweep=250, face=(.01, .011, .013), ink=(.97, .97, .97),
                 accent=(.95, .15, .1), ring=(.5, .52, .55), lcd=(.85, .95, 1.0), lcd_bg=(.02, .03, .04), font="D-DIN-Bold.otf",
                 needle=(1.0, .15, .05), backlight=(1.0, .98, .95), dial_r=15.5, dial_dx=22.5, radio="car"),
}

MINI_R = 4.4            # fuel (right dial) / coolant (left dial) mini gauges in the bottom gap of the big dials
MINI_DY = -9.6
MINI_SWEEP = 90.0

# lamp overlays on the face (canvas units, centre + half size) and their atlas cells (region C)
LAMPS = {
    "arrow_left": dict(c=(-4.2, 35.2), h=2.2, cell=0),
    "arrow_right": dict(c=(4.2, 35.2), h=2.2, cell=1),
    "lamp_beam": dict(c=(0.0, 30.4), h=2.0, cell=2),
}
LCD = (-6.2, 9.0, 6.2, 25.0)      # x0, y0, x1, y1 on the face

# head unit (region B): 190 x 95 mm face; knob centres in B units (x -40..0, y -20..0)
RADIO_W, RADIO_H = .19, .095
RADIO_KNOBS = [(-35.0, -12.5, 2.9), (-5.0, -12.5, 2.9)]


def cell_uv(cell):
    """atlas UV rect (u0, v0, u1, v1, glTF: v down) of a 10x10 icon cell in region C"""
    x0 = cell * 10.0; return canvas_uv(x0, -10.0) + canvas_uv(x0 + 10, 0.0)


def canvas_uv(x, y):
    """canvas units -> glTF UV (v from the top)"""
    return ((x + 40.0) / 80.0, (40.0 - y) / 80.0)


def scale_start(sweep):
    return 90.0 + sweep / 2.0


def dial_centres(v):
    return [(-v["dial_dx"], FACE_CY + 1.0), (v["dial_dx"], FACE_CY + 1.0)]
