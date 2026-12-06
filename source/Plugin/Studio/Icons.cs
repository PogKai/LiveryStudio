using System;

namespace LiveryStudio
{
    public enum Icon
    {
        Move, Brush, Eraser, Fill, Gradient, Eyedropper, Shapes, Text, Image, Mask,
        Line, DashedLine, Mirror, Undo, Redo, Eye, EyeOff, Duplicate, Trash, Up, Down, Bake, Lock, Unlock,
        FlipH, FlipV, AlignLeft, AlignCentre, AlignRight, Bold, Italic, Frame, Close, ChevronDown, ChevronRight, Swap, Stamp, FreeShape, EditPoints, Link, NewLayer
    }

    // Monochrome icons drawn from geometry on a 24-unit grid, so they stay sharp at any UI size. No Unity types.
    public static class IconArt
    {
        // Coverage 0..1, row 0 at the top.
        public static float[] Render(Icon icon, int size)
        {
            var p = new Pen(size);
            switch (icon)
            {
                case Icon.Move: p.Fill(6, 3, 6, 19, 10.2f, 15, 12.8f, 21, 15.6f, 19.8f, 13, 14, 19, 14); break;
                case Icon.Brush: p.Line(20, 4, 11.5f, 12.5f, 3); p.Fill(9, 12, 12, 15, 10.5f, 18.2f, 7.5f, 20, 3.5f, 20.5f, 5.6f, 18, 5.8f, 14.8f); break;
                case Icon.Eraser: p.Path(1.8f, true, 3.5f, 15, 13.5f, 5, 20.5f, 12, 12.5f, 20, 8.5f, 20); p.Fill(3.5f, 15, 8, 10.5f, 15, 17.5f, 12.5f, 20, 8.5f, 20); p.Line(12, 20.5f, 21, 20.5f, 1.8f); break;
                case Icon.Fill: p.Path(1.8f, true, 4, 12, 11, 5, 18, 12, 11, 19); p.Fill(4, 12, 18, 12, 11, 19); p.Line(8, 3, 11, 5, 1.8f); p.Fill(20, 13.5f, 22.3f, 17.6f, 20, 20, 17.7f, 17.6f); break;
                case Icon.Gradient: p.Box(3.5f, 5, 17, 14, 1.6f); p.FillBox(4, 5.5f, 5, 13); p.FillBox(10.2f, 5.5f, 3, 13); p.FillBox(14.6f, 5.5f, 1.8f, 13); p.FillBox(17.8f, 5.5f, .9f, 13); break;
                case Icon.Eyedropper: p.Line(4.5f, 19.5f, 5.5f, 18.5f, 2); p.Path(1.7f, true, 6, 15.5f, 13, 8.5f, 15.5f, 11, 8.5f, 18, 5.5f, 18.5f); p.Line(11.5f, 7, 17, 12.5f, 2.2f); p.Line(15.5f, 8.5f, 19, 5, 4.6f); break;
                case Icon.Shapes: p.Box(3, 3, 11.5f, 11.5f, 1.8f); p.Disc(15, 15, 6.8f, true); p.Disc(15, 15, 5.6f); break;
                case Icon.Text: p.Line(5, 5, 19, 5, 2.4f); p.Line(5, 5, 5, 8, 1.8f); p.Line(19, 5, 19, 8, 1.8f); p.Line(12, 5, 12, 19, 2.4f); p.Line(9, 19.5f, 15, 19.5f, 1.8f); break;
                case Icon.Image: p.Box(3, 4.5f, 18, 15, 1.8f); p.Disc(8.5f, 9.5f, 1.9f); p.Fill(4.5f, 18, 10, 12.5f, 12.8f, 15.2f, 16, 11, 19.5f, 15.5f, 19.5f, 18); break;
                case Icon.Mask: p.Path(1.8f, true, 12, 3, 20, 6, 19, 14, 12, 21, 5, 14, 4, 6); p.Line(8.5f, 15.5f, 15.5f, 8.5f, 2); break;
                case Icon.Stamp: p.Disc(12, 6.5f, 3.5f); p.FillBox(10, 8, 4, 6); p.Fill(5, 17, 6.5f, 13.5f, 17.5f, 13.5f, 19, 17); p.Line(5, 20, 19, 20, 2); break;
                case Icon.Line: p.Line(6, 18, 18, 6, 2); p.Disc(5.5f, 18.5f, 2.4f); p.Disc(18.5f, 5.5f, 2.4f); break;
                case Icon.DashedLine: p.Line(4, 20, 7.5f, 16.5f, 2.4f); p.Line(10.2f, 13.8f, 13.8f, 10.2f, 2.4f); p.Line(16.5f, 7.5f, 20, 4, 2.4f); break;
                case Icon.Mirror: Dashes(p, true); p.Fill(9, 7, 9, 17, 2.5f, 17); p.Path(1.4f, true, 15, 7, 15, 17, 21.5f, 17); break;
                case Icon.FlipH: Dashes(p, true); p.Fill(3, 12, 9, 7, 9, 17); p.Path(1.4f, true, 21, 12, 15, 7, 15, 17); break;
                case Icon.FlipV: Dashes(p, false); p.Fill(12, 3, 17, 9, 7, 9); p.Path(1.4f, true, 12, 21, 17, 15, 7, 15); break;
                case Icon.Undo: p.Arc(13, 14, 6.5f, 180, 400, 2); p.Fill(2.5f, 12, 10.5f, 12, 6.5f, 17.5f); break;
                case Icon.Redo: p.Arc(11, 14, 6.5f, 140, 360, 2); p.Fill(13.5f, 12, 21.5f, 12, 17.5f, 17.5f); break;
                case Icon.Eye: EyeShape(p); break;
                case Icon.EyeOff: EyeShape(p); p.Line(4.5f, 19.5f, 19.5f, 4.5f, 4, true); p.Line(5, 19, 19, 5, 1.8f); break;
                case Icon.Duplicate: p.Box(4, 4, 11, 11, 1.7f); p.FillBox(8, 8, 13, 13, true); p.Box(9, 9, 11, 11, 1.7f); break;
                case Icon.Trash: p.Line(4, 6.5f, 20, 6.5f, 2); p.Path(1.7f, false, 9, 6, 9.5f, 3.8f, 14.5f, 3.8f, 15, 6); p.Path(1.7f, false, 6.5f, 8, 7.5f, 20.5f, 16.5f, 20.5f, 17.5f, 8); p.Line(10, 10, 10.3f, 17.5f, 1.4f); p.Line(14, 10, 13.7f, 17.5f, 1.4f); break;
                case Icon.Up: p.Path(2.4f, false, 6, 14.5f, 12, 8.5f, 18, 14.5f); break;
                case Icon.Down: p.Path(2.4f, false, 6, 9.5f, 12, 15.5f, 18, 9.5f); break;
                case Icon.ChevronDown: p.Fill(7, 9.5f, 17, 9.5f, 12, 15.5f); break;
                case Icon.ChevronRight: p.Fill(9.5f, 7, 15.5f, 12, 9.5f, 17); break;
                case Icon.Bake: p.Line(12, 3, 12, 11.5f, 2.2f); p.Fill(7.5f, 10, 16.5f, 10, 12, 15.5f); p.Path(2, false, 4, 15, 4, 20, 20, 20, 20, 15); break;
                case Icon.Lock: p.FillBox(5.5f, 11, 13, 9.5f); p.Arc(12, 10, 4.2f, 180, 360, 2); p.Disc(12, 15.5f, 1.5f, true); break;
                case Icon.Unlock: p.Box(5.5f, 11, 13, 9.5f, 1.7f); p.Arc(9, 8, 4.2f, 180, 360, 2); p.Line(13.2f, 8, 13.2f, 11, 2); break;
                case Icon.AlignLeft: Rows(p, 0); break;
                case Icon.AlignCentre: Rows(p, .5f); break;
                case Icon.AlignRight: Rows(p, 1); break;
                case Icon.Bold: p.Path(3, false, 7.5f, 5, 7.5f, 19, 14, 19, 16.5f, 17, 16.5f, 14, 14, 12, 7.5f, 12); p.Path(3, false, 7.5f, 5, 13.5f, 5, 15.5f, 7, 15.5f, 10, 13.5f, 12); break;
                case Icon.Italic: p.Line(14.5f, 5, 9.5f, 19, 2.2f); p.Line(11.5f, 5, 18, 5, 2); p.Line(6, 19, 12.5f, 19, 2); break;
                case Icon.Frame: p.Path(2, false, 4, 9, 4, 4, 9, 4); p.Path(2, false, 15, 4, 20, 4, 20, 9); p.Path(2, false, 20, 15, 20, 20, 15, 20); p.Path(2, false, 9, 20, 4, 20, 4, 15); p.Disc(12, 12, 2.5f); break;
                case Icon.Close: p.Line(6.5f, 6.5f, 17.5f, 17.5f, 2.2f); p.Line(17.5f, 6.5f, 6.5f, 17.5f, 2.2f); break;
                case Icon.FreeShape: p.Path(1.8f, true, 4.5f, 18.5f, 7, 6, 18.5f, 4.5f, 15, 11.5f, 20, 18); foreach (var at in new[] { new[] { 4.5f, 18.5f }, new[] { 7f, 6 }, new[] { 18.5f, 4.5f }, new[] { 15f, 11.5f }, new[] { 20f, 18 } }) p.FillBox(at[0] - 2.2f, at[1] - 2.2f, 4.4f, 4.4f); break;
                case Icon.EditPoints: p.Path(1.6f, false, 4, 19, 9, 7, 19, 9); p.FillBox(1.6f, 16.6f, 4.8f, 4.8f); p.FillBox(6.6f, 4.6f, 4.8f, 4.8f); p.FillBox(16.6f, 6.6f, 4.8f, 4.8f); p.Fill(13, 12, 13, 22, 15.8f, 19.4f, 17.6f, 22.6f, 19.6f, 21.5f, 17.8f, 18.4f, 21.4f, 18.4f); break;
                case Icon.Link: p.Path(1.9f, true, 4, 14.5f, 8.5f, 10, 12, 10, 12, 13.5f, 7.5f, 18, 4, 18); p.Path(1.9f, true, 12, 6, 16.5f, 6, 20, 6, 20, 9.5f, 15.5f, 14, 12, 14, 12, 10.5f); p.Line(9.5f, 14.5f, 14.5f, 9.5f, 1.9f); break;
                case Icon.NewLayer: p.Box(4, 4, 16, 16, 1.7f); p.Line(12, 8, 12, 16, 2.2f); p.Line(8, 12, 16, 12, 2.2f); break;
                case Icon.Swap: p.Arc(9, 15, 8, 270, 360, 1.8f); p.Fill(5, 7, 10, 3.5f, 10, 10.5f); p.Fill(13.5f, 14, 20.5f, 14, 17, 19); break;
            }
            return p.Coverage;
        }

