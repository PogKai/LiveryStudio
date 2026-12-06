using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Optional: surfaces lying one above another in a view stop sharing its pixels. A hidden surface is painted from a
    // view that can see it, or not at all. The same triangles are left out on Apply.
    public sealed partial class Paint3D
    {
        bool separateStacked;
        const float StackGap = .05f;

        // Apply's own rule for which surfaces a view's decal can take (see TrimTarget).
        bool ViewCanTake(int v, Vector3 facing)
        {
            return Vector3.Dot(facing, frames[v].normal) > .025f && (v < 2 || Vector3.Dot(facing, frames[0].normal) <= .52f);
        }

        bool PointUnder(int v, Vector3 point)
        {
            var uv = UV(frames[v], point);
            int x = (int)(uv.x * cw[v]), y = (int)(uv.y * ch[v]);
            float own = Depth(frames[v], point);
            // every pixel round it must be higher, so edges and steep slopes don't count as covered
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= cw[v] || ny >= ch[v]) return false;
                    int i = ny * cw[v] + nx;
                    if (owner[v][i] == 0 || depth[v][i] - own < StackGap) return false;
                }
            return true;
        }

        // Mostly covered counts: on a real model (a cockpit over its intake duct) many covered triangles stick out a little.
        bool TriangleUnder(int v, Vector3 a, Vector3 b, Vector3 c)
        {
            const int Rows = 5;
            int under = 0, samples = 0;
            for (int i = 0; i < Rows; i++)
                for (int j = 0; j < Rows - i; j++)
                {
                    float u = (i + 1f / 3) / Rows, w = (j + 1f / 3) / Rows;
                    samples++;
                    if (PointUnder(v, a + (b - a) * u + (c - a) * w)) under++;
                }
            return under * 2 >= samples;
        }

        struct Move { public Clone clone; public int view; public Vector3 a, b, c; }

        // Runs once every mesh is in the owner maps, since anything on the craft can cover a surface.
        void SeparateStacked()
        {
            foreach (var clone in cloneOrder) clone.stacked = null;
            if (!separateStacked) return;
            var moves = new List<Move>();
            var changed = new HashSet<Clone>();
            int hidden = 0;
            foreach (var clone in cloneOrder)
            {
                if (!clone.paintable) continue;
                var tris = clone.mesh.triangles; var verts = clone.mesh.vertices; var normals = clone.mesh.normals;
                var normalMatrix = clone.world.inverse.transpose;
                for (int t = 0; t < clone.triView.Length; t++)
                {
                    int own = clone.triView[t]; if (own < 0) continue;
                    Vector3 a = clone.world.MultiplyPoint3x4(verts[tris[t * 3]]), b = clone.world.MultiplyPoint3x4(verts[tris[t * 3 + 1]]), c = clone.world.MultiplyPoint3x4(verts[tris[t * 3 + 2]]);
                    Vector3 facing = Facing(normalMatrix, tris, verts, normals, t, a, b, c);
                    int best = -1; float most = .2f; bool coveredHere = false;
                    for (int v = 0; v < 4; v++)
                    {
                        if (v != own && !ViewCanTake(v, facing)) continue;
                        if (TriangleUnder(v, a, b, c))
                        {
                            if (clone.stacked == null) clone.stacked = new bool[4][];
                            if (clone.stacked[v] == null) clone.stacked[v] = new bool[clone.triView.Length];
                            clone.stacked[v][t] = true;
                            if (v == own) coveredHere = true;
                        }
                        else if (v != own && Vector3.Dot(facing, frames[v].normal) > most) { best = v; most = Vector3.Dot(facing, frames[v].normal); }
                    }
                    if (!coveredHere) continue;
                    clone.triView[t] = best; changed.Add(clone);
                    if (best < 0) hidden++; else moves.Add(new Move { clone = clone, view = best, a = a, b = b, c = c });
                }
            }
            // Moved triangles join their new views only now, so they don't change what counted as covered.
            foreach (var m in moves) Raster(m.view, frames[m.view], m.a, m.b, m.c, m.clone.partId);
            foreach (var clone in changed) BuildOverlay(clone);
            Debug.Log("[Studio] hidden surfaces separated: " + moves.Count + " triangles moved to a view that sees them, " + hidden + " left bare");
        }

        // The triangles Apply must leave out, listed for each part and view in the form its skip rules read.
        Dictionary<string, string> StackedRules()
        {
            var rules = new Dictionary<string, string>();
            foreach (var clone in cloneOrder)
            {
                if (clone.stacked == null) continue;
                for (int v = 0; v < 4; v++)
                {
                    if (clone.stacked[v] == null) continue;
                    string rule = PaintKit.InstanceKey(clone.part, clone.meshName) + "~" + clone.mesh.vertexCount + "~" + KeepOffData.Write(clone.stacked[v]);
                    string key = LiveryPainter.StackedKey(clone.part, v);
                    rules[key] = rules.TryGetValue(key, out string had) ? had + ";" + rule : rule;
                }
            }
            return rules;
        }
    }
}
