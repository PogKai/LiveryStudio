using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Paint layers. The painting code always works on px/mi, which are the active layer's canvases;
    // the other layers keep theirs here (null where a side has no paint, so empty sides cost no memory).
    public sealed partial class Paint3D
    {
        public const int MaxSheets = 8;
        sealed class Sheet
        {
            public int id; public string name; public bool visible = true, linked;
            public readonly Color32[][] px = new Color32[4][]; public readonly byte[][] mi = new byte[4][]; // unused while this layer is active
        }
        sealed class SheetState { public Sheet Sheet; public string Name; public bool Visible, Linked; }
        sealed class SheetList { public List<SheetState> Sheets; public Sheet Active; }

        readonly List<Sheet> sheets = new List<Sheet>(); Sheet active; int nextSheetId = 1;

        Sheet NewSheet(string name) { return new Sheet { id = nextSheetId++, name = name }; }
        void StartSheets() { sheets.Clear(); active = NewSheet("Paint 1"); sheets.Add(active); }

        Color32[] PixelsOf(Sheet s, int v) { return s == active ? px[v] : s.px[v]; }
        byte[] MaterialsOf(Sheet s, int v) { return s == active ? mi[v] : s.mi[v]; }
        void SetPixels(Sheet s, int v, Color32[] pixels, byte[] materials)
        {
            if (s == active) { px[v] = pixels ?? new Color32[cw[v] * ch[v]]; mi[v] = materials ?? new byte[cw[v] * ch[v]]; }
            else { s.px[v] = pixels; s.mi[v] = materials; }
        }
        static bool Blank(Color32[] pixels) { if (pixels == null) return true; for (int i = 0; i < pixels.Length; i++) if (pixels[i].a != 0) return false; return true; }

        void Activate(Sheet next)
        {
            if (next == active || next == null) return;
            for (int v = 0; v < 4; v++)
            {
                if (Blank(px[v])) { active.px[v] = null; active.mi[v] = null; } else { active.px[v] = px[v]; active.mi[v] = mi[v]; }
                px[v] = next.px[v] ?? new Color32[cw[v] * ch[v]]; mi[v] = next.mi[v] ?? new byte[cw[v] * ch[v]]; next.px[v] = null; next.mi[v] = null;
            }
            active = next;
        }

        // Lays one layer over a buffer. Preview, apply and merge all use this, so they agree exactly.
        void LayOver(Color32[] into, byte[] intoMaterials, Color32[] top, byte[] topMaterials, int width, int x0, int y0, int x1, int y1)
        {
            if (top == null) return;
            Action<int> row = y =>
            {
                for (int i = y * width + x0, end = y * width + x1; i <= end; i++)
                {
                    var c = top[i]; if (c.a == 0) continue;
                    if (c.a == 255 || into[i].a == 0) { into[i] = c; intoMaterials[i] = topMaterials[i]; continue; }
                    Blend(ref into[i], c, c.a / 255f); if (c.a > 90) intoMaterials[i] = topMaterials[i];
                }
            };
            if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 200000) System.Threading.Tasks.Parallel.For(y0, y1 + 1, row); // rows never share a pixel
            else for (int y = y0; y <= y1; y++) row(y);
        }
        // All visible paint layers of a side, flattened.
        void Flatten(int v, out Color32[] pixels, out byte[] materials)
        {
            pixels = new Color32[cw[v] * ch[v]]; materials = new byte[pixels.Length];
            foreach (var s in sheets) if (s.visible) LayOver(pixels, materials, PixelsOf(s, v), MaterialsOf(s, v), cw[v], 0, 0, cw[v] - 1, ch[v] - 1);
        }

        // ---------- layer commands, each one undo step ----------
        SheetList ListNow()
        {
            var list = new SheetList { Active = active, Sheets = new List<SheetState>() };
            foreach (var s in sheets) list.Sheets.Add(new SheetState { Sheet = s, Name = s.name, Visible = s.visible, Linked = s.linked });
            return list;
        }
        void RestoreList(SheetList list)
        {
            Activate(list.Active); // moves canvases between the buffers before the list changes
            sheets.Clear(); foreach (var state in list.Sheets) { state.Sheet.name = state.Name; state.Sheet.visible = state.Visible; state.Sheet.linked = state.Linked; sheets.Add(state.Sheet); }
        }
        // Runs a change to the layer list as one undo step; pixel snapshots taken inside join the same step.
        void SheetCommand(Action change)
        {
            FinishDrag(); EndSheetTransform(true);
            BeginStroke(); stroke.sheetList = ListNow(); change(); EndStroke();
            for (int v = 0; v < 4; v++) MarkAll(v);
        }
        void SelectSheet(Sheet s)
        {
            FinishDrag(); if (s != xfAnchor) EndSheetTransform(true);
            Activate(s); selected = null; group = null;
            if (tool == Tool.Select || tool == Tool.Image || tool == Tool.Text || tool == Tool.Shape || tool == Tool.FreeShape || tool == Tool.Protect) SetTool(Tool.Brush);
            status = "Painting on " + s.name + ".";
        }
        void AddSheet()
        {
            if (sheets.Count >= MaxSheets) { status = "A livery can have " + MaxSheets + " paint layers."; return; }
            SheetCommand(() => { var made = NewSheet(FreeName("Paint ")); sheets.Insert(sheets.IndexOf(active) + 1, made); Activate(made); });
            selected = null; group = null; status = "New paint layer. Paint, fills and erasing now go to " + active.name + ".";
        }
        string FreeName(string stem)
        {
            for (int n = 1; ; n++) { string name = stem + n; if (!sheets.Exists(s => s.name == name)) return name; }
        }
        void CopySheet(Sheet source)
        {
            if (sheets.Count >= MaxSheets) { status = "A livery can have " + MaxSheets + " paint layers."; return; }
            SheetCommand(() =>
            {
                var made = NewSheet(source.name + " copy"); made.visible = source.visible;
                for (int v = 0; v < 4; v++) { var pixels = PixelsOf(source, v); if (!Blank(pixels)) { made.px[v] = (Color32[])pixels.Clone(); made.mi[v] = (byte[])MaterialsOf(source, v).Clone(); } }
                sheets.Insert(sheets.IndexOf(source) + 1, made); Activate(made);
            });
        }
        void DeleteSheet(Sheet s)
        {
            if (sheets.Count <= 1) { status = "A livery needs at least one paint layer. Use Edit > Clear to empty it."; return; }
            SheetCommand(() => { int at = sheets.IndexOf(s); if (s == active) Activate(sheets[at > 0 ? at - 1 : 1]); sheets.Remove(s); });
            status = "Deleted " + s.name + ". Undo brings it back.";
        }
        void MoveSheet(Sheet s, int direction)
        {
            int at = sheets.IndexOf(s), to = at + direction; if (to < 0 || to >= sheets.Count) return;
            SheetCommand(() => { sheets.RemoveAt(at); sheets.Insert(to, s); });
        }
        void MergeDown(Sheet top)
        {
            int at = sheets.IndexOf(top); if (at <= 0) { status = "There is no layer below to merge into."; return; }
            var below = sheets[at - 1]; if (!top.visible || !below.visible) { status = "Show both layers before merging them."; return; }
            SheetCommand(() =>
            {
                Activate(below);
                for (int v = 0; v < 4; v++)
                {
                    if (Blank(top.px[v])) continue;
                    Snapshot(v); LayOver(px[v], mi[v], top.px[v], top.mi[v], cw[v], 0, 0, cw[v] - 1, ch[v] - 1);
                }
                sheets.Remove(top);
            });
            status = "Merged into " + below.name + ". Undo separates them again.";
        }
        void ToggleSheetVisible(Sheet s) { SheetCommand(() => s.visible = !s.visible); }
        void ToggleSheetLink(Sheet s)
        {
            SheetCommand(() => s.linked = !s.linked);
            status = s.linked ? s.name + " is linked: linked layers move and resize together." : s.name + " is unlinked.";
        }
        // Painting on a hidden layer would look like nothing happens.
        bool CanPaint()
        {
            EndSheetTransform(true);
            if (active.visible) return true;
            status = active.name + " is hidden. Show it before painting."; return false;
        }

        // ---------- moving, resizing and turning paint layers ----------
        // The layers being transformed are redrawn from copies of their original canvases until the change is applied or cancelled.
        sealed class XfCanvas { public Sheet Sheet; public int View; public Color32[] Pixels; public byte[] Materials; }
        List<XfCanvas> xf; Sheet xfAnchor; Vector3 xfMove, xfPivot; float xfScale = 1; readonly float[] xfTurn = new float[4]; bool xfStale;
        readonly Rect[] xfContent = new Rect[4]; readonly bool[] xfHas = new bool[4]; // original painted area per side, in metres

        List<Sheet> TransformSet(Sheet anchor)
        {
            var set = new List<Sheet>(); if (anchor.linked) set.AddRange(sheets.FindAll(s => s.linked)); else set.Add(anchor); return set;
        }
        void BeginSheetTransform()
        {
            if (xf != null) return;
            var originals = new List<XfCanvas>(); xfAnchor = active; for (int v = 0; v < 4; v++) { xfHas[v] = false; xfTurn[v] = 0; }
            var sums = Vector3.zero; var weights = Vector3.zero;
            foreach (var s in TransformSet(active))
                for (int v = 0; v < 4; v++)
                {
                    var pixels = PixelsOf(s, v); if (Blank(pixels)) continue;
                    originals.Add(new XfCanvas { Sheet = s, View = v, Pixels = (Color32[])pixels.Clone(), Materials = (byte[])MaterialsOf(s, v).Clone() });
                    float a0, b0, a1, b1; Placement.Content(pixels, cw[v], ch[v], out a0, out b0, out a1, out b1);
                    var f = frames[v]; var r = Rect.MinMaxRect((a0 - .5f) * f.width, (b0 - .5f) * f.height, (a1 - .5f) * f.width, (b1 - .5f) * f.height);
                    xfContent[v] = xfHas[v] ? Rect.MinMaxRect(Mathf.Min(r.xMin, xfContent[v].xMin), Mathf.Min(r.yMin, xfContent[v].yMin), Mathf.Max(r.xMax, xfContent[v].xMax), Mathf.Max(r.yMax, xfContent[v].yMax)) : r; xfHas[v] = true;
                }
            if (originals.Count == 0) { status = "There is no paint on this layer to move yet."; return; }
            for (int v = 0; v < 4; v++)
            {
                if (!xfHas[v]) continue; var f = frames[v]; Vector3 centre = f.centre + f.right * xfContent[v].center.x + f.up * xfContent[v].center.y;
                var knows = new Vector3(Mathf.Abs(f.right.x) + Mathf.Abs(f.up.x), Mathf.Abs(f.right.y) + Mathf.Abs(f.up.y), Mathf.Abs(f.right.z) + Mathf.Abs(f.up.z));
                sums += Vector3.Scale(centre, knows); weights += knows;
            }
            var fallback = frames[0].centre;
            xfPivot = new Vector3(weights.x > .01f ? sums.x / weights.x : fallback.x, weights.y > .01f ? sums.y / weights.y : fallback.y, weights.z > .01f ? sums.z / weights.z : fallback.z);
            xf = originals; xfMove = Vector3.zero; xfScale = 1;
            selected = null; group = null; if (tool != Tool.Select) SetTool(Tool.Select);
            status = "Moving " + (active.linked ? "the linked layers" : active.name) + ". Press Apply move or Enter to keep it, Esc to cancel.";
        }
        P2 PivotIn(int v) { var f = frames[v]; return new P2(Vector3.Dot(xfPivot - f.centre, f.right), Vector3.Dot(xfPivot - f.centre, f.up)); }
        P2 MoveIn(int v) { var f = frames[v]; return new P2(Vector3.Dot(xfMove, f.right), Vector3.Dot(xfMove, f.up)); }
        bool Unchanged { get { return xfMove == Vector3.zero && Mathf.Abs(xfScale - 1) < 1e-4f && Mathf.Abs(xfTurn[0]) + Mathf.Abs(xfTurn[1]) + Mathf.Abs(xfTurn[2]) + Mathf.Abs(xfTurn[3]) < 1e-3f; } }

        void SetTransform(Vector3 move, float scale)
        {
            if (xf == null) return;
            xfMove = new Vector3(Mathf.Clamp(move.x, -60, 60), Mathf.Clamp(move.y, -60, 60), Mathf.Clamp(move.z, -60, 60)); xfScale = Mathf.Clamp(scale, Placement.MinScale, Placement.MaxScale); xfStale = true;
        }
        // Redraws from the originals, at most once per frame.
        void RedrawTransform()
        {
            if (!xfStale || xf == null) return; xfStale = false;
            foreach (var c in xf)
            {
                int v = c.View;
                if (Unchanged) { SetPixels(c.Sheet, v, (Color32[])c.Pixels.Clone(), (byte[])c.Materials.Clone()); }
                else
                {
                    Color32[] pixels; byte[] materials;
                    Placement.Warp(c.Pixels, c.Materials, cw[v], ch[v], cw[v], ch[v], Placement.Inverse(frames[v].width, frames[v].height, PivotIn(v), MoveIn(v), xfScale, xfTurn[v]), out pixels, out materials);
                    SetPixels(c.Sheet, v, pixels, materials);
                }
                MarkAll(v);
            }
        }
        // keep: true applies the move as one undo step, false puts the originals back.
        void EndSheetTransform(bool keep)
        {
            if (xf == null) return;
            bool changed = !Unchanged; if (changed && keep) { xfStale = true; RedrawTransform(); }
            var originals = xf; xf = null; sheetDrag = -1; xfStale = false;
            if (!changed) return;
            if (keep)
            {
                var step = new Step();
                foreach (var c in originals) { int key = c.Sheet.id * 4 + c.View; step.px[key] = c.Pixels; step.mi[key] = c.Materials; }
                undo.Add(step); redo.Clear(); TrimUndo(); Touch(); status = "Layer move applied.";
            }
            else
            {
                foreach (var c in originals) { SetPixels(c.Sheet, c.View, c.Pixels, c.Materials); MarkAll(c.View); }
                status = "Layer move cancelled.";
            }
        }
        Sheet SheetById(int id) { return sheets.Find(s => s.id == id); }

        // ---------- the box on the aircraft ----------
        int sheetDrag = -1, sheetView; Vector3 sheetPress, sheetStartMove; P2 sheetPressLocal; float sheetStartScale, sheetStartTurn;

        int FacingSheetView()
        {
            int view = -1;
            float most = float.MinValue;
            for (int v = 0; v < 4; v++)
            {
                if (!xfHas[v]) continue;
                float d = Vector3.Dot(frames[v].normal, -cam.transform.forward);
                if (d > most) { most = d; view = v; }
            }
            return view;
        }

        bool SheetBox(out ObjectTransform.Box box, out Vector3 centre, out int view)
        {
            box = new ObjectTransform.Box(); centre = Vector3.zero; view = -1; if (xf == null) return false;
            view = FacingSheetView();
            if (view < 0) return false;
            var r = xfContent[view]; P2 middle = Placement.Move(new P2(r.center.x, r.center.y), PivotIn(view), MoveIn(view), xfScale, xfTurn[view]);
            box.W = Mathf.Max(.1f, r.width * xfScale); box.H = Mathf.Max(.1f, r.height * xfScale); box.Rotation = xfTurn[view];
            var f = frames[view]; centre = f.centre + f.right * middle.x + f.up * middle.y + f.normal * SurfaceHeight(view, middle.x, middle.y);
            return true;
        }
        Vector2 SheetHandle(ObjectTransform.Box box, Vector3 centre, int view, int handle, Rect rect)
        {
            P2 p = ObjectTransform.Rotate(ObjectTransform.HandlePoint(box, handle), box.Rotation); Vector2 s; ToScreen(centre + frames[view].right * p.x + frames[view].up * p.y, rect, out s); return s;
        }
        void DrawSheetBox(Rect view)
        {
            ObjectTransform.Box box; Vector3 centre; int v; if (!SheetBox(out box, out centre, out v)) return;
            var colour = new Color(.85f, .55f, 1f, .95f);
            for (int i = 0; i < 4; i++) Line(SheetHandle(box, centre, v, i, view), SheetHandle(box, centre, v, (i + 1) % 4, view), colour, 2);
            Line(SheetHandle(box, centre, v, 6, view), SheetHandle(box, centre, v, 8, view), colour, 1);
            foreach (int h in new[] { 0, 1, 2, 3, 8 }) Dot(SheetHandle(box, centre, v, h, view), h == 8 ? 5 : 4.5f, h == 8 ? new Color(.3f, 1f, .5f) : Color.white);
        }
        bool SheetDown(Vector2 mouse, Vector2 normalised, Rect view)
        {
            ObjectTransform.Box box; Vector3 centre; int v; if (!SheetBox(out box, out centre, out v)) return false;
            int handle = -1; float closest = 11;
            foreach (int h in new[] { 0, 1, 2, 3, 8 }) { float d = (SheetHandle(box, centre, v, h, view) - mouse).magnitude; if (d < closest) { closest = d; handle = h; } }
            P2 local; if (!PlanePoint(v, centre, normalised, out local)) return false;
            sheetDrag = handle < 0 ? 100 : handle; sheetView = v; sheetPress = centre; sheetPressLocal = local; sheetStartMove = xfMove; sheetStartScale = xfScale; sheetStartTurn = xfTurn[v];
            return true;
        }
        void DragSheet(Vector2 normalised, bool shift)
        {
            P2 now; if (sheetDrag < 0 || !PlanePoint(sheetView, sheetPress, normalised, out now)) return;
            var f = frames[sheetView];
            if (sheetDrag == 100) { P2 d = now - sheetPressLocal; SetTransform(sheetStartMove + f.right * d.x + f.up * d.y, xfScale); }
            else if (sheetDrag == ObjectTransform.RotateHandle)
            {
                float angle = sheetStartTurn + (float)((Math.Atan2(now.y, now.x) - Math.Atan2(sheetPressLocal.y, sheetPressLocal.x)) * 180 / Math.PI);
                if (shift) angle = Mathf.Round(angle / 15) * 15; xfTurn[sheetView] = ObjectTransform.Wrap(angle); xfStale = true;
            }
            else if (sheetPressLocal.Length > .01f) SetTransform(xfMove, sheetStartScale * now.Length / sheetPressLocal.Length);
        }

        // ---------- saving and loading ----------
        void StoreSheets(LiveryPainter painter)
        {
            painter.PaintSheets.Clear();
            // One ordinary layer needs no extra records: the flattened paint already holds it.
            // Not with a mask, which leaves the paint under it out of the flattened result.
            if (!HasMask && sheets.Count == 1 && sheets[0].visible && !sheets[0].linked && sheets[0].name == "Paint 1") return;
            foreach (var s in sheets)
            {
                var record = new LiveryPaintSheetRecord { Name = s.name, Visible = s.visible, Linked = s.linked, Active = s == active };
                foreach (var m in mats) record.Materials.Add(new Vector3(m.spec, m.gloss, m.metal));
                for (int v = 0; v < 4; v++)
                {
                    var pixels = PixelsOf(s, v); if (Blank(pixels)) continue;
                    record.Pixels[v] = (Color32[])pixels.Clone(); record.MaterialMap[v] = (byte[])MaterialsOf(s, v).Clone();
                    record.Width[v] = cw[v]; record.Height[v] = ch[v]; record.FrameCentre[v] = frames[v].centre; record.FrameSize[v] = new Vector2(frames[v].width, frames[v].height);
                }
                painter.PaintSheets.Add(record);
            }
        }
        // false when the livery has no separate paint layers (older liveries open as one layer).
        bool LoadSheets(LiveryPainter painter)
        {
            if (painter.PaintSheets.Count == 0) return false;
            sheets.Clear(); active = null; Sheet wanted = null;
            var loaded = new List<Sheet>();
            foreach (var record in painter.PaintSheets)
            {
                if (loaded.Count >= MaxSheets) break;
                var s = NewSheet(record.Name); s.visible = record.Visible; s.linked = record.Linked; loaded.Add(s); if (record.Active) wanted = s;
                var remap = new byte[256];
                for (int i = 1; i < record.Materials.Count && i < 256; i++) { var m = record.Materials[i]; remap[i] = m.x >= 0 ? MaterialIndex(m.x, m.y, m.z, true) : (byte)0; }
                for (int v = 0; v < 4; v++)
                {
                    if (record.Pixels[v] == null) continue;
                    var f = frames[v]; var map = new byte[record.MaterialMap[v].Length]; for (int i = 0; i < map.Length; i++) map[i] = remap[record.MaterialMap[v][i]];
                    bool same = record.Width[v] == cw[v] && record.Height[v] == ch[v] && (record.Stretch || ((f.centre - record.FrameCentre[v]).sqrMagnitude < 1e-6f && Mathf.Abs(f.width - record.FrameSize[v].x) < .003f && Mathf.Abs(f.height - record.FrameSize[v].y) < .003f));
                    if (same) { s.px[v] = (Color32[])record.Pixels[v].Clone(); s.mi[v] = map; continue; }
                    // fitted liveries stretch with the frame; otherwise paint stays at the same place in metres
                    Vector3 shift = f.centre - record.FrameCentre[v]; float ox = Vector3.Dot(shift, f.right), oy = Vector3.Dot(shift, f.up), ow = record.FrameSize[v].x, oh = record.FrameSize[v].y;
                    var affine = record.Stretch || ow <= 0 || oh <= 0 ? new[] { 1f, 0, 0, 0, 1f, 0 } : new[] { f.width / ow, 0, (ox - f.width / 2) / ow + .5f, 0, f.height / oh, (oy - f.height / 2) / oh + .5f };
                    Placement.Warp(record.Pixels[v], map, record.Width[v], record.Height[v], cw[v], ch[v], affine, out s.px[v], out s.mi[v]);
                }
            }
            // the first becomes active by taking over the working buffers
            var first = loaded[0]; sheets.AddRange(loaded);
            for (int v = 0; v < 4; v++) { px[v] = first.px[v] ?? new Color32[cw[v] * ch[v]]; mi[v] = first.mi[v] ?? new byte[cw[v] * ch[v]]; first.px[v] = null; first.mi[v] = null; }
            active = first; if (wanted != null) Activate(wanted);
            for (int v = 0; v < 4; v++) MarkAll(v);
            return true;
        }

        // ---------- panels ----------
        float SheetRows(float y, float w, float rowHeight)
        {
            for (int i = sheets.Count - 1; i >= 0; i--, y += rowHeight)
            {
                var s = sheets[i]; int shownAt = sheets.Count - 1 - i; var row = new Rect(2, y, w, rowHeight - 2);
                bool current = s == active && selected == null && group == null && tool != Tool.Protect;
                if (current) Widgets.Fill(row, Theme.AccentSoft); else if (ui.Over(row)) Widgets.Fill(row, Theme.Hover);
                var eye = new Rect(6, y + 5, 22, 22);
                ui.DrawIcon(new Rect(eye.x + 2, eye.y + 2, 18, 18), s.visible ? Icon.Eye : Icon.EyeOff, Widgets.C(s.visible ? Theme.Text : Theme.Dim)); ui.Hint(eye, s.visible ? "Hide (hidden layers aren't applied)" : "Show");
                if (ui.Clicked(eye)) { ToggleSheetVisible(s); return y + rowHeight; }
                ui.DrawIcon(new Rect(38, y + 7, 18, 18), Icon.Brush, Widgets.C(s.visible ? Theme.Text : Theme.Dim));
                var link = new Rect(w - 26, y + 5, 22, 22);
                if (s.linked) Widgets.Fill(link, Theme.Accent);
                ui.DrawIcon(new Rect(link.x + 2, link.y + 2, 18, 18), Icon.Link, Widgets.C(s.linked ? Theme.Text : Theme.Dim)); ui.Hint(link, s.linked ? "Linked: moves with the other linked layers (click to unlink)" : "Link, to move and resize together with other linked layers");
                if (ui.Clicked(link)) { ToggleSheetLink(s); return y + rowHeight; }
                var label = new Rect(64, y + 4, w - 94, 24);
                if (renamingSheet == s)
                {
                    Event e = Event.current; bool done = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.Escape);
                    renameArea = new Rect(label.position + ui.Offset, label.size);
                    string name = ui.TextBox("renameSheet", label, s.name, 32); if (name != s.name) { s.name = name; Touch(); }
                    if (done) { if (s.name.Trim().Length == 0) s.name = FreeName("Paint "); renamingSheet = null; }
                }
                else
                {
                    Widgets.Label(label, s.name, s.visible ? Theme.Text : Theme.Dim); ui.Hint(label, "Click to paint on this layer, double-click to rename");                     if (ui.Clicked(row))
                    {
                        if (lastSheetClicked == s && Time.realtimeSinceStartup - lastSheetClick < .4f) renamingSheet = s;
                        lastSheetClicked = s; lastSheetClick = Time.realtimeSinceStartup; SelectSheet(s);
                    }
                }
            }
            return y;
        }
        Sheet renamingSheet, lastSheetClicked; float lastSheetClick; Rect renameArea;
        void CloseRename(Vector2 at)
        {
            if ((renaming == null && renamingSheet == null) || renameArea.Contains(at)) return;
            if (renamingSheet != null && renamingSheet.name.Trim().Length == 0) renamingSheet.name = FreeName("Paint ");
            renaming = null; renamingSheet = null;
        }

        void SheetProperties(ref float y, float w)
        {
            if (xf == null)
            {
                Widgets.Dim(new Rect(4, y, w, 20), sheets.Count + " of " + MaxSheets + " paint layers. Painting goes to this one."); y += 26;
                if (ui.Button(new Rect(4, y, w, 28), active.linked ? "Move linked layers" : "Move this layer", "Move, resize or turn the paint on this layer")) BeginSheetTransform(); y += 38;
                return;
            }
            Widgets.Label(new Rect(4, y, w, 20), "Move the layer" + (xfAnchor.linked ? "s" : "") + " (metres)", Theme.Text, 13, true); y += 24;
            var move = xfMove;
            int sideView = !xfHas[0] && !xfHas[1] ? FacingSheetView() : -1;
            if (LayerMoveFields("sheet", sideView, ref move, ref y, w)) SetTransform(move, xfScale);
            float scale = xfScale; if (ui.Number("sheetSize", new Rect(4, y, w, 24), "Size", ref scale, new Widgets.Range(Placement.MinScale, Placement.MaxScale, " %", "0", 100, true))) SetTransform(xfMove, scale); y += 30;
            if (ui.Button(new Rect(4, y, w / 2 - 3, 28), "Apply move", "Keep the new position (Enter)", false, true, Theme.Accent)) EndSheetTransform(true);
            if (ui.Button(new Rect(4 + w / 2 + 3, y, w / 2 - 3, 28), "Cancel move", "Put the paint back (Esc)")) EndSheetTransform(false);
            y += 36;
            Widgets.Dim(new Rect(4, y, w, 20), "Drag the purple box on the aircraft too."); y += 24;
        }

        string SheetSummary()
        {
            var names = new List<string>(); for (int i = sheets.Count - 1; i >= 0; i--) names.Add(sheets[i].name + (sheets[i].visible ? "" : "(hidden)") + (sheets[i].linked ? "(linked)" : ""));
            return "paint layers " + sheets.Count + " [" + string.Join(", ", names.ToArray()) + "] active " + active.name + (xf != null ? " moving" : "");
        }
    }
}
