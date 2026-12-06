using System;
using System.Threading.Tasks;
using UnityEngine;

namespace LiveryStudio
{
    // Draws one placed object into a view canvas. Uses only managed Unity types.
    public static class ObjectComposite
    {
        public struct Source
        {
            public Color32[] Pixels; public int Width, Height; public ObjectTransform.Box Box;
            // Reflect mirrors the whole box left to right, crop included (give it the crop sides swapped).
            public bool FlipH, FlipV, Reflect, UseTint; public Color Tint; public float Opacity, CentreX, CentreY, PxPerM; public byte Material;
        }

        // Most object pixels sampled per frame while dragging; larger redraws are sampled in blocks until release.
        public const int DraftBudget = 600000, MaxStep = 8;
        const int ParallelFrom = 40000;

        public static int DraftStep(long area) { return area <= DraftBudget ? 1 : Math.Min(MaxStep, (int)Math.Ceiling(Math.Sqrt(area / (double)DraftBudget))); }

        public static void Blend(ref Color32 dst, Color32 src, float a)
        {
            if (a <= 0) return; float pa = dst.a / 255f, outA = a + pa * (1 - a); if (outA <= 0) return;
            dst.r = (byte)Mathf.Clamp((src.r * a + dst.r * pa * (1 - a)) / outA + .5f, 0, 255); dst.g = (byte)Mathf.Clamp((src.g * a + dst.g * pa * (1 - a)) / outA + .5f, 0, 255);
            dst.b = (byte)Mathf.Clamp((src.b * a + dst.b * pa * (1 - a)) / outA + .5f, 0, 255); dst.a = (byte)Mathf.Clamp(outA * 255 + .5f, 0, 255);
        }

