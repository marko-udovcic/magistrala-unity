// Pješaci (proba, grana ljudi): uvoz Microsoft Rocketbox avatara i animacija (MIT, CREDITS.md) iz Assets/Models/Ljudi/.
//   avatari  <ime>/<ime>.fbx: Humanoid (vlastiti Avatar), bez animacija i bez materijala iz FBX-a (LjudiBuilder radi URP Lit);
//            FBX nosi 4 razine mreže (hipoly / midpoly / lowpoly / ultralowpoly) -> LODGroup u LjudiBuilderu
//   animacije _AnimSrc/*.max.fbx: Humanoid, petlja; "static" klipovi su bez pomaka korijena, hodanje je iz "xy" seta
//            (pomak ostaje u korijenu -> AnimationClip.averageSpeed = brzina hoda, skripta ga vuče tom brzinom)
//   teksture 1024 (glava, tijelo), opacity (kosa, trepavice) 512; *_normal = normal map
//   MakeHuman/<lik>/ (MPFB2, Tools/makehuman/mh_build.py): isti Humanoid uvoz; koža 2048, ostalo 1024, png = alpha clip kartice
using UnityEditor;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public class LjudiImport : AssetPostprocessor
    {
        public const string ROOT = "Assets/Models/Ljudi/";
        static bool Ours(string p) => p.StartsWith(ROOT);
        static bool IsAnim(string p) => p.Contains("/_AnimSrc/");
        // Renderpeople (ljudi2): Renderpeople/<lik>/rp_<lik>.fbx (Humanoid, 88 kostiju), rp_<lik>_dodaci.fbx (naočale, kape, šešir:
        // statične mreže, LjudiBuilder ih veže na kost glave), teksture 2048: rp_<lik>_<x>_color.jpg (varijante), _normal.jpg, _ms.png
        // (A = glatkoća iz Renderpeople gm.R); licenca: 3D podaci samo upakirani u build (nikad StreamingAssets)
        static bool IsRP(string p) => p.Contains("/Renderpeople/");

        void OnPreprocessModel()
        {
            if (!Ours(assetPath)) return;
            var mi = (ModelImporter)assetImporter;
            if (assetPath.EndsWith("_dodaci.fbx"))
            {
                mi.animationType = ModelImporterAnimationType.None; mi.importAnimation = false; mi.generateMeshLods = false;
                mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription; mi.isReadable = false;
                mi.importCameras = false; mi.importLights = false; return;
            }
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.importBlendShapes = false; mi.importCameras = false; mi.importLights = false; mi.importVisibility = false;
            mi.isReadable = false; mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.importAnimation = IsAnim(assetPath);
            // MakeHuman: the FBX's material names say which submesh is which (LjudiMakeHuman swaps them for ours)
            mi.materialImportMode = assetPath.Contains("/MakeHuman/") ? ModelImporterMaterialImportMode.ImportViaMaterialDescription : ModelImporterMaterialImportMode.None;
            mi.optimizeGameObjects = false;
            mi.generateMeshLods = !IsAnim(assetPath); // Mesh LOD (Unity 6.2+): lower-poly levels picked by screen size
        }

        void OnPreprocessAnimation()
        {
            if (!Ours(assetPath) || !IsAnim(assetPath)) return;
            var mi = (ModelImporter)assetImporter;
            var clips = mi.defaultClipAnimations; bool walk = assetPath.Contains("_walk_");
            foreach (var c in clips)
            {
                c.loopTime = true; c.loopPose = !walk;
                c.lockRootRotation = true; c.keepOriginalOrientation = true;
                c.lockRootHeightY = true; c.keepOriginalPositionY = true;
                c.lockRootPositionXZ = !walk; c.keepOriginalPositionXZ = true;
            }
            mi.clipAnimations = clips;
        }

        void OnPreprocessTexture()
        {
            if (!Ours(assetPath)) return;
            var ti = (TextureImporter)assetImporter;
            bool nrm = assetPath.Contains("_normal"), op = assetPath.Contains("_opacity");
            bool mh = assetPath.Contains("/MakeHuman/"); // MakeHuman (MPFB2, Tools/makehuman): skin 2048 (the face is on it), alpha = hair / brows / lashes cards
            if (mh) op = assetPath.EndsWith(".png") && !nrm;
            if (IsRP(assetPath))
            {
                bool ms = assetPath.EndsWith("_ms.png");
                ti.textureType = nrm ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = !nrm && !ms; ti.maxTextureSize = 2048; ti.mipmapEnabled = true; ti.anisoLevel = 2; ti.alphaIsTransparency = false;
                ti.alphaSource = ms ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                ti.textureCompression = TextureImporterCompression.Compressed; return;
            }
            ti.textureType = nrm ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.maxTextureSize = mh ? (assetPath.EndsWith("_skin.jpg") ? 2048 : 1024) : op ? 512 : 1024; ti.mipmapEnabled = true; ti.anisoLevel = 2;
            ti.alphaIsTransparency = op; ti.sRGBTexture = !nrm;
            if (mh && op) ti.mipMapsPreserveCoverage = true; // alpha-clipped cards keep their coverage in the distance (no thinning hair)
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.textureCompression = TextureImporterCompression.Compressed;
        }
    }
}
