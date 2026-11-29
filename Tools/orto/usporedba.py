"""Orthophoto (DGU DOF 2025./26.) + cadastre (DKP zgrade) vs the game, tile by tile, numerically (audit, read-only).

  <dgu venv python> Tools/orto/usporedba.py --geom <dir of OrtoUsporedba.Export> [--tiles TX,TZ ..]

Inputs
  ortho     BalkanDriver/tools/world/dgu/cache/dof/mosaic-dof2526/t_TX_TZ.png  (Tools/dof/dof_mosaic.py --src dof2526: 2048²,
            0.5 m/px, north up, pixel (row j, col i) centre = game (TX*1024 + (i+.5)*.5, TZ*1024 + (j+.5)*.5), alpha 0 = no photo)
  cadastre  cache/orto/katastar.json (Tools/orto/katastar.py)
  game      <geom>/geom-*.bin (triangles of the scene's road / street / sidewalk / building meshes, game x,z),
            <geom>/footprints.json (the map's building footprints), <geom>/tree-protos.json + Assets/Generated/trees.bytes
Out (cache/orto/): razlike.json (every difference above the thresholds, scored), masks/ (per-tile class PNGs, for checking).
Classes on the photo are coarse colour rules (vegetation = excess green, grey = low saturation mid brightness), compared on
8 m blocks; only big components are reported. Buildings are compared per polygon (coverage, IoU, centroid shift, rotation).
"""
import argparse, json, math
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
from shapely.geometry import Polygon
from shapely.strtree import STRtree

CACHE = Path('/Users/macair/Documents/BalkanDriver/tools/world/dgu/cache')
OUT = CACHE / 'orto'
MOS = CACHE / 'dof/mosaic-dof2526'
REPO = Path(__file__).resolve().parents[2]
PX, N, B = 0.5, 2048, 16            # m/px, tile px, block px (8 m)
NB = N // B
TILES = [(tx, tz) for tz in range(-7, -4) for tx in range(-10, 0)]
CORES = [('Štafilić', -8821), ('Kaštel Novi', -8300), ('Kaštel Stari', -7760), ('Kaštel Lukšić', -6145),
         ('Kaštel Kambelovac', -4356), ('Kaštel Gomilica', -3603), ('Kaštel Sućurac', -1162)]
GEOM_NAMES = ['cesta-glavna', 'cesta-ulica', 'plocnik', 'zgrada']


def town(gx, gz):
    return min(CORES, key=lambda c: abs(c[1] - gx))[0]


def load_tris(geom):
    out = {}
    for n in GEOM_NAMES:
        a = np.fromfile(geom / f'geom-{n}.bin', np.float32).reshape(-1, 6)
        out[n] = (a, a[:, 0::2].min(1), a[:, 0::2].max(1), a[:, 1::2].min(1), a[:, 1::2].max(1))
    return out


def raster_tris(tris, tx, tz):
    a, x0, x1, z0, z1 = tris
    gx0, gz0 = tx * 1024, tz * 1024
    sel = (x1 >= gx0) & (x0 <= gx0 + 1024) & (z1 >= gz0) & (z0 <= gz0 + 1024)
    im = Image.new('L', (N, N), 0); d = ImageDraw.Draw(im)
    p = a[sel].astype(np.float64).copy()
    p[:, 0::2] = (p[:, 0::2] - gx0) / PX; p[:, 1::2] = (p[:, 1::2] - gz0) / PX
    for t in p.tolist():
        d.polygon([(t[0], t[1]), (t[2], t[3]), (t[4], t[5])], fill=1)
    return np.asarray(im, bool)


def raster_polys(polys, tx, tz, ids=False):
    gx0, gz0 = tx * 1024, tz * 1024
    im = Image.new('I' if ids else 'L', (N, N), 0); d = ImageDraw.Draw(im)
    for k, P in polys:
        pts = [((x - gx0) / PX, (z - gz0) / PX) for x, z in P]
        d.polygon(pts, fill=(k + 1) if ids else 1)
    a = np.asarray(im)
    return a.astype(np.int32) if ids else a.astype(bool)


