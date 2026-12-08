using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
        bool spacedStroke, hasStrokeSample, pendingDab;
        Pick strokeSample;
        float strokeTravel;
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

        DabInk PrepareDabInk(int view, bool erase, byte material)
        {
            Snapshot(view);
            float[] cover = null;
            Color32[] before = null;
            if (CapsStroke)
            {
                int key = active.id * 4 + view;
                if (!softCover.TryGetValue(key, out cover)) softCover[key] = cover = new float[px[view].Length];
                before = stroke.px[key];
            }
            Color32 ink = color;
            ink.a = 255;
            return new DabInk(px[view], mi[view], before, cover, ink, erase, material);
        }

        readonly struct DabInk
        {
            readonly Color32[] pixels, before;
            readonly byte[] materials;
            readonly float[] cover;
            readonly Color32 color;
            readonly bool erase;
            readonly byte material;

            public DabInk(Color32[] pixels, byte[] materials, Color32[] before, float[] cover, Color32 color, bool erase, byte material)
            {
                this.pixels = pixels; this.materials = materials; this.before = before; this.cover = cover;
                this.color = color; this.erase = erase; this.material = material;
            }

            public void Put(int i, float a)
            {
                if (cover != null)
                {
                    if (a <= cover[i]) return;
                    cover[i] = a;
                    pixels[i] = before[i];
                }
                if (erase) pixels[i].a = (byte)(pixels[i].a * (1 - a));
                else
                {
                    if (a == 1) pixels[i] = color;
                    else Blend(ref pixels[i], color, a);
                    if (a > .35f) materials[i] = material;
                }
            }
        }

        static void DabRows(int x0, int x1, int y0, int y1, Action<int> row)
        {
            if ((x1 - x0 + 1) * (y1 - y0 + 1) >= 40000 && y1 - y0 >= 32)
                Parallel.For(y0, y1 + 1, row);
            else for (int y = y0; y <= y1; y++) row(y);
        }

        bool wrapBrush = true;

        // Carries a dab round a curve, onto the surfaces other views paint. Distance is measured in 3D.
        void WrapDab(Pick p, bool erase, byte material)
        {
            var normal = p.normal.normalized; int pointed = SurfaceFill.Pack(normal); float pressure = opacity;
            for (int v = 0; v < 4; v++)
            {
                // A view facing almost straight away from the brush shows nothing that passes the facing test.
                if (v == p.view || Vector3.Dot(normal, frames[v].normal) < -.97f) continue;
                int W = cw[v], H = ch[v]; float pxPerM = W / frames[v].width, r = Mathf.Max(1.2f, size * .5f * pxPerM);
                var uv = UV(frames[v], p.point); float cx = uv.x * W - .5f, cy = uv.y * H - .5f, at = Depth(frames[v], p.point);
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - r)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(cx + r));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - r)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(cy + r));
                var map = owner[v]; var depths = depth[v]; var facets = facet[v];
                bool took = false; float radiusSquared = r * r;
                var coverage = new StrokeMath.CoverageProfile(tip, r, hardness);
                // Prepared here, on this thread, so every row can run in parallel.
                var ink = PrepareDabInk(v, erase, material);
                void Row(int y)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = y * W + x; if (map[i] == 0) continue;
                        float dx = x - cx, dy = y - cy, flat = dx * dx + dy * dy; if (flat > radiusSquared) continue;
                        float dz = (depths[i] - at) * pxPerM, squared = flat + dz * dz;
                        // the facing test keeps the brush off the far side of thin wings
                        if (squared > radiusSquared || SurfaceFill.Cosine(facets[i], pointed) < .2f) continue;
                        float a = Mathf.Clamp01(coverage.AtSquaredDistance(squared) * pressure); if (a <= 0) continue;
                        took = true; ink.Put(i, a);
                    }
                }
                DabRows(x0, x1, y0, y1, Row);
                if (!took) continue;
                if (lineTracking) TrackLine(v, x0, y0, x1, y1);
                Mark(v, x0, y0, x1, y1);
            }
        }

        // Dab time spent this frame; past the budget, dabs spread out so a fast drag keeps its frame rate.
        int dabFrame; double dabFrameMs; const double DabBudgetMs = 8;
        bool DabBudgetSpent { get { return dabFrame == Time.frameCount && dabFrameMs > DabBudgetMs; } }

        void PaintStroke(Pick pick)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            bool erase = tool == Tool.Eraser;
            Dab(pick, erase);
            foreach (var copy in SymmetryCopies(pick)) if (CanStroke(copy)) Dab(copy, erase);
            hasAnchor = true; anchor = pick.point;
            if (dabFrame != Time.frameCount) { dabFrame = Time.frameCount; dabFrameMs = 0; }
            dabFrameMs += timer.Elapsed.TotalMilliseconds;
        }

        void FinishStrokeRun()
        {
            if (pendingDab) PaintStroke(strokeSample);
            pendingDab = hasStrokeSample = false;
            strokeTravel = 0;
        }

        void SampleStroke(Vector2 at, bool first)
        {
            if (!spacedStroke || !StrokeTool) { Apply(at, first); return; }
            if (!Raycast(ViewRay(at), out Pick pick))
            {
                FinishStrokeRun();
                if (first) ClickedUnpainted(at);
                return;
            }
            if (!CanStroke(pick, first)) { FinishStrokeRun(); return; }

            bool soft = tip == BrushTip.Soft || opacity < 1;
            float gap = size * (soft ? .075f : .10f);
            // Widest spacing that still overlaps into a continuous stroke.
            if (DabBudgetSpent) gap = size * (soft ? .25f : .35f);
            float travel = hasStrokeSample ? Vector3.Distance(strokeSample.point, pick.point) : 0;
            if (hasStrokeSample && (pick.clone != strokeSample.clone || pick.view != strokeSample.view || travel > 2 * gap))
                FinishStrokeRun();
            if (hasStrokeSample && travel < .0001f) return;

            // Sample the surface densely, then space paint dabs along it.
            if (!hasStrokeSample || strokeTravel + travel >= gap)
            {
                PaintStroke(pick);
                strokeTravel = 0;
                pendingDab = false;
            }
            else
            {
                strokeTravel += travel;
                pendingDab = true;
            }
            strokeSample = pick;
            hasStrokeSample = true;
        }

        // A Shift press waits: released in place it joins the last point, dragged it starts a straight stroke.
        void StrokeDown(Vector2 mouse, Vector2 normalised, bool shift)
        {
            spacedStroke = StrokeTool && size >= .75f;
            pendingDab = hasStrokeSample = false;
            strokeTravel = 0;
            lastScreen = mouse; strokeLocked = false; shiftPending = shift && StrokeTool;
            if (shiftPending) shiftDown = mouse; else SampleStroke(normalised, true);
        }

        void StrokeDrag(Vector2 mouse, bool shift, Rect view, Func<Vector2, Vector2> norm)
        {
            if (shiftPending)
            {
                if ((mouse - shiftDown).magnitude < 5) return;
                shiftPending = false; SampleStroke(norm(shiftDown), true); lastScreen = shiftDown;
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
            for (int i = 1; i <= steps; i++)
            {
                Vector2 q = lastScreen + move * (i / (float)steps);
                if (view.Contains(q)) SampleStroke(norm(q), false);
                else if (spacedStroke) FinishStrokeRun();
            }
            lastScreen = mouse;
        }

        void StrokeUp(Func<Vector2, Vector2> norm)
        {
            if (!shiftPending) { FinishStrokeRun(); return; }
            shiftPending = false; Vector2 to = norm(shiftDown), from;
            if (!hasAnchor || !ViewportOf(anchor, out from)) { Apply(to, true); return; }
            int steps = Mathf.Max(1, Mathf.CeilToInt(new Vector2((to.x - from.x) * rt.width, (to.y - from.y) * rt.height).magnitude / Mathf.Min(2, DabSpacing(rt.height))));
            for (int i = 0; i <= steps; i++) SampleStroke(Vector2.Lerp(from, to, i / (float)steps), false);
            FinishStrokeRun();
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
