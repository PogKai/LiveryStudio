using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    // Editor window with a paint-program feel: brushes, shapes, fill, selection, colours, undo and PNG import/export.
    public class DrawWindow : MonoBehaviour
    {
        enum Tool { Brush, Pencil, Spray, Eraser, Fill, Picker, Select, Shape }
        enum FillMode { Outline, Filled, Both }

        class Snap { public int w, h; public Rgba[] px; }

        const string LockId = "LiveryStudio";

        static DrawWindow instance;
        static Rgba[] clipboard;
        static int clipW, clipH;

        static readonly string[] ToolNames = { "Brush", "Pencil", "Spray", "Eraser", "Fill", "Picker", "Select" };
        static readonly string[] ShapeNames =
        {
            "Line", "Rect", "Round", "Ellipse", "Triangle", "R-tri", "Diamond", "Penta",
            "Hexa", "Octa", "Star", "Star 6", "Arrow", "Cross", "Heart", "Bolt",
        };
        static readonly string[] FillNames = { "Outline", "Filled", "Both" };

        bool requestClose, closing;
        Texture2D standalone;
        Texture underlay, foreground;
        float canvasOpacity = 1;
        string canvasTitle;
        Action<Texture2D> changed;
        Texture2D Canvas { get { return standalone; } }
        float zoom = 1;
        Vector2 pan;
        Rect viewport, imageRect;
        bool panning, resizing, plain, tiled;
        Vector2 resizeStart, originalSize;
        public static DrawWindow Instance { get { return instance; } }
        public static void OpenCanvas(Texture2D canvas, Texture background, Action<Texture2D> onChange, Texture overlay = null, float alpha = 1, string layerName = null)
        {
            if (!HighLogic.LoadedSceneIsEditor) return;
            if (instance != null) instance.Close();
            instance = new GameObject("LiveryPaintCanvas").AddComponent<DrawWindow>();
            instance.standalone = canvas; instance.underlay = background; instance.changed = onChange; instance.foreground = overlay; instance.canvasOpacity = alpha; instance.canvasTitle = layerName;
            instance.px = FromColor32(canvas.GetPixels32()); instance.RefreshFiles();
            instance.window = new Rect(510, 45, Mathf.Min(940, Screen.width - 520), Mathf.Min(700, Screen.height - 60));
        }
        public void Dismiss() { Close(); }
        Rect window = new Rect(60, 40, 940, 660);
        Tool tool = Tool.Brush;
        ShapeKind shape = ShapeKind.Rectangle;
        FillMode fillMode = FillMode.Outline;
        float size = 8f, hardness = 0.8f, opacity = 1f;
        int tolerance;
        Color primary = new Color(0.1f, 0.1f, 0.1f, 1f), secondary = Color.white;
        bool editSecondary;
        string hex = "1A1A1A";
        bool mirrorX, mirrorY, grid;
        Vector2 sideScroll, listScroll;
        string exportName = "my-decal";
        string[] files = new string[0];
        string status = "";
        Texture2D checker, white;
        readonly List<Snap> undo = new List<Snap>(), redo = new List<Snap>();
        System.Random rnd = new System.Random();

        Rgba[] px;
        bool stroking, locked;
        int strokeButton;
        P2 startP, lastP;
        Rgba[] baseline;

        // selection (pixel coordinates, origin bottom-left)
        bool hasSel, floating, definingSel, movingSel;
        int selX, selY, selW, selH, selStartX, selStartY, grabDX, grabDY;
        Rgba[] floatBuf;
        Rgba[] liftBase;

        void Begin()
        {
            standalone = null; underlay = null; foreground = null; canvasOpacity = 1; canvasTitle = null; changed = null; zoom = 1; pan = Vector2.zero;
            undo.Clear(); redo.Clear();
            stroking = false; hasSel = floating = false;
            px = FromColor32(Canvas.GetPixels32());
            RefreshFiles();
            enabled = true;
        }

        static string DrawingsDir
        {
            get { return Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), Path.Combine("LiveryStudio", "Drawings")); }
        }

        void RefreshFiles()
        {
            try
            {
                Directory.CreateDirectory(DrawingsDir);
                files = Directory.GetFiles(DrawingsDir, "*.png");
                Array.Sort(files);
            }
            catch (Exception e) { files = new string[0]; status = e.Message; }
        }

        void Awake()
        {
            checker = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            checker.SetPixels32(new[] { new Color32(70, 70, 70, 255), new Color32(110, 110, 110, 255), new Color32(110, 110, 110, 255), new Color32(70, 70, 70, 255) });
            checker.Apply(false);
            white = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            white.SetPixel(0, 0, Color.white);
            white.Apply(false);
        }

        void OnDestroy()
        {
            Unlock();
            if (checker != null) Destroy(checker);
            if (white != null) Destroy(white);
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (requestClose) { Close(); return; }
            if (!HighLogic.LoadedSceneIsEditor || Canvas == null) { Close(); return; }
            // Keep the editor from reacting to the mouse while it is over the window.
            bool over = window.Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
            if (over && !locked) { InputLockManager.SetControlLock(ControlTypes.EDITOR_LOCK, LockId); locked = true; }
            else if (!over && locked && !stroking) Unlock();
        }

        void Unlock()
        {
            if (locked) { InputLockManager.RemoveControlLock(LockId); locked = false; }
        }

        void Close()
        {
            if (closing) return; closing = true; if (instance == this) instance = null;
            if (Canvas != null) { Drop(); Commit(); }
            Unlock();
            Destroy(gameObject);
        }

        void OnGUI()
        {
            if (Canvas == null) return;
            GUI.skin = HighLogic.Skin;
            window.width = Mathf.Clamp(window.width, 760, Mathf.Max(760, Screen.width - 20));
            window.height = Mathf.Clamp(window.height, 570, Mathf.Max(570, Screen.height - 20));
            window.x = Mathf.Clamp(window.x, 0, Mathf.Max(0, Screen.width - window.width));
            window.y = Mathf.Clamp(window.y, 0, Mathf.Max(0, Screen.height - window.height));
            window = GUI.Window(731991, window, Draw, underlay == null ? "Livery paint" : string.IsNullOrEmpty(canvasTitle) ? "Livery canvas - paint on the aircraft" : "Paint layer: " + canvasTitle);
        }

        int CW { get { return Canvas.width; } }
        int CH { get { return Canvas.height; } }

        // ---- layout ----

        void Draw(int id)
        {
            GUILayout.BeginArea(new Rect(10, 24, window.width - 20, 84));
            GUILayout.BeginHorizontal();
            var tools = new GUIContent[ToolNames.Length];
            string[] tips = { "Brush (B)", "Pencil (P)", "Spray (S)", "Eraser (E)", "Fill (G)", "Picker (I)", "Select (M)" };
            for (int i = 0; i < tools.Length; i++) tools[i] = new GUIContent(ToolNames[i], tips[i]);
            int chosen = GUILayout.SelectionGrid(tool == Tool.Shape ? -1 : (int)tool, tools, 7, GUILayout.Height(26));
            if (chosen >= 0 && chosen != (int)tool) SetTool((Tool)chosen);
            if (GUILayout.Button(new GUIContent("Undo", "Undo (Ctrl+Z)"), GUILayout.Width(58))) Undo();
            if (GUILayout.Button("Redo", GUILayout.Width(58))) Redo();
            if (GUILayout.Button("Close", GUILayout.Width(60))) requestClose = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Size " + size.ToString("0"), "Brush diameter in pixels ([ / ])"), GUILayout.Width(70));
            size = GUILayout.HorizontalSlider(size, 1, 128, GUILayout.Width(145));
            if (SwatchButton(primary, !editSecondary, "Primary")) { editSecondary = false; hex = ColorUtility.ToHtmlStringRGB(primary); }
            if (SwatchButton(secondary, editSecondary, "Secondary")) { editSecondary = true; hex = ColorUtility.ToHtmlStringRGB(secondary); }
            if (GUILayout.Button("Fit", GUILayout.Width(45))) { zoom = 1; pan = Vector2.zero; }
            GUILayout.Label((zoom * 100).ToString("0") + "%", GUILayout.Width(52));
            GUILayout.EndHorizontal(); GUILayout.EndArea();
            float side = 265;
            viewport = new Rect(12, 110, window.width - side - 32, window.height - 166);
            float scale = Mathf.Min(viewport.width / CW, viewport.height / CH) * zoom;
            imageRect = new Rect(viewport.x + (viewport.width - CW * scale) / 2 + pan.x, viewport.y + (viewport.height - CH * scale) / 2 + pan.y, CW * scale, CH * scale);
            Navigation(imageRect);
            GUI.BeginGroup(viewport);
            Rect img = new Rect(imageRect.x - viewport.x, imageRect.y - viewport.y, imageRect.width, imageRect.height);
            if (Event.current.type == EventType.Repaint)
            {
                GUI.DrawTextureWithTexCoords(img, plain ? white : checker, new Rect(0, 0, CW / 8f, CH / 8f));
                if (underlay != null) GUI.DrawTexture(img, underlay, ScaleMode.StretchToFill);
                Color canvasColor = GUI.color; GUI.color = new Color(canvasColor.r, canvasColor.g, canvasColor.b, canvasColor.a * canvasOpacity);
                GUI.DrawTexture(img, Canvas, ScaleMode.StretchToFill, true); GUI.color = canvasColor;
                if (foreground != null) GUI.DrawTexture(img, foreground, ScaleMode.StretchToFill, true);
                if (grid) DrawGrid(img, scale);
                if (hasSel) DrawSelection(img, scale);
                DrawCursor(img, scale);
                Color before = GUI.color; GUI.color = primary;
                GUI.DrawTexture(new Rect(8, 8, 28, 18), white); GUI.color = before;
                GUI.Label(new Rect(42, 5, 165, 25), "#" + ColorUtility.ToHtmlStringRGBA(primary));
            }
            GUI.EndGroup();
            if (viewport.Contains(Event.current.mousePosition) || stroking) HandleMouse(imageRect);
            if (window.Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y))) HandleKeys();
            GUILayout.BeginArea(new Rect(window.width - side - 10, 110, side, window.height - 150));
            sideScroll = GUILayout.BeginScrollView(sideScroll);
            Sidebar(); GUILayout.EndScrollView(); GUILayout.EndArea();
            Vector2 mouse = Event.current.mousePosition;
            string pixel = "";
            if (viewport.Contains(mouse) && imageRect.Contains(mouse))
            {
                P2 pos = ToPixel(imageRect, mouse); int x = Mathf.Clamp((int)pos.x, 0, CW - 1), y = Mathf.Clamp((int)pos.y, 0, CH - 1);
                Rgba c = px[y * CW + x]; pixel = "  x " + x + " y " + y + " RGBA " + c.r + "," + c.g + "," + c.b + "," + c.a;
            }
            GUI.Label(new Rect(12, window.height - 50, window.width - 28, 24), CW + " x " + CH + pixel + "  " + status);
            GUI.Label(new Rect(12, window.height - 28, window.width - 35, 23), "Wheel: zoom | Middle drag: pan | Shift: constrain | B E G I | [ ] size | Ctrl+Z undo");
            Rect grip = new Rect(window.width - 22, window.height - 22, 20, 20); GUI.Label(grip, "//");
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && grip.Contains(e.mousePosition)) { resizing = true; resizeStart = GUIUtility.GUIToScreenPoint(e.mousePosition); originalSize = window.size; e.Use(); }
            if (resizing && e.type == EventType.MouseDrag) { window.size = originalSize + GUIUtility.GUIToScreenPoint(e.mousePosition) - resizeStart; e.Use(); }
            if (e.type == EventType.MouseUp) resizing = false;
            if (!string.IsNullOrEmpty(GUI.tooltip)) GUI.Label(new Rect(12, window.height - 74, 420, 24), GUI.tooltip);
            GUI.DragWindow(new Rect(0, 0, window.width, 22));
        }

        void Navigation(Rect img)
        {
            Event e = Event.current;
            if (e.type == EventType.ScrollWheel && viewport.Contains(e.mousePosition))
            {
                float old = zoom; zoom = Mathf.Clamp(zoom * Mathf.Pow(1.15f, -e.delta.y), 0.25f, 12);
                Vector2 centre = viewport.center;
                pan = e.mousePosition - centre - (e.mousePosition - centre - pan) * (zoom / old); e.Use();
            }
            if (e.type == EventType.MouseDown && e.button == 2 && viewport.Contains(e.mousePosition)) { panning = true; e.Use(); }
            else if (e.type == EventType.MouseDrag && panning) { pan += e.delta; e.Use(); }
            else if (e.type == EventType.MouseUp && e.button == 2) { panning = false; e.Use(); }
        }

        void DrawCursor(Rect img, float scale)
        {
            Vector2 p = Event.current.mousePosition;
            if (!img.Contains(p)) return;
            float radius = (tool == Tool.Spray ? size * 1.5f : tool == Tool.Pencil ? 1 : size) * scale * 0.5f;
            if (tool == Tool.Pencil || tool == Tool.Fill || tool == Tool.Picker || tool == Tool.Select)
            {
                OverlayLine(p + Vector2.left * 7, p + Vector2.right * 7, Color.white);
                OverlayLine(p + Vector2.up * 7, p + Vector2.down * 7, Color.white); return;
            }
            for (int i = 0; i < 64; i++)
            {
                float a = i * Mathf.PI / 32, b = (i + 1) * Mathf.PI / 32;
                OverlayLine(p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, p + new Vector2(Mathf.Cos(b), Mathf.Sin(b)) * radius, Color.white);
            }
        }
        void OverlayLine(Vector2 a, Vector2 b, Color color)
        {
            Matrix4x4 matrix = GUI.matrix; Color previous = GUI.color;
            GUI.color = Color.black; Vector2 delta = b - a;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - 1, delta.magnitude, 3), white);
            GUI.color = color; GUI.DrawTexture(new Rect(a.x, a.y, delta.magnitude, 1), white);
            GUI.matrix = matrix; GUI.color = previous;
        }

        void Sidebar()
        {
            GUILayout.Label("Shapes");
            int s = GUILayout.SelectionGrid(tool == Tool.Shape ? (int)shape : -1, ShapeNames, 4);
            if (s >= 0 && (tool != Tool.Shape || s != (int)shape)) { SetTool(Tool.Shape); shape = (ShapeKind)s; }

            GUILayout.Space(2);
            GUILayout.Label((tool == Tool.Shape || tool == Tool.Brush || tool == Tool.Spray || tool == Tool.Eraser ? "Size / outline width " : "Size ") + size.ToString("0"));
            size = GUILayout.HorizontalSlider(size, 1f, Mathf.Max(64f, CW / 8f));
            if (tool == Tool.Brush || tool == Tool.Eraser)
            {
                GUILayout.Label("Hardness " + hardness.ToString("0.00"));
                hardness = GUILayout.HorizontalSlider(hardness, 0f, 1f);
            }
            if (tool == Tool.Fill)
            {
                GUILayout.Label("Tolerance " + tolerance);
                tolerance = Mathf.RoundToInt(GUILayout.HorizontalSlider(tolerance, 0, 300));
            }
            GUILayout.Label("Opacity " + opacity.ToString("0.00"));
            opacity = GUILayout.HorizontalSlider(opacity, 0.02f, 1f);
            if (tool == Tool.Shape && shape != ShapeKind.Line)
            {
                GUILayout.Label("Shape style");
                fillMode = (FillMode)GUILayout.SelectionGrid((int)fillMode, FillNames, 3);
            }
            if (tool == Tool.Brush || tool == Tool.Pencil || tool == Tool.Spray || tool == Tool.Eraser)
            {
                mirrorX = GUILayout.Toggle(mirrorX, "Mirror left-right");
                mirrorY = GUILayout.Toggle(mirrorY, "Mirror top-bottom");
            }
            grid = GUILayout.Toggle(grid, "Grid");
            plain = GUILayout.Toggle(plain, "Plain background");
            tiled = GUILayout.Toggle(tiled, "Tiled preview");
            if (tiled)
            {
                Rect preview = GUILayoutUtility.GetRect(160, 105);
                GUI.DrawTextureWithTexCoords(preview, checker, new Rect(0, 0, 10, 7));
                for (int row = 0; row < 2; row++) for (int column = 0; column < 2; column++)
                    GUI.DrawTexture(new Rect(preview.x + column * preview.width / 2, preview.y + row * preview.height / 2, preview.width / 2, preview.height / 2), Canvas);
            }

            GUILayout.Space(4);
            Colours();

            GUILayout.Space(4);
            GUILayout.Label("Edit");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Undo")) Undo();
            if (GUILayout.Button("Redo")) Redo();
            if (GUILayout.Button("Clear")) { Drop(); PushUndo(); FillAll(Rgba.Clear); Commit(); }
            if (GUILayout.Button("Fill all")) { Drop(); PushUndo(); FillAll(ToRgba(primary)); Commit(); }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Flip H")) Transform(0);
            if (GUILayout.Button("Flip V")) Transform(1);
            if (GUILayout.Button("Rot L")) Transform(2);
            if (GUILayout.Button("Rot R")) Transform(3);
            if (GUILayout.Button("Invert")) Transform(4);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Copy")) CopySel(false);
            if (GUILayout.Button("Cut")) CopySel(true);
            if (GUILayout.Button("Paste")) Paste();
            if (GUILayout.Button("Delete")) DeleteSel();
            GUILayout.EndHorizontal();

            GUILayout.Label("Canvas size");
            GUILayout.BeginHorizontal();
            foreach (int n in new[] { 64, 128, 256, 512, 1024 })
                if (GUILayout.Button(n.ToString())) Resize(n);
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            GUILayout.Label("Save as PNG");
            GUILayout.BeginHorizontal();
            exportName = GUILayout.TextField(exportName, 40);
            if (GUILayout.Button("Save", GUILayout.Width(50))) Export();
            GUILayout.EndHorizontal();
            GUILayout.Label("File: saved drawings");
            listScroll = GUILayout.BeginScrollView(listScroll, GUILayout.Height(80));
            foreach (var f in files)
                if (GUILayout.Button(Path.GetFileNameWithoutExtension(f))) Import(f);
            GUILayout.EndScrollView();
            if (GUILayout.Button("Refresh list")) RefreshFiles();
            if (GUILayout.Button("Close")) Close();
        }

        void SetTool(Tool t)
        {
            if (tool == Tool.Select && t != Tool.Select) { Drop(); hasSel = false; }
            tool = t;
        }

        static readonly Color[] Swatches =
        {
            Color.black, Color.white, new Color(0.5f, 0.5f, 0.5f), new Color(0.8f, 0.1f, 0.1f),
            new Color(0.95f, 0.5f, 0.1f), new Color(0.95f, 0.85f, 0.2f), new Color(0.2f, 0.6f, 0.2f), new Color(0.1f, 0.5f, 0.8f),
            new Color(0.1f, 0.2f, 0.6f), new Color(0.5f, 0.2f, 0.6f), new Color(0.35f, 0.22f, 0.1f), new Color(0.75f, 0.75f, 0.65f),
        };

        void Colours()
        {
            GUILayout.Label("Colour (click a swatch to edit it)");
            GUILayout.BeginHorizontal();
            if (SwatchButton(primary, !editSecondary, "Primary")) { editSecondary = false; hex = ColorUtility.ToHtmlStringRGB(primary); }
            if (SwatchButton(secondary, editSecondary, "Secondary")) { editSecondary = true; hex = ColorUtility.ToHtmlStringRGB(secondary); }
            if (GUILayout.Button("Swap", GUILayout.Width(50))) { Color tmp = primary; primary = secondary; secondary = tmp; hex = ColorUtility.ToHtmlStringRGB(editSecondary ? secondary : primary); }
            GUILayout.EndHorizontal();

            Color c = editSecondary ? secondary : primary;
            bool changed = false;
            changed |= Slider("R", ref c.r);
            changed |= Slider("G", ref c.g);
            changed |= Slider("B", ref c.b);
            changed |= Slider("A", ref c.a);
            GUILayout.BeginHorizontal();
            string newHex = GUILayout.TextField(hex, 6, GUILayout.Width(85));
            if (newHex != hex)
            {
                hex = newHex;
                Color parsed;
                if (hex.Length == 6 && ColorUtility.TryParseHtmlString("#" + hex, out parsed)) { c = new Color(parsed.r, parsed.g, parsed.b, c.a); changed = true; }
            }
            if (GUILayout.Button("Transparent")) { c.a = 0f; changed = true; }
            GUILayout.EndHorizontal();
            if (changed)
            {
                if (editSecondary) secondary = c; else primary = c;
                if (newHex == hex) hex = ColorUtility.ToHtmlStringRGB(c);
            }
            Palette();
        }

        static bool SwatchButton(Color c, bool selected, string label)
        {
            Color prev = GUI.backgroundColor;
            GUI.backgroundColor = new Color(c.r, c.g, c.b, 1f);
            bool clicked = GUILayout.Button((selected ? "> " : "") + label + (c.a < 0.99f ? " (" + Mathf.RoundToInt(c.a * 100) + "%)" : ""), GUILayout.Height(24));
            GUI.backgroundColor = prev;
            return clicked;
        }

        void Palette()
        {
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Swatches.Length; i++)
            {
                Color prev = GUI.backgroundColor; GUI.backgroundColor = Swatches[i];
                if (GUILayout.Button("", GUILayout.Width(26), GUILayout.Height(18)))
                {
                    Color keep = editSecondary ? secondary : primary;
                    Color n = new Color(Swatches[i].r, Swatches[i].g, Swatches[i].b, Mathf.Max(keep.a, 0.02f));
                    if (editSecondary) secondary = n; else primary = n;
                    hex = ColorUtility.ToHtmlStringRGB(n);
                }
                GUI.backgroundColor = prev;
                if (i == 5) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            }
            GUILayout.EndHorizontal();
        }

        static bool Slider(string label, ref float v)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(14));
            float n = GUILayout.HorizontalSlider(v, 0f, 1f);
            GUILayout.EndHorizontal();
            bool c = !Mathf.Approximately(n, v);
            v = n;
            return c;
        }

        // ---- overlays ----

        void DrawGrid(Rect img, float scale)
        {
            int step = CW <= 64 ? 1 : Mathf.Max(4, CW / 32);
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, step == 1 ? 0.12f : 0.2f);
            for (int x = 0; x <= CW; x += step) GUI.DrawTexture(new Rect(img.x + x * scale, img.y, 1, img.height), white);
            for (int y = 0; y <= CH; y += step) GUI.DrawTexture(new Rect(img.x, img.y + y * scale, img.width, 1), white);
            GUI.color = prev;
        }

        void DrawSelection(Rect img, float scale)
        {
            float x = img.x + selX * scale, y = img.y + (CH - selY - selH) * scale, w = selW * scale, h = selH * scale;
            Color prev = GUI.color;
            GUI.color = new Color(0.2f, 0.9f, 1f, 1f);
            GUI.DrawTexture(new Rect(x, y, w, 1), white);
            GUI.DrawTexture(new Rect(x, y + h - 1, w, 1), white);
            GUI.DrawTexture(new Rect(x, y, 1, h), white);
            GUI.DrawTexture(new Rect(x + w - 1, y, 1, h), white);
            GUI.color = prev;
        }

        // ---- input ----

        void HandleKeys()
        {
            Event e = Event.current;
            if (e.type != EventType.KeyDown || GUIUtility.keyboardControl != 0) return;
            if (!e.control && !e.command)
            {
                Tool next = tool;
                if (e.keyCode == KeyCode.B) next = Tool.Brush;
                else if (e.keyCode == KeyCode.P) next = Tool.Pencil;
                else if (e.keyCode == KeyCode.S) next = Tool.Spray;
                else if (e.keyCode == KeyCode.E) next = Tool.Eraser;
                else if (e.keyCode == KeyCode.G) next = Tool.Fill;
                else if (e.keyCode == KeyCode.I) next = Tool.Picker;
                else if (e.keyCode == KeyCode.M) next = Tool.Select;
                else if (e.keyCode == KeyCode.LeftBracket) { size = Mathf.Max(1, size / 1.2f); e.Use(); }
                else if (e.keyCode == KeyCode.RightBracket) { size = Mathf.Min(128, size * 1.2f); e.Use(); }
                if (next != tool) { SetTool(next); e.Use(); }
            }
            bool ctrl = e.control || e.command;
            if (ctrl && e.keyCode == KeyCode.Z) { Undo(); e.Use(); }
            else if (ctrl && e.keyCode == KeyCode.Y) { Redo(); e.Use(); }
            else if (ctrl && e.keyCode == KeyCode.C) { CopySel(false); e.Use(); }
            else if (ctrl && e.keyCode == KeyCode.X) { CopySel(true); e.Use(); }
            else if (ctrl && e.keyCode == KeyCode.V) { Paste(); e.Use(); }
            else if (e.keyCode == KeyCode.Delete && hasSel) { DeleteSel(); e.Use(); }
        }

        void HandleMouse(Rect img)
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && (e.button == 0 || e.button == 1) && img.Contains(e.mousePosition))
            {
                MouseDown(e.button, ToPixel(img, e.mousePosition), e.shift);
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && stroking)
            {
                MouseDrag(ToPixel(img, e.mousePosition), e.shift);
                e.Use();
            }
            else if (e.type == EventType.MouseUp && stroking)
            {
                MouseUp(ToPixel(img, e.mousePosition), e.shift);
                e.Use();
            }
        }

        P2 ToPixel(Rect img, Vector2 mouse)
        {
            float u = Mathf.Clamp01((mouse.x - img.x) / img.width);
            float v = 1f - Mathf.Clamp01((mouse.y - img.y) / img.height);
            return new P2(u * CW, v * CH);
        }

        void MouseDown(int button, P2 p, bool shift)
        {
            strokeButton = button;
            Rgba main = ToRgba(button == 0 ? primary : secondary);
            switch (tool)
            {
                case Tool.Picker:
                    {
                        Rgba c = px[Mathf.Clamp((int)p.y, 0, CH - 1) * CW + Mathf.Clamp((int)p.x, 0, CW - 1)];
                        Color picked = new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
                        if (button == 0) primary = picked; else secondary = picked;
                        editSecondary = button == 1;
                        hex = ColorUtility.ToHtmlStringRGB(picked);
                        return;
                    }
                case Tool.Fill:
                    Drop(); PushUndo();
                    Raster.FloodFill(px, CW, CH, (int)p.x, (int)p.y, main, tolerance);
                    Commit();
                    return;
                case Tool.Select:
                    SelectDown(p);
                    stroking = true;
                    return;
            }
            Drop();
            PushUndo();
            stroking = true;
            lastP = p; startP = p;
            if (tool == Tool.Shape) { baseline = (Rgba[])px.Clone(); return; }
            Stamp(p, main);
            Flush();
        }

        void MouseDrag(P2 p, bool shift)
        {
            Rgba main = ToRgba(strokeButton == 0 ? primary : secondary);
            if (tool == Tool.Select) { SelectDrag(p); return; }
            if (tool == Tool.Shape)
            {
                Array.Copy(baseline, px, px.Length);
                RenderShape(p, shift);
                Flush();
                return;
            }
            float dist = (float)Math.Sqrt((p.x - lastP.x) * (p.x - lastP.x) + (p.y - lastP.y) * (p.y - lastP.y));
            int steps = Mathf.Max(1, Mathf.CeilToInt(dist / Mathf.Max(1f, (tool == Tool.Pencil ? 1f : size) * 0.25f)));
            for (int i = 1; i <= steps; i++) Stamp(new P2(lastP.x + (p.x - lastP.x) * i / steps, lastP.y + (p.y - lastP.y) * i / steps), main);
            lastP = p;
            Flush();
        }

        void MouseUp(P2 p, bool shift)
        {
            stroking = false;
            if (tool == Tool.Select) { SelectUp(); return; }
            if (tool == Tool.Shape)
            {
                Array.Copy(baseline, px, px.Length);
                RenderShape(p, shift);
            }
            Commit();
        }

        void RenderShape(P2 p, bool constrain)
        {
            Rgba line = ToRgba(strokeButton == 0 ? primary : secondary);
            Rgba other = ToRgba(strokeButton == 0 ? secondary : primary);
            bool outline = fillMode != FillMode.Filled, fill = fillMode != FillMode.Outline;
            Rgba fillColour = fillMode == FillMode.Filled ? line : other;
            Raster.DrawShape(px, CW, CH, shape, startP, p, constrain, size, line, fillColour, outline, fill, opacity);
        }

        void Stamp(P2 p, Rgba main)
        {
            StampAt(p.x, p.y, main);
            if (mirrorX) StampAt(CW - p.x, p.y, main);
            if (mirrorY) StampAt(p.x, CH - p.y, main);
            if (mirrorX && mirrorY) StampAt(CW - p.x, CH - p.y, main);
        }

        void StampAt(float x, float y, Rgba main)
        {
            switch (tool)
            {
                case Tool.Pencil: Raster.Stamp(px, CW, CH, x, y, 1f, 1f, main, opacity, false); break;
                case Tool.Spray: Raster.Spray(px, CW, CH, x, y, size * 1.5f, main, opacity * 0.6f, rnd); break;
                case Tool.Eraser: Raster.Stamp(px, CW, CH, x, y, size, hardness, main, opacity, true); break;
                default: Raster.Stamp(px, CW, CH, x, y, size, hardness, main, opacity, false); break;
            }
        }

        // ---- selection ----

        void SelectDown(P2 p)
        {
            int x = Mathf.Clamp((int)p.x, 0, CW - 1), y = Mathf.Clamp((int)p.y, 0, CH - 1);
            if (hasSel && x >= selX && x < selX + selW && y >= selY && y < selY + selH)
            {
                if (!floating)
                {
                    PushUndo();
                    floatBuf = Raster.CopyRect(px, CW, selX, selY, selW, selH);
                    ClearRect(selX, selY, selW, selH);
                    liftBase = (Rgba[])px.Clone();
                    floating = true;
                }
                movingSel = true; definingSel = false;
                grabDX = x - selX; grabDY = y - selY;
                return;
            }
            Drop();
            hasSel = false; movingSel = false; definingSel = true;
            selStartX = x; selStartY = y;
            selX = x; selY = y; selW = 1; selH = 1;
            hasSel = true;
        }

        void SelectDrag(P2 p)
        {
            int x = Mathf.Clamp((int)p.x, 0, CW - 1), y = Mathf.Clamp((int)p.y, 0, CH - 1);
            if (definingSel)
            {
                selX = Math.Min(selStartX, x); selY = Math.Min(selStartY, y);
                selW = Math.Abs(x - selStartX) + 1; selH = Math.Abs(y - selStartY) + 1;
            }
            else if (movingSel)
            {
                selX = x - grabDX; selY = y - grabDY;
                RenderFloating();
                Flush();
            }
        }

        void SelectUp()
        {
            if (definingSel && selW < 2 && selH < 2) hasSel = false;
            definingSel = false;
            if (movingSel) { movingSel = false; Commit(); }
        }

        void RenderFloating()
        {
            Array.Copy(liftBase, px, px.Length);
            Raster.PasteRect(px, CW, CH, floatBuf, selW, selH, selX, selY);
        }

        // Make the floating selection part of the picture.
        void Drop()
        {
            if (floating) { floating = false; floatBuf = null; liftBase = null; }
        }

        void ClearRect(int x0, int y0, int w, int h)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    if (x >= 0 && y >= 0 && x < CW && y < CH) px[y * CW + x] = Rgba.Clear;
        }

        void CopySel(bool cut)
        {
            if (!hasSel) { status = "select an area first"; return; }
            if (floating) { clipboard = (Rgba[])floatBuf.Clone(); clipW = selW; clipH = selH; }
            else
            {
                int w = Math.Min(selW, CW - selX), h = Math.Min(selH, CH - selY);
                clipboard = Raster.CopyRect(px, CW, selX, selY, w, h); clipW = w; clipH = h;
            }
            if (cut) DeleteSel();
        }

        void Paste()
        {
            if (clipboard == null) { status = "nothing copied"; return; }
            Drop();
            PushUndo();
            tool = Tool.Select;
            liftBase = (Rgba[])px.Clone();
            floatBuf = (Rgba[])clipboard.Clone();
            selW = clipW; selH = clipH; selX = 0; selY = Math.Max(0, CH - clipH);
            floating = true; hasSel = true;
            RenderFloating();
            Commit();
        }

        void DeleteSel()
        {
            if (!hasSel) return;
            PushUndo();
            if (floating) { Array.Copy(liftBase, px, px.Length); Drop(); }
            else ClearRect(selX, selY, selW, selH);
            hasSel = false;
            Commit();
        }

        // ---- canvas operations ----

        void FillAll(Rgba c)
        {
            for (int i = 0; i < px.Length; i++) px[i] = c;
        }

        void Transform(int kind)
        {
            Drop(); hasSel = false;
            PushUndo();
            int w = CW, h = CH;
            switch (kind)
            {
                case 0: px = Raster.FlipHorizontal(px, w, h); break;
                case 1: px = Raster.FlipVertical(px, w, h); break;
                case 2: px = Raster.Rotate90(px, w, h, false); Replace(h, w); return;
                case 3: px = Raster.Rotate90(px, w, h, true); Replace(h, w); return;
                case 4: Raster.Invert(px); break;
            }
            Commit();
        }

        void Resize(int n)
        {
            if (CW == n && CH == n) return;
            Drop(); hasSel = false;
            PushUndo();
            px = Raster.Resample(px, CW, CH, n, n);
            Replace(n, n);
            status = "resized";
        }

        // New dimensions: rebuild the module's texture.
        void Replace(int w, int h)
        {
            { standalone.Resize(w, h); standalone.SetPixels32(ToColor32(px)); standalone.Apply(); if (changed != null) changed(standalone); }
        }

        // ---- undo ----

        void PushUndo()
        {
            undo.Add(new Snap { w = CW, h = CH, px = (Rgba[])px.Clone() });
            int cap = Mathf.Clamp(24 * 65536 / (CW * CH), 4, 24);
            while (undo.Count > cap) undo.RemoveAt(0);
            redo.Clear();
        }

        void Undo()
        {
            if (undo.Count == 0) return;
            Drop(); hasSel = false;
            redo.Add(new Snap { w = CW, h = CH, px = (Rgba[])px.Clone() });
            Restore(undo[undo.Count - 1]);
            undo.RemoveAt(undo.Count - 1);
        }

        void Redo()
        {
            if (redo.Count == 0) return;
            Drop(); hasSel = false;
            undo.Add(new Snap { w = CW, h = CH, px = (Rgba[])px.Clone() });
            Restore(redo[redo.Count - 1]);
            redo.RemoveAt(redo.Count - 1);
        }

        void Restore(Snap s)
        {
            px = (Rgba[])s.px.Clone();
            if (s.w != CW || s.h != CH) Replace(s.w, s.h);
            else Commit();
        }

        // ---- texture sync ----

        // Write pixels to the live texture (and symmetric copies).
        void Flush()
        {
            Canvas.SetPixels32(ToColor32(px));
            Canvas.Apply(false);
        }

        void Commit()
        {
            Flush();
            if (changed != null) changed(standalone);
        }

        static Rgba ToRgba(Color c)
        {
            return new Rgba((byte)Mathf.RoundToInt(c.r * 255f), (byte)Mathf.RoundToInt(c.g * 255f), (byte)Mathf.RoundToInt(c.b * 255f), (byte)Mathf.RoundToInt(c.a * 255f));
        }

        static Color32[] ToColor32(Rgba[] src)
        {
            var o = new Color32[src.Length];
            for (int i = 0; i < src.Length; i++) o[i] = new Color32(src[i].r, src[i].g, src[i].b, src[i].a);
            return o;
        }

        static Rgba[] FromColor32(Color32[] src)
        {
            var o = new Rgba[src.Length];
            for (int i = 0; i < src.Length; i++) o[i] = new Rgba(src[i].r, src[i].g, src[i].b, src[i].a);
            return o;
        }

        // ---- files ----

        void Export()
        {
            try
            {
                Directory.CreateDirectory(DrawingsDir);
                string name = string.Concat(exportName.Split(Path.GetInvalidFileNameChars()));
                if (name.Length == 0) name = "decal";
                File.WriteAllBytes(Path.Combine(DrawingsDir, name + ".png"), ImageConversion.EncodeToPNG(Canvas));
                status = "saved " + name + ".png";
                RefreshFiles();
            }
            catch (Exception e) { status = e.Message; }
        }

        void Import(string path)
        {
            try
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!PaintKit.LoadPng(t, File.ReadAllBytes(path))) { status = "not a PNG"; Destroy(t); return; }
                int w = Mathf.Clamp(t.width, PaintKit.MinSize, PaintKit.MaxSize);
                int h = Mathf.Clamp(t.height, PaintKit.MinSize, PaintKit.MaxSize);
                Rgba[] src = FromColor32(t.GetPixels32());
                int sw = t.width, sh = t.height;
                Destroy(t);
                Drop(); hasSel = false;
                PushUndo();
                px = Raster.Resample(src, sw, sh, w, h);
                Replace(w, h);
                status = "loaded " + Path.GetFileNameWithoutExtension(path);
            }
            catch (Exception e) { status = e.Message; }
        }
    }
}
