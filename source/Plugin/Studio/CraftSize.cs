using System;
using System.Globalization;

namespace LiveryStudio
{
    // When a painted craft file is big enough to warn about.
    public static class CraftSize
    {
        public const long LmpLimit = 10240000, DefaultLimit = 25000000;

        // Null when the size needs no warning.
        public static string Warning(long craftBytes, bool lmp, long lmpLimit = LmpLimit, long defaultLimit = DefaultLimit)
        {
            // LMP sends slightly more than the file holds, and the warning starts at 80% of its limit.
            long sent = lmp ? (long)Math.Ceiling(craftBytes * 1.013) : craftBytes, limit = lmp ? lmpLimit : defaultLimit;
            if (lmp ? sent < limit * 4 / 5 : sent <= limit) return null;
            if (!lmp) return "The painted craft is " + Mb(sent) + ", over the " + Mb(limit) + " limit. It will be slow to load and share.";
            return "LunaMultiplayer would send about " + Mb(sent) + " of its " + Mb(limit) + " limit. "
                + (sent > limit ? "The craft works for you but will not load onto a LunaMultiplayer server." : "It is close: flight data could push it over.");
        }

        public static string Summary(long craftBytes, bool lmp, long lmpLimit = LmpLimit, long defaultLimit = DefaultLimit)
        {
            return lmp ? "Painted craft: about " + Mb((long)Math.Ceiling(craftBytes * 1.013)) + " of LMP's " + Mb(lmpLimit)
                : "Painted craft: about " + Mb(craftBytes) + " (warns over " + Mb(defaultLimit) + ")";
        }

        // Rounded up, so a size over a limit never prints the same as the limit.
        static string Mb(long bytes) { return (Math.Ceiling(bytes / 10000m) / 100m).ToString("0.00", CultureInfo.InvariantCulture) + " MB"; }
    }
}
