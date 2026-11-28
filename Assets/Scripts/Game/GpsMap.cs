// Minimap with the GPS route (web: "Navigacija po GTA-u" – a marker on the map and the yellow GPS route, no line on the road),
// drawn inside the HUD panel (TruckHud, owner's mockup hud-mockup-11-20): a rounded rectangle, heading-up, the truck as a white
// arrow low in the middle, the graph's roads in grey (main roads wider), the sea in dark blue (GameWorld.seaBits, baked by
// GameDataBuilder.BakeSea), the route in yellow, the target as an orange dot (on the edge when it is further away).
// Owner's mockup 2026-11-28 (HUD 3D): the real buildings around the truck as light-grey blocks with a darker extruded side
// towards the bottom-right (oblique pseudo-3D, the roof shifted up-left by the eave height, capped so tall ones do not cover
// the road), the route as a bold double yellow line. The buildings come from MiniZgrade (KartaBaker, the full map's footprints
// with heights); those near the truck are cached with the roads, each frame the visible ones are sorted back to front and drawn
// in the roads' GL batch (base, the sides facing the viewer, the roof, its outline).
// Drawn with GL into a small RenderTexture (MSAA 4×) in LateUpdate: two SetPass calls (sea texture, then every road / route
// quad in one GL batch), the panel then shows the texture as one rounded quad. The polylines are still simplified first
// (Douglas-Peucker, SIMPLIFY m) and cached around the truck: the graph's points are 3–4 m apart, ~2200 segments within the
// cache radius at Lukšić; simplified a few hundred. The zoom eases out with speed (more road ahead on the D8).
using System.Collections.Generic;
using UnityEngine;

namespace Magistrala.Game
{
    public class GpsMap : MonoBehaviour
    {
        /// map scale in 1080 p pixels per metre: standing / at 70 km/h
        public float pxPerMetreSlow = 1.8f, pxPerMetreFast = 1.0f;
        /// the roofs' shift per metre of height (fraction of the map scale) and the height cap (m)
        public float heightScale = 0.8f, heightCap = 14f;
        /// the truck's place in the map, fraction of its height from the top
        public float truckAt = 0.68f;
        MagistralaGame g;
        readonly List<(Vector2 a, Vector2 b, bool major)> roads = new List<(Vector2, Vector2, bool)>();
        Vector3 cachedAt = new Vector3(1e9f, 0, 0);
        const float SIMPLIFY = 1.2f, CACHE_R = 650, RECACHE = 180;
        readonly List<Vector2> line = new List<Vector2>(), routeLine = new List<Vector2>();
        List<Vector3> routeOf; int routeN = -1;
        RenderTexture rt; Material mat; Texture2D sea;
        MiniZgrade bld; bool bldTried;
        // cached buildings near the truck (indices into bld) with their radius; per frame the visible ones and their sort keys
        readonly List<int> near = new List<int>(); readonly List<float> nearR = new List<float>();
        int[] stamp; int stampGen;
        int[] vis = new int[256]; float[] visKey = new float[256]; Vector2[] sp = new Vector2[64];
        int wantW, wantH; float zoom = -1;
        public int Segments => roads.Count;

        // measured in the player: IMGUI shows this half-float texture's values gamma-encoded twice (land written as Color.linear
        // came out 133 instead of 60 / 255), so the colours go in linearised twice
        static Color L(Color c) { if (QualitySettings.activeColorSpace != ColorSpace.Linear) return c; var l = c.linear.linear; l.a = c.a; return l; }
        // (set in Start, not as static initialisers: those run in the component's constructor, where development players throw
        // on QualitySettings — the type initialiser failed and every frame logged an exception)
        static Color Land, SeaC, Minor, Major, Route, RouteGap, Ink, Accent, Roof, RoofEdge, SideDark, SideLight;
        static readonly Color Shade = new Color(0, 0, 0, 0.55f);

