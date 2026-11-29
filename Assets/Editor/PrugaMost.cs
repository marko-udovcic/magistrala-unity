// Nadvožnjak D8 preko pruge M604 (Kambelovac, 29. 11., Marko's photos kambelovac-most-pruga-147…150): the D8 crosses the
// Split–Knin railway on a long overpass — TWO separate decks (one per carriageway, an open gap between them), each with a concrete
// edge ledge, a W-beam guardrail on posts standing on the ledge and a blue vertical-bar railing; the land under it and the railway
// (single track on ballast, slight curve) lie ~7 m under the deck. The game had the D8 at grade there, no deck, no railway.
//
// Data (29. 11.): the road GLB height there matches the real deck — Copernicus GLO-30 (DSM, sees the deck)
// along the D8 differs by −1.0…+1.7 m (mean +0.4) from the GLB over x −5150…−4500, the same as off the bridge; the DGU DEM (EL /
// DMR WMS) refused the key (403, 29. 11.). So the road stays; the ground under it is what was wrong.
//   span      OSM bridge ways 25566605 / 262343099 (D8, layer 1): x −4958…−4815 (both carriageways)
//   rail      OSM M604 ways (Assets/Editor/pruga-kambelovac.json, 2 m resampled), crossing the D8 centre at x ≈ −4838
//   heights   ground under the deck = road − CLEAR (7.5 m) mid-span, rising to the road over ABUT m at each abutment (spill
//             slope); beside the decks it climbs back to the old ground at 1:3 (north, the hill) / 1:6 (south, the land falls to the
//             sea); the rail top = the deck road − CLEAR + 0.6 at the crossing, then 1.2 % (east, to the Kambelovac stop) / 2 %
//             (west) up to the old ground, smoothed (vertical curves); a 3.3 m formation and 1:1.5 cut slopes along it
// Hooks: Tiles.Height and WorldData.ModelTerrain go through Ground() (every builder sees the lowered ground), Build terrain keeps
// the terrain solid under the decks (no holes there), Build roads drops the GLB guardrails / rail colliders / median kerb / median
// beams on the span and calls Build() (decks, piers, ledges, rails, railings, the railway), Build trees calls Trees().
// "Magistrala/Most Kambelovac: teren + stabla" patches the existing terrain tiles and trees.bytes in place (no full rebuild).
// Off: PrugaMost.On = false.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.EditorTools
{
    public static class PrugaMost
    {
        public static bool On = true;
        public const string NAME = "MostPruga", DATA = "Assets/Editor/pruga-kambelovac.json";
        public const double X0 = -4958, X1 = -4815;
        const double CLEAR = 7.5, ABUT = 10, RISE_N = 1 / 3.0, RISE_S = 1 / 6.0, MARGIN = 2.5;
        const double GRADE_E = .012, GRADE_W = .02, FORM = 3.3, CUT = 1.5, BALLAST = .6;
        const double BX0 = -5280, BX1 = -4420, BZ0 = -5620, BZ1 = -5220;
        const double PX0 = X0 - 30, PX1 = X1 + 30;
        const float LEDGE_H = .3f, LEDGE_W = .75f, INNER_W = .65f, DEPTH = 1.7f;
        const double RAIL_S0 = -300, RAIL_S1 = 330;   // the railway built from the Kambelovac stop side to past the west cut

        static bool loaded, ok;
        // per metre of x (PX0…PX1): carriageway edges (game z: N outer < N inner < S inner < S outer) and the road height
        static double[] zNo, zNi, zSi, zSo, yr;
        static double[] rs; static double[] rx, rz, top;

        static bool Load()
        {
            if (loaded) return ok; loaded = true;
            if (!File.Exists(DATA)) { Debug.LogWarning("[most] no " + DATA); return ok = false; }
            var j = MiniJson.O(MiniJson.Parse(File.ReadAllText(DATA)));
            var sl = (List<object>)j["s"]; var xz = (List<object>)j["xz"];
            int n = sl.Count; rs = new double[n]; rx = new double[n]; rz = new double[n];
            for (int i = 0; i < n; i++) { rs[i] = MiniJson.D(sl[i]); var p = (List<object>)xz[i]; rx[i] = MiniJson.D(p[0]); rz[i] = MiniJson.D(p[1]); }
            var models = WorldData.Models();
            int N = (int)(PX1 - PX0) + 1; zNo = new double[N]; zNi = new double[N]; zSi = new double[N]; zSo = new double[N]; yr = new double[N];
            for (int i = 0; i < N; i++)
            {
                double x = PX0 + i; var iv = new List<(double a, double b)>(); double a0 = double.NaN;
                for (double z = -5500; z <= -5400; z += .25)
                {
                    bool on = LaneProfile.OnAsphalt(models, x, z);
                    if (on && double.IsNaN(a0)) a0 = z;
                    if (!on && !double.IsNaN(a0)) { iv.Add((a0, z - .25)); a0 = double.NaN; }
                }
                iv = iv.Where(q => q.b - q.a >= 4).OrderByDescending(q => q.b - q.a).Take(2).OrderBy(q => q.a).ToList();
                if (iv.Count == 0) { zNo[i] = double.NaN; continue; }
                if (iv.Count == 1) iv.Add(iv[0]);
                zNo[i] = iv[0].a; zNi[i] = iv[0].b; zSi[i] = iv[1].a; zSo[i] = iv[1].b;
                double y = double.NaN;
                foreach (var m in models) { double s = m.Surface(x, (iv[0].a + iv[0].b) / 2); if (!double.IsNaN(s)) { y = s; break; } }
                double y2 = double.NaN;
                foreach (var m in models) { double s = m.Surface(x, (iv[1].a + iv[1].b) / 2); if (!double.IsNaN(s)) { y2 = s; break; } }
                yr[i] = double.IsNaN(y) ? y2 : double.IsNaN(y2) ? y : (y + y2) / 2;
            }
            // fill gaps (no asphalt found) from the neighbours
            for (int i = 0; i < N; i++) if (double.IsNaN(zNo[i]) || double.IsNaN(yr[i]))
                {
                    int k = 1; while (k < N && !(i - k >= 0 && !double.IsNaN(zNo[i - k]) && !double.IsNaN(yr[i - k])) && !(i + k < N && !double.IsNaN(zNo[i + k]) && !double.IsNaN(yr[i + k]))) k++;
                    int q = i - k >= 0 && !double.IsNaN(zNo[i - k]) && !double.IsNaN(yr[i - k]) ? i - k : i + k; if (q < 0 || q >= N) return ok = false;
                    zNo[i] = zNo[q]; zNi[i] = zNi[q]; zSi[i] = zSi[q]; zSo[i] = zSo[q]; yr[i] = yr[q];
                }
            // the rail top: the old ground along it (30 m mean), the crossing level and the grades away from it, smoothed over 40 m
            var g0 = new double[n];
            for (int i = 0; i < n; i++) { double s = 0; int c = 0; for (int k = Math.Max(0, i - 7); k <= Math.Min(n - 1, i + 7); k++) { s += GroundCover.Level(rx[k], rz[k], Tiles.Raw(rx[k], rz[k])); c++; } g0[i] = s / c; }
            int ic = Array.FindIndex(rs, v => v >= 0); double rc = Road(rx[ic]) - CLEAR + BALLAST;
            var t0 = new double[n];
            for (int i = 0; i < n; i++) t0[i] = Math.Min(g0[i] - .15, rc + (rs[i] < 0 ? GRADE_E : GRADE_W) * Math.Abs(rs[i]));
            top = new double[n];
            for (int i = 0; i < n; i++) { double s = 0; int c = 0; for (int k = Math.Max(0, i - 10); k <= Math.Min(n - 1, i + 10); k++) { s += t0[k]; c++; } top[i] = Math.Min(s / c, t0[i] + .4); }
            Debug.Log($"[most] rail top at the crossing {top[ic]:F2} (road {Road(rx[ic]):F2}), ends {top[0]:F1} / {top[n - 1]:F1}");
            return ok = true;
        }
        public static void Reset() { loaded = false; }

        static int I(double x) => Math.Max(0, Math.Min(zNo.Length - 1, (int)Math.Round(x - PX0)));
        /// the road height (both carriageways' mean) at x (game)
        static double Road(double x) => yr[I(x)];
        static double Smooth01(double t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

        /// nearest point of the railway: arc s, distance d, its rail top
        static void Near(double x, double z, out double s, out double d, out double t)
        {
            s = 0; d = double.PositiveInfinity; t = 0;
            for (int i = 0; i + 1 < rs.Length; i++)
            {
                double ax = rx[i], az = rz[i], bx = rx[i + 1], bz = rz[i + 1];
                if (Math.Abs(x - ax) > 60 && Math.Abs(x - bx) > 60) continue;
                double dx = bx - ax, dz = bz - az, L2 = dx * dx + dz * dz; if (L2 < 1e-9) continue;
                double u = Math.Max(0, Math.Min(1, ((x - ax) * dx + (z - az) * dz) / L2));
                double px = ax + u * dx - x, pz = az + u * dz - z, dd = Math.Sqrt(px * px + pz * pz);
                if (dd < d) { d = dd; s = rs[i] + u * (rs[i + 1] - rs[i]); t = top[i] + u * (top[i + 1] - top[i]); }
            }
        }

        /// the ground at (gx, gz) given the old ground h: the valley under the decks and the railway's cut
        public static double Ground(double gx, double gz, double h)
        {
            if (!On || gx < BX0 || gx > BX1 || gz < BZ0 || gz > BZ1) return h;
            if (!Load()) return h;
            double g = h, e = Math.Min(gx - X0, X1 - gx);
            int i = I(gx); double zc = (zNi[i] + zSi[i]) / 2;
            bool corridor = gz > zNo[i] - MARGIN - 4 && gz < zSo[i] + MARGIN + 4;
            if (e > 0)
            {
                double D = CLEAR * Smooth01((e - 1) / ABUT);
                double dz = gz < zc ? zNo[i] - MARGIN - gz : gz - (zSo[i] + MARGIN), rise = gz < zc ? RISE_N : RISE_S;
                double t = yr[i] - D + Math.Max(0, dz) * rise;
                g = Math.Min(g, Math.Max(t, h - D));
            }
            Near(gx, gz, out double s, out double d, out double rt);
            if (d < 40 && s >= RAIL_S0 - 20 && s <= RAIL_S1 + 20 && !(e <= 1 && corridor))
            {
                double f = rt - BALLAST, t = f + Math.Max(0, d - FORM) / CUT;
                // fade the cut out past the built railway's ends
                double fade = Smooth01(Math.Min(s - (RAIL_S0 - 20), (RAIL_S1 + 20) - s) / 20);
                g = Math.Min(g, h + (Math.Min(h, t) - h) * fade);
            }
            return g;
        }
        /// ground under the decks / along the railway lowered noticeably (terrain must stay solid there: no holes under the deck)
        public static bool Lowered(double gx, double gz) => On && gx > BX0 && gx < BX1 && gz > BZ0 && gz < BZ1 && Load() && Math.Min(gx - X0, X1 - gx) > 0
            && gz > zNo[I(gx)] - MARGIN - 1 && gz < zSo[I(gx)] + MARGIN + 1;
        /// on the bridge span (deck footprint incl. ledges): the median kerb, median / edge beams, GLB guardrails and rails give way
        public static bool OnSpan(double gx, double gz, double pad = 0) => On && gx > X0 - pad && gx < X1 + pad && gz > -5500 && gz < -5400 && Load()
            && gz > zNo[I(gx)] - MARGIN - pad && gz < zSo[I(gx)] + MARGIN + pad;

        // ------------------------------------------------------------------ Build roads hooks
        public static bool DropGlb(ModelJ m, Vector3 a, Vector3 b, Vector3 c)
        {
            if (!On) return false; var p = (a + b + c) / 3; return OnSpan(m.x + p.x, m.z - p.z, 1);
        }
        public static int FilterRails(List<ModelJ> models)
        {
            if (!On) return 0; int n = 0;
            foreach (var m in models)
            {
                var keep = new List<List<double[]>>(); bool cut = false;
                foreach (var r in m.rails)
                {
                    var cur = new List<double[]>();
                    foreach (var q in r) { if (OnSpan(q[0], q[1], 1)) { cut = true; if (cur.Count >= 2) keep.Add(cur); cur = new List<double[]>(); } else cur.Add(q); }
                    if (cur.Count >= 2) keep.Add(cur);
                }
                if (cut) { n++; m.rails.Clear(); m.rails.AddRange(keep); }
            }
            return n;
        }

        // ------------------------------------------------------------------ geometry
        static float RoadY(double x, double z)
        {
            var u = W.U(x, 0, z); float best = float.NaN;
            foreach (var h in Physics.RaycastAll(new Vector3(u.x, 200, u.z), Vector3.down, 400, ~0, QueryTriggerInteraction.Ignore))
            {
                if (!(h.collider is MeshCollider) || !h.collider.name.StartsWith("dionica")) continue;
                if (float.IsNaN(best) || h.point.y > best) best = h.point.y;
            }
            return float.IsNaN(best) ? (float)Road(x) : best;
        }
        /// the outer extent of the road model's surfaces (asphalt + its raised edge strip) from asphalt edge z0 outward (dir ±1)
        static double Extent(double x, double z0, int dir)
        {
            double z = z0;
            for (double k = .1; k < 3.5; k += .1)
            {
                var u = W.U(x, 0, z0 + dir * k); bool hit = false;
                foreach (var h in Physics.RaycastAll(new Vector3(u.x, 200, u.z), Vector3.down, 400, ~0, QueryTriggerInteraction.Ignore))
                    if (h.collider is MeshCollider && h.collider.name.StartsWith("dionica")) { hit = true; break; }
                if (!hit) break; z = z0 + dir * k;
            }
            return z;
        }

        internal static void WBeam(Overpasses.Geo g, int s, List<Vector3> P, List<Vector3> O, float topH)
        {
            const float hh = .155f;
            for (int i = 0; i + 1 < P.Count; i++)
            {
                var o = (O[i] + O[i + 1]).normalized;
                Vector3 A0 = P[i] + Vector3.up * (topH - hh), B0 = P[i + 1] + Vector3.up * (topH - hh), U = Vector3.up * hh;
                g.Quad(s, A0 + U, A0 + o * .05f + U * .35f, B0 + o * .05f + U * .35f, B0 + U, o + Vector3.up * .5f);
                g.Quad(s, A0 + o * .05f + U * .35f, A0 + o * .02f, B0 + o * .02f, B0 + o * .05f + U * .35f, o - Vector3.up * .3f);
                g.Quad(s, A0 + o * .02f, A0 + o * .05f - U * .35f, B0 + o * .05f - U * .35f, B0 + o * .02f, o + Vector3.up * .3f);
                g.Quad(s, A0 + o * .05f - U * .35f, A0 - U, B0 - U, B0 + o * .05f - U * .35f, o - Vector3.up * .5f);
                g.Quad(s, A0 + U, A0 - U, B0 - U, B0 + U, -o);
            }
            // posts (C-section ~0.1 m) every 2 m behind the beam with a spacer, standing on the ledge
            float run = 0, next = 1;
            for (int i = 0; i + 1 < P.Count; i++)
            {
                float L = Vector3.Distance(P[i], P[i + 1]);
                while (next <= run + L)
                {
                    float f = (next - run) / L; var p = Vector3.Lerp(P[i], P[i + 1], f); var o = (O[i] + O[i + 1]).normalized; var d = (P[i + 1] - P[i]); d.y = 0; d.Normalize();
                    g.Box(s, p - o * .2f + Vector3.up * (topH - .05f) / 2, d, .05f, (topH - .05f) / 2, .05f);
                    g.Box(s, p - o * .09f + Vector3.up * (topH - hh), d, .04f, .1f, .07f);
                    g.Box(s, p - o * .2f + Vector3.up * .01f, d, .1f, .01f, .1f);   // base plate
                    next += 2;
                }
                run += L;
            }
        }

        public static string Build(List<ModelJ> models, Transform roads, Material steel, PhysicsMaterial railPhys)
        {
            var old = roads.Find(NAME); if (old) UnityEngine.Object.DestroyImmediate(old.gameObject);
            if (!On) return "[most] off"; Reset(); if (!Load()) return "[most] no data";
            Physics.SyncTransforms();
            Overpasses.Mats();
            var root = new GameObject(NAME); root.isStatic = true; root.transform.SetParent(roads, false);
            var colRoot = new GameObject("kolizija"); colRoot.isStatic = true; colRoot.transform.SetParent(root.transform, false);
            var g = new Overpasses.Geo(); var st = new Overpasses.Geo();
            int nSt = (int)Math.Ceiling((X1 - X0) / 2.0); var xs = Enumerable.Range(0, nSt + 1).Select(k => X0 + (X1 - X0) * k / nSt).ToArray();
            int piers = 0, cols = 0;
            foreach (int side in new[] { -1, 1 })   // -1: the north carriageway (outer edge toward −z), +1: the south one
            {
                int so = side, si = -side;
                var O0 = new List<Vector3>(); var O1 = new List<Vector3>(); var I0 = new List<Vector3>(); var I1 = new List<Vector3>();
                var OB = new List<Vector3>(); var IB = new List<Vector3>(); var oy = new List<float>(); var iy = new List<float>();
                // one ledge width per deck: wide enough to cover the road model's raised edge strip wherever it has one (≤ 2.5 m)
                double lw = LEDGE_W;
                foreach (double x in xs) { int i = I(x); double zo = side < 0 ? zNo[i] : zSo[i]; lw = Math.Max(lw, Math.Min(2.5, Math.Abs(Extent(x, zo, so) - zo) + .05)); }
                foreach (double x in xs)
                {
                    int i = I(x);
                    double zo = side < 0 ? zNo[i] : zSo[i], zi = side < 0 ? zNi[i] : zSi[i];
                    float yo = RoadY(x, zo - so * .3), yi = RoadY(x, zi - si * .3);
                    double zo1 = zo + so * lw, zi1 = zi + si * INNER_W;
                    O0.Add(W.U(x, yo + LEDGE_H, zo)); O1.Add(W.U(x, yo + LEDGE_H, zo1)); OB.Add(W.U(x, yo - DEPTH, zo1));
                    I0.Add(W.U(x, yi + LEDGE_H, zi)); I1.Add(W.U(x, yi + LEDGE_H, zi1)); IB.Add(W.U(x, yi - DEPTH, zi1));
                    oy.Add(yo); iy.Add(yi);
                }
                Vector3 outU = (W.U(0, 0, so) - W.U(0, 0, 0)).normalized, inU = -outU;
                int C = Overpasses.CON;
                for (int k = 0; k + 1 < xs.Length; k++)
                {
                    Vector3 dn = Vector3.down * (LEDGE_H + .08f);
                    // outer ledge: road face, top, the outer face (edge beam) down to the soffit
                    g.Quad(C, O0[k] + dn, O0[k + 1] + dn, O0[k + 1], O0[k], inU);
                    g.Quad(C, O0[k], O0[k + 1], O1[k + 1], O1[k], Vector3.up);
                    g.Quad(C, O1[k], O1[k + 1], OB[k + 1], OB[k], outU);
                    // inner ledge
                    g.Quad(C, I0[k] + dn, I0[k + 1] + dn, I0[k + 1], I0[k], outU);
                    g.Quad(C, I0[k], I0[k + 1], I1[k + 1], I1[k], Vector3.up);
                    g.Quad(C, I1[k], I1[k + 1], IB[k + 1], IB[k], inU);
                    // soffit with two shallow girder steps (precast beams read from below)
                    g.Quad(C, OB[k], OB[k + 1], IB[k + 1], IB[k], Vector3.down);
                    // the slab's top under the asphalt (seen through the GLB's edge gaps): just under the road
                    g.Quad(C, O0[k] + dn, O0[k + 1] + dn, I0[k + 1] + dn, I0[k] + dn, Vector3.up);
                }
                // end faces of the slab at the abutments
                foreach (int k in new[] { 0, xs.Length - 1 })
                {
                    var f = k == 0 ? Vector3.left : Vector3.right; Vector3 dn = Vector3.down * (LEDGE_H + .08f);
                    g.Quad(C, O1[k] + dn, I1[k] + dn, IB[k], OB[k], f);
                    g.Quad(C, O0[k] + dn, O1[k] + dn, O1[k], O0[k], f); g.Quad(C, I0[k] + dn, I1[k] + dn, I1[k], I0[k], f);
                }
                // guardrails on both ledges (beam face 0.25 m behind the ledge's road face), blue railings at the ledges' far edges
                var po = O0.Select(p => p + outU * .25f).ToList(); var pi = I0.Select(p => p + inU * .25f).ToList();
                foreach (var l in new[] { po, pi })
                {
                    var d0 = (l[0] - l[1]).normalized; var d1 = (l[l.Count - 1] - l[l.Count - 2]).normalized;
                    l.Insert(0, l[0] + d0 * 2.5f - Vector3.up * (LEDGE_H - .02f)); l.Add(l[l.Count - 1] + d1 * 2.5f - Vector3.up * (LEDGE_H - .02f));
                }
                WBeam(st, 0, po, po.Select(_ => inU).ToList(), .75f - LEDGE_H + .1f);
                WBeam(st, 0, pi, pi.Select(_ => outU).ToList(), .75f - LEDGE_H + .1f);
                Overpasses.Railing(g, O1.Select(p => p - outU * .1f).ToArray(), 0, false);
                Overpasses.Railing(g, I1.Select(p => p - inU * .08f).ToArray(), 0, false);
                // colliders: the ledges as barriers (one box per ~6 m), 1.2 m over the road
                for (int k = 0; k + 1 < xs.Length; k += 3)
                {
                    int k2 = Math.Min(xs.Length - 1, k + 3);
                    foreach (var (A, B, w) in new[] { (O0[k] + outU * (float)(lw / 2), O0[k2] + outU * (float)(lw / 2), (float)lw), (I0[k] + inU * (INNER_W / 2), I0[k2] + inU * (INNER_W / 2), INNER_W) })
                    {
                        var c = new GameObject("r"); c.isStatic = true; c.transform.SetParent(colRoot.transform, false);
                        var d = B - A; float ya = Mathf.Min(A.y, B.y) - LEDGE_H - .1f, yb = Mathf.Max(A.y, B.y) + .95f;
                        c.transform.position = new Vector3((A.x + B.x) / 2, (ya + yb) / 2, (A.z + B.z) / 2);
                        c.transform.rotation = Quaternion.LookRotation(new Vector3(d.x, 0, d.z));
                        var bc = c.AddComponent<BoxCollider>(); bc.size = new Vector3(w, yb - ya, new Vector2(d.x, d.z).magnitude + .1f); bc.sharedMaterial = railPhys;
                    }
                }
                // piers: every ~26 m, kept ≥ 8 m (across the rail) from the railway, ≥ 9 m from the abutments, round columns + cap
                double lastX = X0;
                for (double cx = X0 + 26; cx < X1 - 8; cx += 26)
                {
                    double best = double.NaN;
                    foreach (double sh in new[] { 0, -4, 4, -8, 8, -12, 12 })
                    {
                        double x = cx + sh; if (x < lastX + 12 || x > X1 - 9 || x < X0 + 9) continue;
                        int i = I(x); double zo = side < 0 ? zNo[i] : zSo[i], zi = side < 0 ? zNi[i] : zSi[i];
                        bool clear = true;
                        for (double z = Math.Min(zo, zi) - 1; z <= Math.Max(zo, zi) + 1 && clear; z += 1) { Near(x, z, out _, out double d, out _); if (d < 8) clear = false; }
                        if (clear) { best = x; break; }
                    }
                    if (double.IsNaN(best)) continue;
                    int q = I(best); double zo2 = side < 0 ? zNo[q] : zSo[q], zi2 = side < 0 ? zNi[q] : zSi[q], zc = (zo2 + zi2) / 2;
                    float yo2 = RoadY(best, zc);
                    var p = new Overpasses.Pier { c = W.U(best, 0, zc), a = Vector3.forward, la = (float)Math.Abs(zo2 - zi2) - .5f, lb = 1.2f,
                        y0 = (float)Tiles.Height(best, zc) - .3f, y1 = yo2 - DEPTH };
                    if (p.y1 - p.y0 < 1.5f) continue;
                    p.c.y = 0; Overpasses.PierGeo(g, p); piers++;
                    foreach (var (c, r, h) in Overpasses.Columns(p))
                    {
                        var cc = new GameObject("stup"); cc.isStatic = true; cc.transform.SetParent(colRoot.transform, false); cc.transform.localPosition = c + Vector3.up * h / 2;
                        var cap = cc.AddComponent<CapsuleCollider>(); cap.radius = r; cap.height = h + 2 * r; cap.direction = 1; cols++;
                    }
                    lastX = best;
                }
            }
            string dir = WorldBuilder.GEN + "/Roads"; var all = new[] { Overpasses.concrete, Overpasses.blue, Overpasses.bars, Overpasses.screen };
            void Emit(Overpasses.Geo geo, string name, Material[] mats, ShadowCastingMode sh)
            {
                var mesh = geo.Mesh(name); string path = $"{dir}/{name}.asset";
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path); AssetDatabase.CreateAsset(mesh, path);
                var o = new GameObject(name); o.isStatic = true; o.transform.SetParent(root.transform, false);
                o.AddComponent<MeshFilter>().sharedMesh = mesh; var mr = o.AddComponent<MeshRenderer>();
                mr.sharedMaterials = geo.Used.Select(i => mats[i]).ToArray(); mr.shadowCastingMode = sh;
            }
            Emit(g, "most-pruga", all, ShadowCastingMode.On);
            Emit(st, "most-pruga-ograda", new[] { steel, steel, steel, steel }, ShadowCastingMode.On);
            string rail = Railway(root.transform, dir);
            return $"[most] Kambelovac overpass: 2 decks x {X0}…{X1}, {piers} piers ({cols} columns); {rail}";
        }

        // ------------------------------------------------------------------ the railway: ballast, sleepers, two rails
        static string Railway(Transform root, string dir)
        {
            var g = new Overpasses.Geo(); const int BAL = 0, SLP = 1, RAIL = 2;
            var pts = new List<(Vector3 p, Vector3 t, Vector3 side)>();
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] < RAIL_S0 || rs[i] > RAIL_S1) continue;
                int a = Math.Max(0, i - 1), b = Math.Min(rs.Length - 1, i + 1);
                var t = W.U(rx[b], 0, rz[b]) - W.U(rx[a], 0, rz[a]); t.y = 0; t.Normalize();
                pts.Add((W.U(rx[i], top[i], rz[i]), t, Vector3.Cross(Vector3.up, t).normalized));
            }
            float yb(Vector3 p) { var q = W.G(p); return (float)Tiles.Height(q.x, q.y); }
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var (p0, t0, s0) = pts[i]; var (p1, t1, s1) = pts[i + 1];
                // ballast: crown ±1.6 m at the sleeper bottom, shoulders down to ±2.7 m at the formation, skirts to the ground
                float c = -.17f, f = -(float)BALLAST - .05f;
                Vector3 L0 = p0 + s0 * 1.6f + Vector3.up * c, L1 = p1 + s1 * 1.6f + Vector3.up * c, R0 = p0 - s0 * 1.6f + Vector3.up * c, R1 = p1 - s1 * 1.6f + Vector3.up * c;
                Vector3 LL0 = p0 + s0 * 2.7f + Vector3.up * f, LL1 = p1 + s1 * 2.7f + Vector3.up * f, RR0 = p0 - s0 * 2.7f + Vector3.up * f, RR1 = p1 - s1 * 2.7f + Vector3.up * f;
                g.Quad(BAL, L0, L1, R1, R0, Vector3.up);
                g.Quad(BAL, LL0, LL1, L1, L0, s0 + Vector3.up); g.Quad(BAL, R0, R1, RR1, RR0, -s0 + Vector3.up);
                Vector3 Dn(Vector3 p) { float y = Mathf.Min(p.y - .05f, yb(p) - .3f); return new Vector3(p.x, y, p.z); }
                g.Quad(BAL, Dn(LL0), Dn(LL1), LL1, LL0, s0); g.Quad(BAL, RR0, RR1, Dn(RR1), Dn(RR0), -s0);
                // rails (UIC 49-ish: head 7 cm, 15 cm tall incl. a foot), gauge 1435 mm
                foreach (float off in new[] { .7535f, -.7535f })
                {
                    Vector3 a = p0 + s0 * off + Vector3.up * -.08f, b = p1 + s1 * off + Vector3.up * -.08f;
                    g.Beam(RAIL, a + Vector3.up * .065f, b + Vector3.up * .065f, .07f, .04f);
                    g.Beam(RAIL, a, b, .018f, .1f);
                    g.Beam(RAIL, a - Vector3.up * .06f, b - Vector3.up * .06f, .14f, .015f);
                }
            }
            // sleepers every 0.6 m (concrete, 2.6 × 0.25 × 0.2)
            int nSl = 0;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var (p0, t0, s0) = pts[i]; var (p1, _, _) = pts[i + 1]; float L = Vector3.Distance(p0, p1);
                for (float u = (i * 2f) % .6f; u < L; u += .6f) { var p = Vector3.Lerp(p0, p1, u / L); g.Box(SLP, p + Vector3.up * -.235f, s0, 1.3f, .1f, .125f); nSl++; }
            }
            var mesh = g.Mesh("pruga-kambelovac"); string path = $"{dir}/pruga-kambelovac.asset";
            if (File.Exists(path)) AssetDatabase.DeleteAsset(path); AssetDatabase.CreateAsset(mesh, path);
            var ballast = WorldBuilder.Lit("PrugaTucanik", new Color(.78f, .76f, .72f), .05f, 0, "PolyHaven/gravel_ground_01_diff.jpg", "PolyHaven/gravel_ground_01_nor.jpg", 1);
            ballast.SetTextureScale("_BaseMap", new Vector2(.5f, .5f)); EditorUtility.SetDirty(ballast);
            var sleeper = WorldBuilder.Lit("PrugaPragovi", new Color(.42f, .41f, .39f), .08f);
            var steel = WorldBuilder.Lit("PrugaTracnice", new Color(.36f, .32f, .29f), .55f, .8f);
            var mats = new[] { ballast, sleeper, steel };
            var o = new GameObject("pruga"); o.isStatic = true; o.transform.SetParent(root, false);
            o.AddComponent<MeshFilter>().sharedMesh = mesh; var mr = o.AddComponent<MeshRenderer>();
            mr.sharedMaterials = g.Used.Select(i => mats[i]).ToArray(); mr.shadowCastingMode = ShadowCastingMode.On;
            var mc = o.AddComponent<MeshCollider>(); mc.sharedMesh = mesh;
            float len = 0; for (int i = 0; i + 1 < pts.Count; i++) len += Vector3.Distance(pts[i].p, pts[i + 1].p);
            return $"railway {len:F0} m, {nSl} sleepers";
        }

        // ------------------------------------------------------------------ terrain / trees in place
        /// trees.bytes: none on the railway (≤ 5 m) or under / in the decks; the rest in the zone onto the lowered ground
        public static string Trees()
        {
            string path = WorldBuilder.GEN + "/trees.bytes"; if (!On || !File.Exists(path) || !Load()) return "[most] trees: off";
            var b = File.ReadAllBytes(path); var outB = new List<byte>(b.Length); int drop = 0, moved = 0;
            for (int o = 0; o + 24 <= b.Length; o += 24)
            {
                var u = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
                var q = W.G(u); double x = q.x, z = q.y;
                if (x > BX0 && x < BX1 && z > BZ0 && z < BZ1)
                {
                    Near(x, z, out double s, out double d, out _);
                    if ((d < 5 && s >= RAIL_S0 - 5 && s <= RAIL_S1 + 5) || OnSpan(x, z, 1)) { drop++; continue; }
                    float y = (float)Tiles.Height(x, z);
                    if (y < u.y - .05f) { var nb = BitConverter.GetBytes(y); for (int k = 0; k < 4; k++) b[o + 4 + k] = nb[k]; moved++; }
                }
                for (int k = 0; k < 24; k++) outB.Add(b[o + k]);
            }
            File.WriteAllBytes(path, outB.ToArray()); AssetDatabase.ImportAsset(path);
            return $"[most] trees: dropped {drop} (railway / deck), lowered {moved}";
        }

        /// the existing terrain tiles patched in place (Build terrain does the same through the hooks): heights through Ground(),
        /// no holes where the ground was lowered
        public static string PatchTerrain()
        {
            if (!On || !Load()) return "[most] terrain: off";
            int cells = 0, holes = 0;
            foreach (var t in Terrain.activeTerrains)
            {
                var td = t.terrainData; var o = t.transform.position; var sz = td.size; int res = td.heightmapResolution;
                double gx0 = o.x + W.OX, gz1 = -o.z + W.OZ;   // terrain origin = game (x min, z max)
                if (gx0 > BX1 || gx0 + sz.x < BX0 || gz1 < BZ0 || gz1 - sz.z > BZ1) continue;
                var H = td.GetHeights(0, 0, res, res); double step = sz.x / (res - 1); bool any = false;
                for (int r = 0; r < res; r++)
                    for (int c = 0; c < res; c++)
                    {
                        double gx = gx0 + c * step, gz = gz1 - r * step;
                        if (gx < BX0 || gx > BX1 || gz < BZ0 || gz > BZ1) continue;
                        double h = o.y + H[r, c] * sz.y, nh = Ground(gx, gz, h);
                        if (nh < h - 1e-3) { H[r, c] = Mathf.Clamp01((float)((nh - o.y) / sz.y)); cells++; any = true; }
                    }
                if (!any) continue;
                td.SetHeights(0, 0, H);
                int hr = td.holesResolution; var hl = td.GetHoles(0, 0, hr, hr); double hs = sz.x / hr;
                for (int r = 0; r < hr; r++)
                    for (int c = 0; c < hr; c++)
                    {
                        double gx = gx0 + (c + .5) * hs, gz = gz1 - (r + .5) * hs;
                        if (!hl[r, c] && Lowered(gx, gz)) { hl[r, c] = true; holes++; }
                    }
                td.SetHoles(0, 0, hl); EditorUtility.SetDirty(td);
            }
            AssetDatabase.SaveAssets();
            return $"[most] terrain: {cells} height cells lowered, {holes} holes filled";
        }

        [MenuItem("Magistrala/Most Kambelovac: teren + stabla")]
        public static void Menu()
        {
            Reset(); Debug.Log(PatchTerrain()); Debug.Log(Trees());
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
        }
    }
}
#endif
