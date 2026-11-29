// Shared L4H1 material finish for the four player vans; applied once at startup.
// Authored gauges, livery and Galeb wear layers stay intact. Mirrors use the cached optical-plane fit in MirrorCams.
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala
{
    public static class VehicleLook
    {
        public static readonly bool Off = Arg("-vozlook") == "0";

        // glass (28. 11., Marko: "stakla izgledaju mliječno"): a near-black tint at alpha ~.3 – with the premultiplied blend the
        // albedo only darkens what is behind, the sky / street comes from the reflection (smoothness ~.97, URP's fresnel).
        // paintN / grime: the detail normal map's strength on the paint and the dirt at the sills / arches (Detail below)
        struct Profile { public float paintRough, coat, coatRough, boxCoat, glassA, glassRough, paintN, grime; public Color glassTint, white; }
        static Profile For(string id) => id switch
        {
            // Zdravko's clean black sedan; keep the authored black texture and a softer clear coat.
            "zdravko" => new Profile { paintRough = .25f, coat = .55f, coatRough = .12f, boxCoat = .45f, glassA = .3f, glassRough = .03f, glassTint = new Color(.012f, .016f, .02f), paintN = .25f, grime = .25f, white = new Color(.012f, .014f, .018f) },
            // Mate's old L3H2 van: the paint has lost its gloss (chalky white, a thin worn coat), dings, dirty sills
            "galebl3h2" => new Profile { paintRough = .4f, coat = .1f, coatRough = .3f, boxCoat = .3f, glassA = .3f, glassRough = .05f, glassTint = new Color(.03f, .034f, .034f), paintN = .55f, grime = 1f, white = new Color(.80f, .80f, .77f) },
            // the firm's van: a clean modern white under a satin-glossy coat. kombi3 (29. 11., Marko: dark blotches on the bonnets,
            // the coat mirrored the pine crowns): a softer coat (.12 rough, .55 strength), the base a touch rougher, the waviness
            // in the detail map much weaker; the white a slightly warm grey-white, not pure (real van whites are ~.8 albedo)
            "sprinter" or "mali" or "l4h1" => new Profile { paintRough = .3f, coat = .55f, coatRough = .12f, boxCoat = .45f, glassA = .3f, glassRough = .03f, glassTint = new Color(.012f, .016f, .02f), paintN = .35f, grime = .5f, white = new Color(.85f, .845f, .82f) },
            // Generic fallback finish for editor previews
            _ => new Profile { paintRough = .28f, coat = 1f, coatRough = .05f, boxCoat = .55f, glassA = .3f, glassRough = .03f, glassTint = new Color(.012f, .016f, .02f), paintN = .4f, grime = .5f, white = new Color(.82f, .815f, .79f) },
        };

        static readonly int BaseColor = Shader.PropertyToID("baseColorFactor"), BaseTex = Shader.PropertyToID("baseColorTexture"),
            Metal = Shader.PropertyToID("metallicFactor"), Rough = Shader.PropertyToID("roughnessFactor"),
            Coat = Shader.PropertyToID("clearcoatFactor"), CoatRough = Shader.PropertyToID("clearcoatRoughnessFactor"),
            Emis = Shader.PropertyToID("emissiveFactor"), EmisTex = Shader.PropertyToID("emissiveTexture");

        public static void Apply(Transform root, string id)
        {
            if (Off || !root) return;
            var P = For(id);
            Material coatSrc = null, coatOccSrc = null, glassSrc = null;
            var look = Resources.LoadAll<Material>("Vehicles/Look");
            foreach (var m in look) { if (m.name == "PaintCoat") coatSrc = m; else if (m.name == "PaintCoatOcc") coatOccSrc = m; else if (m.name == "Glass") glassSrc = m; }
            int nPaint = 0, nGlass = 0, nMetal = 0, nPlastic = 0, nLamp = 0;
            var detail = new System.Collections.Generic.List<(MeshRenderer r, int sub, Kind k)>();
            bool lampReflector = PlayerTruck.Modern(id); // the four vans' headlamps are bulbs in chrome bowls behind a clear lens
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is not MeshRenderer) continue;
                if (r.name == "windscreen_fx") continue; // WindscreenFx's own material
                var mats = r.materials; bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i]; if (!m) continue;
                    string n = m.name.Replace(" (Instance)", "");
                    if (PlayerTruck.Modern(id)) n = VanMaterial(m, n);
                    if (n.StartsWith("L_")) nLamp++;
                    if (id == "zdravko" && n.StartsWith("L_"))
                    {
                        // Parked, ignition off: coloured optical surfaces, no lamp emission.
                        m.SetColor(Emis, Color.black); m.SetFloat(Rough, .14f); m.SetFloat(Metal, .2f);
                    }
                    if (n == "L_head" && lampReflector)
                    {
                        // the bulbs / projector lens inside the bowls: no AO either; clear glass (grey, glossy) rather than flat
                        // white paint – the Sprinter's projector was a white disc. TruckLights' emission lights them up.
                        m.renderQueue = LampQueue; m.SetColor(BaseColor, new Color(.42f, .43f, .45f, 1)); m.SetFloat(Metal, .5f); m.SetFloat(Rough, .05f);
                    }
                    if (!NoDetail) Interior(r, i, m, n, detail);
                    if (n.StartsWith("i_") || n.StartsWith("v2_") || n.StartsWith("v3_") || n.StartsWith("M_") || n.StartsWith("cargo") || n.StartsWith("pallet")) continue; // the cab interior / load
                    switch (n)
                    {
                        case "paint": case "firm_white_paint": case "galeb_body":
                        {
                            detail.Add(((MeshRenderer)r, i, Kind.Paint));
                            var src = m.IsKeywordEnabled("_OCCLUSION") ? coatOccSrc : coatSrc;
                            if (!m.shader.name.EndsWith("Clearcoat") && src) { mats[i] = m = Recoat(m, src); changed = true; }
                            m.SetFloat(Rough, P.paintRough); m.SetFloat(Coat, P.coat); m.SetFloat(CoatRough, P.coatRough);
                            if (!m.GetTexture(BaseTex)) m.SetColor(BaseColor, P.white); // Galeb: a faintly yellowed white; firm vans: warm grey-white
                            nPaint++; break;
                        }
                        case "box_panel": case "box_panel_w":
                            detail.Add(((MeshRenderer)r, i, Kind.Paint));
                            m.SetFloat(Coat, P.boxCoat); m.SetFloat(CoatRough, .14f); m.SetFloat(Rough, .38f);
                            if (!m.GetTexture(BaseTex)) m.SetColor(BaseColor, P.white * 1.01f);
                            nPaint++; break;
                        case "glass": case "Vitre": case "lens_clear":
                            if (glassSrc) { mats[i] = m = Recoat(m, glassSrc); changed = true; }
                            // lamp lens: clear polycarbonate – the reflection only, a near-black albedo (28. 11.: the old milky
                            // white .9 at alpha .12 lit up as a flat white veil over the whole lamp, Marko: "svjetla su loša")
                            Glass(m, n == "lens_clear" ? .08f : P.glassA, n == "lens_clear" ? new Color(.03f, .032f, .035f) : P.glassTint, n == "lens_clear" ? .02f : P.glassRough); nGlass++; break;
                        case "chrome":
                            m.SetFloat(Metal, 1); m.SetFloat(Rough, .06f); nMetal++; break;
                        case "reflector":
                            // the chrome bowls behind the lens: a bright, slightly soft mirror, drawn just before the lens (queue
                            // 2980, still opaque blending + depth write) so the after-opaque SSAO does not blacken the deep bowls
                            // (they read as dark holes); behind the lens they need no AO, the lens has no motion vectors either
                            m.SetFloat(Metal, 1); m.SetFloat(Rough, .2f); m.SetColor(BaseColor, new Color(.95f, .95f, .95f, 1));
                            m.renderQueue = LampQueue; nMetal++; break;
                        case "alu": case "rim": case "plain_grille_satin": case "step_plate":
                            m.SetFloat(Metal, 1); m.SetFloat(Rough, id == "galebl3h2" ? .4f : .25f); nMetal++; break;
                        case "mirror": case "outside_mirror_glass":
                            m.SetFloat(Metal, 1); m.SetFloat(Rough, .03f); nMetal++; break;
                        case "black_plastic": case "black_trim": case "grille_dark": case "firm_dark_trim": case "chassis":
                            detail.Add(((MeshRenderer)r, i, Kind.Plastic));
                            m.SetFloat(Metal, 0); m.SetFloat(Rough, id == "galebl3h2" ? .72f : .6f);
                            if (!m.GetTexture(BaseTex)) m.SetColor(BaseColor, new Color(.035f, .037f, .04f));
                            nPlastic++; break;
                        case "mudflap": case "tn_rubber": case "tyre":
                            detail.Add(((MeshRenderer)r, i, Kind.Tyre));
                            m.SetFloat(Metal, 0); m.SetFloat(Rough, .85f); nPlastic++; break;
                    }
                }
                if (changed) r.materials = mats;
            }
            if (lampReflector) HeadReflectors(root);
            if (!NoDetail) Detail(root, detail, P);
            if (lampReflector && Arg("-vozrear") != "0") RearLampOptics.Apply(root, glassSrc, id, owned); // rear covers and bulbs have different surface roles
            ContactShadow(root);
            if (lampReflector) VanProbe.Attach(root); // the player van's own (time-sliced) reflection probe, -vozprobe 0 = off
            Debug.Log($"[vozlook] {id}: lak {nPaint}, stakla {nGlass}, metal {nMetal}, plastika {nPlastic}, svjetla {nLamp}");
        }

        /// the L4H1 van's materials (BalkanDriver assets-src/kombi-l4h1 k2_build.py) → the shared look classes; its lamp materials
        /// are renamed to TruckLights' L_* (Lights_Front head, Lights_Brake tail / brake, Lights_Reverse, Lights_Indicator L_blink)
        static string VanMaterial(Material m, string n)
        {
            if (n.StartsWith("L_")) return n; // authored / already-normalized lamp names remain in the lamp path
            switch (n)
            {
                case "Lights_Fog": m.name = "L_fog"; return "L_fog";
                case "Lights_Marker": m.name = "L_marker"; return "L_marker";
                case "Lights_Front": m.name = "L_head"; return "L_head";
                case "Lights_Brake": m.name = "L_brake"; return "L_brake";
                case "Lights_Reverse": m.name = "L_reverse"; return "L_reverse";
                case "Lights_Indicator": m.name = "L_blink"; return "L_blink";
                case "Body_Paint": return "paint";
                case "Box_White": return "box_panel";
                case "Glass": return "glass";
                case "Lamp_Lens": return "lens_clear";
                case "Chrome": return "chrome";
                case "Lamp_Reflector": return "reflector";
                case "Alu_Satin": case "Rim": case "Silver": return "alu";
                case "Mirror_Glass": return "mirror";
                case "Black_Plastic": case "Chassis_Black": return "black_plastic";
                case "Tyre": return "tyre";
                default: return "i_" + n; // interior, gauges, plates, livery: as modelled
            }
        }

        /// lamp internals (reflector bowls, bulbs): late in the transparent range, before the lenses (glass template, 3000)
        const int LampQueue = 2980;

        static readonly string[] BlendKeywords = { "_ALPHAPREMULTIPLY_ON", "_ALPHAMODULATE_ON", "_SURFACE_TYPE_TRANSPARENT", "_ALPHATEST_ON" };
        static readonly string[] BlendState = { "_Surface", "_Blend", "_BlendModePreserveSpecular", "_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha", "_ZWrite", "_AlphaClip" };
        static Material Recoat(Material m, Material src)
        {
            var c = new Material(src) { name = m.name.Replace(" (Instance)", "") };
            c.CopyMatchingPropertiesFromMaterial(m);
            // the template's blend state stays (the glass template: alpha + preserve specular)
            foreach (var p in BlendState) if (src.HasProperty(p)) c.SetFloat(p, src.GetFloat(p));
            // ... and its blend keywords: CopyMatchingPropertiesFromMaterial also copies the imported material's keywords, and the
            // glTF glass came without _ALPHAPREMULTIPLY_ON. With the template's One / OneMinusSrcAlpha blend ("preserve specular")
            // the albedo was then added at full strength instead of × alpha: a grey-white veil over every window (28. 11.:
            // "stakla mliječna"; the cause of the milky glass on all four vans, lamp lenses too)
            foreach (var k in BlendKeywords) c.SetKeyword(new LocalKeyword(c.shader, k), src.IsKeywordEnabled(k));
            c.renderQueue = src.renderQueue;
            return c;
        }

        static void Glass(Material m, float a, Color tint, float rough)
        {
            var c = tint; c.a = a;
            // (the template Resources/Vehicles/Look/Glass is alpha blended with "Preserve Specular Lighting": the reflection keeps
            // its full strength over the low alpha, the albedo is premultiplied – _ALPHAPREMULTIPLY_ON, see Recoat)
            m.SetColor(BaseColor, c); m.SetFloat(Metal, 0); m.SetFloat(Rough, rough);
        }

        // ------------------------------------------------------------------ detail normals + grime
        /// -vozdetalj 0: A/B without the detail normal maps / grime
        public static readonly bool NoDetail = Arg("-vozdetalj") == "0";
        enum Kind { Paint, Plastic, Tyre, Fabric, Leather, Dash, Rubber }
        // per kind: one tile of the map in metres, the normal strength
        static readonly float[] KindTile = { 1f, .2f, .25f, .1f, .1f, .12f, .25f };
        static readonly float[] KindN = { 0f, .45f, .6f, .9f, .7f, .55f, .4f };
        static readonly int NormTex = Shader.PropertyToID("normalTexture"), NormScale = Shader.PropertyToID("normalTexture_scale"),
            NormUv = Shader.PropertyToID("normalTexture_texCoord"), NormSt = Shader.PropertyToID("normalTexture_ST");
        static Texture2D paintN, plasticN, tyreN, fabricN, leatherN, fabricA;
        static Texture2D KindTex(Kind k) => k switch
        {
            Kind.Paint => paintN, Kind.Plastic or Kind.Dash => plasticN, Kind.Tyre or Kind.Rubber => tyreN, Kind.Fabric => fabricN, _ => leatherN,
        };

        /// kombi3 (29. 11.): the cab – what the driver looks at for hours. Seats get a woven cloth normal, the steering wheel rim
        /// pebbled leather, dashboard / door cards / trim a fine grained plastic, the door / window seals rubber grain; the
        /// dashboard a hair lighter than black (.04 read as a flat hole, real dashboards are dark grey ~.06), cloth fully rough.
        /// The baked vertex AO (Tools/vehicles/look/bake_vertex_ao.py) darkens the corners, under the dash, around the gauges.
        static void Interior(Renderer r, int i, Material m, string n, System.Collections.Generic.List<(MeshRenderer r, int sub, Kind k)> detail)
        {
            if (r is not MeshRenderer mr) return;
            switch (n)
            {
                case "i_Interior_Seat": detail.Add((mr, i, Kind.Fabric)); m.SetFloat(Rough, .95f); break;
                case "i_Interior_Dash":
                    bool wheel = r.name.StartsWith("steering");
                    detail.Add((mr, i, wheel ? Kind.Leather : Kind.Dash)); m.SetFloat(Rough, wheel ? .55f : .68f);
                    if (!m.GetTexture(BaseTex)) m.SetColor(BaseColor, wheel ? new Color(.035f, .035f, .037f) : new Color(.068f, .07f, .074f));
                    break;
                case "i_Interior_Trim": detail.Add((mr, i, Kind.Dash)); m.SetFloat(Rough, .7f); break;
                case "i_Rubber": detail.Add((mr, i, Kind.Rubber)); m.SetFloat(Rough, .8f); break;
            }
        }

        /// The vans' paint, black plastic and tyres had no texture at all (flat colour → "plastično"). Their source UVs are unusable
        /// (a third of the triangles have zero UV area, others span hundreds of units), so the untextured submeshes get new UVs:
        /// a box projection in metres (one tile of paint_detail_n = 1 m, plastic grain .2 m, tyre .25 m), and tangents from them.
        /// The maps are isotropic noise (Tools/vehicles/look/make_detail_normals.py: orange peel + shallow dings, plastic grain,
        /// rubber), so the projection's direction / seams do not show. Vertex colours (the glTF shaders multiply the base colour
        /// by them, white elsewhere) darken the paint towards the sills and around the wheel arches: road grime, a soft AO.
        /// Once at startup, per renderer (all LODs); the meshes are copied (readable glTF meshes only). No extra GPU cost but one
        /// normal map sample on these materials.
        static void Detail(Transform root, System.Collections.Generic.List<(MeshRenderer r, int sub, Kind k)> list, Profile P)
        {
            if (list.Count == 0) return;
            paintN ??= Resources.Load<Texture2D>("Vehicles/Look/paint_detail_n");
            plasticN ??= Resources.Load<Texture2D>("Vehicles/Look/plastic_grain_n");
            tyreN ??= Resources.Load<Texture2D>("Vehicles/Look/tyre_grain_n");
            fabricN ??= Resources.Load<Texture2D>("Vehicles/Look/fabric_n");
            leatherN ??= Resources.Load<Texture2D>("Vehicles/Look/leather_n");
            fabricA ??= Resources.Load<Texture2D>("Vehicles/Look/fabric_a"); // kabina (28. 11.): the cloth's weave in colour too (make_cab_albedo.py)
            if (!paintN || !plasticN || !tyreN || !fabricN || !leatherN) { Debug.LogWarning("[vozlook] detail normal maps missing (Resources/Vehicles/Look)"); return; }
            // wheel centres in the root frame (arch grime), ground = lowest wheel bottom
            var wheels = new System.Collections.Generic.List<Vector3>(); float ground = float.MaxValue;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("wheel_") && t.name.Length == 7) { var c = root.InverseTransformPoint(t.position); wheels.Add(c); ground = Mathf.Min(ground, c.y - .37f); }
            if (ground == float.MaxValue) ground = 0;
            var byRenderer = new System.Collections.Generic.Dictionary<MeshRenderer, System.Collections.Generic.List<(int sub, Kind k)>>();
            foreach (var (r, sub, k) in list) { if (!byRenderer.TryGetValue(r, out var l)) byRenderer[r] = l = new(); l.Add((sub, k)); }
            int nMesh = 0;
            foreach (var kv in byRenderer)
            {
                var r = kv.Key; var mf = r.GetComponent<MeshFilter>(); var mesh = mf ? mf.sharedMesh : null;
                if (!mesh || !mesh.isReadable || mesh.subMeshCount != r.sharedMaterials.Length) continue;
                var v = mesh.vertices; var nrm = mesh.normals; if (nrm == null || nrm.Length != v.Length) continue;
                var uv = mesh.uv; if (uv == null || uv.Length != v.Length) uv = new Vector2[v.Length];
                var col = mesh.colors; bool hadCol = col != null && col.Length == v.Length; if (!hadCol) { col = new Color[v.Length]; for (int i = 0; i < col.Length; i++) col[i] = Color.white; }
                // vertices any other submesh uses keep their UVs (livery, plates, gauges are textured)
                var tan = new Vector4[v.Length]; var mineV = new bool[v.Length];
                var locked = new bool[v.Length]; var kindOf = new int[v.Length]; for (int i = 0; i < kindOf.Length; i++) kindOf[i] = -1;
                var mine = new System.Collections.Generic.HashSet<int>(); foreach (var (sub, _) in kv.Value) mine.Add(sub);
                for (int s = 0; s < mesh.subMeshCount; s++) if (!mine.Contains(s)) foreach (var i in mesh.GetTriangles(s)) locked[i] = true;
                foreach (var (sub, k) in kv.Value) foreach (var i in mesh.GetTriangles(sub)) kindOf[i] = (int)k;
                var M = root.worldToLocalMatrix * r.transform.localToWorldMatrix; var s3 = r.transform.lossyScale;
                for (int i = 0; i < v.Length; i++)
                {
                    if (kindOf[i] < 0 || locked[i]) continue;
                    var k = (Kind)kindOf[i];
                    float tile = KindTile[(int)k];
                    var p = Vector3.Scale(v[i], s3) / tile; var n = nrm[i]; float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                    // the tangent: the projection's u axis made perpendicular to the normal – smooth over the surface (tangents from
                    // the box UVs flipped / collapsed where neighbouring vertices pick different faces: dark blotches)
                    Vector3 refU = ax >= ay && ax >= az ? Vector3.forward : Vector3.right;
                    uv[i] = ax >= ay && ax >= az ? new Vector2(p.z, p.y) : ay >= az ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
                    var tu = (refU - n * Vector3.Dot(n, refU)).normalized; tan[i] = new Vector4(tu.x, tu.y, tu.z, 1); mineV[i] = true;
                    if (k != Kind.Paint) continue;
                    // grime: the lowest ~0.5 m of the body and a ring around each wheel, broken up a little along the van; only on
                    // faces that do not look up (kombi3: the Mali's bonnet front edge sat in the band – its big triangles smeared
                    // the brown over the whole bonnet). Multiplied into the baked AO colours (bake_vertex_ao.py), not replacing them.
                    var q = M.MultiplyPoint3x4(v[i]); float h = q.y - ground; float up = M.MultiplyVector(n).normalized.y;
                    float g = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.3f, .8f, h));
                    foreach (var w in wheels)
                    {
                        float d = new Vector2(q.y - w.y, q.z - w.z).magnitude; if (Mathf.Abs(q.x - w.x) > .45f) continue;
                        g = Mathf.Max(g, (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.42f, .62f, d))) * .8f);
                    }
                    g *= .8f + .2f * Mathf.Sin(q.z * 2.3f + q.x * 5.1f) * Mathf.Sin(q.z * 7.9f);
                    g *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, .6f, up));
                    g = Mathf.Clamp01(g * P.grime);
                    var c0 = col[i]; var gc = Color.Lerp(Color.white, new Color(.68f, .64f, .57f), g * .6f);
                    col[i] = new Color(c0.r * gc.r, c0.g * gc.g, c0.b * gc.b, c0.a);
                }
                Mesh copy = mesh;
                if (!owned.Contains(mesh)) { copy = Object.Instantiate(mesh); copy.name = mesh.name; owned.Add(copy); }
                copy.uv = uv; copy.colors = col; copy.RecalculateTangents();
                var t0 = copy.tangents; for (int i = 0; i < t0.Length; i++) if (mineV[i]) t0[i] = tan[i]; copy.tangents = t0;
                mf.sharedMesh = copy; nMesh++;
                var mats = r.sharedMaterials;
                foreach (var (sub, k) in kv.Value)
                {
                    var m = mats[sub]; if (!m || !m.HasProperty(NormTex)) continue;
                    var tex = KindTex(k);
                    m.SetTexture(NormTex, tex); m.SetFloat(NormUv, 0); m.SetVector(NormSt, new Vector4(1, 1, 0, 0));
                    // (the base layer only: the clearcoat graph's own coat normal input reads the map unpacked wrong – big dark
                    // blotches over the bonnet; the coat stays a smooth mirror over the peel of the base, which reads fine)
                    m.SetFloat(NormScale, k == Kind.Paint ? P.paintN : KindN[(int)k]);
                    // the seat cloth: melange threads multiplied into the seat colour (same box UVs / tile as fabric_n)
                    if (k == Kind.Fabric && fabricA && !m.GetTexture(BaseTex)) m.SetTexture(BaseTex, fabricA);
                }
            }
            if (nMesh > 0) Debug.Log($"[vozlook] detalj: {nMesh} mreža, {list.Count} materijala");
        }
        static readonly System.Collections.Generic.HashSet<Mesh> owned = new();

        // ------------------------------------------------------------------ headlamp reflectors
        /// The vans' Lamp_Reflector submesh holds every lamp's chrome (head, tail, mirror indicators). The bowls around the head
        /// bulbs (L_head) move to their own submesh / material "L_headrefl", so TruckLights can light the whole bowl up with the
        /// dipped beams (before: only the tiny bulbs glowed and the lamp stayed a grey reflection at night). Per renderer, all
        /// LODs; the mesh is copied once at startup (readable glTF meshes only).
        static void HeadReflectors(Transform root)
        {
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf ? mf.sharedMesh : null; if (!mesh || !mesh.isReadable) continue;
                var mats = r.sharedMaterials; int refl = -1, head = -1; if (mats.Length != mesh.subMeshCount) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (!mats[i]) continue; string mn = mats[i].name.Replace(" (Instance)", "");
                    if (mn == "Lamp_Reflector") refl = i; else if (mn == "L_head") head = i;
                }
                if (refl < 0 || head < 0) continue;
                // the head bulbs' box (mesh space) grown by 0.3 m: both headlamps' bowls, not the tail lamps or the mirrors
                var hb = mesh.GetSubMesh(head).bounds; hb.Expand(.6f);
                var v = mesh.vertices; var tri = mesh.GetTriangles(refl);
                var keep = new System.Collections.Generic.List<int>(tri.Length); var front = new System.Collections.Generic.List<int>();
                for (int t = 0; t < tri.Length; t += 3)
                {
                    var c = (v[tri[t]] + v[tri[t + 1]] + v[tri[t + 2]]) / 3f;
                    var dst = hb.Contains(c) ? front : keep; dst.Add(tri[t]); dst.Add(tri[t + 1]); dst.Add(tri[t + 2]);
                }
                if (front.Count == 0) continue;
                var copy = Object.Instantiate(mesh); copy.name = mesh.name; owned.Add(copy);
                copy.subMeshCount = mesh.subMeshCount + 1;
                copy.SetTriangles(keep, refl, true); copy.SetTriangles(front, mesh.subMeshCount, true);
                mf.sharedMesh = copy;
                var hm = new Material(mats[refl]) { name = "L_headrefl" };
                var nm = new Material[mats.Length + 1]; System.Array.Copy(mats, nm, mats.Length);
                nm[nm.Length - 1] = hm; r.sharedMaterials = nm; n++;
            }
            if (n > 0) Debug.Log($"[vozlook] reflektori farova: {n} mreža");
        }

        // ------------------------------------------------------------------ contact shadow
        static void ContactShadow(Transform root)
        {
            var mat = Resources.Load<Material>("Vehicles/Look/ContactShadow"); if (!mat) return;
            var model = root.Find("Model") ?? root;
            // the body's footprint in the root frame (renderers of the model, wheels included), ground = lowest wheel point
            var b = new Bounds(); bool any = false;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "windscreen_fx") continue;
                var lb = r.localBounds; var M = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var p = M.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            if (!any) return;
            var go = new GameObject("contact_shadow"); go.transform.SetParent(model, false);
            go.layer = root.gameObject.layer;
            var w = b.size.x * .58f + .25f; var l = b.size.z * .54f + .3f; var y = b.min.y + .03f;
            var mesh = new Mesh { name = "contact_shadow" };
            mesh.vertices = new[] { new Vector3(-w, 0, -l), new Vector3(w, 0, -l), new Vector3(-w, 0, l), new Vector3(w, 0, l) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false; mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            // placed in the root frame (the model may be yawed 180°): centre of the footprint, just above the wheels' contact
            go.transform.position = root.TransformPoint(new Vector3(b.center.x, y, b.center.z));
            go.transform.rotation = root.rotation;
        }

        static string Arg(string k)
        {
            var a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == k) return a[i + 1];
            return null;
        }
    }
}
