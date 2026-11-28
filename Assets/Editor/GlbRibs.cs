// "Rebra po cesti" (Marko 28. 11.): the package mag-27-11 models (old road 72–79, rivas 66–71 / 80–82) carry terraced asphalt where a
// side street meets the road: the junction editor gave the mouth's vertices heights from both surfaces (the road's and the side street's
// plane carried on into it), so the surface steps up and down by up to 0.4–0.8 m within half a metre. In the game that is a band of
// saw-tooth ridges across the road the truck bumps over, and the paint on it is chopped by the asphalt poking through (Kambelovac–
// Gomilica 75 below the gantry by Ulica fra Fulgencija Careva; Kaštel Stari riva 66: 246 m² of ridges).
// Here, on reading a model's GLB (Glb.Read, so WorldBuilder's meshes / colliders and LaneProfile see the same surface):
//   raster  the asphalt's top height on a 0.5 m grid (corners with two levels > 1.5 m apart — a ramp over a road — are left out),
//   ridges  corners bending by more than RIDGE (4 cm) against both neighbours in x or z (a steady slope or crossfall bends by ~0),
//   free    every corner within GROW (1.5 m) of a ridge, re-solved as a membrane (Laplace) between the fixed corners around it: the
//           mouth becomes a smooth ramp from the road to the side street; up to 4 passes (a ridge left at a patch's rim frees more),
//   mesh    the asphalt vertices over a free patch take the membrane's height (plan positions and triangles unchanged), their normals
//           recomputed; the model's own paint (markings) there is laid on it +1 cm.
// Our zebras / stop lines (SignsBuilder, Build signals) are draped on the colliders when built: rebuild them after Build roads.
// A model without ridges comes out bit-identical. Ridges(...) measures what is left (the check in the report).
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static class GlbRibs
    {
        public const float RIDGE = .04f, GROW = 1.5f, PAINT = .01f, CELL = .5f;
        public static readonly Dictionary<string, string> Log = new Dictionary<string, string>();

        public static void Smooth(string name, List<GlbMesh> l)
        {
            var a = l.Find(g => g.name == "asphalt"); if (a == null || a.pos == null || a.idx == null || a.idx.Length < 3) return;
            var P = a.pos; int n = P.Length, T = a.idx.Length / 3;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var p in P) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            minX -= CELL; minZ -= CELL;
            int NX = (int)Math.Ceiling((maxX - minX) / CELL) + 2, NZ = (int)Math.Ceiling((maxZ - minZ) / CELL) + 2;
            // raster corners (x0 + i·CELL, z0 + j·CELL): the asphalt's top height there (NaN off it), and the bad ones
            var H = new float[NX * NZ]; for (int i = 0; i < H.Length; i++) H[i] = float.NaN;
            var lo = new float[NX * NZ]; for (int i = 0; i < lo.Length; i++) lo[i] = float.NaN;
            for (int t = 0; t < T; t++)
            {
                var A = P[a.idx[3 * t]]; var B = P[a.idx[3 * t + 1]]; var C = P[a.idx[3 * t + 2]];
                double d = (B.z - C.z) * (A.x - C.x) + (C.x - B.x) * (A.z - C.z); if (Math.Abs(d) < 1e-12) continue;
                int i0 = (int)Math.Ceiling((Mathf.Min(A.x, Mathf.Min(B.x, C.x)) - minX) / CELL), i1 = (int)Math.Floor((Mathf.Max(A.x, Mathf.Max(B.x, C.x)) - minX) / CELL);
                int j0 = (int)Math.Ceiling((Mathf.Min(A.z, Mathf.Min(B.z, C.z)) - minZ) / CELL), j1 = (int)Math.Floor((Mathf.Max(A.z, Mathf.Max(B.z, C.z)) - minZ) / CELL);
                for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++)
                    {
                        double x = minX + i * CELL, z = minZ + j * CELL;
                        double l1 = ((B.z - C.z) * (x - C.x) + (C.x - B.x) * (z - C.z)) / d, l2 = ((C.z - A.z) * (x - C.x) + (A.x - C.x) * (z - C.z)) / d, l3 = 1 - l1 - l2;
                        if (l1 < -1e-5 || l2 < -1e-5 || l3 < -1e-5) continue;
                        float y = (float)(l1 * A.y + l2 * B.y + l3 * C.y); int k = j * NX + i;
                        if (float.IsNaN(H[k]) || y > H[k]) H[k] = y; if (float.IsNaN(lo[k]) || y < lo[k]) lo[k] = y;
                    }
            }
            // a second level over the asphalt (an underpass / ramp more than 1.5 m apart) is never touched
            for (int k = 0; k < H.Length; k++) if (!float.IsNaN(H[k]) && H[k] - lo[k] > 1.5f) H[k] = float.NaN;
            // passes: the ridge corners (a bend over RIDGE against both neighbours) grown by GROW are freed and solved as a membrane between
            // the fixed corners around them; a ridge left at a patch's rim (a noisy fixed corner) frees more in the next pass
            var Y = (float[])H.Clone(); var free = new bool[NX * NZ]; int nf = 0, g = (int)Math.Ceiling(GROW / CELL), seeds0 = 0;
            for (int pass = 0; pass < 4; pass++)
            {
                var seeds = new List<int>();
                for (int j = 1; j < NZ - 1; j++) for (int i = 1; i < NX - 1; i++) { int k = j * NX + i; if (Bend(Y, k, NX) > RIDGE) seeds.Add(k); }
                if (pass == 0) seeds0 = seeds.Count;
                if (seeds.Count == 0) break;
                int added = 0;
                foreach (int k0 in seeds)
                {
                    int i = k0 % NX, j = k0 / NX;
                    for (int dj = -g; dj <= g; dj++) for (int di = -g; di <= g; di++)
                        {
                            int ii = i + di, jj = j + dj; if (ii < 0 || jj < 0 || ii >= NX || jj >= NZ || di * di + dj * dj > g * g) continue;
                            int k = jj * NX + ii; if (!free[k] && !float.IsNaN(H[k])) { free[k] = true; nf++; added++; }
                        }
                }
                if (added == 0) break;
                var list = new List<int>(); for (int k = 0; k < Y.Length; k++) if (free[k]) list.Add(k);
                for (int it = 0; it < 3000; it++)
                {
                    float maxD = 0;
                    foreach (int k in list)
                    {
                        int i = k % NX, j = k / NX; float sum = 0; int c = 0;
                        if (i > 0 && !float.IsNaN(Y[k - 1])) { sum += Y[k - 1]; c++; }
                        if (i < NX - 1 && !float.IsNaN(Y[k + 1])) { sum += Y[k + 1]; c++; }
                        if (j > 0 && !float.IsNaN(Y[k - NX])) { sum += Y[k - NX]; c++; }
                        if (j < NZ - 1 && !float.IsNaN(Y[k + NX])) { sum += Y[k + NX]; c++; }
                        if (c == 0) continue; float v = sum / c; maxD = Mathf.Max(maxD, Math.Abs(v - Y[k])); Y[k] = v;
                    }
                    if (maxD < 2e-4f) break;
                }
            }
            if (nf == 0) { Log[name] = "0"; return; }
            // vertices on a free patch take the membrane (bilinear over the raster corners on the asphalt)
            float At(float x, float z, out bool on)
            {
                float fx = (x - minX) / CELL, fz = (z - minZ) / CELL; int i = Mathf.Clamp((int)Math.Floor(fx), 0, NX - 2), j = Mathf.Clamp((int)Math.Floor(fz), 0, NZ - 2);
                float u = fx - i, v = fz - j; float s = 0, w = 0; bool f = false;
                void Add(int k, float wk) { if (float.IsNaN(Y[k]) || wk <= 0) return; s += Y[k] * wk; w += wk; if (free[k]) f = true; }
                Add(j * NX + i, (1 - u) * (1 - v)); Add(j * NX + i + 1, u * (1 - v)); Add((j + 1) * NX + i, (1 - u) * v); Add((j + 1) * NX + i + 1, u * v);
                on = f; return w > 0 ? s / w : float.NaN;
            }
            var oldP = (Vector3[])P.Clone(); float maxMove = 0; int moved = 0;
            for (int i = 0; i < n; i++)
            {
                float y = At(P[i].x, P[i].z, out bool on); if (!on || float.IsNaN(y)) continue;
                if (Math.Abs(y - P[i].y) > 1.5f) continue; // (another level)
                maxMove = Mathf.Max(maxMove, Math.Abs(y - P[i].y)); P[i].y = y; moved++;
            }
            if (a.nrm != null)
            {
                var acc = new Vector3[n]; var mv = new bool[n]; for (int i = 0; i < n; i++) mv[i] = P[i].y != oldP[i].y;
                for (int t = 0; t < T; t++)
                {
                    int i0 = a.idx[3 * t], i1 = a.idx[3 * t + 1], i2 = a.idx[3 * t + 2]; if (!mv[i0] && !mv[i1] && !mv[i2]) continue;
                    var f = Vector3.Cross(P[i1] - P[i0], P[i2] - P[i0]); if (f.y < 0) f = -f; acc[i0] += f; acc[i1] += f; acc[i2] += f;
                }
                for (int i = 0; i < n; i++) if (mv[i] && acc[i].sqrMagnitude > 1e-12f) a.nrm[i] = acc[i].normalized;
            }
            // paint over a free patch: onto the membrane (+1 cm)
            int painted = 0; var m = l.Find(q => q.name == "markings");
            if (m != null && m.pos != null)
                for (int i = 0; i < m.pos.Length; i++)
                {
                    float y = At(m.pos[i].x, m.pos[i].z, out bool on); if (!on || float.IsNaN(y) || Math.Abs(y - m.pos[i].y) > 1.5f) continue;
                    m.pos[i].y = y + PAINT; painted++;
                }
            Log[name] = $"{seeds0} ridge corners, {nf} raster corners re-solved ({nf * CELL * CELL:F0} m²), {moved} vertices moved (max {maxMove:F2} m), {painted} paint vertices";
        }

        static float Bend(float[] H, int k, int NX)
        {
            if (float.IsNaN(H[k])) return 0; float b = 0;
            if (!float.IsNaN(H[k - 1]) && !float.IsNaN(H[k + 1])) b = Math.Max(b, Math.Abs(H[k - 1] + H[k + 1] - 2 * H[k]));
            if (!float.IsNaN(H[k - NX]) && !float.IsNaN(H[k + NX])) b = Math.Max(b, Math.Abs(H[k - NX] + H[k + NX] - 2 * H[k]));
            return b;
        }

        /// the asphalt's ridges: raster corners (0.5 m) whose height bends by more than `lim` against both neighbours in x or z (a kink a
        /// wheel feels; a steady slope or crossfall bends by ~0), and the largest bend — the check for Smooth (m², m)
        public static (double area, double max) Ridges(List<GlbMesh> l, float lim = .05f)
        {
            var a = l.Find(g => g.name == "asphalt"); if (a == null) return (0, 0);
            var P = a.pos; float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var p in P) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            int NX = (int)Math.Ceiling((maxX - minX) / CELL) + 1, NZ = (int)Math.Ceiling((maxZ - minZ) / CELL) + 1;
            var H = new float[NX * NZ]; var L = new float[NX * NZ]; for (int i = 0; i < H.Length; i++) { H[i] = float.NaN; L[i] = float.NaN; }
            for (int t = 0; t + 2 < a.idx.Length; t += 3)
            {
                var A = P[a.idx[t]]; var B = P[a.idx[t + 1]]; var C = P[a.idx[t + 2]];
                double d = (B.z - C.z) * (A.x - C.x) + (C.x - B.x) * (A.z - C.z); if (Math.Abs(d) < 1e-12) continue;
                int i0 = (int)Math.Ceiling((Mathf.Min(A.x, Mathf.Min(B.x, C.x)) - minX) / CELL), i1 = (int)Math.Floor((Mathf.Max(A.x, Mathf.Max(B.x, C.x)) - minX) / CELL);
                int j0 = (int)Math.Ceiling((Mathf.Min(A.z, Mathf.Min(B.z, C.z)) - minZ) / CELL), j1 = (int)Math.Floor((Mathf.Max(A.z, Mathf.Max(B.z, C.z)) - minZ) / CELL);
                for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++)
                    {
                        double x = minX + i * CELL, z = minZ + j * CELL;
                        double l1 = ((B.z - C.z) * (x - C.x) + (C.x - B.x) * (z - C.z)) / d, l2 = ((C.z - A.z) * (x - C.x) + (A.x - C.x) * (z - C.z)) / d, l3 = 1 - l1 - l2;
                        if (l1 < -1e-5 || l2 < -1e-5 || l3 < -1e-5) continue;
                        float y = (float)(l1 * A.y + l2 * B.y + l3 * C.y); int k = j * NX + i;
                        if (float.IsNaN(H[k]) || y > H[k]) H[k] = y; if (float.IsNaN(L[k]) || y < L[k]) L[k] = y;
                    }
            }
            int n = 0; double mx = 0;
            for (int j = 1; j < NZ - 1; j++) for (int i = 1; i < NX - 1; i++)
                {
                    int k = j * NX + i; if (float.IsNaN(H[k]) || H[k] - L[k] > 1.5f) continue;
                    float b = 0;
                    if (!float.IsNaN(H[k - 1]) && !float.IsNaN(H[k + 1]) && Math.Abs(H[k - 1] - H[k]) < 1.5f && Math.Abs(H[k + 1] - H[k]) < 1.5f) b = Math.Max(b, Math.Abs(H[k - 1] + H[k + 1] - 2 * H[k]));
                    if (!float.IsNaN(H[k - NX]) && !float.IsNaN(H[k + NX]) && Math.Abs(H[k - NX] - H[k]) < 1.5f && Math.Abs(H[k + NX] - H[k]) < 1.5f) b = Math.Max(b, Math.Abs(H[k - NX] + H[k + NX] - 2 * H[k]));
                    if (b > lim) { n++; mx = Math.Max(mx, b); }
                }
            return (n * CELL * CELL, mx);
        }
    }
}
#endif
