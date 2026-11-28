// Provjera ograda D8 (ograde2, 28. 11.): every guardrail drawn along the D8 Štafilić → Sućurac, measured in the open scene (works on
// the scene before and after a rebuild):
//   sources  the road models' guardrail steel (submesh "Steel" / "Pocincano" of World/Roads/dionica-d* and krizanje-*), RailSeams
//            extensions (rail-ext), the median double rail (World/Roads/D8Ograda)
//   bins     the rail vertices per 1 m cell (game x, z): the highest = the rail top there
//   road     the road surface beside it: the nearest model asphalt (LaneProfile) within 4 m, its height by a raycast on the road
//            surface colliders (no boxes)
//   checks   top over the road (target ~0.75 m; under 0.45 = sunk, over 1.15 = floating), rail on the asphalt (across a lane / junction
//            mouth / driveway), median vs edge, metres per source, the colliders (rail boxes) count
// Menu Magistrala/Provjera: ograde D8 → the report in the console and Generated/Roads/ograde-provjera.txt
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static class OgradeCheck
    {
        [MenuItem("Magistrala/Provjera: ograde D8")]
        public static string Menu() { var s = Run(); Debug.Log(s); return s; }

        public static string Run(double x0 = -9650, double x1 = -420, string outFile = null)
        {
            var models = WorldData.Models(); D8Ograda.Reset();
            var roads = GameObject.Find("World/Roads"); if (!roads) return "no World/Roads";
            Physics.SyncTransforms();
            // vertices per source
            var bins = new Dictionary<string, Dictionary<(int, int), float>>(); var topAt = new Dictionary<(string, int, int), Vector2>();
            void Add(string src, Vector3 w)
            {
                var g = W.G(w); if (g.x < x0 || g.x > x1) return;
                if (!bins.TryGetValue(src, out var d)) bins[src] = d = new Dictionary<(int, int), float>();
                var k = ((int)Math.Floor(g.x), (int)Math.Floor(g.y));
                if (!d.TryGetValue(k, out var y) || w.y > y) { d[k] = w.y; topAt[(src, k.Item1, k.Item2)] = g; }
            }
            foreach (Transform t in roads.transform)
            {
                if (t.name.StartsWith("dionica-d") || t.name.StartsWith("krizanje-"))
                {
                    var mf = t.GetComponent<MeshFilter>(); var mr = t.GetComponent<MeshRenderer>();
                    if (mf && mr && mf.sharedMesh)
                    {
                        var mesh = mf.sharedMesh; var V = mesh.vertices; var mats = mr.sharedMaterials;
                        for (int s = 0; s < mesh.subMeshCount && s < mats.Length; s++)
                        {
                            if (!mats[s] || (mats[s].name != "Steel" && mats[s].name != "Pocincano")) continue;
                            foreach (int i in mesh.GetTriangles(s).Distinct()) Add("model", t.TransformPoint(V[i]));
                        }
                    }
                }
                foreach (var f in t.GetComponentsInChildren<MeshFilter>())
                {
                    string src = f.name.StartsWith("rail-ext") ? "railseams" : t.name == D8Ograda.NAME ? "d8ograda" : null;
                    if (src == null || !f.sharedMesh) continue;
                    foreach (var p in f.sharedMesh.vertices) Add(src, f.transform.TransformPoint(p));
                }
            }
            int boxes = roads.GetComponentsInChildren<BoxCollider>().Count(b => b.name == "r" || b.name == "o");
            // the road surface beside a rail cell
            float Road(double gx, double gz, float yTop, Vector2 tp, out bool onAsph)
            {
                // on the asphalt: the rail's top point and 0.3 m around it all on model asphalt (not just touching its edge)
                onAsph = LaneProfile.OnAsphalt(models, tp.x, tp.y) && LaneProfile.OnAsphalt(models, tp.x + .3, tp.y) && LaneProfile.OnAsphalt(models, tp.x - .3, tp.y)
                      && LaneProfile.OnAsphalt(models, tp.x, tp.y + .3) && LaneProfile.OnAsphalt(models, tp.x, tp.y - .3);
                double bx = double.NaN, bz = 0; double bd = 9;
                for (int a = 0; a < 16; a++)
                {
                    double ang = a * Math.PI / 8;
                    for (double r = .3; r <= 4; r += .3)
                    {
                        double x = gx + .5 + Math.Cos(ang) * r, z = gz + .5 + Math.Sin(ang) * r;
                        if (r < bd && LaneProfile.OnAsphalt(models, x, z)) { bd = r; bx = x; bz = z; break; }
                    }
                }
                if (onAsph) { bx = gx + .5; bz = gz + .5; }
                if (double.IsNaN(bx)) return float.NaN;
                var u = W.U(bx, 0, bz); float best = float.NaN;
                foreach (var h in Physics.RaycastAll(new Vector3(u.x, yTop + 1, u.z), Vector3.down, 6, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!(h.collider is MeshCollider) || MedianKerbs.IsMedian(h.collider) || h.normal.y < .85f) continue;
                    if (float.IsNaN(best) || h.point.y > best) best = h.point.y;
                }
                return best;
            }
            var sb = new StringBuilder();
            sb.AppendLine($"[ograde] D8 x {x0:F0} … {x1:F0}: {boxes} rail collider boxes in World/Roads");
            var all = new List<string>();
            foreach (var kv in bins.OrderBy(k => k.Key))
            {
                int n = 0, nMed = 0, sunk = 0, flo = 0, onA = 0, noRoad = 0; var hs = new List<float>(); var bad = new List<string>();
                foreach (var c in kv.Value)
                {
                    n++; bool med = D8Ograda.InMedian(models, c.Key.Item1 + .5, c.Key.Item2 + .5, .6); if (med) nMed++;
                    float r = Road(c.Key.Item1, c.Key.Item2, c.Value, topAt[(kv.Key, c.Key.Item1, c.Key.Item2)], out bool oa);
                    if (oa) { onA++; if (bad.Count < 400) bad.Add($"  on asphalt  x {c.Key.Item1} z {c.Key.Item2} ({(med ? "median" : "edge")})"); }
                    if (float.IsNaN(r)) { noRoad++; continue; }
                    float h = c.Value - r; hs.Add(h);
                    if (h < .45f) { sunk++; if (bad.Count < 400) bad.Add($"  low {h:F2}   x {c.Key.Item1} z {c.Key.Item2} ({(med ? "median" : "edge")})"); }
                    else if (h > 1.15f) { flo++; if (bad.Count < 400) bad.Add($"  high {h:F2}  x {c.Key.Item1} z {c.Key.Item2} ({(med ? "median" : "edge")})"); }
                }
                // bumps: a cell's top more than 8 cm off the mean of its neighbours within 2 m (a smooth rail: ~0) — kinks / zig-zags
                int bumps = 0;
                foreach (var c in kv.Value)
                {
                    float sum = 0; int k = 0;
                    for (int dx = -2; dx <= 2; dx++) for (int dz = -2; dz <= 2; dz++)
                            if ((dx != 0 || dz != 0) && kv.Value.TryGetValue((c.Key.Item1 + dx, c.Key.Item2 + dz), out var y2) && Math.Abs(y2 - c.Value) < .6f) { sum += y2; k++; }
                    if (k >= 2 && Math.Abs(c.Value - sum / k) > .08f) bumps++;
                }
                hs.Sort(); float P(float q) => hs.Count == 0 ? float.NaN : hs[Mathf.Clamp((int)(q * hs.Count), 0, hs.Count - 1)];
                sb.AppendLine($"  {kv.Key,-10} {n} m-cells ({nMed} median, {n - nMed} edge): top over road p5 {P(.05f):F2} / median {P(.5f):F2} / p95 {P(.95f):F2} m; " +
                              $"low (<0.45) {sunk}, high (>1.15) {flo}, bumps {bumps}, on asphalt {onA}, no road within 4 m {noRoad}");
                all.Add($"== {kv.Key}"); all.AddRange(bad);
            }
            if (D8Ograda.Report != "") sb.AppendLine("  " + D8Ograda.Report);
            if (D8Ograda.Beams.Count > 0)
            {
                // the median beams: height steps between neighbouring points (a smooth rail changes by mm per 2 m)
                float maxStep = 0; int steps = 0;
                foreach (var b in D8Ograda.Beams)
                    for (int i = 2; i < b.Count; i++)
                    {
                        if (b[i].top - b[i].road < .74f || b[i - 1].top - b[i - 1].road < .74f || b[i - 2].top - b[i - 2].road < .74f) continue;   // (terminals ramp on purpose)
                        float d2 = (b[i].top - b[i - 1].top) - (b[i - 1].top - b[i - 2].top); maxStep = Mathf.Max(maxStep, Mathf.Abs(d2)); if (Mathf.Abs(d2) > .05f) steps++;
                    }
                sb.AppendLine($"  d8ograda beams: {D8Ograda.Beams.Count}, kinks outside the terminals (top bends > 5 cm per 2 m) {steps}, largest bend {maxStep:F3} m");
            }
            string path = outFile ?? WorldBuilder.GEN + "/Roads/ograde-provjera.txt";
            File.WriteAllText(path, sb.ToString() + "\n" + string.Join("\n", all));
            return sb.ToString();
        }
    }
}
