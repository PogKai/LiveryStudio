using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace LiveryStudio
{
    // Small markings are baked from their own finer canvas.
    public sealed partial class Paint3D
    {
        const float CrispSide = 1f, CrispDensity = 420f, CrispLeastGain = 1.4f, CrispMostGain = 4f;
        const int CrispLimit = 96; // object-view pictures per livery, to bound pieces and archive files
        int crispCount;

        // The pixel grid an object is drawn on: a view's own, or a finer one over part of it.
        sealed class ViewGrid { public int width; public int[] owners; public float[] depths; public Vector3 origin, dx, dy; }

        ViewGrid WholeView(int v)
        {
            var f = frames[v];
            return new ViewGrid { width = cw[v], owners = owner[v], depths = depth[v], origin = f.centre - f.right * (f.width * .5f) - f.up * (f.height * .5f), dx = f.right * (f.width / cw[v]), dy = f.up * (f.height / ch[v]) };
        }

        // How much finer than the view picture this object can be drawn; 0 leaves it in the view picture.
        float CrispGain(PaintObject o, int v)
        {
            ObjectTransform.Visible(BoxOf(o), out float x0, out float x1, out float y0, out float y1);
            if (Mathf.Max(x1 - x0, y1 - y0) > CrispSide) return 0;
            float source = Mathf.Max(o.sw / o.widthM, o.sh / o.heightM); // never finer than the original art
            float gain = Mathf.Min(CrispMostGain, Mathf.Min(CrispDensity, source) / PxPerM(v));
            return gain >= CrispLeastGain ? gain : 0;
        }

        bool Overlapping(PaintObject a, PaintObject b, int v)
        {
            BoundsInView(a, v, out int ax0, out int ay0, out int ax1, out int ay1);
            BoundsInView(b, v, out int bx0, out int by0, out int bx1, out int by1);
            return ax0 <= bx1 && bx0 <= ax1 && ay0 <= by1 && by0 <= ay1;
        }

        // One object as its own cropped layer, or null. scratch is a clear view-sized buffer and is left clear.
        LiveryPaintLayer CrispLayer(PaintObject o, int v, float gain, int target, Color32[] scratch, byte[] scratchMaterials, HashSet<int> painted = null)
        {
            int width = cw[v], height = ch[v];
            BoundsInView(o, v, out int a, out int b, out int c, out int d);
            a = Mathf.Max(a, 0); b = Mathf.Max(b, 0); c = Mathf.Min(c, width - 1); d = Mathf.Min(d, height - 1);
            if (c < a || d < b) return null;
            // The bounds of a wrapped image are generous, so measure what it really covers.
            CompositeObject(o, v, scratch, scratchMaterials, a, b, c, d, 1, target);
            int minX = width, minY = height, maxX = -1, maxY = -1;
            for (int y = b; y <= d; y++)
                for (int x = a; x <= c; x++)
                {
                    int i = y * width + x;
                    if (scratch[i].a > 0) { minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y); }
                    scratch[i] = default(Color32); scratchMaterials[i] = 0;
                }
            if (maxX < 0) return null;

            // A layer has one scale, so the crop keeps the view's proportions.
            const int margin = 3;
            float share = Mathf.Clamp(Mathf.Max((maxX - minX + 1 + 2 * margin) / (float)width, (maxY - minY + 1 + 2 * margin) / (float)height), .01f, 1f);
            float spanX = share * width, spanY = share * height;
            float left = (minX + maxX + 1) * .5f - spanX * .5f, bottom = (minY + maxY + 1) * .5f - spanY * .5f;
            int w = Mathf.Max(8, Mathf.CeilToInt(spanX * gain)), h = Mathf.Max(8, Mathf.CeilToInt(spanY * gain));
            float stepX = spanX / w, stepY = spanY / h;
            var grid = CropGrid(v, left, bottom, w, h, stepX, stepY);
            var colours = new Color32[w * h]; var materials = new byte[w * h];
            var source = SourceOf(o, v);
            if (o.wrap != null) RasterWrappedImage(o, v, source, colours, materials, 0, 0, w - 1, h - 1, target, 1, grid);
            else
            {
                source.CentreX = (source.CentreX - left) / stepX; source.CentreY = (source.CentreY - bottom) / stepY; source.PxPerM /= stepX;
                ObjectComposite.Draw(source, colours, materials, grid.owners, w, 0, 0, w - 1, h - 1, 1, true);
            }

            double red = 0, green = 0, blue = 0; int count = 0;
            for (int i = 0; i < colours.Length; i++)
            {
                var colour = colours[i]; if (colour.a == 0) continue;
                red += colour.r; green += colour.g; blue += colour.b; count++; painted?.Add(grid.owners[i]);
            }
            if (count == 0) return null;
            var texture = PaintKit.NewCanvas(w, h); texture.SetPixels32(colours); texture.Apply();
            var paint = mats[o.mat];
            return new LiveryPaintLayer
            {
                name = CrispName + (o.mat == 0 ? "" : " - " + paint.name), canvas = texture, detail = true, scale = share,
                offset = new Vector2((left + spanX * .5f) / width - .5f, (bottom + spanY * .5f) / height - .5f),
                matSpec = paint.spec, matGloss = paint.gloss, matMetal = paint.metal, hasFrame = true, frameCentre = frames[v].centre, frameSize = new Vector2(frames[v].width, frames[v].height),
                matTint = new Color((float)(red / count / 255), (float)(green / count / 255), (float)(blue / count / 255), 1)
            };
        }

        public const string CrispName = "3D paint objects crisp";

        // A flat object in a side view that stays off the covered wings and fins behind it.
        bool FrontOnly(PaintObject o, int v) { return o.wrap == null && !o.paintBehind && v >= 2; }

        // Whether a wing or fin lies inside the object's box in this view, seen or covered.
        bool OverFin(PaintObject o, int v)
        {
            BoundsInView(o, v, out int a, out int b, out int c, out int d);
            foreach (var clone in cloneOrder)
            {
                if (!clone.paintable || !LiveryPainter.SharesOccludedFinPaint(clone.part, v)) continue;
                var box = clone.mesh.bounds; float x0 = float.MaxValue, x1 = float.MinValue, y0 = x0, y1 = x1;
                for (int k = 0; k < 8; k++)
                {
                    var corner = box.center + Vector3.Scale(box.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    var uv = UV(frames[v], clone.world.MultiplyPoint3x4(corner));
                    x0 = Mathf.Min(x0, uv.x); x1 = Mathf.Max(x1, uv.x); y0 = Mathf.Min(y0, uv.y); y1 = Mathf.Max(y1, uv.y);
                }
                if (x0 * cw[v] <= c && x1 * cw[v] >= a && y0 * ch[v] <= d && y1 * ch[v] >= b) return true;
            }
            return false;
        }

        // Surface owners come from the nearest view pixel; depth is blended so wrapped art stays smooth.
        ViewGrid CropGrid(int v, float left, float bottom, int w, int h, float stepX, float stepY)
        {
            var whole = WholeView(v); int width = cw[v], height = ch[v]; var mask = keepOff[v];
            var grid = new ViewGrid { width = w, owners = new int[w * h], depths = new float[w * h], origin = whole.origin + whole.dx * left + whole.dy * bottom, dx = whole.dx * stepX, dy = whole.dy * stepY };
            Parallel.For(0, h, y =>
            {
                float fy = bottom + (y + .5f) * stepY; int iy = (int)Math.Floor(fy);
                if (iy < 0 || iy >= height) return;
                for (int x = 0; x < w; x++)
                {
                    float fx = left + (x + .5f) * stepX; int ix = (int)Math.Floor(fx);
                    if (ix < 0 || ix >= width) continue;
                    int at = iy * width + ix, id = whole.owners[at];
                    if (id == 0 || (mask != null && mask[at])) continue;
                    int x0 = (int)Math.Floor(fx - .5f), y0 = (int)Math.Floor(fy - .5f);
                    float tx = fx - .5f - x0, ty = fy - .5f - y0, near = whole.depths[at], sum = 0, weight = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int sx = x0 + (k & 1), sy = y0 + (k >> 1);
                        if (sx < 0 || sy < 0 || sx >= width || sy >= height) continue;
                        int s = sy * width + sx;
                        if (whole.owners[s] != id || Math.Abs(whole.depths[s] - near) > .1f) continue;
                        float share = ((k & 1) == 0 ? 1 - tx : tx) * ((k >> 1) == 0 ? 1 - ty : ty);
                        sum += whole.depths[s] * share; weight += share;
                    }
                    grid.owners[y * w + x] = id; grid.depths[y * w + x] = weight > 1e-4f ? sum / weight : near;
                }
            });
            return grid;
        }
    }
}
