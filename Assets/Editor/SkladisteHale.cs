// Industrial halls from one real warehouse model ("WSE_11", 25 x 25 x 8.55 m, gable roof, three sectional doors on the gable
// front; Marko's download, licence pending: CREDITS.md) instead of the blank procedural boxes on the industrial footprints.
//   Bake()  ("Zgrade: skladišta – ispeci model", only when the model changes): Assets/Models/Paket/Izvor/skladiste-wse11.glb
//           (exported from BalkanDriver assets-src/skladiste-wse11/izvor-skladiste.blend, textures 1024, sign decal dropped)
//           -> per facade look (grey / beige with a concrete plinth / blue-grey / white with a concrete plinth) the model's LOD0, its
//           LOD2 and a closed height-field hull (far level + shadow), one texture array (4 PBR layers + plain) and the
//           Magistrala/Paket material in the pack's 3 tint variants (Skladiste*.mat). -> Assets/Models/Paket/Skladiste*, skladiste-model.json
//   Match() ("Zgrade: skladišta – uparivanje", rebuild step 5a, before "Zgrade: paket (hale, škole)"): the tile footprints of kind
//           industrial / warehouse and the ortofix cadastre halls (kind industrial) that are near-rectangular (>= 85 % of their
//           OBB), 250 m² and up, eaves <= 13 m, not already a pack hall / castle / station / store, not on a model: the model fitted
//           to the OBB (0.6–2.0 per axis), long halls as 2–10 modules side by side, very deep ones 2–5 rows deep (saw-tooth roofs, every door on the road
//           side), the doors towards the nearest carriageway, height 6–10 m from the footprint's eaves, look / tint / mirror
//           varied so that neighbours differ -> Assets/Editor/zgrade-skladista.json
//   Place() at the end of BuildingsFromTiles.Build (World/Buildings/skladista); BuildingsFromTiles skips the replaced footprints.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using V2d = Magistrala.EditorTools.BuildingsFromTiles.Vector2d;

namespace Magistrala.EditorTools
{
    public static class SkladisteHale
    {
        public const string NAME = "Skladiste";
        public const string SRC = PaketZgrade.OUT + "Izvor/skladiste-wse11.glb";
        public const string META = PaketZgrade.OUT + "skladiste-model.json", JSON = "Assets/Editor/zgrade-skladista.json";
        const int TEX = 1024;
        /// the Paket shader's weathering (rain streaks under the eaves, blotches, splash band at the foot): more than the pack halls' .45
        const float DIRT = .8f;

        /// facade looks, baked as vertex colours (linear multipliers): cladding, plinth (null: the brick; else plain concrete), roof, doors
        static readonly (string suf, Color wall, Color? plinth, Color roof, Color door)[] Looks =
        {
            ("_a", new Color(1, 1, 1), null, new Color(1, 1, 1), new Color(1, 1, 1)),
            ("_b", new Color(1.12f, 1.02f, .80f), new Color(.40f, .39f, .36f), new Color(1.05f, 1.03f, 1f), new Color(1, 1, 1)),
            ("_c", new Color(.78f, .90f, 1.10f), null, new Color(.92f, .93f, .95f), new Color(.85f, .92f, 1.05f)),
            ("_d", new Color(1.28f, 1.27f, 1.22f), new Color(.30f, .30f, .29f), new Color(1.12f, 1.12f, 1.12f), new Color(1, 1, 1)),
        };

        // ------------------------------------------------------------------ bake
        enum Role { Wall, Plinth, Roof, Door, Other }
        sealed class Src { public Material mat; public Role role; public int layer; public Color col; }

        static Role RoleOf(string n)
        {
            n = n.ToLowerInvariant();
            if (n.Contains("corrugated_pvc")) return Role.Wall;
            if (n.Contains("brick")) return Role.Plinth;
            if (n.Contains("corrugated plates")) return Role.Roof;
            if (n.Contains("metal tiles")) return Role.Door;
            return Role.Other;
        }
        static Texture Tex(Material m, string p) => m.HasProperty(p) ? m.GetTexture(p) : null;

        /// a texture's pixels at size x size (sRGB textures keep their encoded values)
        static Color32[] Pix(Texture t, int size, bool srgb, Color32 fb)
        {
            var px = new Color32[size * size];
            if (!t) { for (int i = 0; i < px.Length; i++) px[i] = fb; return px; }
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            Graphics.Blit(t, rt);
            var o = new Texture2D(size, size, TextureFormat.RGBA32, false, !srgb); var a = RenderTexture.active; RenderTexture.active = rt;
            o.ReadPixels(new Rect(0, 0, size, size), 0, 0); o.Apply(); RenderTexture.active = a; px = o.GetPixels32();
            Object.DestroyImmediate(o); RenderTexture.ReleaseTemporary(rt);
            return px;
        }
        static Color MeanLin(Color32[] px) { double r = 0, g = 0, b = 0; foreach (var p in px) { var c = ((Color)p).linear; r += c.r; g += c.g; b += c.b; } return new Color((float)(r / px.Length), (float)(g / px.Length), (float)(b / px.Length)); }

