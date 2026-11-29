// Ortofoto usporedba (audit, read-only): exports what the game puts on the ground, for Tools/orto/usporedba.py.
//   Magistrala/Orto: izvoz geometrije  -> <out>/geom-<class>.bin (float32 triangles in game x,z: x0 z0 x1 z1 x2 z2),
//                                         <out>/footprints.json (the map's building footprints, game x,z, as KartaBaker),
//                                         <out>/tree-protos.json (TreeRenderer prototypes: name, horizontal radius).
//   OrtoUsporedba.Shots(json, outDir): top-down orthographic renders of the scene (no post FX, noon sun), one PNG per crop.
// Game <-> Unity: ux = gx + 4200, uz = -(gz + 5300). Nothing in the scene is changed (the sun and the volume are restored).
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static class OrtoUsporedba
    {
        public static string Out = "/tmp/orto";

        // class of a submesh from its World group and material name; -1 = not exported
        static int Class(string group, string mat)
        {
            mat = mat ?? "";
            bool asph = mat.StartsWith("Asphalt") || mat.StartsWith("Paint") || mat == "DeckConcrete";
            bool paved = mat.StartsWith("StreetWalk") || mat == "StreetCourt" || mat.StartsWith("Ceste_") || mat.StartsWith("Riva") ||
                         mat == "LukobranBeton" || mat == "SalonParkiraliste" || mat == "D8SljunakBijeli" ||
                         mat == "teren-beton";   // GroundCover concrete (courts, the ortofix concrete yards)
            switch (group)
            {
                case "Roads": return asph ? 0 : (paved ? 2 : -1);
                case "Streets": case "Tlo": case "Riva": case "RivaLukobrani": case "D8Luksic": case "Benzinske":
                    if (asph) return 1; if (paved) return 2;
                    if (group == "Benzinske" || mat.StartsWith("Salon")) return 3;
                    return -1;
                case "Buildings": case "Kasteli": case "Trgovine": return 3;
                default: return -1;
            }
        }
        static readonly string[] Names = { "cesta-glavna", "cesta-ulica", "plocnik", "zgrada" };

        [MenuItem("Magistrala/Orto: izvoz geometrije")]
        public static void ExportMenu() => Export(Out);

        public static string Export(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var world = GameObject.Find("World");
            var bw = new BinaryWriter[4]; var nt = new int[4];
            for (int i = 0; i < 4; i++) bw[i] = new BinaryWriter(File.Create(Path.Combine(outDir, $"geom-{Names[i]}.bin")));
            var log = new System.Text.StringBuilder();
            int unread = 0;
            foreach (Transform g in world.transform)
                foreach (var r in g.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mf = r.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
                    var mats = r.sharedMaterials; var mesh = mf.sharedMesh;
                    var cls = new int[mesh.subMeshCount]; bool any = false;
                    for (int s = 0; s < cls.Length; s++) { cls[s] = Class(g.name, s < mats.Length && mats[s] ? mats[s].name : null); any |= cls[s] >= 0; }
                    if (!any) continue;
                    Vector3[] v; int[][] tri = new int[cls.Length][];
                    using (var md = Mesh.AcquireReadOnlyMeshData(mesh))
                    {
                        var d = md[0]; var va = new Vector3[d.vertexCount];
                        var na = new Unity.Collections.NativeArray<Vector3>(d.vertexCount, Unity.Collections.Allocator.Temp);
                        d.GetVertices(na); na.CopyTo(va); na.Dispose(); v = va;
                        for (int s = 0; s < cls.Length; s++)
                        {
                            if (cls[s] < 0) continue;
                            var sm = d.GetSubMesh(s); if (sm.topology != MeshTopology.Triangles) continue;
                            var ia = new Unity.Collections.NativeArray<int>(sm.indexCount, Unity.Collections.Allocator.Temp);
                            d.GetIndices(ia, s); tri[s] = ia.ToArray(); ia.Dispose();
                        }
                    }
                    var m = r.transform.localToWorldMatrix; var w = new Vector2[v.Length];
                    for (int i = 0; i < v.Length; i++) { var p = m.MultiplyPoint3x4(v[i]); w[i] = new Vector2(p.x - 4200, -p.z - 5300); }
                    for (int s = 0; s < cls.Length; s++)
                    {
                        if (tri[s] == null) continue; var b = bw[cls[s]]; var t = tri[s];
                        for (int k = 0; k + 2 < t.Length; k += 3)
                        {
                            Vector2 a = w[t[k]], c = w[t[k + 1]], e = w[t[k + 2]];
                            if (Mathf.Abs((c.x - a.x) * (e.y - a.y) - (e.x - a.x) * (c.y - a.y)) < 0.02f) continue; // walls: no top-down area
                            b.Write(a.x); b.Write(a.y); b.Write(c.x); b.Write(c.y); b.Write(e.x); b.Write(e.y); nt[cls[s]]++;
                        }
                    }
                }
            for (int i = 0; i < 4; i++) { bw[i].Close(); log.Append($"{Names[i]}: {nt[i]} tris\n"); }

            // the map's footprints (KartaBaker.Footprints, private): tiles + orthophoto shift + orthophoto-only + package buildings
            var fm = typeof(KartaBaker).GetMethod("Footprints", BindingFlags.NonPublic | BindingFlags.Static);
            var args = new object[] { 0 };
            var list = (System.Collections.IList)fm.Invoke(null, args);
            var sb = new System.Text.StringBuilder("[");
            int nf = 0;
            foreach (var f in list)
            {
                var P = (List<Vector2>)f.GetType().GetField("P").GetValue(f);
                if (nf++ > 0) sb.Append(",\n");
                sb.Append("[");
                for (int i = 0; i < P.Count; i++) sb.Append(i > 0 ? "," : "").Append(FormattableString.Invariant($"[{P[i].x - 4200:F2},{-P[i].y - 5300:F2}]"));
                sb.Append("]");
            }
            File.WriteAllText(Path.Combine(outDir, "footprints.json"), sb.Append("]").ToString());
            log.Append($"footprints: {nf} (skipped under models {args[0]})\n");

            // tree prototypes
            var veg = world.transform.Find("Vegetation"); var tr = veg ? veg.GetComponent<TreeRenderer>() : null;
            var tp = new System.Text.StringBuilder("[");
            if (tr != null)
                for (int i = 0; i < tr.meshes.Length; i++)
                {
                    var me = tr.meshes[i]; var ex = me ? me.bounds.extents : Vector3.zero;
                    tp.Append(i > 0 ? ",\n" : "").Append(FormattableString.Invariant($"{{\"name\":\"{(me ? me.name : "")}\",\"r\":{Mathf.Max(ex.x, ex.z):F3},\"h\":{me?.bounds.max.y ?? 0:F3}}}"));
                }
            File.WriteAllText(Path.Combine(outDir, "tree-protos.json"), tp.Append("]").ToString());
            log.Append($"tree protos: {(tr ? tr.meshes.Length : 0)}, data {(tr && tr.data ? AssetDatabase.GetAssetPath(tr.data) : "none")}\n");
            return log.ToString();
        }

        /// crops: JSON [[id, gx, gz, sizeMetres], ...]; writes <outDir>/<id>.png (px x px, north up)
        public static string Shots(string cropsJson, string outDir, int px = 512)
        {
            Directory.CreateDirectory(outDir);
            var crops = (List<object>)MiniJson.Parse(File.ReadAllText(cropsJson));
            var sun = GameObject.Find("Sun")?.GetComponent<Light>();
            var post = GameObject.Find("Post"); bool postOn = post && post.activeSelf;
            Quaternion sunRot = sun ? sun.transform.rotation : Quaternion.identity;
            if (sun) sun.transform.rotation = Quaternion.Euler(80, 160, 0);
            if (post) post.SetActive(false);
            var go = new GameObject("orto-cam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>(); cam.orthographic = true; cam.nearClipPlane = 1; cam.farClipPlane = 2000;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
            var ad = go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(); ad.renderPostProcessing = false; ad.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.None;
            var rt = new RenderTexture(px, px, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            cam.targetTexture = rt;
            var tex = new Texture2D(px, px, TextureFormat.RGB24, false);
            int n = 0;
            try
            {
                foreach (var o in crops)
                {
                    var c = (List<object>)o; string id = c[0].ToString();
                    double gx = Convert.ToDouble(c[1]), gz = Convert.ToDouble(c[2]), size = Convert.ToDouble(c[3]);
                    go.transform.SetPositionAndRotation(new Vector3((float)gx + 4200, 600, -((float)gz + 5300)), Quaternion.Euler(90, 0, 0));
                    cam.orthographicSize = (float)size / 2;
                    cam.Render();
                    RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, px, px), 0, 0); tex.Apply(); RenderTexture.active = null;
                    File.WriteAllBytes(Path.Combine(outDir, id + ".png"), tex.EncodeToPNG()); n++;
                }
            }
            finally
            {
                cam.targetTexture = null; UnityEngine.Object.DestroyImmediate(go); rt.Release(); UnityEngine.Object.DestroyImmediate(tex);
                if (sun) sun.transform.rotation = sunRot; if (post) post.SetActive(postOn);
            }
            return $"{n} shots -> {outDir}";
        }
    }
}