        // The outline of a placeable shape, from the same points the painter fills.
        public static float[] Shape(int shape, int size)
        {
            var p = new Pen(size); var points = ShapeGeometry.Points(shape, 24);
            var flat = new float[points.Length * 2]; for (int i = 0; i < points.Length; i++) { flat[i * 2] = points[i].x; flat[i * 2 + 1] = points[i].y; }
            p.Fill(flat); return p.Coverage;
        }

        static void Dashes(Pen p, bool vertical) { for (float t = 3; t < 21; t += 5) if (vertical) p.Line(12, t, 12, t + 2.6f, 1.5f); else p.Line(t, 12, t + 2.6f, 12, 1.5f); }
        static void Rows(Pen p, float align)
        {
            float[] widths = { 16, 10, 14, 8 };
            for (int i = 0; i < 4; i++) { float x = 4 + (16 - widths[i]) * align; p.Line(x, 5.5f + i * 4.4f, x + widths[i], 5.5f + i * 4.4f, 2); }
        }
        static void EyeShape(Pen p) { p.Path(1.7f, true, 2.5f, 12, 7, 7, 12, 5.8f, 17, 7, 21.5f, 12, 17, 17, 12, 18.2f, 7, 17); p.Disc(12, 12, 3.2f); }

        sealed class Pen
        {
            public readonly float[] Coverage; readonly int size; readonly float scale;
            public Pen(int size) { this.size = size; scale = size / 24f; Coverage = new float[size * size]; }

