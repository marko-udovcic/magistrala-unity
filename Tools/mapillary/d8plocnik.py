"""D8 pločnik cijelom D8 (Štafilić -> Sućurac): BalkanDriver tools/world/mapillary/d8rub-cijela.json (Codex 29. 11., 23 MB,
5 m ćelije po vanjskom rubu, oba ruba) -> Assets/Editor/d8plocnik-mapillary.json (mali intervali za D8Plocnik.cs).
Izvori: Mapillary contributors (CC BY-SA 4.0), OSM contributors (ODbL), DGU ortofoto (samo profil kao dokaz). Bez mreže/tokena.

Pravila (zadatak d8plocnik, 29. 11.):
  * pločnik    ćelija sidewalk_present == "y" i confidence >= 0.6; "unknown" i "n" = ništa.
  * danas      danas izgrađeni D8Plocnik (game_today.sidewalk_present == "y", Kambelovac - Lukšić) ostaje, osim gdje podaci kažu "n".
  * spajanje   rupe < 10 m (jedna 5 m ćelija) između dva dijela se spajaju (ne preko "n" ni preko ušća križanja); dijelovi < 8 m otpadaju.
  * širina     po intervalu medijan sidewalk_width_estimate_m (±1 m procjena), zaokružen na 0.25, stegnut na 1.25 - 2.5 m; bez
               procjene 1.75 m. Intervali koji dodiruju danas izgrađeni dio zadržavaju 1.75 m (odobren izgled, D8Luksic na njemu).
  * rubnjak    visina rubnjaka u podacima je null -> 0.15 m (zadano), zapisano kao "kerb_src".
  * prekidi    junction_mouth (conf >= 0.6): nikad pločnik preko ušća (Unity ga ionako prekida geometrijom).
  * spušteno   driveway / curb_cut / petrol_station_opening_model praznine + ćelije kerb_height_class lowered_or_open_candidate.
  * os         route.centreline_xz prorijeđena na ~5 m (za stacionažu u Unityju).
Pokretanje: python3 -I Tools/mapillary/d8plocnik.py   (ispisuje km po mjestu / strani)
"""
import json, math, os, statistics
from collections import defaultdict
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, '..', '..', 'Assets', 'Editor', 'd8plocnik-mapillary.json')
SRC = '/Users/macair/Documents/BalkanDriver/tools/world/mapillary/d8rub-cijela.json'
CONF, MERGE, MINLEN, STEP = 0.6, 10.0, 8.0, 5.0


