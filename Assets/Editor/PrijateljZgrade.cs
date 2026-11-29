// The three hand-made buildings of Marko's friend (BalkanDriver assets-src/zgrade-prijatelj, made with permission; CREDITS.md):
// Haki (single-storey café / shop with canopies), Snobiro (5-storey block, flat roof, shops at the ground floor) and Rackog
// (4-storey block, pitched roof, balconies), placed on real Kaštela footprints they fit (lokacije.py top-down IoU).
//   Bake()  ("Zgrade: prijatelj – ispeci", only when a model changes): Assets/Models/Prijatelj/<name>.glb (+ _lod1, _lod2; classes
//           zbuka / tamna_zbuka / beton / krov_crijep / krov_ravni / staklo / metal as submesh materials, UV 1 = 1 m, the original
//           colour in COLOR_0) -> per model and facade look three LOD meshes on the Magistrala/Paket material (our Poly Haven
//           plaster / clay tile / concrete textures in one texture array, class tint x vertex colour, the pack's 3 tint variants).
//   Place() at the end of BuildingsFromTiles.Build (World/Buildings/prijatelj) from Assets/Editor/zgrade-prijatelj.json (the chosen
//           footprints: id, model, the footprint frame of lokacije-kandidati.json, flip, look, tint); BuildingsFromTiles skips them.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Magistrala.EditorTools
{
    public static class PrijateljZgrade
    {
        public const string DIR = "Assets/Models/Prijatelj/", JSON = "Assets/Editor/zgrade-prijatelj.json";
        public static readonly string[] Models = { "haki_lowpoly", "snobiro5-7_lowpoly", "rackog_lowpoly" };
        const int TEX = 1024;
        const string NAME = "Prijatelj";

        // texture layers: 0 plain, 1 plaster, 2 clay tiles, 3 concrete, 4 plain glossy (glass / metal)
        static readonly (string tex, string nor, float gloss)[] LayerTex =
        {
            (null, null, .2f),
            ("Assets/Textures/PolyHaven/white_plaster_02_diff.jpg", "Assets/Textures/PolyHaven/white_plaster_02_nor.jpg", .12f),
            ("Assets/Textures/PolyHaven/clay_roof_tiles_02_diff.jpg", "Assets/Textures/PolyHaven/clay_roof_tiles_02_nor.jpg", .15f),
            ("Assets/Textures/PolyHaven/concrete_wall_007_d.jpg", "Assets/Textures/PolyHaven/concrete_wall_007_n.jpg", .1f),
            (null, null, .75f),
        };
        /// per class: layer, tint (linear, x the vertex colour), UV tiling (texture repeats per metre)
        static (int layer, Color tint, float tiling, bool vcol) Class(string cls)
        {
            switch (cls)
            {
                case "zbuka": return (1, new Color(1.25f, 1.22f, 1.15f), .5f, true);
                case "tamna_zbuka": return (1, new Color(1.05f, 1.02f, .98f), .5f, true);
                case "beton": return (3, new Color(.95f, .94f, .92f), .4f, false);
                case "krov_crijep": return (2, new Color(1, 1, 1), .5f, false);
                case "krov_ravni": return (3, new Color(.62f, .62f, .62f), .25f, false);
                case "staklo": return (4, new Color(.36f, .42f, .46f).linear * .7f, 1, false);
                case "metal": return (4, new Color(1, 1, 1), 1, true);
                default: return (0, new Color(.6f, .6f, .6f), 1, true);
            }
        }
        /// facade looks (x the zbuka classes): warm white, sand, pale apricot, light grey
        static readonly (string suf, Color wall)[] Looks =
        {
            ("_a", new Color(1.0f, .98f, .94f)), ("_b", new Color(1.0f, .90f, .72f)), ("_c", new Color(1.0f, .84f, .74f)), ("_d", new Color(.90f, .91f, .90f)),
        };
        const float DIRT = .3f;

        static Color32[] Pix(string path, bool srgb, Color32 fb)
        {
            var px = new Color32[TEX * TEX];
            if (path == null || !File.Exists(path)) { for (int i = 0; i < px.Length; i++) px[i] = fb; return px; }
            // the raw jpg (the importer's normal-map swizzle / compression stays out of it)
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false, !srgb); src.LoadImage(File.ReadAllBytes(path));
            var rt = RenderTexture.GetTemporary(TEX, TEX, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            Graphics.Blit(src, rt);
            var o = new Texture2D(TEX, TEX, TextureFormat.RGBA32, false, !srgb); var a = RenderTexture.active; RenderTexture.active = rt;
            o.ReadPixels(new Rect(0, 0, TEX, TEX), 0, 0); o.Apply(); RenderTexture.active = a; px = o.GetPixels32();
            Object.DestroyImmediate(o); Object.DestroyImmediate(src); RenderTexture.ReleaseTemporary(rt);
            for (int i = 0; i < px.Length; i++) px[i].a = 255;
            return px;
        }

        /// one GLB's parts (unity frame of the imported model) and per part its vertex colours
        static List<PaketZgrade.Part> Parts(string path, Dictionary<PaketZgrade.Part, (string cls, Color[] col)> info)
        {
            var res = new List<PaketZgrade.Part>();
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path); if (!pf) return res;
            var inst = (GameObject)Object.Instantiate(pf);
            try
            {
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); inst.transform.localScale = Vector3.one;
                foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mf = r.GetComponent<MeshFilter>(); var mesh = mf ? mf.sharedMesh : null; if (!mesh) continue;
                    var M = r.localToWorldMatrix; bool flip = M.determinant < 0; var NM = M.inverse.transpose;
                    var V = mesh.vertices; var N = mesh.normals; var UV = mesh.uv; var C = mesh.colors; var mats = r.sharedMaterials;
                    for (int sm = 0; sm < mesh.subMeshCount; sm++)
                    {
                        var mat = mats[Math.Min(sm, mats.Length - 1)]; string cls = mat ? mat.name.ToLowerInvariant() : "";
                        foreach (var k in new[] { "zbuka", "tamna_zbuka", "beton", "krov_crijep", "krov_ravni", "staklo", "metal" }) if (cls.StartsWith(k)) cls = k;
                        if (cls.StartsWith("tlo") || cls.StartsWith("natpis")) continue;
                        var tr = mesh.GetTriangles(sm); if (tr.Length == 0) continue;
                        var p = new PaketZgrade.Part { v = new Vector3[tr.Length], n = new Vector3[tr.Length], uv = new Vector2[tr.Length], tri = new int[tr.Length] };
                        var col = new Color[tr.Length];
                        for (int i = 0; i < tr.Length; i += 3)
                        {
                            int[] ix = { tr[i], tr[i + (flip ? 2 : 1)], tr[i + (flip ? 1 : 2)] };
                            for (int k = 0; k < 3; k++)
                            {
                                p.v[i + k] = M.MultiplyPoint3x4(V[ix[k]]); p.n[i + k] = N.Length > 0 ? ((Vector3)(NM * (Vector4)N[ix[k]])).normalized : Vector3.up;
                                p.uv[i + k] = UV.Length > 0 ? UV[ix[k]] : Vector2.zero; p.tri[i + k] = i + k;
                                col[i + k] = C.Length > 0 ? C[ix[k]] : Color.white;
                            }
                            p.area += Vector3.Cross(p.v[i + 1] - p.v[i], p.v[i + 2] - p.v[i]).magnitude * .5f;
                        }
                        p.b = new Bounds(p.v[0], Vector3.zero); foreach (var q in p.v) p.b.Encapsulate(q);
                        var c = Class(cls);
                        p.lay = new PaketZgrade.Lay { layer = c.layer, tint = c.tint, tiling = Vector2.one * c.tiling, scale = 1, gloss = 1 };
                        info[p] = (cls, col); res.Add(p);
                    }
                }
            }
            finally { Object.DestroyImmediate(inst); }
            return res;
        }

        static PaketZgrade.Geo Geo(List<PaketZgrade.Part> parts, Dictionary<PaketZgrade.Part, (string cls, Color[] col)> info, int look, float ground)
        {
            var g = new PaketZgrade.Geo(); var wall = Looks[look].wall;
            foreach (var p in parts)
            {
                var (cls, col) = info[p]; var c = Class(cls); int o = g.c.Count;
                PaketZgrade.Emit(g, p, ground, DIRT);
                for (int i = 0; i < col.Length; i++)
                {
                    var k = c.vcol ? col[i] : Color.white; if (cls == "zbuka" || cls == "tamna_zbuka") k *= wall;
                    var q = g.c[o + i] * k; q.a = 1; g.c[o + i] = q;
                }
            }
            return g;
        }

        [MenuItem("Magistrala/Zgrade: prijatelj – ispeci")]
        public static void BakeMenu() => Debug.Log("[Magistrala] prijatelj: " + Bake());

        public static string Bake()
        {
            var log = new StringBuilder();
            PaketZgrade.ResetLayers(); var layers = PaketZgrade.layers;
            while (layers.Count < LayerTex.Length) layers.Add(new PaketZgrade.LayerSrc());
            var alb = new List<Color32[]>(); var nor = new List<Color32[]>();
            for (int i = 0; i < LayerTex.Length; i++)
            {
                var a = Pix(LayerTex[i].tex, true, new Color32(255, 255, 255, 255)); var n = Pix(LayerTex[i].nor, false, new Color32(128, 128, 255, 255));
                for (int k = 0; k < n.Length; k++) n[k] = new Color32(n[k].r, n[k].g, 255, 255);
                // the textured layers scaled to a light grey mean: the class tint x vertex colour carries the colour
                double r = 0, gg = 0, b = 0; foreach (var q in a) { var c = ((Color)q).linear; r += c.r; gg += c.g; b += c.b; }
                var mean = new Color((float)(r / a.Length), (float)(gg / a.Length), (float)(b / a.Length));
                if (LayerTex[i].tex != null && i != 2)
                {
                    float lum = mean.r * .3f + mean.g * .59f + mean.b * .11f, s = .62f / Mathf.Max(.05f, lum);
                    for (int k = 0; k < a.Length; k++) { var c = ((Color)a[k]).linear; float l = c.r * .3f + c.g * .59f + c.b * .11f; var gcol = new Color(l, l, l) * s; a[k] = (Color32)gcol.gamma; }
                    mean = new Color(.62f, .62f, .62f);
                }
                layers[i].mean = mean; layers[i].gloss = LayerTex[i].gloss; alb.Add(a); nor.Add(n);
            }
            var aA = PaketZgrade.Strip(alb, TEX, true, PaketZgrade.OUT + "prijatelj_albedo.jpg", 90);
            var aN = PaketZgrade.Strip(nor, TEX, false, PaketZgrade.OUT + "prijatelj_normal.jpg", 92);
            foreach (var (suf, tint) in PaketZgrade.Variants) PaketZgrade.Mat(NAME + suf, false, aA, aN, tint);
            foreach (var name in Models)
            {
                var info = new Dictionary<PaketZgrade.Part, (string, Color[])>();
                var l0 = Parts(DIR + name + ".glb", info); var l1 = Parts(DIR + name + "_lod1.glb", info); var l2 = Parts(DIR + name + "_lod2.glb", info);
                if (l0.Count == 0 || l1.Count == 0 || l2.Count == 0) { log.Append($"{name}: missing LOD meshes; "); continue; }
                var bb = l0[0].b; foreach (var p in l0) bb.Encapsulate(p.b);
                var sk = PaketZgrade.Hull(l0, bb, 0, out _, true); // the plinth below the ground line (sloping ground)
                for (int look = 0; look < Looks.Length; look++)
                {
                    var gs = new[] { Geo(l0, info, look, bb.min.y), Geo(l1, info, look, bb.min.y), Geo(l2, info, look, bb.min.y) };
                    foreach (var g in gs)
                    {
                        int o = g.v.Count; g.v.AddRange(sk.v); g.n.AddRange(sk.n); g.uv.AddRange(sk.uv); g.d.AddRange(sk.d);
                        foreach (var _ in sk.c) g.c.Add(new Color(.42f, .41f, .39f)); foreach (var t in sk.sub[0]) g.sub[0].Add(o + t);
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        string nm = MeshName(name, look, k); var m = PaketZgrade.ToMesh(gs[k], nm);
                        if (m.subMeshCount > 1 && m.GetIndexCount(1) == 0) m.subMeshCount = 1;
                        PaketZgrade.Save(m, nm);
                    }
                    if (look == 0) log.Append($"{name}: {bb.size.x:F1} x {bb.size.z:F1} x {bb.size.y:F1} m, tris {gs[0].Tris}/{gs[1].Tris}/{gs[2].Tris}; ");
                }
            }
            AssetDatabase.SaveAssets();
            return log.ToString();
        }
        static string MeshName(string model, int look, int lod) => NAME + "_" + model.Split('_')[0].Split('5')[0] + Looks[look].suf + "_lod" + lod;

        // ------------------------------------------------------------------ placements
        [Serializable] public sealed class Placement
        {
            public string id, model, town, note; // footprint id (tile 'tx_tz:i'), model name
            public double cx, cz; public float ax, az; // the footprint's centre and major axis (game, lokacije.py)
            public float mux, muz, mcx, mcz; // the model's silhouette major axis and centre (glTF xz, lokacije.py)
            public int fx = 1, fz = 1; // flip along the major / minor axis (lokacije.py best IoU; both -1 = turned 180°)
            public float iou, s = 1, sy = 1; public int look, variant;
        }
        [Serializable] sealed class PlaceFile { public string note; public List<Placement> placements = new List<Placement>(); }
        static List<Placement> cache; static HashSet<string> replaced;
        public static void Reset() { cache = null; replaced = null; }
        public static List<Placement> Placements() => cache ?? (cache = File.Exists(JSON) ? JsonUtility.FromJson<PlaceFile>(File.ReadAllText(JSON)).placements : new List<Placement>());
        public static bool Replaced(string id)
        {
            if (id == null) return false;
            if (replaced == null) replaced = new HashSet<string>(Placements().Select(p => p.id));
            return replaced.Contains(id);
        }

        /// the model (unity frame of the imported GLB: glTF x negated) -> unity world xz, as a 2x2 matrix + translation
        static (Vector2 c0, Vector2 c1, Vector2 t) Frame(Placement p)
        {
            var u = new Vector2(p.mux, p.muz).normalized; var un = new Vector2(-u.y, u.x);
            var b = new Vector2(p.ax, p.az).normalized; var bn = new Vector2(-b.y, b.x);
            Vector2 F(Vector2 m)
            {
                var q = new Vector2(-m.x, m.y) - new Vector2(p.mcx, p.mcz); // glTF xz
                float l0 = Vector2.Dot(q, u) * p.fx * p.s, l1 = Vector2.Dot(q, un) * p.fz * p.s;
                double gx = p.cx + l0 * b.x + l1 * bn.x, gz = p.cz + l0 * b.y + l1 * bn.y;
                var w = W.U(gx, 0, gz); return new Vector2(w.x, w.z);
            }
            var t = F(Vector2.zero); return (F(Vector2.right) - t, F(Vector2.up) - t, t);
        }

        const float LOD1_AT = 90, LOD2_AT = 350;
        public static string Place(Transform buildings, Func<double, double, double> ground)
        {
            var old = buildings.Find("prijatelj"); if (old) Object.DestroyImmediate(old.gameObject);
            var P = Placements(); if (P.Count == 0) return "prijatelj: no placements";
            var root = new GameObject("prijatelj"); root.transform.SetParent(buildings, false); root.isStatic = true;
            var mats = PaketZgrade.Variants.Select(v => AssetDatabase.LoadAssetAtPath<Material>(PaketZgrade.OUT + NAME + v.suffix + ".mat")).ToArray();
            int n = 0; var sb = new StringBuilder();
            foreach (var p in P)
            {
                int look = Mathf.Clamp(p.look, 0, Looks.Length - 1); var mat = mats[Mathf.Clamp(p.variant, 0, mats.Length - 1)];
                var meshes = Enumerable.Range(0, 3).Select(k => AssetDatabase.LoadAssetAtPath<Mesh>(PaketZgrade.OUT + MeshName(p.model, look, k) + ".asset")).ToArray();
                if (meshes.Any(m => !m) || !mat) { sb.Append(p.id + " missing mesh; "); continue; }
                var (c0, c1, t) = Frame(p);
                float det = c0.x * c1.y - c0.y * c1.x; var a0 = det < 0 ? -c0 : c0; // a rotation once the mirror is taken out
                var go = new GameObject($"{NAME} {p.model} {p.id}"); go.isStatic = true; go.transform.SetParent(root.transform, false);
                // ground: the footprint's highest corner minus a little (the plinth reaches below the model's ground)
                var bounds = meshes[2].bounds; double gmin = 1e9, gmax = -1e9;
                foreach (var (dx, dz) in new[] { (0f, 0f), (-.45f, -.45f), (.45f, -.45f), (.45f, .45f), (-.45f, .45f) })
                {
                    var m = new Vector2(bounds.center.x + dx * bounds.size.x, bounds.center.z + dz * bounds.size.z);
                    var w = t + c0 * m.x + c1 * m.y; var g = W.G(new Vector3(w.x, 0, w.y)); double h = ground(g.x, g.y);
                    gmin = Math.Min(gmin, h); gmax = Math.Max(gmax, h);
                }
                go.transform.localPosition = new Vector3(t.x, (float)(gmax - Math.Min(.6, (gmax - gmin) * .3)), t.y);
                go.transform.localRotation = Quaternion.LookRotation(new Vector3(c1.x, 0, c1.y), Vector3.up);
                go.transform.localScale = new Vector3((det < 0 ? -1 : 1) * p.s, p.sy, p.s);
                var bc = go.AddComponent<BoxCollider>(); bc.center = bounds.center; bc.size = bounds.size;
                var r0 = Rend(go, "lod0", meshes[0], mat, ShadowCastingMode.Off); var r1 = Rend(go, "lod1", meshes[1], mat, ShadowCastingMode.Off);
                var r2 = Rend(go, "lod2", meshes[2], mat, ShadowCastingMode.Off);
                var sh = Rend(go, "sjena", meshes[2], mat, ShadowCastingMode.ShadowsOnly); sh.gameObject.isStatic = false;
                var lg = go.AddComponent<LODGroup>(); float size = Mathf.Max(bounds.size.x, bounds.size.z) * p.s;
                float H(float d) => Mathf.Clamp01(2f * size / (d * 2 * Mathf.Tan(27.5f * Mathf.Deg2Rad)));
                lg.SetLODs(new[] { new LOD(H(LOD1_AT), new Renderer[] { r0 }), new LOD(H(LOD2_AT), new Renderer[] { r1 }), new LOD(0f, new Renderer[] { r2 }) });
                lg.fadeMode = LODFadeMode.None;
                n++;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(buildings.gameObject.scene);
            return $"prijatelj: {n} buildings; " + sb;
        }

        static Renderer Rend(GameObject go, string name, Mesh mesh, Material mat, ShadowCastingMode shadows)
        {
            var c = new GameObject(name); c.isStatic = true; c.transform.SetParent(go.transform, false);
            c.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = c.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = shadows; r.receiveShadows = true;
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
            return r;
        }
    }
}
#endif
