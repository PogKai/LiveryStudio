using System;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;

namespace LiveryStudio
{
    // Recompresses a PNG's pixel data without changing a pixel; Unity's encoder compresses weakly and craft files embed the result.
    public static partial class PngPack
    {
        static readonly uint[] CrcTable = MakeCrcTable();

        // Returns the input unchanged if it isn't a plain PNG or wouldn't get smaller.
        public static byte[] Shrink(byte[] png) { return Rewrite(png, Recompress); }

        // Replaces the compressed pixel data; keeps the input when that doesn't make it smaller.
        static byte[] Rewrite(byte[] png, Func<byte[], byte[]> repack)
        {
            try
            {
                if (png == null || png.Length < 45 || png[1] != 'P' || png[2] != 'N' || png[3] != 'G') return png;
                var output = new MemoryStream(png.Length); output.Write(png, 0, 8);
                var data = new MemoryStream(); bool written = false;
                for (int at = 8; at + 12 <= png.Length;)
                {
                    int length = (int)Read(png, at); if (length < 0 || length > png.Length - at - 12) return png;
                    if (png[at + 4] == 'I' && png[at + 5] == 'D' && png[at + 6] == 'A' && png[at + 7] == 'T') data.Write(png, at + 8, length);
                    else
                    {
                        if (data.Length > 0 && !written) { Chunk(output, "IDAT", repack(data.ToArray())); written = true; }
                        output.Write(png, at, length + 12);
                    }
                    at += length + 12;
                }
                return written && output.Length < png.Length ? output.ToArray() : png;
            }
            catch (Exception) { return png; } // the original is always a valid picture
        }


        // Smallest PNG for a baked piece: exact palette for 256 colours or fewer, RGB when opaque, else RGBA,
        // then the near-lossless flat-colour and palette steps. Only the palette steps change colour under fully clear pixels.
        public static byte[] Best(UnityEngine.Texture2D texture)
        {
            byte[] unity = UnityEngine.ImageConversion.EncodeToPNG(texture);
            try { return Best(unity, texture.GetPixels32(), texture.width, texture.height); }
            catch (Exception) { return unity; }
        }

        // Pixels are in Unity order (bottom row first); unity is the engine's own encoding of them.
        public static byte[] Best(byte[] unity, UnityEngine.Color32[] pixels, int width, int height)
        {
            var best = Shrink(unity); var own = Encode(pixels, width, height);
            if (own != null && own.Length < best.Length) best = own;
            if (best.Length > 20000)
            {
                var flat = Flat(pixels);
                var packed = flat == null ? null : Encode(flat, width, height);
                if (packed != null && packed.Length < best.Length * 0.6) best = packed;
            }
            if (best.Length > 8000)
                foreach (var reduced in Quantize(pixels))
                {
                    var small = Encode(reduced, width, height);
                    if (small != null && small.Length < best.Length) best = small;
                }
            return Tighten(best);
        }


        // Packs pieces on worker threads: pixels are read on the main thread, only plain arrays cross over.
        public sealed class Queue
        {
            readonly System.Collections.Generic.List<KeyValuePair<System.Threading.Tasks.Task<byte[]>, Action<byte[]>>> waiting = new System.Collections.Generic.List<KeyValuePair<System.Threading.Tasks.Task<byte[]>, Action<byte[]>>>();
            public int Pending { get { return waiting.Count; } }

            public void Add(UnityEngine.Texture2D texture, Action<byte[]> store)
            {
                byte[] unity = UnityEngine.ImageConversion.EncodeToPNG(texture); var pixels = texture.GetPixels32(); int w = texture.width, h = texture.height;
                var task = System.Threading.Tasks.Task.Run(() => { try { return Best(unity, pixels, w, h); } catch (Exception) { return unity; } });
                waiting.Add(new KeyValuePair<System.Threading.Tasks.Task<byte[]>, Action<byte[]>>(task, store));
            }

            // Hands every finished result, oldest first, to its store callback on the calling thread.
            public void Drain()
            {
                while (waiting.Count > 0 && waiting[0].Key.IsCompleted) { var next = waiting[0]; waiting.RemoveAt(0); next.Value(next.Key.Result); }
            }
        }