        // Per-object values that don't change from pixel to pixel.
        sealed class Sampler
        {
            readonly Source s; readonly float cos, sin, x0, x1, y0, y1;
            public Sampler(Source source)
            {
                s = source; cos = Mathf.Cos(-s.Box.Rotation * Mathf.Deg2Rad); sin = Mathf.Sin(-s.Box.Rotation * Mathf.Deg2Rad);
                ObjectTransform.Visible(s.Box, out x0, out x1, out y0, out y1);
            }
            public bool At(int x, int y, out Color32 result)
            {
                float dx = (x + .5f - s.CentreX) / s.PxPerM, dy = (y + .5f - s.CentreY) / s.PxPerM;
                return AtSurface(dx, dy, out result);
            }
            public bool AtSurface(float dx, float dy, out Color32 result)
            {
                result = default(Color32);
                float lx = dx * cos - dy * sin, ly = dx * sin + dy * cos;
                if (lx < x0 || lx > x1 || ly < y0 || ly > y1) return false;
                float from = x0, to = x1;
                if (s.Reflect) { lx = -lx; from = -x1; to = -x0; }
                if (s.FlipH) lx = from + to - lx; if (s.FlipV) ly = y0 + y1 - ly;
                float fx = (lx + s.Box.W / 2) / s.Box.W * s.Width - .5f, fy = (ly + s.Box.H / 2) / s.Box.H * s.Height - .5f;
                int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy); float tx = fx - ix, ty = fy - iy;
                int ix1 = Math.Max(0, Math.Min(s.Width - 1, ix + 1)), iy1 = Math.Max(0, Math.Min(s.Height - 1, iy + 1));
                ix = Math.Max(0, Math.Min(s.Width - 1, ix)); iy = Math.Max(0, Math.Min(s.Height - 1, iy));
                Color32 a = s.Pixels[iy * s.Width + ix], b = s.Pixels[iy * s.Width + ix1], c = s.Pixels[iy1 * s.Width + ix], d = s.Pixels[iy1 * s.Width + ix1];
                float wa = (1 - tx) * (1 - ty) * a.a, wb = tx * (1 - ty) * b.a, wc = (1 - tx) * ty * c.a, wd = tx * ty * d.a, wt = wa + wb + wc + wd; if (wt <= .5f) return false;
                float r = (a.r * wa + b.r * wb + c.r * wc + d.r * wd) / wt, g = (a.g * wa + b.g * wb + c.g * wc + d.g * wd) / wt, bl = (a.b * wa + b.b * wb + c.b * wc + d.b * wd) / wt, al = wt / 255f;
                if (s.UseTint) { r *= s.Tint.r; g *= s.Tint.g; bl *= s.Tint.b; al *= s.Tint.a; }
                result = new Color32(Byte(r), Byte(g), Byte(bl), Byte(al * s.Opacity * 255)); return true;
            }
            static byte Byte(float v) { v += .5f; return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)v; }
        }

        // Pure white art on a clear or partly clear ground: it can take any colour by multiplying.
        public static bool IsWhiteArt(Color32[] pixels)
        {
            bool visible = false;
            foreach (var p in pixels)
            {
                if (p.a <= 32) continue;
                if (p.r < 240 || p.g < 240 || p.b < 240) return false;
                visible = true;
            }
            return visible;
        }

        public delegate bool SurfaceCoordinates(int x, int y, out float u, out float v);

        public static void DrawSurface(Source source, Color32[] dst, byte[] materials, int[] owner, int target,
            int width, int x0, int y0, int x1, int y1, SurfaceCoordinates coordinates, int step = 1)
        {
            if (x1 < x0 || y1 < y0) return;
            var sampler = new Sampler(source);
            step = Math.Max(1, step);
            Action<int> row = blockY =>
            {
                int top = Math.Max(y0, blockY * step), bottom = Math.Min(y1, blockY * step + step - 1);
                for (int blockX = x0 / step; blockX <= x1 / step; blockX++)
                {
                    int left = Math.Max(x0, blockX * step), right = Math.Min(x1, blockX * step + step - 1);
                    int sampledOwner = -1; bool inside = false; Color32 colour = default(Color32);
                    for (int y = top; y <= bottom; y++) for (int x = left; x <= right; x++)
                    {
                        int i = y * width + x, id = owner[i];
                        if (id == 0 || (target != 0 && id != target)) continue;
                        if (sampledOwner != id) { sampledOwner = id; inside = coordinates(x, y, out float u, out float v) && sampler.AtSurface(u, v, out colour); }
                        if (!inside) continue;
                        if (colour.a == 255) dst[i] = colour; else Blend(ref dst[i], colour, colour.a / 255f);
                        if (colour.a > 90) materials[i] = source.Material;
                    }
                }
            };
            int first = y0 / step, last = y1 / step;
            if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) >= ParallelFrom) Parallel.For(first, last + 1, row);
            else for (int y = first; y <= last; y++) row(y);
        }

        // Blends the object into dst inside the rectangle (inclusive). step > 1 reuses one sample per step x step block.
        public static void Draw(Source source, Color32[] dst, byte[] materials, int[] owner, int canvasWidth, int rx0, int ry0, int rx1, int ry1, int step, bool parallel)
        {
            if (rx1 < rx0 || ry1 < ry0) return;
            var sampler = new Sampler(source); byte material = source.Material;
            int firstRow = ry0 / step, lastRow = ry1 / step;
            Action<int> row = blockY =>
            {
                int top = Math.Max(ry0, blockY * step), bottom = Math.Min(ry1, blockY * step + step - 1);
                int sampleY = Math.Max(ry0, Math.Min(ry1, blockY * step + step / 2));
                for (int blockX = rx0 / step; blockX <= rx1 / step; blockX++)
                {
                    int left = Math.Max(rx0, blockX * step), right = Math.Min(rx1, blockX * step + step - 1);
                    Color32 colour = default(Color32); bool sampled = false, inside = false;
                    for (int y = top; y <= bottom; y++) for (int x = left; x <= right; x++)
                    {
                        int i = y * canvasWidth + x; if (owner[i] == 0) continue;
                        if (!sampled) { sampled = true; inside = sampler.At(step == 1 ? x : Math.Max(rx0, Math.Min(rx1, blockX * step + step / 2)), step == 1 ? y : sampleY, out colour); }
                        if (!inside) continue;
                        if (colour.a == 255) dst[i] = colour; else Blend(ref dst[i], colour, colour.a / 255f);
                        if (colour.a > 90) materials[i] = material;
                    }
                }
            };
            if (parallel && (long)(rx1 - rx0 + 1) * (ry1 - ry0 + 1) >= ParallelFrom) Parallel.For(firstRow, lastRow + 1, row); // rows never share a pixel
            else for (int y = firstRow; y <= lastRow; y++) row(y);
        }
    }
}
