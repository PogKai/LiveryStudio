using System;
using UnityEngine;

namespace LiveryStudio
{
    // Pulling a loaded layer out of shape with a square grid of points: 3 x 3 by hand, finer when pins bend it.
    // Positions are fractions of the view frame from its centre (u = metres / frame width), so a warp carries to other craft.
    // A warp is { box u0, v0, u1, v1, then each point's offset du, dv: rows bottom to top, left to right }. Never edited in place.
    public static class LayerWarp
    {
        public const int Side = 3, Points = Side * Side, Length = 4 + Points * 2, MaxSide = 33;

        public static int PointsOf(float[] w) { return (w.Length - 4) / 2; }
        public static int SideOf(float[] w) { return (int)Math.Round(Math.Sqrt(PointsOf(w))); }
        // Grids halve cleanly into each other: 3, 5, 9, 17 or 33 points a side.
        public static bool ValidLength(int length) { for (int side = Side; side <= MaxSide; side = side * 2 - 1) if (length == 4 + side * side * 2) return true; return false; }

        public static float[] New(float u0, float v0, float u1, float v1, int side = Side)
        {
            var w = new float[4 + side * side * 2]; w[0] = u0; w[1] = v0; w[2] = Math.Max(u1, u0 + .001f); w[3] = Math.Max(v1, v0 + .001f);
            return w;
        }

        // Where a grid point started, before any pulling.
        public static P2 Base(float[] w, int index)
        {
            int side = SideOf(w), i = index % side, j = index / side;
            return new P2(w[0] + (w[2] - w[0]) * i / (side - 1), w[1] + (w[3] - w[1]) * j / (side - 1));
        }

        public static P2 Point(float[] w, int index)
        {
            var p = Base(w, index);
            return new P2(p.x + w[4 + index * 2], p.y + w[5 + index * 2]);
        }

        public static float[] Pulled(float[] w, int index, P2 to)
        {
            var next = (float[])w.Clone(); var from = Base(w, index);
            next[4 + index * 2] = to.x - from.x; next[5 + index * 2] = to.y - from.y;
            return next;
        }
        // Every point sent through a map at once.
        public static float[] PulledAll(float[] w, Func<P2, P2> map)
        {
            var next = (float[])w.Clone(); int count = PointsOf(w);
            for (int i = 0; i < count; i++) { P2 from = Base(w, i), to = map(Point(w, i)); next[4 + i * 2] = to.x - from.x; next[5 + i * 2] = to.y - from.y; }
            return next;
        }

        // The same shape on a finer grid. The new points lie on the old grid's surface.
        public static float[] Fine(float[] w, int side)
        {
            int old = SideOf(w); if (old >= side) return w;
            if ((side - 1) % (old - 1) != 0) throw new ArgumentException("Grid sizes do not nest.");
            var next = New(w[0], w[1], w[2], w[3], side); int k = (side - 1) / (old - 1);
            for (int J = 0; J < side; J++)
                for (int I = 0; I < side; I++)
                {
                    int i = Math.Min(I / k, old - 2), j = Math.Min(J / k, old - 2); float s = (I - i * k) / (float)k, t = (J - j * k) / (float)k;
                    for (int c = 0; c < 2; c++)
                    {
                        float a = w[4 + (j * old + i) * 2 + c], b = w[4 + (j * old + i + 1) * 2 + c], d = w[4 + ((j + 1) * old + i) * 2 + c], e = w[4 + ((j + 1) * old + i + 1) * 2 + c];
                        next[4 + (J * side + I) * 2 + c] = (a * (1 - s) + b * s) * (1 - t) + (d * (1 - s) + e * s) * t;
                    }
                }
            return next;
        }

        // Where the paint at p goes. Outside the box it moves as the nearest edge does.
        public static P2 Forward(float[] w, P2 p)
        {
            int side = SideOf(w);
            float fx = Math.Max(0, Math.Min(1, (p.x - w[0]) / (w[2] - w[0]))) * (side - 1), fy = Math.Max(0, Math.Min(1, (p.y - w[1]) / (w[3] - w[1]))) * (side - 1);
            int i = Math.Min((int)fx, side - 2), j = Math.Min((int)fy, side - 2); float s = fx - i, t = fy - j; int at = 4 + (j * side + i) * 2, up = at + side * 2;
            return new P2(p.x + (w[at] * (1 - s) + w[at + 2] * s) * (1 - t) + (w[up] * (1 - s) + w[up + 2] * s) * t,
                p.y + (w[at + 1] * (1 - s) + w[at + 3] * s) * (1 - t) + (w[up + 1] * (1 - s) + w[up + 3] * s) * t);
        }

