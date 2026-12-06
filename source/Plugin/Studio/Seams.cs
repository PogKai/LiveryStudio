using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Overlaps the four views where they meet on a surface.
    public sealed partial class Paint3D
    {
        // View pixels each side paints past a join, and how much farther a surface must be to give way.
        const float SeamMargin = 3f, SeamBehind = .05f;

        // View pixels added past a join.
        readonly bool[][] past = new bool[4][];

        void OverlapSeams()
        {
            for (int v = 0; v < 4; v++) past[v] = new bool[owner[v].Length];
            foreach (var clone in cloneOrder)
            {
                if (!clone.paintable || clone.triView == null) continue;
                var tris = clone.mesh.triangles; var verts = clone.mesh.vertices;
                // meshes split vertices along hard edges, so neighbours are matched by position
                var welded = new int[verts.Length]; var places = new Dictionary<Vector3Int, int>();
                for (int i = 0; i < verts.Length; i++)
                {
                    var key = Vector3Int.RoundToInt(verts[i] * 2000);
                    if (!places.TryGetValue(key, out welded[i])) places[key] = welded[i] = i;
                }
                var views = new Dictionary<long, int>(); // bit per view that paints a triangle on the edge
                for (int t = 0; t < clone.triView.Length; t++)
                    if (clone.triView[t] >= 0)
                        for (int e = 0; e < 3; e++)
                        {
                            long edge = Edge(welded, tris, t, e);
                            views.TryGetValue(edge, out int had); views[edge] = had | 1 << clone.triView[t];
                        }
                for (int t = 0; t < clone.triView.Length; t++)
                {
                    int view = clone.triView[t]; if (view < 0) continue;
                    int seams = 0;
                    for (int e = 0; e < 3; e++) if ((views[Edge(welded, tris, t, e)] & ~(1 << view)) != 0) seams |= 1 << e;
                    if (seams != 0) RasterPast(view, seams, clone.world.MultiplyPoint3x4(verts[tris[t * 3]]), clone.world.MultiplyPoint3x4(verts[tris[t * 3 + 1]]), clone.world.MultiplyPoint3x4(verts[tris[t * 3 + 2]]), clone.partId);
                }
            }
        }

        // Paint saved without the overlap stops at the joins, so carry it into the added pixels.
        void ExtendSavedPaint()
        {
            var near = new List<Vector2Int>();
            for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) if (x * x + y * y > 0 && x * x + y * y <= 16) near.Add(new Vector2Int(x, y));
            near.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
            for (int v = 0; v < 4; v++)
                foreach (var sheet in sheets)
                {
                    var pixels = PixelsOf(sheet, v); if (pixels == null) continue;
                    var materials = MaterialsOf(sheet, v); int W = cw[v], H = ch[v];
                    var found = new List<KeyValuePair<int, int>>(); // applied afterwards so paint doesn't creep
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        if (!past[v][i] || pixels[i].a != 0) continue;
                        foreach (var step in near)
                        {
                            int x = i % W + step.x, y = i / W + step.y; if (x < 0 || y < 0 || x >= W || y >= H) continue;
                            int from = y * W + x; if (past[v][from] || pixels[from].a == 0) continue;
                            found.Add(new KeyValuePair<int, int>(i, from)); break;
                        }
                    }
                    foreach (var pair in found) { pixels[pair.Key] = pixels[pair.Value]; materials[pair.Key] = materials[pair.Value]; }
                }
        }

        // Edge e runs between the two corners other than corner e.
        static long Edge(int[] welded, int[] tris, int t, int e)
        {
            int a = welded[tris[t * 3 + (e + 1) % 3]], b = welded[tris[t * 3 + (e + 2) % 3]];
            return a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;
        }

        // Extends one triangle past its seam edges, over empty pixels and surfaces well behind it.
        void RasterPast(int view, int seams, Vector3 a, Vector3 b, Vector3 c, int id)
        {
            var f = frames[view]; int W = cw[view], H = ch[view];
            Vector3 faces = Vector3.Cross(b - a, c - a).normalized; if (Vector3.Dot(faces, f.normal) < 0) faces = -faces;
            if (Vector3.Dot(faces, f.normal) < .3f) return; // too edge-on to extend its plane
            var size = new Vector2(W, H);
            Vector2 pa = Vector2.Scale(UV(f, a), size), pb = Vector2.Scale(UV(f, b), size), pc = Vector2.Scale(UV(f, c), size);
            float det = (pb.y - pc.y) * (pa.x - pc.x) + (pc.x - pb.x) * (pa.y - pc.y); if (Mathf.Abs(det) < 1e-6f) return;
            // barycentric weight per pixel of distance from each edge
            float perA = (pc - pb).magnitude / Mathf.Abs(det), perB = (pa - pc).magnitude / Mathf.Abs(det), perC = (pb - pa).magnitude / Mathf.Abs(det);
            float minA = -perA * ((seams & 1) != 0 ? SeamMargin : .5f), minB = -perB * ((seams & 2) != 0 ? SeamMargin : .5f), minC = -perC * ((seams & 4) != 0 ? SeamMargin : .5f);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, pb.x, pc.x) - SeamMargin)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(pa.x, pb.x, pc.x) + SeamMargin));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, pb.y, pc.y) - SeamMargin)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(pa.y, pb.y, pc.y) + SeamMargin));
            float da = Depth(f, a), db = Depth(f, b), dc = Depth(f, c);
            int facing = SurfaceFill.Pack(faces);
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                float qx = x + .5f, qy = y + .5f;
                float l1 = ((pb.y - pc.y) * (qx - pc.x) + (pc.x - pb.x) * (qy - pc.y)) / det, l2 = ((pc.y - pa.y) * (qx - pc.x) + (pa.x - pc.x) * (qy - pc.y)) / det, l3 = 1 - l1 - l2;
                if (l1 < minA || l2 < minB || l3 < minC) continue;
                float dz = l1 * da + l2 * db + l3 * dc; int i = y * W + x;
                if (owner[view][i] == 0 || dz - depth[view][i] > SeamBehind) { depth[view][i] = dz; owner[view][i] = id; facet[view][i] = facing; past[view][i] = true; }
            }
        }
    }
}
