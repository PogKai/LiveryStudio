using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    public sealed partial class Paint3D
    {
        sealed class LiveryCard
        {
            public string Path, Name, Building, Craft, Picture;
            public DateTime Modified;
            public Texture2D Thumbnail;
            public bool Looked;
        }

        readonly List<LiveryCard> liveries = new List<LiveryCard>();
        bool explorerOpen, allHangars, sortByName, fitFromExplorer;
        string explorerQuery = "", explorerNotice = "";
        Vector2 explorerScroll;
        LiveryCard explorerSelection;
        LiveryCard queuedThumbnail;
        string exportPath, exportError, exportResult;
        bool exportFonts, exportHasFonts;
        byte[] exportZip;

        static string ExportFolder { get { return Path.Combine(LiveryPainter.DirectoryPath, "../Exports"); } }

        void OpenExplorer(bool fit = false)
        {
            menu = null;
            explorerOpen = true;
            fitFromExplorer = fit;
            explorerNotice = "";
            RefreshExplorer();
        }

        void RefreshExplorer(string select = null)
        {
            ClearExplorerPictures();
            liveries.Clear();
            explorerSelection = null;
            explorerScroll = Vector2.zero;
            bool hidden = false;
            foreach (string file in LiveryPainter.Instance.ReadyPresets(hidden))
            {
                var card = new LiveryCard
                {
                    Path = file, Name = Path.GetFileNameWithoutExtension(file), Modified = File.GetLastWriteTime(file),
                    Building = "SPH", Craft = ""
                };
                try
                {
                    var preset = LiveryArchive.ReadSavedDesign(file);
                    card.Building = preset.GetValue("building") == "VAB" ? "VAB" : "SPH";
                    card.Craft = preset.GetValue("craft") ?? "";
                    var library = LiveryPainter.DirectoryPath;
                    var thumbnail = LiveryArchive.LocalPicture(library, card.Name + "/thumb.png", false);
                    card.Picture = File.Exists(thumbnail) ? thumbnail : LegacyPicture(preset);
                }
                catch (Exception e) { Debug.LogWarning("[Studio] listing " + card.Name + ": " + e.Message); }
                liveries.Add(card);
                if (file == select) explorerSelection = card;
            }
            SortExplorer();
        }

        static string LegacyPicture(ConfigNode preset)
        {
            string first = null;
            var candidates = new List<ConfigNode>(preset.GetNodes("LAYER"));
            foreach (var sheet in preset.GetNodes("PAINTSHEET")) candidates.AddRange(sheet.GetNodes("VIEW"));
            foreach (var view in candidates)
            {
                string path = view.GetValue("png");
                if (string.IsNullOrEmpty(path) || view.GetValue("visible") == "False") continue;
                string file = LiveryArchive.LocalPicture(LiveryPainter.DirectoryPath, path, false);
                if (!File.Exists(file)) continue;
                string side = view.GetValue("view");
                if (side == "Left" || side == "Right") return file;
                if (first == null) first = file;
            }
            return first;
        }

        void SortExplorer()
        {
            liveries.Sort((a, b) =>
            {
                int recent = sortByName ? 0 : b.Modified.CompareTo(a.Modified);
                return recent != 0 ? recent : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });
        }

        void ClearExplorerPictures()
        {
            queuedThumbnail = null;
            foreach (var card in liveries)
            {
                if (card.Thumbnail != null) Destroy(card.Thumbnail);
                card.Thumbnail = null;
                card.Looked = false;
            }
        }

        void LoadExplorerThumbnail()
        {
            var card = queuedThumbnail;
            queuedThumbnail = null;
            if (!explorerOpen || card == null || card.Looked) return;
            card.Looked = true;
            try
            {
                if (new FileInfo(card.Picture).Length <= 16_000_000 &&
                    LoadImagePixels(card.Picture, out Color32[] pixels, out int width, out int height))
                    card.Thumbnail = Shrink(pixels, width, height, 384);
            }
            catch (Exception e) { Debug.LogWarning("[Studio] livery thumbnail: " + e.Message); }
        }

        void CloseExplorer()
        {
            explorerOpen = false;
            ClearExplorerPictures();
        }

        bool ExplorerShows(LiveryCard card, string search)
        {
            return (allHangars || card.Building == LiveryPainter.CurrentBuilding) &&
                (card.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 || card.Craft.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        void DrawExplorer()
        {
            float width = Mathf.Min(880, layout.Width - 32), height = Mathf.Min(635, layout.Height - 24);
            var r = ModalFrame(width, height, "Livery explorer");
            float x = r.x + 16, y = r.y + 46;
            Widgets.Label(new Rect(x, y, 55, 28), "Search");
            string query = ui.TextBox("liverySearch", new Rect(x + 56, y, width - 320, 28), explorerQuery, 100);
            if (query != explorerQuery) { explorerQuery = query; explorerScroll = Vector2.zero; }
            if (ui.Button(new Rect(r.xMax - 242, y, 120, 28), "All hangars", "Show liveries from every hangar", on: allHangars)) { allHangars = !allHangars; explorerScroll = Vector2.zero; }
            if (ui.Button(new Rect(r.xMax - 114, y, 98, 28), sortByName ? "Name A–Z" : "Newest first", "Change the sort order"))
            { sortByName = !sortByName; SortExplorer(); explorerScroll = Vector2.zero; }

            string search = explorerQuery.Trim();
            var shown = liveries.FindAll(card => ExplorerShows(card, search));
            var area = new Rect(x, y + 38, width - 32, height - 166);
            const int rowHeight = 174;
            int columns = Mathf.Clamp((int)(area.width / 200), 2, 4);
            float cell = (area.width - 16) / columns;
            explorerScroll = BeginScroll(area, explorerScroll, Mathf.Ceil(shown.Count / (float)columns) * rowHeight);
            for (int i = 0; i < shown.Count; i++)
            {
                var card = shown[i];
                var tile = new Rect(i % columns * cell, i / columns * rowHeight, cell - 7, rowHeight - 7);
                if (tile.yMax < explorerScroll.y || tile.y > explorerScroll.y + area.height)
                {
                    if (card.Thumbnail != null) { Destroy(card.Thumbnail); card.Thumbnail = null; card.Looked = false; }
                    continue;
                }
                if (!card.Looked && card.Picture != null && queuedThumbnail == null) queuedThumbnail = card;
                Widgets.Fill(tile, explorerSelection == card ? Theme.AccentSoft : ui.Over(tile) ? Theme.Hover : Theme.Button);
                var preview = new Rect(tile.x + 5, tile.y + 5, tile.width - 10, 97);
                Widgets.Fill(preview, Theme.View);
                if (card.Thumbnail != null) GUI.DrawTexture(preview, card.Thumbnail, ScaleMode.ScaleToFit, true);
                else if (card.Picture == null || card.Looked) Widgets.Label(preview, "No preview", Theme.Dim, 12, false, TextAnchor.MiddleCenter);
                Widgets.Label(new Rect(tile.x + 6, tile.y + 104, tile.width - 12, 40), card.Name, Theme.Text, 12, true, TextAnchor.MiddleLeft, true);
                Widgets.Dim(new Rect(tile.x + 6, tile.y + 145, tile.width - 12, 17), card.Building + "  " + card.Modified.ToString("d", CultureInfo.CurrentCulture));
                ui.Hint(tile, card.Craft.Length == 0 ? card.Name : card.Name + " • " + card.Craft);
                                if (ui.Clicked(tile))
                {
                    if (explorerSelection == card && Event.current.clickCount > 1) { CloseExplorer(); if (fitFromExplorer) FitLivery(card.Path); else OpenLivery(card.Path); EndScroll(); return; }
                    explorerSelection = card;
                }
            }
            if (shown.Count == 0) Widgets.Dim(new Rect(6, 5, area.width - 22, 35), "No matching liveries.");
            EndScroll();

            var selection = explorerSelection;
            bool chosen = selection != null;
            Widgets.Label(new Rect(x, r.yMax - 75, width - 32, 27), explorerNotice.Length > 0 ? explorerNotice :
                chosen ? selection.Name + (selection.Craft.Length == 0 ? "" : " • " + selection.Craft) : "", Theme.Dim, 12);
            y = r.yMax - 42;
            Widgets.Dim(new Rect(x, y, r.width - 470, 30), "Double-click a livery to open it");
            if (ui.Button(new Rect(r.xMax - 422, y, 148, 30), "Open and fit", "Open it and fit it to this craft", enabled: chosen, colour: fitFromExplorer ? Theme.Accent : (Rgba?)null))
            { CloseExplorer(); FitLivery(selection.Path); }
            if (ui.Button(new Rect(r.xMax - 266, y, 120, 30), "Open", "Open it as it was made", enabled: chosen, colour: fitFromExplorer ? (Rgba?)null : Theme.Accent))
            { CloseExplorer(); OpenLivery(selection.Path); }
            if (ui.Button(new Rect(r.xMax - 138, y, 122, 30), "Close")) CloseExplorer();
        }

        bool archiveOpens;
        // open: the imported livery opens at once; otherwise it is added to the library and shown in the explorer.
        void OpenArchivePicker(bool open)
        {
            archiveOpens = open;
            if (PickFromComputer(open ? "Open a livery ZIP" : "Import a livery ZIP", "Livery ZIP|*.zip", file => InspectArchive(file, open))) return;
            if (!filesForArchive && !filesForFont) { imageDir = browseDir; imagesInLibrary = inLibrary; }
            filesForArchive = true;
            filesForFont = filesForStamp = false;
            filesOpen = true;
            menu = null;
            fontsOpen = false;
            BrowseImageFolder(Directory.Exists(ExportFolder) ? Path.GetFullPath(ExportFolder) : FirstFolder("Downloads", Environment.SpecialFolder.UserProfile), false);
        }

        void InspectArchive(string file, bool open)
        {
            try
            {
                var package = LiveryArchive.Inspect(file);
                filesOpen = false;
                string details = (open ? "Opens" : "Adds") + " editable livery “" + package.Name + "”" + (open ? " and keeps it in your library. " : " to your library. ") +
                    package.Files.Count + " files, " + Megabytes(package.Bytes) + " unpacked.";
                string verb = open ? "Open" : "Import";
                if (package.FontCount == 0)
                    Ask(verb + " livery ZIP", details, new Choice(verb, () => InstallArchive(package, false, open), Theme.Accent), new Choice("Cancel", null));
                else
                    Ask(verb + " livery ZIP", details + " Includes " + package.FontCount + (package.FontCount == 1 ? " font file. Import it" : " font files. Import them") + " only if you have permission.",
                        new Choice(verb + " livery", () => InstallArchive(package, false, open), Theme.Accent),
                        new Choice("Include fonts", () => InstallArchive(package, true, open)), new Choice("Cancel", null));
            }
            catch (Exception e) { fileError = "Could not import ZIP: " + e.Message; }
        }

        void InstallArchive(LiveryArchive.Package package, bool withFonts, bool open)
        {
            try
            {
                var painter = LiveryPainter.Instance;
                string name = painter.FreeName(package.Name);
                LiveryArchive.Install(package, LiveryPainter.DirectoryPath, name);
                int skipped = withFonts ? InstallArchiveFonts(package) : package.FontCount;
                string path = Path.Combine(LiveryPainter.DirectoryPath, name + ".cfg");
                string fonts = skipped > 0 ? " " + skipped + (skipped == 1 ? " bundled font skipped." : " bundled fonts skipped.") : "";
                if (open) { status = "Imported “" + name + "”." + fonts; CloseExplorer(); OpenLivery(path); return; }
                if (!explorerOpen) OpenExplorer();
                explorerQuery = "";
                allHangars = true;
                RefreshExplorer(path);
                explorerNotice = "Imported “" + name + "”." + fonts;
            }
            catch (Exception e) { if (explorerOpen) explorerNotice = "Import failed: " + e.Message; else Warn("Import failed: " + e.Message); }
        }

        int InstallArchiveFonts(LiveryArchive.Package package)
        {
            int skipped = 0, installed = 0;
            var families = new HashSet<string>(FileFonts.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in package.Files)
            {
                if (!entry.Key.StartsWith("fonts/", StringComparison.Ordinal)) continue;
                try
                {
                    var font = TrueTypeFont.Load(entry.Value);
                    if (font == null || families.Contains(FilePrefix + font.Name)) { skipped++; continue; }
                    Directory.CreateDirectory(OwnFontFolder);
                    if (LinkedFolder(OwnFontFolder)) throw new IOException("The Fonts folder is linked.");
                    string ext = Path.GetExtension(entry.Key);
                    string stem = LiveryNames.Free(Path.GetFileNameWithoutExtension(entry.Key),
                        name => File.Exists(Path.Combine(OwnFontFolder, name + ext)));
                    LiveryArchive.WriteNew(Path.Combine(OwnFontFolder, stem + ext), entry.Value);
                    families.Add(FilePrefix + font.Name);
                    installed++;
                }
                catch (Exception e) { skipped++; Debug.LogWarning("[Studio] imported font: " + e.Message); }
            }
            if (installed > 0) ForgetFonts();
            return skipped;
        }

        // The ZIP holds the saved livery, so unsaved work is saved first.
        void ExportCurrentLivery()
        {
            menu = null;
            string Saved() { return Path.Combine(LiveryPainter.DirectoryPath, LiveryPainter.Instance.SafeTitle + ".cfg"); }
            if (!unsaved && File.Exists(Saved())) { OpenExport(Saved()); return; }
            Ask("Save before exporting?", "The ZIP holds the saved livery, so “" + LiveryPainter.Instance.SafeTitle + "” is saved first.",
                new Choice("Save and export", () => WithSameFileCheck(() => BusyJob.Run("Saving the livery", Then(SaveSteps(), () => OpenExport(Saved())), message => status = "Save failed: " + message)), Theme.Accent),
                new Choice("Cancel", null));
        }
        static IEnumerable<WorkStep> Then(IEnumerable<WorkStep> steps, Action after) { foreach (var step in steps) yield return step; after(); }

        void OpenExport(string path)
        {
            exportPath = path;
            exportFonts = false;
            exportResult = null;
            PrepareExport();
        }

        void PrepareExport()
        {
            exportZip = null;
            exportError = null;
            try
            {
                var design = LiveryArchive.ReadSavedDesign(exportPath);
                var fontPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var obj in design.GetNodes("OBJECT"))
                {
                    string name = obj.GetValue("font");
                    if (name == null || !name.StartsWith(FilePrefix, StringComparison.Ordinal)) continue;
                    if (FileFonts.TryGetValue(name, out var font)) fontPaths.Add(font.Path);
                }
                exportHasFonts = fontPaths.Count > 0;
                var package = LiveryArchive.Prepare(exportPath, exportFonts ? fontPaths : (IEnumerable<string>)Array.Empty<string>());
                exportZip = LiveryArchive.WriteZip(package);
            }
            catch (Exception e) { exportError = e.Message; }
        }

        void CloseExport()
        {
            exportZip = null;
            exportPath = exportResult = null;
        }

        static string Megabytes(long size) { return (size / 1_000_000.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB"; }

        void DrawExport()
        {
            var r = ModalFrame(Mathf.Min(620, layout.Width - 24), 242, "Export livery ZIP");
            float x = r.x + 16, y = r.y + 44;
            string name = Path.GetFileNameWithoutExtension(exportPath);
            Widgets.Label(new Rect(x, y, r.width - 32, 27), name, Theme.Text, 14, true);
            string message = exportResult != null ? "Saved " + Path.GetFileName(exportResult) + " in " + Path.GetDirectoryName(exportResult) + "."
                : exportError ?? ("Editable livery ZIP • " + Megabytes(exportZip.Length));
            Widgets.Label(new Rect(x, y + 30, r.width - 32, 45), message, Theme.Text, 13, false, TextAnchor.MiddleLeft, true);
            if (exportResult == null && exportHasFonts)
            {
                bool include = ui.Check(new Rect(x, y + 80, 180, 27), "Include used fonts", exportFonts);
                if (include != exportFonts) { exportFonts = include; PrepareExport(); }
                Widgets.Label(new Rect(x, y + 109, r.width - 32, 29), "Only include fonts you have permission to redistribute.", Theme.Dim, 12);
            }
            if (exportResult == null)
            {
                if (ui.Button(new Rect(x, r.yMax - 43, 124, 30), "Save ZIP...", NativeFileDialog.Available ? "Choose where to save it" : "Saves it in PluginData/Exports", enabled: exportZip != null, colour: Theme.Accent)) SaveArchive();
            }
            else if (ui.Button(new Rect(x, r.yMax - 43, 124, 30), "Open folder"))
            {
                try { OpenLocalFolder(Path.GetDirectoryName(exportResult)); }
                catch (Exception e) { explorerNotice = "Cannot open export folder: " + e.Message; CloseExport(); }
            }
            if (ui.Button(new Rect(r.xMax - 144, r.yMax - 43, 128, 30), exportResult == null ? "Cancel" : "Done")) CloseExport();
        }

        string exportFolderChosen;
        void SaveArchive()
        {
            try
            {
                string start = exportFolderChosen != null && Directory.Exists(exportFolderChosen) ? exportFolderChosen : FirstFolder("Downloads", Environment.SpecialFolder.UserProfile);
                if (NativeFileDialog.Save("Export livery ZIP", "Livery ZIP|*.zip", start, Path.GetFileNameWithoutExtension(exportPath) + ".zip", out string chosen))
                {
                    if (chosen == null) return;
                    if (!chosen.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) chosen += ".zip";
                    File.WriteAllBytes(chosen, exportZip); // the system dialog already asked before replacing a file
                    exportFolderChosen = Path.GetDirectoryName(chosen); exportResult = chosen;
                    return;
                }
                string folder = Path.GetFullPath(ExportFolder);
                Directory.CreateDirectory(folder);
                if (LinkedFolder(folder)) throw new IOException("The Exports folder is linked.");
                string name = LiveryNames.Free(Path.GetFileNameWithoutExtension(exportPath),
                    candidate => File.Exists(Path.Combine(folder, candidate + ".zip")));
                string result = Path.Combine(folder, name + ".zip");
                LiveryArchive.WriteNew(result, exportZip);
                exportResult = result;
            }
            catch (Exception e) { exportError = e.Message; }
        }
    }
}
