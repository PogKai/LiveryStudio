using System;
using System.Collections.Generic;
using System.Text;

namespace LiveryStudio
{
    // Reads TrueType (.ttf, glyf outline) files and draws text from them, so fonts that aren't installed in the
    // operating system can be used. CFF-outline fonts are not supported. No Unity types.
    public sealed class TrueTypeFont
    {
        public struct Glyph { public float Advance; public List<P2[]> Contours; }
        public string Name { get; private set; }
        public int UnitsPerEm { get; private set; }

        readonly byte[] d; readonly Dictionary<string, int> tables = new Dictionary<string, int>();
        int glyphCount, longMetrics, locaFormat, cmap, cmapFormat; bool symbol;
        readonly Dictionary<int, Glyph> cache = new Dictionary<int, Glyph>();

        TrueTypeFont(byte[] data) { d = data; }
        int U8(int o) { return d[o]; }
        int U16(int o) { return d[o] << 8 | d[o + 1]; }
        int S16(int o) { return (short)U16(o); }
        long U32(int o) { return (long)U16(o) << 16 | (long)U16(o + 2); }

        // null when the data isn't a TrueType font this reader can draw
        public static TrueTypeFont Load(byte[] data)
        {
            try
            {
                var f = new TrueTypeFont(data);
                long version = f.U32(0); if (version != 0x00010000 && version != 0x74727565) return null;
                int count = f.U16(4);
                for (int i = 0; i < count; i++) { int at = 12 + i * 16; f.tables[Encoding.ASCII.GetString(data, at, 4)] = (int)f.U32(at + 8); }
                foreach (var needed in new[] { "head", "maxp", "hhea", "hmtx", "cmap", "loca", "glyf" }) if (!f.tables.ContainsKey(needed)) return null;
                f.UnitsPerEm = f.U16(f.tables["head"] + 18); f.locaFormat = f.S16(f.tables["head"] + 50);
                f.glyphCount = f.U16(f.tables["maxp"] + 4); f.longMetrics = f.U16(f.tables["hhea"] + 34);
                if (f.UnitsPerEm <= 0 || !f.PickMap()) return null;
                f.Name = f.ReadName();
                return f;
            }
            catch (IndexOutOfRangeException) { return null; }
            catch (ArgumentException) { return null; }
        }

        bool PickMap()
        {
            int table = tables["cmap"], count = U16(table + 2), best = -1;
            for (int i = 0; i < count; i++)
            {
                int platform = U16(table + 4 + i * 8), encoding = U16(table + 6 + i * 8), offset = table + (int)U32(table + 8 + i * 8), format = U16(offset);
                if (format != 0 && format != 4 && format != 6 && format != 12) continue;
                int rank = platform == 3 && encoding == 10 ? 5 : platform == 3 && encoding == 1 ? 4 : platform == 0 ? 3 : platform == 3 && encoding == 0 ? 2 : 1;
                if (rank > best) { best = rank; cmap = offset; cmapFormat = format; symbol = platform == 3 && encoding == 0; }
            }
            return best >= 0;
        }

        string ReadName()
        {
            int table; if (!tables.TryGetValue("name", out table)) return "Unnamed font";
            int count = U16(table + 2), strings = table + U16(table + 4); string family = null, full = null;
            for (int i = 0; i < count; i++)
            {
                int at = table + 6 + i * 12, platform = U16(at), language = U16(at + 4), id = U16(at + 6), length = U16(at + 8), offset = strings + U16(at + 10);
                if (id != 1 && id != 4) continue;
                string text = platform == 1 ? Encoding.ASCII.GetString(d, offset, length) : Encoding.BigEndianUnicode.GetString(d, offset, length);
                text = text.Replace("\0", "").Trim(); if (text.Length == 0) continue;
                bool english = platform == 3 && language == 0x409;
                if (id == 4) { if (full == null || english) full = text; } else if (family == null || english) family = text;
            }
            return full ?? family ?? "Unnamed font";
        }

        public int GlyphIndex(int c)
        {
            int g = Lookup(c);
            if (g == 0 && symbol && c < 256) g = Lookup(0xF000 + c);
            return g < glyphCount ? g : 0;
        }
        int Lookup(int c)
        {
            if (cmapFormat == 0) return c < 256 ? U8(cmap + 6 + c) : 0;
            if (cmapFormat == 6) { int first = U16(cmap + 6), n = U16(cmap + 8); return c >= first && c < first + n ? U16(cmap + 10 + (c - first) * 2) : 0; }
            if (cmapFormat == 12)
            {
                long groups = U32(cmap + 12);
                for (int i = 0; i < groups; i++) { int at = cmap + 16 + i * 12; if (c >= U32(at) && c <= U32(at + 4)) return (int)(U32(at + 8) + c - U32(at)); }
                return 0;
            }
            if (c > 0xFFFF) return 0;
            int segments = U16(cmap + 6) / 2, ends = cmap + 14, starts = ends + segments * 2 + 2, deltas = starts + segments * 2, ranges = deltas + segments * 2;
            for (int i = 0; i < segments; i++)
            {
                if (c > U16(ends + i * 2)) continue;
                int start = U16(starts + i * 2); if (c < start) return 0;
                int range = U16(ranges + i * 2), delta = U16(deltas + i * 2);
                if (range == 0) return (c + delta) & 0xFFFF;
                int glyph = U16(ranges + i * 2 + range + (c - start) * 2); return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
            }
            return 0;
        }

