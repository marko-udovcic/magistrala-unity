"""Turns the orthophoto / cadastre audit (usporedba.py -> razlike.json) into the game's additive data files (ortofix, 29. 11.).

  <dgu venv python> Tools/orto/ortofix.py --geom <dir of OrtoUsporedba.Export> [--razlike <razlike.json>] [--sheet <dir>]

Every candidate is checked again on the DGU DOF 2025./26. orthophoto (0.5 m/px mosaic, cache/dof/mosaic-dof2526) before it
goes in; doubtful ones stay out. Outputs (all read by the Unity editor generators, documented in their C# files):

  Assets/Editor/zgrade-katastar.json   (KatastarZgrade.cs: BuildingsFromTiles + KartaBaker)
     add[]   cadastre footprints (DGU DKP, INSPIRE BU WFS) the game lacks: {id, pts [[gx,gz]..], kind house|industrial, h (eave m),
             area, tier 1 (>= 100 m2, <= 60 m from a game road) | 2 (the rest)}. Kept only when the photo shows a building there:
             a red-tile roof (>= 35 % of the footprint) or a cast shadow on the sun's side (NW, 2.5 m band, darker than the
             opposite side by >= 0.06), off the game's buildings (< 10 % overlap), roads / sidewalks (< 3 %) and the other adds.
     pomak[] tile footprints moved to the cadastre position: {id 'tx_tz:i', cx, cz (tile centroid, check +-1.5 m), dx, dz (total
             offset from the tile points, replaces the orthophoto-roofs shift), katastarId}. Only when IoU with the cadastre
             rises to >= 0.5, the roof / grey share on the photo does not drop, and the moved footprint stays off roads,
             sidewalks and other buildings.
  Assets/Editor/tlo-orto.json          (GroundCover: surf entries like tlo-kastela.json)
     surf[]  {k orto-asfalt | orto-beton, v [gx,gz,..], t [i,..]}: the paved yards / car parks the photo shows (grey, flat colour)
             where the game has bare ground: refined to 1 m, minus game roads / sidewalks / buildings / the ground build's
             surfaces / the Mapillary lots (+1 m), on a 2 m grid (draped per vertex). Dark (V < 105) = asphalt, else concrete.
  Assets/Editor/stabla-orto-golo.json  (VegetationClean: no procedural tree whose crown lies on photo-bare ground)
     {cell 2, x0, z0, rows {iz: [i0, i1, i0, i1 ..]}}: 2 m cells inside the audit's "trees on bare ground" areas where the photo
             shows no vegetation in the cell and its 8 neighbours (veg share < 3 %).
"""
import argparse, json, math, struct, glob, sys
from collections import Counter, defaultdict
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage
import shapely
from shapely.geometry import Polygon, box, MultiPolygon
from shapely.strtree import STRtree
from shapely import affinity

sys.path.insert(0, str(Path(__file__).parent))
import usporedba as U

REPO = U.REPO
CACHE = U.CACHE
TILEDIR = Path('/Users/macair/Documents/BalkanDriver/client/public/assets/world/split-kastela/tiles')
PX, N, B = U.PX, U.N, U.B
SUN = math.radians(248)          # shadow direction on DOF 2025./26. (game x east, z south): NW, measured on 200 game houses


def tile_buildings():
    out = []
    for f in sorted(TILEDIR.glob('*_*.bin')):
        if '.' in f.stem:
            continue
        tx, tz = map(int, f.stem.split('_'))
        b = f.read_bytes(); o = 16
        while o + 8 <= len(b):
            t, l = struct.unpack_from('<ii', b, o); o += 8
            if t == 4:
                for i, x in enumerate(json.loads(b[o:o + l])):
                    P = [tuple(p) for p in x['pts']]
                    if len(P) > 1 and P[0] == P[-1]:
                        P = P[:-1]
                    if len(P) < 3:
                        continue
                    out.append(dict(id=f'{tx}_{tz}:{i}', P=P, h=x.get('h', 7.0), kind=x.get('kind', 'house'),
                                    c=(sum(p[0] for p in P) / len(P), sum(p[1] for p in P) / len(P))))
            o += l
    return out


