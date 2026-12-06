using System;

namespace LiveryStudio
{
    // Resize and rotate maths for placed objects. No Unity types.
    // Handles: 0..3 corners (bl, br, tr, tl), 4..7 edges (left, right, top, bottom), 8 rotate.
    public static class ObjectTransform
    {
        public const float MinSize = .05f, MaxSize = 30f;
        public const int RotateHandle = 8;
        public const float MaxCrop = .95f;

        public struct Box { public float W, H, CropL, CropR, CropT, CropB, Rotation; }

        public static void Visible(Box b, out float x0, out float x1, out float y0, out float y1)
        {
            x0 = -b.W / 2 + b.CropL * b.W; x1 = b.W / 2 - b.CropR * b.W; y0 = -b.H / 2 + b.CropB * b.H; y1 = b.H / 2 - b.CropT * b.H;
        }
        public static P2 HandlePoint(Box b, int h)
        {
            float x0, x1, y0, y1; Visible(b, out x0, out x1, out y0, out y1); float mx = (x0 + x1) / 2, my = (y0 + y1) / 2;
            switch (h) { case 0: return new P2(x0, y0); case 1: return new P2(x1, y0); case 2: return new P2(x1, y1); case 3: return new P2(x0, y1); case 4: return new P2(x0, my); case 5: return new P2(x1, my); case 6: return new P2(mx, y1); case 7: return new P2(mx, y0); default: return new P2(mx, y1 + .22f * Math.Max(.5f, b.H)); }
        }
        public static int Opposite(int h) { return h < 4 ? (h + 2) % 4 : h == 4 ? 5 : h == 5 ? 4 : h == 6 ? 7 : 6; }
        public static P2 Rotate(P2 p, float degrees)
        {
            double r = degrees * Math.PI / 180; float c = (float)Math.Cos(r), s = (float)Math.Sin(r); return new P2(p.x * c - p.y * s, p.x * s + p.y * c);
        }
        public static float Wrap(float degrees) { degrees %= 360; if (degrees > 180) degrees -= 360; else if (degrees <= -180) degrees += 360; return degrees; }

        // One drag. Everything is measured from the state at mouse-down, so repeated updates cannot accumulate.
        // Pointer positions are on the object's plane (right, up) relative to the centre at mouse-down.
        public sealed class Drag
        {
            readonly Box start; readonly int handle; readonly P2 press;
            public Drag(Box start, int handle, P2 press) { this.start = start; this.handle = handle; this.press = press; }

            // Returns the new size and how far the centre moved. The opposite corner or edge (or the centre) stays put.
            public void Resize(P2 pointer, bool lockAspect, bool fromCentre, out float width, out float height, out P2 centre)
            {
                P2 grabbed = HandlePoint(start, handle);
                P2 target = Rotate(pointer, -start.Rotation) - (Rotate(press, -start.Rotation) - grabbed);
                P2 anchor;
                if (fromCentre) { float x0, x1, y0, y1; Visible(start, out x0, out x1, out y0, out y1); anchor = new P2((x0 + x1) / 2, (y0 + y1) / 2); }
                else anchor = HandlePoint(start, Opposite(handle));
                P2 from = grabbed - anchor, to = target - anchor;
                bool corner = handle < 4, onX = corner || handle == 4 || handle == 5, onY = corner || handle == 6 || handle == 7;
                float sx = 1, sy = 1;
                if (lockAspect)
                {
                    float s = corner ? Ratio(to.Dot(from), from.Dot(from)) : onX ? Ratio(to.x, from.x) : Ratio(to.y, from.y);
                    sx = sy = Clamp(s, Math.Max(Lowest(start.W), Lowest(start.H)), Math.Min(Highest(start.W), Highest(start.H)));
                }
                else
                {
                    if (onX) sx = Clamp(Ratio(to.x, from.x), Lowest(start.W), Highest(start.W));
                    if (onY) sy = Clamp(Ratio(to.y, from.y), Lowest(start.H), Highest(start.H));
                }
                width = start.W * sx; height = start.H * sy;
                centre = Rotate(new P2(anchor.x * (1 - sx), anchor.y * (1 - sy)), start.Rotation);
            }

            // Trims the dragged sides to the pointer. Dragging back out restores them.
            public void Crop(P2 pointer, out float left, out float right, out float top, out float bottom)
            {
                P2 target = Rotate(pointer, -start.Rotation) - (Rotate(press, -start.Rotation) - HandlePoint(start, handle));
                left = start.CropL; right = start.CropR; top = start.CropT; bottom = start.CropB;
                if (handle == 0 || handle == 3 || handle == 4) left = Clamp(Ratio(target.x + start.W / 2, start.W), 0, MaxCrop - right);
                if (handle == 1 || handle == 2 || handle == 5) right = Clamp(Ratio(start.W / 2 - target.x, start.W), 0, MaxCrop - left);
                if (handle == 0 || handle == 1 || handle == 7) bottom = Clamp(Ratio(target.y + start.H / 2, start.H), 0, MaxCrop - top);
                if (handle == 2 || handle == 3 || handle == 6) top = Clamp(Ratio(start.H / 2 - target.y, start.H), 0, MaxCrop - bottom);
            }

            public float Turn(P2 pointer, bool snap)
            {
                double turned = (Math.Atan2(pointer.y, pointer.x) - Math.Atan2(press.y, press.x)) * 180 / Math.PI;
                float angle = start.Rotation + (float)turned; if (snap) angle = (float)Math.Round(angle / 15) * 15; return Wrap(angle);
            }
        }

        static float Ratio(float a, float b) { return Math.Abs(b) < 1e-6f ? 1 : a / b; } // negative past the anchor, so it clamps to the minimum
        static float Clamp(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }
        // Scale limits; an object already outside the range is not forced to jump into it.
        static float Lowest(float size) { return Math.Min(1, MinSize / Math.Max(1e-6f, size)); }
        static float Highest(float size) { return Math.Max(1, MaxSize / Math.Max(1e-6f, size)); }

        // Typed or slider size: with proportions locked the other side follows the same scale.
        public static void SetSide(ref float side, ref float other, float value, bool lockAspect)
        {
            if (side <= 0) { side = value; return; }
            float s = Clamp(value / side, Lowest(side), Highest(side));
            if (lockAspect) { s = Clamp(s, Math.Max(Lowest(side), Lowest(other)), Math.Min(Highest(side), Highest(other))); other *= s; }
            side *= s;
        }

        // Logarithmic slider position for sizes, so small decals stay easy to set.
        public static float ToSlider(float size) { return Clamp((float)(Math.Log(Math.Max(size, MinSize) / MinSize) / Math.Log(MaxSize / MinSize)), 0, 1); }
        public static float FromSlider(float position) { return MinSize * (float)Math.Pow(MaxSize / MinSize, Clamp(position, 0, 1)); }

        // Height after the source picture is re-rendered, keeping any stretch the user applied.
        public static float Reheight(float width, float height, int oldW, int oldH, int newW, int newH)
        {
            float stretch = oldW > 0 && oldH > 0 && width > 0 ? height / width / ((float)oldH / oldW) : 1;
            return width * newH / Math.Max(1, newW) * stretch;
        }
    }
}
