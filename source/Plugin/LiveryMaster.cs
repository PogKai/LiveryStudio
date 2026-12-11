using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Profiling;

namespace LiveryStudio
{
    // Carries every livery decal of a craft, on its root part. Each stored piece is a decal (parent, local transform, scale, depth, picture)
    // projected onto its parent's meshes. Every part has this module (PaintHost); parts without paint drop it.
    public class ModuleLiveryMaster : PartModule
    {
        sealed class Piece
        {
            public string parentId = ""; public uint parentPid;
            public Vector3 pos; public Quaternion rot = Quaternion.identity;
            public float scale = 1, depth = .1f, opacity = 1, cutoff, wear, spec = -1, gloss = .5f, metal; public string tint = "1,1,1";
            public int order = -1; public string layer = "", preset = "", element = "", hide = ""; public bool fullSkin;
            public string data = "";
            // runtime
            public Part parentPart; public GameObject root; public Material material; public Texture2D texture; public Picture picture;
            public Piece leader; public Material body; public bool solid, batchMaterial; public readonly List<Baked> baked = new List<Baked>();
            public Shape shape; public readonly List<PaintTarget> targets = new List<PaintTarget>(); public readonly List<Mesh> meshes = new List<Mesh>();
            public Vector3 cullCentre; public float cullRadius; // bounding sphere, centre in parent space
            public bool IsBase { get { return element == "Base" || element == "Base paint"; } }
            public bool Detail { get { return !IsBase; } }
        }

        sealed class Baked { public Transform tf; public Mesh mesh; }

        readonly struct PaintTarget
        {
            public readonly TargetBounds bounds;
            public readonly Transform transform; public readonly Mesh mesh; // a baked mesh drawn on this transform

            public PaintTarget(Transform transform, Mesh mesh, TargetBounds bounds)
            {
                this.bounds = bounds; this.transform = transform; this.mesh = mesh;
            }
        }

        // A baked mesh's local bounding box, tested against the camera's planes.
        sealed class TargetBounds
        {
            public readonly Bounds local;

            public TargetBounds(Bounds local) { this.local = local; }

            public bool IsVisible(Transform transform, Plane[] planes)
            {
                var matrix = transform.localToWorldMatrix;
                var centre = matrix.MultiplyPoint3x4(local.center);
                var extents = local.extents;
                var worldExtents = new Vector3(
                    Mathf.Abs(matrix.m00) * extents.x + Mathf.Abs(matrix.m01) * extents.y + Mathf.Abs(matrix.m02) * extents.z,
                    Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y + Mathf.Abs(matrix.m12) * extents.z,
                    Mathf.Abs(matrix.m20) * extents.x + Mathf.Abs(matrix.m21) * extents.y + Mathf.Abs(matrix.m22) * extents.z);
                var world = new Bounds(centre, worldExtents * 2);
                world.Expand(.02f);
                return testPlanes(planes, world);
            }
        }

        static readonly Plane[] renderPlanes = new Plane[6];
        // Both Unity versions expose these array overloads. Bind them explicitly so a
        // newer reference cannot pull the Span overloads into the .NET Framework build.
        static readonly Action<Matrix4x4, Plane[]> calculatePlanes =
            BindGeometry<Action<Matrix4x4, Plane[]>>("CalculateFrustumPlanes", typeof(Matrix4x4), typeof(Plane[]));
        static readonly Func<Plane[], Bounds, bool> testPlanes =
            BindGeometry<Func<Plane[], Bounds, bool>>("TestPlanesAABB", typeof(Plane[]), typeof(Bounds));

        static T BindGeometry<T>(string name, params Type[] args) where T : Delegate
        {
            var method = typeof(GeometryUtility).GetMethod(name, args);
            return method == null ? null : (T)Delegate.CreateDelegate(typeof(T), method);
        }

        // Pieces and aircraft with the same picture share one texture, held only on the graphics card.
        sealed class Picture { public Texture2D texture; public int users; public bool soft; }
        static readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>(StringComparer.Ordinal);

        static Picture Acquire(string data)
        {
            Picture shared; if (!pictures.TryGetValue(data, out shared)) shared = new Picture();
            if (shared.texture == null)
            {
                var texture = PaintKit.NewCanvas(2, 2);
                if (!PaintKit.LoadPng(texture, PaintKit.Decode(data), !OwnPaint.Active)) { Destroy(texture); return null; }
                if (OwnPaint.Active) { shared.soft = OwnPaint.SoftAlpha(texture); texture.Apply(false, true); }
                texture.wrapMode = TextureWrapMode.Clamp; texture.filterMode = FilterMode.Bilinear; shared.texture = texture; pictures[data] = shared;
            }
            shared.users++; return shared;
        }

