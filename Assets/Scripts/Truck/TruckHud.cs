// In-game HUD: one compact left panel (owner's mockup 2026-11-28, "HUD 3D"; before: the tall 119/120 column).
// Cash | cargo damage; the GpsMap picture (heading-up, buildings as pseudo-3D blocks, double yellow route) with the road's
// speed-limit sign; estimated arrival / duration / road distance; speed, dipped beams, diesel, indicator blinks.
// The job card and help keys stay at the right; the phone keeps the bottom right. Opening the phone
// hides that stack but keeps the panel. WorldMap and -nohud hide everything. Repaint only,
// useGUILayout off; CachedText and value-keyed caches rebuild strings only when inputs change.
using System.Collections.Generic;
using Magistrala;
using Magistrala.Game;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class TruckHud : MonoBehaviour
{
    public TruckController target;
    float smoothedFrameTime = 1f / 60f;
    // the panel in 1080 p pixels: top row, map, arrival row, vehicle row
    const float CW = 340, CH = 446, Pad = 14, PW = 485, HintsFor = 15, MapY = 64, MapH = 262, ArrY = 326, VehY = 384;
    readonly CachedText tSpeed = new CachedText(), tFuel = new CachedText(), tDmg = new CachedText(),
        tClock = new CachedText(), tCash = new CachedText(), tLimit = new CachedText(), tFps = new CachedText(),
        tEta = new CachedText(), tDuration = new CachedText(), tDist = new CachedText();
    readonly List<(string text, int kind)> card = new List<(string, int)>();
    float cardT = -1;
    static readonly string[] Days = { "Pon", "Uto", "Sri", "Čet", "Pet", "Sub", "Ned" };
    static readonly Color Off = new Color(1, 1, 1, .23f);
    const string Keys1 = "WASD vozi · Space ručna · C kabina · F dron · R vrati · miš kamera",
        Keys2 = "G zalazak · V kiša · B kamera · L svjetla · P autopilot · K kvaliteta · F1 pomoć · F2 konzola";
    TruckController lampsTruck;
    TruckLights lights;
    GpsMap gps;
    MagistralaGame mapGame;
    Rect column;

    void Awake()
    {
        useGUILayout = false;
        if (!target) target = MagistralaGame.DrivenTruck();
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (dt > 0) smoothedFrameTime = Mathf.Lerp(smoothedFrameTime, dt, 1f - Mathf.Exp(-dt * 3f));
        var driven = MagistralaGame.I ? MagistralaGame.I.Truck : target;
        if (driven) target = driven;
        if (!target) target = MagistralaGame.DrivenTruck();
        if (lampsTruck != target) { lampsTruck = target; lights = target ? target.GetComponent<TruckLights>() : null; }
        // TruckLights attaches at scene startup; also recover if its Start runs after this HUD.
        if (target && !lights) lights = target.GetComponent<TruckLights>();
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        if (GpuSwitches.NoHud || WorldMap.IsOpen)
        {
            HudStyle.PanelTop = HudStyle.StackTop = Screen.height;
            HudStyle.PanelRect = HudStyle.MapRect = Rect.zero;
            return;
        }
        HudStyle.Prewarm();
        var g = MagistralaGame.I;
        float K = HudStyle.K, M = HudStyle.Margin;
        column = new Rect(M, Screen.height - M - CH * K, CW * K, CH * K);
        HudStyle.PanelRect = column; HudStyle.PanelTop = column.y;
        HudStyle.MapRect = Rect.zero; HudStyle.StackTop = Screen.height;
        HudStyle.PanelBg(column, 14);
        DrawColumn(g, K);
        bool phone = g && g.Phone && g.Phone.Open;
        if (!phone) Extras(g, new Rect(Screen.width - M - PW * K, Screen.height - M, PW * K, 0));
        if (!phone && Magistrala.Audio.Radio.RadioPlayer.I) Magistrala.Audio.Radio.RadioPlayer.I.DrawHud();
    }

    Rect Row(float x, float y, float w, float h) => new Rect(column.x + x * HudStyle.K, column.y + y * HudStyle.K, w * HudStyle.K, h * HudStyle.K);
    void Text(float x, float y, float w, float h, string s, float size, Color c, bool bold = false, TextAnchor a = TextAnchor.MiddleLeft)
        => HudStyle.Label(Row(x, y, w, h), s, HudStyle.St(size, bold, c, a));
    void Icon(float x, float y, Texture t, Color c, float size = 23) => HudStyle.Glyph(Row(x, y, size, size), t, c);
    void Rule(float y) => HudStyle.Fill(Row(0, y, CW, 1), Divider);
    static readonly Color Divider = new Color(1, 1, 1, .26f);
    void VRule(float x, float y, float h) => HudStyle.Fill(Row(x, y, 1, h), Divider);
    static string DayTime(long min) => Days[(int)((min / 1440 % 7 + 7) % 7)] + " " + Magistrala.SunPath.HrShort(MagistralaGame.DateOf((int)(min / 1440))) + " " + MagistralaGame.Hm(min);

    void DrawColumn(MagistralaGame g, float K)
    {
        // ---- cash | cargo damage
        Icon(22, 21, HudStyle.Wallet, HudStyle.Muted, 22);
        Text(54, 12, 160, 40, g ? tCash.Get(Mathf.RoundToInt(g.Cash * 100), k => MagistralaGame.Eur(k / 100f)) : "– €", 24, Color.white, true);
        VRule(220, 15, 34);
        float damage = g ? g.CargoDamagePct : 0;
        Color dc = damage >= 35 ? HudStyle.Bad : damage >= 10 ? HudStyle.Accent : damage >= 1 ? Color.white : HudStyle.Muted;
        Icon(240, 20, HudStyle.Truck, dc, 24);
        Text(268, 12, 58, 40, tDmg.Get(Mathf.RoundToInt(damage), k => k + "%"), 24, dc, true, TextAnchor.MiddleRight);

        // ---- the map, the speed-limit sign on it, the handbrake / reverse tag
        var mr = Row(0, MapY, CW, MapH);
        if (g && g.World != null)
        {
            if (mapGame != g) { mapGame = g; gps = g.GetComponent<GpsMap>(); }
            HudStyle.MapRect = mr;
        }
        var pic = g && g.World != null && gps ? gps.Picture(Mathf.RoundToInt(mr.width), Mathf.RoundToInt(mr.height)) : null;
        if (pic) GUI.DrawTexture(mr, pic, ScaleMode.StretchToFill, false);
        else HudStyle.Fill(mr, new Color(.17f, .175f, .19f, 1));
        int limit = LocationLabel.SpeedLimit;
        if (limit > 0)
        {
            var sign = Row(14, MapY + 14, 48, 48);
            HudStyle.Fill(sign, Color.white, 24 * K);
            HudStyle.Ring(sign, new Color(.84f, .1f, .1f), 5 * K, 24 * K);
            HudStyle.Label(sign, tLimit.Get(limit, k => k.ToString()), HudStyle.St(limit >= 100 ? 17 : 20, true, HudStyle.Ink, TextAnchor.MiddleCenter));
        }
        string gear = !target ? null : target.parkLock || target.HandbrakeOn ? "RUČNA" : target.Gear < 0 ? "R" : null;
        if (gear != null)
        {
            var gs = HudStyle.St(13, true, HudStyle.Ink, TextAnchor.MiddleCenter);
            float gw = HudStyle.Width(gs, gear) / K + 16;
            var gr = Row(CW - 14 - gw, MapY + 14, gw, 24);
            HudStyle.Fill(gr, HudStyle.Accent, 6 * K);
            HudStyle.Label(gr, gear, gs);
        }

        // ---- arrival | duration | distance
        DrawArrival(g);
        Rule(VehY);

        // ---- speed, dipped beams, diesel, indicators
        float kmh = target ? target.SpeedKmh : 0;
        bool over = limit > 0 && kmh > limit + 3;
        Text(20, VehY + 8, 100, 46, tSpeed.Get(Mathf.RoundToInt(kmh), k => k + " km/h"), 22, over ? HudStyle.Accent : Color.white, true);
        Icon(120, VehY + 20, HudStyle.Headlight, lights && lights.IsOn ? HudStyle.Good : Off, 22);
        float fuel = g ? Mathf.Clamp(g.FuelPct, 0, 100) : -1;
        Color fc = fuel < 0 ? Off : fuel < 12 ? HudStyle.Bad : fuel < 20 ? HudStyle.Accent : Color.white;
        Icon(156, VehY + 19, HudStyle.Pump, fc, 24);
        Text(186, VehY + 8, 70, 46, fuel < 0 ? "–" : tFuel.Get(Mathf.CeilToInt(fuel), k => k + "%"), 22, fc, true);
        var signals = target ? target.Signals : null;
        Icon(266, VehY + 19, HudStyle.ArrowLeft, signals && signals.LeftLit ? HudStyle.Good : Off, 24);
        Icon(300, VehY + 19, HudStyle.ArrowRight, signals && signals.RightLit ? HudStyle.Good : Off, 24);
    }

    void DrawArrival(MagistralaGame g)
    {
        const float y = ArrY + 6, h = 46;
        bool route = g && g.Target != null;
        Icon(9, ArrY + 20, HudStyle.Flag, route ? Color.white : Off, 18);
        if (!route)
        {
            // no GPS target: the game clock instead of the arrival estimate
            Text(30, y, 140, h, "Bez rute", 17, HudStyle.Muted, true);
            Text(176, y, 150, h, g ? tClock.Get(Mathf.FloorToInt(g.ClockMin), k => DayTime(k)) : "–", 17, HudStyle.Muted, true, TextAnchor.MiddleRight);
            return;
        }
        // Stable planning estimate at 40 km/h, converted with the same clock rate as the simulation.
        // It remains useful while stopped; this is arrival at the GPS target, not the whole multi-stop tour.
        int minutes = Mathf.CeilToInt(Mathf.Max(0, g.RouteMetres) / (40f / 3.6f) * MagistralaGame.ClockRate);
        Text(27, y, 95, h, tEta.Get(Mathf.FloorToInt(g.ClockMin) + minutes, k => Days[(int)((k / 1440 % 7 + 7) % 7)] + " " + MagistralaGame.Hm(k)), 17, Color.white, true);
        VRule(124, ArrY + 14, 30);
        Text(124, y, 108, h, tDuration.Get(minutes, k => k >= 60 ? $"{k / 60} h {k % 60} min" : k + " min"), 17, Color.white, true, TextAnchor.MiddleCenter);
        VRule(232, ArrY + 14, 30);
        Text(232, y, 108, h, tDist.Get(Mathf.RoundToInt(g.RouteMetres / 10), k => HudStyle.Km(k * 10)), 17, Color.white, true, TextAnchor.MiddleCenter);
    }

    /// Right-side job/help stack; driving keys and F1 readout above the left column.
    void Extras(MagistralaGame g, Rect P)
    {
        float K = HudStyle.K, M = HudStyle.Margin, gap = 10 * K, y = P.y;
        if (g && !string.IsNullOrEmpty(g.HelpKeys))
        {
            var st = HudStyle.St(14, true, HudStyle.Highlight, TextAnchor.MiddleCenter);
            float w = Mathf.Min(Screen.width - 2 * M, HudStyle.Width(st, g.HelpKeys) + 28 * K), h = 30 * K;
            y -= gap + h;
            var r = new Rect(P.xMax - w, y, w, h);
            HudStyle.PanelBg(r, 15);
            HudStyle.Label(r, g.HelpKeys, st);
        }
        if (g && g.World != null)
        {
            if (Time.unscaledTime > cardT) { cardT = Time.unscaledTime + 0.25f; g.JobCard(card); }
            if (card.Count > 0)
            {
                float lh = 24 * K, w = P.width;
                for (int i = 0; i < card.Count; i++) w = Mathf.Max(w, HudStyle.Width(LineSt(card[i].kind), card[i].text) + 2 * Pad * K);
                w = Mathf.Min(w, Screen.width - 2 * M);
                float h = card.Count * lh + 22 * K;
                y -= gap + h;
                var r = new Rect(P.xMax - w, y, w, h);
                HudStyle.PanelBg(r, 14);
                float cy = r.y + 11 * K;
                for (int i = 0; i < card.Count; i++) { HudStyle.Label(new Rect(r.x + Pad * K, cy, w - 2 * Pad * K, lh), card[i].text, LineSt(card[i].kind)); cy += lh; }
            }
        }
        HudStyle.StackTop = y;
        // driving keys for the first seconds and with F1; the fps line with F1
        bool f1 = DebugOverlays.GraphOn;
        float t = Time.timeSinceLevelLoad, a = f1 ? 1 : Mathf.Clamp01((HintsFor - t) / 1.5f);
        if (a > 0)
        {
            var st = HudStyle.St(14, false, Color.white);
            float w = Mathf.Max(HudStyle.Width(st, Keys1), HudStyle.Width(st, Keys2)) + 2 * Pad * K, lh = 22 * K;
            int lines = f1 ? 3 : 2;
            float h = lines * lh + 18 * K;
            w = Mathf.Min(w, Screen.width - 2 * M);
            if (w > 200 * K)
            {
                float bottom = column.y - gap;
                var r = new Rect(M, bottom - h, w, h);
                HudStyle.PanelBg(r, 14, a);
                var old = GUI.color; GUI.color = new Color(1, 1, 1, a);
                float cy = r.y + 9 * K;
                if (f1)
                {
                    float ms = smoothedFrameTime * 1000f;
                    string fps = tFps.Get(Mathf.RoundToInt(ms * 10), k => $"FPS {1000f / Mathf.Max(k / 10f, 0.01f):0} ({k / 10f:0.0} ms) · kvaliteta {RenderQuality.Label}");
                    HudStyle.Label(new Rect(r.x + Pad * K, cy, w - 2 * Pad * K, lh), fps, HudStyle.St(14, true, HudStyle.Highlight)); cy += lh;
                }
                HudStyle.Label(new Rect(r.x + Pad * K, cy, w - 2 * Pad * K, lh), Keys1, st); cy += lh;
                HudStyle.Label(new Rect(r.x + Pad * K, cy, w - 2 * Pad * K, lh), Keys2, st);
                GUI.color = old;
            }
        }
    }

    static GUIStyle LineSt(int kind) => kind switch
    {
        0 => HudStyle.St(17, true, Color.white),
        2 => HudStyle.St(14, false, HudStyle.Muted),
        3 => HudStyle.St(14, true, HudStyle.Accent),
        _ => HudStyle.St(15, false, Color.white),
    };
}
