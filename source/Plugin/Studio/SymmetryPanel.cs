using System;
using UnityEngine;

namespace LiveryStudio
{
    public sealed partial class Paint3D
    {
        // One control as in the stock editor, bottom-left of the view: click or X for the next setting,
        // right-click or Shift+X for the one before. The extras sit in a small panel above it.
        bool symmetryAdvanced; float guidesUntil;

        Rect SymmetryChip() { var v = Widgets.R(layout.View); return new Rect(v.x + 10, v.yMax - 44, 148, 34); }
        Rect SymmetryMoreButton() { var c = SymmetryChip(); return new Rect(c.xMax + 4, c.y, 34, 34); }
        Rect SymmetryPanelRect()
        {
            var c = SymmetryChip(); float height = symmetryAdvanced ? 290 : mirror && radialMode ? 150 : 116;
            return new Rect(c.x, c.y - height - 6, 360, height);
        }

        // Off and on for a mirror; off, then each count, round a rocket.
        void CycleSymmetry(int way)
        {
            if (!radialMode) mirror = !mirror;
            else
            {
                int steps = Symmetry.Counts.Length + 1, at = !mirror ? 0 : 1 + Mathf.Max(0, Array.IndexOf(Symmetry.Counts, radialCount));
                at = ((at + way) % steps + steps) % steps;
                mirror = at > 0; if (mirror) radialCount = Symmetry.Counts[at - 1];
            }
            SymmetryChanged();
        }
        void SymmetryChanged()
        {
            Touch(); guidesUntil = Time.realtimeSinceStartup + 1.6f;
            status = "Symmetry: " + SymmetryName() + ".";
        }

        // Drawn before the view reads the mouse, so its clicks don't paint or turn the camera.
        void DrawSymmetryChip()
        {
            if (ModalOpen) return;
            var chip = SymmetryChip(); var e = Event.current;
            string label = !mirror ? "Off" : radialMode ? "Radial x" + radialCount : "Mirror";
            if (ui.Button(chip, "", "Symmetry: click or X for the next, right-click or Shift+X for the one before", mirror, true, Theme.Bar)) CycleSymmetry(1);
            ui.DrawIcon(new Rect(chip.x + 9, chip.y + 7, 20, 20), Icon.Mirror, Widgets.C(Theme.Text));
            Widgets.Label(new Rect(chip.x + 36, chip.y, chip.width - 40, chip.height), label, Theme.Text, 13, true);
                        if (e.type == EventType.MouseDown && e.button == 1 && ui.Over(chip)) { CycleSymmetry(-1); e.Use(); }
            var more = SymmetryMoreButton();
            if (ui.Button(more, "...", "Symmetry settings", symmetryOpen, true, Theme.Bar)) { symmetryOpen = !symmetryOpen; menu = null; fontsOpen = shapesOpen = false; }
        }

