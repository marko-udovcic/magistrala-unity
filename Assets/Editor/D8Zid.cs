// Potporni zid D8, Gomilica sjever (29. 11., Marko's photos gomilica-sjever-zid-plocnik / -kraj-zida): on the north side of the D8
// at Kaštel Gomilica (game x −3977…−3700) the road is cut into the slope: kerb → raised cream concrete sidewalk (~1.5–2 m) → a tall
// concrete retaining wall (cast panels, drain holes, ~2 m) → the W-beam guardrail ON TOP of the wall. At the wall's east end the wall
// steps down, the guardrail comes down to the sidewalk's outer edge and runs on east with a blue railing behind it (gravel plateau).
// The game had the GLB tiles' edge guardrail standing at the road edge on that footprint, so D8Plocnik (never a sidewalk through a
// rail) left ~0.45 km of the data's sidewalk out there.
//   Build roads   the GLB guardrail triangles and `rails` colliders on that north edge are dropped (DropGlb / FilterRails, before
//                 D8Plocnik lays out its sidewalk: it then builds the data's sidewalk there), D8Ograda adds no edge rail in the zone,
//                 Build() then stands the wall on the sidewalk's outer edge (D8Plocnik.Covered), the guardrail on top, the wall end.
// Kambelovac north (x −4814…−4651, −4545…−4421) checked against BalkanDriver tools/world/mapillary/rubovi-all.json (Mapillary +
// orthophoto + OSM stations): "rubnjak bez pločnika", grass bank / guardrail, no wall — not this pattern, left as it is.
// Off: D8Zid.On = false.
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
    public static class D8Zid
    {
        public static bool On = true;
        public const string NAME = "D8Zid";
        /// the wall (west end … east end) and the stretch whose GLB edge rails give way to the data's sidewalk (Mapillary 2024 at
        /// x −3644 / −3568 looking west: the access ramp up to the plateau at ~−3660, east of it sidewalk + grass bank, no rail)
        public const double ZX0 = -3977, ZX1 = -3700, DROP1 = -3524;
        const float H = 2.1f, T = .35f, STEP = 1.5f, RAIL_RUN = 26f, END = 12f;
        static double[] zA;   // per metre x (ZX0−10 … ZX1+40): the north edge of the D8 asphalt (game z), NaN if none
        const double AX0 = ZX0 - 10, AX1 = DROP1 + 10;

        static bool Load()
        {
            if (zA != null) return true;
            var models = WorldData.Models(); int n = (int)(AX1 - AX0) + 1; zA = new double[n];
            for (int i = 0; i < n; i++)
            {
                double x = AX0 + i; zA[i] = double.NaN; double run0 = double.NaN;
                // the first asphalt from the north that runs on ≥ 6 m (a D8 carriageway, not a mouth's sliver)
                for (double z = -5600; z <= -5150; z += .25)
                {
                    if (LaneProfile.OnAsphalt(models, x, z)) { if (double.IsNaN(run0)) run0 = z; if (z - run0 >= 6) { zA[i] = run0; break; } }
                    else run0 = double.NaN;
                }
            }
            return true;
        }
        static double Edge(double x) { int i = (int)Math.Round(x - AX0); return i < 0 || i >= zA.Length ? double.NaN : zA[i]; }

        /// the north edge band of the D8 in the wall zone (GLB guardrails there give way, no D8Ograda edge rail)
        public static bool Zone(double gx, double gz)
        {
            if (!On || gx < ZX0 - 2 || gx > DROP1 + 2) return false; Load();
            double e = Edge(gx); return !double.IsNaN(e) && gz < e + 1 && gz > e - 7;
        }
        public static bool DropGlb(ModelJ m, Vector3 a, Vector3 b, Vector3 c) { var p = (a + b + c) / 3; return Zone(m.x + p.x, m.z - p.z); }
        public static int FilterRails(List<ModelJ> models)
        {
            if (!On) return 0; int n = 0;
            foreach (var m in models)
            {
                var keep = new List<List<double[]>>(); bool cut = false;
                foreach (var r in m.rails)
                {
                    var cur = new List<double[]>();
                    foreach (var q in r) { if (Zone(q[0], q[1])) { cut = true; if (cur.Count >= 2) keep.Add(cur); cur = new List<double[]>(); } else cur.Add(q); }
                    if (cur.Count >= 2) keep.Add(cur);
                }
                if (cut) { n++; m.rails.Clear(); m.rails.AddRange(keep); }
            }
            return n;
        }

        static float Hit(double x, double z, string prefix)
        {
            var u = W.U(x, 0, z); float best = float.NaN;
            foreach (var h in Physics.RaycastAll(new Vector3(u.x, 200, u.z), Vector3.down, 400, ~0, QueryTriggerInteraction.Ignore))
                if (h.collider.name.StartsWith(prefix) && (float.IsNaN(best) || h.point.y > best)) best = h.point.y;
            return best;
        }

        public static string Build(List<ModelJ> models, Transform roads, Material steel, PhysicsMaterial railPhys)
        {
            var old = roads.Find(NAME); if (old) UnityEngine.Object.DestroyImmediate(old.gameObject);
            if (!On) return "[zid] off"; zA = null; Load();
            Physics.SyncTransforms(); Overpasses.Mats();
            // stations: the sidewalk's outer edge (game z) and its top, along x
            var st = new List<(double x, double zw, float ys)>();
            for (double x = ZX0; x <= ZX1 + RAIL_RUN + .01; x += STEP)
            {
                double e = Edge(x); if (double.IsNaN(e)) continue;
                // the sidewalk behind the edge: ours (D8Plocnik) or the road model's own raised strip (d08 has one), ≥ 8 cm over the road
                float yr = Hit(x, e + 1, "dionica"); if (float.IsNaN(yr)) yr = Hit(x, e + 1, "krizanje"); if (float.IsNaN(yr)) continue;
                float Walk(double z) { float y = Hit(x, z, "d8plocnik"); if (float.IsNaN(y)) { y = Hit(x, z, "dionica"); if (float.IsNaN(y)) y = Hit(x, z, "krizanje"); if (!float.IsNaN(y) && y < yr + .08f) y = float.NaN; } return y; }
                if (float.IsNaN(Walk(e - .5))) continue;   // no sidewalk here
                double z = e - .5; while (z > e - 4 && !float.IsNaN(Walk(z - .05))) z -= .05;
                float ys = Walk(z + .3); if (float.IsNaN(ys)) continue;
                st.Add((x, z, ys));
            }
            if (st.Count < 4) return "[zid] no sidewalk in the zone (D8Plocnik built?)";
            var root = new GameObject(NAME); root.isStatic = true; root.transform.SetParent(roads, false);
            var g = new Overpasses.Geo(); var sg = new Overpasses.Geo(); var dark = new Overpasses.Geo();
            Vector3 outU = (W.U(0, 0, -1) - W.U(0, 0, 0)).normalized, inU = -outU;   // north (away from the road) / toward the road
            // wall height: full in the middle, two steps down over the last END m at each end
            float Hx(double x)
            {
                double e = Math.Min(x - ZX0, ZX1 - x); if (e < 0) return 0;
                return e > END ? H : e > END / 2 ? H * .62f : H * .3f;
            }
            var wall = st.Where(s => s.x <= ZX1 + .01).ToList();
            int runs = 0; double metres = 0;
            for (int k = 0; k + 1 < wall.Count; k++)
            {
                var a = wall[k]; var b = wall[k + 1]; if (b.x - a.x > STEP * 2.1) continue;
                float ha = Hx(a.x), hb = Hx(b.x); if (ha <= 0 || hb <= 0) continue;
                // a step: both stations of a segment take the lower height where the height changes (vertical step faces)
                float h = Mathf.Min(ha, hb);
                Vector3 F0 = W.U(a.x, a.ys - .05, a.zw), F1 = W.U(b.x, b.ys - .05, b.zw);
                Vector3 T0 = F0 + Vector3.up * (h + .05f), T1 = F1 + Vector3.up * (h + .05f);
                Vector3 B0 = T0 + outU * T, B1 = T1 + outU * T;
                float g0 = (float)Tiles.Height(a.x, a.zw - T - .2) - .3f, g1 = (float)Tiles.Height(b.x, b.zw - T - .2) - .3f;
                g.Quad(Overpasses.CON, F0, F1, T1, T0, inU);
                g.Quad(Overpasses.CON, T0, T1, B1, B0, Vector3.up);
                g.Quad(Overpasses.CON, B0, B1, new Vector3(B1.x, Mathf.Min(g1, B1.y - .2f), B1.z), new Vector3(B0.x, Mathf.Min(g0, B0.y - .2f), B0.z), outU);
                if (Mathf.Abs(ha - hb) > .01f || k == 0 || k + 2 == wall.Count)   // step / end face
                {
                    var hi = ha > hb ? b : a; var p = ha > hb ? T1 : T0; float top = Mathf.Max(ha, hb) + .05f;
                    var f = (ha > hb ? Vector3.right : Vector3.left);   // facing the lower side
                    if (k == 0 && ha <= hb) f = Vector3.left; if (k + 2 == wall.Count && hb <= ha) f = Vector3.right;
                    Vector3 P0 = W.U(hi.x, hi.ys - .05, hi.zw);
                    g.Quad(Overpasses.CON, P0 + Vector3.up * (h + .05f), P0 + Vector3.up * top, P0 + Vector3.up * top + outU * T, P0 + Vector3.up * (h + .05f) + outU * T, f);
                }
                // panel joints every 3 m (thin dark grooves) and a drain hole in every panel
                double j0 = Math.Ceiling(a.x / 3) * 3;
                if (j0 < b.x)
                {
                    float f = (float)((j0 - a.x) / (b.x - a.x)); var p = Vector3.Lerp(F0, F1, f) + inU * .004f; var d = (F1 - F0).normalized;
                    dark.Quad(0, p - d * .012f, p + d * .012f, p + d * .012f + Vector3.up * (h + .05f), p - d * .012f + Vector3.up * (h + .05f), inU);
                    var q = p + d * 1.5f + Vector3.up * .45f;
                    if (h > 1f) dark.Quad(0, q - d * .06f - Vector3.up * .06f, q + d * .06f - Vector3.up * .06f, q + d * .06f + Vector3.up * .06f, q - d * .06f + Vector3.up * .06f, inU);
                }
                metres += b.x - a.x;
            }
            // the guardrail: on the wall top (posts on it, the beam over the wall's front edge), down at the east end to the sidewalk's
            // outer edge and on east along it; a blue railing behind it there
            var P = new List<Vector3>(); var Rl = new List<Vector3>();
            void Flush()
            {
                if (P.Count >= 2) { PrugaMost.WBeam(sg, 0, P, P.Select(_ => inU).ToList(), .75f); runs++; }
                if (Rl.Count >= 2) Overpasses.Railing(g, Rl.ToArray(), 0, false);
                P = new List<Vector3>(); Rl = new List<Vector3>();
            }
            for (int k = 0; k < st.Count; k++)
            {
                var s = st[k]; if (k > 0 && s.x - st[k - 1].x > STEP * 2.1) Flush();
                float h = Hx(s.x); bool onWall = s.x <= ZX1;
                // posts on the wall top 0.12 m behind its face; past the wall on the sidewalk's outer edge (0.25 m in)
                // the beam follows the wall's steps, eased over 3 m, and comes down to the sidewalk past the wall's end
                float hs = (Hx(s.x - 1.5) + h + Hx(s.x + 1.5)) / 3 + (onWall ? .05f : 0);
                var p = W.U(s.x, s.ys + hs, s.zw) + inU * (onWall ? .03f : .25f);
                P.Add(p);
                if (!onWall) Rl.Add(W.U(s.x, s.ys - .02, s.zw) + outU * .25f);
                if (s.x > ZX1 + RAIL_RUN) break;
            }
            Flush();
            // colliders: the wall (one box per ~6 m)
            var colRoot = new GameObject("kolizija"); colRoot.isStatic = true; colRoot.transform.SetParent(root.transform, false);
            for (int k = 0; k + 1 < wall.Count; k += 4)
            {
                var a = wall[k]; var b = wall[Math.Min(wall.Count - 1, k + 4)];
                Vector3 A = W.U(a.x, a.ys, a.zw) + outU * (T / 2), B = W.U(b.x, b.ys, b.zw) + outU * (T / 2); var d = B - A;
                float y0 = Mathf.Min(A.y, B.y) - .3f, y1 = Mathf.Max(A.y, B.y) + Mathf.Max(1.2f, Mathf.Min(Hx(a.x), Hx(b.x)) + .9f);
                var c = new GameObject("o"); c.isStatic = true; c.transform.SetParent(colRoot.transform, false);
                c.transform.position = new Vector3((A.x + B.x) / 2, (y0 + y1) / 2, (A.z + B.z) / 2);
                c.transform.rotation = Quaternion.LookRotation(new Vector3(d.x, 0, d.z));
                var bc = c.AddComponent<BoxCollider>(); bc.size = new Vector3(T, y1 - y0, new Vector2(d.x, d.z).magnitude + .1f); bc.sharedMaterial = railPhys;
            }
            string dir = WorldBuilder.GEN + "/Roads";
            var darkMat = WorldBuilder.Lit("ZidSljub", new Color(.22f, .21f, .2f), .05f);
            void Emit(Overpasses.Geo geo, string name, Material[] mats)
            {
                if (geo.v.Count == 0) return;
                var mesh = geo.Mesh(name); string path = $"{dir}/{name}.asset";
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path); AssetDatabase.CreateAsset(mesh, path);
                var o = new GameObject(name); o.isStatic = true; o.transform.SetParent(root.transform, false);
                o.AddComponent<MeshFilter>().sharedMesh = mesh; var mr = o.AddComponent<MeshRenderer>();
                mr.sharedMaterials = geo.Used.Select(i => mats[i]).ToArray(); mr.shadowCastingMode = ShadowCastingMode.On;
            }
            var all = new[] { Overpasses.concrete, Overpasses.blue, Overpasses.bars, Overpasses.screen };
            Emit(g, "d8zid", all); Emit(sg, "d8zid-ograda", new[] { steel, steel, steel, steel }); Emit(dark, "d8zid-detalji", new[] { darkMat, darkMat, darkMat, darkMat });
            return $"[zid] Gomilica north retaining wall: {metres:F0} m on {wall.Count} sidewalk stations, {runs} guardrail runs";
        }
    }
}
#endif