class Photo:
    def __init__(self):
        self.c = {}

    def tile(self, tx, tz):
        if (tx, tz) not in self.c:
            p = U.MOS / f't_{tx}_{tz}.png'
            self.c[(tx, tz)] = np.asarray(Image.open(p)) if p.exists() else None
        return self.c[(tx, tz)]

    def pix(self, poly):
        """rgb (float) of the photo pixels inside a polygon; None off the photo"""
        if poly.is_empty:
            return None
        if poly.geom_type != 'Polygon':
            ps = [self.pix(g) for g in getattr(poly, 'geoms', []) if g.geom_type == 'Polygon']
            ps = [p for p in ps if p is not None]
            return np.concatenate(ps) if ps else None
        x0, z0, x1, z1 = poly.bounds
        tx, tz = int(math.floor((x0 + x1) / 2 / 1024)), int(math.floor((z0 + z1) / 2 / 1024))
        o = self.tile(tx, tz)
        if o is None:
            return None
        i0 = int((x0 - tx * 1024) / PX) - 1; j0 = int((z0 - tz * 1024) / PX) - 1
        i1 = int((x1 - tx * 1024) / PX) + 2; j1 = int((z1 - tz * 1024) / PX) + 2
        if i0 < 0 or j0 < 0 or i1 > N or j1 > N:
            return None
        im = Image.new('L', (i1 - i0, j1 - j0), 0)
        ImageDraw.Draw(im).polygon([((x - tx * 1024) / PX - i0, (z - tz * 1024) / PX - j0) for x, z in poly.exterior.coords], fill=1)
        m = np.asarray(im, bool); sub = o[j0:j1, i0:i1]
        if m.sum() == 0 or (sub[..., 3][m] == 0).any():
            return None
        return sub[..., :3][m].astype(np.float32)

    @staticmethod
    def classes(p):
        R, G, Bc = p[:, 0], p[:, 1], p[:, 2]
        V = p.mean(-1); sat = p.max(-1) - p.min(-1); exg = 2 * G - R - Bc
        veg = (exg >= 10) & (G > Bc + 3) & (V < 160)
        grey = (sat < 22) & (V >= 60) & (V < 215) & ~veg
        roof = (R - G > 35) & (R > 110)
        return veg, grey, roof, V

    def shadow(self, P):
        dx, dz = 2.5 * math.cos(SUN), 2.5 * math.sin(SUN)
        g = P.buffer(.4)
        a = self.pix(affinity.translate(P, dx, dz).difference(g)); b = self.pix(affinity.translate(P, -dx, -dz).difference(g))
        if a is None or b is None or len(a) < 4 or len(b) < 4:
            return None
        return float((a.mean(-1) < 80).mean() - (b.mean(-1) < 80).mean())


def poly(p):
    q = Polygon(p)
    if not q.is_valid:
        q = q.buffer(0)
    if q.geom_type == 'MultiPolygon':
        q = max(q.geoms, key=lambda g: g.area)
    return q


def game_rasters(tris, tx, tz):
    groad = U.raster_tris(tris['cesta-glavna'], tx, tz) | U.raster_tris(tris['cesta-ulica'], tx, tz)
    gpaved = U.raster_tris(tris['plocnik'], tx, tz)
    gbld = U.raster_tris(tris['zgrada'], tx, tz)
    return groad, gpaved, gbld


def mask_frac(mask, P, tx, tz):
    """share of the polygon's pixels set in a tile mask"""
    x0, z0, x1, z1 = P.bounds
    i0 = max(0, int((x0 - tx * 1024) / PX) - 1); j0 = max(0, int((z0 - tz * 1024) / PX) - 1)
    i1 = min(N, int((x1 - tx * 1024) / PX) + 2); j1 = min(N, int((z1 - tz * 1024) / PX) + 2)
    if i1 <= i0 or j1 <= j0:
        return 0.0
    im = Image.new('L', (i1 - i0, j1 - j0), 0)
    ImageDraw.Draw(im).polygon([((x - tx * 1024) / PX - i0, (z - tz * 1024) / PX - j0) for x, z in P.exterior.coords], fill=1)
    m = np.asarray(im, bool)
    return float(mask[j0:j1, i0:i1][m].mean()) if m.any() else 0.0


def mask_poly(mask, bounds, tx, tz):
    """the set pixels of a tile mask inside bounds, as a polygon (game frame)"""
    x0, z0, x1, z1 = bounds
    i0 = max(0, int((x0 - tx * 1024) / PX)); j0 = max(0, int((z0 - tz * 1024) / PX))
    i1 = min(N, int((x1 - tx * 1024) / PX) + 1); j1 = min(N, int((z1 - tz * 1024) / PX) + 1)
    jj, ii = np.nonzero(mask[j0:j1, i0:i1])
    if len(ii) == 0:
        return Polygon()
    return shapely.unary_union([box(tx * 1024 + (i + i0) * PX, tz * 1024 + (j + j0) * PX, tx * 1024 + (i + i0 + 1) * PX, tz * 1024 + (j + j0 + 1) * PX)
                                for j, i in zip(jj.tolist(), ii.tolist())])


