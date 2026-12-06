using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace LiveryStudio
{
    // The keep-off mask of one view as text. No Unity types.
    public static class KeepOffData
    {
        public static HashSet<string> ToggleGeometry(HashSet<string> rules, string key, bool wholeMesh)
        {
            var previous = new HashSet<string>(rules, rules.Comparer);
            if (!rules.Remove(key))
            {
                if (wholeMesh) rules.RemoveWhere(rule => rule.StartsWith(key + "#", StringComparison.Ordinal));
                rules.Add(key);
            }
            return previous;
        }

        public static HashSet<string> SwapGeometry(HashSet<string> rules, HashSet<string> previous)
        {
            var next = new HashSet<string>(rules, rules.Comparer);
            rules.Clear();
            rules.UnionWith(previous);
            return next;
        }

        // ConfigNode treats "//" as a comment and splits at "=", so neither may appear.
        public static string Write(bool[] mask)
        {
            var bits = new byte[(mask.Length + 7) / 8];
            for (int i = 0; i < mask.Length; i++) if (mask[i]) bits[i >> 3] |= (byte)(1 << (i & 7));
            using (var packed = new MemoryStream())
            {
                using (var zip = new DeflateStream(packed, CompressionMode.Compress, true)) zip.Write(bits, 0, bits.Length);
                return Convert.ToBase64String(packed.ToArray()).Replace('/', '-').Replace('=', '.');
            }
        }

        // Null when the text doesn't hold a mask of this size.
        public static bool[] Read(string text, int length)
        {
            try
            {
                var bits = new byte[(length + 7) / 8];
                using (var packed = new MemoryStream(Convert.FromBase64String(text.Replace('-', '/').Replace('.', '='))))
                using (var zip = new DeflateStream(packed, CompressionMode.Decompress))
                {
                    int got = 0, read;
                    while (got < bits.Length && (read = zip.Read(bits, got, bits.Length - got)) > 0) got += read;
                    if (got != bits.Length || zip.ReadByte() >= 0) return null;
                }
                var mask = new bool[length];
                for (int i = 0; i < length; i++) mask[i] = (bits[i >> 3] & (1 << (i & 7))) != 0;
                return mask;
            }
            catch (FormatException) { return null; }
            catch (InvalidDataException) { return null; }
        }

        // Carries a mask to a canvas of another size or framing. Each frame is its centre along the view's two axes and its size.
        public static bool[] Reframe(bool[] from, int fromW, int fromH, float fromX, float fromY, float fromWidth, float fromHeight,
            int toW, int toH, float toX, float toY, float toWidth, float toHeight)
        {
            var to = new bool[toW * toH];
            for (int y = 0; y < toH; y++)
            {
                float world = toY + ((y + .5f) / toH - .5f) * toHeight;
                int sy = (int)Math.Floor(((world - fromY) / fromHeight + .5f) * fromH);
                if (sy < 0 || sy >= fromH) continue;
                for (int x = 0; x < toW; x++)
                {
                    float across = toX + ((x + .5f) / toW - .5f) * toWidth;
                    int sx = (int)Math.Floor(((across - fromX) / fromWidth + .5f) * fromW);
                    if (sx >= 0 && sx < fromW) to[y * toW + x] = from[sy * fromW + sx];
                }
            }
            return to;
        }
    }
}
