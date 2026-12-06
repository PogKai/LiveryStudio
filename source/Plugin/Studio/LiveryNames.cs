using System;

namespace LiveryStudio
{
    // File-safe livery names and numbered copies. A name becomes a file, a folder and a config value.
    public static class LiveryNames
    {
        public const int MaxLength = 64;
        public const string Fallback = "My livery";
        // Windows rules plus the braces KSP config files can't hold, applied on every platform so liveries can be shared
        static readonly char[] Banned = { '<', '>', ':', '"', '/', '\\', '|', '?', '*', '{', '}' };
        static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        public static string Clean(string name)
        {
            var kept = new System.Text.StringBuilder();
            foreach (char c in name ?? "") if (c >= ' ' && Array.IndexOf(Banned, c) < 0) kept.Append(c);
            string safe = kept.ToString();
            while (safe.Contains("..")) safe = safe.Replace("..", "");
            safe = Trim(safe);
            if (safe.Length > MaxLength) safe = Trim(Cut(safe, MaxLength));
            if (safe.Length == 0) return Fallback;
            int dot = safe.IndexOf('.');
            string stem = (dot < 0 ? safe : safe.Substring(0, dot)).TrimEnd();
            foreach (var device in Reserved) if (string.Equals(stem, device, StringComparison.OrdinalIgnoreCase)) return "_" + safe;
            return safe;
        }

        // Windows drops trailing dots and spaces from folder names.
        static string Trim(string s) { return s.Trim().TrimEnd('.', ' '); }
        static string Cut(string s, int length)
        {
            if (s.Length <= length) return s;
            if (char.IsHighSurrogate(s[length - 1])) length--;
            return s.Substring(0, length);
        }

        // The name itself when free, otherwise "name-1", "name-2" and so on.
        public static string Free(string name, Func<string, bool> taken)
        {
            string safe = Clean(name);
            if (!taken(safe)) return safe;
            string stem = safe;
            int dash = safe.LastIndexOf('-'), number;
            // only a copy of an existing livery counts as numbered, so "Su-57" stays whole
            if (dash > 0 && int.TryParse(safe.Substring(dash + 1), out number) && taken(safe.Substring(0, dash))) stem = safe.Substring(0, dash);
            for (int n = 1; ; n++)
            {
                string tail = "-" + n, candidate = Trim(Cut(stem, MaxLength - tail.Length)) + tail;
                if (!taken(candidate)) return candidate;
            }
        }
    }
}
