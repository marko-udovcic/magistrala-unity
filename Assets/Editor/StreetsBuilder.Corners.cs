// Rebra u zavojima (29. 11., Gaji ≈ −3013, −5190: steps up to 0.68 m): a street turning sharply on a steep grade. The ribbon's
// cross-sections stand on the graph points (Frame: the bisector at a corner), so in a tight corner (radius under the half width)
// the quads before and after the corner overlap on the inner side, each at its own height along the street; on an 11 % grade the
// two layers are 0.3–0.7 m apart and the collider (the top one) is a ridge across the lane. Real hairpins are built flatter: here a
// corner whose layers would differ by more than 4 cm gets a plateau — the graph points within R of it (R covers the overlap, from
// the half width and the turn) take the corner's height, eased back to the graph's profile over the next 3·R (the grade there rises
// by ≤ ~half). Edge ends (nodes) never move; runs in LoadGraph, so Build streets, the Rebra check and every other reader agree.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Magistrala.EditorTools
{
    public static partial class StreetsBuilder
    {
        static int cornerPlateaus; static double cornerMax;

        static void CornerPlateaus()
        {
            cornerPlateaus = 0; cornerMax = 0;
            foreach (var e in edges)
            {
                if (e.sp == null || e.pts.Count < 3) continue;
                var P = e.pts; int n = P.Count; double hw = e.sp.halfWidth;
                // plan arc length (the heights change below)
                var s = new double[n];
                for (int i = 1; i < n; i++) s[i] = s[i - 1] + Math.Sqrt(Sq(P[i][0] - P[i - 1][0]) + Sq(P[i][2] - P[i - 1][2]));
                double L = s[n - 1];
                for (int i = 1; i < n - 1; i++)
                {
                    double ax = P[i][0] - P[i - 1][0], az = P[i][2] - P[i - 1][2], bx = P[i + 1][0] - P[i][0], bz = P[i + 1][2] - P[i][2];
                    double la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz); if (la < 1e-6 || lb < 1e-6) continue;
                    double th = Math.Acos(Math.Max(-1, Math.Min(1, (ax * bx + az * bz) / (la * lb))));
                    if (th < 25 * Math.PI / 180) continue;
                    // the inner offset lines cross before the next / previous point: overlap (radius of the turn < half width + 1 m)
                    double reach = (hw + 1) * Math.Tan(Math.Min(th, 150 * Math.PI / 180) / 2);
                    if (reach < 0.5 * Math.Min(la, lb)) continue;
                    double R = Math.Min(10, reach + 1.5), B = 3 * R;
                    // the height difference over the overlap at the local grade
                    double g = Math.Abs(P[i + 1][1] - P[i - 1][1]) / Math.Max(1e-6, la + lb);
                    if (g * 2 * reach < .04) continue;
                    double sc = s[i], yc = P[i][1];
                    double room = Math.Min(sc, L - sc); if (room < R + 2) continue; // (too close to a node: the node keeps its height)
                    double Bq = Math.Min(B, room - R - 1);
                    for (int k = 1; k < n - 1; k++)
                    {
                        double d = Math.Abs(s[k] - sc); if (d >= R + Bq) continue;
                        double w = d <= R ? 1 : 1 - Smooth((d - R) / Bq);
                        double dy = (yc - P[k][1]) * w; if (Math.Abs(dy) < 1e-4) continue;
                        var q = (double[])P[k].Clone(); q[1] += dy; P[k] = q;
                        cornerMax = Math.Max(cornerMax, Math.Abs(dy));
                    }
                    cornerPlateaus++;
                }
            }
        }
    }
}
#endif
