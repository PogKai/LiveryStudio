using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Adjust fit, step 1: the whole livery in one box on the side facing the camera. See docs/fit-flow.md.
    public sealed partial class Paint3D
    {
        int fitStep = 1; bool fitPending;
        readonly float[][] fitBox = new float[4][]; // x0, x1, y0, y1 in metres from each frame's centre
        int fitDrag = -1, fitDragView; bool fitDragged, fitDragAll; P2 fitPress, fitAnchor, fitMove; float fitSx = 1, fitSy = 1;
        string fitDragGroup; float[] fitDragBox; Vector3 fitDragPlane; // one layer's box when a layer is being stretched
        // paint as it was before the first box change and the change since, so repeated drags don't blur it
        Dictionary<int, Color32[]> fitBasePx; Dictionary<int, byte[]> fitBaseMi; Vector3 fitScale = Vector3.one, fitShift; int fitBaseStamp, changeStamp;

        bool FitBoxActive { get { return fitPanel && fitStep == 1 && !matching && !pinning && group == null && selected == null && tool == Tool.Select && fitBox[0] != null; } }

        void ResetFitBox()
        {
            for (int v = 0; v < 4; v++) { var f = frames[v]; fitBox[v] = f == null ? null : new[] { -f.width / 2, f.width / 2, -f.height / 2, f.height / 2 }; }
            fitBasePx = null; fitBaseMi = null; fitDrag = -1;
        }
        float[][] FitBoxCopy() { var copy = new float[4][]; for (int v = 0; v < 4; v++) copy[v] = fitBox[v] == null ? null : (float[])fitBox[v].Clone(); return copy; }

        // The box is drawn and dragged on the plane through the middle of the craft.
        Vector3 FitPlane(int view) { var f = frames[view]; return f.centre + f.normal * Vector3.Dot(craftBounds.center - f.centre, f.normal); }
        static P2 BoxPoint(float[] b, int handle)
        {
            float mx = (b[0] + b[1]) / 2, my = (b[2] + b[3]) / 2;
            switch (handle) { case 0: return new P2(b[0], b[2]); case 1: return new P2(b[1], b[2]); case 2: return new P2(b[1], b[3]); case 3: return new P2(b[0], b[3]); case 4: return new P2(b[0], my); case 5: return new P2(b[1], my); case 6: return new P2(mx, b[3]); default: return new P2(mx, b[2]); }
        }
        bool FitBoxScreen(int view, P2 at, Rect rect, out Vector2 screen) { return BoxScreen(view, FitPlane(view), at, rect, out screen); }
        bool BoxScreen(int view, Vector3 plane, P2 at, Rect rect, out Vector2 screen) { var f = frames[view]; return ToScreen(plane + f.right * at.x + f.up * at.y, rect, out screen); }
        static Vector3 Abs(Vector3 v) { return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z)); }
        // The box as the drag in progress would leave it.
        float[] FitBoxNow(int view)
        {
            var b = fitDrag >= 0 ? fitDragBox : fitBox[view]; if (fitDrag < 0 || !fitDragged || view != fitDragView) return b;
            return new[] { fitAnchor.x + (b[0] - fitAnchor.x) * fitSx + fitMove.x, fitAnchor.x + (b[1] - fitAnchor.x) * fitSx + fitMove.x, fitAnchor.y + (b[2] - fitAnchor.y) * fitSy + fitMove.y, fitAnchor.y + (b[3] - fitAnchor.y) * fitSy + fitMove.y };
        }

        void DrawFitBox(Rect view)
        {
            if (Event.current.type != EventType.Repaint || rt == null) return;
            if (fitDrag >= 0 && fitDragGroup != null)
            {
                if (!fitDragged) return; var next = FitBoxNow(fitDragView); var corners = new Vector2[4];
                for (int i = 0; i < 4; i++) BoxScreen(fitDragView, fitDragPlane, BoxPoint(next, i), view, out corners[i]);
                for (int i = 0; i < 4; i++) Line(corners[i], corners[(i + 1) % 4], new Color(1f, .8f, .2f), 2);
                return;
            }
            if (!FitBoxActive) return;
            int v = fitDrag >= 0 ? fitDragView : FacingView(null); if (v < 0) return;
            var colour = new Color(.3f, .9f, .5f, .95f); var at = new Vector2[8];
            if (fitDrag >= 0 && fitDragged)
            {
                var was = fitBox[v]; var faint = new Color(1, 1, 1, .35f); var old = new Vector2[4];
                for (int i = 0; i < 4; i++) FitBoxScreen(v, BoxPoint(was, i), view, out old[i]);
                for (int i = 0; i < 4; i++) Line(old[i], old[(i + 1) % 4], faint, 1);
            }
            var b = FitBoxNow(v);
            for (int i = 0; i < 8; i++) FitBoxScreen(v, BoxPoint(b, i), view, out at[i]);
            for (int i = 0; i < 4; i++) Line(at[i], at[(i + 1) % 4], colour, 2);
            for (int i = 0; i < 8; i++) Dot(at[i], i < 4 ? 6 : 5, i < 4 ? Color.white : new Color(1f, .8f, .2f));
        }

        // True when the press starts moving or resizing the whole livery.
        bool FitBoxDown(Vector2 mouse, Vector2 normalised, Rect view)
        {
            if (!FitBoxActive) return false;
            int v = FacingView(null); if (v < 0) return false;
            var b = fitBox[v]; int handle = -1; float closest = 16;
            for (int h = 0; h < 8; h++) { Vector2 s; if (!FitBoxScreen(v, BoxPoint(b, h), view, out s)) continue; float d = (s - mouse).magnitude; if (d < closest) { closest = d; handle = h; } }
            P2 local; if (!PlanePoint(v, FitPlane(v), normalised, out local)) return false;
            if (handle < 0 && (local.x < b[0] || local.x > b[1] || local.y < b[2] || local.y > b[3])) return false;
            BeginFitDrag(handle < 0 ? 100 : handle, v, null, b, FitPlane(v), local);
            return true;
        }
        void BeginFitDrag(int handle, int view, string layer, float[] box, Vector3 plane, P2 press)
        {
            fitDrag = handle; fitDragView = view; fitDragGroup = layer; fitDragBox = box; fitDragPlane = plane; fitPress = press; fitDragged = false; fitDragAll = false;
            fitSx = fitSy = 1; fitMove = new P2(0, 0); fitAnchor = new P2(0, 0);
        }
        void DragFitBox(Vector2 normalised, bool shift)
        {
            P2 now; if (fitDrag < 0 || !PlanePoint(fitDragView, fitDragPlane, normalised, out now)) return;
            if (!fitDragged && (now - fitPress).Length < .02f) return; fitDragged = true;
            var f = frames[fitDragView];
            if (fitDrag == 100) { fitMove = now - fitPress; status = "Moving the whole livery."; return; }
            var b = fitDragBox;
            P2 grabbed = BoxPoint(b, fitDrag), anchor = BoxPoint(b, ObjectTransform.Opposite(fitDrag)), from = grabbed - anchor, to = now - (fitPress - grabbed) - anchor;
            bool corner = fitDrag < 4, onX = corner || fitDrag == 4 || fitDrag == 5, onY = corner || fitDrag >= 6;
            // the whole livery widens about its own middle, so it stays even on both wings
            if (fitDragGroup == null) { if (onX && AxisName(f.right) == "Width") anchor.x = (b[0] + b[1]) / 2; if (onY && AxisName(f.up) == "Width") anchor.y = (b[2] + b[3]) / 2; from = grabbed - anchor; to = now - (fitPress - grabbed) - anchor; }
            fitAnchor = anchor; fitSx = fitSy = 1; fitDragAll = corner && !shift;
            if (fitDragAll) fitSx = fitSy = Mathf.Clamp(to.Dot(from) / Mathf.Max(1e-4f, from.Dot(from)), .2f, 5);
            else
            {
                if (onX && Mathf.Abs(from.x) > 1e-3f) fitSx = Mathf.Clamp(to.x / from.x, .2f, 5);
                if (onY && Mathf.Abs(from.y) > 1e-3f) fitSy = Mathf.Clamp(to.y / from.y, .2f, 5);
            }
            status = fitDragAll ? "Whole livery " + (fitSx * 100).ToString("0") + " %. Hold Shift to change the two directions separately."
                : (onX ? AxisName(f.right) + " " + (fitSx * 100).ToString("0") + " %" : "") + (onX && onY ? ", " : "") + (onY ? AxisName(f.up) + " " + (fitSy * 100).ToString("0") + " %" : "") + ".";
        }
        string AxisName(Vector3 axis) { return Mathf.Abs(Vector3.Dot(axis, frames[0].up)) > .5f ? "Length" : Mathf.Abs(Vector3.Dot(axis, frames[0].right)) > .5f ? "Width" : "Height"; }
        void EndFitBoxDrag()
        {
            if (fitDrag < 0) return; int handle = fitDrag; fitDrag = -1;
            if (!fitDragged) return;
            var f = frames[fitDragView]; Vector3 scale = Vector3.one;
            if (handle != 100) scale = fitDragAll ? Vector3.one * fitSx : Vector3.one + Abs(f.right) * (fitSx - 1) + Abs(f.up) * (fitSy - 1);
            StretchLivery(fitDragPlane + f.right * fitAnchor.x + f.up * fitAnchor.y, scale, f.right * fitMove.x + f.up * fitMove.y, fitDragGroup);
        }

        // Resizes the whole livery, or one loaded layer, about a point, each craft direction on its own, then moves it. Every side follows. One undo step.
        void StretchLivery(Vector3 anchor, Vector3 scale, Vector3 move, string layer = null)
        {
            if (layer != null)
            {
                var one = new Step { placed = PlacementsOf(Pictures(layer)) };
                for (int v = 0; v < 4; v++) { int view = v; StretchImported(v, Straight(p => OnView(view, anchor + Vector3.Scale(FromView(view, p) - anchor, scale) + move)), layer); }
                undo.Add(one); redo.Clear(); TrimUndo(); Touch(); status = layer + " stretched. Undo puts it back.";
                return;
            }
            var pictures = new List<LiveryPaintLayer>(); foreach (var name in GroupNames()) pictures.AddRange(Pictures(name));
            var step = new Step { objs = SnapshotObjects(), placed = PlacementsOf(pictures), fitBox = FitBoxCopy() };
            if (fitBasePx == null || fitBaseStamp != changeStamp)
            {
                fitBasePx = new Dictionary<int, Color32[]>(); fitBaseMi = new Dictionary<int, byte[]>(); fitScale = Vector3.one; fitShift = Vector3.zero;
                foreach (var sheet in sheets) for (int v = 0; v < 4; v++)
                {
                    var pixels = PixelsOf(sheet, v); if (Blank(pixels)) continue;
                    fitBasePx[sheet.id * 4 + v] = pixels; fitBaseMi[sheet.id * 4 + v] = MaterialsOf(sheet, v) ?? new byte[cw[v] * ch[v]];
                }
            }
            fitShift = Vector3.Scale(scale, fitShift) + anchor - Vector3.Scale(scale, anchor) + move; fitScale = Vector3.Scale(scale, fitScale);
            Vector3 totalShift = fitShift, totalBack = new Vector3(1 / fitScale.x, 1 / fitScale.y, 1 / fitScale.z);
            var onView = new List<PaintObject>[4]; for (int v = 0; v < 4; v++) onView[v] = paintObjects.FindAll(o => o.view == v);
            int moved = 0;
            for (int v = 0; v < 4; v++)
            {
                var f = frames[v]; int view = v;
                float sr = Vector3.Dot(scale, Abs(f.right)), su = Vector3.Dot(scale, Abs(f.up));
                if (Mathf.Abs(sr - 1) < 1e-4f && Mathf.Abs(su - 1) < 1e-4f && Mathf.Abs(Vector3.Dot(move, f.right)) < 1e-4f && Mathf.Abs(Vector3.Dot(move, f.up)) < 1e-4f) continue;
                var forward = Straight(p => OnView(view, anchor + Vector3.Scale(FromView(view, p) - anchor, scale) + move));
                var back = Straight(p => OnView(view, Vector3.Scale(FromView(view, p) - totalShift, totalBack)));
                StretchImported(v, forward); StretchSheets(v, back, step, fitBasePx, fitBaseMi);
                moved += StretchObjects(v, forward, onView[v], Mathf.Sqrt(sr * su)); MarkAll(v);
                var b = fitBox[v]; P2 low = forward(new P2(b[0], b[2])), high = forward(new P2(b[1], b[3]));
                fitBox[v] = new[] { low.x, high.x, low.y, high.y };
            }
            undo.Add(step); redo.Clear(); TrimUndo(); Touch(); fitBaseStamp = changeStamp;
            status = "Livery adjusted" + (moved > 0 ? ", " + moved + (moved == 1 ? " marking" : " markings") + " moved with it" : "") + ". Undo puts it back.";
            Debug.Log("[Studio] fit box: scale " + scale.ToString("F3") + " move " + move.ToString("F3") + ", markings moved " + moved);
        }
        // The same map as plain arithmetic, for maps that keep straight lines straight.
        static Func<P2, P2> Straight(Func<P2, P2> map)
        {
            P2 o = map(new P2(0, 0)), x = map(new P2(1, 0)) - o, y = map(new P2(0, 1)) - o;
            return p => new P2(o.x + x.x * p.x + y.x * p.y, o.y + x.y * p.x + y.y * p.y);
        }

    }
}
