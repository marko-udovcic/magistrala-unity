// Review shots of the D8 sidewalk in every town (d8plocnik, 29. 11.): per town and side the middle of its longest data interval
// (d8plocnik-mapillary.json); "vozac" = eye 1.7 m over the outermost lane looking 35 m ahead toward the outer edge, "rub" = a low
// side view of the kerb (1.1 m up, 6 m behind, looking at the edge). Edit-mode render, nothing in the scene changes.
// unity command script eval --code 'return Magistrala.EditorTools.D8PlocnikShots.Run("<dir>", "prije");'
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static class D8PlocnikShots
    {
        public static string Run(string dir, string tag)
        {
            Directory.CreateDirectory(dir);
            var td = AssetDatabase.FindAssets("t:TrafficData").Select(g => AssetDatabase.LoadAssetAtPath<Magistrala.Traffic.TrafficData>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(d => d && d.corridors != null);
            if (!td) return "no TrafficData";
            var root = MiniJson.O(MiniJson.Parse(File.ReadAllText(D8Plocnik.INV)));
            var centre = MiniJson.L(root["centre"]).Select(o => MiniJson.L(o)).Select(c => (s: MiniJson.D(c[0]), x: MiniJson.D(c[1]), z: MiniJson.D(c[2]))).ToList();
            // per (town, side): the middle of the longest interval
            var picks = new Dictionary<string, (bool south, double s)>();
            foreach (var side in new[] { "north", "south" })
                foreach (var g in MiniJson.L(MiniJson.O(root["sides"])[side]).Select(o => MiniJson.O(o)).GroupBy(q => (string)q["town"]))
                {
                    var best = g.OrderByDescending(q => MiniJson.D(q["s1"]) - MiniJson.D(q["s0"])).First();
                    picks[$"{Ascii(g.Key)}_{(side == "south" ? "jug" : "sjever")}"] = (side == "south", (MiniJson.D(best["s0"]) + MiniJson.D(best["s1"])) / 2);
                }
            var cam = new GameObject("d8plocnik_cam").AddComponent<Camera>();
            if (Camera.main) cam.CopyFrom(Camera.main);
            cam.nearClipPlane = .2f; cam.farClipPlane = 2500; cam.fieldOfView = 60;
            const int Wd = 1600, Ht = 900;
            var rt = new RenderTexture(Wd, Ht, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.aspect = (float)Wd / Ht; cam.targetTexture = rt;
            var tex = new Texture2D(Wd, Ht, TextureFormat.RGB24, false);
            int n = 0;
            void Shot(string name, Vector3 eye, Vector3 at)
            {
                cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye));
                cam.Render(); cam.Render();
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, Wd, Ht), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, $"{tag}_{name}.png"), tex.EncodeToPNG()); n++;
            }
            float Ground(Vector3 p)
            {
                foreach (var h in Physics.RaycastAll(p + Vector3.up * 6, Vector3.down, 12).OrderBy(h => h.distance)) return h.point.y;
                return p.y;
            }
            foreach (var kv in picks.OrderBy(k => k.Key))
            {
                var (south, s) = kv.Value;
                var c = td.corridors.FirstOrDefault(q => q.name.StartsWith(south ? "D8 istok" : "D8 zapad")); if (c == null) continue;
                int ci = 0; for (int k = 0; k + 1 < centre.Count; k++) if (centre[k].s <= s) ci = k;
                var tgt = new Vector2((float)centre[ci].x, (float)centre[ci].z);
                int i = 0; float bd = 1e9f; for (int k = 0; k < c.axis.Length; k++) { float d = (W.G(c.axis[k]) - tgt).sqrMagnitude; if (d < bd) { bd = d; i = k; } }
                (Vector3 p, Vector3 f, Vector3 r) Lane(int j)
                {
                    j = Mathf.Clamp(j, 1, c.axis.Length - 2);
                    var f = c.axis[j + 1] - c.axis[j - 1]; f.y = 0; f.Normalize();
                    float hi = -99; for (int k = 0; k < c.maxLanes; k++) { float o = c.laneOff[j * c.maxLanes + k]; if (!float.IsNaN(o)) hi = Mathf.Max(hi, o); }
                    var p = c.axis[j] + c.right[j] * hi; p.y = Ground(p);
                    return (p, f, c.right[j]);
                }
                var (pb, fb, rb) = Lane(i - Mathf.RoundToInt(20 / c.step));
                Shot($"{kv.Key}_vozac", pb + Vector3.up * 1.7f, pb + fb * 35 + rb * 4 + Vector3.up * .8f);
                var (p, f, r) = Lane(i);
                var edge = p + r * 2.6f;
                Shot($"{kv.Key}_rub", edge - f * 6 - r * 1.2f + Vector3.up * 1.1f, edge + r * 1f + Vector3.up * .1f);
            }
            cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(cam.gameObject);
            return $"{n} shots in {dir}";
        }
        /// one view: eye at game (gx, gz) h m over the ground, looking at (tx, tz) th m over the ground
        public static string One(string file, double gx, double gz, float h, double tx, double tz, float th)
        {
            var cam = new GameObject("d8plocnik_cam").AddComponent<Camera>(); if (Camera.main) cam.CopyFrom(Camera.main);
            cam.nearClipPlane = .2f; cam.farClipPlane = 2500; cam.fieldOfView = 60;
            var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 }; cam.aspect = 16f / 9; cam.targetTexture = rt;
            Vector3 L(double x, double z, float up) { var u = W.U(x, 200, z); if (Physics.Raycast(u, Vector3.down, out var hh, 400)) u.y = hh.point.y + up; return u; }
            var e = L(gx, gz, h); var t = L(tx, tz, th);
            cam.transform.SetPositionAndRotation(e, Quaternion.LookRotation(t - e)); cam.Render(); cam.Render();
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply(); RenderTexture.active = null;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(cam.gameObject);
            return file;
        }
        static string Ascii(string s) => s.Replace("Š", "S").Replace("š", "s").Replace("ć", "c").Replace("č", "c").Replace("ž", "z").Replace("đ", "d");
    }
}