        void Start()
        {
            g = GetComponent<MagistralaGame>();
            Land = L(new Color(0.36f, 0.355f, 0.345f, 1)); SeaC = L(new Color(0.3f, 0.4f, 0.45f, 1));
            Minor = L(new Color(0.58f, 0.575f, 0.57f, 1)); Major = L(new Color(0.75f, 0.745f, 0.74f, 1));
            Route = L(new Color(0.96f, 0.76f, 0.05f, 1)); RouteGap = L(new Color(0.3f, 0.3f, 0.3f, 1)); Ink = L(HudStyle.Ink); Accent = L(HudStyle.Accent);
            Roof = L(new Color(0.7f, 0.7f, 0.7f, 1)); RoofEdge = L(new Color(0.86f, 0.86f, 0.86f, 1));
            SideDark = L(new Color(0.12f, 0.12f, 0.125f, 1)); SideLight = L(new Color(0.2f, 0.2f, 0.205f, 1));
        }

        /// the panel asks for a map of w × h screen pixels; returns last frame's picture (null before the first)
        public Texture Picture(int w, int h) { wantW = w; wantH = h; return rt; }

        void OnDestroy() { if (rt) { rt.Release(); Destroy(rt); } if (sea) Destroy(sea); if (mat) Destroy(mat); }

        void CacheRoads(Vector3 at)
        {
            cachedAt = at; roads.Clear();
            var w = g.World; float r2 = CACHE_R * CACHE_R;
            foreach (var e in w.edges)
            {
                if (e.closed) continue;
                // quick reject: both ends and the middle far away
                Vector3 p0 = w.pts[e.p0], p1 = w.pts[e.p0 + e.pn - 1], pm = w.pts[e.p0 + e.pn / 2];
                float lim = CACHE_R + e.length * 0.5f;
                if (Flat2(p0, at) > lim * lim && Flat2(p1, at) > lim * lim && Flat2(pm, at) > lim * lim) continue;
                bool major = e.lanes >= 2 || e.road == "D8" || e.name.StartsWith("Cesta pape");
                line.Clear();
                for (int k = 0; k < e.pn; k++) { Vector3 a = w.pts[e.p0 + k]; line.Add(new Vector2(a.x, a.z)); }
                Simplify(line);
                for (int k = 0; k + 1 < line.Count; k++)
                {
                    Vector2 a = line[k], b = line[k + 1];
                    if ((new Vector2(a.x - at.x, a.y - at.z)).sqrMagnitude > r2 && (new Vector2(b.x - at.x, b.y - at.z)).sqrMagnitude > r2) continue;
                    roads.Add((a, b, major));
                }
            }
            // the main roads last: drawn over the side streets
            roads.Sort((x, y) => x.major.CompareTo(y.major));
            CacheBuildings(at);
        }

        void CacheBuildings(Vector3 at)
        {
            near.Clear(); nearR.Clear();
            if (!bldTried) { bldTried = true; bld = Resources.Load<MiniZgrade>(MiniZgrade.ResourcePath); if (!bld) Debug.LogWarning("[gps] no Resources/MiniZgrade — run Magistrala/Karta: zgrade za minimapu"); }
            if (!bld || bld.Count == 0) return;
            if (stamp == null || stamp.Length != bld.Count) stamp = new int[bld.Count];
            stampGen++;
            int i0 = Mathf.Max(0, Mathf.FloorToInt((at.x - CACHE_R - bld.origin.x) / bld.cell)), i1 = Mathf.Min(bld.gw - 1, Mathf.FloorToInt((at.x + CACHE_R - bld.origin.x) / bld.cell));
            int j0 = Mathf.Max(0, Mathf.FloorToInt((at.z - CACHE_R - bld.origin.y) / bld.cell)), j1 = Mathf.Min(bld.gh - 1, Mathf.FloorToInt((at.z + CACHE_R - bld.origin.y) / bld.cell));
            float r2 = CACHE_R * CACHE_R;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int cI = j * bld.gw + i;
                    for (int k = bld.cellStart[cI]; k < bld.cellStart[cI + 1]; k++)
                    {
                        int b = bld.cellItems[k]; if (stamp[b] == stampGen) continue; stamp[b] = stampGen;
                        Vector2 c = bld.c[b]; float dx = c.x - at.x, dz = c.y - at.z;
                        if (dx * dx + dz * dz > r2) continue;
                        float r = 0; for (int q = bld.start[b]; q < bld.start[b + 1]; q++) r = Mathf.Max(r, (bld.pts[q] - c).sqrMagnitude);
                        near.Add(b); nearR.Add(Mathf.Sqrt(r));
                    }
                }
        }
        static float Flat2(Vector3 p, Vector3 q) { float dx = p.x - q.x, dz = p.z - q.z; return dx * dx + dz * dz; }