def main():
    d = json.load(open(SRC, encoding='utf-8'))
    out = {'schema': 1, 'source': 'BalkanDriver tools/world/mapillary/d8rub-cijela.json (Tools/mapillary/d8plocnik.py)',
           'licences': d['licences'], 'rules': {'conf_min': CONF, 'merge_gap_m': MERGE, 'min_piece_m': MINLEN, 'cell_m': STEP},
           'sides': {}, 'lowered': [], 'breaks': [], 'bus_bays': [], 'points': []}
    # centreline, thinned to ~5 m: [chainage, x, z]
    cl, ch = d['route']['centreline_xz'], d['route']['centreline_chainage_m']
    c = []
    for i, (p, s) in enumerate(zip(cl, ch)):
        if not c or s - c[-1][0] >= STEP or i == len(cl) - 1: c.append([round(s, 2), round(p[0], 2), round(p[1], 2)])
    out['centre'] = c
    # the graph's nominal outer edge offset from the centreline per 5 m cell (station = s0 + 2.5): where the D8 traffic corridors
    # stop (east of x ≈ −2214, Sućurac) D8Plocnik searches the asphalt's edge from it
    out['edge'] = {side: [round(q['outer_edge_offset_m'] or 0, 2) for q in d['sides'][side]['segments']] for side in ('north', 'south')}
    breaks = defaultdict(list)
    for g in d['gaps']:
        k = g['kind']; rec = {'kind': k, 'side': g['side'], 's0': round(g['s0_m'], 1), 's1': round(g['s1_m'], 1), 'x': g['x'], 'z': g['z'], 'conf': g['confidence']}
        if k == 'junction_mouth' and g['confidence'] >= 0.6: out['breaks'].append(rec); breaks[g['side']].append((g['s0_m'], g['s1_m']))
        elif k in ('driveway', 'curb_cut', 'petrol_station_opening_model'): out['lowered'].append(rec)
        elif k.startswith('bus_bay'): out['bus_bays'].append(rec)
    for p in d['points']:
        if p['kind'] in ('manhole', 'drain', 'cabinet') and p.get('side') in ('north', 'south'):
            out['points'].append({'kind': p['kind'], 'side': p['side'], 'x': p['x'], 'z': p['z'], 'conf': p['confidence']})
    table = {}
    for side in ('north', 'south'):
        S = d['sides'][side]['segments']
        def brk(s): return any(a - .01 < s['s1_m'] and s['s0_m'] < b + .01 for a, b in breaks[side])
        st = []   # per cell: 0 none, 1 data, 2 today, -1 hard stop (n / junction)
        for s in S:
            if s['sidewalk_present'] == 'n' or brk(s): st.append(-1); continue
            data = s['sidewalk_present'] == 'y' and s['confidence'] >= CONF
            today = s['game_today']['sidewalk_present'] == 'y'
            st.append(2 if today else 1 if data else 0)
            if s['kerb_height_class'] == 'lowered_or_open_candidate' and st[-1] > 0:
                out['lowered'].append({'kind': 'kerb_lowered_candidate', 'side': side, 's0': s['s0_m'], 's1': s['s1_m'], 'x': s['x'], 'z': s['z'], 'conf': s['confidence']})
        on = [v > 0 for v in st]
        # merge gaps < 10 m (never over a hard stop)
        i = 0
        while i < len(S):
            if on[i]: i += 1; continue
            j = i
            while j < len(S) and not on[j]: j += 1
            if 0 < i and j < len(S) and S[j]['s0_m'] - S[i]['s0_m'] < MERGE and all(st[k] == 0 for k in range(i, j)):
                for k in range(i, j): on[k] = True
            i = j
        iv = []
        i = 0
        while i < len(S):
            if not on[i]: i += 1; continue
            j = i
            while j + 1 < len(S) and on[j + 1]: j += 1
            s0, s1 = S[i]['s0_m'], S[j]['s1_m']
            if s1 - s0 >= MINLEN:
                cells = S[i:j + 1]; tod = any(st[k] == 2 for k in range(i, j + 1))
                ws = [s['sidewalk_width_estimate_m'] for s in cells if s['sidewalk_width_estimate_m']]
                w = 1.75 if tod or not ws else min(2.5, max(1.25, round(statistics.median(ws) * 4) / 4))
                conf = [s['confidence'] for s in cells if s['sidewalk_present'] == 'y']
                towns = defaultdict(float)
                for s in cells: towns[s['town']] += s['s1_m'] - s['s0_m']
                iv.append({'s0': round(s0, 2), 's1': round(s1, 2), 'w': w, 'kerb': 0.15, 'kerb_src': 'default (data null)',
                           'conf': round(statistics.mean(conf), 2) if conf else None, 'src': 'today+data' if tod and conf else 'today' if tod else 'data',
                           'town': max(towns, key=towns.get)})
                for s in cells: table[(s['town'], side)] = table.get((s['town'], side), 0) + s['s1_m'] - s['s0_m']
            i = j + 1
        out['sides'][side] = iv
    json.dump(out, open(OUT, 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
    print(f'{OUT}: {os.path.getsize(OUT) / 1024:.0f} KB, intervals N {len(out["sides"]["north"])} S {len(out["sides"]["south"])}, '
          f'lowered {len(out["lowered"])}, breaks {len(out["breaks"])}, points {len(out["points"])}')
    for (t, s), m in sorted(table.items()): print(f'  {t:11s} {s:5s} {m / 1000:.3f} km')
    print(f'  total N {sum(m for (t, s), m in table.items() if s == "north") / 1000:.2f} km, S {sum(m for (t, s), m in table.items() if s == "south") / 1000:.2f} km')


if __name__ == '__main__':
    main()
