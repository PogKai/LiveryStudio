using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    public class LiveryPaintLayer
    {
        public string name = "Paint";
        public int surface;
        public string partNames = "", hostPart = "";
        public uint hostId;
        public Vector3 hostPosition;
        public bool detail;
        public bool frontOnly; // covered wings and fins do not share this layer's side paint
        public Texture2D canvas;
        public float scale = 1, rotation, opacity = 1;
        // The studio's move, resize and turn of this picture; the stored picture itself is not changed.
        public Vector3 placeMove, placePivot; public float placeScale = 1, placeTurn; public bool keepParts;
        public float[] placeWarp; // pulled grid, see LayerWarp; replaced, never edited
        public bool Placed { get { return placeMove != Vector3.zero || Mathf.Abs(placeScale - 1) > 1e-4f || Mathf.Abs(placeTurn) > 1e-3f || placeWarp != null; } }
        public Vector2 offset;
        public bool mirror, visible = true;
        public float matSpec = -1, matGloss = .5f, matMetal; public Color matTint = Color.white;
        public bool HasMaterial { get { return matSpec >= 0; } }
        // The view frame (centre and size in metres) the canvas was painted against, so it can be remapped when the craft's bounds change.
        public bool hasFrame; public Vector3 frameCentre; public Vector2 frameSize;
    }

    // One of the studio's paint layers, kept beside the flattened paint so it can be edited again.
    public sealed class LiveryPaintSheetRecord
    {
        public string Name = "Paint"; public bool Visible = true, Linked, Active, Stretch;
        public readonly List<Vector3> Materials = new List<Vector3>(); // gloss settings (spec, gloss, metal) by index
        public readonly Color32[][] Pixels = new Color32[4][]; public readonly byte[][] MaterialMap = new byte[4][];
        public readonly int[] Width = new int[4], Height = new int[4];
        public readonly Vector3[] FrameCentre = new Vector3[4]; public readonly Vector2[] FrameSize = new Vector2[4];
    }

    // One editable object (image / text / shape) of a 3D paint session, kept with the livery so it can be edited again.
    public sealed class LiveryObjectRecord { public ConfigNode node; public byte[] png; }

    public static class LiveryRemap
    {
        // Resamples a canvas painted against one view frame onto another frame of the same view, so paint stays on the same spot of the craft.
        public static Texture2D Resample(Texture2D src, Vector3 oldCentre, Vector2 oldSize, LiveryFrame target, int width, int height)
        {
            var from = src.GetPixels32(); int sw = src.width, sh = src.height; var to = new Color32[width * height];
            Vector3 shift = target.centre - oldCentre; float ox = Vector3.Dot(shift, target.right), oy = Vector3.Dot(shift, target.up);
            float newW = target.width, newH = target.height, oldW = oldSize.x, oldH = oldSize.y;
            System.Threading.Tasks.Parallel.For(0, height, y => { for (int x = 0; x < width; x++)
            {
                float u = (x + .5f) / width - .5f, v = (y + .5f) / height - .5f;
                float uo = (ox + u * newW) / oldW + .5f, vo = (oy + v * newH) / oldH + .5f;
                if (uo < 0 || uo >= 1 || vo < 0 || vo >= 1) continue;
                float fx = uo * sw - .5f, fy = vo * sh - .5f; int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, sw - 1), y0 = Mathf.Clamp(Mathf.FloorToInt(fy), 0, sh - 1), x1 = Mathf.Min(sw - 1, x0 + 1), y1 = Mathf.Min(sh - 1, y0 + 1);
                float tx = Mathf.Clamp01(fx - x0), ty = Mathf.Clamp01(fy - y0);
                Color32 a = from[y0 * sw + x0], b = from[y0 * sw + x1], c = from[y1 * sw + x0], d = from[y1 * sw + x1];
                // weight colour by alpha so transparent neighbours do not bleed
                float wa = (1 - tx) * (1 - ty) * a.a, wb = tx * (1 - ty) * b.a, wc = (1 - tx) * ty * c.a, wd = tx * ty * d.a, wt = wa + wb + wc + wd; if (wt <= 0) continue;
                to[y * width + x] = new Color32((byte)((a.r * wa + b.r * wb + c.r * wc + d.r * wd) / wt + .5f), (byte)((a.g * wa + b.g * wb + c.g * wc + d.g * wd) / wt + .5f), (byte)((a.b * wa + b.b * wb + c.b * wc + d.b * wd) / wt + .5f),
                    (byte)Mathf.Clamp(((1 - tx) * (1 - ty) * a.a + tx * (1 - ty) * b.a + (1 - tx) * ty * c.a + tx * ty * d.a) + .5f, 0, 255));
            } });
            var result = PaintKit.NewCanvas(width, height); result.SetPixels32(to); result.Apply(); return result;
        }
    }

    public static class LiveryComposite
    {
        public static Texture2D Render(IEnumerable<LiveryPaintLayer> layers, int width, int height)
        {
            var result = new Color32[width * height];
            foreach (var layer in layers)
            {
                if (!layer.visible || layer.opacity <= 0 || layer.canvas == null) continue;
                var src = layer.canvas.GetPixels32(); int sw = layer.canvas.width, sh = layer.canvas.height;
                float angle = layer.rotation * Mathf.Deg2Rad, co = Mathf.Cos(angle), si = Mathf.Sin(angle);
                System.Threading.Tasks.Parallel.For(0, height, y => { for (int x = 0; x < width; x++)
                {
                    float u = (x + .5f) / width - .5f - layer.offset.x, v = (y + .5f) / height - .5f - layer.offset.y;
                    float a = (u * co + v * si) / layer.scale + .5f, b = (-u * si + v * co) / layer.scale + .5f;
                    if (layer.mirror) a = Mathf.Abs(a - .5f) + .5f;
                    if (a < 0 || a >= 1 || b < 0 || b >= 1) continue;
                    float fx = a * sw - .5f, fy = b * sh - .5f;
                    int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, sw - 1), y0 = Mathf.Clamp(Mathf.FloorToInt(fy), 0, sh - 1);
                    int x1 = Mathf.Min(sw - 1, x0 + 1), y1 = Mathf.Min(sh - 1, y0 + 1);
                    float tx = Mathf.Clamp01(fx - x0), ty = Mathf.Clamp01(fy - y0);
                    var c00 = src[y0 * sw + x0]; var c10 = src[y0 * sw + x1]; var c01 = src[y1 * sw + x0]; var c11 = src[y1 * sw + x1];
                    float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
                    float alpha = c00.a * w00 + c10.a * w10 + c01.a * w01 + c11.a * w11;
                    if (alpha <= 0) continue;
                    float r = (c00.r * c00.a * w00 + c10.r * c10.a * w10 + c01.r * c01.a * w01 + c11.r * c11.a * w11) / alpha;
                    float g = (c00.g * c00.a * w00 + c10.g * c10.a * w10 + c01.g * c01.a * w01 + c11.g * c11.a * w11) / alpha;
                    float bl = (c00.b * c00.a * w00 + c10.b * c10.a * w10 + c01.b * c01.a * w01 + c11.b * c11.a * w11) / alpha;
                    int at = y * width + x; var dst = result[at]; float sa = alpha / 255 * layer.opacity, da = dst.a / 255f, oa = sa + da * (1 - sa);
                    result[at] = new Color32(Byte((r * sa + dst.r * da * (1 - sa)) / oa), Byte((g * sa + dst.g * da * (1 - sa)) / oa), Byte((bl * sa + dst.b * da * (1 - sa)) / oa), Byte(oa * 255));
                } });
            }
            var texture = PaintKit.NewCanvas(width, height); texture.SetPixels32(result); texture.Apply(); return texture;
        }
        static byte Byte(float value) { return (byte)Mathf.Clamp(Mathf.RoundToInt(value), 0, 255); }
    }
}