        public static bool Flat(float[] w)
        {
            for (int i = 4; i < w.Length; i++) if (Math.Abs(w[i]) > 1e-5f) return false;
            return true;
        }

        // The same warp measured on a frame that differs: u' = u * scale.x + shift.x, likewise v.
        public static float[] Reframed(float[] w, P2 scale, P2 shift)
        {
            var next = (float[])w.Clone();
            next[0] = w[0] * scale.x + shift.x; next[2] = w[2] * scale.x + shift.x;
            next[1] = w[1] * scale.y + shift.y; next[3] = w[3] * scale.y + shift.y;
            for (int i = 0; i < PointsOf(w); i++) { next[4 + i * 2] = w[4 + i * 2] * scale.x; next[5 + i * 2] = w[5 + i * 2] * scale.y; }
            return next;
        }

        // The box round every pulled point.
        public static void Bounds(float[] w, out float u0, out float v0, out float u1, out float v1)
        {
            u0 = v0 = float.MaxValue; u1 = v1 = float.MinValue; int side = SideOf(w);
            for (int i = 0; i < side * side; i++)
            {
                float x = w[0] + (w[2] - w[0]) * (i % side) / (side - 1) + w[4 + i * 2], y = w[1] + (w[3] - w[1]) * (i / side) / (side - 1) + w[5 + i * 2];
                u0 = Math.Min(u0, x); u1 = Math.Max(u1, x); v0 = Math.Min(v0, y); v1 = Math.Max(v1, y);
            }
        }

        static float Cross(float ax, float ay, float bx, float by) { return ax * by - ay * bx; }

        // Finds (s, t) in the quad a(0,0) b(1,0) c(1,1) d(0,1) with bilinear(s, t) = p.
        public static bool Inverse(P2 p, P2 a, P2 b, P2 c, P2 d, out float s, out float t)
        {
            const float slack = .0005f;
            float ex = b.x - a.x, ey = b.y - a.y, fx = d.x - a.x, fy = d.y - a.y;
            float gx = a.x - b.x + c.x - d.x, gy = a.y - b.y + c.y - d.y, hx = p.x - a.x, hy = p.y - a.y;
            float k2 = Cross(gx, gy, fx, fy), k1 = Cross(ex, ey, fx, fy) + Cross(hx, hy, gx, gy), k0 = Cross(hx, hy, ex, ey);
            float first, second;
            if (Math.Abs(k2) < 1e-7f * Math.Max(1e-6f, Math.Abs(k1)))
            {
                if (Math.Abs(k1) < 1e-12f) { s = t = 0; return false; }
                first = second = -k0 / k1;
            }
            else
            {
                float disc = k1 * k1 - 4 * k0 * k2;
                if (disc < 0) { s = t = 0; return false; }
                // The form that keeps precision when k2 is small.
                float q = -.5f * (k1 + (k1 < 0 ? -1 : 1) * (float)Math.Sqrt(disc));
                first = q / k2; second = Math.Abs(q) > 1e-20f ? k0 / q : first;
            }
            for (int attempt = 0; attempt < 2; attempt++)
            {
                t = attempt == 0 ? first : second;
                float dx = ex + gx * t, dy = ey + gy * t;
                if (Math.Abs(dx) < 1e-9f && Math.Abs(dy) < 1e-9f) continue;
                s = Math.Abs(dx) >= Math.Abs(dy) ? (hx - fx * t) / dx : (hy - fy * t) / dy;
                if (s >= -slack && s <= 1 + slack && t >= -slack && t <= 1 + slack) return true;
            }
            s = t = 0; return false;
        }

        // Where the paint now at p came from. False where the warped picture has nothing.
        public static bool Source(float[] w, P2 p, out P2 from)
        {
            int side = SideOf(w);
            for (int j = 0; j < side - 1; j++)
                for (int i = 0; i < side - 1; i++)
                {
                    int a = j * side + i;
                    float s, t;
                    if (!Inverse(p, Point(w, a), Point(w, a + 1), Point(w, a + side + 1), Point(w, a + side), out s, out t)) continue;
                    from = new P2(w[0] + (w[2] - w[0]) * (i + s) / (side - 1), w[1] + (w[3] - w[1]) * (j + t) / (side - 1));
                    return true;
                }
            from = default(P2);
            return false;
        }

