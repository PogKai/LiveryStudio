using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace LiveryStudio
{
    // Line and gradient tools.
    public sealed partial class Paint3D
    {
        // ---- line ----
        bool lineActive, dashed; Vector2 lineStartMouse, lineEndMouse; float dashLen = 3, dashGap = 2, lineLength; bool lineTracking;
        readonly int[] lrx0 = new int[4], lry0 = new int[4], lrx1 = new int[4], lry1 = new int[4];
        // While dragging, the line is a lighter preview redrawn once a frame; the exact line is painted on release.
        bool linePreview, lineStale, lineDrawn; Vector2 lineNormEnd; float lineMovedAt; double linePreviewMs;
        const double SmoothMs = 30; const float RestSeconds = .15f;
        // ---- gradient ----
        Color color2 = new Color(.08f, .12f, .36f, 1); float endOpacity = 1; bool radial, wholeCraft; bool gradDrag; Vector3 gradA; int gradPartId; Vector2 gradStartMouse, gradEndMouse;

        void ResetLineRects() { softCover.Clear(); for (int v = 0; v < 4; v++) { lrx0[v] = int.MaxValue; lry0[v] = int.MaxValue; lrx1[v] = -1; lry1[v] = -1; } }
        void TrackLine(int v, int x0, int y0, int x1, int y1) { lrx0[v] = Math.Min(lrx0[v], x0); lry0[v] = Math.Min(lry0[v], y0); lrx1[v] = Math.Max(lrx1[v], x1); lry1[v] = Math.Max(lry1[v], y1); }

        // Puts back the pixels the previous preview of the line covered, from the snapshot taken before the first dab.
        void RestoreLine()
        {
            softCover.Clear();
            for (int v = 0; v < 4; v++)
            {
                int key = active.id * 4 + v; if (lrx1[v] < 0 || stroke == null || !stroke.px.ContainsKey(key)) continue; int W = cw[v], x0 = lrx0[v], w = lrx1[v] - x0 + 1;
                for (int y = lry0[v]; y <= lry1[v]; y++) { Array.Copy(stroke.px[key], y * W + x0, px[v], y * W + x0, w); Array.Copy(stroke.mi[key], y * W + x0, mi[v], y * W + x0, w); }
                Mark(v, x0, lry0[v], lrx1[v], lry1[v]);
            }
            ResetLineRects();
        }

        // Straight line on screen from a to b (0..1 viewport coordinates), laid onto whatever surface it crosses; dashes are measured along the surface.
        void DrawLine(Vector2 a, Vector2 b)
        {
            RestoreLine(); lineTracking = true; float screen = new Vector2((b.x - a.x) * rt.width, (b.y - a.y) * rt.height).magnitude;
            // A broad brush needs fewer dabs for the same edge: the gap grows with its size on screen.
            float radius = size * .5f * rt.height / (2 * Mathf.Max(.5f, dist) * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float gap = Mathf.Max(Mathf.Min(2, DabSpacing(rt.height)), radius * (linePreview ? .35f : .2f));
            int steps = Mathf.Max(1, Mathf.CeilToInt(screen / gap));
            bool hasLast = false; Vector3 last = Vector3.zero, first = Vector3.zero; float travelled = 0, cycle = Mathf.Max(.01f, (dashLen + dashGap) * size); bool gotFirst = false; lineLength = 0;
            for (int i = 0; i <= steps; i++)
            {
                Pick p; if (!Raycast(ViewRay(Vector2.Lerp(a, b, i / (float)steps)), out p) || !CanStroke(p, i == 0)) { hasLast = false; continue; }
                lineLastHit = p.point; lineHit = true;
                if (!gotFirst) { first = p.point; gotFirst = true; } lineLength = Vector3.Distance(first, p.point);
                if (hasLast) travelled += Vector3.Distance(p.point, last); last = p.point; hasLast = true;
                if (dashed && (travelled % cycle) >= Mathf.Max(.01f, dashLen - 1) * size) continue; // dab centres stop one brush width early so the round caps give the visible dash length
                Dab(p, false); foreach (var m in SymmetryCopies(p)) if (CanStroke(m)) Dab(m, false);
            }
            lineTracking = false;
        }
        void PreviewLine()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            linePreview = true; DrawLine(lastNormStart, lineNormEnd); linePreview = false;
            lineStale = false; lineDrawn = true; linePreviewMs = timer.Elapsed.TotalMilliseconds;
        }
        // The preview gives way to the exact line, with wrapping.
        void FinishLine()
        {
            if (lineDrawn || lineStale) DrawLine(lastNormStart, lineNormEnd);
            lineActive = lineStale = lineDrawn = false; ResetLineRects();
        }
        // Once a frame. A line too long to redraw smoothly waits for the pointer to rest.
        void RefreshLine()
        {
            if (lineActive && lineStale && (linePreviewMs < SmoothMs || Time.realtimeSinceStartup - lineMovedAt > RestSeconds)) PreviewLine();
        }

        // ---- gradient ----
        Vector3 PixelWorld(int v, int x, int y)
        {
            var f = frames[v]; float u = (x + .5f) / cw[v] - .5f, w = (y + .5f) / ch[v] - .5f;
            return f.centre + f.right * (u * f.width) + f.up * (w * f.height) + f.normal * depth[v][y * cw[v] + x];
        }
        // Colour runs from the current colour at A to the end colour at B. It is measured in 3D, so it carries across parts and views without seams.
        void ApplyGradient(Vector3 A, Vector3 B, int partId)
        {
            Vector3 dir = B - A; float len2 = dir.sqrMagnitude; if (len2 < 1e-6f) return; float len = Mathf.Sqrt(len2); byte matIndex = CurrentMaterial(); Color c1 = color, c2 = color2; float a1 = opacity, a2 = opacity * endOpacity;
            for (int v = 0; v < 4; v++)
            {
                int W = cw[v], H = ch[v]; bool touched = false; int minx = W, miny = H, maxx = -1, maxy = -1;
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
                {
                    int i = y * W + x, id = owner[v][i]; if (id == 0 || (partId != 0 && id != partId)) continue;
                    if (!touched) { Snapshot(v); touched = true; }
                    Vector3 P = PixelWorld(v, x, y); float t = Mathf.Clamp01(radial ? Vector3.Distance(P, A) / len : Vector3.Dot(P - A, dir) / len2);
                    Color c = Color.Lerp(c1, c2, t); float a = Mathf.Lerp(a1, a2, t); Blend(ref px[v][i], new Color32((byte)(c.r * 255 + .5f), (byte)(c.g * 255 + .5f), (byte)(c.b * 255 + .5f), 255), a); if (a > .35f) mi[v][i] = matIndex;
                    if (x < minx) minx = x; if (x > maxx) maxx = x; if (y < miny) miny = y; if (y > maxy) maxy = y;
                }
                if (touched && maxx >= 0) Mark(v, minx, miny, maxx, maxy);
            }
        }

        // ---- protect part: this livery leaves the clicked part (and its copies) without paint; paint already there is only hidden ----
        bool rebuildPending;
        void ToggleProtect(string key, bool wholeMesh = false)
        {
            var set = LiveryPainter.Instance.ProtectedParts;
            undo.Add(new Step { protection = KeepOffData.ToggleGeometry(set, key, wholeMesh) });
            redo.Clear();
            TrimUndo();
            chainActive = false;
            objectStatus = set.Contains(key) ? "Surface masked. Its paint is kept." : "Surface unmasked.";
            rebuildPending = true;
            Touch();
        }

        // ---- mouse handling (called from the viewport) ----
        bool ToolMouseDown(Vector2 mouse, Vector2 normalised)
        {
            if (tool == Tool.Line) { LineDown(mouse, normalised); return true; }
            if (tool == Tool.Gradient || tool == Tool.Band)
            {
                Pick p; if (!Raycast(ViewRay(normalised), out p)) { objectStatus = "Start on the craft."; return true; }
                BeginStroke(); gradDrag = true; gradA = p.point; gradPartId = (tool == Tool.Band ? !bandOnePart : wholeCraft) ? 0 : p.clone.partId; gradStartMouse = gradEndMouse = mouse; return true;
            }
            return false;
        }
        Vector2 lastNormStart;
        bool ToolMouseDrag(Vector2 mouse, Func<Vector2, Vector2> norm)
        {
            if (lineActive)
            {
                Vector2 end = mouse;
                if (Event.current.shift) { Vector2 d = mouse - lineStartMouse; float ang = Mathf.Round(Mathf.Atan2(d.y, d.x) / (Mathf.PI / 12f)) * (Mathf.PI / 12f); end = lineStartMouse + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * d.magnitude; }
                lineEndMouse = end; lineNormEnd = norm(end); lineStale = true; lineMovedAt = Time.realtimeSinceStartup; return true;
            }
            if (gradDrag) { gradEndMouse = mouse; return true; }
            return false;
        }
        bool ToolMouseUp(Vector2 mouse, Func<Vector2, Vector2> norm)
        {
            if (lineActive) { LineUp(norm, mouse); return true; }
            if (gradDrag)
            {
                gradDrag = false; Pick p;
                bool onCraft = Raycast(ViewRay(norm(mouse)), out p);
                if (tool == Tool.Band) ApplyBand(gradA, onCraft ? p.point : gradA, gradPartId);
                else if (onCraft) { ApplyGradient(gradA, p.point, gradPartId); objectStatus = (radial ? "Radial" : "Linear") + " gradient applied."; }
                EndStroke(); return true;
            }
            return false;
        }
        void DrawToolOverlays(Rect view)
        {
            DrawStrokeGuides(view); DrawRepeatOverlay(view);
            if (lineActive) { Line(lineStartMouse, lineEndMouse, new Color(1, 1, 1, .5f), 1); GUI.Label(new Rect(lineEndMouse.x + 10, lineEndMouse.y - 12, 120, 22), lineLength.ToString("0.00", CultureInfo.InvariantCulture) + " m"); }
            if (gradDrag)
            {
                Line(gradStartMouse, gradEndMouse, new Color(1, .85f, .2f, .95f), 2); var s = GUI.color;
                GUI.color = color; GUI.DrawTexture(new Rect(gradStartMouse.x - 7, gradStartMouse.y - 7, 14, 14), Texture2D.whiteTexture); GUI.color = tool == Tool.Band ? color : color2; GUI.DrawTexture(new Rect(gradEndMouse.x - 7, gradEndMouse.y - 7, 14, 14), Texture2D.whiteTexture); GUI.color = s;
            }
        }
    }
}
