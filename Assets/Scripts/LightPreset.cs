using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Magistrala
{
    /// The light of the day (Marko 28. 11.: the light follows the game clock, no jumps). Lives on the Sun. The sun stands where
    /// the real sun stands over Kaštela at the game's clock and date (SunPath); the look is blended from keys by the sun's
    /// elevation, morning or evening:
    ///   jutro    low sun from the east, warm direct light, cool ambient, pale sky into peach (the sunset HDRI half blended in);
    ///   podne    the "sunčani dan" (the scene's day + the sunny look below) from ~25° up;
    ///   popodne  warmer, the sun sinking west;
    ///   zalazak  the G sunset look (real sunset HDRI, cool shadows / warm light) around the sun on the horizon (≈ 6 real minutes);
    ///   sumrak   blue hour; noć: moonlight from the south-south-west, navy sky with stars and the moon, the lamps on.
    /// Kozjak / the hills past Trogir: the terrain horizon (SunPath.Horizon) fades the direct light while the sky is still bright.
    /// One sky material (Resources/Vrijeme/DaySky.shader) blends both HDRIs, clouds, night and the overcast dome; reflection probes
    /// swap between pre-baked sets (podne = the scene's, zalazak = GraphicsPass.Sunset, jutro / noć = Grafika: doba dana – sonde).
    /// Tests: G = the sunset look held, Shift+G = night held (again: back to the clock), -golden 1 / -night 1; the clock: -sat HH:MM,
    /// -satbrzina N, -datum MM-DD (MagistralaGame.Day.cs); F9 / F10 in the player: the clock 30 min back / on.
    public class LightPreset : MonoBehaviour
    {
        public static LightPreset I { get; private set; }

        [Header("noć: the sky dark, a faint cool moonlight, the street lamps on")]
        public float nightSky = .12f, nightSun = .1f, nightAmb = .35f, nightExposure = 0f, nightReflect = .15f;
        public Color moon = new Color(.62f, .72f, 1f);
        /// the moon (fixed: over the sea to the south-south-west, so its glitter lies on the bay seen from the coast)
        [NonSerialized] public float moonElev = 30, moonAzim = 196;
        [Header("zalazak (GraphicsPass.Sunset)")]
        public Material sunsetSky;
        public ReflectionProbe[] probes;
        public Texture[] sunsetProbes;
        [Header("jutro / noć (Grafika: doba dana – sonde)")]
        public Texture[] morningProbes, nightProbes;
        public float sunElev = 4f, sunYaw = 76f;
        public Color sunsetSkyAmb = new Color(.42f, .45f, .62f), sunsetHorizon = new Color(.85f, .62f, .5f), sunsetFog = new Color(.78f, .6f, .55f);

        // ---- sunčani dan (runtime, over the scene; the noon reference). Not serialized: the numbers live here; tuning in a player
        // without a rebuild: -suncano-set "name=value;...", A/B: -suncano 0. (History: the scene's day read as a postcard; the sunny
        // day keeps the sun and the HDRI with a summer haze, a calmer grade, a touch less sun / more sky light. 23. 11.: fog 4e-4.)
        [NonSerialized] public bool sunnyLook = true;
        [NonSerialized] public float daySun = 2.6f, dayAmbMul = 1.1f, dayShadow = .75f, dayExposure = .06f, dayContrast = 8f, daySat = -4f, dayWb = 2f;
        [NonSerialized] public float dayFogDensity = .0004f, dayBloomThreshold = 1.3f;
        [NonSerialized] public Color dayFog = new Color(.70f, .78f, .89f);
        [NonSerialized] public float dayHaze = .8f, dayHazePow = 6f, dayHazeMul = 1.15f;
        [NonSerialized] public FogMode dayFogMode = FogMode.Exponential;
        /// low sun: the shadow bias grows (long shadows: acne / peter-panning); the light never lower than minLightElev
        [NonSerialized] public float minLightElev = 2.5f, lowBias = 1.6f, lowNormalBias = 1.0f;

        [Header("zalazak: ugađanje")]
        public float ambMul = 1.45f, exposureOff = -.1f, sunIntensity = 2.3f;
        public Color splitShadows = new Color(.45f, .47f, .57f), splitHighlights = new Color(.7f, .54f, .4f);

        /// one look: light, ambient, fog, grade, sky
        struct S
        {
            public FogMode fogMode; public float temp, intensity, fogD, exposure, contrast, sat, wb, bloomT, bloomI, vig, shadowStr;
            public Color fog, sky, eq, ground, filter, sun, splitS, splitH;
            public float setBlend, skyExp, skyNight, haze, hazeMul, night; public Color skyTint;
        }
        S day, scene; bool golden, night, ready, sceneReady; Light sun; float dayRefl = 1;
        Material skyMat, sceneSky; float dayRot0, setRot0, dayAz0, setAz0, dayExp0 = .9f, setExp0 = 1;
        ColorAdjustments ca; WhiteBalance wb; Bloom bloom; SplitToning split; Vignette vig; ShadowsMidtonesHighlights smh; Vector4 smhShadows;
        UniversalAdditionalLightData sunData; float bias0 = 1, nbias0 = .6f;
        Texture[] dayProbes; int probeSet = -1;

        // ---- the clock: MagistralaGame's; without a game (look tests, editor bakes) its own (-sat / -satbrzina, else 12:00)
        float ownClock = 12 * 60, ownRate = 1, tick, envT, hzT;
        /// current sun (degrees, apparent), the terrain horizon towards it and the direct light's visibility over it (0..1)
        public float SunElev { get; private set; } = 45;
        public float SunAzim { get; private set; } = 180;
        public float HorizonElev { get; private set; }
        public float SunVisible { get; private set; } = 1;
        public bool Morning { get; private set; }
        /// test looks held (G / Shift+G / -golden / -night): the clock does not drive the light
        public bool Held => golden || night;
        /// the share of the daylight keys (podne / popodne / jutro) in the look: 1 by day, 0 from sunset to dawn
        public float DayK { get; private set; } = 1;
        static readonly int WindowLightsId = Shader.PropertyToID("_WindowLights"), GlitterId = Shader.PropertyToID("_LowSunGlitter");
        static Color Grey(Color c) { float l = c.r * .3f + c.g * .59f + c.b * .11f; return new Color(l, l, l); }

        /// the street lamps' level (StreetLights, CabinRig, lit windows): 0 by day, ~.5 as the sun sets, 1 from civil dusk; G .55, Shift+G 1
        public float LampLevel => night ? 1 : golden ? .55f : Mathf.Clamp01((4 - SunElev) / 10f);
        /// night (traffic's far lights): Shift+G or the sun more than 6° under the horizon
        public bool Night => night || (!golden && SunElev < -6);
        /// dipped beams on (TruckLights, TrafficSystem): G / Shift+G or the sun under ~5°
        public bool Golden => golden || night || SunElev < 5;

        /// how much the look's grade differs from the scene's (x exposure, y contrast, z saturation, w white balance) by day; zero at
        /// sunset / night. WeatherSystem takes it off again so the rain looks as it did over the scene's day.
        public Vector4 GradeShift => !ready ? Vector4.zero
            : new Vector4(day.exposure - scene.exposure, day.contrast - scene.contrast, day.sat - scene.sat, day.wb - scene.wb) * (Held ? 0 : DayK);

        void Awake() { I = this; }
        void Start() => Init();

        // ------------------------------------------------------------------ init
        /// the scene's light / ambient / fog / sky (no volume: also for the editor's probe bakes)
        public void InitScene()
        {
            if (sceneReady) return; sceneReady = true;
            ParseArgs();
            sun = GetComponent<Light>(); dayRefl = RenderSettings.reflectionIntensity;
            if (probes != null) { dayProbes = new Texture[probes.Length]; for (int i = 0; i < probes.Length; i++) dayProbes[i] = probes[i] ? probes[i].customBakedTexture : null; }
            sceneSky = RenderSettings.skybox;
            scene = new S
            {
                fogMode = RenderSettings.fogMode, temp = sun.colorTemperature, intensity = sun.intensity, sun = sun.color, shadowStr = sun.shadowStrength,
                fogD = RenderSettings.fogDensity, fog = RenderSettings.fogColor,
                sky = RenderSettings.ambientSkyColor, eq = RenderSettings.ambientEquatorColor, ground = RenderSettings.ambientGroundColor,
                filter = Color.white, exposure = .22f, contrast = 6, sat = 14, wb = 7, bloomT = 1.45f, bloomI = .22f, vig = .12f, // (GraphicsPass.Sky; Init reads the volume)
                splitS = new Color(.5f, .5f, .5f), splitH = new Color(.5f, .5f, .5f),
                setBlend = 0, skyExp = 1, skyTint = Color.white, skyNight = 0, haze = 0, hazeMul = 1, night = 0,
            };
            // the day HDRI's sun azimuth = the scene sun's; the sunset HDRI's = the sunset light's (SunsetPass)
            dayAz0 = Azim(transform.rotation); setAz0 = (sunYaw + 180) % 360;
            if (sceneSky && sceneSky.HasProperty("_Rotation")) { dayRot0 = sceneSky.GetFloat("_Rotation"); if (sceneSky.HasProperty("_Exposure")) dayExp0 = sceneSky.GetFloat("_Exposure"); }
            if (sunsetSky) { setRot0 = sunsetSky.GetFloat("_Rotation"); setExp0 = sunsetSky.GetFloat("_Exposure"); }
            var sh = Shader.Find("Magistrala/DaySky");
            if (sh && sceneSky && sceneSky.HasProperty("_MainTex"))
            {
                skyMat = new Material(sh) { name = "DaySky (runtime)", hideFlags = HideFlags.DontSave };
                skyMat.SetTexture("_DayTex", sceneSky.GetTexture("_MainTex"));
                skyMat.SetTexture("_SetTex", sunsetSky ? sunsetSky.GetTexture("_MainTex") : sceneSky.GetTexture("_MainTex"));
                skyMat.SetFloat("_DayExp", dayExp0); skyMat.SetFloat("_SetExp", setExp0);
                skyMat.SetFloat("_HazePow", dayHazePow);
            }
            else Debug.LogWarning("[sunce] nema Magistrala/DaySky ili HDRI neba: nebo ostaje scenino");
            day = scene;
            if (sunnyLook)
            {
                day.intensity = daySun; day.shadowStr = dayShadow;
                day.sky = scene.sky * dayAmbMul; day.eq = scene.eq * dayAmbMul; day.ground = scene.ground * dayAmbMul;
                day.fogMode = dayFogMode; day.fogD = dayFogDensity; day.fog = dayFog;
                day.exposure = dayExposure; day.contrast = dayContrast; day.sat = daySat; day.wb = dayWb;
                day.bloomT = dayBloomThreshold; day.haze = dayHaze; day.hazeMul = dayHazeMul;
            }
        }

        public void Init()
        {
            if (ready) return;
            InitScene();
            ready = true;
            var vol = FindFirstObjectByType<Volume>();
            if (vol)
            {
                var prof = vol.profile; // runtime instance (never the asset)
                prof.TryGet(out ca); prof.TryGet(out wb); prof.TryGet(out bloom); prof.TryGet(out vig);
                if (prof.TryGet(out smh)) smhShadows = smh.shadows.value;
                if (!prof.TryGet(out split)) split = prof.Add<SplitToning>();
                split.active = true;
                // the scene's grade as the volume has it
                if (ca) { scene.exposure = ca.postExposure.value; scene.contrast = ca.contrast.value; scene.sat = ca.saturation.value; scene.filter = ca.colorFilter.value; }
                if (wb) scene.wb = wb.temperature.value;
                if (bloom) { scene.bloomT = bloom.threshold.value; scene.bloomI = bloom.intensity.value; }
                if (vig) scene.vig = vig.intensity.value;
                if (!sunnyLook) { day.exposure = scene.exposure; day.contrast = scene.contrast; day.sat = scene.sat; day.wb = scene.wb; day.bloomT = scene.bloomT; }
                day.filter = scene.filter; day.bloomI = scene.bloomI; day.vig = scene.vig;
            }
            sunData = GetComponent<UniversalAdditionalLightData>();
            bias0 = sun.shadowBias; nbias0 = sun.shadowNormalBias;
            var a = CliArgs.All;
            for (int i = 0; i < a.Length - 1; i++) { if (a[i] == "-golden" && a[i + 1] == "1") golden = true; if (a[i] == "-night" && a[i + 1] == "1") { night = true; golden = false; } }
            Debug.Log($"[sunce] dan: sunce {daySun}, ambijent ×{dayAmbMul}, magla {dayFogMode} {dayFogDensity}; nebo {(skyMat ? "DaySky" : "scenino")}, horizont {(SunPath.HasHorizon ? "da" : "ne")}, sonde jutro {morningProbes?.Length ?? 0} / noć {nightProbes?.Length ?? 0}");
            Refresh(true);
        }

        void ParseArgs()
        {
            var args = CliArgs.All;
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-suncano") sunnyLook = args[i + 1] != "0";
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-suncano-set")
                foreach (var kv in args[i + 1].Split(';'))
                {
                    var p = kv.Split('='); if (p.Length != 2) continue;
                    var f = GetType().GetField(p[0].Trim()); if (f == null) { Debug.LogWarning("[sunce] nema polja " + p[0]); continue; }
                    var ci = System.Globalization.CultureInfo.InvariantCulture;
                    if (f.FieldType == typeof(float)) f.SetValue(this, float.Parse(p[1], ci));
                    else if (f.FieldType == typeof(bool)) f.SetValue(this, p[1] == "1" || p[1] == "true");
                    else if (f.FieldType == typeof(FogMode)) f.SetValue(this, Enum.Parse(typeof(FogMode), p[1]));
                    else if (f.FieldType == typeof(Color)) { var c = Array.ConvertAll(p[1].Split(','), x => float.Parse(x, ci)); f.SetValue(this, new Color(c[0], c[1], c[2])); }
                    Debug.Log($"[sunce] {p[0]} = {p[1]}");
                }
            var ck = CliArgs.Arg("-sat") ?? CliArgs.Arg("-clock");
            if (ck != null && ck.Split(':') is var q && q.Length == 2 && int.TryParse(q[0], out int hh) && int.TryParse(q[1], out int mm)) ownClock = hh * 60 + mm;
            var cx = CliArgs.Arg("-satbrzina") ?? CliArgs.Arg("-clockx");
            if (cx != null && float.TryParse(cx, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)) ownRate = Mathf.Max(0, x);
        }

        static float Azim(Quaternion lightRot) { var d = -(lightRot * Vector3.forward); return (Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg + 360) % 360; }

        // ------------------------------------------------------------------ keys
        static S Lerp(S a, S b, float t)
        {
            t = Mathf.Clamp01(t);
            float F(float x, float y) => x + (y - x) * t;
            Color C(Color x, Color y) => Color.LerpUnclamped(x, y, t);
            return new S
            {
                fogMode = t < .5f ? a.fogMode : b.fogMode, temp = F(a.temp, b.temp), intensity = F(a.intensity, b.intensity), fogD = F(a.fogD, b.fogD),
                exposure = F(a.exposure, b.exposure), contrast = F(a.contrast, b.contrast), sat = F(a.sat, b.sat), wb = F(a.wb, b.wb),
                bloomT = F(a.bloomT, b.bloomT), bloomI = F(a.bloomI, b.bloomI), vig = F(a.vig, b.vig), shadowStr = F(a.shadowStr, b.shadowStr),
                fog = C(a.fog, b.fog), sky = C(a.sky, b.sky), eq = C(a.eq, b.eq), ground = C(a.ground, b.ground), filter = C(a.filter, b.filter),
                sun = C(a.sun, b.sun), splitS = C(a.splitS, b.splitS), splitH = C(a.splitH, b.splitH),
                setBlend = F(a.setBlend, b.setBlend), skyExp = F(a.skyExp, b.skyExp), skyNight = F(a.skyNight, b.skyNight), haze = F(a.haze, b.haze),
                hazeMul = F(a.hazeMul, b.hazeMul), night = F(a.night, b.night), skyTint = C(a.skyTint, b.skyTint),
            };
        }

        /// zalazak: today's G look (the reference)
        S Gold()
        {
            return new S
            {
                fogMode = FogMode.Exponential, temp = 4200, intensity = sunIntensity, sun = new Color(1f, .86f, .72f), shadowStr = .85f,
                fogD = .00011f, fog = sunsetFog,
                // (29. 11., Marko: the ground went purple at dusk – the HDRI's violet sky light tinted everything. Shade is neutral
                // blue-grey now; the warmth comes only from the low sun's own light)
                sky = Color.Lerp(Grey(sunsetSkyAmb), new Color(.30f, .33f, .40f), .5f) * ambMul, eq = Color.Lerp(Grey(sunsetHorizon) * .85f, new Color(.36f, .34f, .33f), .5f) * ambMul,
                ground = new Color(.15f, .14f, .13f) * ambMul,
                filter = Color.white, exposure = scene.exposure + exposureOff, contrast = scene.contrast + 10, sat = scene.sat + 2, wb = scene.wb + 3,
                bloomT = .95f, bloomI = .55f, vig = .22f,
                // cool violet shadows, warm amber highlights (the ETS2 / film sunset look) instead of one sepia tint
                splitS = Color.Lerp(splitShadows, new Color(.5f, .5f, .5f), .55f), splitH = Color.Lerp(splitHighlights, new Color(.5f, .5f, .5f), .35f),
                setBlend = sunsetSky ? 1 : 0, skyExp = 1, skyTint = Color.white, haze = .15f, hazeMul = 1, night = 0,
            };
        }

        /// popodne: the noon look warmer, the sun lower in the west
        S Afternoon()
        {
            var a = day;
            a.temp = 4900; a.intensity = daySun * .95f; a.sun = new Color(1f, .94f, .86f); a.wb = day.wb + 3; a.sat = day.sat + 2;
            a.fog = Color.Lerp(day.fog, new Color(.84f, .80f, .76f), .35f); a.haze = day.haze * .8f; a.setBlend = sunsetSky ? .12f : 0;
            a.splitS = new Color(.49f, .5f, .53f); a.splitH = new Color(.56f, .52f, .47f);
            return a;
        }

        /// jutro: a low warm sun on the façades and Kozjak, cool sky light in the shadows, pale blue sky into peach at the horizon,
        /// a silvery calm sea (references 137–139 "Jutro")
        S MorningS()
        {
            var m = day;
            m.temp = 4500; m.intensity = 2.1f; m.sun = new Color(1f, .87f, .76f); m.shadowStr = .78f;
            m.sky = new Color(.50f, .60f, .86f) * 1.05f; m.eq = new Color(.66f, .62f, .64f); m.ground = new Color(.25f, .22f, .21f);
            m.fogMode = FogMode.Exponential; m.fogD = .00026f; m.fog = new Color(.86f, .80f, .80f);
            m.exposure = day.exposure - .02f; m.contrast = day.contrast + 4; m.sat = day.sat - 1; m.wb = day.wb + 1;
            m.bloomT = 1.05f; m.bloomI = .4f; m.vig = .16f;
            m.splitS = new Color(.46f, .49f, .58f); m.splitH = new Color(.63f, .55f, .47f);
            m.setBlend = sunsetSky ? .5f : 0; m.skyExp = .95f; m.skyTint = new Color(.97f, .97f, 1.03f); m.haze = .55f; m.hazeMul = 1.05f;
            return m;
        }

        /// sumrak (blue hour): the sun under the horizon, the sky still lit, cool violet ambient
        S DuskS(bool morning)
        {
            var g = Gold();
            g.intensity = 0; g.temp = 9000; g.shadowStr = .4f;
            g.sky = new Color(.27f, .31f, .40f); g.eq = new Color(.25f, .26f, .28f); g.ground = new Color(.07f, .07f, .07f);
            g.fog = morning ? new Color(.36f, .38f, .44f) : new Color(.34f, .33f, .38f); g.fogD = .00014f;
            g.exposure = scene.exposure - .02f; g.contrast = scene.contrast + 10; g.sat = scene.sat; g.wb = scene.wb - 1;
            g.bloomT = .9f; g.bloomI = .7f; g.vig = .25f;
            g.splitS = new Color(.48f, .49f, .53f); g.splitH = new Color(.56f, .52f, .48f);
            g.skyExp = .32f; g.skyTint = morning ? new Color(.85f, .88f, 1.05f) : new Color(.95f, .85f, 1f); g.skyNight = .3f; g.haze = .25f; g.night = .4f;
            if (morning)
            {
                // dawn (29. 11., Marko: 06:20 read violet / purple): pale blue overhead fading to peach / pink at the horizon
                // (references 137–139 "Jutro"): mostly the clear day HDRI, a warm tint, a peach horizon haze; the sunset HDRI's
                // violet and the sunset clouds only as a hint (Apply: sunsetK × .3 in the morning)
                g.setBlend = sunsetSky ? .2f : 0; g.skyExp = .42f; g.skyTint = new Color(.82f, .97f, 1.15f); g.skyNight = .14f;
                g.fog = new Color(.50f, .43f, .42f); g.haze = .45f; g.hazeMul = 1.1f;
                g.sky = new Color(.30f, .32f, .38f); g.eq = new Color(.30f, .28f, .28f);
            }
            return g;
        }

        /// the moonlight: cool but pale (29. 11., Marko: moon 9000 K × (.62, .72, 1) turned the van / truck box roofs strongly blue)
        Color MoonLit => Color.Lerp(Grey(moon), moon, .35f);
        const float MoonTemp = 6800;

        S NightS()
        {
            var g = Gold();
            g.temp = MoonTemp; g.intensity = nightSun * 2.6f; g.sun = MoonLit; g.shadowStr = .55f;
            float nightAmb = this.nightAmb * 3.2f; // (29. 11.: the night read black; the references keep the buildings faintly visible)
            g.sky = new Color(.17f, .19f, .25f) * nightAmb; g.eq = new Color(.13f, .14f, .17f) * nightAmb;   // (was .16/.2/.32: navy on every lit top) g.ground = new Color(.05f, .05f, .06f) * nightAmb;
            g.fog = new Color(.03f, .035f, .05f); g.fogD = .00016f;
            g.exposure = scene.exposure + nightExposure + .55f; g.contrast = scene.contrast + 6; // (the clock's night read near-black on the M2 screen)
            g.sat = scene.sat - 6; g.wb = scene.wb; // (wb −4 turned the ~3000 K lamp pools white)
            g.bloomT = .9f; g.bloomI = .9f; g.vig = .28f;
            g.splitS = new Color(.45f, .47f, .54f); g.splitH = new Color(.62f, .55f, .45f);
            g.skyExp = nightSky; g.skyTint = new Color(.7f, .8f, 1.1f); g.skyNight = 1; g.haze = 0; g.night = 1;
            return g;
        }

        /// the look at a sun elevation, rising or setting; dayK = the share of the daylight keys; probe set 0 podne, 1 zalazak, 2 jutro, 3 noć
        S Look(float e, bool morning, out float dayK, out int set)
        {
            S s;
            if (morning)
            {
                if (e >= 25) { s = day; dayK = 1; }
                else if (e >= 8) { s = Lerp(MorningS(), day, (e - 8) / 17); dayK = 1; }
                else if (e >= 0) { s = MorningS(); dayK = 1; }
                else if (e >= -6) { float t = (e + 6) / 6; s = Lerp(DuskS(true), MorningS(), t); dayK = t; }
                else if (e >= -12) { s = Lerp(NightS(), DuskS(true), (e + 12) / 6); dayK = 0; }
                else { s = NightS(); dayK = 0; }
                set = e < -6 ? 3 : e < 12 ? 2 : 0;
            }
            else
            {
                if (e >= 25) { s = day; dayK = 1; }
                else if (e >= 12) { s = Lerp(Afternoon(), day, (e - 12) / 13); dayK = 1; }
                else if (e >= 3) { float t = (e - 3) / 9; s = Lerp(Gold(), Afternoon(), t); dayK = t; }
                else if (e >= -2) { s = Gold(); dayK = 0; }
                else if (e >= -8) { s = Lerp(DuskS(false), Gold(), (e + 8) / 6); dayK = 0; }
                else if (e >= -13) { s = Lerp(NightS(), DuskS(false), (e + 13) / 5); dayK = 0; }
                else { s = NightS(); dayK = 0; }
                set = e < -6 ? 3 : e < 12 ? 1 : 0;
            }
            return s;
        }

        // ------------------------------------------------------------------ the clock → the light
        float ClockMinute(out DateTime date)
        {
            var g = Game.MagistralaGame.I;
            if (g != null && g.S != null && Application.isPlaying) { date = g.Date; return ((g.ClockMin % 1440) + 1440) % 1440; }
            date = Game.MagistralaGame.DateOf(0);
            return ownClock;
        }

        /// recompute and apply the look for the current clock (force: also the probes and the environment)
        void Refresh(bool force)
        {
            if (!sceneReady) return;
            float minute = ClockMinute(out var date);
            SunPath.Sun(date, minute, out var e, out var az);
            SunElev = e; SunAzim = az; Morning = az < 180;
            Vector3 cam = Camera.main ? Camera.main.transform.position : transform.position;
            if (force || Time.unscaledTime > hzT) { hzT = Time.unscaledTime + 2; HorizonElev = SunPath.Horizon(cam.x, cam.z, az); }
            SunVisible = Mathf.SmoothStep(0, 1, Mathf.Clamp01((e - HorizonElev + .4f) / 1.6f));
            if (golden || night)
            {
                // held test looks: the old G (sunset over Trogir) / Shift+G (moon in the south-east)
                var s = night ? NightS() : Gold();
                Quaternion rot = night ? Quaternion.Euler(38, 150, 0) : Quaternion.Euler(sunElev, sunYaw, 0);
                SunElev = night ? -20 : 2; SunVisible = 1; DayK = 0;
                Apply(s, rot, night ? 3 : 1, true, force);
                return;
            }
            var look = Look(e, Morning, out var dk, out int set);
            DayK = dk;
            Quaternion r;
            if (e > -1.5f)
            {
                r = SunPath.LightRotation(Mathf.Max(e, minLightElev), az);
                look.intensity *= SunVisible * Mathf.SmoothStep(0, 1, Mathf.Clamp01((e + 1.5f) / 3f));
                look.shadowStr *= Mathf.Lerp(.35f, 1, SunVisible);
            }
            else { r = SunPath.LightRotation(moonElev, moonAzim); look.temp = MoonTemp; look.sun = MoonLit; look.intensity = nightSun * 2.6f * Mathf.Clamp01((look.night - .4f) / .6f); }
            Apply(look, r, set, false, force);
        }

        void Apply(S s, Quaternion rot, int set, bool held, bool force)
        {
            RenderSettings.reflectionIntensity = Mathf.Lerp(dayRefl, nightReflect * dayRefl, s.night);
            // the grade's shadow lift (+0.04) turns a night into a grey veil: blacks stay black at night
            if (smh) smh.shadows.value = Vector4.Lerp(smhShadows, new Vector4(smhShadows.x, smhShadows.y, smhShadows.z, -.02f), s.night);
            transform.rotation = rot; sun.colorTemperature = s.temp; sun.intensity = s.intensity; sun.color = s.sun; sun.shadowStrength = s.shadowStr;
            // long shadows at a low sun: more depth / normal bias (no acne stripes across the road)
            float lightElev = Mathf.Asin(Mathf.Clamp(-(rot * Vector3.forward).y, -1, 1)) * Mathf.Rad2Deg;
            float low = Mathf.Clamp01((15 - lightElev) / 12f);
            if (sunData) sunData.usePipelineSettings = low <= 0;
            if (low > 0) { sun.shadowBias = Mathf.Lerp(bias0, lowBias, low); sun.shadowNormalBias = Mathf.Lerp(nbias0, lowNormalBias, low); }
            RenderSettings.fogMode = s.fogMode; RenderSettings.fogDensity = s.fogD; RenderSettings.fogColor = s.fog;
            RenderSettings.ambientSkyColor = s.sky; RenderSettings.ambientEquatorColor = s.eq; RenderSettings.ambientGroundColor = s.ground;
            if (skyMat)
            {
                float az = Azim(rot);
                // each HDRI turned so its (clamped) sun sits at the light's azimuth: +1° of _Rotation moves its sun 1° anticlockwise
                skyMat.SetFloat("_DayRot", ((dayRot0 - (az - dayAz0)) % 360 + 360) % 360);
                skyMat.SetFloat("_SetRot", ((setRot0 - (az - setAz0)) % 360 + 360) % 360);
                skyMat.SetFloat("_SetBlend", s.setBlend); skyMat.SetFloat("_Exposure", s.skyExp); skyMat.SetColor("_Tint", s.skyTint);
                skyMat.SetFloat("_NightK", s.skyNight); skyMat.SetFloat("_Haze", s.haze); skyMat.SetFloat("_HazeMul", s.hazeMul);
                // the drawn sun: the true sun (under the horizon: none), its colour × the light it gives; the moon where the moonlight comes from
                Vector3 trueSun = held ? -(rot * Vector3.forward) : Quaternion.Euler(-SunElev, SunAzim, 0) * Vector3.forward;
                skyMat.SetVector("_SunDir", trueSun);
                float sunI = held ? s.intensity : (SunElev < -1 ? 0 : Mathf.Max(s.intensity, SunVisible > .5f ? 0 : sunIntensity * .5f));
                skyMat.SetColor("_SunColor", s.sun * Mathf.CorrelatedColorTemperatureToRGB(Mathf.Min(s.temp, 6500)) * sunI * .5f);
                skyMat.SetVector("_MoonDir", Quaternion.Euler(-moonElev, moonAzim, 0) * Vector3.forward);
                skyMat.SetColor("_CloudAmb", Color.Lerp(s.sky, s.eq, .35f) * .9f);
                if (RenderSettings.skybox != skyMat) RenderSettings.skybox = skyMat;
            }
            if (ca) { ca.colorFilter.value = s.filter; ca.postExposure.value = s.exposure; ca.contrast.value = s.contrast; ca.saturation.value = s.sat; }
            if (wb) wb.temperature.value = s.wb;
            if (bloom) { bloom.threshold.value = s.bloomT; bloom.intensity.value = s.bloomI; }
            if (vig) vig.intensity.value = s.vig;
            if (split) { split.shadows.Override(s.splitS); split.highlights.Override(s.splitH); split.balance.Override(-15f); }
            Shader.SetGlobalFloat(WindowLightsId, LampLevel);
            // sunset / moon: the broad glitter path on the sea (Sea.shader), the dramatic sunset clouds (DaySky)
            float sunsetK = held ? (golden ? 1 : 0) : (1 - DayK) * Mathf.Clamp01((SunElev + 9) / 5f) * Mathf.Clamp01((12 - SunElev) / 6f) * (Morning ? .3f : 1);
            Shader.SetGlobalFloat(GlitterId, Mathf.Max(sunsetK, s.night * .6f));
            if (skyMat) skyMat.SetFloat("_SunsetK", sunsetK);
            bool newSet = set != probeSet;
            probeSet = set; BaseExposure = s.exposure;
            if (probes != null)
                for (int i = 0; i < probes.Length; i++) { var t = BaseProbe(i); if (probes[i] && t && probes[i].customBakedTexture != t) probes[i].customBakedTexture = t; }
            if (Application.isPlaying && WeatherSystem.Instance) WeatherSystem.Instance.Rebase();
            // the default reflection / ambient from the sky (after the weather): on a new look, else every few seconds while it changes
            if (force || newSet || Time.unscaledTime > envT) { envT = Time.unscaledTime + 3; DynamicGI.UpdateEnvironment(); }
        }

        /// the probe the light shows now (WeatherSystem: rain swaps it for the overcast sky's and back)
        public int ProbeSet => probeSet;
        /// the post exposure the light wrote (without CameraFeel's eye adaptation)
        public float BaseExposure { get; private set; }
        public Texture BaseProbe(int i)
        {
            var tex = probeSet == 1 ? sunsetProbes
                : probeSet == 2 ? (morningProbes != null && morningProbes.Length > 0 ? morningProbes : sunsetProbes)
                : probeSet == 3 ? (nightProbes != null && nightProbes.Length > 0 ? nightProbes : sunsetProbes) : dayProbes;
            return tex != null && i < tex.Length ? tex[i] : null;
        }

        // ------------------------------------------------------------------ editor: probe bakes of the keys (GraphicsPass.DayProbes)
        /// the look of a key on the scene (no volume): "jutro" (sun 6° up on the 20 Sept morning), "noc" (23 h), "podne" (13 h);
        /// SceneRestore() puts the scene's light, sky and probes back
        public void BakeLook(string key)
        {
            InitScene();
            ownClock = key == "jutro" ? SunPath.Crossing(SunPath.Start, 6, true) : key == "noc" ? 23 * 60 : 13 * 60;
            if (key.Split(':') is var q && q.Length == 2 && int.TryParse(q[0], out int hh) && int.TryParse(q[1], out int mm)) ownClock = hh * 60 + mm; // (editor previews)
            Refresh(true);
        }
        public void SceneRestore(Quaternion rot)
        {
            if (!sceneReady) return;
            transform.rotation = rot;
            sun.colorTemperature = scene.temp; sun.intensity = scene.intensity; sun.color = scene.sun; sun.shadowStrength = scene.shadowStr;
            RenderSettings.fogMode = scene.fogMode; RenderSettings.fogDensity = scene.fogD; RenderSettings.fogColor = scene.fog;
            RenderSettings.ambientSkyColor = scene.sky; RenderSettings.ambientEquatorColor = scene.eq; RenderSettings.ambientGroundColor = scene.ground;
            RenderSettings.skybox = sceneSky; RenderSettings.reflectionIntensity = dayRefl;
            if (probes != null && dayProbes != null) for (int i = 0; i < probes.Length && i < dayProbes.Length; i++) if (probes[i]) probes[i].customBakedTexture = dayProbes[i];
            if (sunData) sunData.usePipelineSettings = true;
            DynamicGI.UpdateEnvironment();
            sceneReady = false; probeSet = -1;
            if (skyMat) DestroyImmediate(skyMat); skyMat = null;
        }

        public void SetGolden(bool on) { Init(); golden = on; night = false; Refresh(true); }
        /// night held (Shift+G, -night 1)
        public void SetNight(bool on) { Init(); night = on; golden = false; Refresh(true); }

        void Update()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.gKey.wasPressedThisFrame)
            {
                if (kb.shiftKey.isPressed) SetNight(!night);
                else SetGolden(!golden);
            }
            if (!ready) return;
            // test scrub (Marko): F9 / F10 = the clock 30 minutes back / on (the game's clock, or the light's own without a game)
            if (kb != null && (kb.f9Key.wasPressedThisFrame || kb.f10Key.wasPressedThisFrame))
            {
                float d = kb.f10Key.wasPressedThisFrame ? 30 : -30; var g = Game.MagistralaGame.I;
                if (g != null && g.S != null) g.S.clockMin = Mathf.Max(0, g.S.clockMin + d); else ownClock = (ownClock + d + 1440) % 1440;
                golden = night = false; Refresh(true);
                Debug.Log($"[sunce] F9/F10: {Game.MagistralaGame.Hm(g != null && g.S != null ? g.S.clockMin : ownClock)}, sunce {SunElev:F1}°");
            }
            if (Game.MagistralaGame.I == null) ownClock = (ownClock + Time.deltaTime * Game.MagistralaGame.ClockRate * ownRate) % 1440;
            // 4× a second: the sun moves 0.0125° (12× clock) – no visible steps, no shadow swimming
            tick -= Time.unscaledDeltaTime;
            if (tick <= 0) { tick = .25f; Refresh(false); }
        }
        void OnDisable() { golden = night = false; }
    }
}
