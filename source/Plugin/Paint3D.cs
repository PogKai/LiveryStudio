using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace LiveryStudio
{
    // 3D paint window: an orbit view of the craft; tools paint into per-view canvases through the surface under the cursor.
    // Paint carries a material (metallic / specular / gloss). Fills can also recolour parts through Textures Unlimited (TURD "Bob Ross" paints).
    public sealed partial class Paint3D : MonoBehaviour
    {
        public static Paint3D Instance { get; private set; }
        const int CloneLayer = 28, LongSide = 2048, PaintUndoLimit = 10, UndoLimit = 60, MaxMaterials = 14;
        static readonly Vector3 Shift = new Vector3(0, -3000, 0), BallPosition = new Vector3(0, -3500, 0);
        public enum Tool { Brush, Eraser, Fill, FillPart, Picker, Stamp, FillAll, Select, Image, Text, Shape, Line, Gradient, Protect, FreeShape, Band, Camo }
        static readonly string[] ToolNames = { "Brush", "Eraser", "Fill", "Fill part", "Picker", "Stamp", "Fill all", "Select", "Image", "Text", "Shape", "Line", "Gradient", "Mask" };
        static readonly string[] ChannelNames = { "Main", "Second", "Detail", "Main + Second", "All channels" };

        sealed class Clone { public Part part; public int partId; public Mesh mesh; public int[] triView; public bool paintable; public string key; public int[] island; public Transform tf; public bool refused; public Mesh overlay; public HashSet<int> hidden; public Material[] skin; public Matrix4x4 world; public string meshName; public bool glass, canopy; public MeshRenderer skinRenderer; public bool[][] stacked; public MeshRenderer excluded; }
        readonly List<Clone> cloneOrder = new List<Clone>(); // build order, which settles ties between surfaces at one depth
        readonly HashSet<Part> canopyParts = new HashSet<Part>();
        sealed class PaintMat { public float spec = -1, gloss = .5f, metal; public string name = "Decal default"; }
        sealed class Preset { public string name, title; public Color color; public float spec, metal; }
        sealed class TuState { public PartModule module; public string section; public Array colors; }
        sealed class Step { public float[][] fitBox; public bool hasChain; public Vector3 chain; public Dictionary<int, Color32[]> px = new Dictionary<int, Color32[]>(); public Dictionary<int, byte[]> mi = new Dictionary<int, byte[]>(); public List<TuState> tu = new List<TuState>(); public Dictionary<int, bool[]> keep = new Dictionary<int, bool[]>(); public List<PaintObject> objs; public Dictionary<int, List<LiveryPaintLayer>> flat = new Dictionary<int, List<LiveryPaintLayer>>(); public Dictionary<int, List<KeyValuePair<int, LiveryPaintLayer>>> named = new Dictionary<int, List<KeyValuePair<int, LiveryPaintLayer>>>(); public List<Placed> placed; public SheetList sheetList; public bool hasCamo; public ConfigNode camo; public HashSet<string> protection; public bool Empty { get { return protection == null && keep.Count == 0 && px.Count == 0 && tu.Count == 0 && flat.Count == 0 && named.Count == 0 && placed == null && sheetList == null && objs == null && !hasCamo; } } }

        // per-view canvas state
        readonly Texture2D[] preview = new Texture2D[4];
        readonly Color32[][] px = new Color32[4][];
        readonly byte[][] mi = new byte[4][];
        readonly Color32[][] cx = new Color32[4][]; readonly byte[][] cmi = new byte[4][]; // paint plus objects: what is previewed and committed
        readonly int[][] owner = new int[4][];
        readonly float[][] depth = new float[4][];
        readonly LiveryFrame[] frames = new LiveryFrame[4];
        readonly int[] cw = new int[4], ch = new int[4];
        readonly int[] dx0 = new int[4], dy0 = new int[4], dx1 = new int[4], dy1 = new int[4];
        readonly List<PaintMat> mats = new List<PaintMat> { new PaintMat() };

        readonly List<GameObject> objects = new List<GameObject>();
        readonly Dictionary<Collider, Clone> byCollider = new Dictionary<Collider, Clone>();
        readonly List<Part> partIndex = new List<Part>(); readonly SortedSet<string> meshKeys = new SortedSet<string>();
        Camera cam, ballCam; Light lamp, ballLamp; RenderTexture rt, ballRt; Material ballMaterial; GameObject root;
        
        Vector3 target; float yaw = 35, pitch = 25, dist = 10, mirrorX;
        bool visible = true; Bounds craftBounds;

        Tool tool = Tool.Brush;
        Color color = new Color(.84f, .09f, .09f, 1);
        float size = .25f, hardness = .6f, opacity = 1f, tolerance = .12f, stampSize = 1.2f, stampRotation;
        bool stampMirror = true;
        float metal, spec = .5f, gloss = .5f; bool customMaterial;
        bool mirror = true, turdFill; int channel = 3; string presetFilter = ""; Vector2 presetScroll;
        readonly List<Preset> presets = new List<Preset>();
        string hex = "D61717", stampPath = "", status = "";
        Color32[] stamp; int stampW, stampH; bool stampUsesPaint; string[] stampFiles = new string[0];
        Vector2 lastScreen = new Vector2(-1, -1); bool stroking, orbiting, panning;
        readonly List<Step> undo = new List<Step>(), redo = new List<Step>(); Step stroke;

        bool ready, partsBuilt;
        void Awake()
        {
            Instance = this; ResetDraft();
            LoadPresets();
        }
        // Under PluginData, KSP doesn't load the library into memory at startup. An older Stamps folder is still used.
        static string StampDir
        {
            get
            {
                string mod = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio"), kept = Path.Combine(mod, "PluginData/Stamps"), old = Path.Combine(mod, "Stamps");
                return !Directory.Exists(kept) && Directory.Exists(old) ? old : kept;
            }
        }
        static bool HasLibrary { get { try { return Directory.Exists(StampDir) && Directory.GetFileSystemEntries(StampDir).Length > 0; } catch (IOException) { return false; } } }

        static float Num(string s, float fallback) { float v; return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback; }
        void LoadPresets()
        {
            foreach (var node in GameDatabase.Instance.GetConfigNodes("KSP_COLOR_PRESET"))
            {
                var c = (node.GetValue("color") ?? "").Split(','); if (c.Length < 3) continue; string name = node.GetValue("name"); if (string.IsNullOrEmpty(name)) continue;
                presets.Add(new Preset { name = name, title = node.GetValue("title") ?? name, color = new Color(Num(c[0], 255) / 255f, Num(c[1], 255) / 255f, Num(c[2], 255) / 255f, 1), spec = Num(node.GetValue("specular"), 0) / 255f, metal = Num(node.GetValue("metallic"), 0) / 255f });
            }
            presets.Sort((a, b) => string.Compare(a.title, b.title, StringComparison.OrdinalIgnoreCase));
            // Several packs repeat a paint: drop exact repeats and tell same-named variants apart.
            var seen = new HashSet<string>(); presets.RemoveAll(p => !seen.Add(p.title + "|" + ColorUtility.ToHtmlStringRGB(p.color) + "|" + p.spec.ToString("0.00") + "|" + p.metal.ToString("0.00")));
            var titles = new Dictionary<string, int>(); foreach (var p in presets) { int n; titles.TryGetValue(p.title, out n); titles[p.title] = n + 1; }
            foreach (var p in presets) if (titles[p.title] > 1) p.title += "  ·  #" + ColorUtility.ToHtmlStringRGB(p.color) + " S" + Mathf.RoundToInt(p.spec * 255) + " M" + Mathf.RoundToInt(p.metal * 255);
            Debug.Log("[Paint3D] " + presets.Count + " distinct paints in the library");
        }

        // ---------- scene construction ----------
        // As in game, transparent meshes (flags, glass) draw after the paint, or they can hide it.
        readonly List<Material> raised = new List<Material>();
        void DrawAfterPaint(MeshRenderer renderer)
        {
            var materials = renderer.materials;
            foreach (var material in materials) { if (material.renderQueue >= 3000) material.renderQueue += 500; raised.Add(material); }
        }

        static bool IsFlag(Part part, Transform mesh)
        {
            foreach (var flag in part.FindModulesImplementing<FlagDecal>())
                for (var t = mesh; t != null && t != part.transform; t = t.parent)
                    if (string.Equals(t.name, flag.textureQuadName, System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static bool GlassRenderer(Renderer rend)
        {
            string label = (rend.name + " " + (rend.sharedMaterial != null ? rend.sharedMaterial.name + " " + (rend.sharedMaterial.shader != null ? rend.sharedMaterial.shader.name : "") : "")).ToLowerInvariant();
            if (label.Contains("glass") || label.Contains("canopy") || label.Contains("window") || label.Contains("visor") || label.Contains("shockcone") || label.Contains("spike") || label.Contains("transparent")) return true;
            return rend.sharedMaterial != null && rend.sharedMaterial.renderQueue >= 3000;
        }
        // Glass of a crewed part: masked by default instead of always skipped, so the mask can be removed.
        // Automatic glass masks cover stock parts only; modded canopies use the hand masking tools.
        internal static bool StockPart(Part part)
        {
            string url = part != null && part.partInfo != null ? part.partInfo.partUrl ?? "" : "";
            return url.StartsWith("Squad/") || url.StartsWith("SquadExpansion/");
        }
        internal static bool CanopyRenderer(Part part, Renderer rend)
        {
            if (part == null || part.CrewCapacity <= 0 || !GlassRenderer(rend) || IsFlag(part, rend.transform)) return false;
            string name = rend.name.ToLowerInvariant();
            foreach (var word in new[] { "spike", "shockcone", "flag", "door", "hatch" }) if (name.Contains(word)) return false;
            return true;
        }

        IEnumerable<WorkStep> BuildSteps()
        {
            var painter = LiveryPainter.Instance; if (painter == null) throw new InvalidOperationException("Open the Livery Painter first");
            var parts = painter.Parts;
            yield return new WorkStep(.02f, "Preparing the paint canvases", false);
            for (int v = 0; v < 4; v++)
            {
                frames[v] = painter.FrameOf(v); var f = frames[v];
                cw[v] = f.width >= f.height ? LongSide : Mathf.Max(64, Mathf.RoundToInt(LongSide * f.width / f.height)); ch[v] = f.width >= f.height ? Mathf.Max(64, Mathf.RoundToInt(LongSide * f.height / f.width)) : LongSide;
                px[v] = new Color32[cw[v] * ch[v]]; mi[v] = new byte[cw[v] * ch[v]]; cx[v] = new Color32[cw[v] * ch[v]]; cmi[v] = new byte[cw[v] * ch[v]];
                owner[v] = new int[cw[v] * ch[v]]; facet[v] = new int[cw[v] * ch[v]]; depth[v] = new float[cw[v] * ch[v]]; ResetDirty(v);
                for (int i = 0; i < depth[v].Length; i++) depth[v][i] = float.MinValue;
                preview[v] = PaintKit.NewCanvas(cw[v], ch[v]);
            }
            yield return new WorkStep(.1f, "Restoring paint", false);
            StartSheets(); if (!LoadSheets(painter)) LoadExisting(painter);
            mirrorX = frames[0].centre.x;
            glassMaskDone = false;
            InitSymmetry(parts, carry == null);
            root = new GameObject("Paint3DScene"); root.layer = CloneLayer; objects.Add(root);
            var shader = PreviewShader();
            Bounds bounds = new Bounds(); bool first = true; int skippedTris = 0;
            int partNumber = 0;
            foreach (var part in parts)
            {
                yield return new WorkStep(.15f + .65f * partNumber++ / parts.Count, "Building the aircraft view (part " + partNumber + " of " + parts.Count + ")", false);
                if (part == null || LiveryMerge.IsLiveryPart(part)) continue;
                partIndex.Add(part); int pid = partIndex.Count; bool takesPaint = painter.PaintsPart(part, parts);
                foreach (var filter in part.FindModelComponents<MeshFilter>())
                {
                    var rend = filter.GetComponent<MeshRenderer>(); var mesh = filter.sharedMesh;
                    if (rend == null || mesh == null || !rend.enabled || !rend.gameObject.activeInHierarchy || !mesh.isReadable) continue;
                    var go = new GameObject("clone"); go.layer = CloneLayer; go.transform.SetParent(root.transform, false);
                    go.transform.position = rend.transform.position + Shift; go.transform.rotation = rend.transform.rotation; go.transform.localScale = rend.transform.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mesh; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = rend.sharedMaterials; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                    mesh = PaintKit.SourceMesh(part, rend.transform, mesh);
                    var block = new MaterialPropertyBlock(); rend.GetPropertyBlock(block);
                    // The editor's selection glow and heat tint would colour the view, and the pictures the wand reads.
                    block.SetColor("_RimColor", Color.clear); block.SetColor("_TemperatureColor", Color.clear); mr.SetPropertyBlock(block);
                    if (first) { bounds = rend.bounds; first = false; } else bounds.Encapsulate(rend.bounds); AddFitPoints(rend.bounds);
                    string key = PaintKit.MeshKey(part, rend.name); bool canopy = CanopyRenderer(part, rend), glass = !canopy && GlassRenderer(rend);
                    if (canopy && !glassMaskDone && StockPart(part)) painter.ProtectedParts.Add(key);
                    var info = new Clone { refused = !takesPaint, glass = glass, canopy = canopy, meshName = rend.name, world = rend.transform.localToWorldMatrix, part = part, partId = pid, mesh = mesh, key = key, island = PaintKit.TriangleIslands(mesh), tf = go.transform }; meshKeys.Add(key + " " + rend.bounds.size.ToString("F2") + " c" + (rend.bounds.center - part.transform.position).ToString("F2"));
                    var coll = go.AddComponent<MeshCollider>(); coll.sharedMesh = mesh; byCollider[coll] = info;
                    // the pointer passes through a flag to the skin under it
                    if (IsFlag(part, rend.transform)) coll.enabled = false;
                    if (glass || canopy) DrawAfterPaint(mr);
                    var ov = new GameObject("overlay"); ov.layer = CloneLayer; ov.transform.SetParent(go.transform, false);
                    var om = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; info.overlay = om;
                    ov.AddComponent<MeshFilter>().sharedMesh = om; var orr = ov.AddComponent<MeshRenderer>();
                    var ms = new Material[4];
                    for (int s = 0; s < 4; s++) { ms[s] = new Material(shader) { mainTexture = preview[s], renderQueue = 3000 }; ms[s].SetColor("_SpecColor", new Color(.25f, .25f, .25f, 1)); ms[s].SetFloat("_Shininess", .4f); }
                    info.skin = ms; info.skinRenderer = orr; orr.sharedMaterials = ms; orr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; orr.receiveShadows = false;
                    cloneOrder.Add(info);
                    skippedTris += AssignViews(info);
                }
                ShowSkinned(part);
            }
            Physics.SyncTransforms();
            partsBuilt = true;
            LoadObjects(painter); ResetFitTools();
            if (painter.SeatObjects) { painter.SeatObjects = false; craftBounds = bounds; SeatFittedObjects(); }
            SeparateStacked();
            HideUnseenSides();
            OverlapSeams();
            ExtendSavedPaint();
            craftBounds = bounds; target = bounds.center + Shift; dist = bounds.size.magnitude * 1.05f; frameWhenSized = true;
            var cg = new GameObject("Paint3DCamera"); cg.layer = CloneLayer; objects.Add(cg); cam = cg.AddComponent<Camera>(); cam.cullingMask = 1 << CloneLayer; cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(.16f, .19f, .24f); cam.fieldOfView = 32; cam.nearClipPlane = .1f; cam.farClipPlane = 200; cam.allowHDR = false; cam.renderingPath = RenderingPath.Forward;
            rt = new RenderTexture(1280, 860, 24); cam.targetTexture = rt;
            var lg = new GameObject("Paint3DLight"); objects.Add(lg); lamp = lg.AddComponent<Light>(); lamp.type = LightType.Directional; lamp.cullingMask = 1 << CloneLayer; lamp.intensity = .9f; lamp.color = new Color(1f, .98f, .94f);
            BuildBall();
            // after the camera exists: the glass check pictures the bare parts
            var glassNow = GlassPixels(); canopyFound = cloneOrder.Exists(c => c.canopy && StockPart(c.part)) || System.Array.Exists(glassNow, p => p.Count > 0); SetAutoGlass(glassNow);
            if (!glassMaskDone) { MaskGlassPixels(glassNow, true); glassMaskDone = true; }
            yield return new WorkStep(.82f, "Drawing the imported livery", false);
            foreach (var step in UnderlaySteps()) yield return new WorkStep(.82f + .1f * step, "Drawing the imported livery", false);
            for (int v = 0; v < 4; v++) { yield return new WorkStep(.93f + .015f * v, "Drawing the paint", false); FlushAll(v); }
            for (int v = 0; v < 4; v++) Debug.Log("[Paint3D] frame " + v + " centre " + frames[v].centre.ToString("F3") + " size " + frames[v].width.ToString("F3") + " x " + frames[v].height.ToString("F3") + " canvas " + cw[v] + "x" + ch[v]);
            Debug.Log("[Paint3D] meshes: " + string.Join(" | ", new List<string>(meshKeys).ToArray()));
            Debug.Log("[Paint3D] built, " + byCollider.Count + " meshes, " + skippedTris + " canopy glass and spike triangles excluded, canvases " + cw[0] + "x" + ch[0] + " / " + cw[2] + "x" + ch[2] + ", " + presets.Count + " TU colour presets");
        }

        readonly List<Mesh> posed = new List<Mesh>();

        // Bendable meshes such as engine nozzles take no paint; shown so the view matches the craft.
        void ShowSkinned(Part part)
        {
            foreach (var rend in part.FindModelComponents<SkinnedMeshRenderer>())
            {
                if (!rend.enabled || !rend.gameObject.activeInHierarchy || rend.sharedMesh == null) continue;
                var mesh = new Mesh(); rend.BakeMesh(mesh); posed.Add(mesh);
                var go = new GameObject("skinned"); go.layer = CloneLayer; go.transform.SetParent(root.transform, false);
                go.transform.position = rend.transform.position + Shift; go.transform.rotation = rend.transform.rotation; // the baked mesh is already scaled
                go.AddComponent<MeshFilter>().sharedMesh = mesh; var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = rend.sharedMaterials; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                var block = new MaterialPropertyBlock(); rend.GetPropertyBlock(block);
                block.SetColor("_RimColor", Color.clear); block.SetColor("_TemperatureColor", Color.clear); mr.SetPropertyBlock(block);
                Debug.Log("[Paint3D] skinned mesh shown: " + part.partInfo.name + " " + rend.name);
            }
        }

        // Which view paints each triangle of one mesh: sets its pick table and preview mesh and adds it to the owner maps.
        // Returns how many triangles take no paint.
        int AssignViews(Clone info)
        {
            var painter = LiveryPainter.Instance;
            var mesh = info.mesh; var m = info.world; var part = info.part;
            var hideRule = PaintKit.HideRule(painter.ProtectedParts, info.key, PaintKit.InstanceKey(part, info.meshName), mesh);
            bool paintable = !info.refused && !info.glass && !painter.ProtectedParts.Contains(info.key);
            info.paintable = paintable; info.hidden = null;
            var tris = mesh.triangles; var verts = mesh.vertices; var normals = mesh.normals;
            info.triView = new int[tris.Length / 3];
            var canopyMask = paintable ? PaintKit.CanopyMask(mesh, info.meshName, part.partInfo.name, tris) : null;
            if (canopyMask != null) canopyParts.Add(part);
            var normalMatrix = m.inverse.transpose;
            int skipped = 0;
            var excluded = new List<int>();
            for (int t = 0; t < info.triView.Length; t++)
            {
                bool off = !paintable || (hideRule != null && hideRule(t, (verts[tris[t * 3]] + verts[tris[t * 3 + 1]] + verts[tris[t * 3 + 2]]) / 3));
                if (off && !info.refused && !info.glass) excluded.Add(t);
                if (off) { info.triView[t] = -1; skipped++; continue; }
                Vector3 a = verts[tris[t * 3]], b = verts[tris[t * 3 + 1]], c = verts[tris[t * 3 + 2]];
                Vector3 wa = m.MultiplyPoint3x4(a), wb = m.MultiplyPoint3x4(b), wc = m.MultiplyPoint3x4(c);
                Vector3 n = Facing(normalMatrix, tris, verts, normals, t, wa, wb, wc);
                int view = frames[0].ViewOf(n); info.triView[t] = view;
                Raster(view, frames[view], wa, wb, wc, info.partId);
            }
            BuildOverlay(info);
            info.skinRenderer.enabled = paintable;
            ShowExcluded(info, excluded);
            return skipped;
        }

        static Vector3 Facing(Matrix4x4 normalMatrix, int[] tris, Vector3[] verts, Vector3[] normals, int t, Vector3 a, Vector3 b, Vector3 c)
        {
            var shadingNormal = normals != null && normals.Length == verts.Length
                ? normalMatrix.MultiplyVector(normals[tris[t * 3]] + normals[tris[t * 3 + 1]] + normals[tris[t * 3 + 2]])
                : Vector3.zero;
            return LiveryFrame.SurfaceNormal(a, b, c, shadingNormal);
        }

        // A triangle's own normal when a corner's stored normal runs along the face (B9 wing edges), else zero.
        static Vector3 SideOnFacet(int[] tris, Vector3[] verts, Vector3[] normals, int t)
        {
            if (normals.Length != verts.Length) return Vector3.zero;
            int a = tris[t * 3], b = tris[t * 3 + 1], c = tris[t * 3 + 2];
            var facet = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]).normalized; if (facet == Vector3.zero) return facet;
            if (Vector3.Dot(facet, normals[a] + normals[b] + normals[c]) < 0) facet = -facet;
            if (Vector3.Dot(normals[a].normalized, facet) < .8f || Vector3.Dot(normals[b].normalized, facet) < .8f || Vector3.Dot(normals[c].normalized, facet) < .8f) return facet;
            return Vector3.zero;
        }

        // The preview copy of a mesh: each triangle in the sub-mesh of the view that paints it.
        void BuildOverlay(Clone info)
        {
            var mesh = info.mesh; var m = info.world; var tris = mesh.triangles; var verts = mesh.vertices; var normals = mesh.normals;
            var scale = info.tf.localScale;
            float push = .003f / Mathf.Max(.01f, (scale.x + scale.y + scale.z) / 3f);
            var lift = normals.Length == verts.Length ? LiftDirections.For(verts, normals) : null;
            var uvs = new Vector2[tris.Length]; var overlayVerts = new Vector3[tris.Length]; var overlayNormals = new Vector3[tris.Length]; var subs = new List<int>[4]; for (int s = 0; s < 4; s++) subs[s] = new List<int>();
            for (int t = 0; t < info.triView.Length; t++)
            {
                int view = info.triView[t]; if (view < 0) continue;
                Vector3 facet = SideOnFacet(tris, verts, normals, t);
                for (int k = 0; k < 3; k++)
                {
                    int vi = tris[t * 3 + k];
                    if (normals.Length == verts.Length) overlayNormals[t * 3 + k] = facet != Vector3.zero ? facet : normals[vi];
                    var away = facet != Vector3.zero ? facet : lift != null ? lift[vi] : Vector3.zero;
                    uvs[t * 3 + k] = UV(frames[view], m.MultiplyPoint3x4(verts[vi])); overlayVerts[t * 3 + k] = verts[vi] + away * push;
                    subs[view].Add(t * 3 + k);
                }
            }
            var overlay = info.overlay; overlay.Clear(); overlay.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            overlay.vertices = overlayVerts; overlay.uv = uvs; if (normals.Length == verts.Length) overlay.normals = overlayNormals; overlay.subMeshCount = 4;
            for (int s = 0; s < 4; s++) overlay.SetTriangles(subs[s], s);
        }

        // Protecting or restoring a surface changes only which surfaces take paint, so the open studio is updated in
        // place: paint, undo history, the clipboard and the camera all stay.
        void RefreshProtection()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            FinishDrag(); ClearFillPreview();
            for (int v = 0; v < 4; v++)
            {
                Array.Clear(owner[v], 0, owner[v].Length); Array.Clear(facet[v], 0, facet[v].Length);
                for (int i = 0; i < depth[v].Length; i++) depth[v][i] = float.MinValue;
            }
            canopyParts.Clear();
            int skipped = 0;
            foreach (var clone in cloneOrder) skipped += AssignViews(clone);
            SeparateStacked();
            HideUnseenSides();
            OverlapSeams();
            // anything measured from the old surfaces is measured again when next needed
            fillViews = null; clonesByPart = null; wrapNeighbours.Clear(); shells.Clear(); profiles.Clear();
            foreach (var o in paintObjects) if (o.wrap != null) o.wrap.roundNeighbours = null;
            for (int v = 0; v < 4; v++) MarkAll(v);
            Debug.Log("[Studio] protected surfaces updated in " + timer.ElapsedMilliseconds + " ms, " + skipped + " triangles take no paint");
        }

        // Small lit sphere that shows the current paint material.
        void BuildBall()
        {
            var shader = Shader.Find("Standard") ?? Shader.Find("KSP/Specular"); if (shader == null) return;
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere); Destroy(sphere.GetComponent<Collider>()); sphere.layer = 27; sphere.transform.position = BallPosition; sphere.transform.localScale = Vector3.one * 2; objects.Add(sphere);
            ballMaterial = new Material(shader); sphere.GetComponent<Renderer>().sharedMaterial = ballMaterial;
            var cg = new GameObject("Paint3DBallCamera"); objects.Add(cg); ballCam = cg.AddComponent<Camera>(); ballCam.cullingMask = 1 << 27; ballCam.clearFlags = CameraClearFlags.SolidColor; ballCam.backgroundColor = new Color(.1f, .12f, .16f);
            ballCam.fieldOfView = 30; ballCam.transform.position = BallPosition + new Vector3(0, 0, -5); ballCam.transform.LookAt(BallPosition); ballRt = new RenderTexture(160, 160, 16); ballCam.targetTexture = ballRt;
            var lg = new GameObject("Paint3DBallLight"); objects.Add(lg); ballLamp = lg.AddComponent<Light>(); ballLamp.type = LightType.Directional; ballLamp.cullingMask = 1 << 27; ballLamp.intensity = 1.1f; ballLamp.transform.rotation = Quaternion.Euler(35, -40, 0);
        }
        void UpdateBall()
        {
            if (ballMaterial == null) return;
            ballMaterial.color = color; ballMaterial.SetFloat("_Metallic", metal); ballMaterial.SetFloat("_Glossiness", Mathf.Clamp01(gloss * (.3f + .7f * Mathf.Clamp01(spec * 1.5f))));
        }

        void LoadExisting(LiveryPainter painter)
        {
            for (int v = 0; v < 4; v++)
                foreach (var layer in painter.PaintLayersOf(v))
                {
                    if (layer.canvas == null || layer.name.StartsWith("3D paint objects")) continue;
                    byte index = layer.matSpec >= 0 ? MaterialIndex(layer.matSpec, layer.matGloss, layer.matMetal, true) : (byte)0; Color32[] src;
                    if (layer.hasFrame) { var tex = LiveryRemap.Resample(layer.canvas, layer.frameCentre, layer.frameSize, frames[v], cw[v], ch[v]); src = tex.GetPixels32(); Destroy(tex); }
                    else if (layer.canvas.width == cw[v] && layer.canvas.height == ch[v]) src = layer.canvas.GetPixels32();
                    else continue;
                    for (int i = 0; i < src.Length; i++) if (src[i].a > 0) { px[v][i] = src[i]; mi[v][i] = index; }
                }
        }

        static Vector2 UV(LiveryFrame f, Vector3 w)
        {
            Vector3 d = w - f.centre; return new Vector2(Vector3.Dot(d, f.right) / f.width + .5f, Vector3.Dot(d, f.up) / f.height + .5f);
        }
        static float Depth(LiveryFrame f, Vector3 w) { return Vector3.Dot(w - f.centre, f.normal); }

        // Rasterise a world triangle into the view's owner/depth maps (nearest surface wins).
        void Raster(int view, LiveryFrame f, Vector3 a, Vector3 b, Vector3 c, int id)
        {
            int W = cw[view], H = ch[view]; Vector2 ua = UV(f, a), ub = UV(f, b), uc = UV(f, c);
            Vector2 pa = new Vector2(ua.x * W, ua.y * H), pb = new Vector2(ub.x * W, ub.y * H), pc = new Vector2(uc.x * W, uc.y * H);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, pb.x, pc.x))), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(pa.x, pb.x, pc.x)));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, pb.y, pc.y))), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(pa.y, pb.y, pc.y)));
            float det = (pb.y - pc.y) * (pa.x - pc.x) + (pc.x - pb.x) * (pa.y - pc.y); if (Mathf.Abs(det) < 1e-6f) return;
            float da = Depth(f, a), db = Depth(f, b), dc = Depth(f, c);
            Vector3 faces = Vector3.Cross(b - a, c - a).normalized; if (Vector3.Dot(faces, f.normal) < 0) faces = -faces;
            int facing = SurfaceFill.Pack(faces);
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                float px_ = x + .5f, py_ = y + .5f;
                float l1 = ((pb.y - pc.y) * (px_ - pc.x) + (pc.x - pb.x) * (py_ - pc.y)) / det, l2 = ((pc.y - pa.y) * (px_ - pc.x) + (pa.x - pc.x) * (py_ - pc.y)) / det, l3 = 1 - l1 - l2;
                if (l1 < -.02f || l2 < -.02f || l3 < -.02f) continue;
                float dz = l1 * da + l2 * db + l3 * dc; int i = y * W + x;
                if (dz >= depth[view][i]) { depth[view][i] = dz; owner[view][i] = id; facet[view][i] = facing; }
            }
        }

        // On stock KSP (Unity 2019) KSP's translucent shaders don't draw this overlay on surfaces facing the camera.
        static Shader PreviewShader()
        {
            Shader found = Application.unityVersion.StartsWith("2019") ? Shader.Find("Legacy Shaders/Transparent/Specular") ?? Shader.Find("Legacy Shaders/Transparent/Diffuse") : Shader.Find("KSP/Alpha/Translucent Specular");
            if (found == null) found = Shader.Find("Sprites/Default");
            Debug.Log("[Paint3D] preview shader " + found.name + " (Unity " + Application.unityVersion + ")");
            return found;
        }

        // ---------- picking ----------
        struct Pick { public Clone clone; public Vector3 point, normal; public int view, triangle; public Vector2 uv; }
        bool pickAnySurface; // surface masking also picks what takes no paint
        bool Raycast(Ray ray, out Pick pick)
        {
            pick = default(Pick); RaycastHit hit;
            if (!Physics.Raycast(ray, out hit, 500, 1 << CloneLayer, QueryTriggerInteraction.Ignore)) return false;
            Clone info; if (!byCollider.TryGetValue(hit.collider, out info) || (pickAnySurface ? info.refused || info.glass : !info.paintable) || hit.triangleIndex < 0 || hit.triangleIndex >= info.triView.Length) return false;
            int view = info.triView[hit.triangleIndex]; if (view < 0) { if (!pickAnySurface) return false; view = 0; } Vector3 world = hit.point - Shift;
            pick = new Pick { clone = info, point = world, normal = hit.normal, view = view, triangle = hit.triangleIndex, uv = UV(frames[view], world) }; return true;
        }
        bool RaycastMirror(Pick p, out Pick mirrored, PaintObject owner = null)
        {
            Vector3 direction = owner == null ? MirrorNormal : GroupDirection(owner), pivot = owner == null ? MirrorPivot : GroupPivot(owner);
            Vector3 mp = pivot + Symmetry.Reflect(p.point - pivot, direction), mn = Symmetry.Reflect(p.normal, direction);
            bool hit = Raycast(new Ray(mp + mn * .3f + Shift, -mn), out mirrored);
            return hit && (LegacyMirror(direction) || (mirrored.point - mp).sqrMagnitude < CopySlack * CopySlack);
        }
        Ray ViewRay(Vector2 normalised) { return cam.ViewportPointToRay(new Vector3(normalised.x, normalised.y, 0)); }

        // ---------- materials ----------
        byte MaterialIndex(float s, float g, float m, bool exact)
        {
            for (int i = 1; i < mats.Count; i++) if (Mathf.Abs(mats[i].spec - s) < .03f && Mathf.Abs(mats[i].gloss - g) < .03f && Mathf.Abs(mats[i].metal - m) < .03f) return (byte)i;
            if (mats.Count >= MaxMaterials + 1 && !exact) return (byte)(mats.Count - 1);
            mats.Add(new PaintMat { spec = s, gloss = g, metal = m, name = MaterialLabel(s, g, m) }); return (byte)(mats.Count - 1);
        }
        static string MaterialLabel(float s, float g, float m)
        {
            string kind = m > .6f ? "Metallic" : m > .25f ? "Pearl" : g > .7f ? "Gloss" : g < .25f ? "Matte" : "Satin";
            return kind + " (s" + s.ToString("0.0", CultureInfo.InvariantCulture) + " g" + g.ToString("0.0", CultureInfo.InvariantCulture) + " m" + m.ToString("0.0", CultureInfo.InvariantCulture) + ")";
        }
        byte CurrentMaterial() { return customMaterial && MaterialShaders ? MaterialIndex(spec, gloss, metal, false) : (byte)0; }

        // ---------- painting ----------
        void Snapshot(int v)
        {
            int key = active.id * 4 + v; if (stroke == null || stroke.px.ContainsKey(key)) return;
            stroke.px[key] = (Color32[])px[v].Clone(); stroke.mi[key] = (byte[])mi[v].Clone();
        }
        void BeginStroke() { stroke = new Step(); softCover.Clear(); }
        void EndStroke() { if (stroke != null && !stroke.Empty) { undo.Add(stroke); redo.Clear(); TrimUndo(); Touch(); } stroke = null; }
        // Paint steps hold whole canvases, so only a few are kept; object-only steps are small.
        void TrimUndo()
        {
            int paintSteps = 0; foreach (var step in undo) if (step.px.Count > 0 || step.keep.Count > 0) paintSteps++;
            while (undo.Count > UndoLimit || paintSteps > PaintUndoLimit) { if (undo[0].px.Count > 0 || undo[0].keep.Count > 0) paintSteps--; undo.RemoveAt(0); }
        }
        Step Swap(Step step)
        {
            var inverse = new Step();
            if (step.hasCamo) { inverse.hasCamo = true; inverse.camo = LiveryPainter.Instance.CamoSettings; LiveryPainter.Instance.CamoSettings = step.camo; }
            SwapMask(step, inverse);
            if (step.fitBox != null) { inverse.fitBox = FitBoxCopy(); for (int v = 0; v < 4; v++) fitBox[v] = step.fitBox[v]; }
            if (step.protection != null)
            {
                inverse.protection = KeepOffData.SwapGeometry(LiveryPainter.Instance.ProtectedParts, step.protection);
                rebuildPending = true;
            }
            // undoing a layer command restores the layer list before pixels; redoing it does the same with the other list
            if (step.sheetList != null) { inverse.sheetList = ListNow(); RestoreList(step.sheetList); for (int v = 0; v < 4; v++) MarkAll(v); }
            foreach (var kv in step.px)
            {
                int v = kv.Key % 4; var target = SheetById(kv.Key / 4);
                if (target == null && inverse.sheetList != null) { var kept = inverse.sheetList.Sheets.Find(s => s.Sheet.id == kv.Key / 4); target = kept == null ? null : kept.Sheet; }
                if (target == null) continue;
                var now = PixelsOf(target, v); inverse.px[kv.Key] = now ?? new Color32[cw[v] * ch[v]]; inverse.mi[kv.Key] = MaterialsOf(target, v) ?? new byte[cw[v] * ch[v]];
                SetPixels(target, v, kv.Value, step.mi[kv.Key]); MarkAll(v);
            }
            if (step.objs != null) { int keep = selected == null ? 0 : selected.id; inverse.objs = SnapshotObjects(); foreach (var o in paintObjects) MarkObject(o); paintObjects = step.objs; foreach (var o in paintObjects) MarkObject(o); selected = paintObjects.Find(o => o.id == keep); }
            foreach (var kv in step.flat)
            {
                var painter = LiveryPainter.Instance;
                if (kv.Value != null) { painter.RestoreFlatLayers(kv.Key, kv.Value); inverse.flat[kv.Key] = null; }
                else inverse.flat[kv.Key] = painter.TakeFlatLayers(kv.Key);
            }
            foreach (var kv in step.named)
            {
                var painter = LiveryPainter.Instance;
                // a null list marks "take it out again"
                if (kv.Value[0].Value != null) { painter.PutBack(kv.Key, kv.Value); inverse.named[kv.Key] = new List<KeyValuePair<int, LiveryPaintLayer>> { new KeyValuePair<int, LiveryPaintLayer>(-1, null), kv.Value[0] }; }
                else inverse.named[kv.Key] = painter.TakeNamed(kv.Key, kv.Value[1].Value.name);
            }
            if (step.placed != null)
            {
                var layersThere = new List<LiveryPaintLayer>(); foreach (var s in step.placed) layersThere.Add(s.Layer);
                inverse.placed = PlacementsOf(layersThere); RestorePlacements(step.placed);
                for (int v = 0; v < 4; v++) underStale[v] = true;
            }
            if (step.flat.Count > 0 || step.named.Count > 0) RebuildUnderlay();
            // read all, then restore newest first, so the earliest colour is the one left
            foreach (var s in step.tu) { var now = TuGet(s.module, s.section); if (now != null) inverse.tu.Add(new TuState { module = s.module, section = s.section, colors = now }); }
            for (int i = step.tu.Count - 1; i >= 0; i--) TuSet(step.tu[i].module, step.tu[i].section, step.tu[i].colors);
            return inverse;
        }
        public void Undo() { if (undo.Count == 0) return; MarkChanged(); var last = undo[undo.Count - 1]; if (last.hasChain) chainEnd = last.chain; else chainActive = false; var step = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); redo.Add(Swap(step)); Touch(); }
        public void Redo() { if (redo.Count == 0) return; MarkChanged(); chainActive = false; var step = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); undo.Add(Swap(step)); Touch(); }
        void ResetDraft() { for (int v = 0; v < 4; v++) { draftX0[v] = draftY0[v] = int.MaxValue; draftX1[v] = draftY1[v] = -1; } }
        void ResetDirty(int v) { dx0[v] = int.MaxValue; dy0[v] = int.MaxValue; dx1[v] = -1; dy1[v] = -1; }
        void MarkAll(int v) { dx0[v] = 0; dy0[v] = 0; dx1[v] = cw[v] - 1; dy1[v] = ch[v] - 1; }
        void Mark(int v, int x0, int y0, int x1, int y1) { dx0[v] = Math.Min(dx0[v], x0); dy0[v] = Math.Min(dy0[v], y0); dx1[v] = Math.Max(dx1[v], x1); dy1[v] = Math.Max(dy1[v], y1); }
        void FlushAll(int v) { MarkAll(v); Flush(v); }
        void Flush(int v, bool dragging = false)
        {
            if (dx1[v] < 0) return; int x0 = Mathf.Max(0, dx0[v]), y0 = Mathf.Max(0, dy0[v]), x1 = Mathf.Min(cw[v] - 1, dx1[v]), y1 = Mathf.Min(ch[v] - 1, dy1[v]); ResetDirty(v); if (x1 < x0 || y1 < y0) return;
            int step = dragging ? frameStep : 1;
            if (step > 1) { draft[v] = true; draftX0[v] = Math.Min(draftX0[v], x0); draftY0[v] = Math.Min(draftY0[v], y0); draftX1[v] = Math.Max(draftX1[v], x1); draftY1[v] = Math.Max(draftY1[v], y1); }
            if (dragging) { dragStep = Math.Max(dragStep, step); dragArea = Math.Max(dragArea, (long)(x1 - x0 + 1) * (y1 - y0 + 1)); }
            // A wrapped object marks every view; the ones it doesn't change need no upload.
            bool moving = dragging && ObjectDragging;
            if (moving) Remember(v, x0, y0, x1, y1);
            RecompositeRect(v, x0, y0, x1, y1, step);
            var dropped = DropCrisp(v, x0, y0, x1, y1);
            if (moving && dropped.Count == 0 && SameAsBefore(v, x0, y0, x1, y1)) return;
            ShowRect(v, x0, y0, x1, y1, step);
            foreach (var item in dropped) ShowRect(v, item.x0, item.y0, item.x1, item.y1, 1);
        }
        // One sampling step for the whole frame: a wrapped object redraws all four views at once.
        int frameStep = 1;
        int FrameStep()
        {
            long area = 0;
            for (int v = 0; v < 4; v++) if (dx1[v] >= 0) area += ObjectArea(v, dx0[v], dy0[v], dx1[v], dy1[v]);
            return ObjectComposite.DraftStep(area);
        }
        readonly bool[] draft = new bool[4]; readonly int[] draftX0 = new int[4], draftY0 = new int[4], draftX1 = new int[4], draftY1 = new int[4];
        int dragFrames, dragStep = 1; long dragArea; double dragWorst; readonly System.Diagnostics.Stopwatch dragTimer = new System.Diagnostics.Stopwatch();
        void LateUpdate()
        {
            if (!ready) return;
            bool dragging = MouseHeld;
            if (!dragging)
                for (int v = 0; v < 4; v++) // sharpen whatever was drawn in blocks during the drag
                    if (draft[v]) { draft[v] = false; Mark(v, draftX0[v], draftY0[v], draftX1[v], draftY1[v]); draftX0[v] = draftY0[v] = int.MaxValue; draftX1[v] = draftY1[v] = -1; }
            RefreshLine();
            bool pending = false; for (int v = 0; v < 4; v++) pending |= dx1[v] >= 0;
            dragTimer.Reset(); dragTimer.Start();
            if (!dragging || !ObjectDragging) ForgetDragCache();
            if (dragging) frameStep = FrameStep();
            for (int v = 0; v < 4; v++) Flush(v, dragging);
            if (!dragging) ShowCrisp();
            if (pending && dragging && paintObjects.Count > 0) { dragFrames++; dragWorst = Math.Max(dragWorst, dragTimer.Elapsed.TotalMilliseconds); }
            else if (!dragging && dragFrames > 0)
            {
                if (dragWorst > 15) Debug.Log("[Studio] drag redraw: " + dragFrames + " updates, worst " + dragWorst.ToString("0") + " ms, largest area " + dragArea + " px, coarsest step " + dragStep + ", sharpen " + dragTimer.Elapsed.TotalMilliseconds.ToString("0") + " ms");
                dragFrames = 0; dragWorst = 0; dragArea = 0; dragStep = 1;
            }
        }

        static void Blend(ref Color32 dst, Color32 src, float a) { ObjectComposite.Blend(ref dst, src, a); }
        void Dab(Pick p, bool erase)
        {
            int v = p.view; int W = cw[v], H = ch[v]; float pxPerM = W / frames[v].width, r = Mathf.Max(1.2f, size * .5f * pxPerM); byte matIndex = CurrentMaterial();
            float cx = p.uv.x * W - .5f, cy = p.uv.y * H - .5f; int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - r)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(cx + r)), y0 = Mathf.Max(0, Mathf.FloorToInt(cy - r)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(cy + r));
            if (lineTracking) TrackLine(v, x0, y0, x1, y1);
            var ink = PrepareDabInk(v, erase, matIndex);
            var coverage = new StrokeMath.CoverageProfile(tip, r, hardness);
            var map = owner[v]; float pressure = opacity;
            DabRows(x0, x1, y0, y1, y =>
            {
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * W + x; if (map[i] == 0) continue;
                    float a = Mathf.Clamp01(coverage.At(x - cx, y - cy) * pressure);
                    if (a > 0) ink.Put(i, a);
                }
            });
            Mark(v, x0, y0, x1, y1);
            if (wrapBrush && !linePreview && tip != BrushTip.Square) WrapDab(p, erase, matIndex);
        }
        void FloodFill(Pick p)
        {
            int v = p.view; Snapshot(v); int W = cw[v], H = ch[v]; int sx = Mathf.Clamp((int)(p.uv.x * W), 0, W - 1), sy = Mathf.Clamp((int)(p.uv.y * H), 0, H - 1);
            int id = owner[v][sy * W + sx]; if (id == 0) return; Flush(v); var shown = cx[v]; Color32 seed = shown[sy * W + sx], fill = color; byte matIndex = CurrentMaterial(); var seen = new bool[W * H]; var stack = new Stack<int>(); stack.Push(sy * W + sx); seen[sy * W + sx] = true;
            int minx = sx, maxx = sx, miny = sy, maxy = sy; int tol = Mathf.RoundToInt(tolerance * 255 * 4);
            while (stack.Count > 0)
            {
                int i = stack.Pop(); int x = i % W, y = i / W; Color32 q = shown[i];
                if (Mathf.Abs(q.r - seed.r) + Mathf.Abs(q.g - seed.g) + Mathf.Abs(q.b - seed.b) + Mathf.Abs(q.a - seed.a) > tol) continue;
                px[v][i] = new Color32(fill.r, fill.g, fill.b, (byte)(255 * opacity)); mi[v][i] = matIndex; minx = Math.Min(minx, x); maxx = Math.Max(maxx, x); miny = Math.Min(miny, y); maxy = Math.Max(maxy, y);
                if (x > 0 && !seen[i - 1] && owner[v][i - 1] == id) { seen[i - 1] = true; stack.Push(i - 1); }
                if (x < W - 1 && !seen[i + 1] && owner[v][i + 1] == id) { seen[i + 1] = true; stack.Push(i + 1); }
                if (y > 0 && !seen[i - W] && owner[v][i - W] == id) { seen[i - W] = true; stack.Push(i - W); }
                if (y < H - 1 && !seen[i + W] && owner[v][i + W] == id) { seen[i + W] = true; stack.Push(i + W); }
            }
            Mark(v, minx, miny, maxx, maxy);
        }
        void FillPixels(int partId)
        {
            Color32 fill = new Color32((byte)(color.r * 255), (byte)(color.g * 255), (byte)(color.b * 255), (byte)(255 * opacity)); byte matIndex = CurrentMaterial();
            for (int v = 0; v < 4; v++)
            {
                int W = cw[v], H = ch[v]; bool any = false; int minx = W, miny = H, maxx = -1, maxy = -1;
                for (int i = 0; i < owner[v].Length; i++) if (owner[v][i] != 0 && (partId == 0 || owner[v][i] == partId)) { if (!any) { Snapshot(v); any = true; } px[v][i] = fill; mi[v][i] = matIndex; int x = i % W, y = i / W; minx = Math.Min(minx, x); maxx = Math.Max(maxx, x); miny = Math.Min(miny, y); maxy = Math.Max(maxy, y); }
                if (any) Mark(v, minx, miny, maxx, maxy);
            }
        }
        void PickColour(Pick p)
        {
            int v = p.view; int x = Mathf.Clamp((int)(p.uv.x * cw[v]), 0, cw[v] - 1), y = Mathf.Clamp((int)(p.uv.y * ch[v]), 0, ch[v] - 1); Flush(v); Color32 q = ShownOn(p.clone, v)[y * cw[v] + x];
            if (q.a > 0) { SetColour(new Color(q.r / 255f, q.g / 255f, q.b / 255f, 1)); var pm = mats[cmi[v][y * cw[v] + x]]; if (pickMaterial && MaterialShaders && pm.spec >= 0) { spec = pm.spec; gloss = pm.gloss; metal = pm.metal; customMaterial = true; } }
        }
        void PlaceStamp(Pick p, bool flip = false)
        {
            if (stamp == null) { status = "Load a PNG first (path or the Stamps list)."; return; }
            int v = p.view; Snapshot(v); int W = cw[v], H = ch[v]; float pxPerM = W / frames[v].width, widthPx = stampSize * pxPerM, heightPx = widthPx * stampH / stampW; byte matIndex = CurrentMaterial();
            float cx = p.uv.x * W, cy = p.uv.y * H, ang = stampRotation * Mathf.Deg2Rad, co = Mathf.Cos(ang), si = Mathf.Sin(ang); float rad = Mathf.Sqrt(widthPx * widthPx + heightPx * heightPx) * .5f + 2;
            int x0 = Mathf.Max(0, (int)(cx - rad)), x1 = Mathf.Min(W - 1, (int)(cx + rad)), y0 = Mathf.Max(0, (int)(cy - rad)), y1 = Mathf.Min(H - 1, (int)(cy + rad));
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                int i = y * W + x; if (owner[v][i] == 0) continue; float dx = x + .5f - cx, dy = y + .5f - cy; float a = (dx * co + dy * si) / widthPx + .5f, b = (-dx * si + dy * co) / heightPx + .5f;
                if (a < 0 || a >= 1 || b < 0 || b >= 1) continue; int sx = Mathf.Clamp((int)((flip ? 1 - a : a) * stampW), 0, stampW - 1), sy = Mathf.Clamp((int)(b * stampH), 0, stampH - 1); Color32 s = stamp[sy * stampW + sx];
                if (stampUsesPaint) s = new Color32((byte)(s.r * color.r + .5f), (byte)(s.g * color.g + .5f), (byte)(s.b * color.b + .5f), s.a);
                if (s.a > 90) mi[v][i] = matIndex; Blend(ref px[v][i], s, s.a / 255f * opacity);
            }
            Mark(v, x0, y0, x1, y1);
        }
        void LoadStamp(string path)
        {
            try
            {
                Color32[] loaded; int lw, lh; string error; if (!ReadPictureFile(path, out loaded, out lw, out lh, out error)) { fileError = error; throw new InvalidDataException(error); }
                stamp = loaded; stampW = lw; stampH = lh; stampPath = path; stampUsesPaint = ObjectComposite.IsWhiteArt(loaded); tool = Tool.Stamp; status = "Stamp loaded: " + Path.GetFileName(path) + " " + stampW + "x" + stampH;
            }
            catch (Exception e) { status = "Could not load stamp: " + e.Message; }
        }

        // ---------- Textures Unlimited recolour (TURD "Bob Ross" paints) ----------
        // Material and part-recolour options only show when both Textures Unlimited and TURD are installed.
        static bool? materialShaders;
        static bool MaterialShaders
        {
            get
            {
                if (!materialShaders.HasValue)
                {
                    materialShaders = false;
                    bool tu = false; foreach (var a in AssemblyLoader.loadedAssemblies) if (a.assembly != null && a.assembly.GetName().Name == "TexturesUnlimited") tu = true;
                    materialShaders = tu && Directory.Exists(Path.Combine(KSPUtil.ApplicationRootPath, "GameData/TURD"));
                }
                return materialShaders.Value;
            }
        }
        static MethodInfo TuMethod(PartModule m, string name) { return m.GetType().GetMethod(name); }
        static string TuSection(PartModule m) { var f = m.GetType().GetField("sectionName"); return f == null ? "" : (string)f.GetValue(m); }
        static Array TuGet(PartModule module, string section)
        {
            var get = TuMethod(module, "getSectionColors"); if (get == null) return null;
            var cols = get.Invoke(module, new object[] { section }) as Array; if (cols == null || cols.Length < 3) return null;
            var copy = Array.CreateInstance(cols.GetType().GetElementType(), cols.Length); for (int i = 0; i < cols.Length; i++) copy.SetValue(Activator.CreateInstance(cols.GetType().GetElementType(), new object[] { cols.GetValue(i) }), i);
            return copy;
        }
        static void TuSet(PartModule module, string section, Array colors) { var set = TuMethod(module, "setSectionColors"); if (set != null) set.Invoke(module, new object[] { section, colors }); }
        static bool TuRecolorable(PartModule module)
        {
            var f = module.GetType().GetField("currentTextureSet"); string setName = f == null ? null : (string)f.GetValue(module); if (string.IsNullOrEmpty(setName)) return false;
            foreach (var node in GameDatabase.Instance.GetConfigNodes("KSP_TEXTURE_SET")) if (node.GetValue("name") == setName) return string.Equals(node.GetValue("recolorable"), "true", StringComparison.OrdinalIgnoreCase) && !(node.GetValue("title") ?? "").Contains("Glass");
            return false;
        }
        // Recolours one part's recolourable texture sections; the detail channel of cockpits holds the canopy tint, so it is left alone.
        // keepFinish: only the colour changes and each section keeps its own shine.
        int TuRecolor(Part part, Color c, float specular, float metallic, bool keepFinish)
        {
            int count = 0; bool cockpit = part.partInfo.name.ToLowerInvariant().Contains("cockpit");
            for (int i = 0; i < part.Modules.Count; i++)
            {
                var module = part.Modules[i]; if (module.moduleName != "KSPTextureSwitch" || !TuRecolorable(module)) continue;
                string section = TuSection(module); var cols = TuGet(module, section); if (cols == null) continue;
                var type = cols.GetType().GetElementType();
                for (int k = 0; k < 3; k++)
                {
                    bool use = channel == 4 || (channel == 3 ? k < 2 : k == channel); if (!use || (k == 2 && cockpit)) continue;
                    object old = cols.GetValue(k); float detail = (float)type.GetField("detail").GetValue(old);
                    float s = specular, m = metallic;
                    if (keepFinish)
                    {
                        var sf = type.GetField("specular"); var mf = type.GetField("metallic");
                        if (sf != null && mf != null) { s = (float)sf.GetValue(old); m = (float)mf.GetValue(old); }
                    }
                    cols.SetValue(Activator.CreateInstance(type, new object[] { c, s, m, detail }), k);
                }
                TuSet(module, section, cols); count++;
            }
            return count;
        }
        // Textures Unlimited also repaints symmetry partners, so every original is read before anything changes.
        void TuRemember(IEnumerable<Part> targets)
        {
            var all = new List<Part>();
            foreach (var part in targets) { if (!all.Contains(part)) all.Add(part); foreach (var other in part.symmetryCounterparts) if (!all.Contains(other)) all.Add(other); }
            foreach (var part in all)
                for (int i = 0; i < part.Modules.Count; i++)
                {
                    var module = part.Modules[i]; if (module.moduleName != "KSPTextureSwitch" || !TuRecolorable(module)) continue;
                    string section = TuSection(module); var now = TuGet(module, section); if (now == null) continue;
                    string key = module.GetInstanceID() + "/" + section;
                    if (!recoloured.ContainsKey(key)) recoloured[key] = new TuState { module = module, section = section, colors = now };
                    if (stroke != null) stroke.tu.Add(new TuState { module = module, section = section, colors = TuGet(module, section) });
                }
        }
        void TurdFill(IEnumerable<Part> targets)
        {
            targets = new List<Part>(targets); TuRemember(targets);
            int parts = 0, sections = 0, asked = 0;
            foreach (var part in targets) { asked++; int n = TuRecolor(part, color, Mathf.Clamp01(spec), Mathf.Clamp01(metal), !customMaterial); if (n > 0) { parts++; sections += n; } }
            if (parts == 0) { status = "Nothing recoloured."; RecolourFailed(new List<Part>(targets)); return; }
            status = "Recoloured " + parts + (asked > parts ? " of " + asked : "") + " parts (" + ChannelNames[channel] + "). No paint pieces added." + (asked > parts ? " The other parts have no recolourable paint: use decal paint where they need colour." : "");
        }
        // Why Part recolour cannot change this part; null when it can.
        static string TuWhyNot(Part part)
        {
            if (part == null || part.partInfo == null || LiveryMerge.IsLiveryPart(part)) return "it is not a part that can be recoloured (Livery Studio's own paint part)";
            bool any = false;
            for (int i = 0; i < part.Modules.Count; i++)
            {
                var module = part.Modules[i]; if (module.moduleName != "KSPTextureSwitch") continue;
                any = true; if (TuRecolorable(module) && TuGet(module, TuSection(module)) != null) return null;
            }
            return any ? "its current texture set does not allow recolouring. Pick a recolourable texture set in the part's right-click menu" : "it has no Textures Unlimited recolour configuration";
        }
        void RecolourFailed(List<Part> targets)
        {
            string message;
            if (targets.Count == 1) message = targets[0].partInfo.title + " was not recoloured: " + (TuWhyNot(targets[0]) ?? "the " + ChannelNames[channel] + " channel has nothing to recolour on this part") + ".";
            else
            {
                int none = 0, locked = 0, other = 0;
                foreach (var part in targets) { string why = TuWhyNot(part); if (why == null) other++; else if (why.StartsWith("it has no")) none++; else if (why.StartsWith("its current")) locked++; else other++; }
                message = "None of the " + targets.Count + " parts was recoloured. " + none + " have no Textures Unlimited recolour configuration, " + locked + " use a texture set that does not allow recolouring, " + other + " have nothing to recolour on the " + ChannelNames[channel] + " channel or are not valid parts.";
            }
            RecolourNotice(message + (targets.Count == 1 ? " Use paint if this part needs colour." : " Use paint where these parts need colour."));
        }

        // On cockpit parts the Second colour channel holds only the canopy frame, so it can be repainted without touching the body or the glass.
        void CanopyFrame()
        {
            int saved = channel; channel = 1; BeginStroke(); TurdFill(canopyParts); EndStroke(); channel = saved;
            status = "Canopy frame recoloured with part paint (Second channel). Glass and body untouched. " + status;
        }
        void FillAllAction()
        {
            if (turdFill) { TurdFill(partIndex); return; }
            FillPixels(0);
        }

        void Apply(Vector2 normalised, bool first)
        {
            Pick p; if (!Raycast(ViewRay(normalised), out p)) { if (first) ClickedUnpainted(normalised); return; }
            if (StrokeTool)
            {
                if (CanStroke(p, true)) PaintStroke(p);
                return;
            }
            var copies = SymmetryCopies(p);
            switch (tool)
            {
                case Tool.Fill: if (first) AreaFill(p, copies); break;
                case Tool.Protect: MaskApply(p, copies, first); break;
                case Tool.FillPart:
                    if (first)
                    {
                        if (turdFill) { var list = new List<Part> { p.clone.part }; foreach (var m in copies) if (!list.Contains(m.clone.part)) list.Add(m.clone.part); TurdFill(list); }
                        else { var done = new List<int> { p.clone.partId }; FillPixels(p.clone.partId); foreach (var m in copies) if (!done.Contains(m.clone.partId)) { done.Add(m.clone.partId); FillPixels(m.clone.partId); } }
                    }
                    break;
                case Tool.Picker: if (first) PickColour(p); break;
                case Tool.FillAll: if (first) FillAllAction(); break;
                case Tool.Select: case Tool.Image: case Tool.Text: case Tool.Shape: ObjectToolApply(p, first); break;
                case Tool.Stamp:
                    if (!first) break;
                    PlaceStamp(p);
                    {
                        float r = stampRotation; int k = 0;
                        foreach (var m in copies) { stampRotation = RadialOn ? Turned(p.view, r, m.view, RingAngle(p.point, m.point)) : MirroredRotation(p.view, r, m.view, MirrorNormal, true); PlaceStamp(m, !RadialOn && stampMirror && StampFlips(p.view, r, m.view, MirrorNormal)); k++; }
                        stampRotation = r;
                    }
                    break;
            }
        }

        // ---------- commit into the painter's layers ----------
        // One layer per used paint material and view, so each material becomes its own group of decals.
        public void Commit()
        {
            var painter = LiveryPainter.Instance; if (painter == null || cam == null) return; int layersMade = 0;
            EndSheetTransform(true);
            for (int v = 0; v < 4; v++) Flush(v);
            crispCount = 0;
            for (int v = 0; v < 4; v++)
            {
                var items = new List<LiveryPaintLayer>();
                Color32[] merged; byte[] mergedMaterials; Flatten(v, out merged, out mergedMaterials);
                AddMaterialLayers(items, v, merged, mergedMaterials, "3D paint");
                if (paintObjects.Count > 0) AddObjectLayers(items, v, painter);
                painter.ReplacePaintLayers(v, items); layersMade += items.Count;
            }
            StoreSheets(painter);
            painter.SymmetrySettings = SaveSymmetry();
            painter.StackedHide = StackedRules();
            painter.ObjectRecords.Clear();
            foreach (var o in paintObjects) { byte[] png; var node = ObjectToNode(o, out png); painter.ObjectRecords.Add(new LiveryObjectRecord { node = node, png = png }); }
            Debug.Log("[Paint3D] committed " + layersMade + " paint layers (" + mats.Count + " materials), " + paintObjects.Count + " objects, " + crispCount + " crisp pictures");
        }

        void AddObjectLayers(List<LiveryPaintLayer> layers, int v, LiveryPainter painter)
        {
            var scratch = new Color32[px[v].Length];
            var scratchMaterials = new byte[scratch.Length];
            var run = new List<PaintObject>();
            var small = new List<KeyValuePair<PaintObject, float>>();
            SplitSmall(v, crispCount, run, small);
            AddObjectRuns(run, layers, v, painter);
            foreach (var item in small)
            {
                var made = SmallLayers(item.Key, item.Value, v, painter, scratch, scratchMaterials);
                layers.AddRange(made); crispCount += made.Count;
            }
        }

        // Which objects of a view get their own picture; the studio preview uses the same split.
        void SplitSmall(int v, int used, List<PaintObject> run, List<KeyValuePair<PaintObject, float>> small)
        {
            foreach (var o in paintObjects)
            {
                if (!o.visible || o.src == null || !PaintsView(o, v)) continue;
                float gain = used + small.Count < CrispLimit ? CrispGain(o, v) : 0;
                // A marking placed over a small one needs its own layer too, to stay above it.
                if (gain == 0 && small.Exists(item => Overlapping(item.Key, o, v))) gain = 1;
                // Apply can leave covered fins out only for an object cut on its own.
                if (gain == 0 && FrontOnly(o, v) && OverFin(o, v)) gain = 1;
                if (gain > 0) small.Add(new KeyValuePair<PaintObject, float>(o, gain));
                else run?.Add(o);
            }
        }

        List<LiveryPaintLayer> SmallLayers(PaintObject o, float gain, int v, LiveryPainter painter, Color32[] scratch, byte[] scratchMaterials, HashSet<int> painted = null)
        {
            var made = new List<LiveryPaintLayer>();
            var host = o.wrap?.part;
            if (o.wrapAcross && host != null)
            {
                foreach (int target in WrapTargets(o, v))
                {
                    var part = CrispLayer(o, v, gain, target, scratch, scratchMaterials); if (part == null) continue;
                    painter.AnchorObjectLayer(part, partIndex[target - 1]); made.Add(part);
                }
                return made;
            }
            var layer = CrispLayer(o, v, gain, 0, scratch, scratchMaterials, painted);
            if (layer != null) { if (host != null) painter.AnchorObjectLayer(layer, host); layer.frontOnly = FrontOnly(o, v); made.Add(layer); }
            return made;
        }

        // The parts a wrapped image carries onto: its own and the neighbours it reaches.
        List<int> WrapTargets(PaintObject o, int v)
        {
            var present = OwnersUnder(o, v);
            var targets = new List<int> { partIndex.IndexOf(o.wrap.part) + 1 };
            targets.AddRange(WrapNeighbours(o.wrap.part));
            targets.RemoveAll(target => target <= 0 || target > partIndex.Count || !present.Contains(target));
            return targets;
        }

        void AddObjectRuns(List<PaintObject> objects, List<LiveryPaintLayer> layers, int v, LiveryPainter painter)
        {
            var pixels = new Color32[px[v].Length];
            var materials = new byte[pixels.Length];
            // Keep runs in canvas order. Each wrapped run carries a host so the Apply
            // projection cannot transfer its pixels to another part at a wing root.
            int start = 0;
            while (start < objects.Count)
            {
                var current = objects[start];
                var host = current.wrap?.part;
                if (current.wrapAcross && host != null)
                {
                    foreach (int target in WrapTargets(current, v))
                        AddWrappedHost(current, v, target, layers, painter, pixels, materials);
                    start++;
                    continue;
                }
                int end = start + 1;
                while (end < objects.Count && !objects[end].wrapAcross && objects[end].wrap?.part == host) end++;
                for (int i = start; i < end; i++)
                    CompositeObject(objects[i], v, pixels, materials, 0, 0, cw[v] - 1, ch[v] - 1, 1);
                int first = layers.Count;
                AddMaterialLayers(layers, v, pixels, materials, "3D paint objects");
                if (host != null)
                    for (int i = first; i < layers.Count; i++) painter.AnchorObjectLayer(layers[i], host);
                start = end;
                if (start < objects.Count) { Array.Clear(pixels, 0, pixels.Length); Array.Clear(materials, 0, materials.Length); }
            }
        }

        // Part numbers that own at least one pixel where this image can draw in a view.
        HashSet<int> OwnersUnder(PaintObject o, int v)
        {
            var found = new HashSet<int>();
            if (!o.visible || o.src == null || !PaintsView(o, v)) return found;
            BoundsInView(o, v, out int a, out int b, out int c, out int d);
            int last = 0;
            for (int y = b; y <= d; y++)
                for (int x = a; x <= c; x++)
                {
                    int id = owner[v][y * cw[v] + x];
                    if (id != last) { found.Add(id); last = id; }
                }
            return found;
        }

        void AddWrappedHost(PaintObject image, int v, int target, List<LiveryPaintLayer> layers, LiveryPainter painter,
            Color32[] pixels, byte[] materials)
        {
            if (target <= 0 || target > partIndex.Count) return;
            CompositeObject(image, v, pixels, materials, 0, 0, cw[v] - 1, ch[v] - 1, 1, target);
            int first = layers.Count;
            AddMaterialLayers(layers, v, pixels, materials, "3D paint objects");
            for (int i = first; i < layers.Count; i++) painter.AnchorObjectLayer(layers[i], partIndex[target - 1]);
            Array.Clear(pixels, 0, pixels.Length);
            Array.Clear(materials, 0, materials.Length);
        }

        // One layer per used paint material, so each material becomes its own group of decals.
        void AddMaterialLayers(List<LiveryPaintLayer> items, int v, Color32[] pixels, byte[] materials, string baseName)
        {
            var mask = keepOff[v];
            if (mask != null) for (int i = 0; i < pixels.Length; i++) if (mask[i]) pixels[i].a = 0; // callers pass working copies
            var used = new bool[256]; for (int i = 0; i < pixels.Length; i++) if (pixels[i].a > 0) used[materials[i]] = true;
            for (int material = 0; material < used.Length; material++)
            {
                if (!used[material]) continue;
                var data = new Color32[pixels.Length]; double r = 0, g = 0, b = 0, n = 0;
                for (int i = 0; i < pixels.Length; i++) if (pixels[i].a > 0 && materials[i] == material) { data[i] = pixels[i]; r += pixels[i].r; g += pixels[i].g; b += pixels[i].b; n++; }
                var tex = PaintKit.NewCanvas(cw[v], ch[v]); tex.SetPixels32(data); tex.Apply(); var pm = mats[material];
                items.Add(new LiveryPaintLayer { name = baseName + (material == 0 ? "" : " - " + pm.name), canvas = tex, matSpec = pm.spec, matGloss = pm.gloss, matMetal = pm.metal, hasFrame = true, frameCentre = frames[v].centre, frameSize = new Vector2(frames[v].width, frames[v].height), matTint = n > 0 ? new Color((float)(r / n / 255), (float)(g / n / 255), (float)(b / n / 255), 1) : Color.white });
            }
        }

        public void Close() { Commit(); Shut(); }

        // ---------- camera and GUI ----------
        void SetColour(Color c) { color = new Color(c.r, c.g, c.b, 1); hex = ColorUtility.ToHtmlStringRGB(color); }
        void UsePreset(Preset p) { SetColour(p.color); spec = p.spec; metal = p.metal; gloss = Mathf.Max(.2f, .35f + .5f * p.spec); customMaterial = true; status = "Paint: " + p.title; }
        void UpdateCamera()
        {
            if (cam == null) return; pitch = Mathf.Clamp(pitch, -85, 85); dist = Mathf.Clamp(dist, .5f, 150);
            Quaternion q = Quaternion.Euler(pitch, yaw, 0); cam.transform.position = target - q * Vector3.forward * dist; cam.transform.rotation = q;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore)
            {
                // OpenGL needs more depth precision where the paint and hull nearly touch.
                Vector3 forward = q * Vector3.forward;
                Vector3 axes = new Vector3(Mathf.Abs(forward.x), Mathf.Abs(forward.y), Mathf.Abs(forward.z));
                float nearest = Vector3.Dot(craftBounds.center + Shift - cam.transform.position, forward) - Vector3.Dot(craftBounds.extents, axes);
                cam.nearClipPlane = Mathf.Max(.1f, nearest * .5f);
            }
            lamp.transform.rotation = Quaternion.Euler(50, yaw + 25, 0);
        }
        void Update()
        {
            if (!ready) return;
            if (rebuildPending && !BusyJob.Active) { rebuildPending = false; RefreshProtection(); }
            if (visible)
            {
                ExplainPendingMissingLivery();
                var area = StudioLayout.Make(Screen.width, Screen.height, uiSize, colourOpen, materialOpen, MaterialShaders);
                FitRender(Mathf.RoundToInt(area.View.w * area.Scale), Mathf.RoundToInt(area.View.h * area.Scale));
                if (frameWhenSized) { frameWhenSized = false; FrameCraft(); }
                ReleaseStuckDrags(); AutosaveTick(); RenderPending(); RedrawImported(); RedrawTransform(); RenderPoints(); LoadOneThumb(); LoadExplorerThumbnail(); RenderOneSample(); UpdateMaskDisplay(); UpdateFillPreview();
            }
            UpdateCamera(); UpdateBall();
        }
        void OnDestroy()
        {
            EndSession();
            ForgetAllCrisp();
            PaintKit.ForgetIslands();
            foreach (var info in cloneOrder)
            {
                if (info.overlay != null) Destroy(info.overlay);
                if (info.skin != null) foreach (var skinMaterial in info.skin) if (skinMaterial != null) Destroy(skinMaterial);
                var bare = info.excluded == null ? null : info.excluded.GetComponent<MeshFilter>();
                if (bare != null && bare.sharedMesh != null) Destroy(bare.sharedMesh);
            }
            if (ballMaterial != null) Destroy(ballMaterial); if (excludedMaterial != null) Destroy(excludedMaterial);
            foreach (var go in objects) if (go != null) Destroy(go);
            foreach (var mesh in posed) if (mesh != null) Destroy(mesh);
            foreach (var material in raised) if (material != null) Destroy(material);
            raised.Clear();
            for (int v = 0; v < 4; v++) { DropPartPictures(v); if (preview[v] != null) Destroy(preview[v]); }
            foreach (var t in thumbs.Values) if (t != null) Destroy(t);
            ClearExplorerPictures();
            foreach (var t in fileThumbs.Values) if (t != null) Destroy(t);
            foreach (var t in fontSamples.Values) if (t != null) Destroy(t);
            if (svTexture != null) Destroy(svTexture); if (hueTexture != null) Destroy(hueTexture);
            if (rt != null) { rt.Release(); Destroy(rt); } if (ballRt != null) { ballRt.Release(); Destroy(ballRt); } if (Instance == this) Instance = null;
        }

        static readonly Color[] Swatches = {
            new Color32(205, 24, 24, 255), new Color32(20, 30, 92, 255), new Color32(88, 168, 222, 255), new Color32(238, 238, 232, 255), new Color32(20, 22, 22, 255), new Color32(239, 108, 30, 255),
            new Color32(82, 91, 72, 255), new Color32(118, 91, 60, 255), new Color32(66, 72, 52, 255), new Color32(106, 121, 128, 255), new Color32(236, 179, 33, 255), new Color32(150, 200, 230, 255) };
        static readonly string[] SwatchNames = { "Red", "Navy", "Light blue", "White", "Black", "Orange", "RAF green", "RAF brown", "French olive", "French grey", "Gold", "Powder blue" };
        // quick paint materials: specular, gloss, metallic
        static readonly string[] MaterialNames = { "Matte", "Satin", "Gloss", "Pearl", "Metallic", "Chrome" };
        static readonly float[][] MaterialValues = { new[] { .05f, .15f, 0f }, new[] { .35f, .45f, 0f }, new[] { .7f, .85f, 0f }, new[] { .55f, .7f, .35f }, new[] { .75f, .65f, .8f }, new[] { 1f, .95f, 1f } };

        void HandleViewport(Event e, Rect view)
        {
            Vector2 mouse = e.mousePosition; bool inside = ui.Over(view);
            if (inside) freePointer = mouse;
            Vector2 Norm(Vector2 m) { return new Vector2((m.x - view.x) / view.width, 1 - (m.y - view.y) / view.height); }
            if (e.type == EventType.ScrollWheel && inside && e.shift && Sectioning) { float turn = e.delta.y != 0 ? e.delta.y : e.delta.x; if (turn != 0) StepSection(turn < 0 ? 1 : -1); e.Use(); }
            if (e.type == EventType.ScrollWheel && inside) { dist *= 1 + e.delta.y * .06f; e.Use(); }
            if (e.type == EventType.MouseDown && inside)
            {
                if (e.button == 0)
                {
                    if (pasteOnClick) { PasteAtPointer(mouse); e.Use(); return; }
                    if (RepeatDown(Norm(mouse))) { e.Use(); return; }
                    if (RowDown(mouse, Norm(mouse), view)) { e.Use(); return; }
                    if (tool == Tool.Camo) { CamoDown(Norm(mouse)); e.Use(); return; }
                    if (PinDown(mouse, Norm(mouse), view)) { e.Use(); return; }
                    if (MatchDown(Norm(mouse))) { e.Use(); return; }
                    if (FitBoxDown(mouse, Norm(mouse), view)) { e.Use(); return; }
                    if (PolygonActive) { PolyDown(mouse, Norm(mouse), view, e.shift); e.Use(); return; }
                    int handle = IsObjectTool(tool) ? HandleAt(mouse, view) : -1;
                    if (tool == Tool.FreeShape) { FreeDown(mouse, Norm(mouse), view, e.shift); e.Use(); }
                    else if (PointDown(mouse, Norm(mouse), view, e.alt)) e.Use();
                    else if (SheetDown(mouse, Norm(mouse), view)) e.Use();
                    else if (GroupDown(mouse, Norm(mouse), view)) e.Use();
                    else if (tool == Tool.Protect && !MaskPainting) { ProtectClick(Norm(mouse)); e.Use(); }
                    else if (tool == Tool.Line || tool == Tool.Gradient || tool == Tool.Band) { if (CanPaint()) ToolMouseDown(mouse, Norm(mouse)); e.Use(); }
                    else if (handle >= 0) { BeginStroke(); BeginHandle(handle, Norm(mouse)); if (handleDrag < 0) EndStroke(); e.Use(); } // an edge-on box can't be dragged
                    else if (!IsObjectTool(tool) && tool != Tool.Picker && tool != Tool.Protect && !CanPaint()) e.Use();
                    else { stroking = true; BeginStroke(); if (!IsObjectTool(tool) && tool != Tool.Picker && tool != Tool.Eraser && tool != Tool.Protect) RememberColour(color); StrokeDown(mouse, Norm(mouse), e.shift); e.Use(); }
                }
                else if (e.button == 1) { if (PolygonActive) PolyRightDown(mouse, view); orbiting = true; e.Use(); } else if (e.button == 2) { panning = true; e.Use(); }
            }
            else if (e.type == EventType.MouseDrag)
            {
                if (repeatDrag) { RepeatDragTo(Norm(mouse)); e.Use(); }
                else if (rowDrag != 0) { RowDragTo(mouse); e.Use(); }
                else if (polyDrag >= 0) { PolyDragTo(Norm(mouse)); e.Use(); }
                else if (freeHeld) { FreeDrag(Norm(mouse), e.shift); e.Use(); }
                else if (vertexDrag >= 0) { DragVertex(Norm(mouse), e.shift); e.Use(); }
                else if (pinDrag != null) { DragPin(Norm(mouse)); e.Use(); }
                else if (fitDrag >= 0) { DragFitBox(Norm(mouse), e.shift); e.Use(); }
                else if (groupDrag >= 0) { DragGroup(Norm(mouse), e.shift); e.Use(); }
                else if (sheetDrag >= 0) { DragSheet(Norm(mouse), e.shift); e.Use(); }
                else if (lineActive || gradDrag) { ToolMouseDrag(mouse, Norm); e.Use(); }
                else if (handleDrag >= 0) { DragHandle(Norm(mouse), e.shift, e.alt); e.Use(); }
                else if (stroking)
                {
                    StrokeDrag(mouse, e.shift, view, Norm); e.Use();
                }
                else if (orbiting) { if (e.delta.sqrMagnitude > 4) polyRightMoved = true; yaw += e.delta.x * .4f; pitch += e.delta.y * .4f; e.Use(); }
                else if (panning) { target -= (cam.transform.right * e.delta.x - cam.transform.up * e.delta.y) * dist * .0012f; e.Use(); }
            }
            else if (e.type == EventType.MouseUp)
            {
                if (e.button == 1) PolyRightUp(); polyDrag = -1;
                CamoUp(Norm(mouse)); freeHeld = false; EndVertex(); EndGroupDrag(); EndFitBoxDrag(); EndPinDrag(); sheetDrag = -1;
                RepeatUp(); rowDrag = 0;
                AddAwaitedCopy();
                if (stroking) StrokeUp(Norm);
                if (lineActive || gradDrag) ToolMouseUp(mouse, Norm);
                else if (stroking || handleDrag >= 0) EndStroke(); stroking = orbiting = panning = false; handleDrag = -1; objectDrag = false; movePending = false;
            }
        }
    }
}