        void DrawSymmetryPanel()
        {
            if (!symmetryOpen) return;
            Rect r = SymmetryPanelRect(); Widgets.Fill(r, Theme.Panel); Widgets.Outline(r, Widgets.C(Theme.Hover));
            float x = r.x + 14, y = r.y + 8;
            Widgets.Label(new Rect(x, y, 285, 24), "Symmetry", Theme.Text, 14, true);
            if (ui.Button(new Rect(r.xMax - 42, y, 28, 24), "X", "Close symmetry settings")) { symmetryOpen = false; return; }
            int mode = !mirror ? 0 : radialMode ? 2 : 1;
            int picked = ui.Segments(new Rect(x, y + 32, 332, 28), new[] { "Off", "Mirror", "Radial" }, mode);
            bool changed = picked != mode;
            if (changed) { mirror = picked != 0; if (picked != 0) radialMode = picked == 2; }
            float row = y + 68;
            if (mirror && radialMode)
            {
                var labels = new string[Symmetry.Counts.Length]; for (int i = 0; i < labels.Length; i++) labels[i] = "x" + Symmetry.Counts[i];
                int at = Array.IndexOf(Symmetry.Counts, radialCount), n = ui.Segments(new Rect(x, row, 332, 26), labels, at);
                if (n != at && n >= 0) { radialCount = Symmetry.Counts[n]; changed = true; }
                row += 34;
            }
            if (ui.Button(new Rect(x, row, 108, 26), symmetryAdvanced ? "Advanced -" : "Advanced +", "Axis, turn and tilt", symmetryAdvanced)) symmetryAdvanced = !symmetryAdvanced;
            if (ui.Button(new Rect(x + 114, row, 80, 26), "Guides", "Keep the symmetry guides visible", symmetryGuides)) symmetryGuides = !symmetryGuides;
            Widgets.Dim(new Rect(x + 204, row, 130, 26), "X / Shift+X");
            if (symmetryAdvanced)
            {
                row = r.yMax - 140;
                bool around = radialMode; int basis = around ? radialBasis : mirrorBasis;
                int basisPick = ui.Segments(new Rect(x, row, 332, 26), new[] { "Across (X)", "Up (Y)", "Length (Z)" }, basis);
                if (basisPick != basis) { if (around) radialBasis = basisPick; else mirrorBasis = basisPick; changed = true; }
                float turn = around ? radialHeading : mirrorHeading, tilt = around ? radialTilt : mirrorTilt;
                changed |= ui.Number("symmetryTurn", new Rect(x, row + 34, 332, 24), "Turn", ref turn, new Widgets.Range(-180, 180, "°", "0"), 42);
                changed |= ui.Number("symmetryTilt", new Rect(x, row + 64, 332, 24), "Tilt", ref tilt, new Widgets.Range(-90, 90, "°", "0"), 42);
                if (around) { radialHeading = SafeAngle(turn); radialTilt = SafeAngle(tilt); }
                else { mirrorHeading = SafeAngle(turn); mirrorTilt = SafeAngle(tilt); }
                if (ui.Button(new Rect(x, row + 98, 90, 26), "Reset", "Reset this orientation"))
                {
                    if (around) { radialBasis = 1; radialHeading = radialTilt = 0; }
                    else { mirrorBasis = 0; mirrorHeading = mirrorTilt = 0; }
                    changed = true;
                }
                Widgets.Dim(new Rect(x + 100, row + 98, 234, 26), "Existing paint stays put.");
            }
            if (changed) SymmetryChanged();
        }
        void GuideLine(Vector3 a, Vector3 b, Rect view, Color colour, float width = 1)
        {
            Vector2 p, q; if (!ToScreen(a, view, out p) || !ToScreen(b, view, out q)) return;
            Vector2 delta = q - p;
            float start = 0, end = 1;
            if (ClipGuideAxis(p.x, delta.x, view.xMin, view.xMax, ref start, ref end) &&
                ClipGuideAxis(p.y, delta.y, view.yMin, view.yMax, ref start, ref end))
                Line(p + delta * start, p + delta * end, colour, width);
        }

        static bool ClipGuideAxis(float origin, float delta, float min, float max, ref float start, ref float end)
        {
            if (Mathf.Abs(delta) < .0001f) return origin >= min && origin <= max;
            float first = (min - origin) / delta, last = (max - origin) / delta;
            start = Mathf.Max(start, Mathf.Min(first, last));
            end = Mathf.Min(end, Mathf.Max(first, last));
            return start <= end;
        }

        void DrawSymmetryGuides(Rect view)
        {
            if (!mirror || !(symmetryOpen || symmetryGuides || Time.realtimeSinceStartup < guidesUntil) || Event.current.type != EventType.Repaint) return;
            Vector3 n = RadialOn ? RadialDirection : MirrorNormal, centre = RadialOn ? symmetryAxis : MirrorPivot;
            Vector3 u = Vector3.Cross(n, Mathf.Abs(n.z) < .8f ? Vector3.forward : Vector3.up).normalized, v = Vector3.Cross(n, u);
            float span = Mathf.Max(1, craftBounds.extents.magnitude);
            var edge = new Color(.3f, .8f, 1, .65f); var faint = new Color(.3f, .8f, 1, .15f);
            if (RadialOn)
            {
                centre += Vector3.Project(craftBounds.center - centre, n);
                GuideLine(centre - n * span, centre + n * span, view, edge, 2);
                float radius = span * .38f;
                for (int k = 0; k < 64; k++)
                {
                    float a = k * Mathf.PI / 32, b = (k + 1) * Mathf.PI / 32;
                    GuideLine(centre + radius * (u * Mathf.Cos(a) + v * Mathf.Sin(a)), centre + radius * (u * Mathf.Cos(b) + v * Mathf.Sin(b)), view, faint);
                }
                for (int k = 0; k < radialCount; k++)
                {
                    float a = 2 * Mathf.PI * k / radialCount;
                    GuideLine(centre, centre + radius * (u * Mathf.Cos(a) + v * Mathf.Sin(a)), view, edge);
                }
            }
            else
            {
                for (int k = -6; k <= 6; k++)
                {
                    float t = k * span / 6;
                    GuideLine(centre + u * t - v * span, centre + u * t + v * span, view, k == -6 || k == 6 ? edge : faint);
                    GuideLine(centre + v * t - u * span, centre + v * t + u * span, view, k == -6 || k == 6 ? edge : faint);
                }
            }
        }
        // A text or shape as it would be placed, so the outline has its real size. Redrawn a few times a second at most.
        PaintObject ghost; float ghostMade;
        PaintObject Placing(ObjKind kind)
        {
            var from = templates[(int)kind];
            if (kind == ObjKind.Image) return from.src == null || from.sw <= 0 || string.IsNullOrEmpty(from.path) ? null : from;
            if (ghost == null || ghost.kind != kind || Time.realtimeSinceStartup - ghostMade > .4f)
            {
                var next = from.Copy(); next.src = null; ghostMade = Time.realtimeSinceStartup;
                ghost = Regenerate(next) ? next : null;
            }
            return ghost;
        }