def in_tile(bounds, tx, tz, m=0):
    x0, z0, x1, z1 = bounds
    return x1 >= tx * 1024 - m and x0 <= tx * 1024 + 1024 + m and z1 >= tz * 1024 - m and z0 <= tz * 1024 + 1024 + m


def bfrac(m):
    return m.reshape(NB, B, NB, B).mean(axis=(1, 3))


def orient(p):
    r = np.asarray(p.minimum_rotated_rectangle.exterior.coords)
    d = np.diff(r, axis=0); L = np.linalg.norm(d, axis=1); i = int(np.argmax(L))
    return math.degrees(math.atan2(d[i, 1], d[i, 0])) % 180, (L.max() / max(L.min(), 1e-6))


def comps(mask, min_m2, kind, tx, tz, extra):
    """connected components of an 8 m block mask -> differences"""
    lab, n = ndimage.label(mask, structure=np.ones((3, 3)))
    out = []
    for k, sl in enumerate(ndimage.find_objects(lab), 1):
        cnt = int((lab[sl] == k).sum()); area = cnt * (B * PX) ** 2
        if area < min_m2:
            continue
        jj, ii = np.nonzero(lab == k)
        gx = tx * 1024 + (ii.mean() + .5) * B * PX; gz = tz * 1024 + (jj.mean() + .5) * B * PX
        w = (ii.max() - ii.min() + 1) * B * PX; h = (jj.max() - jj.min() + 1) * B * PX
        out.append(dict(type=kind, x=round(gx, 1), z=round(gz, 1), areaM2=round(area), w=round(w), h=round(h), **extra(lab == k)))
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--geom', required=True)
    ap.add_argument('--tiles', nargs='*')
    a = ap.parse_args()
    geom = Path(a.geom)
    tiles = [tuple(map(int, t.split(','))) for t in a.tiles] if a.tiles else TILES
    tris = load_tris(geom)
    print('triangles', {k: len(v[0]) for k, v in tris.items()}, flush=True)

    kat = json.loads((OUT / 'katastar.json').read_text())
    kpoly = []
    for f in kat:
        p = Polygon(f['pts'])
        if not p.is_valid:
            p = p.buffer(0)
        if p.geom_type == 'Polygon' and p.area >= 1:
            kpoly.append((f['id'], p))
    fp = json.loads((geom / 'footprints.json').read_text())
    gpoly = []
    for i, P in enumerate(fp):
        p = Polygon(P)
        if not p.is_valid:
            p = p.buffer(0)
        if p.geom_type == 'Polygon' and p.area >= 1:
            gpoly.append((i, p))
    print(f'cadastre {len(kpoly)}, game footprints {len(gpoly)}', flush=True)
    ktree = STRtree([p for _, p in kpoly])

    # trees: (x, y, z, yaw, scale, proto) Unity frame
    protos = json.loads((geom / 'tree-protos.json').read_text().replace(':F3', ':0'))
    pr = np.array([p['r'] for p in protos])
    tb = np.fromfile(REPO / 'Assets/Generated/trees.bytes', np.float32).reshape(-1, 6)
    tgx, tgz = tb[:, 0] - 4200, -tb[:, 2] - 5300
    tr = pr[np.clip(tb[:, 5].astype(int), 0, len(pr) - 1)] * tb[:, 4]
    keep = tr >= 1.0
    tgx, tgz, tr = tgx[keep], tgz[keep], tr[keep]
    print(f'trees (canopy r >= 1 m): {keep.sum()} of {len(tb)}', flush=True)

    diffs, tstats = [], {}
    from collections import Counter
    nskip, offs = Counter(), []
    (OUT / 'masks').mkdir(parents=True, exist_ok=True)
    for tx, tz in tiles:
        mp = MOS / f't_{tx}_{tz}.png'
        if not mp.exists():
            print('no ortho', tx, tz); continue
        o = np.asarray(Image.open(mp)); have = o[..., 3] > 0
        rgb = o[..., :3].astype(np.float32); R, G, Bc = rgb[..., 0], rgb[..., 1], rgb[..., 2]
        V = rgb.mean(-1); sat = rgb.max(-1) - rgb.min(-1); exg = 2 * G - R - Bc
        veg = have & (exg >= 10) & (G > Bc + 3) & (V < 160)   # (G > B: the sea's teal is not vegetation)
        grey = have & (sat < 22) & (V >= 60) & (V < 215) & ~veg
        roof = have & (R - G > 35) & (R > 110)

        gmain = raster_tris(tris['cesta-glavna'], tx, tz)
        gstreet = raster_tris(tris['cesta-ulica'], tx, tz)
        gpaved = raster_tris(tris['plocnik'], tx, tz)
        gbld = raster_tris(tris['zgrada'], tx, tz)
        groad = gmain | gstreet
        gsurf = groad | gpaved
        kin = [(k, kpoly[k][1]) for k in range(len(kpoly)) if in_tile(kpoly[k][1].bounds, tx, tz)]
        gin = [(k, gpoly[k][1]) for k in range(len(gpoly)) if in_tile(gpoly[k][1].bounds, tx, tz)]
        kid = raster_polys([(k, list(p.exterior.coords)) for k, p in kin], tx, tz, ids=True)
        gid = raster_polys([(k, list(p.exterior.coords)) for k, p in gin], tx, tz, ids=True)
        kmask = kid > 0; gfoot = gid > 0
        gb_any = gbld | gfoot
        # game trees
        sel = (tgx > tx * 1024 - 10) & (tgx < tx * 1024 + 1034) & (tgz > tz * 1024 - 10) & (tgz < tz * 1024 + 1034)
        im = Image.new('L', (N, N), 0); d = ImageDraw.Draw(im)
        for x, z, r in zip(((tgx[sel] - tx * 1024) / PX).tolist(), ((tgz[sel] - tz * 1024) / PX).tolist(), (tr[sel] / PX).tolist()):
            d.ellipse((x - r, z - r, x + r, z + r), fill=1)
        gtree = np.asarray(im, bool)
        dmain = ndimage.distance_transform_edt(~gmain) * PX if gmain.any() else np.full((N, N), 1e4)
        droad = ndimage.distance_transform_edt(~groad) * PX if groad.any() else np.full((N, N), 1e4)
        bd_main, bd_road = dmain[B // 2::B, B // 2::B], droad[B // 2::B, B // 2::B]

        cls = np.zeros((N, N, 3), np.uint8)
        cls[veg] = (40, 140, 40); cls[grey] = (150, 150, 150); cls[roof] = (200, 90, 50); cls[kmask] = (255, 255, 0)
        Image.fromarray(cls).resize((1024, 1024)).save(OUT / f'masks/orto_{tx}_{tz}.png')
        gcl = np.zeros((N, N, 3), np.uint8)
        gcl[gtree] = (40, 140, 40); gcl[gpaved] = (200, 200, 200); gcl[gstreet] = (110, 110, 110); gcl[gmain] = (60, 60, 90); gcl[gb_any] = (255, 255, 0)
        Image.fromarray(gcl).resize((1024, 1024)).save(OUT / f'masks/igra_{tx}_{tz}.png')

        bh = bfrac(have); bveg = bfrac(veg); bgrey = bfrac(grey); bk = bfrac(kmask)
        bsurf = bfrac(gsurf); bgb = bfrac(gb_any); btree = bfrac(gtree); broad = bfrac(groad)

        def ex(m):
            return dict(dMain=round(float(bd_main[m].min()), 1), dRoad=round(float(bd_road[m].min()), 1))
        # paved surface in the photo, bare ground in the game (parking lots, squares, yards, missing streets)
        diffs += comps((bh > .9) & (bgrey >= .75) & (bsurf < .1) & (bk < .05) & (bgb < .1) & (bd_road < 60), 600, 'povrsina-nema-u-igri', tx, tz, ex)
        # game road over vegetation / over a cadastre building in the photo (misplaced or invented road)
        diffs += comps((bh > .9) & (broad >= .5) & (bveg >= .6), 200, 'cesta-preko-zelenila', tx, tz, ex)
        inter = groad & ndimage.binary_erosion(kmask, iterations=2)
        lab, n = ndimage.label(inter)
        for k, sl in enumerate(ndimage.find_objects(lab), 1):
            m = lab[sl] == k; area = m.sum() * PX * PX
            if area < 25:
                continue
            jj, ii = np.nonzero(m); jj = jj + sl[0].start; ii = ii + sl[1].start
            diffs.append(dict(type='cesta-kroz-zgradu', x=round(tx * 1024 + (ii.mean() + .5) * PX, 1), z=round(tz * 1024 + (jj.mean() + .5) * PX, 1),
                              areaM2=round(area), w=round((np.ptp(ii) + 1) * PX), h=round((np.ptp(jj) + 1) * PX),
                              dMain=round(float(dmain[jj, ii].min()), 1), dRoad=0.0))
        # vegetation: dense canopy in the photo, no tree in the game (within 150 m of a road), and game trees on bare / paved ground
        diffs += comps((bh > .9) & (bveg >= .6) & (btree < .05) & (bgb < .1) & (bk < .1) & (bd_road < 150), 1200, 'stabla-nema-u-igri', tx, tz, ex)
        diffs += comps((bh > .9) & (btree >= .5) & (bveg < .06), 1000, 'stabla-visak-u-igri', tx, tz, ex)

        # buildings, per polygon
        hk = np.bincount(kid.ravel(), minlength=len(kpoly) + 1)
        ck = np.bincount(kid.ravel(), weights=gb_any.ravel(), minlength=len(kpoly) + 1)
        vk = np.bincount(kid.ravel(), weights=veg.ravel(), minlength=len(kpoly) + 1)
        rk = np.bincount(kid.ravel(), weights=(roof | grey).ravel(), minlength=len(kpoly) + 1)
        kd = ndimage.binary_dilation(kmask, iterations=2)
        hg = np.bincount(gid.ravel(), minlength=len(gpoly) + 1)
        cg = np.bincount(gid.ravel(), weights=kd.ravel(), minlength=len(gpoly) + 1)
        vg = np.bincount(gid.ravel(), weights=veg.ravel(), minlength=len(gpoly) + 1)
        rg = np.bincount(gid.ravel(), weights=(roof | grey).ravel(), minlength=len(gpoly) + 1)

        def at(x, z):
            i = int(np.clip((x - tx * 1024) / PX, 0, N - 1)); j = int(np.clip((z - tz * 1024) / PX, 0, N - 1))
            return round(float(dmain[j, i]), 1), round(float(droad[j, i]), 1)

        for k, p in kin:
            c = p.centroid
            if not (tx * 1024 <= c.x < tx * 1024 + 1024 and tz * 1024 <= c.y < tz * 1024 + 1024) or hk[k + 1] == 0:
                continue
            cov = ck[k + 1] / hk[k + 1]
            if p.area >= 30 and cov < .15:
                dm, dr = at(c.x, c.y)
                rv = float(rk[k + 1] / hk[k + 1]); vv = float(vk[k + 1] / hk[k + 1])
                if rv < .4 or vv >= .4:      # the photo shows no building there either (old cadastre / demolished): not a game error
                    nskip['katastar-bez-krova'] += 1; continue
                diffs.append(dict(type='zgrada-nema-u-igri', orthoRoofOrGrey=round(rv, 2), x=round(c.x, 1), z=round(c.y, 1), areaM2=round(p.area), w=round(p.bounds[2] - p.bounds[0]),
                                  h=round(p.bounds[3] - p.bounds[1]), dMain=dm, dRoad=dr, katastarId=kpoly[k][0], coverage=round(float(cov), 2),
                                  orthoVeg=round(float(vk[k + 1] / hk[k + 1]), 2)))
        for k, p in gin:
            c = p.centroid
            if not (tx * 1024 <= c.x < tx * 1024 + 1024 and tz * 1024 <= c.y < tz * 1024 + 1024) or hg[k + 1] == 0:
                continue
            cov = cg[k + 1] / hg[k + 1]; dm, dr = at(c.x, c.y)
            base = dict(x=round(c.x, 1), z=round(c.y, 1), w=round(p.bounds[2] - p.bounds[0]), h=round(p.bounds[3] - p.bounds[1]), dMain=dm, dRoad=dr, igraId=k)
            if p.area >= 30 and cov < .1:
                rv = float(rg[k + 1] / hg[k + 1]); vv = float(vg[k + 1] / hg[k + 1])
                if rv >= .35 and vv < .35:   # the photo shows a roof: a building the cadastre lacks (common), not a game error
                    nskip['krov-bez-katastra'] += 1; continue
                diffs.append(dict(type='zgrada-visak-u-igri', areaM2=round(p.area), orthoVeg=round(float(vg[k + 1] / hg[k + 1]), 2),
                                  orthoRoofOrGrey=round(float(rg[k + 1] / hg[k + 1]), 2), **base))
                continue
            if p.area < 30:
                continue
            # 1:1 partner (mutual best IoU) -> shift / size / rotation
            best, bi = 0, None
            for j in ktree.query(p):
                q = kpoly[j][1]; I = p.intersection(q).area
                if I <= 0:
                    continue
                iou = I / (p.area + q.area - I)
                if iou > best:
                    best, bi = iou, j
            if bi is None or best < .2:
                continue
            q = kpoly[bi][1]
            # a game block over several cadastre parcels (row houses) is fine: skip when the cadastre union covers it
            cover_k = sum(p.intersection(kpoly[j][1]).area for j in ktree.query(p)) / p.area
            dist = p.centroid.distance(q.centroid)
            a1, asp1 = orient(p); a2, asp2 = orient(q); dang = abs((a1 - a2 + 90) % 180 - 90)
            pair = dict(katastarId=kpoly[bi][0], iou=round(best, 2), shiftM=round(dist, 1), areaM2=round(p.area), areaKatM2=round(q.area),
                        rotDeg=round(dang, 1))
            ratio = p.area / q.area
            if best >= .4 and .7 < ratio < 1.4:
                offs.append((q.centroid.x - p.centroid.x, q.centroid.y - p.centroid.y))
            if dist > 2 and best < .75 and .7 < ratio < 1.4:
                diffs.append(dict(type='zgrada-pomak', **base, **pair))
            elif best < .6 and not (cover_k > .8 and q.area < p.area * .8):
                diffs.append(dict(type='zgrada-velicina', **base, **pair))
            elif dang > 12 and min(asp1, asp2) > 1.3 and best < .8:
                diffs.append(dict(type='zgrada-zakret', **base, **pair))
        for d_ in diffs:
            d_.setdefault('_t', f'{tx},{tz}')
        tstats[f'{tx},{tz}'] = dict(ortho=round(float(have.mean()), 3), veg=round(float(veg.mean()), 3), grey=round(float(grey.mean()), 3),
                                    gameRoad=round(float(groad.mean()), 3), gamePaved=round(float(gpaved.mean()), 3),
                                    gameTree=round(float(gtree.mean()), 3), cadastre=round(float(kmask.mean()), 3), gameBld=round(float(gb_any.mean()), 3))
        print(f'tile {tx},{tz}: cumulative {len(diffs)} differences', flush=True)

    for d_ in diffs:
        d_['town'] = town(d_['x'], d_['z'])
        d_['tile'] = d_.pop('_t')
    o = np.array(offs) if offs else np.zeros((1, 2))
    summary = dict(skipped=dict(nskip), matchedPairs=len(offs), cadastreMinusGameMedian=[round(float(v), 2) for v in np.median(o, 0)],
                   shiftAbsP50P90=[round(float(v), 2) for v in np.percentile(np.hypot(o[:, 0], o[:, 1]), [50, 90])])
    print(summary)
    (OUT / 'razlike.json').write_text(json.dumps(dict(summary=summary, tiles=tstats, diffs=diffs), ensure_ascii=False, indent=0))
    print(len(diffs), 'differences ->', OUT / 'razlike.json')


if __name__ == '__main__':
    main()
