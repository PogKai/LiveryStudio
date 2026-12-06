using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Straight brush strokes, connected lines and the soft tip.
    public sealed partial class Paint3D
    {
        BrushTip tip = BrushTip.Round;
        // where the last brush or eraser dab landed; Shift+click joins it
        bool hasAnchor; Vector3 anchor;
        bool shiftPending, strokeLocked, lockChosen; Vector2 shiftDown, lockOrigin, lockDirection;
        // connected lines
        bool lineConnected, chainActive, fromChain; Vector3 chainEnd, lineLastHit; bool lineHit; Vector2 linePressed;

        // Dab spacing in screen units of a view "height" units tall. Tiny brushes need their dabs closer together.
        float DabSpacing(float height)
        {
            float unitsPerMetre = height / (2 * Mathf.Max(.5f, dist) * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float smallest = 2.4f * frames[0].width / cw[0]; // a dab never covers less than about 2 canvas pixels
            return StrokeMath.Spacing(Mathf.Max(size, smallest) * unitsPerMetre);
        }

        bool StrokeTool { get { return tool == Tool.Brush || tool == Tool.Eraser; } }

        bool CanStroke(Pick pick, bool explain = false)
        {
            if (!ProjectionCovered(pick)) return true;
            if (explain)
                status = separateStacked ? "This surface is covered in its paint view." :
                    "This surface shares paint with a face above it. Under Mask, set surfaces under others to be painted on their own.";
            return false;
        }

        // ---- soft tip: each pixel keeps its strongest coverage in the stroke, so dabs don't pile up into hard edges ----
        readonly Dictionary<int, float[]> softCover = new Dictionary<int, float[]>();

        // One stroke never builds past the set opacity.
        bool CapsStroke => (tip == BrushTip.Soft || opacity < 1) && stroke != null;

        void SoftPixel(int v, int i, float a, bool erase, byte material)
        {
            int key = active.id * 4 + v; float[] cover;
            if (!softCover.TryGetValue(key, out cover)) softCover[key] = cover = new float[cw[v] * ch[v]];
            if (a <= cover[i]) return; cover[i] = a;
            var under = stroke.px[key][i];
            if (erase) under.a = (byte)(under.a * (1 - a)); else Blend(ref under, color, a);
            px[v][i] = under; if (!erase && a > .35f) mi[v][i] = material;
        }

        bool wrapBrush = true;

        // Carries a dab round a curve, onto the surfaces other views paint. Distance is measured in 3D.
        void WrapDab(Pick p, bool erase, byte material)
        {
            int pointed = SurfaceFill.Pack(p.normal.normalized); bool soft = CapsStroke; Color32 c = color;
            for (int v = 0; v < 4; v++)
            {
                if (v == p.view) continue;
                int W = cw[v], H = ch[v]; float pxPerM = W / frames[v].width, r = Mathf.Max(1.2f, size * .5f * pxPerM);
                var uv = UV(frames[v], p.point); float cx = uv.x * W - .5f, cy = uv.y * H - .5f, at = Depth(frames[v], p.point);
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - r)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(cx + r));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - r)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(cy + r));
                var map = owner[v]; bool took = false; int view = v;
                void Row(int y)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = y * W + x; if (map[i] == 0) continue;
                        float dx = x - cx, dy = y - cy, flat = dx * dx + dy * dy; if (flat > r * r) continue;
                        float dz = (depth[view][i] - at) * pxPerM, squared = flat + dz * dz;
                        // the facing test keeps the brush off the far side of thin wings
                        if (squared > r * r || SurfaceFill.Cosine(facet[view][i], pointed) < .2f) continue;
                        float a = Mathf.Clamp01(StrokeMath.Coverage(tip, Mathf.Sqrt(squared), 0, r, hardness) * opacity); if (a <= 0) continue;
                        if (!took) { Snapshot(view); took = true; }
                        if (soft) SoftPixel(view, i, a, erase, material);
                        else if (erase) { var q = px[view][i]; q.a = (byte)(q.a * (1 - a)); px[view][i] = q; }
                        else { Blend(ref px[view][i], c, a); if (a > .35f) mi[view][i] = material; }
                    }
                }
                int row = y0;
                while (row <= y1 && !took) Row(row++); // the undo snapshot is taken on this thread
                if (!soft && r > 40 && y1 - row > 32) System.Threading.Tasks.Parallel.For(row, y1 + 1, Row);
                else while (row <= y1) Row(row++);
                if (!took) continue;
                if (lineTracking) TrackLine(v, x0, y0, x1, y1);
                Mark(v, x0, y0, x1, y1);
            }
        }

        // ---- Shift strokes ----
        // A Shift press waits: released in place it joins the last point, dragged it starts a straight stroke.
        void StrokeDown(Vector2 mouse, Vector2 normalised, bool shift)
        {
            lastScreen = mouse; strokeLocked = false; shiftPending = shift && StrokeTool;
            if (shiftPending) shiftDown = mouse; else Apply(normalised, true);
        }

        void StrokeDrag(Vector2 mouse, bool shift, Rect view, Func<Vector2, Vector2> norm)
        {
            if (shiftPending)
            {
                if ((mouse - shiftDown).magnitude < 5) return;
                shiftPending = false; Apply(norm(shiftDown), true); lastScreen = shiftDown;
            }
            if (shift && StrokeTool)
            {
                if (!strokeLocked) { strokeLocked = true; lockChosen = false; lockOrigin = lastScreen; }
                if (!lockChosen)
                {
                    Vector2 d = mouse - lockOrigin; if (d.magnitude < 6) return;
                    float x, y; StrokeMath.Snap45(d.x, d.y, out x, out y); lockDirection = new Vector2(x, y); lockChosen = true;
                }
                float ax, ay; StrokeMath.Along(lockOrigin.x, lockOrigin.y, lockDirection.x, lockDirection.y, mouse.x, mouse.y, out ax, out ay); mouse = new Vector2(ax, ay);
            }
            else strokeLocked = false;
            Vector2 move = mouse - lastScreen; int steps = tool == Tool.Select ? 1 : Mathf.Max(1, Mathf.CeilToInt(move.magnitude / DabSpacing(view.height)));
            for (int i = 1; i <= steps; i++) { Vector2 q = lastScreen + move * (i / (float)steps); if (view.Contains(q)) Apply(norm(q), false); }
            lastScreen = mouse;
        }

        void StrokeUp(Func<Vector2, Vector2> norm)
        {
            if (!shiftPending) return;
            shiftPending = false; Vector2 to = norm(shiftDown), from;
            if (!hasAnchor || !ViewportOf(anchor, out from)) { Apply(to, true); return; }
            int steps = Mathf.Max(1, Mathf.CeilToInt(new Vector2((to.x - from.x) * rt.width, (to.y - from.y) * rt.height).magnitude / Mathf.Min(2, DabSpacing(rt.height))));
            for (int i = 0; i <= steps; i++) Apply(Vector2.Lerp(from, to, i / (float)steps), false);
        }

        bool ViewportOf(Vector3 world, out Vector2 at)
        {
            Vector3 s = cam.WorldToViewportPoint(world + Shift); at = new Vector2(s.x, s.y); return s.z > 0;
        }
        static Vector2 ScreenIn(Rect view, Vector2 normalised) { return new Vector2(view.x + normalised.x * view.width, view.y + (1 - normalised.y) * view.height); }

        // ---- connected lines ----
        void LineDown(Vector2 mouse, Vector2 normalised)
        {
            BeginStroke(); ResetLineRects(); lineActive = true; lineHit = false; linePressed = mouse; lineStartMouse = lineEndMouse = mouse; lastNormStart = normalised; fromChain = false;
            lineNormEnd = normalised; lineStale = lineDrawn = false; linePreviewMs = 0;
            Vector2 start;
            if (lineConnected && chainActive && ViewportOf(chainEnd, out start))
            {
                Rect view = Widgets.R(layout.View); fromChain = true; lastNormStart = start; lineStartMouse = ScreenIn(view, start);
                stroke.hasChain = true; stroke.chain = chainEnd; PreviewLine();
            }
        }

        void LineUp(Func<Vector2, Vector2> norm, Vector2 mouse)
        {
            FinishLine();
            if (lineConnected)
            {
                Pick p;
                if (!fromChain && (mouse - linePressed).magnitude < 5)
                {
                    // a click alone sets where the chain starts
                    if (Raycast(ViewRay(norm(mouse)), out p) && CanStroke(p, true)) { chainActive = true; chainEnd = p.point; status = "Click the next point. Esc ends the line."; }
                    stroke = null; return;
                }
                if (lineHit) { chainActive = true; chainEnd = lineLastHit; status = "Click to add the next segment. Esc ends the line."; }
            }
            EndStroke();
        }

        void EndChain() { if (chainActive) status = "Line ended."; chainActive = false; }

        // Thin guide from the last point to the pointer.
        void DrawStrokeGuides(Rect view)
        {
            Event e = Event.current; if (!ui.Over(view) || stroking || lineActive || ModalOpen) return;
            bool join = StrokeTool && e.shift && hasAnchor, chain = tool == Tool.Line && lineConnected && chainActive; if (!join && !chain) return;
            Vector2 from; if (!ViewportOf(join ? anchor : chainEnd, out from)) return;
            Vector2 a = ScreenIn(view, from); if (!view.Contains(a)) return;
            Line(a, e.mousePosition, new Color(1, 1, 1, .6f), 1);
        }

        // Outline of the square tip as it will land: its sides follow the aircraft's axes.
    }
}
