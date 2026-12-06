using System;
using System.Collections.Generic;
using System.Globalization;

namespace LiveryStudio
{
    // Tells which part colours the user changed since the livery and the craft were last in step.
    public sealed class ColourMemory
    {
        public const double Tolerance = .003; // KSP rewrites colour numbers with slightly different rounding

        struct Paint { public string Set, Data; }
        readonly Dictionary<string, Paint> seen = new Dictionary<string, Paint>();

        public int Count { get { return seen.Count; } }
        public void Clear() { seen.Clear(); }

        // Remembers a section the first time it is seen; later calls leave the memory alone.
        public void Note(string key, string set, string data)
        {
            if (!seen.ContainsKey(key)) seen[key] = new Paint { Set = set, Data = data };
        }

        public bool Changed(string key, string set, string data)
        {
            Paint before;
            return seen.TryGetValue(key, out before) && !Same(before.Set, before.Data, set, data);
        }

        public string Before(string key) { Paint before; return seen.TryGetValue(key, out before) ? before.Set + " | " + before.Data : "(not seen)"; }

        public static bool Same(string setA, string dataA, string setB, string dataB)
        {
            if (!string.Equals(setA ?? "", setB ?? "", StringComparison.Ordinal)) return false;
            string[] a = (dataA ?? "").Split(';', ','), b = (dataB ?? "").Split(';', ',');
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                double x, y;
                if (double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.TryParse(b[i], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                { if (Math.Abs(x - y) > Tolerance) return false; }
                else if (a[i].Trim() != b[i].Trim()) return false;
            }
            return true;
        }
    }
}
