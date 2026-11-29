// Cab interior animation for the driven vans: the steering wheel turns with the front wheels and the
// instrument needles follow the truck:
//   steering     node "steering", spins about its local Z (along the column), ±540° at full lock
//   needle_*     nodes "needle_speed" / "needle_rpm" (+ "needle_fuel" / "needle_temp" on the four player vans' LOD0), local Z
//                (normal of the dial), modelled at the scale's first mark; the sweep clockwise from the driver is +sweep about
//                local Z in Unity's mirrored-X frame.
//   lamp_beam    the cluster's dipped-beam lamp (green), lit with the headlights; arrow_left / arrow_right belong to TurnSignals.
// The four player vans' clusters are drawn by Tools/vehicles/look/cab_kit.py + cab_textures.py; their printed scales are in
// Tools/vehicles/look/cab_layout.py and must match Configure below.
// Added by TruckController once the model is found; nodes it does not find are simply skipped.
using UnityEngine;

[DisallowMultipleComponent]
public sealed class CabinRig : MonoBehaviour
{
    public float speedMax = 120f, rpmMax = 3000f, sweepDeg = 240f;   // the Atego v3 dials (0…120 km/h, 0…30 ×100 r/min, 240°)
    /// the speedo's first printed mark (the needle's rest) and its own sweep
    public float speedMin = 0f, speedSweepDeg = 240f;
    /// the mini gauges (fuel, coolant): their sweep, clockwise from E / C
    public float miniSweepDeg = 90f;
    /// the backlight's colour at night (day: white); the Galeb's old cluster glows amber
    public Color nightBacklight = Color.white;
    /// road-wheel angle (rad) → steering-wheel angle (rad); ~0.6 rad full lock → ~9.4 rad (540°)
    public float steerRatio = 15f;

    TruckController tc;
    Transform steering, needleSpeed, needleRpm, needleFuel, needleTemp;
    Quaternion steering0, speed0, rpm0, fuel0, temp0;
    struct Backlight { public Material material; public Color color; }
    readonly System.Collections.Generic.List<Backlight> backlights = new System.Collections.Generic.List<Backlight>();
    Material beamLamp; bool beamOn; Magistrala.TruckLights lights;
    Magistrala.LightPreset preset;
    float lastLevel = -1, coolant = .2f, fuelShown = -1;
    static readonly int Emis = Shader.PropertyToID("emissiveFactor"), Emission = Shader.PropertyToID("_EmissionColor"),
        BaseTex = Shader.PropertyToID("baseColorTexture");

    /// the printed scales of the four player vans' clusters (cab_layout.py VANS)
    public void Configure(string model)
    {
        switch (model)
        {
            case "l4h1": Set(160, 260, 5000, 260, Color.white); break;
            case "galebl3h2": Set(160, 240, 5000, 240, new Color(1f, .72f, .42f)); break;
            case "sprinter": Set(180, 260, 5000, 260, Color.white); break;
            case "mali": Set(200, 250, 6000, 250, new Color(1f, .98f, .95f)); break;
        }
        void Set(float vmax, float vsweep, float rmax, float rsweep, Color night)
        {
            speedMin = 0; speedMax = vmax; speedSweepDeg = vsweep; rpmMax = rmax; sweepDeg = rsweep; nightBacklight = night;
        }
    }

