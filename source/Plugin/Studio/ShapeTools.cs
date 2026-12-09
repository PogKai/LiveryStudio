using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Free-form shapes: drawing corner by corner, editing the corners of any shape, and the shape picker.
    public sealed partial class Paint3D
    {
        static bool IsFree(PaintObject o) { return o != null && o.kind == ObjKind.Shape && o.shape == ShapeGeometry.Custom; }

        // A mirrored copy of a shape is a true mirror image. Text and pictures stay readable.
        float MirroredRotation(int fromView, float rotation, int toView, Vector3 normal, bool stampCopy = false)
        {
            if (LegacyMirror(normal)) return stampCopy ? -rotation : rotation;
            var a = frames[fromView]; var b = frames[toView];
            return ObjectTransform.Wrap(Symmetry.RotationFor(Symmetry.Reflect(Symmetry.PictureUp(a.right, a.up, rotation), normal), b.right, b.up));
        }
        // Whether a stamped copy has to be flipped, as well as turned, to be a mirror image.
        bool StampFlips(int fromView, float rotation, int toView, Vector3 normal)
        {
            if (LegacyMirror(normal)) return true;
            var a = frames[fromView]; var b = frames[toView];
            var right = Symmetry.Reflect(Symmetry.PictureUp(a.right, a.up, rotation - 90), normal);
            return Vector3.Dot(right, Symmetry.PictureUp(b.right, b.up, MirroredRotation(fromView, rotation, toView, normal, true) - 90)) < 0;
        }
        void Mirrorize(PaintObject copy, PaintObject from)
        {
            var normal = GroupDirection(from);
            if (from.wrap != null && from.wrap.part != null && copy.wrap != null && copy.wrap.part != null)
            {
                var up = WrappedImageUp(from.wrap, from.world, from.view, from.rotation);
                copy.rotation = WrappedImageAngle(copy.wrap, copy.world, copy.view, Symmetry.Reflect(up, normal));
                if (from.kind != ObjKind.Image) return;
                var side = Symmetry.Reflect(WrappedImageUp(from.wrap, from.world, from.view, from.rotation - 90), normal);
                MirrorPicture(copy, from, Vector3.Dot(side, WrappedImageUp(copy.wrap, copy.world, copy.view, copy.rotation - 90)) < 0);
                return;
            }
            if (LegacyMirror(normal))
            {
                copy.rotation = from.rotation;
                if (from.kind == ObjKind.Image)
                {
                    if (from.mirrorArt) copy.rotation = ObjectTransform.Wrap(-from.rotation);
                    MirrorPicture(copy, from, true);
                }
                if (from.kind != ObjKind.Shape) return;
                copy.rotation = ObjectTransform.Wrap(-from.rotation); copy.flipH = !from.flipH; copy.cropL = from.cropR; copy.cropR = from.cropL; return;
            }
            copy.rotation = MirroredRotation(from.view, from.rotation, copy.view, normal);
            if (from.kind == ObjKind.Text) return;
            var a = frames[from.view]; var b = frames[copy.view];
            var right = Symmetry.Reflect(Symmetry.PictureUp(a.right, a.up, from.rotation - 90), normal);
            bool flipped = Vector3.Dot(right, Symmetry.PictureUp(b.right, b.up, copy.rotation - 90)) < 0;
            if (from.kind == ObjKind.Image) { MirrorPicture(copy, from, flipped); return; }
            copy.flipH = from.flipH != flipped; copy.cropL = flipped ? from.cropR : from.cropL; copy.cropR = flipped ? from.cropL : from.cropR;
        }
        // With "mirror picture" on, the partner shows a true mirror image. Otherwise both read the same way.
        static void MirrorPicture(PaintObject copy, PaintObject from, bool handednessFlips)
        {
            bool turnOver = from.mirrorArt && handednessFlips;
            copy.reflected = from.reflected != turnOver;
            copy.cropL = turnOver ? from.cropR : from.cropL; copy.cropR = turnOver ? from.cropL : from.cropR;
        }

        void SetMirrorArt(PaintObject o, bool on)
        {
            if (IsTemplate(o)) { o.mirrorArt = on; return; }
            ObjectUndoPoint(); MarkObject(o);
            o.mirrorArt = on;
            if (!on) o.reflected = false;
            MarkObject(o); SyncPair(o);
            status = on ? "The other side now shows a mirror image." : "Both sides read the same way.";
        }

        void SetPaintBehind(PaintObject o, bool on)
        {
            if (IsTemplate(o)) { o.paintBehind = on; return; }
            ObjectUndoPoint(); o.paintBehind = on; MarkObject(o); SyncPair(o);
            status = on ? "Covered wings and fins behind it take this paint too." : "It now lands only on the surface you see.";
        }

        // Puts an unlinked object (pasted, unlinked or placed without symmetry) back under symmetry.
        void LinkCopies(PaintObject o)
        {
            if (Twins(o).Count > 0) return;
            ObjectUndoPoint();
            if (!RadialOn && AdoptCopy(o, .05f)) return;
            bool was = mirror; mirror = true;
            string problem = AddCopies(o, CentreOf(o));
            if (problem != null) mirror = was;
            else status = RadialOn ? "Radial copies added." : "Mirrored copy added.";
            Debug.Log("[Studio] add symmetry to " + o.name + ": " + (problem ?? "done"));
        }

        // The same picture, even when each side was saved as its own file.
        static bool SamePicture(PaintObject a, PaintObject b)
        {
            if (a.path == b.path) return true;
            if (a.kind != ObjKind.Image || a.src == null || b.src == null || a.sw != b.sw || a.sh != b.sh || a.src.Length != b.src.Length) return false;
            for (int i = 0; i < a.src.Length; i += 7) if (a.src[i].a != b.src[i].a || a.src[i].a != 0 && (a.src[i].r != b.src[i].r || a.src[i].g != b.src[i].g || a.src[i].b != b.src[i].b)) return false;
            return true;
        }

        // An unlinked copy already sitting at the mirrored spot is linked again instead of stacking another on it.
        bool AdoptCopy(PaintObject o, float within)
        {
            RememberSymmetry(o, false);
            var spot = MirrorPoint(CentreOf(o).point, o);
            foreach (var q in paintObjects)
            {
                if (q == o || Twins(q).Count > 0 || q.kind != o.kind || (q.wrap == null) != (o.wrap == null) ||
                    !SamePicture(o, q) || q.text != o.text || q.shape != o.shape || q.points != o.points && (q.points == null || o.points == null || q.points.Length != o.points.Length) ||
                    Mathf.Abs(q.widthM - o.widthM) > .01f || Mathf.Abs(q.heightM - o.heightM) > .01f ||
                    (CentreOf(q).point - spot).sqrMagnitude > within * within) continue;
                q.pairId = o.id; o.pairId = q.id;
                q.hasSymmetry = o.hasSymmetry; q.symPivot = o.symPivot; q.symDirection = o.symDirection;
                o.awaitsCopy = q.awaitsCopy = false;
                status = "Linked with the matching copy on the other side.";
                return true;
            }
            return false;
        }

        // Every linked copy becomes its own object, looking and sitting as it did.
        void Unlink(PaintObject o)
        {
            var group = Twins(o);
            if (group.Count == 0) return;
            ObjectUndoPoint();
            group.Add(o);
            foreach (var member in group)
            {
                member.pairId = member.ring = member.slot = member.slots = 0;
                member.mirrorArt = member.kind == ObjKind.Image; member.awaitsCopy = false;
                member.hasSymmetry = false; member.symPivot = member.symDirection = Vector3.zero;
            }
            status = "Unlinked. Each copy now moves and changes on its own.";
        }

        Vector3 MirrorPoint(Vector3 world, PaintObject owner = null)
        {
            var pivot = owner == null ? MirrorPivot : GroupPivot(owner);
            return pivot + Symmetry.Reflect(world - pivot, owner == null ? MirrorNormal : GroupDirection(owner));
        }

        // ---------- drawing a new shape ----------
        readonly List<P2> freePoints = new List<P2>(); // metres on the first corner's view plane, relative to that corner
        Pick freeStart; bool freeHeld; float lastFreeClick; Vector2 lastFreeMouse, freePointer;
        const float CloseRadius = 11;

        Vector3 FreeWorld(P2 p) { var f = frames[freeStart.view]; return freeStart.point + f.right * p.x + f.up * p.y; }
        Vector2 FreeScreen(P2 p, Rect view) { Vector2 s; ToScreen(FreeWorld(p), view, out s); return s; }

        void CancelFree() { freePoints.Clear(); freeHeld = false; }
        void RemoveFreePoint() { if (freePoints.Count > 0) freePoints.RemoveAt(freePoints.Count - 1); freeHeld = false; lastFreeClick = 0; // the next click is not a double-click
            status = freePoints.Count == 0 ? "Shape cancelled." : "Removed the last corner."; }

        void FreeDown(Vector2 mouse, Vector2 normalised, Rect view, bool shift)
        {
            bool twice = Time.realtimeSinceStartup - lastFreeClick < .35f && (mouse - lastFreeMouse).magnitude < 6;
            lastFreeClick = Time.realtimeSinceStartup; lastFreeMouse = mouse;
            if (freePoints.Count == 0)
            {
                Pick p; if (!Raycast(ViewRay(normalised), out p)) { status = "Place the first corner on the aircraft."; return; }
                freeStart = p; freePoints.Add(new P2(0, 0)); status = "Click to add corners. Click the first corner, double-click or press Enter to finish.";
                return;
            }
            if (twice || (freePoints.Count >= 3 && (FreeScreen(freePoints[0], view) - mouse).magnitude <= CloseRadius)) { FinishFree(); return; }
            if (freePoints.Count >= FreeShape.MaxPoints) { status = "A shape can have " + FreeShape.MaxPoints + " corners. Press Enter to finish."; return; }
            P2 at; if (!PlanePoint(freeStart.view, freeStart.point, normalised, out at)) return;
            if (shift) at = FreeShape.Snap(freePoints[freePoints.Count - 1], at);
            freePoints.Add(at); freeHeld = true;
        }
        void FreeDrag(Vector2 normalised, bool shift)
        {
            if (!freeHeld || freePoints.Count < 2) return;
            P2 at; if (!PlanePoint(freeStart.view, freeStart.point, normalised, out at)) return;
            freePoints[freePoints.Count - 1] = shift ? FreeShape.Snap(freePoints[freePoints.Count - 2], at) : at;
        }

        void FinishFree()
        {
            freeHeld = false;
            if (freePoints.Count < 3) { status = "A shape needs at least three corners."; return; }
            float width, height; P2 centre; var stored = FreeShape.Fit(freePoints, out width, out height, out centre);
            if (width > ObjectTransform.MaxSize || height > ObjectTransform.MaxSize) { status = "That shape is larger than " + ObjectTransform.MaxSize + " m."; return; }
            creating = ObjKind.Shape;
            var o = templates[(int)ObjKind.Shape].Copy(); o.id = nextObjectId++; o.pairId = 0; o.shape = ShapeGeometry.Custom; o.points = stored; o.src = null;
            o.view = freeStart.view; o.normal = freeStart.normal; o.rotation = 0; o.flipH = o.flipV = false; o.cropL = o.cropR = o.cropT = o.cropB = 0;
            o.mat = CurrentMaterial(); o.lockAspect = false; o.renamed = false; o.widthM = width; o.heightM = height;
            SetCentre(o, FreeWorld(centre));
            if (!RenderShape(o)) return;
            o.name = DefaultName(o);
            ObjectUndoPoint(); paintObjects.Add(o); selected = o; MarkObject(o);
            if (RadialOn) AddRadialCopies(o);
            else if (mirror)
            {
                RememberSymmetry(o, false);
                var q = o.Copy(); q.id = nextObjectId++; q.pairId = o.id;
                Pick reflected; var pick = new Pick { point = o.world, normal = o.normal, view = o.view };
                if (RaycastMirror(pick, out reflected, o))
                {
                    o.pairId = q.id; q.view = reflected.view; q.normal = reflected.normal;
                    Mirrorize(q, o); SetCentre(q, MirrorPoint(o.world, o)); paintObjects.Add(q); MarkObject(q);
                }
            }
            RememberColour(o.fill); freePoints.Clear();
            SetTool(Tool.Select); selected = o; status = "Shape created. Press Edit points to change its corners.";
            Debug.Log("[Studio] free-form shape: " + FreeShape.Count(o.points) + " corners, " + width.ToString("0.00") + " x " + height.ToString("0.00") + " m");
        }

        // ---------- editing corners ----------
        int pointEdit; // id of the object whose corners are being edited, 0 for none
        int vertexDrag = -1, vertexPicked = -1; bool vertexMoved; Vector3 vertexOrigin; List<P2> vertexStart; P2 vertexGrab; PaintObject pointRender;

        bool PointMode { get { return tool == Tool.Select && selected != null && selected.id == pointEdit && IsFree(selected); } }
        void LeavePointMode() { pointEdit = 0; vertexDrag = -1; vertexPicked = -1; }

        // Turns any shape into editable corners without changing how it looks.
        void EditPoints(PaintObject o)
        {
            if (o == null || o.kind != ObjKind.Shape) return;
            SetTool(Tool.Select); selected = o;
            if (o.wrap != null) ChangeImageFit(o, ImageSurface.Flat); // corners are edited on a flat plane
            if (!IsFree(o) || o.flipH || o.flipV || o.cropL + o.cropR + o.cropT + o.cropB > 0)
            {
                gestureOpen = false;
                Edit(o, () =>
                {
                    var corners = IsFree(o) ? (float[])o.points.Clone() : FreeShape.FromPreset(o.shape);
                    for (int i = 0; i < corners.Length; i += 2) { if (o.flipH) corners[i] = 1 - corners[i]; if (o.flipV) corners[i + 1] = 1 - corners[i + 1]; }
                    o.points = corners; o.shape = ShapeGeometry.Custom; o.flipH = o.flipV = false; o.cropL = o.cropR = o.cropT = o.cropB = 0; o.lockAspect = false;
                });
                o.src = null; MarkObject(o); RenderShape(o); if (!o.renamed) o.name = DefaultName(o); MarkObject(o); SyncPair(o); gestureOpen = false;
            }
            pointEdit = o.id; vertexPicked = -1; status = "Drag a corner. Drag a small diamond to add one. Alt-click or Delete removes. Enter when done.";
        }

        P2[] Corners(PaintObject o) { return FreeShape.Locals(o.points, o.widthM, o.heightM); }
        Vector2 LocalScreen(PaintObject o, P2 local, Rect view) { Vector2 s; ToScreen(LocalToWorld(o, new Vector2(local.x, local.y)), view, out s); return s; }
        static P2 Middle(P2 a, P2 b) { return (a + b) * .5f; }

        // True when the press landed on a corner or an edge diamond.
        bool PointDown(Vector2 mouse, Vector2 normalised, Rect view, bool remove)
        {
            if (!PointMode) return false;
            var o = selected; var corners = Corners(o); int best = -1; float distance = CloseRadius;
            for (int i = 0; i < corners.Length; i++) { float d = (LocalScreen(o, corners[i], view) - mouse).magnitude; if (d < distance) { distance = d; best = i; } }
            if (best >= 0)
            {
                if (remove) { RemoveCorner(best); return true; }
                BeginVertex(o, new List<P2>(corners), best, normalised, false); return true;
            }
            for (int i = 0; i < corners.Length; i++)
            {
                P2 middle = Middle(corners[i], corners[(i + 1) % corners.Length]);
                if ((LocalScreen(o, middle, view) - mouse).magnitude < CloseRadius - 2 && corners.Length < FreeShape.MaxPoints)
                {
                    BeginVertex(o, FreeShape.Inserted(corners, i, middle), i + 1, normalised, true); return true;
                }
            }
            LeavePointMode(); return false;
        }
        void BeginVertex(PaintObject o, List<P2> corners, int index, Vector2 normalised, bool added)
        {
            P2 press; if (!PlanePoint(o.view, o.world, normalised, out press)) return;
            vertexOrigin = o.world; vertexStart = corners; vertexDrag = vertexPicked = index; vertexMoved = false;
            vertexGrab = ObjectTransform.Rotate(press, -o.rotation) - corners[index];
            if (added) { ObjectUndoPoint(); vertexMoved = true; ApplyCorners(selected, corners, vertexOrigin); }
        }
        void DragVertex(Vector2 normalised, bool shift)
        {
            var o = selected; P2 pointer; if (vertexDrag < 0 || o == null || !PlanePoint(o.view, vertexOrigin, normalised, out pointer)) return;
            P2 target = ObjectTransform.Rotate(pointer, -o.rotation) - vertexGrab;
            if (shift) target = FreeShape.Snap(vertexStart[(vertexDrag + vertexStart.Count - 1) % vertexStart.Count], target);
            if (!vertexMoved) { if ((target - vertexStart[vertexDrag]).Length < .005f) return; ObjectUndoPoint(); vertexMoved = true; o = selected; }
            var corners = new List<P2>(vertexStart); corners[vertexDrag] = target; ApplyCorners(o, corners, vertexOrigin);
        }
        // corners are in metres relative to the centre the object had at 'origin'
        void ApplyCorners(PaintObject o, List<P2> corners, Vector3 origin)
        {
            float width, height; P2 centre; var stored = FreeShape.Fit(corners, out width, out height, out centre);
            if (width > ObjectTransform.MaxSize || height > ObjectTransform.MaxSize) return;
            MarkObject(o); o.points = stored; o.widthM = width; o.heightM = height;
            P2 moved = ObjectTransform.Rotate(centre, o.rotation); var f = frames[o.view];
            SetCentre(o, origin + f.right * moved.x + f.up * moved.y);
            pointRender = o; Touch(); // redrawn once per frame
        }
        void RenderPoints()
        {
            if (pointRender == null) return;
            var o = pointRender; pointRender = null; if (!paintObjects.Contains(o)) return;
            MarkObject(o); RenderShape(o); MarkObject(o);
            if (o.ring != 0) { SyncPair(o); MoveRing(o); return; }
            var q = Pair(o); if (q == null) return;
            SyncPair(o); q = Pair(o); MarkObject(q); SetCentre(q, MirrorPoint(o.world, o)); MarkObject(q);
        }
        void EndVertex() { if (vertexDrag < 0) return; vertexDrag = -1; pointRender = selected; RenderPoints(); }
        void RemoveCorner(int index)
        {
            var o = selected; if (!PointMode || o == null || index < 0 || index >= FreeShape.Count(o.points)) return;
            if (FreeShape.Count(o.points) <= 3) { status = "A shape needs at least three corners."; return; }
            var corners = FreeShape.Removed(Corners(o), index);
            ObjectUndoPoint(); ApplyCorners(selected, corners, o.world); RenderPoints(); vertexPicked = -1; status = "Corner removed.";
        }

        // ---------- overlays ----------
        static void Dot(Vector2 at, float half, Color fill)
        {
            Widgets.Fill(new Rect(at.x - half - 1, at.y - half - 1, half * 2 + 2, half * 2 + 2), Color.black);
            Widgets.Fill(new Rect(at.x - half, at.y - half, half * 2, half * 2), fill);
        }
        void DrawFreeOverlay(Rect view)
        {
            if (tool != Tool.FreeShape || freePoints.Count == 0) return;
            var edge = new Color(1f, .85f, .2f, .95f); Vector2 first = FreeScreen(freePoints[0], view), last = first;
            for (int i = 1; i < freePoints.Count; i++) { Vector2 next = FreeScreen(freePoints[i], view); Line(last, next, edge, 2); last = next; }
            if (!freeHeld && view.Contains(freePointer)) { Line(last, freePointer, new Color(1, 1, 1, .6f), 1); if (freePoints.Count >= 2) Line(freePointer, first, new Color(1, 1, 1, .25f), 1); }
            for (int i = 0; i < freePoints.Count; i++) Dot(FreeScreen(freePoints[i], view), 3.5f, Color.white);
            if (freePoints.Count >= 3) Dot(first, (first - freePointer).magnitude <= CloseRadius ? 7 : 5, new Color(.3f, 1f, .5f));
        }
        void DrawPointOverlay(Rect view)
        {
            if (!PointMode) return;
            var o = selected; var corners = Corners(o);
            for (int i = 0; i < corners.Length; i++) Line(LocalScreen(o, corners[i], view), LocalScreen(o, corners[(i + 1) % corners.Length], view), new Color(.3f, .8f, 1f, .95f), 2);
            for (int i = 0; i < corners.Length; i++) Dot(LocalScreen(o, Middle(corners[i], corners[(i + 1) % corners.Length]), view), 2.5f, new Color(.3f, .8f, 1f));
            for (int i = 0; i < corners.Length; i++) Dot(LocalScreen(o, corners[i], view), 4.5f, i == vertexPicked ? new Color(.3f, 1f, .5f) : Color.white);
        }

        // ---------- shape picker ----------
        bool shapesOpen;
        Rect ShapePickerRect() { return new Rect(130, StudioLayout.TopBar + StudioLayout.OptionsBar - 2, 8 * 40 + 12, ((ShapeNames.Length + 7) / 8) * 40 + 12); }
        void DrawShapePicker()
        {
            if (!shapesOpen) return;
            if (tool != Tool.Shape && tool != Tool.Line && tool != Tool.FreeShape) { shapesOpen = false; return; }
            var r = ShapePickerRect(); Widgets.Fill(r, Theme.Header); Widgets.Outline(r, Widgets.C(Theme.Hover));
            var current = tool == Tool.Shape ? templates[(int)ObjKind.Shape].shape : -1;
            for (int i = 0; i < ShapeNames.Length; i++)
            {
                if (!ui.ShapeButton(new Rect(r.x + 8 + (i % 8) * 40, r.y + 8 + (i / 8) * 40, 36, 36), i, ShapeNames[i], current == i)) continue;
                shapesOpen = false; SetTool(Tool.Shape); templates[(int)ObjKind.Shape].shape = i; status = ShapeNames[i] + ": click the aircraft to place it.";
            }
        }

        // The shape tool's options: the picker, free-form and line.
        float ShapeTools(float x, float y)
        {
            int shape = templates[(int)ObjKind.Shape].shape;
            var picker = new Rect(x, y, 170, 28); bool over = ui.Over(picker);
            Widgets.Fill(picker, tool == Tool.Shape ? Theme.Accent : over ? Theme.Hover : Theme.Button);
            ui.DrawShapeIcon(new Rect(x + 6, y + 5, 18, 18), shape, Widgets.C(Theme.Text));
            Widgets.Label(new Rect(x + 30, y, 118, 28), ShapeNames[Mathf.Clamp(shape, 0, ShapeNames.Length - 1)], Theme.Text, 12);
            ui.DrawIcon(new Rect(x + 150, y + 6, 16, 16), Icon.ChevronDown, Widgets.C(Theme.Text));
            ui.Hint(picker, "Choose a shape (" + ShapeNames.Length + " to pick from)");
            if (ui.Clicked(picker)) { if (tool != Tool.Shape) SetTool(Tool.Shape); shapesOpen = !shapesOpen; }
            x += 178;
            if (ui.IconButton(new Rect(x, y, 28, 28), Icon.FreeShape, Shortcuts.Tip("Free-form shape", Command.FreeShape) + ": click each corner", tool == Tool.FreeShape)) SetTool(Tool.FreeShape); x += 32;
            if (ui.IconButton(new Rect(x, y, 28, 28), Icon.Line, Shortcuts.Tip("Line", Command.Line), tool == Tool.Line)) SetTool(Tool.Line);
            return x + 44;
        }

    }
}
