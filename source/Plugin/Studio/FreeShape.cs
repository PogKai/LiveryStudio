using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    // Free-form shapes: corners stored as 0..1 pairs (y down) inside the shape's box, so resizing keeps working.
    // The box has the same margin as the preset shapes, which makes converting a preset lossless. No Unity types.
    public static class FreeShape
    {
        public const float Margin = .06f, Inner = 1 - 2 * Margin, MinExtent = .05f;
        public const int MaxPoints = 64;

        public static int Count(float[] points) { return points == null ? 0 : points.Length / 2; }

        // Corner i in object metres (x right, y up) relative to the centre, before rotation.
        public static P2 Local(float[] points, int i, float width, float height)
        {
            return new P2((Margin + Inner * points[i * 2] - .5f) * width, (.5f - Margin - Inner * points[i * 2 + 1]) * height);
        }
        public static P2[] Locals(float[] points, float width, float height)
        {
            var result = new P2[Count(points)]; for (int i = 0; i < result.Length; i++) result[i] = Local(points, i, width, height); return result;
        }

        // Builds the shape from corners in metres: the new box size, where its centre lies, and the stored corners.
        public static float[] Fit(IList<P2> metres, out float width, out float height, out P2 centre)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var p in metres) { x0 = Math.Min(x0, p.x); x1 = Math.Max(x1, p.x); y0 = Math.Min(y0, p.y); y1 = Math.Max(y1, p.y); }
            centre = new P2((x0 + x1) / 2, (y0 + y1) / 2);
            float spanX = Math.Max(MinExtent * Inner, x1 - x0), spanY = Math.Max(MinExtent * Inner, y1 - y0);
            width = spanX / Inner; height = spanY / Inner;
            var points = new float[metres.Count * 2];
            for (int i = 0; i < metres.Count; i++)
            {
                points[i * 2] = .5f + (metres[i].x - centre.x) / spanX;
                points[i * 2 + 1] = .5f - (metres[i].y - centre.y) / spanY;
            }
            return points;
        }

        // The corners to paint, in a size x size picture.
        public static P2[] Picture(float[] points, float size)
        {
            var result = new P2[Count(points)];
            for (int i = 0; i < result.Length; i++) result[i] = new P2(size * (Margin + Inner * points[i * 2]), size * (Margin + Inner * points[i * 2 + 1]));
            return result;
        }

        // A preset as editable corners. Curves are thinned so there are few enough to drag.
        public static float[] FromPreset(int shape)
        {
            const int Most = 24;
            var outline = ShapeGeometry.Points(shape, 1);
            int take = Math.Min(outline.Length, outline.Length > 52 ? Most : MaxPoints);
            var points = new float[take * 2];
            for (int i = 0; i < take; i++)
            {
                var p = outline[(int)((long)i * outline.Length / take)];
                points[i * 2] = (p.x - Margin) / Inner; points[i * 2 + 1] = (p.y - Margin) / Inner;
            }
            return points;
        }

        public static List<P2> Inserted(IList<P2> corners, int after, P2 at) { var list = new List<P2>(corners); list.Insert(after + 1, at); return list; }
        public static List<P2> Removed(IList<P2> corners, int index) { var list = new List<P2>(corners); if (list.Count > 3) list.RemoveAt(index); return list; }

        // Snaps the edge from 'from' to a multiple of 15 degrees, keeping its length.
        public static P2 Snap(P2 from, P2 to)
        {
            P2 d = to - from; double angle = Math.Round(Math.Atan2(d.y, d.x) / (Math.PI / 12)) * (Math.PI / 12);
            return from + new P2((float)Math.Cos(angle), (float)Math.Sin(angle)) * d.Length;
        }

        public static string Write(float[] points)
        {
            var parts = new string[Count(points)];
            for (int i = 0; i < parts.Length; i++) parts[i] = points[i * 2].ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture) + " " + points[i * 2 + 1].ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(";", parts);
        }
        public static float[] Read(string text)
        {
            if (string.IsNullOrEmpty(text)) return null; var result = new List<float>();
            foreach (var pair in text.Split(';'))
            {
                var xy = pair.Split(' '); float x, y;
                if (xy.Length != 2 || !float.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x) || !float.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y)) return null;
                result.Add(x); result.Add(y);
            }
            return result.Count >= 6 && result.Count <= MaxPoints * 2 ? result.ToArray() : null;
        }
    }
}
