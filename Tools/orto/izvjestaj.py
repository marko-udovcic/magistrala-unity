"""Ranking + side-by-side images for the orthophoto comparison (after usporedba.py).

  <dgu venv python> Tools/orto/izvjestaj.py rang  --out <dir>                   -> <dir>/top50.json, <dir>/crops.json
  (editor) OrtoUsporedba.Shots("<dir>/crops.json", "<igra dir>")             -> top-down game renders
  <dgu venv python> Tools/orto/izvjestaj.py slike --out <dir> --geom <geom dir> --igra <igra dir>  -> <dir>/NN-<town>-<type>.jpg, <dir>/razlike.md

Score = affected area (m²) x visibility (3: within 40 m of the main roads / D8 meshes, 2: within 20 m of any game road, 1: else),
at most 20 of one family (buildings / roads+surfaces / trees) in the top 50 so one kind does not hide the rest.
Left panel: DOF 2025./26. with the cadastre outlines (yellow) and the difference box (red); right: the game from above
(editor, orthographic, no post FX, noon sun; game tree crowns from trees.bytes drawn as green rings, since the instanced
trees only draw in play mode) with the same box and the game footprints (cyan).
"""
import argparse, json, math
from collections import Counter, defaultdict
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

CACHE = Path('/Users/macair/Documents/BalkanDriver/tools/world/dgu/cache')
OUT = CACHE / 'orto'
MOS = CACHE / 'dof/mosaic-dof2526'
REPO = Path(__file__).resolve().parents[2]
PX = 0.5
HR = {'zgrada-nema-u-igri': 'zgrada iz katastra nema u igri', 'zgrada-visak-u-igri': 'zgrada u igri, nema je u katastru',
      'zgrada-pomak': 'zgrada pomaknuta > 2 m', 'zgrada-velicina': 'zgrada krive veličine/oblika (IoU < 0,6)',
      'zgrada-zakret': 'zgrada zakrenuta', 'povrsina-nema-u-igri': 'asfalt/beton na ortofotu, u igri golo tlo',
      'cesta-preko-zelenila': 'cesta u igri preko zelenila na ortofotu', 'cesta-kroz-zgradu': 'cesta u igri kroz zgradu iz katastra',
      'stabla-nema-u-igri': 'gusta krošnja na ortofotu, u igri bez stabala', 'stabla-visak-u-igri': 'stabla u igri, na ortofotu golo/popločeno'}


def family(t):
    return 'zgrade' if t.startswith('zgrada') else ('stabla' if t.startswith('stabla') else 'ceste')


def impact(d):
    t, a = d['type'], d['areaM2']
    if t == 'zgrada-pomak':
        return 2 * math.sqrt(a) * d['shiftM']           # strip swept by the shift (~ perimeter/2 x shift)
    if t == 'zgrada-velicina':
        return a * (1 - d['iou']) + abs(a - d['areaKatM2']) * .5
    if t == 'zgrada-zakret':
        return a * math.sin(math.radians(d['rotDeg']))
    if t == 'cesta-kroz-zgradu':
        return a * 3
    if t.startswith('stabla'):
        return a * .3
    if t == 'zgrada-visak-u-igri':
        return a * (.5 + d.get('orthoVeg', 0))            # a game house where the photo shows plants is surely wrong
    return a


def vis(d):
    return 3 if d.get('dMain', 1e4) < 40 else (2 if d.get('dRoad', 1e4) < 20 else 1)


def rang(out):
    data = json.loads((OUT / 'razlike.json').read_text())
    diffs = data['diffs']
    for d in diffs:
        d['score'] = round(impact(d) * vis(d), 1); d['vidljivost'] = vis(d)
    diffs.sort(key=lambda d: -d['score'])
    top, fam = [], Counter()
    for d in diffs:
        f = family(d['type'])
        if fam[f] >= 20:
            continue
        # no two entries in the same spot
        if any(abs(d['x'] - e['x']) < 25 and abs(d['z'] - e['z']) < 25 for e in top):
            continue
        top.append(d); fam[f] += 1
        if len(top) == 50:
            break
    crops = []
    for i, d in enumerate(top, 1):
        d['rang'] = i
        size = min(260, max(70, 2.2 * max(d.get('w', 20), d.get('h', 20)) + 30))
        d['cropM'] = int(round(size / 10) * 10)
        crops.append([f'{i:02d}', d['x'], d['z'], d['cropM']])
    out.mkdir(parents=True, exist_ok=True)
    (out / 'top50.json').write_text(json.dumps(top, ensure_ascii=False, indent=1))
    (out / 'crops.json').write_text(json.dumps(crops))
    print(json.dumps(dict(Counter(d['type'] for d in diffs)), ensure_ascii=False), len(diffs))


