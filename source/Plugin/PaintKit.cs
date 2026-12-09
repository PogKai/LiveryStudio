using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace LiveryStudio
{
    // Shared helpers for paint: PNG and base64 handling, the mesh trim rules, and finish values. No part module and no dependencies outside KSP and Unity.
    public static class PaintKit
    {
        public const int MinSize = 16, MaxSize = 1536;

        // Paint material: specular intensity, gloss (shininess) and metallic tint of the decal; spec < 0 leaves the decal default.
        public static void ApplyPaintMaterial(Material m, float spec, float gloss, float metal, Color tint)
        {
            if (m == null || spec < 0) return;
            Color s = Color.Lerp(Color.white * spec, tint * Mathf.Clamp01(spec + .45f + .3f * metal), metal); s.a = 1;
            m.SetColor("_SpecColor", s); m.SetFloat("_Shininess", Mathf.Clamp(gloss, .02f, 1f));
        }
        public static Color ParseTint(string value)
        {
            var parts = (value ?? "").Split(','); float r = 1, g = 1, b = 1;
            if (parts.Length >= 3) { float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r); float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out g); float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out b); }
            return new Color(r, g, b, 1);
        }
        // Triangles of known meshes that are canopy glass, intake shock cones or frames: paint applied before PaintGlassRule skips them, and they mark canopy parts for the frame recolour.
        public static bool IsGlassTriangle(string meshName, Mesh mesh, string partName, Vector3[] vertices, Vector2[] uvs, int[] tris, int i)
        {
            Vector3 c = (vertices[tris[i]] + vertices[tris[i + 1]] + vertices[tris[i + 2]]) / 3;
            Vector2 t = uvs != null && uvs.Length == vertices.Length ? (uvs[tris[i]] + uvs[tris[i + 1]] + uvs[tris[i + 2]]) / 3 : Vector2.one;
            if (meshName == "F104" && mesh.vertexCount == 1140) return (t.y < .26f && t.x < .76f) || (t.x > .5f && t.x < .76f && t.y < .42f);
            if (meshName == "body" && mesh.vertexCount == 854 && partName == "fightercockpit") return (t.y < .76f && (t.x > .70f || (t.x > .61f && t.y > .25f))) || (t.x < .105f && t.y > .27f && t.y < .74f);
            if (meshName == "ConeIntake" && mesh.vertexCount == 529) return c.z < -.55f;
            if (meshName == "body" && mesh.vertexCount == 442 && partName == "Type-57-Cockpit") { int v = tris[i]; return v <= 30 || (v >= 86 && v <= 123) || (v >= 179 && v <= 317); }
            // Stock Mk1 cockpit: the front window, top porthole, side window and the two angled windows are texture islands.
            if (meshName == "Cockpit" && mesh.vertexCount == 688 && partName == "Mark1Cockpit")
                return (t.x > .15f && t.x < .49f && t.y > .39f && t.y < .72f) || (t.x > .65f && t.x < .76f && t.y > .80f && t.y < .96f) ||
                    (t.x > .835f && t.x < .97f && t.y > .56f && t.y < .73f) || (t.x > .76f && t.x < .88f && t.y > .16f && t.y < .42f) ||
                    (t.x > .83f && t.x < .975f && t.y > .27f && t.y < .5f) || (t.x > .945f && t.y > .06f && t.y < .14f);
            // Stock Mk1 Inline cockpit: canopy glass and frame are one texture island.
            if (meshName == "Cockpit" && mesh.vertexCount == 559 && partName == "Mark2Cockpit") return Mathf.Pow(Mathf.Abs(t.x - .32f) / .158f, 3.5f) + Mathf.Pow(Mathf.Abs(t.y - .564f) / .147f, 3.5f) < 1;
            // NMB J10C: the sensor dome's lens.
            if (meshName == "ball" && mesh.vertexCount == 74 && partName == "J10C") return true;
            if (meshName == "IRST" && mesh.vertexCount == 186 && partName == "J10C") return t.x > .455f && t.x < .575f && t.y > .58f && t.y < .8f;
            // NMB J10C: canopy glass and frame are texture islands of the body mesh.
            if (meshName == "J10" && mesh.vertexCount == 720 && partName == "J10C")
                return (t.y > .78f && t.x < .68f) || (t.y > .485f && t.y < .55f && t.x < .795f) ||
                    (t.x < .19f && t.y >= .55f && t.y < .575f) || (t.x > .535f && t.x < .595f && t.y >= .5f && t.y < .665f);
            return false;
        }

        // Per-triangle exclusion mask for canopy glass and intake shock cones. The canopy frame is coloured with Bob Ross (TURD) paint instead of decals. Cached per mesh shape.
        static readonly Dictionary<string, bool[]> maskCache = new Dictionary<string, bool[]>();
        public static bool[] CanopyMask(Mesh mesh, string meshName, string partName, int[] tris = null)
        {
            if (mesh == null || !mesh.isReadable) return null;
            if (tris == null) tris = mesh.triangles;
            string key = partName + "/" + meshName + "/" + mesh.vertexCount + "/" + tris.Length; bool[] mask;
            if (maskCache.TryGetValue(key, out mask)) return mask;
            var vertices = mesh.vertices; var uvs = mesh.uv; int n = tris.Length / 3; var glass = new bool[n]; bool any = false;
            for (int t = 0; t < n; t++) if (IsGlassTriangle(meshName, mesh, partName, vertices, uvs, tris, t * 3)) { glass[t] = true; any = true; }
            if (!any) { maskCache[key] = null; return null; }
            maskCache[key] = glass; return glass;
        }

        // Window panes and frames of modded cockpits whose glass is in the texture, as triangle tables (see docs/design-notes.md); stock cockpits use CanopyGlass.
        // exact: the triangles stop at the glass edge, so no skin needs trimming.
        static readonly (string part, string mesh, int vertices, bool exact, string bits)[] WindowTriangles =
        {
            ("type-20Cockpit", "body", 1229, true, "Y2CgGvjxHxPUM9AEELQKAA.."),
        };

        // The canopy triangles the studio masks by default on cockpits without a stock texture mask.
        public static bool[] AutoCanopyMask(Mesh mesh, string meshName, string partName, out bool exact)
        {
            exact = false; if (mesh == null || !mesh.isReadable) return null;
            foreach (var known in WindowTriangles)
                if (known.part == partName && known.mesh == meshName && known.vertices == mesh.vertexCount) { exact = known.exact; return KeepOffData.Read(known.bits, mesh.triangles.Length / 3); }
            return CanopyMask(mesh, meshName, partName);
        }

        // Per-triangle island label (the lowest triangle index of its connected piece, vertices welded by position). A hide key "part/mesh#N" hides island N only.
        static readonly Dictionary<Mesh, int[]> islandCache = new Dictionary<Mesh, int[]>();
        public static int[] TriangleIslands(Mesh mesh)
        {
            int[] result; if (islandCache.TryGetValue(mesh, out result)) return result;
            var tris = mesh.triangles; var verts = mesh.vertices; int n = tris.Length / 3; var weld = new Dictionary<Vector3Int, int>(); var parent = new int[verts.Length];
            for (int i = 0; i < verts.Length; i++) { parent[i] = i; var q = new Vector3Int(Mathf.RoundToInt(verts[i].x * 2000), Mathf.RoundToInt(verts[i].y * 2000), Mathf.RoundToInt(verts[i].z * 2000)); int j; if (weld.TryGetValue(q, out j)) parent[i] = j; else weld[q] = i; }
            Func<int, int> find = null; find = x => { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; };
            for (int t = 0; t < n; t++) { int a = find(tris[t * 3]), b = find(tris[t * 3 + 1]), c = find(tris[t * 3 + 2]); parent[b] = a; parent[find(c)] = find(a); }
            var lowest = new Dictionary<int, int>(); result = new int[n];
            for (int t = 0; t < n; t++) { int root = find(tris[t * 3]); if (!lowest.ContainsKey(root)) lowest[root] = t; result[t] = lowest[root]; }
            islandCache[mesh] = result; return result;
        }
        public static void ForgetIslands() { islandCache.Clear(); }
        // Hide rule for one mesh from the keys "part/mesh#island" (a connected piece) and "part/mesh@x,y,z,r" (a sphere in the mesh's local space); null when none apply.
        public static Func<int, Vector3, bool> HideRule(IEnumerable<string> keys, string meshKey, string instanceKey, Mesh mesh)
        {
            HashSet<int> islandIds = null; List<Vector4> spheres = null; bool[] listed = null;
            string islandKey = meshKey + "#", namedKey = instanceKey + "~", sphereKey = instanceKey + "@"; int triangles = -1;
            foreach (var k in keys)
            {
                if (k.StartsWith(islandKey)) { int id; if (int.TryParse(k.Substring(meshKey.Length + 1), out id)) (islandIds ?? (islandIds = new HashSet<int>())).Add(id); }
                else if (k.StartsWith(namedKey))
                {
                    // named triangles of one mesh: "vertexCount~bits"
                    var f = k.Substring(instanceKey.Length + 1).Split('~');
                    if (f.Length != 2 || mesh == null || f[0] != mesh.vertexCount.ToString()) continue;
                    if (triangles < 0) triangles = mesh.triangles.Length / 3;
                    var bits = KeepOffData.Read(f[1], triangles); if (bits == null) continue;
                    if (listed == null) listed = bits; else for (int i = 0; i < bits.Length; i++) listed[i] |= bits[i];
                }
                else if (k.StartsWith(sphereKey))
                {
                    var f = k.Substring(instanceKey.Length + 1).Split(','); float x, y, z, r; var inv = System.Globalization.CultureInfo.InvariantCulture; const System.Globalization.NumberStyles ns = System.Globalization.NumberStyles.Float;
                    if (f.Length == 4 && float.TryParse(f[0], ns, inv, out x) && float.TryParse(f[1], ns, inv, out y) && float.TryParse(f[2], ns, inv, out z) && float.TryParse(f[3], ns, inv, out r)) (spheres ?? (spheres = new List<Vector4>())).Add(new Vector4(x, y, z, r));
                }
            }
            if (islandIds == null && spheres == null && listed == null) return null;
            int[] islands = islandIds == null ? null : TriangleIslands(mesh);
            return (t, c) =>
            {
                if (listed != null && listed[t]) return true;
                if (islands != null && islandIds.Contains(islands[t])) return true;
                if (spheres != null) foreach (var sp in spheres) if ((c - new Vector3(sp.x, sp.y, sp.z)).sqrMagnitude <= sp.w * sp.w) return true;
                return false;
            };
        }
        // Spheres belong to one part instance (same part type, same mesh name elsewhere on the craft is unaffected).
        public static string InstanceKey(Part part, string meshName, uint savedPid = 0) { return MeshKey(part, meshName) + "!" + (savedPid != 0 ? savedPid : part == null ? 0u : part.persistentId); }
        struct SourceChoice { public Mesh live, own; public Bounds seen; public int vertices; }
        static readonly Dictionary<int, SourceChoice> sourceMeshes = new Dictionary<int, SourceChoice>();
        // The part's own mesh when the live one is a re-cut of the same surface. See docs/design-notes.md, "Meshes re-cut by other mods".
        public static Mesh SourceMesh(Part part, Transform tf, Mesh live)
        {
            if (live == null || tf == null || part == null || part.partInfo == null || part.partInfo.partPrefab == null) return live;
            int id = live.GetInstanceID();
            // a procedural part reshapes its mesh in place and Unity reuses ids, so a choice only holds for the same mesh while it looks the same
            if (sourceMeshes.TryGetValue(id, out SourceChoice known) && ReferenceEquals(known.live, live) && known.vertices == live.vertexCount && known.seen == live.bounds) return known.own != null ? known.own : live;
            if (sourceMeshes.Count > 4096) sourceMeshes.Clear();
            Mesh own = null; string path = null;
            for (var t = tf; t != null && t != part.transform; t = t.parent) path = path == null ? t.name : t.name + "/" + path;
            var twin = path == null ? null : part.partInfo.partPrefab.transform.Find(path); var filter = twin == null ? null : twin.GetComponent<MeshFilter>();
            if (filter != null) own = filter.sharedMesh;
            if (own == live || own == null || !own.isReadable || !live.isReadable || own.vertexCount == live.vertexCount || !SameSurface(own, live)) own = null;
            if (own != null) Debug.Log("[LiveryStudio] " + part.partInfo.name + "/" + tf.name + ": mesh was re-cut (" + live.vertexCount + " vertices, own " + own.vertexCount + "); rules use the part's own mesh");
            sourceMeshes[id] = new SourceChoice { live = live, own = own, seen = live.bounds, vertices = live.vertexCount }; return own != null ? own : live;
        }
        static bool SameSurface(Mesh a, Mesh b)
        {
            Vector3 size = a.bounds.size; float slack = .002f * (1 + size.magnitude);
            if ((a.bounds.center - b.bounds.center).magnitude > slack || (size - b.bounds.size).magnitude > slack) return false;
            float areaA = Area(a), areaB = Area(b);
            return Mathf.Abs(areaA - areaB) <= .002f * Mathf.Max(areaA, areaB);
        }
        static float Area(Mesh mesh)
        {
            var v = mesh.vertices; var t = mesh.triangles; float sum = 0;
            for (int i = 0; i + 2 < t.Length; i += 3) sum += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude;
            return sum * .5f;
        }
        public static string MeshKey(Part part, string meshName) { return (part == null || part.partInfo == null ? "" : part.partInfo.name) + "/" + meshName; }

        internal const string StudioSurfaceRule = "@studio-surface";
        // Paint applied since cockpits stopped being masked automatically; older paint keeps the built-in glass masks.
        internal const string PaintGlassRule = "@paint-glass";
        // Cockpit glass meshes follow the hide rules (the studio masks them by default) instead of always being skipped.
        internal const string GlassRulesRule = "@glass-rules";

        // Returns a trimmed copy of the mesh (an empty one for a hidden mesh), or null when it needs no trimming.
        public static Mesh TrimMesh(Transform targetTf, Mesh sourceMesh, Transform decal, string liveryLayer, bool liveryFullSkin, int liveryOrder, string hide = "", uint savedParentPid = 0)
        {
            if (targetTf == null || sourceMesh == null) return null;
            var mesh = sourceMesh; if (!mesh.isReadable) return null;
            var owner = targetTf.GetComponentInParent<Part>(); string name = targetTf.name, ownerName = owner == null || owner.partInfo == null ? "" : owner.partInfo.name;
            var rules = string.IsNullOrEmpty(hide) ? null : hide.Split(';');
            var hideRule = rules == null ? null : HideRule(rules, MeshKey(owner, name), InstanceKey(owner, name, savedParentPid), mesh);
            if (rules != null && Array.IndexOf(rules, MeshKey(owner, name)) >= 0) { var none = UnityEngine.Object.Instantiate(mesh); none.SetTriangles(new int[0], 0); return none; }
            bool studioSurface = rules != null && Array.IndexOf(rules, StudioSurfaceRule) >= 0;
            bool paintGlass = rules != null && Array.IndexOf(rules, PaintGlassRule) >= 0;
            var renderer = targetTf.GetComponent<Renderer>();
            bool glassRules = rules != null && Array.IndexOf(rules, GlassRulesRule) >= 0;
            if (studioSurface && renderer != null && Paint3D.GlassRenderer(renderer) && !(glassRules && Paint3D.CanopyRenderer(owner, renderer)))
            {
                var none = UnityEngine.Object.Instantiate(mesh);
                none.SetTriangles(Array.Empty<int>(), 0);
                return none;
            }

            Func<Vector3, Vector2, bool> drop = null;
            if (name == "F104" && mesh.vertexCount == 1140) drop = (p, uv) => (uv.y < .26f && uv.x < .76f) || (uv.x > .5f && uv.x < .76f && uv.y < .42f);
            else if (name == "body" && mesh.vertexCount == 854 && ownerName == "fightercockpit") drop = (p, uv) => (uv.y < .76f && (uv.x > .70f || (uv.x > .61f && uv.y > .25f))) || (uv.x < .105f && uv.y > .27f && uv.y < .74f);
            else if (name == "ConeIntake" && mesh.vertexCount == 529) drop = (p, uv) => p.z < -.55f;
            if (paintGlass) drop = null;
            int view = Array.IndexOf(LiveryPainter.ViewNames, liveryLayer);
            bool su57 = !paintGlass && name == "body" && mesh.vertexCount == 442 && ownerName == "Type-57-Cockpit";
            if (drop == null && view < 0 && !su57 && hideRule == null) return null;
            bool curvedCap = !liveryFullSkin && (ownerName.StartsWith("proceduralTank") || ownerName == "MPR.Cockpit.F104");
            bool smoothBody = !studioSurface && liveryOrder >= 0 && !ownerName.StartsWith("B9.Aero.Wing.Procedural.") && ownerName != "straightslat";
            curvedCap |= smoothBody;
            bool airfoil = ownerName.StartsWith("B9.Aero.Wing.Procedural.") || ownerName == "straightslat";
            Vector3 normal = -decal.forward;
            Vector3 top = view == 0 ? normal : view == 1 ? -normal : decal.up;
            Vector3 right = view < 2 ? Vector3.Cross(top, decal.up).normalized : view == 2 ? normal : -normal;
            var toWorld = targetTf.localToWorldMatrix; var normalMatrix = toWorld.inverse.transpose;
            var vertices = mesh.vertices; var uvs = mesh.uv; var normals = mesh.normals; var tris = mesh.triangles; var keep = new List<int>(tris.Length); bool hasUv = uvs.Length == vertices.Length;
            var misread = new HashSet<int>();
            var canopyMask = paintGlass ? null : CanopyMask(mesh, name, ownerName, tris);
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 c = (vertices[tris[i]] + vertices[tris[i + 1]] + vertices[tris[i + 2]]) / 3; Vector2 t = hasUv ? (uvs[tris[i]] + uvs[tris[i + 1]] + uvs[tris[i + 2]]) / 3 : Vector2.one;
                // These disconnected native mesh islands are the Su-57 glass and frame.
                int vertex = tris[i];
                if (su57 && (vertex <= 30 || (vertex >= 86 && vertex <= 123) || (vertex >= 179 && vertex <= 317))) continue;
                if (canopyMask != null && canopyMask[i / 3]) continue;
                if (hideRule != null && hideRule(i / 3, c)) continue;
                if (drop != null && drop(c, t)) continue;
                if (view >= 0 && studioSurface)
                {
                    var a = toWorld.MultiplyPoint3x4(vertices[tris[i]]);
                    var b = toWorld.MultiplyPoint3x4(vertices[tris[i + 1]]);
                    var d = toWorld.MultiplyPoint3x4(vertices[tris[i + 2]]);
                    var shadingNormal = normals.Length == vertices.Length
                        ? normalMatrix.MultiplyVector(normals[tris[i]] + normals[tris[i + 1]] + normals[tris[i + 2]])
                        : Vector3.zero;
                    if (LiveryFrame.BestView(LiveryFrame.SurfaceNormal(a, b, d, shadingNormal), top, right) != view) continue;
                }
                else if (view >= 0)
                {
                    Vector3 n = normals.Length == vertices.Length ? normals[tris[i]] + normals[tris[i + 1]] + normals[tris[i + 2]] : Vector3.Cross(vertices[tris[i + 1]] - vertices[tris[i]], vertices[tris[i + 2]] - vertices[tris[i]]);
                    n = normalMatrix.MultiplyVector(n).normalized;
                    if (airfoil)
                    {
                        Vector3 a = toWorld.MultiplyVector(vertices[tris[i + 1]] - vertices[tris[i]]), b = toWorld.MultiplyVector(vertices[tris[i + 2]] - vertices[tris[i]]);
                        Vector3 geometric = Vector3.Cross(a, b).normalized; if (Vector3.Dot(geometric, n) < -.001f) geometric = -geometric;
                        // some tapered wing caps store normals far from their real slope, which would drop the whole face
                        bool wrong = Vector3.Dot(geometric, n) < .5f;
                        if ((liveryFullSkin || wrong) && geometric.sqrMagnitude > .5f) { n = geometric; if (wrong) { misread.Add(tris[i]); misread.Add(tris[i + 1]); misread.Add(tris[i + 2]); } }
                    }
                    if (Vector3.Dot(n, normal) <= .025f) continue;
                    if (view >= 2 && !airfoil && !curvedCap && (Vector3.Dot(n, top) > .52f || (liveryFullSkin && Vector3.Dot(n, top) < -.52f))) continue;
                    if (airfoil)
                    {
                        // Tapered fairings need the side canvas on their side-facing slopes.
                        if (LiveryFrame.BestView(n, top, right) != view) continue;
                    }
                }
                keep.Add(tris[i]); keep.Add(tris[i + 1]); keep.Add(tris[i + 2]);
            }
            var copy = UnityEngine.Object.Instantiate(mesh); copy.SetTriangles(keep, 0);
            if (smoothBody)
            {
                if (view < 2) ClipCap(copy, normalMatrix, view == 0 ? top : -top, true);
                else { ClipCap(copy, normalMatrix, top, false); ClipCap(copy, normalMatrix, -top, false); }
            }
            else if (!studioSurface && curvedCap && (view == 0 || view >= 2)) ClipCap(copy, normalMatrix, top, view == 0);
            if ((liveryFullSkin || misread.Count > 0) && airfoil && normals.Length == vertices.Length)
            {
                Vector3 projection = targetTf.worldToLocalMatrix.MultiplyVector(normal).normalized; int adjusted = 0;
                foreach (int index in keep.Distinct())
                {
                    if (!liveryFullSkin && !misread.Contains(index)) continue;
                    Vector3 n = normals[index].normalized; float dot = Vector3.Dot(n, projection); if (dot >= .08f) continue;
                    Vector3 tangent = n - projection * dot; normals[index] = tangent.sqrMagnitude < .000001f ? projection : (tangent.normalized + projection * .081f).normalized; adjusted++;
                }
                copy.normals = normals; if (adjusted > 0) Debug.Log("[LiveryCoverage] " + ownerName + "/" + owner.craftID + " " + name + " " + liveryLayer + " corrected angle-clip vertices=" + adjusted);
            }
            // Keep newly baked Studio paint clear of the hull depth buffer, as in the live overlay.
            bool legacyTank = smoothBody && ownerName == "Rockomax32.BW" && name == "Rockomax_32_White";
            if (view >= 0 && (studioSurface || legacyTank) && copy.normals.Length == copy.vertexCount)
            {
                float liftMetres = studioSurface ? .003f : .002f;
                var localFromWorld = targetTf.worldToLocalMatrix;
                var positions = copy.vertices;
                var surfaceNormals = LiftDirections.For(positions, studioSurface ? mesh.normals : copy.normals);
                for (int i = 0; i < positions.Length; i++)
                {
                    var worldNormal = normalMatrix.MultiplyVector(surfaceNormals[i]).normalized;
                    positions[i] += localFromWorld.MultiplyVector(worldNormal * liftMetres);
                }
                copy.vertices = positions;
                copy.RecalculateBounds();
            }
            return copy;
        }

        struct CapVertex
        {
            public Vector3 p, n; public Vector2 uv; public Vector4 tangent;
            public static CapVertex Lerp(CapVertex a, CapVertex b, float t) { return new CapVertex { p = Vector3.Lerp(a.p, b.p, t), n = Vector3.Lerp(a.n, b.n, t), uv = Vector2.Lerp(a.uv, b.uv, t), tangent = Vector4.Lerp(a.tangent, b.tangent, t) }; }
        }

        static void ClipCap(Mesh mesh, Matrix4x4 normalsToWorld, Vector3 top, bool above)
        {
            var vertices = mesh.vertices; var normals = mesh.normals; var uv = mesh.uv; var tangents = mesh.tangents;
            if (normals.Length != vertices.Length || uv.Length != vertices.Length) return;
            var positions = new List<Vector3>(); var outputNormals = new List<Vector3>(); var outputUv = new List<Vector2>(); var outputTangents = new List<Vector4>(); var indices = new List<int>();
            float Distance(CapVertex v) { float d = Vector3.Dot(normalsToWorld.MultiplyVector(v.n).normalized, top) - .52f; return above ? d : -d; }
            CapVertex Read(int i) { return new CapVertex { p = vertices[i], n = normals[i], uv = uv[i], tangent = tangents.Length == vertices.Length ? tangents[i] : new Vector4(1, 0, 0, 1) }; }
            // Split crossing triangles so the projection boundary cannot form a staircase.
            var triangles = mesh.GetTriangles(0);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var source = new[] { Read(triangles[i]), Read(triangles[i + 1]), Read(triangles[i + 2]) }; var polygon = new List<CapVertex>(4);
                for (int j = 0; j < 3; j++)
                {
                    var a = source[j]; var b = source[(j + 1) % 3]; float da = Distance(a), db = Distance(b);
                    if (da >= 0) polygon.Add(a);
                    if ((da >= 0) != (db >= 0)) polygon.Add(CapVertex.Lerp(a, b, da / (da - db)));
                }
                for (int j = 1; j + 1 < polygon.Count; j++) foreach (var v in new[] { polygon[0], polygon[j], polygon[j + 1] })
                { indices.Add(positions.Count); positions.Add(v.p); outputNormals.Add(v.n); outputUv.Add(v.uv); outputTangents.Add(v.tangent); }
            }
            mesh.Clear(); mesh.SetVertices(positions); mesh.SetNormals(outputNormals); mesh.SetUVs(0, outputUv); mesh.SetTangents(outputTangents); mesh.SetTriangles(indices, 0); mesh.RecalculateBounds();
        }







        static readonly System.Reflection.MethodInfo LoadImageMethod =
            typeof(ImageConversion).GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

        // Called by reflection so the build does not need the Span-based overloads.
        // discardPixels frees the CPU copy; the texture can't be read afterwards.
        public static bool LoadPng(Texture2D t, byte[] data, bool discardPixels = false)
        {
            return (bool)LoadImageMethod.Invoke(null, new object[] { t, data, discardPixels });
        }

        // URL-safe base64 without padding: KSP's config reader treats "//" as a comment, which plain base64 can contain.
        public static string Encode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static byte[] Decode(string text)
        {
            string s = text.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4) { case 2: s += "=="; break; case 3: s += "="; break; }
            return Convert.FromBase64String(s);
        }

        public static Texture2D NewCanvas(int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            return t;
        }






    }
}
