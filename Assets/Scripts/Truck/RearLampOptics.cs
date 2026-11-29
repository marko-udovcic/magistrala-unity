// Existing rear lamp optics, separated by material role at spawn. No authored vertex/pivot/livery edits.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magistrala
{
    [DisallowMultipleComponent]
    public sealed class RearLampOptics : MonoBehaviour
    {
        const int InnerQueue = 2980, CoverQueue = 3000;
        static readonly int Base = Shader.PropertyToID("baseColorFactor"), Metal = Shader.PropertyToID("metallicFactor"),
            Rough = Shader.PropertyToID("roughnessFactor"), Emission = Shader.PropertyToID("emissiveFactor"),
            Normal = Shader.PropertyToID("normalTexture"), NormalScale = Shader.PropertyToID("normalTexture_scale"),
            EmissionMap = Shader.PropertyToID("emissiveTexture");
        readonly List<Mesh> meshes = new();
        readonly List<Material> materials = new();
        static Texture2D opticsNormal, opticsEmission;
        sealed class Part
        {
            public string name;
            public Material source;
            public readonly List<int> triangles = new();
            public Bounds bounds;
            public bool bulb;
        }

        public static void Apply(Transform root, Material glass, string id, ISet<Mesh> instanceMeshes = null)
        {
            if (!root || root.GetComponent<RearLampOptics>()) return;
            var owner = root.gameObject.AddComponent<RearLampOptics>();
            opticsNormal ??= Resources.Load<Texture2D>("Vehicles/Look/rear_lens_n");
            opticsEmission ??= Resources.Load<Texture2D>("Vehicles/Look/rear_lens_e");
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true)) owner.Finish(root, r, glass, id, instanceMeshes);
        }

        static string Name(Material m) => m ? m.name.Replace(" (Instance)", "") : "";
        static bool Lamp(string n) => n == "L_brake" || n == "L_tail" || n == "L_reverse" || n == "L_blink"
            || n == "L_blink_left" || n == "L_blink_right" || n == "Lamp_Lens" || n == "Lamp_Reflector";
        static int Find(int[] parent, int v)
        {
            while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; }
            return v;
        }

        // Weld only for connectivity analysis. The render mesh retains all original positions, normals and UV seams.
        static List<Part> Components(Vector3[] v, int[] triangles, Matrix4x4 toVehicle, Material material)
        {
            var result = new List<Part>();
            var weld = new Dictionary<Vector3Int, int>(); var parent = new int[v.Length];
            var point = new Dictionary<int, int>();
            foreach (int i in triangles)
            {
                if (point.ContainsKey(i)) continue;
                var p = v[i]; var key = new Vector3Int(Mathf.RoundToInt(p.x * 100000), Mathf.RoundToInt(p.y * 100000), Mathf.RoundToInt(p.z * 100000));
                if (!weld.TryGetValue(key, out int j)) { j = i; weld.Add(key, j); parent[j] = j; }
                point.Add(i, j);
            }
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int a = Find(parent, point[triangles[t]]), b = Find(parent, point[triangles[t + 1]]), c = Find(parent, point[triangles[t + 2]]);
                parent[b] = a; parent[c] = a;
            }
            var byRoot = new Dictionary<int, Part>();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int k = Find(parent, point[triangles[t]]);
                if (!byRoot.TryGetValue(k, out var part))
                {
                    part = new Part { name = Name(material), source = material,
                        bounds = new Bounds(toVehicle.MultiplyPoint3x4(v[triangles[t]]), Vector3.zero) };
                    byRoot.Add(k, part); result.Add(part);
                }
                for (int j = 0; j < 3; j++) { int i = triangles[t + j]; part.triangles.Add(i); part.bounds.Encapsulate(toVehicle.MultiplyPoint3x4(v[i])); }
            }
            return result;
        }

        void Finish(Transform root, MeshRenderer renderer, Material glass, string id, ISet<Mesh> instanceMeshes)
        {
            var filter = renderer.GetComponent<MeshFilter>(); var original = filter ? filter.sharedMesh : null;
            if (!original || !original.isReadable || renderer.name == "windscreen_fx") return;
            var source = renderer.sharedMaterials;
            if (source.Length != original.subMeshCount) return;
            bool any = false;
            foreach (var m in source) if (Lamp(Name(m))) { any = true; break; }
            if (!any) return;
            ulong originalTriangles = 0;
            for (int s = 0; s < source.Length; s++) originalTriangles += original.GetIndexCount(s) / 3;
            var vertices = original.vertices; var toVehicle = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            // Infer the imported mesh's front from its headlamps; glTF conversion / model yaw need not share an axis sign.
            float frontSign = 1;
            for (int s = 0; s < source.Length; s++) if (Name(source[s]) == "L_head")
            {
                frontSign = Mathf.Sign(toVehicle.MultiplyPoint3x4(original.GetSubMesh(s).bounds.center).z); break;
            }
            var rear = new List<Part>(); var keep = new List<int>[source.Length]; var locked = new bool[vertices.Length];
            for (int s = 0; s < source.Length; s++)
            {
                var indices = original.GetTriangles(s); keep[s] = new List<int>();
                if (Lamp(Name(source[s])))
                {
                    foreach (var part in Components(vertices, indices, toVehicle, source[s]))
                    {
                        if (part.bounds.center.z * frontSign < -.2f) rear.Add(part);
                        else keep[s].AddRange(part.triangles);
                    }
                }
                else keep[s].AddRange(indices);
                foreach (int i in keep[s]) locked[i] = true;
            }
            if (rear.Count == 0) return;
            bool distantReverse = id == "mali";
            foreach (var p in rear) if (p.name == "L_reverse") distantReverse = false;
            RestoreDistantSources(rear, id);
            ExposeExistingBulbs(rear, vertices, toVehicle, id);
            float bottom = float.PositiveInfinity;
            foreach (var p in rear) if (p.name == "Lamp_Reflector") bottom = Mathf.Min(bottom, p.bounds.min.y);
            // VehicleLook already owns a per-van copy for head bowls/detail. Reuse it to avoid another full-body allocation.
            var copy = instanceMeshes != null && instanceMeshes.Contains(original) ? original : Instantiate(original);
            if (copy != original) { copy.name = original.name + "_rear_optics"; meshes.Add(copy); }
            var mats = new List<Material>(source); var slots = new Dictionary<string, int>(); var projected = new HashSet<int>();
            for (int s = 0; s < source.Length; s++) copy.SetTriangles(keep[s], s, false);
            foreach (var part in rear)
            {
                if (part.triangles.Count == 0) continue;
                bool bulb = IsBulb(part);
                bool reflector = part.name == "L_brake" && part.bounds.max.y < bottom - .08f;
                string style = reflector ? "reflector" : part.name == "Lamp_Lens" ? "cover"
                    : part.name == "Lamp_Reflector" ? "bowl" : bulb ? "bulb"
                    : part.name == "L_reverse" || part.name.StartsWith("L_blink") ? "clear" : "red";
                // Without the glass template keep a reflective opaque fallback; do not make a blend material out of an opaque graph.
                if ((style == "clear" || style == "cover") && !glass) style = "opaque";
                bool separateBulb = false;
                if (style == "clear") foreach (var other in rear)
                    if (other.name == part.name && IsBulb(other) && Mathf.Sign(other.bounds.center.x) == Mathf.Sign(part.bounds.center.x)) { separateBulb = true; break; }
                string key = part.name + ":" + style + ":" + separateBulb;
                if (!slots.TryGetValue(key, out int slot))
                {
                    var m = FinishMaterial(part, style, glass, separateBulb);
                    slot = mats.Count; mats.Add(m); slots.Add(key, slot); copy.subMeshCount = mats.Count;
                    copy.SetTriangles(new int[0], slot, false);
                }
                // Several disconnected parts share one material/submesh: left and right, internal bulbs, chrome facets.
                var merged = new List<int>(copy.GetTriangles(slot)); merged.AddRange(part.triangles); copy.SetTriangles(merged, slot, false);
                if (style == "red" || style == "opaque") foreach (int i in part.triangles) if (!locked[i]) projected.Add(i);
            }
            if (projected.Count > 0 && opticsNormal)
            {
                var uv = copy.uv; if (uv.Length != vertices.Length) uv = new Vector2[vertices.Length];
                var normals = copy.normals; var tangents = copy.tangents;
                if (tangents.Length != vertices.Length) tangents = new Vector4[vertices.Length];
                foreach (int i in projected)
                {
                    var n = normals[i].normalized; var p = vertices[i];
                    bool side = Mathf.Abs(n.x) > Mathf.Abs(n.z); Vector3 axis = side ? Vector3.forward : Vector3.right;
                    uv[i] = new Vector2(side ? p.z : p.x, p.y) / .16f;
                    var tangent = (axis - n * Vector3.Dot(n, axis)).normalized;
                    float handed = Vector3.Dot(Vector3.Cross(n, tangent), Vector3.up) < 0 ? -1 : 1;
                    tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, handed);
                }
                copy.uv = uv; copy.tangents = tangents;
            }
            if (id == "l4h1" && FinishBoxBumper(copy, mats, vertices, toVehicle, rear, frontSign, out var bumper))
            {
                Material opaque = null;
                foreach (var p in rear) if (p.name == "L_brake") { opaque = p.source; break; }
                if (opaque) AddBumperReflectors(renderer.transform, toVehicle.inverse, bumper, frontSign, opaque);
            }
            if (distantReverse) AddDistantReverse(renderer.transform, toVehicle.inverse, rear, frontSign);
            // Remove emptied source slots: triangle count stays identical and empty submeshes add no material overhead.
            var active = new List<int[]>(); var activeMats = new List<Material>();
            for (int s = 0; s < mats.Count; s++)
            {
                var indices = copy.GetTriangles(s); if (indices.Length == 0) continue;
                active.Add(indices); activeMats.Add(mats[s]);
            }
            copy.subMeshCount = active.Count;
            for (int s = 0; s < active.Count; s++) copy.SetTriangles(active[s], s, false);
            copy.RecalculateBounds(); filter.sharedMesh = copy; renderer.sharedMaterials = activeMats.ToArray();
            Debug.Log($"[vozrear] {renderer.name}: {originalTriangles} original tri retained, material slots {source.Length} -> {activeMats.Count}");
        }

        bool FinishBoxBumper(Mesh mesh, List<Material> mats, Vector3[] vertices, Matrix4x4 toVehicle,
            List<Part> rear, float frontSign, out Bounds bumper)
        {
            bumper = default; bool any = false;
            Material opaque = null;
            foreach (var p in rear) if (p.name == "L_brake") { opaque = p.source; break; }
            if (!opaque) return false;
            var lampBounds = rear[0].bounds;
            foreach (var p in rear) lampBounds.Encapsulate(p.bounds);
            var moved = new List<int>();
            for (int slot = 0; slot < mats.Count; slot++)
            {
                if (Name(mats[slot]) != "Body_Paint") continue;
                var indices = mesh.GetTriangles(slot); var keep = new List<int>();
                for (int t = 0; t < indices.Length; t += 3)
                {
                    var q = toVehicle.MultiplyPoint3x4((vertices[indices[t]] + vertices[indices[t + 1]] + vertices[indices[t + 2]]) / 3f);
                    bool hit = q.y < lampBounds.max.y + .08f && q.y > lampBounds.min.y - .15f
                        && Mathf.Abs(q.z - lampBounds.center.z) < .22f && q.z * frontSign < -.2f;
                    var dst = hit ? moved : keep;
                    for (int j = 0; j < 3; j++)
                    {
                        int i = indices[t + j]; dst.Add(i);
                        if (hit)
                        {
                            var point = toVehicle.MultiplyPoint3x4(vertices[i]);
                            if (!any) { bumper = new Bounds(point, Vector3.zero); any = true; } else bumper.Encapsulate(point);
                        }
                    }
                }
                mesh.SetTriangles(keep, slot, false);
            }
            if (!any) return false;
            var material = new Material(opaque) { name = "Rear_Bumper" }; materials.Add(material);
            material.SetColor(Base, new Color(.045f, .048f, .052f, 1)); material.SetFloat(Metal, 0); material.SetFloat(Rough, .64f);
            material.SetColor(Emission, Color.black); material.renderQueue = 2000;
            material.DisableKeyword("_EMISSIVE"); material.DisableKeyword("_EMISSION");
            mats.Add(material); mesh.subMeshCount = mats.Count; mesh.SetTriangles(moved, mats.Count - 1, false);
            return true;
        }

        void AddBumperReflectors(Transform parent, Matrix4x4 fromVehicle, Bounds bumper, float frontSign, Material source)
        {
            // The box-body has no bumper reflectors in the source. Two small opaque red inserts, not lamps.
            // Generated only at spawn: authored GLBs/AO and all door nodes remain untouched.
            var points = new List<Vector3>(); var indices = new List<int>();
            float rearZ = frontSign > 0 ? bumper.min.z - .004f : bumper.max.z + .004f;
            foreach (float side in new[] { -1f, 1f })
            {
                var centre = new Vector3(side * bumper.size.x * .38f, bumper.min.y + .045f, rearZ);
                int start = points.Count;
                // A bevelled, 76 x 28 mm eight-sided inset, with 3 mm relief.
                var outline = new[] { new Vector2(-.034f, -.014f), new Vector2(.034f, -.014f), new Vector2(.038f, -.010f),
                    new Vector2(.038f, .010f), new Vector2(.034f, .014f), new Vector2(-.034f, .014f),
                    new Vector2(-.038f, .010f), new Vector2(-.038f, -.010f) };
                points.Add(fromVehicle.MultiplyPoint3x4(centre + Vector3.back * frontSign * .003f));
                foreach (var p in outline) points.Add(fromVehicle.MultiplyPoint3x4(centre + new Vector3(p.x, p.y, 0)));
                for (int i = 0; i < 8; i++)
                {
                    indices.Add(start); indices.Add(start + 1 + i); indices.Add(start + 1 + (i + 1) % 8);
                }
            }
            var mesh = new Mesh { name = "rear_bumper_reflectors" }; meshes.Add(mesh);
            mesh.SetVertices(points); mesh.SetTriangles(indices, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var colours = new Color[points.Count]; for (int i = 0; i < colours.Length; i++) colours[i] = Color.white;
            mesh.colors = colours; // lamp materials multiply COLOR_0; these non-emissive inserts receive no AO
            // Both imported axis signs are supported; force the optical faces towards the back of the actual van.
            var normal = parent.TransformDirection(mesh.normals[0]);
            var rearward = transform.TransformDirection(Vector3.back * frontSign);
            if (Vector3.Dot(normal, rearward) < 0)
            {
                indices.Reverse(); mesh.SetTriangles(indices, 0); mesh.RecalculateNormals();
            }
            var material = new Material(source) { name = "Reflector_Red" }; materials.Add(material);
            material.SetColor(Base, new Color(.35f, .003f, .006f, 1)); material.SetFloat(Metal, 0); material.SetFloat(Rough, .22f);
            material.SetColor(Emission, Color.black); material.renderQueue = InnerQueue;
            material.DisableKeyword("_EMISSIVE");
            material.DisableKeyword("_EMISSION");
            var go = new GameObject("rear_bumper_reflectors"); go.transform.SetParent(parent, false); go.layer = parent.gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            RegisterLod(parent, renderer);
        }

        static void RegisterLod(Transform parent, Renderer renderer)
        {
            var group = parent.GetComponentInParent<LODGroup>();
            if (group)
            {
                var lods = group.GetLODs(); var body = parent.GetComponent<Renderer>();
                for (int level = 0; level < lods.Length; level++)
                {
                    var list = new List<Renderer>(lods[level].renderers);
                    if (!list.Contains(body)) continue;
                    list.Add(renderer); lods[level].renderers = list.ToArray();
                }
                group.SetLODs(lods); group.RecalculateBounds();
            }
        }

        void AddDistantReverse(Transform parent, Matrix4x4 fromVehicle, List<Part> parts, float frontSign)
        {
            var points = new List<Vector3>(); var indices = new List<int>(); Material source = null;
            foreach (var red in parts)
            {
                if (red.name != "L_brake" || Mathf.Abs(red.bounds.center.x) < .3f) continue;
                source = red.source; var centre = red.bounds.center;
                centre.y = red.bounds.min.y + red.bounds.size.y * .06f;
                centre.z = frontSign > 0 ? red.bounds.min.z - .004f : red.bounds.max.z + .004f;
                int start = points.Count; points.Add(fromVehicle.MultiplyPoint3x4(centre));
                for (int i = 0; i < 12; i++)
                {
                    float angle = i * Mathf.PI / 6;
                    points.Add(fromVehicle.MultiplyPoint3x4(centre + new Vector3(Mathf.Cos(angle) * .035f, Mathf.Sin(angle) * .018f, 0)));
                }
                for (int i = 0; i < 12; i++)
                {
                    indices.Add(start); indices.Add(start + 1 + i); indices.Add(start + 1 + (i + 1) % 12);
                }
            }
            if (!source || points.Count == 0) return;
            // Mali LOD2's opaque red cover spans the original reverse window. Front optical discs guarantee visible reverse lights.
            var mesh = new Mesh { name = "rear_reverse_lod2" }; meshes.Add(mesh);
            mesh.SetVertices(points); mesh.SetTriangles(indices, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            if (Vector3.Dot(parent.TransformDirection(mesh.normals[0]), transform.TransformDirection(Vector3.back * frontSign)) < 0)
            {
                indices.Reverse(); mesh.SetTriangles(indices, 0); mesh.RecalculateNormals();
            }
            var colours = new Color[points.Count]; for (int i = 0; i < colours.Length; i++) colours[i] = Color.white; mesh.colors = colours;
            var material = new Material(source) { name = "L_reverse" }; materials.Add(material);
            material.SetColor(Base, new Color(.65f, .7f, .75f, 1)); material.SetFloat(Metal, .45f); material.SetFloat(Rough, .12f);
            material.SetColor(Emission, Color.black); material.renderQueue = InnerQueue;
            var go = new GameObject("rear_reverse_lod2"); go.transform.SetParent(parent, false); go.layer = parent.gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            RegisterLod(parent, renderer);
        }

        static void RestoreDistantSources(List<Part> parts, string id)
        {
            if (id != "galebl3h2") return;
            foreach (var p in parts) if (p.name.StartsWith("L_blink")) return;
            var targets = new List<Part>();
            foreach (var window in parts)
            {
                if (window.name != "L_reverse" || IsBulb(window)) continue;
                var centre = window.bounds.center;
                centre.x -= Mathf.Sign(centre.x) * window.bounds.size.x * .16f;
                centre.y = window.bounds.min.y + window.bounds.size.y * .67f;
                targets.Add(new Part { name = "L_blink", source = window.source,
                    bounds = new Bounds(centre, new Vector3(.10f, .12f, window.bounds.size.z)) });
            }
            // Galeb LOD2 lost the authored indicator bulb material during source decimation.
            // Empty target bounds select surviving chrome at its measured location, without creating geometry.
            parts.AddRange(targets);
        }

        static bool IsBulb(Part p) => p.bulb || (Mathf.Max(p.bounds.size.x, p.bounds.size.y) < .075f && p.bounds.size.z < .09f);

        // Some sources put the small cylindrical bulb surfaces in Lamp_Reflector instead of Lights_Reverse/Indicator.
        // Reassign their existing central triangles; never manufacture a sphere or move a vertex. This also works after LOD decimation.
        static void ExposeExistingBulbs(List<Part> parts, Vector3[] vertices, Matrix4x4 toVehicle, string id)
        {
            var added = new List<Part>();
            foreach (var cover in parts)
            {
                if ((cover.name != "L_reverse" && !cover.name.StartsWith("L_blink")) || IsBulb(cover)) continue;
                bool found = false;
                foreach (var p in parts) if (p.name == cover.name && IsBulb(p)
                    && Mathf.Sign(p.bounds.center.x) == Mathf.Sign(cover.bounds.center.x)) { found = true; break; }
                foreach (var p in added) if (p.name == cover.name
                    && Mathf.Sign(p.bounds.center.x) == Mathf.Sign(cover.bounds.center.x)) { found = true; break; }
                if (found) continue;
                var centre = cover.bounds.center;
                // Galeb's single clear window contains the rectangular indicator above the round reverse optic.
                if (id == "galebl3h2" && cover.name == "L_reverse")
                {
                    centre.x -= Mathf.Sign(centre.x) * cover.bounds.size.x * .115f;
                    centre.y = cover.bounds.min.y + cover.bounds.size.y * .23f;
                }
                float radius = Mathf.Min(.02f, Mathf.Min(cover.bounds.size.x, cover.bounds.size.y) * .3f);
                var bulb = new Part { name = cover.name, source = cover.source, bulb = true,
                    bounds = new Bounds(centre, Vector3.zero) };
                foreach (var reflector in parts)
                {
                    if (reflector.name != "Lamp_Reflector") continue;
                    var remaining = new List<int>();
                    for (int t = 0; t < reflector.triangles.Count; t += 3)
                    {
                        var q = toVehicle.MultiplyPoint3x4((vertices[reflector.triangles[t]]
                            + vertices[reflector.triangles[t + 1]] + vertices[reflector.triangles[t + 2]]) / 3f);
                        float dx = q.x - centre.x, dy = q.y - centre.y;
                        // Imported handedness can reverse depth, so use a symmetric depth neighbourhood.
                        bool inside = dx * dx + dy * dy < radius * radius && Mathf.Abs(q.z - centre.z) < cover.bounds.size.z * .5f + .12f;
                        var dst = inside ? bulb.triangles : remaining;
                        for (int j = 0; j < 3; j++)
                        {
                            int i = reflector.triangles[t + j]; dst.Add(i);
                            if (inside) bulb.bounds.Encapsulate(toVehicle.MultiplyPoint3x4(vertices[i]));
                        }
                    }
                    reflector.triangles.Clear(); reflector.triangles.AddRange(remaining);
                }
                if (bulb.triangles.Count == 0 && cover.triangles.Count == 0)
                {
                    Part nearest = null; int at = -1; float distance = .06f * .06f;
                    foreach (var reflector in parts)
                    {
                        if (reflector.name != "Lamp_Reflector") continue;
                        for (int t = 0; t < reflector.triangles.Count; t += 3)
                        {
                            var q = toVehicle.MultiplyPoint3x4((vertices[reflector.triangles[t]]
                                + vertices[reflector.triangles[t + 1]] + vertices[reflector.triangles[t + 2]]) / 3f);
                            float dx = q.x - centre.x, dy = q.y - centre.y, d = dx * dx + dy * dy;
                            if (d >= distance || Mathf.Abs(q.z - centre.z) > .2f) continue;
                            distance = d; nearest = reflector; at = t;
                        }
                    }
                    if (nearest != null)
                    {
                        for (int j = 0; j < 3; j++) bulb.triangles.Add(nearest.triangles[at + j]);
                        nearest.triangles.RemoveRange(at, 3);
                    }
                }
                // If no separate bulb survives, existing source covers keep their original lamp name and continue to glow.
                if (bulb.triangles.Count > 0) added.Add(bulb);
            }
            parts.AddRange(added);
        }

        Material FinishMaterial(Part part, string style, Material glass, bool separateBulb)
        {
            bool transparent = style == "clear" || style == "cover";
            var m = new Material(transparent ? glass : part.source) { name = style == "reflector" ? "Reflector_Red" : separateBulb ? "Rear_Cover_" + part.name : part.name };
            materials.Add(m);
            m.SetColor(Emission, Color.black); // off means no self-light; retain coloured albedo / reflected highlights
            if (transparent)
            {
                // Start from the proven glass template. Copying opaque source keywords/blend state would reintroduce the veil.
                m.SetColor(Base, new Color(.012f, .014f, .016f, style == "cover" ? .04f : .065f));
                m.SetFloat(Metal, 0); m.SetFloat(Rough, .025f); m.renderQueue = CoverQueue;
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)CullMode.Back);
            }
            else if (style == "red" || style == "reflector")
            {
                m.SetColor(Base, new Color(.28f, .0045f, .007f, 1)); m.SetFloat(Metal, 0); m.SetFloat(Rough, style == "red" ? .115f : .19f);
                m.renderQueue = InnerQueue;
                if (style == "reflector") { m.DisableKeyword("_EMISSIVE"); m.DisableKeyword("_EMISSION"); }
            }
            else if (style == "bowl" || part.name == "L_reverse")
            {
                m.SetColor(Base, new Color(.72f, .75f, .78f, 1)); m.SetFloat(Metal, style == "bowl" ? 1 : .45f);
                m.SetFloat(Rough, style == "bowl" ? .16f : .06f); m.renderQueue = InnerQueue;
            }
            else
            {
                if (part.name.StartsWith("L_blink"))
                {
                    m.SetColor(Base, new Color(.62f, .24f, .008f, 1)); m.SetFloat(Metal, .15f); m.SetFloat(Rough, .07f);
                }
                m.renderQueue = InnerQueue;
            }
            if ((style == "red" || style == "opaque") && opticsNormal)
            {
                m.SetTexture(Normal, opticsNormal); m.SetFloat(NormalScale, .4f);
                m.SetFloat("normalTexture_texCoord", 0); m.SetVector("normalTexture_ST", new Vector4(1, 1, 0, 0));
                if (opticsEmission) { m.SetTexture(EmissionMap, opticsEmission); m.SetFloat("emissiveTexture_texCoord", 0); }
            }
            return m;
        }

        void OnDestroy()
        {
            foreach (var mesh in meshes) if (mesh) Destroy(mesh);
            foreach (var material in materials) if (material) Destroy(material);
        }
    }
}
