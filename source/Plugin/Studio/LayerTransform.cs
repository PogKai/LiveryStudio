using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // The loaded livery's named layers: select one, then move, resize or turn it. A layer is the pictures of one
    // name across the four sides; the picture files are never changed.
    public sealed partial class Paint3D
    {
        string group; // selected imported layer, null for none
        bool importedOpen = true;
        sealed class Placed { public LiveryPaintLayer Layer; public Vector3 Move, Pivot; public float Scale, Turn; public bool Keep, Visible; public float[] Warp; }

        List<string> GroupNames()
        {
            var names = new List<string>(); var painter = LiveryPainter.Instance;
            for (int v = 0; v < 4; v++) foreach (var layer in painter.FlatLayersOf(v)) if (!names.Contains(layer.name)) names.Add(layer.name);
            return names;
        }
        List<LiveryPaintLayer> Pictures(string name, int view)
        {
            var list = LiveryPainter.Instance.FlatLayersOf(view); list.RemoveAll(l => l.name != name); return list;
        }
        List<LiveryPaintLayer> Pictures(string name) { var all = new List<LiveryPaintLayer>(); for (int v = 0; v < 4; v++) all.AddRange(Pictures(name, v)); return all; }
        LiveryPaintLayer FirstPicture(string name) { for (int v = 0; v < 4; v++) { var list = Pictures(name, v); if (list.Count > 0) return list[0]; } return null; }

        void FocusImportedLayers()
        {
            importedOpen = true;
            layerScroll = Vector2.zero;
            colourOpen = false;
            materialOpen = false;
            SetTool(Tool.Select);
            status = "Fitted to this aircraft. Select a layer under Loaded livery to adjust it.";
        }

        void SelectGroup(string name)
        {
            if (group != name) propertyScroll = Vector2.zero;
            if (group != name) warpMode = false;
            group = name; if (name == null) return;
            if (tool != Tool.Select) SetTool(Tool.Select); selected = null; LeavePointMode(); group = name;
            status = name + ": drag it on the aircraft, or use Properties.";
        }

        // ---------- geometry ----------
        // Painted area of a picture as drawn now, in metres from the view frame's centre.
        bool PictureBounds(LiveryPaintLayer picture, int view, out float x0, out float x1, out float y0, out float y1)
        {
            x0 = y0 = float.MaxValue; x1 = y1 = float.MinValue;
            var shown = LiveryPainter.Instance.Effective(picture, view);
            float a0, b0, a1, b1; if (!LiveryPainter.Instance.ContentOf(shown.canvas, out a0, out b0, out a1, out b1)) return false;
            var f = frames[view];
            foreach (var corner in new[] { new P2(a0, b0), new P2(a1, b0), new P2(a1, b1), new P2(a0, b1) })
            {
                P2 p = Placement.CanvasToFrame(corner.x, corner.y, shown.offset.x, shown.offset.y, shown.scale, shown.rotation, f.width, f.height);
                x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
            }
            return true;
        }
        // The layer's painted area on one side: all its pictures there.
        bool GroupBounds(string name, int view, out float x0, out float x1, out float y0, out float y1)
        {
            x0 = y0 = float.MaxValue; x1 = y1 = float.MinValue; bool any = false;
            foreach (var picture in Pictures(name, view))
            {
                float a, b, c, d; if (!PictureBounds(picture, view, out a, out b, out c, out d)) continue;
                x0 = Mathf.Min(x0, a); x1 = Mathf.Max(x1, b); y0 = Mathf.Min(y0, c); y1 = Mathf.Max(y1, d); any = true;
            }
            return any;
        }
        // One point in space the whole layer resizes about, so the sides stay lined up with each other.
        Vector3 GroupPivot(string name)
        {
            Vector3 sum = Vector3.zero, weight = Vector3.zero;
            for (int v = 0; v < 4; v++)
            {
                float x0, x1, y0, y1; if (!GroupBounds(name, v, out x0, out x1, out y0, out y1)) continue;
                var f = frames[v]; Vector3 centre = f.centre + f.right * ((x0 + x1) / 2) + f.up * ((y0 + y1) / 2);
                // a side only knows the two directions it faces
                var knows = new Vector3(Mathf.Abs(f.right.x) + Mathf.Abs(f.up.x), Mathf.Abs(f.right.y) + Mathf.Abs(f.up.y), Mathf.Abs(f.right.z) + Mathf.Abs(f.up.z));
                sum += Vector3.Scale(centre, knows); weight += knows;
            }
            var fallback = frames[0].centre;
            return new Vector3(weight.x > .01f ? sum.x / weight.x : fallback.x, weight.y > .01f ? sum.y / weight.y : fallback.y, weight.z > .01f ? sum.z / weight.z : fallback.z);
        }
        // The side facing the camera most, among those the layer has.
        int FacingView(string name)
        {
            int best = -1; float most = float.MinValue;
            for (int v = 0; v < 4; v++)
            {
                if (name != null && Pictures(name, v).Count == 0) continue;
                float d = Vector3.Dot(frames[v].normal, -cam.transform.forward); if (d > most) { most = d; best = v; }
            }
            return best;
        }

        // ---------- changing ----------
        List<Placed> PlacementsOf(IEnumerable<LiveryPaintLayer> pictures)
        {
            var list = new List<Placed>();
            foreach (var p in pictures) list.Add(new Placed { Layer = p, Move = p.placeMove, Pivot = p.placePivot, Scale = p.placeScale, Turn = p.placeTurn, Keep = p.keepParts, Visible = p.visible, Warp = p.placeWarp });
            return list;
        }
        void RestorePlacements(List<Placed> list)
        {
            foreach (var s in list) { var p = s.Layer; p.placeMove = s.Move; p.placePivot = s.Pivot; p.placeScale = s.Scale; p.placeTurn = s.Turn; p.keepParts = s.Keep; p.visible = s.Visible; p.placeWarp = s.Warp; }
        }
        // One undo step per gesture, holding how every picture of the layer was placed before.
        void GroupUndoPoint(string name)
        {
            if (gestureOpen) return; gestureOpen = true; Touch();
            var step = new Step { placed = PlacementsOf(Pictures(name)) };
            if (stroke != null) { stroke.placed = step.placed; return; }
            undo.Add(step); redo.Clear(); TrimUndo();
        }
        void ChangeGroup(string name, Action<LiveryPaintLayer, int> change)
        {
            var pictures = Pictures(name); if (pictures.Count == 0) return;
            bool first = true; foreach (var p in pictures) first &= !p.Placed;
            Vector3 pivot = first ? GroupPivot(name) : pictures[0].placePivot;
            GroupUndoPoint(name);
            for (int v = 0; v < 4; v++) foreach (var p in Pictures(name, v)) { p.placePivot = pivot; change(p, v); underStale[v] = true; }
        }
        void MoveGroup(string name, Vector3 move)
        {
            move = new Vector3(Mathf.Clamp(move.x, -60, 60), Mathf.Clamp(move.y, -60, 60), Mathf.Clamp(move.z, -60, 60));
            ChangeGroup(name, (p, v) => p.placeMove = move);
        }
        void ResizeGroup(string name, float scale) { scale = Mathf.Clamp(scale, Placement.MinScale, Placement.MaxScale); ChangeGroup(name, (p, v) => p.placeScale = scale); }
        void TurnGroup(string name, int view, float degrees) { degrees = ObjectTransform.Wrap(degrees); ChangeGroup(name, (p, v) => { if (v == view) p.placeTurn = degrees; }); }
        void ResetGroup(string name) { gestureOpen = false; ChangeGroup(name, (p, v) => { p.placeMove = Vector3.zero; p.placeScale = 1; p.placeTurn = 0; p.keepParts = false; p.placeWarp = null; }); gestureOpen = false; status = "Cleared placement adjustments for " + name + "."; }

        // ---------- warp ----------
        bool warpMode;

        // The layer's grid on one side, or a new one round its painted area before any move.
        float[] WarpOf(string name, int view)
        {
            float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue; var painter = LiveryPainter.Instance;
            foreach (var picture in Pictures(name, view))
            {
                if (picture.placeWarp != null) return picture.placeWarp;
                float a0, b0, a1, b1; if (!painter.ContentOf(picture.canvas, out a0, out b0, out a1, out b1)) continue;
                if (picture.mirror) { float keep = a0; a0 = 1 - a1; a1 = 1 - keep; }
                foreach (var corner in new[] { new P2(a0, b0), new P2(a1, b0), new P2(a1, b1), new P2(a0, b1) })
                {
                    P2 p = Placement.CanvasToFrame(corner.x, corner.y, picture.offset.x, picture.offset.y, picture.scale, picture.rotation, 1, 1);
                    u0 = Mathf.Min(u0, p.x); u1 = Mathf.Max(u1, p.x); v0 = Mathf.Min(v0, p.y); v1 = Mathf.Max(v1, p.y);
                }
            }
            return u1 < u0 ? null : LayerWarp.New(u0, v0, u1, v1);
        }

        // Where a grid point shows, in metres from the view frame's centre, after the layer's move, size and turn.
        P2 WarpShown(LiveryPaintLayer picture, int view, P2 uv)
        {
            var f = frames[view]; var p = new P2(uv.x * f.width, uv.y * f.height);
            if (!picture.Placed) return p;
            var pivot = new P2(Vector3.Dot(picture.placePivot - f.centre, f.right), Vector3.Dot(picture.placePivot - f.centre, f.up));
            var move = new P2(Vector3.Dot(picture.placeMove, f.right), Vector3.Dot(picture.placeMove, f.up));
            return Placement.Move(p, pivot, move, picture.placeScale, picture.placeTurn);
        }
        // The reverse: the frame fraction that would show at this spot.
        P2 WarpHidden(LiveryPaintLayer picture, int view, P2 shown)
        {
            var f = frames[view]; var p = shown;
            if (picture.Placed)
            {
                var pivot = new P2(Vector3.Dot(picture.placePivot - f.centre, f.right), Vector3.Dot(picture.placePivot - f.centre, f.up));
                var move = new P2(Vector3.Dot(picture.placeMove, f.right), Vector3.Dot(picture.placeMove, f.up));
                var back = ObjectTransform.Rotate(shown - pivot - move, -picture.placeTurn);
                p = pivot + new P2(back.x / picture.placeScale, back.y / picture.placeScale);
            }
            return new P2(p.x / f.width, p.y / f.height);
        }

        Vector3 WarpWorld(int view, P2 at) { var f = frames[view]; return f.centre + f.right * at.x + f.up * at.y + f.normal * SurfaceHeight(view, at.x, at.y); }

        // Pulls one point of the grid to a spot on the view, as one undo step per gesture.
        void PullWarp(string name, int view, int index, P2 shown)
        {
            var warp = WarpOf(name, view); var first = Pictures(name, view); if (warp == null || first.Count == 0) return;
            bool fresh = true; foreach (var p in Pictures(name)) fresh &= !p.Placed;
            Vector3 pivot = fresh ? GroupPivot(name) : Pictures(name)[0].placePivot;
            GroupUndoPoint(name);
            if (fresh) foreach (var p in Pictures(name)) p.placePivot = pivot;
            var next = LayerWarp.Pulled(warp, index, WarpHidden(first[0], view, shown));
            foreach (var p in first) p.placeWarp = LayerWarp.Flat(next) ? null : next;
            underStale[view] = true;
        }

        void ResetWarp(string name)
        {
            gestureOpen = false; GroupUndoPoint(name); gestureOpen = false;
            for (int v = 0; v < 4; v++) foreach (var p in Pictures(name, v)) { p.placeWarp = null; underStale[v] = true; }
            status = "Warp cleared for " + name + ".";
        }

        void DrawWarpGrid(Rect view)
        {
            int v = FacingView(group); if (v < 0) return;
            var warp = WarpOf(group, v); var pictures = Pictures(group, v); if (warp == null || pictures.Count == 0) return;
            int side = LayerWarp.SideOf(warp); var at = new Vector2[side * side];
            for (int i = 0; i < at.Length; i++) ToScreen(WarpWorld(v, WarpShown(pictures[0], v, LayerWarp.Point(warp, i))), view, out at[i]);
            var colour = new Color(1f, .62f, .15f, .95f);
            for (int j = 0; j < side; j++)
                for (int i = 0; i < side; i++)
                {
                    int a = j * side + i;
                    if (i + 1 < side) Line(at[a], at[a + 1], colour, 1);
                    if (j + 1 < side) Line(at[a], at[a + side], colour, 1);
                }
            foreach (var p in at) Dot(p, side > LayerWarp.Side ? 2.5f : 5.5f, colour);
        }

        // Redraws the sides whose imported layers changed, at most once per frame.
        readonly bool[] underStale = new bool[4];
        void RedrawImported()
        {
            for (int v = 0; v < 4; v++)
            {
                if (!underStale[v]) continue; underStale[v] = false;
                var flat = LiveryPainter.Instance.FlatLayersOf(v);
                under[v] = flat.Count > 0 && showImported ? ImportedPicture(v, flat) : null;
                BuildPartPictures(v, under[v] == null ? null : EffectiveLayers(v, flat)); MarkAll(v);
            }
        }

        // ---------- dragging on the aircraft ----------
        int groupDrag = -1, groupView; bool groupMoved; Vector3 groupStartMove, groupPress; float groupStartScale, groupStartTurn; P2 groupPressLocal;

        // Handle positions of the selected layer's box on the side facing the camera (same numbering as object handles).
        bool GroupBox(out ObjectTransform.Box box, out Vector3 centre, out int view)
        {
            box = new ObjectTransform.Box(); centre = Vector3.zero; view = -1;
            if (group == null || tool != Tool.Select) return false;
            view = FacingView(group); if (view < 0) return false;
            float x0, x1, y0, y1; if (!GroupBounds(group, view, out x0, out x1, out y0, out y1)) return false;
            var f = frames[view]; box.W = Mathf.Max(.1f, x1 - x0); box.H = Mathf.Max(.1f, y1 - y0);
            // draw the box just above the surface it paints
            centre = f.centre + f.right * ((x0 + x1) / 2) + f.up * ((y0 + y1) / 2) + f.normal * SurfaceHeight(view, (x0 + x1) / 2, (y0 + y1) / 2);
            return true;
        }
        float SurfaceHeight(int view, float x, float y)
        {
            var f = frames[view]; int px_ = Mathf.Clamp((int)((x / f.width + .5f) * cw[view]), 0, cw[view] - 1), py_ = Mathf.Clamp((int)((y / f.height + .5f) * ch[view]), 0, ch[view] - 1);
            int i = py_ * cw[view] + px_; return owner[view][i] != 0 ? depth[view][i] : 0;
        }
        Vector2 BoxScreen(ObjectTransform.Box box, Vector3 centre, int view, int handle, Rect rect)
        {
            P2 p = ObjectTransform.HandlePoint(box, handle); Vector2 s; ToScreen(centre + frames[view].right * p.x + frames[view].up * p.y, rect, out s); return s;
        }
        void DrawGroupBox(Rect view)
        {
            ObjectTransform.Box box; Vector3 centre; int v; if (!GroupBox(out box, out centre, out v)) return;
            if (warpMode) { DrawWarpGrid(view); return; }
            var colour = new Color(.3f, .9f, .5f, .95f);
            for (int i = 0; i < 4; i++) Line(BoxScreen(box, centre, v, i, view), BoxScreen(box, centre, v, (i + 1) % 4, view), colour, 2);
            Line(BoxScreen(box, centre, v, 6, view), BoxScreen(box, centre, v, 8, view), colour, 1);
            foreach (int h in new[] { 0, 1, 2, 3, 8 }) Dot(BoxScreen(box, centre, v, h, view), h == 8 ? 5 : 4.5f, h == 8 ? new Color(.3f, 1f, .5f) : Color.white);
            for (int h = 4; h < 8; h++) Dot(BoxScreen(box, centre, v, h, view), 4.5f, new Color(1f, .8f, .2f));
        }
        // True when the press starts moving, resizing or turning the selected layer.
        bool GroupDown(Vector2 mouse, Vector2 normalised, Rect view)
        {
            ObjectTransform.Box box; Vector3 centre; int v; if (!GroupBox(out box, out centre, out v)) return false;
            if (warpMode)
            {
                var warp = WarpOf(group, v); var pictures = Pictures(group, v); if (warp == null || pictures.Count == 0) return false;
                int point = -1; float near = 12; Vector2 s;
                for (int i = 0; i < LayerWarp.PointsOf(warp); i++)
                {
                    if (!ToScreen(WarpWorld(v, WarpShown(pictures[0], v, LayerWarp.Point(warp, i))), view, out s)) continue;
                    float d = (s - mouse).magnitude; if (d < near) { near = d; point = i; }
                }
                if (point < 0) return false;
                groupDrag = 200 + point; groupView = v; groupMoved = false; gestureOpen = false;
                LiveryPainter.Instance.PreviewSide = 1024;
                return true;
            }
            int handle = -1; float closest = 11;
            for (int h = 0; h <= 8; h++) { float d = (BoxScreen(box, centre, v, h, view) - mouse).magnitude; if (d < closest) { closest = d; handle = h; } }
            P2 local; if (!PlanePoint(v, centre, normalised, out local)) return false;
            if (handle >= 4 && handle < 8)
            {
                // a side square stretches the layer one way, applied when the mouse is let go
                float x0, x1, y0, y1; GroupBounds(group, v, out x0, out x1, out y0, out y1); var f = frames[v];
                var plane = centre - f.right * ((x0 + x1) / 2) - f.up * ((y0 + y1) / 2);
                BeginFitDrag(handle, v, group, new[] { x0, x1, y0, y1 }, plane, new P2(local.x + (x0 + x1) / 2, local.y + (y0 + y1) / 2));
                return true;
            }
            if (handle < 0 && (Mathf.Abs(local.x) > box.W / 2 || Mathf.Abs(local.y) > box.H / 2))
            {
                return false;
            }
            var first = FirstPicture(group); if (first == null) return false;
            groupDrag = handle < 0 ? 100 : handle; groupView = v; groupMoved = false; groupPress = centre; groupPressLocal = local;
            var here = Pictures(group, v); groupStartTurn = here[0].placeTurn; groupStartMove = first.placeMove; groupStartScale = first.placeScale;
            return true;
        }
        void DragGroup(Vector2 normalised, bool shift)
        {
            if (groupDrag >= 200 && group != null)
            {
                // the grid is dragged on the view's own plane, measured from its frame centre
                var frame = frames[groupView]; P2 spot;
                if (PlanePoint(groupView, frame.centre, normalised, out spot)) PullWarp(group, groupView, groupDrag - 200, spot);
                return;
            }
            P2 now; if (groupDrag < 0 || group == null || !PlanePoint(groupView, groupPress, normalised, out now)) return;
            if (!groupMoved && (now - groupPressLocal).Length < .02f) return;
            if (!groupMoved) { groupMoved = true; gestureOpen = false; }
            var f = frames[groupView];
            if (groupDrag == 100) { P2 d = now - groupPressLocal; MoveGroup(group, groupStartMove + f.right * d.x + f.up * d.y); }
            else if (groupDrag == ObjectTransform.RotateHandle)
            {
                float angle = groupStartTurn + (float)((Math.Atan2(now.y, now.x) - Math.Atan2(groupPressLocal.y, groupPressLocal.x)) * 180 / Math.PI);
                if (shift) angle = Mathf.Round(angle / 15) * 15;
                TurnGroup(group, groupView, angle);
            }
            else if (groupPressLocal.Length > .01f) ResizeGroup(group, groupStartScale * now.Length / groupPressLocal.Length);
        }
        void EndGroupDrag()
        {
            if (groupDrag < 0) return;
            if (groupDrag >= 200) { LiveryPainter.Instance.PreviewSide = 2048; underStale[groupView] = true; }
            groupDrag = -1; gestureOpen = false;
        }

        void MakeGroupEditable(string name) { ImportFlatLayers(name); group = null; Touch(); }

        // ---------- panels ----------
        void GroupProperties(ref float y, float w)
        {
            var first = FirstPicture(group); if (first == null) { group = null; return; }
            Widgets.Label(new Rect(4, y, w, 20), "Move the layer (metres)", Theme.Text, 13, true); y += 24;
            int view = FacingView(group);
            bool onlySides = view >= 2 && Pictures(group, 0).Count == 0 && Pictures(group, 1).Count == 0;
            var move = first.placeMove;
            if (LayerMoveFields("group", onlySides ? view : -1, ref move, ref y, w)) MoveGroup(group, move);
            float scale = first.placeScale; if (ui.Number("groupSize", new Rect(4, y, w, 24), "Size", ref scale, new Widgets.Range(Placement.MinScale, Placement.MaxScale, " %", "0", 100, true))) ResizeGroup(group, scale); y += 28;
            if (view >= 0)
            {
                float turn = Pictures(group, view)[0].placeTurn;
                if (ui.Number("groupTurn", new Rect(4, y, w, 24), "Turn", ref turn, new Widgets.Range(-180, 180, "°", "0"))) TurnGroup(group, view, turn); y += 26;
                Widgets.Dim(new Rect(4, y, w, 20), "Turn applies to the " + LiveryPainter.ViewNames[view].ToLowerInvariant() + " side (the one facing you)."); y += 26;
            }
            bool keep = ui.Check(new Rect(4, y, w, 24), "Keep to its original parts", first.keepParts, "Off: once moved, the layer can paint any part it lands on");
            if (keep != first.keepParts) { gestureOpen = false; ChangeGroup(group, (p, v) => p.keepParts = keep); gestureOpen = false; } y += 32;
            bool warped = false; foreach (var p in Pictures(group)) warped |= p.placeWarp != null;
            if (ui.Button(new Rect(4, y, w / 2 - 3, 26), "Warp", "Pull nine points to bend the layer on the side facing you. The yellow squares on its box stretch it one way.", warpMode)) warpMode = !warpMode;
            if (ui.Button(new Rect(4 + w / 2 + 3, y, w / 2 - 3, 26), "Reset warp", "Put the nine points back", false, warped)) ResetWarp(group);
            y += 32;
            bool moved = false; foreach (var p in Pictures(group)) moved |= p.Placed;
            if (ui.Button(new Rect(4, y, w / 2 - 3, 26), "Reset layer", "Clear the layer's move, size and turn adjustments", false, moved)) ResetGroup(group);
            if (ui.Button(new Rect(4 + w / 2 + 3, y, w / 2 - 3, 26), "Convert to paint", "Combine this layer with the base brush-paint layer so you can erase it")) MakeGroupEditable(group);
            y += 32;
        }

        // A side-only picture cannot show translation along the craft's wing-to-wing axis.
        // Use the selected side's in-plane horizontal axis while preserving the stored depth.
        bool LayerMoveFields(string key, int sideView, ref Vector3 move, ref float y, float w)
        {
            var range = new Widgets.Range(-30, 30, " m", "0.00");
            bool changed;
            if (sideView >= 2)
            {
                changed = LayerMoveField(key + "Across" + sideView, "Right", frames[sideView].right, range, ref move, ref y, w);
                Widgets.Dim(new Rect(4, y, w, 20), "Right moves across the " + LiveryPainter.ViewNames[sideView].ToLowerInvariant() + " view.");
                y += 23;
            }
            else
            {
                changed = LayerMoveField(key + "Forward", "Forward", frames[0].up, range, ref move, ref y, w);
                changed |= LayerMoveField(key + "Side", "Right", frames[0].right, range, ref move, ref y, w);
            }
            changed |= LayerMoveField(key + "Up", "Up", frames[0].normal, range, ref move, ref y, w);
            y += 2;
            return changed;
        }

        bool LayerMoveField(string key, string label, Vector3 axis, Widgets.Range range, ref Vector3 move, ref float y, float w)
        {
            float previous = Vector3.Dot(move, axis), next = previous;
            bool changed = ui.Number(key, new Rect(4, y, w, 24), label, ref next, range);
            if (changed) move += axis * (next - previous);
            y += 28;
            return changed;
        }

        // Rows for the imported layers under the layer list; returns the next free y.
        float ImportedRows(float y, float w, float rowHeight)
        {
            var eye = new Rect(6, y + 5, 22, 22);
            ui.DrawIcon(new Rect(eye.x + 2, eye.y + 2, 18, 18), showImported ? Icon.Eye : Icon.EyeOff, Widgets.C(showImported ? Theme.Text : Theme.Dim)); ui.Hint(eye, "Show or hide in this preview only");
            if (ui.Clicked(eye)) { showImported = !showImported; RebuildUnderlay(); }
            var fold = new Rect(34, y + 5, 22, 22); ui.DrawIcon(new Rect(fold.x + 3, fold.y + 3, 16, 16), importedOpen ? Icon.ChevronDown : Icon.ChevronRight, Widgets.C(Theme.Dim));
            var title = new Rect(60, y + 4, w - 64, 24); var names = GroupNames();
            Widgets.Label(title, "Loaded livery (" + names.Count + " layers)", Theme.Text); ui.Hint(title, "Select an individual layer below to move, resize or turn it.");
                        if (ui.Clicked(fold) || ui.Clicked(title)) importedOpen = !importedOpen;
            y += rowHeight;
            if (!importedOpen) return y;
            for (int i = names.Count - 1; i >= 0; i--, y += rowHeight)
            {
                string name = names[i]; var pictures = Pictures(name); bool visibleNow = false, moved = false; foreach (var p in pictures) { visibleNow |= p.visible; moved |= p.Placed; }
                var row = new Rect(22, y, w - 20, rowHeight - 2);
                if (group == name) Widgets.Fill(row, Theme.AccentSoft); else if (ui.Over(row)) Widgets.Fill(row, Theme.Hover);
                var show = new Rect(28, y + 5, 22, 22);
                ui.DrawIcon(new Rect(show.x + 2, show.y + 2, 18, 18), visibleNow ? Icon.Eye : Icon.EyeOff, Widgets.C(visibleNow ? Theme.Text : Theme.Dim)); ui.Hint(show, visibleNow ? "Hide this layer (also when applying)" : "Show this layer");
                                if (ui.Clicked(show)) { gestureOpen = false; GroupUndoPoint(name); gestureOpen = false; foreach (var p in pictures) p.visible = !visibleNow; for (int v = 0; v < 4; v++) underStale[v] = true; }
                var label = new Rect(58, y + 4, w - 62, 24);
                Widgets.Label(label, name + (moved ? "  • moved" : ""), visibleNow ? Theme.Text : Theme.Dim);                 ui.Hint(label, "Select " + name + " to move, resize or turn it.");
                if (ui.Clicked(row)) SelectGroup(name);
            }
            return y;
        }

        // Where the layer's paint actually is on each side: the centre and size of its painted pixels, in metres.
    }
}
