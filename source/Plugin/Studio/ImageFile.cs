using System;
using System.IO;

namespace LiveryStudio
{
    // Picture files: what a file really is, its size before decoding, and readers for the formats Unity lacks.
    // Pixels are RGBA bytes with the bottom row first, as Unity stores them.
    public static class ImageFile
    {
        public enum Kind { Unknown, Png, Jpeg, Bmp, Tga, Gif, WebP, Svg }

        public const int MaxSide = 16384;
        public const long MaxPixels = 40L * 1000 * 1000, MaxBytes = 60L * 1000 * 1000;
        public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".gif" };
        // Listed so that choosing one explains why it can't be used.
        public static readonly string[] Refused = { ".webp", ".svg" };

        public sealed class Picture { public int Width, Height; public byte[] Rgba; }

        // The contents decide; the name only matters for TGA, which has no signature.
        public static Kind Sniff(byte[] d, string name)
        {
            if (d == null || d.Length < 4) return Kind.Unknown;
            if (d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') return Kind.Png;
            if (d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return Kind.Jpeg;
            if (d[0] == 'B' && d[1] == 'M') return Kind.Bmp;
            if (d[0] == 'G' && d[1] == 'I' && d[2] == 'F' && d[3] == '8') return Kind.Gif;
            if (d.Length > 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P') return Kind.WebP;
            string start = System.Text.Encoding.ASCII.GetString(d, 0, Math.Min(d.Length, 512)).TrimStart('﻿', '?', ' ', '\r', '\n', '\t');
            if (start.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || (start.StartsWith("<?xml") && start.IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0)) return Kind.Svg;
            if (name != null && name.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) && TgaHeader(d)) return Kind.Tga;
            return Kind.Unknown;
        }

        // Why a file can't be used, or null. Checks the declared size before anything allocates for it.
        public static string Problem(byte[] data, string name, out Kind kind)
        {
            kind = Sniff(data, name);
            if (data == null || data.Length == 0) return "The file is empty.";
            if (data.Length > MaxBytes) return "The file is over " + MaxBytes / 1000000 + " MB. Save a smaller copy.";
            if (kind == Kind.WebP) return "WebP pictures aren't supported. Save it as PNG and try again.";
            if (kind == Kind.Svg) return "SVG drawings aren't supported. Export it as PNG and try again.";
            if (kind == Kind.Unknown) return "That isn't a PNG, JPG, BMP, TGA or GIF picture.";
            int w, h; if (!Size(data, kind, out w, out h) || w <= 0 || h <= 0) return "The picture is damaged: its size can't be read.";
            if (w > MaxSide || h > MaxSide || (long)w * h > MaxPixels) return "The picture is " + w + " x " + h + ", which is too large. Shrink it to 4096 pixels or less.";
            return null;
        }

        public static bool Size(byte[] d, Kind kind, out int w, out int h)
        {
            w = h = 0;
            try
            {
                if (kind == Kind.Png) { w = Big32(d, 16); h = Big32(d, 20); return true; }
                if (kind == Kind.Gif) { w = Little16(d, 6); h = Little16(d, 8); return true; }
                if (kind == Kind.Tga) { w = Little16(d, 12); h = Little16(d, 14); return true; }
                if (kind == Kind.Bmp)
                {
                    if (Little32(d, 14) == 12) { w = Little16(d, 18); h = Little16(d, 20); }
                    else { w = Little32(d, 18); h = Math.Abs(Little32(d, 22)); }
                    return true;
                }
                if (kind == Kind.Jpeg)
                    for (int at = 2; at + 9 < d.Length;)
                    {
                        if (d[at] != 0xFF) return false;
                        int marker = d[at + 1];
                        if (marker == 0xFF) { at++; continue; }
                        if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD8)) { at += 2; continue; }
                        if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC) { h = (d[at + 5] << 8) | d[at + 6]; w = (d[at + 7] << 8) | d[at + 8]; return true; }
                        at += 2 + ((d[at + 2] << 8) | d[at + 3]);
                    }
                return false;
            }
            catch (IndexOutOfRangeException) { return false; }
        }

        // BMP, TGA and the first frame of a GIF. Throws InvalidDataException with a readable reason.
        public static Picture Decode(byte[] data, Kind kind)
        {
            try
            {
                if (kind == Kind.Bmp) return Bmp(data);
                if (kind == Kind.Tga) return Tga(data);
                if (kind == Kind.Gif) return Gif(data);
                throw new InvalidDataException("No reader for " + kind + ".");
            }
            catch (IndexOutOfRangeException) { throw new InvalidDataException("The picture is damaged or cut short."); }
            catch (ArgumentException) { throw new InvalidDataException("The picture is damaged or cut short."); }
        }

        // Shrinks to at most maxSide, weighting colour by alpha so clear pixels don't darken the edges of cut-outs.
        public static Picture Fit(Picture p, int maxSide)
        {
            int factor = (Math.Max(p.Width, p.Height) + maxSide - 1) / maxSide;
            if (factor <= 1) return p;
            int w = Math.Max(1, p.Width / factor), h = Math.Max(1, p.Height / factor); var o = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    long r = 0, g = 0, b = 0, a = 0; int n = 0;
                    for (int sy = y * factor; sy < Math.Min(p.Height, (y + 1) * factor); sy++)
                        for (int sx = x * factor; sx < Math.Min(p.Width, (x + 1) * factor); sx++)
                        {
                            int i = (sy * p.Width + sx) * 4, alpha = p.Rgba[i + 3];
                            r += p.Rgba[i] * alpha; g += p.Rgba[i + 1] * alpha; b += p.Rgba[i + 2] * alpha; a += alpha; n++;
                        }
                    int at = (y * w + x) * 4;
                    if (a == 0) continue;
                    o[at] = (byte)((r + a / 2) / a); o[at + 1] = (byte)((g + a / 2) / a); o[at + 2] = (byte)((b + a / 2) / a); o[at + 3] = (byte)((a + n / 2) / n);
                }
            return new Picture { Width = w, Height = h, Rgba = o };
        }

        // ---------- BMP ----------
        static Picture Bmp(byte[] d)
        {
            int pixelsAt = Little32(d, 10), header = Little32(d, 14);
            bool core = header == 12;
            if (!core && header < 40) throw new InvalidDataException("This kind of BMP isn't supported.");
            int w = core ? Little16(d, 18) : Little32(d, 18), rawH = core ? (short)Little16(d, 20) : Little32(d, 22), h = Math.Abs(rawH);
            int bits = Little16(d, core ? 24 : 28), compression = core ? 0 : Little32(d, 30);
            if (compression != 0 && !(compression == 3 && (bits == 16 || bits == 32))) throw new InvalidDataException("Compressed BMP files aren't supported. Save it as PNG.");
            if (bits != 1 && bits != 4 && bits != 8 && bits != 16 && bits != 24 && bits != 32) throw new InvalidDataException("This BMP colour depth isn't supported.");
            uint rm = bits == 16 ? 0x7C00u : 0xFF0000u, gm = bits == 16 ? 0x3E0u : 0xFF00u, bm = bits == 16 ? 0x1Fu : 0xFFu, am = bits == 32 ? 0xFF000000u : 0u;
            if (compression == 3) { rm = (uint)Little32(d, 54); gm = (uint)Little32(d, 58); bm = (uint)Little32(d, 62); am = header >= 56 ? (uint)Little32(d, 66) : 0u; }
            int paletteAt = 14 + header, entry = core ? 3 : 4, colours = 0;
            if (bits <= 8) { colours = core ? 0 : Little32(d, 46); if (colours <= 0 || colours > 1 << bits) colours = 1 << bits; }
            int stride = (w * bits + 31) / 32 * 4;
            var o = new byte[w * h * 4]; bool anyAlpha = false;
            for (int row = 0; row < h; row++)
            {
                int source = pixelsAt + row * stride, y = rawH > 0 ? row : h - 1 - row;
                for (int x = 0; x < w; x++)
                {
                    int at = (y * w + x) * 4; byte r, g, b, a = 255;
                    if (bits <= 8)
                    {
                        int index = bits == 8 ? d[source + x] : bits == 4 ? (d[source + x / 2] >> ((x & 1) == 0 ? 4 : 0)) & 15 : (d[source + x / 8] >> (7 - (x & 7))) & 1;
                        if (index >= colours) throw new InvalidDataException("The BMP's colour table is damaged.");
                        int c = paletteAt + index * entry; b = d[c]; g = d[c + 1]; r = d[c + 2];
                    }
                    else if (bits == 24) { int c = source + x * 3; b = d[c]; g = d[c + 1]; r = d[c + 2]; }
                    else
                    {
                        uint v = bits == 16 ? (uint)Little16(d, source + x * 2) : (uint)Little32(d, source + x * 4);
                        r = Channel(v, rm); g = Channel(v, gm); b = Channel(v, bm);
                        if (am != 0) { a = Channel(v, am); if (a != 0) anyAlpha = true; }
                    }
                    o[at] = r; o[at + 1] = g; o[at + 2] = b; o[at + 3] = a;
                }
            }
            // many programs leave the fourth byte zero when there is no transparency
            if (am != 0 && !anyAlpha) for (int i = 3; i < o.Length; i += 4) o[i] = 255;
            return new Picture { Width = w, Height = h, Rgba = o };
        }

        static byte Channel(uint value, uint mask)
        {
            if (mask == 0) return 0;
            int shift = 0; while (((mask >> shift) & 1) == 0) shift++;
            uint max = mask >> shift;
            return (byte)((((value & mask) >> shift) * 255 + max / 2) / max);
        }

        // ---------- TGA ----------
        static bool TgaHeader(byte[] d)
        {
            if (d.Length < 18) return false;
            int map = d[1], type = d[2], bits = d[16];
            return map <= 1 && (type == 1 || type == 2 || type == 3 || type == 9 || type == 10 || type == 11) && (bits == 8 || bits == 15 || bits == 16 || bits == 24 || bits == 32);
        }

        static Picture Tga(byte[] d)
        {
            if (!TgaHeader(d)) throw new InvalidDataException("This kind of TGA isn't supported.");
            int type = d[2] & 7, mapLength = Little16(d, 5), mapBits = d[7], w = Little16(d, 12), h = Little16(d, 14), bits = d[16], descriptor = d[17];
            bool packed = d[2] >= 9;
            int at = 18 + d[0], mapAt = at, mapEntry = (mapBits + 7) / 8, mapFirst = Little16(d, 3);
            if (d[1] == 1) at += mapLength * mapEntry;
            if (type == 1 && (d[1] != 1 || bits != 8)) throw new InvalidDataException("This kind of TGA colour table isn't supported.");
            int size = (bits + 7) / 8; var o = new byte[w * h * 4];
            bool top = (descriptor & 0x20) != 0, right = (descriptor & 0x10) != 0, alpha = (descriptor & 15) > 0;
            int run = 0; bool repeat = false; int held = 0;
            for (int n = 0; n < w * h; n++)
            {
                int source;
                if (!packed) { source = at; at += size; }
                else
                {
                    if (run == 0) { int code = d[at++]; run = (code & 127) + 1; repeat = (code & 128) != 0; if (repeat) { held = at; at += size; } }
                    if (repeat) source = held; else { source = at; at += size; }
                    run--;
                }
                byte r, g, b, a = 255;
                if (type == 3) { r = g = b = d[source]; if (bits == 16) a = d[source + 1]; }
                else if (type == 1)
                {
                    int index = d[source] - mapFirst;
                    if (index < 0 || index >= mapLength) throw new InvalidDataException("The TGA's colour table is damaged.");
                    TgaColour(d, mapAt + index * mapEntry, mapBits, mapBits == 32, out r, out g, out b, out a);
                }
                else TgaColour(d, source, bits, bits == 32 && alpha, out r, out g, out b, out a);
                int x = n % w, y = n / w; if (right) x = w - 1 - x; if (top) y = h - 1 - y;
                int p = (y * w + x) * 4; o[p] = r; o[p + 1] = g; o[p + 2] = b; o[p + 3] = a;
            }
            return new Picture { Width = w, Height = h, Rgba = o };
        }

        static void TgaColour(byte[] d, int at, int bits, bool useAlpha, out byte r, out byte g, out byte b, out byte a)
        {
            a = 255;
            if (bits == 15 || bits == 16) { int v = Little16(d, at); r = (byte)(((v >> 10) & 31) * 255 / 31); g = (byte)(((v >> 5) & 31) * 255 / 31); b = (byte)((v & 31) * 255 / 31); return; }
            b = d[at]; g = d[at + 1]; r = d[at + 2]; if (useAlpha) a = d[at + 3];
        }

        // ---------- GIF, first frame ----------
        static Picture Gif(byte[] d)
        {
            int screenW = Little16(d, 6), screenH = Little16(d, 8), flags = d[10], at = 13;
            int globalAt = -1, globalCount = 0;
            if ((flags & 128) != 0) { globalAt = at; globalCount = 2 << (flags & 7); at += globalCount * 3; }
            int clear = -1;
            while (at < d.Length)
            {
                int block = d[at++];
                if (block == 0x21)
                {
                    int label = d[at++];
                    if (label == 0xF9 && d[at] >= 4 && (d[at + 1] & 1) != 0) clear = d[at + 4];
                    while (d[at] != 0) at += d[at] + 1;
                    at++;
                    continue;
                }
                if (block != 0x2C) break;
                int left = Little16(d, at), topY = Little16(d, at + 2), w = Little16(d, at + 4), h = Little16(d, at + 6), local = d[at + 8]; at += 9;
                int tableAt = globalAt, count = globalCount;
                if ((local & 128) != 0) { tableAt = at; count = 2 << (local & 7); at += count * 3; }
                if (tableAt < 0 || w <= 0 || h <= 0 || (long)w * h > MaxPixels) throw new InvalidDataException("The GIF is damaged.");
                var indices = Lzw(d, ref at, w * h);
                var o = new byte[screenW * screenH * 4];
                bool interlaced = (local & 64) != 0;
                int[] starts = { 0, 4, 2, 1 }, steps = { 8, 8, 4, 2 };
                int read = 0;
                for (int pass = 0; pass < (interlaced ? 4 : 1); pass++)
                    for (int row = interlaced ? starts[pass] : 0; row < h; row += interlaced ? steps[pass] : 1)
                        for (int x = 0; x < w; x++)
                        {
                            int index = indices[read++], sx = left + x, sy = screenH - 1 - (topY + row);
                            if (index == clear || index >= count || sx >= screenW || sy < 0) continue;
                            int p = (sy * screenW + sx) * 4, c = tableAt + index * 3;
                            o[p] = d[c]; o[p + 1] = d[c + 1]; o[p + 2] = d[c + 2]; o[p + 3] = 255;
                        }
                return new Picture { Width = screenW, Height = screenH, Rgba = o };
            }
            throw new InvalidDataException("The GIF holds no picture.");
        }

        static byte[] Lzw(byte[] d, ref int at, int wanted)
        {
            int minimum = d[at++];
            if (minimum < 1 || minimum > 11) throw new InvalidDataException("The GIF is damaged.");
            var joined = new MemoryStream();
            while (at < d.Length && d[at] != 0) { int n = d[at++]; joined.Write(d, at, n); at += n; }
            var bytes = joined.ToArray();
            int reset = 1 << minimum, end = reset + 1, width = minimum + 1, next = end + 1, old = -1, bitAt = 0, written = 0;
            var prefix = new int[4096]; var suffix = new byte[4096]; var stack = new byte[4097]; var o = new byte[wanted]; byte first = 0;
            while (written < wanted && bitAt + width <= bytes.Length * 8)
            {
                int code = 0; for (int i = 0; i < width; i++, bitAt++) code |= ((bytes[bitAt >> 3] >> (bitAt & 7)) & 1) << i;
                if (code == reset) { width = minimum + 1; next = end + 1; old = -1; continue; }
                if (code == end) break;
                if (old < 0)
                {
                    if (code >= reset) throw new InvalidDataException("The GIF is damaged.");
                    first = (byte)code; o[written++] = first; old = code; continue;
                }
                if (code > next) throw new InvalidDataException("The GIF is damaged.");
                int walk = code, depth = 0;
                if (code == next) { stack[depth++] = first; walk = old; }
                while (walk > end) { stack[depth++] = suffix[walk]; walk = prefix[walk]; if (depth > 4095) throw new InvalidDataException("The GIF is damaged."); }
                first = (byte)walk; stack[depth++] = first;
                while (depth > 0 && written < wanted) o[written++] = stack[--depth];
                if (next < 4096) { prefix[next] = old; suffix[next] = first; next++; if (next == 1 << width && width < 12) width++; }
                old = code;
            }
            if (written < wanted) throw new InvalidDataException("The GIF is cut short.");
            return o;
        }

        static int Little16(byte[] d, int at) { return d[at] | (d[at + 1] << 8); }
        static int Little32(byte[] d, int at) { return d[at] | (d[at + 1] << 8) | (d[at + 2] << 16) | (d[at + 3] << 24); }
        static int Big32(byte[] d, int at) { return (d[at] << 24) | (d[at + 1] << 16) | (d[at + 2] << 8) | d[at + 3]; }
    }
}
