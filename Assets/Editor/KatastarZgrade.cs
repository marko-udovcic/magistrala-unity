// Ortofix (29. 11.): the orthophoto / cadastre audit's building fixes, Assets/Editor/zgrade-katastar.json (Tools/orto/ortofix.py
// from razlike.json of Tools/orto/usporedba.py; every entry checked again on the DGU DOF 2025./26. orthophoto). Additive, editor-only
// input of BuildingsFromTiles and KartaBaker (the BalkanDriver world data is not touched):
//   add[]    (like every tile house, not built within 1.5 m of a junction model's ground: 138 of 393 lie there)
//            cadastre footprints (DGU DKP zgrade) the game lacks and the photo shows (red-tile roof or a cast shadow), off the game's
//            buildings, roads and sidewalks: {id, tier 1 (>= 100 m², <= 60 m from a road) | 2, kind house|industrial, h (eave m, from
//            the neighbours: 1–3 storeys for houses, the halls' median in industrial zones), area, red, shadow, town, pts [[gx,gz],..]}
//   pomak[]  tile footprints moved onto the cadastre position (the photo's roof agrees better there): {id 'tx_tz:i', cx, cz (the
//            tile footprint's centroid: must agree within 1.5 m, else the tiles changed and the entry is ignored), dx, dz (total
//            offset from the tile points; replaces the orthophoto-roofs shift of OrthoRoofs)}
// Enabled = false: as before (A/B).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Magistrala.EditorTools
{
    public static class KatastarZgrade
    {
        public const string PATH = "Assets/Editor/zgrade-katastar.json";
        public static bool Enabled = true;

        public sealed class Add { public string id, kind; public int tier; public double h; public float red; public List<BuildingsFromTiles.Vector2d> P; public OrthoRoofs.Rec roof; public MapillaryFacades.Rec facade; }
        public sealed class Shift { public double cx, cz, dx, dz; }

        static List<Add> adds; static Dictionary<string, Shift> shifts;

        static void Load()
        {
            if (adds != null) return;
            adds = new List<Add>(); shifts = new Dictionary<string, Shift>();
            if (!File.Exists(PATH)) { Debug.LogWarning("[Magistrala] no " + PATH); return; }
            var root = MiniJson.O(MiniJson.Parse(File.ReadAllText(PATH)));
            foreach (var o in MiniJson.L(root["add"]))
            {
                var d = MiniJson.O(o); var P = new List<BuildingsFromTiles.Vector2d>();
                foreach (var p in MiniJson.L(d["pts"])) { var q = MiniJson.L(p); P.Add(new BuildingsFromTiles.Vector2d(MiniJson.D(q[0]), MiniJson.D(q[1]))); }
                if (P.Count < 3) continue;
                adds.Add(new Add { id = (string)d["id"], kind = (string)MiniJson.G(d, "kind") ?? "house", tier = (int)MiniJson.D(MiniJson.G(d, "tier") ?? 1.0),
                    h = MiniJson.D(MiniJson.G(d, "h") ?? 6.2), red = MiniJson.F(MiniJson.G(d, "red") ?? 0.0), P = P,
                    roof = RoofRec(MiniJson.G(d, "roof") as Dictionary<string, object>), facade = FacadeRec(MiniJson.G(d, "fasada") as Dictionary<string, object>, P) });
            }
            foreach (var o in MiniJson.L(root["pomak"]))
            {
                var d = MiniJson.O(o);
                shifts[(string)d["id"]] = new Shift { cx = MiniJson.D(d["cx"]), cz = MiniJson.D(d["cz"]), dx = MiniJson.D(d["dx"]), dz = MiniJson.D(d["dz"]) };
            }
        }

        /// the cadastre buildings to add (empty when off)
        public static List<Add> Adds() { if (!Enabled) return new List<Add>(); Load(); return adds; }

        /// the total offset of a tile footprint (null: not moved); (ox, oz) = its centroid before any shift
        public static Shift ShiftOf(string id, double ox, double oz)
        {
            if (!Enabled || id == null) return null;
            Load();
            return shifts.TryGetValue(id, out var s) && Math.Abs(s.cx - ox) < 1.5 && Math.Abs(s.cz - oz) < 1.5 ? s : null;
        }

        public static void Reset() { adds = null; shifts = null; nRoof = nFacade = 0; }

        // roof {cls 1 pitched | 2 flat light | 3 flat dark, decide 1 pitched | 2 flat, rgb hex}: measured on the photo, in the game's
        // palette (as zgrade-ortofoto.json); fasada {rgb linear, type, cls, shutters, conf, od (the measured neighbour), dist}: the
        // Mapillary facade of the nearest measured house (<= 150 m) — new footprints have no street-photo measurement of their own
        static OrthoRoofs.Rec RoofRec(Dictionary<string, object> r)
        {
            if (r == null || !ColorUtility.TryParseHtmlString("#" + (string)r["rgb"], out var c)) return null;
            int cls = (int)MiniJson.D(r["cls"]), decide = (int)MiniJson.D(r["decide"]);
            var rec = new OrthoRoofs.Rec { cls = cls, decide = decide };
            if (decide == 1) { rec.hasRoof = true; rec.roof = c; } else { rec.hasFlat = true; rec.flat = c; }
            return rec;
        }
        static MapillaryFacades.Rec FacadeRec(Dictionary<string, object> f, List<BuildingsFromTiles.Vector2d> P)
        {
            if (f == null) return null; var c = MiniJson.L(f["rgb"]);
            double cx = 0, cz = 0; foreach (var p in P) { cx += p.x; cz += p.z; } cx /= P.Count; cz /= P.Count;
            return new MapillaryFacades.Rec { lin = new Color(MiniJson.F(c[0]), MiniJson.F(c[1]), MiniJson.F(c[2]), 1), type = f["type"] as string, cls = f["cls"] as string,
                shutters = MiniJson.G(f, "shutters") as string, conf = MiniJson.F(f["conf"]), cx = (float)cx, cz = (float)cz };
        }
        public static int nRoof, nFacade;

        /// the roof record of an added building: the photo's measurement, else (old data) red tiles from the red share, else procedural
        public static OrthoRoofs.Rec Roof(Add a)
        {
            if (a.roof != null) { nRoof++; return a.roof; }
            if (a.kind != "house" || a.red < .35f) return null;
            double cx = 0, cz = 0; foreach (var p in a.P) { cx += p.x; cz += p.z; } cx /= a.P.Count; cz /= a.P.Count;
            float H(int k) => (float)(Math.Abs(Math.Sin(cx * (12.9898 + k) + cz * (78.233 + k)) * 43758.5453) % 1);
            return new OrthoRoofs.Rec { decide = 1, cls = 1, hasRoof = true, roof = OrthoRoofs.RoofPalette(H(1), H(2), H(3)) };
        }
    }
}