        static void Release(string data)
        {
            Picture shared; if (!pictures.TryGetValue(data, out shared) || --shared.users > 0) return;
            if (shared.texture != null) Destroy(shared.texture); pictures.Remove(data);
        }

        // What a part's meshes looked like when its pieces were projected.
        sealed class Shape
        {
            public readonly List<int> ids = new List<int>(); public readonly List<float> values = new List<float>();
            public bool Matches(Shape o)
            {
                if (o == null || o.ids.Count != ids.Count || o.values.Count != values.Count) return false;
                for (int i = 0; i < ids.Count; i++) if (ids[i] != o.ids[i]) return false;
                for (int i = 0; i < values.Count; i++) if (Mathf.Abs(values[i] - o.values[i]) > .003f) return false;
                return true;
            }
        }

        readonly List<Piece> pieces = new List<Piece>();
        bool dirty = true, hooked, started; float rebuildAt;
        IEnumerator<bool> job; float jobStarted; int jobDone;
        static readonly HashSet<ModuleLiveryMaster> building = new HashSet<ModuleLiveryMaster>();
        public static bool Building { get { building.RemoveWhere(m => m == null); return building.Count > 0; } }
        public static float BuildProgress { get { float done = 0, total = 0; foreach (var m in building) if (m != null) { done += m.jobDone; total += m.pieces.Count; } return total > 0 ? done / total : 1; } }
        public static float BuildSeconds { get { float longest = 0; foreach (var m in building) if (m != null) longest = Mathf.Max(longest, Time.realtimeSinceStartup - m.jobStarted); return longest; } }

        public int PieceCount { get { return pieces.Count; } }
        // Paint saved by a newer version, held as read so saving doesn't lose it.
        ConfigNode unknown;
        public bool Unsupported { get { return unknown != null; } }
        public bool Holds { get { return pieces.Count > 0 || broken.Count > 0 || unknown != null; } }
        // Pieces that could not be read, written back unchanged.
        readonly List<ConfigNode> broken = new List<ConfigNode>();
        bool Legacy { get { return part.partInfo != null && part.partInfo.name == LiveryMerge.LegacyPartName; } }
        public string PresetName { get { foreach (var p in pieces) if (!string.IsNullOrEmpty(p.preset)) return p.preset; return ""; } }

