// The sun over Kaštela and the game's calendar (Marko 28. 11.): 1 game day = 2 real hours; the light follows the clock along the
// real sun path for 43.55° N, 16.35° E on the game's date. The game starts on Monday 20 September 2027 (a real Monday: day 0 of
// MagistralaGame is a Monday) and every game day turns the calendar one day on, so autumn comes: shorter days, a lower sun.
// Local time is CEST until the last Sunday of October, then CET (the clock in the game is the clock on the wall).
// Horizon: Kozjak (≈ 600–780 m) north of the coast and the hills past Trogir hide the low sun – a table of the terrain horizon
// (Magistrala ▸ Grafika: horizont sunca, from the DEM tiles, Resources/Vrijeme/horizont.bytes) tells when the sun is behind them.
using System;
using UnityEngine;

namespace Magistrala
{
    public static class SunPath
    {
        public const double Lat = 43.55, Lon = 16.35;
        /// day 0 of the game (one constant: a season system may drive it later)
        public static readonly DateTime Start = new DateTime(2027, 9, 20);

        static readonly string[] Months = { "siječnja", "veljače", "ožujka", "travnja", "svibnja", "lipnja", "srpnja", "kolovoza", "rujna", "listopada", "studenoga", "prosinca" };
        /// "20. rujna 2027."
        public static string Hr(DateTime d) => $"{d.Day}. {Months[d.Month - 1]}";
        public static string HrShort(DateTime d) => $"{d.Day}. {d.Month}.";

        static DateTime LastSunday(int year, int month) { var d = new DateTime(year, month, DateTime.DaysInMonth(year, month)); while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(-1); return d; }
        /// hours ahead of UTC on that local date (EU rule; the switch at 2/3 h is taken as the whole day)
        public static int UtcOffset(DateTime d) => d >= LastSunday(d.Year, 3) && d < LastSunday(d.Year, 10) ? 2 : 1;

        /// sun elevation and azimuth (degrees, azimuth from north clockwise) at a local wall-clock minute of a date (NOAA)
        public static void Sun(DateTime date, float minute, out float elev, out float azim)
        {
            double utcH = minute / 60.0 - UtcOffset(date);
            // Julian day of the moment
            double jd = date.Date.ToOADate() + 2415018.5 + utcH / 24.0, t = (jd - 2451545.0) / 36525.0;
            double L0 = (280.46646 + t * (36000.76983 + t * 0.0003032)) % 360, M = 357.52911 + t * (35999.05029 - 0.0001537 * t);
            double e = 0.016708634 - t * (0.000042037 + 0.0000001267 * t), Mr = M * Math.PI / 180;
            double C = Math.Sin(Mr) * (1.914602 - t * (0.004817 + 0.000014 * t)) + Math.Sin(2 * Mr) * (0.019993 - 0.000101 * t) + Math.Sin(3 * Mr) * 0.000289;
            double lam = L0 + C - 0.00569 - 0.00478 * Math.Sin((125.04 - 1934.136 * t) * Math.PI / 180);
            double eps0 = 23 + (26 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60) / 60;
            double eps = (eps0 + 0.00256 * Math.Cos((125.04 - 1934.136 * t) * Math.PI / 180)) * Math.PI / 180;
            double decl = Math.Asin(Math.Sin(eps) * Math.Sin(lam * Math.PI / 180));
            double y = Math.Tan(eps / 2) * Math.Tan(eps / 2), L0r = L0 * Math.PI / 180;
            double eqT = 4 * 180 / Math.PI * (y * Math.Sin(2 * L0r) - 2 * e * Math.Sin(Mr) + 4 * e * y * Math.Sin(Mr) * Math.Cos(2 * L0r) - 0.5 * y * y * Math.Sin(4 * L0r) - 1.25 * e * e * Math.Sin(2 * Mr));
            double tst = ((utcH * 60 + eqT + 4 * Lon) % 1440 + 1440) % 1440, ha = (tst / 4 - 180) * Math.PI / 180, lat = Lat * Math.PI / 180;
            double cz = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(ha);
            double zen = Math.Acos(Math.Max(-1, Math.Min(1, cz)));
            double az = Math.Atan2(Math.Sin(ha), Math.Cos(ha) * Math.Sin(lat) - Math.Tan(decl) * Math.Cos(lat)) * 180 / Math.PI + 180;
            double el = 90 - zen * 180 / Math.PI;
            // atmospheric refraction (sunrise / sunset at the apparent horizon)
            if (el > -1) el += 1.02 / Math.Tan((el + 10.3 / (el + 5.11)) * Math.PI / 180) / 60;
            elev = (float)el; azim = (float)(az % 360);
        }

        /// the minute of the day (local) when the sun crosses an elevation, rising (morning) or setting
        public static float Crossing(DateTime date, float elev, bool rising)
        {
            float a = rising ? 0 : 720, b = rising ? 720 : 1440;
            for (int i = 0; i < 40; i++) { float m = (a + b) / 2; Sun(date, m, out var e, out _); if ((e < elev) == rising) a = m; else b = m; }
            return (a + b) / 2;
        }

        /// civil night (the sun more than 6° under the horizon): night bonus, night ambience, lamps
        public static bool CivilNight(DateTime date, float minute) { Sun(date, minute, out var e, out _); return e < -6; }

        /// Unity rotation of a directional light shining from (elev, azim): Unity +z = north, +x = east
        public static Quaternion LightRotation(float elev, float azim) => Quaternion.Euler(elev, azim + 180, 0);

