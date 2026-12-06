using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace LiveryStudio
{
    // Plain ZIP files (stored or deflated). KSP does not ship System.IO.Compression's ZipArchive.
    internal static class SimpleZip
    {
        internal sealed class Entry
        {
            internal string Name;
            internal long Length, Packed, Offset;
            internal int Method;
            internal uint Crc;
        }

        const uint LocalMark = 0x04034b50, CentralMark = 0x02014b50, EndMark = 0x06054b50;

        internal static List<Entry> List(byte[] zip, int limit)
        {
            int end = zip.Length - 22;
            while (end >= 0 && end >= zip.Length - 22 - 65535 && U32(zip, end) != EndMark) end--;
            if (end < 0 || U32(zip, end) != EndMark) throw new InvalidDataException("This is not a ZIP file.");
            int count = U16(zip, end + 10);
            if (count > limit) throw new InvalidDataException("The ZIP exceeds " + limit + " files.");
            long at = U32(zip, end + 16);
            var entries = new List<Entry>();
            for (int i = 0; i < count; i++)
            {
                Need(zip, at, 46);
                int p = (int)at;
                if (U32(zip, p) != CentralMark) throw new InvalidDataException("The ZIP directory is damaged.");
                if ((U16(zip, p + 8) & 1) != 0) throw new InvalidDataException("Encrypted ZIP files are not supported.");
                int name = U16(zip, p + 28);
                Need(zip, at + 46, name);
                var entry = new Entry
                {
                    Method = U16(zip, p + 10), Crc = U32(zip, p + 16), Packed = U32(zip, p + 20), Length = U32(zip, p + 24),
                    Offset = U32(zip, p + 42), Name = Encoding.UTF8.GetString(zip, p + 46, name)
                };
                entries.Add(entry);
                at += 46 + name + U16(zip, p + 30) + U16(zip, p + 32);
            }
            return entries;
        }

        // The entry's content as a stream; the caller bounds how much it reads.
        internal static Stream Open(byte[] zip, Entry entry)
        {
            Need(zip, entry.Offset, 30);
            int p = (int)entry.Offset;
            if (U32(zip, p) != LocalMark) throw new InvalidDataException("The ZIP entry is damaged: " + entry.Name);
            long start = entry.Offset + 30 + U16(zip, p + 26) + U16(zip, p + 28);
            Need(zip, start, entry.Packed);
            var packed = new MemoryStream(zip, (int)start, (int)entry.Packed, false);
            if (entry.Method == 0) return packed;
            if (entry.Method == 8) return new DeflateStream(packed, CompressionMode.Decompress);
            throw new InvalidDataException("Unsupported ZIP compression: " + entry.Name);
        }

        internal static byte[] Write(IEnumerable<KeyValuePair<string, byte[]>> files)
        {
            var output = new MemoryStream();
            var central = new MemoryStream();
            var writer = new BinaryWriter(output);
            var directory = new BinaryWriter(central);
            int count = 0;
            foreach (var file in files)
            {
                byte[] name = Encoding.UTF8.GetBytes(file.Key), data = file.Value;
                var squeezed = new MemoryStream();
                using (var deflate = new DeflateStream(squeezed, CompressionLevel.Optimal, true)) deflate.Write(data, 0, data.Length);
                bool store = squeezed.Length >= data.Length;
                byte[] packed = store ? data : squeezed.ToArray();
                uint crc = Crc(data), offset = (uint)output.Position;
                // version 20, UTF-8 names, dated 1 January 1980
                writer.Write(LocalMark); Header(writer, store, crc, packed.Length, data.Length, name.Length);
                writer.Write(name); writer.Write(packed);
                directory.Write(CentralMark); directory.Write((ushort)20); Header(directory, store, crc, packed.Length, data.Length, name.Length);
                directory.Write((ushort)0); directory.Write((ushort)0); directory.Write((ushort)0); directory.Write(0u); directory.Write(offset);
                directory.Write(name);
                count++;
            }
            uint at = (uint)output.Position;
            writer.Write(central.ToArray());
            writer.Write(EndMark); writer.Write(0u); writer.Write((ushort)count); writer.Write((ushort)count);
            writer.Write((uint)central.Length); writer.Write(at); writer.Write((ushort)0);
            writer.Flush();
            return output.ToArray();
        }

        static void Header(BinaryWriter to, bool store, uint crc, int packed, int length, int name)
        {
            to.Write((ushort)20); to.Write((ushort)0x800); to.Write((ushort)(store ? 0 : 8)); to.Write((ushort)0); to.Write((ushort)0x21);
            to.Write(crc); to.Write((uint)packed); to.Write((uint)length); to.Write((ushort)name); to.Write((ushort)0);
        }

        static readonly uint[] table = Table();
        static uint[] Table()
        {
            var made = new uint[256];
            for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1; made[n] = c; }
            return made;
        }

        internal static uint Crc(byte[] data)
        {
            uint c = 0xffffffffu;
            foreach (byte b in data) c = table[(c ^ b) & 255] ^ (c >> 8);
            return c ^ 0xffffffffu;
        }

        static void Need(byte[] zip, long at, long length)
        {
            if (at < 0 || length < 0 || at + length > zip.Length) throw new InvalidDataException("The ZIP file is cut short or damaged.");
        }

        static int U16(byte[] b, int at) { return b[at] | b[at + 1] << 8; }
        static uint U32(byte[] b, int at) { return (uint)(b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24); }
    }
}
