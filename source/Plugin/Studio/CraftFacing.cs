using System;

namespace LiveryStudio
{
    // Whether a craft lies flat like a plane (nose +Z) or stands like a rocket (nose +Y), whichever building it is in.
    public static class CraftFacing
    {
        const float Clear = .7f, Longer = 1.2f;

        // noseY/noseZ: the command part's up axis (zero without one). height/length: the craft's size along Y and Z.
        // The building's own layout stands unless both the command part and the craft's shape disagree with it.
        public static bool IsPlane(bool inSph, float noseY, float noseZ, float height, float length)
        {
            if (inSph) return !(Math.Abs(noseY) > Clear && height > length * Longer);
            return noseZ > Clear && length > height * Longer;
        }
    }
}
