using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace LiveryStudio
{
    // The camouflage card: settings applied to the whole craft, and editing of single splinter shapes.
    public sealed partial class Paint3D
    {
        static readonly string[] CamoNames = { "Base", "Second", "Third", "Fourth" };
        static readonly string[] CamoSetNames = { "Arctic", "Green", "Grey", "Desert" };
        static readonly Color32[][] CamoSets =
        {
            new[] { new Color32(184, 186, 188, 255), new Color32(54, 55, 58, 255), new Color32(250, 250, 250, 255), new Color32(120, 124, 128, 255) },
            new[] { new Color32(63, 91, 66, 255), new Color32(24, 24, 24, 255), new Color32(207, 163, 135, 255), new Color32(110, 120, 74, 255) },
            new[] { new Color32(143, 152, 154, 255), new Color32(79, 99, 107, 255), new Color32(232, 235, 234, 255), new Color32(52, 62, 70, 255) },
            new[] { new Color32(190, 164, 122, 255), new Color32(146, 112, 78, 255), new Color32(104, 88, 62, 255), new Color32(214, 196, 160, 255) }
        };
        readonly Color[] camoColours = { CamoSets[0][0], CamoSets[0][1], CamoSets[0][2], CamoSets[0][3] };
        CamoPattern.Style camoStyle = CamoPattern.Style.Splinter;
        string camoPlaced, camoLook; ConfigNode camoSeen;
        int camoPick = -1; float pickTurn, pickSize = 1, shownTurn, shownSize = 1; Vector2 camoPressed; bool camoPressing;

        Color32[] CamoList()
        {
            var list = new Color32[camoCount];
            for (int i = 0; i < camoCount; i++) list[i] = camoColours[i];
            return list;
        }
        // A change of these places new shapes; a change of those only repaints.
        string PlaceKey() { return camoStyle + " " + camoCount + " " + camoScale.ToString("0.000") + " " + camoDensity.ToString("0.000") + " " + camoSeed; }
        string LookKey() { var text = opacity.ToString("0.000") + " " + CurrentMaterial(); for (int i = 0; i < camoCount; i++) text += ColorUtility.ToHtmlStringRGB(camoColours[i]); return text; }
        bool CamoOn { get { return CamoSheet() != null && LiveryPainter.Instance.CamoSettings != null; } }

        // The settings and shapes travel with the livery.
        void RememberCamo(bool applied)
        {
            var node = new ConfigNode("CAMO");
            node.AddValue("style", camoStyle); node.AddValue("colours", camoCount); node.AddValue("seed", camoSeed);
            node.AddValue("size", camoScale.ToString("R", CultureInfo.InvariantCulture)); node.AddValue("density", camoDensity.ToString("R", CultureInfo.InvariantCulture));
            for (int i = 0; i < 4; i++) node.AddValue("colour", "#" + ColorUtility.ToHtmlStringRGB(camoColours[i]));
            if (camoShapes != null) foreach (var shape in camoShapes) node.AddValue("shape", shape.Write());
            LiveryPainter.Instance.CamoSettings = camoSeen = node;
            camoPlaced = PlaceKey(); camoLook = LookKey();
        }
        void RecallCamo()
        {
            var node = LiveryPainter.Instance.CamoSettings;
            if (node == camoSeen) return;
            camoSeen = node; Unpick(); camoShapes = null; camoPattern = null; if (node == null) return;
            CamoPattern.Style style; int number; float value; Color parsed;
            if (Enum.TryParse(node.GetValue("style"), out style) && Enum.IsDefined(typeof(CamoPattern.Style), style)) camoStyle = style;
            if (int.TryParse(node.GetValue("colours"), out number)) camoCount = Mathf.Clamp(number, 2, 4);
            if (int.TryParse(node.GetValue("seed"), out number)) camoSeed = number;
            if (float.TryParse(node.GetValue("size"), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) camoScale = Mathf.Clamp(value, .5f, 2);
            if (float.TryParse(node.GetValue("density"), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) camoDensity = Mathf.Clamp(value, .5f, 1.8f);
            var colours = node.GetValues("colour");
            for (int i = 0; i < colours.Length && i < 4; i++) if (ColorUtility.TryParseHtmlString(colours[i], out parsed)) camoColours[i] = parsed;
            var shapes = new List<CamoPattern.CamoShape>();
            foreach (var text in node.GetValues("shape")) { var shape = CamoPattern.CamoShape.Read(text); if (shape != null && shapes.Count < 120) shapes.Add(shape); }
            if (shapes.Count > 0) camoShapes = shapes;
            camoPlaced = PlaceKey(); camoLook = LookKey();
        }

        // ---------- single shapes ----------
        void Unpick() { camoPick = -1; camoPressing = false; }
        void Pick1(int index)
        {
            camoPick = index; pickTurn = shownTurn = index < 0 ? 0 : camoShapes[index].Turn; pickSize = shownSize = index < 0 ? 1 : camoShapes[index].Scale;
        }
        // Where a point of the view lies in the pattern's own coordinates.
        bool CamoPoint(Vector2 normalised, out Vector3 at)
        {
            at = default(Vector3); Pick p; if (!Raycast(ViewRay(normalised), out p)) return false;
            var d = p.point - frames[0].centre; float across = Vector3.Dot(d, frames[0].right), height = Vector3.Dot(d, frames[0].normal);
            if (camoFins != null && camoFins.Contains(p.clone.partId)) CamoPattern.Mix2.Unfold(ref across, ref height);
            at = new Vector3(across, height, Vector3.Dot(d, frames[0].up)); return true;
        }
        void CamoDown(Vector2 normalised)
        {
            camoPressing = false; RecallCamo();
            if (!CamoOn) { status = "Press Apply on the camouflage card first."; return; }
            if (camoStyle != CamoPattern.Style.Splinter || camoShapes == null) { status = "Only splinter has separate shapes. Change this camouflage on its card."; return; }
            if (camoPattern == null) PrepareCamo(false);
            camoPattern.Use(camoShapes);
            Vector3 at; if (!CamoPoint(normalised, out at)) { Unpick(); return; }
            Pick1(camoPattern.ShapeAt(at.x, at.y, at.z)); camoPressing = camoPick >= 0; camoPressed = normalised;
            status = camoPick < 0 ? "Base colour here: click a shape." : "Shape picked. Drag to move it, or change it on the card.";
        }
        // A drag of the picked shape moves it by as far as the pointer travelled over the craft.
        void CamoUp(Vector2 normalised)
        {
            if (!camoPressing) return;
            camoPressing = false;
            if (camoPick < 0 || (normalised - camoPressed).magnitude < .006f) return;
            Vector3 from, to; if (!CamoPoint(camoPressed, out from) || !CamoPoint(normalised, out to)) return;
            var shape = camoShapes[camoPick];
            ReplaceShape(shape.Moved(shape.X + to.x - from.x, shape.Y + to.y - from.y, shape.Z + to.z - from.z));
        }
        void ReplaceShape(CamoPattern.CamoShape made)
        {
            int keep = camoPick; camoShapes = new List<CamoPattern.CamoShape>(camoShapes); camoShapes[keep] = made;
            RebuildCamo(false); Pick1(keep);
        }
        void SetShapeColour(int colour)
        {
            var shape = camoShapes[camoPick]; var made = shape.Moved(shape.X, shape.Y, shape.Z); made.Colour = colour; ReplaceShape(made);
        }
        void DeleteShape()
        {
            camoShapes = new List<CamoPattern.CamoShape>(camoShapes); camoShapes.RemoveAt(camoPick); Unpick();
            RebuildCamo(false);
        }
        void DrawShapeOutline(Rect view)
        {
            if (camoPick < 0 || camoShapes == null || Event.current.type != EventType.Repaint) return;
            var shape = camoShapes[camoPick]; var top = frames[0]; int m = shape.Outline.Length / 2;
            // While dragging, the outline follows the pointer.
            var mouse = Event.current.mousePosition; Vector3 from, to;
            var pointer = new Vector2((mouse.x - view.x) / view.width, 1 - (mouse.y - view.y) / view.height);
            if (camoPressing && (pointer - camoPressed).magnitude >= .006f && CamoPoint(camoPressed, out from) && CamoPoint(pointer, out to))
                shape = shape.Moved(shape.X + to.x - from.x, shape.Y + to.y - from.y, shape.Z + to.z - from.z);
            for (int i = 0; i < m; i++)
            {
                Vector2 a, b; bool ok = true; var ends = new Vector2[2];
                for (int k = 0; k < 2; k++)
                {
                    int j = (i + k) % m;
                    var world = top.centre + top.right * (shape.X + shape.Outline[j * 2]) + top.normal * shape.Y + top.up * (shape.Z + shape.Outline[j * 2 + 1]);
                    Vector2 at; ok &= ViewportOf(world, out at); ends[k] = ScreenIn(view, at);
                }
                a = ends[0]; b = ends[1];
                if (ok && view.Contains(a) && view.Contains(b)) Line(a, b, new Color(1, .85f, .2f, .9f), 2);
            }
        }

        // Runs before the view handles the mouse, so clicks on the card don't reach the craft.
        void DrawCamoPanel(Rect view)
        {
            if (tool != Tool.Camo || findings != null || fitPanel) { Unpick(); return; }
            RecallCamo();
            bool on = CamoOn, splinter = camoStyle == CamoPattern.Style.Splinter, picked = on && splinter && camoShapes != null && camoPick >= 0 && camoPick < camoShapes.Count;
            if (on) DrawShapeOutline(view);
            var r = new Rect(view.x + 10, view.y + 46, 300, !on ? 308 : picked ? 460 : 340); Widgets.Fill(r, Theme.Panel); Widgets.Outline(r, Widgets.C(Theme.Hover));
            float x = r.x + 10, y = r.y + 6, w = r.width - 20;
            Widgets.Label(new Rect(x, y, w, 24), "Camouflage", Theme.Text, 14, true); y += 28;
            camoStyle = (CamoPattern.Style)ui.Segments(new Rect(x, y, w, 26), new[] { "Patches", "Splinter", "Digital", "Aggressor" }, (int)camoStyle); y += 34;
            Widgets.Dim(new Rect(x, y, 60, 26), "Colours");
            camoCount = 2 + ui.Segments(new Rect(x + 66, y, 120, 26), new[] { "2", "3", "4" }, camoCount - 2); y += 34;
            for (int i = 0; i < camoCount; i++)
            {
                var spot = new Rect(x + i * 70, y, 60, 28); var target = ColourTarget.Camo1 + i;
                                if (ui.Swatch(spot, camoColours[i], CamoNames[i] + " colour: click, then choose it in the Colour panel", colourTarget == target)) { colourTarget = target; colourOpen = true; }
                Widgets.Dim(new Rect(spot.x, y + 29, 66, 18), CamoNames[i]);
            }
            y += 52;
            for (int i = 0; i < CamoSets.Length; i++)
                if (ui.Button(new Rect(x + i * 71, y, 66, 26), CamoSetNames[i], "Use this set of colours")) for (int k = 0; k < 4; k++) camoColours[k] = CamoSets[i][k];
            y += 36;
            ui.Number("camoScale", new Rect(x, y, w, 24), "Size", ref camoScale, new Widgets.Range(.5f, 2, " %", "0", 100), 56); y += 30;
            ui.Number("camoDensity", new Rect(x, y, w, 24), "Density", ref camoDensity, new Widgets.Range(.5f, 1.8f, " %", "0", 100), 56); y += 34;
            if (!on)
            {
                if (ui.Button(new Rect(x, y, w, 30), "Apply to the whole craft", "Paints it on a layer of its own", false, true, Theme.Accent)) RebuildCamo(true);
            }
            else
            {
                if (ui.Button(new Rect(x, y, 88, 26), "Shuffle", "Another arrangement. Edited shapes are replaced.")) camoSeed++;
                if (ui.Button(new Rect(x + 96, y, 88, 26), "Rebuild", "Place the shapes again for this craft. Edited shapes are replaced.")) camoPlaced = null;
                if (ui.Button(new Rect(x + 192, y, 88, 26), "Remove", "Delete the camouflage layer. Undo brings it back.")) { DeleteSheet(CamoSheet()); Unpick(); }
                y += 34;
                if (splinter) Widgets.Dim(new Rect(x, y, w, 20), picked ? "Picked shape (outlined)" : "Click a shape to edit; drag to move");
                y += 24;
            }
            if (picked && camoPick >= 0)
            {
                Widgets.Dim(new Rect(x, y, 60, 26), "Colour");
                var names = new string[camoCount]; for (int i = 0; i < camoCount; i++) names[i] = (i + 1).ToString();
                int was = Mathf.Min(camoShapes[camoPick].Colour, camoCount - 1), now = ui.Segments(new Rect(x + 66, y, 40 * camoCount, 26), names, was);
                if (now != was) SetShapeColour(now);
                y += 32;
                ui.Number("pickTurn", new Rect(x, y, w, 24), "Turn", ref pickTurn, new Widgets.Range(-180, 180, "°", "0"), 56); y += 30;
                ui.Number("pickSize", new Rect(x, y, w, 24), "Size", ref pickSize, new Widgets.Range(.3f, 2.5f, " %", "0", 100), 56); y += 32;
                if (camoPick >= 0 && ui.Button(new Rect(x, y, 120, 26), "Delete shape")) DeleteShape();
            }
            var e = Event.current;
            // Changes repaint once the mouse is let go, so dragging a slider stays smooth.
            if (e.type == EventType.Repaint && CamoOn && !ModalOpen && !Input.GetMouseButton(0))
            {
                if (PlaceKey() != camoPlaced) { Unpick(); RebuildCamo(true); }
                else if (LookKey() != camoLook) RebuildCamo(false);
                else if (camoPick >= 0 && (pickTurn != shownTurn || pickSize != shownSize)) ReplaceShape(camoShapes[camoPick].To(pickTurn, pickSize));
            }
            if ((e.type == EventType.MouseDown || e.type == EventType.ScrollWheel) && ui.Over(r)) e.Use();
        }
    }
}