        public bool Has(int c) { return GlyphIndex(c) != 0; }

        public Glyph Get(int c)
        {
            int index = GlyphIndex(c); Glyph glyph;
            if (cache.TryGetValue(index, out glyph)) return glyph;
            int hmtx = tables["hmtx"];
            glyph = new Glyph { Advance = U16(hmtx + Math.Min(index, Math.Max(0, longMetrics - 1)) * 4), Contours = new List<P2[]>() };
            try { Outline(index, 1, 0, 0, 1, 0, 0, glyph.Contours, 0); } catch (IndexOutOfRangeException) { glyph.Contours.Clear(); }
            cache[index] = glyph; return glyph;
        }

        // x' = a x + c y + e,  y' = b x + d y + f  (font units, y up)
        void Outline(int index, float a, float b, float c, float dd, float e, float f, List<P2[]> into, int depth)
        {
            if (index < 0 || index >= glyphCount || depth > 5) return;
            int loca = tables["loca"];
            long from = locaFormat == 0 ? U16(loca + index * 2) * 2L : U32(loca + index * 4), to = locaFormat == 0 ? U16(loca + index * 2 + 2) * 2L : U32(loca + index * 4 + 4);
            if (to <= from) return;
            int at = tables["glyf"] + (int)from, contours = S16(at); at += 10;
            if (contours < 0)
            {
                while (true)
                {
                    int flags = U16(at), child = U16(at + 2); at += 4; float dx = 0, dy = 0;
                    if ((flags & 1) != 0) { if ((flags & 2) != 0) { dx = S16(at); dy = S16(at + 2); } at += 4; }
                    else { if ((flags & 2) != 0) { dx = (sbyte)d[at]; dy = (sbyte)d[at + 1]; } at += 2; }
                    float ca = 1, cb = 0, cc = 0, cd = 1;
                    if ((flags & 8) != 0) { ca = cd = S16(at) / 16384f; at += 2; }
                    else if ((flags & 64) != 0) { ca = S16(at) / 16384f; cd = S16(at + 2) / 16384f; at += 4; }
                    else if ((flags & 128) != 0) { ca = S16(at) / 16384f; cb = S16(at + 2) / 16384f; cc = S16(at + 4) / 16384f; cd = S16(at + 6) / 16384f; at += 8; }
                    Outline(child, a * ca + c * cb, b * ca + dd * cb, a * cc + c * cd, b * cc + dd * cd, a * dx + c * dy + e, b * dx + dd * dy + f, into, depth + 1);
                    if ((flags & 32) == 0) break;
                }
                return;
            }
            var ends = new int[contours]; for (int i = 0; i < contours; i++) ends[i] = U16(at + i * 2); at += contours * 2;
            if (contours == 0) return;
            int total = ends[contours - 1] + 1; at += 2 + U16(at);
            var flag = new byte[total];
            for (int i = 0; i < total; i++) { byte v = d[at++]; flag[i] = v; if ((v & 8) != 0) { int repeat = d[at++]; while (repeat-- > 0 && i + 1 < total) flag[++i] = v; } }
            var xs = new int[total]; var ys = new int[total]; int value = 0;
            for (int i = 0; i < total; i++) { if ((flag[i] & 2) != 0) { int step = d[at++]; value += (flag[i] & 16) != 0 ? step : -step; } else if ((flag[i] & 16) == 0) { value += S16(at); at += 2; } xs[i] = value; }
            value = 0;
            for (int i = 0; i < total; i++) { if ((flag[i] & 4) != 0) { int step = d[at++]; value += (flag[i] & 32) != 0 ? step : -step; } else if ((flag[i] & 32) == 0) { value += S16(at); at += 2; } ys[i] = value; }
            int first = 0;
            foreach (int end in ends)
            {
                int n = end - first + 1;
                if (n >= 2)
                {
                    var pts = new P2[n]; var on = new bool[n];
                    for (int i = 0; i < n; i++) { float x = xs[first + i], y = ys[first + i]; pts[i] = new P2(a * x + c * y + e, b * x + dd * y + f); on[i] = (flag[first + i] & 1) != 0; }
                    into.Add(Flatten(pts, on));
                }
                first = end + 1;
            }
        }

