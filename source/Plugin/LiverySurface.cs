using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace LiveryStudio
{
    public sealed class LiveryFrame
    {
        public Vector3 centre, right, up, normal, topAxis;
        public int view;
        public float width, height, reach;
        public Vector3 Point(float u, float v) { return centre + right * ((u - .5f) * width) + up * ((v - .5f) * height); }
        // The layout comes from the craft, so a plane keeps its sides in the VAB.
        public static bool PlaneLayout(IList<Part> parts)
        {
            Part command = null; var bounds = new Bounds(); bool any = false;
            foreach (var part in parts)
            {
                if (part == null || LiveryMerge.IsLiveryPart(part)) continue;
                if (command == null && part.FindModuleImplementing<ModuleCommand>() != null) command = part; // the root comes first
                foreach (var renderer in part.FindModelComponents<Renderer>())
                {
                    if (!renderer.enabled || renderer is ParticleSystemRenderer) continue;
                    if (any) bounds.Encapsulate(renderer.bounds); else { bounds = renderer.bounds; any = true; }
                }
            }
            Vector3 nose = command == null ? Vector3.zero : command.transform.up;
            return CraftFacing.IsPlane(EditorDriver.editorFacility == EditorFacility.SPH, nose.y, nose.z, bounds.size.y, bounds.size.z);
        }
        static void Axes(int view, bool plane, out Vector3 top, out Vector3 normal, out Vector3 up)
        {
            Vector3 nose = plane ? Vector3.forward : Vector3.up;
            top = plane ? Vector3.up : Vector3.back;
            normal = view == 0 ? top : view == 1 ? -top : view == 2 ? Vector3.right : view == 3 ? Vector3.left : (top + Vector3.right * .6f - nose * .7f).normalized;
            up = view < 2 || view == 4 ? Vector3.ProjectOnPlane(nose, normal).normalized : top;
        }
        internal static Quaternion ProjectionRotation(int view, bool plane)
        {
            Axes(view, plane, out _, out Vector3 normal, out Vector3 up);
            return Quaternion.LookRotation(-normal, up);
        }
        public static LiveryFrame Make(int view, IList<Part> parts)
        {
            Axes(view, PlaneLayout(parts), out Vector3 top, out Vector3 normal, out Vector3 vertical);
            Vector3 horizontal = Vector3.Cross(vertical, -normal).normalized;
            float minX = float.MaxValue, maxX = float.MinValue, minY = minX, maxY = maxX, minZ = minX, maxZ = maxX;
            foreach (var part in parts)
            {
                if (part == null || LiveryMerge.IsLiveryPart(part)) continue;
                foreach (var renderer in part.FindModelComponents<Renderer>())
                {
                    if (!renderer.enabled || renderer is ParticleSystemRenderer) continue;
                    Bounds bounds = renderer.bounds;
                    for (int k = 0; k < 8; k++)
                    {
                        Vector3 p = bounds.center + Vector3.Scale(bounds.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                        float x = Vector3.Dot(p, horizontal), y = Vector3.Dot(p, vertical), z = Vector3.Dot(p, normal);
                        minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y); minZ = Mathf.Min(minZ, z); maxZ = Mathf.Max(maxZ, z);
                    }
                }
            }
            if (minX == float.MaxValue) throw new InvalidOperationException("Load a craft first");
            return new LiveryFrame { view = view, topAxis = top, right = horizontal, up = vertical, normal = normal, centre = horizontal * ((minX + maxX) / 2) + vertical * ((minY + maxY) / 2) + normal * ((minZ + maxZ) / 2), width = Mathf.Max(.5f, (maxX - minX) * 1.03f), height = Mathf.Max(.5f, (maxY - minY) * 1.03f), reach = maxZ - minZ + 4 };
        }
        public int ViewOf(Vector3 worldNormal) { return BestView(worldNormal); }
        // Each surface point belongs to the one view whose direction it faces most, so views never overlap.
        int BestView(Vector3 n) { return BestView(n, topAxis, Vector3.right); }
        internal static int BestView(Vector3 n, Vector3 top, Vector3 right)
        {
            float y = Vector3.Dot(n, top), x = .6f * Vector3.Dot(n, right);
            int best = 0; float score = y;
            if (-y > score + 1e-4f) { best = 1; score = -y; }
            if ( x > score + 1e-4f) { best = 2; score = x; }
            if (-x > score + 1e-4f) best = 3;
            return best;
        }

        internal static Vector3 SurfaceNormal(Vector3 a, Vector3 b, Vector3 c, Vector3 shadingNormal)
        {
            var normal = Vector3.Cross(b - a, c - a).normalized;
            return Vector3.Dot(normal, shadingNormal) < 0 ? -normal : normal;
        }
        public bool Hit(float u, float v, HashSet<Part> allowed, SurfaceProxies proxies, out RaycastHit best, out Part owner)
        {
            Ray ray = new Ray(Point(u, v) + normal * reach, -normal);
            var hits = Physics.RaycastAll(ray, reach * 2, 1 << SurfaceProxies.Layer, QueryTriggerInteraction.Collide);
            float distance = float.MaxValue; best = default(RaycastHit); owner = null;
            foreach (var hit in hits)
            {
                Part part; if (!proxies.Owner.TryGetValue(hit.collider, out part)) continue;
                if (!allowed.Contains(part) || hit.distance >= distance) continue;
                if (Vector3.Dot(hit.normal, normal) < .15f || (view < 4 && BestView(hit.normal) != view)) continue;
                best = hit; owner = part; distance = hit.distance;
            }
            return owner != null;
        }
        // The first surface under the point, whichever way it faces.
        public bool AnyHit(float u, float v, SurfaceProxies proxies, out RaycastHit best)
        {
            Ray ray = new Ray(Point(u, v) + normal * reach, -normal); best = default(RaycastHit); float distance = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(ray, reach * 2, 1 << SurfaceProxies.Layer, QueryTriggerInteraction.Collide))
                if (hit.distance < distance && proxies.Owner.ContainsKey(hit.collider)) { best = hit; distance = hit.distance; }
            return distance < float.MaxValue;
        }
        public void Candidates(float u, float v, SurfaceProxies proxies, List<SurfaceCache.Candidate> into)
        {
            Ray ray = new Ray(Point(u, v) + normal * reach, -normal);
            var hits = Physics.RaycastAll(ray, reach * 2, 1 << SurfaceProxies.Layer, QueryTriggerInteraction.Collide);
            foreach (var hit in hits)
            {
                Part part; if (!proxies.Owner.TryGetValue(hit.collider, out part)) continue;
                if (Vector3.Dot(hit.normal, normal) < .15f || (view < 4 && BestView(hit.normal) != view)) continue;
                int at = into.Count; while (at > 0 && into[at - 1].Hit.distance > hit.distance) at--;
                into.Insert(at, new SurfaceCache.Candidate { Owner = part, Hit = hit });
            }
        }
        public Texture2D Render(IList<Part> parts, int size)
        {
            var go = new GameObject("LiveryOrthographicCamera"); var camera = go.AddComponent<Camera>();
            camera.enabled = false; camera.orthographic = true; camera.orthographicSize = height / 2; camera.aspect = width / height;
            camera.nearClipPlane = .02f; camera.farClipPlane = reach * 3; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.12f, .15f, .18f, 1);
            camera.transform.position = centre + normal * reach; camera.transform.rotation = Quaternion.LookRotation(-normal, up);
            var light = go.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.1f; light.color = new Color(1, .97f, .93f); light.cullingMask = 1 << 30;
            camera.cullingMask = 1 << 30; camera.allowHDR = false; camera.allowMSAA = true;
            var changed = new Dictionary<GameObject, int>();
            foreach (var part in parts) foreach (var renderer in part.FindModelComponents<Renderer>())
                if (!changed.ContainsKey(renderer.gameObject)) { changed[renderer.gameObject] = renderer.gameObject.layer; renderer.gameObject.layer = 30; }
            int w = Mathf.Max(16, Mathf.RoundToInt(size * width / Mathf.Max(width, height))), h = Mathf.Max(16, Mathf.RoundToInt(size * height / Mathf.Max(width, height)));
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32); rt.antiAliasing = 4; rt.Create();
            var previous = RenderTexture.active; Texture2D texture = null;
            try
            {
                camera.targetTexture = rt; camera.Render(); RenderTexture.active = rt;
                texture = PaintKit.NewCanvas(w, h); texture.ReadPixels(new Rect(0, 0, w, h), 0, 0); texture.Apply();
            }
            finally
            {
                foreach (var pair in changed) if (pair.Key != null) pair.Key.layer = pair.Value;
                RenderTexture.active = previous; camera.targetTexture = null; rt.Release(); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(go);
            }
            return texture;
        }
    }

    // Temporary mesh colliders built from the visible meshes, since editor parts (procedural wings) may lack usable colliders.
    public sealed class SurfaceProxies : IDisposable
    {
        public const int Layer = 29;
        public readonly Dictionary<Collider, Part> Owner = new Dictionary<Collider, Part>();
        readonly List<GameObject> objects = new List<GameObject>();
        public SurfaceProxies(IEnumerable<Part> parts)
        {
            foreach (var part in parts)
            {
                if (part == null || LiveryMerge.IsLiveryPart(part)) continue;
                foreach (var filter in part.FindModelComponents<MeshFilter>())
                {
                    var renderer = filter.GetComponent<MeshRenderer>(); var mesh = filter.sharedMesh;
                    if (renderer == null || !renderer.enabled || mesh == null || !mesh.isReadable || mesh.vertexCount == 0) continue;
                    var go = new GameObject("LiveryProxy") { layer = Layer };
                    go.transform.SetPositionAndRotation(filter.transform.position, filter.transform.rotation); go.transform.localScale = filter.transform.lossyScale;
                    var collider = go.AddComponent<MeshCollider>(); collider.sharedMesh = mesh; Owner[collider] = part; objects.Add(go);
                }
            }
            Physics.SyncTransforms();
        }
        public void Dispose() { foreach (var go in objects) if (go != null) UnityEngine.Object.Destroy(go); objects.Clear(); Owner.Clear(); }
    }

    // What lies under each scan cell of a view. Fired once per view and shared by every layer group.
    public sealed class SurfaceCache : IDisposable
    {
        public const int Scan = 384;
        public struct Candidate { public Part Owner; public RaycastHit Hit; }
        readonly SurfaceProxies proxies;
        readonly Candidate[][][] views = new Candidate[5][][];
        public readonly Dictionary<long, bool> Facing = new Dictionary<long, bool>();
        public SurfaceCache(IList<Part> parts) { proxies = new SurfaceProxies(parts); }
        public SurfaceProxies Proxies { get { return proxies; } }

        // Yields the fraction done after each row; does nothing for a view already scanned.
        public IEnumerable<float> ScanView(LiveryFrame frame)
        {
            if (views[frame.view] != null) yield break;
            var cells = new Candidate[Scan * Scan][]; var found = new List<Candidate>(8);
            for (int y = 0; y < Scan; y++)
            {
                Physics.SyncTransforms();
                for (int x = 0; x < Scan; x++)
                {
                    found.Clear();
                    frame.Candidates((x + .5f) / Scan, (y + .5f) / Scan, proxies, found);
                    if (found.Count > 0) cells[y * Scan + x] = found.ToArray();
                }
                yield return (y + 1f) / Scan;
            }
            views[frame.view] = cells;
        }
        // The nearest surface at the cell among the allowed parts.
        public bool Nearest(int view, int cell, HashSet<Part> allowed, out Candidate[] list, out int index)
        {
            list = views[view][cell]; index = -1; if (list == null) return false;
            for (int i = 0; i < list.Length; i++) if (allowed.Contains(list[i].Owner)) { index = i; return true; }
            return false;
        }
        // True where a scanned surface under the cell belongs to the part (grown by `grow` cells), so a piece skips air and neighbours.
        public bool[] Footprint(int view, Part part, int grow, out int cells, Vector3 toViewer = default(Vector3), float minFacing = 0f)
        {
            var own = new bool[Scan * Scan]; cells = 0; var scanned = views[view];
            for (int c = 0; c < own.Length; c++)
            {
                var list = scanned[c]; if (list == null) continue;
                for (int i = 0; i < list.Length; i++) if (list[i].Owner == part && (minFacing <= 0f || Vector3.Dot(list[i].Hit.normal, toViewer) >= minFacing)) { own[c] = true; break; }
            }
            var grown = new bool[own.Length];
            for (int y = 0; y < Scan; y++) for (int x = 0; x < Scan; x++)
            {
                if (!own[y * Scan + x]) continue;
                for (int dy = -grow; dy <= grow; dy++) for (int dx = -grow; dx <= grow; dx++)
                {
                    int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= Scan || ny >= Scan) continue;
                    grown[ny * Scan + nx] = true;
                }
            }
            for (int c = 0; c < grown.Length; c++) if (grown[c]) cells++;
            return grown;
        }
        public void Dispose() { proxies.Dispose(); }
    }

    public sealed class LiveryPiece
    {
        public Part parent;
        public Vector3 position;
        public Quaternion rotation;
        public float scale, depth;
        public Texture2D texture;
    }

    public static class LiverySurface
    {
        sealed class Region
        {
            public Part part;
            public int minX = 10000, maxX, minY = 10000, maxY;
            public float front = float.MinValue, back = float.MaxValue;
        }
        static float ProjectionBack(Region region, LiveryFrame frame, bool studioSurface)
        {
            bool found = false; Bounds bounds = new Bounds();
            foreach (var renderer in region.part.FindModelComponents<Renderer>())
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer is ParticleSystemRenderer) continue;
                if (!found) { bounds = renderer.bounds; found = true; } else bounds.Encapsulate(renderer.bounds);
            }
            if (!found) return region.back;
            Vector3 e = bounds.extents;
            Func<Vector3, float> extent = axis => Mathf.Abs(axis.x) * e.x + Mathf.Abs(axis.y) * e.y + Mathf.Abs(axis.z) * e.z;
            if (studioSurface || (frame.view > 1 && region.part.partInfo.name.StartsWith("proceduralTank")))
                return Vector3.Dot(bounds.center - frame.centre, frame.normal) - extent(frame.normal) - .02f;
            float ratio = extent(frame.normal) / Mathf.Max(.001f, Mathf.Min(extent(frame.right), extent(frame.up)));
            if (ratio < .35f || ratio > 2) return region.back;
            // Cover rounded shoulders while keeping the lower flank clear.
            return Mathf.Min(region.back, Vector3.Dot(bounds.center - frame.centre, frame.normal) + extent(frame.normal) * (frame.view > 1 ? 0 : .35f));
        }
        static bool HasFacingSurface(Part part, LiveryFrame frame)
        {
            foreach (var filter in part.FindModelComponents<MeshFilter>())
            {
                var renderer = filter.GetComponent<Renderer>(); var mesh = filter.sharedMesh;
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy || mesh == null || !mesh.isReadable) continue;
                var vertices = mesh.vertices; var normals = mesh.normals; var triangles = mesh.triangles; var matrix = filter.transform.localToWorldMatrix; var normalMatrix = matrix.inverse.transpose;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    Vector3 a = matrix.MultiplyVector(vertices[triangles[i + 1]] - vertices[triangles[i]]), b = matrix.MultiplyVector(vertices[triangles[i + 2]] - vertices[triangles[i]]);
                    Vector3 normal = Vector3.Cross(a, b).normalized;
                    if (normals.Length == vertices.Length && Vector3.Dot(normal, normalMatrix.MultiplyVector(normals[triangles[i]] + normals[triangles[i + 1]] + normals[triangles[i + 2]])) < 0) normal = -normal;
                    if (Vector3.Dot(normal, frame.normal) > .025f) return true;
                }
            }
            return false;
        }
        static bool Faces(SurfaceCache cache, Part part, LiveryFrame frame)
        {
            long key = ((long)part.GetInstanceID() << 3) | (uint)frame.view; bool faces;
            if (!cache.Facing.TryGetValue(key, out faces)) cache.Facing[key] = faces = HasFacingSurface(part, frame);
            return faces;
        }
        // Gives transparent pixels near painted ones the neighbour's colour (alpha stays 0) so shrunk textures blend to paint, not black.
        static void BleedEdges(Color32[] px, int w, int h, int reach)
        {
            var filled = new bool[px.Length]; for (int i = 0; i < px.Length; i++) filled[i] = px[i].a > 0;
            var at = new List<int>(); var from = new List<int>();
            for (int pass = 0; pass < reach; pass++)
            {
                at.Clear(); from.Clear();
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int i = y * w + x; if (filled[i]) continue;
                    int j = x > 0 && filled[i - 1] ? i - 1 : x < w - 1 && filled[i + 1] ? i + 1 : y > 0 && filled[i - w] ? i - w : y < h - 1 && filled[i + w] ? i + w : -1;
                    if (j >= 0) { at.Add(i); from.Add(j); }
                }
                if (at.Count == 0) break;
                for (int k = 0; k < at.Count; k++) { px[at[k]] = new Color32(px[from[k]].r, px[from[k]].g, px[from[k]].b, 0); }
                for (int k = 0; k < at.Count; k++) filled[at[k]] = true;
            }
        }

        const float BaseFactor = 1.25f, DetailFactor = 1.25f;


        public static List<LiveryPiece> Split(Texture2D canvas, LiveryFrame frame, IList<Part> parts, float scale, Vector2 offset, float rotation, bool mirror, bool binaryAlpha = true, bool fullPart = false, bool skinOnly = false, int resolution = 0, SurfaceCache cache = null, bool studioSurface = false)
        {
            const int scan = SurfaceCache.Scan;
            bool ownCache = cache == null; if (ownCache) cache = new SurfaceCache(parts);
            foreach (var unused in cache.ScanView(frame)) { }
            var allowed = new HashSet<Part>();
            foreach (var part in parts)
            {
                if (!LiveryPainter.NeverPainted(part) && !LiveryMerge.IsLiveryPart(part)) allowed.Add(part);
            }
            var regions = new Dictionary<Part, Region>();
            var onSurface = new bool[scan * scan]; var artLuma = new float[scan * scan]; var artCell = new bool[scan * scan]; float angle = rotation * Mathf.Deg2Rad;
            Color32[] source = canvas.GetPixels32(); int sw = canvas.width, sh = canvas.height; float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            Func<float, float, Color32> sample = (u, v) =>
            {
                float x = u - .5f - offset.x, y = v - .5f - offset.y;
                float a = (x * cos + y * sin) / scale + .5f;
                float b = (-x * sin + y * cos) / scale + .5f;
                if (mirror) a = Mathf.Abs(a - .5f) + .5f;
                if (a < 0 || a >= 1 || b < 0 || b >= 1) return new Color32(0, 0, 0, 0);
                // Bilinear on premultiplied colour so thin stripes keep smooth edges.
                float fx = a * sw - .5f, fy = b * sh - .5f; int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, sw - 1), y0 = Mathf.Clamp(Mathf.FloorToInt(fy), 0, sh - 1);
                int x1 = Mathf.Min(sw - 1, x0 + 1), y1 = Mathf.Min(sh - 1, y0 + 1); float tx = Mathf.Clamp01(fx - x0), ty = Mathf.Clamp01(fy - y0);
                Color32 c00 = source[y0 * sw + x0], c10 = source[y0 * sw + x1], c01 = source[y1 * sw + x0], c11 = source[y1 * sw + x1];
                float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
                float al = c00.a * w00 + c10.a * w10 + c01.a * w01 + c11.a * w11; if (al < (binaryAlpha ? 127f : 1f)) return new Color32(0, 0, 0, 0);
                float r = (c00.r * c00.a * w00 + c10.r * c10.a * w10 + c01.r * c01.a * w01 + c11.r * c11.a * w11) / al, g = (c00.g * c00.a * w00 + c10.g * c10.a * w10 + c01.g * c01.a * w01 + c11.g * c11.a * w11) / al, bl = (c00.b * c00.a * w00 + c10.b * c10.a * w10 + c01.b * c01.a * w01 + c11.b * c11.a * w11) / al;
                return new Color32((byte)Mathf.Min(255, r + .5f), (byte)Mathf.Min(255, g + .5f), (byte)Mathf.Min(255, bl + .5f), binaryAlpha ? (byte)255 : (byte)Mathf.Clamp(Mathf.RoundToInt(al), 0, 255));
            };
            int artMinX = scan, artMaxX = 0, artMinY = scan, artMaxY = 0;
            for (int y = 0; y < scan; y++) for (int x = 0; x < scan; x++)
            {
                float u = (x + .5f) / scan, v = (y + .5f) / scan; int cell = y * scan + x;
                Color32 art = sample(u, v);
                // Fine detail can fall between cell centres, so look around before calling a cell empty.
                for (int k = 0; resolution > 0 && art.a == 0 && k < 4; k++) art = sample(u + ((k & 1) == 0 ? -.3f : .3f) / scan, v + (k < 2 ? -.3f : .3f) / scan);
                artCell[cell] = art.a > 8; artLuma[cell] = (.2126f * art.r + .7152f * art.g + .0722f * art.b) / 255f;
                if (studioSurface && art.a > 0)
                {
                    artMinX = Mathf.Min(artMinX, x); artMaxX = Mathf.Max(artMaxX, x + 1);
                    artMinY = Mathf.Min(artMinY, y); artMaxY = Mathf.Max(artMaxY, y + 1);
                }
                SurfaceCache.Candidate[] under; int at;
                if (!cache.Nearest(frame.view, cell, allowed, out under, out at)) continue;
                RaycastHit hit = under[at].Hit; Part part = under[at].Owner;
                onSurface[cell] = true;
                if (art.a == 0) continue;
                Region region;
                if (!regions.TryGetValue(part, out region)) regions[part] = region = new Region { part = part };
                region.minX = Mathf.Min(region.minX, x); region.maxX = Mathf.Max(region.maxX, x); region.minY = Mathf.Min(region.minY, y); region.maxY = Mathf.Max(region.maxY, y);
                float d = Vector3.Dot(hit.point - frame.centre, frame.normal); region.front = Mathf.Max(region.front, d); region.back = Mathf.Min(region.back, d);
            }
            foreach (var part in allowed)
            {
                if (regions.ContainsKey(part)) continue;
                bool procedural = fullPart && part.partInfo.name.StartsWith("B9.Aero.Wing.Procedural.");
                bool sharedFin = studioSurface && artMinX < artMaxX && LiveryPainter.SharesOccludedFinPaint(part, frame.view);
                if ((procedural || sharedFin) && Faces(cache, part, frame))
                    regions[part] = new Region { part = part, minX = 0, maxX = 0, minY = 0, maxY = 0, front = float.MinValue, back = float.MaxValue };
            }
            if (ownCache) cache.Dispose();
            var result = new List<LiveryPiece>();
            foreach (var region in regions.Values)
            {
                float u = (region.minX + region.maxX + 1f) / (scan * 2), v = (region.minY + region.maxY + 1f) / (scan * 2);
                float spanX = (region.maxX - region.minX + 3f) / scan * frame.width, spanY = (region.maxY - region.minY + 3f) / scan * frame.height;
                if (fullPart || studioSurface)
                {
                    float minX = float.MaxValue, maxX = float.MinValue, minY = minX, maxY = maxX, front = maxX, back = minX;
                    foreach (var renderer in region.part.FindModelComponents<Renderer>())
                    {
                        if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer is ParticleSystemRenderer) continue;
                        Bounds bounds = renderer.bounds;
                        for (int k = 0; k < 8; k++)
                        {
                            Vector3 point = bounds.center + Vector3.Scale(bounds.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)) - frame.centre;
                            float x = Vector3.Dot(point, frame.right), y = Vector3.Dot(point, frame.up), z = Vector3.Dot(point, frame.normal);
                            minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y); front = Mathf.Max(front, z); back = Mathf.Min(back, z);
                        }
                    }
                    if (minX < float.MaxValue)
                    {
                        // Coarse visibility samples find the part, but can miss its edges and partially hidden panels.
                        if (studioSurface && !fullPart)
                        {
                            minX = Mathf.Max(minX, (artMinX / (float)scan - .5f) * frame.width);
                            maxX = Mathf.Min(maxX, (artMaxX / (float)scan - .5f) * frame.width);
                            minY = Mathf.Max(minY, (artMinY / (float)scan - .5f) * frame.height);
                            maxY = Mathf.Min(maxY, (artMaxY / (float)scan - .5f) * frame.height);
                        }
                        if (minX > maxX || minY > maxY) continue;
                        u = (minX + maxX) / (2 * frame.width) + .5f; v = (minY + maxY) / (2 * frame.height) + .5f;
                        spanX = maxX - minX + .08f; spanY = maxY - minY + .08f; region.front = Mathf.Max(region.front, front);
                        if (region.part.partInfo.name.StartsWith("B9.Aero.Wing.Procedural.")) region.back = Mathf.Min(region.back, back);
                    }
                    if (region.front == float.MinValue) continue;
                }
                // Detail layers bake at DetailFactor x their art density (at least the base density), up to 1536 px.
                // Base paint is baked at 1.25x the density of the picture it comes from (about 126 px/m for a 2048 px view canvas), never above 210 px/m:
                // more pixels than that add nothing but memory.
                float canvasDensity = Mathf.Min(sw / (scale * frame.width), sh / (scale * frame.height));
                float baseDensity = Mathf.Min(210f, BaseFactor * canvasDensity);
                float density = baseDensity; int cap = 1536;
                if (resolution > 0) { density = Mathf.Max(baseDensity, DetailFactor * canvasDensity); cap = Mathf.Clamp(resolution, 64, 1536); }
                // A tight rectangle of square texels.
                int outW, outH; float texel; PieceSize.Fit(spanX, spanY, density, cap, true, out outW, out outH, out texel);
                float side = outH * texel, sideX = outW * texel;
                // Paint only where this part's surface can be: the rest of the square is air or another part's own piece.
                int footCells; bool[] foot = cache.Footprint(frame.view, region.part, 4, out footCells, frame.normal, 0f);
                if (footCells < 24) foot = null;
                var pixels = new Color32[outW * outH]; int visible = 0; float centreU = u, centreV = v, spanW = sideX, spanH = side, frameW = frame.width, frameH = frame.height;
                Parallel.For(0, outH, y =>
                {
                    bool any = false;
                    for (int x = 0; x < outW; x++)
                    {
                        float a = centreU + ((x + .5f) / outW - .5f) * spanW / frameW, b = centreV + ((y + .5f) / outH - .5f) * spanH / frameH;
                        int sx = (int)(a * scan), sy = (int)(b * scan);
                        if (sx < 0 || sy < 0 || sx >= scan || sy >= scan) continue;
                        if (foot != null && !foot[sy * scan + sx]) continue;
                        Color32 color = sample(a, b); pixels[y * outW + x] = color; any |= color.a > 0;
                    }
                    if (any) Interlocked.Exchange(ref visible, 1);
                });
                if (visible == 0) continue;
                if (foot != null) BleedEdges(pixels, outW, outH, 8);
                var texture = PaintKit.NewCanvas(outW, outH); texture.SetPixels32(pixels); texture.Apply();
                result.Add(new LiveryPiece { parent = region.part, position = frame.Point(u, v) + frame.normal * (region.front + .02f), rotation = Quaternion.LookRotation(-frame.normal, frame.up), scale = side, depth = region.front - (skinOnly && !studioSurface ? region.back : ProjectionBack(region, frame, studioSurface)) + (skinOnly ? .025f : .05f), texture = texture });
            }
            return result;
        }

    }
}
