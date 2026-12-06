using System;
using UnityEngine;

namespace LiveryStudio
{
    // Pulling a loaded layer out of shape with a 3 x 3 grid of points.
    // Positions are fractions of the view frame from its centre (u = metres / frame width), so a warp carries to other craft.
    // A warp is { box u0, v0, u1, v1, then nine point offsets du, dv: rows bottom to top, left to right }. Never edited in place.
    public static class LayerWarp
    {
        public const int Side = 3, Points = Side * Side, Length = 4 + Points * 2;

        public static float[] New(float u0, float v0, float u1, float v1)
        {
            var w = new float[Length]; w[0] = u0; w[1] = v0; w[2] = Math.Max(u1, u0 + .001f); w[3] = Math.Max(v1, v0 + .001f);
            return w;
        }

        // Where a grid point started, before any pulling.
        public static P2 Base(float[] w, int index)
        {
            int i = index % Side, j = index / Side;
            return new P2(w[0] + (w[2] - w[0]) * i / (Side - 1), w[1] + (w[3] - w[1]) * j / (Side - 1));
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

        public static bool Flat(float[] w)
        {
            for (int i = 4; i < Length; i++) if (Math.Abs(w[i]) > 1e-5f) return false;
            return true;
        }

        // The same warp measured on a frame that differs: u' = u * scale.x + shift.x, likewise v.
        public static float[] Reframed(float[] w, P2 scale, P2 shift)
        {
            var next = (float[])w.Clone();
            next[0] = w[0] * scale.x + shift.x; next[2] = w[2] * scale.x + shift.x;
            next[1] = w[1] * scale.y + shift.y; next[3] = w[3] * scale.y + shift.y;
            for (int i = 0; i < Points; i++) { next[4 + i * 2] = w[4 + i * 2] * scale.x; next[5 + i * 2] = w[5 + i * 2] * scale.y; }
            return next;
        }

        // The box round every pulled point.
        public static void Bounds(float[] w, out float u0, out float v0, out float u1, out float v1)
        {
            u0 = v0 = float.MaxValue; u1 = v1 = float.MinValue;
            for (int i = 0; i < Points; i++)
            {
                var p = Point(w, i);
                u0 = Math.Min(u0, p.x); u1 = Math.Max(u1, p.x); v0 = Math.Min(v0, p.y); v1 = Math.Max(v1, p.y);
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
            for (int j = 0; j < Side - 1; j++)
                for (int i = 0; i < Side - 1; i++)
                {
                    int a = j * Side + i;
                    float s, t;
                    if (!Inverse(p, Point(w, a), Point(w, a + 1), Point(w, a + Side + 1), Point(w, a + Side), out s, out t)) continue;
                    from = new P2(w[0] + (w[2] - w[0]) * (i + s) / (Side - 1), w[1] + (w[3] - w[1]) * (j + t) / (Side - 1));
                    return true;
                }
            from = default(P2);
            return false;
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
            int ow = outWidth, oh = outHeight; float os = outScale, ox = outOffsetX, oy = outOffsetY;
            System.Threading.Tasks.Parallel.For(0, oh, y =>
            {
                float v = oy + ((y + .5f) / oh - .5f) * os;
                if (v < v0 || v > v1) return;
                for (int x = 0; x < ow; x++)
                {
                    float u = ox + ((x + .5f) / ow - .5f) * os;
                    P2 from;
                    if (u < u0 || u > u1 || !Source(w, new P2(u, v), out from)) continue;
                    float a = (from.x - offsetX) / scale + .5f, b = (from.y - offsetY) / scale + .5f;
                    if (a < 0 || a >= 1 || b < 0 || b >= 1) continue;
                    result[y * ow + x] = Placement.Sample(source, width, height, a * width - .5f, b * height - .5f);
                }
            });
            return result;
        }
    }
}
