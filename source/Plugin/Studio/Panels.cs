using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    // The right-hand panels (colour, material, properties, layers) and the font and image pickers.
    public sealed partial class Paint3D
    {
        bool PanelHeader(Box2 box, string heading, bool open, bool canFold)
        {
            var r = new Rect(box.x, box.y, box.w, StudioLayout.PanelHeader);
            Widgets.Fill(r, Theme.Header); Widgets.Fill(new Rect(r.x, r.y, r.width, 1), Theme.Border);
            if (canFold) ui.DrawIcon(new Rect(r.x + 6, r.y + 6, 16, 16), open ? Icon.ChevronDown : Icon.ChevronRight, Widgets.C(Theme.Dim));
            Widgets.Label(new Rect(r.x + (canFold ? 26 : 12), r.y, r.width - 30, r.height), heading, Theme.Text, 13, true);
            return canFold && ui.Clicked(r) ? !open : open;
        }

        void DrawSidePanels()
        {
            var side = Widgets.R(layout.Side); Widgets.Fill(side, Theme.Panel); Widgets.Fill(new Rect(side.x, side.y, 1, side.height), Theme.Border);
            DrawColourPanel(layout.Colour); DrawMaterialPanel(layout.Material); DrawPropertiesPanel(layout.Properties); DrawLayersPanel(layout.Layers);
        }

        // ---------- colour ----------
        enum ColourTarget { Paint, End, ShapeFill, ShapeOutline, TextFill, TextOutline, Tint, Camo1, Camo2, Camo3, Camo4 }
        ColourTarget colourTarget; int colourTab; float pickH, pickS, pickV; Color pickShown = new Color(-1, 0, 0);
        readonly List<Color> recent = new List<Color>(); Texture2D svTexture, hueTexture; float svHue = -1;

        static string TargetName(ColourTarget t)
        {
            if (t >= ColourTarget.Camo1) return "Camouflage " + CamoNames[t - ColourTarget.Camo1].ToLowerInvariant();
            return t == ColourTarget.Paint ? "Paint" : t == ColourTarget.End ? "Second / gradient end" : t == ColourTarget.ShapeFill ? "Shape fill" : t == ColourTarget.ShapeOutline ? "Shape outline" : t == ColourTarget.TextFill ? "Text" : t == ColourTarget.TextOutline ? "Text outline" : "Object tint";
        }
        // The object the current colour target belongs to, or null when the target no longer applies.
        PaintObject TargetObject()
        {
            if (colourTarget == ColourTarget.Paint || colourTarget == ColourTarget.End || colourTarget >= ColourTarget.Camo1) return null;
            var o = Subject(); if (o == null) return null;
            if (colourTarget == ColourTarget.ShapeFill || colourTarget == ColourTarget.ShapeOutline) return o.kind == ObjKind.Shape ? o : null;
            if (colourTarget == ColourTarget.TextFill || colourTarget == ColourTarget.TextOutline) return o.kind == ObjKind.Text ? o : null;
            return o;
        }
        Color TargetColour()
        {
            var o = TargetObject();
            if (colourTarget >= ColourTarget.Camo1) return camoColours[colourTarget - ColourTarget.Camo1];
            switch (colourTarget)
            {
                case ColourTarget.End: return color2;
                case ColourTarget.ShapeFill: return o.fill; case ColourTarget.ShapeOutline: return o.outline;
                case ColourTarget.TextFill: return o.textColor; case ColourTarget.TextOutline: return o.outlineColor;
                case ColourTarget.Tint: return o.tint; default: return color;
            }
        }
        void SetTargetColour(Color c)
        {
            c.a = 1; var o = TargetObject();
            if (colourTarget >= ColourTarget.Camo1) { camoColours[colourTarget - ColourTarget.Camo1] = c; return; }
            switch (colourTarget)
            {
                case ColourTarget.End: color2 = c; break;
                case ColourTarget.ShapeFill: Edit(o, () => o.fill = c, true); break; case ColourTarget.ShapeOutline: Edit(o, () => o.outline = c, true); break;
                case ColourTarget.TextFill: Edit(o, () => o.textColor = c, true); break; case ColourTarget.TextOutline: Edit(o, () => o.outlineColor = c, true); break;
                case ColourTarget.Tint: Edit(o, () => { o.tint = c; o.useTint = true; }); break; default: SetColour(c); break;
            }
        }
        void RememberColour(Color c)
        {
            recent.RemoveAll(x => Mathf.Abs(x.r - c.r) + Mathf.Abs(x.g - c.g) + Mathf.Abs(x.b - c.b) < .01f);
            recent.Insert(0, c); if (recent.Count > 12) recent.RemoveAt(12);
        }

        void DrawColourPanel(Box2 box)
        {
            if (colourTarget != ColourTarget.Paint && colourTarget != ColourTarget.End && colourTarget < ColourTarget.Camo1 && TargetObject() == null) colourTarget = ColourTarget.Paint;
            colourOpen = PanelHeader(box, "Colour: " + TargetName(colourTarget), colourOpen, true);
            if (!colourOpen || box.h < 200) return;
            float x = box.x + 12, y = box.y + StudioLayout.PanelHeader + 8, w = box.w - 24;
            colourTab = ui.Segments(new Rect(x, y, w + 2, 22), new[] { "Picker", "Swatches", "Part paints" }, colourTab); y += 30;
            Color current = TargetColour();
            if (colourTab == 0)
            {
                if (Mathf.Abs(current.r - pickShown.r) + Mathf.Abs(current.g - pickShown.g) + Mathf.Abs(current.b - pickShown.b) > .002f)
                {
                    float h, s, v; Color.RGBToHSV(current, out h, out s, out v); if (s > .001f && v > .001f) pickH = h; pickS = s; pickV = v; pickShown = current; hex = ColorUtility.ToHtmlStringRGB(current);
                }
                var square = new Rect(x, y, w - 30, 140); var hueBar = new Rect(x + w - 20, y, 20, 140);
                GUI.DrawTexture(square, SvTexture(pickH), ScaleMode.StretchToFill); GUI.DrawTexture(hueBar, HueTexture(), ScaleMode.StretchToFill);
                var dot = new Rect(square.x + pickS * square.width - 5, square.y + (1 - pickV) * square.height - 5, 10, 10);
                Widgets.Outline(dot, pickV > .6f && pickS < .5f ? Color.black : Color.white, 2);
                Widgets.Outline(new Rect(hueBar.x - 2, hueBar.y + pickH * hueBar.height - 2, hueBar.width + 4, 5), Color.white);
                Vector2 m = Event.current.mousePosition; bool picked = false;
                if (ui.Dragging("sv", square)) { pickS = Mathf.Clamp01((m.x - square.x) / square.width); pickV = Mathf.Clamp01(1 - (m.y - square.y) / square.height); picked = true; }
                if (ui.Dragging("hue", hueBar)) { pickH = Mathf.Clamp((m.y - hueBar.y) / hueBar.height, 0, .999f); picked = true; }
                if (picked) { var made = Color.HSVToRGB(pickH, pickS, pickV); pickShown = made; hex = ColorUtility.ToHtmlStringRGB(made); SetTargetColour(made); }
                y += 148;
                Widgets.Dim(new Rect(x, y, 14, 24), "#");
                string typed = ui.TextBox("hex", new Rect(x + 14, y, 76, 24), hex, 6);
                if (typed != hex) { hex = typed; Color parsed; if (typed.Length == 6 && ColorUtility.TryParseHtmlString("#" + typed, out parsed)) { pickShown = new Color(-1, 0, 0); SetTargetColour(parsed); } }
                var rgb = new[] { current.r, current.g, current.b }; var names = new[] { "R", "G", "B" };
                for (int i = 0; i < 3; i++)
                {
                    float v = rgb[i];
                    if (ui.Number("rgb" + i, new Rect(x + 98 + i * 71, y, 68, 24), names[i], ref v, new Widgets.Range(0, 1, "", "0", 255), 14, false)) { rgb[i] = v; SetTargetColour(new Color(rgb[0], rgb[1], rgb[2])); }
                }
                y += 32;
                for (int i = 0; i < recent.Count && i < 12; i++) if (ui.Swatch(new Rect(x + i * 26, y, 21, 21), recent[i], "Recent colour")) SetTargetColour(recent[i]);
                if (recent.Count == 0) Widgets.Dim(new Rect(x, y, w, 21), "Colours you paint with appear here.");
            }
            else if (colourTab == 1)
            {
                for (int i = 0; i < Swatches.Length; i++)
                {
                    float sx = x + (i % 6) * 52, sy = y + (i / 6) * 44;
                    if (ui.Swatch(new Rect(sx, sy, 46, 36), Swatches[i], SwatchNames[i])) SetTargetColour(Swatches[i]);
                }
            }
            else
            {
                Widgets.Dim(new Rect(x, y, 60, 24), "Search"); presetFilter = ui.TextBox("paintSearch", new Rect(x + 56, y, w - 56, 24), presetFilter, 40); y += 30;
                var shown = new List<Preset>(); foreach (var p in presets) if (presetFilter.Length == 0 || p.title.IndexOf(presetFilter, StringComparison.OrdinalIgnoreCase) >= 0) shown.Add(p);
                var outer = new Rect(x, y, w + 4, box.y + box.h - y - 6);
                presetScroll = BeginScroll(outer, presetScroll, shown.Count * 24);
                for (int i = 0; i < shown.Count; i++)
                {
                    var row = new Rect(0, i * 24, outer.width - 18, 23); if (row.yMax < presetScroll.y || row.y > presetScroll.y + outer.height) continue;
                    if (ui.Over(row)) Widgets.Fill(row, Theme.Hover);
                    Widgets.Fill(new Rect(2, row.y + 3, 24, 17), shown[i].color); Widgets.Label(new Rect(34, row.y, row.width - 36, 23), shown[i].title);
                    ui.Hint(row, "Part paint: metallic " + Mathf.RoundToInt(shown[i].metal * 255) + ", specular " + Mathf.RoundToInt(shown[i].spec * 255));
                    if (ui.Clicked(row)) { colourTarget = ColourTarget.Paint; UsePreset(shown[i]); }
                }
                EndScroll();
            }
        }
        Texture2D SvTexture(float hue)
        {
            if (svTexture == null) svTexture = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            if (Mathf.Abs(hue - svHue) > .001f)
            {
                var pixels = new Color32[4096]; for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) pixels[y * 64 + x] = Color.HSVToRGB(hue, x / 63f, y / 63f);
                svTexture.SetPixels32(pixels); svTexture.Apply(); svHue = hue;
            }
            return svTexture;
        }
        Texture2D HueTexture()
        {
            if (hueTexture != null) return hueTexture;
            hueTexture = new Texture2D(1, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 128; y++) hueTexture.SetPixel(0, y, Color.HSVToRGB((127 - y) / 128f, 1, 1));
            hueTexture.Apply(); return hueTexture;
        }

        // ---------- material ----------
        void DrawMaterialPanel(Box2 box)
        {
            string label = !customMaterial ? "Plain" : MaterialLabelFor(spec, gloss, metal);
            materialOpen = PanelHeader(box, "Material: " + label, materialOpen, true);
            if (!materialOpen) return;
            float x = box.x + 12, y = box.y + StudioLayout.PanelHeader + 8, w = box.w - 24;
            var ball = new Rect(x, y, 80, 80); if (ballRt != null) GUI.DrawTexture(ball, ballRt, ScaleMode.ScaleToFit, false);
            bool changed = false;
            changed |= ui.Number("metal", new Rect(x + 88, y, w - 88, 24), "Metallic", ref metal, new Widgets.Range(0, 1, "", "0", 255), 58);
            changed |= ui.Number("spec", new Rect(x + 88, y + 28, w - 88, 24), "Specular", ref spec, new Widgets.Range(0, 1, "", "0", 255), 58);
            changed |= ui.Number("gloss", new Rect(x + 88, y + 56, w - 88, 24), "Gloss", ref gloss, new Widgets.Range(0, 1, "", "0", 255), 58);
            if (changed) customMaterial = true;
            y += 88;
            for (int i = 0; i < MaterialNames.Length; i++)
            {
                var r = new Rect(x + (i % 4) * 77, y + (i / 4) * 28, 74, 25);
                if (ui.Button(r, MaterialNames[i], null)) { spec = MaterialValues[i][0]; gloss = MaterialValues[i][1]; metal = MaterialValues[i][2]; customMaterial = true; }
            }
            if (ui.Button(new Rect(x + 2 * 77, y + 28, 151, 25), "Plain (default)", "Use the normal decal material", !customMaterial)) customMaterial = false;
            Widgets.Dim(new Rect(x, y + 56, w, 20), "View > Soft lighting previews shine.");
        }
        static string MaterialLabelFor(float s, float g, float m)
        {
            for (int i = 0; i < MaterialNames.Length; i++) if (Mathf.Abs(MaterialValues[i][0] - s) < .01f && Mathf.Abs(MaterialValues[i][1] - g) < .01f && Mathf.Abs(MaterialValues[i][2] - m) < .01f) return MaterialNames[i];
            return "Custom";
        }

        // ---------- properties ----------
        Vector2 propertyScroll; float propertyHeight = 300; bool showCrop;

        void DrawPropertiesPanel(Box2 box)
        {
            if (tool == Tool.Protect) { DrawMaskList(box); return; }
            if (group != null && tool == Tool.Select && FirstPicture(group) != null)
            {
                PanelHeader(box, "Layer: " + group, true, false);
                var area = new Rect(box.x + 8, box.y + StudioLayout.PanelHeader + 4, box.w - 8, box.h - StudioLayout.PanelHeader - 8);
                if (area.height < 20) return;
                propertyScroll = BeginScroll(area, propertyScroll, propertyHeight);
                float at = 4; GroupProperties(ref at, area.width - 22); propertyHeight = at + 8; EndScroll(); return;
            }
            var o = tool == Tool.FreeShape && freePoints.Count > 0 ? null : Subject();
            if (o == null && tool != Tool.FreeShape)
            {
                PanelHeader(box, "Paint layer: " + active.name, true, false);
                var area = new Rect(box.x + 8, box.y + StudioLayout.PanelHeader + 4, box.w - 8, box.h - StudioLayout.PanelHeader - 8);
                if (area.height < 20) return;
                propertyScroll = BeginScroll(area, propertyScroll, propertyHeight);
                float at = 4; SheetProperties(ref at, area.width - 22); if (xf == null) ToolTips(ref at, area.width - 22); propertyHeight = at + 8; EndScroll(); return;
            }
            PanelHeader(box, o == null ? "Properties" : IsTemplate(o) ? "Properties: next " + o.kind.ToString().ToLowerInvariant() : "Properties: " + o.name, true, false);
            var outer = new Rect(box.x + 8, box.y + StudioLayout.PanelHeader + 4, box.w - 8, box.h - StudioLayout.PanelHeader - 8);
            if (outer.height < 20) return;
            propertyScroll = BeginScroll(outer, propertyScroll, propertyHeight);
            float y = 4, w = outer.width - 22;
            if (o == null) ToolTips(ref y, w);
            else ObjectProperties(o, ref y, w);
            propertyHeight = y + 8;
            EndScroll();
        }

        Vector2 maskListScroll;

        void DrawMaskList(Box2 box)
        {
            var masked = new List<string>(LiveryPainter.Instance.ProtectedParts);
            masked.Sort(StringComparer.Ordinal);
            PanelHeader(box, "Mask", true, false);
            var outer = new Rect(box.x + 8, box.y + StudioLayout.PanelHeader + 4, box.w - 8, box.h - StudioLayout.PanelHeader - 8);
            if (outer.height < 20) return;
            float w = outer.width - 24, rows = Mathf.Max(48, masked.Count * 28);
            maskListScroll = BeginScroll(outer, maskListScroll, 214 + rows);
            Widgets.Label(new Rect(4, 2, w, 20), "Paint area", Theme.Text, 13, true);
            Widgets.Label(new Rect(4, 24, w, 66), maskMode == MaskMode.Wand ? "Wand: hover to see a section, [ and ] change its size, click to mask it."
                : maskMode == MaskMode.Magic ? "Magic: drag across the colour you start on." : maskMode == MaskMode.Brush ? "Brush: drag to mask." : maskMode == MaskMode.Erase ? "Erase: drag to unmask."
                : "Paint stays underneath and returns when the mask is cleared.", Theme.Dim, 12, false, TextAnchor.UpperLeft, true);
            Widgets.Label(new Rect(4, 96, w, 22), "Excluded surfaces (" + masked.Count + ")", Theme.Text, 13, true);
            if (masked.Count == 0)
                Widgets.Label(new Rect(4, 122, w, 40), "Choose Whole surface, then click a part of the aircraft.", Theme.Dim, 12, false, TextAnchor.UpperLeft, true);
            for (int i = 0; i < masked.Count; i++)
            {
                float y = 122 + i * 28;
                string label = GeometryMaskLabel(masked[i]);
                var name = new Rect(4, y, w - 94, 24);
                Widgets.Label(name, label);
                ui.Hint(name, label);
                if (ui.Button(new Rect(w - 84, y, 84, 24), "Unmask", "Bring this surface back")) ToggleProtect(masked[i]);
            }
            float below = 130 + rows;
            Widgets.Label(new Rect(4, below, w, 22), "Surfaces under other surfaces", Theme.Text, 13, true);
            if (ui.Button(new Rect(4, below + 26, w, 26), separateStacked ? "Painted on their own" : "Share the paint above", "Whether a surface lying under another copies its paint. Applies to newly applied paint.", separateStacked))
            { separateStacked = !separateStacked; rebuildPending = true; Touch(); status = separateStacked ? "Hidden surfaces now take their own paint, or none." : "Surfaces under others share their paint again."; }
            EndScroll();
        }

        string GeometryMaskLabel(string rule)
        {
            int slash = rule.IndexOf('/');
            if (slash < 0) return "Unknown surface";
            int sphere = rule.LastIndexOf('@');
            int piece = rule.LastIndexOf('#');
            string target = sphere > slash ? rule.Substring(0, sphere) : piece > slash ? rule.Substring(0, piece) : rule;
            string partName = target.Substring(0, slash);
            string mesh = target.Substring(slash + 1);
            Clone clone = cloneOrder.Find(candidate => candidate.key == target || PaintKit.InstanceKey(candidate.part, candidate.meshName) == target);
            Part part = clone?.part;
            if (part == null)
            {
                foreach (var candidate in LiveryPainter.Instance.Parts)
                    if (candidate != null && candidate.partInfo?.name == partName) { part = candidate; break; }
            }
            string title = part?.partInfo?.title ?? partName;
            if (sphere > slash)
            {
                int comma = rule.LastIndexOf(',');
                if (comma > sphere && clone != null && float.TryParse(rule.Substring(comma + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float radius))
                {
                    var scale = clone.tf.lossyScale;
                    radius *= Mathf.Max(.0001f, (scale.x + scale.y + scale.z) / 3f);
                    return title + " · ball " + radius.ToString("0.00", CultureInfo.CurrentCulture) + " m";
                }
                return title + " · ball";
            }
            if (piece > slash) return title + " · piece " + rule.Substring(piece + 1);
            return title + " · mesh " + mesh;
        }

        void ToolTips(ref float y, float w)
        {
            string[] tips =
                tool == Tool.Brush ? new[] { "Drag on the aircraft to paint.", "Shift+click: straight line from the last point.", "Shift+drag: keep the stroke straight.", "[ and ] change the brush size.", "Turn Mirror off to paint one side." } :
                tool == Tool.Eraser ? new[] { "Drag to remove your brush paint.", "Objects stay: delete them in Layers.", importedLayers > 0 ? "To erase imported paint, select its layer and choose Convert to paint." : "[ and ] change the size." } :
                IsFillTool(tool) ? new[] { "Choose Area, Part, Aircraft, Gradient, Band or Camo above.", "Band paints a stripe right around; Camo: set it up on its card and apply it to the whole craft.", "Area: hover to preview a section. Shift+click adds to the last fill.", "Auto picks the section; [ and ] or Shift+wheel step smaller or larger.", "For a gradient, drag from its start to its end.", "The end colour is the second swatch." } :
                tool == Tool.Picker ? new[] { "Click paint to take its colour.", "Choose above whether to take its material too." } :
                tool == Tool.FreeShape ? new[] { "Click to place each corner.", "Click the first corner, double-click or press Enter to finish.", "Shift snaps edges to 15 degrees.", "Backspace removes the last corner." } :
                tool == Tool.Line ? new[] { "Drag across the aircraft to draw a line.", "Connected: click point after point; Esc ends.", "Hold Shift to snap the angle.", "The dashed button is above." } :
                tool == Tool.Stamp ? new[] { "Press Choose image, then click to stamp.", "Width and angle are above." } :
                new[] { "Click an object to select it.", "Or pick the Shape, Text or Image tool to add one." };
            if (tool == Tool.Stamp)
            {
                stampUsesPaint = ui.Check(new Rect(4, y, w, 24), "Use paint colour", stampUsesPaint, "Paints the picture in your current colour (on by itself for white art)"); y += 32;
            }
            Widgets.Label(new Rect(4, y, w, 20), "What you can do", Theme.Text, 13, true); y += 26;
            foreach (var tip in tips)
            {
                float height = Widgets.TextHeight(tip, w - 18); Widgets.Fill(new Rect(8, y + 7, 4, 4), Theme.Accent);
                Widgets.Label(new Rect(20, y, w - 18, height + 2), tip, Theme.Dim, 13, false, TextAnchor.UpperLeft, true); y += height + 8;
            }
        }

        // Every control below goes through Edit(), so each gesture is one undo step.
        void ObjectProperties(PaintObject o, ref float y, float w)
        {
            bool placed = !IsTemplate(o);
            if (o.kind == ObjKind.Image) ImageProperties(o, ref y, w);
            else if (o.kind == ObjKind.Text) TextProperties(o, ref y, w);
            else ShapeProperties(o, ref y, w);
            if (Wraps(o.kind) && !(o.kind == ObjKind.Shape && IsFree(o)))
            {
                Widgets.Dim(new Rect(4, y, w, 20), "Surface fit"); y += 22;
                var current = placed ? o.surfaceFit : SurfaceFor(o.kind);
                var picked = (ImageSurface)ui.Segments(new Rect(4, y, w, 26), imageSurfaces, (int)current); y += 32;
                if (picked != current)
                {
                    if (placed) ChangeImageFit(o, picked);
                    else if (o.kind == ObjKind.Text) textSurface = picked;
                    else if (o.kind == ObjKind.Shape) shapeSurface = picked;
                    else imageSurface = picked;
                }
                var across = new Rect(4, y, w, 24);
                bool canWrap = (placed ? o.surfaceFit : SurfaceFor(o.kind)) != ImageSurface.Flat;
                var scopeTip = canWrap ? "Continue onto attached paintable parts that touch the fuselage" : "Choose Auto or Wrap to change the wrap scope";
                if (ui.Button(across, "Across parts", scopeTip, canWrap && o.wrapAcross, canWrap)) ChangeWrapScope(o);
                y += 28;
                if (o.kind == ObjKind.Image && (placed ? Pair(o) != null : mirror && !RadialOn))
                {
                    if (ui.Button(new Rect(4, y, w, 24), "Mirror picture", "Show the other side as a mirror image, facing the opposite way. Off: both sides read the same way.", o.mirrorArt))
                        SetMirrorArt(o, !o.mirrorArt);
                    y += 28;
                }
            }
            if (placed && (o.pairId != 0 || o.ring != 0))
            {
                if (ui.Button(new Rect(4, y, w, 24), "Unlink copies", "Make each copy its own object, so they move and change separately. Undo links them again."))
                    Unlink(o);
                y += 28;
            }
            else if (placed)
            {
                string label = RadialOn ? "Add radial copies" : "Add mirrored copy";
                if (ui.Button(new Rect(4, y, w, 24), label, "Give this object linked symmetry copies from where it is now"))
                    LinkCopies(o);
                y += 28;
            }
            if (o.wrap != null)
            {
                Widgets.Dim(new Rect(4, y, w, 20), o.wrap.part != null ? "Wrapped to " + o.wrap.part.partInfo.title : "Original wrap surface unavailable"); y += 24;
            }

            var sizeRange = new Widgets.Range(ObjectTransform.MinSize, ObjectTransform.MaxSize, " m", "0.00", 1, true);
            float width = o.widthM;
            if (ui.Number("objWidth", new Rect(4, y, w, 24), "Width", ref width, sizeRange)) Edit(o, () => ObjectTransform.SetSide(ref o.widthM, ref o.heightM, width, placed && o.lockAspect)); y += 28;
            if (!placed) return;
            float height = o.heightM;
            if (ui.Number("objHeight", new Rect(4, y, w, 24), "Height", ref height, sizeRange)) Edit(o, () => ObjectTransform.SetSide(ref o.heightM, ref o.widthM, height, o.lockAspect)); y += 28;
            if (ui.IconButton(new Rect(70, y, 26, 26), o.lockAspect ? Icon.Lock : Icon.Unlock, o.lockAspect ? "Proportions locked (click to stretch freely)" : "Stretching freely (click to lock proportions)", o.lockAspect)) { gestureOpen = false; Edit(o, () => o.lockAspect = !o.lockAspect); }
            Widgets.Dim(new Rect(102, y, w - 100, 26), o.lockAspect ? "Proportions locked" : "Free stretch"); y += 32;
            float angle = o.rotation; if (ui.Number("objAngle", new Rect(4, y, w, 24), "Angle", ref angle, new Widgets.Range(-180, 180, "°", "0"))) Edit(o, () => o.rotation = angle); y += 28;
            float alpha = o.opacity; if (ui.Number("objOpacity", new Rect(4, y, w, 24), "Opacity", ref alpha, new Widgets.Range(.05f, 1, " %", "0", 100))) Edit(o, () => o.opacity = alpha); y += 32;

            bool tinted = ui.Check(new Rect(4, y, 80, 24), "Tint", o.useTint, "Recolours the object; white art takes the colour exactly"); if (tinted != o.useTint) { gestureOpen = false; Edit(o, () => o.useTint = tinted); }
            PropertySwatch(96, y, "Colour", o.tint, ColourTarget.Tint); y += 32;

            if (ui.Button(new Rect(4, y, 130, 24), (showCrop ? "Hide" : "Show") + " crop")) showCrop = !showCrop; y += 30;
            if (showCrop)
            {
                var cropRange = new Widgets.Range(0, .9f, " %", "0", 100);
                float l = o.cropL, r = o.cropR, t = o.cropT, b = o.cropB;
                if (ui.Number("cropL", new Rect(4, y, w, 24), "Crop left", ref l, cropRange)) Edit(o, () => o.cropL = Mathf.Min(l, .95f - o.cropR)); y += 28;
                if (ui.Number("cropR", new Rect(4, y, w, 24), "Crop right", ref r, cropRange)) Edit(o, () => o.cropR = Mathf.Min(r, .95f - o.cropL)); y += 28;
                if (ui.Number("cropT", new Rect(4, y, w, 24), "Crop top", ref t, cropRange)) Edit(o, () => o.cropT = Mathf.Min(t, .95f - o.cropB)); y += 28;
                if (ui.Number("cropB", new Rect(4, y, w, 24), "Crop bottom", ref b, cropRange)) Edit(o, () => o.cropB = Mathf.Min(b, .95f - o.cropT)); y += 30;
            }
            if (ui.Button(new Rect(4, y, w, 24), "Use the current material", "Gives this object the material set in the Material panel")) { gestureOpen = false; byte m = CurrentMaterial(); Edit(o, () => o.mat = m); } y += 30;
        }
        void PropertySwatch(float x, float y, string label, Color value, ColourTarget which)
        {
            Widgets.Dim(new Rect(x, y, 56, 24), label);
            if (ui.Swatch(new Rect(x + 58, y + 1, 22, 22), value, "Click, then choose the colour in the Colour panel", colourTarget == which)) { colourTarget = which; colourOpen = true; }
        }
        void ShapeProperties(PaintObject o, ref float y, float w)
        {
            if (IsFree(o)) { Widgets.Dim(new Rect(4, y, w, 22), "Free-form, " + FreeShape.Count(o.points) + " corners"); y += 26; }
            else
            {
                int perRow = Mathf.Max(5, (int)(w / 36));
                for (int i = 0; i < ShapeNames.Length; i++)
                {
                    int shape = i;
                    if (ui.ShapeButton(new Rect(4 + (i % perRow) * 36, y + (i / perRow) * 34, 33, 31), i, ShapeNames[i], o.shape == i)) { gestureOpen = false; Edit(o, () => o.shape = shape, true); }
                }
                y += ((ShapeNames.Length + perRow - 1) / perRow) * 34 + 6;
            }
            if (!IsTemplate(o))
            {
                bool editing = PointMode && selected == o;
                if (ui.Button(new Rect(4, y, w, 26), editing ? "Done editing points" : "Edit points", "Move, add and remove corners (turns a preset into a free-form shape)", editing)) { if (editing) LeavePointMode(); else EditPoints(o); }
                y += 32;
            }
            PropertySwatch(4, y, "Fill", o.fill, ColourTarget.ShapeFill); PropertySwatch(120, y, "Outline", o.outline, ColourTarget.ShapeOutline); y += 30;
            float outline = o.shapeOutline; if (ui.Number("shapeOutline", new Rect(4, y, w, 24), "Outline", ref outline, new Widgets.Range(0, 60, " px", "0"))) Edit(o, () => o.shapeOutline = outline, true); y += 30;
        }
        void TextProperties(PaintObject o, ref float y, float w)
        {
            string text = ui.TextBox("objText", new Rect(4, y, w, 54), o.text, 400, true);
            if (text != o.text) { Edit(o, () => o.text = text, true); gestureOpen = true; } y += 60;
            Widgets.Dim(new Rect(4, y, 66, 24), "Font");
            var fontButton = new Rect(70, y, w - 66, 24);
            bool here = HasFont(o.font);
            if (ui.Button(fontButton, here ? FontLabel(o.font) : FontLabel(o.font) + "  (substitute)", here ? "Choose a font" : "This computer doesn't have that font, so the text is drawn in Arial or a similar one")) { fontsOpen = !fontsOpen; fontScroll = Vector2.zero; } y += 30;
            if (ui.IconButton(new Rect(4, y, 28, 26), Icon.Bold, "Bold", o.bold)) { gestureOpen = false; Edit(o, () => o.bold = !o.bold, true); }
            if (ui.IconButton(new Rect(36, y, 28, 26), Icon.Italic, "Italic", o.italic)) { gestureOpen = false; Edit(o, () => o.italic = !o.italic, true); }
            var aligns = new[] { Icon.AlignLeft, Icon.AlignCentre, Icon.AlignRight };
            for (int i = 0; i < 3; i++) { int a = i; if (ui.IconButton(new Rect(82 + i * 32, y, 28, 26), aligns[i], "Align " + AlignNames[i].ToLowerInvariant(), o.align == i)) { gestureOpen = false; Edit(o, () => o.align = a, true); } }
            y += 32;
            float px_ = o.fontPx; if (ui.Number("fontPx", new Rect(4, y, w, 24), "Resolution", ref px_, new Widgets.Range(16, 300, " px", "0"))) Edit(o, () => o.fontPx = px_, true); y += 28;
            float spacing = o.spacing; if (ui.Number("spacing", new Rect(4, y, w, 24), "Spacing", ref spacing, new Widgets.Range(-2, 10, "", "0.0"))) Edit(o, () => o.spacing = spacing, true); y += 28;
            float lines = o.lineSpacing; if (ui.Number("lineSpacing", new Rect(4, y, w, 24), "Line gap", ref lines, new Widgets.Range(.6f, 2, "", "0.00"))) Edit(o, () => o.lineSpacing = lines, true); y += 30;
            PropertySwatch(4, y, "Text", o.textColor, ColourTarget.TextFill); PropertySwatch(120, y, "Outline", o.outlineColor, ColourTarget.TextOutline); y += 30;
            float outline = o.outlineW; if (ui.Number("textOutline", new Rect(4, y, w, 24), "Outline", ref outline, new Widgets.Range(0, 30, " px", "0"))) Edit(o, () => o.outlineW = outline, true); y += 30;
        }
        void ImageProperties(PaintObject o, ref float y, float w)
        {
            Widgets.Dim(new Rect(4, y, w, 22), string.IsNullOrEmpty(o.path) ? "No image chosen." : Path.GetFileName(o.path) + "  (" + o.sw + " x " + o.sh + ")"); y += 26;
            bool both = NativeFileDialog.Available;
            if (ui.Button(new Rect(4, y, both ? w * .55f : w, 26), "Choose image...")) ChooseImage(false);
            if (both && ui.Button(new Rect(4 + w * .55f + 6, y, w * .45f - 6, 26), "Library...", "Pick from the included stamps")) OpenLibrary(false);
            y += 34;
        }

        // ---------- layers ----------
        Vector2 layerScroll; PaintObject renaming; float lastLayerClick; PaintObject lastLayerClicked;
        PaintObject draggedLayer; float dragFromY; bool draggingLayer; int dropGap = -1;
        readonly Dictionary<Color32[], Texture2D> thumbs = new Dictionary<Color32[], Texture2D>();

        Texture2D Thumb(PaintObject o)
        {
            Texture2D t; if (o.src == null) return null;
            if (thumbs.TryGetValue(o.src, out t) && t != null) return t;
            if (thumbs.Count > 80) { foreach (var old in thumbs.Values) Destroy(old); thumbs.Clear(); }
            t = Shrink(o.src, o.sw, o.sh, 48); thumbs[o.src] = t; return t;
        }
        static Texture2D Shrink(Color32[] src, int w, int h, int limit)
        {
            float k = Mathf.Min(1, limit / (float)Mathf.Max(w, h)); int tw = Mathf.Max(1, Mathf.RoundToInt(w * k)), th = Mathf.Max(1, Mathf.RoundToInt(h * k)); var small = new Color32[tw * th];
            for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++) small[y * tw + x] = src[Mathf.Min(h - 1, (int)((y + .5f) * h / th)) * w + Mathf.Min(w - 1, (int)((x + .5f) * w / tw))];
            var t = new Texture2D(tw, th, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp }; t.SetPixels32(small); t.Apply(); return t;
        }

        // Called inside the layer scroll view, so the pointer is in list coordinates.
        void DragLayers(float rowHeight, float width)
        {
            if (draggedLayer == null) return;
            Event e = Event.current; int count = paintObjects.Count, from = paintObjects.IndexOf(draggedLayer);
            if (from < 0) { draggedLayer = null; return; }
            if (ui.IsDrag(e))
            {
                draggingLayer |= Mathf.Abs(e.mousePosition.y - dragFromY) > 6;
                if (draggingLayer) { dropGap = Mathf.Clamp(Mathf.RoundToInt(e.mousePosition.y / rowHeight), 0, count); e.Use(); }
            }
            if (draggingLayer && dropGap >= 0) Widgets.Fill(new Rect(2, dropGap * rowHeight - 2, width, 3), Theme.Accent);
            if (e.rawType != EventType.MouseUp) return;
            if (draggingLayer && dropGap >= 0)
            {
                int to = Learn.Reordered(count, from, dropGap);
                if (to != from) { ObjectUndoPoint(); Touch(); var moved = paintObjects[from]; paintObjects.RemoveAt(from); paintObjects.Insert(to, moved); foreach (var twin in Twins(moved)) { paintObjects.Remove(twin); paintObjects.Insert(paintObjects.IndexOf(moved), twin); } foreach (var o in paintObjects) MarkObject(o); status = "Moved " + moved.name + "."; }
            }
            draggedLayer = null; draggingLayer = false; dropGap = -1;
        }

        void DrawLayersPanel(Box2 box)
        {
            PanelHeader(box, "Layers", true, false);
            const float RowHeight = 34, FooterHeight = 38;
            var outer = new Rect(box.x + 2, box.y + StudioLayout.PanelHeader + 2, box.w - 4, box.h - StudioLayout.PanelHeader - FooterHeight - 2);
            int rows = paintObjects.Count + sheets.Count + (importedLayers > 0 ? 1 + (importedOpen ? GroupNames().Count : 0) : 0);
            layerScroll = BeginScroll(outer, layerScroll, rows * RowHeight);
            float y = 0, w = outer.width - 18;
            for (int i = paintObjects.Count - 1; i >= 0; i--, y += RowHeight)
            {
                var o = paintObjects[i]; var row = new Rect(2, y, w, RowHeight - 2);
                if (o == selected) Widgets.Fill(row, Theme.AccentSoft); else if (ui.Over(row)) Widgets.Fill(row, Theme.Hover);
                var eye = new Rect(6, y + 5, 22, 22);
                ui.DrawIcon(new Rect(eye.x + 2, eye.y + 2, 18, 18), o.visible ? Icon.Eye : Icon.EyeOff, Widgets.C(o.visible ? Theme.Text : Theme.Dim)); ui.Hint(eye, o.visible ? "Hide" : "Show");
                if (ui.Clicked(eye)) { ObjectUndoPoint(); Touch(); MarkObject(o); o.visible = !o.visible; MarkObject(o); }
                var picture = new Rect(34, y + 3, 26, 26); Widgets.Fill(picture, Theme.View);
                var thumb = Thumb(o); if (thumb != null) GUI.DrawTexture(new Rect(picture.x + 2, picture.y + 2, 22, 22), thumb, ScaleMode.ScaleToFit, true);
                var nameRect = new Rect(68, y + 4, w - 72, 24);
                if (renaming == o)
                {
                    Event e = Event.current; bool done = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.Escape);
                    renameArea = new Rect(nameRect.position + ui.Offset, nameRect.size);
                    string name = ui.TextBox("rename", nameRect, o.name, 40); if (name != o.name) { o.name = name; o.renamed = true; Touch(); }
                    if (done) renaming = null;
                }
                else
                {
                    Widgets.Label(nameRect, o.name + LinkLabel(o), o.visible ? Theme.Text : Theme.Dim);
                    ui.Hint(nameRect, "Click to select, drag to reorder, double-click to rename");                     if (ui.Clicked(row))
                    {
                        if (lastLayerClicked == o && Time.realtimeSinceStartup - lastLayerClick < .4f) renaming = o;
                        lastLayerClicked = o; lastLayerClick = Time.realtimeSinceStartup; SetTool(Tool.Select); selected = o;
                        draggedLayer = renaming == o ? null : o; dragFromY = Event.current.mousePosition.y; draggingLayer = false; dropGap = -1;
                    }
                }
            }
            DragLayers(RowHeight, w);
            y = SheetRows(y, w, RowHeight);
            if (importedLayers > 0) ImportedRows(y, w, RowHeight);
            EndScroll();

            float by = box.y + box.h - FooterHeight + 4; Widgets.Fill(new Rect(box.x, by - 5, box.w, 1), Theme.Border);
            float bx = box.x + box.w - 12 - 5 * 32;
            if (ui.IconButton(new Rect(box.x + 12, by, 28, 28), Icon.NewLayer, "New paint layer", false, sheets.Count < MaxSheets)) AddSheet();
            if (selected != null)
            {
                if (ui.IconButton(new Rect(bx, by, 28, 28), Icon.Up, "Move up")) { MoveObjectInOrder(selected, 1); Touch(); }
                if (ui.IconButton(new Rect(bx + 32, by, 28, 28), Icon.Down, "Move down")) { MoveObjectInOrder(selected, -1); Touch(); }
                if (ui.IconButton(new Rect(bx + 64, by, 28, 28), Icon.Duplicate, Shortcuts.Tip("Duplicate", Command.Duplicate))) { DuplicateObject(selected); Touch(); }
                if (ui.IconButton(new Rect(bx + 96, by, 28, 28), Icon.Bake, "Flatten into the paint layer")) { BakeObject(selected); Touch(); }
                if (ui.IconButton(new Rect(bx + 128, by, 28, 28), Icon.Trash, Shortcuts.Tip("Delete", Command.Delete))) { DeleteObject(selected); Touch(); }
            }
            else
            {
                int at = sheets.IndexOf(active); bool free = group == null;
                if (ui.IconButton(new Rect(bx, by, 28, 28), Icon.Up, "Move paint layer up", false, free && at < sheets.Count - 1)) MoveSheet(active, 1);
                if (ui.IconButton(new Rect(bx + 32, by, 28, 28), Icon.Down, "Move paint layer down", false, free && at > 0)) MoveSheet(active, -1);
                if (ui.IconButton(new Rect(bx + 64, by, 28, 28), Icon.Duplicate, "Duplicate paint layer", false, free && sheets.Count < MaxSheets)) CopySheet(active);
                if (ui.IconButton(new Rect(bx + 96, by, 28, 28), Icon.Bake, "Merge down into the layer below", false, free && at > 0)) MergeDown(active);
                if (ui.IconButton(new Rect(bx + 128, by, 28, 28), Icon.Trash, "Delete paint layer", false, free && sheets.Count > 1)) DeleteSheet(active);
            }
        }

        // ---------- image files ----------
        bool filesForStamp, filesForArchive, inLibrary;
        Vector2 fileScroll;
        string fileFolderListed, libraryQuery = "", appliedLibraryQuery;
        readonly List<string> folderList = new List<string>(), fileList = new List<string>();
        readonly List<string> libraryFiles = new List<string>(), libraryMatches = new List<string>();
        bool libraryIndexed;
        string fileError = "";
        readonly Dictionary<string, Texture2D> fileThumbs = new Dictionary<string, Texture2D>(); readonly Queue<string> thumbQueue = new Queue<string>();

        void OpenFiles(bool forStamp)
        {
            if (filesForFont || filesForArchive) { filesForFont = filesForArchive = false; browseDir = imageDir; inLibrary = imagesInLibrary; }
            filesForStamp = forStamp; filesOpen = true; menu = null; fontsOpen = false; fileFolderListed = null;
            libraryQuery = "";
            fileScroll = Vector2.zero;
            // first time: the picture library; afterwards wherever the user last browsed
            if (string.IsNullOrEmpty(browseDir) || !Directory.Exists(browseDir))
            {
                inLibrary = inLibrary || HasLibrary;
                browseDir = inLibrary || (forStamp && Directory.Exists(StampDir)) ? StampDir : FirstFolder("Pictures", Environment.SpecialFolder.MyPictures);
            }
        }
        // On Windows, files from the computer come from the system dialog; the studio's own browser keeps the stamp library.
        string computerFolder;
        const string PictureFilter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.gif";
        bool PickFromComputer(string title, string filter, Action<string> choose)
        {
            string file; if (!NativeFileDialog.Open(title, filter, computerFolder, out file)) return false;
            if (file == null) return true;
            try { computerFolder = Path.GetDirectoryName(file); } catch (ArgumentException) { }
            fileError = ""; filesForFont = filesForArchive = false;
            choose(file);
            filesOpen = false; if (fileError.Length > 0) status = fileError;
            return true;
        }
        void ChooseImage(bool forStamp)
        {
            if (!PickFromComputer("Choose an image", PictureFilter, file => { filesForStamp = forStamp; ChooseFile(file); })) OpenFiles(forStamp);
        }
        void OpenLibrary(bool forStamp)
        {
            OpenFiles(forStamp);
            if (Directory.Exists(StampDir)) BrowseImageFolder(StampDir, true);
        }
        void ListFolder()
        {
            fileFolderListed = browseDir;
            folderList.Clear(); fileList.Clear(); thumbQueue.Clear(); fileError = "";
            libraryFiles.Clear(); libraryMatches.Clear(); libraryIndexed = false; appliedLibraryQuery = null;
            try
            {
                if (!Directory.Exists(browseDir)) { fileError = inLibrary ? "The Stamps library folder is missing." : "Folder not found."; return; }
                foreach (var dir in Directory.EnumerateDirectories(browseDir))
                    if (VisibleImageFolder(dir) && (!inLibrary || !LinkedFolder(dir))) folderList.Add(dir);
                foreach (var file in Directory.EnumerateFiles(browseDir))
                    if (filesForArchive ? string.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase) : filesForFont ? FontFile(file) : PickerImage(file, !inLibrary)) fileList.Add(file);
            }
            catch (Exception e) { fileError = "Cannot read this folder: " + e.Message; }
            folderList.Sort(StringComparer.OrdinalIgnoreCase);
            fileList.Sort(StringComparer.OrdinalIgnoreCase);
        }

        static bool VisibleImageFolder(string path)
        {
            string name = Path.GetFileName(path);
            return !name.StartsWith(".", StringComparison.Ordinal) && !name.StartsWith("$", StringComparison.Ordinal);
        }

        static bool LinkedFolder(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        static bool PickerImage(string path, bool includeUnsupported)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            return Array.IndexOf(ImageFile.Extensions, extension) >= 0 ||
                (includeUnsupported && Array.IndexOf(ImageFile.Refused, extension) >= 0);
        }

        List<string> SearchLibrary(string query)
        {
            if (!libraryIndexed)
            {
                libraryIndexed = true;
                libraryFiles.AddRange(fileList);
                var pending = new Stack<string>(folderList);
                while (pending.Count > 0)
                {
                    string folder = pending.Pop();
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(folder))
                            if (PickerImage(file, false)) libraryFiles.Add(file);
                        foreach (var child in Directory.EnumerateDirectories(folder))
                            if (VisibleImageFolder(child) && !LinkedFolder(child)) pending.Push(child);
                    }
                    catch (Exception e) { fileError = "Some Library folders could not be read: " + e.Message; }
                }
                libraryFiles.Sort(StringComparer.OrdinalIgnoreCase);
            }
            if (query != appliedLibraryQuery)
            {
                appliedLibraryQuery = query;
                string prefix = browseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                libraryMatches.Clear();
                foreach (var file in libraryFiles)
                {
                    string relative = file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? file.Substring(prefix.Length) : Path.GetFileName(file);
                    if (Path.ChangeExtension(relative, null).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) libraryMatches.Add(file);
                }
                fileScroll = Vector2.zero;
                thumbQueue.Clear();
            }
            return libraryMatches;
        }

        void BrowseImageFolder(string folder, bool library)
        {
            browseDir = folder;
            inLibrary = library;
            fileFolderListed = null;
            libraryQuery = "";
            fileScroll = Vector2.zero;
        }

        void OpenImageFolder()
        {
            try
            {
                string folder = Path.GetFullPath(browseDir);
                if (!Directory.Exists(folder)) { fileError = "Folder not found."; return; }
                OpenLocalFolder(folder);
                fileError = "";
            }
            catch (Exception e) { fileError = "Cannot open this folder: " + e.Message; }
        }
        static void OpenLocalFolder(string folder)
        {
            string path = Path.GetFullPath(folder);
            if (Application.platform != RuntimePlatform.WindowsPlayer) Application.OpenURL(new Uri(path).AbsoluteUri);
            else using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true })) { }
        }

        // One thumbnail per frame, so large folders don't stall the studio.
        void LoadOneThumb()
        {
            if (!filesOpen || thumbQueue.Count == 0) return;
            string file = thumbQueue.Dequeue(); if (fileThumbs.ContainsKey(file)) return;
            Color32[] pixels; int w, h; Texture2D made = null;
            try { if (Array.IndexOf(ImageFile.Refused, Path.GetExtension(file).ToLowerInvariant()) < 0 && new FileInfo(file).Length < 20000000 && LoadImagePixels(file, out pixels, out w, out h)) made = Shrink(pixels, w, h, 96); }
            catch (Exception e) { Debug.LogWarning("[Studio] thumbnail: " + e.Message); }
            fileThumbs[file] = made;
        }

        void DrawFileDialog()
        {
            if (fileFolderListed != browseDir) ListFolder();
            var r = ModalFrame(780, 600, filesForArchive ? "Choose a livery ZIP" : filesForFont ? "Choose a font file" : filesForStamp ? "Choose a stamp picture" : "Choose an image");
            float x = r.x + 16, y = r.y + 46;
            var places = new[] { "Pictures", "Desktop", "Downloads", "Stamps", "Library" };
            for (int i = 0; i < (filesForFont || filesForArchive ? 3 : places.Length); i++) // the picture libraries hold no fonts
                if (ui.Button(new Rect(x + i * 102, y, 98, 26), places[i], on: i == 4 && inLibrary))
                {
                    string folder = i == 0 ? FirstFolder("Pictures", Environment.SpecialFolder.MyPictures) :
                        i == 1 ? FirstFolder("Desktop", Environment.SpecialFolder.DesktopDirectory) :
                        i == 2 ? FirstFolder("Downloads", Environment.SpecialFolder.UserProfile) : StampDir;
                    BrowseImageFolder(folder, i == 4);
                    return;
                }
            if (ui.Button(new Rect(r.xMax - 142, y, 126, 26), "Open folder", "Open the current folder in your file explorer", enabled: Directory.Exists(browseDir)))
                OpenImageFolder();
            y += 34;
            string libraryRoot = Path.GetFullPath(StampDir);
            bool canGoUp = inLibrary ? !string.Equals(Path.GetFullPath(browseDir), libraryRoot, StringComparison.OrdinalIgnoreCase) : Directory.Exists(browseDir);
            if (ui.Button(new Rect(x, y, 50, 26), "Up", enabled: canGoUp))
            {
                var parent = Directory.GetParent(browseDir);
                if (parent != null) { BrowseImageFolder(parent.FullName, inLibrary); return; }
            }
            if (inLibrary)
            {
                string category = canGoUp ? Path.GetFileName(browseDir) : "All categories";
                Widgets.Label(new Rect(x + 56, y, 202, 26), category, Theme.Text, 13, true);
                Widgets.Label(new Rect(x + 264, y, 52, 26), "Search");
                libraryQuery = ui.TextBox("librarySearch", new Rect(x + 320, y, r.width - 352, 26), libraryQuery, 100);
            }
            else
            {
                string folder = ui.TextBox("folder", new Rect(x + 56, y, r.width - 88, 26), browseDir, 400);
                if (folder != browseDir) { browseDir = folder; fileScroll = Vector2.zero; }
            }
            y += 34;

            string query = libraryQuery.Trim();
            bool searching = inLibrary && query.Length > 0;
            var shownFiles = searching ? SearchLibrary(query) : fileList;
            if (!searching && appliedLibraryQuery != null) { appliedLibraryQuery = null; fileScroll = Vector2.zero; thumbQueue.Clear(); }
            var outer = new Rect(x, y, r.width - 28, r.yMax - y - 52);
            bool rows = filesForFont || filesForArchive; // no pictures, so show whole names
            int perRow = rows ? 1 : 6; float cell = (outer.width - 20) / perRow, tall = rows ? 28 : cell;
            float folderHeight = Mathf.Ceil(folderList.Count / 3f) * 28;
            float total = folderHeight + Mathf.Max(32, Mathf.Ceil(shownFiles.Count / (float)perRow) * (tall + 4) + 8);
            fileScroll = BeginScroll(outer, fileScroll, total);
            for (int i = 0; i < folderList.Count; i++)
            {
                var row = new Rect((i % 3) * (outer.width - 20) / 3, (i / 3) * 28, (outer.width - 20) / 3 - 4, 26);
                if (ui.Button(row, "▸ " + Path.GetFileName(folderList[i]))) { BrowseImageFolder(folderList[i], inLibrary); EndScroll(); return; }
            }
            for (int i = 0; i < shownFiles.Count; i++)
            {
                string file = shownFiles[i];
                var tile = new Rect((i % perRow) * cell, folderHeight + 6 + (i / perRow) * (tall + 4), cell - 6, tall);
                if (tile.yMax < fileScroll.y || tile.y > fileScroll.y + outer.height) continue;
                Widgets.Fill(tile, ui.Over(tile) ? Theme.Hover : Theme.Button);
                Texture2D thumb = null; if (!filesForFont && !filesForArchive && !fileThumbs.TryGetValue(file, out thumb)) { if (!thumbQueue.Contains(file)) thumbQueue.Enqueue(file); }
                if (thumb != null)
                {
                    var preview = new Rect(tile.x + 8, tile.y + 6, tile.width - 16, tile.height - 30);
                    Widgets.Fill(preview, StampPreviewBackground);
                    GUI.DrawTexture(preview, thumb, ScaleMode.ScaleToFit, true);
                }
                string name = Path.GetFileName(file);
                if (rows) Widgets.Label(new Rect(tile.x + 8, tile.y + 4, tile.width - 16, 20), name, Theme.Text, 13);
                else Widgets.Label(new Rect(tile.x + 4, tile.yMax - 22, tile.width - 8, 20), name, Theme.Text, 11, false, TextAnchor.MiddleCenter);
                ui.Hint(tile, searching ? Path.GetFileName(Path.GetDirectoryName(file)) + " / " + name : name);
                                if (ui.Clicked(tile)) { ChooseFile(file); EndScroll(); return; }
            }
            if (shownFiles.Count == 0 && (searching || folderList.Count == 0))
                Widgets.Dim(new Rect(4, folderHeight + 4, outer.width - 24, 24), filesForArchive ? "No livery ZIP files here." : searching ? "No matching images." : filesForFont ? "No folders or font files here." : "No folders or pictures here.");
            EndScroll();
            bool browse = NativeFileDialog.Available && !filesForArchive && !filesForFont;
            if (fileError.Length > 0) Widgets.Label(new Rect(r.x + 16, r.yMax - 46, r.width - (browse ? 370 : 178), 38), fileError, Theme.Text, 12);
            if (ui.Button(new Rect(r.xMax - 146, r.yMax - 42, 130, 30), "Cancel")) filesOpen = false;
            if (browse && ui.Button(new Rect(r.xMax - 340, r.yMax - 42, 184, 30), "Browse computer...", "Pick a picture that isn't in the library"))
                PickFromComputer("Choose an image", PictureFilter, file => ChooseFile(file));
        }
        static readonly Color StampPreviewBackground = new Color32(133, 139, 149, 255);

        void ChooseFile(string file)
        {
            fileError = "";
            if (filesForArchive) { InspectArchive(file); return; }
            if (filesForFont) { ImportFont(file); return; }
            if (filesForStamp)
            {
                LoadStamp(file); filesOpen = stamp == null; return;
            }
            var o = selected != null && selected.kind == ObjKind.Image ? selected : templates[(int)ObjKind.Image];
            bool done = false; gestureOpen = false;
            Edit(o, () => done = LoadImageInto(o, file));
            if (done) { filesOpen = false; if (IsTemplate(o)) { creating = ObjKind.Image; status = "Click the aircraft to place " + Path.GetFileName(file) + "."; } }
        }
    }
}