        public override void OnLoad(ConfigNode node)
        {
            job = null; building.Remove(this); Teardown(); pieces.Clear(); broken.Clear(); unknown = null;
            if (!PaintFormat.Reads(node))
            {
                unknown = node.CreateCopy(); dirty = false;
                Debug.LogWarning("[LiveryMaster] " + PaintFormat.Newer);
                ScreenMessages.PostScreenMessage(PaintFormat.Newer, 8f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            foreach (var n in node.GetNodes("PIECE"))
            {
                try { pieces.Add(ReadPiece(n)); }
                catch (Exception e) { broken.Add(n.CreateCopy()); Debug.LogWarning("[LiveryMaster] kept an unreadable paint piece as it is: " + e.Message); }
            }
            dirty = true;
        }

        static Piece ReadPiece(ConfigNode n)
        {
            var p = new Piece { parentId = n.GetValue("parent") ?? "", data = n.GetValue("data") ?? "", layer = n.GetValue("layer") ?? "", preset = n.GetValue("preset") ?? "", element = n.GetValue("element") ?? "", hide = n.GetValue("hide") ?? "" };
            uint.TryParse(n.GetValue("parentPid"), out p.parentPid);
            if (n.HasValue("pos")) p.pos = ConfigNode.ParseVector3(n.GetValue("pos"));
            if (n.HasValue("rot")) p.rot = ConfigNode.ParseQuaternion(n.GetValue("rot"));
            p.spec = F(n, "spec", -1); p.gloss = F(n, "gloss", .5f); p.metal = F(n, "metal", 0); p.tint = n.GetValue("tint") ?? "1,1,1"; p.scale = F(n, "scale", 1); p.depth = F(n, "depth", .1f); p.opacity = F(n, "opacity", 1); p.cutoff = F(n, "cutoff", 0); p.wear = F(n, "wear", 0);
            int.TryParse(n.GetValue("order"), NumberStyles.Integer, CultureInfo.InvariantCulture, out p.order); if (!n.HasValue("order")) p.order = -1;
            bool.TryParse(n.GetValue("fullSkin"), out p.fullSkin);
            return p;
        }

        public override void OnSave(ConfigNode node)
        {
            if (unknown != null) { PaintFormat.Keep(unknown, node); return; }
            if (HighLogic.LoadedSceneIsFlight && !Leaving)
            {
                Rehome();
                // docking can renumber a part, so a built piece saves the ids its part has now
                foreach (var p in pieces) if (p.parentPart != null && p.parentPart.partInfo != null) { p.parentPid = p.parentPart.persistentId; p.parentId = p.parentPart.partInfo.name + "_" + p.parentPart.craftID; }
            }
            if (pieces.Count == 0 && broken.Count == 0) return;
            node.SetValue(PaintFormat.Key, PaintFormat.Current, true);
            foreach (var p in pieces)
            {
                var n = node.AddNode("PIECE");
                n.AddValue("parent", p.parentId); n.AddValue("parentPid", p.parentPid);
                n.AddValue("pos", ConfigNode.WriteVector(p.pos)); n.AddValue("rot", ConfigNode.WriteQuaternion(p.rot));
                n.AddValue("scale", p.scale); n.AddValue("depth", p.depth); n.AddValue("opacity", p.opacity); n.AddValue("cutoff", p.cutoff); n.AddValue("wear", p.wear);
                n.AddValue("order", p.order); n.AddValue("layer", p.layer); n.AddValue("preset", p.preset); n.AddValue("element", p.element); n.AddValue("hide", p.hide); n.AddValue("fullSkin", p.fullSkin);
                n.AddValue("spec", p.spec); n.AddValue("gloss", p.gloss); n.AddValue("metal", p.metal); n.AddValue("tint", p.tint);
                n.AddValue("data", p.data);
            }
            foreach (var b in broken) node.AddNode(b.CreateCopy());
        }

        static float F(ConfigNode n, string key, float fallback)
        {
            float v; return float.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        public override void OnStart(StartState state)
        {
            if (Legacy)
            {
                foreach (var r in part.FindModelComponents<Renderer>()) r.enabled = false;
                foreach (var c in part.FindModelComponents<Collider>()) c.enabled = false;
            }
            started = true; if (!Holds) return;
            Hook(true);
            dirty = true; rebuildAt = Time.realtimeSinceStartup + (HighLogic.LoadedSceneIsEditor ? .3f : 1.5f);
        }

        void Hook(bool on)
        {
            if (on == hooked) return; hooked = on;
            if (on)
            {
                Camera.onPreCull += Render;
                GameEvents.onEditorShipModified.Add(OnShipModified); GameEvents.onVesselWasModified.Add(OnVesselModified); GameEvents.onEditorPartEvent.Add(OnPartEvent);
            }
            else
            {
                Camera.onPreCull -= Render;
                GameEvents.onEditorShipModified.Remove(OnShipModified); GameEvents.onVesselWasModified.Remove(OnVesselModified); GameEvents.onEditorPartEvent.Remove(OnPartEvent);
            }
        }

        void OnShipModified(ShipConstruct ship) { dirty = true; rebuildAt = Time.realtimeSinceStartup + .4f; MoveToRoot(ship); }

        // Re-rooting fires no ship-modified event.
        void OnPartEvent(ConstructionEventType type, Part p) { if (type == ConstructionEventType.PartRootSelected && EditorLogic.fetch != null) MoveToRoot(EditorLogic.fetch.ship); }

        // Paint follows the editor root, so re-rooting and then deleting the old root keeps it.
        void MoveToRoot(ShipConstruct ship)
        {
            var root = EditorLogic.RootPart;
            if (!HighLogic.LoadedSceneIsEditor || Legacy || unknown != null || !Holds || root == null || root == part || root.Modules == null || ship == null || !ship.parts.Contains(part)) return;
            var target = root.Modules.GetModule<ModuleLiveryMaster>() ?? root.AddModule(typeof(ModuleLiveryMaster).Name, true) as ModuleLiveryMaster;
            if (target == null || target == this || target.unknown != null) return;
            var node = new ConfigNode("MODULE"); target.OnSave(node); OnSave(node);
            target.OnLoad(node); target.started = true; target.Hook(true); target.rebuildAt = Time.realtimeSinceStartup + .3f;
            Hook(false); job = null; building.Remove(this); Teardown(); pieces.Clear(); broken.Clear();
            Debug.Log("[LiveryMaster] moved " + target.pieces.Count + " paint pieces to the new root " + root.partInfo.name);
        }
        void OnVesselModified(Vessel v) { rehomeAt = 0; if (part != null && v == part.vessel) { dirty = true; rebuildAt = Time.realtimeSinceStartup + .5f; } }

        // ---- flight: paint follows its parts (design-notes "Paint follows its parts in flight") ----
        // Set while a scene is being left, when every part is destroyed anyway.
        internal static bool Leaving;
        float rehomeAt;

        // Hands every piece whose part now belongs to another vessel, or to a vessel with another root, to the paint module on that root.
        void Rehome()
        {
            rehomeAt = Time.realtimeSinceStartup + 1f;
            if (unknown != null || pieces.Count == 0) return;
            DropDestroyed();
            var sent = SendHome(pieces, part);
            if (sent != null) pieces.RemoveAll(sent.Contains);
        }

        // Paint on a part that was destroyed goes with it, so saves do not carry it for ever.
        void DropDestroyed()
        {
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                var p = pieces[i]; if (ReferenceEquals(p.parentPart, null) || p.parentPart != null) continue;
                Dispose(p); pieces.RemoveAt(i);
            }
        }

        // Built pieces keep their geometry: it hangs from the part they paint.
        static HashSet<Piece> SendHome(List<Piece> from, Part holder)
        {
            Dictionary<Part, List<Piece>> moves = null; HashSet<string> own = null;
            foreach (var p in from)
            {
                Part parent = p.parentPart;
                if (parent == null && p.parentPid != 0)
                {
                    // A piece not built yet stays if its part is on this vessel. KSP renumbers a craft launched twice, so the saved number may be another vessel's.
                    if (own == null) { own = new HashSet<string>(); if (holder != null && holder.vessel != null) foreach (var c in holder.vessel.parts) if (c != null && c.partInfo != null) { own.Add(c.persistentId.ToString()); own.Add(c.partInfo.name + "_" + c.craftID); } }
                    if (own.Contains(p.parentPid.ToString()) || own.Contains(p.parentId)) continue;
                    if (!FlightGlobals.FindLoadedPart(p.parentPid, out parent) || parent == null || parent.partInfo == null || parent.partInfo.name + "_" + parent.craftID != p.parentId) continue;
                }
                if (parent == null || parent.vessel == null || !parent.vessel.loaded) continue;
                Part home = parent.vessel.rootPart;
                if (home == null || ReferenceEquals(home, holder) || home.Modules == null || home.State == PartStates.DEAD) continue;
                if (moves == null) moves = new Dictionary<Part, List<Piece>>();
                if (!moves.TryGetValue(home, out List<Piece> list)) moves[home] = list = new List<Piece>();
                list.Add(p);
            }
            if (moves == null) return null;
            var sent = new HashSet<Piece>();
            foreach (var move in moves)
            {
                var target = move.Key.Modules.GetModule<ModuleLiveryMaster>() ?? move.Key.AddModule(typeof(ModuleLiveryMaster).Name, true) as ModuleLiveryMaster;
                if (target == null || target.unknown != null) continue;
                target.pieces.AddRange(move.Value); foreach (var p in move.Value) sent.Add(p);
                target.started = true; target.enabled = true; target.Hook(true); target.dirty = true; target.rebuildAt = Time.realtimeSinceStartup + .5f;
                Debug.Log("[LiveryMaster] " + move.Value.Count + " paint pieces now belong to " + move.Key.vessel.vesselName + " (root " + (move.Key.partInfo == null ? "?" : move.Key.partInfo.name) + ")");
            }
            return sent;
        }

        void OnDestroy()
        {
            Hook(false); job = null; building.Remove(this);
            if (HighLogic.LoadedSceneIsFlight && !Leaving)
            {
                try { var sent = unknown == null && pieces.Count > 0 ? SendHome(pieces, part) : null; if (sent != null) pieces.RemoveAll(sent.Contains); }
                catch (Exception e) { Debug.LogError("[LiveryMaster] " + e); }
                Remains.Keep(pieces);
            }
            Teardown();
        }

        // Draws paint left on surviving parts after the part holding it is destroyed, until their vessel has a root to hold it. It frees each piece with its part.
        sealed class Remains : MonoBehaviour
        {
            readonly List<Piece> kept = new List<Piece>();

            public static void Keep(List<Piece> from)
            {
                var alive = from.FindAll(p => p.parentPart != null && p.root != null && (p.targets.Count > 0 || p.leader != null));
                if (alive.Count == 0) return;
                from.RemoveAll(alive.Contains);
                new GameObject("LiveryRemains").AddComponent<Remains>().kept.AddRange(alive);
            }

            void OnEnable() { Camera.onPreCull += Render; }
            void OnDisable() { Camera.onPreCull -= Render; }
            void Render(Camera camera) { Draw(kept, camera); }
            void LateUpdate()
            {
                for (int i = kept.Count - 1; i >= 0; i--) if (kept[i].parentPart == null) { Dispose(kept[i]); kept.RemoveAt(i); }
                if (!Leaving && kept.Count > 0) { var sent = SendHome(kept, null); if (sent != null) kept.RemoveAll(sent.Contains); }
                if (kept.Count == 0) Destroy(gameObject);
            }
            void OnDestroy() { foreach (var p in kept) Dispose(p); kept.Clear(); }
        }

        void LateUpdate()
        {
            if (unknown != null || !started) return;
            if (!Holds && job == null) { Drop(); return; }
            if (!hooked) Hook(true);
            if (HighLogic.LoadedSceneIsFlight && !Leaving && Time.realtimeSinceStartup >= rehomeAt) { Rehome(); if (!Holds && job == null) { Drop(); return; } }
            if (dirty && Time.realtimeSinceStartup >= rebuildAt) { dirty = false; job = Rebuild(); jobStarted = Time.realtimeSinceStartup; jobDone = 0; building.Add(this); }
            if (job == null) return;
            var slice = System.Diagnostics.Stopwatch.StartNew();
            try { while (slice.ElapsedMilliseconds < 40) if (!job.MoveNext()) { job = null; break; } }
            catch (Exception e) { Debug.LogError("[LiveryMaster] " + e); job = null; }
            if (job == null) building.Remove(this);
        }

        // A part without paint sheds the module, so craft files and saves carry it only where there is paint.
        internal void DropIfEmpty() { if (!Holds && job == null) Drop(); }
        void Drop()
        {
            if (part == null || Legacy || part.Modules == null) return;
            Hook(false); part.Modules.Remove(this); Destroy(this);
        }

        IList<Part> AllParts()
        {
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null) return EditorLogic.fetch.ship.parts;
            return part.vessel != null ? (IList<Part>)part.vessel.parts : new List<Part>();
        }

        static void ClearGeometry(Piece p)
        {
            foreach (var m in p.meshes) if (m != null) Destroy(m); p.meshes.Clear(); p.targets.Clear();
            foreach (var b in p.baked) if (b.mesh != null) Destroy(b.mesh); p.baked.Clear(); p.leader = null;
            if (p.batchMaterial) { if (p.material != null) Destroy(p.material); p.material = null; p.batchMaterial = false; }
            if (p.root != null) Destroy(p.root); p.root = null; p.parentPart = null; p.shape = null;
        }

        static void Dispose(Piece p)
        {
            ClearGeometry(p);
            if (p.material != null) Destroy(p.material); p.material = null;
            if (p.body != null) Destroy(p.body); p.body = null;
            if (!ReferenceEquals(p.texture, null)) Release(p.data); p.texture = null; p.picture = null;
        }

        void Teardown() { foreach (var p in pieces) Dispose(p); }


        static IEnumerable<MeshRenderer> PaintableRenderers(Part parent)
        {
            var found = new List<MeshRenderer>(parent.FindModelComponents<MeshRenderer>());
            // in flight KSP keeps an engine's cover outside the part's model
            foreach (var cover in parent.FindModulesImplementing<ModuleJettison>())
            {
                if (cover.isJettisoned || cover.jettisonTransform == null) continue;
                foreach (var r in cover.jettisonTransform.GetComponentsInChildren<MeshRenderer>())
                    if (!found.Contains(r)) found.Add(r);
            }
            foreach (var r in found)
                if (r.gameObject.activeInHierarchy && r.sharedMaterial != null && OwnPaint.Eligible(r)) yield return r;
        }

        static readonly List<Vector3> shapeVertices = new List<Vector3>();
        static Shape ShapeOf(Part parent, List<MeshRenderer> renderers)
        {
            var shape = new Shape(); bool editor = HighLogic.LoadedSceneIsEditor;
            foreach (var r in renderers)
            {
                var filter = r.GetComponent<MeshFilter>(); var mesh = filter == null ? null : PaintKit.SourceMesh(parent, r.transform, filter.sharedMesh); if (mesh == null) continue;
                shape.ids.Add(r.GetInstanceID()); shape.ids.Add(mesh.GetInstanceID()); shape.ids.Add(mesh.vertexCount);
                if (!editor) continue; // in flight, animated surfaces must not trigger a new projection
                Matrix4x4 local = parent.transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
                for (int i = 0; i < 12; i++) shape.values.Add(local[i % 3, i / 3]);
                var b = mesh.bounds; shape.values.Add(b.center.x); shape.values.Add(b.center.y); shape.values.Add(b.center.z); shape.values.Add(b.size.x); shape.values.Add(b.size.y); shape.values.Add(b.size.z);
                if (!mesh.isReadable) continue;
                var v = shapeVertices; mesh.GetVertices(v); double sum = 0; for (int i = 0; i < v.Count; i++) { var q = v[i]; sum += (q.x + 3 * q.y + 7 * q.z) * (i % 13 + 1); }
                shape.values.Add((float)(sum / Mathf.Max(1, v.Count))); // catches in-place edits such as procedural wings
            }
            return shape;
        }

        static Part FindParent(Piece paint, Dictionary<uint, Part> byPid, Dictionary<string, Part> byId)
        {
            if (paint.parentPid != 0 && byPid.TryGetValue(paint.parentPid, out Part parent)) return parent;
            byId.TryGetValue(paint.parentId, out parent);
            return parent;
        }

        internal bool HasMisorientedPaint(Quaternion[] projections, Dictionary<uint, Part> byPid, Dictionary<string, Part> byId)
        {
            foreach (var paint in pieces)
            {
                Part parent = FindParent(paint, byPid, byId);
                if (parent != null && LiveryPainter.ProjectionMismatch(paint.layer, parent.transform.rotation * paint.rot, projections))
                    return true;
            }
            return false;
        }

        // Projects only pieces that are new or whose part changed shape. Resumable, so a first build doesn't freeze the game.
        IEnumerator<bool> Rebuild()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            if (HighLogic.LoadedSceneIsFlight && !Leaving) DropDestroyed();
            var byPid = new Dictionary<uint, Part>(); var byId = new Dictionary<string, Part>();
            foreach (var c in AllParts())
            {
                if (c == null || c.partInfo == null) continue;
                byPid[c.persistentId] = c; byId[c.partInfo.name + "_" + c.craftID] = c;
            }
            if (!OwnPaint.Active) { Debug.LogError("[LiveryMaster] the paint shader bundle is missing or unsupported: livery paint is not drawn"); yield break; }
            var own = RebuildOwn(byPid, byId, timer); while (own.MoveNext()) yield return true;
        }

