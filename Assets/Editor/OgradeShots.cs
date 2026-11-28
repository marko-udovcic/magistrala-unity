// Review shots of the D8 guardrails Štafilić → Sućurac (ograde2, 28. 11.): the same views before and after a change (edit-mode
// render, nothing in the scene changes). Along the eastbound D8 corridor every `step` m of game x:
//   "sred"  chase view over the inner (median-side) lane, 4 m up, 9 m behind, looking 25 m ahead and a little toward the median,
//   "rub"   the same over the outer lane, looking a little toward the verge.
// Plus named places (Štafilić, Novi, Stari, Lukšić, Kambelovac bridge, Gomilica, Sućurac, a junction gap).
// unity command script eval --code 'return Magistrala.EditorTools.OgradeShots.Run("<dir>", "prije");'
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static class OgradeShots
    {
        public static string Run(string dir, string tag, float x0 = -9500, float x1 = -560, float step = 300, string only = null, bool places = true, bool stations = true)
        {
            Directory.CreateDirectory(dir);
            var td = AssetDatabase.FindAssets("t:TrafficData").Select(g => AssetDatabase.LoadAssetAtPath<Magistrala.Traffic.TrafficData>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(d => d && d.corridors != null);
            if (!td) return "no TrafficData";
            var cam = new GameObject("ograde_cam").AddComponent<Camera>();
            if (Camera.main) cam.CopyFrom(Camera.main);
            cam.nearClipPlane = .2f; cam.farClipPlane = 2500; cam.fieldOfView = 60;
            const int Wd = 1280, Ht = 720;
            var rt = new RenderTexture(Wd, Ht, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.aspect = (float)Wd / Ht; cam.targetTexture = rt;
            var tex = new Texture2D(Wd, Ht, TextureFormat.RGB24, false);
            int n = 0;
            void Shot(string name, Vector3 eye, Vector3 at)
            {
                if (only != null && !name.Contains(only)) return;
                cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye));
                cam.Render(); cam.Render();
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, Wd, Ht), 0, 0); tex.Apply(); RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, $"{tag}_{name}.jpg"), tex.EncodeToJPG(88)); n++;
            }
            float Ground(Vector3 p)
            {
                foreach (var h in Physics.RaycastAll(p + Vector3.up * 6, Vector3.down, 12).OrderBy(h => h.distance)) return h.point.y;
                return p.y;
            }
            var cD8 = td.corridors.First(q => q.name.StartsWith("D8") && q.name.Contains("istok"));
            var cTu = td.corridors.FirstOrDefault(q => q.name.StartsWith("Tuđmana") && q.name.Contains("istok")) ?? cD8;
            var c = cD8;
            int At(float gx) { c = gx < -2300 ? cD8 : cTu; int bi = 0; float bd = 1e9f; for (int i = 0; i < c.axis.Length; i++) { float d = Mathf.Abs(W.G(c.axis[i]).x - gx); if (d < bd) { bd = d; bi = i; } } return bi; }
            (Vector3 p, Vector3 f, Vector3 r) Lane(int i, bool inner)
            {
                i = Mathf.Clamp(i, 1, c.axis.Length - 2);
                var f = c.axis[i + 1] - c.axis[i - 1]; f.y = 0; f.Normalize();
                float hi = -99, lo = 99; for (int k = 0; k < c.maxLanes; k++) { float o = c.laneOff[i * c.maxLanes + k]; if (!float.IsNaN(o)) { hi = Mathf.Max(hi, o); lo = Mathf.Min(lo, o); } }
                var p = c.axis[i] + c.right[i] * (inner ? lo : hi); p.y = Ground(p);
                return (p, f, c.right[i]);
            }
            int back = Mathf.RoundToInt(9 / cD8.step);
            // east of the D8 corridor's end (x > −2214, Sućurac): the eastbound carriageway of the road models (n ≥ 2, w ≥ 6, heading east)
            var cars = WorldData.Models().Where(m => m.x > -2500).SelectMany(m => m.roads).Where(r => r.lvl == 0 && r.n >= 2 && r.w >= 6 && r.p.Count >= 2).ToList();
            bool ModelLane(float gx, bool inner, out (Vector3 p, Vector3 f, Vector3 r) res)
            {
                res = default;
                foreach (var rd in cars.Where(r => r.p[r.p.Count - 1][0] > r.p[0][0]))
                    for (int k = 0; k + 1 < rd.p.Count; k++)
                    {
                        double ax = rd.p[k][0], bx = rd.p[k + 1][0]; if (gx < ax || gx > bx || bx - ax < 1e-6) continue;
                        double t = (gx - ax) / (bx - ax), az = rd.p[k][1] + (rd.p[k + 1][1] - rd.p[k][1]) * t;
                        var A = W.U(ax, 0, rd.p[k][1]); var B = W.U(bx, 0, rd.p[k + 1][1]); var f = (B - A).normalized; var right = new Vector3(f.z, 0, -f.x);
                        // the westbound carriageway: which side is the median
                        var c = W.U(gx, 0, az); float best = 1e9f; Vector3 other = c;
                        foreach (var w in cars.Where(r => r.p[r.p.Count - 1][0] < r.p[0][0]))
                            foreach (var q in w.p) { var u = W.U(q[0], 0, q[1]); float d = (u - c).sqrMagnitude; if (d < best) { best = d; other = u; } }
                        float sgn = Vector3.Dot(other - c, right) > 0 ? 1 : -1;   // +1: the median to the right
                        var p = c + right * sgn * (float)(rd.w / 4) * (inner ? 1 : -1); p.y = (float)Tiles.Height(gx, az) + 1; p.y = Ground(p);
                        res = (p, f, right * -sgn); return true;   // r: toward the outer edge
                    }
                return false;
            }
            (Vector3 p, Vector3 f, Vector3 r) LaneAt(float gx, bool inner)
            {
                if (gx > -2214 && ModelLane(gx - 9, inner, out var m)) return m;
                return Lane(At(gx) - back, inner);
            }
            if (stations)
                for (float gx = x0; gx <= x1; gx += step)
                {
                    var (pi, fi, ri) = LaneAt(gx, true);
                    Shot($"{-gx:0000}_sred", pi + Vector3.up * 4f - ri * .5f, pi + fi * 30 - ri * 2.5f + Vector3.up * .8f);
                    var (po, fo, ro) = LaneAt(gx, false);
                    Shot($"{-gx:0000}_rub", po + Vector3.up * 4f + ro * .5f, po + fo * 30 + ro * 3f + Vector3.up * .8f);
                }
            if (places)
                foreach (var (name, gx) in new[] { ("stafilic", -9420f), ("novi", -8840f), ("stari", -7700f), ("luksic", -6250f), ("luksic_ograda", -5600f),
                    ("kambelovac_most", -4330f), ("gomilica", -3330f), ("gomilica_istok", -2750f), ("sucurac", -1620f), ("sucurac_istok", -1140f), ("most_d08", -3600f), ("most_d11", -2190f), ("otvor_luksic", -5545f), ("otvor_kambelovac", -4575f), ("ograda_sucurac", -1040f), ("ograda_gomilica", -3200f), ("ograda_kambelovac", -4180f) })
                {
                    var (pi, fi, ri) = LaneAt(gx, true);
                    Shot($"mjesto_{name}_sred", pi + Vector3.up * 2.2f - ri * .3f, pi + fi * 22 - ri * 2.5f + Vector3.up * .6f);
                    var (po, fo, ro) = LaneAt(gx, false);
                    Shot($"mjesto_{name}_rub", po + Vector3.up * 2.2f + ro * .3f, po + fo * 22 + ro * 3f + Vector3.up * .6f);
                }
            cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(tex); Object.DestroyImmediate(cam.gameObject);
            return $"{n} shots in {dir}";
        }
    }
}