def ortho_crop(cx, cz, size):
    n = int(round(size / PX)); g0x, g0z = cx - size / 2, cz - size / 2
    img = np.zeros((n, n, 3), np.uint8)
    for tz in range(math.floor(g0z / 1024), math.floor((g0z + size) / 1024) + 1):
        for tx in range(math.floor(g0x / 1024), math.floor((g0x + size) / 1024) + 1):
            p = MOS / f't_{tx}_{tz}.png'
            if not p.exists():
                continue
            a = np.asarray(Image.open(p).convert('RGB'))
            # crop px offset inside the tile
            i0 = int(round((g0x - tx * 1024) / PX)); j0 = int(round((g0z - tz * 1024) / PX))
            si0, sj0 = max(i0, 0), max(j0, 0); si1, sj1 = min(i0 + n, 2048), min(j0 + n, 2048)
            if si1 <= si0 or sj1 <= sj0:
                continue
            img[sj0 - j0:sj1 - j0, si0 - i0:si1 - i0] = a[sj0:sj1, si0:si1]
    return Image.fromarray(img)


def slike(out, geom, igra):
    top = json.loads((out / 'top50.json').read_text())
    kat = json.loads((OUT / 'katastar.json').read_text())
    fp = json.loads((geom / 'footprints.json').read_text())
    kb = [(np.array(f['pts']), ) for f in kat]
    kbb = np.array([[p[0][:, 0].min(), p[0][:, 1].min(), p[0][:, 0].max(), p[0][:, 1].max()] for p in kb])
    gb = [np.array(P) for P in fp]
    gbb = np.array([[p[:, 0].min(), p[:, 1].min(), p[:, 0].max(), p[:, 1].max()] for p in gb])
    protos = json.loads((geom / 'tree-protos.json').read_text().replace(':F3', ':0'))
    pr = np.array([p['r'] for p in protos])
    tb = np.fromfile(REPO / 'Assets/Generated/trees.bytes', np.float32).reshape(-1, 6)
    tgx, tgz = tb[:, 0] - 4200, -tb[:, 2] - 5300
    tr = pr[np.clip(tb[:, 5].astype(int), 0, len(pr) - 1)] * tb[:, 4]
    try:
        font = ImageFont.truetype('/System/Library/Fonts/Supplemental/Arial.ttf', 20)
    except OSError:
        font = ImageFont.load_default()
    S = 640
    for d in top:
        size = d['cropM']; cx, cz = d['x'], d['z']; sc = S / size

        def tp(x, z):
            return ((x - cx + size / 2) * sc, (z - cz + size / 2) * sc)
        L = ortho_crop(cx, cz, size).resize((S, S), Image.LANCZOS)
        gp = igra / f'{d["rang"]:02d}.png'
        Rr = Image.open(gp).convert('RGB').resize((S, S), Image.LANCZOS) if gp.exists() else Image.new('RGB', (S, S), (40, 40, 40))
        dl, dr = ImageDraw.Draw(L), ImageDraw.Draw(Rr, 'RGBA')
        x0, z0, x1, z1 = cx - size / 2, cz - size / 2, cx + size / 2, cz + size / 2
        for k in np.nonzero((kbb[:, 2] > x0) & (kbb[:, 0] < x1) & (kbb[:, 3] > z0) & (kbb[:, 1] < z1))[0]:
            dl.line([tp(x, z) for x, z in kb[k][0]], fill=(255, 230, 0), width=2)
        for k in np.nonzero((gbb[:, 2] > x0) & (gbb[:, 0] < x1) & (gbb[:, 3] > z0) & (gbb[:, 1] < z1))[0]:
            P = gb[k]; dr.line([tp(x, z) for x, z in np.vstack([P, P[:1]])], fill=(0, 230, 255, 255), width=1)
        sel = (tgx > x0 - 6) & (tgx < x1 + 6) & (tgz > z0 - 6) & (tgz < z1 + 6) & (tr >= 1)
        for x, z, r in zip(tgx[sel], tgz[sel], tr[sel]):
            u, v = tp(x, z); rr = r * sc
            dr.ellipse((u - rr, v - rr, u + rr, v + rr), outline=(20, 200, 40, 255), fill=(20, 120, 30, 70), width=1)
        w, h = d.get('w', 10), d.get('h', 10)
        box = [tp(cx - w / 2 - 2, cz - h / 2 - 2), tp(cx + w / 2 + 2, cz + h / 2 + 2)]
        for dd in (dl, dr):
            dd.rectangle(box, outline=(255, 30, 30), width=3)
        im = Image.new('RGB', (2 * S + 10, S + 58), (20, 20, 20)); im.paste(L, (0, 58)); im.paste(Rr, (S + 10, 58))
        di = ImageDraw.Draw(im)
        di.text((8, 6), f'#{d["rang"]}  {d["town"]}  x {d["x"]:.0f}, z {d["z"]:.0f}  -  {HR[d["type"]]}  ({d["areaM2"]} m²'
                + (f', pomak {d["shiftM"]} m' if 'shiftM' in d else '') + (f', IoU {d["iou"]}' if 'iou' in d else '') + ')', fill='white', font=font)
        di.text((8, 32), f'lijevo: DOF 2025./26. + katastar (žuto)   desno: igra odozgo, tlocrti igre (cijan), krošnje (zeleno)   isječak {size} m',
                fill=(190, 190, 190), font=ImageFont.truetype('/System/Library/Fonts/Supplemental/Arial.ttf', 15) if font != ImageFont.load_default() else font)
        name = f'{d["rang"]:02d}-{d["town"].replace("Kaštel ", "").replace(" ", "-")}-{d["type"]}.jpg'
        im.save(out / name, quality=88); d['slika'] = name
    (out / 'top50.json').write_text(json.dumps(top, ensure_ascii=False, indent=1))
    md(out, top)


