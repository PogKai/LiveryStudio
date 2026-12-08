using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Polygon mask: points clicked on the surface outline an area; what the camera sees inside it is masked.
    public sealed partial class Paint3D
    {
        readonly List<Vector3> polyPoints = new List<Vector3>(); // world, without Shift
        readonly List<bool> polySharp = new List<bool>();
        bool polyClosed, polySmooth = true, polyUnmask, polyRightMoved;
        int polyDrag = -1, polyPicked = -1, polyRight = -1;
        string polyKey = "", polyShownKey = ""; float polyKeySince;
        const int PolyMaxPoints = 64, PolySamples = 12;
        const float PolyGrab = 9, PolyEdgeGrab = 7, PolyRest = .15f;

        bool PolygonActive { get { return tool == Tool.Protect && maskMode == MaskMode.Polygon; } }
        bool PolygonDrawing { get { return PolygonActive && polyPoints.Count > 0; } }

        void CancelPoly()
        {
            bool had = polyPoints.Count > 0;
            polyPoints.Clear(); polySharp.Clear(); polyClosed = false; polyDrag = polyPicked = polyRight = -1;
            if (polyShownKey != "") { ClearHighlight(); polyShownKey = ""; }
            if (had && PolygonActive) status = "Polygon cancelled.";
        }

        void RemovePolyPoint(int index)
        {
            if (polyPoints.Count == 0) return;
            if (index < 0 || index >= polyPoints.Count) index = polyPoints.Count - 1;
            polyPoints.RemoveAt(index); polySharp.RemoveAt(index); polyPicked = -1;
            if (polyPoints.Count < 3) polyClosed = false;
            status = polyPoints.Count == 0 ? "Polygon cancelled." : "Point removed.";
        }

        // The nearest clone surface under the pointer, glass included.
        // A ray from the projection matrix itself: Camera.ViewportPointToRay can be a few pixels off what the camera draws.
        Ray PolyRay(Vector2 normalised, Matrix4x4? unproject = null)
        {
            var inv = unproject ?? (cam.projectionMatrix * cam.worldToCameraMatrix).inverse; float nx = normalised.x * 2 - 1, ny = normalised.y * 2 - 1;
            Vector3 near = inv.MultiplyPoint(new Vector3(nx, ny, -1)), far = inv.MultiplyPoint(new Vector3(nx, ny, 1));
            return new Ray(near, far - near);
        }
        bool PolyHit(Vector2 normalised, out Vector3 world)
        {
            world = default(Vector3); RaycastHit hit;
            if (!Physics.Raycast(PolyRay(normalised), out hit, 500, 1 << CloneLayer, QueryTriggerInteraction.Ignore) || !byCollider.ContainsKey(hit.collider)) return false;
            world = hit.point - Shift; return true;
        }
        // Off the aircraft a point takes the depth of the nearest surface beside it, or of point "near", so outlines can follow the silhouette.
        bool PolyPlace(Vector2 normalised, out Vector3 world, int near)
        {
            if (PolyHit(normalised, out world)) return true;
            var ray = PolyRay(normalised); float depth = -1; Vector3 beside;
            for (int ring = 1; ring <= 8 && depth < 0; ring++)
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.PI / 8, r = ring * .008f;
                    if (!PolyHit(normalised + new Vector2(Mathf.Cos(a) * r * cam.pixelHeight / cam.pixelWidth, Mathf.Sin(a) * r), out beside)) continue;
                    float d = Vector3.Dot(beside + Shift - ray.origin, ray.direction); if (depth < 0 || d < depth) depth = d;
                }
            if (depth < 0 && near >= 0 && near < polyPoints.Count) depth = Vector3.Dot(polyPoints[near] + Shift - ray.origin, ray.direction);
            if (depth <= 0) return false;
            world = ray.origin + ray.direction * depth - Shift; return true;
        }

        int PolyPointAt(Vector2 mouse, Rect view)
        {
            int best = -1; float bestDistance = PolyGrab;
            for (int i = 0; i < polyPoints.Count; i++)
            {
                Vector2 s; if (!ToScreen(polyPoints[i], view, out s)) continue;
                float d = (s - mouse).magnitude; if (d <= bestDistance) { bestDistance = d; best = i; }
            }
            return best;
        }

        // The edge (from point i to i+1) under the pointer, or -1.
        int PolyEdgeAt(Vector2 mouse, Rect view)
        {
            if (!polyClosed) return -1;
            var screen = PolyScreen(view); if (screen == null) return -1;
            var outline = PolyOutline(screen, true); int best = -1; float bestDistance = PolyEdgeGrab;
            for (int k = 0; k < outline.Count; k++)
            {
                float d = SegmentDistance(mouse, outline[k], outline[(k + 1) % outline.Count]);
                if (d < bestDistance) { bestDistance = d; best = k / PolySamples; }
            }
            return best;
        }
        static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a; float t = ab.sqrMagnitude < 1e-6f ? 0 : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (a + ab * t - p).magnitude;
        }

        void PolyDown(Vector2 mouse, Vector2 normalised, Rect view, bool shift)
        {
            int at = PolyPointAt(mouse, view);
            if (at == 0 && !polyClosed && polyPoints.Count >= 3) { polyClosed = true; status = "Shape closed. Drag points, click an edge to add one, then press Enter to " + (polyUnmask ? "unmask." : "mask."); return; }
            if (at >= 0)
            {
                if (shift) { polySharp[at] = !polySharp[at]; status = polySharp[at] ? "Sharp point." : "Smooth point."; return; }
                polyDrag = polyPicked = at; return;
            }
            Vector3 world;
            int edge = PolyEdgeAt(mouse, view);
            if (edge >= 0)
            {
                if (polyPoints.Count >= PolyMaxPoints || !PolyPlace(normalised, out world, edge)) return;
                polyPoints.Insert(edge + 1, world); polySharp.Insert(edge + 1, shift); polyDrag = polyPicked = edge + 1; return;
            }
            if (polyClosed) { status = "Drag a point, click an edge to add one, Enter to apply, Esc to cancel."; return; }
            if (polyPoints.Count >= PolyMaxPoints) { status = "A polygon can have " + PolyMaxPoints + " points. Press Enter to close it."; return; }
            if (!PolyPlace(normalised, out world, polyPoints.Count - 1)) { status = "Start the shape on the aircraft."; return; }
            polyPoints.Add(world); polySharp.Add(shift); polyPicked = polyPoints.Count - 1;
            status = polyPoints.Count < 3 ? "Keep clicking around the area. Shift+click: sharp point." : "Click the first point or press Enter to close the shape.";
        }

        void PolyDragTo(Vector2 normalised)
        {
            Vector3 world; if (polyDrag >= 0 && polyDrag < polyPoints.Count && PolyPlace(normalised, out world, polyDrag)) polyPoints[polyDrag] = world;
        }

        void PolyRightDown(Vector2 mouse, Rect view) { polyRight = PolyPointAt(mouse, view); polyRightMoved = false; }
        void PolyRightUp()
        {
            if (polyRight >= 0 && !polyRightMoved) RemovePolyPoint(polyRight);
            polyRight = -1;
        }

        void PolyConfirm()
        {
            if (polyPoints.Count < 3) { status = "A polygon needs at least three points."; return; }
            if (!polyClosed) { polyClosed = true; status = "Shape closed. Press Enter again to " + (polyUnmask ? "unmask." : "mask."); return; }
            ApplyPoly();
        }

        void ApplyPoly()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = PolyCompute(out int[][] boxes);
            if (result == null) { status = "Turn the view so the whole shape is in front of the camera."; return; }
            long count = 0;
            BeginStroke();
            for (int v = 0; v < 4; v++)
            {
                if (result[v] == null) continue;
                var mask = MaskToChange(v); var got = result[v];
                for (int i = 0; i < got.Length; i++) if (got[i]) { mask[i] = !polyUnmask; count++; }
                Mark(v, boxes[v][0], boxes[v][1], boxes[v][2], boxes[v][3]);
            }
            EndStroke();
            Debug.Log("[Studio] polygon mask: " + polyPoints.Count + " points, " + count + " px " + (polyUnmask ? "unmasked" : "masked") + " in " + watch.ElapsedMilliseconds + " ms");
            CancelPoly();
            status = count == 0 ? "Nothing visible inside the shape." : polyUnmask ? "Area unmasked." : "Area masked. Ctrl+Z undoes it.";
        }

        // Called every frame in place of the fill preview: refreshes the highlight once the shape and camera rest.
        void PolyRefresh()
        {
            if (polyPoints.Count < 3 || polyDrag >= 0 || orbiting || panning)
            {
                if (polyPoints.Count < 3 && polyShownKey != "") { ClearHighlight(); polyShownKey = ""; }
                return;
            }
            var key = new System.Text.StringBuilder();
            for (int i = 0; i < polyPoints.Count; i++) key.Append(polyPoints[i].ToString("F4")).Append(polySharp[i] ? 's' : 'r');
            key.Append(polySmooth).Append(SymmetryName()).Append(cam.transform.position.ToString("F4")).Append(cam.transform.rotation.ToString("F5")).Append(cam.fieldOfView);
            string now = key.ToString();
            if (now != polyKey) { polyKey = now; polyKeySince = Time.realtimeSinceStartup; return; }
            if (now == polyShownKey || Time.realtimeSinceStartup - polyKeySince < PolyRest) return;
            ClearHighlight();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = PolyCompute(out int[][] boxes);
            polyShownKey = now;
            if (result == null) return;
            for (int v = 0; v < 4; v++)
            {
                if (result[v] == null) continue;
                fillShown[v] = result[v]; fillShownBox[v] = boxes[v]; Mark(v, boxes[v][0], boxes[v][1], boxes[v][2], boxes[v][3]);
            }
            Debug.Log("[Studio] polygon preview in " + watch.ElapsedMilliseconds + " ms");
        }

        // ---------- geometry ----------
        // Points in GUI coordinates, or null if one is behind the camera.
        List<Vector2> PolyScreen(Rect view)
        {
            var screen = new List<Vector2>(polyPoints.Count);
            foreach (var p in polyPoints) { Vector2 s; if (!ToScreen(p, view, out s)) return null; screen.Add(s); }
            return screen;
        }

        // Hermite curve through the points with Catmull-Rom tangents; a sharp point (or Straight) has no tangent.
        List<Vector2> PolyOutline(List<Vector2> pts, bool closed)
        {
            int n = pts.Count; var outline = new List<Vector2>(n * PolySamples);
            if (n < 2) { outline.AddRange(pts); return outline; }
            var tangent = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                if (!polySmooth || polySharp[i]) continue;
                Vector2 before = closed || i > 0 ? pts[(i - 1 + n) % n] : pts[i], after = closed || i < n - 1 ? pts[(i + 1) % n] : pts[i];
                tangent[i] = (after - before) * .5f;
            }
            int segments = closed ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = pts[i], b = pts[(i + 1) % n], ta = tangent[i], tb = tangent[(i + 1) % n];
                for (int k = 0; k < PolySamples; k++)
                {
                    float t = (float)k / PolySamples, t2 = t * t, t3 = t2 * t;
                    outline.Add((2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * ta + (-2 * t3 + 3 * t2) * b + (t3 - t2) * tb);
                }
            }
            if (!closed) outline.Add(pts[n - 1]);
            return outline;
        }

        // Maps from each symmetry copy back to the drawn side; the first is the shape itself.
        List<Matrix4x4> PolyCopies()
        {
            var maps = new List<Matrix4x4> { Matrix4x4.identity };
            if (!mirror) return maps;
            if (!RadialOn) { maps.Add(AffineOf(p => MirrorPivot + Symmetry.Reflect(p - MirrorPivot, MirrorNormal))); return maps; }
            for (int k = 1; k < radialCount; k++) { float back = -360f * k / radialCount; maps.Add(AffineOf(p => Symmetry.Around(p, symmetryAxis, RadialDirection, back))); }
            return maps;
        }
        static Matrix4x4 AffineOf(System.Func<Vector3, Vector3> f)
        {
            Vector3 o = f(Vector3.zero), x = f(Vector3.right) - o, y = f(Vector3.up) - o, z = f(Vector3.forward) - o;
            var m = Matrix4x4.identity; m.SetColumn(0, x); m.SetColumn(1, y); m.SetColumn(2, z); m.SetColumn(3, new Vector4(o.x, o.y, o.z, 1));
            return m;
        }

        // The view pixels inside the shape that the camera sees, plus each view's changed box.
        bool[][] PolyCompute(out int[][] boxes)
        {
            boxes = new int[4][];
            int rw = rt.width, rh = rt.height;
            // the outline in render-texture pixels, y up
            var pts = new List<Vector2>(polyPoints.Count);
            foreach (var p in polyPoints) { Vector3 s = cam.WorldToScreenPoint(p + Shift); if (s.z <= 0) return null; pts.Add(new Vector2(s.x, s.y)); }
            var outline = PolyOutline(pts, true);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var q in outline) { minX = Mathf.Min(minX, q.x); minY = Mathf.Min(minY, q.y); maxX = Mathf.Max(maxX, q.x); maxY = Mathf.Max(maxY, q.y); }
            int bx0 = Mathf.Max(0, Mathf.FloorToInt(minX)), by0 = Mathf.Max(0, Mathf.FloorToInt(minY)), bx1 = Mathf.Min(rw - 1, Mathf.CeilToInt(maxX)), by1 = Mathf.Min(rh - 1, Mathf.CeilToInt(maxY));
            if (bx1 < bx0 || by1 < by0) return new bool[4][];
            int bw = bx1 - bx0 + 1, bh = by1 - by0 + 1;
            var inside = new bool[bw * bh]; var crossings = new List<float>();
            for (int y = 0; y < bh; y++)
            {
                float sy = by0 + y + .5f; crossings.Clear();
                for (int k = 0; k < outline.Count; k++)
                {
                    Vector2 a = outline[k], b = outline[(k + 1) % outline.Count];
                    if ((a.y <= sy) != (b.y <= sy)) crossings.Add(a.x + (sy - a.y) / (b.y - a.y) * (b.x - a.x));
                }
                crossings.Sort();
                for (int c = 0; c + 1 < crossings.Count; c += 2)
                    for (int x = Mathf.Max(0, Mathf.CeilToInt(crossings[c] - .5f - bx0)); x <= Mathf.Min(bw - 1, Mathf.FloorToInt(crossings[c + 1] - .5f - bx0)); x++) inside[y * bw + x] = true;
            }

            // the nearest surface depth on a coarse grid; glass is looked through
            Vector3 eye = cam.transform.position, forward = cam.transform.forward;
            var project = cam.projectionMatrix * cam.worldToCameraMatrix; var unproject = project.inverse;
            int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(bw * (float)bh / 60000f)));
            int gw = (bw + step - 1) / step, gh = (bh + step - 1) / step;
            var hits = new float[gw * gh];
            for (int gy = 0; gy < gh; gy++)
                for (int gx = 0; gx < gw; gx++)
                {
                    int x = Mathf.Min(bw - 1, gx * step + step / 2), y = Mathf.Min(bh - 1, gy * step + step / 2);
                    hits[gy * gw + gx] = SurfaceDepth(PolyRay(new Vector2((bx0 + x + .5f) / rw, (by0 + y + .5f) / rh), unproject), eye, forward);
                }
            // an empty cell on a silhouette takes its neighbours' depth, so surfaces behind the edge stay hidden
            var nearest = (float[])hits.Clone();
            for (int gy = 0; gy < gh; gy++)
                for (int gx = 0; gx < gw; gx++)
                {
                    if (hits[gy * gw + gx] != float.MaxValue) continue;
                    for (int ny = Mathf.Max(0, gy - 1); ny <= Mathf.Min(gh - 1, gy + 1); ny++)
                        for (int nx = Mathf.Max(0, gx - 1); nx <= Mathf.Min(gw - 1, gx + 1); nx++)
                            nearest[gy * gw + gx] = Mathf.Min(nearest[gy * gw + gx], hits[ny * gw + nx]);
                }
            float pixelSize = cam.orthographic ? 2 * cam.orthographicSize / rh : 2 * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) / rh;

            var result = new bool[4][];
            foreach (var map in PolyCopies())
            {
                var toClip = project * Matrix4x4.Translate(Shift) * map;
                var toEye = Matrix4x4.Translate(Shift) * map;
                Vector4 eyeRow = toEye.transpose * new Vector4(forward.x, forward.y, forward.z, -Vector3.Dot(eye, forward)); // depth = eyeRow . (world, 1)
                for (int v = 0; v < 4; v++)
                {
                    var f = frames[v]; int W = cw[v], H = ch[v]; var own = owner[v]; var deep = depth[v];
                    if (own == null) continue;
                    // a view pixel's world point is linear in (x, y, depth), so clip space is too
                    Vector3 origin = f.centre - f.right * (f.width * .5f) - f.up * (f.height * .5f) + f.right * (f.width * .5f / W) + f.up * (f.height * .5f / H);
                    Vector4 c0 = toClip * new Vector4(origin.x, origin.y, origin.z, 1), cx_ = toClip * (Vector4)(f.right * (f.width / W)), cy_ = toClip * (Vector4)(f.up * (f.height / H)), cn = toClip * (Vector4)f.normal;
                    float z0 = Vector4.Dot(eyeRow, new Vector4(origin.x, origin.y, origin.z, 1)), zx = Vector4.Dot(eyeRow, (Vector4)(f.right * (f.width / W))), zy = Vector4.Dot(eyeRow, (Vector4)(f.up * (f.height / H))), zn = Vector4.Dot(eyeRow, (Vector4)f.normal);
                    for (int py = 0; py < H; py++)
                    {
                        float rx = c0.x + py * cy_.x, ry = c0.y + py * cy_.y, rwv = c0.w + py * cy_.w, rz = z0 + py * zy;
                        for (int px_ = 0; px_ < W; px_++)
                        {
                            int i = py * W + px_; if (own[i] == 0) continue;
                            float d = deep[i], w = rwv + px_ * cx_.w + d * cn.w;
                            if (w <= 0) continue;
                            float sx = ((rx + px_ * cx_.x + d * cn.x) / w * .5f + .5f) * rw, sy = ((ry + px_ * cx_.y + d * cn.y) / w * .5f + .5f) * rh;
                            if (sx < bx0 || sy < by0) continue;
                            int ix = (int)sx - bx0, iy = (int)sy - by0;
                            if (ix >= bw || iy >= bh || !inside[iy * bw + ix]) continue;
                            float z = rz + px_ * zx + d * zn;
                            float slack = .03f + 3 * step * pixelSize * (cam.orthographic ? 1 : z);
                            if (z > nearest[Mathf.Min(gh - 1, iy / step) * gw + Mathf.Min(gw - 1, ix / step)] + slack) continue;
                            if (result[v] == null) { result[v] = new bool[W * H]; boxes[v] = new[] { W, H, -1, -1 }; }
                            result[v][i] = true; var box = boxes[v];
                            if (px_ < box[0]) box[0] = px_; if (py < box[1]) box[1] = py; if (px_ > box[2]) box[2] = px_; if (py > box[3]) box[3] = py;
                        }
                    }
                }
            }
            return result;
        }

        float SurfaceDepth(Ray ray, Vector3 eye, Vector3 forward)
        {
            for (int k = 0; k < 6; k++)
            {
                RaycastHit hit;
                if (!Physics.Raycast(ray, out hit, 1000, 1 << CloneLayer, QueryTriggerInteraction.Ignore)) return float.MaxValue;
                Clone info;
                if (byCollider.TryGetValue(hit.collider, out info) && info.glass) { ray.origin = hit.point + ray.direction * .002f; continue; }
                return Vector3.Dot(hit.point - eye, forward);
            }
            return float.MaxValue;
        }

        // ---------- overlay ----------
        void DrawPolyOverlay(Rect view)
        {
            if (!PolygonActive || polyPoints.Count == 0) return;
            var screen = PolyScreen(view); if (screen == null) return;
            var edge = new Color(1f, .85f, .2f, .95f);
            var outline = PolyOutline(screen, polyClosed);
            for (int k = 0; k + 1 < outline.Count; k++) Line(outline[k], outline[k + 1], edge, 2);
            if (polyClosed && outline.Count > 1) Line(outline[outline.Count - 1], outline[0], edge, 2);
            bool over = view.Contains(freePointer);
            if (!polyClosed && over && polyDrag < 0)
            {
                Line(screen[screen.Count - 1], freePointer, new Color(1, 1, 1, .6f), 1);
                if (screen.Count >= 2) Line(freePointer, screen[0], new Color(1, 1, 1, .25f), 1);
            }
            int hover = over ? PolyPointAt(freePointer, view) : -1;
            for (int i = 0; i < screen.Count; i++)
            {
                var fill = polySharp[i] ? new Color(1f, .55f, .2f) : Color.white;
                if (i == 0 && !polyClosed && screen.Count >= 3) fill = new Color(.3f, 1f, .5f);
                Dot(screen[i], i == hover || i == polyDrag ? 6 : i == polyPicked ? 5 : 4, fill);
            }
        }
    }
}
