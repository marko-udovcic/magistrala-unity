// The day cycle's baked data (Marko 28. 11.: the light follows the clock; LightPreset / SunPath):
//   Grafika: horizont sunca          the terrain horizon (Kozjak, the hills past Trogir, Čiovo) towards every azimuth from a 500 m grid
//                                    over the playable coast, from the DEM tiles → Resources/Vrijeme/horizont.bytes (≈ 25 kB). The sun
//                                    behind Kozjak in the morning: the direct light fades while the sky is already bright.
//   Grafika: doba dana – sonde       the D8 reflection probes baked twice more: under the morning look and under the night look
//                                    (Generated/Probes/jutro_probeN.exr, noc_probeN.exr); LightPreset swaps the sets (podne = the
//                                    scene's, zalazak = Grafika: zalazak). Re-run after Grafika: refleksije / zalazak.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.EditorTools
{
    public static class DayCyclePass
    {
        const string GEN = WorldBuilder.GEN, HZN = "Assets/Resources/Vrijeme/horizont.bytes";
        // Unity x / z of the grid (the playable coast from Štafilić to Sućurac / Solin and up the Kozjak slope)
        const float X0 = -7000, Z0 = -3500, STEP = 500; const int NX = 27, NZ = 15, NA = 120; // 3° azimuth steps

        [MenuItem("Magistrala/Grafika: horizont sunca (DEM)")]
        public static string Horizon()
        {
            var bytes = new byte[28 + NX * NZ * NA];
            System.Text.Encoding.ASCII.GetBytes("HZN1").CopyTo(bytes, 0);
            System.BitConverter.GetBytes(NX).CopyTo(bytes, 4); System.BitConverter.GetBytes(NZ).CopyTo(bytes, 8); System.BitConverter.GetBytes(NA).CopyTo(bytes, 12);
            System.BitConverter.GetBytes(X0).CopyTo(bytes, 16); System.BitConverter.GetBytes(Z0).CopyTo(bytes, 20); System.BitConverter.GetBytes(STEP).CopyTo(bytes, 24);
            const double R = 6371000;
            float maxSeen = 0; int o = 28;
            for (int j = 0; j < NZ; j++)
                for (int i = 0; i < NX; i++)
                {
                    float ux = X0 + i * STEP, uz = Z0 + j * STEP;
                    double gx = ux + W.OX, gz = -uz + W.OZ;
                    double eye = System.Math.Max(Tiles.Height(gx, gz), 0) + 2.5;
                    for (int k = 0; k < NA; k++)
                    {
                        double a = k * 360.0 / NA * System.Math.PI / 180, dx = System.Math.Sin(a), dz = -System.Math.Cos(a); // game z = −north
                        double best = 0;
                        for (double d = 60; d < 16000; d += d < 2000 ? 40 : d < 6000 ? 100 : 200)
                        {
                            double h = Tiles.Height(gx + dx * d, gz + dz * d) - d * d / (2 * R);
                            double el = System.Math.Atan2(h - eye, d) * 180 / System.Math.PI;
                            if (el > best) best = el;
                        }
                        float b = (float)System.Math.Min(25.5, best); maxSeen = Mathf.Max(maxSeen, b);
                        bytes[o++] = (byte)Mathf.RoundToInt(b * 10);
                    }
                    if (EditorUtility.DisplayCancelableProgressBar("horizont", $"{j * NX + i + 1}/{NX * NZ}", (j * NX + i) / (float)(NX * NZ))) { EditorUtility.ClearProgressBar(); return "prekinuto"; }
                }
            EditorUtility.ClearProgressBar();
            File.WriteAllBytes(HZN, bytes); AssetDatabase.ImportAsset(HZN);
            // a check: Lukšić (game −4200, −5300 ≈ the grid's middle) towards the east-north-east morning sun and the west sunset
            string Probe(float ux, float uz) => $"N {Sample(bytes, ux, uz, 0):F1}° / ENE 70° {Sample(bytes, ux, uz, 70):F1}° / E 90° {Sample(bytes, ux, uz, 90):F1}° / W 270° {Sample(bytes, ux, uz, 270):F1}° / NW 300° {Sample(bytes, ux, uz, 300):F1}°";
            string msg = $"[Magistrala] horizont: {NX}×{NZ} točaka × {NA} smjerova, najviši {maxSeen:F1}°; ishodište (Lukšić–Sućurac): {Probe(0, 0)}; zapad (−4 km): {Probe(-4000, 0)}";
            Debug.Log(msg); return msg;
        }

        static float Sample(byte[] b, float ux, float uz, float az)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt((ux - X0) / STEP), 0, NX - 1), j = Mathf.Clamp(Mathf.RoundToInt((uz - Z0) / STEP), 0, NZ - 1), k = Mathf.RoundToInt(az / 360f * NA) % NA;
            return b[28 + (j * NX + i) * NA + k] * .1f;
        }

        /// night lights of the towns far away (Trogir, Čiovo, Split across the bay, Kaštela seen from afar): a share of all buildings of
        /// the DEM tiles as points (Unity x, y, z + a random byte) → Resources/Vrijeme/svjetla-grada.bytes; TownLights draws them at night
        [MenuItem("Magistrala/Grafika: svjetla grada (noć)")]
        public static string TownLightsBake()
        {
            var rnd = new System.Random(77); var ms = new MemoryStream(); var bw = new BinaryWriter(ms); int n = 0, all = 0;
            bw.Write(0);
            for (int tx = -16; tx <= 10; tx++)
                for (int tz = -10; tz <= 3; tz++)
                {
                    var t = Tiles.Get(tx, tz); if (t?.buildingsJson == null) continue;
                    foreach (var bo in MiniJson.L(MiniJson.Parse(t.buildingsJson)))
                    {
                        var b = MiniJson.O(bo); all++;
                        var pts = MiniJson.L(b["pts"]); if (pts.Count == 0) continue;
                        double cx = 0, cz = 0; foreach (var q in pts) { var qq = MiniJson.L(q); cx += MiniJson.D(qq[0]); cz += MiniJson.D(qq[1]); }
                        cx /= pts.Count; cz /= pts.Count;
                        double h = MiniJson.G(b, "h") is object ho ? MiniJson.D(ho) : 6, y = MiniJson.G(b, "y") is object yo ? MiniJson.D(yo) : Tiles.Height(cx, cz);
                        // bigger buildings: more lit windows (1–3 points), a house: one in two
                        int k = h > 14 ? 3 : h > 9 ? 2 : rnd.NextDouble() < .5 ? 1 : 0;
                        for (int i = 0; i < k; i++)
                        {
                            var u = W.U(cx + (rnd.NextDouble() - .5) * 8, y + h * (.25 + .5 * rnd.NextDouble()), cz + (rnd.NextDouble() - .5) * 8);
                            bw.Write(u.x); bw.Write(u.y); bw.Write(u.z); n++;
                        }
                    }
                }
            bw.Flush(); var bytes = ms.ToArray(); System.BitConverter.GetBytes(n).CopyTo(bytes, 0);
            const string P = "Assets/Resources/Vrijeme/svjetla-grada.bytes";
            File.WriteAllBytes(P, bytes); AssetDatabase.ImportAsset(P);
            string msg = $"[Magistrala] svjetla grada: {n} točaka iz {all} zgrada ({bytes.Length / 1024} kB)";
            Debug.Log(msg); return msg;
        }

        [MenuItem("Magistrala/Grafika: doba dana – sonde (jutro, noć)")]
        public static string DayProbes()
        {
            var sunGo = Object.FindObjectsByType<Light>(FindObjectsSortMode.None).First(l => l.type == LightType.Directional);
            var lp = sunGo.GetComponent<LightPreset>();
            if (!lp || lp.probes == null || lp.probes.Length == 0) return "nema LightPreset / sondi: prvo Grafika: zalazak";
            var keepRot = sunGo.transform.rotation; var keepSky = RenderSettings.skybox;
            var probes = lp.probes;
            var dayTex = probes.Select(p => p ? p.customBakedTexture : null).ToArray();
            var outTex = new System.Collections.Generic.Dictionary<string, Texture[]>();
            try
            {
                foreach (var key in new[] { "jutro", "noc" })
                {
                    lp.BakeLook(key);
                    var tex = new Texture[probes.Length];
                    for (int i = 0; i < probes.Length; i++)
                    {
                        if (!probes[i]) continue;
                        string p = $"{GEN}/Probes/{key}_probe{probes[i].name.Substring(6)}.exr";
                        Lightmapping.BakeReflectionProbe(probes[i], p);
                        tex[i] = AssetDatabase.LoadAssetAtPath<Texture>(p);
                    }
                    outTex[key] = tex;
                    lp.SceneRestore(keepRot);
                }
            }
            finally
            {
                lp.SceneRestore(keepRot);
                sunGo.transform.rotation = keepRot; RenderSettings.skybox = keepSky;
                for (int i = 0; i < probes.Length; i++) if (probes[i]) probes[i].customBakedTexture = dayTex[i];
                DynamicGI.UpdateEnvironment();
            }
            lp.morningProbes = outTex["jutro"]; lp.nightProbes = outTex["noc"];
            EditorUtility.SetDirty(lp); foreach (var p in probes) if (p) EditorUtility.SetDirty(p);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); EditorSceneManager.SaveOpenScenes();
            string msg = $"[Magistrala] doba dana: {probes.Length} sondi × jutro + noć";
            Debug.Log(msg); return msg;
        }
    }
}
