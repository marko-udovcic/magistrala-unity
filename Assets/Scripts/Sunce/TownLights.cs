// Night lights of the towns far away (Marko 28. 11., the "Noć" references: lights along the coast across the bay): one mesh of
// tiny camera-facing points at a share of all buildings (Grafika: svjetla grada → Resources/Vrijeme/svjetla-grada.bytes), drawn
// additively with LightPreset's lamp level (_WindowLights); the shader fades them in beyond ~0.7 km (near houses have their own
// lit windows) and keeps each about one pixel and a half wide. One draw call, no shadows; off by day.
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala
{
    public class TownLights : MonoBehaviour
    {
        MeshRenderer mr; Material mat;
        static readonly int WL = Shader.PropertyToID("_WindowLights");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Attach()
        {
            if (FindFirstObjectByType<TownLights>() || !Resources.Load<TextAsset>("Vrijeme/svjetla-grada")) return;
            var go = new GameObject("TownLights"); DontDestroyOnLoad(go); go.AddComponent<TownLights>();
        }

        void Start()
        {
            var ta = Resources.Load<TextAsset>("Vrijeme/svjetla-grada"); var sh = Shader.Find("Magistrala/TownLights");
            if (!ta || !sh) { enabled = false; return; }
            var b = ta.bytes; int n = System.BitConverter.ToInt32(b, 0);
            n = Mathf.Min(n, (b.Length - 4) / 12, 60000);
            var v = new Vector3[n * 4]; var uv = new Vector2[n * 4]; var idx = new int[n * 6]; var col = new Color32[n * 4];
            var rnd = new System.Random(5);
            for (int i = 0; i < n; i++)
            {
                var p = new Vector3(System.BitConverter.ToSingle(b, 4 + i * 12), System.BitConverter.ToSingle(b, 8 + i * 12), System.BitConverter.ToSingle(b, 12 + i * 12));
                // warm sodium / LED mix, brightness varies
                byte r = 255, g = (byte)rnd.Next(150, 215), bl = (byte)rnd.Next(60, 150), a = (byte)rnd.Next(90, 255);
                if (rnd.NextDouble() < .2) { g = 235; bl = 215; }
                for (int k = 0; k < 4; k++) { v[i * 4 + k] = p; col[i * 4 + k] = new Color32(r, g, bl, a); }
                uv[i * 4] = new Vector2(-1, -1); uv[i * 4 + 1] = new Vector2(1, -1); uv[i * 4 + 2] = new Vector2(1, 1); uv[i * 4 + 3] = new Vector2(-1, 1);
                idx[i * 6] = i * 4; idx[i * 6 + 1] = i * 4 + 2; idx[i * 6 + 2] = i * 4 + 1; idx[i * 6 + 3] = i * 4; idx[i * 6 + 4] = i * 4 + 3; idx[i * 6 + 5] = i * 4 + 2;
            }
            var m = new Mesh { name = "TownLights", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.uv = uv; m.colors32 = col; m.triangles = idx;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 40000);
            gameObject.AddComponent<MeshFilter>().sharedMesh = m;
            mr = gameObject.AddComponent<MeshRenderer>(); mat = new Material(sh) { name = "TownLights (runtime)" }; mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false; mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion; mr.enabled = false;
            Debug.Log($"[svjetla grada] {n} točaka");
        }

        void LateUpdate()
        {
            if (!mr) return;
            bool on = Shader.GetGlobalFloat(WL) > .05f;
            if (mr.enabled != on) mr.enabled = on;
        }
    }
}
