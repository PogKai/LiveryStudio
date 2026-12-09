using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // "Check paint": the list of areas that will not get paint, and their markers on the aircraft.
    public sealed partial class Paint3D
    {
        List<PaintFinding> findings; int findingPicked, findingsSerial;
        const int FindingRows = 9;
        string sizeLine = "", sizeWarning, craftLine = "", pieceLine = ""; bool showSpots;

        void RunPaintCheck()
        {
            var painter = LiveryPainter.Instance; if (painter == null || BusyJob.Active) return;
            Commit(); var found = new List<PaintFinding>(); findings = null; fitPanel = false; StopMatching();
            BusyJob.Run("Checking the paint", CheckSteps(painter, found), message => status = "Paint check failed: " + message);
        }
        IEnumerable<WorkStep> CheckSteps(LiveryPainter painter, List<PaintFinding> found)
        {
            foreach (var step in painter.CheckPaintSteps(found)) { var part = step; part.Fraction *= .4f; yield return part; }
            ConfigNode craft = null;
            foreach (var step in painter.BuildSteps(result => craft = result, true)) { var part = step; part.Fraction = .4f + .55f * step.Fraction; part.Label = "Estimating the size: " + step.Label; yield return part; }
            yield return WorkStep.Blocking(.97f, "Measuring the painted craft");
            sizeLine = "Size estimate unavailable."; sizeWarning = null; pieceLine = "";
            try
            {
                pieceLine = PieceLine(craft); LiveryMerge.Merge(craft); long bytes = LiveryPainter.CraftBytes(craft); bool lmp = LmpSizeCheck;
                sizeLine = CraftSize.Summary(bytes, lmp, LiveryPainter.LmpSizeLimit, LiveryPainter.DefaultSizeLimit);
                sizeWarning = CraftSize.Warning(bytes, lmp, LiveryPainter.LmpSizeLimit, LiveryPainter.DefaultSizeLimit);
                Debug.Log("[Studio] check: " + pieceLine + " " + bytes + " bytes. " + sizeLine + (sizeWarning == null ? "" : " " + sizeWarning));
            }
            catch (Exception e) { Debug.LogWarning("[Studio] size estimate: " + e.Message); }
            craftLine = CraftLine(found); showSpots = false; findings = found; findingPicked = -1; findingsSerial = changeSerial;
            status = "Paint check: " + craftLine + " " + pieceLine;
        }

        void ShowFinding(int index)
        {
            findingPicked = index; var f = findings[index]; Vector3 n = f.Normal.sqrMagnitude < .1f ? Vector3.up : f.Normal;
            Look(Mathf.Atan2(-n.x, -n.z) * Mathf.Rad2Deg, Mathf.Clamp(Mathf.Asin(Mathf.Clamp(n.y, -1, 1)) * Mathf.Rad2Deg, -80, 80));
            target = f.Centre + Shift; dist = Mathf.Clamp(Mathf.Sqrt(f.Area) * 6, 4, 30);
        }

        // The verdict for the whole craft; weapons and gear are never painted, so they are not counted as loss.
        static string CraftLine(List<PaintFinding> found)
        {
            float area = 0; int spots = 0; bool gear = false;
            foreach (var f in found) if (f.Equipment) gear = true; else { area += f.Area; spots++; }
            string line = spots == 0 ? "All of your paint will reach the craft."
                : Mathf.Max(area, .01f).ToString("0.00") + " m² of your paint will not reach the craft (" + spots + (spots == 1 ? " spot)." : " spots).");
            return gear ? line + " Weapons and gear are never painted." : line;
        }
        // How many paint pieces Apply would make, and from which side they come.
        static string PieceLine(ConfigNode craft)
        {
            var perView = new int[4]; int total = 0;
            foreach (var part in craft.GetNodes("PART"))
            {
                string id = part.GetValue("part"); if (id == null || !id.StartsWith(LiveryMerge.PieceName)) continue;
                foreach (var module in part.GetNodes("MODULE"))
                {
                    int order; if (module.GetValue("name") != LiveryMerge.PieceModule || !int.TryParse(module.GetValue("liveryOrder"), out order)) continue;
                    perView[((order % 4) + 4) % 4]++; total++;
                }
            }
            if (total == 0) return "No paint pieces.";
            var sides = new List<string>(); for (int v = 0; v < 4; v++) if (perView[v] > 0) sides.Add(LiveryPainter.ViewNames[v].ToLowerInvariant() + " " + perView[v]);
            return total + (total == 1 ? " paint piece (" : " paint pieces (") + string.Join(", ", sides.ToArray()) + ")";
        }
        const string PieceTip = "A base colour made with Fill > Part recolour adds no pieces.";
        float PieceHeight { get { return 22 + (MaterialShaders ? 20 : 0); } }
        float CraftLineHeight { get { return Widgets.TextHeight(craftLine, 310) + 8; } }
        float WarningHeight { get { return sizeWarning == null ? 0 : Widgets.TextHeight(sizeWarning, 310) + 6; } }
        float SpotsHeight { get { return !showSpots ? 0 : Mathf.Min(findings.Count, FindingRows) * 28 + (findings.Count > FindingRows ? 20 : 0) + (findingPicked >= 0 ? 84 : 0); } }
        float FindingsHeight { get { return 36 + CraftLineHeight + PieceHeight + 24 + WarningHeight + 38 + SpotsHeight; } }
        Rect FindingsRect(Rect view) { return new Rect(view.x + 10, view.y + 46, 330, FindingsHeight); }

        // Runs before the view handles the mouse, so clicks on the panel don't paint.
        void DrawFindings(Rect view)
        {
            if (findings == null) return;
            if (showSpots) DrawFindingMarks(view);
            var r = FindingsRect(view); Widgets.Fill(r, Theme.Panel); Widgets.Outline(r, Widgets.C(Theme.Hover));
            Widgets.Label(new Rect(r.x + 10, r.y + 6, r.width - 44, 24), "Paint check: whole craft", Theme.Text, 14, true);
            if (ui.IconButton(new Rect(r.xMax - 32, r.y + 6, 24, 24), Icon.Close, "Hide the paint check")) { findings = null; return; }
            float y = r.y + 36;
            Widgets.Label(new Rect(r.x + 10, y, r.width - 20, CraftLineHeight), craftLine, Theme.Text, 12, false, TextAnchor.UpperLeft, true); y += CraftLineHeight;
            Widgets.Label(new Rect(r.x + 10, y + 2, r.width - 20, 20), pieceLine, Theme.Text, 12); y += 22;
            if (MaterialShaders) { Widgets.Label(new Rect(r.x + 10, y, r.width - 20, 18), PieceTip, Theme.Dim, 11); y += 20; }
            Widgets.Label(new Rect(r.x + 10, y + 2, r.width - 20, 20), sizeLine, Theme.Dim, 12); y += 24;
            if (sizeWarning != null) { Widgets.Label(new Rect(r.x + 10, y, r.width - 20, WarningHeight), sizeWarning, Theme.Handle, 12, false, TextAnchor.UpperLeft, true); y += WarningHeight; }
            if (ui.Button(new Rect(r.x + 8, y + 4, 100, 26), "Check again", "Run the check on the paint as it is now")) { RunPaintCheck(); return; }
            if (findings.Count > 0 && ui.Button(new Rect(r.x + 114, y + 4, 100, 26), showSpots ? "Hide spots" : "Show spots", "List where paint is lost and mark it on the craft")) { showSpots = !showSpots; findingPicked = -1; return; }
            if (changeSerial != findingsSerial) Widgets.Label(new Rect(r.x + 220, y + 4, r.width - 226, 28), "paint changed", Theme.Dim, 12, false, TextAnchor.MiddleLeft);
            y += 38;
            for (int i = 0; showSpots && i < Mathf.Min(findings.Count, FindingRows); i++)
            {
                var f = findings[i];
                string what = f.Equipment ? "Weapons and gear: never painted" : f.Reason == LossReason.Blocked ? Clip(f.Part, 22) + ": not painted" : LiveryPainter.ViewNames[f.View] + ": " + PaintLoss.Short(f.Reason);
                string row = (i + 1) + ".  " + what + "  (" + f.Area.ToString(f.Area < 1 ? "0.00" : "0.0") + " m²)";
                                if (ui.Button(new Rect(r.x + 8, y, r.width - 16, 25), row, "Look at this area", i == findingPicked, true, Theme.Bar)) ShowFinding(i);
                y += 28;
            }
            if (showSpots && findings.Count > FindingRows) { Widgets.Label(new Rect(r.x + 10, y, r.width - 20, 18), "and " + (findings.Count - FindingRows) + " smaller spots", Theme.Dim, 12); y += 20; }
            if (showSpots && findingPicked >= 0)
            {
                var f = findings[findingPicked];
                Widgets.Label(new Rect(r.x + 10, y + 2, r.width - 20, 80), PaintLoss.Explain(f.Reason, f.Equipment ? null : f.Part, f.OtherView < 0 ? "" : LiveryPainter.ViewNames[f.OtherView]), Theme.Text, 12, false, TextAnchor.UpperLeft, true);
            }
            Event e = Event.current;
            if ((e.type == EventType.MouseDown || e.type == EventType.ScrollWheel) && ui.Over(r)) e.Use();
        }

        bool[][] seenMarks; Matrix4x4 seenFrom; List<PaintFinding> seenList;
        // Which markers the camera can see; worked out again only when the view moves.
        void SeeMarks()
        {
            if (seenList == findings && seenFrom == cam.transform.localToWorldMatrix) return;
            seenList = findings; seenFrom = cam.transform.localToWorldMatrix; seenMarks = new bool[findings.Count][];
            for (int i = 0; i < findings.Count; i++)
            {
                var f = findings[i]; seenMarks[i] = new bool[f.Points.Count];
                for (int k = 0; k < f.Points.Count; k++)
                {
                    Vector3 to = f.Points[k] + Shift - cam.transform.position; float far = to.magnitude; RaycastHit hit;
                    bool faces = f.Reason == LossReason.OffCraft || Vector3.Dot(f.Normals[k], -to) > .05f * far;
                    seenMarks[i][k] = faces && !(Physics.Raycast(cam.transform.position, to / far, out hit, far - .15f, 1 << CloneLayer, QueryTriggerInteraction.Ignore));
                }
            }
        }

        // Dots on the lost paint that face the camera; the picked area is brighter and numbered.
        void DrawFindingMarks(Rect view)
        {
            if (Event.current.type != EventType.Repaint || rt == null) return;
            var saved = GUI.color; Rect panel = FindingsRect(view); SeeMarks();
            for (int i = findings.Count - 1; i >= 0; i--)
            {
                var f = findings[i]; bool picked = i == findingPicked;
                GUI.color = picked ? new Color(1, .1f, .9f, 1) : new Color(1, .45f, 0, .85f); float s = picked ? 6 : 4;
                for (int k = 0; k < f.Points.Count; k++)
                {
                    Vector2 at; if (!seenMarks[i][k]) continue;
                    if (ToView(view, f.Points[k], out at) && !panel.Contains(at)) GUI.DrawTexture(new Rect(at.x - s / 2, at.y - s / 2, s, s), Texture2D.whiteTexture);
                }
                GUI.color = saved; Vector2 label;
                if (i < FindingRows && f.Reason != LossReason.Blocked && Vector3.Dot(f.Normal, -cam.transform.forward) > .05f && ToView(view, f.Centre, out label) && !panel.Contains(label))
                {
                    var box = new Rect(label.x - 11, label.y - 26, 22, 20); Widgets.Fill(box, Theme.Bar);
                    Widgets.Label(box, (i + 1).ToString(), Theme.Text, 12, true, TextAnchor.MiddleCenter);
                }
            }
            GUI.color = saved;
        }
        static string Clip(string text, int length) { return text.Length <= length ? text : text.Substring(0, length - 3) + "..."; }
        bool ToView(Rect view, Vector3 world, out Vector2 at)
        {
            Vector3 s = cam.WorldToScreenPoint(world + Shift); at = new Vector2(view.x + s.x * view.width / rt.width, view.y + (rt.height - s.y) * view.height / rt.height);
            return s.z > 0 && view.Contains(at);
        }
    }
}
