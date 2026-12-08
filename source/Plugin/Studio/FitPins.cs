using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Adjust fit: pins. Drag a spot of paint to where it belongs; the rest of that side holds still. See docs/fit-flow.md.
    public sealed partial class Paint3D
    {
        // From and To are metres from the side's frame centre; Start is the spot first pressed, for drawing.
        sealed class Pin { public int View; public P2 From, To; public Vector3 Start; public Pin Twin; }
        const int PinGrid = 33;
        bool pinning, pinMirror = true, pinApplying, pinMoved; int pinReach = 1;
        readonly List<Pin> pins = new List<Pin>(); Pin pinDrag, pinPicked;
        // everything as it was before the first pin; pins are always applied to this, so they stay adjustable
        Step pinStep; readonly bool[] pinTouched = new bool[4]; float pinLast;

        void StartPins()
        {
            StopMatching(); selected = null; SelectGroup(null); SetTool(Tool.Select); EndPins();
            pinning = true; status = "Press on the paint and drag it to where it belongs.";
        }
        void EndPins()
        {
            if (!pinning) return;
            pinning = false; pinDrag = pinPicked = null; pins.Clear(); pinStep = null; LiveryPainter.Instance.PreviewSide = 2048;
            for (int v = 0; v < 4; v++) pinTouched[v] = false;
        }

        Vector3 PinWorld(Pin pin) { var f = frames[pin.View]; return pin.Start + f.right * (pin.To.x - pin.From.x) + f.up * (pin.To.y - pin.From.y); }
        // The craft's left and right are taken to match about the middle of the top view.
        Vector3 AcrossCraft(Vector3 world) { var f = frames[0]; return world - 2 * Vector3.Dot(world - f.centre, f.right) * f.right; }
        void AddTwin(Pin pin)
        {
            if (pin.View < 2 && Mathf.Abs(Vector3.Dot(pin.Start - frames[0].centre, frames[0].right)) < .15f) return; // on the centre line
            int view = pin.View >= 2 ? 5 - pin.View : pin.View; var start = AcrossCraft(pin.Start); var at = OnView(view, start);
            foreach (var other in pins) if (other.View == view && (other.From - at).Length < .08f) return;
            var twin = new Pin { View = view, Start = start, From = at, To = at, Twin = pin }; pin.Twin = twin; pins.Add(twin);
        }
        void MovePin(Pin pin, P2 to)
        {
            pin.To = InFrame(pin.View, to); if (pin.Twin == null) return;
            pin.Twin.To = InFrame(pin.Twin.View, pin.Twin.From + (OnView(pin.Twin.View, AcrossCraft(FromView(pin.View, pin.To))) - OnView(pin.Twin.View, AcrossCraft(FromView(pin.View, pin.From)))));
        }
        P2 InFrame(int view, P2 p) { var f = frames[view]; return new P2(Mathf.Clamp(p.x, -f.width / 2, f.width / 2), Mathf.Clamp(p.y, -f.height / 2, f.height / 2)); }
        void RemovePin(Pin pin) { pins.Remove(pin); if (pin.Twin != null) pins.Remove(pin.Twin); if (pinPicked == pin || pinPicked == pin.Twin) pinPicked = null; }

        // True when the press was used for a pin.
        bool PinDown(Vector2 mouse, Vector2 normalised, Rect view)
        {
            if (!pinning) return false;
            Pin near = null; float best = 13;
            foreach (var pin in pins)
            {
                if (Vector3.Dot(frames[pin.View].normal, -cam.transform.forward) < .1f || !ToView(view, PinWorld(pin), out Vector2 s)) continue;
                float d = (s - mouse).magnitude; if (d < best) { best = d; near = pin; }
            }
            if (near == null)
            {
                if (!Raycast(ViewRay(normalised), out Pick hit)) { status = "Press on the aircraft."; return true; }
                int v = hit.view >= 0 && hit.view < 4 ? hit.view : FacingView(null); var at = OnView(v, hit.point);
                // seen edge-on, a small drag would be a huge move across that side
                if (Vector3.Dot(frames[v].normal, -cam.transform.forward) < .35f) { status = "Turn the view to face that part of the paint, then pin it."; return true; }
                foreach (var other in pins) if (other.View == v && (other.From - at).Length < .08f) { status = "A pin is already there. Drag that one."; return true; }
                near = new Pin { View = v, Start = hit.point, From = at, To = at }; pins.Add(near);
                if (pinMirror) AddTwin(near);
            }
            pinDrag = pinPicked = near; pinMoved = false;
            return true;
        }
        void DragPin(Vector2 normalised)
        {
            if (pinDrag == null || !PlanePoint(pinDrag.View, pinDrag.Start, normalised, out P2 moved)) return;
            if (!pinMoved && (pinDrag.From + moved - pinDrag.To).Length < .02f) return;
            pinMoved = true; MovePin(pinDrag, pinDrag.From + moved);
            if (Time.realtimeSinceStartup - pinLast < .08f) return;
            ApplyPins(true);
        }
        void EndPinDrag()
        {
            if (pinDrag == null) return; pinDrag = null;
            ApplyPins(false);
            int count = pins.Count; status = count + (count == 1 ? " pin." : " pins.") + " Drag a pin again to adjust it, or add more.";
        }

        static readonly float[] PinReaches = { .1f, .2f, .4f }; static readonly string[] PinReachNames = { "Near", "Medium", "Far" };
        // The pinned side as one grid over its frame. A pin pulls what lies within its reach; a long drag reaches further so the paint cannot fold.
        float[] PinWarp(int view, List<Pin> mine)
        {
            var f = frames[view]; float reach = PinReaches[pinReach] * Mathf.Max(f.width, f.height);
            var from = new List<P2>(); var to = new List<P2>();
            foreach (var pin in mine)
            {
                bool clash = false; foreach (var other in from) clash |= (other - pin.From).Length < .02f;
                if (!clash) { from.Add(pin.From); to.Add(pin.To); reach = Mathf.Max(reach, 2.5f * (pin.To - pin.From).Length); }
            }
            var map = MatchMap.Pinned(from.ToArray(), to.ToArray(), reach);
            return LayerWarp.PulledAll(LayerWarp.New(-.5f, -.5f, .5f, .5f, PinGrid), p => { var q = map.Apply(new P2(p.x * f.width, p.y * f.height)); return new P2(q.x / f.width, q.y / f.height); });
        }

        // Puts every pinned side back as it was, then applies all its pins. "live" is the quicker pass while a pin is dragged.
        void ApplyPins(bool live)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew(); var painter = LiveryPainter.Instance;
            pinApplying = true;
            try
            {
                if (pinStep == null)
                {
                    var pictures = new List<LiveryPaintLayer>(); foreach (var name in GroupNames()) pictures.AddRange(Pictures(name));
                    pinStep = new Step { objs = SnapshotObjects(), placed = PlacementsOf(pictures) };
                    undo.Add(pinStep); redo.Clear(); TrimUndo();
                }
                RestorePlacements(pinStep.placed);
                foreach (var o in paintObjects) MarkObject(o);
                var fresh = new List<PaintObject>(pinStep.objs.Count); foreach (var o in pinStep.objs) fresh.Add(o.Copy());
                paintObjects = fresh; selected = null;
                painter.PreviewSide = live ? 1024 : 2048;
                for (int v = 0; v < 4; v++)
                {
                    int view = v; var f = frames[v]; var mine = pins.FindAll(p => p.View == view);
                    if (mine.Count > 0) pinTouched[v] = true;
                    if (!pinTouched[v]) continue;
                    foreach (var sheet in sheets)
                    {
                        int key = sheet.id * 4 + v; if (pinStep.px.ContainsKey(key)) continue;
                        var now = PixelsOf(sheet, v); if (Blank(now)) continue;
                        pinStep.px[key] = now; pinStep.mi[key] = MaterialsOf(sheet, v) ?? new byte[cw[v] * ch[v]];
                    }
                    underStale[v] = true;
                    if (mine.Count == 0)
                    {
                        // the kept canvases are the undo step's own, so the layers get copies
                        foreach (var sheet in sheets) if (pinStep.px.TryGetValue(sheet.id * 4 + v, out Color32[] kept)) SetPixels(sheet, v, (Color32[])kept.Clone(), (byte[])pinStep.mi[sheet.id * 4 + v].Clone());
                        MarkAll(v); continue;
                    }
                    var grid = PinWarp(v, mine);
                    Func<P2, P2> forward = p => { var q = LayerWarp.Forward(grid, new P2(p.x / f.width, p.y / f.height)); return new P2(q.x * f.width, q.y * f.height); };
                    StretchImported(v, forward, null, true);
                    foreach (var sheet in sheets)
                    {
                        int key = sheet.id * 4 + v; if (!pinStep.px.TryGetValue(key, out Color32[] kept)) continue;
                        LayerWarp.Redraw(kept, pinStep.mi[key], cw[v], ch[v], grid, out Color32[] pixels, out byte[] materials);
                        SetPixels(sheet, v, pixels, materials);
                    }
                    StretchObjects(v, forward, paintObjects.FindAll(o => o.view == view));
                    MarkAll(v);
                }
                foreach (var o in paintObjects) MarkObject(o);
                if (!live) Touch();
            }
            finally { pinApplying = false; pinLast = Time.realtimeSinceStartup; }
            if (!live) Debug.Log("[Studio] pins: " + pins.Count + " applied in " + clock.ElapsedMilliseconds + " ms");
            else lastPinMs = clock.ElapsedMilliseconds;
        }
        long lastPinMs;

        void DrawPins(Rect view)
        {
            if (!pinning || Event.current.type != EventType.Repaint || rt == null) return;
            foreach (var pin in pins)
            {
                if (Vector3.Dot(frames[pin.View].normal, -cam.transform.forward) < .1f || !ToView(view, PinWorld(pin), out Vector2 at)) continue;
                if ((pin.To - pin.From).Length > .03f && ToView(view, pin.Start, out Vector2 was)) Line(was, at, new Color(1, 1, 1, .6f), 1);
                if (pin == pinPicked) Dot(at, 9, Color.white);
                Dot(at, 6, pin == pinPicked || pin.Twin == null || pins.IndexOf(pin) < pins.IndexOf(pin.Twin) ? new Color(1, .55f, 0) : new Color(1, .8f, .45f));
            }
        }

        void PinPanel(Rect r, float y)
        {
            Widgets.Label(new Rect(r.x + 10, y, r.width - 20, 88), "Press on the paint and drag it to where it belongs. Paint further away stays put. Click without dragging to hold a spot in place. Drag a pin again to adjust it.", Theme.Text, 12, false, TextAnchor.UpperLeft, true); y += 78;
            var toggle = new Rect(r.x + 8, y, r.width - 16, 24);             if (ui.Button(toggle, "Same pin on the other side: " + (pinMirror ? "On" : "Off"), "A new pin gets a matching pin on the craft's other side", pinMirror)) pinMirror = !pinMirror;
            y += 28;
            var far = new Rect(r.x + 8, y, r.width - 16, 24);             if (ui.Button(far, "A pin pulls the paint around it: " + PinReachNames[pinReach], "How far from a pin the paint follows it", false)) { pinReach = (pinReach + 1) % 3; if (pins.Count > 0) ApplyPins(false); }
            y += 32;
            if (FitButton(r.x + 8, y, 104, "pinremove", "Remove pin", pinPicked != null)) { RemovePin(pinPicked); ApplyPins(false); }
            if (FitButton(r.x + 118, y, 104, "pinclear", "Remove all", pins.Count > 0)) { pins.Clear(); pinPicked = null; ApplyPins(false); }
            if (FitButton(r.x + 228, y, 94, "pindone", "Done", true)) { int count = pins.Count; EndPins(); status = count == 0 ? "No pins were placed." : "Pinned. Undo puts the paint back as it was before the pins."; }
        }

    }
}
