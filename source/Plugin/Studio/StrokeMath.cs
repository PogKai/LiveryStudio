using System;

namespace LiveryStudio
{
    public enum BrushTip { Round, Soft, Square }

    // Brush shapes and straight-stroke geometry. No Unity types.
    public static class StrokeMath
    {
        // Paint strength 0..1 at (dx, dy) pixels from the centre of a dab with radius r.
        public static float Coverage(BrushTip tip, float dx, float dy, float r, float hardness)
        {
            float d = (tip == BrushTip.Square ? Math.Max(Math.Abs(dx), Math.Abs(dy)) : (float)Math.Sqrt(dx * dx + dy * dy)) / r;
            if (d > 1) return 0;
            if (tip == BrushTip.Soft) { float t = 1 - d; return t * t * (3 - 2 * t); }
            float hard = Math.Max(0, Math.Min(Math.Min(hardness, 1f - 1.25f / r), 1f)); // keeps about 1 px of edge smoothing
            return d <= hard ? 1 : Math.Max(0, 1 - (d - hard) / Math.Max(.001f, 1 - hard));
        }

        // Screen distance between dabs that leaves no gaps, for a dab of this diameter on screen.
        public static float Spacing(float diameter) { return Math.Max(.4f, Math.Min(3, diameter * .35f)); }

        // The nearest of the eight directions 45 degrees apart, as a unit vector.
        public static void Snap45(float dx, float dy, out float x, out float y)
        {
            double step = Math.PI / 4, angle = Math.Round(Math.Atan2(dy, dx) / step) * step;
            x = (float)Math.Cos(angle); y = (float)Math.Sin(angle);
        }

        // The point on the line through (ox, oy) along (ux, uy) closest to (px, py).
        public static void Along(float ox, float oy, float ux, float uy, float px, float py, out float x, out float y)
        {
            float t = (px - ox) * ux + (py - oy) * uy; x = ox + ux * t; y = oy + uy * t;
        }
    }
}
