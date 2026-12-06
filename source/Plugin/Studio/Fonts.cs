using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    // Fonts from the studio's own Fonts folder, beside the installed ones,
    // and the font picker that previews each in its own typeface.
    public sealed partial class Paint3D
    {
        const string FilePrefix = "file:";
        sealed class FileFont { public TrueTypeFont Font; public string Path; }
        static SortedDictionary<string, FileFont> fileFonts;

        static string OwnFontFolder { get { return Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio/Fonts"); } }

        static SortedDictionary<string, FileFont> FileFonts
        {
            get
            {
                if (fileFonts != null) return fileFonts;
                fileFonts = new SortedDictionary<string, FileFont>(StringComparer.OrdinalIgnoreCase); int skipped = 0;
                try { Directory.CreateDirectory(OwnFontFolder); } catch (Exception e) { Debug.LogWarning("[Studio] fonts folder: " + e.Message); }
                foreach (var folder in new[] { OwnFontFolder })
                {
                    if (!Directory.Exists(folder)) continue;
                    foreach (var file in Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories))
                    {
                        string extension = Path.GetExtension(file).ToLowerInvariant(); if (extension != ".ttf" && extension != ".otf") continue;
                        try
                        {
                            var font = TrueTypeFont.Load(File.ReadAllBytes(file)); if (font == null) { skipped++; continue; }
                            string key = FilePrefix + font.Name;
                            if (!fileFonts.ContainsKey(key)) fileFonts[key] = new FileFont { Font = font, Path = file };
                        }
                        catch (Exception e) { skipped++; Debug.LogWarning("[Studio] font " + file + ": " + e.Message); }
                    }
                }
                Debug.Log("[Studio] " + fileFonts.Count + " font files loaded, " + skipped + " in unsupported formats");
                return fileFonts;
            }
        }
        static string FontLabel(string key) { return key != null && key.StartsWith(FilePrefix) ? key.Substring(FilePrefix.Length) : key; }
        bool HasFont(string name)
        {
            if (name == null || name.StartsWith(FilePrefix)) return name != null && FileFonts.ContainsKey(name);
            foreach (var n in FontNames()) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ---------- importing ----------
        bool filesForFont, imagesInLibrary; string imageDir;

        // The file browser, showing font files. The image picker's folder is put back when it next opens.
        void OpenFontFiles()
        {
            if (PickFromComputer("Choose a font file", "TrueType fonts|*.ttf", file => ImportFont(file))) return;
            if (!filesForFont && !filesForArchive) { imageDir = browseDir; imagesInLibrary = inLibrary; }
            filesForArchive = false;
            filesForFont = true; filesForStamp = false; filesOpen = true; fontsOpen = false; menu = null; inLibrary = false;
            browseDir = FirstFolder("Downloads", Environment.SpecialFolder.UserProfile); fileFolderListed = null; fileScroll = Vector2.zero; fileError = "";
        }

        static bool FontFile(string path) { string e = Path.GetExtension(path).ToLowerInvariant(); return e == ".ttf" || e == ".otf"; }

        void ForgetFonts()
        {
            fileFonts = null; fontNames = null;
            foreach (var t in fontSamples.Values) Destroy(t); fontSamples.Clear();
        }

        // Copies the file into the studio's Fonts folder and uses it for the current text.
        void ImportFont(string file)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length > 30000000) { fileError = "That font file is too large."; return; }
                var font = TrueTypeFont.Load(File.ReadAllBytes(file));
                if (font == null) { fileError = "That font's format isn't supported. Use a TrueType (.ttf) font."; return; }
                Directory.CreateDirectory(OwnFontFolder);
                string target = Path.Combine(OwnFontFolder, info.Name);
                if (!File.Exists(target)) File.Copy(file, target);
                ForgetFonts();
                string key = FilePrefix + font.Name;
                if (!FileFonts.ContainsKey(key)) { fileError = "A different font file with that name is already in the Fonts folder."; return; }
                filesOpen = false;
                var o = Subject();
                if (o != null && o.kind == ObjKind.Text) { gestureOpen = false; Edit(o, () => o.font = key, true); }
                status = "Imported " + font.Name + ". Check its licence before sharing a livery.";
            }
            catch (Exception e) { fileError = "Could not import that font: " + e.Message; Debug.LogWarning("[Studio] font import " + file + ": " + e); }
        }

        // Characters of the text the font has no letter for.
        static string MissingLetters(FileFont font, string text)
        {
            var missing = new System.Text.StringBuilder();
            foreach (var c in text ?? "") if (!char.IsWhiteSpace(c) && !font.Font.Has(c) && missing.ToString().IndexOf(c) < 0) missing.Append(c);
            return missing.ToString();
        }

        // ---------- picker ----------
        static readonly string[] FeaturedSystemFonts = { "Stencil", "Agency FB", "Bahnschrift", "Impact", "OCR A Extended", "Arial", "Arial Black", "Consolas", "Courier New", "Franklin Gothic Medium", "Eras Bold ITC", "Haettenschweiler", "Verdana", "Times New Roman" };
        bool fontsOpen; int fontTab; GUIStyle sampleStyle;
        readonly Dictionary<string, Texture2D> fontSamples = new Dictionary<string, Texture2D>(); readonly Queue<string> sampleQueue = new Queue<string>();

        // One preview per frame.
        void RenderOneSample()
        {
            if (!fontsOpen || sampleQueue.Count == 0) return;
            string key = sampleQueue.Dequeue(); FileFont font; if (fontSamples.ContainsKey(key) || !FileFonts.TryGetValue(key, out font)) return;
            string sample = MissingLetters(font, "054") .Length == 0 ? "AB 054" : "Abc"; int w, h;
            var cover = font.Font.Text(new[] { sample }, 22, 0, 1, 0, 2, false, false, out w, out h);
            var pixels = new Color32[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) pixels[(h - 1 - y) * w + x] = new Color32(228, 229, 232, (byte)(cover[y * w + x] * 255));
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp }; t.SetPixels32(pixels); t.Apply(); fontSamples[key] = t;
        }

        List<string> ShownFonts()
        {
            var shown = new List<string>(); var all = FontNames();
            if (fontTab == 0)
            {
                shown.AddRange(FileFonts.Keys);
                foreach (var wanted in FeaturedSystemFonts) foreach (var n in all) if (string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase)) { shown.Add(n); break; }
            }
            else shown.AddRange(all);
            if (fontFilter.Length > 0) shown.RemoveAll(n => FontLabel(n).IndexOf(fontFilter, StringComparison.OrdinalIgnoreCase) < 0);
            return shown;
        }

        Rect FontPopupRect() { float height = Mathf.Min(520, layout.Height - 120); return new Rect(layout.Side.x - 388, Mathf.Clamp(layout.Properties.y - 220, StudioLayout.TopBar + StudioLayout.OptionsBar + 8, layout.Height - height - 36), 382, height); }
        void DrawFontPopup()
        {
            if (!fontsOpen) return;
            var o = Subject(); if (o == null || o.kind != ObjKind.Text) { fontsOpen = false; return; }
            var r = FontPopupRect(); Widgets.Fill(r, Theme.Header); Widgets.Outline(r, Widgets.C(Theme.Hover));
            int tab = ui.Segments(new Rect(r.x + 8, r.y + 8, r.width - 14, 24), new[] { "Aircraft & stencil", "All fonts" }, fontTab); if (tab != fontTab) { fontTab = tab; fontScroll = Vector2.zero; }
            Widgets.Dim(new Rect(r.x + 8, r.y + 38, 52, 24), "Search"); fontFilter = ui.TextBox("fontSearch", new Rect(r.x + 62, r.y + 38, r.width - 70, 24), fontFilter, 40);
            var shown = ShownFonts(); const float RowHeight = 34;
            var outer = new Rect(r.x + 4, r.y + 68, r.width - 8, r.height - 106);
            fontScroll = BeginScroll(outer, fontScroll, shown.Count * RowHeight);
            for (int i = 0; i < shown.Count; i++)
            {
                var row = new Rect(4, i * RowHeight, outer.width - 22, RowHeight - 2); if (row.yMax < fontScroll.y || row.y > fontScroll.y + outer.height) continue;
                string key = shown[i];
                if (o.font == key) Widgets.Fill(row, Theme.AccentSoft); else if (ui.Over(row)) Widgets.Fill(row, Theme.Hover);
                Widgets.Label(new Rect(10, row.y, 188, row.height), FontLabel(key), Theme.Text, 12);
                var sample = new Rect(202, row.y, row.width - 200, row.height);
                FileFont file;
                if (FileFonts.TryGetValue(key, out file))
                {
                    Texture2D t; if (!fontSamples.TryGetValue(key, out t)) { if (!sampleQueue.Contains(key)) sampleQueue.Enqueue(key); }
                    if (t != null) GUI.DrawTexture(new Rect(sample.x, row.center.y - 14, Mathf.Min(sample.width, t.width * 28f / t.height), 28), t, ScaleMode.ScaleToFit, true);
                    ui.Hint(row, FontLabel(key) + " from your Fonts folder. Check the font's licence before sharing a livery.");
                }
                else
                {
                    if (sampleStyle == null) sampleStyle = new GUIStyle { fontSize = 17, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                    sampleStyle.font = GetFont(key); sampleStyle.normal.textColor = Widgets.C(Theme.Text); GUI.Label(sample, "AB 054", sampleStyle);
                }
                                if (ui.Clicked(row))
                {
                    gestureOpen = false; Edit(o, () => o.font = key, true); fontsOpen = false;
                    if (FileFonts.TryGetValue(key, out file)) { string missing = MissingLetters(file, o.text); status = missing.Length > 0 ? FontLabel(key) + " has no letters for: " + missing : "Font: " + FontLabel(key); }
                }
            }
            if (shown.Count == 0) Widgets.Dim(new Rect(10, 4, outer.width - 24, 24), "No fonts match.");
            EndScroll();
            var foot = new Rect(r.x + 8, r.yMax - 32, r.width - 16, 26);
            if (ui.Button(new Rect(foot.x, foot.y, 120, 24), "Import font...", "Add a .ttf file from your computer")) { OpenFontFiles(); return; }
            Widgets.Dim(new Rect(foot.x + 128, foot.y, foot.width - 224, foot.height), "or drop files in Fonts"); ui.Hint(new Rect(foot.x + 128, foot.y, foot.width - 224, foot.height), OwnFontFolder);
            if (ui.Button(new Rect(foot.xMax - 88, foot.y, 88, 24), "Reload", "Look for new font files")) { ForgetFonts(); status = FileFonts.Count + " font files found."; }
        }
    }
}
