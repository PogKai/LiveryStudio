using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    // The studio's own file browser: places down the side, the whole library shown by category, recent pictures,
    // search and three thumbnail sizes. Fonts and livery ZIPs use it as a plain file list.
    public sealed partial class Paint3D
    {
        bool filesForStamp, filesForArchive, inLibrary, showRecent;
        Vector2 fileScroll;
        string fileFolderListed, libraryQuery = "", fileError = "", hoveredFile;
        readonly List<string> folderList = new List<string>(), fileList = new List<string>();
        readonly Dictionary<string, Texture2D> fileThumbs = new Dictionary<string, Texture2D>(); readonly Queue<string> thumbQueue = new Queue<string>();
        readonly List<string> recentImages = new List<string>();
        const int RecentLimit = 24, ThumbPixels = 128;
        int thumbSize = 1;
        static readonly int[] TilesPerRow = { 8, 6, 4 };
        List<string> libraryAll, libraryCategories;

        sealed class BrowseItem { public string Path, Label, Note; public bool Heading, Folder; public Rect Rect; }
        readonly List<BrowseItem> browseItems = new List<BrowseItem>();
        string browseKey; float browseHeight;

        bool PicturesWanted { get { return !filesForFont && !filesForArchive; } }

        void OpenFiles(bool forStamp)
        {
            if (filesForFont || filesForArchive) { filesForFont = filesForArchive = false; browseDir = imageDir; inLibrary = imagesInLibrary; }
            filesForStamp = forStamp; filesOpen = true; menu = null; fontsOpen = false; fileFolderListed = null; showRecent = false;
            libraryQuery = ""; libraryAll = null; browseKey = null;
            fileScroll = Vector2.zero;
            // first time: the picture library; afterwards wherever the user last browsed
            if (string.IsNullOrEmpty(browseDir) || !Directory.Exists(browseDir))
            {
                inLibrary = inLibrary || HasLibrary;
                browseDir = inLibrary || (forStamp && Directory.Exists(StampDir)) ? StampDir : FirstFolder("Pictures", Environment.SpecialFolder.MyPictures);
            }
        }
        // On Windows, files from the computer come from the system dialog; the studio's own browser keeps the stamp library.
        string computerFolder;
        const string PictureFilter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.gif";
        bool PickFromComputer(string title, string filter, Action<string> choose)
        {
            string file; if (!NativeFileDialog.Open(title, filter, computerFolder, out file)) return false;
            if (file == null) return true;
            try { computerFolder = Path.GetDirectoryName(file); } catch (ArgumentException) { }
            fileError = ""; filesForFont = filesForArchive = false;
            choose(file);
            filesOpen = false; if (fileError.Length > 0) status = fileError;
            return true;
        }
        void ChooseImage(bool forStamp)
        {
            if (!PickFromComputer("Choose an image", PictureFilter, file => { filesForStamp = forStamp; ChooseFile(file); })) OpenFiles(forStamp);
        }
        void OpenLibrary(bool forStamp)
        {
            OpenFiles(forStamp);
            if (Directory.Exists(StampDir)) BrowseImageFolder(StampDir, true);
        }

        void ListFolder()
        {
            fileFolderListed = browseDir; browseKey = null;
            folderList.Clear(); fileList.Clear(); fileError = "";
            try
            {
                if (!Directory.Exists(browseDir)) { fileError = inLibrary ? "The Stamps library folder is missing." : "Folder not found."; return; }
                foreach (var dir in Directory.EnumerateDirectories(browseDir))
                    if (VisibleImageFolder(dir) && (!inLibrary || !LinkedFolder(dir))) folderList.Add(dir);
                foreach (var file in Directory.EnumerateFiles(browseDir))
                    if (filesForArchive ? string.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase) : filesForFont ? FontFile(file) : PickerImage(file, !inLibrary)) fileList.Add(file);
            }
            catch (Exception e) { fileError = "Cannot read this folder: " + e.Message; }
            folderList.Sort(StringComparer.OrdinalIgnoreCase);
            fileList.Sort(StringComparer.OrdinalIgnoreCase);
        }

        static bool VisibleImageFolder(string path)
        {
            string name = Path.GetFileName(path);
            return !name.StartsWith(".", StringComparison.Ordinal) && !name.StartsWith("$", StringComparison.Ordinal);
        }

        static bool LinkedFolder(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        static bool PickerImage(string path, bool includeUnsupported)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            return Array.IndexOf(ImageFile.Extensions, extension) >= 0 ||
                (includeUnsupported && Array.IndexOf(ImageFile.Refused, extension) >= 0);
        }

        // Every picture in the library and its top-level categories, read once each time the browser opens.
        void IndexLibrary()
        {
            if (libraryAll != null) return;
            libraryAll = new List<string>(); libraryCategories = new List<string>();
            if (!Directory.Exists(StampDir)) return;
            var pending = new Stack<string>(); pending.Push(StampDir);
            while (pending.Count > 0)
            {
                string folder = pending.Pop();
                try
                {
                    foreach (var file in Directory.EnumerateFiles(folder)) if (PickerImage(file, false)) libraryAll.Add(file);
                    foreach (var child in Directory.EnumerateDirectories(folder))
                    {
                        if (!VisibleImageFolder(child) || LinkedFolder(child)) continue;
                        pending.Push(child);
                        if (folder == StampDir) libraryCategories.Add(child);
                    }
                }
                catch (Exception e) { fileError = "Some Library folders could not be read: " + e.Message; }
            }
            libraryAll.Sort(StringComparer.OrdinalIgnoreCase);
            libraryCategories.Sort(StringComparer.OrdinalIgnoreCase);
        }

        static string Inside(string folder) { return folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar; }
        List<string> LibraryUnder(string folder)
        {
            string prefix = Inside(folder);
            return libraryAll.FindAll(file => file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        void BrowseImageFolder(string folder, bool library)
        {
            browseDir = folder;
            inLibrary = library;
            showRecent = false;
            fileFolderListed = null; browseKey = null;
            libraryQuery = "";
            fileScroll = Vector2.zero;
        }

        void ShowRecent() { showRecent = true; libraryQuery = ""; fileScroll = Vector2.zero; browseKey = null; }

        void AddRecent(string file)
        {
            recentImages.RemoveAll(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase));
            recentImages.Insert(0, file);
            if (recentImages.Count > RecentLimit) recentImages.RemoveRange(RecentLimit, recentImages.Count - RecentLimit);
            SavePrefs();
        }

        void OpenImageFolder()
        {
            try
            {
                string folder = Path.GetFullPath(browseDir);
                if (!Directory.Exists(folder)) { fileError = "Folder not found."; return; }
                OpenLocalFolder(folder);
                fileError = "";
            }
            catch (Exception e) { fileError = "Cannot open this folder: " + e.Message; }
        }
        static void OpenLocalFolder(string folder)
        {
            string path = Path.GetFullPath(folder);
            if (Application.platform != RuntimePlatform.WindowsPlayer) Application.OpenURL(new Uri(path).AbsoluteUri);
            else using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true })) { }
        }

        // Thumbnails for the tiles on screen, a few milliseconds' worth each frame so large folders don't stall the studio.
        void LoadOneThumb()
        {
            if (!filesOpen) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (thumbQueue.Count > 0 && watch.ElapsedMilliseconds < 6)
            {
                string file = thumbQueue.Dequeue(); if (fileThumbs.ContainsKey(file)) continue;
                Color32[] pixels; int w, h; Texture2D made = null;
                try { if (Array.IndexOf(ImageFile.Refused, Path.GetExtension(file).ToLowerInvariant()) < 0 && new FileInfo(file).Length < 20000000 && LoadImagePixels(file, out pixels, out w, out h)) made = Shrink(pixels, w, h, ThumbPixels); }
                catch (Exception e) { Debug.LogWarning("[Studio] thumbnail: " + e.Message); }
                fileThumbs[file] = made;
            }
        }

        // ---------- layout of what the browser shows ----------
        void BuildBrowseItems(float width, string query)
        {
            string key = showRecent + "|" + inLibrary + "|" + browseDir + "|" + query + "|" + thumbSize + "|" + width + "|" + recentImages.Count + "|" + fileList.Count + "|" + folderList.Count;
            if (key == browseKey) return;
            browseKey = key; browseItems.Clear();
            bool rows = !PicturesWanted;
            int perRow = rows ? 1 : TilesPerRow[thumbSize];
            float cell = (width - 16) / perRow, tall = rows ? 28 : cell + 4, y = 0;

            void Heading(string label, string note, string open)
            {
                if (y > 0) y += 8;
                browseItems.Add(new BrowseItem { Heading = true, Label = label, Note = note, Path = open, Rect = new Rect(0, y, width - 22, 28) });
                y += 32;
            }
            void Grid(List<string> files)
            {
                for (int i = 0; i < files.Count; i++)
                    browseItems.Add(new BrowseItem { Path = files[i], Label = Path.GetFileName(files[i]), Rect = new Rect(i % perRow * cell, y + i / perRow * tall, cell - 6, tall - 4) });
                y += Mathf.Ceil(files.Count / (float)perRow) * tall;
            }

            if (showRecent)
            {
                var recent = recentImages.FindAll(File.Exists);
                Heading("Recently used", recent.Count + (recent.Count == 1 ? " picture" : " pictures"), null);
                Grid(recent);
            }
            else if (inLibrary)
            {
                IndexLibrary();
                if (query.Length > 0)
                {
                    string prefix = Inside(StampDir);
                    var found = libraryAll.FindAll(file =>
                    {
                        string relative = file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? file.Substring(prefix.Length) : Path.GetFileName(file);
                        return Path.ChangeExtension(relative, null).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    });
                    Heading("Search the whole library", found.Count + (found.Count == 1 ? " match" : " matches"), null);
                    Grid(found);
                }
                else
                {
                    // The folder's own pictures, then each folder inside it with all of its pictures, so nothing needs opening to be seen.
                    Grid(fileList);
                    foreach (var folder in folderList)
                    {
                        var inside = LibraryUnder(folder);
                        if (inside.Count == 0) continue;
                        Heading(Path.GetFileName(folder), inside.Count + (inside.Count == 1 ? " picture" : " pictures"), folder);
                        Grid(inside);
                    }
                }
            }
            else
            {
                var folders = query.Length == 0 ? folderList : folderList.FindAll(f => Path.GetFileName(f).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
                const int FolderColumns = 4; float folderWidth = (width - 16) / FolderColumns;
                for (int i = 0; i < folders.Count; i++)
                    browseItems.Add(new BrowseItem { Folder = true, Path = folders[i], Label = Path.GetFileName(folders[i]), Rect = new Rect(i % FolderColumns * folderWidth, y + i / FolderColumns * 30, folderWidth - 6, 26) });
                y += Mathf.Ceil(folders.Count / (float)FolderColumns) * 30;
                if (folders.Count > 0) y += 6;
                Grid(query.Length == 0 ? fileList : fileList.FindAll(f => Path.GetFileName(f).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            browseHeight = y + 8;
        }

        // ---------- drawing ----------
        void DrawFileDialog()
        {
            if (fileFolderListed != browseDir) ListFolder();
            float width = Mathf.Min(1000, layout.Width - 32), height = Mathf.Min(700, layout.Height - 24);
            var r = ModalFrame(width, height, filesForArchive ? "Choose a livery ZIP" : filesForFont ? "Choose a font file" : filesForStamp ? "Choose a stamp picture" : "Choose an image");
            const float Side = 190;
            if (DrawPlaces(new Rect(r.x + 12, r.y + 46, Side, r.height - 104))) return;

            float x = r.x + Side + 24, y = r.y + 46, main = r.xMax - 12 - x;
            if (DrawWhere(x, y, main)) return;
            y += 36;

            string query = libraryQuery.Trim();
            var outer = new Rect(x, y, main, r.yMax - y - 58);
            BuildBrowseItems(outer.width, query);
            hoveredFile = null;
            if (Event.current.type == EventType.Repaint) thumbQueue.Clear(); // on-screen tiles go first
            fileScroll = BeginScroll(outer, fileScroll, browseHeight);
            foreach (var item in browseItems)
            {
                var tile = item.Rect;
                if (tile.yMax < fileScroll.y || tile.y > fileScroll.y + outer.height) continue;
                if (DrawBrowseItem(item, tile)) { EndScroll(); return; }
            }
            if (browseItems.Count == 0)
                Widgets.Dim(new Rect(4, 4, outer.width - 24, 24), filesForArchive ? "No livery ZIP files here." : query.Length > 0 ? "Nothing matches “" + query + "”." : filesForFont ? "No folders or font files here." : "No folders or pictures here.");
            EndScroll();

            bool browse = NativeFileDialog.Available && PicturesWanted;
            string note = fileError.Length > 0 ? fileError : hoveredFile ?? "";
            Widgets.Label(new Rect(r.x + 16, r.yMax - 46, r.width - (browse ? 520 : 330), 38), note, fileError.Length > 0 ? Theme.Text : Theme.Dim, 12, false, TextAnchor.MiddleLeft, true);
            if (ui.Button(new Rect(r.xMax - 142, r.yMax - 42, 126, 30), "Cancel")) filesOpen = false;
            if (ui.Button(new Rect(r.xMax - 300, r.yMax - 42, 150, 30), "Open folder", "Show this folder in your file explorer", enabled: !showRecent && Directory.Exists(browseDir))) OpenImageFolder();
            if (browse && ui.Button(new Rect(r.xMax - 494, r.yMax - 42, 186, 30), "Browse computer...", "Pick a picture anywhere with your system's file explorer"))
                PickFromComputer("Choose an image", PictureFilter, file => ChooseFile(file));
        }

        // The side list. True when a click changed the place.
        bool DrawPlaces(Rect area)
        {
            Widgets.Fill(area, Theme.Bar);
            float y = area.y + 6;
            bool Entry(string label, string tip, bool on, bool enabled, int indent = 0)
            {
                var row = new Rect(area.x + 4, y, area.width - 8, 26); y += 28;
                if (on) Widgets.Fill(row, Theme.AccentSoft); else if (enabled && ui.Over(row)) Widgets.Fill(row, Theme.Hover);
                Widgets.Label(new Rect(row.x + 8 + indent, row.y, row.width - 12 - indent, row.height), label, enabled ? Theme.Text : Theme.Dim, 13, on);
                ui.Hint(row, tip);                 return ui.Clicked(row, enabled) && !on;
            }
            void Caption(string text) { y += 4; Widgets.Label(new Rect(area.x + 12, y, area.width - 16, 20), text, Theme.Dim, 11, true); y += 22; }

            if (PicturesWanted)
            {
                if (Entry("Recent", "Pictures you used lately", showRecent, recentImages.Count > 0)) { ShowRecent(); return true; }
                if (HasLibrary)
                {
                    IndexLibrary();
                    Caption("LIBRARY");
                    bool atRoot = inLibrary && !showRecent && string.Equals(Path.GetFullPath(browseDir), Path.GetFullPath(StampDir), StringComparison.OrdinalIgnoreCase);
                    if (Entry("All pictures", "Every library picture, by category", atRoot, true)) { BrowseImageFolder(StampDir, true); return true; }
                    foreach (var category in libraryCategories)
                    {
                        bool on = inLibrary && !showRecent && Inside(Path.GetFullPath(browseDir)).StartsWith(Inside(Path.GetFullPath(category)), StringComparison.OrdinalIgnoreCase);
                        if (Entry(Path.GetFileName(category), null, on, true, 10)) { BrowseImageFolder(category, true); return true; }
                    }
                }
            }
            Caption("COMPUTER");
            var places = new List<KeyValuePair<string, string>>();
            if (filesForArchive && Directory.Exists(ExportFolder)) places.Add(new KeyValuePair<string, string>("Exports", Path.GetFullPath(ExportFolder)));
            places.Add(new KeyValuePair<string, string>("Downloads", FirstFolder("Downloads", Environment.SpecialFolder.UserProfile)));
            places.Add(new KeyValuePair<string, string>("Desktop", FirstFolder("Desktop", Environment.SpecialFolder.DesktopDirectory)));
            places.Add(new KeyValuePair<string, string>("Pictures", FirstFolder("Pictures", Environment.SpecialFolder.MyPictures)));
            places.Add(new KeyValuePair<string, string>("Documents", FirstFolder("Documents", Environment.SpecialFolder.MyDocuments)));
            foreach (var place in places)
            {
                bool on = !inLibrary && !showRecent && string.Equals(browseDir.TrimEnd('/', '\\'), place.Value.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase);
                if (Entry(place.Key, place.Value, on, true)) { BrowseImageFolder(place.Value, false); return true; }
            }
            return false;
        }

        // Where the browser is, as a clickable path, with search and tile size. True when a click changed the place.
        bool DrawWhere(float x, float y, float width)
        {
            float searchWidth = Mathf.Min(260, width * .34f), sizeWidth = PicturesWanted ? 96 : 0;
            float pathWidth = width - searchWidth - sizeWidth - 16;
            if (showRecent) Widgets.Label(new Rect(x, y, pathWidth, 28), "Recently used", Theme.Text, 14, true);
            else if (inLibrary)
            {
                // Library › Category › Folder: each step goes back to that folder
                string root = Path.GetFullPath(StampDir), here = Path.GetFullPath(browseDir);
                var steps = new List<string> { root };
                if (here.StartsWith(Inside(root), StringComparison.OrdinalIgnoreCase))
                {
                    string walked = root;
                    foreach (var part in here.Substring(Inside(root).Length).Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
                        steps.Add(walked = Path.Combine(walked, part));
                }
                float at = x;
                for (int i = 0; i < steps.Count && at < x + pathWidth - 20; i++)
                {
                    string label = i == 0 ? "Library" : Path.GetFileName(steps[i]);
                    bool last = i == steps.Count - 1;
                    float w = Widgets.TextWidth(label, 14, last) + 16;
                    var step = new Rect(at, y, Mathf.Min(w, x + pathWidth - at), 28);
                    if (!last && ui.Over(step)) Widgets.Fill(step, Theme.Hover);
                    Widgets.Label(step, label, last ? Theme.Text : Theme.Dim, 14, last, TextAnchor.MiddleCenter);
                    if (!last && ui.Clicked(step)) { BrowseImageFolder(steps[i], true); return true; }
                    at += w;
                    if (!last) { Widgets.Label(new Rect(at, y, 16, 28), "›", Theme.Dim, 14, false, TextAnchor.MiddleCenter); at += 16; }
                }
            }
            else
            {
                var parent = Directory.Exists(browseDir) ? Directory.GetParent(browseDir) : null;
                if (ui.Button(new Rect(x, y, 46, 28), "Up", "The folder above this one", enabled: parent != null)) { BrowseImageFolder(parent.FullName, false); return true; }
                string folder = ui.TextBox("folder", new Rect(x + 52, y, pathWidth - 52, 28), browseDir, 400);
                if (folder != browseDir) { browseDir = folder; fileScroll = Vector2.zero; }
            }
            float sx = x + width - searchWidth - sizeWidth - (sizeWidth > 0 ? 8 : 0);
            libraryQuery = ui.TextBox("librarySearch", new Rect(sx, y, searchWidth, 28), libraryQuery, 100);
            if (libraryQuery.Length == 0) Widgets.Label(new Rect(sx + 8, y, searchWidth - 16, 28), inLibrary && !showRecent ? "Search the library" : "Search this folder", Theme.Dim, 12);
            if (sizeWidth > 0)
            {
                int chosen = ui.Segments(new Rect(x + width - sizeWidth, y, sizeWidth, 28), new[] { "S", "M", "L" }, thumbSize, new[] { "Small thumbnails", "Medium thumbnails", "Large thumbnails" });
                if (chosen != thumbSize) { thumbSize = chosen; fileScroll = Vector2.zero; }
            }
            return false;
        }

        // One heading, folder or file. True when a click opened something.
        bool DrawBrowseItem(BrowseItem item, Rect tile)
        {
            if (item.Heading)
            {
                bool opens = item.Path != null;
                if (opens && ui.Over(tile)) Widgets.Fill(tile, Theme.Hover);
                float w = Widgets.TextWidth(item.Label, 14, true);
                Widgets.Label(new Rect(tile.x + 6, tile.y, w + 4, tile.height), item.Label, Theme.Text, 14, true);
                Widgets.Label(new Rect(tile.x + w + 18, tile.y, tile.width - w - 24, tile.height), item.Note + (opens ? "   Open ›" : ""), Theme.Dim, 12);
                Widgets.Fill(new Rect(tile.x, tile.yMax, tile.width, 1), Theme.Border);
                if (opens) { if (ui.Clicked(tile)) { BrowseImageFolder(item.Path, inLibrary); return true; } }
                return false;
            }
            if (item.Folder)
            {
                if (ui.Button(tile, "▸ " + item.Label, item.Path)) { BrowseImageFolder(item.Path, inLibrary); return true; }
                return false;
            }
            string file = item.Path;
            bool over = ui.Over(tile);
            Widgets.Fill(tile, over ? Theme.Hover : Theme.Button);
            if (PicturesWanted)
            {
                Texture2D thumb; if (!fileThumbs.TryGetValue(file, out thumb) && Event.current.type == EventType.Repaint) thumbQueue.Enqueue(file);
                var preview = new Rect(tile.x + 6, tile.y + 6, tile.width - 12, tile.height - (thumbSize == 0 ? 12 : 30));
                Widgets.Fill(preview, StampPreviewBackground);
                if (thumb != null) GUI.DrawTexture(preview, thumb, ScaleMode.ScaleToFit, true);
                if (thumbSize > 0) Widgets.Label(new Rect(tile.x + 4, tile.yMax - 22, tile.width - 8, 20), Path.GetFileNameWithoutExtension(file), Theme.Text, 11, false, TextAnchor.MiddleCenter);
            }
            else Widgets.Label(new Rect(tile.x + 8, tile.y + 2, tile.width - 16, tile.height - 4), item.Label, Theme.Text, 13);
            if (over)
            {
                string category = inLibrary || showRecent ? Path.GetFileName(Path.GetDirectoryName(file)) + " / " : "";
                hoveredFile = category + Path.GetFileName(file);
            }
                        if (ui.Clicked(tile)) { ChooseFile(file); return true; }
            return false;
        }
        static readonly Color StampPreviewBackground = new Color32(133, 139, 149, 255);

        void ChooseFile(string file)
        {
            fileError = "";
            if (filesForArchive) { InspectArchive(file, archiveOpens); return; }
            if (filesForFont) { ImportFont(file); return; }
            if (filesForStamp)
            {
                LoadStamp(file); filesOpen = stamp == null; if (stamp != null) AddRecent(file); return;
            }
            var o = selected != null && selected.kind == ObjKind.Image ? selected : templates[(int)ObjKind.Image];
            bool done = false; gestureOpen = false;
            Edit(o, () => done = LoadImageInto(o, file));
            if (done) { AddRecent(file); filesOpen = false; if (IsTemplate(o)) { creating = ObjKind.Image; status = "Click the aircraft to place " + Path.GetFileName(file) + "."; } }
        }
    }
}
