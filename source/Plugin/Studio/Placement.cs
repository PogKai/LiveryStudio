using System;
using UnityEngine;

namespace LiveryStudio
{
    // Moving, resizing and turning a loaded livery layer. A layer picture sits on its view frame as
    // uv = 0.5 + offset + R(rotation) * scale * (canvas point - 0.5). Positions here are metres from the frame centre.
    public static class Placement
    {
        public const float MinScale = .05f, MaxScale = 20f;

        public static P2 Move(P2 p, P2 pivot, P2 move, float scale, float degrees)
        {
            return pivot + ObjectTransform.Rotate(p - pivot, degrees) * scale + move;
        }

        // Move and resize without touching the picture: only the stored offset and scale change.
        public static void Fields(float offsetX, float offsetY, float scale, float frameW, float frameH, P2 pivot, P2 move, float resize, out float newX, out float newY, out float newScale)
        {
            newX = offsetX * resize + (pivot.x * (1 - resize) + move.x) / frameW;
            newY = offsetY * resize + (pivot.y * (1 - resize) + move.y) / frameH;
            newScale = scale * resize;
        }

        // Where a canvas point (0..1) of a layer lies, in metres from the frame centre.
        public static P2 CanvasToFrame(float a, float b, float offsetX, float offsetY, float scale, float rotation, float frameW, float frameH)
        {
            P2 turned = ObjectTransform.Rotate(new P2((a - .5f) * scale, (b - .5f) * scale), rotation);
            return new P2((offsetX + turned.x) * frameW, (offsetY + turned.y) * frameH);
        }

        // Bounds of the painted pixels as canvas fractions; false when the picture is empty.
        public static bool Content(Color32[] pixels, int width, int height, out float a0, out float b0, out float a1, out float b1)
        {
            int x0 = width, y0 = height, x1 = -1, y1 = -1;
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                if (pixels[y * width + x].a > 8) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            a0 = x0 / (float)width; a1 = (x1 + 1) / (float)width; b0 = y0 / (float)height; b1 = (y1 + 1) / (float)height;
            return x1 >= 0;
        }

        // Turns a picture about a point, measured in metres so shapes don't shear. The result covers the same
        // proportions as the frame (as the stored scale requires), at the same pixel density, up to maxSide.
        // 'to' maps canvas fractions to metres for the source (offset, scale, no rotation).
        public static Color32[] Turn(Color32[] source, int width, int height, float offsetX, float offsetY, float scale, float frameW, float frameH, P2 pivot, float degrees, int maxSide,
            out int outWidth, out int outHeight, out float outOffsetX, out float outOffsetY, out float outScale)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, a0, b0, a1, b1;
            if (!Content(source, width, height, out a0, out b0, out a1, out b1)) { a0 = b0 = 0; a1 = b1 = 1; }
            foreach (var corner in new[] { new P2(a0, b0), new P2(a1, b0), new P2(a1, b1), new P2(a0, b1) })
            {
                P2 p = Move(CanvasToFrame(corner.x, corner.y, offsetX, offsetY, scale, 0, frameW, frameH), pivot, new P2(0, 0), 1, degrees);
                x0 = Math.Min(x0, p.x); x1 = Math.Max(x1, p.x); y0 = Math.Min(y0, p.y); y1 = Math.Max(y1, p.y);
            }
            outScale = Math.Max(.001f, Math.Max((x1 - x0) / frameW, (y1 - y0) / frameH) * 1.02f);
            outOffsetX = (x0 + x1) / 2 / frameW; outOffsetY = (y0 + y1) / 2 / frameH;
            float wide = width * outScale / scale, tall = height * outScale / scale, shrink = Math.Min(1, maxSide / Math.Max(wide, tall));
            outWidth = Math.Max(4, (int)Math.Ceiling(wide * shrink)); outHeight = Math.Max(4, (int)Math.Ceiling(tall * shrink));
            var result = new Color32[outWidth * outHeight];
            double r = -degrees * Math.PI / 180; float cos = (float)Math.Cos(r), sin = (float)Math.Sin(r);
            int ow = outWidth, oh = outHeight; float os = outScale, ox = outOffsetX, oy = outOffsetY;
            System.Threading.Tasks.Parallel.For(0, oh, y =>
            {
                for (int x = 0; x < ow; x++)
                {
                    float mx = (ox + ((x + .5f) / ow - .5f) * os) * frameW - pivot.x, my = (oy + ((y + .5f) / oh - .5f) * os) * frameH - pivot.y;
                    float sx = pivot.x + mx * cos - my * sin, sy = pivot.y + mx * sin + my * cos;
                    float a = (sx / frameW - offsetX) / scale + .5f, b = (sy / frameH - offsetY) / scale + .5f;
                    if (a < 0 || a >= 1 || b < 0 || b >= 1) continue;
                    result[y * ow + x] = Sample(source, width, height, a * width - .5f, b * height - .5f);
                }
            });
            return result;
        }

