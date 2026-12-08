using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    public static partial class CamoPattern
    {
        public sealed partial class Mix2
        {
            // Splinter built from a few large overlapping convex fields, then tapered wedges laid across their boundaries.
            public static bool UseLayered = true;

            struct Spec { public double X, Z, Theta, Length, Width, Tip, Side, Widest, Rear, Skew; public bool Pointed; }

            sealed class Layer
            {
                public Spec Spec; public CamoShape Shape; public int[] Hits; public int Colour; public bool Overlay;
            }

            sealed class Grid
            {
                public readonly float[] P; public readonly int N, Cols, Rows; public readonly float MinX, MinZ, Cell, MinY, MaxY;
                readonly int[] start, order;
                public Grid(float[] points, float cell)
                {
                    P = points; N = points.Length / 3; Cell = cell;
                    float minX = float.MaxValue, minZ = minX, maxX = float.MinValue, maxZ = maxX, minY = minX, maxY = maxX;
                    for (int i = 0; i < N; i++)
                    {
                        minX = Math.Min(minX, P[i * 3]); maxX = Math.Max(maxX, P[i * 3]);
                        minY = Math.Min(minY, P[i * 3 + 1]); maxY = Math.Max(maxY, P[i * 3 + 1]);
                        minZ = Math.Min(minZ, P[i * 3 + 2]); maxZ = Math.Max(maxZ, P[i * 3 + 2]);
                    }
                    MinX = minX; MinZ = minZ; MinY = minY; MaxY = maxY;
                    Cols = (int)((maxX - minX) / cell) + 1; Rows = (int)((maxZ - minZ) / cell) + 1;
                    start = new int[Cols * Rows + 1]; order = new int[N];
                    for (int i = 0; i < N; i++) start[Slot(P[i * 3], P[i * 3 + 2]) + 1]++;
                    for (int c = 0; c < Cols * Rows; c++) start[c + 1] += start[c];
                    var fill = new int[Cols * Rows];
                    for (int i = 0; i < N; i++) { int c = Slot(P[i * 3], P[i * 3 + 2]); order[start[c] + fill[c]++] = i; }
                }
                int Slot(float x, float z) { return Math.Min(Rows - 1, (int)((z - MinZ) / Cell)) * Cols + Math.Min(Cols - 1, (int)((x - MinX) / Cell)); }
                public int Gather(CamoShape s, int[] buffer)
                {
                    int count = 0;
                    int c0 = Math.Max(0, (int)((s.X - s.Reach - MinX) / Cell)), c1 = Math.Min(Cols - 1, (int)((s.X + s.Reach - MinX) / Cell));
                    int r0 = Math.Max(0, (int)((s.Z - s.Reach - MinZ) / Cell)), r1 = Math.Min(Rows - 1, (int)((s.Z + s.Reach - MinZ) / Cell));
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++)
                            for (int k = start[r * Cols + c]; k < start[r * Cols + c + 1]; k++)
                            {
                                int i = order[k];
                                if (s.Contains(P[i * 3], P[i * 3 + 1], P[i * 3 + 2])) buffer[count++] = i;
                            }
                    return count;
                }
                // Samples in the cells around a point, for neighbour searches.
                public void Near(float x, float z, float radius, List<int> into)
                {
                    int c0 = Math.Max(0, (int)((x - radius - MinX) / Cell)), c1 = Math.Min(Cols - 1, (int)((x + radius - MinX) / Cell));
                    int r0 = Math.Max(0, (int)((z - radius - MinZ) / Cell)), r1 = Math.Min(Rows - 1, (int)((z + radius - MinZ) / Cell));
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++)
                            for (int k = start[r * Cols + c]; k < start[r * Cols + c + 1]; k++)
                            {
                                int i = order[k];
                                float dx = P[i * 3] - x, dz = P[i * 3 + 2] - z;
                                if (dx * dx + dz * dz <= radius * radius) into.Add(i);
                            }
                }
            }

            sealed class Paint
            {
                public byte[] Col; public int[] Count; public List<Layer> Layers = new List<Layer>(); public double Cost; public bool Crosses;
                public Paint Copy()
                {
                    return new Paint { Col = (byte[])Col.Clone(), Count = (int[])Count.Clone(), Layers = new List<Layer>(Layers), Cost = Cost, Crosses = Crosses };
                }
                public void Apply(Layer l)
                {
                    foreach (int i in l.Hits) { int old = Col[i]; if (old != l.Colour) { Count[old]--; Count[l.Colour]++; Col[i] = (byte)l.Colour; } }
                    Layers.Add(l);
                }
            }

            bool FitLayered(float[] points, SurfaceFeatures shape, float shift, int seed)
            {
                int n = points.Length / 3; if (n < 200 || colours < 2) return false;
                float width = Math.Max(.08f, shape.BandWidth * size);
                var grid = new Grid(points, Math.Max(.12f, width * .25f));
                var buffer = new int[n];
                var zone = ZonesOf(points, shape, out int zones);
                var final = (float[])share.Clone();
                var provisional = (float[])share.Clone();
                provisional[0] = Math.Min(.97f, share[0] + .03f);
                for (int k = 1; k < colours; k++) provisional[k] = share[k] * (1 - provisional[0]) / Math.Max(1e-4f, 1 - share[0]);
                Paint best = null; double bestCost = double.MaxValue;
                for (int restart = 0; restart < 3; restart++)
                {
                    var anchors = new PatternRandom(seed * 7 + restart * 101 + 1);
                    var geometry = new PatternRandom(seed * 13 + restart * 211 + 2);
                    var overlays = new PatternRandom(seed * 17 + restart * 307 + 3);
                    var done = new List<Paint>();
                    var beam = new List<Paint> { new Paint { Col = new byte[n], Count = Counts(n) } };
                    for (int stage = 0; stage < 12 && beam.Count > 0; stage++)
                    {
                        var options = new List<KeyValuePair<double, KeyValuePair<Paint, Layer>>>();
                        foreach (var state in beam)
                        {
                            for (int p = 0; p < 40; p++)
                            {
                                var layer = ProposePrimary(grid, shape, zone, zones, state, width, stage, p, ref anchors, ref geometry);
                                if (layer == null) continue;
                                int hits = grid.Gather(layer.Shape, buffer); if (hits < Math.Max(30, n / 120)) continue;
                                layer.Hits = new int[hits]; Array.Copy(buffer, layer.Hits, hits);
                                double cost = PrimaryCost(state, layer, shape, n, width, provisional);
                                if (cost < double.MaxValue) options.Add(new KeyValuePair<double, KeyValuePair<Paint, Layer>>(state.Cost + cost, new KeyValuePair<Paint, Layer>(state, layer)));
                            }
                        }
                        options.Sort((a, b) => a.Key.CompareTo(b.Key));
                        beam = new List<Paint>();
                        for (int i = 0; i < options.Count && beam.Count < 5; i++)
                        {
                            var next = options[i].Value.Key.Copy(); next.Apply(options[i].Value.Value); next.Cost = options[i].Key;
                            next.Crosses |= Crossing(grid, options[i].Value.Value, shape.Center + shift);
                            if (1 - next.Count[0] / (float)n >= 1 - provisional[0] - .02f && next.Crosses) done.Add(next); else beam.Add(next);
                        }
                        if (done.Count >= 4) break;
                    }
                    if (done.Count == 0) done.AddRange(beam);
                    done.Sort((a, b) => a.Cost.CompareTo(b.Cost));
                    for (int d = 0; d < Math.Min(3, done.Count); d++)
                    {
                        var state = done[d].Copy();
                        var primary = (byte[])state.Col.Clone();
                        for (int slot = 0; slot < 2; slot++)
                        {
                            Layer pick = null; double least = double.MaxValue;
                            for (int p = 0; p < 40; p++)
                            {
                                foreach (int c in NonBase())
                                {
                                    var wedge = ProposeWedge(grid, state, shape, width, c, ref overlays);
                                    if (wedge == null) continue;
                                    int hits = grid.Gather(wedge.Shape, buffer); if (hits < Math.Max(30, n / 120)) continue;
                                    wedge.Hits = new int[hits]; Array.Copy(buffer, wedge.Hits, hits);
                                    double cost = WedgeCost(state, wedge, primary, n, final);
                                    if (cost < least) { least = cost; pick = wedge; }
                                }
                            }
                            if (pick == null) break;
                            state.Apply(pick);
                        }
                        Adjust(state, grid, buffer, final, n);
                        double error = ShareError(state.Count, n, final, out double worst);
                        if (worst <= .05 && state.Layers.Count <= 60 && error < bestCost) { best = state; bestCost = error; }
                    }
                }
                if (best == null) return false;
                foreach (var layer in best.Layers)
                {
                    var made = MakeShape(layer.Spec, grid, colours, layer.Colour);
                    if (made != null) stencils.Add(made);
                }
                return stencils.Count > 0;
            }

            IEnumerable<int> NonBase() { for (int k = 1; k < colours; k++) yield return k; }
            int[] Counts(int n) { var c = new int[colours]; c[0] = n; return c; }

            static double ShareError(int[] counts, int n, float[] target, out double worst)
            {
                double sum = 0; worst = 0;
                for (int k = 0; k < counts.Length; k++) { double e = counts[k] / (double)n - target[k]; sum += e * e; worst = Math.Max(worst, Math.Abs(e)); }
                return sum;
            }

            // 0..2 body thirds, 3..4 left root and outer wing, 5..6 right ones.
            static int[] ZonesOf(float[] p, SurfaceFeatures s, out int count)
            {
                count = 7; int n = p.Length / 3; var zone = new int[n];
                for (int i = 0; i < n; i++)
                {
                    float dx = p[i * 3] - s.Center, z = (p[i * 3 + 2] - s.Tail) / s.Length;
                    if (Math.Abs(dx) <= s.Span * .13f || !s.Wings) zone[i] = Math.Min(2, (int)(Clamp(z, 0, .999f) * 3));
                    else zone[i] = (dx < 0 ? 3 : 5) + (Math.Abs(dx) < s.Span * .3f ? 0 : 1);
                }
                return zone;
            }

            bool Crossing(Grid g, Layer l, float centre)
            {
                int left = 0, right = 0;
                foreach (int i in l.Hits) { if (g.P[i * 3] < centre) left++; else right++; }
                return Math.Min(left, right) >= Math.Max(8, l.Hits.Length * .08);
            }

            Layer ProposePrimary(Grid g, SurfaceFeatures s, int[] zone, int zones, Paint state, float W, int stage, int attempt, ref PatternRandom anchors, ref PatternRandom geometry)
            {
                // Root-spanning fields first, so one field always crosses the body.
                bool root = s.Wings && (stage == 0 || anchors.Next(0, 1) < .3f);
                int at;
                if (root)
                {
                    at = -1;
                    for (int t = 0; t < 30 && at < 0; t++)
                    {
                        int i = (int)(anchors.Next(0, 1) * (g.N - 1));
                        if (Math.Abs(g.P[i * 3] - s.Center) <= s.Span * .18f && Math.Abs(g.P[i * 3 + 2] - s.Root) <= s.Length * .2f) at = i;
                    }
                    if (at < 0) at = (int)(anchors.Next(0, 1) * (g.N - 1));
                }
                else
                {
                    var cover = new float[zones]; var total = new int[zones];
                    for (int i = 0; i < g.N; i++) { total[zone[i]]++; if (state.Col[i] != 0) cover[zone[i]]++; }
                    double sum = 0; var weight = new double[zones];
                    for (int z = 0; z < zones; z++) { weight[z] = total[z] < 8 ? 0 : (1.05 - cover[z] / total[z]); sum += weight[z]; }
                    if (sum <= 0) return null;
                    double roll = anchors.Next(0, 1) * sum; int pick = 0;
                    for (int z = 0; z < zones; z++) { roll -= weight[z]; if (roll <= 0 && weight[z] > 0) { pick = z; break; } }
                    at = -1;
                    for (int t = 0; t < 40 && at < 0; t++) { int i = (int)(anchors.Next(0, 1) * (g.N - 1)); if (zone[i] == pick) at = i; }
                    if (at < 0) return null;
                }
                double ax = g.P[at * 3], az = g.P[at * 3 + 2], theta;
                double roll2 = geometry.Next(0, 1);
                float sweep = ax < s.Center ? s.LeftAngle : s.RightAngle;
                if (state.Layers.Count == 0 || roll2 >= .8) theta = geometry.Next(.5f, 1.35f) * (geometry.Next(0, 1) < .5 ? -1 : 1);
                else if (roll2 < .45 && s.Wings) theta = sweep + geometry.Next(-.26f, .26f);
                else { var other = state.Layers[(int)(geometry.Next(0, 1) * (state.Layers.Count - .001f))].Spec.Theta; theta = other + geometry.Next(.61f, 1.31f) * (geometry.Next(0, 1) < .5f ? -1 : 1); }
                if (geometry.Next(0, 1) < .5f) theta += Math.PI;
                double L = (root ? geometry.Next(3f, 5f) : geometry.Next(2.2f, 4.5f)) * W, B = (root ? geometry.Next(.8f, 1.4f) : geometry.Next(.9f, 1.6f)) * W;
                double cap = Math.Max(s.Length, s.Span) * .8; if (L > cap) { B *= cap / L; L = cap; }
                if (B > Math.Min(s.Length, s.Span) * .55) B = Math.Min(s.Length, s.Span) * .55;
                int colour = 1 + (int)(geometry.Next(0, 1) * (colours - 1 - .001f));
                var spec = new Spec { X = ax, Z = az, Theta = theta, Length = L, Width = B, Tip = geometry.Next(.3f, .85f), Side = geometry.Next(-.18f, .18f), Widest = geometry.Next(-.15f, .10f), Rear = geometry.Next(.55f, .85f), Skew = geometry.Next(-.12f, .12f), Pointed = false };
                var made = MakeShape(spec, g, colours, colour);
                return made == null ? null : new Layer { Spec = spec, Shape = made, Colour = colour };
            }

            double PrimaryCost(Paint state, Layer l, SurfaceFeatures s, int n, float W, float[] prov)
            {
                var lost = new int[colours]; int gain = 0, buried = 0;
                foreach (int i in l.Hits) { int old = state.Col[i]; if (old != l.Colour) { lost[old]++; gain++; if (old != 0) buried++; } }
                if (gain < Math.Max(20, n / 150)) return double.MaxValue;
                double over = 0, nonBase = 0;
                for (int k = 0; k < colours; k++)
                {
                    double share = (state.Count[k] - lost[k] + (k == l.Colour ? gain : 0)) / (double)n;
                    if (k > 0) { double e = Math.Max(0, share - prov[k] * 1.05); over += e * e; nonBase += share; }
                }
                double before = 1 - state.Count[0] / (double)n;
                double axial = (Math.Abs(Math.Cos(l.Spec.Theta)) < .26 && Math.Abs(l.Spec.X - s.Center) < s.Span * .1) ? 1 : 0;
                double buriedShare = buried / (double)l.Hits.Length;
                return 80 * over + .8 * axial + .6 * Math.Max(0, buriedShare - .3) - 1.6 * (nonBase - before) + .2 * state.Layers.Count / 12.0;
            }

            // A tapered wedge across a boundary between two painted colours.
            Layer ProposeWedge(Grid g, Paint state, SurfaceFeatures s, float W, int colour, ref PatternRandom r)
            {
                int n = g.N; var edge = new List<int>(); var pair = new List<int>();
                int probe = (int)(r.Next(0, 1) * (n - 1));
                for (int t = 0; t < 400; t++)
                {
                    int i = (probe + t * 37) % n; int a = state.Col[i];
                    var near = new List<int>(); g.Near(g.P[i * 3], g.P[i * 3 + 2], W * .16f, near);
                    foreach (int j in near)
                    {
                        int b = state.Col[j];
                        if (a == b || (a == 0 && b == 0)) continue;
                        if (colours >= 3 && (a == 0 || b == 0) && r.Next(0, 1) < .8f) continue;
                        edge.Add(i); pair.Add(Math.Min(a, b) * 8 + Math.Max(a, b)); break;
                    }
                    if (edge.Count >= 24) break;
                }
                if (edge.Count == 0) return null;
                int pick = (int)(r.Next(0, 1) * (edge.Count - .001f)); int at = edge[pick]; int kind = pair[pick];
                var around = new List<int>(); g.Near(g.P[at * 3], g.P[at * 3 + 2], W * 1.6f, around);
                double mx = 0, mz = 0; int m = 0; var used = new List<int>();
                foreach (int j in around)
                {
                    int a = state.Col[j]; if (a == 0 && kind / 8 != 0) continue;
                    mx += g.P[j * 3]; mz += g.P[j * 3 + 2]; m++; used.Add(j);
                }
                if (m < 6) return null;
                mx /= m; mz /= m; double sxx = 0, szz = 0, sxz = 0;
                foreach (int j in used) { double dx = g.P[j * 3] - mx, dz = g.P[j * 3 + 2] - mz; sxx += dx * dx; szz += dz * dz; sxz += dx * dz; }
                double phi = .5 * Math.Atan2(2 * sxz, sxx - szz);
                double theta = phi + r.Next(.61f, 1.31f) * (r.Next(0, 1) < .5f ? -1 : 1) + (r.Next(0, 1) < .5f ? Math.PI : 0);
                double L = r.Next(2.8f, 4.2f) * W, B = r.Next(.45f, .75f) * W, t0 = r.Next(.2f, .8f);
                double px = g.P[at * 3], pz = g.P[at * 3 + 2];
                var spec = new Spec { X = px + (.5 - t0) * L * Math.Cos(theta), Z = pz + (.5 - t0) * L * Math.Sin(theta), Theta = theta, Length = L, Width = B, Tip = r.Next(.08f, .25f), Side = r.Next(-.18f, .18f), Widest = r.Next(-.15f, .10f), Rear = r.Next(.55f, .85f), Skew = r.Next(-.12f, .12f), Pointed = r.Next(0, 1) < .4f };
                var made = MakeShape(spec, g, colours, colour);
                return made == null ? null : new Layer { Spec = spec, Shape = made, Colour = colour, Overlay = true };
            }

            double WedgeCost(Paint state, Layer w, byte[] primary, int n, float[] final)
            {
                int sideA = 0, sideB = 0, changed = 0; var lost = new int[colours]; int touched = 0;
                foreach (int i in w.Hits)
                {
                    int old = state.Col[i]; if (old != w.Colour) { lost[old]++; changed++; if (old != 0) touched++; }
                    if (old != w.Colour && (old != 0 || colours == 2)) sideA++; else if (old == w.Colour) sideB++;
                }
                if (changed < Math.Max(30, n * .012) || sideA < 6 || sideB < 6) return double.MaxValue;
                double err = 0;
                for (int k = 0; k < colours; k++)
                {
                    double share = (state.Count[k] - lost[k] + (k == w.Colour ? changed : 0)) / (double)n; double e = share - final[k]; err += e * e;
                }
                double influence = colours >= 3 ? Math.Min(1, touched / (double)n / .06) : .5;
                return 8 * err - .5 * influence - .4 * Math.Min(1, sideA / (double)Math.Max(1, w.Hits.Length) / .3);
            }

            // Small deterministic edits of the placed shapes until the shares are close enough.
            void Adjust(Paint state, Grid g, int[] buffer, float[] final, int n)
            {
                var layers = state.Layers;
                double Eval(List<Layer> list, byte[] col, int[] count)
                {
                    Array.Clear(col, 0, col.Length); Array.Clear(count, 0, count.Length); count[0] = n;
                    foreach (var l in list) foreach (int i in l.Hits) { int old = col[i]; if (old != l.Colour) { count[old]--; count[l.Colour]++; col[i] = (byte)l.Colour; } }
                    return ShareError(count, n, final, out double worst);
                }
                var col2 = new byte[n]; var cnt2 = new int[colours];
                double current = Eval(layers, col2, cnt2);
                for (int round = 0; round < 24; round++)
                {
                    ShareError(cnt2, n, final, out double worst); if (worst <= .03) break;
                    double bestScore = current; int bestAt = -1; Layer bestLayer = null;
                    for (int j = 0; j < layers.Count; j++)
                    {
                        var old = layers[j];
                        for (int variant = 0; variant < 6; variant++)
                        {
                            var spec = old.Spec; int colour = old.Colour;
                            if (variant == 0) { spec.Length *= .86; spec.Width *= .9; }
                            else if (variant == 1) { spec.Length *= 1.14; spec.Width *= 1.1; }
                            else if (variant == 2) { spec.X += spec.Length * .12 * Math.Cos(spec.Theta); spec.Z += spec.Length * .12 * Math.Sin(spec.Theta); }
                            else if (variant == 3) { spec.X -= spec.Length * .12 * Math.Cos(spec.Theta); spec.Z -= spec.Length * .12 * Math.Sin(spec.Theta); }
                            else if (variant == 4) spec.Theta += .12;
                            else spec.Theta -= .12;
                            var shape = MakeShape(spec, g, colours, colour); if (shape == null) continue;
                            int hits = g.Gather(shape, buffer); if (hits < Math.Max(30, n / 150)) continue;
                            var trial = new Layer { Spec = spec, Shape = shape, Colour = colour, Overlay = old.Overlay, Hits = new int[hits] }; Array.Copy(buffer, trial.Hits, hits);
                            layers[j] = trial; double score = Eval(layers, col2, cnt2); layers[j] = old;
                            if (score + 1e-9 < bestScore) { bestScore = score; bestAt = j; bestLayer = trial; }
                        }
                    }
                    if (bestAt < 0) break;
                    layers[bestAt] = bestLayer; current = Eval(layers, col2, cnt2);
                }
                Array.Copy(col2, state.Col, n); Array.Copy(cnt2, state.Count, colours);
            }

            // A tapered convex hull: broad rear, narrower or pointed front; exported as a regular stencil.
            CamoShape MakeShape(Spec s, Grid g, int colourCount, int colour)
            {
                double L = s.Length, B = s.Width, k = s.Widest * L, h = s.Rear, tip = s.Tip, off = s.Side * B, w = s.Skew * L;
                var raw = new List<Point2> { new Point2(-.5 * L, -.5 * h * B), new Point2(k, -.5 * B) };
                if (s.Pointed) raw.Add(new Point2(.5 * L, off));
                else { raw.Add(new Point2(.5 * L, off - .5 * tip * B)); raw.Add(new Point2(.5 * L, off + .5 * tip * B)); }
                raw.Add(new Point2(k + w, .5 * B)); raw.Add(new Point2(-.5 * L, .5 * h * B));
                var hull = Hull(raw); if (hull.Count < 3 || hull.Count > 8) return null;
                double cos = Math.Cos(s.Theta), sin = Math.Sin(s.Theta);
                var world = new List<Point2>(hull.Count);
                foreach (var p in hull) world.Add(new Point2(s.X + p.X * cos - p.Z * sin, s.Z + p.X * sin + p.Z * cos));
                double cx = 0, cz = 0; foreach (var p in world) { cx += p.X; cz += p.Z; }
                cx /= world.Count; cz /= world.Count;
                var v = new float[world.Count * 2];
                for (int i = 0; i < world.Count; i++) { v[i * 2] = (float)(world[i].X - cx); v[i * 2 + 1] = (float)(world[i].Z - cz); }
                for (int i = 0; i < world.Count; i++)
                {
                    int j = (i + 1) % world.Count, m = (i + 2) % world.Count;
                    float ax = v[j * 2] - v[i * 2], az = v[j * 2 + 1] - v[i * 2 + 1], bx = v[m * 2] - v[j * 2], bz = v[m * 2 + 1] - v[j * 2 + 1];
                    if (ax * ax + az * az < .0016f || ax * bz - az * bx <= 1e-6f) return null;
                }
                float depth = (g.MaxY - g.MinY) * .5f + .12f;
                return new CamoShape((float)cx, (g.MinY + g.MaxY) * .5f, (float)cz, depth, depth, v) { Colour = colour };
            }

            static List<Point2> Hull(List<Point2> points)
            {
                var p = new List<Point2>(points);
                p.Sort((a, b) => a.X == b.X ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
                var h = new List<Point2>();
                for (int i = 0; i < p.Count; i++) { while (h.Count >= 2 && Turn(h[h.Count - 2], h[h.Count - 1], p[i]) <= 1e-9) h.RemoveAt(h.Count - 1); h.Add(p[i]); }
                int floor = h.Count + 1;
                for (int i = p.Count - 2; i >= 0; i--) { while (h.Count >= floor && Turn(h[h.Count - 2], h[h.Count - 1], p[i]) <= 1e-9) h.RemoveAt(h.Count - 1); h.Add(p[i]); }
                if (h.Count > 1) h.RemoveAt(h.Count - 1);
                return h;
            }
            static double Turn(Point2 a, Point2 b, Point2 c) { return (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X); }
        }
    }
}
