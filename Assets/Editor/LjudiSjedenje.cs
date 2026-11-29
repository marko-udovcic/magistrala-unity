// Pješaci, proba: sjedenje na klupi (klupa-bijela) mjereno, ne pogađano.
//   Klupa: iz lod0 mesha — vrh sjedala, prednji / stražnji rub sjedala, prednja ploha naslona po visini (nagnut je unatrag).
//   Poza: avatar u pravim frameovima klipa (PlayableGraph + SkinnedMeshRenderer.BakeMesh, 16 uzoraka po klipu), u prostoru korijena
//   (osoba gleda +z kao i klupa). Pomak korijena (dy gore, dz naprijed) tako da u nijednom uzorku:
//     - ništa ne ulazi u dasku sjedala (dy = najmanji koji drži stražnjicu / bedra na vrhu sjedala),
//     - ništa ne ulazi u naslon (dz = leđa uz prednju plohu naslona + GAP).
//   Izvještaj (Magistrala/Ljudi: provjeri sjedenje): po avatar × klip pomak, preostala probijanja (vrhova u dasci / naslonu),
//   visina stopala nad tlom (min) i razmak leđa od naslona.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Magistrala.EditorTools
{
    public static class LjudiSjedenje
    {
        public const string BENCH = "Assets/Generated/Props/Tripo/klupa-crvena/klupa-crvena.prefab";
        public const float GAP = .015f; public static float BACK_OK = .10f, MAX_LEAN = 14f, MAX_KNEE = 32f, UPPER = 0f, KNEE_TOP = .04f, KNEE_IN = .02f; // "close to the backrest": the back within 10 cm; the spine leans back at most 16°

        public class Klupa { public float seatTop, seatBottom, seatBack, seatFront, halfLen, backY0, backY1, backZ0, backSlope; public float BackFront(float y) => backZ0 + (y - backY0) * backSlope; }
        static Klupa klupa;
        public static Klupa Bench()
        {
            if (klupa != null) return klupa;
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(BENCH);
            var mf = pf.transform.Find("lod0").GetComponent<MeshFilter>(); var v = mf.sharedMesh.vertices;
            var k = new Klupa();
            // the seat: the slab below the backrest's lowest height (vertices of the middle part, not the cast-iron ends)
            var mid = v.Where(p => Mathf.Abs(p.x) < .55f).ToArray(); if (mid.Length < 20) mid = v; // ljudi2: low-poly klupa-crvena (slats: vertices only at the ends)
            var seat = mid.Where(p => p.y > .3f && p.y < .5f).ToArray();
            k.seatTop = seat.Max(p => p.y); k.seatBottom = seat.Min(p => p.y);
            k.seatBack = seat.Min(p => p.z); k.seatFront = seat.Max(p => p.z);
            k.halfLen = v.Max(p => Mathf.Abs(p.x));
            // backrest front face: max z per 2 cm band above the seat, fitted with a line z = z0 + (y - y0) * slope
            var back = mid.Where(p => p.y > k.seatTop + .05f).ToArray();
            k.backY0 = back.Min(p => p.y); k.backY1 = back.Max(p => p.y);
            var pts = new List<Vector2>();
            for (float y = k.backY0; y < k.backY1; y += .02f) { var b = back.Where(p => p.y >= y && p.y < y + .02f).ToArray(); if (b.Length > 0) pts.Add(new Vector2(y + .01f, b.Max(p => p.z))); }
            float my = pts.Average(p => p.x), mz = pts.Average(p => p.y);
            float sxy = pts.Sum(p => (p.x - my) * (p.y - mz)), sxx = pts.Sum(p => (p.x - my) * (p.x - my));
            k.backSlope = sxx > 0 ? sxy / sxx : 0; k.backZ0 = mz + (k.backY0 - my) * k.backSlope;
            // the fit's worst miss upwards (the face must not be in front of the line anywhere)
            k.backZ0 += pts.Max(p => p.y - (k.backZ0 + (p.x - k.backY0) * k.backSlope));
            return klupa = k;
        }

        public static System.Text.StringBuilder Dbg; // Measure's lean steps (debug)
        public struct Fit { public float dy, dz, feet, backGap, lean, knee, footFwd, footUp, rootY, rootZ; public int penSeat, penBack, gapIdx; public Vector3 gapAt; public string clip, avatar; }

        /// the root offset for this avatar + clip on the bench (root at the bench origin, facing the bench's forward)
        public static Fit Measure(string avatar, string clipName, int samples = 16)
        {
            var k = Bench();
            var pf = Resources.Load<GameObject>("Ljudi/" + avatar);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Models/Ljudi/Anim/" + clipName + ".anim");
            var f = new Fit { clip = clipName, avatar = avatar };
            if (!pf || !clip) { f.penSeat = -1; return f; }
            var go = Object.Instantiate(pf); go.hideFlags = HideFlags.DontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var an = go.GetComponent<Animator>(); an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
            var g = PlayableGraph.Create(); var outp = AnimationPlayableOutput.Create(g, "a", an); var cp = AnimationClipPlayable.Create(g, clip);
            outp.SetSourcePlayable(cp);
            var poses = new List<Vector3[]>(); var spines = new List<Vector3>(); var mesh = new Mesh();
            // the lean: a slouch, the pelvis tilted back round the hip joints (Hips bone), the thighs left where the clip has them
            // (LjudiSjedi puts them back at runtime; Rocketbox / 3ds Max Biped thighs hang off "Bip01 Spine", MakeHuman's off the pelvis)
            var sb = an.GetBoneTransform(HumanBodyBones.Hips);
            // lower legs + feet (by skin weights): they hang in front of / under the seat, the rest (bottom, thighs, back) rests on it
            var legBones = new HashSet<Transform>();
            foreach (var hbb in new[] { HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg })
            { var t = an.GetBoneTransform(hbb); if (t) foreach (var c in t.GetComponentsInChildren<Transform>()) legBones.Add(c); }
            // the upper body (the spine and everything under it): leaned back at runtime by LjudiSjedi rotating the Spine bone
            var upBones = new HashSet<Transform>(sb ? sb.GetComponentsInChildren<Transform>() : new Transform[0]);
            foreach (var hbb in new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg })
            { var t = an.GetBoneTransform(hbb); if (t) foreach (var c in t.GetComponentsInChildren<Transform>()) upBones.Remove(c); }
            var bw = smr.sharedMesh.boneWeights; var bones = smr.bones; var leg = new bool[bw.Length]; var up = new float[bw.Length];
            for (int i = 0; i < bw.Length; i++)
            {
                var w = bw[i]; float lw = 0, uw = 0;
                void Add(int bi, float wt) { var t = bones[bi]; if (legBones.Contains(t)) lw += wt; if (upBones.Contains(t)) uw += wt; }
                Add(w.boneIndex0, w.weight0); Add(w.boneIndex1, w.weight1); Add(w.boneIndex2, w.weight2); Add(w.boneIndex3, w.weight3);
                leg[i] = lw > .5f; up[i] = uw;
            }
            // which leg (knee pivot) each lower-leg vertex belongs to
            var lowL = an.GetBoneTransform(HumanBodyBones.LeftLowerLeg); var lowR = an.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            var setL = new HashSet<Transform>(lowL ? lowL.GetComponentsInChildren<Transform>() : new Transform[0]);
            var side = new byte[bw.Length];
            for (int i = 0; i < bw.Length; i++) if (leg[i]) side[i] = (byte)(setL.Contains(bones[bw[i].boneIndex0]) ? 1 : 2);
            var kneesL = new List<Vector3>(); var kneesR = new List<Vector3>(); var feetL = new List<Vector3>(); var feetR = new List<Vector3>();
            var footL = an.GetBoneTransform(HumanBodyBones.LeftFoot); var footR = an.GetBoneTransform(HumanBodyBones.RightFoot);
            try
            {
                for (int s = 0; s < samples; s++)
                {
                    cp.SetTime(clip.length * s / samples); g.Evaluate(0);
                    smr.BakeMesh(mesh, true);
                    var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    var vs = mesh.vertices; for (int i = 0; i < vs.Length; i++) vs[i] = m.MultiplyPoint3x4(vs[i]);
                    poses.Add(vs); spines.Add(sb ? sb.position : Vector3.zero);
                    kneesL.Add(lowL ? lowL.position : Vector3.zero); kneesR.Add(lowR ? lowR.position : Vector3.zero);
                    feetL.Add(footL ? footL.position : Vector3.zero); feetR.Add(footR ? footR.position : Vector3.zero);
                }
            }
            finally { g.Destroy(); Object.DestroyImmediate(go); Object.DestroyImmediate(mesh); }

            // the clip's chair is shallower than this bench (0.57 m): the bottom goes as far back as the calves allow (they hang in front
            // of the seat's edge), then the upper body leans back from the spine (thighs stay on the seat, feet on the ground) until the
            // back is within BACK_OK of the backrest. Smallest lean that gets there; at most MAX_LEAN.
            // knees opened (the feet forward, LjudiSjedi foot IK) lets the bottom go further back on a deep seat: calves slant forward
            Fit best = default; bool have = false; float bestCost = float.MaxValue;
            for (float knee = 0; knee <= MAX_KNEE; knee += 8f)
            {
                var KR = Quaternion.AngleAxis(-knee, Vector3.right); // the lower leg turned forward round the knee
                for (float lean = 0; lean <= MAX_LEAN; lean += 2f)
                {
                    var R = Quaternion.AngleAxis(-lean, Vector3.right);
                    var rp = new List<Vector3[]>(poses.Count);
                    for (int s = 0; s < poses.Count; s++)
                    {
                        var vs = poses[s]; var piv = spines[s]; var o = new Vector3[vs.Length];
                        for (int i = 0; i < vs.Length; i++)
                        {
                            var v = vs[i];
                            if (leg[i] && knee > 0) { var kp = side[i] == 1 ? kneesL[s] : kneesR[s]; v = kp + KR * (v - kp); }
                            o[i] = up[i] > .001f ? piv + Quaternion.Slerp(Quaternion.identity, R, up[i]) * (v - piv) : v;
                        }
                        rp.Add(o);
                    }
                    var r = Solve(k, rp, leg); r.clip = clipName; r.avatar = avatar; r.lean = lean; r.knee = knee;
                    // where the feet go (mean over samples and both feet, root space): LjudiSjedi moves the foot IK goals by this
                    // (a fixed offset, not a turn round the live knee: that fed back frame after frame and straightened the legs)
                    Vector3 df = Vector3.zero; for (int s = 0; s < poses.Count; s++) { df += kneesL[s] + KR * (feetL[s] - kneesL[s]) - feetL[s]; df += kneesR[s] + KR * (feetR[s] - kneesR[s]) - feetR[s]; }
                    df /= 2f * poses.Count; r.footFwd = df.z; r.footUp = df.y;
                    r.rootY = r.dy; r.rootZ = r.dz;
                    Dbg?.Append($"  {avatar} {clipName} koljena {knee} nagib {lean}: dy {r.dy:F3} dz {r.dz:F3} stopala {r.feet:F3} leđa {r.backGap:F3} probija {r.penSeat}/{r.penBack}\n");
                    if (r.penSeat != 0 || r.penBack != 0) continue;
                    // cost: how far from the backrest (beyond BACK_OK), how slouched, how far the feet go forward
                    float cost = Mathf.Max(0, r.backGap - BACK_OK) * 200 + lean + knee * .4f;
                    if (cost < bestCost) { bestCost = cost; best = r; have = true; }
                }
            }
            return best;
        }

        static Fit Solve(Klupa k, List<Vector3[]> poses, bool[] leg)
        {
            var f = new Fit();
            bool InSeatZ(float z) => z > k.seatBack && z < k.seatFront;
            float dy = 0, dz = 0;
            for (int it = 0; it < 6; it++)
            {
                // dy: no bottom / thigh / back vertex over the seat's footprint below its top, in any sample
                float ny = float.MinValue;
                foreach (var vs in poses) for (int i = 0; i < vs.Length; i++)
                {
                    var p = vs[i]; if (leg[i] || Mathf.Abs(p.x) > k.halfLen || !InSeatZ(p.z + dz)) continue;
                    ny = Mathf.Max(ny, k.seatTop + .005f - p.y);
                }
                if (ny > float.MinValue) dy = ny;
                // dz: the back against the backrest (+ GAP) ...
                float nz = float.MinValue;
                foreach (var vs in poses) for (int i = 0; i < vs.Length; i++)
                {
                    var p = vs[i]; float y = p.y + dy; if (y < k.backY0 || y > k.backY1 || Mathf.Abs(p.x) > k.halfLen) continue;
                    nz = Mathf.Max(nz, k.BackFront(y) + GAP - p.z);
                }
                // ... but the calves at the seat's height in front of its edge
                foreach (var vs in poses) for (int i = 0; i < vs.Length; i++)
                {
                    var p = vs[i]; if (!leg[i] || Mathf.Abs(p.x) > k.halfLen) continue; float y = p.y + dy;
                    // (the back of the knee may rest on the edge's top 4 cm and press 2 cm in: soft tissue on a rounded slat)
                    if (y > k.seatBottom - .01f && y < k.seatTop - KNEE_TOP) nz = Mathf.Max(nz, k.seatFront - KNEE_IN - p.z);
                }
                if (nz > float.MinValue) dz = nz;
            }
            f.dy = dy; f.dz = dz;
            float feet = float.MaxValue, gap = float.MaxValue;
            foreach (var vs in poses) for (int i = 0; i < vs.Length; i++)
            {
                var p = vs[i]; var q = new Vector3(p.x, p.y + dy, p.z + dz);
                if (leg[i]) feet = Mathf.Min(feet, q.y);
                if (Mathf.Abs(q.x) > k.halfLen - .01f) continue;
                if (q.y > k.seatBottom + .005f && q.y < k.seatTop - .005f && q.z > k.seatBack + .005f && q.z < k.seatFront - .005f
                    && !(leg[i] && (q.y > k.seatTop - KNEE_TOP || q.z > k.seatFront - KNEE_IN - .005f))) f.penSeat++;
                if (q.y > k.backY0 && q.y < k.backY1)
                {
                    // the gap that counts is the upper back's (shoulder blades): the low back / pelvis of a shorter person stays off a deep bench
                    float d = q.z - k.BackFront(q.y); if (!leg[i] && q.y > k.backY0 + UPPER && d < gap) { gap = d; f.gapIdx = i; f.gapAt = q; }
                    if (d < -.005f && d > -.12f) f.penBack++;
                }
            }
            f.feet = feet; f.backGap = gap;
            return f;
        }

        public static readonly string[] Candidates = { "sit_chair_idle_relaxed_01", "sit_chair_idle_look_around", "sit_chair_breathe_01", "sit_chair_idle_neutral_01", "sit_chair_idle_neutral_02", "sit_chair_idle_waiting_01", "sit_chair_gestic_thoughtful" };

        [MenuItem("Magistrala/Ljudi: provjeri sjedenje")]
        public static string Report()
        {
            var k = Bench(); var sb = new System.Text.StringBuilder();
            sb.Append($"klupa: sjedalo vrh {k.seatTop:F3} dno {k.seatBottom:F3} z {k.seatBack:F2}..{k.seatFront:F2}, naslon y {k.backY0:F2}..{k.backY1:F2} z0 {k.backZ0:F3} nagib {k.backSlope:F2}, pola duljine {k.halfLen:F2}\n");
            foreach (var a in new[] { "Male_Adult_01", "Female_Adult_13" })
                foreach (var c in Candidates)
                {
                    var f = Measure(a, (a.Contains("Female") ? "f_" : "m_") + c);
                    sb.Append($"{a} {c}: dy {f.dy:F3} dz {f.dz:F3} nagib {f.lean:F0}° korijen y {f.rootY:F3} z {f.rootZ:F3} stopala {f.feet:F3} leđa-naslon {f.backGap:F3} probija sjedalo {f.penSeat} naslon {f.penBack}\n");
                }
            return sb.ToString();
        }
    }
}
