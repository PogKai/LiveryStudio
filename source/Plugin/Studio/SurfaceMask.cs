using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LiveryStudio
{
    // Whole surfaces kept out of the paint: their rules, clicks and highlight.
    public sealed partial class Paint3D
    {
        Material excludedMaterial;

        // The surfaces a rule keeps bare are tinted like the painted mask.
        void ShowExcluded(Clone info, List<int> triangles)
        {
            if (info.excluded != null) { Destroy(info.excluded.GetComponent<MeshFilter>().sharedMesh); Destroy(info.excluded.gameObject); info.excluded = null; }
            if (triangles.Count == 0) return;
            if (excludedMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default"); if (shader == null) return;
                excludedMaterial = new Material(shader) { color = new Color(.92f, .2f, .31f, .5f), renderQueue = 3100 };
            }
            var verts = info.mesh.vertices; var normals = LiftDirections.For(verts, info.mesh.normals); var all = info.mesh.triangles;
            var scale = info.tf.localScale;
            float push = .004f / Mathf.Max(.01f, (scale.x + scale.y + scale.z) / 3f);
            var lifted = new Vector3[triangles.Count * 3]; var indices = new int[lifted.Length];
            for (int i = 0; i < lifted.Length; i++)
            {
                int vi = all[triangles[i / 3] * 3 + i % 3];
                lifted[i] = verts[vi] + (normals.Length == verts.Length ? normals[vi] * push : Vector3.zero); indices[i] = i;
            }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = lifted, triangles = indices };
            var go = new GameObject("excluded"); go.layer = CloneLayer; go.transform.SetParent(info.tf, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            info.excluded = go.AddComponent<MeshRenderer>(); info.excluded.sharedMaterial = excludedMaterial;
            info.excluded.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; info.excluded.receiveShadows = false;
            info.excluded.enabled = MaskShown;
        }

        // The rule that keeps this triangle bare, or null.
        string RuleAt(Clone info, int triangle)
        {
            var mesh = info.mesh; var tris = mesh.triangles; var verts = mesh.vertices;
            var centre = (verts[tris[triangle * 3]] + verts[tris[triangle * 3 + 1]] + verts[tris[triangle * 3 + 2]]) / 3;
            string instance = PaintKit.InstanceKey(info.part, info.meshName);
            foreach (var rule in LiveryPainter.Instance.ProtectedParts)
            {
                if (rule == info.key) return rule;
                var covers = PaintKit.HideRule(new[] { rule }, info.key, instance, mesh);
                if (covers != null && covers(triangle, centre)) return rule;
            }
            return null;
        }

        // A click on an open surface excludes it; a click on a highlighted one brings it back. Symmetry copies follow.
        void ProtectClick(Vector2 normalised)
        {
            Pick p; pickAnySurface = true;
            try
            {
                if (!Raycast(ViewRay(normalised), out p)) return;
                var set = LiveryPainter.Instance.ProtectedParts;
                var before = new HashSet<string>(set, set.Comparer);
                bool remove = RuleAt(p.clone, p.triangle) != null;
                var targets = new List<Pick>(SymmetryCopies(p)); targets.Insert(0, p);
                foreach (var target in targets)
                {
                    var info = target.clone; string rule = RuleAt(info, target.triangle);
                    if (remove) { if (rule != null) set.Remove(rule); }
                    else if (rule == null) KeepOffData.ToggleGeometry(set, maskMode == MaskMode.Mesh ? info.key : info.key + "#" + info.island[target.triangle], maskMode == MaskMode.Mesh);
                }
                SurfacesChanged(before, remove ? "Surface unmasked." : "Surface masked. Its paint is kept.");
            }
            finally { pickAnySurface = false; }
        }

        void ClearSurfaceMasks()
        {
            var set = LiveryPainter.Instance.ProtectedParts;
            if (set.Count == 0) return;
            var before = new HashSet<string>(set, set.Comparer);
            set.Clear();
            SurfacesChanged(before, "All excluded surfaces take paint again.");
        }

        bool canopyFound; // set when the views are built
        bool HasCanopyGlass { get { return canopyFound; } }

        // Visible pixels of the window glass and frames that crewed parts paint into their own texture:
        // stock cockpits only, pixel by pixel from their drawn masks or from triangle tables.
        List<int>[] GlassPixels(Dictionary<string, int> perPart = null)
        {
            var found = new List<int>[4]; for (int v = 0; v < 4; v++) found[v] = new List<int>();
            foreach (var info in cloneOrder)
            {
                // crewed parts only: shock cones and other known glass stay paintable
                if (!info.paintable || info.part == null || info.part.partInfo == null || info.part.CrewCapacity <= 0 || !StockPart(info.part)) continue;
                var scale = info.tf.localScale;
                bool exact = false; bool[] glass = null;
                var texels = CanopyGlass.Of(info.part.partInfo.name, info.meshName, info.mesh);
                if (texels == null && (glass = PaintKit.AutoCanopyMask(info.mesh, info.meshName, info.part.partInfo.name, (scale.x + scale.y + scale.z) / 3f, out exact)) == null) continue;
                int before = 0; for (int v = 0; v < 4; v++) before += found[v].Count;
                var tris = info.mesh.triangles; var verts = info.mesh.vertices; var uvs = info.mesh.uv; var m = info.world;
                if (glass == null && uvs.Length != verts.Length) continue;
                var mine = new List<int>[4]; for (int v = 0; v < 4; v++) mine[v] = new List<int>();
                for (int t = 0; t < info.triView.Length; t++)
                {
                    int v = info.triView[t]; if (v < 0) continue;
                    Vector3 a = verts[tris[t * 3]], b = verts[tris[t * 3 + 1]], c = verts[tris[t * 3 + 2]];
                    if (glass != null) { if (t < glass.Length && glass[t]) Cover(v, m.MultiplyPoint3x4(a), m.MultiplyPoint3x4(b), m.MultiplyPoint3x4(c), info.partId, mine[v]); continue; }
                    Cover(v, m.MultiplyPoint3x4(a), m.MultiplyPoint3x4(b), m.MultiplyPoint3x4(c), info.partId, mine[v], texels, uvs[tris[t * 3]], uvs[tris[t * 3 + 1]], uvs[tris[t * 3 + 2]]);
                }
                for (int v = 0; v < 4; v++) if (mine[v].Count > 0) found[v].AddRange(exact || glass == null ? mine[v] : DarkOnly(v, info.partId, mine[v]));
                if (perPart != null) { int after = 0; for (int v = 0; v < 4; v++) after += found[v].Count; string k = info.part.partInfo.title + " · " + info.meshName + (glass == null ? " (stock mask)" : " (table)"); int n; perPart.TryGetValue(k, out n); perPart[k] = n + after - before; }
            }
            return found;
        }

        // Glass triangles also reach onto the skin around the window: keep the pixels clearly darker than this part's skin.
        List<int> DarkOnly(int view, int id, List<int> pixels)
        {
            EnsureFillViews(); var look = fillViews[view].Look; if (look == null) return pixels;
            var count = new int[256]; int total = 0, own = owner[view].Length;
            for (int i = 0; i < own; i++) if (owner[view][i] == id) { count[Luma(look[i])]++; total++; }
            int skin = 255; for (int n = 0, l = 255; l >= 0; l--) { n += count[l]; if (n >= total / 4) { skin = l; break; } }
            return pixels.FindAll(i => Luma(look[i]) < skin * .75f);
        }

        static int Luma(Color32 c) { return (c.r * 3 + c.g * 6 + c.b) / 10; }

        // The pixels where this triangle is the surface on top, as Raster would draw it.
        void Cover(int view, Vector3 a, Vector3 b, Vector3 c, int id, List<int> into, CanopyGlass.Texels texels = null, Vector2 ta = default(Vector2), Vector2 tb = default(Vector2), Vector2 tc = default(Vector2))
        {
            var f = frames[view]; int W = cw[view], H = ch[view]; Vector2 ua = UV(f, a), ub = UV(f, b), uc = UV(f, c);
            Vector2 pa = new Vector2(ua.x * W, ua.y * H), pb = new Vector2(ub.x * W, ub.y * H), pc = new Vector2(uc.x * W, uc.y * H);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, pb.x, pc.x))), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(pa.x, pb.x, pc.x)));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, pb.y, pc.y))), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(pa.y, pb.y, pc.y)));
            float det = (pb.y - pc.y) * (pa.x - pc.x) + (pc.x - pb.x) * (pa.y - pc.y); if (Mathf.Abs(det) < 1e-6f) return;
            float da = Depth(f, a), db = Depth(f, b), dc = Depth(f, c);
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                float l1 = ((pb.y - pc.y) * (x + .5f - pc.x) + (pc.x - pb.x) * (y + .5f - pc.y)) / det, l2 = ((pc.y - pa.y) * (x + .5f - pc.x) + (pa.x - pc.x) * (y + .5f - pc.y)) / det, l3 = 1 - l1 - l2;
                // only pixels this triangle itself draws on top: no margin onto the skin around it
                if (l1 < -.001f || l2 < -.001f || l3 < -.001f) continue;
                int i = y * W + x;
                if (owner[view][i] != id || l1 * da + l2 * db + l3 * dc < depth[view][i] - .001f) continue;
                if (texels == null || texels.At(l1 * ta + l2 * tb + l3 * tc)) into.Add(i);
            }
        }

        void MaskGlassPixels(List<int>[] pixels, bool on)
        {
            maskSerial++;
            for (int v = 0; v < 4; v++)
            {
                if (pixels[v].Count == 0 || (!on && keepOff[v] == null)) continue;
                var mask = stroke != null ? MaskToChange(v) : keepOff[v] ?? (keepOff[v] = new bool[cw[v] * ch[v]]);
                foreach (int i in pixels[v]) mask[i] = on;
                MarkAll(v);
            }
        }

        // Masks all canopy glass: known cockpits in the paint-area mask, glass meshes of crewed parts as whole surfaces. A second press brings it back.
        void ToggleGlassMask()
        {
            var set = LiveryPainter.Instance.ProtectedParts;
            var pixels = GlassPixels();
            var meshes = cloneOrder.Where(c => c.canopy && StockPart(c.part)).Select(c => c.key).Distinct().ToList();
            if (meshes.Count == 0 && pixels.All(p => p.Count == 0)) { objectStatus = "No canopy glass found on this craft. Use the Wand with Shading on."; return; }
            bool remove = meshes.All(set.Contains);
            for (int v = 0; v < 4 && remove; v++) foreach (int i in pixels[v]) if (keepOff[v] == null || !keepOff[v][i]) { remove = false; break; }
            ClearFillPreview();
            BeginStroke();
            var before = new HashSet<string>(set, set.Comparer);
            foreach (var key in meshes) { if (remove) set.Remove(key); else set.Add(key); }
            if (!before.SetEquals(set)) { stroke.protection = before; rebuildPending = true; }
            MaskGlassPixels(pixels, !remove);
            EndStroke();
            chainActive = false;
            objectStatus = remove ? "Canopy glass takes paint again." : "Canopy glass masked. Erase or Clear the mask to paint it.";
        }

        void SurfacesChanged(HashSet<string> before, string message)
        {
            if (before.SetEquals(LiveryPainter.Instance.ProtectedParts)) return;
            undo.Add(new Step { protection = before });
            redo.Clear();
            TrimUndo();
            chainActive = false;
            objectStatus = message;
            rebuildPending = true;
            Touch();
        }
    }
}
