using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using KSP.UI.Screens;

namespace LiveryStudio
{
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public sealed partial class LiveryPainter : MonoBehaviour
    {
        public static LiveryPainter Instance { get; private set; }
        public static readonly string[] ViewNames = { "Top", "Bottom", "Right", "Left" };
        // Under PluginData, or the game loads every saved picture at start.
        public static string DirectoryPath
        {
            get
            {
                string mod = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio"), library = Path.Combine(mod, "PluginData/Liveries");
                if (!libraryMoved) { libraryMoved = true; MoveLibrary(Path.Combine(mod, "Liveries"), library); }
                return library;
            }
        }
        static bool libraryMoved;
        static void MoveLibrary(string old, string library)
        {
            try
            {
                if (!System.IO.Directory.Exists(old)) return;
                System.IO.Directory.CreateDirectory(library);
                foreach (var item in System.IO.Directory.GetFileSystemEntries(old))
                {
                    string target = Path.Combine(library, Path.GetFileName(item));
                    if (!File.Exists(target) && !System.IO.Directory.Exists(target)) System.IO.Directory.Move(item, target);
                }
                if (System.IO.Directory.GetFileSystemEntries(old).Length == 0) System.IO.Directory.Delete(old);
            }
            catch (Exception e) { Debug.LogWarning("[LiveryPainter] could not move the old livery library: " + e.Message); }
        }
        sealed class Layer : LiveryPaintLayer { }
        sealed class FitBatch { public List<Layer> layers; public List<Part> targets = new List<Part>(); public int order; public bool detail; }
        readonly Layer[] layers = new Layer[4];
        public readonly List<LiveryObjectRecord> ObjectRecords = new List<LiveryObjectRecord>();
        public readonly List<LiveryPaintSheetRecord> PaintSheets = new List<LiveryPaintSheetRecord>();
        readonly List<Layer>[] stacks = { new List<Layer>(), new List<Layer>(), new List<Layer>(), new List<Layer>() };
        readonly Texture2D[] backgrounds = new Texture2D[4], previews = new Texture2D[4];
        readonly bool[] dirty = { true, true, true, true };
        Texture2D paintUnderlay, paintOverlay;
        string presetName, presetTitle;
        Vector2 layerScroll;
        readonly List<ConfigNode> colors = new List<ConfigNode>();
        readonly HashSet<string> targetParts = new HashSet<string>();
        readonly List<ConfigNode> exclusions = new List<ConfigNode>();
        // Part names this livery leaves unpainted (set with the 3D painter's Protect tool, saved in the preset).
        public readonly HashSet<string> ProtectedParts = new HashSet<string>();
        // Covered triangles to leave out, per part and view; filled by the studio when surfaces are separated.
        public Dictionary<string, string> StackedHide = new Dictionary<string, string>();
        internal static string StackedKey(Part part, int view) { return part.craftID + "/" + part.persistentId + "/" + view; }
        string SkipRules(Part part, int view)
        {
            string rules = string.Join(";", new List<string>(ProtectedParts).ToArray());
            return StackedHide.TryGetValue(StackedKey(part, view), out string covered) ? rules.Length == 0 ? covered : rules + ";" + covered : rules;
        }
        ApplicationLauncherButton button;
        Texture2D icon;
        Rect window = new Rect(30, 45, 470, 650);
        Vector2 scroll;
        int view, tab; bool showPresets; GUIStyle bigButton, smallText;
        string title = "My livery", status = "Load a craft, then scan a view.", undoPath;
        bool visible, applyPending, reloadPending;
        float refreshAt; int notedPartCount = -1; bool pointerLock;
        ApplyApproval pendingApplyApproval;
        sealed class ApplyApproval
        {
            public ShipConstruct Craft;
            public bool MisorientedPaint;
            public string MissingPreset, PresetToReuse;
            public byte[] Thumbnail;
        }
        string[] presets = new string[0];
        void Awake()
        {
            Instance = this; GameEvents.onEditorLoad.Add(OnCraftLoaded); GameEvents.onEditorShipModified.Add(OnShipModified);
            icon = PaintKit.NewCanvas(32, 32); var pixels = new Color32[1024];
            for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) pixels[y * 32 + x] = new Color32((byte)(x < 12 ? 65 : 220), (byte)(y < 12 ? 100 : 190), (byte)(x + y < 35 ? 230 : 60), 255);
            icon.SetPixels32(pixels); icon.Apply(); RefreshList();
        }
        void Update()
        {
            if (colourMemory.Count == 0 && !ownReload && Time.frameCount % 60 == 0)
            {
                // the craft the hangar opened with; a craft without colour sections is read once per part count
                var ship = EditorLogic.fetch == null ? null : EditorLogic.fetch.ship; int partCount = ship == null ? 0 : ship.parts.Count;
                if (partCount != notedPartCount) { notedPartCount = partCount; NoteColours(); }
            }
            if (button == null && ApplicationLauncher.Ready) button = ApplicationLauncher.Instance.AddModApplication(() => { visible = false; Paint3D.Open(); }, () => visible = false, null, null, null, null, ApplicationLauncher.AppScenes.SPH | ApplicationLauncher.AppScenes.VAB, icon);
            if (applyPending && !BusyJob.Active)
            {
                var approval = pendingApplyApproval;
                applyPending = false; pendingApplyApproval = null;
                BusyJob.Run("Applying the livery", ApplySteps(approval), message => Notify("Apply failed: " + message), () => Notify("Apply cancelled. The craft is unchanged."));
            }
            if (reloadPending && Time.realtimeSinceStartup > refreshAt && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
            {
                reloadPending = false; ownReload = false; ResetColourMemory(); for (int i = 0; i < 4; i++) if (backgrounds[i] != null) { Destroy(backgrounds[i]); backgrounds[i] = null; }
                status += " Save the craft to keep it.";
            }
            bool over = visible && window.Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
            if (over) { InputLockManager.SetControlLock(ControlTypes.EDITOR_LOCK, "LiveryPainter"); pointerLock = true; }
            else if (pointerLock) { InputLockManager.RemoveControlLock("LiveryPainter"); pointerLock = false; }
        }
        void OnDestroy()
        {
            InputLockManager.RemoveControlLock("LiveryPainter"); GameEvents.onEditorLoad.Remove(OnCraftLoaded); GameEvents.onEditorShipModified.Remove(OnShipModified);
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            EndPainting(); ClearLayers(); if (paintUnderlay != null) Destroy(paintUnderlay); if (paintOverlay != null) Destroy(paintOverlay);
            if (icon != null) Destroy(icon); if (Instance == this) Instance = null;
        }
        void RefreshList() { System.IO.Directory.CreateDirectory(DirectoryPath); presets = System.IO.Directory.GetFiles(DirectoryPath, "*.cfg"); Array.Sort(presets); }
        public IList<Part> Parts { get { if (EditorLogic.fetch == null || EditorLogic.fetch.ship == null || EditorLogic.fetch.ship.parts.Count == 0) throw new InvalidOperationException("Load a craft first"); return EditorLogic.fetch.ship.parts; } }
        void OnGUI()
        {
            DrawNotice(); DrawPaintingBar();
            if (!visible || (Paint3D.Instance != null && Paint3D.Instance.Visible)) return; GUI.skin = HighLogic.Skin;
            if (bigButton == null) { bigButton = new GUIStyle(GUI.skin.button) { fontSize = 17, fontStyle = FontStyle.Bold, fixedHeight = 52 }; smallText = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 12 }; }
            window.height = Mathf.Min(700, Screen.height - 55);
            window = GUILayout.Window(731992, window, Draw, "Livery Studio: advanced (flat layers)", GUILayout.Width(470));
        }
        void Draw(int id)
        {
            tab = GUILayout.Toolbar(tab, new[] { "Paint", "Flat layers", "Setup" });
            GUILayout.Space(4);
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(tab == 1 ? 470 : 360));
            if (tab == 0) DrawPaintTab(); else if (tab == 1) DrawLayersTab(); else DrawSetupTab();
            GUILayout.EndScrollView();
            GUILayout.Label(status, smallText, GUILayout.Height(44));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Apply to this craft", "Puts your paint on this craft"), GUILayout.Height(34))) RequestApply();
            GUI.enabled = !string.IsNullOrEmpty(undoPath) && File.Exists(undoPath);
            if (GUILayout.Button("Undo apply", GUILayout.Height(34), GUILayout.Width(110))) Guard(UndoApply);
            GUI.enabled = true; GUILayout.EndHorizontal();
            if (GUILayout.Button("Close")) { visible = false; EndPainting(); }
            GUI.DragWindow(new Rect(0, 0, 470, 22));
        }

        // Base-colour sets are internal; only finished liveries are offered.
        static bool HiddenPreset(string name) { return name.IndexOf("base colours", StringComparison.OrdinalIgnoreCase) >= 0; }

        void DrawPaintTab()
        {
            GUILayout.Label("Livery name"); title = GUILayout.TextField(title, 64);
            GUILayout.Space(8);
            if (GUILayout.Button("Back to Livery Studio", bigButton)) { visible = false; Guard(Paint3D.Open); }
            GUILayout.Label("Paint straight onto the aircraft: brush, fills, PNG stamps, metallic and gloss materials, and part recolours.", smallText);
            GUILayout.Space(10);
            var shown = new List<string>(); foreach (var file in presets) if (!HiddenPreset(Path.GetFileNameWithoutExtension(file))) shown.Add(file);
            bool open = GUILayout.Toggle(showPresets, (showPresets ? "v " : "> ") + "Start from a ready-made livery (" + shown.Count + ")", "Button");
            if (open && !showPresets) RefreshList(); showPresets = open;
            if (showPresets)
            {
                foreach (var file in shown) if (GUILayout.Button(Path.GetFileNameWithoutExtension(file))) { string path = file; Guard(() => LoadPreset(path)); showPresets = false; }
                if (shown.Count == 0) GUILayout.Label("No saved liveries yet.", smallText);
            }
            GUILayout.Space(10);
            int flat = 0, paint3d = 0; for (int i = 0; i < 4; i++) foreach (var item in stacks[i]) if (item.name.StartsWith("3D paint")) paint3d++; else flat++;
            GUILayout.Label("In progress: " + paint3d + " 3D paint layer(s), " + flat + " flat layer(s).", smallText);
            GUILayout.Label("When you are happy, press Apply to this craft below.", smallText);
            GUILayout.Space(8);
            int decals = 0, masters = 0, pieces = 0; try { LiveryMerge.Count(Parts, out decals, out masters, out pieces); } catch { }
            GUILayout.Label(masters > 0 ? "On this craft: " + pieces + " paint pieces." : decals > 0 ? "On this craft: " + decals + " separate decal parts." : "No painted decals on this craft yet.", smallText);
            GUILayout.BeginHorizontal();
            GUI.enabled = true; GUILayout.EndHorizontal();
        }

        void DrawLayersTab()
        {
            GUILayout.Label("Flat-art workflow: scan a view, then add and place art on a layer.", smallText);
            int selected = GUILayout.SelectionGrid(view, ViewNames, 4); if (selected != view) { EndPainting(); view = selected; }
            GUILayout.Label("Layers (top row paints on top)");
            layerScroll = GUILayout.BeginScrollView(layerScroll, GUILayout.Height(105));
            for (int i = stacks[view].Count - 1; i >= 0; i--)
            {
                var item = stacks[view][i]; GUILayout.BeginHorizontal();
                bool shown = GUILayout.Toggle(item.visible, "", GUILayout.Width(22)); if (shown != item.visible) { EndPainting(); item.visible = shown; Invalidate(view); }
                if (GUILayout.Toggle(item == layers[view], item.name, "Button")) { if (item != layers[view]) { EndPainting(); layers[view] = item; } }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Layer")) Guard(() => AddLayer(view));
            GUI.enabled = layers[view] != null;
            if (GUILayout.Button("Duplicate")) Guard(() => DuplicateLayer(view));
            if (GUILayout.Button(new GUIContent("Up", "Move selected layer above its neighbour"))) MoveLayer(view, 1);
            if (GUILayout.Button("Down")) MoveLayer(view, -1);
            if (GUILayout.Button("Delete")) RemoveLayer(view);
            GUI.enabled = true; GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Scan / refresh")) Guard(() => Scan(view));
            if (GUILayout.Button(new GUIContent("Paint layer", "Paint this layer over the aircraft and other layers; commits its placement into pixels"))) Guard(() => Paint(view));
            GUILayout.EndHorizontal();
            
            Layer layer = layers[view];
            if (layer != null)
            {
                layer.name = GUILayout.TextField(layer.name, 48);
                layer.surface = GUILayout.SelectionGrid(layer.surface, new[] { "All skins", "Airframe", "Wings" }, 3);
                layer.detail = GUILayout.Toggle(layer.detail, new GUIContent("High detail (1024 px)", "Fits a tightly cropped, skin-depth decal."));
                if (!string.IsNullOrEmpty(layer.hostPart)) GUILayout.Label("Bound to one exterior panel");
                if (backgrounds[view] != null)
                {
                    Rect preview = GUILayoutUtility.GetRect(420, 150);
                    float aspect = backgrounds[view].width / (float)backgrounds[view].height, ph = Mathf.Min(preview.height, preview.width / aspect), pw = ph * aspect;
                    Rect fit = new Rect(preview.center.x - pw / 2, preview.center.y - ph / 2, pw, ph);
                    GUI.DrawTexture(fit, backgrounds[view], ScaleMode.StretchToFill);
                    if (previews[view] == null || (dirty[view] && DrawWindow.Instance == null))
                    {
                        if (previews[view] != null) Destroy(previews[view]); previews[view] = CompositeView(view, 1024); dirty[view] = false;
                    }
                    if (previews[view] != null) GUI.DrawTexture(fit, previews[view], ScaleMode.StretchToFill, true);
                }
                GUI.enabled = DrawWindow.Instance == null; GUI.changed = false;
                Slider("Opacity", ref layer.opacity, 0, 1); Slider("Scale", ref layer.scale, .005f, 2);
                float x = layer.offset.x, y = layer.offset.y; Slider("Span offset", ref x, -.5f, .5f); Slider("Chord / height offset", ref y, -.5f, .5f); layer.offset = new Vector2(x, y);
                Slider("Rotation", ref layer.rotation, -180, 180); layer.mirror = GUILayout.Toggle(layer.mirror, "Mirror exactly about the view centre");
                if (GUI.changed) Invalidate(view);
                if (GUILayout.Button("Reset placement")) { layer.scale = 1; layer.rotation = 0; layer.offset = Vector2.zero; layer.mirror = false; Invalidate(view); }
                GUI.enabled = true;
            }
        }

        void DrawSetupTab()
        {
            GUILayout.Label("Base colours");
            GUILayout.Label("Remember the colours of this craft's recolourable parts so a livery can restore them.", smallText);
            if (targetParts.Count > 0) GUILayout.Label("This livery paints " + targetParts.Count + " airframe part types.", smallText);
            if (GUILayout.Button("Capture current part colours")) Guard(CaptureColors);
            GUILayout.Label(colors.Count + " recolourable part sections stored", smallText);
            GUILayout.Space(8);
            GUILayout.Label("Liveries");
            if (GUILayout.Button("Edit this craft's saved livery")) Guard(LoadCraftPreset);
            if (GUILayout.Button("Save livery to a file")) Guard(SavePreset);
            if (GUILayout.Button("Start a new empty livery")) { EndPainting(); ClearLayers(); colors.Clear(); targetParts.Clear(); exclusions.Clear(); ProtectedParts.Clear(); title = "My livery"; status = "New livery. Open the 3D painter or scan a view."; }
        }
        void Guard(Action action) { try { action(); } catch (Exception e) { status = e.Message; Debug.LogError("[LiveryPainter] " + e); } }
        static void Slider(string label, ref float value, float min, float max) { GUILayout.Label(label + " " + value.ToString("0.00")); value = GUILayout.HorizontalSlider(value, min, max); }
        void EndPainting() { if (DrawWindow.Instance != null) DrawWindow.Instance.Dismiss(); }
        void Invalidate(int index) { dirty[index] = true; }
        void ClearLayers()
        {
            ReleaseAutosave(); ForgetTurned(); PaintSheets.Clear(); SymmetrySettings = null; CamoSettings = null; StackedHide.Clear();
            ObjectRecords.Clear();
            for (int i = 0; i < 4; i++)
            {
                foreach (var layer in stacks[i]) if (layer.canvas != null) Destroy(layer.canvas);
                stacks[i].Clear(); layers[i] = null;
                if (backgrounds[i] != null) Destroy(backgrounds[i]); backgrounds[i] = null;
                if (previews[i] != null) Destroy(previews[i]); previews[i] = null; dirty[i] = true;
            }
        }
        public void AddLayer(int index)
        {
            EndPainting(); if (backgrounds[index] == null) { bool empty = stacks[index].Count == 0; Scan(index); if (empty) { layers[index].name = "Layer 1"; return; } }
            var layer = new Layer { name = "Layer " + (stacks[index].Count + 1), canvas = PaintKit.NewCanvas(backgrounds[index].width, backgrounds[index].height) };
            layer.canvas.SetPixels32(new Color32[layer.canvas.width * layer.canvas.height]); layer.canvas.Apply();
            stacks[index].Add(layer); layers[index] = layer; Invalidate(index);
        }
        public void DuplicateLayer(int index)
        {
            EndPainting(); var source = layers[index]; if (source == null) return;
            var layer = new Layer { name = source.name + " copy", canvas = Instantiate(source.canvas), scale = source.scale, offset = source.offset, rotation = source.rotation, mirror = source.mirror, opacity = source.opacity, visible = source.visible, surface = source.surface, partNames = source.partNames, hostPart = source.hostPart, hostId = source.hostId, hostPosition = source.hostPosition, detail = source.detail };
            stacks[index].Insert(stacks[index].IndexOf(source) + 1, layer); layers[index] = layer; Invalidate(index);
        }
        public void MoveLayer(int index, int direction)
        {
            EndPainting(); int at = stacks[index].IndexOf(layers[index]), next = at + direction;
            if (at < 0 || next < 0 || next >= stacks[index].Count) return;
            var layer = stacks[index][at]; stacks[index].RemoveAt(at); stacks[index].Insert(next, layer); Invalidate(index);
        }
        public void RemoveLayer(int index)
        {
            EndPainting(); var layer = layers[index]; if (layer == null) return;
            stacks[index].Remove(layer); if (layer.canvas != null) Destroy(layer.canvas);
            layers[index] = stacks[index].Count == 0 ? null : stacks[index][stacks[index].Count - 1]; Invalidate(index);
        }
        public Texture2D CompositeView(int index, int maximum)
        {
            int width = backgrounds[index] == null ? 2 : backgrounds[index].width, height = backgrounds[index] == null ? 2 : backgrounds[index].height;
            foreach (var layer in stacks[index]) if (layer.canvas != null) { width = Mathf.Max(width, layer.canvas.width); height = Mathf.Max(height, layer.canvas.height); }
            if (maximum > 0 && Mathf.Max(width, height) > maximum) { float factor = maximum / (float)Mathf.Max(width, height); width = Mathf.RoundToInt(width * factor); height = Mathf.RoundToInt(height * factor); }
            return LiveryComposite.Render(stacks[index], width, height);
        }
        // Layers the 3D painter wrote for this view (names start with "3D paint"), so a reopened window can continue them.
        public List<LiveryPaintLayer> PaintLayersOf(int view)
        {
            var result = new List<LiveryPaintLayer>(); foreach (var item in stacks[view]) if (item.name.StartsWith("3D paint")) result.Add(item); return result;
        }
        public string CraftReport()
        {
            int decals, masters, pieces; var parts = Parts; LiveryMerge.Count(parts, out decals, out masters, out pieces);
            return "parts " + parts.Count + " | separate decals " + decals + " | master parts " + masters + " holding " + pieces + " pieces";
        }
        public void ResetLayers() { EndPainting(); ClearLayers(); colors.Clear(); targetParts.Clear(); exclusions.Clear(); ProtectedParts.Clear(); }
        public void RequestApply() { QueueApply(null); }
        internal void RequestStudioApply(ShipConstruct craft, string missingPreset, bool misorientedPaint, string presetToReuse, byte[] thumbnail)
        {
            QueueApply(new ApplyApproval { Craft = craft, MissingPreset = missingPreset, MisorientedPaint = misorientedPaint, PresetToReuse = presetToReuse, Thumbnail = thumbnail });
        }
        void QueueApply(ApplyApproval approval) { EndPainting(); pendingApplyApproval = approval; applyPending = true; }
        public LiveryFrame FrameOf(int view) { return LiveryFrame.Make(view, Parts); }
        // Layers that are not 3D paint (generated or preset liveries), for importing into the 3D painter.
        public List<LiveryPaintLayer> FlatLayersOf(int view)
        {
            var result = new List<LiveryPaintLayer>(); foreach (var item in stacks[view]) if (!item.name.StartsWith("3D paint") && item.canvas != null) result.Add(item); return result;
        }
        // Replaces this view's 3D paint layers with one layer per paint material.
        public void ReplacePaintLayers(int view, IList<LiveryPaintLayer> items)
        {
            for (int i = stacks[view].Count - 1; i >= 0; i--) if (stacks[view][i].name.StartsWith("3D paint")) { if (stacks[view][i].canvas != null) Destroy(stacks[view][i].canvas); stacks[view].RemoveAt(i); }
            Layer selected = null;
            foreach (var src in items)
            {
                var layer = new Layer { name = src.name, canvas = src.canvas, matSpec = src.matSpec, matGloss = src.matGloss, matMetal = src.matMetal, matTint = src.matTint, surface = 0, hasFrame = src.hasFrame, frameCentre = src.frameCentre, frameSize = src.frameSize,
                    hostPart = src.hostPart, hostId = src.hostId, hostPosition = src.hostPosition, detail = src.detail, frontOnly = src.frontOnly, scale = src.scale, offset = src.offset };
                stacks[view].Add(layer); selected = layer;
            }
            if (selected != null) layers[view] = selected; else if (layers[view] != null && !stacks[view].Contains(layers[view])) layers[view] = stacks[view].Count > 0 ? stacks[view][stacks[view].Count - 1] : null;
            Invalidate(view);
        }
        public void Scan(int index)
        {
            EndPainting(); var frame = LiveryFrame.Make(index, Parts);
            if (backgrounds[index] != null) Destroy(backgrounds[index]); backgrounds[index] = frame.Render(Parts, 1024);
            if (layers[index] == null && stacks[index].Count == 0)
            {
                var layer = new Layer { canvas = PaintKit.NewCanvas(backgrounds[index].width, backgrounds[index].height) };
                layer.canvas.SetPixels32(new Color32[layer.canvas.width * layer.canvas.height]); layer.canvas.Apply(); stacks[index].Add(layer); layers[index] = layer;
            }
            status = ViewNames[index] + " scanned. Paint a layer over the aircraft."; Invalidate(index);
            Debug.Log("[LiveryPainter] scan " + ViewNames[index] + " centre=" + frame.centre.ToString("F4") + " width=" + frame.width + " height=" + frame.height);
        }
        public void Paint(int index)
        {
            EndPainting(); if (backgrounds[index] == null || layers[index] == null) Scan(index);
            if (layers[index] == null) AddLayer(index); Layer layer = layers[index]; layer.visible = true;
            bool cropped = layer.detail && !layer.mirror;
            if (!cropped && (layer.scale != 1 || layer.rotation != 0 || layer.offset != Vector2.zero || layer.mirror))
            {
                float opacity = layer.opacity; layer.opacity = 1; var placed = LiveryComposite.Render(new[] { layer }, layer.canvas.width, layer.canvas.height); layer.opacity = opacity;
                Destroy(layer.canvas); layer.canvas = placed; layer.scale = 1; layer.rotation = 0; layer.offset = Vector2.zero; layer.mirror = false;
            }
            if (paintUnderlay != null) Destroy(paintUnderlay);
            if (paintOverlay != null) Destroy(paintOverlay);
            var below = new List<LiveryPaintLayer> { new LiveryPaintLayer { canvas = backgrounds[index] } }; var above = new List<LiveryPaintLayer>(); bool passed = false;
            foreach (var item in stacks[index]) { if (item == layer) { passed = true; continue; } if (passed) above.Add(item); else below.Add(item); }
            paintUnderlay = LiveryComposite.Render(below, layer.canvas.width, layer.canvas.height); paintOverlay = LiveryComposite.Render(above, layer.canvas.width, layer.canvas.height);
            if (cropped)
            {
                float angle = -layer.rotation * Mathf.Deg2Rad, co = Mathf.Cos(angle), si = Mathf.Sin(angle);
                Vector2 shift = -new Vector2(co * layer.offset.x - si * layer.offset.y, si * layer.offset.x + co * layer.offset.y) / layer.scale;
                Texture2D Local(Texture2D source) { return LiveryComposite.Render(new[] { new LiveryPaintLayer { canvas = source, scale = 1 / layer.scale, rotation = -layer.rotation, offset = shift } }, layer.canvas.width, layer.canvas.height); }
                var under = Local(paintUnderlay); var over = Local(paintOverlay); Destroy(paintUnderlay); Destroy(paintOverlay); paintUnderlay = under; paintOverlay = over;
            }
            DrawWindow.OpenCanvas(layer.canvas, paintUnderlay, texture => { layer.canvas = texture; Invalidate(index); }, paintOverlay, layer.opacity, layer.name);
        }
        // ---------- used by Livery Studio ----------
        sealed class TurnedPicture { public string Key; public Texture2D Canvas; public float Scale; public Vector2 Offset; }
        readonly Dictionary<LiveryPaintLayer, TurnedPicture> turned = new Dictionary<LiveryPaintLayer, TurnedPicture>();
        readonly Dictionary<Texture2D, float[]> contents = new Dictionary<Texture2D, float[]>();

        // Painted bounds of a picture as canvas fractions, remembered per picture.
        public bool ContentOf(Texture2D canvas, out float a0, out float b0, out float a1, out float b1)
        {
            float[] found;
            if (!contents.TryGetValue(canvas, out found))
            {
                float x0, y0, x1, y1; bool any = Placement.Content(canvas.GetPixels32(), canvas.width, canvas.height, out x0, out y0, out x1, out y1);
                contents[canvas] = found = any ? new[] { x0, y0, x1, y1 } : new float[0];
            }
            a0 = b0 = a1 = b1 = 0; if (found.Length == 0) return false; a0 = found[0]; b0 = found[1]; a1 = found[2]; b1 = found[3]; return true;
        }

        // The layer as it should be drawn: itself when untouched, otherwise a copy with the placement applied.
        // Largest side of a redrawn picture; lowered while a warp point is being dragged.
        public int PreviewSide = 2048;

        static float[] ReadWarp(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var parts = text.Split(','); if (!LayerWarp.ValidLength(parts.Length)) return null;
            var warp = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out warp[i]) || float.IsNaN(warp[i]) || Mathf.Abs(warp[i]) > 20) return null;
            return warp;
        }

        public LiveryPaintLayer Effective(LiveryPaintLayer layer, int view)
        {
            if (!layer.Placed || layer.canvas == null) return layer;
            var frame = LiveryFrame.Make(view, Parts);
            var copy = new Layer { name = layer.name, surface = layer.surface, partNames = layer.partNames, hostPart = layer.hostPart, hostId = layer.hostId, hostPosition = layer.hostPosition, detail = layer.detail, frontOnly = layer.frontOnly, canvas = layer.canvas, rotation = layer.rotation, opacity = layer.opacity, mirror = layer.mirror, visible = layer.visible, matSpec = layer.matSpec, matGloss = layer.matGloss, matMetal = layer.matMetal, matTint = layer.matTint, hasFrame = layer.hasFrame, frameCentre = layer.frameCentre, frameSize = layer.frameSize };
            if (!layer.keepParts) { copy.partNames = ""; copy.hostPart = ""; copy.surface = 0; } // a moved layer paints wherever it lands
            var pivot = new P2(Vector3.Dot(layer.placePivot - frame.centre, frame.right), Vector3.Dot(layer.placePivot - frame.centre, frame.up));
            var move = new P2(Vector3.Dot(layer.placeMove, frame.right), Vector3.Dot(layer.placeMove, frame.up));
            float x, y, s; Placement.Fields(layer.offset.x, layer.offset.y, layer.scale, frame.width, frame.height, pivot, move, layer.placeScale, out x, out y, out s);
            copy.offset = new Vector2(x, y); copy.scale = s;
            if (layer.placeWarp == null && Mathf.Abs(layer.placeTurn) <= 1e-3f) return copy;
            // turning redraws the picture: first flatten any stored mirror or rotation, then turn it in metres
            var after = new P2(pivot.x + move.x, pivot.y + move.y);
            string key = x.ToString("R") + "|" + y.ToString("R") + "|" + s.ToString("R") + "|" + layer.placeTurn.ToString("R") + "|" + after.x.ToString("R") + "|" + after.y.ToString("R") + "|" + frame.width.ToString("R") + "|" + layer.canvas.GetInstanceID() +
                "|" + (layer.placeWarp == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(layer.placeWarp)) + "|" + PreviewSide;
            TurnedPicture made;
            if (!turned.TryGetValue(layer, out made) || made.Key != key || made.Canvas == null)
            {
                Texture2D flat = layer.canvas; bool owned = false;
                if (layer.mirror || Mathf.Abs(layer.rotation) > 1e-3f)
                {
                    flat = LiveryComposite.Render(new[] { new LiveryPaintLayer { canvas = layer.canvas, rotation = layer.rotation, mirror = layer.mirror } }, layer.canvas.width, layer.canvas.height); owned = true;
                }
                int w = flat.width, h = flat.height; float ox = x, oy = y, os = s;
                var pixels = flat.GetPixels32();
                if (owned) Destroy(flat);
                if (layer.placeWarp != null)
                {
                    float bx, by, bs;
                    pixels = LayerWarp.Apply(pixels, w, h, layer.offset.x, layer.offset.y, layer.scale, layer.placeWarp, PreviewSide, out w, out h, out bx, out by, out bs);
                    Placement.Fields(bx, by, bs, frame.width, frame.height, pivot, move, layer.placeScale, out ox, out oy, out os);
                }
                if (Mathf.Abs(layer.placeTurn) > 1e-3f)
                {
                    int tw, th; float tx, ty, ts;
                    pixels = Placement.Turn(pixels, w, h, ox, oy, os, frame.width, frame.height, after, layer.placeTurn, PreviewSide, out tw, out th, out tx, out ty, out ts);
                    w = tw; h = th; ox = tx; oy = ty; os = ts;
                }
                if (made != null && made.Canvas != null) { contents.Remove(made.Canvas); Destroy(made.Canvas); }
                var canvas = PaintKit.NewCanvas(w, h); canvas.SetPixels32(pixels); canvas.Apply();
                turned[layer] = made = new TurnedPicture { Key = key, Canvas = canvas, Scale = os, Offset = new Vector2(ox, oy) };
            }
            copy.canvas = made.Canvas; copy.scale = made.Scale; copy.offset = made.Offset; copy.rotation = 0; copy.mirror = false;
            return copy;
        }
        void ForgetTurned()
        {
            foreach (var made in turned.Values) if (made.Canvas != null) Destroy(made.Canvas);
            turned.Clear(); contents.Clear();
        }
        // Removes the named imported layers of a view but keeps them intact for undo; returns them with their places.
        public List<KeyValuePair<int, LiveryPaintLayer>> TakeNamed(int view, string name)
        {
            var taken = new List<KeyValuePair<int, LiveryPaintLayer>>();
            for (int i = 0; i < stacks[view].Count; i++) { var item = stacks[view][i]; if (item.name == name && !item.name.StartsWith("3D paint")) taken.Add(new KeyValuePair<int, LiveryPaintLayer>(i, item)); }
            foreach (var pair in taken) stacks[view].Remove((Layer)pair.Value);
            if (layers[view] != null && !stacks[view].Contains(layers[view])) layers[view] = stacks[view].Count > 0 ? stacks[view][stacks[view].Count - 1] : null;
            Invalidate(view); return taken;
        }
        public void PutBack(int view, List<KeyValuePair<int, LiveryPaintLayer>> taken)
        {
            foreach (var pair in taken) stacks[view].Insert(Mathf.Min(pair.Key, stacks[view].Count), (Layer)pair.Value);
            if (layers[view] == null && stacks[view].Count > 0) layers[view] = stacks[view][stacks[view].Count - 1]; Invalidate(view);
        }
        public ConfigNode SymmetrySettings;
        public ConfigNode CamoSettings; // the camouflage card as last used on this livery
        public sealed class State { internal ConfigNode Symmetry; internal List<LiveryPaintLayer>[] Stacks; internal List<LiveryObjectRecord> Objects; internal List<LiveryPaintSheetRecord> Sheets; internal List<string> Protected; internal string Title; }
        string notice, studioCraft, studioLink; float noticeUntil; bool unsavedWork;
        public bool HasCraft { get { return EditorLogic.fetch != null && EditorLogic.fetch.ship != null && EditorLogic.fetch.ship.parts.Count > 0; } }
        public string Title { get { return title; } set { title = value; } }
        public string SafeTitle { get { return SafeName(title); } }
        public string Status { get { return status; } }
        public bool CanUndoApply { get { return !string.IsNullOrEmpty(undoPath) && File.Exists(undoPath); } }
        public bool HasUnsavedWork { get { return unsavedWork; } }
        // Apply can link this saved preset to another craft without changing the preset on disk.
        internal string UnchangedPresetForApply
        {
            get
            {
                return !unsavedWork && !string.IsNullOrEmpty(presetName) && title == presetTitle &&
                    PresetExists(presetName) && PendingColourChanges == 0 ? presetName : null;
            }
        }
        public void Notify(string message) { notice = message; status = message; noticeUntil = Time.realtimeSinceStartup + 7; }
        void DrawPaintingBar()
        {
            if (!ModuleLiveryMaster.Building || BusyJob.Active || ModuleLiveryMaster.BuildSeconds < .3f || (Paint3D.Instance != null && Paint3D.Instance.Visible)) return;
            BusyJob.Bar(new Rect(Screen.width / 2 - 220, 116, 440, 40), "Placing paint on the craft", ModuleLiveryMaster.BuildProgress);
        }
        GUIStyle noticeStyle;
        void DrawNotice()
        {
            if (string.IsNullOrEmpty(notice) || Time.realtimeSinceStartup > noticeUntil || (Paint3D.Instance != null && Paint3D.Instance.Visible)) return;
            if (noticeStyle == null) noticeStyle = new GUIStyle(HighLogic.Skin.box) { wordWrap = true, fontSize = 14, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(Screen.width / 2 - 300, 60, 600, 46), notice, noticeStyle);
        }
        public void StudioClosed(bool unsaved) { unsavedWork = unsaved; visible = false; if (button != null) button.SetFalse(false); }
        public void ShowClassic() { visible = true; RefreshList(); }
        public List<string> ReadyPresets(bool includeHidden = false)
        {
            RefreshList(); var result = new List<string>(); foreach (var file in presets) if (includeHidden || !HiddenPreset(Path.GetFileNameWithoutExtension(file))) result.Add(file); return result;
        }
        // The saved file this work came from, when saving under the current name would leave it behind as a second livery.
        public string OtherFileOnSave
        {
            get { return !string.IsNullOrEmpty(presetName) && !string.Equals(SafeName(presetName), SafeTitle, StringComparison.OrdinalIgnoreCase) && PresetExists(SafeName(presetName)) ? presetName : null; }
        }
        public bool PresetExists(string name) { return File.Exists(Path.Combine(DirectoryPath, name + ".cfg")); }
        public void NewLivery() { ResetLayers(); title = FreeName(LiveryNames.Fallback); presetName = null; presetCraft = null; presetBuilding = null; unsavedWork = false; status = "New livery."; }
        string LinkedPreset()
        {
            foreach (var part in Parts)
            {
                var master = part.GetComponent<ModuleLiveryMaster>(); if (master != null && !string.IsNullOrEmpty(master.PresetName)) return SafeName(master.PresetName);
            }
            return null;
        }
        // The craft's paint comes from a livery whose files aren't here, so the studio can't rebuild it.
        public string MissingLivery
        {
            get { string linked = LinkedPreset(); return linked != null && !PresetExists(linked) && !string.Equals(linked, presetName, StringComparison.OrdinalIgnoreCase) ? linked : null; }
        }
        const float ProjectionAngleTolerance = .25f;
        internal static bool ProjectionMismatch(string layer, Quaternion rotation, Quaternion[] expected)
        {
            int view = Array.IndexOf(ViewNames, layer);
            return view >= 0 && Quaternion.Angle(rotation, expected[view]) > ProjectionAngleTolerance;
        }

        internal bool HasMisorientedPaint()
        {
            if (!HasCraft) return false;
            var parts = Parts;
            Quaternion[] expected = null;
            var byPid = new Dictionary<uint, Part>();
            var byId = new Dictionary<string, Part>();
            foreach (var part in parts)
            {
                if (part == null || part.partInfo == null) continue;
                byPid[part.persistentId] = part;
                byId[part.partInfo.name + "_" + part.craftID] = part;
            }
            foreach (var part in parts)
            {
                if (part == null) continue;
                var master = part.GetComponent<ModuleLiveryMaster>();
                if (master == null) continue;
                if (expected == null)
                {
                    bool plane = LiveryFrame.PlaneLayout(parts);
                    expected = new Quaternion[ViewNames.Length];
                    for (int view = 0; view < expected.Length; view++) expected[view] = LiveryFrame.ProjectionRotation(view, plane);
                }
                if (master != null && master.HasMisorientedPaint(expected, byPid, byId)) return true;
            }
            return false;
        }
        // Opens the craft's own livery, unless the painter still holds unsaved work.
        public string ColourNotice { get; private set; }
        public IEnumerable<WorkStep> PrepareForStudio()
        {
            foreach (var step in OpenCraftLivery()) yield return step;
            int changed = SyncColours();
            ColourNotice = changed > 0 ? "Your part colour changes on " + changed + " sections are included. Apply and Save keep them." : null;
        }
        IEnumerable<WorkStep> OpenCraftLivery()
        {
            string linked = LinkedPreset(), craft = EditorLogic.fetch.ship.shipName;
            // Only a new craft, or a craft whose livery link changed, replaces what the studio already holds.
            bool firstOpen = studioCraft == null, otherCraft = !firstOpen && studioCraft != craft, relinked = !firstOpen && linked != studioLink; studioCraft = craft; studioLink = linked;
            if (!firstOpen && !otherCraft && !relinked) yield break;
            if (MissingLivery != null && !unsavedWork) { studioLink = null; NewLivery(); yield break; } // blank, and looked for again next time
            if (linked == null && otherCraft && !unsavedWork) { NewLivery(); yield break; } // don't carry one aircraft's paint to an unpainted one
            if (linked == null || !PresetExists(linked) || string.Equals(linked, presetName, StringComparison.OrdinalIgnoreCase)) yield break;
            if (unsavedWork) { status = "Showing unsaved work on \"" + title + "\". File > Edit this craft's livery switches."; yield break; }
            foreach (var step in LoadPresetSteps(Path.Combine(DirectoryPath, linked + ".cfg"))) yield return step;
        }
        // The preset file linked to the craft, for loading from the studio.
        public string CraftPresetPath()
        {
            string linked = LinkedPreset(); if (linked == null || !PresetExists(linked)) throw new InvalidOperationException("This craft has no linked livery. Use File > Open livery.");
            return Path.Combine(DirectoryPath, linked + ".cfg");
        }
        static LiveryPaintLayer CopyLayer(LiveryPaintLayer s)
        {
            var copy = new Layer { name = s.name, surface = s.surface, partNames = s.partNames, hostPart = s.hostPart, hostId = s.hostId, hostPosition = s.hostPosition, detail = s.detail, frontOnly = s.frontOnly, canvas = s.canvas, scale = s.scale, rotation = s.rotation, opacity = s.opacity, offset = s.offset, mirror = s.mirror, visible = s.visible, matSpec = s.matSpec, matGloss = s.matGloss, matMetal = s.matMetal, matTint = s.matTint, hasFrame = s.hasFrame, frameCentre = s.frameCentre, frameSize = s.frameSize, placeMove = s.placeMove, placePivot = s.placePivot, placeScale = s.placeScale, placeTurn = s.placeTurn, placeWarp = s.placeWarp, keepParts = s.keepParts };
            // 3D paint canvases are replaced on every commit, so a snapshot needs its own copy
            if (s.name.StartsWith("3D paint") && s.canvas != null) { copy.canvas = PaintKit.NewCanvas(s.canvas.width, s.canvas.height); copy.canvas.SetPixels32(s.canvas.GetPixels32()); copy.canvas.Apply(); }
            return copy;
        }
        public State TakeState()
        {
            var state = new State { Symmetry = SymmetrySettings == null ? null : SymmetrySettings.CreateCopy(), Stacks = new List<LiveryPaintLayer>[4], Objects = new List<LiveryObjectRecord>(ObjectRecords), Sheets = new List<LiveryPaintSheetRecord>(PaintSheets), Protected = new List<string>(ProtectedParts), Title = title };
            for (int v = 0; v < 4; v++) { state.Stacks[v] = new List<LiveryPaintLayer>(); foreach (var layer in stacks[v]) state.Stacks[v].Add(CopyLayer(layer)); }
            return state;
        }
        public void RestoreState(State state)
        {
            SymmetrySettings = state.Symmetry == null ? null : state.Symmetry.CreateCopy();
            for (int v = 0; v < 4; v++)
            {
                stacks[v].Clear(); foreach (var layer in state.Stacks[v]) stacks[v].Add((Layer)CopyLayer(layer));
                layers[v] = stacks[v].Count > 0 ? stacks[v][stacks[v].Count - 1] : null; Invalidate(v);
            }
            ObjectRecords.Clear(); ObjectRecords.AddRange(state.Objects); PaintSheets.Clear(); PaintSheets.AddRange(state.Sheets); ProtectedParts.Clear(); foreach (var name in state.Protected) ProtectedParts.Add(name); title = state.Title;
        }
        // Removes a view's imported layers but keeps them intact, so the studio's undo can put them back.
        public List<LiveryPaintLayer> TakeFlatLayers(int view)
        {
            var taken = FlatLayersOf(view); stacks[view].RemoveAll(item => !item.name.StartsWith("3D paint") && item.canvas != null);
            if (layers[view] != null && !stacks[view].Contains(layers[view])) layers[view] = stacks[view].Count > 0 ? stacks[view][stacks[view].Count - 1] : null;
            Invalidate(view); return taken;
        }
        public void RestoreFlatLayers(int view, List<LiveryPaintLayer> items)
        {
            for (int i = 0; i < items.Count; i++) stacks[view].Insert(i, (Layer)items[i]);
            if (layers[view] == null && stacks[view].Count > 0) layers[view] = stacks[view][stacks[view].Count - 1]; Invalidate(view);
        }

        public void LoadCraftPreset()
        {
            foreach (var part in Parts)
            {
                var master = part.GetComponent<ModuleLiveryMaster>();
                if (master != null && !string.IsNullOrEmpty(master.PresetName)) { LoadPreset(Path.Combine(DirectoryPath, SafeName(master.PresetName) + ".cfg")); Scan(view); return; }
            }
            throw new InvalidOperationException("This craft has no linked preset. Choose a saved preset below.");
        }
        public void CaptureColors()
        {
            colors.Clear(); var parts = Parts; Bounds bounds = CraftBounds(parts);
            foreach (var part in parts)
            {
                if (LiveryMerge.IsLiveryPart(part)) continue;

                for (int i = 0; i < part.Modules.Count; i++)
                {
                    var module = part.Modules[i]; if (module.moduleName != "KSPTextureSwitch") continue;
                    var node = new ConfigNode("BASECOLOR"); node.AddValue("part", part.partInfo.name); node.AddValue("role", Role(part.partInfo.name));
                    node.AddValue("position", ConfigNode.WriteVector(Normalize(part.transform.position, bounds)));
                    node.AddValue("module", i); node.AddValue("section", Section(module));
                    ConfigNode values = new ConfigNode("MODULE"); module.Save(values); node.AddNode(values); colors.Add(node);
                }
            }
            craftReloaded = false; ResetColourMemory(); status = "Captured " + colors.Count + " base-colour sections.";
        }
        static Bounds CraftBounds(IList<Part> parts)
        {
            var bounds = new Bounds(parts[0].transform.position, Vector3.one * .01f);
            foreach (var p in parts) if (!LiveryMerge.IsLiveryPart(p)) bounds.Encapsulate(p.transform.position);
            return bounds;
        }
        static Vector3 Normalize(Vector3 pos, Bounds bounds) { Vector3 size = bounds.size; return new Vector3((pos.x - bounds.min.x) / Mathf.Max(.01f, size.x), (pos.y - bounds.min.y) / Mathf.Max(.01f, size.y), (pos.z - bounds.min.z) / Mathf.Max(.01f, size.z)); }
        internal void AnchorObjectLayer(LiveryPaintLayer layer, Part host)
        {
            layer.hostPart = host.partInfo.name;
            layer.hostId = host.craftID;
            layer.hostPosition = Normalize(host.transform.position, CraftBounds(Parts));
        }
        static string Role(string name)
        {
            string n = name.ToLowerInvariant(); if (n.Contains("wing") || n.Contains("elevon")) return "wing";
            if (n.Contains("cockpit")) return "cockpit"; if (n.Contains("intake")) return "intake"; if (n.Contains("tank") || n.Contains("fuselage")) return "body"; return name;
        }
        static string Section(PartModule module)
        {
            var field = module.GetType().GetField("sectionName"); return field == null ? "" : (string)field.GetValue(module);
        }
        void ApplyColors(ConfigNode craft)
        {
            var parts = Parts; Bounds bounds = CraftBounds(parts); var nodes = craft.GetNodes("PART");
            for (int p = 0; p < parts.Count; p++)
            {
                Part part = parts[p]; var modules = nodes[p].GetNodes("MODULE");
                for (int i = 0; i < modules.Length; i++)
                {
                    var module = modules[i]; if (module.GetValue("name") != "KSPTextureSwitch") continue;
                    var choice = StoredColour(part, i, bounds); if (choice == null) continue;
                    module.SetValue("currentTextureSet", choice.GetValue("currentTextureSet"), true);
                    string data = choice.GetValue("persistentData"); if (data != null) module.SetValue("persistentData", data, true);
                }
            }
        }
        // The stored colour a part section would get, with a texture set that part offers; null when none fits.
        ConfigNode StoredColour(Part part, int i, Bounds bounds)
        {
            var current = new ConfigNode("MODULE"); part.Modules[i].Save(current);
            string role = Role(part.partInfo.name), section = Section(part.Modules[i]), index = i.ToString(CultureInfo.InvariantCulture); Vector3 position = Normalize(part.transform.position, bounds);
            ConfigNode choice = null; float best = float.MaxValue;
            foreach (var color in colors)
            {
                if (color.GetValue("role") != role) continue;
                var source = color.GetNode("MODULE"); if (source == null) continue;
                bool sameSection = color.GetValue("section") == section;
                float distance = (ConfigNode.ParseVector3(color.GetValue("position")) - position).sqrMagnitude;
                if (!sameSection) distance += 2;
                if (color.GetValue("part") != part.partInfo.name) distance += 10;
                else if (color.GetValue("module") != index) distance += 4;
                if (distance < best) { best = distance; choice = source; }
            }
            if (choice == null) return null;
            string set = choice.GetValue("currentTextureSet"); bool supported = set == current.GetValue("currentTextureSet");
            foreach (var config in part.partInfo.partConfig.GetNodes("MODULE"))
            {
                if (config.GetValue("name") != "KSPTextureSwitch" || config.GetValue("sectionName") != section) continue;
                foreach (var offered in config.GetValues("textureSet")) if (offered == set) supported = true;
            }
            if (!supported)
            {
                var textureSets = GameDatabase.Instance.GetConfigNodes("KSP_TEXTURE_SET");
                foreach (var config in part.partInfo.partConfig.GetNodes("MODULE"))
                {
                    if (config.GetValue("name") != "KSPTextureSwitch" || config.GetValue("sectionName") != section) continue;
                    foreach (var offered in config.GetValues("textureSet"))
                        foreach (var texture in textureSets)
                            if (texture.GetValue("name") == offered && string.Equals(texture.GetValue("recolorable"), "true", StringComparison.OrdinalIgnoreCase)) { set = offered; supported = true; }
                }
            }
            if (!supported) return null;
            var result = choice.CreateCopy(); result.SetValue("currentTextureSet", set, true);
            return result;
        }
        static string SafeName(string name)
        {
            return LiveryNames.Clean(name);
        }
        bool PaintExcluded(Part part, IList<Part> parts) { return exclusions.Count > 0 && PaintExcluded(part, CraftBounds(parts)); }
        bool PaintExcluded(Part part, Bounds bounds)
        {
            if (exclusions.Count == 0) return false;
            Vector3 position = Normalize(part.transform.position, bounds);
            foreach (var node in exclusions)
            {
                if (node.GetValue("part") != part.partInfo.name) continue;
                float radius; if (!float.TryParse(node.GetValue("radius"), NumberStyles.Float, CultureInfo.InvariantCulture, out radius)) radius = .02f;
                if ((position - ConfigNode.ParseVector3(node.GetValue("position"))).sqrMagnitude <= radius * radius) return true;
            }
            return false;
        }

        public void SavePreset() { foreach (var step in SavePresetSteps()) { } }

        // The hangar a livery was created in, kept through later edits. It only sorts the list.
        string presetBuilding;
        readonly Dictionary<string, KeyValuePair<DateTime, string>> buildings = new Dictionary<string, KeyValuePair<DateTime, string>>();
        public static string CurrentBuilding { get { return EditorDriver.editorFacility == EditorFacility.VAB ? "VAB" : "SPH"; } }
        static string BuildingOf(ConfigNode preset) { return preset != null && preset.GetValue("building") == "VAB" ? "VAB" : "SPH"; } // unlabelled files predate the VAB

        // The aircraft that last saved the loaded livery, and the name and aircraft pairs allowed to replace a file.
        string presetCraft;
        readonly HashSet<string> replaceAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static string CraftName { get { return EditorLogic.fetch != null && EditorLogic.fetch.ship != null ? EditorLogic.fetch.ship.shipName ?? "" : ""; } }
        public bool LiveryExists(string name) { return PresetExists(name) || System.IO.Directory.Exists(Path.Combine(DirectoryPath, name)); }
        public string FreeName(string name) { return LiveryNames.Free(name, LiveryExists); }
        public void AllowReplace() { replaceAllowed.Add(SafeTitle + "|" + CraftName); }
        // True when saving under the current name would overwrite a livery this aircraft's work doesn't own.
        public bool NameTaken
        {
            get
            {
                if (!LiveryExists(SafeTitle) || replaceAllowed.Contains(SafeTitle + "|" + CraftName)) return false;
                return !(OwnFile && presetCraft == CraftName);
            }
        }
        bool OwnFile { get { return !string.IsNullOrEmpty(presetName) && string.Equals(SafeName(presetName), SafeTitle, StringComparison.OrdinalIgnoreCase); } }
        // The other aircraft that last saved this file, or null.
        public string OtherOwner { get { return OwnFile && !string.IsNullOrEmpty(presetCraft) && presetCraft != CraftName ? presetCraft : null; } }
        public IEnumerable<WorkStep> SavePresetSteps(byte[] thumbnail = null)
        {
            var studio = Paint3D.Instance;
            if (studio != null)
            {
                studio.Commit();
                if (thumbnail == null) thumbnail = studio.LiveryThumbnail();
            }
            // saves that couldn't ask never overwrite: they take the next free number
            string renamed = null; if (NameTaken) { renamed = SafeTitle; title = FreeName(title); Debug.Log("[Studio] name \"" + renamed + "\" is taken, saving as \"" + title + "\""); }
            CommitColours(); EndPainting(); string name = SafeName(title), folder = Path.Combine(DirectoryPath, name); System.IO.Directory.CreateDirectory(folder);
            string building = OwnFile && presetBuilding != null ? presetBuilding : CurrentBuilding;
            ConfigNode preset = new ConfigNode("LIVERY_PRESET"); preset.AddValue("craft", CraftName); preset.AddValue("building", building);
            foreach (var step in WritePreset(preset, name, name, folder, new LiveryFiles(), colors)) yield return step;
            var root = new ConfigNode(); root.AddNode(preset); root.Save(Path.Combine(DirectoryPath, name + ".cfg"));
            SaveThumbnail(folder, thumbnail);
            presetName = name; presetBuilding = building; presetCraft = CraftName; presetTitle = title; unsavedWork = false; AllowReplace(); ClearAutosave(); RefreshList(); status = "Saved layered preset " + name + (renamed == null ? "" : " (\"" + renamed + "\" was already in use)");
        }
        // Fills a livery node and sends its pictures to "files". Picture paths are stored as relative + "/" + file.
        IEnumerable<WorkStep> WritePreset(ConfigNode preset, string name, string relative, string folder, LiveryFiles files, List<ConfigNode> colourNodes)
        {
            preset.AddValue("version", 2); preset.AddValue("title", name);
            if (SymmetrySettings != null) preset.AddNode(SymmetrySettings.CreateCopy());
            if (CamoSettings != null) preset.AddNode(CamoSettings.CreateCopy());
            for (int i = 0; i < 4; i++) for (int n = 0; n < stacks[i].Count; n++)
            {
                Layer layer = stacks[i][n]; if (layer.canvas == null) continue;
                yield return new WorkStep((i + n / (float)stacks[i].Count) / 4, "Saving the livery pictures", true);
                string file = ViewNames[i] + "-" + n.ToString("D3") + ".png";
                files.Picture(Path.Combine(folder, file), layer.canvas);
                var node = preset.AddNode("LAYER"); node.AddValue("view", ViewNames[i]); node.AddValue("png", relative + "/" + file); node.AddValue("name", layer.name);
                node.AddValue("visible", layer.visible); node.AddValue("opacity", layer.opacity); node.AddValue("surface", layer.surface); node.AddValue("parts", layer.partNames); node.AddValue("detail", layer.detail);
                if (layer.frontOnly) node.AddValue("frontOnly", true);
                if (!string.IsNullOrEmpty(layer.hostPart)) { node.AddValue("hostPart", layer.hostPart); node.AddValue("hostId", layer.hostId); node.AddValue("hostPosition", ConfigNode.WriteVector(layer.hostPosition)); }
                node.AddValue("scale", layer.scale); node.AddValue("offset", ConfigNode.WriteVector(layer.offset)); node.AddValue("rotation", layer.rotation); node.AddValue("mirror", layer.mirror);
                if (layer.Placed || layer.keepParts)
                {
                    node.AddValue("placeMove", ConfigNode.WriteVector(layer.placeMove)); node.AddValue("placePivot", ConfigNode.WriteVector(layer.placePivot));
                    node.AddValue("placeScale", layer.placeScale.ToString("R", CultureInfo.InvariantCulture)); node.AddValue("placeTurn", layer.placeTurn.ToString("R", CultureInfo.InvariantCulture)); node.AddValue("keepParts", layer.keepParts);
                    // fine grids are long, so they keep five decimals of the frame (well under a millimetre)
                    if (layer.placeWarp != null) node.AddValue("placeWarp", string.Join(",", Array.ConvertAll(layer.placeWarp, value => value.ToString(layer.placeWarp.Length > LayerWarp.Length ? "0.#####" : "R", CultureInfo.InvariantCulture))));
                }
                if (layer.hasFrame) { node.AddValue("frameCentre", ConfigNode.WriteVector(layer.frameCentre)); node.AddValue("frameSize", ConfigNode.WriteVector(layer.frameSize)); }
                if (layer.HasMaterial) { node.AddValue("matSpec", layer.matSpec); node.AddValue("matGloss", layer.matGloss); node.AddValue("matMetal", layer.matMetal); node.AddValue("matTint", layer.matTint.r.ToString("0.###", CultureInfo.InvariantCulture) + "," + layer.matTint.g.ToString("0.###", CultureInfo.InvariantCulture) + "," + layer.matTint.b.ToString("0.###", CultureInfo.InvariantCulture)); }
            }
            if (HasCraft)
                for (int v = 0; v < 4; v++)
                {
                    var frame = LiveryFrame.Make(v, Parts); var node = preset.AddNode("FRAME"); node.AddValue("view", ViewNames[v]);
                    node.AddValue("centre", ConfigNode.WriteVector(frame.centre)); node.AddValue("size", ConfigNode.WriteVector(new Vector2(frame.width, frame.height)));
                }
            for (int n = 0; n < PaintSheets.Count; n++)
            {
                var record = PaintSheets[n]; var sheet = preset.AddNode("PAINTSHEET");
                sheet.AddValue("name", record.Name); sheet.AddValue("visible", record.Visible); sheet.AddValue("linked", record.Linked); sheet.AddValue("active", record.Active);
                for (int m = 0; m < record.Materials.Count; m++) sheet.AddNode("MATERIAL").AddValue("value", ConfigNode.WriteVector(record.Materials[m]));
                for (int v = 0; v < 4; v++)
                {
                    if (record.Pixels[v] == null) continue;
                    yield return new WorkStep(.8f + .2f * n / PaintSheets.Count, "Saving paint layer " + record.Name, true);
                    string stem = "sheet-" + n + "-" + ViewNames[v]; var view = sheet.AddNode("VIEW"); view.AddValue("view", ViewNames[v]);
                    files.Pixels(Path.Combine(folder, stem + ".png"), record.Pixels[v], record.Width[v], record.Height[v]);
                    var map = new Color32[record.MaterialMap[v].Length]; for (int i = 0; i < map.Length; i++) map[i] = new Color32(record.MaterialMap[v][i], 0, 0, 255);
                    files.Pixels(Path.Combine(folder, stem + "-material.png"), map, record.Width[v], record.Height[v]);
                    view.AddValue("png", relative + "/" + stem + ".png"); view.AddValue("material", relative + "/" + stem + "-material.png");
                    view.AddValue("centre", ConfigNode.WriteVector(record.FrameCentre[v])); view.AddValue("size", ConfigNode.WriteVector(record.FrameSize[v]));
                }
            }
            foreach (var rec in ObjectRecords)
            {
                var on = rec.node.CreateCopy();
                if (rec.png != null) { string file = "obj-" + on.GetValue("id") + ".png"; files.Bytes(Path.Combine(folder, file), rec.png); on.SetValue("png", relative + "/" + file, true); }
                preset.AddNode(on);
            }
            foreach (var target in targetParts) preset.AddNode("TARGET").AddValue("part", target);
            foreach (var exclude in exclusions) preset.AddNode(exclude.CreateCopy());
            foreach (var protectedPart in ProtectedParts) preset.AddNode("PROTECT").AddValue("part", protectedPart);
            foreach (var color in colourNodes) preset.AddNode(color.CreateCopy());
        }
        public void LoadPreset(string path) { foreach (var step in LoadPresetSteps(path)) { } }
        string presetRoot = null;
        string PresetRoot { get { return presetRoot ?? DirectoryPath; } }
        // fit: stretch each side to this aircraft and drop the limits to the original aircraft's parts.
        public IEnumerable<WorkStep> LoadPresetSteps(string path, bool fit = false, bool recovering = false)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Livery file is missing: " + Path.GetFileName(path), path);
            ConfigNode preset = ConfigNode.Load(path)?.GetNode("LIVERY_PRESET");
            if (preset == null) throw new InvalidDataException("Could not read the livery in " + Path.GetFileName(path));
            string version = preset.GetValue("version");
            if (version != "1" && version != "2") throw new InvalidDataException("Unsupported livery preset version");
            return ReadPresetSteps(path, preset, fit, recovering);
        }

        IEnumerable<WorkStep> ReadPresetSteps(string path, ConfigNode preset, bool fit, bool recovering)
        {
            EndPainting();
            presetRoot = Path.GetDirectoryName(Path.GetFullPath(path));
            title = preset.GetValue("title") ?? Path.GetFileNameWithoutExtension(path); presetName = null; presetCraft = preset.GetValue("craft"); presetBuilding = BuildingOf(preset); presetTitle = title; unsavedWork = true; ClearLayers();
            SymmetrySettings = preset.HasNode("SYMMETRY") ? preset.GetNode("SYMMETRY").CreateCopy() : null;
            CamoSettings = preset.HasNode("CAMO") ? preset.GetNode("CAMO").CreateCopy() : null;
            LiveryFrame[] fittedFrames = null;
            Vector3? sourceFitCentre = null;
            Vector3 fitRatios = Vector3.one;
            if (fit && HasCraft)
            {
                var parts = Parts;
                fittedFrames = new LiveryFrame[4];
                for (int v = 0; v < fittedFrames.Length; v++) fittedFrames[v] = LiveryFrame.Make(v, parts);
                fitRatios = LayerFitRatios(preset, fittedFrames, out sourceFitCentre);
            }
            var layerNodes = preset.GetNodes("LAYER"); int loaded = 0;
            foreach (var node in layerNodes)
            {
                yield return new WorkStep(loaded++ / (float)layerNodes.Length, "Loading " + title + " (layer " + loaded + " of " + layerNodes.Length + ")", false);
                int index = Array.IndexOf(ViewNames, node.GetValue("view")); if (index < 0) continue;
                string file = Path.GetFullPath(Path.Combine(PresetRoot, node.GetValue("png")));
                if (!file.StartsWith(Path.GetFullPath(PresetRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("PNG must be inside Liveries");
                var layer = new Layer { name = node.GetValue("name") ?? ViewNames[index] + " paint", canvas = PaintKit.NewCanvas(2, 2) };
                if (!PaintKit.LoadPng(layer.canvas, File.ReadAllBytes(file))) throw new InvalidDataException("Invalid PNG");
                int surface; if (int.TryParse(node.GetValue("surface"), out surface)) layer.surface = Mathf.Clamp(surface, 0, 2);
                layer.partNames = node.GetValue("parts") ?? ""; layer.hostPart = node.GetValue("hostPart") ?? ""; layer.detail = node.GetValue("detail") == "True"; layer.frontOnly = node.GetValue("frontOnly") == "True";
                uint.TryParse(node.GetValue("hostId"), out layer.hostId); if (node.HasValue("hostPosition")) layer.hostPosition = ConfigNode.ParseVector3(node.GetValue("hostPosition"));
                float value; if (Finite(node, "scale", out value)) layer.scale = Mathf.Clamp(value, .005f, 2);
                if (Finite(node, "rotation", out value)) layer.rotation = value;
                if (Finite(node, "opacity", out value)) layer.opacity = Mathf.Clamp01(value);
                if (node.HasValue("offset")) layer.offset = ConfigNode.ParseVector2(node.GetValue("offset")); layer.mirror = node.GetValue("mirror") == "True"; layer.visible = node.GetValue("visible") != "False";
                if (node.HasValue("placeMove"))
                {
                    layer.placeMove = ConfigNode.ParseVector3(node.GetValue("placeMove")); layer.placePivot = ConfigNode.ParseVector3(node.GetValue("placePivot") ?? "0,0,0");
                    if (Finite(node, "placeScale", out value)) layer.placeScale = Mathf.Clamp(value, Placement.MinScale, Placement.MaxScale);
                    if (Finite(node, "placeTurn", out value)) layer.placeTurn = value;
                    layer.keepParts = node.GetValue("keepParts") == "True";
                    layer.placeWarp = ReadWarp(node.GetValue("placeWarp"));
                }
                if (fit)
                {
                    layer.partNames = ""; layer.hostPart = ""; layer.hostId = 0; layer.surface = 0; layer.keepParts = false;
                    if (fittedFrames != null && layer.Placed)
                    {
                        var top = fittedFrames[0];
                        layer.placeMove = ScaleFitOffset(layer.placeMove, top, fitRatios);
                        layer.placePivot = top.centre + (sourceFitCentre.HasValue
                            ? ScaleFitOffset(layer.placePivot - sourceFitCentre.Value, top, fitRatios) : Vector3.zero);
                    }
                    if (node.HasValue("frameSize") && fittedFrames != null)
                    {
                        // the picture is relative to its view frame, so taking this aircraft's frame stretches it to fit
                        var here = fittedFrames[index]; layer.hasFrame = true; layer.frameCentre = here.centre; layer.frameSize = new Vector2(here.width, here.height);
                    }
                }
                else if (node.HasValue("frameCentre") && node.HasValue("frameSize"))
                {
                    layer.hasFrame = true; layer.frameCentre = ConfigNode.ParseVector3(node.GetValue("frameCentre")); layer.frameSize = ConfigNode.ParseVector2(node.GetValue("frameSize"));
                    // Same spot on the craft even when this session measures its bounds differently.
                    try
                    {
                        var frame = LiveryFrame.Make(index, Parts);
                        bool differs = (frame.centre - layer.frameCentre).sqrMagnitude > 1e-6f || Mathf.Abs(frame.width - layer.frameSize.x) > .003f || Mathf.Abs(frame.height - layer.frameSize.y) > .003f;
                        if (differs && layer.name.StartsWith(Paint3D.CrispName, StringComparison.Ordinal))
                        {
                            var spot = layer.frameCentre + frame.right * (layer.offset.x * layer.frameSize.x) + frame.up * (layer.offset.y * layer.frameSize.y) - frame.centre;
                            layer.offset = new Vector2(Vector3.Dot(spot, frame.right) / frame.width, Vector3.Dot(spot, frame.up) / frame.height);
                            layer.scale *= layer.frameSize.x / frame.width;
                            layer.frameCentre = frame.centre; layer.frameSize = new Vector2(frame.width, frame.height);
                        }
                        else if (differs && layer.frameSize.x > .01f && layer.frameSize.y > .01f)
                        {
                            int w = Mathf.Clamp(Mathf.RoundToInt(layer.canvas.width * frame.width / layer.frameSize.x), 64, 4096), h = Mathf.Clamp(Mathf.RoundToInt(layer.canvas.height * frame.height / layer.frameSize.y), 64, 4096);
                            var moved = LiveryRemap.Resample(layer.canvas, layer.frameCentre, layer.frameSize, frame, w, h); Destroy(layer.canvas); layer.canvas = moved;
                            if (layer.placeWarp != null) layer.placeWarp = LayerWarp.Reframed(layer.placeWarp, new P2(layer.frameSize.x / frame.width, layer.frameSize.y / frame.height),
                                new P2(Vector3.Dot(layer.frameCentre - frame.centre, frame.right) / frame.width, Vector3.Dot(layer.frameCentre - frame.centre, frame.up) / frame.height));
                            layer.frameCentre = frame.centre; layer.frameSize = new Vector2(frame.width, frame.height);
                        }
                    }
                    catch (InvalidOperationException) { }
                }
                if (node.HasValue("matSpec"))
                {
                    float.TryParse(node.GetValue("matSpec"), NumberStyles.Float, CultureInfo.InvariantCulture, out layer.matSpec); float.TryParse(node.GetValue("matGloss"), NumberStyles.Float, CultureInfo.InvariantCulture, out layer.matGloss); float.TryParse(node.GetValue("matMetal"), NumberStyles.Float, CultureInfo.InvariantCulture, out layer.matMetal);
                    layer.matTint = PaintKit.ParseTint(node.GetValue("matTint"));
                }
                stacks[index].Add(layer); layers[index] = layer;
            }
            foreach (var sheet in preset.GetNodes("PAINTSHEET"))
            {
                var record = new LiveryPaintSheetRecord { Name = sheet.GetValue("name") ?? "Paint", Visible = sheet.GetValue("visible") != "False", Linked = sheet.GetValue("linked") == "True", Active = sheet.GetValue("active") == "True", Stretch = fit };
                foreach (var m in sheet.GetNodes("MATERIAL")) record.Materials.Add(ConfigNode.ParseVector3(m.GetValue("value")));
                foreach (var view in sheet.GetNodes("VIEW"))
                {
                    int v = Array.IndexOf(ViewNames, view.GetValue("view")); if (v < 0) continue;
                    yield return new WorkStep(.95f, "Loading paint layer " + record.Name, false);
                    int w, h, mw, mh; var pixels = DecodePixels(view.GetValue("png"), out w, out h); var map = DecodePixels(view.GetValue("material"), out mw, out mh);
                    if (mw != w || mh != h) throw new InvalidDataException("Paint layer pictures don't match");
                    record.Pixels[v] = pixels; record.Width[v] = w; record.Height[v] = h; record.MaterialMap[v] = new byte[map.Length]; for (int i = 0; i < map.Length; i++) record.MaterialMap[v][i] = map[i].r;
                    record.FrameCentre[v] = ConfigNode.ParseVector3(view.GetValue("centre") ?? "0,0,0"); record.FrameSize[v] = ConfigNode.ParseVector2(view.GetValue("size") ?? "0,0");
                }
                PaintSheets.Add(record);
            }
            foreach (var on in preset.GetNodes("OBJECT"))
            {
                var rec = new LiveryObjectRecord { node = on.CreateCopy() };
                if (on.HasValue("png"))
                {
                    string file = Path.GetFullPath(Path.Combine(PresetRoot, on.GetValue("png")));
                    if (file.StartsWith(Path.GetFullPath(PresetRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(file)) rec.png = File.ReadAllBytes(file);
                }
                if (fittedFrames != null) FitObject(rec.node, preset, fittedFrames);
                ObjectRecords.Add(rec);
            }
            exclusions.Clear(); foreach (var exclude in preset.GetNodes("EXCLUDE")) exclusions.Add(exclude.CreateCopy());
            ProtectedParts.Clear(); foreach (var node in preset.GetNodes("PROTECT")) if (node.HasValue("part")) ProtectedParts.Add(node.GetValue("part"));
            targetParts.Clear(); foreach (var target in preset.GetNodes("TARGET")) if (target.HasValue("part")) targetParts.Add(target.GetValue("part"));
            colors.Clear(); foreach (var color in preset.GetNodes("BASECOLOR")) colors.Add(color.CreateCopy()); status = "Loaded " + title + ". Layers remain editable; Apply fits this craft.";
            craftReloaded = false; ResetColourMemory(); if (!fit && !recovering) AdoptCraftColours();
            // linked to its file only once fully read, so a failed load never saves over it
            presetName = Path.GetFileNameWithoutExtension(path); unsavedWork = false;
            if (fit)
            {
                targetParts.Clear(); exclusions.Clear(); SeatObjects = true;
                // a new name, so saving never overwrites the livery it came from
                string craft = EditorLogic.fetch.ship.shipName; if (!title.EndsWith(" on " + craft)) title += " on " + craft;
                title = FreeName(title);
                presetName = null; presetCraft = null; presetBuilding = null; unsavedWork = true; status = "Fitted to this aircraft. Check markings and both sides of the fins.";
                Debug.Log("[Studio] fitted \"" + Path.GetFileNameWithoutExtension(path) + "\" to " + craft);
            }
        }

        static bool Finite(ConfigNode node, string key, out float value)
        {
            return float.TryParse(node.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !float.IsNaN(value) && !float.IsInfinity(value);
        }

        Color32[] DecodePixels(string relative, out int w, out int h)
        {
            string file = Path.GetFullPath(Path.Combine(PresetRoot, relative ?? ""));
            if (!file.StartsWith(Path.GetFullPath(PresetRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("PNG must be inside Liveries");
            var tex = PaintKit.NewCanvas(2, 2); try { if (!PaintKit.LoadPng(tex, File.ReadAllBytes(file))) throw new InvalidDataException("Invalid PNG"); w = tex.width; h = tex.height; return tex.GetPixels32(); } finally { Destroy(tex); }
        }

        // The view frame a preset was saved against, from its FRAME records or its pictures.
        static bool SavedFrame(ConfigNode preset, int view, out Vector3 centre, out Vector2 size)
        {
            centre = Vector3.zero; size = Vector2.zero;
            foreach (var node in preset.GetNodes("FRAME"))
                if (node.GetValue("view") == ViewNames[view]) { centre = ConfigNode.ParseVector3(node.GetValue("centre")); size = ConfigNode.ParseVector2(node.GetValue("size")); return true; }
            foreach (var node in preset.GetNodes("LAYER"))
                if (node.GetValue("view") == ViewNames[view] && node.HasValue("frameCentre") && node.HasValue("frameSize")) { centre = ConfigNode.ParseVector3(node.GetValue("frameCentre")); size = ConfigNode.ParseVector2(node.GetValue("frameSize")); return true; }
            return false;
        }
        // Placement is saved in metres. Match its wing-to-wing, nose-to-tail and vertical fractions on the new craft.
        static Vector3 LayerFitRatios(ConfigNode preset, LiveryFrame[] here, out Vector3? sourceCentre)
        {
            sourceCentre = null;
            var ratios = Vector3.one;
            bool hasPlan = false, hasSide = false;
            for (int v = 0; v < here.Length; v++)
            {
                if ((v < 2 ? hasPlan : hasSide) || !SavedFrame(preset, v, out Vector3 centre, out Vector2 size) ||
                    !(size.x > 0 && size.y > 0)) continue;
                if (!sourceCentre.HasValue) sourceCentre = centre;
                if (v < 2)
                {
                    hasPlan = true;
                    ratios.x = here[v].width / size.x;
                    ratios.y = here[v].height / size.y;
                }
                else
                {
                    hasSide = true;
                    if (!hasPlan) ratios.y = here[v].width / size.x;
                    ratios.z = here[v].height / size.y;
                }
            }
            return ratios;
        }

        static Vector3 ScaleFitOffset(Vector3 offset, LiveryFrame top, Vector3 ratios)
        {
            return top.right * (Vector3.Dot(offset, top.right) * ratios.x) +
                top.up * (Vector3.Dot(offset, top.up) * ratios.y) +
                top.normal * (Vector3.Dot(offset, top.normal) * ratios.z);
        }

        // Moves a text, shape or picture object to the matching spot on this aircraft and scales it with the aircraft.
        void FitObject(ConfigNode node, ConfigNode preset, LiveryFrame[] fittedFrames)
        {
            int view; if (!int.TryParse(node.GetValue("view"), out view) || view < 0 || view >= fittedFrames.Length) return;
            bool linked = (node.GetValue("pairId") ?? "0") != "0" || (node.GetValue("ring") ?? "0") != "0";
            bool fitSymmetry = linked && node.HasValue("symPivot") && node.HasValue("symDirection");
            if (fitSymmetry) view = 0;
            Vector3 oldCentre; Vector2 oldSize; if (!SavedFrame(preset, view, out oldCentre, out oldSize) || oldSize.x <= 0 || oldSize.y <= 0) return;
            var here = fittedFrames[view]; Vector3 offset = ConfigNode.ParseVector3(node.GetValue("world") ?? "0,0,0") - oldCentre;
            float wide = here.width / oldSize.x, tall = here.height / oldSize.y, scale = Mathf.Sqrt(wide * tall);
            Vector3 world;
            if (fitSymmetry)
            {
                // One uniform transform keeps linked positions and the pivot together, with the same world direction.
                world = here.centre + offset * scale;
                var pivot = ConfigNode.ParseVector3(node.GetValue("symPivot"));
                node.SetValue("symPivot", ConfigNode.WriteVector(here.centre + (pivot - oldCentre) * scale), true);
            }
            else world = here.centre + here.right * (Vector3.Dot(offset, here.right) * wide) + here.up * (Vector3.Dot(offset, here.up) * tall) + here.normal * Vector3.Dot(offset, here.normal);
            node.SetValue("world", ConfigNode.WriteVector(world), true);
            Vector2 objectSize = ConfigNode.ParseVector2(node.GetValue("size") ?? "1,1");
            node.SetValue("size", ConfigNode.WriteVector(objectSize * scale), true);
        }

        // True when a saved livery was clearly made for a different aircraft than the one loaded.
        internal bool SeatObjects;

        // True when the livery is only its camouflage: nothing painted by hand, no objects.
        public bool CamoOnly(string path)
        {
            try
            {
                var preset = ConfigNode.Load(path)?.GetNode("LIVERY_PRESET");
                if (preset == null || !preset.HasNode("CAMO") || preset.GetNodes("OBJECT").Length > 0) return false;
                string root = Path.GetDirectoryName(Path.GetFullPath(path));
                bool camo = false;
                foreach (var layer in preset.GetNodes("LAYER")) if (!(layer.GetValue("name") ?? "").StartsWith("3D paint")) return false;
                foreach (var sheet in preset.GetNodes("PAINTSHEET"))
                {
                    if (sheet.GetValue("name") == "Camouflage") { camo = true; continue; }
                    foreach (var view in sheet.GetNodes("VIEW")) if (!BlankPng(root, view.GetValue("png"))) return false;
                }
                return camo;
            }
            catch (Exception) { return false; }
        }
        static bool BlankPng(string root, string relative)
        {
            if (string.IsNullOrEmpty(relative)) return true;
            string file = Path.GetFullPath(Path.Combine(root, relative));
            if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return false;
            var canvas = PaintKit.NewCanvas(2, 2);
            try
            {
                if (!PaintKit.LoadPng(canvas, File.ReadAllBytes(file))) return false;
                foreach (var pixel in canvas.GetPixels32()) if (pixel.a != 0) return false;
                return true;
            }
            finally { UnityEngine.Object.Destroy(canvas); }
        }

        public bool MadeForAnotherAircraft(string path)
        {
            if (!HasCraft) return false;
            try
            {
                var preset = ConfigNode.Load(path)?.GetNode("LIVERY_PRESET"); if (preset == null) return false;
                var targets = preset.GetNodes("TARGET");
                if (targets.Length > 0)
                {
                    var here = new HashSet<string>(); foreach (var part in Parts) if (part.partInfo != null) here.Add(part.partInfo.name);
                    int found = 0; foreach (var t in targets) if (here.Contains(t.GetValue("part"))) found++;
                    if (found < targets.Length * .75f) return true;
                }
                for (int view = 0; view < 4; view++)
                {
                    Vector3 centre; Vector2 size; if (!SavedFrame(preset, view, out centre, out size)) continue;
                    var frame = LiveryFrame.Make(view, Parts);
                    if (Mathf.Abs(frame.width - size.x) > size.x * .2f || Mathf.Abs(frame.height - size.y) > size.y * .2f) return true;
                }
                return false;
            }
            catch (Exception e) { Debug.LogWarning("[LiveryPainter] could not check " + path + ": " + e.Message); return false; }
        }
        // preview builds the craft only to measure it: no committed colours or status.
        public IEnumerable<WorkStep> BuildSteps(Action<ConfigNode> done, bool preview = false)
        {
            if (!preview) { if (Paint3D.Instance != null) Paint3D.Instance.Commit(); CommitColours(); EndPainting(); }
            var ship = EditorLogic.fetch.ship; ConfigNode craft = ship.SaveShip(); if (!preview) ApplyColors(craft);
            foreach (var node in craft.GetNodes("PART")) if (LiveryMerge.IsNewer(node)) throw new InvalidOperationException(PaintFormat.Newer);
            var parts = Parts; var nodes = craft.GetNodes("PART"); var ids = new HashSet<string>();
            foreach (var node in nodes) foreach (var module in node.GetNodes("MODULE"))
                if (module.GetValue("name") == LiveryMerge.PieceModule && !string.IsNullOrEmpty(module.GetValue("liveryLayer"))) { ids.Add(node.GetValue("part")); craft.RemoveNode(node); }
            LiveryMerge.RemovePaint(craft, ids);
            foreach (var node in craft.GetNodes("PART"))
                for (int i = node.values.Count - 1; i >= 0; i--) if (node.values[i].name == "link" && ids.Contains(node.values[i].value)) node.values.Remove(node.values[i]);
            uint id = 3100000000; var used = new HashSet<string>(); foreach (var node in nodes) used.Add(node.GetValue("part")); int count = 0;
            var byPart = new Dictionary<string, ConfigNode>(); foreach (var node in nodes) { string key = node.GetValue("part"); if (key != null) byPart[key] = node; }
            var packs = new PngPack.Queue();
            Bounds bounds = CraftBounds(parts);
            using (var cache = new SurfaceCache(parts))
            for (int viewIndex = 0; viewIndex < 4; viewIndex++)
            {
                var viewFrame = LiveryFrame.Make(viewIndex, parts); string side = ViewNames[viewIndex].ToLowerInvariant();
                var maskCut = Paint3D.Instance != null ? Paint3D.Instance.MaskCut(viewIndex, viewFrame) : null;
                var shown = new List<Layer>(); foreach (var item in stacks[viewIndex]) shown.Add((Layer)Effective(item, viewIndex));
                if (stacks[viewIndex].Count > 0)
                    foreach (var scanned in cache.ScanView(viewFrame)) yield return new WorkStep((viewIndex + .45f * scanned) / 4, "Reading the " + side + " surfaces", true);
                var batches = new List<FitBatch>(); var pending = new List<Layer>();
                var shownAt = new Dictionary<Layer, int>(); for (int i = 0; i < shown.Count; i++) if (!shownAt.ContainsKey(shown[i])) shownAt[shown[i]] = i;
                void Collect(List<Layer> candidates, int order, bool detail)
                {
                    var groups = new Dictionary<string, FitBatch>(); var hosts = new Dictionary<Layer, Part>(); var names = new Dictionary<Layer, string[]>();
                    foreach (var item in candidates) if (!string.IsNullOrEmpty(item.partNames)) names[item] = item.partNames.Split(';');
                    foreach (var item in candidates)
                    {
                        if (string.IsNullOrEmpty(item.hostPart)) continue;
                        Part host = null; float distance = float.MaxValue;
                        foreach (var part in parts)
                        {
                            if (part.partInfo.name != item.hostPart) continue;
                            if (part.craftID == item.hostId) { host = part; break; }
                            float d = Vector3.Distance(Normalize(part.transform.position, bounds), item.hostPosition);
                            if (d < distance) { host = part; distance = d; }
                        }
                        hosts[item] = host;
                    }
                    foreach (var part in parts)
                    {
                        if (LiveryMerge.IsLiveryPart(part) || (targetParts.Count > 0 && !targetParts.Contains(part.partInfo.name)) || PaintExcluded(part, bounds)) continue;
                        var selected = candidates.FindAll(item => item.visible && item.opacity > 0 && item.canvas != null &&
                            (item.surface == 0 || item.surface == (IsWing(part) ? 2 : 1)) &&
                            (string.IsNullOrEmpty(item.partNames) || Array.IndexOf(names[item], part.partInfo.name) >= 0) &&
                            (string.IsNullOrEmpty(item.hostPart) || hosts[item] == part));
                        if (selected.Count == 0) continue;
                        string key = string.Join(",", selected.ConvertAll(item => { int at; return (shownAt.TryGetValue(item, out at) ? at : -1).ToString(); }).ToArray());
                        FitBatch batch; if (!groups.TryGetValue(key, out batch)) { batch = new FitBatch { layers = selected, order = order, detail = detail }; groups[key] = batch; batches.Add(batch); }
                        batch.targets.Add(part);
                    }
                }
                for (int at = 0; at < shown.Count; at++)
                {
                    var item = shown[at];
                    if (!item.detail && !item.HasMaterial) { pending.Add(item); continue; }
                    if (pending.Count > 0) { Collect(pending, at, false); pending = new List<Layer>(); }
                    Collect(new List<Layer> { item }, at + 1, item.detail);
                }
                if (pending.Count > 0) Collect(pending, shown.Count, false);
                int groupNumber = 0;
                foreach (var batch in batches)
                {
                    yield return new WorkStep((viewIndex + .45f + .55f * groupNumber++ / Math.Max(1, batches.Count)) / 4, "Cutting " + side + " paint (" + groupNumber + " of " + batches.Count + ", " + count + " so far)", true);
                    Layer layer = batch.layers[0]; bool merged = batch.layers.Count > 1 || layer.opacity < 1;
                    // A crisp marking is ordinary studio paint at a finer resolution; only other detail layers are skin-depth decals.
                    bool skin = batch.detail && !layer.name.StartsWith(Paint3D.CrispName, StringComparison.Ordinal);
                    bool studioPaint = batch.layers.TrueForAll(item => item.name.StartsWith("3D paint", StringComparison.Ordinal));
                    // Separate hidden can move triangles to a different view and supplies its own trim rules.
                    bool sharedStudioSurface = studioPaint && StackedHide.Count == 0;
                    int width = 2, height = 2; foreach (var item in batch.layers) { width = Mathf.Max(width, item.canvas.width); height = Mathf.Max(height, item.canvas.height); }
                    Texture2D canvas = merged ? LiveryComposite.Render(batch.layers, width, height) : layer.canvas;
                    var frame = viewFrame;
                    var splitClock = System.Diagnostics.Stopwatch.StartNew();
                    var pieces = LiverySurface.Split(canvas, frame, batch.targets, merged ? 1 : layer.scale, merged ? Vector2.zero : layer.offset, merged ? 0 : layer.rotation, !merged && layer.mirror, !merged && !batch.detail && !studioPaint, !skin && targetParts.Count > 0, skin, cache: cache, resolution: batch.detail ? 1536 : 0, studioSurface: sharedStudioSurface, masked: maskCut, shareCovered: !(batch.layers.Count == 1 && layer.frontOnly)); SplitSeconds += splitClock.Elapsed.TotalSeconds;
                    if (merged) Destroy(canvas);
                foreach (var piece in pieces)
                {
                    packs.Drain();
                    while (packs.Pending >= PackBacklog) { yield return new WorkStep((viewIndex + .45f) / 4, "Packing " + side + " paint (" + count + " so far)", true); packs.Drain(); }
                    string partId; do { partId = LiveryMerge.PieceName + "_" + id++; } while (used.Contains(partId)); used.Add(partId);
                    var node = new ConfigNode("PART"); node.AddValue("part", partId); node.AddValue("partName", "Part"); node.AddValue("persistentId", id++);
                    string parentId = piece.parent.partInfo.name + "_" + piece.parent.craftID;
                    ConfigNode parent; byPart.TryGetValue(parentId, out parent);
                    if (parent == null) throw new InvalidDataException("Surface parent disappeared"); parent.AddValue("link", partId);
                    Vector3 relative = Quaternion.Inverse(piece.parent.transform.rotation) * (piece.position - piece.parent.transform.position);
                    node.AddValue("pos", ConfigNode.WriteVector(piece.position)); node.AddValue("rot", ConfigNode.WriteQuaternion(piece.rotation));
                    node.AddValue("attPos", ConfigNode.WriteVector(relative)); node.AddValue("attPos0", ConfigNode.WriteVector(relative)); node.AddValue("attRot", "0,0,0,1");
                    node.AddValue("attRot0", ConfigNode.WriteQuaternion(Quaternion.Inverse(piece.parent.transform.rotation) * piece.rotation));
                    node.AddValue("mir", "1,1,1"); node.AddValue("symMethod", "Mirror"); node.AddValue("istg", -1); node.AddValue("dstg", 0); node.AddValue("sidx", -1); node.AddValue("sqor", -1); node.AddValue("sepI", -1); node.AddValue("attm", 1);
                    node.AddValue("srfN", "srfAttach," + parentId + ",section,0|0|0.1,0|0|-1,0|0|0.1");
                    var module = node.AddNode("MODULE"); module.AddValue("name", LiveryMerge.PieceModule); module.AddValue("isEnabled", true);
                    module.AddValue("drawData", ""); packs.Add(piece.texture, data => module.SetValue("drawData", PaintKit.Encode(data))); module.AddValue("drawWidth", piece.texture.width); module.AddValue("drawHeight", piece.texture.height);
                    module.AddValue("scale", piece.scale); module.AddValue("depth", piece.depth); module.AddValue("opacity", 1); module.AddValue("cutoff", 0); module.AddValue("wear", 0); module.AddValue("projectMultiple", false);
                    module.AddValue("liveryOrder", batch.order * 4 + viewIndex); module.AddValue("liveryElement", skin ? layer.name : "Base paint"); module.AddValue("liveryHide", SkipRules(piece.parent, viewIndex) + (sharedStudioSurface ? ";" + PaintKit.StudioSurfaceRule : "") + ";" + PaintKit.PaintGlassRule + ";" + PaintKit.GlassRulesRule); module.AddValue("liveryFullSkin", targetParts.Count > 0);
                    if (layer.HasMaterial) { module.AddValue("matSpec", layer.matSpec); module.AddValue("matGloss", layer.matGloss); module.AddValue("matMetal", layer.matMetal); module.AddValue("matTint", layer.matTint.r.ToString("0.###", CultureInfo.InvariantCulture) + "," + layer.matTint.g.ToString("0.###", CultureInfo.InvariantCulture) + "," + layer.matTint.b.ToString("0.###", CultureInfo.InvariantCulture)); } module.AddValue("liveryLayer", ViewNames[viewIndex]); module.AddValue("liveryPreset", title == presetTitle ? presetName : SafeName(title)); craft.AddNode(node);
                    Destroy(piece.texture); count++;
                }
                }
            }
            while (packs.Pending > 0) { yield return new WorkStep(.99f, "Packing the last pieces", true); packs.Drain(); }
            if (!preview) { status = "Fitted " + count + " paint pieces."; Debug.Log("[LiveryPainter] " + status); }
            done(craft);
        }
        static readonly int PackBacklog = Math.Max(16, Environment.ProcessorCount * 2); // pieces waiting on the worker threads (each holds its pixels)
        double SplitSeconds; // apply timing, logged with the build time
        // Which parts a loaded layer may paint, by the same rules Apply uses, so the studio preview matches it.
        public static string LimitKey(LiveryPaintLayer layer) { return layer.surface + "|" + layer.partNames + "|" + layer.hostPart + "|" + layer.hostId; }
        public bool[] AllowedParts(LiveryPaintLayer layer, IList<Part> listed)
        {
            var parts = Parts; var allowed = new bool[listed.Count]; Part host = null;
            if (!string.IsNullOrEmpty(layer.hostPart))
            {
                Bounds bounds = CraftBounds(parts); float distance = float.MaxValue;
                foreach (var part in parts)
                {
                    if (part.partInfo.name != layer.hostPart) continue;
                    if (part.craftID == layer.hostId) { host = part; break; }
                    float d = Vector3.Distance(Normalize(part.transform.position, bounds), layer.hostPosition); if (d < distance) { host = part; distance = d; }
                }
            }
            Bounds craftBounds = exclusions.Count > 0 ? CraftBounds(parts) : default(Bounds);
            for (int i = 0; i < listed.Count; i++)
            {
                var part = listed[i];
                allowed[i] = (targetParts.Count == 0 || targetParts.Contains(part.partInfo.name)) && !PaintExcluded(part, craftBounds)
                    && (layer.surface == 0 || layer.surface == (IsWing(part) ? 2 : 1))
                    && (string.IsNullOrEmpty(layer.partNames) || Array.IndexOf(layer.partNames.Split(';'), part.partInfo.name) >= 0)
                    && (string.IsNullOrEmpty(layer.hostPart) || part == host);
            }
            return allowed;
        }
        static bool IsWing(Part part) { string name = part.partInfo.name; return name.StartsWith("B9.Aero.Wing.Procedural.") || name == "straightslat"; }
        public void UndoApply()
        {
            EndPainting(); if (string.IsNullOrEmpty(undoPath) || !File.Exists(undoPath)) throw new InvalidOperationException("Nothing to undo");
            CommitColours(); ownReload = true; EditorLogic.LoadShipFromFile(undoPath); status = "Restored the craft before Apply.";
            reloadPending = true; refreshAt = Time.realtimeSinceStartup + 3;
        }
        public bool HasNewerPaint { get { foreach (var part in Parts) { var m = part == null ? null : part.GetComponent<ModuleLiveryMaster>(); if (m != null && m.Unsupported) return true; } return false; } }
        public void Apply() { foreach (var step in ApplySteps()) if (step.NextFrame) break; } // the later steps only wait for frames
        public IEnumerable<WorkStep> ApplySteps() { return ApplySteps(null); }
        IEnumerable<WorkStep> ApplySteps(ApplyApproval approval)
        {
            if (approval != null && (EditorLogic.fetch == null || approval.Craft != EditorLogic.fetch.ship))
                throw new InvalidOperationException("The craft changed while Apply was pending. Open Livery Studio and check its paint before applying.");
            if (HasNewerPaint) throw new InvalidOperationException(PaintFormat.Newer);
            string lost = MissingLivery;
            if (lost != null && (approval == null || lost != approval.MissingPreset)) throw new InvalidOperationException("This craft's livery \"" + lost + "\" isn't in the Liveries folder, so applying would remove its paint. Apply from Livery Studio to confirm.");
            if ((approval == null || !approval.MisorientedPaint) && HasMisorientedPaint())
                throw new InvalidOperationException("The existing paint faces a different direction. Open Livery Studio to review it before applying.");
            var total = System.Diagnostics.Stopwatch.StartNew(); int kept = SyncColours();
            string presetToReuse = approval?.PresetToReuse;
            if (presetToReuse == null)
            {
                foreach (var step in SavePresetSteps(approval?.Thumbnail)) yield return new WorkStep(.1f * step.Fraction, step.Label, true);
            }
            else if (UnchangedPresetForApply != presetToReuse)
            {
                throw new InvalidOperationException("The loaded preset or colours changed before Apply. Open Livery Studio and review them before applying.");
            }
            string folder = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio/PluginData"); System.IO.Directory.CreateDirectory(folder);
            undoPath = Path.Combine(folder, "before-livery.craft"); EditorLogic.fetch.ship.SaveShip().Save(undoPath);
            var findings = new List<PaintFinding>();
            foreach (var step in CheckPaintSteps(findings)) yield return new WorkStep(.1f + .15f * step.Fraction, step.Label, true);
            ConfigNode result = null; if (!PngPack.Strong) Debug.Log("[LiveryPainter] Ionic.Zip is not available: paint is stored without the extra compression");
            foreach (var step in BuildSteps(c => result = c)) yield return new WorkStep(.25f + .65f * step.Fraction, step.Label, true);
            string fitted = "Applied the livery."; Debug.Log("[Studio] apply: decals built after " + total.Elapsed.TotalSeconds.ToString("0.0") + " s (cutting " + SplitSeconds.ToString("0.0") + " s)");
            yield return WorkStep.Blocking(.92f, "Merging the paint");
            { int merged = LiveryMerge.Merge(result); if (merged > 0) fitted = "Applied " + merged + " paint pieces."; }
            yield return WorkStep.Blocking(.94f, "Loading the painted craft");
            string path = Path.Combine(folder, "applied-livery.craft"); result.Save(path); string sizeWarning = SizeWarning(path); ownReload = true; EditorLogic.LoadShipFromFile(path);
            reloadPending = true; refreshAt = Time.realtimeSinceStartup + 3;
            yield return new WorkStep(.96f, "Placing the paint on the craft", false);
            for (int wait = 0; wait < 30; wait++) yield return new WorkStep(.96f, "Placing the paint on the craft", false, true);
            while (ModuleLiveryMaster.Building) yield return new WorkStep(.96f + .04f * ModuleLiveryMaster.BuildProgress, "Placing the paint on the craft", false, true);
            Debug.Log("[Studio] apply: finished after " + total.Elapsed.TotalSeconds.ToString("0.0") + " s");
            float unreached = 0; foreach (var f in findings) if (!f.Equipment) unreached += f.Area;
            if (unreached > 0) fitted += " " + Mathf.Max(unreached, .01f).ToString("0.00") + " m² of your paint did not reach the craft: open Livery Studio and press Check paint.";
            Debug.Log("[Studio] apply message: " + fitted);
            if (kept > 0) fitted += " Kept your colour changes on " + kept + " part sections.";
            Notify(fitted + " Save the craft to keep it.");
            if (sizeWarning != null) ShowSizeWarning(sizeWarning);
        }
        internal const long LmpSizeLimit = CraftSize.LmpLimit, DefaultSizeLimit = CraftSize.DefaultLimit;
        // The size check must never stop an Apply, so its errors are only logged.
        static string SizeWarning(string path)
        {
            try
            {
                long bytes = new FileInfo(path).Length; bool lmp = Paint3D.LmpSizeCheck;
                string warning = CraftSize.Warning(bytes, lmp, LmpSizeLimit, DefaultSizeLimit);
                Debug.Log("[Studio] apply: craft " + bytes + " bytes, LMP check " + (lmp ? "on" : "off") + (warning == null ? "" : ". " + warning));
                return warning;
            }
            catch (Exception e) { Debug.LogWarning("[Studio] size check: " + e.Message); return null; }
        }
        // The size Apply would write for this merged craft.
        internal static long CraftBytes(ConfigNode craft)
        {
            string path = Path.GetTempFileName();
            try { if (!craft.Save(path)) throw new IOException("Could not write the craft."); return new FileInfo(path).Length; }
            finally { File.Delete(path); }
        }
        void ShowSizeWarning(string warning)
        {
            PopupDialog.SpawnPopupDialog(new Vector2(.5f, .5f), new Vector2(.5f, .5f), new MultiOptionDialog("LiveryStudioSize",
                warning + "\n\nFewer or smaller decals make a smaller craft.", "Large painted craft", HighLogic.UISkin,
                new DialogGUIButton("Keep the paint", () => { }, true),
                new DialogGUIButton("Undo apply", () => { try { UndoApply(); } catch (Exception e) { Notify("Undo failed: " + e.Message); } }, true)), false, HighLogic.UISkin);
        }
    }
}