        // For Warp: maps a destination uv to the source uv that undoes a move, resize and turn measured in metres.
        public static float[] Inverse(float frameW, float frameH, P2 pivot, P2 move, float scale, float degrees)
        {
            System.Func<float, float, P2> back = (u, v) =>
            {
                P2 p = new P2((u - .5f) * frameW, (v - .5f) * frameH);
                P2 q = pivot + ObjectTransform.Rotate(p - pivot - move, -degrees) * (1 / scale);
                return new P2(q.x / frameW + .5f, q.y / frameH + .5f);
            };
            P2 o = back(0, 0), x = back(1, 0), y = back(0, 1);
            return new[] { x.x - o.x, y.x - o.x, o.x, x.y - o.y, y.y - o.y, o.y };
        }

        // Redraws a painted canvas through an affine map from destination uv to source uv: su = m0 u + m1 v + m2,
        // sv = m3 u + m4 v + m5. Colour is smoothed; the paint material of the nearest source pixel is kept.
        public static void Warp(Color32[] source, byte[] materials, int sw, int sh, int dw, int dh, float[] m, out Color32[] pixels, out byte[] outMaterials)
        {
            var result = new Color32[dw * dh]; var kinds = new byte[dw * dh];
            System.Threading.Tasks.Parallel.For(0, dh, y =>
            {
                float v = (y + .5f) / dh;
                for (int x = 0; x < dw; x++)
                {
                    float u = (x + .5f) / dw, su = m[0] * u + m[1] * v + m[2], sv = m[3] * u + m[4] * v + m[5];
                    if (su < 0 || su >= 1 || sv < 0 || sv >= 1) continue;
                    var c = Sample(source, sw, sh, su * sw - .5f, sv * sh - .5f); if (c.a == 0) continue;
                    result[y * dw + x] = c;
                    int at = System.Math.Min(sh - 1, (int)(sv * sh)) * sw + System.Math.Min(sw - 1, (int)(su * sw));
                    kinds[y * dw + x] = materials[at];
                }
            });
            pixels = result; outMaterials = kinds;
        }

        // Bilinear on premultiplied colour, so edges don't fringe.
        internal static Color32 Sample(Color32[] s, int w, int h, float fx, float fy)
        {
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy); float tx = fx - x0, ty = fy - y0;
            int x1 = Math.Max(0, Math.Min(w - 1, x0 + 1)), y1 = Math.Max(0, Math.Min(h - 1, y0 + 1)); x0 = Math.Max(0, Math.Min(w - 1, x0)); y0 = Math.Max(0, Math.Min(h - 1, y0));
            Color32 a = s[y0 * w + x0], b = s[y0 * w + x1], c = s[y1 * w + x0], d = s[y1 * w + x1];
            float wa = (1 - tx) * (1 - ty) * a.a, wb = tx * (1 - ty) * b.a, wc = (1 - tx) * ty * c.a, wd = tx * ty * d.a, total = wa + wb + wc + wd;
            if (total <= .5f) return default(Color32);
            return new Color32((byte)((a.r * wa + b.r * wb + c.r * wc + d.r * wd) / total + .5f), (byte)((a.g * wa + b.g * wb + c.g * wc + d.g * wd) / total + .5f),
                (byte)((a.b * wa + b.b * wb + c.b * wc + d.b * wd) / total + .5f), (byte)Math.Min(255f, total + .5f));
        }
    }
}
