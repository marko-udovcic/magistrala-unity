"""DGU cadastre buildings (DKP zgrade, INSPIRE BU WFS bu:Building) over the game area, in the game frame.

  <dgu venv python> Tools/orto/katastar.py [--x0 -10240 --x1 0 --z0 -7168 --z1 -4096] [--offline]

Raw responses: BalkanDriver/tools/world/dgu/cache/<sha256(url)>.response (+ .meta.json), the same cache and request scheme
as tools/world/dgu/compare-buildings.py (500 m EPSG:3765 cells, count=1000 pages, >= 0.6 s apart), so cells it fetched are reused.
No key is used (the WFS is anonymous). Out: cache/orto/katastar.json = [{id, pts:[[gx,gz],..]}] (game frame: AEQD 43.5083/16.44,
x = east, z = -north). Read-only, gitignored cache; nothing in the game is written.
"""
import argparse, hashlib, json, math, subprocess, time
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlencode

import numpy as np
from pyproj import Transformer
from shapely.geometry import box, shape, Polygon, MultiPolygon
from shapely.validation import make_valid

CACHE = Path('/Users/macair/Documents/BalkanDriver/tools/world/dgu/cache')
OUT = CACHE / 'orto'
WFS = 'https://api.uredjenazemlja.hr/services/inspire/bu/wfs'
AEQD = '+proj=aeqd +lat_0=43.5083 +lon_0=16.4400 +datum=WGS84 +units=m'
G2TM = Transformer.from_crs(AEQD, 3765, always_xy=True)
TM2G = Transformer.from_crs(3765, AEQD, always_xy=True)


def fetch(url, offline):
    p = CACHE / (hashlib.sha256(url.encode()).hexdigest() + '.response')
    if p.exists():
        return p.read_bytes()
    if offline:
        raise RuntimeError('not cached: ' + url)
    tmp = p.with_suffix('.part')
    for attempt in range(3):
        r = subprocess.run(['curl', '--fail', '--location', '--silent', '--show-error', '--max-time', '90',
                            '--user-agent', 'Magistrala-DGU-readonly-audit/1.0', url, '-o', str(tmp)], capture_output=True, text=True)
        time.sleep(.6)
        if r.returncode == 0:
            tmp.replace(p)
            p.with_suffix('.meta.json').write_text(json.dumps({'url': url, 'fetchedAt': datetime.now(timezone.utc).isoformat(),
                                                               'sha256': hashlib.sha256(p.read_bytes()).hexdigest()}, indent=1))
            return p.read_bytes()
        time.sleep(2 ** attempt)
    raise RuntimeError(r.stderr)


def polys(g):
    if isinstance(g, Polygon):
        return [g]
    if isinstance(g, MultiPolygon):
        return list(g.geoms)
    return [q for q in getattr(g, 'geoms', []) if isinstance(q, Polygon)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--x0', type=float, default=-10240); ap.add_argument('--x1', type=float, default=0)
    ap.add_argument('--z0', type=float, default=-7168); ap.add_argument('--z1', type=float, default=-4096)
    ap.add_argument('--offline', action='store_true')
    a = ap.parse_args()
    gx = np.array([a.x0, a.x1, a.x1, a.x0]); gz = np.array([a.z0, a.z0, a.z1, a.z1])
    e, n = G2TM.transform(gx, -gz)
    xmin, xmax, ymin, ymax = e.min(), e.max(), n.min(), n.max()
    region = Polygon(zip(e, n))
    cells = [(x, y) for x in range(math.floor(xmin / 500) * 500, math.ceil(xmax / 500) * 500, 500)
             for y in range(math.floor(ymin / 500) * 500, math.ceil(ymax / 500) * 500, 500) if box(x, y, x + 500, y + 500).intersects(region)]
    found = {}
    for ci, (x, y) in enumerate(cells):
        start = 0
        while True:
            params = dict(service='WFS', version='2.0.0', request='GetFeature', typeNames='bu:Building', srsName='EPSG:3765',
                          bbox=','.join(str(v) for v in (x, y, x + 500, y + 500)) + ',EPSG:3765', outputFormat='application/json',
                          count=1000, startIndex=start)
            data = json.loads(fetch(WFS + '?' + urlencode(params), a.offline))
            feats = data.get('features')
            if feats is None:
                raise RuntimeError(str(data)[:300])
            for f in feats:
                geom = f.get('geometry') or f.get('properties', {}).get('geometry2D', {}).get('geometry')
                if not geom:
                    continue
                g = shape(geom)
                if not g.is_valid:
                    g = make_valid(g)
                for p in polys(g):
                    if p.area < 1:
                        continue
                    xs, ys = np.asarray(p.exterior.coords).T
                    ex, ny = TM2G.transform(xs, ys)
                    found.setdefault(f['id'], []).append([[round(float(u), 2), round(float(-v), 2)] for u, v in zip(ex, ny)])
            start += len(feats)
            m = data.get('numberMatched')
            if len(feats) < 1000 or (isinstance(m, int) and start >= m):
                break
        if ci % 10 == 0:
            print(f'cell {ci + 1}/{len(cells)}: {len(found)} buildings', flush=True)
    OUT.mkdir(parents=True, exist_ok=True)
    out = [{'id': k + (f'#{i}' if len(v) > 1 else ''), 'pts': pts} for k, v in sorted(found.items()) for i, pts in enumerate(v)]
    (OUT / 'katastar.json').write_text(json.dumps(out))
    print(f'{len(cells)} cells, {len(out)} polygons -> {OUT / "katastar.json"}')


if __name__ == '__main__':
    main()