        /// the model's parts of one LOD node (Skladiste_LOD0..3), the role of each kept in roleOf
        static List<PaketZgrade.Part> Parts(GameObject inst, string lod, Dictionary<Material, Src> src, Dictionary<PaketZgrade.Part, Role> roleOf, Func<Material, Src> reg)
        {
            var res = new List<PaketZgrade.Part>();
            foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true))
            {
                bool mine = false; for (var t = r.transform; t; t = t.parent) if (t.name.EndsWith(lod)) { mine = true; break; }
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf ? mf.sharedMesh : null; if (!mine || !mesh) continue;
                var M = r.localToWorldMatrix; bool flip = M.determinant < 0; var NM = M.inverse.transpose;
                var V = mesh.vertices; var N = mesh.normals; var UV = mesh.uv; var mats = r.sharedMaterials;
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    var mat = mats[Math.Min(sm, mats.Length - 1)]; if (!mat) continue;
                    var s = reg(mat); var tr = mesh.GetTriangles(sm); if (tr.Length == 0) continue;
                    var p = new PaketZgrade.Part { v = new Vector3[tr.Length], n = new Vector3[tr.Length], uv = new Vector2[tr.Length], tri = new int[tr.Length] };
                    for (int i = 0; i < tr.Length; i += 3)
                    {
                        int[] ix = { tr[i], tr[i + (flip ? 2 : 1)], tr[i + (flip ? 1 : 2)] };
                        for (int k = 0; k < 3; k++)
                        {
                            p.v[i + k] = M.MultiplyPoint3x4(V[ix[k]]); p.n[i + k] = N.Length > 0 ? ((Vector3)(NM * (Vector4)N[ix[k]])).normalized : Vector3.up;
                            p.uv[i + k] = UV.Length > 0 ? UV[ix[k]] : Vector2.zero; p.tri[i + k] = i + k;
                        }
                        p.area += Vector3.Cross(p.v[i + 1] - p.v[i], p.v[i + 2] - p.v[i]).magnitude * .5f;
                    }
                    p.b = new Bounds(p.v[0], Vector3.zero); foreach (var q in p.v) p.b.Encapsulate(q);
                    p.lay = new PaketZgrade.Lay { layer = s.layer, tint = s.col, tiling = Vector2.one, scale = 1, gloss = 1 };
                    roleOf[p] = s.role; res.Add(p);
                }
            }
            return res;
        }

        /// the parts in a look: vertex colour per role, the plinth as plain concrete in two looks
        static List<PaketZgrade.Part> InLook(List<PaketZgrade.Part> parts, Dictionary<PaketZgrade.Part, Role> roleOf, int look)
        {
            var L = Looks[look]; var res = new List<PaketZgrade.Part>();
            foreach (var p in parts)
            {
                var role = roleOf[p]; var lay = p.lay; Color k = Color.white; int layer = lay.layer;
                if (role == Role.Wall) k = L.wall; else if (role == Role.Roof) k = L.roof; else if (role == Role.Door) k = L.door;
                Color tint = lay.tint * k; tint.a = 1;
                if (role == Role.Plinth && L.plinth.HasValue) { layer = 0; tint = L.plinth.Value; }
                res.Add(new PaketZgrade.Part { v = p.v, n = p.n, uv = p.uv, tri = p.tri, area = p.area, b = p.b,
                    lay = new PaketZgrade.Lay { layer = layer, tint = tint, tiling = Vector2.one, scale = 1, gloss = 1 } });
            }
            return res;
        }

        [Serializable] sealed class MetaFile { public PaketZgrade.ModelMeta model; public string[] looks; public string note; }

        [MenuItem("Magistrala/Zgrade: skladišta – ispeci model")]
        public static void BakeMenu() => Debug.Log("[Magistrala] skladišta: " + Bake());

        public static string Bake()
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(SRC); if (!pf) return "missing " + SRC;
            var inst = (GameObject)Object.Instantiate(pf); inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); inst.transform.localScale = Vector3.one;
            var log = new StringBuilder();
            try
            {
                PaketZgrade.ResetLayers(); // layer 0: plain (vertex colour only)
                var layers = PaketZgrade.layers; var texOf = new List<Material>();
                var src = new Dictionary<Material, Src>(); var roleOf = new Dictionary<PaketZgrade.Part, Role>();
                Src Reg(Material m)
                {
                    if (src.TryGetValue(m, out var s)) return s;
                    var role = RoleOf(m.name); var bt = Tex(m, "baseColorTexture");
                    Color f = m.HasProperty("baseColorFactor") ? m.GetColor("baseColorFactor") : Color.white; // linear (glTF)
                    s = new Src { mat = m, role = role, col = new Color(f.r, f.g, f.b, 1) };
                    string n = m.name.ToLowerInvariant();
                    if (role != Role.Other && bt) { s.layer = layers.Count; layers.Add(new PaketZgrade.LayerSrc()); texOf.Add(m); }
                    else if (n.Contains("glass")) { s.layer = 0; s.col = new Color(.36f, .42f, .46f).linear * .7f; }
                    else { s.layer = 0; if (bt) s.col *= MeanLin(Pix(bt, 64, true, new Color32(128, 128, 128, 255))); s.col.a = 1; }
                    return src[m] = s;
                }
                var l0 = Parts(inst, "LOD0", src, roleOf, Reg); var l1 = Parts(inst, "LOD2", src, roleOf, Reg);
                if (l0.Count == 0 || l1.Count == 0) return "no LOD0 / LOD2 meshes in " + SRC;
                // the texture layers: albedo (sRGB) and normal (x, y; b = 255: opaque); gloss from the roughness channel
                var alb = new List<Color32[]> { Pix(null, TEX, true, new Color32(255, 255, 255, 255)) }; var nor = new List<Color32[]> { Pix(null, TEX, false, new Color32(128, 128, 255, 255)) };
                layers[0].mean = Color.white; layers[0].gloss = .25f;
                for (int i = 0; i < texOf.Count; i++)
                {
                    var m = texOf[i]; var a = Pix(Tex(m, "baseColorTexture"), TEX, true, new Color32(255, 255, 255, 255));
                    var nn = Pix(Tex(m, "normalTexture"), TEX, false, new Color32(128, 128, 255, 255));
                    var mr = Tex(m, "metallicRoughnessTexture"); float rf = m.HasProperty("roughnessFactor") ? m.GetFloat("roughnessFactor") : 1;
                    float rough = rf; if (mr) { var q = Pix(mr, 64, false, new Color32(0, 200, 0, 255)); rough *= (float)q.Average(c => c.g / 255.0); }
                    for (int k = 0; k < nn.Length; k++) nn[k] = new Color32(nn[k].r, nn[k].g, 255, 255);
                    for (int k = 0; k < a.Length; k++) a[k].a = 255;
                    var L = layers[i + 1]; L.mean = MeanLin(a); L.gloss = Mathf.Clamp(1 - rough, .05f, .7f);
                    alb.Add(a); nor.Add(nn);
                    log.Append($"layer {i + 1} {m.name}: mean {L.mean}, gloss {L.gloss:F2}, normal mean ({nn.Average(c => c.r):F0},{nn.Average(c => c.g):F0}); ");
                }
                var aA = PaketZgrade.Strip(alb, TEX, true, PaketZgrade.OUT + "skladiste_albedo.jpg", 90);
                var aN = PaketZgrade.Strip(nor, TEX, false, PaketZgrade.OUT + "skladiste_normal.jpg", 92);
                foreach (var (suf, tint) in PaketZgrade.Variants) PaketZgrade.Mat(NAME + suf, false, aA, aN, tint);
                // the bounds and footprint (cladding + plinth up to 1.5 m; the bollards in front stay out of it); front = the doors' side
                var bb = l0[0].b; foreach (var p in l0) bb.Encapsulate(p.b);
                float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
                foreach (var p in l0) if (roleOf[p] == Role.Wall || roleOf[p] == Role.Plinth) foreach (var v in p.v) if (v.y < bb.min.y + 1.5f) { x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); z0 = Mathf.Min(z0, v.z); z1 = Mathf.Max(z1, v.z); }
                var c = new Vector2((x0 + x1) / 2, (z0 + z1) / 2); Vector2 d = Vector2.zero; float da = 0;
                foreach (var p in l0) if (roleOf[p] == Role.Door) for (int t = 0; t < p.v.Length; t += 3)
                        { float ar = Vector3.Cross(p.v[t + 1] - p.v[t], p.v[t + 2] - p.v[t]).magnitude * .5f; var ct = (p.v[t] + p.v[t + 1] + p.v[t + 2]) / 3; d += new Vector2(ct.x, ct.z) * ar; da += ar; }
                d = d / Mathf.Max(1e-4f, da) - c;
                var front = Mathf.Abs(d.x) > Mathf.Abs(d.y) ? new Vector2(Mathf.Sign(d.x), 0) : new Vector2(0, Mathf.Sign(d.y));
                var ax = new Vector2(Mathf.Abs(front.y), Mathf.Abs(front.x));
                float len = ax.x > .5f ? x1 - x0 : z1 - z0, wid = ax.x > .5f ? z1 - z0 : x1 - x0;
                var meta = new PaketZgrade.ModelMeta { name = NAME, hall = true, cx = c.x, cz = c.y, len = len, wid = wid, ax = ax.x, az = ax.y, height = bb.size.y, frontX = front.x, frontZ = front.y, layers = layers.Count };
                for (int look = 0; look < Looks.Length; look++)
                {
                    var p0 = InLook(l0, roleOf, look); var p1 = InLook(l1, roleOf, look);
                    var g0 = new PaketZgrade.Geo(); var g1 = new PaketZgrade.Geo();
                    foreach (var p in p0) PaketZgrade.Emit(g0, p, bb.min.y, DIRT);
                    foreach (var p in p1) PaketZgrade.Emit(g1, p, bb.min.y, DIRT);
                    var g2 = PaketZgrade.Hull(p0, bb, 0, out float fill);
                    var sk = PaketZgrade.Hull(p0, bb, 0, out _, true); // the plinth below the ground line (sloping ground)
                    foreach (var g in new[] { g0, g1 })
                    {
                        int o = g.v.Count; g.v.AddRange(sk.v); g.n.AddRange(sk.n); g.uv.AddRange(sk.uv); g.d.AddRange(sk.d);
                        foreach (var _ in sk.c) g.c.Add(new Color(.42f, .41f, .39f)); foreach (var t in sk.sub[0]) g.sub[0].Add(o + t);
                    }
                    string nm = NAME + Looks[look].suf;
                    PaketZgrade.Save(One(PaketZgrade.ToMesh(g0, nm + "_lod0")), nm + "_lod0"); PaketZgrade.Save(One(PaketZgrade.ToMesh(g1, nm + "_lod1")), nm + "_lod1");
                    PaketZgrade.Save(One(PaketZgrade.ToMesh(g2, nm + "_lod2")), nm + "_lod2");
                    if (look == 0) { meta.tris0 = g0.Tris; meta.tris1 = g1.Tris; meta.tris2 = g2.Tris; meta.fill = fill; }
                }
                File.WriteAllText(META, JsonUtility.ToJson(new MetaFile { model = meta, looks = Looks.Select(l => l.suf).ToArray(), note = "SkladisteHale.Bake: model frame (unity xz), front = the doors' gable" }, true));
                AssetDatabase.ImportAsset(META); AssetDatabase.SaveAssets();
                log.Append($"\n{NAME}: {len:F1} x {wid:F1} x {bb.size.y:F2} m, front ({front.x},{front.y}), tris {meta.tris0}/{meta.tris1}/{meta.tris2}, {layers.Count} layers, {Looks.Length} looks x {PaketZgrade.Variants.Length} tints");
            }
            finally { Object.DestroyImmediate(inst); }
            return log.ToString();
        }
        static Mesh One(Mesh m) { if (m.subMeshCount > 1 && m.GetIndexCount(1) == 0) m.subMeshCount = 1; return m; }

        public static PaketZgrade.ModelMeta Meta() => File.Exists(META) ? JsonUtility.FromJson<MetaFile>(File.ReadAllText(META)).model : null;

        // ------------------------------------------------------------------ matching
        [Serializable] public sealed class Placement
        {
            public string id, kind; public double gx, gz; // OBB centre (game)
            public float tx, tz, fx, fz; // module row axis, front (unity xz)
            public int n = 1, rows = 1, look, variant; public bool mirror;
            public float sx, sz, sy, len, wid, h, area, rect, road; // per-module scale (row, depth, height), the OBB, eaves, front carriageway distance
        }
        [Serializable] sealed class PlaceFile { public string note; public List<Placement> placements = new List<Placement>(); }

        static List<Placement> cache; static HashSet<string> replaced;
        public static void Reset() { cache = null; replaced = null; }
        public static List<Placement> Placements()
        {
            if (cache != null) return cache;
            return cache = File.Exists(JSON) ? JsonUtility.FromJson<PlaceFile>(File.ReadAllText(JSON)).placements : new List<Placement>();
        }
        /// castles, fuel stations and stores keep their footprints (they may have been added after the matching)
        static bool Active(Placement p) => !Kasteli.ExcludedTile(p.id) && !Benzinske.SkipTile(p.id) && !PaketZgrade.Replaced(p.id);
        /// the footprint ids (tile 'tx_tz:i', cadastre 'kat:<id>') a hall replaces: BuildingsFromTiles skips them
        public static bool Replaced(string id)
        {
            if (id == null) return false;
            if (replaced == null) { replaced = new HashSet<string>(); foreach (var p in Placements()) if (Active(p)) replaced.Add(p.id); }
            return replaced.Contains(id);
        }

        public const double BIG_HOUSE_AREA = 600, BIG_HOUSE_EAVES = 9.5;
        public const float SMIN = .6f, SMAX = 2f, HMIN = 6, HMAX = 10, MIN_AREA = 250, MIN_RECT = .85f, MAX_EAVES = 13;
        static readonly string[] HallKinds = { "industrial", "warehouse" };

        [MenuItem("Magistrala/Zgrade: skladišta – uparivanje")]
        public static void MatchMenu() => Debug.Log("[Magistrala] skladišta: " + Match());

        public static string Match()
        {
            var sw = Stopwatch.StartNew();
            var m = Meta(); if (m == null) return "no " + META + ": bake first";
            var models = WorldData.Models();
            var rects = new List<double[]>();
            var mb = MiniJson.O(MiniJson.Parse(File.ReadAllText(W.REGION + "model-buildings.json")));
            foreach (var o in MiniJson.L(mb["objects"]))
            {
                var d = MiniJson.O(o); if (!d.ContainsKey("w") || !d.ContainsKey("l")) continue;
                rects.Add(new[] { MiniJson.D(d["x"]), MiniJson.D(d["z"]), MiniJson.D(MiniJson.G(d, "a") ?? 0.0), MiniJson.D(d["w"]), MiniJson.D(d["l"]) });
            }
            Yards.Begin(models, rects); OrthoRoofs.Reset(); KatastarZgrade.Reset(); BuildingFloors.Begin(); PaketZgrade.ResetReplacements(); Reset();
            var cands = new List<(string id, string kind, List<V2d> P, double h)>(); int why0 = 0; var kinds = new Dictionary<string, int>();
            // the footprints exactly as BuildingsFromTiles.Build sees them (cadastre / orthophoto shifts)
            for (int tz = WorldBuilder.TZ0; tz <= WorldBuilder.TZ1; tz++)
                for (int tx = WorldBuilder.TX0; tx <= WorldBuilder.TX1; tx++)
                {
                    var tile = Tiles.Get(tx, tz); if (tile?.buildingsJson == null) continue;
                    var list = MiniJson.L(MiniJson.Parse(tile.buildingsJson));
                    for (int bi = 0; bi < list.Count; bi++)
                    {
                        var b = MiniJson.O(list[bi]); string kind = (string)MiniJson.G(b, "kind") ?? "house";
                        kinds[kind] = (kinds.TryGetValue(kind, out var kc) ? kc : 0) + 1;
                        // OSM 'building=yes' halls come as houses: big (>= 600 m²), low (eaves <= 9.5 m), outside the old cores, no pitched roof on the photo
                        bool bigHouse = kind == "house" && MiniJson.D(MiniJson.G(b, "h") ?? 7.0) <= BIG_HOUSE_EAVES;
                        if (!HallKinds.Contains(kind) && !bigHouse) continue;
                        var pts = MiniJson.L(b["pts"]); var P = new List<V2d>();
                        foreach (var p in pts) { var q = MiniJson.L(p); P.Add(new V2d(MiniJson.D(q[0]), MiniJson.D(q[1]))); }
                        if (P.Count > 1 && P[0].x == P[P.Count - 1].x && P[0].z == P[P.Count - 1].z) P.RemoveAt(P.Count - 1);
                        if (P.Count < 3) continue;
                        double ox = P.Average(p => p.x), oz = P.Average(p => p.z); string id = $"{tx}_{tz}:{bi}";
                        var rec = OrthoRoofs.Get(tx, tz, bi, ox, oz); var km = KatastarZgrade.ShiftOf(id, ox, oz);
                        if (km != null) for (int i = 0; i < P.Count; i++) P[i] = new V2d(P[i].x + km.dx, P[i].z + km.dz);
                        else if (rec != null && (rec.shx != 0 || rec.shz != 0))
                        {
                            double before = 1e9, after = 1e9;
                            foreach (var p in P) { before = Math.Min(before, Yards.Clear(p.x, p.z).clear); after = Math.Min(after, Yards.Clear(p.x + rec.shx, p.z + rec.shz).clear); }
                            if (after >= Math.Min(before, .5)) for (int i = 0; i < P.Count; i++) P[i] = new V2d(P[i].x + rec.shx, P[i].z + rec.shz);
                        }
                        double h = BuildingFloors.Height(id, b, MiniJson.D(MiniJson.G(b, "h") ?? 7.0), out _, out _);
                        if (bigHouse)
                        {
                            double ar = 0; for (int i = 0; i < P.Count; i++) { var a = P[i]; var c = P[(i + 1) % P.Count]; ar += a.x * c.z - c.x * a.z; }
                            if (Math.Abs(ar) / 2 < BIG_HOUSE_AREA || h > BIG_HOUSE_EAVES || BuildingsFromTiles.InCore(ox, oz)) continue;
                            // a pitched (tiled) roof on the orthophoto: a residential block, not a hall
                            if (rec != null && (rec.decide == 1 || rec.hasRoof)) { why0++; continue; }
                        }
                        cands.Add((id, kind, P, h));
                    }
                }
            int nKat = 0;
            foreach (var a in KatastarZgrade.Adds())
            {
                if (a.kind != "industrial") continue;
                bool road = false; foreach (var p in a.P) if (Yards.Clear(p.x, p.z).clear < .8) { road = true; break; }
                if (road) continue;
                cands.Add(("kat:" + a.id, "katastar", a.P, a.h)); nKat++;
            }
            var roads = StreetsBuilder.Carriageways();
            var res = new PlaceFile { note = "SkladisteHale.Match: the warehouse model on industrial footprints (game OBB centre; unity xz row axis t, front f; n modules; per-module scale sx row, sz depth, sy height)" };
            var why = new Dictionary<string, int> { { "big house with a pitched roof", why0 } }; void No(string k) => why[k] = (why.TryGetValue(k, out var v) ? v : 0) + 1;
            foreach (var (id, kind, P, h) in cands)
            {
                double cx = P.Average(p => p.x), cz = P.Average(p => p.z);
                if (PaketZgrade.Replaced(id)) { No("pack hall"); continue; }
                if (Kasteli.Excluded(P, cx, cz, id) || Benzinske.SkipTile(id)) { No("castle / station / store"); continue; }
                if (WorldData.FootDist(models, cx, cz) < 3 || P.Any(p => WorldData.FootDist(models, p.x, p.z) < 1.5)) { No("on a model"); continue; }
                double area = 0; for (int i = 0; i < P.Count; i++) { var a = P[i]; var c = P[(i + 1) % P.Count]; area += a.x * c.z - c.x * a.z; } area = Math.Abs(area) / 2;
                if (area < MIN_AREA) { No("small"); continue; }
                if (h > MAX_EAVES) { No("tall (office block)"); continue; }
                var (oc, oa, L, Wd) = PaketZgrade.Obb(P.Select(p => { var u = W.U(p.x, 0, p.z); return new Vector2(u.x, u.z); }));
                float rect = (float)(area / (L * Wd)); if (rect < MIN_RECT) { No("odd shape"); continue; }
                var A = oa.normalized; var S = new Vector2(-A.y, A.x);
                // (a) modules side by side along the long axis, doors on a long side; (b) one module turned, doors on a short side
                // very deep halls (deeper than one module can stretch): 2-5 rows of modules behind each other, the doors of the back rows hidden
                (int n, float sl, float sd, float err, int rows) Fit(float row, float depth, int nMax, int rMax)
                {
                    (int, float, float, float, int) best = (0, 0, 0, 1e9f, 1);
                    for (int r = 1; r <= rMax; r++)
                        for (int k = 1; k <= nMax; k++)
                        {
                            float sl = row / (k * m.len), sd = depth / (r * m.wid);
                            if (sl < SMIN || sl > SMAX || sd < SMIN || sd > SMAX || sl / sd < .55f || sl / sd > 1.8f) continue;
                            float e = Mathf.Abs(Mathf.Log(sl)) + Mathf.Abs(Mathf.Log(sd)) + .03f * (k - 1) + .05f * (r - 1);
                            if (e < best.Item4) best = (k, sl, sd, e, r);
                        }
                    return best;
                }
                var fa = Fit(L, Wd, 10, Wd > SMAX * m.wid ? 5 : 1); var fb = Fit(Wd, L, 1, 1);
                if (fa.n == 0 && fb.n == 0) { No("no fit"); continue; }
                var cu = new Vector3(oc.x, 0, oc.y);
                // the nearest carriageway edge from the middle of each wall (all carriageways: Yards' grid only knows the near ones)
                double Cl(Vector2 d, float off)
                {
                    var g = W.G(cu + new Vector3(d.x, 0, d.y) * off); double best = 1e9;
                    foreach (var r in roads)
                    {
                        if (Math.Abs(r.ax - g.x) > 300 && Math.Abs(r.bx - g.x) > 300 || Math.Abs(r.az - g.y) > 300 && Math.Abs(r.bz - g.y) > 300) continue;
                        double vx = r.bx - r.ax, vz = r.bz - r.az, L2 = vx * vx + vz * vz, t = L2 > 0 ? Math.Max(0, Math.Min(1, ((g.x - r.ax) * vx + (g.y - r.az) * vz) / L2)) : 0;
                        double dx = r.ax + t * vx - g.x, dz = r.az + t * vz - g.y; best = Math.Min(best, Math.Sqrt(dx * dx + dz * dz) - r.hw);
                    }
                    return best;
                }
                double sP = Cl(S, Wd / 2), sM = Cl(-S, Wd / 2), aP = Cl(A, L / 2), aM = Cl(-A, L / 2);
                double sideBest = Math.Min(sP, sM), endBest = Math.Min(aP, aM);
                bool useB = fb.n > 0 && (fa.n == 0 || endBest < sideBest - 2);
                var pl = new Placement { id = id, kind = kind, h = (float)h, area = (float)area, rect = rect, len = L, wid = Wd };
                var gc = W.G(cu); pl.gx = gc.x; pl.gz = gc.y;
                if (!useB) { pl.tx = A.x; pl.tz = A.y; var f = sP <= sM ? S : -S; pl.fx = f.x; pl.fz = f.y; pl.n = fa.n; pl.rows = fa.rows; pl.sx = fa.sl; pl.sz = fa.sd; pl.road = (float)sideBest; }
                else { pl.tx = S.x; pl.tz = S.y; var f = aP <= aM ? A : -A; pl.fx = f.x; pl.fz = f.y; pl.n = 1; pl.sx = fb.sl; pl.sz = fb.sd; pl.road = (float)endBest; }
                pl.sy = Mathf.Clamp((float)h + 2.5f, HMIN, HMAX) / m.height;
                res.placements.Add(pl);
            }
            // looks: by position, then changed until no hall within 90 m has the same look and tint
            var done = new List<Placement>();
            foreach (var p in res.placements.OrderBy(q => q.gx).ThenBy(q => q.gz))
            {
                p.mirror = Hash(p.gx, p.gz) < .5;
                int l0 = (int)(Hash(p.gx + 3, p.gz) * Looks.Length) % Looks.Length, v0 = (int)(Hash(p.gx + 7, p.gz) * PaketZgrade.Variants.Length) % PaketZgrade.Variants.Length;
                for (int t = 0; t < Looks.Length * PaketZgrade.Variants.Length; t++)
                {
                    p.look = (l0 + t) % Looks.Length; p.variant = (v0 + t / Looks.Length) % PaketZgrade.Variants.Length;
                    if (!done.Any(q => q.look == p.look && q.variant == p.variant && (q.gx - p.gx) * (q.gx - p.gx) + (q.gz - p.gz) * (q.gz - p.gz) < 90 * 90)) break;
                }
                done.Add(p);
            }
            File.WriteAllText(JSON, JsonUtility.ToJson(res, true)); AssetDatabase.ImportAsset(JSON); Reset();
            int units = res.placements.Sum(p => p.n * Math.Max(1, p.rows));
            return $"{res.placements.Count} halls ({units} modules; {res.placements.Count(p => p.id.StartsWith("kat:"))} cadastre) of {cands.Count} candidates ({nKat} cadastre); " +
                   $"doors within 40 m of a carriageway {res.placements.Count(p => p.road <= 40)}, by kind: " + string.Join(", ", res.placements.GroupBy(p => p.kind).Select(g => g.Key + " " + g.Count())) + "; skipped: " + string.Join(", ", why.Select(kv => kv.Key + " " + kv.Value)) +
                   "; tile kinds: " + string.Join(", ", kinds.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)) + $"; {sw.ElapsedMilliseconds / 1000.0:F1} s";
        }
        static double Hash(double x, double z) { double v = Math.Sin(x * 12.9898 + z * 78.233) * 43758.5453; return v - Math.Floor(v); }

        // ------------------------------------------------------------------ door aprons
        public const float APRON_MIN = 5, APRON_MAX = 12;
        /// the paved apron in front of each hall's doors (the row's width + 1 m, from the wall out to 1 m short of the carriageway,
        /// 5–12 m): GroundCover surfaces 'orto-asfalt' / 'orto-beton' (2 m cells, draped and dropped like the ortofix yards; no grass,
        /// no trees there: GroundCover.Hard). Built by "Rekviziti: postavi"; grass / trees follow "Grafika: detalji terena",
        /// "Vegetacija: očisti".
        public static List<GroundCover.Surf> Aprons()
        {
            var res = new List<GroundCover.Surf>(); var m = Meta(); if (m == null) return res;
            foreach (var p in Placements())
            {
                if (!Active(p)) continue;
                var c = W.U(p.gx, 0, p.gz); var T = new Vector3(p.tx, 0, p.tz).normalized; var F = new Vector3(p.fx, 0, p.fz).normalized;
                float row = p.n * m.len * p.sx + 1, wall = m.wid * p.sz * Math.Max(1, p.rows) / 2, depth = Mathf.Clamp(p.road - 1, APRON_MIN, APRON_MAX);
                int nu = Mathf.Max(1, Mathf.CeilToInt(row / 2)), nd = Mathf.Max(1, Mathf.CeilToInt(depth / 2));
                var v = new List<double>(); var t = new List<int>();
                for (int j = 0; j <= nd; j++)
                    for (int i = 0; i <= nu; i++)
                    { var q = W.G(c + T * (-row / 2 + row * i / nu) + F * (wall + .05f + depth * j / nd)); v.Add(q.x); v.Add(q.y); }
                for (int j = 0; j < nd; j++)
                    for (int i = 0; i < nu; i++)
                    {
                        int a = j * (nu + 1) + i, b = a + 1, d = a + nu + 1, e = d + 1;
                        t.AddRange(new[] { a, d, e, a, e, b });
                    }
                res.Add(new GroundCover.Surf { k = Hash(p.gx + 11, p.gz) < .55 ? "orto-beton" : "orto-asfalt", v = v.ToArray(), t = t.ToArray() });
            }
            return res;
        }

        // ------------------------------------------------------------------ placement
        const float LOD1_AT = 90, LOD2_AT = 350; // as PaketZgrade (chase camera fov 55, lodBias 2)

        public static string Place(Transform buildings, Func<double, double, double> ground)
        {
            var old = buildings.Find("skladista"); if (old) Object.DestroyImmediate(old.gameObject);
            var sw = Stopwatch.StartNew();
            var P = Placements(); var m = Meta(); if (P.Count == 0 || m == null) return "skladišta: no placements";
            var root = new GameObject("skladista"); root.transform.SetParent(buildings, false); root.isStatic = true;
            var meshes = new Mesh[Looks.Length, 3];
            for (int l = 0; l < Looks.Length; l++) for (int k = 0; k < 3; k++) meshes[l, k] = AssetDatabase.LoadAssetAtPath<Mesh>(PaketZgrade.OUT + NAME + Looks[l].suf + "_lod" + k + ".asset");
            var mats = PaketZgrade.Variants.Select(v => AssetDatabase.LoadAssetAtPath<Material>(PaketZgrade.OUT + NAME + v.suffix + ".mat")).ToArray();
            var mF = new Vector3(m.frontX, 0, m.frontZ).normalized; var mc = new Vector3(m.cx, 0, m.cz); var Ri = Quaternion.Inverse(Quaternion.LookRotation(mF, Vector3.up));
            int n = 0, units = 0; long tris = 0;
            foreach (var p in P)
            {
                if (!Active(p)) continue;
                int look = Mathf.Clamp(p.look, 0, Looks.Length - 1); var mat = mats[Mathf.Clamp(p.variant, 0, mats.Length - 1)];
                if (!meshes[look, 0] || !meshes[look, 1] || !meshes[look, 2] || !mat) continue;
                var c = W.U(p.gx, 0, p.gz); var T = new Vector3(p.tx, 0, p.tz).normalized; var F = new Vector3(p.fx, 0, p.fz).normalized;
                var go = new GameObject($"{NAME} {p.id}"); go.isStatic = true; go.transform.SetParent(root.transform, false);
                float ul = m.len * p.sx, uw = m.wid * p.sz;
                int rows = Math.Max(1, p.rows);
                for (int j = 0; j < rows; j++)
                for (int i = 0; i < p.n; i++)
                {
                    var uc = c + T * ((i - (p.n - 1) / 2f) * ul) + F * (((rows - 1) / 2f - j) * uw);
                    double gmin = 1e9, gmax = -1e9;
                    foreach (var (da, dc) in new[] { (-.5f, -.5f), (.5f, -.5f), (.5f, .5f), (-.5f, .5f), (0f, 0f) })
                    { var g2 = W.G(uc + T * (da * ul) + F * (dc * uw)); double hh = ground(g2.x, g2.y); gmin = Math.Min(gmin, hh); gmax = Math.Max(gmax, hh); }
                    var unit = new GameObject("u" + j + "_" + i); unit.isStatic = true; unit.transform.SetParent(go.transform, false);
                    unit.transform.localPosition = new Vector3(uc.x, (float)(gmax - Math.Min(.6, (gmax - gmin) * .3)), uc.z);
                    unit.transform.localRotation = Quaternion.LookRotation(F, Vector3.up);
                    unit.transform.localScale = new Vector3(p.sx, p.sy, p.sz);
                    var bc = unit.AddComponent<BoxCollider>(); bc.center = new Vector3(0, m.height / 2, 0); bc.size = new Vector3(m.len, m.height, m.wid);
                    // neighbours in a row alternate the mirror (doors / office end on the other side)
                    var mir = new GameObject("m"); mir.isStatic = true; mir.transform.SetParent(unit.transform, false);
                    mir.transform.localScale = new Vector3(p.mirror ^ ((i + j) % 2 == 1) ? -1 : 1, 1, 1);
                    var mg = new GameObject("model"); mg.isStatic = true; mg.transform.SetParent(mir.transform, false);
                    mg.transform.localRotation = Ri; mg.transform.localPosition = Ri * -mc;
                    var r0 = Rend(mg, "lod0", meshes[look, 0], mat, ShadowCastingMode.Off); var r1 = Rend(mg, "lod1", meshes[look, 1], mat, ShadowCastingMode.Off);
                    var r2 = Rend(mg, "lod2", meshes[look, 2], mat, ShadowCastingMode.Off);
                    var sh = Rend(mg, "hull", meshes[look, 2], mat, ShadowCastingMode.ShadowsOnly); sh.gameObject.isStatic = false;
                    var lg = unit.AddComponent<LODGroup>();
                    float size = Mathf.Max(ul, uw);
                    float H(float d) => Mathf.Clamp01(2f * size / (d * 2 * Mathf.Tan(27.5f * Mathf.Deg2Rad)));
                    lg.SetLODs(new[] { new LOD(H(LOD1_AT), new Renderer[] { r0 }), new LOD(H(LOD2_AT), new Renderer[] { r1 }), new LOD(0f, new Renderer[] { r2 }) });
                    lg.fadeMode = LODFadeMode.None;
                    units++; tris += m.tris0;
                }
                n++;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(buildings.gameObject.scene);
            return $"skladišta: {n} halls ({units} modules, LOD0 {tris / 1000}k tris), {sw.ElapsedMilliseconds} ms";
        }

        static Renderer Rend(GameObject go, string name, Mesh mesh, Material mat, ShadowCastingMode shadows)
        {
            var c = new GameObject(name); c.isStatic = true; c.transform.SetParent(go.transform, false);
            c.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = c.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = shadows; r.receiveShadows = true;
            // no static batching: one mesh per look, shared by every module (SRP batcher)
            GameObjectUtility.SetStaticEditorFlags(c, StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
            return r;
        }
    }
}
#endif