        // Rebuilds a part's paint as a whole, so its solid pieces can share draws.
        IEnumerator<bool> RebuildOwn(Dictionary<uint, Part> byPid, Dictionary<string, Part> byId, System.Diagnostics.Stopwatch timer)
        {
            var parents = new Dictionary<Part, List<Piece>>(); int built = 0, kept = 0, lost = 0;
            foreach (var p in pieces)
            {
                jobDone++;
                // A part held on the cursor leaves the ship list but keeps its paint, which moves with it.
                Part parent = p.root != null ? p.parentPart : null;
                if (parent == null) parent = FindParent(p, byPid, byId);
                if (parent == null) { ClearGeometry(p); lost++; continue; }
                List<Piece> list; if (!parents.TryGetValue(parent, out list)) parents[parent] = list = new List<Piece>();
                list.Add(p);
            }
            foreach (var pair in parents)
            {
                yield return true;
                var parent = pair.Key; var list = pair.Value; int builtBefore = built, lostBefore = lost;
                try
                {
                    var renderers = new List<MeshRenderer>(PaintableRenderers(parent)); var shape = ShapeOf(parent, renderers);
                    bool same = true; foreach (var p in list) if (p.root == null || p.parentPart != parent || !shape.Matches(p.shape)) { same = false; break; }
                    if (same) { kept += list.Count; continue; }
                    foreach (var p in list) ClearGeometry(p);
                    foreach (var p in list) { if (BuildOwn(p, parent, renderers)) { p.shape = shape; built++; } else lost++; }
                    BatchSolids(list);
                }
                catch (Exception e)
                {
                    // one part's failure must not stop the paint of the others
                    Debug.LogError("[LiveryMaster] paint on " + parent.name + " failed: " + e);
                    foreach (var p in list) ClearGeometry(p);
                    built = builtBefore; lost = lostBefore + list.Count;
                }
            }
            int draws = 0; foreach (var p in pieces) draws += p.targets.Count;
            Debug.Log("[OwnPaint] " + OwnPaint.Stats());
            Debug.Log("[LiveryMaster] built " + built + ", kept " + kept + ", unresolved " + lost + " of " + pieces.Count + "; draws " + draws + "; " + timer.ElapsedMilliseconds + " ms");
        }