def md(out, top):
    data = json.loads((OUT / 'razlike.json').read_text())
    diffs = data['diffs']
    towns = defaultdict(Counter)
    for d in diffs:
        towns[d['town']][d['type']] += 1
    types = list(HR)
    L = ['# Usporedba igre s DGU ortofotom 2025./26. i katastrom (DKP zgrade)', '',
         'Izvor: DGU Digitalni ortofoto 2025./26. (anonimni WMS, 0,5 m/px) i DGU katastar, sloj Zgrade (INSPIRE BU WFS). '
         'Igra: geometrija scene Magistrala (ceste, pločnici, zgrade), tlocrti karte, stabla iz trees.bytes. Ništa u igri nije mijenjano.', '',
         f'Ukupno razlika iznad pragova: **{len(diffs)}**. Slike (lijevo ortofoto + katastar žuto, desno igra odozgo): ova mapa.', '',
         '## Broj razlika po mjestu', '', '| mjesto | ' + ' | '.join(types) + ' | ukupno |', '|---|' + '---|' * (len(types) + 1)]
    for t in sorted(towns, key=lambda t: -sum(towns[t].values())):
        L.append(f'| {t} | ' + ' | '.join(str(towns[t][k]) for k in types) + f' | {sum(towns[t].values())} |')
    L += ['', 'Stupci: ' + '; '.join(f'`{k}` = {v}' for k, v in HR.items()), '',
          '## 50 najvećih / najvidljivijih razlika', '', 'Bodovi = zahvaćena površina (m²) × vidljivost (3 = uz D8/glavne ceste, 2 = uz ulicu, 1 = dalje).', '',
          '| # | mjesto | x, z (igra) | vrsta | veličina | detalj | slika |', '|---|---|---|---|---|---|---|']
    for d in top:
        det = []
        for k, lab in (('shiftM', 'pomak m'), ('iou', 'IoU'), ('rotDeg', 'zakret °'), ('areaKatM2', 'katastar m²'), ('orthoVeg', 'zelenilo na ortofotu'), ('dMain', 'do glavne ceste m')):
            if k in d:
                det.append(f'{lab} {d[k]}')
        L.append(f'| {d["rang"]} | {d["town"]} | {d["x"]:.0f}, {d["z"]:.0f} | {HR[d["type"]]} | {d["areaM2"]} m² ({d.get("w", "?")}×{d.get("h", "?")} m) | {", ".join(det)} | {d.get("slika", "")} |')
    (out / 'razlike.md').write_text('\n'.join(L) + '\n')


if __name__ == '__main__':
    ap = argparse.ArgumentParser()
    ap.add_argument('cmd', choices=['rang', 'slike', 'md'])
    ap.add_argument('--out', required=True)
    ap.add_argument('--geom')
    ap.add_argument('--igra', help='dir of the OrtoUsporedba.Shots renders (default <out>/igra)')
    a = ap.parse_args()
    out = Path(a.out)
    if a.cmd == 'rang':
        rang(out)
    elif a.cmd == 'slike':
        slike(out, Path(a.geom), Path(a.igra) if a.igra else out / 'igra')
    else:
        md(out, json.loads((out / 'top50.json').read_text()))
