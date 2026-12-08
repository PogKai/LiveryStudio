using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    public sealed partial class Paint3D
    {
        // Markings the last fit could not place where they were aimed, by object id.
        readonly Dictionary<int, string> fitFlags = new Dictionary<int, string>();
        readonly Dictionary<int, Vector3> fitSpots = new Dictionary<int, Vector3>(); // where each flagged marking was left

        // A livery fitted from another craft keeps its old depths, so each marking is set back onto the surface it faces.
        void SeatFittedObjects()
        {
            int lost = 0, slid = 0; fitFlags.Clear();
            foreach (var o in paintObjects)
            {
                bool seated = SeatObject(o, out float moved); FlagFit(o, seated, moved);
                if (!seated) lost++; else if (moved > .05f) slid++;
            }
            for (int v = 0; v < 4; v++) MarkAll(v);
            Debug.Log("[Studio] fitted markings seated: " + (paintObjects.Count - lost) + ", moved to reach the craft: " + slid + ", without a surface: " + lost);
            foreach (var flag in fitFlags) Debug.Log("[Studio] fit check: " + paintObjects.Find(o => o.id == flag.Key).name + " " + flag.Value);
            fitPending = true;
        }

        // Flags a marking the fit could not put where it was aimed; a marking that seats cleanly loses its flag.
        void FlagFit(PaintObject o, bool seated, float slid)
        {
            if (seated && slid <= .05f) { fitFlags.Remove(o.id); fitSpots.Remove(o.id); return; }
            fitFlags[o.id] = seated ? "moved " + slid.ToString("0.0") + " m" : "no surface";
            fitSpots[o.id] = FitSpot(o);
        }
        static Vector3 FitSpot(PaintObject o) { return o.world + new Vector3(o.wrapOffset.x, o.wrapOffset.y, 0); }

        // Puts a marking on the surface under its spot; "moved" is how far it had to slide to find one.
        bool SeatObject(PaintObject o, out float moved)
        {
            var facing = frames[o.view].normal;
            if (!SeatPick(o.world, facing, out Pick hit, out moved)) return false;
            o.view = hit.view; o.world = hit.point; o.normal = hit.normal; o.uv = hit.uv;
            o.wrap = null; o.wrapOffset = Vector2.zero; o.wrapAcross = false; o.wing = default(WingFloor);
            if (o.surfaceFit == ImageSurface.Flat || !FindWrapUnder(o, o.surfaceFit == ImageSurface.Wrap, out WrapSpot spot)) return true;
            if (spot.anchor.clone != null) { o.view = spot.anchor.view; o.world = spot.anchor.point; o.normal = spot.anchor.normal; o.uv = spot.anchor.uv; }
            o.wrap = spot.wrap; o.wrapOffset = spot.offset; o.wing = spot.wing; if (spot.fromWing) o.wrapAcross = true;
            return true;
        }

        // From outside along the view, drawing the spot toward the middle until it meets the craft.
        bool SeatPick(Vector3 world, Vector3 facing, out Pick hit, out float moved)
        {
            var middle = craftBounds.center;
            var aside = Vector3.ProjectOnPlane(world - middle, facing);
            var along = world - aside;
            for (int step = 0; step <= 8; step++)
                if (Raycast(new Ray(along + aside * (1 - step / 8f) + facing * 80 + Shift, -facing), out hit)) { moved = aside.magnitude * step / 8f; return true; }
            hit = default(Pick); moved = 0;
            return false;
        }
    }
}