        void DrawPlacementGhosts(Rect view, Vector2 mouse, bool overView)
        {
            if (Event.current.type != EventType.Repaint || ModalOpen || ui.PopupOpen || !overView || tool == Tool.Select) return;
            // every tool that places something outlines the spot under the pointer, not only its mirrored copies
            bool placing = tool == Tool.Image || tool == Tool.Text || tool == Tool.Shape;
            var item = !placing ? null : Placing(tool == Tool.Image ? ObjKind.Image : tool == Tool.Text ? ObjKind.Text : ObjKind.Shape);
            if (placing && item == null) return;
            if (!placing && !mirror) return;
            Pick p; var at = new Vector2((mouse.x - view.x) / view.width, 1 - (mouse.y - view.y) / view.height);
            if (!Raycast(ViewRay(at), out p)) return;
            if (item != null)
            {
                var box = BoxOf(item);
                if (item.kind == ObjKind.Image) box.H = item.widthM * item.sh / item.sw; // match the aspect used by NewObject
                var fit = Wraps(item.kind) ? SurfaceFor(item.kind) : ImageSurface.Flat;
                bool allowWing = fit == ImageSurface.Wrap, wrapped = false, drawn = false;
                var gold = new Color(1f, .85f, .2f, .95f);
                if (fit != ImageSurface.Flat && TryWrap(p, allowWing, out WrapSpot spot))
                {
                    wrapped = true;
                    bool across = item.wrapAcross || spot.fromWing;
                    drawn = DrawWrappedOutline(spot.wrap, spot.anchor, box, view, gold, across, spot.offset, spot.wing);
                    if (mirror) DrawWrappedCopies(spot.wrap, p, spot, box, view, across, allowWing);
                }
                if (!drawn)
                {
                    // flat outline: when the item lies flat, when the wrapped one is hidden, or (orange) where Wrap would refuse
                    ObjectTransform.Visible(box, out float x0, out float x1, out float y0, out float y1);
                    var frame = frames[p.view];
                    var right = Symmetry.PictureUp(frame.right, frame.up, box.Rotation - 90);
                    var up = Symmetry.PictureUp(frame.right, frame.up, box.Rotation);
                    DrawPlacementRectangle(p.point, right, up, Rect.MinMaxRect(x0, y0, x1, y1), view,
                        allowWing && !wrapped ? new Color(1f, .45f, .15f, .95f) : gold);
                }
                if (wrapped || allowWing) return;
            }
            if (!mirror || !IsObjectTool(tool)) return;
            foreach (var copy in SymmetryCopies(p))
            {
                float width = tool == Tool.Stamp ? stampSize : tool == Tool.Text || tool == Tool.Image || tool == Tool.Shape ? (item ?? template).widthM : size;
                float height = tool == Tool.Stamp && stampW > 0 ? width * stampH / stampW : tool == Tool.Text || tool == Tool.Image || tool == Tool.Shape ? (item ?? template).heightM : width;
                var f = frames[copy.view]; float angle = tool == Tool.Stamp ? stampRotation : IsObjectTool(tool) ? template.rotation : 0;
                float turned = RadialOn ? Turned(p.view, angle, copy.view, RingAngle(p.point, copy.point)) : MirroredRotation(p.view, angle, copy.view, MirrorNormal, tool == Tool.Stamp);
                Vector3 right = tool == Tool.Brush || tool == Tool.Eraser ? f.right : Symmetry.PictureUp(f.right, f.up, turned - 90);
                Vector3 up = tool == Tool.Brush || tool == Tool.Eraser ? f.up : Symmetry.PictureUp(f.right, f.up, turned);
                DrawPlacementRectangle(copy.point, right, up, new Rect(-width / 2, -height / 2, width, height), view, new Color(.4f, .9f, 1, .75f));
            }
        }

        void DrawPlacementRectangle(Vector3 centre, Vector3 right, Vector3 up, Rect bounds, Rect view, Color colour)
        {
            var bottomLeft = centre + right * bounds.xMin + up * bounds.yMin;
            var bottomRight = centre + right * bounds.xMax + up * bounds.yMin;
            var topRight = centre + right * bounds.xMax + up * bounds.yMax;
            var topLeft = centre + right * bounds.xMin + up * bounds.yMax;
            GuideLine(bottomLeft, bottomRight, view, colour);
            GuideLine(bottomRight, topRight, view, colour);
            GuideLine(topRight, topLeft, view, colour);
            GuideLine(topLeft, bottomLeft, view, colour);
        }
    }
}
