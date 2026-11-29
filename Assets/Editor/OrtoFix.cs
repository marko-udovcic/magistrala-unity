// Ortofix (29. 11.): the orthophoto / cadastre audit applied to the world. The data (Tools/orto/ortofix.py, run offline after
// Tools/orto/usporedba.py) is read by the normal generators, so a full rebuild needs no extra step:
//   zgrade-katastar.json  -> BuildingsFromTiles ("Zgrade: paket (hale, škole)") + KartaBaker ("Karta: ispeci")   (KatastarZgrade.cs)
//   tlo-orto.json         -> GroundCover ("Rekviziti: postavi"); Hard() keeps grass detail and trees off the yards
//   stabla-orto-golo.json -> VegetationClean ("Build trees" at its end, "Vegetacija: očisti")
// "Magistrala/Orto: primijeni popravke" re-runs only the menus these touch, in the full rebuild's order (partial rebuild), and
// logs each step's time.
using System.Diagnostics;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Magistrala.EditorTools
{
    public static class OrtoFix
    {
        static readonly string[] Steps =
        {
            "Magistrala/Zgrade: paket (hale, škole)",          // + the cadastre buildings, the moved footprints
            "Magistrala/Grafika: ortofoto tlo",                // its mask follows the building footprints
            "Magistrala/Grafika: detalji terena",              // no grass on the new yards (GroundCover.Hard)
            "Magistrala/Vegetacija: očisti",                   // trees off the new buildings / yards / photo-bare ground
            "Magistrala/Rekviziti: postavi",                   // GroundCover: the yards' asphalt / concrete; props around the new buildings
            "Magistrala/Karta: ispeci",                        // the map / minimap footprints
        };

        [MenuItem("Magistrala/Orto: primijeni popravke")]
        public static string Apply()
        {
            MainScene.Ensure();
            var log = new StringBuilder("[ortofix]");
            var all = Stopwatch.StartNew();
            foreach (var m in Steps)
            {
                var sw = Stopwatch.StartNew();
                bool ok = EditorApplication.ExecuteMenuItem(m);
                log.Append($"\n  {m}: {(ok ? "" : "NOT FOUND ")}{sw.Elapsed.TotalSeconds:0} s");
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            log.Append($"\n  total {all.Elapsed.TotalSeconds:0} s");
            UnityEngine.Debug.Log(log.ToString()); return log.ToString();
        }
    }
}