        // ------------------------------------------------------------------ terrain horizon (baked from the DEM)
        // horizont.bytes: "HZN1", int nx, nz, na, float x0, z0, step (Unity x / z, metres), then nx·nz·na bytes = horizon elevation
        // in 0.1° (0 … 25.5°) towards azimuth k·360/na, grid row-major (z outer)
        static byte[] hz; static int hnx, hnz, hna, hOff; static float hx0, hz0, hstep; static bool hzTried;
        public static bool HasHorizon { get { LoadHorizon(); return hz != null; } }
        static void LoadHorizon()
        {
            if (hzTried) return; hzTried = true;
            var ta = Resources.Load<TextAsset>("Vrijeme/horizont");
            if (!ta) { Debug.Log("[sunce] nema tablice horizonta (Grafika: horizont sunca)"); return; }
            var b = ta.bytes;
            if (b.Length < 28 || b[0] != 'H' || b[1] != 'Z') return;
            hnx = BitConverter.ToInt32(b, 4); hnz = BitConverter.ToInt32(b, 8); hna = BitConverter.ToInt32(b, 12);
            hx0 = BitConverter.ToSingle(b, 16); hz0 = BitConverter.ToSingle(b, 20); hstep = BitConverter.ToSingle(b, 24); hOff = 28;
            if (b.Length < hOff + hnx * hnz * hna) return;
            hz = b;
        }
        static float H(int i, int j, float a)
        {
            i = Mathf.Clamp(i, 0, hnx - 1); j = Mathf.Clamp(j, 0, hnz - 1);
            float fa = (a / 360f * hna % hna + hna) % hna; int k0 = (int)fa, k1 = (k0 + 1) % hna; float t = fa - k0;
            int o = hOff + (j * hnx + i) * hna;
            return Mathf.Lerp(hz[o + k0], hz[o + k1], t) * .1f;
        }
        /// the terrain horizon's elevation (degrees) seen from Unity (x, z) towards azimuth a; 0 without the table
        public static float Horizon(float x, float z, float azim)
        {
            LoadHorizon(); if (hz == null) return 0;
            float fx = (x - hx0) / hstep, fz = (z - hz0) / hstep; int i = Mathf.FloorToInt(fx), j = Mathf.FloorToInt(fz); float tx = fx - i, tz = fz - j;
            return Mathf.Lerp(Mathf.Lerp(H(i, j, azim), H(i + 1, j, azim), tx), Mathf.Lerp(H(i, j + 1, azim), H(i + 1, j + 1, azim), tx), tz);
        }
    }

    /// The weather of each game day (Marko 28. 11.): vedro / djelomično oblačno / oblačno / kiša, a Markov chain over the days
    /// (weather keeps for a few days, no flipping every hour) whose long-run share follows Split's climatology for the month
    /// (rainy days ≈ Sep 7, Oct 9, Nov 11–12, Dec 12 of the month; overcast more often late in autumn). Each day has one change
    /// at most: it starts with yesterday's weather and turns into its own at a seeded hour (9–18 h), over ~1.5 game hours.
    public static class WeatherPlan
    {
        public enum W { Vedro = 0, Djelomicno = 1, Oblacno = 2, Kisa = 3 }
        public static readonly string[] Names = { "vedro", "djelomično oblačno", "oblačno", "kiša" };
        // the month's share of the days: vedro, djelomično, oblačno, kiša (index = month − 1)
        static readonly float[][] Clim =
        {
            new[] { .30f, .22f, .22f, .26f }, new[] { .30f, .22f, .21f, .27f }, new[] { .32f, .24f, .17f, .27f }, new[] { .34f, .28f, .12f, .26f },
            new[] { .40f, .30f, .08f, .22f }, new[] { .52f, .30f, .04f, .14f }, new[] { .66f, .24f, .03f, .07f }, new[] { .62f, .25f, .04f, .09f },
            new[] { .48f, .27f, .08f, .17f }, new[] { .36f, .26f, .13f, .25f }, new[] { .26f, .22f, .18f, .34f }, new[] { .26f, .21f, .17f, .36f },
        };
        const float Keep = .55f; // chance a day keeps yesterday's weather (the long-run share stays the climatology)
        const int Seed = 4127;

        /// a hash of (day, salt) → 0..1 (System.Random with neighbouring seeds repeats itself)
        static double Hash(int d, int salt)
        {
            uint h = (uint)(d * 374761393 + salt * 668265263 + Seed);
            h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16; h *= 2246822519u; h ^= h >> 13;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
        static W Draw(float[] p, double r) { float a = 0; for (int i = 0; i < 4; i++) { a += p[i]; if (r < a) return (W)i; } return W.Kisa; }
        static int cacheDay = int.MinValue; static W cacheW;
        /// the weather a game day ends with (its own); day 0 and earlier days come from the climatology alone
        public static W Of(int day)
        {
            if (day == cacheDay) return cacheW;
            var date0 = SunPath.Start;
            var w = Draw(Clim[date0.Month - 1], Hash(0, 1));
            for (int d = 1; d <= day; d++)
            {
                if (Hash(d, 2) < Keep) continue;
                w = Draw(Clim[date0.AddDays(d).Month - 1], Hash(d, 3));
            }
            cacheDay = day; cacheW = w; return w;
        }
        /// the hour the weather of `day` turns from yesterday's into its own
        public static float ChangeHour(int day) => 9 + (float)Hash(day, 4) * 9;
        /// the weather at a moment: from (yesterday's), to (today's), k = 0..1 the change done
        public static void At(int day, float hour, out W from, out W to, out float k)
        {
            from = day > 0 ? Of(day - 1) : Of(day); to = Of(day);
            float h0 = ChangeHour(day);
            k = from == to ? 1 : Mathf.SmoothStep(0, 1, Mathf.Clamp01((hour - h0) / 1.5f));
        }
    }
}
