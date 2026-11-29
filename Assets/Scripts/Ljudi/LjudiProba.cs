// Pješaci, proba (grana ljudi): 10–20 Rocketbox ljudi (MIT, CREDITS.md) na rivi u Kaštel Starom — stoje, razgovaraju,
// sjede na klupama i šeću rivom. Raspored (mjesta, avatar, stanje animatora, putanje šetnje) radi editor
// (Magistrala/Ljudi: izgradi -> LjudiBuilder) u Resources/Ljudi/riva-stari.json; ovdje se samo stvaraju pri učitavanju scene,
// pa scena ostaje netaknuta.
//   -ljudi 0   bez ljudi (A/B mjerenje); bez zastavice ili -ljudi 1 = s ljudima
//   -ljudilog  ispiše trokute / renderere ljudi u log
// Trošak: Animator s CullCompletely (izvan kadra se ne animira), LODGroup (Mesh LOD iz uvoza + gašenje iza ~80 m),
// sjene samo bliže od SHADOW_M.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.Ljudi
{
    [System.Serializable] public class LjudiData { public Osoba[] people; public Staza[] paths; public Sezona[] sezone; }
    /// ljudi2: the same places, dressed for the game date (rujan = warm end of September, listopad, zima = November–December)
    [System.Serializable] public class Sezona { public string ime; public Osoba[] people; }
    [System.Serializable] public class Osoba { public string avatar, state; public float x, y, z, yaw, pitch, footDrop, spine, knee, footFwd, footUp, speed = 1, phase, walk; public bool phone; public int path = -1; public float along, lane; public int dir = 1; }
    [System.Serializable] public class Staza { public float[] p; } // x, y, z, ...

    [DefaultExecutionOrder(5000)] // -ljudicam: after the camera rigs (100), before the trees / props (10000+) cull for the camera
    public class LjudiProba : MonoBehaviour
    {
        public const float SHADOW_M = 35f;
        static string Arg(string k) => Magistrala.CliArgs.Arg(k); // (editor play: also SessionState "Magistrala.args")

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            // skin (Magistrala/Koza): sun wrapping past the terminator, warmer, and a bit more ambient; -koza 0 = plain Lit lighting (A/B)
            bool koza = Arg("-koza") != "0";
            // (dorada 27.11.: manje narančasto i manje dodatnog ambijenta -- lica su na suncu bila narančasta / blijeda / ravna)
            Shader.SetGlobalFloat("_KozaWrap", koza ? .4f : 0); Shader.SetGlobalFloat("_KozaAmbient", koza ? .15f : 0);
            Shader.SetGlobalVector("_KozaTint", new Vector4(1f, .72f, .62f, 1));
            if (Arg("-ljudi") == "0") { Debug.Log("[ljudi] isključeno (-ljudi 0)"); return; }
            if (FindFirstObjectByType<LjudiProba>()) return;
            var ta = Resources.Load<TextAsset>("Ljudi/riva-stari"); if (!ta) return;
            var go = new GameObject("Ljudi (proba)"); DontDestroyOnLoad(go);
            go.AddComponent<LjudiProba>().data = JsonUtility.FromJson<LjudiData>(ta.text);
        }

        // ------------------------------------------------------------------ season by the game date (ljudi2)
        //   -ljudisezona rujan|listopad|zima  forces one (screenshots); otherwise MagistralaGame's date (-datum MM-DD works through it)
        LjudiData data; string season; float seasonTick;
        public static string SeasonOf(System.DateTime d) => d.Month >= 11 || d.Month <= 3 ? "zima" : d.Month == 10 ? "listopad" : "rujan";
        static string CurrentSeason()
        {
            if (Arg("-ljudisezona") is string f) return f;
            var g = Magistrala.Game.MagistralaGame.I;
            return SeasonOf(g ? g.Date : Magistrala.SunPath.Start);
        }
        Osoba[] PeopleFor(string sez)
        {
            if (data.sezone != null) foreach (var s in data.sezone) if (s.ime == sez && s.people != null) return s.people;
            return data.people;
        }
        void Clear()
        {
            foreach (var r in roots) if (r) Destroy(r.gameObject);
            roots.Clear(); rends.Clear(); sitters.Clear(); umbrellas.Clear();
        }

        readonly List<Renderer> rends = new List<Renderer>(); readonly List<Transform> roots = new List<Transform>();
        readonly List<GameObject> sitters = new List<GameObject>(), umbrellas = new List<GameObject>();
        void Spawn(LjudiData d, Osoba[] people)
        {
            var paths = new List<Vector3[]>();
            if (d.paths != null) foreach (var s in d.paths) { var v = new Vector3[s.p.Length / 3]; for (int i = 0; i < v.Length; i++) v[i] = new Vector3(s.p[i * 3], s.p[i * 3 + 1], s.p[i * 3 + 2]); paths.Add(v); }
            var cache = new Dictionary<string, GameObject>(); int tris = 0;
            foreach (var o in people)
            {
                if (!cache.TryGetValue(o.avatar, out var pf)) cache[o.avatar] = pf = Resources.Load<GameObject>("Ljudi/" + o.avatar);
                if (!pf) { Debug.LogWarning("[ljudi] nema prefaba " + o.avatar); continue; }
                var g = Instantiate(pf, new Vector3(o.x, o.y, o.z), Quaternion.Euler(o.pitch, o.yaw, 0), transform);
                var an = g.GetComponent<Animator>();
                an.Play(o.state, 0, o.phase); an.speed = o.speed;
                if (Mathf.Abs(o.footDrop) > .005f || Mathf.Abs(o.spine) > .1f || Mathf.Abs(o.footFwd) > .005f) g.AddComponent<LjudiSjedi>().Init(o.footDrop, o.spine, new Vector2(o.footFwd, o.footUp));
                if (o.avatar.StartsWith("MH_")) g.AddComponent<LjudiMH>().Init(o.state);
                if (o.phone) { Mobitel(an, o.avatar.StartsWith("MH_")); if (o.avatar.StartsWith("MH_")) g.AddComponent<LjudiMobitelIK>(); }
                g.name = o.avatar;
                foreach (var lg in g.GetComponentsInChildren<LODGroup>()) Destroy(lg); // ljudi2: Mesh LOD alone (LODGroup clashed with it); far culling below
                if (o.state.Contains("_sit_")) sitters.Add(g); else umbrellas.Add(Kisobran(g.transform, (o.avatar.GetHashCode() & 3)));
                if (o.path >= 0 && o.path < paths.Count)
                {
                    var w = g.AddComponent<LjudiSetac>(); w.walkState = o.state; w.Init(paths[o.path], o.along, o.lane, o.dir, o.walk * o.speed);
                }
                roots.Add(g.transform);
                foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(true)) if (mr.name != "platno" && mr.name != "drska") rends.Add(mr);
                foreach (var r in g.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    rends.Add(r); var m = r.sharedMesh; if (!m) continue;
                    for (int k = 0; k < m.subMeshCount; k++) tris += (int)m.GetIndexCount(k) / 3;
                }
            }
            Debug.Log($"[ljudi] {roots.Count} ljudi na rivi (Kaštel Stari), sezona {season}, {tris} trokuta u LOD0, {cache.Count} avatara: {string.Join(" ", cache.Keys)}");
        }

        // a phone in the right hand (a black box 7 x 15 x 0.8 cm with a dark screen) for the texting clip
        static Material phoneMat;
        static void Mobitel(Animator an, bool generic = false)
        {
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand); if (!hand) return;
            if (generic)
            {
                // any humanoid (MakeHuman): from the hand's own bones in the bind pose, the long side along the fingers, the screen
                // on the palm side (palm normal = fingers x thumb for a right hand)
                var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal); var th = an.GetBoneTransform(HumanBodyBones.RightThumbProximal);
                if (mid && th)
                {
                    var f = (mid.position - hand.position); float len = f.magnitude; f.Normalize();
                    var t = (th.position - hand.position).normalized; var n = Vector3.Cross(f, t).normalized;
                    if (!phoneMat) { phoneMat = new Material(Shader.Find("Universal Render Pipeline/Lit")); phoneMat.SetColor("_BaseColor", new Color(.02f, .02f, .025f)); phoneMat.SetFloat("_Smoothness", .8f); }
                    var q = GameObject.CreatePrimitive(PrimitiveType.Cube); q.name = "mobitel"; Destroy(q.GetComponent<Collider>());
                    q.GetComponent<MeshRenderer>().sharedMaterial = phoneMat; q.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                    q.transform.SetPositionAndRotation(hand.position + f * len * .9f + n * .022f, Quaternion.LookRotation(f, n));
                    q.transform.localScale = new Vector3(.07f, .008f, .15f);
                    q.transform.SetParent(hand, true);
                    return;
                }
            }
            if (!phoneMat) { phoneMat = new Material(Shader.Find("Universal Render Pipeline/Lit")); phoneMat.SetColor("_BaseColor", new Color(.02f, .02f, .025f)); phoneMat.SetFloat("_Smoothness", .8f); }
            var p = GameObject.CreatePrimitive(PrimitiveType.Cube); p.name = "mobitel"; Destroy(p.GetComponent<Collider>());
            p.GetComponent<MeshRenderer>().sharedMaterial = phoneMat; p.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            p.transform.SetParent(hand, false);
            p.transform.localPosition = PhonePos; p.transform.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.left); p.transform.localScale = new Vector3(.07f, .15f, .008f);
        }
        // Rocketbox hand bone: fingers along −x, the palm towards +y (measured on f_cell_phone_textmessage): the phone on the palm,
        // its long side along the fingers, the screen up
        public static Vector3 PhonePos = new Vector3(-.065f, .03f, 0);

        // -ljudicam <ime>:<udaljenost>:<visina>:<kut>[:<visina cilja>]  the camera follows one person (for portraits of walkers too):
        // <udaljenost> m in front of them, <kut>° round from their facing, eye at <visina> m, looking at <visina cilja> (default 1.2 m)
        string camName; float camDist = 3, camH = 1.6f, camAng, camAim = 1.2f; Transform camT;
        System.Collections.IEnumerator Start()
        {
            // the game sets its calendar (save / -datum) in its own Start: spawn a frame later, dressed for that date
            yield return null;
            season = CurrentSeason(); Spawn(data, PeopleFor(season));
            var a = Arg("-ljudicam"); if (a == null) yield break;
            var p = a.Split(':'); camName = p[0];
            float F(int i, float d) => p.Length > i && float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : d;
            camDist = F(1, 3); camH = F(2, 1.6f); camAng = F(3, 0); camAim = F(4, 1.2f);
            foreach (var r in roots) if (r && r.name == camName) { camT = r; break; }
            Debug.Log($"[ljudi] kamera prati {camName}: {(camT ? "nađen" : "NEMA")}");
        }

        // an umbrella (rain): a dark canopy over the head, held at the right shoulder (not bound to the hand: the walk swings it)
        static Material[] umbMat;
        // the canopy: an 8-panel dome (unit radius, unit height), both sides drawn (seen from below too)
        static Mesh dome;
        static Mesh Dome()
        {
            if (dome) return dome;
            const int N = 8, R = 4; var v = new List<Vector3>(); var t = new List<int>();
            for (int j = 0; j <= R; j++) for (int i = 0; i <= N; i++)
            {
                float a = i * Mathf.PI * 2 / N, e = j * Mathf.PI / 2 / R; // e: 0 at the rim, 90° at the top
                float rr = Mathf.Cos(e) * (j == 0 ? 1 : .97f + .03f * Mathf.Cos(a * 0)); v.Add(new Vector3(Mathf.Cos(a) * rr, Mathf.Sin(e) - (j == 0 ? .08f : 0), Mathf.Sin(a) * rr));
            }
            for (int j = 0; j < R; j++) for (int i = 0; i < N; i++)
            {
                int a = j * (N + 1) + i, b = a + 1, c = a + N + 1, d = c + 1;
                t.AddRange(new[] { a, c, b, b, c, d, a, b, c, b, d, c });
            }
            dome = new Mesh { name = "kisobran" }; dome.SetVertices(v); dome.SetTriangles(t, 0); dome.RecalculateNormals(); dome.RecalculateBounds();
            return dome;
        }
        static GameObject Kisobran(Transform root, int col)
        {
            if (umbMat == null)
            {
                var cols = new[] { new Color(.05f, .05f, .06f), new Color(.08f, .12f, .25f), new Color(.35f, .07f, .08f), new Color(.15f, .2f, .12f) };
                umbMat = new Material[cols.Length + 1];
                for (int i = 0; i < umbMat.Length; i++) { umbMat[i] = new Material(Shader.Find("Universal Render Pipeline/Lit")); umbMat[i].SetColor("_BaseColor", i < cols.Length ? cols[i] : new Color(.1f, .1f, .1f)); umbMat[i].SetFloat("_Smoothness", .5f); }
            }
            // sized to the person: the head's height in the bind pose (children, scaled variants)
            var an = root.GetComponent<Animator>(); var hd = an && an.isHuman ? an.GetBoneTransform(HumanBodyBones.Head) : null;
            float hy = hd ? hd.position.y - root.position.y : 1.6f * root.lossyScale.y;
            var u = new GameObject("kisobran"); u.transform.SetParent(root, false);
            u.transform.localScale = new Vector3(1 / root.localScale.x, 1 / root.localScale.y, 1 / root.localScale.z);
            u.transform.localPosition = new Vector3(.2f, 0, .12f) * hy / 1.6f; u.transform.localRotation = Quaternion.Euler(0, 0, 8);
            float r = Mathf.Clamp(hy * .55f, .45f, .55f);
            var c = new GameObject("platno", typeof(MeshFilter), typeof(MeshRenderer)); c.GetComponent<MeshFilter>().sharedMesh = Dome();
            c.transform.SetParent(u.transform, false); c.transform.localPosition = new Vector3(-.16f, hy + .12f, -.05f); c.transform.localScale = new Vector3(r, .3f, r);
            c.GetComponent<MeshRenderer>().sharedMaterial = umbMat[col % 4];
            var st = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Destroy(st.GetComponent<Collider>()); st.name = "drska";
            float y0 = hy * .62f, y1 = hy + .4f; // from the hand (~ chest height when held) up into the canopy
            st.transform.SetParent(u.transform, false); st.transform.localPosition = new Vector3(-.08f, (y0 + y1) / 2, -.025f); st.transform.localScale = new Vector3(.018f, (y1 - y0) / 2, .018f);
            st.transform.localRotation = Quaternion.Euler(0, 0, 0);
            u.SetActive(false); return u;
        }
        void LateUpdate()
        {
            if (!camT) return; var cam = Camera.main; if (!cam) return;
            var fwd = Quaternion.Euler(0, camAng, 0) * camT.forward; fwd.y = 0; fwd.Normalize();
            var at = camT.position + Vector3.up * camAim; var eye = camT.position + fwd * camDist + Vector3.up * camH;
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye));
        }

        // shadows only near the camera (a skinned shadow caster costs a skinning + a draw per cascade)
        public const float CULL_M = 110f; // ljudi2: beyond this the person is not drawn (replaces the LODGroup cull; Mesh LOD does the rest)
        float tick; bool rain;
        void Update()
        {
            if (data == null || season == null) return;
            if ((seasonTick -= Time.unscaledDeltaTime) <= 0)
            {
                seasonTick = 20; var sz = CurrentSeason();
                if (sz != season) { Debug.Log($"[ljudi] sezona {season} -> {sz}"); season = sz; Clear(); Spawn(data, PeopleFor(season)); }
            }
            if ((tick -= Time.unscaledDeltaTime) > 0) return; tick = .5f;
            bool r0 = Has("-ljudikisa") || Magistrala.WeatherSystem.Raining;
            if (r0 != rain) { rain = r0; foreach (var u in umbrellas) if (u) u.SetActive(rain); foreach (var s in sitters) if (s) s.SetActive(!rain); }
            var cam = Camera.main; if (!cam) return; var c = cam.transform.position;
            foreach (var r in rends)
            {
                if (!r) continue;
                float d2 = (r.transform.position - c).sqrMagnitude;
                bool vis = d2 < CULL_M * CULL_M; if (r.enabled != vis) r.enabled = vis;
                var m = d2 < SHADOW_M * SHADOW_M ? ShadowCastingMode.On : ShadowCastingMode.Off;
                if (r.shadowCastingMode != m) r.shadowCastingMode = m;
            }
        }
        static bool Has(string k) => Magistrala.CliArgs.Has(k);
    }

    /// sitting on a bench (LjudiSjedenje measured it): the bottom as far back as the calves allow, the upper body leaned back round
    /// the hips towards the backrest (a slouch: thighs stay on the seat), the head turned back by most of it (the gaze stays level), the feet put
    /// down on the ground by humanoid foot IK (their soles as in the clip)
    public class LjudiSjedi : MonoBehaviour
    {
        float drop, lean; Vector2 feet; Animator an; Transform spine, head; Transform[] thighs; Quaternion setHips;
        public void Init(float footDrop, float spineLeanDeg, Vector2 feetFwdUp)
        {
            drop = footDrop; lean = spineLeanDeg; feet = feetFwdUp; an = GetComponent<Animator>();
            // the slouch: the pelvis tilted back round the hip joints, the thighs put back where the clip had them
            spine = an.GetBoneTransform(HumanBodyBones.Hips); head = an.GetBoneTransform(HumanBodyBones.Head);
            var l = an.GetBoneTransform(HumanBodyBones.LeftUpperLeg); var r = an.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            if (l && r) thighs = new[] { l, r };
        }
        void OnAnimatorIK(int layer)
        {
            if (!an || (Mathf.Abs(drop) < .005f && Mathf.Abs(feet.x) < .005f)) return;
            // the knees opened (measured: the feet a fixed bit forward), then the soles down to the ground
            var off = transform.forward * feet.x + Vector3.up * feet.y;
            foreach (var goal in new[] { AvatarIKGoal.LeftFoot, AvatarIKGoal.RightFoot })
            {
                var p = an.GetIKPosition(goal) + off; var r = an.GetIKRotation(goal);
                p.y -= drop;
                an.SetIKPositionWeight(goal, 1); an.SetIKPosition(goal, p);
                an.SetIKRotationWeight(goal, 1); an.SetIKRotation(goal, r);
            }
        }
        void LateUpdate()
        {
            if (!spine || lean < .1f || spine.localRotation == setHips) return; // (culled Animator: last frame's slouch still there)
            var ax = transform.right;
            Vector3 p0 = default, p1 = default; Quaternion q0 = default, q1 = default;
            if (thighs != null) { p0 = thighs[0].position; q0 = thighs[0].rotation; p1 = thighs[1].position; q1 = thighs[1].rotation; }
            spine.rotation = Quaternion.AngleAxis(-lean, ax) * spine.rotation;
            if (thighs != null) { thighs[0].SetPositionAndRotation(p0, q0); thighs[1].SetPositionAndRotation(p1, q1); }
            if (head) head.rotation = Quaternion.AngleAxis(lean * .75f, ax) * head.rotation;
            setHips = spine.localRotation;
        }
    }

    /// MakeHuman (MPFB2 "game_engine" kostur) s Rocketbox klipovima: Unity Humanoid ga retargetira nagnutog unatrag, s rukama
    /// ~25° naprijed i vratom izbačenim naprijed (izmjereno u editoru prema Rocketbox avataru na idle / walk / mobitel klipovima;
    /// ne ovisi o mirovanju kostura, probano s A- i T-pozom). Ispravak poslije animacije, oko osi lijevo-desno lika: trup 7°
    /// naprijed (Spine), vrat 15° natrag, nadlaktice 18° natrag -> smjerovi ruku / trupa / vrata unutar ~4° od Rocketboxa.
    public class LjudiMH : MonoBehaviour
    {
        public static float TORSO = 7f, ARMS = 18f, NECK = -15f;
        // držanje (dorada 27.11.): "m_walk_stroll_01" je i na Rocketboxu pogrbljen hod (prsa ~20° naprijed, glava ~24° dolje, izmjereno u
        // editoru); dijete (jedini MakeHuman koji ga koristi) je zato hodalo pogrbljeno i gledalo u pod. Za taj klip dodatno UPRIGHT° natrag
        // u kralježnici i 0.6 toga u vratu -> prsa ~6°, glava ~2° (kao f_walk_stroll_01: prsa ~0°, glava ~-2°).
        public static float UPRIGHT = 10f;
        float up;
        public void Init(string state) { up = state == "m_walk_stroll_01" ? UPRIGHT : 0; }
        Transform spine, armL, armR, neck;
        void Start()
        {
            var an = GetComponent<Animator>();
            spine = an.GetBoneTransform(HumanBodyBones.Spine);
            armL = an.GetBoneTransform(HumanBodyBones.LeftUpperArm); armR = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            neck = an.GetBoneTransform(HumanBodyBones.Neck);
        }
        Quaternion setS, setL, setR;
        void LateUpdate()
        {
            if (!spine || !armL || !armR) return;
            // an Animator culled this frame (CullCompletely) did not write the pose: the bones still hold last frame's fix
            if (spine.localRotation == setS && armL.localRotation == setL) return; // (not armR: LjudiMobitelIK moves it after)
            var ax = transform.right;
            spine.rotation = Quaternion.AngleAxis(TORSO - up, ax) * spine.rotation;
            if (neck) neck.rotation = Quaternion.AngleAxis(NECK - up * .6f, ax) * neck.rotation;
            armL.rotation = Quaternion.AngleAxis(ARMS, ax) * armL.rotation;
            armR.rotation = Quaternion.AngleAxis(ARMS, ax) * armR.rotation;
            setS = spine.localRotation; setL = armL.localRotation; setR = armR.localRotation;
        }
    }

    /// MakeHuman s mobitelom (dorada 27.11.): retargetirani "textmessage" klip diže šaku do lica (mobitel bočno, skriven iza prstiju).
    /// Poslije LjudiMH: desna ruka analitičkim IK-om (dvije kosti, lakat dolje-van) do točke ispred prsa, dlan (= ekran) okrenut
    /// prema očima, prsti naprijed -> mobitel se vidi sprijeda i sa strane kao kod Rocketbox likova.
    [DefaultExecutionOrder(60)]
    public class LjudiMobitelIK : MonoBehaviour
    {
        public static Vector3 HOLD = new Vector3(.07f, -.06f, .27f); // od prsa (Chest): desno, gore, naprijed (m)
        Transform up, lo, hand, chest, head, mid, thumb; Vector3 fL, nL; bool ok;
        void Start()
        {
            var an = GetComponent<Animator>();
            up = an.GetBoneTransform(HumanBodyBones.RightUpperArm); lo = an.GetBoneTransform(HumanBodyBones.RightLowerArm); hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            chest = an.GetBoneTransform(HumanBodyBones.UpperChest); if (!chest) chest = an.GetBoneTransform(HumanBodyBones.Chest);
            head = an.GetBoneTransform(HumanBodyBones.Head);
            mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal); thumb = an.GetBoneTransform(HumanBodyBones.RightThumbProximal);
            var ph = hand ? hand.Find("mobitel") : null;
            if (!up || !lo || !hand || !chest || !head || !ph) return;
            // the phone's frame in hand space (z along the fingers, y = screen side), set by LjudiProba.Mobitel
            fL = Quaternion.Inverse(hand.rotation) * ph.forward; nL = Quaternion.Inverse(hand.rotation) * ph.up; ok = true;
        }
        Quaternion lastLo;
        void LateUpdate()
        {
            if (!ok || lo.localRotation == lastLo) return; // culled Animator: last frame's pose (already solved) is still there
            var r = transform.right; var u = transform.up; var f = transform.forward;
            var T = chest.position + r * HOLD.x + u * HOLD.y + f * HOLD.z;
            Vector3 A = up.position, B = lo.position, C = hand.position;
            float la = (B - A).magnitude, lb = (C - B).magnitude, lt = Mathf.Clamp((T - A).magnitude, Mathf.Abs(la - lb) + .01f, la + lb - .005f);
            var dir = (T - A).normalized;
            float along = (la * la - lb * lb + lt * lt) / (2 * lt), h = Mathf.Sqrt(Mathf.Max(0, la * la - along * along));
            var pole = -u * .8f + r * .35f - f * .2f; var bend = Vector3.ProjectOnPlane(pole, dir).normalized;
            var E = A + dir * along + bend * h;
            up.rotation = Quaternion.FromToRotation(B - A, E - A) * up.rotation;
            lo.rotation = Quaternion.FromToRotation(hand.position - lo.position, A + dir * lt - lo.position) * lo.rotation;
            // the screen towards the eyes, the phone's long side forward (and a little across the body)
            var eye = head.position + u * .07f + f * .08f;
            var nW = (eye - hand.position).normalized;
            var fW = Vector3.ProjectOnPlane(f - r * .35f, nW).normalized;
            hand.rotation = Quaternion.LookRotation(fW, nW) * Quaternion.Inverse(Quaternion.LookRotation(fL, nL));
            lastLo = lo.localRotation;
        }
    }

    /// walks a riva path back and forth (in-place "xy" walk clip whose root motion stays off: moved here at the clip's speed)
    public class LjudiSetac : MonoBehaviour
    {
        Vector3[] p; float[] cum; float s, lane, cur, speed; int dir;
        public void Init(Vector3[] path, float along, float laneOff, int direction, float metersPerSecond)
        {
            p = path; lane = laneOff; dir = direction >= 0 ? 1 : -1; cur = lane * dir;
            cum = new float[p.Length]; for (int i = 1; i < p.Length; i++) cum[i] = cum[i - 1] + Vector3.Distance(p[i - 1], p[i]);
            s = Mathf.Clamp01(along) * cum[cum.Length - 1];
            speed = metersPerSecond > .3f ? metersPerSecond : 1.1f;
            var an = GetComponent<Animator>(); if (an) an.applyRootMotion = false;
            Place(0);
        }
        // ljudi2: at the end of the path the walker stops (idle), turns on the spot, then walks back (before: turned while walking)
        public string walkState; float pause; Animator anim; bool turning;
        public static float PAUSE_MIN = 1.2f, PAUSE_MAX = 3.5f, TURN_DEG_S = 110f;
        void Update()
        {
            if (p == null || p.Length < 2) return;
            float dt = Time.deltaTime; float L = cum[cum.Length - 1];
            if (turning)
            {
                pause -= dt;
                var target = Heading(); transform.rotation = Quaternion.RotateTowards(transform.rotation, target, TURN_DEG_S * dt);
                if (pause <= 0 && Quaternion.Angle(transform.rotation, target) < 2f)
                { turning = false; if (anim && walkState != null) anim.CrossFadeInFixedTime(walkState, .35f); }
                return;
            }
            s += dir * speed * dt;
            if (s > L - .5f || s < .5f)
            {
                s = Mathf.Clamp(s, .5f, L - .5f); dir = -dir; turning = true; pause = Random.Range(PAUSE_MIN, PAUSE_MAX);
                if (!anim) anim = GetComponent<Animator>();
                if (anim && walkState != null) anim.CrossFadeInFixedTime(walkState.Substring(0, 2) + "idle_neutral_01", .3f); // (m_ / f_ walk_* -> idle)
                return;
            }
            Place(dt);
        }
        Quaternion Heading()
        {
            int i = 1; while (i < cum.Length - 1 && cum[i] < s) i++;
            var f = p[i] - p[i - 1]; f.y = 0; if (f.sqrMagnitude < 1e-6f) return transform.rotation;
            return Quaternion.LookRotation(f.normalized * dir);
        }
        void Place(float dt)
        {
            int i = 1; while (i < cum.Length - 1 && cum[i] < s) i++;
            float t = Mathf.InverseLerp(cum[i - 1], cum[i], s);
            var a = p[i - 1]; var b = p[i]; var pos = Vector3.Lerp(a, b, t);
            var fwd = (b - a); fwd.y = 0; if (fwd.sqrMagnitude < 1e-6f) return; fwd.Normalize();
            var right = new Vector3(fwd.z, 0, -fwd.x);
            cur = Mathf.MoveTowards(cur, lane * dir, .7f * dt); // keep to the right of the walking direction (eased across at a turn)
            pos += right * cur;
            var look = Quaternion.LookRotation(fwd * dir);
            transform.position = pos;
            transform.rotation = dt <= 0 ? look : Quaternion.RotateTowards(transform.rotation, look, 120f * dt);
        }
    }
}
