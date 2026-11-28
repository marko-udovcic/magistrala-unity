// The minimap's buildings (GpsMap.cs, the HUD's pseudo-3D blocks), written by the editor menu Magistrala/Karta: ispeci
// (Assets/Editor/KartaBaker.cs, the same footprints as the full-screen map's KartaData.buildings) or alone by
// Magistrala/Karta: zgrade za minimapu. A separate small asset so the HUD does not load the full map's ground textures.
// Frame: Unity x / z. Building i: footprint pts[start[i] .. start[i + 1]) counter-clockwise, its roof triangles
// tris[triStart[i] .. triStart[i + 1]) (indices into pts), eave height h[i] in metres, centre c[i]; a coarse grid
// (cell metres, cells × cells from origin) lists the buildings per cell for the minimap's cache around the truck.
using UnityEngine;

namespace Magistrala.Game
{
    public class MiniZgrade : ScriptableObject
    {
        public const string ResourcePath = "MiniZgrade";
        public Vector2[] pts = new Vector2[0];
        public int[] start = new int[0], tris = new int[0], triStart = new int[0];
        public float[] h = new float[0];
        public Vector2[] c = new Vector2[0];
        public Vector2 origin; public float cell = 128; public int gw, gh;
        /// per grid cell (j * gw + i) the range [cellStart[k], cellStart[k + 1]) of cellItems (building indices)
        public int[] cellStart = new int[0], cellItems = new int[0];
        public int Count => h.Length;
        public string source;
    }
}
