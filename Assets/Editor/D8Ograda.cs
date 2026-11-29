// D8 razdjelna ograda — the D8's median guardrails Štafilić → Sućurac (28. 11.; ograde2: the whole D8, Marko after driving main:
// "skršila se zaštitna ograda cijelom dužinom Štafilić–Sućurac, ispravi, dodaj sve ograde do kraja").
//   ograda   wherever the raised median exists (MedianKerbs: its runs end exactly where the road opens — junctions, U-turn gaps,
//            left-turn bays) a DOUBLE guardrail: one galvanised W-beam along each median edge, just behind the kerb, facing its
//            carriageway, back to back with the oleanders between them. Beam top 0.75 m over the road surface beside it (the final
//            surface: MedianKerbs' raycasts on the road colliders after GlbRibs), posts every 2 m, the line = the median kerb's own
//            edge (MedianKerbs.Runs, smoothed) offset inwards. Ends: 1 m back from the median nose, the last 4 m a buried terminal
//            (the beam ramps down into the ground and bends in toward the median centre). A pillar / pier in the way splits the rail
//            (terminals both sides). Colliders: one box per ≤ 6 m per beam, 1.4 m tall like the section rails (Rail physics material).
//            Old cause of the "broken" rail (Kambelovac → Lukšić, 28. 11.): the beam line was the 0.5 m median raster (MedianLine)
//            and its height a raycast that landed now on the kerb top, now on the soil, now on the asphalt — the beam zig-zagged
//            up / down / sideways every metre. The GLB tiles' single median rail (d22 … d15 `guardrail` inside the median and its
//            `rails` colliders, also continued by RailSeams) is dropped along the whole D8 so the two do not stand side by side;
//            the outer (edge) rails stay as the package has them.
//   bez živice  no median oleanders / hedge plants from the Lukšić junction to the Kambelovac overpass (Marko's photo: only the
//            double rail there) except ONE oleander bush where the median opens into the westbound left-turn bay (Bush).
//   oleandri  elsewhere the median oleanders (OleanderRows) are centred between the two beams (Centre).
// Off: D8Ograda.On = false.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.EditorTools
{
    public static class D8Ograda
    {
        public static bool On = true;
        public const string NAME = "D8Ograda";
        /// the hedge-free stretch Lukšić junction → Kambelovac overpass (game x)
        public const double X1 = -4390, HX0 = -6045;
        public const double BUSH_X = -5898;
        /// beam top over the road, beam height, the beam line behind the median edge, post spacing, terminal length, nose set-back
        public const float TOP = .75f, BEAM = .31f, INSET = .3f, POST = 2f, TERM = 4f, BACK = 1f, MINLEN = 14f;
        static List<(double x, double zc, double half)> cols;
        static Dictionary<int, (double x, double zc, double half)> byX;

        static void Cols(List<ModelJ> models)
        {
            if (cols != null) return;
            cols = MedianHedge.MedianLine(models, 1.0).OrderBy(c => c.x).ToList();
            byX = new Dictionary<int, (double, double, double)>();
            foreach (var c in cols) byX[(int)Math.Floor(c.x)] = c;
        }
        public static void Reset() { cols = null; byX = null; }
        static bool Col(double x, out (double x, double zc, double half) c)
        {
            int k = (int)Math.Floor(x);
            for (int d = 0; d <= 2; d++) { if (byX.TryGetValue(k - d, out c) || byX.TryGetValue(k + d, out c)) return true; }
            c = default; return false;
        }
        /// (x, z) inside the D8 median (± pad), anywhere along the D8
        public static bool InMedian(List<ModelJ> models, double x, double z, double pad)
        {
            if (!On) return false;
            Cols(models);
            return Col(x, out var c) && Math.Abs(z - c.zc) < c.half + pad;
        }
        /// the median's centre line at x near (x, z) — the oleanders stand there, between the two beams
        public static bool Centre(double x, double z, out double zc)
        {
            zc = z; if (!On) return false;
            Cols(WorldData.Models());
            if (!Col(x, out var c) || Math.Abs(z - c.zc) > c.half + 1) return false;
            zc = c.zc; return true;
        }
        /// the bush at the start of the left-turn bay (game x, z)
        public static Vector2 Bush(List<ModelJ> models)
        {
            Cols(models); return Col(BUSH_X, out var c) ? new Vector2((float)c.x, (float)c.zc) : new Vector2(float.NaN, float.NaN);
        }
        /// no median hedge / oleander here (Lukšić → Kambelovac; the bush itself excepted)
        public static bool NoHedge(double x, double z)
        {
            if (PrugaMost.OnSpan(x, z, 2)) return true;   // the open gap between the overpass decks (PrugaMost.cs)
            if (!On || x < HX0 || x > X1) return false;
            var models = WorldData.Models();
            if (!InMedian(models, x, z, .9)) return false;
            var b = Bush(models); return !(Math.Abs(b.x - x) < .8 && Math.Abs(b.y - z) < .8);
        }
        /// a GLB guardrail triangle (model-local P, see WorldBuilder) inside the D8 median
        public static bool DropGlb(List<ModelJ> models, ModelJ m, Vector3 a, Vector3 b, Vector3 c)
        {
            if (!On) return false;
            var p = (a + b + c) / 3; double x = m.x + p.x, z = m.z - p.z;
            return InMedian(models, x, z, .45);
        }
        /// the section rails (colliders, RailSeams) inside the D8 median taken out: a rail running partly in it keeps its pieces outside
        public static int FilterRails(List<ModelJ> models)
        {
            if (!On) return 0; int n = 0;
            foreach (var m in models)
            {
                var keep = new List<List<double[]>>();
                foreach (var r in m.rails)
                {
                    var cur = new List<double[]>(); bool cut = false;
                    foreach (var q in r)
                    {
                        if (InMedian(models, q[0], q[1], .45)) { cut = true; if (cur.Count >= 2) keep.Add(cur); cur = new List<double[]>(); }
                        else cur.Add(q);
                    }
                    if (cur.Count >= 2) keep.Add(cur);
                    if (cut) n++;
                }
                m.rails.Clear(); m.rails.AddRange(keep);
            }
            return n;
        }

        static float[] Smooth(float[] a, int w)
        {
            var m = (float[])a.Clone();
            for (int i = 1; i + 1 < a.Length; i++) { var t = new[] { a[i - 1], a[i], a[i + 1] }; Array.Sort(t); m[i] = t[1]; }
            var r = new float[a.Length];
            for (int i = 0; i < a.Length; i++) { float s = 0; int k = 0; for (int d = -w; d <= w; d++) if (i + d >= 0 && i + d < a.Length) { s += m[i + d]; k++; } r[i] = s / k; }
            return r;
        }

        public const string RUBOVI = W.BD + "/tools/world/mapillary/rubovi-all.json";
        /// edge rail: the beam line behind the asphalt edge (or behind a sidewalk there), station window, min. data confidence
        const double EDGE_OFF = .45, WIN = 5, CONF = .5;

        /// Edge guardrails where the D8 really has them: rubovi-all.json (Mapillary + DGU orthophoto + OSM, 10 m stations per side of
        /// the D8, `iza` = what stands behind the edge) — stations with "zaštitna ograda" (guardrail) behind the edge get a W-beam
        /// 0.45 m behind the model asphalt's edge (behind the sidewalk where the game has one), facing the road, unless a guardrail of
        /// the road models / RailSeams already stands within 1.5 m. Dropped where the road opens (the asphalt edge jumps or goes on:
        /// junction mouths, side roads), on a street / footway / driveway / forecourt (petrol stations), car park, near a building.
        static string EdgeRails(List<ModelJ> models, Action<List<Vector3>, List<Vector3>, List<float>> beam, Action<List<Vector3>, List<Vector3>, List<float>> railing, int kind)
        {
            if (!System.IO.File.Exists(RUBOVI)) return "no rubovi-all.json";
            var root = MiniJson.O(MiniJson.Parse(System.IO.File.ReadAllText(RUBOVI)));
            int stations = 0, have = 0, mouth = 0, noEdge = 0, median = 0, street = 0, building = 0, noRoad = 0, pts = 0, beamsN = 0;
            bool Asph(double x, double z) => LaneProfile.OnAsphalt(models, x, z);
            bool Walk(double x, double z) { if (D8Plocnik.Covered(x, z)) return true; foreach (var m in models) if (Math.Abs(x - m.x) < m.half + 2 && Math.Abs(z - m.z) < m.half + 2 && (LaneProfile.Hit(m, "sidewalk", x, z) || LaneProfile.Hit(m, "island", x, z))) return true; return false; }
            float RoadY(double x, double z)
            {
                var u = W.U(x, 0, z); float best = float.NaN; double h = Tiles.Height(x, z);
                foreach (var hit in Physics.RaycastAll(new Vector3(u.x, (float)h + 30, u.z), Vector3.down, 60, ~0, QueryTriggerInteraction.Ignore))
                    if (hit.collider is MeshCollider && hit.collider.name.StartsWith("dionica") || hit.collider is MeshCollider && hit.collider.name.StartsWith("krizanje"))
                        if (hit.normal.y > .85f && (float.IsNaN(best) || Math.Abs(hit.point.y - h) < Math.Abs(best - h))) best = hit.point.y;
                return best;
            }
            float SoilY(Vector3 u, float road)
            {
                float best = float.NaN;
                foreach (var hit in Physics.RaycastAll(new Vector3(u.x, road + 3, u.z), Vector3.down, 8, ~0, QueryTriggerInteraction.Ignore))
                    if (!(hit.collider is BoxCollider) && !(hit.collider is CapsuleCollider) && (float.IsNaN(best) || hit.point.y > best)) best = hit.point.y;
                return float.IsNaN(best) ? road : Mathf.Clamp(best, road - 1.2f, road + .3f);
            }
            bool HasRail(Vector3 u)
            {
                foreach (var c in Physics.OverlapSphere(u + Vector3.up * .5f, 1.5f, ~0, QueryTriggerInteraction.Ignore))
                    if (c is BoxCollider && c.name == "r") return true;
                return false;
            }
            foreach (var so in MiniJson.L(root["segmenti"]))
            {
                var sg = MiniJson.O(so); if ((string)sg["cesta"] != "d8") continue;
                var os = MiniJson.L(sg["os_xz"]).Select(q => { var l = MiniJson.L(q); return new[] { MiniJson.D(l[0]), MiniJson.D(l[1]) }; }).ToList();
                var xz0 = MiniJson.L(MiniJson.L(sg["xz"])[0]); if (os.Count < 2) continue;
                double s0 = MiniJson.D(sg["s0"]);
                // the data's edge offset from the axis (its sidewalk axis xz minus half the sidewalk width when there is one)
                var xzs = MiniJson.L(sg["xz"]).Select(q => { var l = MiniJson.L(q); return new[] { MiniJson.D(l[0]), MiniJson.D(l[1]) }; }).ToList();
                double sw = MiniJson.G(sg, "sirina_m") is object swo ? MiniJson.D(swo) : 0; if (double.IsNaN(sw)) sw = 0;
                var offs = os.Select((q, i) => { var x2 = xzs[Math.Min(i, xzs.Count - 1)]; return Math.Sqrt(Math.Pow(x2[0] - q[0], 2) + Math.Pow(x2[1] - q[1], 2)) - sw / 2; }).ToList();
                // which side: the sidewalk axis (xz) to the right / left of the road axis
                double tx0 = os[1][0] - os[0][0], tz0 = os[1][1] - os[0][1];
                int side = Math.Sign(tx0 * (MiniJson.D(xz0[1]) - os[0][1]) - tz0 * (MiniJson.D(xz0[0]) - os[0][0])); if (side == 0) continue;
                var win = new List<(double a, double b)>();
                foreach (var po in MiniJson.L(sg["postaje"]))
                {
                    var p = MiniJson.L(po); if (MiniJson.D(p[5]) < CONF) continue;
                    // kind 0: a guardrail behind the edge; kind 1: a railing ("ograda") behind the sidewalk (stations with a sidewalk)
                    if (kind == 0 ? p[4] as string != "zaštitna ograda" : p[4] as string != "ograda" || p[1] as string != "da") continue;
                    double st = MiniJson.D(p[0]) - s0; stations++;
                    if (win.Count > 0 && st - WIN <= win[win.Count - 1].b + 1) win[win.Count - 1] = (win[win.Count - 1].a, st + WIN); else win.Add((st - WIN, st + WIN));
                }
                if (win.Count == 0) continue;
                double Ltot = 0; var acc = new List<double> { 0 }; for (int i = 1; i < os.Count; i++) { Ltot += Math.Sqrt(Math.Pow(os[i][0] - os[i - 1][0], 2) + Math.Pow(os[i][1] - os[i - 1][1], 2)); acc.Add(Ltot); }
                foreach (var (a, b) in win)
                {
                    var P = new List<Vector3>(); var O = new List<Vector3>(); var G = new List<float>(); var off = new List<double>(); double lastOff = double.NaN, lastS = double.NaN;
                    void Close()
                    {
                        if (P.Count >= 2)
                        {
                            // smooth the line sideways (the asphalt edge steps on the GLB triangles)
                            var oo = Smooth(off.Select(q => (float)q).ToArray(), 2); var yy = Smooth(P.Select(q => q.y).ToArray(), 2);
                            for (int i = 0; i < P.Count; i++) { var d = O[i] * (float)(off[i] - oo[i]); P[i] = new Vector3(P[i].x + d.x, yy[i], P[i].z + d.z); }
                            (kind == 0 ? beam : railing)(P, O, G); beamsN++;
                        }
                        P = new List<Vector3>(); O = new List<Vector3>(); G = new List<float>(); off = new List<double>(); lastOff = double.NaN;
                    }
                    for (double sa = Math.Max(0, a); sa <= Math.Min(Ltot, b); sa += 2)
                    {
                        int k = acc.FindIndex(q => q >= sa); if (k <= 0) k = 1;
                        double f = (sa - acc[k - 1]) / Math.Max(1e-6, acc[k] - acc[k - 1]);
                        double ax = os[k - 1][0] + (os[k][0] - os[k - 1][0]) * f, az = os[k - 1][1] + (os[k][1] - os[k - 1][1]) * f;
                        double tx = os[k][0] - os[k - 1][0], tz = os[k][1] - os[k - 1][1], tl = Math.Sqrt(tx * tx + tz * tz); tx /= tl; tz /= tl;
                        double nx = -tz * side, nz = tx * side;   // outward (toward this side's edge)
                        double offData = offs[Math.Min(offs.Count - 1, Math.Max(0, k - 1))];
                        // the outer asphalt edge: of the asphalt → off transitions along the normal (the graph axis may be one carriageway's
                        // or the road's, the median is a gap with asphalt again behind it) the one nearest the data's edge offset, with
                        // ≥ 2.5 m of no asphalt behind it
                        var on = new bool[121]; for (int q = 0; q < on.Length; q++) on[q] = Asph(ax + nx * (q * .2 - 2), az + nz * (q * .2 - 2));
                        double tE = double.NaN, bestD = 4.5;
                        for (int q = 1; q < on.Length; q++)
                        {
                            if (!on[q - 1] || on[q]) continue;
                            bool clear = true; for (int r = q; r < Math.Min(on.Length, q + 13); r++) if (on[r]) { clear = false; break; }
                            double tq = q * .2 - 2; if (!clear || q + 13 > on.Length) continue;
                            if (Math.Abs(tq - offData) < bestD) { bestD = Math.Abs(tq - offData); tE = tq; }
                        }
                        if (double.IsNaN(tE)) { noEdge++; Close(); continue; }
                        double lo2 = tE - .2, hi2 = tE; for (int it = 0; it < 6; it++) { double m = (lo2 + hi2) / 2; if (Asph(ax + nx * m, az + nz * m)) lo2 = m; else hi2 = m; }
                        double e = (lo2 + hi2) / 2, e2 = e;
                        while (e2 < e + 4 && Walk(ax + nx * (e2 + .1), az + nz * (e2 + .1))) e2 += .2;
                        // the railing: on the sidewalk's outer edge (0.15 m in), or 0.6 m off the asphalt where the game has no sidewalk
                        double o = kind == 0 ? e2 + EDGE_OFF : e2 > e + .3 ? e2 - .15 : e + .6, rx = ax + nx * o, rz = az + nz * o;
                        // the road opens / widens here (a mouth, a bay): the edge jumps
                        if (!double.IsNaN(lastOff) && (Math.Abs(o - lastOff) > 1.0 || sa - lastS > 2.5)) Close();
                        if (InMedian(models, rx, rz, .3)) { median++; Close(); continue; }
                        if (PrugaMost.OnSpan(rx, rz, 1)) { median++; Close(); continue; }   // the overpass has its own (PrugaMost.cs)
                        if (D8Zid.Zone(rx, rz)) { median++; Close(); continue; }   // the Gomilica wall has its own on top (D8Zid.cs)
                        if (Asph(rx, rz) || Asph(rx + nx * .8, rz + nz * .8)) { mouth++; Close(); continue; }
                        if (StreetsBuilder.Covered(rx, rz, .5) || GroundCover.Hard(rx, rz, .3)) { street++; Close(); continue; }
                        if (kind == 0 && VegetationMask.NearBuilding(rx, rz)) { building++; Close(); continue; }
                        float ry = RoadY(ax + nx * (e - .4), az + nz * (e - .4)); if (float.IsNaN(ry)) { noRoad++; Close(); continue; }
                        var u = W.U(rx, ry, rz);
                        if (kind == 0 && HasRail(u)) { have++; Close(); continue; }
                        var ou = (W.U(rx - nx, 0, rz - nz) - W.U(rx, 0, rz)).normalized;   // toward the road
                        P.Add(u); O.Add(ou); G.Add(SoilY(u, ry)); off.Add(o); lastOff = o; lastS = sa; pts++;
                    }
                    Close();
                }
            }
            return $"{stations} {(kind == 0 ? "guardrail" : "railing")} stations in rubovi-all.json, {beamsN} pieces, {pts} rail points; skipped: rail already there {have}, no outer asphalt edge near the data's {noEdge}, in the median {median}, road opens / asphalt behind {mouth}, street / driveway / forecourt / car park {street}, building {building}, no road height {noRoad}";
        }

        /// the built beams (game frame, for the check): per beam its points (x, z, road y, beam top y)
        public static readonly List<List<(double x, double z, float road, float top)>> Beams = new List<List<(double, double, float, float)>>();
        public static string Report = "";

        public static string Build(List<ModelJ> models, Transform roads, Material steel, PhysicsMaterial railPhys)
        {
            var old = roads.Find(NAME); if (old) UnityEngine.Object.DestroyImmediate(old.gameObject);
            Beams.Clear();
            if (!On) return "[d8ograda] off";
            Reset(); Cols(models);
            var root = new GameObject(NAME); root.isStatic = true; root.transform.SetParent(roads, false);
            string dir = WorldBuilder.GEN + "/Roads/D8Ograda"; if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(WorldBuilder.GEN + "/Roads", "D8Ograda");
            foreach (var f in AssetDatabase.FindAssets("t:Mesh", new[] { dir })) AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(f));
            Physics.SyncTransforms();
            // a pier / pillar / pole the beam would pass through (the road surfaces, the median itself and rail boxes are no obstacle)
            bool Blocked(Vector3 p)
            {
                foreach (var c in Physics.OverlapCapsule(p + Vector3.up * .25f, p + Vector3.up * .8f, .14f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (c is MeshCollider mc && !mc.convex) continue;             // road / median / terrain surfaces
                    if (c is TerrainCollider) continue;
                    if (c is BoxCollider && (c.name == "r" || c.name == "o")) continue;
                    return true;
                }
                return false;
            }
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            var meshes = new List<(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t, Material mat)>();
            Material curMat = steel; float minLen = MINLEN;
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 o)
            {
                var nn = Vector3.Cross(b - a, c - a); if (nn.sqrMagnitude < 1e-12f) nn = Vector3.Cross(c - a, d - a); if (nn.sqrMagnitude < 1e-12f) return; nn.Normalize();
                if (Vector3.Dot(nn, o) < 0) { (b, d) = (d, b); nn = -nn; }
                int i = v.Count; v.Add(a); v.Add(b); v.Add(c); v.Add(d); for (int k = 0; k < 4; k++) n.Add(nn);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(1, 0));
                t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
            void Box(Vector3 c, Vector3 f, Vector3 s)   // centre, forward (along), size (across, height, along)
            {
                var r = Vector3.Cross(Vector3.up, f).normalized; Vector3 X = r * s.x / 2, Y = Vector3.up * s.y / 2, Z = f * s.z / 2;
                Vector3 P(int i, int j, int k) => c + X * (i * 2 - 1) + Y * (j * 2 - 1) + Z * (k * 2 - 1);
                Quad(P(0, 1, 0), P(1, 1, 0), P(1, 1, 1), P(0, 1, 1), Vector3.up);
                Quad(P(0, 0, 0), P(0, 1, 0), P(0, 1, 1), P(0, 0, 1), -r); Quad(P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1), r);
                Quad(P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0), -f); Quad(P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1), f);
            }
            void Flush() { if (v.Count == 0) return; meshes.Add((new List<Vector3>(v), new List<Vector3>(n), new List<Vector2>(uv), new List<int>(t), curMat)); v.Clear(); n.Clear(); uv.Clear(); t.Clear(); }
            double metres = 0; int posts = 0, boxes = 0, beams = 0, splits = 0, shortRuns = 0;
            var colRoot = new GameObject("kolizija"); colRoot.isStatic = true; colRoot.transform.SetParent(root.transform, false);

            // one beam: points along it (unity, y = the road surface beside it), outward unit vectors (toward its carriageway), soil y
            void Beam(List<Vector3> P, List<Vector3> O, List<float> G)
            {
                int N = P.Count; if (N < 2) return;
                var s = new float[N]; for (int i = 1; i < N; i++) { var d = P[i] - P[i - 1]; d.y = 0; s[i] = s[i - 1] + d.magnitude; }
                float L = s[N - 1]; if (L < minLen) { shortRuns++; return; }
                beams++; metres += L;
                // terminal shape: 0 in the middle, 1 at the very end (smoothstep over TERM)
                // an end at the Kambelovac overpass runs on into its ledge guardrail (PrugaMost.cs): no terminal there
                var gA = W.G(P[0]); var gB = W.G(P[N - 1]);
                bool openA = PrugaMost.OnSpan(gA.x, gA.y, 4) && !PrugaMost.OnSpan(gA.x, gA.y), openB = PrugaMost.OnSpan(gB.x, gB.y, 4) && !PrugaMost.OnSpan(gB.x, gB.y);
                float Tm(int i) { float e = Mathf.Min(openA ? 1e6f : s[i], openB ? 1e6f : L - s[i]); float f = Mathf.Clamp01(1 - e / TERM); return f * f * (3 - 2 * f); }
                var line = new List<(double, double, float, float)>();
                var A = new Vector3[N]; var Tp = new float[N];
                for (int i = 0; i < N; i++)
                {
                    float k = Tm(i);
                    // the terminal sinks to the soil and turns in by 0.35 m (away from the traffic)
                    A[i] = P[i] - O[i] * (.35f * k);
                    Tp[i] = Mathf.Lerp(TOP, .12f, k);
                    var gp = W.G(P[i]); line.Add((gp.x, gp.y, P[i].y, P[i].y + Tp[i]));
                }
                Beams.Add(line);
                if (v.Count > 6000) Flush();   // (meshes of ~150–250 m: culling)
                for (int i = 0; i + 1 < N; i++)
                {
                    var a = A[i]; var b = A[i + 1]; var o = (O[i] + O[i + 1]).normalized;
                    float hh = BEAM / 2;
                    Vector3 A0 = a + Vector3.up * (Tp[i] - hh), B0 = b + Vector3.up * (Tp[i + 1] - hh);
                    // W-beam: two folds facing the carriageway (0.31 m tall)
                    Quad(A0 + Vector3.up * hh, A0 + o * .05f + Vector3.up * hh * .35f, B0 + o * .05f + Vector3.up * hh * .35f, B0 + Vector3.up * hh, o + Vector3.up * .5f);
                    Quad(A0 + o * .05f + Vector3.up * hh * .35f, A0 + o * .02f, B0 + o * .02f, B0 + o * .05f + Vector3.up * hh * .35f, o - Vector3.up * .3f);
                    Quad(A0 + o * .02f, A0 + o * .05f - Vector3.up * hh * .35f, B0 + o * .05f - Vector3.up * hh * .35f, B0 + o * .02f, o + Vector3.up * .3f);
                    Quad(A0 + o * .05f - Vector3.up * hh * .35f, A0 - Vector3.up * hh, B0 - Vector3.up * hh, B0 + o * .05f - Vector3.up * hh * .35f, o - Vector3.up * .5f);
                    Quad(A0 + Vector3.up * hh, A0 - Vector3.up * hh, B0 - Vector3.up * hh, B0 + Vector3.up * hh, -o);   // back
                    if (i == 0 || i + 2 == N)   // end plate (closed beam end)
                    {
                        var e = i == 0 ? A0 : B0; var f = b - a; f.y = 0; f.Normalize(); if (i == 0) f = -f;
                        Quad(e + Vector3.up * hh, e + o * .05f, e - Vector3.up * hh, e - o * .01f, f);
                    }
                    if (v.Count > 40000) Flush();
                }
                // posts every POST m where the beam is at full height: 0.1 × 0.1 from 0.3 m under the median soil to just under the beam
                // top, behind the beam, with its spacer block
                for (float sp = openA ? 1 : TERM; sp <= L - (openB ? 1 : TERM) + .01f; sp += POST)
                {
                    int i = Array.FindIndex(s, q => q >= sp); if (i < 0) break; if (i > 0 && s[i] - sp > sp - s[i - 1]) i--;
                    var f = i + 1 < N ? P[i + 1] - P[i] : P[i] - P[i - 1]; f.y = 0; f.Normalize();
                    var o = O[i]; float top = Tp[i], g = G[i] - P[i].y;
                    float y0 = g - .3f, y1 = top - .03f;
                    Box(A[i] - o * .17f + Vector3.up * ((y0 + y1) / 2), f, new Vector3(.1f, y1 - y0, .1f)); posts++;
                    Box(A[i] - o * .07f + Vector3.up * (top - BEAM / 2), f, new Vector3(.12f, .16f, .08f));
                }
                // colliders: a box per ≤ 6 m, from the road up to 1.4 m, on the beam line (not over the last metre of the terminal)
                int i0 = Array.FindIndex(s, q => q >= 1f), i1 = Array.FindLastIndex(s, q => q <= L - 1f);
                for (int i = Math.Max(0, i0); i < i1;)
                {
                    int j = i + 1; while (j < i1 && s[j] - s[i] < 6) j++;
                    var a = A[i]; var b = A[j]; var f = b - a; f.y = 0; float Lb = f.magnitude; if (Lb < .3f) { i = j; continue; }
                    var go = new GameObject("o"); go.isStatic = true; go.transform.SetParent(colRoot.transform, false);
                    // (1.4 m over the road as the section rails: a WheelCollider's ray must not find the box top and ride up on it)
                    float yb = Mathf.Min(a.y, b.y) - .05f, yt = Mathf.Max(a.y, b.y) + 1.4f;
                    var mid = (a + b) / 2 + (O[i] + O[j]).normalized * .04f; mid.y = (yb + yt) / 2;
                    go.transform.SetPositionAndRotation(mid, Quaternion.LookRotation(f / Lb, Vector3.up));
                    var bc = go.AddComponent<BoxCollider>(); bc.size = new Vector3(.22f, yt - yb, Lb + .05f); bc.sharedMaterial = railPhys; boxes++;
                    i = j;
                }
            }

            foreach (var run in MedianKerbs.Runs)
            {
                if (run.Count < 4) { shortRuns++; continue; }
                int N = run.Count;
                var lo = Smooth(run.Select(c => (float)c.lo).ToArray(), 1); var hi = Smooth(run.Select(c => (float)c.hi).ToArray(), 1);
                var yl = Smooth(run.Select(c => c.yl).ToArray(), 2); var yr = Smooth(run.Select(c => c.yr).ToArray(), 2);
                var s = new float[N]; for (int i = 1; i < N; i++) s[i] = s[i - 1] + (float)Math.Sqrt(Math.Pow(run[i].x - run[i - 1].x, 2) + Math.Pow((lo[i] + hi[i]) / 2 - (lo[i - 1] + hi[i - 1]) / 2, 2));
                foreach (int side in new[] { -1, 1 })   // -1: the lo (south) edge facing its carriageway, +1: the hi (north) edge
                {
                    var P = new List<Vector3>(); var O = new List<Vector3>(); var G = new List<float>();
                    void Close() { Beam(P, O, G); P = new List<Vector3>(); O = new List<Vector3>(); G = new List<float>(); }
                    for (int i = 0; i < N; i++)
                    {
                        if (s[i] < BACK || s[i] > s[N - 1] - BACK) continue;
                        double w = hi[i] - lo[i], inset = Math.Min(INSET, w / 2 - .15);
                        double z = side < 0 ? lo[i] + inset : hi[i] - inset; float y = side < 0 ? yl[i] : yr[i];
                        var u = W.U(run[i].x, y, z);
                        var o = (W.U(run[i].x, 0, z + side) - W.U(run[i].x, 0, z)).normalized;
                        if (Blocked(u) || PrugaMost.OnSpan(run[i].x, z, 1)) { splits++; Close(); continue; }
                        P.Add(u); O.Add(o); G.Add(y + .16f);   // (the median soil: MedianKerbs FILL + 3 cm over the road)
                    }
                    Close();
                }
            }
            int medBeams = beams; double medMetres = metres;
            // (edge pieces under MINLEN = one lone 10 m station of the data: noise, a fragment would read as a broken rail)
            string edge = EdgeRails(models, Beam, null, 0);
            Flush();
            // railings behind the sidewalk: the blue steel bar railing (Marko's reference: the D8 bridges, Sućurac / Gomilica), the
            // galvanised two-pipe railing at Kambelovac (x −4420 … −4050); 1.1 m over the sidewalk, posts every 2 m
            var blue = WorldBuilder.Lit("MostPlava", new Color(.09f, .29f, .66f), .5f, .35f);
            double railM = 0; int railN = 0;
            void Railing(List<Vector3> P, List<Vector3> O, List<float> G)
            {
                int N = P.Count; if (N < 3) return;
                var s = new float[N]; for (int i = 1; i < N; i++) { var d = P[i] - P[i - 1]; d.y = 0; s[i] = s[i - 1] + d.magnitude; }
                if (s[N - 1] < 10) return;
                var gp0 = W.G(P[N / 2]); bool pipe = gp0.x > -4420 && gp0.x < -4050;
                var mat = pipe ? steel : blue; if (curMat != mat) { Flush(); curMat = mat; }
                railN++; railM += s[N - 1];
                const float H = 1.1f;
                var B = new Vector3[N]; for (int i = 0; i < N; i++) B[i] = new Vector3(P[i].x, G[i], P[i].z);
                for (int i = 0; i + 1 < N; i++)
                {
                    var a = B[i]; var b = B[i + 1]; var f = b - a; float L = new Vector2(f.x, f.z).magnitude; if (L < .05f) continue; var fh = new Vector3(f.x, 0, f.z) / L;
                    var mid = (a + b) / 2;
                    foreach (float h in pipe ? new[] { H - .03f, .55f } : new[] { H - .03f, .12f })
                        Box(mid + Vector3.up * h, fh, new Vector3(.05f, .05f, L + .02f));
                    if (!pipe)   // vertical bars every 0.2 m
                        for (float q = .1f; q < L; q += .2f) { var c = Vector3.Lerp(a, b, q / L); Box(c + Vector3.up * ((.12f + H - .03f) / 2), fh, new Vector3(.02f, H - .15f, .02f)); }
                }
                for (int i = 0; i < N; i++)
                {
                    var f = i + 1 < N ? B[i + 1] - B[i] : B[i] - B[i - 1]; f.y = 0; f.Normalize();
                    Box(B[i] + Vector3.up * (H / 2 - .1f), f, new Vector3(.07f, H + .2f, .07f)); posts++;
                }
                for (int i = 0; i + 1 < N;)
                {
                    int j = i + 1; while (j < N - 1 && s[j] - s[i] < 6) j++;
                    var a = B[i]; var b = B[j]; var f = b - a; f.y = 0; float Lb = f.magnitude; if (Lb < .3f) { i = j; continue; }
                    var go = new GameObject("o"); go.isStatic = true; go.transform.SetParent(colRoot.transform, false);
                    var mid = (a + b) / 2; mid.y = Mathf.Min(a.y, b.y) + .7f;
                    go.transform.SetPositionAndRotation(mid, Quaternion.LookRotation(f / Lb, Vector3.up));
                    var bc = go.AddComponent<BoxCollider>(); bc.size = new Vector3(.12f, 1.4f + Mathf.Abs(a.y - b.y), Lb + .05f); bc.sharedMaterial = railPhys; boxes++;
                    i = j;
                }
                if (v.Count > 30000) Flush();
            }
            string rail = EdgeRails(models, null, Railing, 1);
            Flush(); curMat = steel;
            int idx = 0, tris = 0;
            foreach (var m in meshes)
            {
                var o = m.v[0]; o.y = 0;
                var mesh = new Mesh { name = $"d8ograda_{idx++}", indexFormat = m.v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(m.v.Select(p => p - o).ToList()); mesh.SetNormals(m.n); mesh.SetUVs(0, m.uv); mesh.SetTriangles(m.t, 0); mesh.RecalculateBounds();
                AssetDatabase.CreateAsset(mesh, $"{dir}/{mesh.name}.asset");
                var go = new GameObject(mesh.name); go.isStatic = true; go.transform.SetParent(root.transform, false); go.transform.position = o;
                go.AddComponent<MeshFilter>().sharedMesh = mesh; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = m.mat; mr.shadowCastingMode = ShadowCastingMode.On;
                tris += m.t.Count / 3;
            }
            Report = $"[d8ograda] median: {medBeams} beams on {MedianKerbs.Runs.Count} median runs, {medMetres:F0} m of beam (2 per median); edge: {beams - medBeams} beams, {metres - medMetres:F0} m ({edge}); railings behind the sidewalk: {railN}, {railM:F0} m ({rail}); {posts} posts, {boxes} collider boxes, {splits} beam points dropped at piers / poles, {shortRuns} runs / pieces too short (< {MINLEN} m), {tris} tris";
            return Report;
        }
    }
}
