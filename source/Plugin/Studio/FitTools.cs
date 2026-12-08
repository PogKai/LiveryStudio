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

        void OpenFitPanel() { fitPanel = true; findings = null; fitScroll = Vector2.zero; fitSeen.Clear(); StopMatching(); EndPins(); if (fitBox[0] == null) ResetFitBox(); }
        void ResetFitTools() { fitPanel = false; bothSides = false; fitStep = 1; fitFlags.Clear(); fitSpots.Clear(); fitSeen.Clear(); fitLinked.Clear(); StopMatching(); EndPins(); for (int v = 0; v < 4; v++) fitBox[v] = null; fitBasePx = null; fitBaseMi = null; }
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
                    StretchImported(view, forward.Apply);
                    StretchSheets(view, back.Apply, step);
                    moved += StretchObjects(view, forward.Apply);
                    MarkAll(view);
                }
            }
            catch (ArgumentException e) { status = e.Message; return; }
            undo.Add(step); redo.Clear(); TrimUndo(); Touch();
            Debug.Log("[Studio] matched " + matchFrom.Count + " points on " + views.Count + " view(s), moved " + moved + " markings");
            StopMatching(); status = "Stretched to match. Undo puts it back.";
        }
        // "fine" moves the layer onto a grid close enough to follow pins.
        void StretchImported(int view, Func<P2, P2> map, string only = null, bool fine = false)
        {
            foreach (var name in only == null ? GroupNames() : new List<string> { only })
            {
                var here = Pictures(name, view); if (here.Count == 0) continue;
                var warp = WarpOf(name, view); if (warp == null) continue;
                bool fresh = true; foreach (var p in Pictures(name)) fresh &= !p.Placed;
                if (fresh) { var pivot = GroupPivot(name); foreach (var p in Pictures(name)) p.placePivot = pivot; }
                if (fine) { float reach = 32 * Mathf.Max(warp[2] - warp[0], warp[3] - warp[1]); warp = LayerWarp.Fine(warp, reach <= 8 ? 9 : reach <= 16 ? 17 : LayerWarp.MaxSide); }
                var first = here[0]; var next = LayerWarp.PulledAll(warp, at => WarpHidden(first, view, map(WarpShown(first, view, at))));
                foreach (var p in here) p.placeWarp = LayerWarp.Flat(next) ? null : next;
                underStale[view] = true;
            }
        }
        // "from" holds earlier paint to draw from in place of what the layers hold now.
        void StretchSheets(int view, Func<P2, P2> back, Step step, Dictionary<int, Color32[]> from = null, Dictionary<int, byte[]> fromMaterials = null)
        {
            var f = frames[view]; int w = cw[view], h = ch[view];
            foreach (var sheet in sheets)
            {
                int key = sheet.id * 4 + view; var current = PixelsOf(sheet, view); var source = current; var materials = MaterialsOf(sheet, view);
                if (from != null && from.TryGetValue(key, out Color32[] kept)) { source = kept; materials = fromMaterials[key]; }
                if (Blank(source)) continue;
                if (materials == null) materials = new byte[w * h];
                var pixels = new Color32[w * h]; var mats_ = new byte[w * h];
                System.Threading.Tasks.Parallel.For(0, h, y =>
                {
                    for (int x = 0; x < w; x++)
                    {
                        var at = back(new P2(((x + .5f) / w - .5f) * f.width, ((y + .5f) / h - .5f) * f.height));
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
                step.px[key] = current ?? new Color32[w * h]; step.mi[key] = MaterialsOf(sheet, view) ?? new byte[w * h];
                SetPixels(sheet, view, pixels, mats_);
            }
        }
        int StretchObjects(int view, Func<P2, P2> map, List<PaintObject> only = null, float resize = 1)
        {
            int moved = 0;
            foreach (var o in only ?? paintObjects.FindAll(q => q.view == view))
            {
                var was = OnView(view, CentreOf(o).point); var now = map(was);
                if (Math.Abs(now.x - was.x) + Math.Abs(now.y - was.y) < .005f && Math.Abs(resize - 1) < 1e-4f) continue;
                MarkObject(o);
                var f = frames[view]; o.world = CentreOf(o).point + f.right * (now.x - was.x) + f.up * (now.y - was.y);
                o.widthM = Mathf.Clamp(o.widthM * resize, ObjectTransform.MinSize, ObjectTransform.MaxSize); o.heightM = Mathf.Clamp(o.heightM * resize, ObjectTransform.MinSize, ObjectTransform.MaxSize);
                bool seated = SeatObject(o, out float slid); FlagFit(o, seated, slid);
                MarkObject(o); moved++;
            }
            return moved;
        }

        // ---------- panel ----------
        const float FitRow = 28;
        List<PaintObject> FitFlagged() { return paintObjects.FindAll(o => fitFlags.ContainsKey(o.id)); }
        // Flagged markings first: the order Next and Previous walk through.
        List<PaintObject> FitOrder() { var list = FitFlagged(); list.AddRange(paintObjects.FindAll(o => !fitFlags.ContainsKey(o.id))); return list; }
        bool FitHasPaint()
        {
            if (importedLayers > 0) return true;
            foreach (var sheet in sheets) for (int v = 0; v < 4; v++) if (!Blank(PixelsOf(sheet, v))) return true;
            return false;
        }

        // Straight after a fit: step 1 seen from above, with the whole livery in its box.
        void BeginFitFlow()
        {
            fitPending = false; if (paintObjects.Count == 0 && !FitHasPaint()) return;
            OpenFitPanel(); ResetFitBox(); SetTool(Tool.Select); SetFitStep(FitHasPaint() ? 1 : 2); if (fitStep == 1) ShowSide(0);
        }
        void SetFitStep(int step)
        {
            fitStep = step; fitScroll = Vector2.zero; StopMatching(); EndPins(); selected = null; SelectGroup(null);
            if (step == 1) { status = "Step 1: drag the box to line the paint up with this aircraft."; return; }
            if (!bothSides && paintObjects.Count > 1) SetBothSides(true);
            var order = FitOrder(); if (order.Count > 0) ShowMarking(order[0]);
            status = "Step 2: drag each marking where it belongs.";
        }
        void FinishFit() { fitPanel = false; StopMatching(); EndPins(); status = "Fit finished. Save it under File to keep it."; }
        // A flagged marking that has been moved since is settled.
        void SettleFitFlags()
        {
            if (objectDrag || handleDrag >= 0 || fitSpots.Count == 0) return;
            foreach (var o in paintObjects)
                if (fitSpots.TryGetValue(o.id, out Vector3 left) && (FitSpot(o) - left).sqrMagnitude > 1e-4f) { fitFlags.Remove(o.id); fitSpots.Remove(o.id); fitSeen.Add(o.id); }
        }

        Rect FitRect(Rect view)
        {
            float body;
            if (matching) body = 66 + 38;
            else if (pinning) body = 78 + 28 + 32 + 34;
            else if (fitStep == 1) { int groups = importedLayers > 0 ? GroupNames().Count : 0; body = 30 + 78 + FitRow + (groups > 0 ? 22 + groups * FitRow : 0) + 42; }
            else { int flagged = FitFlagged().Count, others = paintObjects.Count - flagged; body = 30 + 44 + 28 + (flagged > 0 ? 22 + flagged * FitRow : 0) + (others > 0 ? 22 + others * FitRow : 0) + 76; }
            return new Rect(view.x + 10, view.y + 46, 330, Mathf.Min(view.height - 110, 36 + body));
        }
        // Runs before the view handles the mouse, like the paint check.
        void DrawFitPanel(Rect view)
        {
            if (fitPending && partsBuilt && cam != null) BeginFitFlow();
            if (!fitPanel) return;
            if (Event.current.type == EventType.Repaint) SettleFitFlags();
            if (matching) DrawMatchMarks(view);
            var r = FitRect(view); Widgets.Fill(r, Theme.Panel); Widgets.Outline(r, Widgets.C(Theme.Hover));
            Widgets.Label(new Rect(r.x + 10, r.y + 6, r.width - 44, 24), matching ? "Match points" : pinning ? "Pins" : "Fit to this aircraft", Theme.Text, 14, true);
            if (ui.IconButton(new Rect(r.xMax - 32, r.y + 6, 24, 24), Icon.Close, "Close")) { fitPanel = false; StopMatching(); EndPins(); return; }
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
            else if (pinning) PinPanel(r, y);
            else
            {
                float half = (r.width - 20) / 2; var one = new Rect(r.x + 8, y, half, 26); var two = new Rect(r.x + 12 + half, y, half, 26);
                                if (ui.Button(one, "1  Paint", "Move and resize the whole livery", fitStep == 1) && fitStep != 1) SetFitStep(1);
                if (ui.Button(two, "2  Markings (" + paintObjects.Count + ")", "Put each marking where it belongs", fitStep == 2, paintObjects.Count > 0) && fitStep != 2) SetFitStep(2);
                y += 30;
                if (fitStep == 1) PaintStep(r, y); else MarkingStep(r, y);
            }
            Event e = Event.current;
            if ((e.type == EventType.MouseDown || e.type == EventType.ScrollWheel) && ui.Over(r)) e.Use();
        }
        void PaintStep(Rect r, float y)
        {
            Widgets.Label(new Rect(r.x + 10, y, r.width - 20, 88), "Drag inside the green box to move the whole livery. White corner squares resize it. Yellow side squares change only its length, width or height. Every side follows. Pins then pull single spots into place.", Theme.Text, 12, false, TextAnchor.UpperLeft, true); y += 78;
            var outer = new Rect(r.x + 2, y, r.width - 4, r.yMax - 42 - y);
            var groups = importedLayers > 0 ? GroupNames() : new List<string>();
            fitScroll = BeginScroll(outer, fitScroll, FitRow + (groups.Count > 0 ? 22 + groups.Count * FitRow : 0));
            float at = 0, w = outer.width - 16;
            var whole = new Rect(6, at, w - 8, FitRow - 3);             if (ui.Button(whole, "Whole livery", "Show the box round the whole livery", group == null && selected == null, true, Theme.Bar)) { selected = null; SelectGroup(null); SetTool(Tool.Select); }
            at += FitRow;
            if (groups.Count > 0) { Widgets.Label(new Rect(6, at, w, 20), "One layer at a time", Theme.Dim, 12, true); at += 22; }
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
            if (FitButton(r.x + 8, r.yMax - 34, 120, "pinstart", "Pins", true)) StartPins();
            bool marks = paintObjects.Count > 0;
            if (FitButton(r.xMax - 158, r.yMax - 34, 150, "fitnext", marks ? "Next: markings" : "Done", true)) { if (marks) SetFitStep(2); else FinishFit(); }
        }
        void MarkingStep(Rect r, float y)
        {
            var order = FitOrder(); int left = fitFlags.Count == 0 ? 0 : FitFlagged().Count;
            Widgets.Label(new Rect(r.x + 10, y, r.width - 20, 40), (left == 0 ? "No marking needs checking. " : left + (left == 1 ? " marking needs" : " markings need") + " checking. ") + "Drag a marking to move it. Its flag clears once it has moved.", Theme.Text, 12, false, TextAnchor.UpperLeft, true); y += 44;
            var toggle = new Rect(r.x + 8, y, r.width - 16, 24);             if (ui.Button(toggle, "Move both sides together: " + (bothSides ? "On" : "Off"), "Link markings that have a matching copy on the other side", bothSides)) SetBothSides(!bothSides);
            y += 28;
            var outer = new Rect(r.x + 2, y, r.width - 4, r.yMax - 76 - y);
            var flagged = order.GetRange(0, left); var others = order.GetRange(left, order.Count - left);
            fitScroll = BeginScroll(outer, fitScroll, (flagged.Count > 0 ? 22 + flagged.Count * FitRow : 0) + (others.Count > 0 ? 22 + others.Count * FitRow : 0));
            float at = 0, w = outer.width - 16;
            FitSection("Check these", flagged, ref at, w, "fitflag");
            FitSection("Markings", others, ref at, w, "fitmark");
            EndScroll();
            int now = selected == null ? -1 : order.IndexOf(selected); float by = r.yMax - 68;
            if (FitButton(r.x + 8, by, 100, "fitprev", "Previous", order.Count > 1)) ShowMarking(order[(now <= 0 ? order.Count : now) - 1]);
            if (FitButton(r.x + 114, by, 100, "fitnextmark", "Next", order.Count > 1)) ShowMarking(order[(now + 1) % order.Count]);
            if (FitButton(r.x + 220, by, 102, "fitremove", "Remove", selected != null))
            {
                var twins = Twins(selected); var next = order.Find(o => o != selected && !twins.Contains(o) && order.IndexOf(o) > now) ?? order.Find(o => o != selected && !twins.Contains(o));
                DeleteObject(selected); if (next != null) ShowMarking(next);
            }
            if (FitButton(r.x + 8, r.yMax - 34, 120, "fitback", "Back to paint", true)) SetFitStep(1);
            if (FitButton(r.xMax - 108, r.yMax - 34, 100, "fitdone", "Done", true)) FinishFit();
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
                var picture = Thumb(o); if (picture != null && Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(32, at + 1, 24, 24), picture, ScaleMode.ScaleToFit);
                var row = new Rect(60, at, w - 62, FitRow - 3);                 bool flagged = fitFlags.TryGetValue(o.id, out string why);
                string name = o.name.StartsWith("Image: ", StringComparison.Ordinal) ? o.name.Substring(7) : o.name;
                if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                string label = (fitSeen.Contains(o.id) ? "✓ " : "") + Clip(name, flagged ? 17 : 30) + (flagged ? ", " + why : "");
                string tip = !flagged ? "Select and look at it" : why == "no surface" ? "Nothing here takes paint. Drag it onto the aircraft, or remove it." : "It was " + why + " to reach the aircraft. Check where it sits.";
                if (ui.Button(row, label, tip, selected == o, true, Theme.Bar)) ShowMarking(o);
            }
        }
        void ShowMarking(PaintObject o)
        {
            SetTool(Tool.Select); SelectGroup(null); selected = o; fitSeen.Add(o.id);
            // seen square-on from its own side, far enough back to show what is round it
            LookFrom(frames[o.view].normal);
            target = CentreOf(o).point + Shift; dist = Mathf.Clamp(Mathf.Max(Mathf.Max(o.widthM, o.heightM) * 8, craftBounds.size.magnitude * .7f), 4, 60);
        }
        // Faces that point mostly up or down keep the nose the usual way round.
        void LookFrom(Vector3 n) { Look(Mathf.Abs(n.y) > .75f ? 0 : Mathf.Atan2(-n.x, -n.z) * Mathf.Rad2Deg, Mathf.Clamp(Mathf.Asin(Mathf.Clamp(n.y, -1, 1)) * Mathf.Rad2Deg, -80, 80)); }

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
