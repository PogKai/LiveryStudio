using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // The studio shows small markings with the pictures Apply bakes.
    public sealed partial class Paint3D
    {
        const float CrispRest = .15f, CrispBudgetMs = 12f;

        // One object drawn over a view. With no pictures it stays in the view picture.
        sealed class CrispShown
        {
            public float gain; public int x0, y0, x1, y1, pictures;
            public readonly List<Material> materials = new List<Material>();
            public readonly List<Object> owned = new List<Object>();
        }
        readonly Dictionary<int, CrispShown>[] crispShown = { new Dictionary<int, CrispShown>(), new Dictionary<int, CrispShown>(), new Dictionary<int, CrispShown>(), new Dictionary<int, CrispShown>() };
        // The view picture without the objects drawn over it; null when nothing is.
        readonly Color32[][] shownPx = new Color32[4][]; readonly byte[][] shownMi = new byte[4][];
        sealed class OverlayData { public Vector3[] lift; public Vector3[] verts, normals; public Vector2[] uvs; }
        bool crispStale; float crispChanged; double crispTotal, crispSlowest; int crispBuilt;

        void ShowRect(int v, int x0, int y0, int x1, int y1, int step)
        {
            var shown = cx[v];
            // one pixel wider, for the colour carried past a paint edge
            int ex0 = Mathf.Max(0, x0 - 1), ey0 = Mathf.Max(0, y0 - 1), ex1 = Mathf.Min(cw[v] - 1, x1 + 1), ey1 = Mathf.Min(ch[v] - 1, y1 + 1);
            if (shownPx[v] != null)
            {
                // Where nothing is drawn over the view, its picture is the same as the full one.
                if (Overlays(v, x0, y0, x1, y1)) Compose(v, shownPx[v], shownMi[v], x0, y0, x1, y1, step, crispShown[v]);
                else CopyRows(cx[v], shownPx[v], cw[v], x0, y0, x1, y1);
                shown = shownPx[v];
            }
            CarryColour(shown, cw[v], ch[v], ex0, ey0, ex1, ey1);
            Upload(preview[v], shown, v, ex0, ey0, ex1 - ex0 + 1, ey1 - ey0 + 1);
            UpdatePartPictures(v, x0, y0, x1, y1, step);
        }

        // Filtering blends a paint edge with the clear pixel beside it, so that pixel takes the paint's colour.
        static void CarryColour(Color32[] pixels, int w, int h, int x0, int y0, int x1, int y1)
        {
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * w + x;
                    if (pixels[i].a != 0) continue;
                    int n = x > 0 && pixels[i - 1].a != 0 ? i - 1 : x < w - 1 && pixels[i + 1].a != 0 ? i + 1 : y > 0 && pixels[i - w].a != 0 ? i - w : y < h - 1 && pixels[i + w].a != 0 ? i + w : -1;
                    if (n >= 0) { var c = pixels[n]; c.a = 0; pixels[i] = c; }
                }
        }

        bool Overlays(int v, int x0, int y0, int x1, int y1)
        {
            foreach (var item in crispShown[v].Values)
                if (item.pictures > 0 && item.x0 <= x1 && x0 <= item.x1 && item.y0 <= y1 && y0 <= item.y1) return true;
            return false;
        }

        // Objects touched by a change go back into the view picture until it settles. Returns the areas to redraw.
        List<CrispShown> DropCrisp(int v, int x0, int y0, int x1, int y1)
        {
            crispStale = true; crispChanged = Time.realtimeSinceStartup;
            var dropped = new List<CrispShown>(); var ids = new List<int>();
            foreach (var entry in crispShown[v])
            {
                var item = entry.Value;
                if (item.x0 <= x1 && x0 <= item.x1 && item.y0 <= y1 && y0 <= item.y1) ids.Add(entry.Key);
            }
            foreach (int id in ids) dropped.Add(Forget(v, id));
            return dropped;
        }

        CrispShown Forget(int v, int id)
        {
            var item = crispShown[v][id]; crispShown[v].Remove(id);
            foreach (var thing in item.owned) if (thing != null) Destroy(thing);
            bool any = false; foreach (var other in crispShown[v].Values) any |= other.pictures > 0;
            if (!any) { shownPx[v] = null; shownMi[v] = null; }
            return item;
        }

        void ForgetAllCrisp()
        {
            for (int v = 0; v < 4; v++) foreach (int id in new List<int>(crispShown[v].Keys)) Forget(v, id);
        }

        // Builds what is missing once edits pause, a little per frame.
        void ShowCrisp()
        {
            var painter = LiveryPainter.Instance;
            if (!crispStale || painter == null || Time.realtimeSinceStartup - crispChanged < CrispRest) return;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var cache = new Dictionary<Clone, OverlayData>();
            Color32[] scratch = null; byte[] scratchMaterials = null;
            int used = 0;
            for (int v = 0; v < 4; v++)
            {
                var small = new List<KeyValuePair<PaintObject, float>>();
                SplitSmall(v, used, null, small);
                foreach (int id in new List<int>(crispShown[v].Keys))
                {
                    if (small.Exists(item => item.Key.id == id && item.Value == crispShown[v][id].gain)) continue;
                    var gone = Forget(v, id); ShowRect(v, gone.x0, gone.y0, gone.x1, gone.y1, 1);
                }
                // The fill highlight and mask hatching are drawn in the view picture, so nothing new goes over them.
                bool covered = fillShown[v] != null || (MaskShown && keepOff[v] != null);
                for (int i = 0; i < small.Count; i++)
                {
                    var o = small[i].Key;
                    if (!crispShown[v].TryGetValue(o.id, out var item))
                    {
                        if (covered) continue;
                        if (timer.Elapsed.TotalMilliseconds > CrispBudgetMs) return;
                        if (scratch == null || scratch.Length != px[v].Length) { scratch = new Color32[px[v].Length]; scratchMaterials = new byte[scratch.Length]; }
                        double before = timer.Elapsed.TotalMilliseconds;
                        item = BuildCrisp(v, o, small[i].Value, painter, scratch, scratchMaterials, cache);
                        double took = timer.Elapsed.TotalMilliseconds - before; crispBuilt++; crispTotal += took; crispSlowest = System.Math.Max(crispSlowest, took);
                    }
                    foreach (var material in item.materials) material.renderQueue = 3001 + i;
                    used += item.pictures;
                }
            }
            crispStale = false;
            if (crispSlowest > 30) Debug.Log("[Studio] small markings redrawn: " + crispBuilt + " in " + crispTotal.ToString("0") + " ms, slowest " + crispSlowest.ToString("0") + " ms");
            crispBuilt = 0; crispTotal = crispSlowest = 0;
        }

        CrispShown BuildCrisp(int v, PaintObject o, float gain, LiveryPainter painter, Color32[] scratch, byte[] scratchMaterials, Dictionary<Clone, OverlayData> cache)
        {
            var item = new CrispShown { gain = gain };
            BoundsInView(o, v, out int a, out int b, out int c, out int d);
            item.x0 = Mathf.Clamp(a - 4, 0, cw[v] - 1); item.y0 = Mathf.Clamp(b - 4, 0, ch[v] - 1);
            item.x1 = Mathf.Clamp(c + 4, 0, cw[v] - 1); item.y1 = Mathf.Clamp(d + 4, 0, ch[v] - 1);
            var seen = FrontOnly(o, v) ? new HashSet<int>() : null; // the parts Apply would paint
            foreach (var layer in SmallLayers(o, gain, v, painter, scratch, scratchMaterials, seen))
            {
                item.pictures++; item.owned.Add(layer.canvas);
                var allowed = painter.AllowedParts(layer, partIndex);
                var corner = layer.offset + Vector2.one * (.5f - layer.scale * .5f);
                Material material = null;
                foreach (var clone in cloneOrder)
                {
                    if (!clone.paintable || clone.skin == null || !allowed[clone.partId - 1] || (seen != null && !seen.Contains(clone.partId))) continue;
                    var mesh = CropMesh(clone, v, corner, layer.scale, cache); if (mesh == null) continue;
                    if (material == null)
                    {
                        material = new Material(clone.skin[v]) { mainTexture = layer.canvas };
                        item.materials.Add(material); item.owned.Add(material);
                    }
                    var go = new GameObject("crisp"); go.layer = CloneLayer; go.transform.SetParent(clone.tf, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
                    item.owned.Add(go); item.owned.Add(mesh);
                }
            }
            crispShown[v][o.id] = item;
            if (item.pictures > 0)
            {
                if (shownPx[v] == null) { shownPx[v] = (Color32[])cx[v].Clone(); shownMi[v] = (byte[])cmi[v].Clone(); }
                ShowRect(v, item.x0, item.y0, item.x1, item.y1, 1);
            }
            return item;
        }

        // The preview triangles of one mesh that reach into a crop, mapped onto the crop's picture.
        Mesh CropMesh(Clone clone, int v, Vector2 corner, float share, Dictionary<Clone, OverlayData> cache)
        {
            var source = clone.overlay; if (source.subMeshCount <= v || source.GetIndexCount(v) == 0) return null;
            if (!cache.TryGetValue(clone, out var data)) cache[clone] = data = new OverlayData { verts = source.vertices, normals = source.normals, uvs = source.uv, lift = LiftDirections.For(source.vertices, source.normals) };
            var triangles = source.GetTriangles(v); var uvs = data.uvs;
            var verts = new List<Vector3>(); var normals = new List<Vector3>(); var mapped = new List<Vector2>();
            var scale = clone.tf.localScale;
            float push = .0006f / Mathf.Max(.01f, (scale.x + scale.y + scale.z) / 3f);
            bool lit = data.normals.Length == data.verts.Length;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                Vector2 p = uvs[triangles[t]], q = uvs[triangles[t + 1]], r = uvs[triangles[t + 2]];
                if (Mathf.Max(p.x, q.x, r.x) < corner.x || Mathf.Min(p.x, q.x, r.x) > corner.x + share) continue;
                if (Mathf.Max(p.y, q.y, r.y) < corner.y || Mathf.Min(p.y, q.y, r.y) > corner.y + share) continue;
                for (int k = 0; k < 3; k++)
                {
                    int i = triangles[t + k];
                    var normal = lit ? data.normals[i] : Vector3.zero;
                    verts.Add(data.verts[i] + (lit ? data.lift[i] : Vector3.zero) * push); normals.Add(normal); mapped.Add((uvs[i] - corner) / share);
                }
            }
            if (verts.Count == 0) return null;
            var indices = new int[verts.Count]; for (int i = 0; i < indices.Length; i++) indices[i] = i;
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts); if (lit) mesh.SetNormals(normals); mesh.SetUVs(0, mapped); mesh.SetTriangles(indices, 0);
            return mesh;
        }
    }
}
