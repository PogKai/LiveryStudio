using System;
using System.IO;
using System.IO.Compression;

namespace LiveryStudio
{
    // Second compression of a finished PNG with the Ionic.Zip library KSP ships.
    public static partial class PngPack
    {
        // Found by name so the mod still loads without it.
        static readonly Lazy<Func<byte[], byte[]>> Ionic9 = new Lazy<Func<byte[], byte[]>>(BindIonic);
        public static bool Strong { get { return Ionic9.Value != null; } }

        static Func<byte[], byte[]> BindIonic()
        {
            try
            {
                var stream = Type.GetType("Ionic.Zlib.ZlibStream, Ionic.Zip", false);
                if (stream == null) return null;
                var mode = stream.Assembly.GetType("Ionic.Zlib.CompressionMode", true);
                var level = stream.Assembly.GetType("Ionic.Zlib.CompressionLevel", true);
                var make = stream.GetConstructor(new[] { typeof(Stream), mode, level, typeof(bool) });
                if (make == null) return null;
                object compress = Enum.Parse(mode, "Compress"), best = Enum.Parse(level, "BestCompression");
                return plain =>
                {
                    var packed = new MemoryStream();
                    using (var z = (Stream)make.Invoke(new[] { packed, compress, best, (object)true })) z.Write(plain, 0, plain.Length);
                    return packed.ToArray();
                };
            }
            catch (Exception) { return null; }
        }

        // The input unchanged unless the new data is smaller and unpacks to the same bytes.
        public static byte[] Tighten(byte[] png) { return Tighten(png, Ionic9.Value); }

        public static byte[] Tighten(byte[] png, Func<byte[], byte[]> zip)
        {
            if (zip == null) return png;
            try
            {
                bool smaller = false;
                var output = Rewrite(png, stream =>
                {
                    byte[] plain = Inflate(stream), packed = zip(plain);
                    smaller = packed.Length < stream.Length && Same(Inflate(packed), plain) && Read(packed, packed.Length - 4) == Adler(plain);
                    return smaller ? packed : stream;
                });
                return smaller ? output : png;
            }
            catch (Exception) { return png; }
        }

        static byte[] Inflate(byte[] stream)
        {
            var plain = new MemoryStream();
            using (var inflate = new DeflateStream(new MemoryStream(stream, 2, stream.Length - 6), CompressionMode.Decompress)) inflate.CopyTo(plain);
            return plain.ToArray();
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
