using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LiveryStudio
{
    // Mask rows above the paint layers: the automatic canopy glass, the painted mask and masked surfaces.
    // They only open the Mask tool or remove a mask; paint never goes to them.
    public sealed partial class Paint3D
    {
        readonly List<int>[] autoGlass = new List<int>[4];
        readonly bool[][] autoGlassAt = new bool[4][];
        List<string> autoCanopies = new List<string>();
        int maskSerial, rowsSerial = -1, glassMasked, paintedMasked; float rowsAt;
        const float MaskHeading = 22;

        // What the automatic glass mask covers, taken when the views are built.
        void SetAutoGlass(List<int>[] pixels)
        {
            autoCanopies = cloneOrder.Where(c => c.canopy && StockPart(c.part)).Select(c => c.key).Distinct().ToList();
            for (int v = 0; v < 4; v++)
            {
                var at = new bool[cw[v] * ch[v]]; var list = new List<int>();
                foreach (int i in pixels[v]) if (i >= 0 && i < at.Length && !at[i]) { at[i] = true; list.Add(i); }
                autoGlassAt[v] = at; autoGlass[v] = list;
            }
            maskSerial++;
        }

        void RefreshMaskRows()
        {
            if (rowsSerial == maskSerial || (stroke != null && Time.realtimeSinceStartup - rowsAt < .3f)) return;
            rowsSerial = maskSerial; rowsAt = Time.realtimeSinceStartup; glassMasked = 0; paintedMasked = 0;
            for (int v = 0; v < 4; v++)
            {
                var mask = keepOff[v]; if (mask == null) continue;
                var glass = autoGlassAt[v]; bool sized = glass != null && glass.Length == mask.Length;
                for (int i = 0; i < mask.Length; i++) if (mask[i]) { if (sized && glass[i]) glassMasked++; else paintedMasked++; }
            }
        }

        bool GlassRow { get { var set = LiveryPainter.Instance.ProtectedParts; return glassMasked > 0 || autoCanopies.Exists(set.Contains); } }
        bool SurfacesRow { get { var set = LiveryPainter.Instance.ProtectedParts; return set.Count > autoCanopies.Count(set.Contains); } }

        // Height of the mask section in the layer list, heading included.
        float MaskRowsHeight(float rowHeight)
        {
            RefreshMaskRows();
            int n = (GlassRow ? 1 : 0) + (paintedMasked > 0 ? 1 : 0) + (SurfacesRow ? 1 : 0);
            return n == 0 ? 0 : MaskHeading + n * rowHeight + 6;
        }

        void RemoveGlassMask()
        {
            var set = LiveryPainter.Instance.ProtectedParts;
            ClearFillPreview();
            BeginStroke();
            var before = new HashSet<string>(set, set.Comparer);
            foreach (var key in autoCanopies) set.Remove(key);
            if (!before.SetEquals(set)) { stroke.protection = before; rebuildPending = true; }
            MaskGlassPixels(autoGlass.Select(p => p ?? new List<int>()).ToArray(), false);
            EndStroke();
            chainActive = false;
            objectStatus = "Canopy glass mask removed. Undo or Mask glass brings it back.";
        }

        // Clears the painted mask but leaves the automatic glass mask.
        void ClearPaintedMask()
        {
            ClearFillPreview();
            BeginStroke();
            for (int v = 0; v < 4; v++)
            {
                if (keepOff[v] == null) continue;
                var mask = MaskToChange(v); var glass = autoGlassAt[v]; bool sized = glass != null && glass.Length == mask.Length;
                for (int i = 0; i < mask.Length; i++) if (mask[i] && !(sized && glass[i])) mask[i] = false;
                MarkAll(v);
            }
            EndStroke();
            status = "Mask cleared. Everything under it shows again.";
        }

        void ClearMaskedSurfaces()
        {
            var set = LiveryPainter.Instance.ProtectedParts;
            var before = new HashSet<string>(set, set.Comparer);
            set.RemoveWhere(k => !autoCanopies.Contains(k));
            SurfacesChanged(before, "Masked surfaces take paint again.");
        }

        void OpenMask(bool surfaces)
        {
            FinishDrag(); selected = null; group = null;
            SetTool(Tool.Protect); maskMode = surfaces ? lastSurfaceMask : lastAreaMask;
            status = "Mask tool: masked areas show in red. Pick a paint layer to paint again.";
        }

        float MaskRows(float y, float w, float rowHeight)
        {
            if (MaskRowsHeight(rowHeight) == 0) return y;
            Widgets.Label(new Rect(6, y + 2, w - 8, 18), "Masks", Theme.Dim, 12, true); y += MaskHeading;
            if (GlassRow) y = MaskRow(y, w, rowHeight, "glass", "Canopy glass (auto)", "Stock canopy glass, masked automatically. Click to edit it with the Mask tool",
                "Remove the automatic glass mask (Undo brings it back)", RemoveGlassMask, false);
            if (paintedMasked > 0) y = MaskRow(y, w, rowHeight, "painted", "Mask", "Areas you masked. Click to edit them with the Mask tool", "Clear this mask", ClearPaintedMask, false);
            if (SurfacesRow) y = MaskRow(y, w, rowHeight, "surfaces", "Masked surfaces", "Pieces and meshes you masked. Click to edit them with the Mask tool",
                "Bring back every masked surface", ClearMaskedSurfaces, true);
            Widgets.Fill(new Rect(2, y + 2, w, 1), Theme.Border);
            return y + 6;
        }

        float MaskRow(float y, float w, float rowHeight, string id, string name, string hint, string trashHint, System.Action remove, bool surfaces)
        {
            var row = new Rect(2, y, w, rowHeight - 2);
            if (tool == Tool.Protect && (maskMode >= MaskMode.Piece) == surfaces) Widgets.Fill(row, Theme.AccentSoft); else if (ui.Over(row)) Widgets.Fill(row, Theme.Hover);
            var eye = new Rect(6, y + 5, 22, 22); bool shown = MaskShown;
            ui.DrawIcon(new Rect(eye.x + 2, eye.y + 2, 18, 18), shown ? Icon.Eye : Icon.EyeOff, Widgets.C(shown ? Theme.Text : Theme.Dim));
            ui.Hint(eye, maskAlwaysShown ? "Stop highlighting masks in other tools" : "Highlight masks in red while using other tools");
            if (ui.Clicked(eye)) { maskAlwaysShown = !maskAlwaysShown; return y + rowHeight; }
            ui.DrawIcon(new Rect(38, y + 7, 18, 18), Icon.Mask, Widgets.C(Theme.Text));
            var trash = new Rect(w - 26, y + 5, 22, 22);
            ui.DrawIcon(new Rect(trash.x + 2, trash.y + 2, 18, 18), Icon.Trash, Widgets.C(Theme.Dim)); ui.Hint(trash, trashHint);
            if (ui.Clicked(trash)) { remove(); return y + rowHeight; }
            var label = new Rect(64, y + 4, w - 94, 24);
            Widgets.Label(label, name, Theme.Text); ui.Hint(label, hint);             if (ui.Clicked(row)) OpenMask(surfaces);
            return y + rowHeight;
        }

    }
}