            // distance returns the signed distance in grid units (negative inside).
            void Apply(Func<float, float, float> distance, bool erase)
            {
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    float c = .5f - distance((x + .5f) / scale, (y + .5f) / scale) * scale; if (c <= 0) continue; if (c > 1) c = 1;
                    int i = y * size + x; Coverage[i] = erase ? Coverage[i] * (1 - c) : Math.Max(Coverage[i], c);
                }
            }
            static float Segment(float px, float py, float ax, float ay, float bx, float by)
            {
                float dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy, t = len > 0 ? Math.Max(0, Math.Min(1, ((px - ax) * dx + (py - ay) * dy) / len)) : 0;
                float ex = px - ax - dx * t, ey = py - ay - dy * t; return (float)Math.Sqrt(ex * ex + ey * ey);
            }
            public void Line(float ax, float ay, float bx, float by, float width, bool erase = false) { Apply((x, y) => Segment(x, y, ax, ay, bx, by) - width / 2, erase); }
            public void Path(float width, bool closed, params float[] v)
            {
                int n = v.Length / 2;
                for (int i = 0; i + 1 < n + (closed ? 1 : 0); i++) { int j = (i + 1) % n; Line(v[i * 2], v[i * 2 + 1], v[j * 2], v[j * 2 + 1], width); }
            }
            public void Fill(params float[] v)
            {
                int n = v.Length / 2;
                Apply((x, y) =>
                {
                    bool inside = false; float best = float.MaxValue;
                    for (int i = 0, j = n - 1; i < n; j = i++)
                    {
                        float ax = v[i * 2], ay = v[i * 2 + 1], bx = v[j * 2], by = v[j * 2 + 1];
                        if (ay > y != by > y && x < (bx - ax) * (y - ay) / (by - ay) + ax) inside = !inside;
                        best = Math.Min(best, Segment(x, y, ax, ay, bx, by));
                    }
                    return inside ? -best : best;
                }, false);
            }
            public void FillBox(float x, float y, float w, float h, bool erase = false)
            {
                Apply((px, py) => Math.Max(Math.Max(x - px, px - x - w), Math.Max(y - py, py - y - h)), erase);
            }
            public void Box(float x, float y, float w, float h, float width) { Path(width, true, x, y, x + w, y, x + w, y + h, x, y + h); }
            public void Disc(float cx, float cy, float r, bool erase = false) { Apply((x, y) => (float)Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r, erase); }
            // Degrees, clockwise from the positive x axis (y is down).
            public void Arc(float cx, float cy, float r, float from, float to, float width)
            {
                const int Steps = 24; var v = new float[(Steps + 1) * 2];
                for (int i = 0; i <= Steps; i++) { double a = (from + (to - from) * i / Steps) * Math.PI / 180; v[i * 2] = cx + (float)Math.Cos(a) * r; v[i * 2 + 1] = cy + (float)Math.Sin(a) * r; }
                Path(width, false, v);
            }
        }
    }
}
