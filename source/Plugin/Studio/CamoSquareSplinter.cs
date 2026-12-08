using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    public static partial class CamoPattern
    {
        public sealed partial class Mix2
        {
            public static bool UseSquare = true;
            public static float SquareRotation;

            const int SheetCells = 96;
            static readonly float[] SheetAngles = { -.95f, -.45f, .40f, .95f, 1.42f };
            static readonly float[] SheetGoals = { .11f, .22f, .33f, .43f, .065f, .12f, .17f, .22f, .33f, .22f };

            sealed class SheetPolygon { public int Colour, Slot; public List<Point2> Outline; }

            // Square sheet in unit coordinates, generated without reference to the aircraft.
            List<SheetPolygon> MakeSheet(int sheetSeed)
            {
                var r = new PatternRandom(sheetSeed);
                int n = SheetCells; double cell = 1.0 / n;
                var field = new byte[n * n];
                var counts = new int[3]; counts[0] = n * n;
                var zoneCounts = new int[9, 3];
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) zoneCounts[ZoneOf(x, y, n), 0]++;
                var result = new List<SheetPolygon>();
                bool two = colours == 2;
                for (int slot = 0; slot < 10; slot++)
                {
                    int k = slot < 4 || slot == 8 ? 1 : 2; bool lng = slot >= 8; float goal = SheetGoals[slot];
                    if (two && k == 2) continue;
                    double bestScore = double.NegativeInfinity; List<Point2> bestPoly = null;
                    for (int tries = 0; tries < 180; tries++)
                    {
                        var poly = SheetCandidate(ref r, lng);
                        if (!Cells(poly, n, out int x0, out int x1, out int y0, out int y1, out var inside)) continue;
                        var tally = new int[3]; var zoneTally = new int[9, 3];
                        foreach (int c in inside) { int cx = c % n, cy = c / n; tally[field[c]]++; zoneTally[ZoneOf(cx, cy, n), field[c]]++; }
                        int area = tally[0] + tally[1] + tally[2];
                        double inv = 1.0 / (n * n);
                        if (area * inv < .022) continue;
                        int changed = area - tally[k];
                        if (changed * inv < .014) continue;
                        int other = tally[3 - k] * (two ? 0 : 1);
                        if (!two)
                        {
                            if (slot >= 4 && other * inv < (lng ? .012 : .009)) continue;
                            if (lng && (double)other / area < .28) continue;
                        }
                        var cov = new double[3]; var zone = new double[9, 3];
                        for (int i = 0; i < 3; i++) cov[i] = (counts[i] - (i == k ? 0 : tally[i]) + (i == k ? changed : 0)) * inv;
                        for (int z = 0; z < 9; z++) for (int i = 0; i < 3; i++) zone[z, i] = (zoneCounts[z, i] - (i == k ? 0 : zoneTally[z, i]) + (i == k ? ZoneArea(zoneTally, z) - zoneTally[z, k] : 0)) * inv;
                        double err;
                        if (two) err = Math.Abs(cov[1] - goal * 2);
                        else if (slot < 4) err = Math.Abs(cov[1] - goal);
                        else if (slot < 8) err = Math.Abs(cov[2] - goal) + .35 * Math.Abs(cov[1] - (.43 - .035 * (slot - 3)));
                        else err = Math.Abs(cov[0] - .45) + Math.Abs(cov[1] - .33) + Math.Abs(cov[2] - .22);
                        double zoneCost = 0;
                        for (int z = 0; z < 9; z++) for (int i = 0; i < 3; i++) { double d = zone[z, i] * 9 - cov[i]; zoneCost += d * d; }
                        zoneCost /= 9;
                        double score = -5 * err + .65 * other * inv + .12 * changed * inv - 1.6 * zoneCost;
                        if (lng) score += 1.0 * other * inv - .25 * tally[0] * inv;
                        if (score > bestScore) { bestScore = score; bestPoly = poly; }
                    }
                    if (bestPoly == null) continue;
                    Cells(bestPoly, n, out _, out _, out _, out _, out var paintCells);
                    foreach (int c in paintCells)
                    {
                        counts[field[c]]--; zoneCounts[ZoneOf(c % n, c / n, n), field[c]]--;
                        field[c] = (byte)k; counts[k]++; zoneCounts[ZoneOf(c % n, c / n, n), k]++;
                    }
                    int colour = k == 1 ? 1 : 2 + (result.Count % Math.Max(1, colours - 2));
                    result.Add(new SheetPolygon { Colour = Math.Min(colour, colours - 1), Slot = slot, Outline = bestPoly });
                }
                return result;
            }

            static int ZoneArea(int[,] t, int z) { return t[z, 0] + t[z, 1] + t[z, 2]; }
            static int ZoneOf(int x, int y, int n) { return Math.Min(2, x * 3 / n) * 3 + Math.Min(2, y * 3 / n); }

            static List<Point2> SheetCandidate(ref PatternRandom r, bool lng)
            {
                float angle = SheetAngles[(int)Math.Min(4, r.Next(0, 5))] + r.Next(-.22f, .22f);
                if (r.Next(0, 1) < .5f) angle += (float)Math.PI;
                float len = lng ? r.Next(.40f, .83f) : r.Next(.36f, .72f);
                float w = lng ? len / r.Next(3.0f, 5.2f) : len / r.Next(1.45f, 2.75f);
                float cx = r.Next(-.05f, 1.05f), cy = r.Next(-.05f, 1.05f);
                float tip = r.Next(-.25f, .25f) * w;
                float[] q = lng
                    ? new[] { -.52f * len, -.36f * w, -.25f * len, -.55f * w, .50f * len, tip, -.07f * len, .45f * w, -.48f * len, .40f * w }
                    : new[] { -.52f * len, -.32f * w, -.20f * len, -.54f * w, .50f * len, tip - .08f * w, .39f * len, tip + .13f * w, -.15f * len, .49f * w, -.48f * len, .31f * w };
                double c = Math.Cos(angle), s = Math.Sin(angle);
                var pts = new List<Point2>();
                for (int i = 0; i < q.Length; i += 2) pts.Add(new Point2(cx + q[i] * c - q[i + 1] * s, cy + q[i] * s + q[i + 1] * c));
                return Hull(pts);
            }

            // Cells of the unit square whose centres lie inside the convex CCW polygon.
            static bool Cells(List<Point2> poly, int n, out int x0, out int x1, out int y0, out int y1, out List<int> inside)
            {
                double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
                foreach (var p in poly) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Z); maxY = Math.Max(maxY, p.Z); }
                x0 = Math.Max(0, (int)Math.Floor(minX * n)); x1 = Math.Min(n - 1, (int)Math.Ceiling(maxX * n));
                y0 = Math.Max(0, (int)Math.Floor(minY * n)); y1 = Math.Min(n - 1, (int)Math.Ceiling(maxY * n));
                inside = new List<int>();
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double px = (x + .5) / n, py = (y + .5) / n; bool ok = true;
                        for (int i = 0; i < poly.Count && ok; i++)
                        {
                            var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                            if ((b.X - a.X) * (py - a.Z) - (b.Z - a.Z) * (px - a.X) < 0) ok = false;
                        }
                        if (ok) inside.Add(y * n + x);
                    }
                return inside.Count > 0;
            }

            public static bool AutoCrop = true;
            static readonly float[] CropOffsets = { 0, 0, -.1f, 0, .1f, 0, 0, -.1f, 0, .1f, -.1f, -.1f, .1f, -.1f, -.1f, .1f, .1f, .1f, -.2f, 0, .2f, 0, 0, -.2f, 0, .2f };
            static readonly Dictionary<long, List<SheetPolygon>> SheetCache = new Dictionary<long, List<SheetPolygon>>();

            sealed class Mapped { public int Colour; public List<Point2> Hull; public double MinX, MaxX, MinZ, MaxZ; }

            List<SheetPolygon> CachedSheet(int sheetSeed)
            {
                long key = ((long)sheetSeed << 8) | (uint)colours;
                List<SheetPolygon> sheet;
                if (SheetCache.TryGetValue(key, out sheet)) return sheet;
                if (SheetCache.Count > 24) SheetCache.Clear();
                return SheetCache[key] = MakeSheet(sheetSeed);
            }

            // Pieces are ordered by paint stage across all tiles so later stages always land on top.
            List<Mapped> MapSheet(List<SheetPolygon> sheet, SurfaceFeatures frame, double cx, double cz, double side, double cos, double sin, double dx, double dz)
            {
                double span = Math.Max(frame.Span, frame.Length);
                int reach = (int)Math.Ceiling(.75 * span * 1.42 / side) + 1;
                var list = new List<KeyValuePair<int, Mapped>>();
                for (int tj = -reach; tj <= reach; tj++)
                    for (int ti = -reach; ti <= reach; ti++)
                        foreach (var piece in sheet)
                        {
                            var outline = new List<Point2>(piece.Outline.Count);
                            double mx = 0, mz = 0;
                            foreach (var p in piece.Outline)
                            {
                                double u = (p.X - .5 + ti) * side, v = (.5 - p.Z + tj) * side;
                                var w = new Point2(cx + dx + u * cos - v * sin, cz + dz + u * sin + v * cos);
                                outline.Add(w); mx += w.X; mz += w.Z;
                            }
                            mx /= outline.Count; mz /= outline.Count;
                            double radius = 0;
                            foreach (var p in outline) radius = Math.Max(radius, Math.Sqrt((p.X - mx) * (p.X - mx) + (p.Z - mz) * (p.Z - mz)));
                            if (Math.Abs(mx - cx) > frame.Span * .5 + radius || Math.Abs(mz - cz) > frame.Length * .5 + radius) continue;
                            var hull = Hull(outline);
                            if (hull.Count < 3) continue;
                            var m = new Mapped { Colour = piece.Colour, Hull = hull, MinX = double.MaxValue, MaxX = double.MinValue, MinZ = double.MaxValue, MaxZ = double.MinValue };
                            foreach (var p in hull) { m.MinX = Math.Min(m.MinX, p.X); m.MaxX = Math.Max(m.MaxX, p.X); m.MinZ = Math.Min(m.MinZ, p.Z); m.MaxZ = Math.Max(m.MaxZ, p.Z); }
                            list.Add(new KeyValuePair<int, Mapped>(piece.Slot, m));
                        }
                var ordered = new List<Mapped>(list.Count);
                for (int slot = 0; slot < 10; slot++) foreach (var kv in list) if (kv.Key == slot) ordered.Add(kv.Value);
                return ordered;
            }

            static bool Inside(List<Point2> hull, double x, double z)
            {
                for (int i = 0; i < hull.Count; i++)
                {
                    var a = hull[i]; var b = hull[(i + 1) % hull.Count];
                    if ((b.X - a.X) * (z - a.Z) - (b.Z - a.Z) * (x - a.X) < 0) return false;
                }
                return true;
            }

            // Share error of the visible colours over the domain samples, last stencil wins.
            double CropScore(List<Mapped> pieces, float[] samples, float shift)
            {
                var counts = new int[colours]; int total = 0;
                for (int s = 0; s + 2 < samples.Length; s += 3)
                {
                    double x = samples[s], z = samples[s + 2]; int colour = 0;
                    for (int i = pieces.Count - 1; i >= 0; i--)
                    {
                        var m = pieces[i];
                        if (x < m.MinX || x > m.MaxX || z < m.MinZ || z > m.MaxZ) continue;
                        if (Inside(m.Hull, x, z)) { colour = m.Colour; break; }
                    }
                    counts[colour]++; total++;
                }
                if (total == 0) return 0;
                double sum = 0, max = 0;
                for (int k = 0; k < colours; k++) { double e = Math.Abs(counts[k] / (double)total - share[k]); sum += e; max = Math.Max(max, e); }
                return 5 * sum + 2 * max;
            }

            // Adds a few corrective shapes while any colour is more than 5 pp off its target share.
            void BalanceShares(List<Mapped> pieces, float[] points, float shift, SurfaceFeatures frame, double cx, double cz, double side, int sheetSeed)
            {
                int stride = Math.Max(1, points.Length / 3 / 3000), n = points.Length / 3 / stride;
                if (n < 50) return;
                var xs = new double[n]; var zs = new double[n]; var now = new int[n]; var counts = new int[colours];
                for (int i = 0; i < n; i++)
                {
                    xs[i] = points[i * stride * 3]; zs[i] = points[i * stride * 3 + 2];
                    for (int j = pieces.Count - 1; j >= 0; j--)
                    {
                        var m = pieces[j];
                        if (xs[i] < m.MinX || xs[i] > m.MaxX || zs[i] < m.MinZ || zs[i] > m.MaxZ || !Inside(m.Hull, xs[i], zs[i])) continue;
                        now[i] = m.Colour; break;
                    }
                    counts[now[i]]++;
                }
                var r = new PatternRandom(unchecked(sheetSeed * 7 + 3));
                for (int round = 0; round < 8; round++)
                {
                    int want = -1; double worst = .05;
                    for (int k = 0; k < colours; k++) { double deficit = share[k] - counts[k] / (double)n; if (deficit > worst) { worst = deficit; want = k; } }
                    if (want < 0) return;
                    List<Point2> bestHull = null; int[] bestCounts = null; double bestError = double.MaxValue;
                    for (int tries = 0; tries < 60; tries++)
                    {
                        var unit = SheetCandidate(ref r, r.Next(0, 1) < .3f);
                        double ux = 0, uz = 0; foreach (var p in unit) { ux += p.X; uz += p.Z; }
                        ux /= unit.Count; uz /= unit.Count;
                        double px = cx + r.Next(-.5f, .5f) * frame.Span, pz = cz + r.Next(-.5f, .5f) * frame.Length;
                        var world = new List<Point2>(unit.Count);
                        foreach (var p in unit) world.Add(new Point2(px + (p.X - ux) * side * .6, pz + (p.Z - uz) * side * .6));
                        var hull = Hull(world); if (hull.Count < 3) continue;
                        var trial = (int[])counts.Clone(); int taken = 0;
                        for (int i = 0; i < n; i++)
                            if (now[i] != want && Inside(hull, xs[i], zs[i])) { trial[now[i]]--; trial[want]++; taken++; }
                        if (taken < n * .01) continue;
                        double error = 0; for (int k = 0; k < colours; k++) error += Math.Abs(trial[k] / (double)n - share[k]);
                        if (error < bestError) { bestError = error; bestHull = hull; bestCounts = trial; }
                    }
                    if (bestHull == null) return;
                    for (int i = 0; i < n; i++) if (now[i] != want && Inside(bestHull, xs[i], zs[i])) now[i] = want;
                    counts = bestCounts;
                    var piece = new Mapped { Colour = want, Hull = bestHull, MinX = double.MaxValue, MaxX = double.MinValue, MinZ = double.MaxValue, MaxZ = double.MinValue };
                    foreach (var p in bestHull) { piece.MinX = Math.Min(piece.MinX, p.X); piece.MaxX = Math.Max(piece.MaxX, p.X); piece.MinZ = Math.Min(piece.MinZ, p.Z); piece.MaxZ = Math.Max(piece.MaxZ, p.Z); }
                    pieces.Add(piece);
                }
            }

            public static double LastAuto = 1;
            public static bool AutoSize = true;
            const double ReferenceAspect = .845;

            // Elongated craft only fill a narrow band of the square sheet, so their patches are made smaller to match.
            static double AutoSizeFactor(SurfaceFeatures frame)
            {
                double a = Math.Min(frame.Span, frame.Length) / Math.Max(Math.Max(frame.Span, frame.Length), 1e-3);
                if (!AutoSize) return 1;
                double f = Math.Max(.6, Math.Min(1, a / ReferenceAspect));
                return f > .95 ? 1 : f;
            }

            bool FitSquare(float[] points, SurfaceFeatures frame, float shift, int sheetSeed)
            {
                if (colours < 2 || points.Length < 60) return false;
                var sheet = CachedSheet(sheetSeed);
                if (sheet.Count == 0) return false;
                float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
                for (int i = 1; i < points.Length; i += 3) { bottom = Math.Min(bottom, points[i]); top = Math.Max(top, points[i]); }
                double span = Math.Max(frame.Span, frame.Length);
                if (shift == 0) LastAuto = AutoSizeFactor(frame);
                double side = 1.2 * span * Clamp(size * (float)AutoSizeFactor(frame), .3f, 3f);
                double cx = frame.Center + shift, cz = (frame.Nose + frame.Tail) * .5;
                double theta = SquareRotation * Math.PI / 180, cos = Math.Cos(theta), sin = Math.Sin(theta);
                List<Mapped> best = null;
                if (AutoCrop)
                {
                    int stride = Math.Max(1, points.Length / 3 / 768);
                    var samples = new float[(points.Length / 3 / stride) * 3];
                    for (int i = 0, o = 0; o + 2 < samples.Length; i += stride, o += 3) { samples[o] = points[i * 3]; samples[o + 1] = points[i * 3 + 1]; samples[o + 2] = points[i * 3 + 2]; }
                    double bestScore = double.MaxValue;
                    for (int c = 0; c < CropOffsets.Length / 2; c++)
                    {
                        var mapped = MapSheet(sheet, frame, cx, cz, side, cos, sin, CropOffsets[c * 2] * side, CropOffsets[c * 2 + 1] * side);
                        double score = CropScore(mapped, samples, shift) + .1 * (Math.Abs(CropOffsets[c * 2]) + Math.Abs(CropOffsets[c * 2 + 1]));
                        if (score < bestScore) { bestScore = score; best = mapped; }
                    }
                }
                else best = MapSheet(sheet, frame, cx, cz, side, cos, sin, 0, 0);
                // The approved base look (seed 108, size 75%) stays exactly as designed.
                bool baseLook = Math.Abs(size - .75f) < .001f && (sheetSeed == 108 || sheetSeed == 108 * 31 + 17);
                if (!baseLook) BalanceShares(best, points, shift, frame, cx, cz, side, sheetSeed);
                foreach (var m in best) Export(m.Hull, m.Colour, bottom, top, .12f);
                return best.Count > 0;
            }
        }
    }
}
