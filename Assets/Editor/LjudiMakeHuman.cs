// Pješaci, proba: MakeHuman likovi (MPFB2 u Blenderu, Tools/makehuman/mh_build.py + likovi.json; asseti CC0 / CC-BY, CREDITS.md)
//   Assets/Models/Ljudi/MakeHuman/<lik>/<lik>.fbx + teksture + <lik>.json (koji materijal je koža / tkanina / kosa s alpha clipom)
//   -> Assets/Resources/Ljudi/<lik>.prefab, isti oblik kao Rocketbox prefabi (Animator s Ljudi.controller, Humanoid retarget
//   Rocketbox klipova, LODGroup), pa ih LjudiBuilder.Layout stavlja na rivu kao i ostale.
//   Kostur "game_engine" (pelvis, spine_01..03, thigh_l, ...) Unity Humanoid mapira sam.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.EditorTools
{
    public static class LjudiMakeHuman
    {
        public const string DIR = LjudiImport.ROOT + "MakeHuman/";
        public static float CULL = .012f;
        public const string FAB = LjudiImport.ROOT + "Tkanine/";
        public static float SKIN_BUMP = .8f, FAB_NRM = .7f;

        [System.Serializable] public class MhMat { public string kind, albedo, normal, key, material, fabric; public bool alpha, twoSided; public float[] color; public float smooth, fabricTile; }
        [System.Serializable] public class MhMeta { public string name, role; public int tris; public float height; public bool female; public MhMat[] materials; }

        public static string[] Names() => Directory.Exists(DIR) ? Directory.GetDirectories(DIR).Select(Path.GetFileName).Where(n => File.Exists(DIR + n + "/" + n + ".json")).OrderBy(n => n).ToArray() : new string[0];
        public static MhMeta Meta(string n) => JsonUtility.FromJson<MhMeta>(File.ReadAllText(DIR + n + "/" + n + ".json"));

        static Material Mat(string dir, MhMat d)
        {
            var path = dir + d.material + ".mat";
            var sh = Shader.Find(d.kind == "skin" ? "Magistrala/Koza" : "Universal Render Pipeline/Lit"); if (!sh) sh = Shader.Find("Universal Render Pipeline/Lit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            m.shader = sh;
            var col = string.IsNullOrEmpty(d.albedo) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(dir + d.albedo);
            var nrm = string.IsNullOrEmpty(d.normal) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(dir + d.normal);
            m.SetTexture("_BaseMap", col);
            var c = d.color != null && d.color.Length >= 3 ? new Color(d.color[0], d.color[1], d.color[2]) : Color.white;
            m.SetColor("_BaseColor", col ? Color.white : c);
            m.SetFloat("_Metallic", 0); m.SetFloat("_WorkflowMode", 1);
            // tkanina: CC0 Poly Haven detalj (tkanje / pletivo, Assets/Models/Ljudi/Tkanine) preko MakeHuman teksture, URP Lit detail
            // (_DETAIL_MULX2: albedo x2 sivo oko 0.5, detail normal); bez vlastite normal mape _NORMALMAP ipak treba za detail normal
            var fab = string.IsNullOrEmpty(d.fabric) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(FAB + d.fabric + "_normal.jpg");
            var fabA = fab ? AssetDatabase.LoadAssetAtPath<Texture2D>(FAB + d.fabric + "_det.jpg") : null;
            if (nrm) { m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", d.kind == "skin" ? SKIN_BUMP : 1); m.EnableKeyword("_NORMALMAP"); }
            else { m.SetTexture("_BumpMap", null); if (fab) m.EnableKeyword("_NORMALMAP"); else m.DisableKeyword("_NORMALMAP"); }
            if (fab && d.kind == "cloth")
            {
                float t = d.fabricTile > 0 ? d.fabricTile : 6;
                m.SetTexture("_DetailNormalMap", fab); m.SetFloat("_DetailNormalMapScale", FAB_NRM);
                m.SetTexture("_DetailAlbedoMap", fabA); m.SetFloat("_DetailAlbedoMapScale", 1);
                m.SetTextureScale("_DetailAlbedoMap", new Vector2(t, t)); m.SetTexture("_DetailMask", null);
                m.EnableKeyword("_DETAIL_MULX2"); m.DisableKeyword("_DETAIL_SCALED");
            }
            else { m.SetTexture("_DetailNormalMap", null); m.SetTexture("_DetailAlbedoMap", null); m.DisableKeyword("_DETAIL_MULX2"); m.DisableKeyword("_DETAIL_SCALED"); }
            m.SetFloat("_Smoothness", d.smooth); m.SetFloat("_SmoothnessTextureChannel", 0); m.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            if (d.alpha)
            {
                m.SetFloat("_AlphaClip", 1); m.SetFloat("_Cutoff", d.kind == "hair" ? .4f : .35f); m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = (int)RenderQueue.AlphaTest; m.SetOverrideTag("RenderType", "TransparentCutout");
            }
            else
            {
                m.SetFloat("_AlphaClip", 0); m.DisableKeyword("_ALPHATEST_ON"); m.renderQueue = -1; m.SetOverrideTag("RenderType", "Opaque");
            }
            m.SetFloat("_Cull", (float)(d.twoSided ? CullMode.Off : CullMode.Back));
            m.SetFloat("_Surface", 0); m.SetFloat("_EnvironmentReflections", 1); m.SetFloat("_SpecularHighlights", d.kind == "cloth" ? 0 : 1);
            if (d.kind == "cloth") m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); else m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.enableInstancing = false;
            EditorUtility.SetDirty(m);
            return m;
        }

        public static string Prefab(string n, AnimatorController ctrl, string resDir)
        {
            string dir = DIR + n + "/"; var meta = Meta(n);
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(dir + n + ".fbx"); if (!fbx) return n + ": nema FBX";
            var mats = meta.materials.ToDictionary(d => d.material, d => Mat(dir, d));
            var go = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            go.name = n;
            var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
            // the FBX's own materials carry the names the Blender script gave them: swap each for ours
            var sm = smr.sharedMaterials; string miss = "";
            for (int i = 0; i < sm.Length; i++)
            {
                var key = sm[i] ? sm[i].name : ""; if (mats.TryGetValue(key, out var mm)) sm[i] = mm; else miss += key + " ";
            }
            smr.sharedMaterials = sm;
            smr.updateWhenOffscreen = false; smr.skinnedMotionVectors = false; smr.quality = SkinQuality.Bone4;
            smr.shadowCastingMode = ShadowCastingMode.On; smr.receiveShadows = true;
            smr.lightProbeUsage = LightProbeUsage.Off; smr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;
            var an = go.GetComponent<Animator>(); if (!an) an = go.AddComponent<Animator>();
            an.runtimeAnimatorController = ctrl; an.applyRootMotion = false;
            an.cullingMode = AnimatorCullingMode.CullCompletely; an.updateMode = AnimatorUpdateMode.Normal;
            foreach (var lg in go.GetComponentsInChildren<LODGroup>()) Object.DestroyImmediate(lg); // ljudi2: Mesh LOD + LjudiProba distance cull
            var mesh = smr.sharedMesh; int tris = 0; for (int i = 0; i < mesh.subMeshCount; i++) tris += (int)mesh.GetIndexCount(i) / 3;
            bool human = an.avatar && an.avatar.isValid && an.avatar.isHuman;
            PrefabUtility.SaveAsPrefabAsset(go, resDir + n + ".prefab");
            Object.DestroyImmediate(go);
            return $"{n}: {tris} tris, {mesh.subMeshCount} sub, avatar {(human ? "Humanoid OK" : "NIJE humanoid")}, meshLods {mesh.lodCount}" + (miss.Length > 0 ? ", bez materijala: " + miss : "");
        }
    }
}