        /// Douglas-Peucker in place: the points within SIMPLIFY m of the kept line are dropped
        static readonly Stack<(int, int)> dpStack = new Stack<(int, int)>();
        static readonly List<bool> dpKeep = new List<bool>();
        static void Simplify(List<Vector2> p)
        {
            if (p.Count < 3) return;
            dpKeep.Clear(); for (int i = 0; i < p.Count; i++) dpKeep.Add(false);
            dpKeep[0] = dpKeep[p.Count - 1] = true; dpStack.Clear(); dpStack.Push((0, p.Count - 1));
            while (dpStack.Count > 0)
            {
                var (i0, i1) = dpStack.Pop(); if (i1 - i0 < 2) continue;
                Vector2 a = p[i0], d = p[i1] - a; float L = d.magnitude, bd = SIMPLIFY; int bi = -1;
                for (int i = i0 + 1; i < i1; i++)
                {
                    float dist = L < 1e-4f ? (p[i] - a).magnitude : Mathf.Abs(d.x * (p[i].y - a.y) - d.y * (p[i].x - a.x)) / L;
                    if (dist > bd) { bd = dist; bi = i; }
                }
                if (bi >= 0) { dpKeep[bi] = true; dpStack.Push((i0, bi)); dpStack.Push((bi, i1)); }
            }
            int n = 0; for (int i = 0; i < p.Count; i++) if (dpKeep[i]) p[n++] = p[i];
            p.RemoveRange(n, p.Count - n);
        }

        /// the sea mask as a texture (white, alpha = sea), bilinear: soft coast at any zoom
        void BuildSea()
        {
            var w = g.World;
            if (w.seaW <= 0 || w.seaH <= 0 || w.seaBits == null || w.seaBits.Length == 0) return;
            sea = new Texture2D(w.seaW, w.seaH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "minimap sea" };
            var px = new Color32[w.seaW * w.seaH];
            for (int j = 0; j < w.seaH; j++) for (int i = 0; i < w.seaW; i++) px[j * w.seaW + i] = new Color32(255, 255, 255, w.SeaAt(i, j) ? (byte)255 : (byte)0);
            sea.SetPixels32(px); sea.Apply(false, true);
        }

