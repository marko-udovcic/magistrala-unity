using UnityEngine;

namespace Magistrala.Game
{
    public partial class MagistralaGame
    {
        // Authored glTF: metres, ground origin, +Z forward (glTFast mirrors X).
        // East of the loading bay/van row, nose towards the south facade, ~2 m off it.
        // Warehouse door: (-2509.48, 211.31); bay: (-2509.52, 217.01).
        void SetupZdravko()
        {
            if (Arg("-zdravko") == "0") return;
            var stop = World.Stop(Warehouse);
            if (stop == null) return;
            const string dir = "Vehicles/ZdravkoSedan/zdravko-lod";
            var sources = new GameObject[3];
            for (int i = 0; i < sources.Length; i++)
            {
                sources[i] = Resources.Load<GameObject>(dir + i);
                if (!sources[i]) { Debug.LogWarning($"[zdravko] missing Resources/{dir}{i}.glb; not parked"); return; }
            }

            var p = new Vector3(-2500.2f, stop.bay.y, 216f); // 30.11.: on the concrete bay next to the third van (was -2496: half on the grass)
            p.y = GroundY(p); // same surface selection as vans; excludes canopy roofs
            var root = new GameObject("Parkiran_Zdravko");
            root.transform.SetParent(transform, false);
            root.transform.SetPositionAndRotation(p, Quaternion.Euler(0, 180, 0));
            var model = new GameObject("Model"); model.transform.SetParent(root.transform, false);
            var lods = new LOD[3];
            var heights = new[] { .22f, .07f, .012f }; // PlayerTruck.AddLods thresholds
            for (int i = 0; i < sources.Length; i++)
            {
                var instance = Instantiate(sources[i], model.transform, false);
                instance.name = "lod" + i;
                lods[i] = new LOD(heights[i], instance.GetComponentsInChildren<Renderer>(true));
            }
            var group = model.AddComponent<LODGroup>();
            group.SetLODs(lods); group.RecalculateBounds();
            VehicleLook.Apply(root.transform, "zdravko");

            // One static body box; wheels stay purely visual. No Rigidbody, vehicle controller
            // or TruckLights: all head/tail/position/DRL materials stay unlit, day and night.
            var body = root.AddComponent<BoxCollider>();
            body.center = new Vector3(0, .81f, 0); body.size = new Vector3(2.08f, 1.32f, 5.25f);
            Debug.Log(System.FormattableString.Invariant($"[zdravko] parked at x={p.x:F2} y={p.y:F2} z={p.z:F2}, heading=180 (warehouse, nose-in)"));
        }
    }
}