        // Pieces with the same finish and draw order share one material holding up to four pictures, so a mesh gets one draw for all of them.
        static void BatchSolids(List<Piece> list)
        {
            var groups = new Dictionary<string, List<Piece>>();
            foreach (var p in list)
            {
                if (!p.solid) continue;
                string key = p.fullSkin + "|" + p.spec + "|" + p.gloss + "|" + p.metal + "|" + p.tint + "|" + p.Detail;
                List<Piece> members; if (!groups.TryGetValue(key, out members)) groups[key] = members = new List<Piece>();
                members.Add(p);
            }
            foreach (var group in groups.Values)
            {
                // Pieces of different views cover different triangles and can share a draw; two pieces of one view may overlap, so they go to separate draws in their saved order.
                group.Sort((a, b) => a.order.CompareTo(b.order));
                var chunks = new List<List<Piece>>();
                foreach (var p in group)
                {
                    List<Piece> home = null;
                    foreach (var c in chunks) if (c.Count < 4 && !c.Exists(m => m.layer == p.layer)) { home = c; break; }
                    if (home == null) chunks.Add(home = new List<Piece>());
                    home.Add(p);
                }
                foreach (var chunk in chunks)
                {
                    // the lowest order of its pieces: details sit above base paint, and base pieces of different views never overlap
                    var leader = chunk[0]; int chunkOrder = chunk[0].order;
                    var textures = new Texture[4]; for (int i = 0; i < 4; i++) textures[i] = i < chunk.Count ? chunk[i].texture : leader.texture;
                    leader.material = OwnPaint.NewBatchMaterial(textures, leader.fullSkin, leader.spec, leader.gloss, leader.metal, PaintKit.ParseTint(leader.tint), chunkOrder); leader.batchMaterial = true;
                    var byTransform = new Dictionary<Transform, List<Mesh>>(); var slots = new Dictionary<Transform, List<int>>();
                    for (int slot = 0; slot < chunk.Count; slot++)
                        foreach (var b in chunk[slot].baked)
                        {
                            if (!byTransform.ContainsKey(b.tf)) { byTransform[b.tf] = new List<Mesh>(); slots[b.tf] = new List<int>(); }
                            byTransform[b.tf].Add(b.mesh); slots[b.tf].Add(slot);
                        }
                    foreach (var pair in byTransform)
                    {
                        var combined = OwnPaint.Combine(pair.Value, slots[pair.Key]);
                        leader.meshes.Add(combined); leader.targets.Add(new PaintTarget(pair.Key, combined, new TargetBounds(combined.bounds)));
                    }
                    Vector3 centre = Vector3.zero; foreach (var m in chunk) centre += m.cullCentre; centre /= chunk.Count; float radius = 0;
                    foreach (var m in chunk) radius = Mathf.Max(radius, (m.cullCentre - centre).magnitude + m.cullRadius);
                    leader.cullCentre = centre; leader.cullRadius = radius;
                    foreach (var m in chunk) { foreach (var b in m.baked) if (b.mesh != null) Destroy(b.mesh); m.baked.Clear(); if (m != leader) m.leader = leader; }
                }
            }
        }

