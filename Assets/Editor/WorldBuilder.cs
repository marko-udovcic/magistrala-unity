// Builds the Magistrala probe world from the web game's data (see WorldData.cs for the coordinate mapping):
//   Roads()    – the owner's junction / road-tile GLBs (01 … 05 + d01–d21 + 47) placed like ui/ModelJunctions2.tsx
//   Terrain()  – Unity terrains from tiles/*.bin heights, lowered under / blended around the models like modelTerrain()
//   Trees(), TileBuildings(), Sea()
// Run: Magistrala.EditorTools.WorldBuilder.BuildAll() (menu Magistrala/Build world).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.EditorTools
{
    public static class WorldBuilder
    {
        public const string GEN = "Assets/Generated";
        // core terrain tiles (2 m heightmap) and the backdrop ring (8 m)
        // (TX0 −10: mag-11-19 old road / link roads / 42 reach game x −9600; the 2 m core must hold them, ModelTerrain fits it to the models)
        public const int TX0 = -10, TX1 = -1, TZ0 = -7, TZ1 = -5;
        public const int BX0 = -11, BX1 = 2, BZ0 = -9, BZ1 = -3;
        public const float YMIN = -40, YSIZE = 900;

        [MenuItem("Magistrala/Build world")]
        public static void BuildAll()
        {
            Roads(); Terrain(); Trees(); TileBuildings(); Sea();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        static void Dir(string p) { if (!AssetDatabase.IsValidFolder(p)) { var parent = Path.GetDirectoryName(p).Replace('\\', '/'); Dir(parent); AssetDatabase.CreateFolder(parent, Path.GetFileName(p)); } }

        public static GameObject Root(string name)
        {
            var world = GameObject.Find("World") ?? new GameObject("World");
            var t = world.transform.Find(name);
            if (t) UnityEngine.Object.DestroyImmediate(t.gameObject);
            var go = new GameObject(name); go.transform.SetParent(world.transform, false); go.isStatic = true;
            return go;
        }

        static void Save(UnityEngine.Object o, string path)
        {
            var old = AssetDatabase.LoadMainAssetAtPath(path);
            if (old != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(o, path);
        }

        // ------------------------------------------------------------------ materials
        public static Texture2D Tex(string name, bool normal = false)
        {
            string p = "Assets/Textures/" + name;
            var imp = AssetImporter.GetAtPath(p) as TextureImporter;
            if (imp != null)
            {
                bool dirty = false;
                if (normal && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; dirty = true; }
                if (imp.anisoLevel < 8) { imp.anisoLevel = 8; dirty = true; }
                if (dirty) imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        }

        public static Material Lit(string name, Color c, float smooth, float metal = 0, string tex = null, string nrm = null, float nrmScale = 1)
        {
            Dir(GEN + "/Materials");
            string p = $"{GEN}/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, p); }
            m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth); m.SetFloat("_Metallic", metal);
            if (tex != null) m.SetTexture("_BaseMap", Tex(tex));
            if (nrm != null) { m.SetTexture("_BumpMap", Tex(nrm, true)); m.SetFloat("_BumpScale", nrmScale); m.EnableKeyword("_NORMALMAP"); }
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        // classes of the package's vertex colours (all GLBs use only these): asphalt, paint, steel, kerb concrete, light concrete, paving
        static readonly Vector3[] CLS = { new Vector3(.33f, .35f, .37f), new Vector3(.94f, .94f, .92f), new Vector3(.55f, .58f, .6f), new Vector3(.72f, .71f, .66f), new Vector3(.8f, .8f, .77f), new Vector3(.63f, .63f, .61f) };
        static Material[] RoadMats()
        {
            // kerb / light concrete / paving (islands, the sidewalks of the mag-11-19 old road s01–s13): the grey copy of concrete_d.jpg —
            // the brown original × .6 read as near-black bands either side of the old road; tints as the street walks (StreetsBuilder)
            var grey = GreyConcrete();
            return new[]
            {
                GraphicsPass.AsphaltMaterial() ?? Lit("Asphalt", new Color(.52f, .52f, .53f), .22f, 0, "asphalt_d.jpg", "asphalt_n.jpg", .8f),
                GraphicsPass.PaintMaterial(),
                Lit("Steel", new Color(.62f, .65f, .67f), .55f, .65f),
                CesteMaterials.Stone(Lit("Kerb", new Color(.92f, .91f, .88f), .12f, 0, grey, "concrete_n.jpg", .6f), "rubnjak"),
                PodzidConcrete(),
                Lit("Paving", new Color(.82f, .81f, .79f), .15f, 0, grey, "concrete_n.jpg", .8f),
                DeckMat(),
                CesteMaterials.Stone(Lit("IslandFill", new Color(.72f,.70f,.65f), .12f, 0, grey, "concrete_n.jpg", .6f), "otok"),
                Galvanised(),
            };
        }

        /// the road models' light concrete (podzidi / retaining walls, parapets, islands): Marko's approved concrete_wall_007 (Poly Haven
        /// CC0, Tools/zbuke/materijali.py: grey at concrete_grey_d's mean, 1k). The models' UVs run ~0.3 per metre: x1.45 = its real 2.2 m
        static Material PodzidConcrete()
        {
            var m = Lit("Concrete", new Color(1f, 1f, .97f), .14f, 0, "PolyHaven/concrete_wall_007_d.jpg", "PolyHaven/concrete_wall_007_n.jpg", .9f);
            m.SetTextureScale("_BaseMap", new Vector2(1.45f, 1.45f)); EditorUtility.SetDirty(m); return m;
        }

        /// guardrails (the GLBs' `guardrail` steel, RailSeams, D8Ograda; ograde2 28. 11.): hot-dip galvanised steel — mid grey, metallic,
        /// rough (the old "Steel" at smoothness .55 mirrored the sky: the rails read white / plastic)
        public static Material Galvanised() => Lit("Pocincano", new Color(.6f, .62f, .63f), .3f, .75f);

        static string GreyConcrete() { Tinted("concrete_d.jpg", "concrete_grey_d.jpg", new Color(1.55f, 1.55f, 1.53f), new Color(.2f, .2f, .2f), 0); return "concrete_grey_d.jpg"; }

        static int Cls(Vector3[] col, int i)
        {
            if (col == null) return 0; int k = 0; float best = 9;
            for (int q = 0; q < CLS.Length; q++) { float d = (CLS[q] - col[i]).sqrMagnitude; if (d < best) { best = d; k = q; } }
            return k;
        }

        static Material DeckMat()
        {
            // 28. 11.: the overpasses' clean concrete (Overpasses.Concrete: concrete_wall_007) — the grey concrete_d copy read as
            // lumpy noisy stone on the decks / abutments
            if (Overpasses.On)
            {
                var c = Lit("DeckConcrete", new Color(.93f, .93f, .91f), .12f, 0, "PolyHaven/concrete_wall_007_d.jpg", "PolyHaven/concrete_wall_007_n.jpg", .5f);
                c.SetTextureScale("_BaseMap", new Vector2(1.5f, 1.5f)); c.SetFloat("_Cull", 0); c.doubleSidedGI = true; EditorUtility.SetDirty(c); return c;
            }
            // concrete_d.jpg is brown (mean sRGB .30 .26 .20): the d08 footbridge read dark brown — a grey copy (its luminance, lifted to
            // ~.6 like light concrete) keeps the texture's detail
            var m = Lit("DeckConcrete", new Color(.95f, .95f, .94f), .12f, 0, null, "concrete_n.jpg", .6f);
            m.SetTexture("_BaseMap", Tex(GreyConcrete()));
            m.SetFloat("_Cull", 0); m.doubleSidedGI = true; EditorUtility.SetDirty(m); return m;
        }

        // ------------------------------------------------------------------ road models
        static readonly string[] DRAW = { "asphalt", "island", "markings", "sidewalk", "guardrail", "deck" };
        static readonly string[] COLL = { "asphalt", "island", "deck", "sidewalk", "guardrail" };

        public struct RoadFrame { public int road; public float u, s, hw, lane; }
        /// modelJunctions.ts roadFrameAt (tol .45): the one road whose band holds (x, z), else road -1
        public static RoadFrame FrameAt(List<(List<double[]> p, double w, int n, int lvl)> roads, double x, double z, double tol = .45)
        {
            var hit = new RoadFrame { road = -1 };
            for (int r = 0; r < roads.Count; r++)
            {
                var P = roads[r].p; double hw = roads[r].w / 2 + tol, s0 = 0; bool found = false; double bd = 0, bu = 0, bs = 0;
                for (int i = 0; i + 1 < P.Count; i++)
                {
                    double dx = P[i + 1][0] - P[i][0], dz = P[i + 1][1] - P[i][1], L = Math.Sqrt(dx * dx + dz * dz); if (L < 1e-9) continue;
                    double tx = dx / L, tz = dz / L, t = (x - P[i][0]) * tx + (z - P[i][1]) * tz;
                    if (t >= -.01 && t <= L + .01) { double u = (x - P[i][0]) * -tz + (z - P[i][1]) * tx; if (!found || Math.Abs(u) < bd) { found = true; bd = Math.Abs(u); bu = u; bs = s0 + t; } }
                    s0 += L;
                }
                if (found && bd <= hw)
                {
                    if (hit.road >= 0) return new RoadFrame { road = -1 };
                    double rw = roads[r].w; int n = Math.Max(1, roads[r].n);
                    hit = new RoadFrame { road = r, u = (float)Math.Max(-rw / 2, Math.Min(rw / 2, bu)), s = (float)bs, hw = (float)(rw / 2), lane = (float)(n >= 2 ? Math.Max(rw / n, 3.1) : rw) };
                }
            }
            return hit;
        }

        /// copy of a road material without its ShadowCaster pass (same shader: SRP-batched with the original)
        static Material NoCast(Material src, string name)
        {
            string p = $"{GEN}/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m == null) { m = new Material(src); AssetDatabase.CreateAsset(m, p); }
            m.shader = src.shader; m.CopyPropertiesFromMaterial(src); m.enableInstancing = src.enableInstancing;
            m.SetShaderPassEnabled("ShadowCaster", false);
            EditorUtility.SetDirty(m);
            return m;
        }

        public static bool flatCast = true; // (A/B: false = every road model's asphalt / paint casts as before)

        [MenuItem("Magistrala/Build roads")]
        public static void Roads()
        {
            MainScene.Ensure();
            var models = WorldData.Models(); LaneProfile.Clear();
            // the GLB tiles' single median rail gives way to the double guardrail along the whole D8 (D8Ograda.cs, ograde2 28. 11.)
            D8Ograda.Reset(); Debug.Log($"[d8ograda] {D8Ograda.FilterRails(models)} median section rails dropped");
            PrugaMost.Reset(); Debug.Log($"[most] {PrugaMost.FilterRails(models)} section rails cut on the Kambelovac overpass");
            Debug.Log($"[zid] {D8Zid.FilterRails(models)} section rails cut along the Gomilica retaining wall");
            var root = Root("Roads");
            Dir(GEN + "/Roads");
            var mats = RoadMats();
            var flatMats = new[] { NoCast(mats[0], "AsphaltFlat"), NoCast(mats[1], "PaintFlat") };
            var phys = new PhysicsMaterial("Asphalt") { dynamicFriction = 1f, staticFriction = 1f, frictionCombine = PhysicsMaterialCombine.Average };
            Save(phys, GEN + "/Roads/Asphalt.physicMaterial");
            var railPhys = new PhysicsMaterial("Rail") { dynamicFriction = .1f, staticFriction = .1f, frictionCombine = PhysicsMaterialCombine.Minimum };
            Save(railPhys, GEN + "/Roads/Rail.physicMaterial");
            int tris = 0; var gos = new Dictionary<string, GameObject>();
            foreach (var m in models)
            {
                var glb = Glb.Read(W.KRIZ + m.glb);
                // no bridge deck: its asphalt / paint lie on the (holed, lowered) terrain — nothing below to shadow, out of the shadow maps
                bool flat = flatCast && !glb.Exists(g => g.name == "deck");
                var v = new List<Vector3>[9]; var nr = new List<Vector3>[9]; var uv = new List<Vector2>[9]; var uv1 = new List<Vector2>[9]; var uv2 = new List<Vector2>[9];
                for (int k = 0; k < 9; k++) { v[k] = new List<Vector3>(); nr[k] = new List<Vector3>(); uv[k] = new List<Vector2>(); uv1[k] = new List<Vector2>(); uv2[k] = new List<Vector2>(); }
                var groundRoads = m.roads.FindAll(r => r.lvl == 0);
                var cv = new List<Vector3>(); var ci = new List<int>(); Overpasses.Plan ovPlan = null;
                // mag-23-11-v2 advertising faces `ad_*` (own child renderers below) and, of the `structure` node, only their posts / poles /
                // frames / wall backs (our signals and signs are built from data: the rest of `structure` stays out)
                var ads = glb.FindAll(g => g.name.StartsWith("ad_"));
                var adKeep = ads.Count > 0 ? AdStructure(glb.Find(g => g.name == "structure"), ads) : null;
                foreach (var gm in glb)
                {
                    if (Array.IndexOf(DRAW, gm.name) < 0 && !(gm.name == "structure" && adKeep != null)) continue;
                    bool coll = Array.IndexOf(COLL, gm.name) >= 0 && !(gm.name == "guardrail" && m.rails.Count > 0);
                    var P = new Vector3[gm.pos.Length]; var N = new Vector3[gm.pos.Length];
                    float lift = gm.name == "markings" ? .012f : 0;
                    for (int i = 0; i < P.Length; i++)
                    {
                        double x = gm.pos[i].x, y = gm.pos[i].y, z = gm.pos[i].z;
                        if (m.hfix.Count > 0) y += m.HfixAt(x, z);
                        m.Pad(ref x, ref z);
                        if (m.lin != null) { double nx = m.lin[0] * x + m.lin[1] * z, nz = m.lin[2] * x + m.lin[3] * z; x = nx; z = nz; }
                        P[i] = new Vector3((float)x, (float)y + lift, (float)-z);
                        var n = gm.nrm != null ? gm.nrm[i] : Vector3.up; N[i] = new Vector3(n.x, n.y, -n.z);
                    }
                    var kerbShape = gm.name == "sidewalk" || gm.name == "island" ? new CesteKerbs(P,gm.idx) : null;
                    // the bridge deck: parapets / box piers / soffit dropped here, rebuilt by Overpasses (28. 11.)
                    if (gm.name == "deck") { var gcol = gm.col; ovPlan = Overpasses.Analyze(m, gm, P, i => Cls(gcol, i)); }
                    var ov = gm.name == "deck" ? ovPlan : null;
                    int cbase = cv.Count;
                    if (coll) cv.AddRange(P);
                    // road frame of every asphalt vertex (ModelJunctions2 roadAsphalt: lateral u, arc s of the model road whose band holds it)
                    RoadFrame[] fr = null;
                    if (gm.name == "asphalt")
                    {
                        fr = new RoadFrame[P.Length];
                        // n >= 3 roads: the tyre tracks of the lanes the mesh has there (LaneProfile), not of w / n over the whole road
                        var profs = groundRoads.Select(g => LaneProfile.Get(m, m.roads.FindIndex(q => q.p == g.p))).ToArray();
                        for (int i = 0; i < P.Length; i++)
                        {
                            var f = FrameAt(groundRoads, m.x + P[i].x, m.z - P[i].z);
                            var pr = f.road >= 0 ? profs[f.road] : null;
                            if (pr != null)
                            {
                                int si = pr.Idx(f.s); float uL = pr.uL[si], uR = pr.uR[si];
                                f.u = Mathf.Clamp(f.u, uL, uR) - (uL + uR) / 2; f.hw = (uR - uL) / 2; f.lane = Mathf.Max((uR - uL) / pr.off[si].Length, 3.1f);
                            }
                            fr[i] = f;
                        }
                    }
                    for (int t = 0; t + 2 < gm.idx.Length; t += 3)
                    {
                        if (gm.name == "structure" && !adKeep[t / 3]) continue;
                        bool dropColl = ov != null && ov.dropColl[t / 3];
                        if (ov != null && ov.drop[t / 3]) { if (coll && !dropColl) { ci.Add(cbase + gm.idx[t]); ci.Add(cbase + gm.idx[t + 2]); ci.Add(cbase + gm.idx[t + 1]); } continue; }
                        int a = gm.idx[t], b = gm.idx[t + 2], c = gm.idx[t + 1]; // reversed winding (z flip)
                        if (gm.name == "guardrail" && (D8Ograda.DropGlb(models, m, P[a], P[b], P[c]) || PrugaMost.DropGlb(m, P[a], P[b], P[c]) || D8Zid.DropGlb(m, P[a], P[b], P[c]))) continue;
                        int k = 0;
                        if (gm.name == "markings") k = 1;
                        else if (gm.name != "asphalt" && gm.col != null)
                        {
                            var col = gm.col[a]; float best = 9;
                            for (int q = 0; q < CLS.Length; q++) { float d = (CLS[q] - col).sqrMagnitude; if (d < best) { best = d; k = q; } }
                            if (k == 1) k = 4;
                            if (gm.name == "structure" && k == 0) k = 2; // (an ad board's dark frame / pole: steel, not the asphalt shader)
                            // the bridge structure (deck, not its asphalt): double-sided — its faces were wound inwards (black footbridge on d08)
                            if (gm.name == "deck" && k != 0) k = 6;
                        }
                        var fn = Vector3.Cross(P[b] - P[a], P[c] - P[a]).normalized;
                        if (gm.name == "deck" && Mathf.Abs(fn.y) < .6f) k = 6; // deck sides / girders (asphalt-coloured in the GLB: the black footbridge)
                        if (gm.name == "sidewalk" && Mathf.Abs(fn.y) < .6f) k = 3; // GLB uses light-concrete vertex colour for the kerb face
                        if (gm.name == "island") k = Mathf.Abs(fn.y) > .6f ? 7 : 3;
                        if (gm.name == "guardrail" && k == 2) k = 8; // galvanised (ograde2)
                        bool sameRoad = fr != null && fr[a].road >= 0 && fr[a].road == fr[b].road && fr[b].road == fr[c].road;
                        var pieces = kerbShape != null ? kerbShape.Triangles(P[a],P[b],P[c],Mathf.Abs(fn.y)<.6f)
                            : new[] {new[] {P[a],P[b],P[c]}};
                        foreach (var piece in pieces)
                        {
                            var faceNormal=Vector3.Cross(piece[1]-piece[0],piece[2]-piece[0]).normalized;
                            for (int corner=0;corner<3;corner++)
                            {
                                int id = corner==0 ? a : corner==1 ? b : c;
                                var p=piece[corner]; v[k].Add(p);
                                nr[k].Add(kerbShape != null ? faceNormal : k==6 ? Vector3.up : Vector3.Dot(N[id],fn)<0 ? fn : N[id]);
                                float gx=(float)(m.x-W.OX)+p.x, gz=-(float)(m.z-W.OZ)+p.z;
                                if(k==0) uv[k].Add(new Vector2(gx,gz));
                                else if(k==3 || k==7) uv[k].Add(Mathf.Abs(faceNormal.y)>.5f ? new Vector2(gx,gz) : new Vector2(gx*faceNormal.z-gz*faceNormal.x,p.y+(float)m.y));
                                else uv[k].Add(Mathf.Abs(faceNormal.y)>.5f ? new Vector2(gx,gz)*.2f : new Vector2((gx+gz)*.5f,p.y+(float)m.y)*.5f);
                                if(sameRoad) {var f=fr[id];uv1[k].Add(new Vector2(f.u,f.s));uv2[k].Add(new Vector2(f.hw,f.lane));}
                                else {uv1[k].Add(Vector2.zero);uv2[k].Add(Vector2.zero);}
                            }
                        }
                        if (coll && !dropColl) { ci.Add(cbase + a); ci.Add(cbase + b); ci.Add(cbase + c); }
                        tris++;
                    }
                }
                var mesh = new Mesh { name = m.key, indexFormat = IndexFormat.UInt32 };
                var allU1 = new List<Vector2>(); var allU2 = new List<Vector2>();
                var allV = new List<Vector3>(); var allN = new List<Vector3>(); var allU = new List<Vector2>(); var subs = new List<int[]>(); var subMats = new List<Material>();
                // welded: the triangles above are unindexed (3 vertices each) — identical corners (position, normal, all uvs) shared
                // within a material: the GLBs' indexed meshes come back to ~1/4 of the vertices (vertex shading, shadow passes, memory)
                for (int k = 0; k < 9; k++)
                {
                    if (v[k].Count == 0) continue;
                    var map = new Dictionary<(Vector3, Vector3, Vector2, Vector2, Vector2), int>(v[k].Count / 3);
                    var ix = new int[v[k].Count];
                    for (int i = 0; i < v[k].Count; i++)
                    {
                        var key = (v[k][i], nr[k][i], uv[k][i], uv1[k][i], uv2[k][i]);
                        if (!map.TryGetValue(key, out int id)) { id = allV.Count; map[key] = id; allV.Add(v[k][i]); allN.Add(nr[k][i]); allU.Add(uv[k][i]); allU1.Add(uv1[k][i]); allU2.Add(uv2[k][i]); }
                        ix[i] = id;
                    }
                    subs.Add(ix); subMats.Add(flat && k <= 1 ? flatMats[k] : mats[k]);
                }
                mesh.SetVertices(allV); mesh.SetNormals(allN); mesh.SetUVs(0, allU); mesh.SetUVs(1, allU1); mesh.SetUVs(2, allU2);
                mesh.subMeshCount = subs.Count;
                for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s);
                mesh.RecalculateTangents(); mesh.RecalculateBounds();
                Save(mesh, $"{GEN}/Roads/{m.key}.asset");
                var cm = new Mesh { name = m.key + "-col", indexFormat = IndexFormat.UInt32 };
                cm.SetVertices(cv); cm.SetTriangles(ci, 0); cm.RecalculateBounds();
                Save(cm, $"{GEN}/Roads/{m.key}-col.asset");

                var go = new GameObject(m.key); go.isStatic = true; gos[m.key] = go;
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = W.U(m.x, m.y, m.z);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = subMats.ToArray(); mr.shadowCastingMode = ShadowCastingMode.On;
                var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = cm; mc.sharedMaterial = phys;
                foreach (var ad in ads) AdFace(m, ad, go);
                if (ovPlan != null) tris += Overpasses.Build(m, go, ovPlan, models);
                if (m.rails.Count > 0)
                {
                    var rg = new GameObject("rails"); rg.isStatic = true; rg.transform.SetParent(go.transform, false);
                    foreach (var r in m.rails)
                        for (int i = 0; i + 1 < r.Count; i++)
                        {
                            var a = r[i]; var b = r[i + 1];
                            double dx = b[0] - a[0], dz = b[1] - a[1], L = Math.Sqrt(dx * dx + dz * dz);
                            if (L < .05) continue;
                            double y0 = Math.Min(a[2], b[2]), y1 = Math.Max(Math.Max(a[3], b[3]), y0 + 1.4);
                            var seg = new GameObject("r"); seg.isStatic = true; seg.transform.SetParent(rg.transform, false);
                            seg.transform.position = W.U((a[0] + b[0]) / 2, (y0 + y1) / 2, (a[1] + b[1]) / 2);
                            seg.transform.rotation = Quaternion.LookRotation(new Vector3((float)dx, 0, (float)-dz));
                            var bc = seg.AddComponent<BoxCollider>(); bc.size = new Vector3(.24f, (float)(y1 - y0), (float)L + .2f); bc.sharedMaterial = railPhys;
                        }
                }
            }
            // section rails continued across the seams into the junction models (no guardrails in their GLBs), sloped terminals
            Debug.Log(RailSeams.Build(models, gos, mats[8], railPhys));
            // the D8's raised central median with kerbs on both edges (MedianKerbs.cs, 28. 11.)
            Debug.Log(MedianKerbs.Build(models, root.transform, mats[3]));
            // the raised sidewalks on the D8's outer edges where the data has them, Štafilić → Sućurac (D8Plocnik.cs, 29. 11.)
            Debug.Log(D8Plocnik.Build(models, root.transform, mats[3], mats[5]));
            Debug.Log(D8Ograda.Build(models, root.transform, mats[8], railPhys));
            // the D8 overpass over the railway at Kambelovac: decks, piers, ledges, guardrails, railings, the railway (PrugaMost.cs, 29. 11.)
            Debug.Log(PrugaMost.Build(models, root.transform, mats[8], railPhys));
            // the retaining wall with the guardrail on top, D8 north at Gomilica (D8Zid.cs, 29. 11.)
            Debug.Log(D8Zid.Build(models, root.transform, mats[8], railPhys));
            AssetDatabase.SaveAssets();
            Debug.Log($"[Magistrala] roads: {models.Count} models, {tris} triangles");
        }

        // ------------------------------------------------------------------ advertising faces (mag-23-11-v2, README_11-23-v2.md)
        /// one `ad_<n>` node of the GLB as its own renderer World/Roads/<model key>/ad_<n>: own mesh (Generated/Roads/<key>_ad_<n>.asset)
        /// and own material Generated/Roads/Ads/ad_<n>.mat (light grey, no texture — pictures are assigned at runtime by node name).
        /// UV0 = the GLB's TEXCOORD_0 with v flipped to Unity's convention (u 0..1 from the reader's left to right, v 1 = top edge),
        /// so an ordinary Texture2D shows upright; ad_08a / ad_08b share one picture (u 0..0.792 / 0.792..1)
        static void AdFace(ModelJ m, GlbMesh gm, GameObject parent)
        {
            var P = new Vector3[gm.pos.Length]; var N = new Vector3[gm.pos.Length]; var UV = new Vector2[gm.pos.Length];
            for (int i = 0; i < P.Length; i++)
            {
                double x = gm.pos[i].x, y = gm.pos[i].y, z = gm.pos[i].z;
                if (m.hfix.Count > 0) y += m.HfixAt(x, z);
                m.Pad(ref x, ref z);
                if (m.lin != null) { double nx = m.lin[0] * x + m.lin[1] * z, nz = m.lin[2] * x + m.lin[3] * z; x = nx; z = nz; }
                P[i] = new Vector3((float)x, (float)y, (float)-z);
                var n = gm.nrm != null ? gm.nrm[i] : Vector3.up; N[i] = new Vector3(n.x, n.y, -n.z);
                var u = gm.uv != null ? gm.uv[i] : Vector2.zero; UV[i] = new Vector2(u.x, 1 - u.y);
            }
            var tri = new int[gm.idx.Length];
            for (int t = 0; t + 2 < gm.idx.Length; t += 3) { tri[t] = gm.idx[t]; tri[t + 1] = gm.idx[t + 2]; tri[t + 2] = gm.idx[t + 1]; } // (z flip)
            var mesh = new Mesh { name = gm.name, indexFormat = P.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(P); mesh.SetNormals(N); mesh.SetUVs(0, UV); mesh.SetTriangles(tri, 0); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            Save(mesh, $"{GEN}/Roads/{m.key}_{gm.name}.asset");
            Dir(GEN + "/Roads/Ads");
            string mp = $"{GEN}/Roads/Ads/{gm.name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(mp);
            if (!mat) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, mp); }
            mat.name = gm.name;
            var pbr = gm.mat != null ? MiniJson.G(gm.mat, "pbrMetallicRoughness") as Dictionary<string, object> : null;
            var bc = pbr != null ? MiniJson.G(pbr, "baseColorFactor") as List<object> : null;
            var col = bc != null && bc.Count >= 3 ? new Color(MiniJson.F(bc[0]), MiniJson.F(bc[1]), MiniJson.F(bc[2]), 1) : new Color(.88f, .88f, .85f);
            float rough = pbr != null && MiniJson.G(pbr, "roughnessFactor") is object ro ? MiniJson.F(ro) : .7f;
            mat.SetColor("_BaseColor", col); mat.SetTexture("_BaseMap", null); mat.SetFloat("_Smoothness", 1 - rough); mat.SetFloat("_Metallic", 0);
            EditorUtility.SetDirty(mat);
            var go = new GameObject(gm.name);
            go.transform.SetParent(parent.transform, false);
            // static for lighting / occlusion, not batched: the runtime swaps this renderer's material texture by the object's name
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.On;
        }

        /// triangles of the `structure` node that belong to an advertising board: connected pieces (shared vertices / positions) whose
        /// every vertex lies within 1.5 m (plan view) of an `ad_*` face — posts, the pole of a V board, frames, the backs of the walls
        static bool[] AdStructure(GlbMesh st, List<GlbMesh> ads)
        {
            if (st == null) return null;
            int nv = st.pos.Length, nt = st.idx.Length / 3; var keep = new bool[nt];
            var par = new int[nv]; for (int i = 0; i < nv; i++) par[i] = i;
            int Find(int i) { while (par[i] != i) { par[i] = par[par[i]]; i = par[i]; } return i; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) par[a] = b; }
            var byPos = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < nv; i++) { var k = Vector3Int.RoundToInt(st.pos[i] * 100); if (byPos.TryGetValue(k, out int o)) Union(i, o); else byPos[k] = i; }
            for (int t = 0; t < nt; t++) { Union(st.idx[t * 3], st.idx[t * 3 + 1]); Union(st.idx[t * 3], st.idx[t * 3 + 2]); }
            // the faces' edges in plan view
            var segs = new List<(Vector2 a, Vector2 b)>();
            foreach (var ad in ads)
                for (int t = 0; t + 2 < ad.idx.Length; t += 3)
                    for (int e = 0; e < 3; e++) { var p = ad.pos[ad.idx[t + e]]; var q = ad.pos[ad.idx[t + (e + 1) % 3]]; segs.Add((new Vector2(p.x, p.z), new Vector2(q.x, q.z))); }
            float Dist(Vector3 v)
            {
                var p = new Vector2(v.x, v.z); float best = float.MaxValue;
                foreach (var (a, b) in segs) { var ab = b - a; float l2 = ab.sqrMagnitude, t = l2 < 1e-8f ? 0 : Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2); best = Mathf.Min(best, (a + ab * t - p).magnitude); }
                return best;
            }
            var ok = new Dictionary<int, bool>();
            for (int i = 0; i < nv; i++) { int r = Find(i); bool near = Dist(st.pos[i]) < 1.5f; ok[r] = ok.TryGetValue(r, out bool o) ? o && near : near; }
            int kept = 0;
            for (int t = 0; t < nt; t++) if (keep[t] = ok[Find(st.idx[t * 3])]) kept++;
            return kept > 0 ? keep : null;
        }

        // ------------------------------------------------------------------ terrain
        static Texture2D Tinted(string src, string dst, Color mul, Color add, float sat = 1)
        {
            string p = "Assets/Textures/" + dst;
            if (!File.Exists(p))
            {
                var bytes = File.ReadAllBytes("Assets/Textures/" + src);
                var t = new Texture2D(2, 2); t.LoadImage(bytes);
                var px = t.GetPixels();
                for (int i = 0; i < px.Length; i++) { var c = px[i]; float gy = c.r * .3f + c.g * .59f + c.b * .11f; c = Color.Lerp(new Color(gy, gy, gy), c, sat); px[i] = new Color(c.r * mul.r + add.r, c.g * mul.g + add.g, c.b * mul.b + add.b, 1); }
                t.SetPixels(px); File.WriteAllBytes(p, t.EncodeToJPG(92));
                AssetDatabase.ImportAsset(p);
            }
            return Tex(dst);
        }

        static TerrainLayer Layer(string name, Texture2D d, Texture2D n, float tile, float smooth = 0)
        {
            Dir(GEN + "/Terrain");
            var l = new TerrainLayer { diffuseTexture = d, normalMapTexture = n, tileSize = new Vector2(tile, tile), smoothness = smooth, normalScale = 1 };
            Save(l, $"{GEN}/Terrain/{name}.terrainlayer");
            return l;
        }

        static float Perlin(double x, double z, double f) => Mathf.PerlinNoise((float)(x * f + 1000.5), (float)(z * f + 2000.5));

        [MenuItem("Magistrala/Build terrain")]
        public static void Terrain()
        {
            MainScene.Ensure();
            var models = WorldData.Models();
            var root = Root("Terrain");
            // CC0 Poly Haven sets (CREDITS.md): olive dry grass with stones, terra rossa, limestone rock face, pale gravel
            const string PH = "PolyHaven/";
            var layers = new[]
            {
                Layer("DryGrass", Tinted("PolyHaven/aerial_grass_rock_diff.jpg", "grass_maquis_d.jpg", new Color(.56f, .8f, .72f), new Color(0, .006f, .012f), .9f), Tex(PH + "aerial_grass_rock_nor.jpg", true), 9), // olive-green maquis ground
                Layer("RedSoil", Tinted("PolyHaven/dry_ground_rocks_diff.jpg", "soil_ochre_d3.jpg", new Color(.86f, .78f, .64f), new Color(.015f, .012f, .008f), .72f), Tex(PH + "dry_ground_rocks_nor.jpg", true), 6), // ochre-brown soil between olive rows, dry patches
                Layer("Rock", Tinted("PolyHaven/rock_face_03_diff.jpg", "rock_grey_d.jpg", new Color(.9f, .91f, .93f), new Color(.06f, .06f, .07f), 0f), Tex(PH + "rock_face_03_nor.jpg", true), 9),
                Layer("Gravel", Tex(PH + "gravel_ground_01_diff.jpg"), Tex(PH + "gravel_ground_01_nor.jpg", true), 4),
            };
            var natLayers = NaturePass.Layers(layers); // NatureManufacture ground sets on tiles touching the probe boxes (NaturePass)
            var terrMat = AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.render-pipelines.universal/Runtime/Materials/TerrainLit.mat");
            Dir(GEN + "/Terrain");
            for (int tz = BZ0; tz <= BZ1; tz++)
                for (int tx = BX0; tx <= BX1; tx++)
                {
                    bool core = tx >= TX0 && tx <= TX1 && tz >= TZ0 && tz <= TZ1;
                    if (Tiles.Get(tx, tz)?.heights == null) continue;
                    int res = core ? 513 : 129; double step = 1024.0 / (res - 1);
                    var near = core ? models.FindAll(m => m.x + m.half + 14 > tx * 1024 && m.x - m.half - 14 < tx * 1024 + 1024 && m.z + m.half + 14 > tz * 1024 && m.z - m.half - 14 < tz * 1024 + 1024) : new List<ModelJ>();
                    var H = new float[res, res];
                    for (int r = 0; r < res; r++)
                        for (int c = 0; c < res; c++)
                        {
                            double gx = tx * 1024 + c * step, gz = (tz + 1) * 1024 - r * step;
                            double h = Tiles.Height(gx, gz);
                            if (near.Count > 0) { var q = WorldData.ModelTerrain(near, gx, gz, step, h); if (q.HasValue) h = q.Value; }
                            H[r, c] = Mathf.Clamp01((float)((h - YMIN) / YSIZE));
                        }
                    var td = new TerrainData { heightmapResolution = res };
                    td.size = new Vector3(1024, YSIZE, 1024);
                    // asset first: alphamaps set before CreateAsset were lost (every terrain read back as 100 % layer 0 — the flat tan)
                    Save(td, $"{GEN}/Terrain/t_{tx}_{tz}.asset");
                    td.SetHeights(0, 0, H);
                    if (core && near.Count > 0)
                    {
                        // holes under the model asphalt (the road mesh is the ground there: no terrain poking through)
                        int hr = res - 1; var holes = new bool[hr, hr]; int nh = 0;
                        for (int r = 0; r < hr; r++)
                            for (int c = 0; c < hr; c++)
                            {
                                double gx = tx * 1024 + (c + .5) * step, gz = (tz + 1) * 1024 - (r + .5) * step;
                                bool solid = false;
                                for (int k = 0; k < 9 && !solid; k++)
                                {
                                    double px = gx + (k % 3 - 1) * 2.2, pz = gz + (k / 3 - 1) * 2.2; bool on = false;
                                    foreach (var m in near) if (!double.IsNaN(m.Surface(px, pz))) { on = true; break; }
                                    if (!on) solid = true;
                                }
                                solid |= PrugaMost.Lowered(gx, gz);   // the valley under the Kambelovac overpass (PrugaMost.cs)
                                holes[r, c] = solid; if (!solid) nh++;
                            }
                        td.SetHoles(0, 0, holes);
                    }
                    // splat
                    int ar = core ? 512 : 128; td.alphamapResolution = ar; td.terrainLayers = core && NaturePass.TileIn(tx, tz) ? natLayers : layers;
                    var A = new float[ar, ar, 4];
                    double as_ = 1024.0 / ar;
                    for (int r = 0; r < ar; r++)
                        for (int c = 0; c < ar; c++)
                        {
                            double gx = tx * 1024 + (c + .5) * as_, gz = (tz + 1) * 1024 - (r + .5) * as_;
                            var w = new float[4];
                            // bilinear blend of the 8 m ground classes
                            // (sample position jittered by noise: the 8 m class grid read as square blocks from the air)
                            double jx = (Perlin(gx, gz, .09f) - .5) * 14 + (Perlin(gx + 77, gz, .023f) - .5) * 16, jz = (Perlin(gx, gz + 51, .09f) - .5) * 14 + (Perlin(gx, gz - 33, .023f) - .5) * 16;
                            double fx = (gx + jx) / 8 - .5, fz = (gz + jz) / 8 - .5; int ix = (int)Math.Floor(fx), iz = (int)Math.Floor(fz);
                            for (int k = 0; k < 4; k++)
                            {
                                double sx = (ix + (k & 1)) * 8 + 4, sz = (iz + (k >> 1)) * 8 + 4;
                                float bw = (float)((k & 1) == 1 ? fx - ix : 1 - (fx - ix)) * (float)((k >> 1) == 1 ? fz - iz : 1 - (fz - iz));
                                switch (Tiles.Surface(sx, sz))
                                {
                                    case 0: w[0] += .72f * bw; w[1] += .16f * bw; w[2] += .12f * bw; break;
                                    case 1: w[2] += .7f * bw; w[0] += .3f * bw; break;
                                    case 2: w[0] += .68f * bw; w[1] += .32f * bw; break;
                                    case 3: w[1] += .36f * bw; w[0] += .64f * bw; break;
                                    case 4: w[3] += .22f * bw; w[0] += .6f * bw; w[1] += .18f * bw; break;
                                    case 5: w[3] += bw; break;
                                    // manifest surfaceClasses 7–11 (were all falling through to pale gravel: the cream Kozjak slopes)
                                    case 7: w[3] += bw; break;                                                  // mapped paving
                                    case 8: w[1] += .3f * bw; w[0] += .7f * bw; break;                          // olive rows
                                    case 9: w[1] += .36f * bw; w[0] += .64f * bw; break;                        // vineyard rows
                                    case 10: w[0] += .62f * bw; w[2] += .3f * bw; w[1] += .08f * bw; break;     // garrigue
                                    case 11: w[0] += .8f * bw; w[1] += .2f * bw; break;                         // gardens
                                    default: w[0] += .68f * bw; w[1] += .32f * bw; break;
                                }
                            }
                            float n1 = Perlin(gx, gz, .013f) * .6f + Perlin(gx, gz, .0045f) * .5f - .05f, n2 = Perlin(gx, gz, .07f);
                            float n3 = Perlin(gx, gz, .0032f), n4 = Perlin(gx, gz, .021f), n5 = Perlin(gx, gz, .11f); // ochre soil: smaller share than before (.5 + .25 made 100 m orange blobs from the air) and grained at ~6 m, so a patch is
                            // a mix of soil and scrub, not a uniform fill (the near-road and aerial read stay the same in kind: patches of bare soil)
                            float soil = (Mathf.Clamp01((n1 * .45f + n3 * .3f + n4 * .25f - .6f) * 3f) * .44f + Mathf.Clamp01((n5 - .72f) * 3f) * .18f) * (.45f + .55f * Perlin(gx + 311, gz - 97, .16f));
                            w[1] += soil * (w[0] + .1f); w[0] *= 1 - soil * .7f;
                            float rock = Mathf.Clamp01((Perlin(gx, gz, .045f) * .6f + Perlin(gx, gz, .008f) * .5f - .55f) * 4f) * .55f;
                            w[2] += rock * w[0]; w[0] *= 1 - rock * .5f;
                            // slope → rock
                            double dh = Math.Abs(Tiles.Height(gx + 4, gz) - Tiles.Height(gx - 4, gz)) + Math.Abs(Tiles.Height(gx, gz + 4) - Tiles.Height(gx, gz - 4));
                            float slope = Mathf.Clamp01((float)(dh / 8 - .45) * 2.5f);
                            for (int k = 0; k < 4; k++) w[k] *= 1 - slope; w[2] += slope;
                            // Kozjak: bare karst grows with altitude (limestone above ~150 m, mixed with the scrub)
                            float hk = Mathf.Clamp01((float)(Tiles.Height(gx, gz) - 180) / 380f) * (.3f + .45f * Perlin(gx, gz, .02f) + .25f * Perlin(gx, gz, .1f));
                            w[2] += hk * (w[0] + w[1]); w[0] *= 1 - hk; w[1] *= 1 - hk;
                            if (core && near.Count > 0)
                            {
                                double sd = WorldData.SurfDist(near, gx, gz);
                                if (sd < 3.5) { float g = (float)(1 - sd / 3.5) * .55f; for (int k = 0; k < 4; k++) w[k] *= 1 - g; w[3] += g * .7f; w[1] += g * .3f; }
                            }
                            // decisive patches (a soft mix of every layer read as one flat tan from afar)
                            for (int k = 0; k < 4; k++) w[k] = Mathf.Pow(w[k], 1.25f); // (squared gave big hard blotches from the air)
                            float sum = w[0] + w[1] + w[2] + w[3]; if (sum <= 0) { w[0] = 1; sum = 1; }
                            for (int k = 0; k < 4; k++) A[r, c, k] = w[k] / sum;
                        }
                    td.SetAlphamaps(0, 0, A);
                    EditorUtility.SetDirty(td);
                    var go = UnityEngine.Terrain.CreateTerrainGameObject(td);
                    go.name = $"terrain {tx},{tz}"; go.isStatic = true;
                    go.transform.SetParent(root.transform, false);
                    go.transform.localPosition = W.U(tx * 1024, YMIN, (tz + 1) * 1024);
                    var t = go.GetComponent<UnityEngine.Terrain>();
                    if (terrMat) t.materialTemplate = terrMat;
                    t.heightmapPixelError = core ? 3 : 8; t.basemapDistance = 600; t.drawInstanced = true;
                    t.groupingID = core ? 1 : 2; t.allowAutoConnect = true;
                    t.treeDistance = 900; t.treeBillboardDistance = 900; t.detailObjectDistance = 0;
                    t.shadowCastingMode = ShadowCastingMode.On;
                }
            AssetDatabase.SaveAssets();
            Debug.Log("[Magistrala] terrain built");
            FixHoles();
        }

        /// terrain holes under the models are cut from the models' 1 m surface grid (± 2.2 m): where the mesh is narrower than the
        /// grid (median gaps on d13 / d14, island ends on d01, kerb corners at 03) a hole was left with no road over it — the sea
        /// plane / sky showed through as blue patches and lines. A hole stays only where a road collider is over all four corners
        /// and the centre of its cell (the ground there is the model's surface − 0.25 m: no poke-through when filled).
        [MenuItem("Magistrala/Fix terrain holes")]
        public static int FixHoles()
        {
            bool Cov(Vector3 p)
            {
                foreach (var h in Physics.RaycastAll(p, Vector3.down, 1000)) if (h.collider is MeshCollider && h.collider.transform.parent && h.collider.transform.parent.name == "Roads") return true;
                return false;
            }
            Physics.SyncTransforms();
            int filled = 0;
            foreach (var t in UnityEngine.Object.FindObjectsByType<UnityEngine.Terrain>(FindObjectsSortMode.None))
            {
                var td = t.terrainData; int hr = td.holesResolution; if (hr <= 0) continue;
                var H = td.GetHoles(0, 0, hr, hr); var o = t.transform.position; float cs = td.size.x / hr; int n = 0;
                for (int r = 0; r < hr; r++)
                    for (int c = 0; c < hr; c++)
                    {
                        if (H[r, c]) continue;
                        for (int k = 0; k < 5; k++)
                        {
                            float fx = k == 4 ? .5f : (k % 2 == 0 ? .05f : .95f), fz = k == 4 ? .5f : (k < 2 ? .05f : .95f);
                            if (!Cov(new Vector3(o.x + (c + fx) * cs, 500, o.z + (r + fz) * cs))) { H[r, c] = true; n++; break; }
                        }
                    }
                if (n > 0) { td.SetHoles(0, 0, H); EditorUtility.SetDirty(td); filled += n; }
            }
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log($"[Magistrala] terrain holes: {filled} cells without a road over them filled");
            return filled;
        }

        // ------------------------------------------------------------------ trees (tile TREES: x, y, z, kind, scale; kind 0 pine, 1 deciduous, 2 cypress, 3 olive, 4 shrub, 5 rock)
        [MenuItem("Magistrala/Build trees")]
        public static void Trees()
        {
            MainScene.Ensure();
            var protos = TreeProtos.Prefabs();
            var models = WorldData.Models();
            int total = 0;
            VegetationMask.Reset(); GroundCover.Reset(); VegetationMask.YardKept = VegetationMask.YardDropped = 0; NaturePass.Begin(protos.Count); // NatureManufacture pines / median hedge prototypes after ours
            var rec = new List<byte>();
            foreach (var t in UnityEngine.Object.FindObjectsByType<UnityEngine.Terrain>(FindObjectsSortMode.None))
            {
                var parts = t.name.Split(' ')[1].Split(','); int tx = int.Parse(parts[0]), tz = int.Parse(parts[1]);
                var td = t.terrainData;
                td.SetTreeInstances(new TreeInstance[0], false); td.treePrototypes = new TreePrototype[0];
                var tile = Tiles.Get(tx, tz);
                var list = new List<TreeInstance>();
                bool core = tx >= TX0 && tx <= TX1 && tz >= TZ0 && tz <= TZ1;
                if (core)
                {
                    // tile trees, minus those inside the classified ground-cover area (groundCover.ts), plus the ground-cover trees
                    var raw = new List<float[]>();
                    byte[] cover = null; List<object> gtrees = null;
                    string gp = W.REGION + $"ground/{tx}_{tz}.json";
                    if (File.Exists(gp))
                    {
                        var g = MiniJson.O(MiniJson.Parse(File.ReadAllText(gp)));
                        var rle = MiniJson.L(g["cover"]); cover = new byte[256 * 256]; int o = 0;
                        for (int i = 0; i + 1 < rle.Count; i += 2) { int v = (int)MiniJson.D(rle[i]), n = (int)MiniJson.D(rle[i + 1]); for (int k = 0; k < n && o < cover.Length; k++) cover[o++] = (byte)v; }
                        gtrees = MiniJson.L(g["trees"]);
                    }
                    if (tile?.trees != null)
                        for (int i = 0; i + 4 < tile.trees.Length; i += 5)
                        {
                            var f = tile.trees; int kind = (int)f[i + 3];
                            if (cover != null)
                            {
                                int ix = (int)Math.Floor((f[i] - tx * 1024) / 4.0), iz = (int)Math.Floor((f[i + 2] - tz * 1024) / 4.0);
                                int c = ix < 0 || iz < 0 || ix > 255 || iz > 255 ? 0 : cover[iz * 256 + ix];
                                if (c == 2 || (c == 1 && kind != 5)) continue;
                            }
                            raw.Add(new[] { f[i], f[i + 1], f[i + 2], f[i + 3], f[i + 4] });
                        }
                    if (gtrees != null)
                        for (int i = 0; i + 3 < gtrees.Count; i += 4)
                            raw.Add(new[] { MiniJson.F(gtrees[i]) + tx * 1024, 0f, MiniJson.F(gtrees[i + 1]) + tz * 1024, MiniJson.F(gtrees[i + 2]), MiniJson.F(gtrees[i + 3]) });
                    var rnd = new System.Random(tx * 7919 + tz);
                    var dens = VegetationMask.Density(raw); // Kaštela as on the orthophoto (VegetationMask): thinned, clumps / groves placed apart
                    foreach (var f in raw)
                    {
                        double gx = f[0], gz = f[2];
                        float h = (float)Tiles.Height(gx, gz);
                        int proto = TreeProtos.Species((int)f[3], gx, h, gz, f[4], out float s);
                        if (proto < 0 || proto >= protos.Count) continue;
                        if (!VegetationMask.TileTree(ref proto, ref s, gx, gz, dens, models, f[3] >= 10 && f[3] <= 13)) continue;
                        if (GroundCover.Hard(gx, gz, 1)) continue; // pitches, car parks, pools, courts (GroundCover)
                        if (proto >= protos.Count) { if (WorldData.FootDist(models, gx, gz) < 4 || StreetsBuilder.Covered(gx, gz, 1.5) || RivaBuilder.NoTree(gx, gz) || h < .4f) continue; var u2 = W.U(gx, h - .12, gz); foreach (var v in new[] { u2.x, u2.y, u2.z, (float)(rnd.NextDouble() * 360), s, proto }) rec.AddRange(BitConverter.GetBytes(v)); total++; continue; }
                        proto = NaturePass.TreeProto(proto, gx, gz, h, ref s);
                        if (WorldData.FootDist(models, gx, gz) < (proto >= 4 ? 3 : 5) || StreetsBuilder.Covered(gx, gz, 1.5) || RivaBuilder.NoTree(gx, gz)) continue;
                        var q = WorldData.ModelTerrain(models, gx, gz, 2, h); if (q.HasValue) h = (float)q.Value;
                        if (h < .4f) continue;
                        var u = W.U(gx, h - .08, gz);
                        foreach (var v in new[] { u.x, u.y, u.z, (float)(rnd.NextDouble() * 360), s, proto }) rec.AddRange(BitConverter.GetBytes(v));
                        total++;
                    }
                    // the riva's trees (RivaBuilder: photo crowns, the row along the kerb) on the paving / ground of this tile
                    int nr = 0;
                    foreach (var rt in RivaBuilder.Trees())
                    {
                        if (Math.Floor(rt.x / 1024) != tx || Math.Floor(rt.z / 1024) != tz) continue;
                        int proto = TreeProtos.Species(rt.kind, rt.x, 0, rt.z, rt.scale, out float s);
                        if (proto < 0 || proto >= protos.Count || WorldData.FootDist(models, rt.x, rt.z) < 3) continue;
                        float h = RivaBuilder.SurfaceY(rt.x, rt.z);
                        if (float.IsNaN(h)) { h = (float)Tiles.Height(rt.x, rt.z); if (StreetsBuilder.Covered(rt.x, rt.z, 0)) continue; }
                        if (h < .4f) continue;
                        var u = W.U(rt.x, h - .08, rt.z);
                        foreach (var v in new[] { u.x, u.y, u.z, (float)(rnd.NextDouble() * 360), s, proto }) rec.AddRange(BitConverter.GetBytes(v));
                        total++; nr++;
                    }
                    if (nr > 0) Debug.Log($"[Magistrala] riva trees {tx},{tz}: {nr}");
                }
            }
            NaturePass.Extra(rec, models, ref total);
            File.WriteAllBytes(GEN + "/trees.bytes", rec.ToArray()); AssetDatabase.ImportAsset(GEN + "/trees.bytes");
            var root = Root("Vegetation");
            var tr = root.AddComponent<Magistrala.TreeRenderer>();
            tr.data = AssetDatabase.LoadAssetAtPath<TextAsset>(GEN + "/trees.bytes");
            AssetDatabase.SaveAssets(); tr.meshes = protos.Select(p => AssetDatabase.LoadAssetAtPath<Mesh>(GEN + "/Plants/" + p.name + ".mesh.asset")).ToArray();
            var mats = new List<Material>(); var starts = new List<int>();
            foreach (var p in protos) { starts.Add(mats.Count); mats.AddRange(p.GetComponent<MeshRenderer>().sharedMaterials); }
            tr.blendMaterials = mats.ToArray(); tr.materialStart = starts.ToArray(); tr.materials = TreeProtos.LeafClip(tr.blendMaterials, tr.materialStart);
            // pine_a, pine_b, olive, cypress, shrub_a, shrub_b, bush_c, rock_a
            tr.drawDistance = new[] { 1400f, 1400f, 1000f, 1400f, 300f, 300f, 260f, 120f };
            tr.nearDistance = new[] { 110f, 110f, 90f, 110f, 45f, 45f, 40f, 120f };
            TreeProtos.Impostors(tr.meshes, tr.materials, tr.materialStart, out var im, out var imat); tr.impMeshes = im; tr.impMaterials = imat;
            NaturePass.Finish(tr);
            Debug.Log(MapillaryTrees.Apply(tr, models)); // Mapillary street trees the build lacks (MapillaryTrees.cs)
            Debug.Log(VegetationClean.Apply(tr, models)); // off roads / bays / embankments, onto the built ground (VegetationClean.cs)
            Debug.Log(Drvoredi.Apply(tr, models)); // Marko's surveyed street trees replace the rules in their bands (Drvoredi.cs)
            Debug.Log(PalmRows.Apply(tr, models)); // palms / tamarisks on the riva promenades (PalmRows.cs, 28. 11.)
            Debug.Log(OleanderRows.Apply(tr, models)); // oleander shrubs: D8 median / verges, islands, Mapillary (OleanderRows.cs, 28. 11.)
            Debug.Log(VegetationClean.Apply(tr, models)); // final asphalt check includes every row/survey added above
            Debug.Log(PrugaMost.Trees()); // none on the railway / in the overpass decks, the rest onto the lowered ground (PrugaMost.cs)
            Debug.Log(HedgeShell.Commit()); // the garden hedges' leaf modules of the last Build tile buildings (HedgeShell.cs)
            Debug.Log($"[Magistrala] trees: {total} (yard crowns kept {VegetationMask.YardKept}, dropped {VegetationMask.YardDropped})");
        }

        // ------------------------------------------------------------------ sea
        [MenuItem("Magistrala/Build sea")]
        public static void Sea()
        {
            var root = Root("Sea");
            var mat = Lit("Sea", new Color(.025f, .13f, .2f), .86f, 0, null, null);
            var nrm = WaterNormal();
            mat.SetTexture("_BumpMap", nrm); mat.SetFloat("_BumpScale", .35f); mat.EnableKeyword("_NORMALMAP");
            mat.SetTextureScale("_BumpMap", new Vector2(1, 1));
            mat.SetFloat("_EnvironmentReflections", 1); mat.SetFloat("_SpecularHighlights", 1);
            var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = "sea"; go.transform.SetParent(root.transform, false);
            go.transform.localPosition = new Vector3(0, 0, 0); go.transform.localScale = new Vector3(2400, 1, 2400); // 24 km
            var mesh = new Mesh { name = "SeaPlane" };
            // plane with uvs in 40 m units so the normal map tiles at world scale
            int n = 64; float size = 24000; var vs = new List<Vector3>(); var us = new List<Vector2>(); var ts = new List<int>();
            for (int j = 0; j <= n; j++) for (int i = 0; i <= n; i++) { float x = -size / 2 + size * i / n, z = -size / 2 + size * j / n; vs.Add(new Vector3(x, 0, z)); us.Add(new Vector2(x, z) / 40f); }
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { int a = j * (n + 1) + i; ts.AddRange(new[] { a, a + n + 1, a + 1, a + 1, a + n + 1, a + n + 2 }); }
            mesh.SetVertices(vs); mesh.SetUVs(0, us); mesh.SetTriangles(ts, 0); mesh.RecalculateNormals(); mesh.RecalculateTangents();
            Dir(GEN + "/Sea"); Save(mesh, GEN + "/Sea/SeaPlane.asset");
            go.GetComponent<MeshFilter>().sharedMesh = mesh; go.transform.localScale = Vector3.one;
            var mr = go.GetComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off;
            if (!go.GetComponent<Magistrala.SeaScroll>()) go.AddComponent<Magistrala.SeaScroll>();
            NatureSea.Build(); // NatureManufacture sea beside ours (SeaMode switch -more nm|nase; nothing without the package)
        }

        static Texture2D WaterNormal()
        {
            string p = "Assets/Textures/water_n.png";
            if (!File.Exists(p))
            {
                int N = 512; var h = new float[N, N];
                for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
                    {
                        float v = 0, a = 1, f = 4;
                        for (int o = 0; o < 5; o++) { v += a * Mathf.Sin(2 * Mathf.PI * (x * f / N + Mathf.PerlinNoise(x * f / N * .7f + o * 13, y * f / N * .7f) * 1.5f)) * Mathf.Sin(2 * Mathf.PI * (y * f / N + Mathf.PerlinNoise(y * f / N * .7f + o * 7, x * f / N * .7f + 3) * 1.5f)); a *= .55f; f *= 2; }
                        h[x, y] = v;
                    }
                var t = new Texture2D(N, N, TextureFormat.RGB24, false);
                for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
                    {
                        float dx = h[(x + 1) % N, y] - h[(x + N - 1) % N, y], dy = h[x, (y + 1) % N] - h[x, (y + N - 1) % N];
                        var n = new Vector3(-dx * 2, -dy * 2, 1).normalized;
                        t.SetPixel(x, y, new Color(n.x * .5f + .5f, n.y * .5f + .5f, n.z * .5f + .5f));
                    }
                File.WriteAllBytes(p, t.EncodeToPNG()); AssetDatabase.ImportAsset(p);
            }
            return Tex("water_n.png", true);
        }

        // ------------------------------------------------------------------ tile buildings (footprints, extruded)
        [MenuItem("Magistrala/Build tile buildings")]
        public static void TileBuildings() { MainScene.Ensure(); BuildingsFromTiles.Build(); }
    }
}