        // Visits every pixel the warped grid covers, with where its paint came from. Pixel (x, y) sits at
        // u = centreU + ((x + .5) / width - .5) * spanU, likewise v. Each grid cell only looks at the pixels in its own box.
        static void Scan(float[] w, int width, int height, float centreU, float centreV, float spanU, float spanV, Action<int, P2> put)
        {
            int side = SideOf(w), cells = side - 1; var at = new P2[side * side];
            for (int i = 0; i < at.Length; i++) at[i] = new P2(w[0] + (w[2] - w[0]) * (i % side) / cells + w[4 + i * 2], w[1] + (w[3] - w[1]) * (i / side) / cells + w[5 + i * 2]);
            float[] lowU = new float[cells * cells], highU = new float[cells * cells], lowV = new float[cells * cells], highV = new float[cells * cells];
            for (int j = 0; j < cells; j++)
                for (int i = 0; i < cells; i++)
                {
                    int q = j * cells + i, a = j * side + i; P2 p0 = at[a], p1 = at[a + 1], p2 = at[a + side + 1], p3 = at[a + side];
                    lowU[q] = Math.Min(Math.Min(p0.x, p1.x), Math.Min(p2.x, p3.x)); highU[q] = Math.Max(Math.Max(p0.x, p1.x), Math.Max(p2.x, p3.x));
                    lowV[q] = Math.Min(Math.Min(p0.y, p1.y), Math.Min(p2.y, p3.y)); highV[q] = Math.Max(Math.Max(p0.y, p1.y), Math.Max(p2.y, p3.y));
                }
            float boxU = w[2] - w[0], boxV = w[3] - w[1], w0 = w[0], w1 = w[1];
            System.Threading.Tasks.Parallel.For(0, height, y =>
            {
                float v = centreV + ((y + .5f) / height - .5f) * spanV;
                for (int q = 0; q < lowU.Length; q++)
                {
                    if (v < lowV[q] || v > highV[q]) continue;
                    int i = q % cells, j = q / cells, a = j * side + i;
                    int first = Math.Max(0, (int)Math.Floor(((lowU[q] - centreU) / spanU + .5f) * width - .5f)), last = Math.Min(width - 1, (int)Math.Ceiling(((highU[q] - centreU) / spanU + .5f) * width - .5f));
                    for (int x = first; x <= last; x++)
                    {
                        float u = centreU + ((x + .5f) / width - .5f) * spanU, s, t;
                        if (!Inverse(new P2(u, v), at[a], at[a + 1], at[a + side + 1], at[a + side], out s, out t)) continue;
                        put(y * width + x, new P2(w0 + boxU * (i + s) / cells, w1 + boxV * (j + t) / cells));
                    }
                }
            });
        }

        // Warps a picture that sits at uv = offset + scale * (canvas - 0.5). The result covers the warped box.
        public static Color32[] Apply(Color32[] source, int width, int height, float offsetX, float offsetY, float scale, float[] w, int maxSide,
            out int outWidth, out int outHeight, out float outOffsetX, out float outOffsetY, out float outScale)
        {
            float u0, v0, u1, v1; Bounds(w, out u0, out v0, out u1, out v1);
            outScale = Math.Max(.001f, Math.Max(u1 - u0, v1 - v0) * 1.01f);
            outOffsetX = (u0 + u1) / 2; outOffsetY = (v0 + v1) / 2;
            float wide = width * outScale / scale, tall = height * outScale / scale, shrink = Math.Min(1, maxSide / Math.Max(wide, tall));
            outWidth = Math.Max(4, (int)Math.Ceiling(wide * shrink)); outHeight = Math.Max(4, (int)Math.Ceiling(tall * shrink));
            var result = new Color32[outWidth * outHeight];
            Scan(w, outWidth, outHeight, outOffsetX, outOffsetY, outScale, outScale, (index, from) =>
            {
                float a = (from.x - offsetX) / scale + .5f, b = (from.y - offsetY) / scale + .5f;
                if (a < 0 || a >= 1 || b < 0 || b >= 1) return;
                result[index] = Placement.Sample(source, width, height, a * width - .5f, b * height - .5f);
            });
            return result;
        }

        // Redraws a painted canvas that fills the view frame through a warp. Colour is smoothed; the paint material of the nearest source pixel is kept.
        public static void Redraw(Color32[] source, byte[] materials, int width, int height, float[] w, out Color32[] pixels, out byte[] outMaterials)
        {
            var result = new Color32[width * height]; var kinds = new byte[width * height];
            Scan(w, width, height, 0, 0, 1, 1, (index, from) =>
            {
                float a = from.x + .5f, b = from.y + .5f;
                if (a < 0 || a >= 1 || b < 0 || b >= 1) return;
                var c = Placement.Sample(source, width, height, a * width - .5f, b * height - .5f); if (c.a == 0) return;
                result[index] = c; kinds[index] = materials[Math.Min(height - 1, (int)(b * height)) * width + Math.Min(width - 1, (int)(a * width))];
            });
            pixels = result; outMaterials = kinds;
        }
    }
}
