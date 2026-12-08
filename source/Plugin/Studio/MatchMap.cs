using System;

namespace LiveryStudio
{
    // A stretch of a view that carries every "from" point exactly onto its "to" point.
    public sealed class MatchMap
    {
        readonly P2[] anchors; readonly double[] wx, wy; double cx, cy;
        double a = 1, b, fx, fy, tx, ty, reach;

        public static MatchMap Fit(P2[] from, P2[] to) { return new MatchMap(from, to, false); }
        // No overall move, turn or size: each pair pulls only what lies within "reach" of it, and a pair with from = to holds its spot still.
        public static MatchMap Pinned(P2[] from, P2[] to, float reach) { return new MatchMap(from, to, true, reach); }

        MatchMap(P2[] from, P2[] to, bool still, double within = 0)
        {
            reach = within;
            int n = from.Length; if (n == 0 || to.Length != n) throw new ArgumentException("Pairs are needed.");
            if (!still) for (int i = 0; i < n; i++) { fx += from[i].x / n; fy += from[i].y / n; tx += to[i].x / n; ty += to[i].y / n; }
            // best move, turn and size over all pairs
            double spread = 0, dot = 0, cross = 0;
            for (int i = 0; i < n; i++)
            {
                double px = from[i].x - fx, py = from[i].y - fy, qx = to[i].x - tx, qy = to[i].y - ty;
                spread += px * px + py * py; dot += px * qx + py * qy; cross += px * qy - py * qx;
            }
            if (!still && n > 1 && spread > 1e-8) { a = dot / spread; b = cross / spread; }
            if (!still && n < 3) return;
            // what that leaves over is spread smoothly from the points themselves
            anchors = (P2[])from.Clone();
            var system = new double[n + 1, n + 3];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) system[i, j] = Pull(Distance(from[i], from[j].x, from[j].y));
                if (reach <= 0) system[i, n] = system[n, i] = 1;
                Similar(from[i].x, from[i].y, out double sx, out double sy);
                system[i, n + 1] = to[i].x - sx; system[i, n + 2] = to[i].y - sy;
            }
            if (reach > 0) system[n, n] = 1; // a pull that fades out needs no shared offset
            for (int col = 0; col <= n; col++)
            {
                int best = col; for (int row = col + 1; row <= n; row++) if (Math.Abs(system[row, col]) > Math.Abs(system[best, col])) best = row;
                if (Math.Abs(system[best, col]) < 1e-9) throw new ArgumentException("Two points are in the same place.");
                for (int k = 0; k < n + 3; k++) { double t = system[col, k]; system[col, k] = system[best, k]; system[best, k] = t; }
                for (int row = 0; row <= n; row++)
                {
                    if (row == col) continue; double f = system[row, col] / system[col, col];
                    for (int k = col; k < n + 3; k++) system[row, k] -= f * system[col, k];
                }
            }
            wx = new double[n]; wy = new double[n];
            for (int i = 0; i < n; i++) { wx[i] = system[i, n + 1] / system[i, i]; wy[i] = system[i, n + 2] / system[i, i]; }
            cx = system[n, n + 1] / system[n, n]; cy = system[n, n + 2] / system[n, n];
        }

        // Plain distance for matching; for pins a smooth falloff to nothing at "reach" (Wendland C2).
        double Pull(double d) { if (reach <= 0) return d; double t = d / reach; if (t >= 1) return 0; double u = 1 - t; u *= u; return u * u * (4 * t + 1); }
        static double Distance(P2 p, double x, double y) { double dx = p.x - x, dy = p.y - y; return Math.Sqrt(dx * dx + dy * dy); }
        void Similar(double x, double y, out double outX, out double outY) { outX = tx + a * (x - fx) - b * (y - fy); outY = ty + b * (x - fx) + a * (y - fy); }

        public P2 Apply(P2 p)
        {
            Similar(p.x, p.y, out double x, out double y);
            if (anchors != null)
            {
                x += cx; y += cy;
                for (int i = 0; i < anchors.Length; i++) { double d = Pull(Distance(anchors[i], p.x, p.y)); x += wx[i] * d; y += wy[i] * d; }
            }
            return new P2((float)x, (float)y);
        }
    }
}
