using System;
using System.Collections.Generic;
using System.Globalization;

namespace LiveryStudio
{
    // Disruptive camouflage: wavy diagonal bands worked out in craft space, so they run unbroken over every part.
    public static partial class CamoPattern
    {
        public const float Coverage = .48f;

        public static bool Inside(float across, float height, float along, float spacing, int seed)
        {
            float s = 1 / Math.Max(.1f, spacing), x = across * s, y = height * s, z = along * s;
            float warp = (Noise(x * 1.5f, y * 1.5f, z * 1.5f, seed) - .5f) * .9f + (Noise(x * 3.4f, y * 3.4f, z * 3.4f, seed + 7) - .5f) * .14f;
            float u = x * .74f + y * .45f + z * .66f + warp;
            return u - (float)Math.Floor(u) < Coverage;
        }

        public enum Style { Patches, Splinter, Digital, Aggressor }

        // A splinter shape: a convex outline seen from above, standing between a height above and below its centre.
        public sealed class CamoShape
        {
            public readonly float X, Y, Z, Above, Below, Reach; public readonly float[] Outline; public int Colour;
            public float Turn, Scale = 1; // edits since it was placed
            readonly float[] edges; // nx, nz, limit
            public CamoShape(float x, float y, float z, float above, float below, float[] outline)
            {
                X = x; Y = y; Z = z; Above = above; Below = below; Outline = outline;
                int m = outline.Length / 2; edges = new float[m * 3];
                for (int i = 0; i < m; i++)
                {
                    float u = outline[i * 2], w = outline[i * 2 + 1], ex = outline[(i + 1) % m * 2] - u, ez = outline[(i + 1) % m * 2 + 1] - w;
                    float length = (float)Math.Sqrt(ex * ex + ez * ez), nx = ez / length, nz = -ex / length;
                    edges[i * 3] = nx; edges[i * 3 + 1] = nz; edges[i * 3 + 2] = nx * u + nz * w;
                    Reach = Math.Max(Reach, (float)Math.Sqrt(u * u + w * w));
                }
            }
            public bool Contains(float x, float y, float z)
            {
                float u = x - X, w = z - Z;
                if (y - Y > Above || Y - y > Below || Math.Abs(u) > Reach || Math.Abs(w) > Reach) return false;
                for (int k = 0; k < edges.Length; k += 3) if (edges[k] * u + edges[k + 1] * w > edges[k + 2]) return false;
                return true;
            }
            public CamoShape Moved(float x, float y, float z) { return new CamoShape(x, y, z, Above, Below, Outline) { Colour = Colour, Turn = Turn, Scale = Scale }; }
            // Turned and scaled about its centre, both measured from how it was placed.
            public CamoShape To(float total, float size)
            {
                float turn = total - Turn, scale = size / Scale;
                double a = turn * Math.PI / 180, cos = Math.Cos(a) * scale, sin = Math.Sin(a) * scale; var made = new float[Outline.Length];
                for (int i = 0; i < made.Length; i += 2) { made[i] = (float)(Outline[i] * cos - Outline[i + 1] * sin); made[i + 1] = (float)(Outline[i] * sin + Outline[i + 1] * cos); }
                return new CamoShape(X, Y, Z, Above * scale, Below * scale, made) { Colour = Colour, Turn = total, Scale = size };
            }
            public string Write()
            {
                var values = new List<float> { Colour, X, Y, Z, Above, Below }; values.AddRange(Outline);
                var text = string.Join(" ", values.ConvertAll(v => v.ToString("R", CultureInfo.InvariantCulture)).ToArray());
                if (Turn != 0 || Scale != 1) text += " T" + Turn.ToString("R", CultureInfo.InvariantCulture) + " S" + Scale.ToString("R", CultureInfo.InvariantCulture);
                return text;
            }
            public static CamoShape Read(string text)
            {
                var t = (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); float turn = 0, scale = 1;
                if (t.Length > 2 && t[t.Length - 2].StartsWith("T") && t[t.Length - 1].StartsWith("S"))
                {
                    if (!float.TryParse(t[t.Length - 2].Substring(1), NumberStyles.Float, CultureInfo.InvariantCulture, out turn) || !float.TryParse(t[t.Length - 1].Substring(1), NumberStyles.Float, CultureInfo.InvariantCulture, out scale) || !(scale > 0)) return null;
                    Array.Resize(ref t, t.Length - 2);
                }
                if (t.Length < 12 || t.Length > 40 || t.Length % 2 != 0) return null;
                var v = new float[t.Length];
                for (int i = 0; i < t.Length; i++) if (!float.TryParse(t[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || float.IsNaN(v[i]) || float.IsInfinity(v[i])) return null;
                var outline = new float[t.Length - 6]; Array.Copy(v, 6, outline, 0, outline.Length);
                return new CamoShape(v[1], v[2], v[3], v[4], v[5], outline) { Colour = Math.Max(0, Math.Min(3, (int)v[0])), Turn = turn, Scale = scale };
            }
        }

        // Picks one of several colours per point: 0 is the base, higher indices are laid over it.
        public sealed partial class Mix2
        {
            static readonly float[][] Shares = { new[] { .6f, .4f }, new[] { .45f, .33f, .22f }, new[] { .4f, .3f, .18f, .12f } };
            readonly Style style; readonly float scale, size; readonly int seed, colours; readonly float[] share, cut;

            public Mix2(Style style, int colours, float size, int seed, float density = 1, bool arctic = false, bool woodland = false)
            {
                this.style = style; this.colours = style == Style.Patches && UseFlow ? 2 : Math.Max(2, Math.Min(4, colours)); this.seed = seed;
                this.size = size; share = (float[])(style == Style.Aggressor && this.colours == 3 ? new[] { .38f, .34f, .28f } : Shares[this.colours - 2]).Clone(); scale = 1 / Math.Max(.1f, size);
                if (style == Style.Patches && UseFlow) share = new[] { .55f, .45f };
                if (arctic && style == Style.Patches && this.colours == 3) share = new[] { .45f, .30f, .25f };
                cut = new float[this.colours];
                // Density: more of the surface under the other colours.
                density = Math.Max(.5f, Math.Min(2, density));
                if (style == Style.Digital) share = this.colours == 2 ? new[] { .52f, .48f } : this.colours == 3 ? new[] { .42f, .34f, .24f } : woodland ? new[] { .47f, .30f, .18f, .05f } : new[] { .38f, .28f, .2f, .14f };
                float laid = 1 - share[0], wanted = Math.Min(.92f, laid * density);
                for (int k = 1; k < this.colours; k++) share[k] *= wanted / laid;
                share[0] = 1 - wanted;
                if (style == Style.Splinter) return;
                if (style == Style.Aggressor) { Calibrate(); return; }
                if (style == Style.Digital) { Gather(); return; }
                // Each cut is fitted on the samples the colours above it have not taken, so the visible shares come out right.
                const int Count = 4000; var random = new Random(seed); float span = 40 / scale;
                var xs = new float[Count * 3]; var field = new float[this.colours][];
                for (int i = 0; i < Count * 3; i++) xs[i] = (float)random.NextDouble() * span * scale;
                for (int k = 1; k < this.colours; k++) { field[k] = new float[Count]; for (int i = 0; i < Count; i++) field[k][i] = Field(k, xs[i * 3], xs[i * 3 + 1], xs[i * 3 + 2]); }
                var taken = new bool[Count];
                for (int k = this.colours - 1; k > 0; k--)
                {
                    var open = new List<float>(); for (int i = 0; i < Count; i++) if (!taken[i]) open.Add(field[k][i]);
                    open.Sort(); int want = Math.Min(open.Count, (int)(share[k] * Count + .5f));
                    cut[k] = want <= 0 ? float.MaxValue : open[open.Count - want];
                    for (int i = 0; i < Count; i++) if (!taken[i] && field[k][i] >= cut[k]) taken[i] = true;
                }
            }

            public int At(float across, float height, float along, bool downstairs = false)
            {
                if (style == Style.Splinter) return Top(across, height, along);
                if (style == Style.Aggressor) return Compete(across * scale, height * scale, along * scale);
                if (style == Style.Digital) return Pixel(across, height, along);
                var patches = downstairs ? lowerPatches ?? upperPatches : upperPatches;
                if (patches != null) return patches.At(downstairs ? across - UnderShift : across, height, along);
                for (int k = colours - 1; k > 0; k--) if (Field(k, across * scale, height * scale, along * scale) > cut[k]) return k;
                return 0;
            }

            // Aggressor: every colour has a field on shared warped coordinates.
            const float Cos = .927f, Sin = .375f, CrossStretch = .9f, VerticalStretch = 1, LongStretch = 1.2f, WarpFreq = 1.65f, WarpAmount = .8f;
            float[] bias;
            void Warp(ref float x, ref float y, ref float z)
            {
                float u = (Cos * x - Sin * z) / CrossStretch, v = y / VerticalStretch, w = (Sin * x + Cos * z) / LongStretch;
                float a = u * WarpFreq, b = v * WarpFreq, c = w * WarpFreq;
                x = u + (Noise(a, b, c, seed + 11) - .5f) * WarpAmount;
                y = v + (Noise(a, b, c, seed + 23) - .5f) * WarpAmount;
                z = w + (Noise(a, b, c, seed + 37) - .5f) * WarpAmount;
            }
            // One colour's field: broad regions plus a finer scale so blobs differ in size.
            float Colour(int k, float x, float y, float z)
            {
                return Noise(x, y, z, seed + 101 * (k + 1)) + (Noise(x * 2.6f, y * 2.6f, z * 2.6f, seed + 53 * (k + 1)) - .5f) * .34f;
            }
            int Compete(float x, float y, float z)
            {
                Warp(ref x, ref y, ref z);
                int best = 0; float top = float.MinValue;
                for (int k = 0; k < colours; k++)
                {
                    float score = Colour(k, x, y, z) + bias[k];
                    if (score > top) { top = score; best = k; }
                }
                return best;
            }
            // Shifts each field until it wins its share of random points.
            void Calibrate()
            {
                const int Samples = 16384; bias = new float[colours];
                var field = new float[colours, Samples]; var random = new Random(seed); var need = new float[Samples];
                for (int i = 0; i < Samples; i++)
                {
                    float x = (float)random.NextDouble() * 128, y = (float)random.NextDouble() * 128, z = (float)random.NextDouble() * 128;
                    Warp(ref x, ref y, ref z);
                    for (int k = 0; k < colours; k++) field[k, i] = Colour(k, x, y, z);
                }
                for (int pass = 0; pass < 10; pass++)
                    for (int k = 0; k < colours; k++)
                    {
                        for (int i = 0; i < Samples; i++)
                        {
                            float other = float.MinValue;
                            for (int j = 0; j < colours; j++) if (j != k) other = Math.Max(other, field[j, i] + bias[j]);
                            need[i] = other - field[k, i];
                        }
                        Array.Sort(need);
                        bias[k] = need[(int)((Samples - 1) * share[k])];
                    }
            }

            // Digital: squares gathered into clusters on a bare base.
            const float Square = .11f, Cluster = .6f, Ragged = .6f, Mid = .35f, Loose = .26f, Inner = .55f, Core = .45f, Lengthwise = 1.3f;
            float covered; float[] lean;
            static int Cell(float v, float size) { return (int)Math.Floor(v / size); }
            // How strongly a square belongs to a cluster: broad shape, stepped edge, a little chance.
            float Heat(float x, float y, float z, float square)
            {
                int i = Cell(x, square), j = Cell(y, square), k = Cell(z, square);
                float step = square, bx = (Cell(x, step) + .5f) * step, by = (Cell(y, step) + .5f) * step, bz = (Cell(z, step) + .5f) * step;
                float wide = size * Cluster / 1.9f, mid = size * Mid / 1.9f;
                float cx = (i + .5f) * square, cy = (j + .5f) * square, cz = (k + .5f) * square;
                return Noise(bx / wide, by / wide, bz / (wide * Lengthwise), seed + 3)
                    + (Noise(cx / mid, cy / mid, cz / mid, seed + 5) - .5f) * Ragged
                    + (Hash(i, j, k, seed + 7) - .5f) * Loose
                    + (Hash(Cell(x, square * 2), Cell(y, square * 2), Cell(z, square * 2), seed + 9) - .5f) * Loose
                    + (Hash(Cell(x, square * 5), Cell(y, square * 5), Cell(z, square * 5), seed + 13) - .5f) * Loose * 1.4f;
            }
            float Tone(int k, float x, float y, float z, float square)
            {
                float step = square * 2, inner = size * Inner / 1.9f;
                float cx = (Cell(x, step) + .5f) * step, cy = (Cell(y, step) + .5f) * step, cz = (Cell(z, step) + .5f) * step;
                return Noise(cx / inner, cy / inner, cz / (inner * Lengthwise), seed + 101 * k) + (Noise(x / (square * 3.5f), y / (square * 3.5f), z / (square * 3.5f), seed + 53 * k) - .5f) * .45f
                    + (Hash(Cell(x, square), Cell(y, square), Cell(z, square), seed + 31 * k) - .5f) * .22f;
            }
            int Pixel(float x, float y, float z)
            {
                float square = Square * size / 1.9f, heat = Heat(x, y, z, square);
                if (heat <= covered) return 0;
                int best = 1; float top = float.MinValue;
                for (int k = 1; k < colours; k++)
                {
                    // The last colour keeps to the cluster's core.
                    float score = Tone(k, x, y, z, square) + lean[k] + (k == colours - 1 && colours > 2 ? (heat - covered) * Core : 0);
                    if (score > top) { top = score; best = k; }
                }
                return best;
            }
            void Gather()
            {
                const int Samples = 16384; var random = new Random(seed); float square = Square * size / 1.9f, span = 64 * size / 1.9f;
                var heat = new float[Samples]; var tone = new float[colours, Samples]; var need = new List<float>();
                for (int i = 0; i < Samples; i++)
                {
                    float x = (float)random.NextDouble() * span, y = (float)random.NextDouble() * span, z = (float)random.NextDouble() * span;
                    heat[i] = Heat(x, y, z, square);
                    for (int k = 1; k < colours; k++) tone[k, i] = Tone(k, x, y, z, square);
                }
                var sorted = (float[])heat.Clone(); Array.Sort(sorted);
                float laid = 1 - share[0]; covered = sorted[(int)((Samples - 1) * (1 - laid))];
                lean = new float[colours];
                for (int pass = 0; pass < 10; pass++)
                    for (int k = 1; k < colours && colours > 2; k++)
                    {
                        need.Clear();
                        for (int i = 0; i < Samples; i++)
                        {
                            if (heat[i] <= covered) continue;
                            float other = float.MinValue;
                            for (int j = 1; j < colours; j++) if (j != k) other = Math.Max(other, tone[j, i] + lean[j] + (j == colours - 1 ? (heat[i] - covered) * Core : 0));
                            need.Add(other - tone[k, i] - (k == colours - 1 ? (heat[i] - covered) * Core : 0));
                        }
                        need.Sort(); lean[k] = need[(int)((need.Count - 1) * (share[k] / laid))];
                    }
            }

            // Warped noise, a little longer fore and aft than across.
            float Field(int layer, float x, float y, float z)
            {
                int s = seed + layer * 101;
                z *= .65f;
                float wx = x + (Noise(x * 1.7f, y * 1.7f, z * 1.7f, s + 1) - .5f) * .8f, wz = z + (Noise(x * 1.7f, y * 1.7f, z * 1.7f, s + 2) - .5f) * .8f;
                return Noise(wx, y, wz, s) + (Noise(wx * 2.6f, y * 2.6f, wz * 2.6f, s + 3) - .5f) * .34f;
            }

            // Splinter coordinates are across, height and along in metres.
            readonly List<CamoShape> stencils = new List<CamoShape>();
            public List<CamoShape> Shapes { get { return stencils; } }
            public void Use(List<CamoShape> shapes) { stencils.Clear(); stencils.AddRange(shapes); }
            // The topmost shape at a point, or -1.
            public int ShapeAt(float across, float height, float along)
            {
                for (int i = stencils.Count - 1; i >= 0; i--) if (stencils[i].Contains(across, height, along)) return i;
                return -1;
            }

            // A fin lays the pattern out in its own plane.
            public static void Unfold(ref float across, ref float height) { across += across < 0 ? -height : height; height = 0; }

            // Offset that keeps the underside's shapes apart from the upper surface's.
            public const float UnderShift = 40;

            int Top(float x, float y, float z) { int i = ShapeAt(x, y, z); return i < 0 ? 0 : Math.Min(stencils[i].Colour, colours - 1); }
        }

        // Smooth value noise, 0 to 1.
        static float Noise(float x, float y, float z, int seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            float fx = Ease(x - ix), fy = Ease(y - iy), fz = Ease(z - iz);
            float a = Mix(Mix(Hash(ix, iy, iz, seed), Hash(ix + 1, iy, iz, seed), fx), Mix(Hash(ix, iy + 1, iz, seed), Hash(ix + 1, iy + 1, iz, seed), fx), fy);
            float b = Mix(Mix(Hash(ix, iy, iz + 1, seed), Hash(ix + 1, iy, iz + 1, seed), fx), Mix(Hash(ix, iy + 1, iz + 1, seed), Hash(ix + 1, iy + 1, iz + 1, seed), fx), fy);
            return Mix(a, b, fz);
        }
        static float Ease(float t) { return t * t * (3 - 2 * t); }
        static float Mix(float a, float b, float t) { return a + (b - a) * t; }
        static float Hash(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483629 + seed * 1274126177);
                h = (h ^ (h >> 13)) * 1103515245u;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
            }
        }
    }
}
