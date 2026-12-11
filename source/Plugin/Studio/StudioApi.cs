using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    // Entry points for other mods, meant to be called by reflection. See docs/design-notes.md, "Other mods: StudioApi".
    public static class StudioApi
    {
        public const int Version = 1;

        internal sealed class Source { public string Id, Label, Tooltip; public Action Open; }
        internal static readonly List<Source> Sources = new List<Source>();
        const int LabelLimit = 22;

        public static bool StudioOpen { get { return Paint3D.Instance != null && Paint3D.Instance.Visible; } }

        // Adds a button beside "Choose image..." in the Image and Stamp bars. The same id again replaces the earlier one in place.
        public static void AddImageSource(string id, string label, string tooltip, Action open)
        {
            if (string.IsNullOrEmpty(id) || open == null) return;
            label = (label ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); if (label.Length == 0) return;
            if (label.Length > LabelLimit) label = label.Substring(0, LabelLimit);
            tooltip = (tooltip ?? "").Trim(); if (tooltip.Length == 0) tooltip = "Pictures from " + label;
            var source = new Source { Id = id, Label = label, Tooltip = tooltip, Open = open };
            int at = Sources.FindIndex(s => s.Id == id);
            if (at < 0) Sources.Add(source); else Sources[at] = source;
        }

        // Takes the button away again. An unknown id does nothing.
        public static void RemoveImageSource(string id) { Sources.RemoveAll(s => s.Id == id); }

        // Readies a PNG or JPG as the picture the next click places. Main thread, studio open. False with a plain reason otherwise.
        public static bool OfferImage(byte[] picture, string name, out string error)
        {
            if (!StudioOpen) { error = "Livery Studio isn't open."; return false; }
            try { return Paint3D.Instance.OfferImage(picture, name, out error); }
            catch (Exception e) { error = "The picture couldn't be used: " + e.Message; return false; }
        }
    }

    public sealed partial class Paint3D
    {
        internal bool OfferImage(byte[] data, string name, out string error)
        {
            if (dialog != null || explorerOpen || BusyJob.Active) { error = "Livery Studio is busy. Close its open window and try again."; return false; }
            if (data == null || data.Length == 0) { error = "The picture is empty."; return false; }
            Color32[] pixels; int w, h; if (!ReadPicture(data, null, out pixels, out w, out h, out error)) return false;
            name = PictureName(name); filesOpen = false; fileError = "";
            if (tool == Tool.Stamp)
            {
                stamp = pixels; stampW = w; stampH = h; stampPath = name; stampUsesPaint = ObjectComposite.IsWhiteArt(pixels);
                status = "Stamp loaded: " + name + " " + w + "x" + h; return true;
            }
            if (tool != Tool.Image) SetTool(Tool.Image);
            var o = selected != null && selected.kind == ObjKind.Image ? selected : templates[(int)ObjKind.Image];
            gestureOpen = false; Edit(o, () => SetPicture(o, pixels, w, h, name));
            if (IsTemplate(o)) { creating = ObjKind.Image; status = "Click the aircraft to place " + name + "."; }
            return true;
        }

        // A label that is safe wherever a file name is shown.
        static string PictureName(string name)
        {
            var kept = new System.Text.StringBuilder();
            foreach (char c in name ?? "") if (kept.Length < 60 && !char.IsControl(c) && Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0) kept.Append(c);
            string clean = kept.ToString().Trim();
            return clean.Length == 0 ? "Picture" : clean;
        }

        const string SourcesMenu = "Sources";

        void OpenSource(StudioApi.Source source)
        {
            try { source.Open(); }
            catch (Exception e) { status = source.Label + " could not be opened. That button belongs to another mod."; Debug.LogWarning("[Studio] image source " + source.Id + ": " + e); }
        }

        static float SourceWidth(StudioApi.Source source) { return Mathf.Clamp(source.Label.Length * 8 + 28, 80, 204); }

        // Sources drawn as buttons this frame; the rest are in the "More images..." menu.
        int sourcesInline;

        // One button per source while they fit before the controls that follow (keep wide); the rest go in one menu.
        float SourceButtons(float x, float y, float keep)
        {
            var sources = StudioApi.Sources; if (sources.Count == 0) return x;
            float room = layout.Width - keep - x, all = 0;
            foreach (var source in sources) all += SourceWidth(source) + 16;
            int inline = sources.Count;
            if (sources.Count > 1 && all > room)
            {
                float used = 146; inline = 0;
                while (inline < sources.Count - 1 && used + SourceWidth(sources[inline]) + 16 <= room) used += SourceWidth(sources[inline++]) + 16;
            }
            sourcesInline = inline;
            for (int i = 0; i < inline; i++)
            {
                float w = SourceWidth(sources[i]);
                if (ui.Button(new Rect(x, y, w, 28), sources[i].Label, sources[i].Tooltip)) OpenSource(sources[i]);
                x += w + 16;
            }
            if (inline == sources.Count) return x;
            if (ui.Button(new Rect(x, y, 130, 28), "More images...", "Pictures from other mods", menu == SourcesMenu)) OpenMenu(SourcesMenu, x, y + 30);
            return x + 146;
        }
    }
}
