// Pješaci, proba (grana ljudi): Magistrala/Ljudi: izgradi
//   1. klipovi iz Assets/Models/Ljudi/_AnimSrc/*.max.fbx (Rocketbox, Humanoid) -> Assets/Models/Ljudi/Anim/*.anim (FBX-ovi se
//      poslije mogu maknuti; nisu u gitu)
//   2. Assets/Models/Ljudi/Ljudi.controller: po jedno stanje za svaki klip (LjudiProba bira stanje po imenu, bez prijelaza)
//   3. materijali (URP Lit): tijelo / glava = boja + normal, glatkoća iz alfe boje (Rocketbox specular, puta SMOOTH_*),
//      opacity (kosa, trepavice) = alpha clip, obostrano
//   4. Assets/Resources/Ljudi/<avatar>.prefab: Animator (CullCompletely), LODGroup (gašenje ispod CULL visine ekrana ~80 m)
//   5. Assets/Resources/Ljudi/riva-stari.json: raspored na rivi Kaštel Starog (klupe World/Props/riva-klupe, pločnik World/Riva,
//      stabla riva.json), ne dira scenu
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Magistrala.Ljudi;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.EditorTools
{
    public static class LjudiBuilder
    {
        const string ROOT = LjudiImport.ROOT, ANIM = ROOT + "Anim/", RES = "Assets/Resources/Ljudi/";
        public static float SMOOTH_SKIN = .55f, SMOOTH_HAIR = .25f, CULL = .018f;
        // the probe's stretch of the Kaštel Stari riva (game x / z: Unity x = gx + 4200, z = −(gz + 5300))
        public static float GX0 = -7960, GX1 = -7795, GZ0 = -4605, GZ1 = -4560;

        static readonly string[] RocketboxAll = {
            "Female_Adult_01", "Male_Adult_14", "Female_Adult_03", "Male_Adult_01", "Female_Adult_13", "Male_Adult_08", "Female_Adult_17",
            "Male_Adult_11", "Female_Party_02", "Sports_Male_04", "Sports_Female_02", "Male_Child_02", "Female_Child_01" };
        // ljudi2: odjeća po datumu igre (kalendar od 20. 9.): rujan = toplo (kratki rukavi), listopad = prijelaz, zima = studeni–prosinac
        public static readonly string[] Seasons = { "rujan", "listopad", "zima" };
        public static string Season(System.DateTime d) => d.Month >= 11 || d.Month <= 3 ? "zima" : d.Month == 10 ? "listopad" : "rujan";
        // Rocketbox odjeća (pregled 29. 11., ~/Desktop/Magistrala-slike/2911-ljudi2): uglavnom ljetna; Male_Adult_08 / 11 izostavljeni
        // (tekstura glave na tijelu nakon uvoza: goli torzo, plava glava) dok se ne poprave
        static readonly Dictionary<string, string> RbSez = new Dictionary<string, string> {
            { "Female_Adult_01", "rujan listopad" }, { "Male_Adult_14", "rujan listopad zima" }, { "Female_Adult_03", "rujan" }, { "Male_Adult_01", "rujan" },
            { "Female_Adult_13", "rujan listopad" }, { "Male_Adult_08", "" }, { "Female_Adult_17", "rujan listopad" }, { "Male_Adult_11", "" },
            { "Female_Party_02", "rujan listopad" }, { "Sports_Male_04", "rujan" }, { "Sports_Female_02", "rujan listopad" },
            { "Male_Child_02", "rujan" }, { "Female_Child_01", "rujan listopad zima" } };
        // MakeHuman likovi: odjeća (Tools/makehuman/likovi.json) -> sezone; izvan sezone ih nema (mjesto preuzme drugi lik)
        static readonly Dictionary<string, string> MhSez = new Dictionary<string, string> {
            { "MH_Nono", "rujan listopad zima" }, { "MH_Baba", "rujan listopad zima" }, { "MH_Konobar", "rujan listopad zima" }, { "MH_Dijete", "listopad zima" },
            { "MH_Mama", "listopad zima" }, { "MH_Mladi", "listopad zima" }, { "MH_Ribar", "listopad zima" } };
        static string season = "rujan";
        static string[] Avatars = RocketboxAll;
        /// the avatars of one season, one Renderpeople variant per character (the same face never twice in a season), interleaved
        /// with Rocketbox so neighbours in the round-robin differ
        public static string[] Pool(string sez)
        {
            var rb = RocketboxAll.Where(a => RbSez.TryGetValue(a, out var t) && t.Contains(sez)).ToList();
            var rp = new List<string>(); var extra = new List<string>(); int si = System.Array.IndexOf(Seasons, sez);
            foreach (var g in LjudiRenderpeople.All().Where(v => v.sezone.Contains(sez) && Resources.Load<GameObject>("Ljudi/" + v.id)).GroupBy(v => v.lik))
            { var l = g.ToList(); rp.Add(l[si % l.Count].id); for (int k = 1; k < l.Count; k++) extra.Add(l[(si + k) % l.Count].id); }
            var outp = new List<string>(); int i = 0, j = 0;
            while (i < rb.Count || j < rp.Count) { if (j < rp.Count) outp.Add(rp[j++]); if (i < rb.Count) outp.Add(rb[i++]); }
            // the other variants of the same faces only after everyone else (round-robin: a twin is a whole lap away)
            outp.AddRange(extra);
            return outp.ToArray();
        }
        static string Face(string a) => a.StartsWith("rp_") ? a.Substring(0, a.LastIndexOf('_')) : a;
        static bool Child(string a) => a.Contains("Child") || a == "MH_Dijete";
        static bool Female(string a) => a.Contains("Female") || (a.StartsWith("rp_") && LjudiRenderpeople.Female(a.Split('_')[1]));

        [MenuItem("Magistrala/Ljudi: izgradi")]
        public static string Build()
        {
            var log = new System.Text.StringBuilder();
            Directory.CreateDirectory(ANIM); Directory.CreateDirectory(RES);
            log.Append(Clips()).Append('\n');
            var ctrl = Controller(); log.Append($"controller {ctrl.layers[0].stateMachine.states.Length} stanja\n");
            foreach (var a in RocketboxAll) log.Append(Prefab(a, ctrl)).Append('\n');
            foreach (var a in LjudiMakeHuman.Names()) log.Append(LjudiMakeHuman.Prefab(a, ctrl, RES)).Append('\n');
            log.Append(LjudiRenderpeople.Prefabs(ctrl, RES));
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            log.Append(Layout());
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            return log.ToString();
        }

        // ------------------------------------------------------------------ clips
        static string Clips()
        {
            int n = 0; if (!Directory.Exists(ROOT + "_AnimSrc")) return "klipovi: već izvučeni";
            foreach (var f in Directory.GetFiles(ROOT + "_AnimSrc", "*.fbx"))
            {
                var src = AssetDatabase.LoadAllAssetsAtPath(f).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
                if (!src) continue;
                string name = Path.GetFileName(f).Replace(".max.fbx", "");
                var dst = ANIM + name + ".anim";
                var copy = Object.Instantiate(src); copy.name = name;
                var old = AssetDatabase.LoadAssetAtPath<AnimationClip>(dst);
                if (old) { EditorUtility.CopySerialized(copy, old); Object.DestroyImmediate(copy); } else AssetDatabase.CreateAsset(copy, dst);
                n++;
            }
            return $"klipovi: {n} -> {ANIM}";
        }

        // state name = clip name (m_idle_neutral_01, f_walk_stroll_01, ...)
        static AnimatorController Controller()
        {
            var path = ROOT + "Ljudi.controller";
            var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (!c) c = AnimatorController.CreateAnimatorControllerAtPath(path);
            var sm = c.layers[0].stateMachine;
            foreach (var cs in sm.states.ToArray()) sm.RemoveState(cs.state);
            foreach (var g in AssetDatabase.FindAssets("t:AnimationClip", new[] { ANIM.TrimEnd('/') }))
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(g));
                var st = sm.AddState(clip.name); st.motion = clip; st.writeDefaultValues = true;
                if (clip.name == "m_idle_neutral_01") sm.defaultState = st;
            }
            var ls = c.layers; ls[0].iKPass = true; c.layers = ls; // LjudiSjedi: foot IK of the sitters
            EditorUtility.SetDirty(c); AssetDatabase.SaveAssets();
            return c;
        }

        // ljudi2: the walkers' clip: Rocketbox walk_neutral_01 (~1.2 m/s; walk_stroll_01 was 0.7–0.9 m/s), MakeHuman keeps the stroll
        public const string WALK = "walk_neutral_01";
        public static float WalkSpeed(bool female, string clip = WALK)
        {
            var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(ANIM + (female ? "f" : "m") + "_" + clip + ".anim");
            return c ? c.averageSpeed.magnitude : 1.1f;
        }

        // ------------------------------------------------------------------ materials + prefab
        static Material Mat(string dir, string name, Texture2D col, Texture2D nrm, bool clip)
        {
            var path = dir + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            m.SetTexture("_BaseMap", col); m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Metallic", 0); m.SetFloat("_WorkflowMode", 1);
            if (nrm) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1); m.EnableKeyword("_NORMALMAP"); } else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
            if (clip)
            {
                m.SetFloat("_AlphaClip", 1); m.SetFloat("_Cutoff", .45f); m.EnableKeyword("_ALPHATEST_ON");
                m.SetFloat("_Cull", (float)CullMode.Back); m.SetFloat("_Smoothness", SMOOTH_HAIR); m.SetFloat("_SmoothnessTextureChannel", 0);
                m.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                m.renderQueue = (int)RenderQueue.AlphaTest; m.SetOverrideTag("RenderType", "TransparentCutout");
            }
            else
            {
                m.SetFloat("_AlphaClip", 0); m.DisableKeyword("_ALPHATEST_ON"); m.SetFloat("_Cull", (float)CullMode.Back);
                m.SetFloat("_Smoothness", SMOOTH_SKIN); m.SetFloat("_SmoothnessTextureChannel", 1); m.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                m.renderQueue = -1; m.SetOverrideTag("RenderType", "Opaque");
            }
            m.SetFloat("_Surface", 0); m.SetFloat("_EnvironmentReflections", 1); m.SetFloat("_SpecularHighlights", 1);
            m.enableInstancing = false;
            EditorUtility.SetDirty(m);
            return m;
        }

        static string Prefab(string a, AnimatorController ctrl)
        {
            string dir = ROOT + a + "/"; var fbxPath = dir + a + ".fbx";
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath); if (!fbx) return a + ": nema FBX";
            var texs = AssetDatabase.FindAssets("t:Texture2D", new[] { dir.TrimEnd('/') }).Select(g => AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(g))).ToList();
            Texture2D T(string key) => texs.FirstOrDefault(t => t.name.EndsWith(key));
            var body = Mat(dir, a + "_body", T("_body_color"), T("_body_normal"), false);
            var head = Mat(dir, a + "_head", T("_head_color"), T("_head_normal"), false);
            var koza = Shader.Find("Magistrala/Koza"); if (koza) { head.shader = koza; EditorUtility.SetDirty(head); } // wrap-lit skin (Koza.shader)
            var op = T("_opacity_color") ? Mat(dir, a + "_opacity", T("_opacity_color"), null, true) : null;

            var go = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            go.name = a;
            var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var mesh = smr.sharedMesh;
            // submesh -> material: the opacity cards are the smallest submesh of three; head vs body by height
            var mats = new Material[mesh.subMeshCount]; int opIdx = -1;
            if (mesh.subMeshCount >= 3 && op) { int best = int.MaxValue; for (int i = 0; i < mesh.subMeshCount; i++) { int ic = (int)mesh.GetIndexCount(i); if (ic < best) { best = ic; opIdx = i; } } }
            int headIdx = -1; float hy = float.MinValue;
            for (int i = 0; i < mesh.subMeshCount; i++) if (i != opIdx && mesh.GetSubMesh(i).bounds.center.y > hy) { hy = mesh.GetSubMesh(i).bounds.center.y; headIdx = i; }
            for (int i = 0; i < mats.Length; i++) mats[i] = i == opIdx ? op : i == headIdx ? head : body;
            smr.sharedMaterials = mats;
            smr.updateWhenOffscreen = false; smr.skinnedMotionVectors = false; smr.quality = SkinQuality.Bone4;
            smr.shadowCastingMode = ShadowCastingMode.On; smr.receiveShadows = true;
            smr.lightProbeUsage = LightProbeUsage.Off; smr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;

            var an = go.GetComponent<Animator>(); if (!an) an = go.AddComponent<Animator>();
            an.runtimeAnimatorController = ctrl; an.applyRootMotion = false;
            an.cullingMode = AnimatorCullingMode.CullCompletely; an.updateMode = AnimatorUpdateMode.Normal;

            // ljudi2: no LODGroup (it clashed with the imported Mesh LOD); LjudiProba culls by distance
            foreach (var lg in go.GetComponentsInChildren<LODGroup>()) Object.DestroyImmediate(lg);

            var pf = PrefabUtility.SaveAsPrefabAsset(go, RES + a + ".prefab");
            Object.DestroyImmediate(go);
            int tris = 0; for (int i = 0; i < mesh.subMeshCount; i++) tris += (int)mesh.GetIndexCount(i) / 3;
            return $"{a}: {tris} tris, {mesh.subMeshCount} sub (glava {headIdx}, opacity {opIdx}), meshLods {mesh.lodCount}";
        }

        // ------------------------------------------------------------------ layout on the riva
        static Vector3 U(float gx, float y, float gz) => new Vector3(gx + 4200, y, -(gz + 5300));
        static bool Riva(float gx, float gz, out float y)
        {
            y = 0; var o = U(gx, 300, gz);
            if (!Physics.Raycast(o, Vector3.down, out var h, 600, ~0, QueryTriggerInteraction.Ignore)) return false;
            y = h.point.y; var t = h.collider.transform;
            while (t) { if (t.name == "Riva") return true; t = t.parent; }
            return false;
        }

        public static float TWIN_M = 40f, OBST_M = .8f, BODY = .3f; static string obstLog = "";
        static string Layout()
        {
            var sets = new List<Sezona>(); var log = new System.Text.StringBuilder(); LjudiData first = null;
            foreach (var sz in Seasons)
            {
                season = sz; Avatars = Pool(sz);
                var d = LayoutOne(out string l);
                // the same face (a Renderpeople character in any variant, or the same avatar) never twice on the riva: the later
                // one is left out (winter: a smaller wardrobe -> fewer people on the riva, as in real December)
                var kept = new List<Osoba>(); int dropped = 0;
                foreach (var o in d.people)
                {
                    if (kept.Any(k => Face(k.avatar) == Face(o.avatar))) { dropped++; continue; } // ljudi2: never twice on this riva (165 m: everyone is in sight)
                    kept.Add(o);
                }
                // a talker whose partner was left out: alone she / he looks round instead (a child alone is left out)
                int lone = 0;
                foreach (var o in kept.ToList())
                {
                    if (!o.state.Contains("gestic_talk")) continue;
                    if (kept.Any(k => k != o && k.path < 0 && !k.state.Contains("sit") && (new Vector2(k.x - o.x, k.z - o.z)).magnitude < 1.6f)) continue;
                    lone++; if (Child(o.avatar)) { kept.Remove(o); continue; }
                    o.state = o.state.Substring(0, 2) + "idle_look_around_01"; o.yaw = 180 + (o.yaw % 40 - 20);
                }
                d.people = kept.ToArray(); l += $"\n  sam u razgovoru: {lone} (-> gleda okolo / dijete izostavljeno)";
                l += $"\n  isto lice preblizu: {dropped} izostavljeno -> {kept.Count} ljudi";
                sets.Add(new Sezona { ime = sz, people = d.people });
                if (first == null) first = d; log.Append($"[{sz}] {Avatars.Length} avatara: {string.Join(", ", Avatars)}\n{l}\n");
            }
            first.sezone = sets.ToArray(); season = "rujan"; Avatars = RocketboxAll;
            File.WriteAllText(RES + "riva-stari.json", JsonUtility.ToJson(first, true));
            AssetDatabase.ImportAsset(RES + "riva-stari.json");
            return log.ToString();
        }

        static LjudiData LayoutOne(out string summary)
        {
            Physics.SyncTransforms();
            // obstacles: benches (World/Props/riva-klupe) and riva trees (riva.json)
            var benches = new List<(Vector2 g, float yaw, float y)>();
            var bg = GameObject.Find("World/RivaOprema/klupa-crvena") ?? GameObject.Find("World/Props/riva-klupe"); // ljudi2: RivaOprema benches (klupa-crvena) replaced the white ones
            if (bg) foreach (Transform b in bg.transform) { var p = b.position; float gx = p.x - 4200, gz = -p.z - 5300; if (gx >= GX0 && gx <= GX1 && gz >= GZ0 && gz <= GZ1) benches.Add((new Vector2(gx, gz), b.eulerAngles.y, p.y)); }
            benches = benches.OrderBy(b => b.g.x).ToList();
            var obst = new List<(Vector2 c, float r)>();
            foreach (var b in benches) obst.Add((b.g, 1.6f));
            var rj = MiniJson.O(MiniJson.Parse(File.ReadAllText(RivaBuilder.DATA)));
            foreach (var t in MiniJson.L(rj["trees"])) { var q = MiniJson.L(t); float x = (float)MiniJson.D(q[0]), z = (float)MiniJson.D(q[1]); if (x > GX0 - 5 && x < GX1 + 5 && z > GZ0 - 5 && z < GZ1 + 5) obst.Add((new Vector2(x, z), 1.0f)); }
            // ljudi2: the GPU-instanced trees (palms / tamarisks of the tree rows, Mapillary, street trees: World/Vegetation TreeRenderer
            // data, 24 B per tree: Unity x, y, z, rot, scale, prototype) and every piece of riva equipment (lamps, bins, bollards, bitts,
            // racks, bench ends: World/RivaOprema) -> nobody stands or walks within OBST_M of them
            var trd = GameObject.Find("World/Vegetation")?.GetComponent<TreeRenderer>()?.data; int nTree = 0, nProp = 0;
            if (trd) { var tb = trd.bytes; for (int i = 0; i + 24 <= tb.Length; i += 24) { float x = System.BitConverter.ToSingle(tb, i) - 4200, z = -System.BitConverter.ToSingle(tb, i + 8) - 5300; if (x > GX0 - 5 && x < GX1 + 5 && z > GZ0 - 5 && z < GZ1 + 5) { obst.Add((new Vector2(x, z), OBST_M)); nTree++; } } }
            var ro = GameObject.Find("World/RivaOprema");
            if (ro) foreach (Transform grp in ro.transform) foreach (Transform it in grp)
            {
                var p = it.position; float x = p.x - 4200, z = -p.z - 5300; if (!(x > GX0 - 5 && x < GX1 + 5 && z > GZ0 - 5 && z < GZ1 + 5)) continue;
                if (grp.name.StartsWith("klupa")) { var f = it.right; var e = new Vector2(f.x, -f.z) * .9f; obst.Add((new Vector2(x, z) + e, OBST_M)); obst.Add((new Vector2(x, z) - e, OBST_M)); } // bench ends
                obst.Add((new Vector2(x, z), OBST_M)); nProp++;
            }
            obstLog = $"prepreke: {nTree} stabala (trees.bytes), {nProp} komada opreme rive, {benches.Count} klupa";
            float Clear(Vector2 g) { float m = 99; foreach (var o in obst) m = Mathf.Min(m, (g - o.c).magnitude - o.r); return m; }

            // the paving across at each x: [land edge, sea edge] (riva land side = smaller game z)
            var rows = new List<(float gx, float z0, float z1)>();
            for (float gx = GX0; gx <= GX1; gx += 2f)
            {
                float z0 = float.NaN, z1 = float.NaN;
                // from the sea towards the land: the paving band along the water (not a paved patch beyond the street)
                for (float gz = GZ1; gz >= GZ0; gz -= .5f) if (Riva(gx, gz, out _)) { if (float.IsNaN(z1)) z1 = gz; z0 = gz; } else if (!float.IsNaN(z1)) break;
                if (!float.IsNaN(z0) && z1 - z0 >= 3f) rows.Add((gx, z0, z1));
            }
            // walking line: the clearest point across each row (away from benches / trees / the edges), smoothed
            var line = new List<Vector2>();
            foreach (var r in rows)
            {
                float best = -1, bz = (r.z0 + r.z1) / 2;
                for (float gz = r.z0 + 1.2f; gz <= r.z1 - 1.2f; gz += .25f)
                {
                    var g = new Vector2(r.gx, gz); float sc = Mathf.Min(Mathf.Min(Clear(g), Mathf.Min(Clear(g + new Vector2(0, 1.05f)), Clear(g - new Vector2(0, 1.05f))) + .3f), 2.5f) /* ljudi2: the lanes too */ - .15f * Mathf.Abs(gz - (r.z0 + r.z1) / 2);
                    if (sc > best) { best = sc; bz = gz; }
                }
                line.Add(new Vector2(r.gx, bz));
            }
            for (int it = 0; it < 3; it++) for (int i = 1; i + 1 < line.Count; i++) line[i] = new Vector2(line[i].x, (line[i - 1].y + line[i].y * 2 + line[i + 1].y) / 4);
            var path = new List<float>();
            foreach (var g in line) { Riva(g.x, g.y, out float y); var u = U(g.x, y, g.y); path.Add(u.x); path.Add(u.y); path.Add(u.z); }

            var rnd = new System.Random(7);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            var people = new List<Osoba>(); int ai = 0; var usedFaces = new HashSet<string>();
            // the next avatar of the round-robin whose face is not on this riva yet (the same Renderpeople character in another
            // variant counts as the same face); only when every face is used, a repeat (the twin filter in Layout then drops it)
            string Next(bool? female = null, bool adult = false)
            {
                for (int pass = 0; pass < 2; pass++)
                    for (int k = 0; k < Avatars.Length; k++)
                    {
                        var a = Avatars[(ai + k) % Avatars.Length];
                        if (female != null && Female(a) != female) continue;
                        if (adult && Child(a)) continue;
                        if (pass == 0 && usedFaces.Contains(Face(a))) continue;
                        ai = (ai + k + 1) % Avatars.Length; usedFaces.Add(Face(a)); return a;
                    }
                return Avatars[0];
            }
            string S(string a, string kind) => (Female(a) ? "f_" : "m_") + kind;
            float sea = 180; // yaw towards the sea here (Unity −z)

            // sitting: on the benches, 1–2 each; the root offset, the lean back and the feet's IK drop measured on the posed mesh
            // (LjudiSjedenje: nothing in the seat / backrest in any sample, the back within BACK_OK of the backrest)
            string[] sitClips = { "sit_chair_breathe_01", "sit_chair_idle_neutral_01", "sit_chair_idle_waiting_01", "sit_chair_idle_look_around", "sit_chair_gestic_thoughtful" };
            int bi = 0, si = 0; sitLog.Clear();
            foreach (var b in benches)
            {
                var rot = Quaternion.Euler(0, b.yaw, 0);
                var bu = U(b.g.x, b.y, b.g.y);
                int n = bi % 3 == 1 ? 1 : 2; float[] offs = n == 1 ? new[] { R(-.3f, .3f) } : new[] { -.47f, .47f };
                bool nono = bi == NonoBench && MH("MH_Nono"); if (nono) offs = new[] { -.47f, .47f };
                // ljudi2: winter: one per bench (the nono alone on his): the small winter wardrobe goes to walkers first
                if (season == "zima") offs = nono ? new[] { .47f } : new[] { offs[0] };
                foreach (var o in offs)
                {
                    var a = nono && o > 0 ? "MH_Nono" : Next(); var clip = nono && o > 0 ? "m_sit_chair_breathe_01" : S(a, sitClips[si++ % sitClips.Length]);
                    if (nono && o > 0) nonoAt = bu + rot * new Vector3(o, 0, 0);
                    var fit = LjudiSjedenje.Measure(a, clip);
                    var pos = bu + rot * new Vector3(o, fit.rootY, fit.rootZ);
                    sitLog.Add($"{a} {clip}: nagib {fit.lean:F0}°, koljena {fit.knee:F0}° (stopala +{fit.footFwd:F2} m naprijed), stopala IK {fit.feet:F2} m, leđa-naslon {fit.backGap:F3}, probija {fit.penSeat}/{fit.penBack}");
                    people.Add(new Osoba { avatar = a, state = clip, x = pos.x, y = pos.y, z = pos.z, yaw = b.yaw, spine = fit.lean, knee = fit.knee, footFwd = fit.footFwd, footUp = fit.footUp, footDrop = fit.feet, speed = R(.9f, 1.05f), phase = R(0, 1) });
                }
                bi++;
            }
            // walking (ljudi2: before the standing ones, so a small winter wardrobe still has walkers): both directions along the line, keeping right (±0.7 m)
            float[] along = { .08f, .35f, .55f, .78f, .93f };
            for (int k = 0; k < along.Length && line.Count > 1; k++)
            {
                var a = Next(null, true); bool f = Female(a); int dir = k % 2 == 0 ? 1 : -1;
                float spd = f ? R(.95f, 1.08f) : R(1.06f, 1.2f); // ljudi2: ~1.1–1.25 m/s on the ground, the clip at the same rate (no sliding)
                people.Add(new Osoba { avatar = a, state = S(a, WALK), path = 0, along = along[k], lane = .7f, dir = dir, speed = spd, walk = WalkSpeed(f), phase = R(0, 1), x = path[0], y = path[1], z = path[2] });
            }

            // standing: pairs talking and singles by the sea edge, spread along the rows between the benches
            var standX = new[] { .18f, .42f, .62f, .85f };
            for (int k = 0; k < standX.Length && rows.Count > 0; k++)
            {
                var r = rows[Mathf.Clamp((int)(standX[k] * rows.Count), 0, rows.Count - 1)];
                float gz = r.z1 - 1.1f; // a step from the sea edge
                Riva(r.gx, gz, out float y); var u = U(r.gx, y, gz);
                if (k % 2 == 0)
                {
                    // a pair facing each other, a little turned to the sea
                    var a1 = Next(true); var a2 = Next(false);
                    float yaw = sea + R(-20, 20);
                    var side = Quaternion.Euler(0, yaw, 0) * Vector3.right;
                    people.Add(new Osoba { avatar = a1, state = S(a1, "gestic_talk_relaxed_01"), x = u.x - side.x * .55f, y = y, z = u.z - side.z * .55f, yaw = yaw + 70, speed = R(.9f, 1.05f), phase = R(0, 1) });
                    people.Add(new Osoba { avatar = a2, state = S(a2, k == 0 ? "idle_neutral_01" : "gestic_talk_relaxed_01"), x = u.x + side.x * .55f, y = y, z = u.z + side.z * .55f, yaw = yaw - 110, speed = R(.9f, 1.05f), phase = R(0, 1) });
                }
                else
                {
                    var a = Next(k == 1 ? true : (bool?)null);
                    string st = k == 1 ? "f_cell_phone_textmessage" : S(a, "idle_look_around_01");
                    people.Add(new Osoba { avatar = a, state = st, x = u.x, y = y, z = u.z, yaw = k == 1 ? sea - 90 + R(-10, 10) : sea + R(-35, 35), speed = R(.9f, 1.05f), phase = R(0, 1), phone = st.Contains("cell_phone") }); // (texting: along the riva)
                }
            }
            var paths = new List<Staza> { new Staza { p = path.ToArray() } };
            MakeHumanLayout(people, rows, line, paths, R);

            // ljudi2: the standing ones (pairs together) nudged off trees / lamps / bins / bollards / bench ends: every body >= OBST_M + BODY
            // from their centres, on the riva paving
            Vector2 G(Osoba o) => new Vector2(o.x - 4200, -o.z - 5300);
            var stand = people.Where(o => o.path < 0 && !o.state.Contains("sit")).ToList(); var done = new HashSet<Osoba>(); int moved = 0, stuck = 0;
            foreach (var o in stand)
            {
                if (done.Contains(o)) continue;
                var grp = new List<Osoba> { o }; for (int gi = 0; gi < grp.Count; gi++) foreach (var q in stand) if (!grp.Contains(q) && (G(q) - G(grp[gi])).magnitude < 1.4f) grp.Add(q);
                foreach (var q in grp) done.Add(q);
                bool Ok(Vector2 off) => grp.All(q => { var g = G(q) + off; return Clear(g) >= BODY && Riva(g.x, g.y, out _); });
                if (Ok(Vector2.zero)) continue;
                Vector2 best = Vector2.zero; bool found = false;
                for (float rr = .4f; rr <= 5f && !found; rr += .4f) for (int k = 0; k < 16 && !found; k++) { var off = new Vector2(Mathf.Cos(k * Mathf.PI / 8), Mathf.Sin(k * Mathf.PI / 8)) * rr; if (Ok(off)) { best = off; found = true; } }
                if (!found) { stuck++; foreach (var q in grp) people.Remove(q); continue; }
                moved++;
                foreach (var q in grp) { var g = G(q) + best; Riva(g.x, g.y, out float y); var u = U(g.x, y, g.y); q.x = u.x; q.y = y; q.z = u.z; }
            }
            // the walkers' lanes (line ± lane): the closest obstacle, for the log
            float laneMin = 99; for (int i = 1; i < line.Count; i++) { var f = (line[i] - line[i - 1]).normalized; var rgt = new Vector2(-f.y, f.x); foreach (var ln in new[] { .7f, -.7f, .45f, 1.05f }) laneMin = Mathf.Min(laneMin, Clear(line[i] + rgt * ln)); }
            obstLog += $"; stoje: {moved} grupa pomaknuto, {stuck} izostavljeno; staza šetača: najbliža prepreka {laneMin + OBST_M:F2} m od središta";

            var data = new LjudiData { people = people.ToArray(), paths = paths.ToArray() };
            summary = string.Join("\n", sitLog) + "\n" + obstLog + "\n" + $"raspored: {people.Count} ljudi ({people.Count(p => p.state.Contains("sit"))} sjedi, {people.Count(p => p.path >= 0)} šeće), {benches.Count} klupa, staza {line.Count} točaka ({rows.Count} redova pločnika), hod m {WalkSpeed(false):F2} / f {WalkSpeed(true):F2} m/s";
            return data;
        }
        static readonly List<string> sitLog = new List<string>();

        // ------------------------------------------------------------------ MakeHuman (proba uz Rocketbox): 6 likova oko druge klupe (~x -7915..-7865)
        public static int NonoBench = 1; static Vector3 nonoAt;
        static bool MH(string n) => MhSez.TryGetValue(n, out var t) && t.Contains(season) && File.Exists(LjudiMakeHuman.DIR + n + "/" + n + ".json") && Resources.Load<GameObject>("Ljudi/" + n);
        static void MakeHumanLayout(List<Osoba> people, List<(float gx, float z0, float z1)> rows, List<Vector2> line, List<Staza> paths, System.Func<float, float, float> R)
        {
            if (rows.Count == 0) return;
            (float gx, float z0, float z1) Row(float gx) => rows.OrderBy(r => Mathf.Abs(r.gx - gx)).First();
            Osoba Stand(string a, string state, float gx, float gz, float yaw, bool phone = false)
            {
                Riva(gx, gz, out float y); var u = U(gx, y, gz);
                var o = new Osoba { avatar = a, state = state, x = u.x, y = y, z = u.z, yaw = yaw, speed = R(.95f, 1.03f), phase = R(0, 1), phone = phone };
                people.Add(o); return o;
            }
            float sea = 180;
            // ribar: a step from the sea edge, looking out to sea
            if (MH("MH_Ribar")) { var r = Row(-7893); Stand("MH_Ribar", "m_idle_look_around_01", r.gx, r.z1 - .9f, sea + 8); }
            // mladi: texting next to the Rocketbox girl on her phone (side by side for comparison)
            var girl = people.FirstOrDefault(p => p.state == "f_cell_phone_textmessage");
            if (MH("MH_Mladi") && girl != null) { float gx = girl.x - 4200, gz = -girl.z - 5300 - 1.3f; Stand("MH_Mladi", "f_cell_phone_textmessage", gx, gz, girl.yaw + 8, true); }
            // konobar: on the land side of the riva (no café on this stretch: he stands at the street edge looking out)
            if (MH("MH_Konobar")) { var r = Row(-7897); Stand("MH_Konobar", "m_idle_neutral_01", r.gx, r.z0 + 1.0f, sea - 15); }
            // walkers on their own short stretch (back and forth in sight of the others): baba alone, mama with the child on her right
            var sub = line.Where(g => g.x >= -7912 && g.x <= -7872).ToList();
            if (sub.Count >= 2)
            {
                var sp = new List<float>(); foreach (var g in sub) { Riva(g.x, g.y, out float y); var u = U(g.x, y, g.y); sp.Add(u.x); sp.Add(u.y); sp.Add(u.z); }
                int pi = paths.Count; paths.Add(new Staza { p = sp.ToArray() });
                float wf = WalkSpeed(true, "walk_stroll_01"), wm = WalkSpeed(false, "walk_stroll_01");
                if (MH("MH_Baba")) people.Add(new Osoba { avatar = "MH_Baba", state = "f_walk_stroll_01", path = pi, along = .25f, lane = .7f, dir = -1, speed = .85f, walk = wf, phase = R(0, 1), x = sp[0], y = sp[1], z = sp[2] });
                if (MH("MH_Mama")) people.Add(new Osoba { avatar = "MH_Mama", state = "f_walk_stroll_01", path = pi, along = .6f, lane = .45f, dir = 1, speed = .92f, walk = wf, phase = 0, x = sp[0], y = sp[1], z = sp[2] });
                // the child: shorter legs, the clip faster (1.3x) at mama's ground speed
                if (MH("MH_Dijete")) people.Add(new Osoba { avatar = "MH_Dijete", state = "m_walk_stroll_01", path = pi, along = .6f, lane = 1.05f, dir = 1, speed = 1.3f, walk = wf * .92f / 1.3f, phase = .3f, x = sp[0], y = sp[1], z = sp[2] });
            }
        }
    }
}