    public void Bind(TruckController controller, Transform model)
    {
        tc = controller;
        foreach (var t in model.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "steering" && !steering) { steering = t; steering0 = t.localRotation; }
            else if (t.name == "needle_speed" && !needleSpeed) { needleSpeed = t; speed0 = t.localRotation; }
            else if (t.name == "needle_rpm" && !needleRpm) { needleRpm = t; rpm0 = t.localRotation; }
            else if (t.name == "needle_fuel" && !needleFuel) { needleFuel = t; fuel0 = t.localRotation; }
            else if (t.name == "needle_temp" && !needleTemp) { needleTemp = t; temp0 = t.localRotation; }
        }
    }

    void Start()
    {
        // Use the existing glTF emissive texture: only the markings glow, the cluster stays dark.
        // VehicleLook leaves these interior materials intact. Cache instances once, never query materials in LateUpdate.
        if (!tc || !PlayerTruck.Modern(tc.spec.model)) return;
        preset = FindFirstObjectByType<Magistrala.LightPreset>();
        lights = tc.GetComponent<Magistrala.TruckLights>();
        foreach (var r in tc.model.GetComponentsInChildren<Renderer>(true))
        {
            if (r.name == "lamp_beam") { beamLamp = r.material; beamLamp.EnableKeyword(beamLamp.HasProperty(Emis) ? "_EMISSIVE" : "_EMISSION"); beamLamp.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; Lamp(beamLamp, false); continue; }
            foreach (var m in r.materials)
            {
                if (!m) continue;
                string name = m.name.Replace(" (Instance)", "");
                if (name != "Gauges" && name != "Needle") continue;
                m.EnableKeyword(m.HasProperty(Emis) ? "_EMISSIVE" : "_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                // the needles keep their own colour (the glTF emissiveFactor, per van), the face is white x its texture
                backlights.Add(new Backlight { material = m, color = name == "Needle" && m.HasProperty(Emis) ? m.GetColor(Emis) : Color.white });
                // the dials are read at ~0.8 m at a slant: anisotropic filtering keeps the small numbers crisp
                if (name == "Gauges" && m.HasProperty(BaseTex) && m.GetTexture(BaseTex) is Texture2D tex) tex.anisoLevel = 8;
            }
        }
    }

    void Lamp(Material m, bool on)
    {
        m.SetColor(m.HasProperty(Emis) ? Emis : Emission, on ? new Color(.1f, 1f, .15f) * 2f : Color.black);
    }

    void LateUpdate()
    {
        if (!tc) return;
        float level = preset ? preset.LampLevel : 0;
        if (level != lastLevel)
        {
            lastLevel = level;
            foreach (var light in backlights)
            {
                // day: the markings at full white (a lit cluster reads as lit under the cowl), night: the van's backlight colour
                var c = light.color == Color.white ? Color.Lerp(Color.white, nightBacklight, level) : light.color;
                light.material.SetColor(light.material.HasProperty(Emis) ? Emis : Emission, c * Mathf.Lerp(1.1f, 2f, level));
            }
        }
        if (beamLamp)
        {
            if (!lights) lights = tc.GetComponent<Magistrala.TruckLights>(); // (attaches itself after the scene loads)
            bool on = lights && lights.IsOn;
            if (on != beamOn) { beamOn = on; Lamp(beamLamp, on); }
        }
        if (steering) steering.localRotation = steering0 * Quaternion.AngleAxis(Mathf.Clamp(tc.SteerAngle * steerRatio * Mathf.Rad2Deg, -560f, 560f), Vector3.forward);
        if (needleSpeed) needleSpeed.localRotation = speed0 * Quaternion.AngleAxis(speedSweepDeg * Mathf.Clamp((tc.SpeedKmh - speedMin) / (speedMax - speedMin), 0f, 1.01f), Vector3.forward);
        if (needleRpm) needleRpm.localRotation = rpm0 * Quaternion.AngleAxis(sweepDeg * Mathf.Clamp(tc.EngineRpm / rpmMax, 0f, 1.01f), Vector3.forward);
        if (needleTemp)
        {
            // coolant: warms up over ~3 min of running to the middle of the scale (90 °C), a little higher when working hard
            float load = Mathf.Clamp01(tc.EngineRpm / Mathf.Max(1f, rpmMax) - .5f);
            coolant = Mathf.MoveTowards(coolant, .5f + .06f * load, Time.deltaTime / 360f);
            needleTemp.localRotation = temp0 * Quaternion.AngleAxis(miniSweepDeg * coolant, Vector3.forward);
        }
        if (needleFuel)
        {
            var game = Magistrala.Game.MagistralaGame.I;
            float f = game ? Mathf.Clamp01(game.FuelPct / 100f) : .7f;
            fuelShown = fuelShown < 0 ? f : Mathf.MoveTowards(fuelShown, f, Time.deltaTime * .05f); // damped like a real sender
            needleFuel.localRotation = fuel0 * Quaternion.AngleAxis(miniSweepDeg * fuelShown, Vector3.forward);
        }
    }
}