        // Quadratic contour to straight segments; two off-curve points in a row imply a corner point midway.
        static P2[] Flatten(P2[] p, bool[] on)
        {
            int n = p.Length, start = Array.IndexOf(on, true);
            P2 begin = start >= 0 ? p[start] : (p[0] + p[n - 1]) * .5f; if (start < 0) start = n - 1;
            var result = new List<P2> { begin }; P2 here = begin; P2? control = null;
            for (int k = 1; k <= n; k++)
            {
                int i = (start + k) % n; bool corner = on[i]; P2 point = p[i];
                if (corner) { if (control.HasValue) Curve(result, here, control.Value, point); else result.Add(point); here = point; control = null; }
                else { if (control.HasValue) { P2 mid = (control.Value + point) * .5f; Curve(result, here, control.Value, mid); here = mid; } control = point; }
            }
            if (control.HasValue) Curve(result, here, control.Value, begin);
            return result.ToArray();
        }
        static void Curve(List<P2> into, P2 a, P2 c, P2 b)
        {
            const int Steps = 8;
            for (int i = 1; i <= Steps; i++) { float t = i / (float)Steps, u = 1 - t; into.Add(a * (u * u) + c * (2 * u * t) + b * (t * t)); }
        }

        // Coverage 0..1 (row 0 at the top) of contours in pixels with y down, filled by the non-zero winding rule.
        public static float[] Fill(List<P2[]> contours, int width, int height)
        {
            const int Sub = 4; var cover = new float[width * height]; var crossings = new List<KeyValuePair<float, int>>();
            for (int row = 0; row < height; row++) for (int s = 0; s < Sub; s++)
            {
                float y = row + (s + .5f) / Sub; crossings.Clear();
                foreach (var contour in contours)
                    for (int i = 0; i < contour.Length; i++)
                    {
                        P2 a = contour[i], b = contour[(i + 1) % contour.Length];
                        if ((a.y <= y && b.y > y) || (b.y <= y && a.y > y)) crossings.Add(new KeyValuePair<float, int>(a.x + (y - a.y) * (b.x - a.x) / (b.y - a.y), b.y > a.y ? 1 : -1));
                    }
                crossings.Sort((l, r) => l.Key.CompareTo(r.Key));
                int winding = 0;
                for (int i = 0; i + 1 < crossings.Count; i++)
                {
                    winding += crossings[i].Value; if (winding == 0) continue;
                    float x0 = Math.Max(0, Math.Min(width, crossings[i].Key)), x1 = Math.Max(0, Math.Min(width, crossings[i + 1].Key));
                    for (int x = (int)x0; x < width && x < x1; x++) cover[row * width + x] += (Math.Min(x + 1, x1) - Math.Max(x, x0)) / Sub;
                }
            }
            for (int i = 0; i < cover.Length; i++) if (cover[i] > 1) cover[i] = 1;
            return cover;
        }

        // Lays out lines of text. align: 0 left, 1 centre, 2 right. Bold and italic are synthesised.
        public float[] Text(string[] lines, float size, float spacing, float lineSpacing, int align, float pad, bool bold, bool italic, out int width, out int height)
        {
            float scale = size / UnitsPerEm, top = 0, bottom = 0;
            foreach (var c in "Hg0") { var g = Get(c); foreach (var contour in g.Contours) foreach (var p in contour) { top = Math.Max(top, p.y * scale); bottom = Math.Min(bottom, p.y * scale); } }
            if (top <= 0) { top = size * .75f; bottom = -size * .22f; }
            float lineHeight = (top - bottom) * 1.22f * lineSpacing, extra = bold ? size * .035f : 0, slant = italic ? .22f : 0;
            var widths = new float[lines.Length]; float widest = 1;
            for (int i = 0; i < lines.Length; i++)
            {
                float w = 0; foreach (var c in lines[i]) w += Get(c).Advance * scale + extra + spacing;
                widths[i] = Math.Max(0, w - (lines[i].Length > 0 ? spacing : 0)); widest = Math.Max(widest, widths[i]);
            }
            float lean = slant * (top - bottom);
            width = Math.Max(8, (int)Math.Ceiling(widest + lean + pad * 2)); height = Math.Max(8, (int)Math.Ceiling(lineHeight * (lines.Length - 1) + (top - bottom) + pad * 2));
            var outlines = new List<P2[]>();
            for (int li = 0; li < lines.Length; li++)
            {
                float pen = (align == 0 ? pad : align == 2 ? width - pad - widths[li] - lean : (width - widths[li] - lean) / 2) - slant * bottom, baseline = pad + li * lineHeight + top;
                foreach (var c in lines[li])
                {
                    var g = Get(c);
                    foreach (var contour in g.Contours)
                    {
                        var placed = new P2[contour.Length];
                        for (int i = 0; i < contour.Length; i++) placed[i] = new P2(pen + contour[i].x * scale + slant * contour[i].y * scale, baseline - contour[i].y * scale);
                        outlines.Add(placed);
                    }
                    pen += g.Advance * scale + extra + spacing;
                }
            }
            var cover = Fill(outlines, width, height);
            if (bold && extra >= 1)
            {
                var thick = (float[])cover.Clone(); int reach = (int)Math.Round(extra);
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) for (int k = 1; k <= reach && x - k >= 0; k++) thick[y * width + x] = Math.Max(thick[y * width + x], cover[y * width + x - k]);
                return thick;
            }
            return cover;
        }
    }
}