# ---- roof colour from the photo (the game palette of Tools/zgrade/export.py: OrthoRoofs.RoofPalette / FlatPalette ranges)
def _lch(c):
    r, g, b = [v / 255 for v in c]
    return .3 * r + .59 * g + .11 * b, (r - b) / max(r, 1e-3), (g - b) / max(r - b, 1e-3)


def _roof_colour(tl, tc, th):
    F_, V_ = np.array([150, 108, 92.]), np.array([152, 78, 52.])
    c = F_ + (V_ - F_) * tc
    c = c * np.array([1, .94 + .12 * th, .97 + .06 * (1 - th)]) * (.8 + .36 * tl)
    return np.clip(c, [70, 40, 28], [172, 128, 110])


def roof_and_facade(adds, stats):
    """roof: red-tile share >= 35 % -> pitched tiles, the measured terracotta as lightness / vividness / hue percentiles of the
    added roofs -> the game palette; else flat, its measured grey -> membrane / concrete greys (dark below V 95).
    facade: Mapillary measured only the tile buildings (s3_facades.py needs their ids and the photo network), so a new house takes
    the facade record (fasade-mapillary.json, conf >= .3) of the nearest measured house within 150 m; halls stay procedural."""
    hexc = lambda c: '%02x%02x%02x' % tuple(int(round(float(v))) for v in c)
    T = [a for a in adds if a['red'] >= .35 and a['kind'] == 'house' and a['_terra']]
    if T:
        L = np.array([_lch(a['_terra']) for a in T])
        pc = lambda col, v: float(np.searchsorted(np.sort(L[:, col]), v) / len(L))
        for a in T:
            l, c, h = _lch(a['_terra'])
            a['roof'] = dict(cls=1, decide=1, rgb=hexc(_roof_colour(pc(0, l), pc(1, c), pc(2, h))))
            stats['roof measured pitched'] += 1
    FL = [a for a in adds if 'roof' not in a and a['_flat']]
    if FL:
        V = np.sort(np.array([sum(a['_flat']) / 3 for a in FL]))
        for a in FL:
            f = a['_flat']; v = sum(f) / 3; t = float(np.searchsorted(V, v) / len(V)); dark = v < 95
            g = 78 + 14 * t if dark else 105 + 65 * t
            w = max(-4, min(8, (f[0] - f[2] - 6) * .6))
            a['roof'] = dict(cls=3 if dark else 2, decide=2, rgb=hexc([g + w, g + w * .3, g - w]))
            stats['roof measured flat'] += 1
    stats['roof fallback (procedural)'] += sum(1 for a in adds if 'roof' not in a)
    fj = json.loads((REPO / 'Assets/Editor/fasade-mapillary.json').read_text())['b']
    recs = [(k, r) for k, r in fj.items() if r.get('conf', 0) >= .3]
    xy = np.array([[r['cx'], r['cz']] for _, r in recs])
    for a in adds:
        a.pop('_terra', None); a.pop('_flat', None)
        if a['kind'] != 'house':
            stats['facade procedural (hall)'] += 1; continue
        c = np.mean(a['pts'], 0); d = np.hypot(xy[:, 0] - c[0], xy[:, 1] - c[1]); k = int(np.argmin(d))
        if d[k] > 150:
            stats['facade procedural (no measured neighbour within 150 m)'] += 1; continue
        r = recs[k][1]
        a['fasada'] = dict(rgb=r['rgb'], type=r.get('type'), cls=r.get('class'), shutters=r.get('shutters'), conf=r['conf'], od=recs[k][0], dist=round(float(d[k])))
        stats['facade from nearest measured neighbour'] += 1