        // Bakes a piece into meshes with projected UVs, to be drawn with our shader.
        bool BuildOwn(Piece p, Part parent, List<MeshRenderer> renderers)
        {
            if (ReferenceEquals(p.texture, null)) { p.picture = Acquire(p.data); if (p.picture == null) return false; p.texture = p.picture.texture; }
            bool solid = p.opacity >= .999f && !(p.picture != null && p.picture.soft);
            p.solid = solid && OwnPaint.CanBatch;
            if (!p.solid && p.material == null) p.material = OwnPaint.NewMaterial(p.texture, p.opacity, p.cutoff, p.fullSkin, p.spec, p.gloss, p.metal, PaintKit.ParseTint(p.tint), p.order, solid);
            if (!solid && p.body == null && p.opacity >= .999f && OwnPaint.CanSplitSoft)
            {
                p.body = OwnPaint.NewBodyMaterial(p.texture, p.fullSkin, p.spec, p.gloss, p.metal, PaintKit.ParseTint(p.tint), p.order);
                OwnPaint.SetBehindBody(p.material);
            }
            p.parentPart = parent;
            p.root = new GameObject("LiveryPiece"); p.root.transform.SetParent(parent.transform, false);
            p.root.transform.localPosition = p.pos; p.root.transform.localRotation = p.rot;
            float aspect = Mathf.Max(.01f, (float)p.texture.width / p.texture.height);
            float width = p.scale * aspect, height = p.scale, depth = Mathf.Max(.0001f, p.depth);
            var frame = p.root.transform;
            p.cullCentre = parent.transform.InverseTransformPoint(frame.position); p.cullRadius = .5f * new Vector2(width, height).magnitude + Mathf.Abs(p.depth);
            // View pieces (old and new liveries) are trimmed to faces of their view, so they take Bake's full depth and keep meshes just past the nominal depth.
            bool viewPiece = Array.IndexOf(LiveryPainter.ViewNames, p.layer) >= 0;
            float reach = viewPiece ? depth * OwnPaint.DepthScale : depth;
            var box = new Bounds(frame.position, Vector3.zero);
            for (int i = 0; i < 8; i++) box.Encapsulate(frame.TransformPoint(new Vector3(((i & 1) - .5f) * width, (((i >> 1) & 1) - .5f) * height, (((i >> 2) & 1) - .5f) * reach)));
            box.Expand(.02f);
            foreach (var r in renderers)
            {
                if (!box.Intersects(r.bounds)) continue;
                var filter = r.GetComponent<MeshFilter>(); var mesh = filter == null ? null : PaintKit.SourceMesh(p.parentPart, r.transform, filter.sharedMesh); if (mesh == null) continue;
                var trimmed = PaintKit.TrimMesh(r.transform, mesh, frame, p.layer, p.fullSkin, p.order, p.hide, p.parentPid);
                var baked = OwnPaint.Bake(trimmed != null ? trimmed : mesh, r.transform, frame, width, height, depth, SteepLimit);
                if (trimmed != null) Destroy(trimmed);
                if (baked == null) continue;
                if (p.solid) { p.baked.Add(new Baked { tf = r.transform, mesh = baked }); continue; }
                p.meshes.Add(baked);
                p.targets.Add(new PaintTarget(r.transform, baked, new TargetBounds(baked.bounds)));
            }
            return true;
        }

