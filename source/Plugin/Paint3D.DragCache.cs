using System;
using UnityEngine;

namespace LiveryStudio
{
    // Keeps object drags smooth.
    public sealed partial class Paint3D
    {
        readonly Color32[][] dragPaint = new Color32[4][]; readonly byte[][] dragPaintMi = new byte[4][];
        Color32[] before;

        bool ObjectDragging { get { return handleDrag >= 0 || objectDrag; } }

        // Paint under the objects can't change while one is dragged, so it is flattened once.
        bool FromDragCache(int v, Color32[] dst, byte[] dstMi, int x0, int y0, int x1, int y1)
        {
            if (!ObjectDragging || !MouseHeld || partPictures[v].Count > 0) return false;
            int W = cw[v];
            if (dragPaint[v] == null)
            {
                var pixels = new Color32[W * ch[v]]; var materials = new byte[pixels.Length];
                if (under[v] != null) Array.Copy(under[v], pixels, pixels.Length);
                foreach (var s in sheets) if (s.visible) LayOver(pixels, materials, PixelsOf(s, v), MaterialsOf(s, v), W, 0, 0, W - 1, ch[v] - 1);
                dragPaint[v] = pixels; dragPaintMi[v] = materials;
            }
            CopyRows(dragPaint[v], dst, W, x0, y0, x1, y1);
            for (int y = y0; y <= y1; y++) Array.Copy(dragPaintMi[v], y * W + x0, dstMi, y * W + x0, x1 - x0 + 1);
            return true;
        }

        void ForgetDragCache() { for (int v = 0; v < 4; v++) { dragPaint[v] = null; dragPaintMi[v] = null; } }

        static void CopyRows(Color32[] from, Color32[] to, int width, int x0, int y0, int x1, int y1)
        {
            for (int y = y0; y <= y1; y++) Array.Copy(from, y * width + x0, to, y * width + x0, x1 - x0 + 1);
        }

        void Remember(int v, int x0, int y0, int x1, int y1)
        {
            int w = x1 - x0 + 1, size = w * (y1 - y0 + 1);
            if (before == null || before.Length < size) before = new Color32[size];
            for (int y = y0; y <= y1; y++) Array.Copy(cx[v], y * cw[v] + x0, before, (y - y0) * w, w);
        }

        bool SameAsBefore(int v, int x0, int y0, int x1, int y1)
        {
            int w = x1 - x0 + 1;
            for (int y = y0; y <= y1; y++)
                for (int x = 0; x < w; x++)
                {
                    var a = before[(y - y0) * w + x]; var b = cx[v][y * cw[v] + x0 + x];
                    if (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a) return false;
                }
            return true;
        }
    }
}
