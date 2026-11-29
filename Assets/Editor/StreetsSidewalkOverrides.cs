// Sidewalk overrides from data (Build streets, BuildEdge): per graph edge and side, intervals that replace the generator's own
// decision (built-up land, FitWidth) — Mapillary / DGU ortofoto / OSM, confirmed (BalkanDriver tools/world/mapillary/nogostupi,
// Codex 29. 11.; Mapillary contributors CC BY-SA 4.0, OpenStreetMap contributors ODbL).
//
// Files: every Assets/Editor/nogostupi-*.json, in name order (nogostupi-rucno.json = rubovi-rucno.json copied as it is). A later
// file's interval replaces what an earlier one said over its own span (a future data tier is a new file, nothing else). Schema
// (meta.schema_version 1):
//   references  { "graf:<graph.json edge id>": { points_xz: [[x, z] …] game coords, length_m } } — the fixed reference axis
//   segments    [ { id, reference_edge, s0_m, s1_m (on that axis), sides: { "L"|"R": { kind, width_m, kerb_height_m } } } ]
//   kind        none      no sidewalk, no kerb, no gravel verge on that side
//               sidewalk  kerb + footway, width_m total (kerb 0.18 m included), kerb_height_m (0.15 / 0 design values)
//               kerb_only kerb (0.18 m), no footway; kerb_height_m
//               verge     (not used yet: skipped with a warning)
//   L = −1 / R = +1 to the reference axis' direction (game x east, z south; the generator's own side sign).
// A street part is matched by its source id (a split keeps splitOf) and by projecting its centre line onto the reference axis
// (≤ 2 m, |cos| ≥ 0.8; reversed → L / R swapped); never by name or by local s. Anything not listed: the generator as before.
// D8 edges are refused (D8Plocnik / D8Rub own them).
//
// Export: "Magistrala/Sidewalks: export per edge (provjera)" writes Assets/Generated/Streets/sidewalk-export.json from the last
// Build streets — the emitted kerb / footway pieces of our streets per edge / side (s on the reference axis for the override
// edges, else the edge's own s), "none" where our ribbon is drawn without one; model GLB / model-strip sidewalks are not in it
// (missing = not checked). For BalkanDriver tools/world/mapillary/nogostupi/provjera.py --game-export.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static partial class StreetsBuilder
    {
        public static bool sidewalkOverridesOff; // (before / after comparisons only)
        class SwRef { public string key; public long id; public double[] x, z, cum; }
        class SwIv { public double s0, s1, w, k; public string kind, id; public SwIv Copy() => (SwIv)MemberwiseClone(); }
        static Dictionary<long, SwRef> swRefs = new Dictionary<long, SwRef>();
        static Dictionary<(long, int), List<SwIv>> swIvs = new Dictionary<(long, int), List<SwIv>>();
        static int swOvUsedEdges, swOvRefused, swOvClamped;

        static string LoadSidewalkOverrides()
        {
            swRefs.Clear(); swIvs.Clear(); swOvUsedEdges = swOvRefused = swOvClamped = 0;
            var files = Directory.GetFiles("Assets/Editor", "nogostupi-*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
            int n = 0, bad = 0; var warn = new List<string>();
            foreach (var f in files)
            {
                var doc = MiniJson.O(MiniJson.Parse(File.ReadAllText(f)));
                var meta = MiniJson.O(doc["meta"]);
                if ((int)MiniJson.D(meta["schema_version"]) != 1) { warn.Add($"{Path.GetFileName(f)}: schema_version ≠ 1, skipped"); continue; }
                foreach (var kv in MiniJson.O(doc["references"]))
                {
                    if (!long.TryParse(kv.Key.Replace("graf:", ""), out long id)) { warn.Add("bad reference " + kv.Key); continue; }
                    var pl = MiniJson.L(MiniJson.O(kv.Value)["points_xz"]); var r = new SwRef { key = kv.Key, id = id, x = new double[pl.Count], z = new double[pl.Count], cum = new double[pl.Count] };
                    for (int i = 0; i < pl.Count; i++) { var p = MiniJson.L(pl[i]); r.x[i] = MiniJson.D(p[0]); r.z[i] = MiniJson.D(p[1]); if (i > 0) r.cum[i] = r.cum[i - 1] + Math.Sqrt(Sq(r.x[i] - r.x[i - 1]) + Sq(r.z[i] - r.z[i - 1])); }
                    swRefs[id] = r;
                }
                foreach (var so in MiniJson.L(doc["segments"]))
                {
                    var s = MiniJson.O(so); string re = (string)s["reference_edge"];
                    if (!long.TryParse(re.Replace("graf:", ""), out long id) || !swRefs.ContainsKey(id)) { bad++; warn.Add("no reference " + re); continue; }
                    double s0 = MiniJson.D(s["s0_m"]), s1 = MiniJson.D(s["s1_m"]); if (!(s1 > s0)) { bad++; continue; }
                    foreach (var sd in MiniJson.O(s["sides"]))
                    {
                        var v = MiniJson.O(sd.Value); string kind = (string)v["kind"];
                        double Num(string k) => v.TryGetValue(k, out var o) && o != null ? MiniJson.D(o) : double.NaN;
                        var iv = new SwIv { s0 = s0, s1 = s1, kind = kind, w = Num("width_m"), k = Num("kerb_height_m"), id = (string)s["id"] };
                        bool valid = kind == "none" || (kind == "sidewalk" && iv.w >= .75 && iv.w <= 6 && iv.k >= 0 && iv.k <= .3) || (kind == "kerb_only" && iv.k >= 0 && iv.k <= .3);
                        if (!valid || (sd.Key != "L" && sd.Key != "R")) { bad++; warn.Add($"{iv.id}: {kind} {sd.Key} not usable"); continue; }
                        var key = (id, sd.Key == "L" ? -1 : 1);
                        if (!swIvs.TryGetValue(key, out var l)) swIvs[key] = l = new List<SwIv>();
                        // a later file wins over its own span (earlier intervals cut back); within a file overlaps are refused
                        var cut = new List<SwIv>();
                        foreach (var o in l)
                        {
                            if (o.s1 <= s0 || o.s0 >= s1) { cut.Add(o); continue; }
                            if (Path.GetFileName(f) == o.id.Split('\u0001')[0]) { bad++; warn.Add($"{iv.id}: overlaps {o.id}"); goto next; }
                            if (o.s0 < s0) { var a = o.Copy(); a.s1 = s0; cut.Add(a); }
                            if (o.s1 > s1) { var b = o.Copy(); b.s0 = s1; cut.Add(b); }
                        }
                        iv.id = Path.GetFileName(f) + "\u0001" + iv.id; cut.Add(iv); cut.Sort((a, b) => a.s0.CompareTo(b.s0)); swIvs[key] = cut; n++;
                        next:;
                    }
                }
            }
            // D8 / unknown ids refused (after all graph override layers: the ids the street generator really has)
            foreach (var id in swRefs.Keys.ToList())
            {
                // (the parts that really lie on the axis: a junction override's replacements include the other arms too)
                var r = swRefs[id]; var on = new List<E>(); double Lr = r.cum[r.cum.Length - 1];
                for (int ei = 0; ei < edges.Count; ei++)
                {
                    var e = edges[ei]; if (!SwFrom(e, id)) continue;
                    double st = Math.Max(.5, e.L / 40), got = 0;
                    for (double s = st / 2; s < e.L; s += st) { var p = PointAt(ei, s); if (!double.IsNaN(SwProject(r, p.x, p.z, p.tx, p.tz).s)) got += st; }
                    if (got >= Math.Min(10, e.L / 2)) on.Add(e); // (≥ 10 m or half of it along the axis: not a merge touching it)
                }
                if (on.Count == 0) warn.Add($"graf:{id}: no street part of ours on its axis (model roads only)");
                string why = on.Count == 0 ? null : on.Any(e => IsD8(e) || System.Text.RegularExpressions.Regex.IsMatch(e.rf, @"^D\s?8$")) ? "a D8 part (" + string.Join(",", on.Select(e => $"{e.id} {e.type} {e.rf}").Distinct()) + ")" : on.Any(e => e.type == "motorway") ? "motorway" : null;
                if (why != null)
                {
                    warn.Add($"graf:{id}: {why}, refused"); swRefs.Remove(id); swOvRefused++;
                    swIvs.Remove((id, -1)); swIvs.Remove((id, 1));
                }
            }
            if (sidewalkOverridesOff) { swIvs.Clear(); n = 0; } // (the axes kept: the export in the same keys)
            foreach (var w in warn) Debug.LogWarning("[nogostupi] " + w);
            return $"sidewalk overrides{(sidewalkOverridesOff ? " OFF" : "")}: {files.Count} file(s), {n} side intervals on {swRefs.Count} edges ({bad} refused entries, {swOvRefused} refused edges)";
        }

        /// the data's footway width at an asphalt edge point, narrowed to a footprint / guardrail in it (0 = under 1 m left)
        static double FitWidthTo(double ex, double ez, double rx, double rz, double want)
        {
            for (double d = .2; d <= want + .1; d += .1)
                if (Obstacle(ex + rx * d, ez + rz * d)) { swOvClamped++; double w = d - .15; return w >= Math.Min(WALK_MIN, want) ? Math.Min(want, w) : 0; }
            return want;
        }
        static long SrcId(E e) => e.splitOf >= 0 ? e.splitOf : e.id;
        /// the street part comes from graph.json edge `id`: the same id, a split of it, or a junction override's replacement of it
        static bool SwFrom(E e, long id)
        {
            if (e.id == id || e.splitOf == id || e.from?.Contains(id) == true) return true;
            if (e.splitOf >= 0 && eIdx != null && eIdx.TryGetValue(e.splitOf, out int pi) && edges[pi].from?.Contains(id) == true) return true;
            return false;
        }

        /// project (x, z) with tangent (tx, tz) onto the reference axis of `id`: reference s and the direction sign, or NaN
        static (double s, int dir, double d) SwProject(SwRef r, double x, double z, double tx, double tz, double maxD = 2.0)
        {
            double bd = maxD, bs = double.NaN; int bdir = 0;
            for (int i = 0; i + 1 < r.x.Length; i++)
            {
                double bx = r.x[i + 1] - r.x[i], bz = r.z[i + 1] - r.z[i], l2 = bx * bx + bz * bz; if (l2 < 1e-9) continue;
                double t = Math.Max(0, Math.Min(1, ((x - r.x[i]) * bx + (z - r.z[i]) * bz) / l2));
                double d = Math.Sqrt(Sq(x - r.x[i] - bx * t) + Sq(z - r.z[i] - bz * t)); if (d > bd + 1e-6) continue;
                double l = Math.Sqrt(l2), dot = (bx * tx + bz * tz) / l; if (Math.Abs(dot) < .8) continue;
                bd = d; bs = r.cum[i] + t * l; bdir = dot > 0 ? 1 : -1;
            }
            return (bs, bdir, bd);
        }

        /// the override state along one street part, side by side: boundaries in the part's own s
        class SwSide { public List<double> at = new List<double>(); public List<SwIv> iv = new List<SwIv>(); public SwIv At(double s) { int i = at.BinarySearch(s); if (i < 0) i = ~i - 1; return i < 0 ? null : iv[i]; } }
        class SwEdge { public SwSide[] side = { new SwSide(), new SwSide() }; public bool any; }
        /// the reference axes a street part may lie on
        static List<SwRef> SwRefsOf(E e) => swRefs.Values.Where(r => SwFrom(e, r.id)).ToList();
        /// a point of street part `ei` on the nearest of its reference axes (null: on none, ≤ 2 m and |cos| ≥ 0.8)
        static (SwRef r, double s, int dir)? SwMap(int ei, List<SwRef> refs, double s)
        {
            var p = PointAt(ei, s); (SwRef r, double s, int dir)? best = null; double bd = 1e9;
            foreach (var r in refs) { var m = SwProject(r, p.x, p.z, p.tx, p.tz); if (!double.IsNaN(m.s) && m.d < bd) { bd = m.d; best = (r, m.s, m.dir); } }
            return best;
        }
        // ------------------------------------------------------------------ the models' roads (StripsAlong / ShouldersAlong)
        // A model road has no graph id of its own (the models' MX.edges / junction-override lineage miss e.g. dionica-c02 ↔ graf:3069):
        // it is linked by projection only, onto the reference axes crossing the model's square, ≤ 4 m (the model's drawn road sits up
        // to ~4 m off the OSM axis, dionica-s01 ↔ graf:2864) and |cos| ≥ 0.8 (no cross street); the nearest axis wins.
        const double SW_MODEL_D = 4.0;
        static List<SwRef> SwRefsOfModel(MX m)
        {
            var o = new List<SwRef>(); var j = m.j; double pad = 40;
            foreach (var r in swRefs.Values)
                for (int i = 0; i < r.x.Length; i++)
                    if (Math.Abs(r.x[i] - j.x) < j.half + pad && Math.Abs(r.z[i] - j.z) < j.half + pad) { o.Add(r); break; }
            return o;
        }
        static (SwRef r, double s, int dir)? SwMapXZ(List<SwRef> refs, double x, double z, double tx, double tz)
        {
            (SwRef r, double s, int dir)? best = null; double bd = 1e9;
            foreach (var r in refs) { var m = SwProject(r, x, z, tx, tz, SW_MODEL_D); if (!double.IsNaN(m.s) && m.d < bd) { bd = m.d; best = (r, m.s, m.dir); } }
            return best;
        }
        static SwIv SwStateXZ(List<SwRef> refs, double x, double z, double tx, double tz, int side)
        {
            if (refs.Count == 0) return null; var mm = SwMapXZ(refs, x, z, tx, tz); if (mm == null) return null; var m = mm.Value;
            if (!swIvs.TryGetValue((m.r.id, side * m.dir), out var l)) return null;
            foreach (var iv in l) if (m.s >= iv.s0 - 1e-6 && (m.s < iv.s1 || (Math.Abs(iv.s1 - m.r.cum[m.r.cum.Length - 1]) < .01 && m.s <= iv.s1 + 1e-6))) return iv;
            return null;
        }
        // strip pieces / verified "none" samples on the model roads, already on the reference axes
        static List<(string key, string side, double s0, double s1, string kind, double w, double k, bool low)> swStrip = new List<(string, string, double, double, string, double, double, bool)>();
        static void SwStripRow(List<SwRef> refs, double ax, double az, double bx, double bz, int side, string kind, double w, double ka, double kb, double kFull)
        {
            double tx = bx - ax, tz = bz - az, l = Math.Sqrt(tx * tx + tz * tz); if (l < 1e-6) return; tx /= l; tz /= l;
            var a = SwMapXZ(refs, ax, az, tx, tz); var b = SwMapXZ(refs, bx, bz, tx, tz);
            if (a == null || b == null || a.Value.r != b.Value.r || a.Value.dir != b.Value.dir) return;
            bool low = kind != "none" && Math.Min(ka, kb) < kFull - .03;
            swStrip.Add(("graf:" + a.Value.r.id, side * a.Value.dir < 0 ? "L" : "R", Math.Min(a.Value.s, b.Value.s), Math.Max(a.Value.s, b.Value.s), kind, w, low ? Math.Min(ka, kb) : Math.Max(ka, kb), low));
        }

        static SwEdge SwFor(int ei)
        {
            var e = edges[ei]; var refs = SwRefsOf(e); if (refs.Count == 0) return null;
            var o = new SwEdge();
            SwIv State(int si, double s)
            {
                var mm = SwMap(ei, refs, s); if (mm == null) return null; var m = mm.Value; var r = m.r;
                int refSide = (si == 0 ? -1 : 1) * m.dir; // (reversed part: its left is the reference's right)
                if (!swIvs.TryGetValue((r.id, refSide), out var l)) return null;
                foreach (var iv in l) if (m.s >= iv.s0 - 1e-6 && (m.s < iv.s1 || (Math.Abs(iv.s1 - r.cum[r.cum.Length - 1]) < .01 && m.s <= iv.s1 + 1e-6))) return iv;
                return null;
            }
            double L = e.L; const double STEP = .25;
            for (int si = 0; si < 2; si++)
            {
                var sd = o.side[si]; SwIv prev = null; bool first = true;
                for (double s = 0; ; s += STEP)
                {
                    double sc = Math.Min(s, L); var cur = State(si, sc);
                    if (first || cur != prev)
                    {
                        double b = sc;
                        if (!first) { double lo = sc - STEP, hi = sc; for (int q = 0; q < 14; q++) { double m = (lo + hi) / 2; if (State(si, m) == prev) lo = m; else hi = m; } b = hi; }
                        sd.at.Add(first ? 0 : b); sd.iv.Add(cur); prev = cur; first = false;
                        if (cur != null) o.any = true;
                    }
                    if (sc >= L) break;
                }
            }
            return o.any ? o : null;
        }

        // ------------------------------------------------------------------ export of what was emitted (per edge / side)
        // (pieces recorded by BuildEdge: edge index, side index, local s range, width, kerb heights; the ribbon's drawn ranges)
        static List<(int ei, int si, double sa, double sb, double w, double ka, double kb, double kFull)> swPieces = new List<(int, int, double, double, double, double, double, double)>();
        static List<(int ei, double sa, double sb)> swRibbon = new List<(int, double, double)>();
        static void SwResetExport() { swPieces.Clear(); swRibbon.Clear(); swStrip.Clear(); }

        static string swLastExport;
        static string WriteSidewalkExport()
        {
            var inv = CultureInfo.InvariantCulture; string F(double v) => v.ToString("0.###", inv);
            var rows = new List<(string re, string side, double s0, double s1, string kind, double w, double k, bool low)>();
            var byEdge = new Dictionary<int, List<SwRef>>();
            foreach (var g in swRibbon.Select(q => q.ei).Concat(swPieces.Select(q => q.ei)).Distinct()) byEdge[g] = SwRefsOf(edges[g]);
            // to the reference axis (override edges: the piece split where it changes axis) or the part's own s
            List<(string key, double s0, double s1, int dir)> ToRef(int ei, double sa, double sb)
            {
                var e = edges[ei]; var refs = byEdge[ei]; var o = new List<(string, double, double, int)>();
                string own = e.splitOf >= 0 || e.outside || e.from != null ? $"part:{e.id}" : "graf:" + e.id;
                int n = Math.Max(1, (int)Math.Ceiling((sb - sa) / .25));
                for (int i = 0; i < n; i++)
                {
                    double a = sa + (sb - sa) * i / n, b = sa + (sb - sa) * (i + 1) / n;
                    var ma = refs.Count > 0 ? SwMap(ei, refs, a) : null; var mb = ma != null ? SwMap(ei, refs, b) : null;
                    if (ma != null && mb != null && ma.Value.r == mb.Value.r && ma.Value.dir == mb.Value.dir) o.Add(("graf:" + ma.Value.r.id, Math.Min(ma.Value.s, mb.Value.s), Math.Max(ma.Value.s, mb.Value.s), ma.Value.dir));
                    else o.Add((own, a, b, 1));
                }
                // touching sub-pieces on the same key joined
                var j = new List<(string key, double s0, double s1, int dir)>();
                foreach (var x in o)
                {
                    if (j.Count > 0) { var p = j[j.Count - 1]; if (p.key == x.Item1 && p.dir == x.Item4 && (Math.Abs(p.s1 - x.Item2) < .02 || Math.Abs(x.Item3 - p.s0) < .02)) { j[j.Count - 1] = (p.key, Math.Min(p.s0, x.Item2), Math.Max(p.s1, x.Item3), p.dir); continue; } }
                    j.Add(x);
                }
                return j;
            }
            var walk = new Dictionary<(string, string), List<(double a, double b)>>();
            foreach (var p in swPieces)
            foreach (var mv in ToRef(p.ei, p.sa, p.sb))
            {
                var m = mv; if (m.s1 - m.s0 < 1e-4) continue;
                string side = ((p.si == 0 ? -1 : 1) * m.dir) < 0 ? "L" : "R";
                bool kerbOnly = p.w <= .19; double k = Math.Max(p.ka, p.kb); bool low = Math.Min(p.ka, p.kb) < p.kFull - .03;
                rows.Add((m.key, side, m.s0, m.s1, kerbOnly ? "kerb_only" : "sidewalk", p.w, low ? Math.Min(p.ka, p.kb) : k, low));
                var wk = (m.key, side); if (!walk.TryGetValue(wk, out var wl)) walk[wk] = wl = new List<(double, double)>(); wl.Add((m.s0, m.s1));
            }
            rows.AddRange(swStrip); // (the model roads' strips: model GLB sidewalks themselves are not exported)
            // "none": the drawn ribbon minus the pieces, both sides
            foreach (var q in swRibbon)
            foreach (var mv in ToRef(q.ei, q.sa, q.sb))
            {
                var m = mv; if (m.s1 - m.s0 < 1e-4) continue;
                foreach (var side in new[] { "L", "R" })
                {
                    double a = m.s0, b = m.s1; string key = m.key;
                    var cov = walk.TryGetValue((key, side), out var wl) ? wl.Where(x => x.b > a && x.a < b).OrderBy(x => x.a).ToList() : new List<(double a, double b)>();
                    double c = a;
                    foreach (var x in cov) { if (x.a > c + 1e-4) rows.Add((key, side, c, x.a, "none", double.NaN, double.NaN, false)); c = Math.Max(c, x.b); }
                    if (b > c + 1e-4) rows.Add((key, side, c, b, "none", double.NaN, double.NaN, false));
                }
            }
            // merge touching rows of the same kind (width within 0.1 m, the same kerb), overlaps resolved first come
            var outRows = new List<string>(); int nSeg = 0;
            foreach (var grp in rows.GroupBy(r => (r.re, r.side)).OrderBy(g => g.Key.re, StringComparer.Ordinal).ThenBy(g => g.Key.side))
            {
                var l = grp.OrderBy(r => r.s0).ThenBy(r => r.kind == "none" ? 1 : 0).ToList();
                var merged = new List<(double s0, double s1, string kind, double w, double k, bool low, double wl)>();
                double end = -1;
                foreach (var r in l)
                {
                    double s0 = Math.Max(r.s0, end), s1 = r.s1; if (s1 - s0 < 1e-4) continue; end = Math.Max(end, s1);
                    if (merged.Count > 0)
                    {
                        var p = merged[merged.Count - 1];
                        bool same = p.kind == r.kind && Math.Abs(s0 - p.s1) < .02 && p.low == r.low && (r.kind == "none" || (Math.Abs(p.w - r.w) < .1 && Math.Abs(p.k - r.k) < .011));
                        if (same) { double len = s1 - s0; merged[merged.Count - 1] = (p.s0, s1, p.kind, p.kind == "none" ? p.w : (p.w * p.wl + r.w * len) / (p.wl + len), Math.Min(p.k, r.k), p.low, p.wl + len); continue; }
                    }
                    merged.Add((s0, s1, r.kind, r.w, r.k, r.low, s1 - s0));
                }
                foreach (var m in merged)
                {
                    string w = m.kind == "sidewalk" ? F(m.w) : "null", k = m.kind == "none" ? "null" : F(m.k);
                    outRows.Add($"{{\"reference_edge\":\"{grp.Key.re}\",\"side\":\"{grp.Key.side}\",\"s0_m\":{F(m.s0)},\"s1_m\":{F(m.s1)},\"kind\":\"{m.kind}\",\"width_m\":{w},\"kerb_height_m\":{k}{(m.low ? ",\"lowered_crossing\":true" : "")}}}");
                    nSeg++;
                }
            }
            var sb2 = new StringBuilder("{\"schema_version\":1,\"source\":\"Magistrala Build streets (our streets + the strips along model roads where an override applies; model GLB sidewalks not exported)\",\"overrides\":" + (sidewalkOverridesOff ? "false" : "true") + ",\"segments\":[\n");
            sb2.Append(string.Join(",\n", outRows)); sb2.Append("\n]}\n");
            Directory.CreateDirectory(OUT); var path = OUT + "/sidewalk-export.json"; File.WriteAllText(path, sb2.ToString());
            swLastExport = $"sidewalk export: {nSeg} segments → {path}";
            return swLastExport;
        }

        [MenuItem("Magistrala/Sidewalks: export per edge (provjera)")]
        public static string ExportSidewalks()
        {
            if (swRibbon.Count == 0) { var m = "sidewalk export: run Build streets first (the export is written at its end)"; Debug.LogWarning("[nogostupi] " + m); return m; }
            var s = WriteSidewalkExport(); Debug.Log("[nogostupi] " + s); return s;
        }
    }
}