        // Smallest |cos| between a face and the projection direction that still gets paint (0.25 = within about 75 degrees).
        const float SteepLimit = .25f;


        void Render(Camera camera) { if (part != null) Draw(pieces, camera); }


        // A camera's name is read once: each read allocates a string.
        const int EffectsCamera = 1, RadarNamed = 2;
        static readonly Dictionary<int, int> cameraKinds = new Dictionary<int, int>();
        static int CameraKind(Camera camera)
        {
            int id = camera.GetInstanceID(), kind;
            if (cameraKinds.TryGetValue(id, out kind)) return kind;
            if (cameraKinds.Count >= 256) cameraKinds.Clear();
            string name = camera.name;
            kind = name.StartsWith("AtmoFxCamera", System.StringComparison.Ordinal) ? EffectsCamera : name == "RadarCamera" ? RadarNamed : 0;
            cameraKinds[id] = kind; return kind;
        }

        static void Draw(List<Piece> list, Camera camera)
        {
            if ((camera.cullingMask & 1) == 0) return; // paint is drawn on layer 0
            int kind = CameraKind(camera);
            if (kind == EffectsCamera) return; // the effects camera redraws the whole vessel; paint is not needed there
            if (kind == RadarNamed && BdArmoryRadar.IsSampling(camera)) return;
            bool cull = calculatePlanes != null && testPlanes != null && !camera.stereoEnabled;
            if (cull) calculatePlanes(camera.cullingMatrix, renderPlanes);
            float size = PaintCull.Scale(camera); Vector3 eye = camera.transform.position; Vessel active = size > 0f ? FlightGlobals.ActiveVessel : null;

            Profiler.BeginSample("LiveryStudio.Paint");
            try
            {
                foreach (var p in list)
                {
                    if (p.material == null || p.parentPart == null) continue;
                    if (size > 0f && p.cullRadius > 0f && (active == null || p.parentPart.vessel != active) && PaintCull.Culls(p.Detail) && PaintCull.TooSmall(size, eye, p.parentPart.transform.TransformPoint(p.cullCentre), p.cullRadius, p.Detail, p.parentPart, active)) continue;
                    for (int i = p.targets.Count - 1; i >= 0; i--)
                    {
                        var target = p.targets[i];
                        var transform = target.transform;
                        if (transform == null) { p.targets.RemoveAt(i); continue; }
                        if (cull && !target.bounds.IsVisible(transform, renderPlanes)) continue;
                        Graphics.DrawMesh(target.mesh, transform.localToWorldMatrix, p.material, 0, camera, 0, p.parentPart.mpb, false, true);
                        if (p.body != null) Graphics.DrawMesh(target.mesh, transform.localToWorldMatrix, p.body, 0, camera, 0, p.parentPart.mpb, false, true);
                    }
                }
            }
            finally { Profiler.EndSample(); }
        }
    }
}