        void LateUpdate()
        {
            if (GpuSwitches.NoHud || WorldMap.IsOpen || wantW < 8 || wantH < 8 || g == null || !g.Truck || g.World == null) return;
            if (!mat)
            {
                var sh = Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
                mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                BuildSea();
            }
            if (!rt || rt.width != wantW || rt.height != wantH)
            {
                if (rt) { rt.Release(); Destroy(rt); }
                // half floats, linear: the colours go in linearised (L) and keep their precision in the dark tones
                rt = new RenderTexture(wantW, wantH, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = 4, name = "minimap", filterMode = FilterMode.Bilinear };
                rt.Create();
            }
            Vector3 tp = g.TruckCentre();
            if ((new Vector2(tp.x - cachedAt.x, tp.z - cachedAt.z)).magnitude > RECACHE) CacheRoads(tp);
            var route = g.Route;
            if (route != routeOf || (route != null && route.Count != routeN))
            {
                routeOf = route; routeN = route?.Count ?? -1; routeLine.Clear();
                if (route != null) { foreach (var q in route) routeLine.Add(new Vector2(q.x, q.z)); Simplify(routeLine); }
            }
            float k = wantH / 262f; // the panel's map is 262 px high at 1080 p: pixel sizes below are 1080 p pixels
            float kmh = g.Truck.SpeedKmh, target = Mathf.Lerp(pxPerMetreSlow, pxPerMetreFast, Mathf.InverseLerp(20, 70, kmh));
            zoom = zoom < 0 ? target : Mathf.Lerp(zoom, target, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 0.8f));
            float sc = zoom * k;
            Vector3 f = g.Truck.transform.forward; float yaw = Mathf.Atan2(f.x, f.z);
            float cs = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
            Vector2 C = new Vector2(wantW * 0.5f, wantH * truckAt);
            // world (x, z) → map pixels (y down), heading up
            Vector2 S(Vector2 p) { float dx = p.x - tp.x, dz = p.y - tp.z; float rx = dx * cs - dz * sn, rz = dx * sn + dz * cs; return C + new Vector2(rx, -rz) * sc; }
            Vector2 Wd(Vector2 m) { Vector2 d = (m - C) / sc; float rx = d.x, rz = -d.y; return new Vector2(tp.x + rx * cs + rz * sn, tp.z - rx * sn + rz * cs); }

            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.PushMatrix(); GL.LoadPixelMatrix(0, wantW, wantH, 0);
            GL.Clear(false, true, Land);
            // the sea: one quad, the texture coordinates of the map's corners
            if (sea)
            {
                var w = g.World;
                mat.mainTexture = sea; mat.SetPass(0);
                GL.Begin(GL.QUADS); GL.Color(SeaC);
                void V(float x, float y) { var p = Wd(new Vector2(x, y)); GL.TexCoord2((p.x - w.seaOrigin.x) / (w.seaW * w.seaCell), (p.y - w.seaOrigin.y) / (w.seaH * w.seaCell)); GL.Vertex3(x, y, 0); }
                V(0, 0); V(wantW, 0); V(wantW, wantH); V(0, wantH);
                GL.End();
            }
            mat.mainTexture = Texture2D.whiteTexture; mat.SetPass(0);
            GL.Begin(GL.QUADS);
            float pad = 12 * k; Rect view = new Rect(-pad, -pad, wantW + 2 * pad, wantH + 2 * pad);
            foreach (var (a, b, major) in roads)
            {
                Vector2 p = S(a), q = S(b);
                if (Mathf.Max(p.x, q.x) < view.xMin || Mathf.Min(p.x, q.x) > view.xMax || Mathf.Max(p.y, q.y) < view.yMin || Mathf.Min(p.y, q.y) > view.yMax) continue;
                Seg(p, q, (major ? 5.5f : 3.2f) * k, major ? Major : Minor);
            }
            GL.End();
            GL.Begin(GL.TRIANGLES);
            DrawBuildings(tp, cs, sn, C, sc, k, view);
            GL.End();
            // the route: a bold yellow band with a dark centre stripe (double line), round joins
            for (int pass = 0; pass < 2; pass++)
            {
                float rw = pass == 0 ? 15f * k : 3.6f * k; Color rc = pass == 0 ? Route : RouteGap;
                GL.Begin(GL.QUADS);
                for (int i = 0; i + 1 < routeLine.Count; i++)
                {
                    Vector2 p = S(routeLine[i]), q = S(routeLine[i + 1]);
                    if (Mathf.Max(p.x, q.x) < view.xMin || Mathf.Min(p.x, q.x) > view.xMax || Mathf.Max(p.y, q.y) < view.yMin || Mathf.Min(p.y, q.y) > view.yMax) continue;
                    Seg(p, q, rw, rc, 0);
                }
                GL.End();
                GL.Begin(GL.TRIANGLES);
                for (int i = 1; i + 1 < routeLine.Count; i++) { var p = S(routeLine[i]); if (view.Contains(p)) Disc(p, rw * 0.5f, rc, 12); }
                GL.End();
            }
            GL.Begin(GL.TRIANGLES);
            if (g.Target is Vector3 t)
            {
                Vector2 p = S(new Vector2(t.x, t.z)), d = p - C;
                // further away: on the map's edge, towards the target
                float m = 10 * k, f1 = 1;
                if (d.x > 1e-3f) f1 = Mathf.Min(f1, (wantW - m - C.x) / d.x); else if (d.x < -1e-3f) f1 = Mathf.Min(f1, (m - C.x) / d.x);
                if (d.y > 1e-3f) f1 = Mathf.Min(f1, (wantH - m - C.y) / d.y); else if (d.y < -1e-3f) f1 = Mathf.Min(f1, (m - C.y) / d.y);
                p = C + d * Mathf.Max(0, f1);
                Disc(p, 9.5f * k, Ink, 20); Disc(p, 7.5f * k, Accent, 20);
            }
            // the truck: a white arrow (notched) on a dark outline
            Arrow(C, 17f * k, Shade, 1.25f);
            Arrow(C, 17f * k, Color.white, 1f);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = prev;
        }

        /// the visible cached buildings, back to front (the viewer sits bottom-right): per building its footprint and the sides
        /// facing the viewer in the side colours, then the roof shifted up-left by its (capped) height, then the roof's outline
        void DrawBuildings(Vector3 tp, float cs, float sn, Vector2 C, float sc, float k, Rect view)
        {
            if (!bld || near.Count == 0) return;
            // the roof's shift per metre of height in map pixels (up and a little left) and the viewer's direction
            Vector2 up = new Vector2(-0.42f, -0.91f) * (heightScale * sc), toViewer = new Vector2(0.42f, 0.91f);
            float maxShift = heightCap * up.magnitude;
            int n = 0;
            for (int i = 0; i < near.Count; i++)
            {
                int b = near[i]; Vector2 c = bld.c[b];
                float dx = c.x - tp.x, dz = c.y - tp.z, rx = dx * cs - dz * sn, rz = dx * sn + dz * cs;
                float x = C.x + rx * sc, y = C.y - rz * sc, r = nearR[i] * sc + maxShift;
                if (x + r < view.xMin || x - r > view.xMax || y + r < view.yMin || y - r > view.yMax) continue;
                if (n == vis.Length) { System.Array.Resize(ref vis, n * 2); System.Array.Resize(ref visKey, n * 2); }
                vis[n] = b; visKey[n] = x * toViewer.x + y * toViewer.y; n++;
            }
            System.Array.Sort(visKey, vis, 0, n);
            float ew = Mathf.Max(1f, 1.1f * k);
            for (int v = 0; v < n; v++)
            {
                int b = vis[v], p0 = bld.start[b], pn = bld.start[b + 1] - p0;
                if (sp.Length < pn) sp = new Vector2[Mathf.NextPowerOfTwo(pn)];
                float area = 0;
                for (int q = 0; q < pn; q++)
                {
                    Vector2 w = bld.pts[p0 + q]; float dx = w.x - tp.x, dz = w.y - tp.z, rx = dx * cs - dz * sn, rz = dx * sn + dz * cs;
                    sp[q] = new Vector2(C.x + rx * sc, C.y - rz * sc);
                }
                for (int q = 0; q < pn; q++) { Vector2 a = sp[q], d = sp[(q + 1) % pn]; area += a.x * d.y - d.x * a.y; }
                Vector2 o = up * Mathf.Min(bld.h[b], heightCap);
                int t0 = bld.triStart[b], t1 = bld.triStart[b + 1];
                // the footprint (closes the block where no side covers it)
                GL.Color(SideDark);
                for (int t = t0; t < t1; t++) { var a = sp[bld.tris[t] - p0]; GL.Vertex3(a.x, a.y, 0); }
                // the sides facing the viewer: the ones facing right a little lighter
                for (int q = 0; q < pn; q++)
                {
                    Vector2 a = sp[q], d = sp[(q + 1) % pn], e = d - a;
                    Vector2 nrm = area > 0 ? new Vector2(e.y, -e.x) : new Vector2(-e.y, e.x);
                    float len = nrm.magnitude; if (len < 1e-4f) continue; nrm /= len;
                    if (nrm.x * toViewer.x + nrm.y * toViewer.y <= 0) continue;
                    GL.Color(Color.Lerp(SideDark, SideLight, Mathf.Clamp01(nrm.x)));
                    Vector2 a2 = a + o, d2 = d + o;
                    GL.Vertex3(a.x, a.y, 0); GL.Vertex3(d.x, d.y, 0); GL.Vertex3(d2.x, d2.y, 0);
                    GL.Vertex3(a.x, a.y, 0); GL.Vertex3(d2.x, d2.y, 0); GL.Vertex3(a2.x, a2.y, 0);
                }
                GL.Color(Roof);
                for (int t = t0; t < t1; t++) { var a = sp[bld.tris[t] - p0] + o; GL.Vertex3(a.x, a.y, 0); }
                // the roof's thin light outline, inside the roof
                GL.Color(RoofEdge);
                for (int q = 0; q < pn; q++)
                {
                    Vector2 a = sp[q] + o, d = sp[(q + 1) % pn] + o, e = d - a; float len = e.magnitude; if (len < 1e-3f) continue;
                    Vector2 nrm = (area > 0 ? new Vector2(-e.y, e.x) : new Vector2(e.y, -e.x)) * (ew / len); // inwards
                    GL.Vertex3(a.x, a.y, 0); GL.Vertex3(d.x, d.y, 0); GL.Vertex3(d.x + nrm.x, d.y + nrm.y, 0);
                    GL.Vertex3(a.x, a.y, 0); GL.Vertex3(d.x + nrm.x, d.y + nrm.y, 0); GL.Vertex3(a.x + nrm.x, a.y + nrm.y, 0);
                }
            }
        }

        static void Seg(Vector2 a, Vector2 b, float w, Color c, float ext = 0.3f)
        {
            Vector2 d = b - a; float L = d.magnitude; if (L < 1e-3f) return;
            d /= L; Vector2 n = new Vector2(-d.y, d.x) * (w * 0.5f); a -= d * (w * ext); b += d * (w * ext);
            GL.Color(c);
            GL.Vertex3(a.x + n.x, a.y + n.y, 0); GL.Vertex3(b.x + n.x, b.y + n.y, 0); GL.Vertex3(b.x - n.x, b.y - n.y, 0); GL.Vertex3(a.x - n.x, a.y - n.y, 0);
        }
        static void Disc(Vector2 c, float r, Color col, int n)
        {
            GL.Color(col);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2 / n, a1 = (i + 1) * Mathf.PI * 2 / n;
                GL.Vertex3(c.x, c.y, 0); GL.Vertex3(c.x + Mathf.Cos(a0) * r, c.y + Mathf.Sin(a0) * r, 0); GL.Vertex3(c.x + Mathf.Cos(a1) * r, c.y + Mathf.Sin(a1) * r, 0);
            }
        }
        /// navigation arrow pointing up: tip, two wings, a notch at the back
        static void Arrow(Vector2 c, float s, Color col, float grow)
        {
            s *= grow;
            Vector2 tip = c + new Vector2(0, -s), l = c + new Vector2(-0.72f * s, 0.75f * s), r = c + new Vector2(0.72f * s, 0.75f * s), notch = c + new Vector2(0, 0.38f * s);
            GL.Color(col);
            GL.Vertex3(tip.x, tip.y, 0); GL.Vertex3(r.x, r.y, 0); GL.Vertex3(notch.x, notch.y, 0);
            GL.Vertex3(tip.x, tip.y, 0); GL.Vertex3(notch.x, notch.y, 0); GL.Vertex3(l.x, l.y, 0);
        }
    }
}
