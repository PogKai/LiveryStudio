using System;

namespace LiveryStudio
{
    // Pixel size of a baked piece: square texels, the long side sets the density, the short side gets just enough of them.
    public static class PieceSize
    {
        public static void Fit(float spanX, float spanY, float density, int cap, bool rectangle, out int width, out int height, out float texel)
        {
            float longSpan = Math.Max(spanX, spanY);
            int longPx = Math.Min(cap, Math.Max(64, (int)Math.Ceiling(longSpan * density / 16f) * 16)); texel = longSpan / longPx;
            width = height = longPx;
            if (!rectangle) return;
            width = Math.Min(cap, Math.Max(64, (int)Math.Ceiling(spanX / texel / 16f) * 16));
            height = Math.Min(cap, Math.Max(64, (int)Math.Ceiling(spanY / texel / 16f) * 16));
        }
    }
}
