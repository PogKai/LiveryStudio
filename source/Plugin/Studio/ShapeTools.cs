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

        // Repeat: drag from the selected object to where the row ends; the row then follows that object as one. See docs/design-notes.md, "Repeat".
        int repeatCount = 5, repeatRows = 1;
        const int MaxRepeat = 100, MaxRepeatRows = 20;
        bool repeatArmed, repeatDrag, repeatStarted; float repeatFilledAt; Vector2 repeatSpan; Vector3 repeatEye, repeatCentre, repeatRight, repeatUp, repeatFacing;
        readonly Dictionary<int, PaintObject> rowSeen = new Dictionary<int, PaintObject>();
        static readonly System.Reflection.FieldInfo[] objectFields = typeof(PaintObject).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);

        PaintObject ObjectById(int id) { foreach (var q in paintObjects) if (q.id == id) return q; return null; }
        static void ClearRow(PaintObject o) { o.rowOf = o.rowCount = 0; o.rowRows = 1; }
        static void KeepRow(PaintObject into, PaintObject from) { into.rowOf = from.rowOf; into.rowCount = from.rowCount; into.rowRows = from.rowRows; into.rowSpan = from.rowSpan; into.rowEye = from.rowEye; into.rowRight = from.rowRight; into.rowUp = from.rowUp; }
        // The copies of a row on its own side, and with their mirrored partners.
        List<PaintObject> RowCopies(PaintObject o, bool partners) { var list = new List<PaintObject>(); foreach (var q in paintObjects) if (q.rowOf == o.id || partners && q.rowOf == -o.id) list.Add(q); return list; }
        void RemoveRow(PaintObject o) { foreach (var q in RowCopies(o, true)) { MarkObject(q); paintObjects.Remove(q); } }

        // The span is measured on screen: metres right and up of the object's centre in the camera's plane, as the view stood when the drag began.
        void RepeatAim(PaintObject o) { var t = cam.transform; repeatEye = t.position; repeatRight = t.right; repeatUp = t.up; repeatFacing = t.forward; repeatCentre = CentreOf(o).point + Shift; }
        bool RepeatSpanAt(Vector2 norm, out Vector2 span)
        {
            span = Vector2.zero; Ray ray = ViewRay(norm);
            float towards = Vector3.Dot(ray.direction, repeatFacing); if (towards < .05f) return false;
            Vector3 d = ray.origin + ray.direction * (Vector3.Dot(repeatCentre - ray.origin, repeatFacing) / towards) - repeatCentre;
            span = new Vector2(Vector3.Dot(d, repeatRight), Vector3.Dot(d, repeatUp));
            return true;
        }
        // One row runs straight from the object to the end point; more rows fill the box between them.
        static List<Vector2> RepeatOffsets(Vector2 span, int count, int rows)
        {
            var list = new List<Vector2>(); count = Mathf.Clamp(count, 1, MaxRepeat); rows = Mathf.Clamp(rows, 1, MaxRepeatRows);
            if (rows == 1) { for (int i = 1; i < count; i++) list.Add(span * (i / (float)(count - 1))); return list; }
            for (int j = 0; j < rows; j++) for (int i = 0; i < count; i++)
                if (i + j > 0) list.Add(new Vector2(count > 1 ? span.x * i / (count - 1) : 0, span.y * j / (rows - 1)));
            return list;
        }
        // Gives the object a row from the drag just made.
        void RepeatFill(PaintObject o, Vector2 span, int count, int rows, bool again = false)
        {
            if (o == null) return;
            if (o.ring != 0) { Warn("Unlink the radial copies before repeating."); return; }
            var partner = Pair(o); if (o.reflected && partner != null) { o = partner; selected = o; }
            if (!again) ObjectUndoPoint();
            MarkObject(o); o.rowOf = 0; o.rowCount = Mathf.Clamp(count, 2, MaxRepeat); o.rowRows = Mathf.Clamp(rows, 1, MaxRepeatRows); o.rowSpan = span;
            o.rowEye = repeatEye - repeatCentre; o.rowRight = repeatRight; o.rowUp = repeatUp;
            RowFill(o, true);
        }
        // Rebuilds a row's copies from its first object. Each is placed where a ray from the remembered viewpoint meets the craft, like a fresh click there.
        void RowFill(PaintObject o, bool say)
        {
            var offsets = RepeatOffsets(o.rowSpan, o.rowCount, o.rowRows);
            float step = float.MaxValue; foreach (var at in offsets) if (at.sqrMagnitude > 1e-6f) step = Mathf.Min(step, at.magnitude);
            Vector3 centre = CentreOf(o).point + Shift, eye = centre + o.rowEye;
            var old = RowCopies(o, false); bool paired = Pair(o) != null;
            foreach (var q in RowCopies(o, true)) if (q.rowOf < 0) { MarkObject(q); paintObjects.Remove(q); }
            var taken = new List<Vector3> { centre - Shift }; int made = 0, unpaired = 0;
            foreach (var at in offsets)
            {
                if (!Raycast(new Ray(eye, centre + o.rowRight * at.x + o.rowUp * at.y - eye), out Pick hit)) continue;
                var c = o.Copy(); ClearRow(c); c.rowOf = o.id; c.pairId = 0; c.awaitsCopy = false;
                // off the first object's surface, a face seen almost edge-on (a wing top from the side) would only smear the copy
                if (!PlaceOnShell(c, o, hit) && (Vector3.Dot(hit.normal, (eye - hit.point - Shift).normalized) < .3f || !PlaceLike(c, o, hit, true))) continue;
                Vector3 at3 = CentreOf(c).point; bool free = true;
                foreach (var used in taken) if ((used - at3).sqrMagnitude < .0625f * step * step) { free = false; break; }
                if (!free) continue;
                taken.Add(at3);
                // an existing copy keeps its place in the list, so nothing is taken away and put back
                if (made < old.Count) { var was = old[made]; MarkObject(was); c.id = was.id; paintObjects[paintObjects.IndexOf(was)] = c; }
                else { c.id = nextObjectId++; paintObjects.Add(c); }
                MarkObject(c); made++;
                if (paired) { if (AddMirrorObject(c, CentreOf(c)) != null) unpaired++; else { var twin = Pair(c); if (twin != null) { ClearRow(twin); twin.rowOf = -o.id; } } }
            }
            for (int i = made; i < old.Count; i++) { MarkObject(old[i]); paintObjects.Remove(old[i]); }
            rowSeen[o.id] = o.Copy();
            if (!say) return;
            int asked = offsets.Count + 1;
            status = (made + 1) + " in the row" + (made + 1 < asked ? " (" + (asked - made - 1) + " did not fit the surface)" : "") + (unpaired > 0 ? "; " + unpaired + " without a mirrored partner" : "") + ". Move or resize the first one and the row follows.";
        }
        // Puts a copy on the first object's own wrapped surface, at the pick, so the whole row shares one surface and one direction.
        bool PlaceOnShell(PaintObject c, PaintObject like, Pick hit)
        {
            if (like.wrap?.part == null || hit.clone == null) return false;
            var wing = like.wrapAcross ? like.wing : default(WingFloor);
            for (int pass = 0; pass < 2; pass++)
            {
                var map = MapImage(like.wrap, like.world, like.view, wing);
                if (!WrapCoordinates(like.wrap, true, map, hit, out float x, out float y) || !WrappedObjectPick(like.wrap, true, map, x, y, out Pick back) ||
                    (back.point - hit.point).sqrMagnitude > .04f) return false;
                c.view = like.view; c.world = like.world; c.normal = like.normal; c.uv = like.uv;
                c.wrap = like.wrap; c.wrapOffset = new Vector2(x, y); c.wrapAcross = true; c.wing = wing;
                if (pass == 1 || wing.On) return true;
                // a copy that lands on a wing takes that wing as its floor, and is measured again with it
                wing = FloorUnder(c); if (!wing.On) return true;
            }
            return true;
        }
        // Puts an object at a pick as a fresh click there would: wrapped where the surface allows, flat under Auto where it does not.
        bool PlaceLike(PaintObject c, PaintObject like, Pick hit, bool across)
        {
            var spot = default(WrapSpot);
            if (like.wrap != null) { if (!TryWrap(hit, like.surfaceFit == ImageSurface.Wrap, out spot) && like.surfaceFit == ImageSurface.Wrap) return false; if (spot.wrap != null) hit = spot.anchor; }
            c.view = hit.view; c.world = hit.point; c.normal = hit.normal; c.uv = hit.uv;
            if (like.wrap == null) return true;
            if (spot.wrap == null) { c.wrap = null; c.wrapOffset = Vector2.zero; c.wrapAcross = false; c.wing = default(WingFloor); return true; }
            // across parts, so a copy on a joint is not cut off at it
            c.wrap = spot.wrap; c.wrapOffset = spot.offset; c.wrapAcross = across || spot.fromWing;
            c.wing = spot.fromWing ? spot.wing : c.wrapAcross && c.wrap.part != null ? FloorUnder(c) : default(WingFloor);
            return true;
        }

        // ---------- the row's own box: one outline, dragged to move the row, its corners to scale it ----------
        int rowDrag; Rect rowView, rowBoxView; int rowRectFor; Vector2 rowPress, rowCentre; float rowWidth, rowHeight, rowTurn, rowAngleAtPress; Vector2 rowSpanAtPress; Vector3 rowRightAtPress, rowUpAtPress; bool rowMoved;
        // The box lies along the row: its axes on screen, the reach along each, and the handles drawn from them.
        Vector2 rowAlong = Vector2.right, rowDown = Vector2.up, rowLow, rowHigh, rowHandle; readonly Vector2[] rowQuad = new Vector2[4];
        Vector2 RowMid { get { return rowAlong * ((rowLow.x + rowHigh.x) * .5f) + rowDown * ((rowLow.y + rowHigh.y) * .5f); } }
        bool InRowBox(Vector2 p) { float a = Vector2.Dot(p, rowAlong), d = Vector2.Dot(p, rowDown); return a >= rowLow.x && a <= rowHigh.x && d >= rowLow.y && d <= rowHigh.y; }
        PaintObject RowFirst(PaintObject o)
        {
            if (o == null) return null;
            if (o.rowOf != 0) o = ObjectById(Mathf.Abs(o.rowOf));
            if (o != null && o.rowCount == 0) { var q = Pair(o); o = q != null && q.rowCount > 0 ? q : null; }
            return o;
        }
        bool RowBounds(PaintObject o, Rect view)
        {
            Vector3 first = CentreOf(o).point, right = cam.transform.right;
            // one row lies along its span; a block of rows along its own first axis
            Vector3 lie = o.rowRows > 1 ? o.rowRight : o.rowRight * o.rowSpan.x + o.rowUp * o.rowSpan.y;
            Vector2 along = Vector2.right;
            if (lie.sqrMagnitude > 1e-6f && ToScreen(first, view, out Vector2 from) && ToScreen(first + lie.normalized * .5f, view, out Vector2 to) && (to - from).sqrMagnitude > 1) along = (to - from).normalized;
            if (along.x < 0) along = -along;
            Vector2 down = new Vector2(-along.y, along.x); float tilt = Mathf.Atan2(-along.y, along.x);
            float a0 = float.MaxValue, d0 = float.MaxValue, a1 = float.MinValue, d1 = float.MinValue; int seen = 0;
            var members = RowCopies(o, false); members.Add(o);
            foreach (var m in members)
            {
                // each member's size is laid out facing the camera round its centre: its own handles can hide behind the hull
                Vector3 centre = CentreOf(m).point;
                if (!ToScreen(centre, view, out Vector2 p) || !ToScreen(centre + right * .5f, view, out Vector2 q)) continue;
                float perMetre = (q - p).magnitude * 2, hw = m.widthM * .5f * perMetre, hh = m.heightM * .5f * perMetre, turn = m.rotation * Mathf.Deg2Rad - tilt;
                float c = Mathf.Abs(Mathf.Cos(turn)), sn = Mathf.Abs(Mathf.Sin(turn)), reachAlong = hw * c + hh * sn, reachDown = hw * sn + hh * c;
                float a = Vector2.Dot(p, along), d = Vector2.Dot(p, down);
                a0 = Mathf.Min(a0, a - reachAlong); a1 = Mathf.Max(a1, a + reachAlong); d0 = Mathf.Min(d0, d - reachDown); d1 = Mathf.Max(d1, d + reachDown); seen++;
            }
            if (seen == 0) return false;
            rowAlong = along; rowDown = down; rowLow = new Vector2(a0 - 4, d0 - 4); rowHigh = new Vector2(a1 + 4, d1 + 4);
            rowQuad[0] = along * rowLow.x + down * rowLow.y; rowQuad[1] = along * rowHigh.x + down * rowLow.y;
            rowQuad[2] = along * rowHigh.x + down * rowHigh.y; rowQuad[3] = along * rowLow.x + down * rowHigh.y;
            rowHandle = (rowQuad[0] + rowQuad[1]) * .5f - down * 26;
            return true;
        }
        void DrawRowBox(PaintObject o, Rect view)
        {
            if (Event.current.type != EventType.Repaint) return;
            rowRectFor = 0; rowBoxView = view; if (!RowBounds(o, view)) return; rowRectFor = o.id;
            var gold = new Color(1f, .85f, .2f, .95f);
            for (int i = 0; i < 4; i++) Line(rowQuad[i], rowQuad[(i + 1) % 4], gold, 2);
            Line((rowQuad[0] + rowQuad[1]) * .5f, rowHandle, gold, 2);
            foreach (var corner in rowQuad) { Widgets.Fill(new Rect(corner.x - 6, corner.y - 6, 12, 12), Color.black); Widgets.Fill(new Rect(corner.x - 5, corner.y - 5, 10, 10), Color.white); }
            Widgets.Fill(new Rect(rowHandle.x - 7, rowHandle.y - 7, 14, 14), Color.black); Widgets.Fill(new Rect(rowHandle.x - 6, rowHandle.y - 6, 12, 12), new Color(.3f, 1f, .45f));
        }
        // 1 moves the row, 2 scales it, 3 turns it about its first object.
        bool RowDown(Vector2 mouse, Vector2 norm, Rect view)
        {
            if (tool != Tool.Select || PointMode) return false;
            var o = selected != null && selected.rowCount > 0 && rowRectFor == selected.id ? selected : null; int mode = 0;
            if (o != null) { if ((rowHandle - mouse).sqrMagnitude < 169) mode = 3; else foreach (var corner in rowQuad) if ((corner - mouse).sqrMagnitude < 144) mode = 2; if (mode == 0 && InRowBox(mouse)) mode = 1; }
            if (mode == 0)
            {
                // a click on any image of a row takes the whole row
                if (!Raycast(ViewRay(norm), out Pick p)) return false;
                o = RowFirst(HitObject(p)); if (o == null) return false;
                mode = 1;
            }
            selected = o; group = null; rowView = view; rowPress = mouse; rowMoved = false;
            if (!ToScreen(CentreOf(o).point, view, out rowCentre)) return true;
            rowWidth = o.widthM; rowHeight = o.heightM; rowSpanAtPress = o.rowSpan; rowRightAtPress = o.rowRight; rowUpAtPress = o.rowUp; rowTurn = o.rotation; rowAngleAtPress = Mathf.Atan2(mouse.y - rowCentre.y, mouse.x - rowCentre.x) * Mathf.Rad2Deg; rowDrag = mode;
            return true;
        }
        void RowDragTo(Vector2 mouse)
        {
            var o = selected; if (o == null || o.rowCount == 0) { rowDrag = 0; return; }
            if (!rowMoved) { if ((mouse - rowPress).sqrMagnitude < 9) return; ObjectUndoPoint(); rowMoved = true; }
            if (rowDrag == 2)
            {
                float k = Mathf.Clamp((mouse - rowCentre).magnitude / Mathf.Max(1, (rowPress - rowCentre).magnitude), .1f, 10);
                MarkObject(o); o.widthM = Mathf.Clamp(rowWidth * k, ObjectTransform.MinSize, ObjectTransform.MaxSize); o.heightM = Mathf.Clamp(rowHeight * k, ObjectTransform.MinSize, ObjectTransform.MaxSize);
                o.rowSpan = rowSpanAtPress * (o.widthM / rowWidth); MarkObject(o); SyncPair(o);
                return;
            }
            if (rowDrag == 3)
            {
                // the screen's y runs down, so a clockwise drag is a negative turn
                float turned = -Mathf.DeltaAngle(rowAngleAtPress, Mathf.Atan2(mouse.y - rowCentre.y, mouse.x - rowCentre.x) * Mathf.Rad2Deg);
                if (Event.current != null && Event.current.shift) turned = Mathf.Round(turned / 15f) * 15f;
                float c = Mathf.Cos(turned * Mathf.Deg2Rad), sn = Mathf.Sin(turned * Mathf.Deg2Rad);
                MarkObject(o); o.rotation = Mathf.DeltaAngle(0, rowTurn + turned);
                // the row's own axes turn, so a block of rows turns whole
                o.rowRight = rowRightAtPress * c + rowUpAtPress * sn; o.rowUp = rowUpAtPress * c - rowRightAtPress * sn; MarkObject(o); SyncPair(o);
                return;
            }
            Vector2 at = rowCentre + (mouse - rowPress);
            if (!Raycast(ViewRay(new Vector2((at.x - rowView.x) / rowView.width, 1 - (at.y - rowView.y) / rowView.height)), out Pick hit)) return;
            var moved = o.Copy(); if (!PlaceLike(moved, o, hit, o.wrapAcross)) return;
            var partner = Pair(o); if (partner != null) { MarkObject(partner); paintObjects.Remove(partner); }
            MarkObject(o); moved.pairId = 0; paintObjects[paintObjects.IndexOf(o)] = moved; selected = moved; MarkObject(moved);
            if (partner != null) AddMirrorObject(moved, CentreOf(moved));
        }

        static bool SameObject(PaintObject a, PaintObject b) { foreach (var field in objectFields) if (!Equals(field.GetValue(a), field.GetValue(b))) return false; return true; }
        // Keeps every row in step with its first object, and sends a click on a copy to that object.
        void RowWatch()
        {
            if (repeatDrag) return;
            if (selected != null && selected.rowOf != 0) { var first = ObjectById(Mathf.Abs(selected.rowOf)); if (first != null && first.rowCount > 0) selected = first; }
            if (Time.realtimeSinceStartup - repeatFilledAt < .05f) return;
            PaintObject changed = null;
            foreach (var o in paintObjects) if (o.rowCount > 0 && !(rowSeen.TryGetValue(o.id, out var seen) && SameObject(o, seen))) { changed = o; break; }
            if (changed == null) return;
            RowFill(changed, false); repeatFilledAt = Time.realtimeSinceStartup;
        }
        void SetRowSize(PaintObject o, int count, int rows)
        {
            if (o == null || o.rowCount == 0) return;
            Edit(o, () => { o.rowCount = Mathf.Clamp(count, 2, MaxRepeat); o.rowRows = Mathf.Clamp(rows, 1, MaxRepeatRows); }); RowFill(o, true);
        }
        void SplitRow(PaintObject o)
        {
            if (o == null || o.rowCount == 0) return; ObjectUndoPoint();
            foreach (var q in RowCopies(o, true)) ClearRow(q); ClearRow(o); rowSeen.Remove(o.id);
            status = "Split. Each one is now its own object.";
        }

        bool RepeatDown(Vector2 norm)
        {
            if (!repeatArmed) return false;
            if (selected == null || IsTemplate(selected)) { repeatArmed = false; return false; }
            RepeatAim(selected); repeatStarted = false; repeatDrag = RepeatSpanAt(norm, out repeatSpan);
            return true;
        }
        // The copies themselves are placed while the pointer moves, so what shows is what stays.
        void RepeatDragTo(Vector2 norm)
        {
            if (selected == null || !RepeatSpanAt(norm, out Vector2 span)) return;
            // a pointer that has barely moved does not rebuild the row
            if (repeatStarted && (span - repeatSpan).sqrMagnitude < .0001f) return;
            if (span.magnitude < .02f || Time.realtimeSinceStartup - repeatFilledAt < .05f) { if (!repeatStarted) repeatSpan = span; return; }
            repeatSpan = span; int count = selected.rowCount > 0 ? selected.rowCount : repeatCount, rows = selected.rowCount > 0 ? selected.rowRows : repeatRows;
            RepeatFill(selected, span, count, rows, repeatStarted); repeatStarted = true; repeatFilledAt = Time.realtimeSinceStartup;
        }
        void RepeatUp()
        {
            if (!repeatDrag) return; repeatDrag = repeatArmed = false;
            if (selected == null) return;
            if (!repeatStarted) { status = "Drag further to set where the row ends."; repeatArmed = true; return; }
            RowFill(selected, true);
            Debug.Log("[Studio] repeat " + selected.name + ": span " + selected.rowSpan.ToString("F2") + " count " + selected.rowCount + " rows " + selected.rowRows + ", copies " + RowCopies(selected, false).Count);
        }
        void RepeatCancel() { if (repeatDrag && repeatStarted) Undo(); repeatArmed = repeatDrag = false; }
        void DrawRepeatOverlay(Rect view)
        {
            if (Event.current.type == EventType.Repaint) RowWatch();
            if (!repeatDrag || selected == null) return;
            var gold = new Color(1, .85f, .2f, .95f);
            Vector3 P(float x, float y) { return repeatCentre + repeatRight * x + repeatUp * y - Shift; }
            if (!ToScreen(P(0, 0), view, out Vector2 a) || !ToScreen(P(repeatSpan.x, repeatSpan.y), view, out Vector2 b)) return;
            if (repeatRows > 1 && ToScreen(P(repeatSpan.x, 0), view, out Vector2 c) && ToScreen(P(0, repeatSpan.y), view, out Vector2 d)) { Line(a, c, gold, 2); Line(c, b, gold, 2); Line(b, d, gold, 2); Line(d, a, gold, 2); }
            else Line(a, b, gold, 2);
            GUI.Label(new Rect(b.x + 12, b.y - 12, 220, 22), repeatSpan.magnitude.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m");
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
