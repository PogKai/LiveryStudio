using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    // Pixel maths for the drawing window. No engine types.
    // Coordinates are pixels with the origin at the bottom-left, like the texture.
    public struct Rgba
    {
        public byte r, g, b, a;
        public Rgba(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static readonly Rgba Clear = new Rgba(0, 0, 0, 0);
        public bool Same(Rgba o) { return r == o.r && g == o.g && b == o.b && a == o.a; }
    }

    public struct P2
    {
        public float x, y;
        public P2(float x, float y) { this.x = x; this.y = y; }
        public static P2 operator +(P2 a, P2 b) { return new P2(a.x + b.x, a.y + b.y); }
        public static P2 operator -(P2 a, P2 b) { return new P2(a.x - b.x, a.y - b.y); }
        public static P2 operator *(P2 a, float s) { return new P2(a.x * s, a.y * s); }
        public float Dot(P2 o) { return x * o.x + y * o.y; }
        public float Length { get { return (float)Math.Sqrt(x * x + y * y); } }
    }

    public enum ShapeKind
    {
        Line, Rectangle, RoundedRectangle, Ellipse, Triangle, RightTriangle, Diamond, Pentagon, Hexagon, Octagon,
        Star, Star6, Arrow, Cross, Heart, Lightning,
    }

    public static class Raster
    {
        // Source-over blend of colour c, scaled by strength s (0..1), onto dst. Straight (non-premultiplied) alpha.
        public static Rgba Blend(Rgba dst, Rgba c, float s)
        {
            float sa = Clamp01(s) * (c.a / 255f);
            if (sa <= 0f) return dst;
            float da = dst.a / 255f;
            float oa = sa + da * (1f - sa);
            if (oa <= 0f) return Rgba.Clear;
            float k = da * (1f - sa);
            return new Rgba(B((c.r * sa + dst.r * k) / oa), B((c.g * sa + dst.g * k) / oa), B((c.b * sa + dst.b * k) / oa), B(oa * 255f));
        }

        static byte B(float v) { return (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v))); }
        static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }

        // ---- brushes ----

        public static void Stamp(Rgba[] px, int w, int h, float cx, float cy, float size, float hardness, Rgba color, float opacity, bool erase)
        {
            float r = Math.Max(0.5f, size * 0.5f);
            int x0 = Math.Max(0, (int)Math.Floor(cx - r - 1)), x1 = Math.Min(w - 1, (int)Math.Ceiling(cx + r + 1));
            int y0 = Math.Max(0, (int)Math.Floor(cy - r - 1)), y1 = Math.Min(h - 1, (int)Math.Ceiling(cy + r + 1));
            float inner = r * hardness;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d > r) continue;
                    float a = opacity * (d <= inner ? 1f : 1f - (d - inner) / Math.Max(0.001f, r - inner));
                    int i = y * w + x;
                    if (erase) { Rgba p = px[i]; px[i] = new Rgba(p.r, p.g, p.b, B(p.a * (1f - a))); }
                    else px[i] = Blend(px[i], color, a);
                }
        }

        public static void Spray(Rgba[] px, int w, int h, float cx, float cy, float size, Rgba color, float opacity, Random rnd)
        {
            float r = Math.Max(1f, size * 0.5f);
            int dots = Math.Max(4, (int)(r * r * 0.35f));
            for (int i = 0; i < dots; i++)
            {
                double ang = rnd.NextDouble() * Math.PI * 2, rad = Math.Sqrt(rnd.NextDouble()) * r;
                int x = (int)Math.Floor(cx + Math.Cos(ang) * rad), y = (int)Math.Floor(cy + Math.Sin(ang) * rad);
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                px[y * w + x] = Blend(px[y * w + x], color, opacity);
            }
        }

        // Scanline-free stack fill; tolerance is the allowed summed channel difference (0..1020).
        public static void FloodFill(Rgba[] px, int w, int h, int sx, int sy, Rgba fill, int tolerance)
        {
            sx = Math.Max(0, Math.Min(w - 1, sx)); sy = Math.Max(0, Math.Min(h - 1, sy));
            Rgba from = px[sy * w + sx];
            if (from.Same(fill) && tolerance == 0) return;
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            stack.Push(sy * w + sx);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                if (seen[i]) continue;
                seen[i] = true;
                Rgba p = px[i];
                if (Math.Abs(p.r - from.r) + Math.Abs(p.g - from.g) + Math.Abs(p.b - from.b) + Math.Abs(p.a - from.a) > tolerance) continue;
                px[i] = fill;
                int x = i % w, y = i / w;
                if (x > 0) stack.Push(i - 1);
                if (x < w - 1) stack.Push(i + 1);
                if (y > 0) stack.Push(i - w);
                if (y < h - 1) stack.Push(i + w);
            }
        }

        // ---- shapes ----

        // Draws a shape spanning the box from a to b. constrain makes boxes square and lines snap to 45 degrees.
        public static void DrawShape(Rgba[] px, int w, int h, ShapeKind kind, P2 a, P2 b, bool constrain, float stroke,
                                     Rgba outline, Rgba fill, bool doOutline, bool doFill, float opacity)
        {
            if (kind == ShapeKind.Line)
            {
                if (constrain) b = SnapAngle(a, b);
                DrawSdf(px, w, h, p => SdCapsule(p, a, b), Math.Min(a.x, b.x), Math.Max(a.x, b.x), Math.Min(a.y, b.y), Math.Max(a.y, b.y),
                        stroke, outline, outline, true, false, opacity, true);
                return;
            }
            P2 d = b - a;
            float hx = Math.Abs(d.x) * 0.5f, hy = Math.Abs(d.y) * 0.5f;
            if (constrain) { float m = Math.Max(hx, hy); hx = hy = m; }
            float cxx = constrain ? a.x + Math.Sign(d.x == 0 ? 1 : d.x) * hx : (a.x + b.x) * 0.5f;
            float cyy = constrain ? a.y + Math.Sign(d.y == 0 ? 1 : d.y) * hy : (a.y + b.y) * 0.5f;
            if (hx < 0.5f && hy < 0.5f) return;
            hx = Math.Max(hx, 0.5f); hy = Math.Max(hy, 0.5f);
            P2 c = new P2(cxx, cyy);
            Func<P2, float> sdf = Sdf(kind, c, hx, hy);
            DrawSdf(px, w, h, sdf, c.x - hx, c.x + hx, c.y - hy, c.y + hy, stroke, outline, fill, doOutline, doFill, opacity, false);
        }

        static P2 SnapAngle(P2 a, P2 b)
        {
            P2 d = b - a;
            double ang = Math.Atan2(d.y, d.x);
            double snapped = Math.Round(ang / (Math.PI / 4)) * (Math.PI / 4);
            float len = d.Length;
            return new P2(a.x + (float)Math.Cos(snapped) * len, a.y + (float)Math.Sin(snapped) * len);
        }

        static void DrawSdf(Rgba[] px, int w, int h, Func<P2, float> sdf, float minX, float maxX, float minY, float maxY, float stroke,
                            Rgba outline, Rgba fill, bool doOutline, bool doFill, float opacity, bool lineOnly)
        {
            float pad = stroke * 0.5f + 2f;
            int x0 = Math.Max(0, (int)Math.Floor(minX - pad)), x1 = Math.Min(w - 1, (int)Math.Ceiling(maxX + pad));
            int y0 = Math.Max(0, (int)Math.Floor(minY - pad)), y1 = Math.Min(h - 1, (int)Math.Ceiling(maxY + pad));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float s = sdf(new P2(x + 0.5f, y + 0.5f));
                    int i = y * w + x;
                    if (lineOnly)
                    {
                        float cov = Clamp01(0.5f - (s - stroke * 0.5f));
                        if (cov > 0f) px[i] = Blend(px[i], outline, cov * opacity);
                        continue;
                    }
                    if (doFill)
                    {
                        float cov = Clamp01(0.5f - s);
                        if (cov > 0f) px[i] = Blend(px[i], fill, cov * opacity);
                    }
                    if (doOutline)
                    {
                        float cov = Clamp01(0.5f - (Math.Abs(s) - stroke * 0.5f));
                        if (cov > 0f) px[i] = Blend(px[i], outline, cov * opacity);
                    }
                }
        }

        // ---- signed distance functions (negative inside, in pixels) ----

        static Func<P2, float> Sdf(ShapeKind kind, P2 c, float hx, float hy)
        {
            switch (kind)
            {
                case ShapeKind.Rectangle: return p => SdBox(p - c, hx, hy);
                case ShapeKind.RoundedRectangle:
                    {
                        float r = Math.Min(hx, hy) * 0.4f;
                        return p => SdBox(p - c, hx - r, hy - r) - r;
                    }
                case ShapeKind.Ellipse: return p => SdEllipse(p - c, hx, hy);
                default:
                    {
                        P2[] v = Polygon(kind);
                        var scaled = new P2[v.Length];
                        for (int i = 0; i < v.Length; i++) scaled[i] = new P2(c.x + v[i].x * hx, c.y + v[i].y * hy);
                        return p => SdPolygon(scaled, p);
                    }
            }
        }

        static float SdBox(P2 p, float hx, float hy)
        {
            float dx = Math.Abs(p.x) - hx, dy = Math.Abs(p.y) - hy;
            float ox = Math.Max(dx, 0f), oy = Math.Max(dy, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(dx, dy), 0f);
        }

        // Approximation good to well under a pixel for outline widths used here.
        static float SdEllipse(P2 p, float rx, float ry)
        {
            float k0 = new P2(p.x / rx, p.y / ry).Length;
            float k1 = new P2(p.x / (rx * rx), p.y / (ry * ry)).Length;
            if (k1 < 1e-6f) return -Math.Min(rx, ry);
            return k0 * (k0 - 1f) / k1;
        }

        static float SdCapsule(P2 p, P2 a, P2 b)
        {
            P2 pa = p - a, ba = b - a;
            float denom = ba.Dot(ba);
            float t = denom < 1e-6f ? 0f : Clamp01(pa.Dot(ba) / denom);
            return (pa - ba * t).Length;
        }

        static float SdPolygon(P2[] v, P2 p)
        {
            int n = v.Length;
            P2 d0 = p - v[0];
            float d = d0.Dot(d0);
            float s = 1f;
            for (int i = 0, j = n - 1; i < n; j = i, i++)
            {
                P2 e = v[j] - v[i], w2 = p - v[i];
                float ee = e.Dot(e);
                P2 bb = w2 - e * (ee < 1e-9f ? 0f : Clamp01(w2.Dot(e) / ee));
                d = Math.Min(d, bb.Dot(bb));
                bool c1 = p.y >= v[i].y, c2 = p.y < v[j].y, c3 = e.x * w2.y > e.y * w2.x;
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
            }
            return s * (float)Math.Sqrt(d);
        }

        // Unit-box outlines, y up, spanning -1..1.
        static P2[] Polygon(ShapeKind kind)
        {
            switch (kind)
            {
                case ShapeKind.Triangle: return new[] { new P2(0, 1), new P2(1, -1), new P2(-1, -1) };
                case ShapeKind.RightTriangle: return new[] { new P2(-1, 1), new P2(-1, -1), new P2(1, -1) };
                case ShapeKind.Diamond: return new[] { new P2(0, 1), new P2(1, 0), new P2(0, -1), new P2(-1, 0) };
                case ShapeKind.Pentagon: return Regular(5, 90f);
                case ShapeKind.Hexagon: return Regular(6, 0f);
                case ShapeKind.Octagon: return Regular(8, 22.5f);
                case ShapeKind.Star: return StarPoly(5, 0.4f);
                case ShapeKind.Star6: return StarPoly(6, 0.55f);
                case ShapeKind.Arrow:
                    return new[] { new P2(-1, 0.3f), new P2(0.2f, 0.3f), new P2(0.2f, 0.85f), new P2(1, 0), new P2(0.2f, -0.85f), new P2(0.2f, -0.3f), new P2(-1, -0.3f) };
                case ShapeKind.Cross:
                    return new[] { new P2(-0.33f, 1), new P2(0.33f, 1), new P2(0.33f, 0.33f), new P2(1, 0.33f), new P2(1, -0.33f), new P2(0.33f, -0.33f),
                                   new P2(0.33f, -1), new P2(-0.33f, -1), new P2(-0.33f, -0.33f), new P2(-1, -0.33f), new P2(-1, 0.33f), new P2(-0.33f, 0.33f) };
                case ShapeKind.Lightning:
                    return new[] { new P2(0.15f, 1), new P2(-0.75f, -0.1f), new P2(-0.1f, -0.1f), new P2(-0.35f, -1), new P2(0.75f, 0.15f), new P2(0.1f, 0.15f), new P2(0.55f, 1) };
                case ShapeKind.Heart: return HeartPoly();
                default: return new[] { new P2(-1, -1), new P2(1, -1), new P2(1, 1), new P2(-1, 1) };
            }
        }

        // Regular polygon scaled to touch the unit box.
        static P2[] Regular(int n, float startDeg)
        {
            var v = new P2[n];
            float minX = 9, maxX = -9, minY = 9, maxY = -9;
            for (int i = 0; i < n; i++)
            {
                double a = (startDeg + 360.0 * i / n) * Math.PI / 180.0;
                v[i] = new P2((float)Math.Cos(a), (float)Math.Sin(a));
                minX = Math.Min(minX, v[i].x); maxX = Math.Max(maxX, v[i].x); minY = Math.Min(minY, v[i].y); maxY = Math.Max(maxY, v[i].y);
            }
            return Fit(v, minX, maxX, minY, maxY);
        }

        static P2[] StarPoly(int points, float innerRatio)
        {
            var v = new P2[points * 2];
            float minX = 9, maxX = -9, minY = 9, maxY = -9;
            for (int i = 0; i < v.Length; i++)
            {
                double a = (90.0 + 180.0 * i / points) * Math.PI / 180.0;
                float r = i % 2 == 0 ? 1f : innerRatio;
                v[i] = new P2((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
                minX = Math.Min(minX, v[i].x); maxX = Math.Max(maxX, v[i].x); minY = Math.Min(minY, v[i].y); maxY = Math.Max(maxY, v[i].y);
            }
            return Fit(v, minX, maxX, minY, maxY);
        }

        static P2[] HeartPoly()
        {
            const int n = 72;
            var v = new P2[n];
            float minX = 99, maxX = -99, minY = 99, maxY = -99;
            for (int i = 0; i < n; i++)
            {
                double t = Math.PI * 2 * i / n;
                float x = (float)(16 * Math.Pow(Math.Sin(t), 3));
                float y = (float)(13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t));
                v[i] = new P2(x, y);
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            return Fit(v, minX, maxX, minY, maxY);
        }

        static P2[] Fit(P2[] v, float minX, float maxX, float minY, float maxY)
        {
            float cx = (minX + maxX) * 0.5f, cy = (minY + maxY) * 0.5f, sx = (maxX - minX) * 0.5f, sy = (maxY - minY) * 0.5f;
            for (int i = 0; i < v.Length; i++) v[i] = new P2((v[i].x - cx) / sx, (v[i].y - cy) / sy);
            return v;
        }

        // ---- whole-canvas edits ----

        public static Rgba[] FlipHorizontal(Rgba[] px, int w, int h)
        {
            var o = new Rgba[px.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) o[y * w + x] = px[y * w + (w - 1 - x)];
            return o;
        }

        public static Rgba[] FlipVertical(Rgba[] px, int w, int h)
        {
            var o = new Rgba[px.Length];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) o[y * w + x] = px[(h - 1 - y) * w + x];
            return o;
        }

        // Rotates a w x h image by 90 degrees; the result is h x w.
        public static Rgba[] Rotate90(Rgba[] px, int w, int h, bool clockwise)
        {
            var o = new Rgba[px.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int nx = clockwise ? y : h - 1 - y;
                    int ny = clockwise ? w - 1 - x : x;
                    o[ny * h + nx] = px[y * w + x];
                }
            return o;
        }

        public static void Invert(Rgba[] px)
        {
            for (int i = 0; i < px.Length; i++) px[i] = new Rgba((byte)(255 - px[i].r), (byte)(255 - px[i].g), (byte)(255 - px[i].b), px[i].a);
        }

        public static Rgba[] Resample(Rgba[] src, int sw, int sh, int dw, int dh)
        {
            var o = new Rgba[dw * dh];
            for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                    o[y * dw + x] = src[(y * sh / dh) * sw + (x * sw / dw)];
            return o;
        }

        public static Rgba[] CopyRect(Rgba[] px, int w, int x0, int y0, int rw, int rh)
        {
            var o = new Rgba[rw * rh];
            for (int y = 0; y < rh; y++) for (int x = 0; x < rw; x++) o[y * rw + x] = px[(y0 + y) * w + x0 + x];
            return o;
        }

        // Source-over composite of a patch onto the canvas at (x0, y0); the patch is clipped to the canvas.
        public static void PasteRect(Rgba[] px, int w, int h, Rgba[] patch, int pw, int ph, int x0, int y0)
        {
            for (int y = 0; y < ph; y++)
                for (int x = 0; x < pw; x++)
                {
                    int tx = x0 + x, ty = y0 + y;
                    if (tx < 0 || ty < 0 || tx >= w || ty >= h) continue;
                    px[ty * w + tx] = Blend(px[ty * w + tx], patch[y * pw + x], 1f);
                }
        }
    }
}
