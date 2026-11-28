// kombi3 (29. 11.): the player van's own reflection probe – the paint / glass / chrome reflect the street around the van instead
// of the nearest world probe (baked far away, often only sky). One small realtime probe that follows the van, rendered rarely
// and one face per frame (time-sliced), so it never costs a whole extra frame.
//   OFF by default (kombi3 fps A/B on the M2 Air: −10…20 % while driving, within noise but not "small");
//   -vozprobe <s>   on, refreshed every <s> seconds while moving (e.g. -vozprobe 2)
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala
{
    public class VanProbe : MonoBehaviour
    {
        /// the van's own renderers move to this (unnamed, otherwise unused) layer so the probe does not capture the van from
        /// inside (a dark body around the capture point). Cameras keep seeing it: the main / mirror cameras' masks include it.
        public const int VanLayer = 9;

        ReflectionProbe probe; Vector3 lastPos; float nextT, period = 2f; int pending = -1; Transform fallback;
        static VanProbe one;

        /// every player van (VehicleLook.Apply runs for all four, parked ones too) moves to VanLayer; ONE probe exists and
        /// follows whichever van is being driven (MagistralaGame.DrivenTruck, also after switching vans)
        public static void Attach(Transform root)
        {
            var a = Arg("-vozprobe"); if (a == null || a == "0" || !root) return; // opt-in
            if (!one)
            {
                var go = new GameObject("van_probe");
                one = go.AddComponent<VanProbe>(); one.fallback = root;
                if (a != null && float.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p) && p > 0) one.period = p;
            }
            // body / cab renderers only (no colliders on them: physics layers stay as they were)
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (!r.GetComponent<Collider>() && r.gameObject.layer == root.gameObject.layer) r.gameObject.layer = VanLayer;
        }

        void Start()
        {
            probe = gameObject.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime; probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 64; probe.hdr = true; probe.shadowDistance = 0;
            probe.nearClipPlane = .5f; probe.farClipPlane = 150f;
            probe.cullingMask = ~((1 << VanLayer) | (1 << 2) | (1 << 5)); // not the van, the mirror screens or UI
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.importance = 100; probe.blendDistance = 0;
            // only the van sits inside: a box around it (the probe follows the van, box projection off → a plain infinite cube)
            probe.size = new Vector3(12, 6, 12); probe.center = Vector3.zero; probe.boxProjection = false; // (world axes: any heading)
            nextT = 0;
        }

        void LateUpdate()
        {
            if (!probe) return;
            var tr = Magistrala.Game.MagistralaGame.DrivenTruck(); var van = tr ? tr.transform : fallback; if (!van) return;
            transform.position = van.position + Vector3.up * 1.6f; // ~ belt line: the street level the sides see
            if (!QualitySettings.realtimeReflectionProbes) QualitySettings.realtimeReflectionProbes = true;
            if (pending >= 0 && !probe.IsFinishedRendering(pending)) return;
            float t = Time.unscaledTime; var pos = transform.position;
            // moving: every `period` s; standing: every 4 × period (sun / lights / traffic still change slowly)
            bool moved = (pos - lastPos).sqrMagnitude > 4f;
            if (t < nextT || (!moved && t < nextT + period * 3)) return;
            pending = probe.RenderProbe(); lastPos = pos; nextT = t + period;
        }

        static string Arg(string k)
        {
            var a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == k) return a[i + 1];
            return null;
        }
    }
}
