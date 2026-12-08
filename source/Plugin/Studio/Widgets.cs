using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace LiveryStudio
{
    // Immediate-mode controls with explicit rectangles. They track their own mouse state, so menus and dialogs can block what is underneath.
    sealed class Widgets
    {
        // Set by the shell once per OnGUI, in design units.
        public Vector2 TopMouse; public Rect Popup; public bool PopupOpen, Modal, Overlay;
        Rect clip; bool clipped;

        static EventType Kind(Event e) { return e.type; }

        public string ActiveDrag; float scrubX; string editKey, editText = ""; bool editFocus;
        public string Tip = ""; string shownTip = ""; float tipSince;

        public bool Editing { get { return editKey != null; } }
        bool editDrawn, editLeft; Rect editArea; // top-level coordinates
        public void PointerDown(Vector2 at) { if (editKey != null && !editArea.Contains(at)) editLeft = true; }
        public void EndFrame() { if (editKey != null && !editDrawn) editKey = null; editDrawn = false; }
        public void CancelEdit() { editKey = null; }

        // ---------- textures and styles ----------
        static readonly Dictionary<int, Texture2D> solids = new Dictionary<int, Texture2D>(), art = new Dictionary<int, Texture2D>();
        static readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();
        static GUIStyle field, area;

        public static Color C(Rgba c) { return new Color32(c.r, c.g, c.b, c.a); }
        public static Rect R(Box2 b) { return new Rect(b.x, b.y, b.w, b.h); }

        static Texture2D Solid(Color32 c)
        {
            int key = c.r | c.g << 8 | c.b << 16 | c.a << 24; Texture2D t;
            if (solids.TryGetValue(key, out t) && t != null) return t;
            t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave }; t.SetPixel(0, 0, c); t.Apply(); solids[key] = t; return t;
        }
        static Texture2D Art(int id, int px)
        {
            int key = id * 1024 + px; Texture2D t;
            if (art.TryGetValue(key, out t) && t != null) return t;
            var cover = id < 1000 ? IconArt.Render((Icon)id, px) : IconArt.Shape(id - 1000, px);
            t = new Texture2D(px, px, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[px * px];
            for (int y = 0; y < px; y++) for (int x = 0; x < px; x++) pixels[(px - 1 - y) * px + x] = new Color32(255, 255, 255, (byte)(cover[y * px + x] * 255));
            t.SetPixels32(pixels); t.Apply(); art[key] = t; return t;
        }

        public float PixelScale = 1;
        public void DrawIcon(Rect r, Icon icon, Color tint) { DrawArt(r, (int)icon, tint); }
        public void DrawShapeIcon(Rect r, int shape, Color tint) { DrawArt(r, 1000 + shape, tint); }
        void DrawArt(Rect r, int id, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            var saved = GUI.color; GUI.color = tint; GUI.DrawTexture(r, Art(id, Mathf.Clamp(Mathf.RoundToInt(r.width * PixelScale), 8, 96)), ScaleMode.StretchToFill, true); GUI.color = saved;
        }

        public static void Fill(Rect r, Color c) { if (Event.current.type == EventType.Repaint) { var saved = GUI.color; GUI.color = Color.white; GUI.DrawTexture(r, Solid(c), ScaleMode.StretchToFill, true); GUI.color = saved; } }
        public static void Fill(Rect r, Rgba c) { Fill(r, C(c)); }
        public static void Outline(Rect r, Color c, float w = 1) { Fill(new Rect(r.x, r.y, r.width, w), c); Fill(new Rect(r.x, r.yMax - w, r.width, w), c); Fill(new Rect(r.x, r.y, w, r.height), c); Fill(new Rect(r.xMax - w, r.y, w, r.height), c); }

        static GUIStyle Style(int size, bool bold, TextAnchor anchor, bool wrap)
        {
            int key = size * 100 + (int)anchor * 4 + (bold ? 2 : 0) + (wrap ? 1 : 0); GUIStyle s;
            if (styles.TryGetValue(key, out s)) return s;
            s = new GUIStyle { fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = anchor, wordWrap = wrap, clipping = TextClipping.Clip, richText = false };
            s.normal.textColor = Color.white; styles[key] = s; return s;
        }
        public static void Label(Rect r, string text, Rgba colour, int size = 13, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false)
        {
            var saved = GUI.contentColor; GUI.contentColor = C(colour); GUI.Label(r, text, Style(size, bold, anchor, wrap)); GUI.contentColor = saved;
        }
        public static void Label(Rect r, string text) { Label(r, text, Theme.Text); }
        public static void Dim(Rect r, string text) { Label(r, text, Theme.Dim); }
        public static float TextWidth(string text, int size = 13, bool bold = false) { return Style(size, bold, TextAnchor.MiddleLeft, false).CalcSize(new GUIContent(text)).x; }
        public static float TextHeight(string text, float width, int size = 13, bool bold = false) { return Style(size, bold, TextAnchor.UpperLeft, true).CalcHeight(new GUIContent(text), width); }

        static GUIStyle FieldStyle(bool multiline)
        {
            if (field != null) return multiline ? area : field;
            field = new GUIStyle { fontSize = 13, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, padding = new RectOffset(7, 5, 2, 2) };
            foreach (var state in new[] { field.normal, field.focused, field.hover, field.active }) { state.background = Solid(C(Theme.Input)); state.textColor = C(Theme.Text); }
            area = new GUIStyle(field) { alignment = TextAnchor.UpperLeft, wordWrap = true };
            return multiline ? area : field;
        }

        // ---------- input ----------
        // Limits hit testing to a scroll view's visible area (given in design units).
        public void Clip(Rect visible) { clip = visible; clipped = true; }
        public void Unclip() { clipped = false; }
        bool Blocked { get { if (Overlay) return false; if (Modal) return true; if (PopupOpen && Popup.Contains(TopMouse)) return true; return false; } }
        bool TextBlocked { get { return !Overlay && (Modal || PopupOpen); } }
        public bool Over(Rect r) { return r.Contains(Event.current.mousePosition) && !Blocked && (!clipped || clip.Contains(TopMouse)); }

        public bool Clicked(Rect r, bool enabled = true)
        {
            Event e = Event.current;
            if (!enabled || Kind(e) != EventType.MouseDown || e.button != 0 || !Over(r)) return false;
            e.Use(); return true;
        }
        public void Hint(Rect r, string tip) { if (!string.IsNullOrEmpty(tip) && Event.current.type == EventType.Repaint && Over(r)) Tip = tip; }

        // True on every event of a drag that began inside r.
        public bool Dragging(string key, Rect r, bool enabled = true)
        {
            Event e = Event.current;
            if (enabled && Kind(e) == EventType.MouseDown && e.button == 0 && Over(r)) { ActiveDrag = key; e.Use(); return true; }
            if (ActiveDrag == key && Kind(e) == EventType.MouseDrag) { e.Use(); return true; }
            return false;
        }

        public Vector2 Offset; // scroll views shift local coordinates by this much

        public bool IsDrag(Event e) { return Kind(e) == EventType.MouseDrag; }

        // ---------- buttons ----------
        public bool Button(Rect r, string label, string tip = null, bool on = false, bool enabled = true, Rgba? colour = null)
        {
            bool hover = enabled && Over(r);
            Fill(r, on ? Theme.Accent : colour ?? (hover ? Theme.Hover : Theme.Button));
            if (hover && colour.HasValue) Fill(r, new Color(1, 1, 1, .08f));
            Label(r, label, enabled ? Theme.Text : Theme.Dim, 13, false, TextAnchor.MiddleCenter);
            Hint(r, tip); return Clicked(r, enabled);
        }
        public bool IconButton(Rect r, Icon icon, string tip, bool on = false, bool enabled = true, bool group = false)
        {
            bool hover = enabled && Over(r);
            Fill(r, on ? Theme.Accent : hover ? Theme.Hover : Theme.Button);
            float s = Mathf.Min(r.width, r.height) - 8;
            DrawIcon(new Rect(r.center.x - s / 2, r.center.y - s / 2, s, s), icon, enabled ? C(Theme.Text) : C(Theme.Dim));
            if (group) for (int i = 0; i < 5; i++) Fill(new Rect(r.xMax - 2 - i, r.yMax - 7 + i, i, 1), C(Theme.Dim));
            Hint(r, tip); return Clicked(r, enabled);
        }
        public bool ShapeButton(Rect r, int shape, string tip, bool on)
        {
            Fill(r, on ? Theme.Accent : Over(r) ? Theme.Hover : Theme.Button);
            DrawShapeIcon(new Rect(r.x + 5, r.y + 5, r.width - 10, r.height - 10), shape, C(Theme.Text));
            Hint(r, tip); return Clicked(r);
        }
        public bool Check(Rect r, string label, bool value, string tip = null)
        {
            var box = new Rect(r.x, r.center.y - 8, 16, 16); Fill(box, value ? Theme.Accent : Theme.Input); Outline(box, C(Theme.Hover));
            if (value) Fill(new Rect(box.x + 4, box.y + 4, 8, 8), C(Theme.Text));
            Label(new Rect(r.x + 24, r.y, r.width - 24, r.height), label); Hint(r, tip);
            return Clicked(r) ? !value : value;
        }
        // A row of equal choices; returns the selected index.
        public int Segments(Rect r, string[] labels, int selected, string[] tips = null)
        {
            float w = r.width / labels.Length;
            for (int i = 0; i < labels.Length; i++) if (Button(new Rect(r.x + i * w, r.y, w - 2, r.height), labels[i], tips == null ? null : tips[i], i == selected)) selected = i;
            return selected;
        }
        public bool Swatch(Rect r, Color c, string tip, bool marked = false)
        {
            Fill(r, new Color(c.r, c.g, c.b, 1)); Outline(r, marked ? C(Theme.Accent) : Over(r) ? C(Theme.Text) : C(Theme.Border), marked ? 2 : 1);
            Hint(r, tip); return Clicked(r);
        }

        // ---------- sliders and fields ----------
        // Returns true while the user moves the track.
        public bool Track(string key, Rect r, ref float position)
        {
            var bar = new Rect(r.x, r.center.y - 2, r.width, 4);
            Fill(bar, Theme.Input); Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(position), 4), Theme.Accent);
            Fill(new Rect(r.x + r.width * Mathf.Clamp01(position) - 4, r.center.y - 7, 8, 14), Theme.Text);
            if (!Dragging(key, new Rect(r.x - 5, r.y, r.width + 10, r.height))) return false;
            position = Mathf.Clamp01((Event.current.mousePosition.x - r.x) / Mathf.Max(1, r.width)); return true;
        }

        public struct Range
        {
            public float Min, Max, Shown; public bool Log; public string Suffix, Format;
            public Range(float min, float max, string suffix = "", string format = "0.00", float shown = 1, bool log = false) { Min = min; Max = max; Suffix = suffix; Format = format; Shown = shown; Log = log; }
            public float ToTrack(float v) { return Mathf.Clamp01(Log ? Mathf.Log(Mathf.Max(v, Min) / Min) / Mathf.Log(Max / Min) : (v - Min) / (Max - Min)); }
            public float FromTrack(float t) { return Log ? Min * Mathf.Pow(Max / Min, t) : Mathf.Lerp(Min, Max, t); }
        }

        // Label (drag it to scrub), track and a box you can type into. The value only changes through one of those.
        static readonly Dictionary<string, string> NumberTips = new Dictionary<string, string>
        {
            { "metal", "How metallic the paint looks" }, { "spec", "Strength of the shine" }, { "gloss", "How sharp the shine is" },
            { "objWidth", "Width on the craft" }, { "objHeight", "Height on the craft" }, { "objAngle", "Turn it round" }, { "objOpacity", "How solid it is" },
            { "cropL", "Trim from the left" }, { "cropR", "Trim from the right" }, { "cropT", "Trim from the top" }, { "cropB", "Trim from the bottom" },
            { "shapeOutline", "Outline thickness" }, { "shapeOutlineBar", "Outline thickness" }, { "textOutline", "Outline thickness" },
            { "fontPx", "Sharpness of the lettering" }, { "spacing", "Gap between letters" }, { "lineSpacing", "Gap between lines" },
            { "fillDetail", "How finely Auto splits the surface" }, { "uiSize", "Scale the whole editor" },
            { "brushSize", "Brush width in metres" }, { "hardness", "Edge softness; lower is softer" }, { "opacity", "How solid the paint is" },
            { "dash", "Length of each dash" }, { "gap", "Space between dashes" }, { "tolerance", "How different a colour can be and still fill" },
            { "fade", "Opacity at the end of the gradient" }, { "fillOpacity", "How solid the fill is" },
            { "stampWidth", "Stamp width in metres" }, { "stampAngle", "Turn the stamp" }, { "stampOpacity", "How solid the stamp is" },
            { "maskSize", "Brush width in metres" }, { "magicRange", "How alike colours must be to match" },
            { "groupSize", "Resize the group" }, { "groupTurn", "Turn the group" }, { "sheetSize", "Resize this layer" },
            { "symmetryTurn", "Turn the mirror line" }, { "symmetryTilt", "Tilt the mirror line" },
            { "camoScale", "Pattern size. Each craft is scaled automatically; adjust to taste" },
            { "camoDensity", "How tightly the pattern is packed" },
            { "camoSeed", "Each number is a different arrangement" },
            { "pickTurn", "Turn the picked shape" }, { "pickSize", "Resize the picked shape" }
        };

        public bool Number(string key, Rect r, string label, ref float value, Range range, float labelWidth = 66, bool track = true)
        {
            bool changed = false; const float BoxWidth = 62;
            string numberTip; if (track && NumberTips.TryGetValue(key, out numberTip)) Hint(new Rect(r.x, r.y, r.width - BoxWidth, r.height), numberTip);
                        var labelRect = new Rect(r.x, r.y, labelWidth, r.height);
            if (labelWidth > 0)
            {
                Dim(labelRect, label);
                bool drag = IsDrag(Event.current);
                if (Dragging(key + ".scrub", labelRect))
                {
                    float delta = TopMouse.x - scrubX;
                    scrubX = TopMouse.x;
                    if (drag && delta != 0)
                    {
                        value = range.FromTrack(Mathf.Clamp01(range.ToTrack(value) + delta / 300f)); changed = true;
                    }
                }
            }
            if (track)
            {
                float at = range.ToTrack(value);
                if (Track(key, new Rect(r.x + labelWidth + 4, r.y, r.width - labelWidth - BoxWidth - 14, r.height), ref at)) { value = range.FromTrack(at); changed = true; }
            }
            var box = track ? new Rect(r.xMax - BoxWidth, r.y + 1, BoxWidth, r.height - 2) : new Rect(r.x + labelWidth, r.y + 1, r.width - labelWidth, r.height - 2);
            if (editKey == key)
            {
                editDrawn = true;
                Event e = Event.current;
                bool acceptsKeys = GUI.enabled && !TextBlocked;
                bool enter = acceptsKeys && e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
                bool escape = acceptsKeys && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape;
                bool away = editLeft; editArea = new Rect(box.position + Offset, box.size);
                if (enter || escape) e.Use();
                editText = NativeTextField(key, box, editText, 12, false); Outline(box, C(Theme.Accent));
                if (acceptsKeys && editFocus && e.type == EventType.Repaint) { GUI.FocusControl(key); editFocus = false; }
                if (enter || away)
                {
                    float typed;
                    if (float.TryParse(editText.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out typed)) { value = Mathf.Clamp(typed / range.Shown, range.Min, range.Max); changed = true; }
                }
                if (enter || away || escape)
                {
                    if (GUI.GetNameOfFocusedControl() == key) GUIUtility.keyboardControl = 0;
                    editKey = null; editLeft = false;
                }
            }
            else
            {
                Fill(box, Theme.Input); Outline(box, C(Theme.Border));
                Label(new Rect(box.x + 7, box.y, box.width - 8, box.height), (value * range.Shown).ToString(range.Format, CultureInfo.InvariantCulture) + range.Suffix);
                Hint(box, "Click to type a value");
                if (!TextBlocked && Clicked(box))
                {
                    editDrawn = true; editLeft = false; editArea = new Rect(box.position + Offset, box.size); editKey = key;
                    editText = (value * range.Shown).ToString(range.Format, CultureInfo.InvariantCulture); editFocus = true;
                }
            }
            return changed;
        }

        // Text that updates as you type. Modal screens must set Overlay before calling.
        public string TextBox(string name, Rect r, string text, int limit = 200, bool multiline = false)
        {
                        string result = NativeTextField(name, r, text, limit, multiline);
            Outline(r, C(Theme.Border)); return result;
        }

        // Disabled fields still have to allocate their IMGUI control IDs on every event.
        string NativeTextField(string name, Rect rect, string text, int limit, bool multiline)
        {
            bool wasEnabled = GUI.enabled;
            bool enabled = wasEnabled && !TextBlocked;
            GUI.enabled = enabled;
            try
            {
                GUI.SetNextControlName(name);
                string content = text ?? "";
                string result = multiline ? GUI.TextArea(rect, content, limit, FieldStyle(true)) : GUI.TextField(rect, content, limit, FieldStyle(false));
                return enabled ? result : text;
            }
            finally { GUI.enabled = wasEnabled; }
        }

        public void DrawTooltip(float width, float height)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (Tip != shownTip) { shownTip = Tip; tipSince = Time.realtimeSinceStartup; }
            if (Tip.Length > 0 && ActiveDrag == null && Time.realtimeSinceStartup - tipSince > .35f)
            {
                var style = Style(12, false, TextAnchor.MiddleLeft, false); float w = Mathf.Min(520, style.CalcSize(new GUIContent(Tip)).x + 18);
                float x = Mathf.Min(TopMouse.x + 14, width - w - 4), y = TopMouse.y + 22; if (y > height - 30) y = TopMouse.y - 30;
                var r = new Rect(x, y, w, 24); Fill(r, Theme.Border); Outline(r, C(Theme.Hover)); Label(new Rect(x + 9, y, w - 9, 24), Tip, Theme.Text, 12);
            }
            Tip = "";
        }
    }
}
