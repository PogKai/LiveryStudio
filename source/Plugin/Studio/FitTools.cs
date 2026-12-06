using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // "Adjust fit": what to check after fitting, moving matching sides together, and matching points.
    public sealed partial class Paint3D
    {
        bool fitPanel, bothSides, matching;
        Vector2 fitScroll;
        readonly HashSet<int> fitSeen = new HashSet<int>(), fitLinked = new HashSet<int>();
        // match points, in metres from the matched view's frame centre; "pending" is a first click waiting for its target
        readonly List<P2> matchFrom = new List<P2>(), matchTo = new List<P2>();
        int matchView = -1; P2? pending;

        void OpenFitPanel() { fitPanel = true; findings = null; fitScroll = Vector2.zero; fitSeen.Clear(); StopMatching(); }
        void ResetFitTools() { fitPanel = false; bothSides = false; fitFlags.Clear(); fitSeen.Clear(); fitLinked.Clear(); StopMatching(); }
        void StopMatching() { matching = false; matchView = -1; pending = null; matchFrom.Clear(); matchTo.Clear(); }

        // ---------- both sides ----------
        void SetBothSides(bool on)
        {
            if (on == bothSides) return; bothSides = on; ObjectUndoPoint();
            if (on)
            {
                var keep = selected; int pairs = 0;
                foreach (var o in new List<PaintObject>(paintObjects))
                {
                    if (Twins(o).Count > 0) continue;
                    if (AdoptCopy(o, .6f)) { pairs++; fitLinked.Add(o.id); }
                }
                selected = keep;
                status = pairs == 0 ? "No unlinked markings had a matching copy on the other side. Linked ones already move together."
                    : pairs + (pairs == 1 ? " pair" : " pairs") + " linked: moving one side moves the other.";
            }
            else
            {
                foreach (var o in paintObjects)
                    if (fitLinked.Contains(o.id)) { var q = Pair(o); if (q != null) q.pairId = 0; o.pairId = 0; }
                fitLinked.Clear(); status = "The sides move separately again.";
            }
            Debug.Log("[Studio] both sides " + on + ": " + status);
        }

        // ---------- match points ----------
        P2 OnView(int view, Vector3 world) { var f = frames[view]; var d = world - f.centre; return new P2(Vector3.Dot(d, f.right), Vector3.Dot(d, f.up)); }
        Vector3 FromView(int view, P2 p) { var f = frames[view]; return f.centre + f.right * p.x + f.up * p.y; }

        void StartMatching()
        {
            StopMatching(); matching = true; selected = null; SelectGroup(null); SetTool(Tool.Select);
            status = "Click a spot on the paint, then where it belongs. Right-drag still turns the view.";
        }
        // True when the click was used for matching.
        bool MatchDown(Vector2 normalised)
        {
            if (!matching) return false;
            if (!Raycast(ViewRay(normalised), out Pick hit)) { status = "Click on the aircraft."; return true; }
            if (matchView < 0) matchView = FacingView(null);
            AddMatchPoint(OnView(matchView, hit.point));
            return true;
        }
        void AddMatchPoint(P2 spot)
        {
            if (pending == null)
            {
                foreach (var other in matchFrom) if ((other - spot).x * (other - spot).x + (other - spot).y * (other - spot).y < .0025f) { status = "That spot is already used."; return; }
                pending = spot; status = "Now click where it belongs.";
            }
            else { matchFrom.Add(pending.Value); matchTo.Add(spot); pending = null; status = matchFrom.Count + (matchFrom.Count == 1 ? " pair." : " pairs.") + " Add more or press Stretch to match."; }
        }

        // Stretches the paint, imported layers and markings of the matched view so each pair lines up. One undo step.
        void ApplyMatch()
        {
            if (matchFrom.Count == 0 || matchView < 0) return;
            var views = new List<int> { matchView };
            if (bothSides && matchView >= 2) views.Add(5 - matchView); // the two side views
            var pictures = new List<LiveryPaintLayer>(); foreach (var name in GroupNames()) pictures.AddRange(Pictures(name));
            var step = new Step { objs = SnapshotObjects(), placed = PlacementsOf(pictures) };
            int moved = 0;
            try
            {
                foreach (int view in views)
                {
                    var from = matchFrom.ToArray(); var to = matchTo.ToArray();
                    if (view != matchView)
                        for (int i = 0; i < from.Length; i++)
                        {
                            from[i] = OnView(view, MirrorPoint(FromView(matchView, from[i])));
                            to[i] = OnView(view, MirrorPoint(FromView(matchView, to[i])));
                        }
                    var forward = MatchMap.Fit(from, to); var back = MatchMap.Fit(to, from);
                    StretchImported(view, forward);
                    StretchSheets(view, back, step);
                    moved += StretchObjects(view, forward);
                    MarkAll(view);
                }
            }
            catch (ArgumentException e) { status = e.Message; return; }
            undo.Add(step); redo.Clear(); TrimUndo(); Touch();
            Debug.Log("[Studio] matched " + matchFrom.Count + " points on " + views.Count + " view(s), moved " + moved + " markings");
            StopMatching(); status = "Stretched to match. Undo puts it back.";
        }
        void StretchImported(int view, MatchMap map)
        {
            foreach (var name in GroupNames())
            {
                var here = Pictures(name, view); if (here.Count == 0) continue;
                var warp = WarpOf(name, view); if (warp == null) continue;
                bool fresh = true; foreach (var p in Pictures(name)) fresh &= !p.Placed;
                if (fresh) { var pivot = GroupPivot(name); foreach (var p in Pictures(name)) p.placePivot = pivot; }
                var next = warp;
                for (int i = 0; i < LayerWarp.Points; i++)
                    next = LayerWarp.Pulled(next, i, WarpHidden(here[0], view, map.Apply(WarpShown(here[0], view, LayerWarp.Point(warp, i)))));
                foreach (var p in here) p.placeWarp = LayerWarp.Flat(next) ? null : next;
                underStale[view] = true;
            }
        }
        void StretchSheets(int view, MatchMap back, Step step)
        {
            var f = frames[view]; int w = cw[view], h = ch[view];
            foreach (var sheet in sheets)
            {
                var source = PixelsOf(sheet, view); if (Blank(source)) continue;
                var materials = MaterialsOf(sheet, view) ?? new byte[w * h];
                var pixels = new Color32[w * h]; var mats_ = new byte[w * h];
                System.Threading.Tasks.Parallel.For(0, h, y =>
                {
                    for (int x = 0; x < w; x++)
                    {
                        var at = back.Apply(new P2(((x + .5f) / w - .5f) * f.width, ((y + .5f) / h - .5f) * f.height));
                        float sx = (at.x / f.width + .5f) * w - .5f, sy = (at.y / f.height + .5f) * h - .5f;
                        int x0 = (int)Math.Floor(sx), y0 = (int)Math.Floor(sy); float ax = sx - x0, ay = sy - y0;
                        float r = 0, g = 0, b = 0, a = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            int px_ = x0 + (k & 1), py_ = y0 + (k >> 1); if (px_ < 0 || py_ < 0 || px_ >= w || py_ >= h) continue;
                            var c = source[py_ * w + px_]; float share = ((k & 1) == 0 ? 1 - ax : ax) * (k < 2 ? 1 - ay : ay) * c.a;
                            r += c.r * share; g += c.g * share; b += c.b * share; a += share;
                        }
                        if (a < .5f) continue;
                        pixels[y * w + x] = new Color32((byte)(r / a + .5f), (byte)(g / a + .5f), (byte)(b / a + .5f), (byte)Math.Min(255f, a + .5f));
                        int nx = Mathf.Clamp(x0 + (ax < .5f ? 0 : 1), 0, w - 1), ny = Mathf.Clamp(y0 + (ay < .5f ? 0 : 1), 0, h - 1);
                        mats_[y * w + x] = materials[ny * w + nx];
                    }
                });
                step.px[sheet.id * 4 + view] = source; step.mi[sheet.id * 4 + view] = materials;
                SetPixels(sheet, view, pixels, mats_);
            }
        }
        int StretchObjects(int view, MatchMap map)
        {
            int moved = 0;
            foreach (var o in paintObjects)
            {
                if (o.view != view) continue;
                var was = OnView(view, CentreOf(o).point); var now = map.Apply(was);
                if (Math.Abs(now.x - was.x) + Math.Abs(now.y - was.y) < .005f) continue;
                MarkObject(o);
                var f = frames[view]; o.world = CentreOf(o).point + f.right * (now.x - was.x) + f.up * (now.y - was.y);
                if (!SeatObject(o, out float slid)) fitFlags[o.id] = "no surface";
                else if (slid > .05f) fitFlags[o.id] = "moved " + slid.ToString("0.0") + " m";
                else fitFlags.Remove(o.id);
                MarkObject(o); moved++;
            }
            return moved;
        }

        // ---------- panel ----------
        const float FitRow = 28;
        List<PaintObject> FitFlagged() { return paintObjects.FindAll(o => fitFlags.ContainsKey(o.id)); }
        Rect FitRect(Rect view)
        {
            float list = 0;
            if (!matching)
            {
                int flagged = FitFlagged().Count, others = paintObjects.Count - flagged, groups = importedLayers > 0 ? GroupNames().Count : 0;
                list = (flagged > 0 ? 22 + flagged * FitRow : 0) + (others > 0 ? 22 + others * FitRow : 0) + (groups > 0 ? 22 + groups * FitRow : 0);
            }
            float fixedPart = matching ? 36 + 66 + 38 : 36 + 28 + 38;
            return new Rect(view.x + 10, view.y + 46, 330, Mathf.Min(view.height - 60, fixedPart + list));
        }
        // Runs before the view handles the mouse, like the paint check.
        void DrawFitPanel(Rect view)
        {
            if (!fitPanel) return;
            if (matching) DrawMatchMarks(view);
            var r = FitRect(view); Widgets.Fill(r, Theme.Panel); Widgets.Outline(r, Widgets.C(Theme.Hover));
            Widgets.Label(new Rect(r.x + 10, r.y + 6, r.width - 44, 24), matching ? "Match points" : "Adjust fit", Theme.Text, 14, true);
            if (ui.IconButton(new Rect(r.xMax - 32, r.y + 6, 24, 24), Icon.Close, "Close")) { fitPanel = false; StopMatching(); return; }
            float y = r.y + 36;
            if (matching)
            {
                Widgets.Label(new Rect(r.x + 10, y, r.width - 20, 62), (matchView < 0 ? "Turn to a side, top or bottom first. " : LiveryPainter.ViewNames[matchView] + " view, " + matchFrom.Count + " pairs. ")
                    + (pending == null ? "Click a spot on the paint." : "Now click where it belongs."), Theme.Text, 12, false, TextAnchor.UpperLeft, true); y += 66;
                if (FitButton(r.x + 8, y, 118, "matchapply", "Stretch to match", matchFrom.Count > 0)) { ApplyMatch(); return; }
                if (FitButton(r.x + 132, y, 90, "matchback", "Remove last", matchFrom.Count > 0 || pending != null))
                {
                    if (pending != null) pending = null; else { matchFrom.RemoveAt(matchFrom.Count - 1); matchTo.RemoveAt(matchTo.Count - 1); }
                }
                if (FitButton(r.x + 228, y, 94, "matchcancel", "Cancel", true)) StopMatching();
            }
            else
            {
                var toggle = new Rect(r.x + 8, y, r.width - 16, 24);                 if (ui.Button(toggle, "Move both sides together: " + (bothSides ? "On" : "Off"), "Link markings that have a matching copy on the other side", bothSides)) SetBothSides(!bothSides);
                y += 28;
                var outer = new Rect(r.x + 2, y, r.width - 4, r.yMax - 38 - y);
                var flagged = FitFlagged(); var others = paintObjects.FindAll(o => !fitFlags.ContainsKey(o.id));
                var groups = importedLayers > 0 ? GroupNames() : new List<string>();
                float content = (flagged.Count > 0 ? 22 + flagged.Count * FitRow : 0) + (others.Count > 0 ? 22 + others.Count * FitRow : 0) + (groups.Count > 0 ? 22 + groups.Count * FitRow : 0);
                fitScroll = BeginScroll(outer, fitScroll, content);
                float at = 0, w = outer.width - 16;
                FitSection("Check these", flagged, ref at, w, "fitflag");
                FitSection("Markings", others, ref at, w, "fitmark");
                if (groups.Count > 0) { Widgets.Label(new Rect(6, at, w, 20), "Layers", Theme.Dim, 12, true); at += 22; }
                foreach (var name in groups)
                {
                    bool shown = false; foreach (var p in Pictures(name)) shown |= p.visible;
                    var eye = new Rect(6, at + 2, 22, 22);
                    ui.DrawIcon(new Rect(eye.x + 2, eye.y + 2, 18, 18), shown ? Icon.Eye : Icon.EyeOff, Widgets.C(shown ? Theme.Text : Theme.Dim));
                    if (ui.Clicked(eye)) { gestureOpen = false; GroupUndoPoint(name); gestureOpen = false; foreach (var p in Pictures(name)) p.visible = !shown; for (int v = 0; v < 4; v++) underStale[v] = true; }
                    if (ui.Button(new Rect(32, at, w - 34, FitRow - 3), Clip(name, 34), "Select this layer", group == name, true, Theme.Bar)) { SelectGroup(name); int v = FacingView(name); if (v >= 0) LookFrom(frames[v].normal); }
                    at += FitRow;
                }
                EndScroll();
                if (FitButton(r.x + 8, r.yMax - 32, 130, "matchstart", "Match points", true)) StartMatching();
            }
            Event e = Event.current;
            if ((e.type == EventType.MouseDown || e.type == EventType.ScrollWheel) && ui.Over(r)) e.Use();
        }
        bool FitButton(float x, float y, float width, string id, string label, bool enabled)
        {
            var area = new Rect(x, y, width, 26);             return ui.Button(area, label, null, false, enabled);
        }
        void FitSection(string heading, List<PaintObject> list, ref float at, float w, string id)
        {
            if (list.Count == 0) return;
            Widgets.Label(new Rect(6, at, w, 20), heading, Theme.Dim, 12, true); at += 22;
            for (int i = 0; i < list.Count; i++, at += FitRow)
            {
                var o = list[i]; var eye = new Rect(6, at + 2, 22, 22);
                ui.DrawIcon(new Rect(eye.x + 2, eye.y + 2, 18, 18), o.visible ? Icon.Eye : Icon.EyeOff, Widgets.C(o.visible ? Theme.Text : Theme.Dim));
                if (ui.Clicked(eye)) { ObjectUndoPoint(); MarkObject(o); o.visible = !o.visible; MarkObject(o); }
                var row = new Rect(32, at, w - 34, FitRow - 3);                 bool flagged = fitFlags.TryGetValue(o.id, out string why);
                string name = o.name.StartsWith("Image: ", StringComparison.Ordinal) ? o.name.Substring(7) : o.name;
                string label = (flagged && fitSeen.Contains(o.id) ? "✓ " : "") + Clip(name, flagged ? 20 : 34) + (flagged ? ", " + why : "");
                if (ui.Button(row, label, flagged ? o.name + " " + why : "Select and look at it", selected == o, true, Theme.Bar)) ShowMarking(o);
            }
        }
        void ShowMarking(PaintObject o)
        {
            SetTool(Tool.Select); SelectGroup(null); selected = o; fitSeen.Add(o.id);
            var pick = CentreOf(o); LookFrom(pick.normal.sqrMagnitude < .1f ? frames[o.view].normal : pick.normal);
            target = pick.point + Shift; dist = Mathf.Clamp(Mathf.Max(o.widthM, o.heightM) * 5, 4, 30);
        }
        void LookFrom(Vector3 n) { Look(Mathf.Atan2(-n.x, -n.z) * Mathf.Rad2Deg, Mathf.Clamp(Mathf.Asin(Mathf.Clamp(n.y, -1, 1)) * Mathf.Rad2Deg, -80, 80)); }

        void DrawMatchMarks(Rect view)
        {
            if (Event.current.type != EventType.Repaint || rt == null || matchView < 0) return;
            for (int i = 0; i < matchFrom.Count; i++)
            {
                if (!ToView(view, MarkSpot(matchFrom[i]), out Vector2 a) || !ToView(view, MarkSpot(matchTo[i]), out Vector2 b)) continue;
                Line(a, b, Color.white, 1); Dot(a, 6, new Color(1, .55f, 0)); Dot(b, 6, new Color(.2f, 1, .4f));
            }
            if (pending != null && ToView(view, MarkSpot(pending.Value), out Vector2 p)) Dot(p, 6, new Color(1, .55f, 0));
        }
        // The point on the craft under a view position, for drawing its dot.
        Vector3 MarkSpot(P2 at) { var spot = FromView(matchView, at); return SeatPick(spot, frames[matchView].normal, out Pick hit, out _) ? hit.point : spot; }
    }
}
