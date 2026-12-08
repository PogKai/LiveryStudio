using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Finds one section of a part's surface across the projection views. No Unity objects.
    internal static class SurfaceFill
    {
        public sealed class View
        {
            public int Width, Height;
            public int[] Owner;          // part number per pixel, 0 for none
            public Color32[] Look;       // the part's own appearance; null when it couldn't be pictured
            public Color32[] Paint;      // paint as shown
            public int[] Facing;         // packed surface direction, see Pack
            public float[] Depth;
            public byte[] Edges;         // strength of the texture edge at each pixel, filled on first use
            public bool[] Blocked;       // pixels no section may take
        }

        public struct Rules
        {
            public int EdgeLimit;        // texture edges stronger than this end a section
            public int PaintTolerance;   // summed channel difference from the starting paint
            public int ColourLimit;      // how far a pixel's own colour may be from the clicked one (per channel, averaged); 0 for any
            public float CreaseCosine, DepthStep;
            public bool FollowShading;   // compare each pixel to the one it spread from, so smooth gradients such as canopy glass stay one section
        }

        public sealed class Region
        {
            public readonly bool[][] Mask;
            public readonly int[][] Box; // x0, y0, x1, y1 per view
            public int Count;
            public Region(int views) { Mask = new bool[views][]; Box = new int[views][]; }
            public bool Has(int view, int index) { return Mask[view] != null && Mask[view][index]; }
            public void Add(View[] views, int view, int index)
            {
                int w = views[view].Width, x = index % w, y = index / w;
                if (Mask[view] == null) { Mask[view] = new bool[w * views[view].Height]; Box[view] = new[] { x, y, x, y }; }
                if (Mask[view][index]) return;
                Mask[view][index] = true; Count++;
                var b = Box[view];
                if (x < b[0]) b[0] = x; if (y < b[1]) b[1] = y; if (x > b[2]) b[2] = x; if (y > b[3]) b[3] = y;
            }
        }

        // Detail 0 keeps only bold outlines such as window frames; 1 also separates faint panel lines.
        public static int EdgeLimit(float detail)
        {
            float coarse = 1 - Mathf.Clamp01(detail);
            return 4 + (int)(76 * coarse * coarse + .5f);
        }

        // Lines alone can leak: through a gap, or where one view hands over to the next. The colour limit can't be got round.
        public static int ColourLimit(float detail)
        {
            float coarse = 1 - Mathf.Clamp01(detail);
            return 20 + (int)(150 * coarse * coarse + .5f);
        }

        public static int Pack(Vector3 n)
        {
            return Part(n.x) | Part(n.y) << 8 | Part(n.z) << 16;
        }
        static int Part(float v) { return Mathf.Clamp((int)(v * 127 + (v < 0 ? -.5f : .5f)), -127, 127) + 128; }
        public static float Cosine(int a, int b)
        {
            int ax = (a & 255) - 128, ay = (a >> 8 & 255) - 128, az = (a >> 16 & 255) - 128;
            int bx = (b & 255) - 128, by = (b >> 8 & 255) - 128, bz = (b >> 16 & 255) - 128;
            return (ax * bx + ay * by + az * bz) / (127f * 127f);
        }

        // How sharply the picture changes across a pixel, within one part: the larger of the two directions.
        public static byte[] FindEdges(View v)
        {
            int w = v.Width, h = v.Height;
            var edges = new byte[w * h];
            if (v.Look == null) return edges;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x, id = v.Owner[i];
                    if (id == 0) continue;
                    int left = x > 0 && v.Owner[i - 1] == id ? i - 1 : i, right = x < w - 1 && v.Owner[i + 1] == id ? i + 1 : i;
                    int down = y > 0 && v.Owner[i - w] == id ? i - w : i, up = y < h - 1 && v.Owner[i + w] == id ? i + w : i;
                    int strength = Math.Max(Difference(v.Look[left], v.Look[right]), Difference(v.Look[down], v.Look[up])) / 3;
                    edges[i] = (byte)Math.Min(255, strength);
                }
            return edges;
        }
        // How unlike two surface colours are, on the per-channel scale: the larger of the difference in the channels and
        // the difference in tint. Tint is taken relative to brightness, so shaded glass stays glass, while grey metal
        // never passes for blue glass however dark both are.
        public static int Unlike(Color32 a, Color32 b)
        {
            float darkest = 48; // below this, tint is mostly noise
            float la = Math.Max(darkest, (a.r + a.g + a.b) / 3f), lb = Math.Max(darkest, (b.r + b.g + b.b) / 3f);
            float tint = Math.Abs((a.r - a.g) / la - (b.r - b.g) / lb) + Math.Abs((a.r - a.b) / la - (b.r - b.b) / lb);
            return Math.Max(Difference(a, b) / 3, (int)(tint * TintWeight));
        }
        const float TintWeight = 200;
        public static bool SameColour(Color32 a, Color32 b, int range) { return Unlike(a, b) <= range; }

        static int Difference(Color32 a, Color32 b) { return Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b); }

        // "across" offers the pixels of other views that show the same spot, for pixels at the rim of what a view covers.
        public static Region Grow(View[] views, int view, int seed, Rules rules, Action<int, int, Action<int, int>> across)
        {
            var start = Begin(views, view, seed, rules.EdgeLimit, rules.ColourLimit);
            var levels = Flood(views, start, rules, across, (v, i, from) =>
                (!start.OnLine && v.Edges[i] > rules.EdgeLimit) || (start.Matching && v.Look != null && Unlike(v.Look[i], start.Wanted) > rules.ColourLimit) ? Never : 0);
            return levels.Section(views, 0, start.OnLine ? -1 : rules.EdgeLimit);
        }

        // Every Detail setting at once: for each pixel, the coarsest it takes to reach it. Any setting's section is then
        // read straight off, and the settings that give clearly different sections can be picked out.
        public static Levels Explore(View[] views, int view, int seed, Rules rules, Action<int, int, Action<int, int>> across)
        {
            var start = Begin(views, view, seed, EdgeLimit(DefaultDetail), rules.FollowShading ? 0 : ColourLimit(DefaultDetail));
            return Flood(views, start, rules, across, (v, i, from) =>
            {
                int edge = start.OnLine ? 0 : Needed(v.Edges[i], 4, 76);
                int colour = v.Look == null ? 0 : rules.FollowShading ? (from.HasValue ? Needed(Unlike(v.Look[i], from.Value), StepFinest, StepSpan) : 0)
                    : !start.Matching ? 0 : Needed(Unlike(v.Look[i], start.Wanted), 20, 150);
                return Math.Max(edge, colour);
            });
        }

        // Allowed colour change from one pixel to the next when following shading.
        const int StepFinest = 6, StepSpan = 60;
        public const float DefaultDetail = .45f;
        public const int Coarsest = 100;
        const int Never = Coarsest + 1;
        // Coarseness runs 0 (finest) to 100; the limits rise with its square, as EdgeLimit and ColourLimit do.
        static int Needed(int value, int finest, int span)
        {
            return value <= finest ? 0 : value > finest + span ? Never : (int)Math.Ceiling(Math.Sqrt((value - finest) / (double)span) * Coarsest - .0001);
        }
        public static int CoarsenessOf(float detail) { return Mathf.Clamp((int)((1 - Mathf.Clamp01(detail)) * Coarsest + .5f), 0, Coarsest); }
        public static float DetailOf(int coarseness) { return 1 - coarseness / (float)Coarsest; }

        struct Start { public int View, Seed, Id; public Color32 Paint, Wanted; public bool Matching, OnLine; }

        static Start Begin(View[] views, int view, int seed, int edgeLimit, int colourLimit)
        {
            var start = new Start { View = view, Id = views[view].Owner[seed] };
            if (start.Id == 0) return start;
            foreach (var v in views) if (v.Edges == null) v.Edges = FindEdges(v);
            // The clicked colour is taken where the pointer is, before any step off a line.
            var look = views[view].Look;
            start.Matching = colourLimit > 0 && look != null;
            if (look != null) start.Wanted = Typical(views[view], seed);
            start.Seed = OffTheLine(views[view], seed, edgeLimit, start.Matching ? start.Wanted : (Color32?)null, colourLimit);
            start.Paint = views[view].Paint[start.Seed];
            // On a band only a few pixels wide nearly every pixel borders something else, so edges would stop the
            // fill at once: the band is followed by its colour alone.
            start.OnLine = views[view].Edges[start.Seed] > edgeLimit || start.Matching && Narrow(views[view], view == start.View ? seed : start.Seed, start.Wanted);
            return start;
        }

        // Whether the clicked colour is only a few pixels across at the clicked spot, in any direction.
        static bool Narrow(View v, int at, Color32 wanted)
        {
            const int Widest = 9, Alike = 24;
            int w = v.Width, x = at % w, y = at / w, id = v.Owner[at];
            if (Unlike(v.Look[at], wanted) > Alike) return false;
            for (int way = 0; way < 4; way++)
            {
                int dx = way == 1 ? 0 : 1, dy = way == 0 ? 0 : way == 3 ? -1 : 1, width = 1, sides = 0;
                for (int sign = -1; sign <= 1; sign += 2)
                    for (int step = 1; width <= Widest; step++)
                    {
                        int nx = x + dx * step * sign, ny = y + dy * step * sign;
                        // the end of the part or the picture is not a side of a band: only a change of colour is
                        if (nx < 0 || ny < 0 || nx >= w || ny >= v.Height || v.Owner[ny * w + nx] != id) break;
                        if (Unlike(v.Look[ny * w + nx], wanted) > Alike) { sides++; break; }
                        width++;
                    }
                if (sides == 2 && width <= Widest) return true;
            }
            return false;
        }

        public sealed class Levels
        {
            public byte[][] At;              // per view, the coarseness that first reaches each pixel; 255 for never
            public int[][] Box;
            public readonly int[] Count = new int[Coarsest + 1];  // pixels reached at exactly each coarseness
            public int Id;
            public bool OnLine;

            public int Area(int coarseness) { int total = 0; for (int k = 0; k <= coarseness; k++) total += Count[k]; return total; }

            public Region Section(View[] views, int coarseness, int fringeLimit)
            {
                var region = new Region(views.Length);
                for (int v = 0; v < views.Length; v++)
                {
                    if (At[v] == null || Box[v] == null) continue;
                    var box = Box[v]; int w = views[v].Width;
                    for (int y = box[1]; y <= box[3]; y++) for (int x = box[0]; x <= box[2]; x++) if (At[v][y * w + x] <= coarseness) region.Add(views, v, y * w + x);
                }
                if (fringeLimit >= 0) CoverFringe(views, region, Id, fringeLimit, 2);
                return region;
            }
            public Region SectionFor(View[] views, int coarseness) { return Section(views, coarseness, OnLine ? -1 : SurfaceFill.EdgeLimit(DetailOf(coarseness))); }

            // The settings worth offering, smallest section first: each sits in a stretch where the section barely
            // changes as the setting moves, which is where it fills something that has a real outline.
            public List<int> Stops(out int best)
            {
                const int Shortest = 5, Smallest = 24;
                var stops = new List<int>(); var lengths = new List<int>();
                var area = new int[Coarsest + 1];
                for (int k = 0, total = 0; k <= Coarsest; k++) { total += Count[k]; area[k] = total; }
                for (int from = 0; from <= Coarsest; )
                {
                    int to = from;
                    while (to < Coarsest && area[to + 1] <= area[to] + Math.Max(4, area[to] / 50) && area[to + 1] <= area[from] + Math.Max(8, area[from] / 12)) to++;
                    if (to - from + 1 >= Shortest && area[to] >= Smallest)
                    {
                        int at = from + (to - from) / 2;
                        if (stops.Count > 0 && area[at] <= area[stops[stops.Count - 1]] * 1.15f)
                        {
                            if (to - from + 1 > lengths[lengths.Count - 1]) { stops[stops.Count - 1] = at; lengths[lengths.Count - 1] = to - from + 1; }
                        }
                        else { stops.Add(at); lengths.Add(to - from + 1); }
                    }
                    from = to + 1;
                }
                best = 0;
                if (stops.Count == 0) { stops.Add(CoarsenessOf(DefaultDetail)); return stops; }
                ChooseAmong(stops, area, out best);
                // A thin or grainy section grows steadily and then pours into its neighbour, with no flat stretch to find.
                // What it held just before pouring over is offered too, and chosen when the usual choice swallowed it.
                int chosen = stops[best];
                for (int k = 0; k < Coarsest; k++)
                {
                    if (area[k] < SmallestOutline || area[k + 1] < area[k] * SuddenSpill) continue;
                    int place = 0; bool known = false;
                    while (place < stops.Count && area[stops[place]] < area[k]) place++;
                    foreach (int other in stops) known |= area[k] <= area[other] * 1.2f && area[other] <= area[k] * 1.2f;
                    if (known) continue;
                    stops.Insert(place, k);
                    if (area[chosen] >= area[k] * Swallowed) chosen = k;
                }
                best = stops.IndexOf(chosen);
                return stops;
            }

            static void ChooseAmong(List<int> stops, int[] area, out int best)
            {
                best = 0;
                // The clearest outline is where the section next leaps in size: that is the fill spilling past an edge.
                float leap = SpillRatio; bool found = false;
                for (int i = 0; i + 1 < stops.Count; i++)
                {
                    if (area[stops[i]] < SmallestOutline) continue;
                    float grows = area[stops[i + 1]] / (float)area[stops[i]];
                    if (grows > leap) { leap = grows; best = i; found = true; }
                }
                if (found) return;
                // No clear spill: take the choice nearest the ordinary setting.
                int ordinary = CoarsenessOf(DefaultDetail);
                for (int i = 1; i < stops.Count; i++) if (Math.Abs(stops[i] - ordinary) < Math.Abs(stops[best] - ordinary)) best = i;
            }
            const float SpillRatio = 1.25f, SuddenSpill = 4, Swallowed = 8;
            const int SmallestOutline = 100;
        }

        // Spreads from the seed in order of the coarseness needed, so each pixel is settled at the least that reaches it.
        static Levels Flood(View[] views, Start start, Rules rules, Action<int, int, Action<int, int>> across, Func<View, int, Color32?, int> need)
        {
            var levels = new Levels { At = new byte[views.Length][], Box = new int[views.Length][], Id = start.Id, OnLine = start.OnLine };
            if (start.Id == 0) return levels;
            var queues = new Stack<long>[Coarsest + 1];
            var done = new bool[views.Length][];
            int current = 0;

            void Offer(int to, int i, int cost)
            {
                var v = views[to];
                if (levels.At[to] == null)
                {
                    levels.At[to] = new byte[v.Width * v.Height]; for (int k = 0; k < levels.At[to].Length; k++) levels.At[to][k] = 255;
                    done[to] = new bool[v.Width * v.Height];
                }
                int level = Math.Max(current, cost);
                if (level > Coarsest || level >= levels.At[to][i]) return;
                levels.At[to][i] = (byte)level;
                (queues[level] ?? (queues[level] = new Stack<long>())).Push((long)to << 32 | (uint)i);
            }
            bool Open(View v, int i)
            {
                if (v.Owner[i] != start.Id || (v.Blocked != null && v.Blocked[i])) return false;
                var q = v.Paint[i];
                return Math.Abs(q.r - start.Paint.r) + Math.Abs(q.g - start.Paint.g) + Math.Abs(q.b - start.Paint.b) + Math.Abs(q.a - start.Paint.a) <= rules.PaintTolerance;
            }
            Offer(start.View, start.Seed, 0);
            int fromView = 0, fromIndex = 0;
            Action<int, int> offered = (to, i) =>
            {
                if (Open(views[to], i) && Cosine(views[fromView].Facing[fromIndex], views[to].Facing[i]) >= rules.CreaseCosine) Offer(to, i, need(views[to], i, views[fromView].Look?[fromIndex]));
            };

            for (current = 0; current <= Coarsest; current++)
            {
                var queue = queues[current];
                while (queue != null && queue.Count > 0)
                {
                    long next = queue.Pop();
                    int at = (int)(next >> 32), i = (int)(uint)next;
                    if (done[at][i]) continue;
                    done[at][i] = true; levels.Count[current]++;
                    var v = views[at];
                    int w = v.Width, x = i % w, y = i / w;
                    var box = levels.Box[at];
                    if (box == null) levels.Box[at] = new[] { x, y, x, y };
                    else { if (x < box[0]) box[0] = x; if (y < box[1]) box[1] = y; if (x > box[2]) box[2] = x; if (y > box[3]) box[3] = y; }
                    bool rim = false;
                    for (int side = 0; side < 4; side++)
                    {
                        int n = side == 0 ? (x > 0 ? i - 1 : -1) : side == 1 ? (x < w - 1 ? i + 1 : -1) : side == 2 ? (y > 0 ? i - w : -1) : (y < v.Height - 1 ? i + w : -1);
                        if (n < 0 || v.Owner[n] != start.Id) { rim = true; continue; }
                        if (done[at][n] || !Open(v, n)) continue;
                        if (Mathf.Abs(v.Depth[n] - v.Depth[i]) > rules.DepthStep || Cosine(v.Facing[i], v.Facing[n]) < rules.CreaseCosine) continue;
                        Offer(at, n, need(v, n, v.Look?[i]));
                    }
                    if (rim && across != null) { fromView = at; fromIndex = i; across(at, i, offered); }
                }
            }
            return levels;
        }

        // The middle colour of the pixels round a spot, by brightness, so one speck of texture grain can't set it.
        public static Color32 Typical(View v, int at)
        {
            int w = v.Width, x = at % w, y = at / w, id = v.Owner[at], count = 0;
            var near = new Color32[9]; var light = new int[9];
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= v.Height || v.Owner[ny * w + nx] != id) continue;
                    near[count] = v.Look[ny * w + nx]; light[count] = near[count].r + near[count].g + near[count].b; count++;
                }
            Array.Sort(light, near, 0, count);
            // on a line a pixel wide most neighbours are the other colour, so the pointed pixel wins when it stands apart
            var middle = near[count / 2];
            return Difference(middle, v.Look[at]) > 90 ? v.Look[at] : middle;
        }

        // A click right beside an outline means the section next to it, not the outline's blurred rim. It never moves
        // onto a different colour, which would be the other side of the outline.
        static int OffTheLine(View v, int seed, int limit, Color32? wanted, int colourLimit)
        {
            if (v.Edges[seed] <= limit) return seed;
            int w = v.Width, x = seed % w, y = seed / w, id = v.Owner[seed];
            for (int reach = 1; reach <= 3; reach++)
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= v.Height) continue;
                        int n = ny * w + nx;
                        if (v.Owner[n] == id && v.Edges[n] <= limit && (wanted == null || Unlike(v.Look[n], wanted.Value) <= colourLimit)) return n;
                    }
            return seed;
        }

        // Paint runs a couple of pixels into the bounding line, so no bare rim is left along it.
        static void CoverFringe(View[] views, Region region, int id, int limit, int width)
        {
            for (int at = 0; at < views.Length; at++)
            {
                if (region.Mask[at] == null) continue;
                var v = views[at]; int w = v.Width;
                var edge = new List<int>();
                var box = region.Box[at];
                for (int y = box[1]; y <= box[3]; y++) for (int x = box[0]; x <= box[2]; x++) if (region.Mask[at][y * w + x]) edge.Add(y * w + x);
                for (int pass = 0; pass < width; pass++)
                {
                    var added = new List<int>();
                    foreach (int i in edge)
                    {
                        int x = i % w, y = i / w;
                        for (int side = 0; side < 4; side++)
                        {
                            int n = side == 0 ? (x > 0 ? i - 1 : -1) : side == 1 ? (x < w - 1 ? i + 1 : -1) : side == 2 ? (y > 0 ? i - w : -1) : (y < v.Height - 1 ? i + w : -1);
                            if (n < 0 || region.Mask[at][n] || v.Owner[n] != id || v.Edges[n] <= limit || (v.Blocked != null && v.Blocked[n])) continue;
                            region.Add(views, at, n); added.Add(n);
                        }
                    }
                    edge = added;
                }
            }
        }
    }
}