        // Flat-colour paint (camouflage with hard edges): snap every pixel to the few colours the piece really uses, so it stores as a tiny
        // palette picture. Only pieces with a hard (on/off) edge and at least 96% of their pixels in at most 24 colours qualify; the rest
        // are anti-aliased edge pixels. Returns null for anything else.
        static UnityEngine.Color32[] Flat(UnityEngine.Color32[] px)
        {
            var counts = new System.Collections.Generic.Dictionary<uint, int>(); long opaque = 0;
            foreach (var c in px)
            {
                if (c.a != 0 && c.a != 255) return null;
                if (c.a == 255) { uint k = ((uint)c.r << 16) | ((uint)c.g << 8) | c.b; int n; counts.TryGetValue(k, out n); counts[k] = n + 1; opaque++; }
            }
            if (opaque == 0) return null;
            var chosen = new System.Collections.Generic.List<uint>(); long covered = 0;
            foreach (var pair in counts.OrderByDescending(kv => kv.Value))
            {
                if (chosen.Count >= 24 || pair.Value < opaque * .002) break;
                chosen.Add(pair.Key); covered += pair.Value;
            }
            if (covered < opaque * .96 || chosen.Count == 0) return null;
            var map = new System.Collections.Generic.Dictionary<uint, UnityEngine.Color32>(); var output = new UnityEngine.Color32[px.Length];
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i]; uint k = ((uint)c.r << 16) | ((uint)c.g << 8) | c.b; UnityEngine.Color32 to;
                if (!map.TryGetValue(k, out to))
                {
                    long best = long.MaxValue; uint pick = chosen[0];
                    foreach (var q in chosen)
                    {
                        long dr = c.r - (int)((q >> 16) & 255), dg = c.g - (int)((q >> 8) & 255), db = c.b - (int)(q & 255); long d = dr * dr + dg * dg + db * db;
                        if (d < best) { best = d; pick = q; }
                    }
                    map[k] = to = new UnityEngine.Color32((byte)(pick >> 16), (byte)(pick >> 8), (byte)pick, 255);
                }
                output[i] = new UnityEngine.Color32(to.r, to.g, to.b, c.a);
            }
            return output;
        }


        // Error of one colour after reduction, or -1 when it is clear before and after. Colour error counts only as much as the pixel shows.
        static int Error(uint k, UnityEngine.Color32 to)
        {
            int a = (int)(k & 255), dc = Math.Max(Math.Abs(to.r - (int)((k >> 24) & 255)), Math.Max(Math.Abs(to.g - (int)((k >> 16) & 255)), Math.Abs(to.b - (int)((k >> 8) & 255))));
            if (a == 0 && to.a == 0) return -1;
            return Math.Max(Math.Abs(to.a - a), dc * Math.Max(a, (int)to.a) / 255);
        }

        // Largest palette tried.
        const int PaletteMax = 256;


        // Reduced pictures at 32, 64, 128 and 256 colours; yields each one that stays close to the picture.
        static System.Collections.Generic.IEnumerable<UnityEngine.Color32[]> Quantize(UnityEngine.Color32[] px)
        {
            var sizes = new System.Collections.Generic.List<int>();
            foreach (int s in new[] { 32, 64, 128 }) sizes.Add(s);
            sizes.Add(PaletteMax);
            var counts = new System.Collections.Generic.Dictionary<uint, int>();
            uint prev = 0; int run = 0;
            foreach (var c in px)
            {
                uint k = ((uint)c.r << 24) | ((uint)c.g << 16) | ((uint)c.b << 8) | c.a;
                if (run > 0 && k == prev) { run++; continue; }
                if (run > 0) { int n; counts.TryGetValue(prev, out n); counts[prev] = n + run; }
                prev = k; run = 1;
            }
            if (run > 0) { int n; counts.TryGetValue(prev, out n); counts[prev] = n + run; }
            foreach (var reduced in MedianCut(px, counts, sizes)) yield return reduced;
            foreach (int size in sizes) { var reduced = Grid(px, counts, size); if (reduced != null) yield return reduced; }
        }

        // Popularity on a 16-level grid, close to Pillow's octree: the most used cells become the palette, other colours take the nearest entry.
        // Fully clear colours keep their own cells and only map to clear entries, so the colour under clear edges stays close.
        static UnityEngine.Color32[] Grid(UnityEngine.Color32[] px, System.Collections.Generic.Dictionary<uint, int> counts, int size)
        {
            var cells = new System.Collections.Generic.Dictionary<uint, double[]>();
            foreach (var pair in counts)
            {
                uint k = pair.Key, a = k & 255, cell = ((k >> 4) & 0x0F0F0F00u) | (a == 0 ? 0u : 1u + (a >> 4)); double[] sum; int n = pair.Value;
                if (!cells.TryGetValue(cell, out sum)) cells[cell] = sum = new double[5];
                sum[0] += n * (double)(k >> 24); sum[1] += n * (double)((k >> 16) & 255); sum[2] += n * (double)((k >> 8) & 255); sum[3] += n * (double)a; sum[4] += n;
            }
            var chosen = new System.Collections.Generic.Dictionary<uint, UnityEngine.Color32>(); var entries = new System.Collections.Generic.List<UnityEngine.Color32>();
            foreach (var pair in cells.OrderByDescending(kv => kv.Value[4]).Take(size))
            {
                var s = pair.Value; var mean = new UnityEngine.Color32((byte)Math.Round(s[0] / s[4]), (byte)Math.Round(s[1] / s[4]), (byte)Math.Round(s[2] / s[4]), (byte)Math.Round(s[3] / s[4]));
                if ((pair.Key & 255) == 0) mean.a = 0;
                chosen[pair.Key] = mean; entries.Add(mean);
            }
            var map = new System.Collections.Generic.Dictionary<uint, UnityEngine.Color32>(); bool anyClear = entries.Exists(x => x.a == 0);
            foreach (var pair in counts)
            {
                uint k = pair.Key, a = k & 255, cell = ((k >> 4) & 0x0F0F0F00u) | (a == 0 ? 0u : 1u + (a >> 4)); UnityEngine.Color32 to;
                if (!chosen.TryGetValue(cell, out to))
                {
                    int best = int.MaxValue; to = entries[0];
                    foreach (var e in entries)
                    {
                        if (a == 0 && e.a != 0 && anyClear) continue;
                        int d = a == 0 ? Math.Max(Math.Abs(e.r - (int)(k >> 24)), Math.Max(Math.Abs(e.g - (int)((k >> 16) & 255)), Math.Abs(e.b - (int)((k >> 8) & 255)))) + e.a * 4 : Math.Max(0, Error(k, e));
                        if (d < best) { best = d; to = e; }
                    }
                }
                map[k] = to;
            }
            return Accept(px, counts, map);
        }

        static System.Collections.Generic.IEnumerable<UnityEngine.Color32[]> MedianCut(UnityEngine.Color32[] px, System.Collections.Generic.Dictionary<uint, int> counts, System.Collections.Generic.List<int> sizes)
        {
            var boxes = new System.Collections.Generic.List<System.Collections.Generic.List<uint>> { new System.Collections.Generic.List<uint>(counts.Keys) };
            int next = 0;
            while (next < sizes.Count)
            {
                if (boxes.Count >= sizes[next]) { var done = Reduce(px, counts, boxes); if (done != null) yield return done; next++; continue; }
                int pick = -1; double bestScore = 0;
                for (int i = 0; i < boxes.Count; i++)
                {
                    if (boxes[i].Count < 2) continue; long pop = 0; int[] lo = { 255, 255, 255, 255 }, hi = new int[4];
                    foreach (var k in boxes[i]) { pop += counts[k]; for (int ch = 0; ch < 4; ch++) { int v = (int)(k >> (24 - 8 * ch)) & 255; if (v < lo[ch]) lo[ch] = v; if (v > hi[ch]) hi[ch] = v; } }
                    int range = Math.Max(Math.Max(hi[0] - lo[0], hi[1] - lo[1]), Math.Max(hi[2] - lo[2], hi[3] - lo[3]));
                    double score = range * Math.Sqrt(pop); if (score > bestScore) { bestScore = score; pick = i; }
                }
                if (pick < 0) { var all = Reduce(px, counts, boxes); if (all != null) yield return all; yield break; }
                var box = boxes[pick]; int widest = 0, widestRange = -1;
                for (int ch = 0; ch < 4; ch++) { int mn = 255, mx = 0; foreach (var k in box) { int v = (int)(k >> (24 - 8 * ch)) & 255; if (v < mn) mn = v; if (v > mx) mx = v; } if (mx - mn > widestRange) { widestRange = mx - mn; widest = ch; } }
                int shift = 24 - 8 * widest; box.Sort((x, y) => ((int)(x >> shift) & 255).CompareTo((int)(y >> shift) & 255));
                long total = 0; foreach (var k in box) total += counts[k]; long run = 0; int cut = 1;
                for (int i = 0; i < box.Count - 1; i++) { run += counts[box[i]]; cut = i + 1; if (run * 2 >= total) break; }
                boxes[pick] = box.GetRange(0, cut); boxes.Add(box.GetRange(cut, box.Count - cut));
            }
        }

        // Maps every colour to its box's mean. Returns null when the result strays too far from the picture.
        static UnityEngine.Color32[] Reduce(UnityEngine.Color32[] px, System.Collections.Generic.Dictionary<uint, int> counts, System.Collections.Generic.List<System.Collections.Generic.List<uint>> boxes)
        {
            var map = new System.Collections.Generic.Dictionary<uint, UnityEngine.Color32>();
            foreach (var box in boxes)
            {
                double r = 0, g = 0, b = 0, a = 0; long pop = 0;
                foreach (var k in box) { int n = counts[k]; pop += n; r += n * (double)((k >> 24) & 255); g += n * (double)((k >> 16) & 255); b += n * (double)((k >> 8) & 255); a += n * (double)(k & 255); }
                var mean = new UnityEngine.Color32((byte)Math.Round(r / pop), (byte)Math.Round(g / pop), (byte)Math.Round(b / pop), (byte)Math.Round(a / pop));
                foreach (var k in box) map[k] = mean;
            }
            return Accept(px, counts, map);
        }

        // The reduced picture, or null when it strays too far from the original (see Error).
        static UnityEngine.Color32[] Accept(UnityEngine.Color32[] px, System.Collections.Generic.Dictionary<uint, int> counts, System.Collections.Generic.Dictionary<uint, UnityEngine.Color32> map)
        {
            double err = 0; long seen = 0, off = 0;
            foreach (var pair in map)
            {
                int e = Error(pair.Key, pair.Value); if (e < 0) continue;
                int n = counts[pair.Key]; err += e * n; seen += n; if (e > 16) off += n;
            }
            if (seen == 0) return null;
            if (err / seen > 2 || off > seen * 0.005) return null;
            var output = new UnityEngine.Color32[px.Length];
            uint prev = 0; UnityEngine.Color32 to = default(UnityEngine.Color32); bool have = false;
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i]; uint k = ((uint)c.r << 24) | ((uint)c.g << 16) | ((uint)c.b << 8) | c.a;
                if (!have || k != prev) { to = map[k]; prev = k; have = true; }
                output[i] = to;
            }
            return output;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        static int Predict(int f, int a, int b, int c)
        {
            switch (f)
            {
                case 1: return a;
                case 2: return b;
                case 3: return (a + b) / 2;
                case 4: { int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c); return pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
                default: return 0;
            }
        }

        static byte[] Encode(UnityEngine.Color32[] px, int w, int h)
        {
            int count = px.Length; bool opaque = true, small = true; var raw = new byte[count]; var plKey = new uint[256]; int colours = 0;
            var slotKey = new uint[1024]; var slotIndex = new int[1024]; // open-addressing table: index + 1, 0 when empty
            uint last = 0; int lastIndex = -1;
            for (int i = 0; i < count; i++)
            {
                var c = px[i]; if (c.a != 255) opaque = false;
                if (!small) { if (!opaque) break; continue; }
                uint k = ((uint)c.r << 24) | ((uint)c.g << 16) | ((uint)c.b << 8) | c.a;
                if (lastIndex >= 0 && k == last) { raw[i] = (byte)lastIndex; continue; }
                int slot = (int)((k * 2654435761u) >> 22), found = -1;
                while (slotIndex[slot] != 0) { if (slotKey[slot] == k) { found = slotIndex[slot] - 1; break; } slot = (slot + 1) & 1023; }
                if (found < 0)
                {
                    if (colours >= 256) { small = false; continue; }
                    found = colours++; plKey[found] = k; slotKey[slot] = k; slotIndex[slot] = colours;
                }
                raw[i] = (byte)found; last = k; lastIndex = found;
            }
            int bpp; byte colourType; byte[] plte = null, trns = null;
            if (small)
            {
                bpp = 1; colourType = 3; plte = new byte[colours * 3]; trns = new byte[colours];
                for (int e = 0; e < colours; e++) { uint k = plKey[e]; plte[e * 3] = (byte)(k >> 24); plte[e * 3 + 1] = (byte)(k >> 16); plte[e * 3 + 2] = (byte)(k >> 8); trns[e] = (byte)k; }
            }
            else
            {
                bpp = opaque ? 3 : 4; colourType = (byte)(opaque ? 2 : 6); raw = new byte[count * bpp];
                for (int i = 0; i < count; i++) { var c = px[i]; raw[i * bpp] = c.r; raw[i * bpp + 1] = c.g; raw[i * bpp + 2] = c.b; if (!opaque) raw[i * bpp + 3] = c.a; }
            }
            byte[] packed;
            if (!small) packed = Pack(raw, w, h, bpp, true);
            else { var a = Pack(raw, w, h, bpp, true); var b = Pack(raw, w, h, bpp, false); packed = b.Length < a.Length ? b : a; }
            var output = new MemoryStream(); output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            var header = new MemoryStream(); Write(header, (uint)w); Write(header, (uint)h); header.WriteByte(8); header.WriteByte(colourType); header.WriteByte(0); header.WriteByte(0); header.WriteByte(0);
            Chunk(output, "IHDR", header.ToArray());
            if (plte != null) { Chunk(output, "PLTE", plte); Chunk(output, "tRNS", trns); }
            Chunk(output, "IDAT", packed); Chunk(output, "IEND", new byte[0]);
            return output.ToArray();
        }

        // Small palette pieces keep the smaller of adaptive and unfiltered rows; other pieces stay adaptive.

        // Cost of a filtered byte: its distance from zero, wrapping at 128.
        static readonly int[] Fold = MakeFold();
        static int[] MakeFold() { var t = new int[256]; for (int d = 0; d < 256; d++) t[d] = d < 128 ? d : 256 - d; return t; }

        // Sum of folded residuals of one row under filter f. up is the row above (all zero for the first row).
        static long RowCost(byte[] raw, int cur, byte[] above, int up, int stride, int bpp, int f)
        {
            long sum = 0; int x = 0;
            if (f == 0) { for (; x < stride; x++) sum += Fold[raw[cur + x]]; return sum; }
            for (; x < bpp && x < stride; x++) sum += Fold[(byte)(raw[cur + x] - Predict(f, 0, above[up + x], 0))];
            switch (f)
            {
                case 1: for (; x < stride; x++) sum += Fold[(byte)(raw[cur + x] - raw[cur + x - bpp])]; break;
                case 2: for (; x < stride; x++) sum += Fold[(byte)(raw[cur + x] - above[up + x])]; break;
                case 3: for (; x < stride; x++) sum += Fold[(byte)(raw[cur + x] - ((raw[cur + x - bpp] + above[up + x]) >> 1))]; break;
                default: for (; x < stride; x++) sum += Fold[(byte)(raw[cur + x] - Predict(4, raw[cur + x - bpp], above[up + x], above[up + x - bpp]))]; break;
            }
            return sum;
        }

        // zlib stream of the filtered rows. Unity rows run bottom-up; PNG rows run top-down.
        static byte[] Pack(byte[] raw, int w, int h, int bpp, bool adaptive)
        {
            // Adaptive: each row takes the filter with the smallest sum of absolute residuals.
            int stride = w * bpp; var filtered = new byte[(stride + 1) * h]; var zero = new byte[stride];
            for (int y = 0; y < h; y++)
            {
                int cur = (h - 1 - y) * stride; byte[] above = y == 0 ? zero : raw; int up = y == 0 ? 0 : (h - y) * stride; int bestF = 0;
                if (adaptive)
                {
                    long bestSum = long.MaxValue;
                    for (int f = 0; f < 5; f++) { long sum = RowCost(raw, cur, above, up, stride, bpp, f); if (sum < bestSum) { bestSum = sum; bestF = f; } }
                }
                int at = y * (stride + 1); filtered[at++] = (byte)bestF; int x = 0;
                if (bestF == 0) { Buffer.BlockCopy(raw, cur, filtered, at, stride); continue; }
                for (; x < bpp && x < stride; x++) filtered[at + x] = (byte)(raw[cur + x] - Predict(bestF, 0, above[up + x], 0));
                switch (bestF)
                {
                    case 1: for (; x < stride; x++) filtered[at + x] = (byte)(raw[cur + x] - raw[cur + x - bpp]); break;
                    case 2: for (; x < stride; x++) filtered[at + x] = (byte)(raw[cur + x] - above[up + x]); break;
                    case 3: for (; x < stride; x++) filtered[at + x] = (byte)(raw[cur + x] - ((raw[cur + x - bpp] + above[up + x]) >> 1)); break;
                    default: for (; x < stride; x++) filtered[at + x] = (byte)(raw[cur + x] - Predict(4, raw[cur + x - bpp], above[up + x], above[up + x - bpp])); break;
                }
            }
            var packed = new MemoryStream(); packed.WriteByte(0x78); packed.WriteByte(0xDA);
            using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, true)) deflate.Write(filtered, 0, filtered.Length);
            Write(packed, Adler(filtered));
            return packed.ToArray();
        }

        // zlib stream in, zlib stream out: 2 header bytes, deflate data, Adler-32 of the plain bytes
        static byte[] Recompress(byte[] stream)
        {
            var plain = new MemoryStream();
            using (var inflate = new DeflateStream(new MemoryStream(stream, 2, stream.Length - 6), CompressionMode.Decompress)) inflate.CopyTo(plain);
            byte[] bytes = plain.ToArray(); uint check = Adler(bytes);
            if (check != Read(stream, stream.Length - 4)) throw new InvalidDataException("PNG data did not unpack cleanly");
            var packed = new MemoryStream(); packed.WriteByte(0x78); packed.WriteByte(0x9C);
            using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, true)) deflate.Write(bytes, 0, bytes.Length);
            Write(packed, check); return packed.ToArray();
        }

        static uint Adler(byte[] bytes)
        {
            uint a = 1, b = 0;
            for (int i = 0; i < bytes.Length;)
            {
                int end = Math.Min(bytes.Length, i + 5552);
                for (; i < end; i++) { a += bytes[i]; b += a; }
                a %= 65521; b %= 65521;
            }
            return (b << 16) | a;
        }

        static void Chunk(Stream output, string kind, byte[] body)
        {
            Write(output, (uint)body.Length);
            var tagged = new byte[body.Length + 4]; for (int i = 0; i < 4; i++) tagged[i] = (byte)kind[i];
            Buffer.BlockCopy(body, 0, tagged, 4, body.Length); output.Write(tagged, 0, tagged.Length);
            uint crc = 0xFFFFFFFFu; foreach (var value in tagged) crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
            Write(output, crc ^ 0xFFFFFFFFu);
        }

        static uint[] MakeCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; table[n] = c; }
            return table;
        }
        static uint Read(byte[] b, int at) { return ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3]; }
        static void Write(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    }
}
