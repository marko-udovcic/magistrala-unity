// Provjera "rebra po cesti" (28. 11.): along every drivable edge of the road graph (centre line + both lanes, every 1 m) a ray down
// finds the road surface (World/Streets, World/Roads colliders) and reports
//   above   another collider (terrain, ground, sidewalk, prop ...) above the road surface by > 2 cm (the truck's wheels hit it),
//   terrain the terrain heightmap above the road surface by > 2 cm (it shows through the asphalt, even where its collider is not the
//           first hit),
//   step    the road surface jumping by > 6 cm between two samples 1 m apart (beyond the graph's own slope),
//   noroad  no road collider within 3 m of the graph height (the truck drives on whatever is under it).
// Writes Logs/rebra-provjera.json (every spot, game coordinates) and returns a summary per street name / kind.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static partial class StreetsBuilder
    {
        public const string REBRA_OUT = "Logs/rebra-provjera.json";

        [MenuItem("Magistrala/Provjera: rebra po cesti")]
        public static void RebraMenu() => Debug.Log(Rebra());

        static Transform rebraWorld;
        static string Layer(Transform t)
        {
            string last = t.name;
            for (var p = t; p != null; p = p.parent) { if (p.parent != null && p.parent == rebraWorld) return p.name; last = p.name; }
            return last;
        }

        public static string Rebra(string outPath = REBRA_OUT, double x0 = double.NegativeInfinity, double x1 = double.PositiveInfinity, double z0 = double.NegativeInfinity, double z1 = double.PositiveInfinity)
        {
            MainScene.Ensure(); Physics.SyncTransforms(); rebraWorld = GameObject.Find("World").transform;
            LoadGraph(); LoadModels();
            var terrains = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
            Terrain TerrainAt(Vector3 u)
            {
                foreach (var t in terrains)
                {
                    var p = t.transform.position; var s = t.terrainData.size;
                    if (u.x >= p.x && u.x <= p.x + s.x && u.z >= p.z && u.z <= p.z + s.z) return t;
                }
                return null;
            }
            var spots = new List<(string kind, string what, double gx, double gz, double dy, long edge, string name, double lat)>();
            var hits = new RaycastHit[64]; int samples = 0, noroadRuns = 0;
            foreach (var e in edges)
            {
                if (e.closed || e.pts == null) continue;
                double hw = e.sp != null ? e.sp.halfWidth : 3;
                double lane = Math.Max(.8, Math.Min(hw * .5, 2.6));
                foreach (double lat in new[] { 0, -lane, lane })
                {
                    double prevY = double.NaN, prevD = double.NaN; bool prevNo = false;
                    for (double s = .5; s < e.L - .5; s += 1)
                    {
                        var (px, py, pz, dx, dz) = AtS(e, s);
                        double gx = px - dz * lat, gz = pz + dx * lat;
                        if (gx < x0 || gx > x1 || gz < z0 || gz > z1 || !InArea(gx, gz)) { prevY = double.NaN; continue; }
                        samples++;
                        var u = W.U(gx, py + 30, gz);
                        int n = Physics.RaycastNonAlloc(new Ray(u, Vector3.down), hits, 80, ~0, QueryTriggerInteraction.Ignore);
                        double roadY = double.NegativeInfinity, best = 1e9; string roadName = "";
                        for (int i = 0; i < n; i++)
                        {
                            var L = Layer(hits[i].collider.transform);
                            if (L != "Streets" && L != "Roads") continue;
                            double d = Math.Abs(hits[i].point.y - py);
                            if (d < best) { best = d; roadY = hits[i].point.y; roadName = L + "/" + hits[i].collider.name; }
                        }
                        if (best > 3)
                        {
                            if (!prevNo) { spots.Add(("noroad", "", gx, gz, 0, e.id, e.name, lat)); noroadRuns++; }
                            prevNo = true; prevY = prevD = double.NaN; continue;
                        }
                        prevNo = false;
                        double topY = roadY; string topWhat = null;
                        for (int i = 0; i < n; i++)
                        {
                            double y = hits[i].point.y; if (y <= roadY + .02 || y > roadY + 2.5) continue;
                            var L = Layer(hits[i].collider.transform); if (L == "Streets" || L == "Roads") continue;
                            if (y > topY) { topY = y; topWhat = L + "/" + hits[i].collider.name; }
                        }
                        if (topWhat != null) spots.Add(("above", topWhat, gx, gz, topY - roadY, e.id, e.name, lat));
                        var uu = W.U(gx, 0, gz); var t = TerrainAt(uu);
                        if (t != null)
                        {
                            double ty = t.SampleHeight(uu) + t.transform.position.y;
                            if (ty > roadY + .02 && ty < roadY + 2.5) spots.Add(("terrain", t.name, gx, gz, ty - roadY, e.id, e.name, lat));
                        }
                        // (a kink: the change of slope between two 1 m steps; a 15 % street has a steady .15 m a step, not a kink)
                        double d1 = double.IsNaN(prevY) ? double.NaN : roadY - prevY;
                        if (!double.IsNaN(prevD) && Math.Abs(d1 - prevD) > .06) spots.Add(("step", roadName, gx, gz, d1 - prevD, e.id, e.name, lat));
                        prevY = roadY; prevD = d1;
                    }
                }
            }
            // json + summary
            var sb = new StringBuilder("[\n"); var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < spots.Count; i++)
            {
                var p = spots[i];
                sb.Append(string.Format(inv, "{{\"kind\":\"{0}\",\"what\":\"{1}\",\"gx\":{2:F1},\"gz\":{3:F1},\"dy\":{4:F3},\"edge\":{5},\"name\":\"{6}\",\"lat\":{7}}}{8}\n",
                    p.kind, p.what.Replace("\"", "'"), p.gx, p.gz, p.dy, p.edge, (p.name ?? "").Replace("\"", "'"), p.lat.ToString("F1", inv), i < spots.Count - 1 ? "," : ""));
            }
            sb.Append("]\n"); File.WriteAllText(outPath, sb.ToString());
            var r = new StringBuilder($"rebra: {samples} samples on {edges.Count} edges; ");
            foreach (var g in spots.GroupBy(p => p.kind)) r.Append($"{g.Key} {g.Count()} (max {g.Max(p => Math.Abs(p.dy)):F2} m); ");
            r.Append("\nabove by what: ");
            foreach (var g in spots.Where(p => p.kind == "above").GroupBy(p => p.what.Split('/')[0]).OrderByDescending(g => g.Count())) r.Append($"{g.Key} {g.Count()}, ");
            r.Append("\nsteps by road surface: ");
            foreach (var g in spots.Where(p => p.kind == "step").GroupBy(p => p.what).OrderByDescending(g => g.Count()).Take(30)) r.Append($"{g.Key} {g.Count()} (max {g.Max(p => Math.Abs(p.dy)):F2}), ");
            r.Append("\nworst streets: ");
            foreach (var g in spots.Where(p => p.kind != "noroad").GroupBy(p => p.name ?? "?").OrderByDescending(g => g.Count()).Take(25)) r.Append($"{g.Key} {g.Count()} ({string.Join(",", g.GroupBy(p => p.kind).Select(k => k.Key + k.Count()))}); ");
            r.Append("\n-> " + Path.GetFullPath(outPath));
            return r.ToString();
        }

        public static string RebraNode(double gx, double gz, double r = 8)
        {
            LoadGraph(); LoadModels(); var sb = new StringBuilder();
            for (int ni = 0; ni < nodes.Count; ni++)
            {
                var nd = nodes[ni]; if (Sq(nd.x - gx) + Sq(nd.z - gz) > r * r) continue;
                sb.Append($"node {nd.id} ({nd.x:F1},{nd.y:F3},{nd.z:F1}) arms {adj[ni].Count}\n");
                foreach (var k in adj[ni])
                {
                    var e = edges[k]; bool atA = nIdx[e.a] == ni; var pts = e.pts;
                    sb.Append($"  edge {e.id} {e.name} hw {e.sp?.halfWidth:F2} outside {e.outside} trim {e.trimA:F1}/{e.trimB:F1} atA {atA}: ");
                    for (int i = 0; i < Math.Min(5, pts.Count); i++) { var p = pts[atA ? i : pts.Count - 1 - i]; sb.Append($"({p[0]:F1},{p[1]:F3},{p[2]:F1}) "); }
                    sb.Append("\n");
                }
            }
            return sb.ToString();
        }

        /// point (game x, graph y, game z) and unit direction at arc length s along an edge
        static (double x, double y, double z, double dx, double dz) AtS(E e, double s)
        {
            var c = e.cum; int i = Array.BinarySearch(c, s); if (i < 0) i = ~i - 1; i = Math.Max(0, Math.Min(c.Length - 2, i));
            var a = e.pts[i]; var b = e.pts[i + 1]; double l = c[i + 1] - c[i], t = l < 1e-9 ? 0 : (s - c[i]) / l;
            double dx = b[0] - a[0], dz = b[2] - a[2], dl = Math.Sqrt(dx * dx + dz * dz); if (dl < 1e-9) { dx = 1; dz = 0; dl = 1; }
            return (a[0] + dx * t, a[1] + (b[1] - a[1]) * t, a[2] + dz * t, dx / dl, dz / dl);
        }
    }
}
#endif