def storeys_h(n):
    return {1: 3.4, 2: 6.2, 3: 9.0}[n]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--geom', required=True)
    ap.add_argument('--razlike', default=str(U.OUT / 'razlike.json'))
    ap.add_argument('--sheet', help='dir for a few check crops')
    a = ap.parse_args()
    geom = Path(a.geom)
    R = json.loads(Path(a.razlike).read_text())['diffs']
    kat = {f['id']: f for f in json.loads((U.OUT / 'katastar.json').read_text())}
    tris = U.load_tris(geom)
    # the game footprints exactly as usporedba.py lists them (igraId indexes this list)
    fp = []
    for P_ in json.loads((geom / 'footprints.json').read_text()):
        q = Polygon(P_)
        if not q.is_valid:
            q = q.buffer(0)
        if q.geom_type == 'Polygon' and q.area >= 1:
            fp.append(q)
    fptree = STRtree(fp)
    tb = tile_buildings()
    tbtree = STRtree([Polygon(t['P']).buffer(0) if Polygon(t['P']).is_valid else Polygon(t['P']).buffer(0) for t in tb])
    tbc = np.array([t['c'] for t in tb])
    photo = Photo()
    stats = Counter()
    byTile = defaultdict(list)
    for d in R:
        byTile[tuple(map(int, d['tile'].split(',')))].append(d)

    # existing ground surfaces (ground build + Mapillary lots) to keep the new ones off them
    tk = json.loads((REPO / 'Assets/Editor/tlo-kastela.json').read_text())
    exist = []
    for s in tk['surf']:
        v = s['v']; t = s['t']
        for k in range(0, len(t) - 2, 3):
            exist.append(Polygon([(v[2 * t[k]], v[2 * t[k] + 1]), (v[2 * t[k + 1]], v[2 * t[k + 1] + 1]), (v[2 * t[k + 2]], v[2 * t[k + 2] + 1])]))
    for p in tk.get('pitches', []):
        r = p['ring']; exist.append(Polygon(list(zip(r[0::2], r[1::2]))).buffer(3))
    # the Mapillary car parks (all lots, kept or not, and their connectors): conservative
    for lot in json.loads((REPO / 'Assets/Editor/parking-mapillary.json').read_text())['lots']:
        if len(lot['poly']) >= 3:
            exist.append(Polygon(lot['poly']).buffer(2))
    ml = REPO / 'Assets/Generated/Tlo/mapillary-lots.json'
    if ml.exists():
        for r in json.loads(ml.read_text()).get('links', []):
            exist.append(Polygon(list(zip(r[0::2], r[1::2]))).buffer(0))
    exist = shapely.unary_union([e for e in exist if e.is_valid and e.area > 0]) if exist else Polygon()
    stats['existing ground surfaces m2'] = round(exist.area)

    adds, pomak, surfs, bare = [], [], [], {}
    added_polys = []
    tiles = sorted(byTile)
    for tx, tz in tiles:
        groad, gpaved, gbld = game_rasters(tris, tx, tz)
        gin = [(k, p) for k, p in enumerate(fp) if U.in_tile(p.bounds, tx, tz)]
        gfoot = U.raster_polys([(k, list(p.exterior.coords)) for k, p in gin], tx, tz)
        gsurf = ndimage.binary_dilation(groad | gpaved, iterations=2)
        gb_any = ndimage.binary_dilation(gbld | gfoot, iterations=1)
        o = photo.tile(tx, tz)
        if o is None:
            continue
        have = o[..., 3] > 0
        rgb = o[..., :3].astype(np.float32); Rr, G, Bc = rgb[..., 0], rgb[..., 1], rgb[..., 2]
        V = rgb.mean(-1); sat = rgb.max(-1) - rgb.min(-1); exg = 2 * G - Rr - Bc
        veg = have & (exg >= 10) & (G > Bc + 3) & (V < 160)
        roof = have & (Rr - G > 35) & (Rr > 110)
        dlist = byTile[(tx, tz)]

        # ---------------- 2. cadastre buildings the game lacks
        for d in dlist:
            if d['type'] != 'zgrada-nema-u-igri':
                continue
            stats['b candidates'] += 1
            P = poly(kat[d['katastarId']]['pts'])
            if P.area < 30:
                stats['b skip tiny'] += 1; continue
            if mask_frac(gb_any, P, tx, tz) >= .1 or any(P.intersection(fp[j]).area > .1 * P.area for j in fptree.query(P)):
                stats['b skip on game building'] += 1; continue
            rf_ = mask_frac(gsurf, P, tx, tz)
            if rf_ >= .03:
                # a corner over the game's road / sidewalk (+1 m): cut it off when that keeps >= 85 % of the footprint
                P2 = P.difference(mask_poly(gsurf, P.buffer(2).bounds, tx, tz)) if rf_ < .15 else None
                if P2 is not None and P2.geom_type == 'MultiPolygon':
                    P2 = max(P2.geoms, key=lambda g_: g_.area)
                if P2 is None or P2.geom_type != 'Polygon' or P2.area < .85 * P.area:
                    stats['b skip on road/sidewalk'] += 1; continue
                P = P2.buffer(-.3, join_style=2).buffer(.3, join_style=2).simplify(.3)
                if P.geom_type != 'Polygon' or mask_frac(gsurf, P, tx, tz) > .01:
                    stats['b skip on road/sidewalk'] += 1; continue
                stats['b clipped off road/sidewalk'] += 1
            if any(P.intersection(q).area > .2 * min(P.area, q.area) for q in added_polys if q.distance(P) < 1):
                stats['b skip overlaps other add'] += 1; continue
            px = photo.pix(P)
            if px is None:
                stats['b skip no photo'] += 1; continue
            vg, gr, rf, VV = Photo.classes(px)
            sh = photo.shadow(P)
            red = float(rf.mean())
            if not (red >= .35 or (sh is not None and sh >= .06 and (gr | rf).mean() >= .5)) or vg.mean() >= .3:
                stats['b skip photo doubtful'] += 1; continue
            # kind / height from the neighbours (tile buildings within 40 m)
            near = [tb[j] for j in tbtree.query(P.buffer(40))]
            ind_area = sum(Polygon(t['P']).area for t in near if t['kind'] in ('industrial', 'warehouse'))
            all_area = sum(Polygon(t['P']).area for t in near) or 1
            hs = sorted(t['h'] for t in near if t['kind'] in ('house', 'apartment'))
            hall = P.area >= 1500 or (P.area >= 300 and ind_area / all_area >= .4)
            if hall:
                ih = sorted(t['h'] for t in near if t['kind'] in ('industrial', 'warehouse'))
                kind, h = 'industrial', float(np.clip(ih[len(ih) // 2] if ih else 7.5, 6, 10))
            else:
                med = hs[len(hs) // 2] if hs else 6.2
                n = 1 if P.area < 45 else int(np.clip(round(med / 3.0), 1, 3))
                if P.area < 80:
                    n = min(n, 2)
                kind, h = 'house', storeys_h(n)
            tier = 1 if (P.area >= 100 and min(d['dRoad'], d['dMain']) <= 60) else 2
            c = P.centroid
            adds.append(dict(id=d['katastarId'], tier=tier, kind=kind, h=round(h, 1), area=round(P.area),
                             red=round(red, 2), shadow=None if sh is None else round(sh, 2), town=d['town'],
                             pts=[[round(x, 2), round(z, 2)] for x, z in list(P.exterior.coords)[:-1]],
                             _terra=px[rf].mean(0).tolist() if rf.sum() >= 8 else None,
                             _flat=px[gr | (VV > 150)].mean(0).tolist() if (gr | (VV > 150)).sum() >= 8 else None))
            added_polys.append(P)
            stats[f'b add tier{tier}'] += 1

        # ---------------- 4. shifted buildings (> 5 m) and the Lukšić block
        for d in dlist:
            if d['type'] not in ('zgrada-pomak', 'zgrada-velicina') or d.get('shiftM', 0) <= 5:
                continue
            if d['type'] == 'zgrada-velicina' and not (abs(d['x'] + 6770) < 40 and abs(d['z'] + 5510) < 30):
                continue
            stats[f's candidates {d["type"]}'] += 1
            g = fp[d['igraId']]; q = poly(kat[d['katastarId']]['pts'])
            # the tile footprint behind it (same vertices up to a constant offset)
            gc = np.array(g.exterior.coords)[:-1]
            j = None
            for k in np.argsort(np.hypot(tbc[:, 0] - g.centroid.x, tbc[:, 1] - g.centroid.y))[:12]:
                tp = np.array(tb[k]['P'])
                if len(tp) == len(gc):
                    for rot in range(len(tp)):
                        dd = np.roll(gc, rot, 0) - tp
                        if dd.std(0).max() < .05:
                            j = k; break
                    if j is not None:
                        break
            if j is None:
                stats['s skip package/model building (not in the tiles)'] += 1
                d['_fix'] = 'model'; continue
            iou0 = g.intersection(q).area / g.union(q).area
            t = (q.centroid.x - g.centroid.x, q.centroid.y - g.centroid.y)
            g2 = affinity.translate(g, *t)
            iou1 = g2.intersection(q).area / g2.union(q).area
            p0, p1 = photo.pix(g), photo.pix(g2)
            if p0 is None or p1 is None:
                stats['s skip no photo'] += 1; continue
            _, gr0, rf0, _ = Photo.classes(p0); _, gr1, rf1, _ = Photo.classes(p1)
            # red-tile roofs: the share of roof red; flat roofs: the grey share (yards are grey too, so red decides where it can)
            if max(rf0.mean(), rf1.mean()) >= .25:
                r0, r1 = float(rf0.mean()), float(rf1.mean())
            else:
                r0, r1 = float((gr0 | rf0).mean()), float((gr1 | rf1).mean())
            others = [fp[k] for k in fptree.query(g2) if fp[k] is not g and not fp[k].equals(g)]
            hit = any(g2.intersection(o_).area > .1 * g2.area for o_ in others)
            road = mask_frac(gsurf, g2, tx, tz)
            rot = d.get('rotDeg', 0) % 90; rot = min(rot, 90 - rot)   # a near-square read 90 degrees off is the same box
            ok = iou1 >= .5 and iou1 > iou0 + .1 and r1 >= r0 + .03 and not hit and road < .03 and rot < 15
            if not ok:
                why = 'iou' if iou1 < .5 or iou1 <= iou0 + .1 else 'rotation' if rot >= 15 else 'photo' if r1 < r0 + .03 else 'building' if hit else 'road'
                stats[f's skip {why}'] += 1
                continue
            tp = np.array(tb[j]['P']); base = (gc.mean(0) - tp.mean(0))
            tcx, tcz = tb[j]['c']
            pomak.append(dict(id=tb[j]['id'], cx=round(tcx, 2), cz=round(tcz, 2), dx=round(float(base[0] + t[0]), 2), dz=round(float(base[1] + t[1]), 2),
                              katastarId=d['katastarId'], shiftM=round(math.hypot(*t), 1), iou=[round(iou0, 2), round(iou1, 2)], photo=[round(r0, 2), round(r1, 2)]))
            stats['s moved'] += 1
        # the Lukšić block (BU.9264579): one cadastre polygon over the two package halls + a red-roof annex east of them
        for d in dlist:
            if d.get('katastarId') == 'BU.9264579' and d['type'] == 'zgrada-velicina' and not any(x['id'].startswith('BU.9264579') for x in adds):
                q = poly(kat['BU.9264579']['pts'])
                rest = q.difference(shapely.unary_union([fp[k].buffer(1.0) for k in fptree.query(q.buffer(2))]))
                parts = [p for p in (rest.geoms if hasattr(rest, 'geoms') else [rest]) if p.geom_type == 'Polygon' and p.area >= 80]
                for i, p in enumerate(parts):
                    p = p.buffer(-.5).buffer(.5)
                    if p.geom_type != 'Polygon' or p.minimum_rotated_rectangle.length < 20:
                        continue
                    px = photo.pix(p); _, gr, rf, _ = Photo.classes(px)
                    if (gr | rf).mean() < .6 or mask_frac(gsurf, p, tx, tz) >= .03:
                        continue
                    adds.append(dict(id=f'BU.9264579#{i}', tier=1, kind='house', h=6.2, area=round(p.area), red=round(float(rf.mean()), 2), shadow=None,
                                     town=d['town'], pts=[[round(x, 2), round(z, 2)] for x, z in list(p.simplify(.3).exterior.coords)[:-1]]))
                    added_polys.append(p); stats['b add Lukšić block annex'] += 1

        # ---------------- 1. paved yards / car parks
        grey = have & (sat < 22) & (V >= 60) & (V < 215) & ~veg
        bh = U.bfrac(have); bgrey = U.bfrac(have & (sat < 22) & (V >= 60) & (V < 215) & ~veg)
        comp_ds = [d for d in dlist if d['type'] == 'povrsina-nema-u-igri']
        if comp_ds:
            kpolys = [(k, list(poly(f['pts']).exterior.coords)) for k, f in enumerate(kat.values())
                      if f['pts'] and U.in_tile(Polygon(f['pts']).bounds, tx, tz)]
            kmask = U.raster_polys(kpolys, tx, tz)
            bsurf = U.bfrac(groad | gpaved); bk = U.bfrac(kmask); bgb = U.bfrac(gbld | gfoot)
            droad = ndimage.distance_transform_edt(~groad) * PX if groad.any() else np.full((N, N), 1e4)
            bd_road = droad[B // 2::B, B // 2::B]
            m8 = (bh > .9) & (bgrey >= .75) & (bsurf < .1) & (bk < .05) & (bgb < .1) & (bd_road < 60)
            lab, n = ndimage.label(m8, structure=np.ones((3, 3)))
            ex_r = U.raster_polys([(0, list(g.exterior.coords)) for g in (exist.geoms if hasattr(exist, 'geoms') else [exist])
                                   if g.geom_type == 'Polygon' and U.in_tile(g.bounds, tx, tz)], tx, tz)
            block = ndimage.binary_dilation(gb_any | kmask | ex_r, iterations=2) | gsurf
            for k in range(1, n + 1):
                cm = lab == k
                if cm.sum() * (B * PX) ** 2 < 600:
                    continue
                stats['p components'] += 1
                big = np.kron(ndimage.binary_dilation(cm, iterations=1), np.ones((B, B), bool))
                pm = big & grey & ~block
                # 1 m cells: >= 70 % paved pixels
                c2 = pm.reshape(N // 2, 2, N // 2, 2).mean(axis=(1, 3)) >= .7
                c2 = ndimage.binary_opening(c2, iterations=2)
                c2 = ndimage.binary_closing(c2, iterations=2) & ~block.reshape(N // 2, 2, N // 2, 2).any(axis=(1, 3))
                c2 = ndimage.binary_fill_holes(c2) & ~block.reshape(N // 2, 2, N // 2, 2).any(axis=(1, 3))
                l2, n2 = ndimage.label(c2)
                for kk in range(1, n2 + 1):
                    cc = l2 == kk
                    if cc.sum() < 150:      # m2
                        continue
                    jj, ii = np.nonzero(cc)
                    cells = [box(tx * 1024 + i, tz * 1024 + j, tx * 1024 + i + 1, tz * 1024 + j + 1) for j, i in zip(jj, ii)]
                    S = shapely.unary_union(cells).simplify(.6).buffer(-.25, join_style=2)
                    if S.is_empty:
                        continue
                    S = S.difference(exist.buffer(1)) if not exist.is_empty else S
                    pv = photo.pix(S) if S.geom_type == 'Polygon' else photo.pix(S)
                    if pv is None:
                        continue
                    vv = float(pv.mean(-1).mean())
                    kind = 'orto-asfalt' if vv < 105 else 'orto-beton'
                    for part in (S.geoms if hasattr(S, 'geoms') else [S]):
                        if part.geom_type != 'Polygon' or part.area < 60:
                            continue
                        pp = photo.pix(part)
                        if pp is None:
                            continue
                        vg_, _, _, VV_ = Photo.classes(pp)
                        lv = float(np.std(VV_)); vs = float(vg_.mean())
                        if vs >= .05:   # dry olive groves / dark scrub read grey too: >= 5 % vegetation pixels = doubtful, left out
                            stats['p skip vegetation'] += 1; continue
                        surfs.append((kind, part))
                        stats['p m2 ' + kind] += round(part.area)

        # ---------------- 3. trees on bare ground: photo-bare 2 m cells in those areas
        tds = [d for d in dlist if d['type'] == 'stabla-visak-u-igri']
        if tds:
            v2 = veg.reshape(N // 4, 4, N // 4, 4).mean(axis=(1, 3))
            h2 = have.reshape(N // 4, 4, N // 4, 4).all(axis=(1, 3))
            bare2 = (ndimage.maximum_filter(v2, size=3) < .03) & h2
            # the audit's areas (8 m blocks, trees >= 50 %, veg < 6 %), grown one block
            sel = (tgx > tx * 1024 - 10) & (tgx < tx * 1024 + 1034) & (tgz > tz * 1024 - 10) & (tgz < tz * 1024 + 1034)
            im = Image.new('L', (N, N), 0); dr = ImageDraw.Draw(im)
            for x, z, r in zip(((tgx[sel] - tx * 1024) / PX).tolist(), ((tgz[sel] - tz * 1024) / PX).tolist(), (tr[sel] / PX).tolist()):
                dr.ellipse((x - r, z - r, x + r, z + r), fill=1)
            gtree = np.asarray(im, bool)
            m8 = (bh > .9) & (U.bfrac(gtree) >= .5) & (U.bfrac(veg) < .06)
            lab, n = ndimage.label(m8, structure=np.ones((3, 3)))
            keep8 = np.zeros_like(m8)
            for k in range(1, n + 1):
                if (lab == k).sum() * 64 >= 1000:
                    keep8 |= lab == k
            keep8 = ndimage.binary_dilation(keep8, iterations=1)
            area2 = np.kron(keep8, np.ones((4, 4), bool))  # 8 m blocks -> 2 m cells
            cells = bare2 & area2
            jj, ii = np.nonzero(cells)
            for j, i in zip(jj.tolist(), ii.tolist()):
                gx = (tx * 1024) // 2 + i; gz = (tz * 1024) // 2 + j
                bare.setdefault(gz, []).append(gx)
            stats['t bare cells'] += int(cells.sum())
        print(f'tile {tx},{tz}', dict(stats), flush=True)

    # ---------- write
    ed = REPO / 'Assets/Editor'
    adds.sort(key=lambda x: (x['tier'], x['id']))
    roof_and_facade(adds, stats)
    (ed / 'zgrade-katastar.json').write_text(json.dumps(dict(
        version=1, source='DGU katastar, sloj Zgrade (INSPIRE BU WFS, anonimno) + provjera na DGU DOF 2025./26.; Tools/orto/ortofix.py',
        schema={'add': '{id, tier, kind house|industrial, h eave m, area m2, red, shadow, town, pts [[gx,gz],..]}',
                'pomak': "{id 'tx_tz:i', cx, cz (tile footprint centroid, must agree +-1.5 m), dx, dz (total offset from the tile points), katastarId, shiftM, iou [before, after], photo [before, after]}"},
        add=adds, pomak=pomak), ensure_ascii=False, separators=(',', ':')).replace('},{', '},\n{'))
    # surfaces on a 2 m grid
    out = []
    for kind, S in surfs:
        x0, z0, x1, z1 = S.bounds; verts = {}; V_, T_ = [], []
        def vid(x, z):
            key = (round(x, 2), round(z, 2))
            if key not in verts:
                verts[key] = len(V_) // 2; V_.extend(key)
            return verts[key]
        for gx in np.arange(math.floor(x0 / 2) * 2, x1, 2.0):
            for gz in np.arange(math.floor(z0 / 2) * 2, z1, 2.0):
                piece = S.intersection(box(gx, gz, gx + 2, gz + 2))
                if piece.is_empty or piece.area < .05:
                    continue
                for tri in shapely.constrained_delaunay_triangles(piece).geoms:
                    if tri.area < .01:
                        continue
                    cs = list(tri.exterior.coords)[:3]
                    # the ground build's order (clockwise in game x, z; GroundCover's Tri() faces them up anyway)
                    a_, b_, c_ = cs
                    cr = (b_[0] - a_[0]) * (c_[1] - a_[1]) - (c_[0] - a_[0]) * (b_[1] - a_[1])
                    if cr > 0:
                        b_, c_ = c_, b_
                    T_.extend([vid(*a_), vid(*b_), vid(*c_)])
        out.append(dict(k=kind, v=V_, t=T_))
    (ed / 'tlo-orto.json').write_text(json.dumps(dict(version=1, source='DGU DOF 2025./26. (ortofoto), Tools/orto/ortofix.py; derived vectors only', surf=out),
                                                 separators=(',', ':')).replace('{"k"', '\n{"k"'))
    rows = {}
    for gz, xs in sorted(bare.items()):
        xs = sorted(set(xs)); runs = []
        for x in xs:
            if runs and x == runs[-1] + 1:
                runs[-1] = x
            else:
                runs += [x, x]
        rows[str(gz)] = runs
    (ed / 'stabla-orto-golo.json').write_text(json.dumps(dict(version=1, cell=2, note='cell (i, j) = game x in [2i, 2i+2), z in [2j, 2j+2); rows {j: [i0, i1 (inclusive), ..]}', rows=rows),
                                                         separators=(',', ':')).replace('],"', '],\n"'))
    stats['surface tris'] = sum(len(s['t']) // 3 for s in out)
    print(json.dumps(dict(stats), ensure_ascii=False, indent=1))
    (Path(a.geom) / 'ortofix-stats.json').write_text(json.dumps(dict(stats), ensure_ascii=False, indent=1))


# game trees (as usporedba.py), loaded once at import for the tree pass
_protos = None
def _load_trees(geom):
    global tgx, tgz, tr
    protos = json.loads((geom / 'tree-protos.json').read_text().replace(':F3', ':0'))
    pr = np.array([p['r'] for p in protos])
    t = np.fromfile(REPO / 'Assets/Generated/trees.bytes', np.float32).reshape(-1, 6)
    x, z = t[:, 0] - 4200, -t[:, 2] - 5300
    r = pr[np.clip(t[:, 5].astype(int), 0, len(pr) - 1)] * t[:, 4]
    k = r >= 1.0
    tgx, tgz, tr = x[k], z[k], r[k]


if __name__ == '__main__':
    _g = sys.argv[sys.argv.index('--geom') + 1]
    _load_trees(Path(_g))
    main()
