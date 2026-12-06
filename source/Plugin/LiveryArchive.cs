using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LiveryStudio
{
    internal static class LiveryArchive
    {
        const int MaxZip = 25_000_000, MaxTotal = 80_000_000, MaxFile = 16_000_000, MaxFiles = 500;
        const string Manifest = "manifest.cfg", Preset = "livery/preset.cfg", Images = "livery/images/", Thumbnail = "thumbnail.png", Fonts = "fonts/";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal sealed class Package
        {
            internal ConfigNode Design;
            internal readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            internal string Name { get { return LiveryNames.Clean(Design.GetValue("title")); } }
            internal long Bytes;
            internal int FontCount;
        }

        static IEnumerable<KeyValuePair<ConfigNode, string>> Pictures(ConfigNode preset)
        {
            foreach (var layer in preset.GetNodes("LAYER")) yield return new KeyValuePair<ConfigNode, string>(layer, "png");
            foreach (var sheet in preset.GetNodes("PAINTSHEET"))
                foreach (var view in sheet.GetNodes("VIEW"))
                {
                    yield return new KeyValuePair<ConfigNode, string>(view, "png");
                    yield return new KeyValuePair<ConfigNode, string>(view, "material");
                }
            foreach (var item in preset.GetNodes("OBJECT"))
                if (item.HasValue("png")) yield return new KeyValuePair<ConfigNode, string>(item, "png");
        }

        static ConfigNode ReadNode(byte[] bytes, string name)
        {
            if (bytes.Length > 1_000_000) throw new InvalidDataException("The livery metadata is too large.");
            string text = Utf8.GetString(bytes).TrimStart('\uFEFF');
            int depth = 0;
            foreach (string line in text.Split('\n'))
            {
                string part = line.Trim();
                if (part == "{") depth++;
                if (part == "}") depth--;
                if (depth < 0 || depth > 24) throw new InvalidDataException("Invalid structure in " + name + ".");
            }
            if (depth != 0) throw new InvalidDataException("Invalid structure in " + name + ".");
            var root = ConfigNode.Parse(text);
            var node = root?.GetNode(name);
            if (node == null) throw new InvalidDataException("Missing " + name + ".");
            return node;
        }

        internal static ConfigNode ReadSavedDesign(string path)
        {
            var design = ReadNode(ReadFile(path), "LIVERY_PRESET");
            CheckVersion(design);
            return design;
        }

        static void CheckVersion(ConfigNode design)
        {
            string version = design.GetValue("version");
            if (version != "1" && version != "2") throw new InvalidDataException("Unsupported livery preset version.");
        }

        internal static Package Prepare(string path, IEnumerable<string> fonts)
        {
            var package = new Package { Design = ReadSavedDesign(path) };
            string library = Path.GetDirectoryName(path);
            var paths = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in Pictures(package.Design))
            {
                string file = LocalPicture(library, item.Key.GetValue(item.Value));
                if (!paths.TryGetValue(file, out string entry))
                {
                    entry = Images + paths.Count.ToString("D3") + ".png";
                    paths.Add(file, entry);
                    Add(package, entry, ReadFile(file), Path.GetFileName(file));
                }
                item.Key.SetValue(item.Value, entry);
            }
            string thumbnail = LocalPicture(library, Path.GetFileNameWithoutExtension(path) + "/thumb.png", false);
            if (File.Exists(thumbnail)) Add(package, Thumbnail, ReadFile(thumbnail), Thumbnail);
            foreach (string font in fonts)
            {
                string entry = Fonts + Path.GetFileName(font);
                if (!EntryAllowed(entry)) throw new InvalidDataException("This font filename cannot be shared: " + Path.GetFileName(font));
                Add(package, entry, ReadFile(font), Path.GetFileName(font));
            }
            Add(package, Preset, Utf8.GetBytes(package.Design.ToString()), Preset);
            var manifest = new ConfigNode("LIVERY_ARCHIVE");
            manifest.AddValue("version", 1);
            manifest.AddValue("title", package.Name);
            Add(package, Manifest, Utf8.GetBytes(manifest.ToString()), Manifest);
            return package;
        }

        internal static string LocalPicture(string library, string relative, bool mustExist = true)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) throw new InvalidDataException("The livery contains an invalid picture path.");
            string root = Path.GetFullPath(library).TrimEnd(Path.DirectorySeparatorChar);
            string file = Path.GetFullPath(Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar)));
            if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The livery refers to a picture outside its library.");
            for (string dir = file; dir != root; dir = Path.GetDirectoryName(dir))
            {
                if ((Directory.Exists(dir) || File.Exists(dir)) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("The livery refers to a linked picture path.");
            }
            if (mustExist && !File.Exists(file)) throw new FileNotFoundException("Picture is missing: " + Path.GetFileName(file));
            return file;
        }

        static byte[] ReadFile(string file)
        {
            using (var stream = File.OpenRead(file)) return Read(stream, stream.Length, Path.GetFileName(file));
        }

        static byte[] Read(Stream stream, long length, string entry, int limit = MaxFile)
        {
            if (length <= 0 || length > limit) throw new InvalidDataException(entry + " is empty or exceeds 16 MB.");
            var bytes = new byte[(int)length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = stream.Read(bytes, offset, bytes.Length - offset);
                if (count == 0) throw new InvalidDataException("Truncated archive entry: " + entry);
                offset += count;
            }
            if (stream.ReadByte() != -1) throw new InvalidDataException("Entry exceeds its declared size: " + entry);
            return bytes;
        }

        static void Add(Package data, string path, byte[] bytes, string label)
        {
            if (data.Files.ContainsKey(path)) throw new InvalidDataException("Duplicate file: " + label);
            if (data.Files.Count == MaxFiles || data.Bytes + bytes.Length > MaxTotal)
            {
                var largest = new List<KeyValuePair<string, byte[]>>(data.Files);
                largest.Sort((a, b) => b.Value.Length.CompareTo(a.Value.Length));
                string detail = largest.Count == 0 ? "" : " Largest archive entry so far: " + largest[0].Key + ".";
                throw new InvalidDataException("The livery exceeds 500 files or 80 MB unpacked at " + label + "." + detail);
            }
            data.Files.Add(path, bytes);
            data.Bytes += bytes.Length;
            if (path.StartsWith(Fonts, StringComparison.Ordinal)) data.FontCount++;
        }

        static bool EntryAllowed(string path)
        {
            if (path == Manifest || path == Preset || path == Thumbnail) return true;
            bool image = path.StartsWith(Images, StringComparison.Ordinal);
            if (!image && !path.StartsWith(Fonts, StringComparison.Ordinal)) return false;
            string name = path.Substring(image ? Images.Length : Fonts.Length);
            if (name != LiveryNames.Clean(name) || name.IndexOfAny(new[] { '/', '\\' }) >= 0) return false;
            string ext = Path.GetExtension(name).ToLowerInvariant();
            return image ? ext == ".png" : ext == ".ttf" || ext == ".otf";
        }

        internal static Package Inspect(string path)
        {
            var package = new Package();
            byte[] zip;
            using (var input = File.OpenRead(path))
            {
                if (input.Length > MaxZip) throw new InvalidDataException("The ZIP exceeds 25 MB.");
                zip = Read(input, input.Length, Path.GetFileName(path), MaxZip);
            }
            var listed = SimpleZip.List(zip, MaxFiles);
            long total = 0;
            foreach (var entry in listed)
            {
                if (!EntryAllowed(entry.Name)) throw new InvalidDataException("Unexpected archive entry: " + entry.Name);
                if (entry.Length <= 0 || entry.Length > MaxFile) throw new InvalidDataException(entry.Name + " is empty or exceeds 16 MB.");
                total += entry.Length;
                if (total > MaxTotal) throw new InvalidDataException("The ZIP exceeds 80 MB unpacked.");
            }
            foreach (var entry in listed)
                using (var stream = SimpleZip.Open(zip, entry))
                {
                    var bytes = Read(stream, entry.Length, entry.Name);
                    if (SimpleZip.Crc(bytes) != entry.Crc) throw new InvalidDataException("Damaged archive entry: " + entry.Name);
                    Add(package, entry.Name, bytes, entry.Name);
                }
            if (!package.Files.TryGetValue(Manifest, out byte[] manifest) || ReadNode(manifest, "LIVERY_ARCHIVE").GetValue("version") != "1")
                throw new InvalidDataException("Unsupported livery archive.");
            if (!package.Files.TryGetValue(Preset, out byte[] design)) throw new InvalidDataException("The ZIP contains no livery preset.");
            package.Design = ReadNode(design, "LIVERY_PRESET");
            CheckVersion(package.Design);
            var references = new HashSet<string>(StringComparer.Ordinal);
            var entries = new HashSet<string>(package.Files.Keys, StringComparer.Ordinal);
            foreach (var item in Pictures(package.Design))
            {
                string picture = item.Key.GetValue(item.Value) ?? "";
                if (!picture.StartsWith(Images, StringComparison.Ordinal) || !entries.Contains(picture))
                    throw new InvalidDataException("The ZIP is missing a picture referenced by the livery.");
                references.Add(picture);
            }
            foreach (var file in package.Files)
            {
                if (file.Key == Thumbnail || file.Key.StartsWith(Images, StringComparison.Ordinal))
                {
                    if (file.Key != Thumbnail && !references.Contains(file.Key))
                        throw new InvalidDataException("The ZIP contains an unused livery picture.");
                    if (ImageFile.Problem(file.Value, file.Key, out var kind) != null || kind != ImageFile.Kind.Png ||
                        (file.Key == Thumbnail && (!ImageFile.Size(file.Value, kind, out int w, out int h) || w > 1024 || h > 1024)))
                        throw new InvalidDataException("Invalid PNG: " + file.Key);
                }
            }
            return package;
        }

        internal static byte[] WriteZip(Package package)
        {
            var data = SimpleZip.Write(package.Files);
            if (data.Length > MaxZip) throw new InvalidDataException("The compressed ZIP exceeds 25 MB.");
            return data;
        }

        internal static void WriteNew(string path, byte[] data)
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                try { stream.Write(data, 0, data.Length); stream.Flush(); }
                catch { stream.Dispose(); File.Delete(path); throw; }
            }
        }

        internal static void Install(Package package, string library, string name)
        {
            string target = Path.Combine(library, name), cfg = target + ".cfg";
            string staging = Path.Combine(library, ".import-" + Guid.NewGuid().ToString("N")), tempCfg = staging + ".tmp";
            var made = new List<string>();
            bool moved = false, installed = false;
            var design = package.Design.CreateCopy();
            design.SetValue("title", name, true);
            foreach (var item in Pictures(design)) item.Key.SetValue(item.Value, name + "/asset-" + Path.GetFileName(item.Key.GetValue(item.Value)));
            Directory.CreateDirectory(staging);
            try
            {
                foreach (var file in package.Files)
                {
                    if (file.Key != Thumbnail && !file.Key.StartsWith(Images, StringComparison.Ordinal)) continue;
                    string leaf = file.Key == Thumbnail ? "thumb.png" : "asset-" + Path.GetFileName(file.Key);
                    WriteNew(Path.Combine(staging, leaf), file.Value);
                    made.Add(leaf);
                }
                WriteNew(tempCfg, Utf8.GetBytes(design.ToString()));
                Directory.Move(staging, target);
                moved = true;
                File.Move(tempCfg, cfg);
                installed = true;
            }
            finally
            {
                if (!installed)
                {
                    foreach (string leaf in made) File.Delete(Path.Combine(moved ? target : staging, leaf));
                    Directory.Delete(moved ? target : staging, false);
                    File.Delete(tempCfg);
                }
            }
        }
    }
}
