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
            return new CoverageProfile(tip, r, hardness).At(dx, dy);
        }

        internal readonly struct CoverageProfile
        {
            readonly BrushTip tip;
            readonly float radius, coreSquared, edgeSquared, hard, feather;

            public CoverageProfile(BrushTip tip, float radius, float hardness)
            {
                this.tip = tip;
                this.radius = radius;
                edgeSquared = radius * radius;
                hard = Math.Max(0, Math.Min(Math.Min(hardness, 1f - 1.25f / radius), 1f));
                feather = Math.Max(.001f, 1 - hard);
                float core = radius * hard;
                coreSquared = core * core;
            }

            public float At(float dx, float dy) => tip == BrushTip.Square
                ? AtDistance(Math.Max(Math.Abs(dx), Math.Abs(dy))) : AtSquaredDistance(dx * dx + dy * dy);

            public float AtSquaredDistance(float squared)
            {
                if (squared > edgeSquared) return 0;
                if (tip == BrushTip.Round && squared <= coreSquared) return 1;
                return AtDistance((float)Math.Sqrt(squared));
            }

            float AtDistance(float distance)
            {
                float d = distance / radius;
                if (d > 1) return 0;
                if (tip == BrushTip.Soft) { float t = 1 - d; return t * t * (3 - 2 * t); }
                return d <= hard ? 1 : Math.Max(0, 1 - (d - hard) / feather);
            }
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
