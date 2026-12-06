using System;

namespace LiveryStudio
{
    // How far back a camera must be to see a point. No Unity types.
    public static class ViewFit
    {
        // (x, y, z) is the point from the view centre in camera axes; tanH and tanV are the half-view slopes.
        public static float Distance(float x, float y, float z, float tanH, float tanV)
        {
            return Math.Max(Math.Abs(x) / tanH, Math.Abs(y) / tanV) - z;
        }
    }
}
