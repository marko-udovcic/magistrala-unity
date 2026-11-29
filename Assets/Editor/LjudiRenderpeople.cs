// Pješaci (ljudi2): Renderpeople likovi (besplatni paket: Eric, Claudia, Carla, Sophia, Manuel, Nathan; licenca u CREDITS.md)
// u varijantama iz Renderpeople/varijante.json (izvor: BalkanDriver tools/ljudi2 -> prebojane teksture, dodaci, sezone).
//   Resources/Ljudi/rp_<lik>_<x>.prefab: URP Lit (boja varijante, normal, glatkoća iz _ms.A), Animator (Ljudi.controller),
//   skala (visina) / građa (širina) na korijenu, dodaci (naočale / kapa / šešir / zimska kapa) vezani na kost glave.
//   Sezone (rujan / listopad / zima) čita LjudiBuilder.Pool za raspored po datumu igre.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala.EditorTools
{
    public static class LjudiRenderpeople
    {
        public const string DIR = LjudiImport.ROOT + "Renderpeople/", JSON = DIR + "varijante.json";
        public static float SMOOTH = .75f, BUMP = 1f;

        [System.Serializable] public class Varijanta { public string id, lik; public string[] sezone, dodaci; public float skala = 1, gradja = 1; }
        [System.Serializable] class Lista { public Varijanta[] varijante; }
        public static Varijanta[] All() => File.Exists(JSON) ? JsonUtility.FromJson<Lista>(File.ReadAllText(JSON)).varijante : new Varijanta[0];
        public static bool Female(string lik) => lik == "claudia" || lik == "carla" || lik == "sophia";

        static readonly Dictionary<string, Color> AccCol = new Dictionary<string, Color> {
            { "kapa_tkanina", new Color(.18f, .29f, .43f) }, { "slama", new Color(.78f, .68f, .45f) }, { "vrpca", new Color(.20f, .15f, .11f) },
            { "pletivo", new Color(.42f, .12f, .15f) }, { "staklo_tamno", new Color(.02f, .022f, .026f) }, { "okvir", new Color(.03f, .03f, .03f) } };

        static Material AccMat(string name)
        {
            var path = DIR + "dodatak_" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            var key = AccCol.Keys.FirstOrDefault(k => name.StartsWith(k)) ?? "okvir";
            m.SetColor("_BaseColor", AccCol[key]); m.SetFloat("_Smoothness", key == "staklo_tamno" ? .9f : key == "okvir" ? .6f : .2f);
            m.SetFloat("_Metallic", 0); EditorUtility.SetDirty(m); return m;
        }

        static Material Mat(Varijanta v)
        {
            string d = DIR + v.lik + "/"; var path = d + v.id + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(d + v.id + "_color.jpg")); m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(d + "rp_" + v.lik + "_normal.jpg")); m.SetFloat("_BumpScale", BUMP); m.EnableKeyword("_NORMALMAP");
            m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(d + "rp_" + v.lik + "_ms.png")); m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.SetFloat("_Metallic", 0); m.SetFloat("_Smoothness", SMOOTH); m.SetFloat("_SmoothnessTextureChannel", 0); m.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            m.SetFloat("_WorkflowMode", 1); m.SetFloat("_Surface", 0); m.SetFloat("_AlphaClip", 0); m.DisableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", (float)CullMode.Back); m.SetFloat("_EnvironmentReflections", 1); m.SetFloat("_SpecularHighlights", 1);
            m.renderQueue = -1; m.enableInstancing = false; EditorUtility.SetDirty(m); return m;
        }

        public static string Prefabs(AnimatorController ctrl, string resDir)
        {
            var log = new System.Text.StringBuilder();
            foreach (var v in All())
            {
                string d = DIR + v.lik + "/";
                var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(d + "rp_" + v.lik + ".fbx"); if (!fbx) { log.Append(v.id + ": nema FBX\n"); continue; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
                go.name = v.id; go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var mat = Mat(v); smr.sharedMaterials = Enumerable.Repeat(mat, smr.sharedMesh.subMeshCount).ToArray();
                smr.updateWhenOffscreen = false; smr.skinnedMotionVectors = false; smr.quality = SkinQuality.Bone4;
                smr.shadowCastingMode = ShadowCastingMode.On; smr.receiveShadows = true;
                smr.lightProbeUsage = LightProbeUsage.Off; smr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;
                var an = go.GetComponent<Animator>(); if (!an) an = go.AddComponent<Animator>();
                an.runtimeAnimatorController = ctrl; an.applyRootMotion = false;
                an.cullingMode = AnimatorCullingMode.CullCompletely; an.updateMode = AnimatorUpdateMode.Normal;
                foreach (var lg in go.GetComponentsInChildren<LODGroup>()) Object.DestroyImmediate(lg);
                // dodaci: izvezeni iz Blendera u koordinatama mirovanja lika -> pod korijen (identitet), pa na kost glave (svjetska poza ostaje)
                var head = an.isHuman && an.avatar ? an.GetBoneTransform(HumanBodyBones.Head) : null;
                if (!head) head = go.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "head");
                var accF = AssetDatabase.LoadAssetAtPath<GameObject>(d + "rp_" + v.lik + "_dodaci.fbx");
                string accLog = "";
                if (accF && head && v.dodaci != null)
                    foreach (var a in v.dodaci)
                    {
                        var src = accF.transform.Find(a); if (!src) { accLog += $" [{a}?]"; continue; }
                        var inst = Object.Instantiate(src.gameObject, go.transform, false); inst.name = "dodatak_" + a;
                        inst.transform.localPosition = src.localPosition; inst.transform.localRotation = src.localRotation; inst.transform.localScale = src.localScale;
                        var mr = inst.GetComponent<MeshRenderer>();
                        if (mr) { mr.sharedMaterials = mr.sharedMaterials.Select(m => AccMat(m ? m.name : "okvir")).ToArray(); mr.shadowCastingMode = ShadowCastingMode.On; mr.lightProbeUsage = LightProbeUsage.Off; }
                        var b = mr ? mr.bounds : new Bounds(); accLog += $" {a}@{(b.center - head.position).ToString("F3")}";
                        inst.transform.SetParent(head, true);
                    }
                go.transform.localScale = new Vector3(v.gradja, v.skala, v.gradja);
                PrefabUtility.SaveAsPrefabAsset(go, resDir + v.id + ".prefab");
                int tris = 0; var mesh = smr.sharedMesh; for (int i = 0; i < mesh.subMeshCount; i++) tris += (int)mesh.GetIndexCount(i) / 3;
                log.Append($"{v.id}: {tris} tris, meshLods {mesh.lodCount}, glava {(head ? head.position.ToString("F2") : "NEMA")}{accLog}\n");
                Object.DestroyImmediate(go);
            }
            return log.ToString();
        }
    }
}
