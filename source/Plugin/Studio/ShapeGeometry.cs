using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    // Outlines of the placeable shapes in a size x size box, y down. Painting and the toolbar icons both use these.
    public static class ShapeGeometry
    {
        public static readonly string[] Names = { "Rectangle", "Rounded rectangle", "Ellipse", "Triangle", "Right triangle", "Diamond", "Hexagon", "Star", "Arrow", "Chevron",
            "Trapezoid", "Right trapezoid", "Parallelogram", "Pentagon", "Octagon", "Cross", "Semicircle", "Quarter circle", "Ring", "Lightning bolt", "Crescent", "Shield", "Splinter shard", "Double chevron" };
        // A free-form shape; its corners are stored with the object.
        public const int Custom = 100;

        public static P2[] Points(int shape, float s)
        {
            float m = s * .06f, a = m, b = s - m, c = s / 2; var pts = new List<P2>();
            switch (shape)
            {
                case 0: pts.AddRange(new[] { new P2(a, a), new P2(b, a), new P2(b, b), new P2(a, b) }); break;
                case 1:
                {
                    float r = s * .18f; var starts = new[] { 270f, 0f, 90f, 180f };
                    for (int k = 0; k < 4; k++)
                    {
                        var centre = new P2(k < 2 ? b - r : a + r, k == 0 || k == 3 ? a + r : b - r); // top right, bottom right, bottom left, top left
                        for (int i = 0; i <= 12; i++) pts.Add(centre + Polar((starts[k] + 90f * i / 12f) * (float)Math.PI / 180, r));
                    }
                    break;
                }
                case 2: for (int i = 0; i < 160; i++) pts.Add(new P2(c, c) + Polar((float)Math.PI * 2 * i / 160, c - a)); break;
                case 3: pts.AddRange(new[] { new P2(c, a), new P2(b, b), new P2(a, b) }); break;
                case 4: pts.AddRange(new[] { new P2(a, a), new P2(b, b), new P2(a, b) }); break;
                case 5: pts.AddRange(new[] { new P2(c, a), new P2(b, c), new P2(c, b), new P2(a, c) }); break;
                case 6: for (int i = 0; i < 6; i++) pts.Add(new P2(c, c) + Polar((float)Math.PI / 3 * i, c - a)); break;
                case 7: for (int i = 0; i < 10; i++) pts.Add(new P2(c, c) + Polar(-(float)Math.PI / 2 + (float)Math.PI / 5 * i, i % 2 == 0 ? c - a : (c - a) * .42f)); break;
                case 8: pts.AddRange(new[] { new P2(a, s * .35f), new P2(s * .58f, s * .35f), new P2(s * .58f, a), new P2(b, c), new P2(s * .58f, b), new P2(s * .58f, s * .65f), new P2(a, s * .65f) }); break;
                case 10: Unit(pts, s, .24f, 0, .76f, 0, 1, 1, 0, 1); break;
                case 11: Unit(pts, s, 0, 0, .62f, 0, 1, 1, 0, 1); break;
                case 12: Unit(pts, s, .3f, 0, 1, 0, .7f, 1, 0, 1); break;
                case 13: for (int i = 0; i < 5; i++) pts.Add(new P2(c, c) + Polar(-(float)Math.PI / 2 + (float)Math.PI * 2 / 5 * i, c - a)); break;
                case 14: for (int i = 0; i < 8; i++) pts.Add(new P2(c, c) + Polar((float)Math.PI / 8 + (float)Math.PI / 4 * i, c - a)); break;
                case 15: Unit(pts, s, .33f, 0, .67f, 0, .67f, .33f, 1, .33f, 1, .67f, .67f, .67f, .67f, 1, .33f, 1, .33f, .67f, 0, .67f, 0, .33f, .33f, .33f); break;
                case 16: for (int i = 0; i <= 40; i++) { double t = Math.PI + Math.PI * i / 40; pts.Add(Mapped(s, .5f + .5f * (float)Math.Cos(t), .75f + .5f * (float)Math.Sin(t))); } break;
                case 17: pts.Add(Mapped(s, 0, 1)); for (int i = 0; i <= 28; i++) { double t = -Math.PI / 2 + Math.PI / 2 * i / 28; pts.Add(Mapped(s, (float)Math.Cos(t), 1 + (float)Math.Sin(t))); } break;
                case 18: // an outer and a reversed inner circle joined by a seam of no width
                    for (int i = 0; i <= 40; i++) pts.Add(new P2(c, c) + Polar((float)Math.PI * 2 * i / 40, c - a));
                    for (int i = 40; i >= 0; i--) pts.Add(new P2(c, c) + Polar((float)Math.PI * 2 * i / 40, (c - a) * .62f)); break;
                case 19: Unit(pts, s, .56f, 0, .16f, .56f, .44f, .56f, .32f, 1, .86f, .38f, .56f, .38f, .78f, 0); break;
                case 20:
                    for (int i = 0; i <= 32; i++) { double t = Math.PI / 3 + (Math.PI * 4 / 3) * i / 32; pts.Add(Mapped(s, .5f + .5f * (float)Math.Cos(t), .5f + .5f * (float)Math.Sin(t))); }
                    for (int i = 1; i < 24; i++) { float k = i / 24f; double t = Math.PI * 1.5 - Math.PI * k; pts.Add(Mapped(s, .75f + .30f * (float)Math.Cos(t), .5f + .433f * (float)Math.Sin(t))); } break;
                case 21: Unit(pts, s, 0, 0, 1, 0, 1, .52f, .86f, .76f, .5f, 1, .14f, .76f, 0, .52f); break;
                case 22: Unit(pts, s, .08f, .22f, .58f, 0, .72f, .3f, 1, .24f, .66f, 1, .5f, .62f, 0, .78f); break;
                case 23: Unit(pts, s, 0, 0, .28f, 0, .56f, .5f, .28f, 1, 0, 1, .28f, .5f, 0, 0, .44f, 0, .72f, 0, 1, .5f, .72f, 1, .44f, 1, .72f, .5f, .44f, 0, 0, 0); break;
                default: pts.AddRange(new[] { new P2(a, a), new P2(s * .62f, a), new P2(b, c), new P2(s * .62f, b), new P2(a, b), new P2(s * .38f, c) }); break;
            }
            return pts.ToArray();
        }
        // 0..1 coordinates inside the same margin as the other shapes, y down.
        static P2 Mapped(float s, float x, float y) { return new P2(s * (.06f + .88f * x), s * (.06f + .88f * y)); }
        static void Unit(List<P2> into, float s, params float[] xy) { for (int i = 0; i < xy.Length; i += 2) into.Add(Mapped(s, xy[i], xy[i + 1])); }
        static P2 Polar(float angle, float radius) { return new P2((float)Math.Cos(angle) * radius, (float)Math.Sin(angle) * radius); }
    }
}
