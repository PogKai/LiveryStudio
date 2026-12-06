using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    public sealed partial class Paint3D
    {
        enum ImageSurface { Auto, Flat, Wrap }
        ImageSurface imageSurface = ImageSurface.Auto, textSurface = ImageSurface.Auto, shapeSurface = ImageSurface.Auto;
        static bool Wraps(ObjKind kind) { return true; }
        ImageSurface SurfaceFor(ObjKind kind) { return kind == ObjKind.Text ? textSurface : kind == ObjKind.Shape ? shapeSurface : imageSurface; }
        static readonly string[] imageSurfaces = { "Auto", "Flat", "Wrap" };
        readonly Dictionary<Part, int[]> wrapNeighbours = new Dictionary<Part, int[]>();

        Dictionary<Part, List<Clone>> clonesByPart;
        static readonly List<Clone> noClones = new List<Clone>();

        // The paintable meshes of a part. Built on first use, after the studio view exists.
        List<Clone> PaintClones(Part part)
        {
            if (clonesByPart == null)
            {
                clonesByPart = new Dictionary<Part, List<Clone>>();
                foreach (var clone in byCollider.Values)
                {
                    if (!clone.paintable) continue;
                    if (!clonesByPart.TryGetValue(clone.part, out var list)) clonesByPart[clone.part] = list = new List<Clone>();
                    list.Add(clone);
                }
            }
            return clonesByPart.TryGetValue(part, out var found) ? found : noClones;
        }

        sealed class ImageWrap
        {
            public Part part;
            public Vector3 localCentre;
            public float radius, arcSign, axialSign;
            public uint persistentId, craftId;
            public string partName;
            public bool profiled;
            public HashSet<int> roundNeighbours;
        }

        // Parts that paint can carry on to: reached through up to three attachments, each touching the last.
        const int WrapHops = 3;
        int[] WrapNeighbours(Part host)
        {
            if (wrapNeighbours.TryGetValue(host, out int[] cached)) return cached;
            var targets = new List<int>();
            var reached = new HashSet<Part> { host };
            var edge = new List<Part> { host };
            var linked = new List<Part>();
            for (int hop = 0; hop < WrapHops && edge.Count > 0; hop++)
            {
                var next = new List<Part>();
                foreach (var from in edge)
                {
                    if (!TryPaintBounds(from, out Bounds a)) continue;
                    linked.Clear();
                    if (from.parent != null) linked.Add(from.parent);
                    linked.AddRange(from.children);
                    foreach (var other in linked)
                    {
                        int id = partIndex.IndexOf(other) + 1;
                        if (id == 0 || reached.Contains(other) || !TryPaintBounds(other, out Bounds b)) continue;
                        var separation = Vector3.Max(Vector3.zero, Vector3.Max(a.min - b.max, b.min - a.max));
                        if (separation.sqrMagnitude > .0025f) continue;
                        reached.Add(other); next.Add(other); targets.Add(id);
                    }
                }
                edge = next;
            }
            return wrapNeighbours[host] = targets.ToArray();
        }

        // A round, coaxial neighbour can continue around the shell. Other attached parts
        // (such as wings) receive only the top projection, never the underside.
        bool RoundWrapNeighbour(ImageWrap host, int id)
        {
            if (id <= 0 || id > partIndex.Count) return false;
            Part other = partIndex[id - 1];
            if (Mathf.Abs(Vector3.Dot(other.transform.up, frames[0].up)) < .97f) return false;
            Vector3 centre = host.part.transform.TransformPoint(host.localCentre);
            var axis = frames[0].up;
            if (TryPaintBounds(other, out Bounds whole))
            {
                float middle = Vector3.Dot(whole.center - Shift - centre, axis);
                float half = Mathf.Abs(axis.x) * whole.extents.x + Mathf.Abs(axis.y) * whole.extents.y + Mathf.Abs(axis.z) * whole.extents.z;
                float nearEnd = middle - Mathf.Sign(middle) * half * .75f;
                if (SampleShell(other, centre + axis * nearEnd, host.radius, out Vector3 own, out float ownRadius))
                    return Vector3.ProjectOnPlane(own - centre, axis).magnitude <= host.radius * .25f &&
                    ownRadius >= host.radius * .65f && ownRadius <= host.radius * 1.4f;
            }
            foreach (var clone in PaintClones(other))
            {
                var bounds = clone.mesh.bounds;
                var tf = clone.tf;
                var modelCentre = tf.TransformPoint(bounds.center) - Shift;
                float offset = Vector3.ProjectOnPlane(modelCentre - centre, frames[0].up).magnitude;
                float x = ScaledExtent(tf, bounds.extents, frames[0].right);
                float y = ScaledExtent(tf, bounds.extents, frames[0].normal);
                if (offset <= host.radius * .3f && Mathf.Min(x, y) >= .72f * Mathf.Max(x, y) &&
                    Mathf.Min(x, y) >= host.radius * .65f && Mathf.Max(x, y) <= host.radius * 1.4f) return true;
            }
            return false;
        }

        HashSet<int> RoundWrapNeighbours(ImageWrap host)
        {
            if (host.roundNeighbours != null) return host.roundNeighbours;
            var round = new HashSet<int>();
            foreach (int id in WrapNeighbours(host.part))
                if (RoundWrapNeighbour(host, id)) round.Add(id);
            return host.roundNeighbours = round;
        }

        bool AllowsWrapNeighbour(ImageWrap wrap, Pick hit)
        {
            return Array.IndexOf(WrapNeighbours(wrap.part), hit.clone.partId) >= 0 &&
                WrapMap.AllowAttachedProjection(RoundWrapNeighbours(wrap).Contains(hit.clone.partId), hit.view);
        }

        // The next section of the same round body takes the picture even without Across parts.
        bool SameShell(ImageWrap wrap, int partId) { return partsBuilt && RoundWrapNeighbours(wrap).Contains(partId); }

        bool TryPaintBounds(Part host, out Bounds bounds)
        {
            bounds = default(Bounds);
            bool got = false;
            foreach (var clone in PaintClones(host))
            {
                var model = clone.tf.GetComponent<MeshRenderer>().bounds;
                if (got) bounds.Encapsulate(model); else bounds = model;
                got = true;
            }
            return got;
        }

        bool WrapCoordinates(PaintObject o, WrapMap map, Pick hit, out float x, out float y)
        {
            return WrapCoordinates(o.wrap, o.wrapAcross, map, hit, out x, out y);
        }

        bool WrapCoordinates(ImageWrap wrap, bool across, WrapMap map, Pick hit, out float x, out float y)
        {
            x = y = 0;
            if (hit.clone.part == wrap.part) return map.Coordinates(hit.point, out x, out y);
            if (!across) return SameShell(wrap, hit.clone.partId) && map.Coordinates(hit.point, out x, out y);
            return AllowsWrapNeighbour(wrap, hit) && map.Coordinates(hit.point, true, out x, out y);
        }

        Vector3 WrapOffsetDirection(PaintObject o)
        {
            var map = MapImage(o.wrap, o.world, o.view);
            return map.Right * o.wrapOffset.x + map.Up * o.wrapOffset.y;
        }

        void SetPartnerWrapOffset(PaintObject copy, Vector3 offset)
        {
            var map = MapImage(copy.wrap, copy.world, copy.view);
            copy.wrapOffset = new Vector2(Vector3.Dot(offset, map.Right), Vector3.Dot(offset, map.Up));
        }

        void ChangeImageFit(PaintObject image, ImageSurface mode)
        {
            var group = Twins(image);
            group.Insert(0, image);
            var spots = new WrapSpot[group.Count];
            string refusal = null;
            for (int i = 0; i < group.Count; i++)
            {
                var o = group[i];
                if (mode == ImageSurface.Flat)
                {
                    // The flat image stays where the wrapped one was centred.
                    if (o.wrap?.part != null && WrappedObjectPick(o.wrap, o.wrapAcross, Map(o),
                        o.wrapOffset.x, o.wrapOffset.y, out Pick centre)) spots[i].anchor = centre;
                    continue;
                }
                if (o.wrap?.part != null) spots[i] = new WrapSpot { wrap = o.wrap, offset = o.wrapOffset };
                else FindWrapUnder(o, mode == ImageSurface.Wrap, out spots[i]);
                if (spots[i].wrap == null && refusal == null) refusal = wrapRefusal;
                // Linked copies without a round surface stay flat; only the selected image must wrap.
                if (i == 0 && mode == ImageSurface.Wrap && spots[0].wrap == null)
                {
                    Warn("Can't wrap here: " + wrapRefusal + ". Try Auto or Flat.");
                    Debug.Log("[Studio] surface fit Wrap refused for " + o.name + ": " + wrapRefusal + " (view " + o.view + " at " + (o.world - frames[0].centre).ToString("F2") + ")");
                    return;
                }
            }
            ObjectUndoPoint();
            int wrapped = 0; bool fromWing = false;
            for (int i = 0; i < group.Count; i++)
            {
                var o = group[i]; var spot = spots[i];
                MarkObject(o);
                var frame = frames[o.view];
                var up = o.wrap?.part != null ? WrappedImageUp(o.wrap, o.world, o.view, o.rotation) :
                    Symmetry.PictureUp(frame.right, frame.up, o.rotation);
                if (spot.anchor.clone != null)
                {
                    o.view = spot.anchor.view; o.world = spot.anchor.point; o.normal = spot.anchor.normal; o.uv = spot.anchor.uv;
                }
                o.wrap = spot.wrap; o.wrapOffset = spot.offset; o.surfaceFit = mode;
                if (mode == ImageSurface.Flat) { o.wrapAcross = false; o.wing = default(WingFloor); }
                else if (spot.fromWing) { o.wrapAcross = true; o.wing = spot.wing; fromWing = true; }
                if (spot.anchor.clone != null)
                {
                    frame = frames[o.view];
                    o.rotation = o.wrap != null ? WrappedImageAngle(o.wrap, o.world, o.view, up) :
                        ObjectTransform.Wrap(Symmetry.RotationFor(up, frame.right, frame.up));
                }
                if (o.wrap != null) wrapped++;
                MarkObject(o);
            }
            int flat = group.Count - wrapped;
            if (mode == ImageSurface.Flat) objectStatus = "Surface fit: flat.";
            else if (image.wrap == null) objectStatus = "Auto kept it flat: " + refusal + ".";
            else objectStatus = (fromWing ? "Wrapped from the fuselage. Across parts is on." : "Wrapped.") +
                (flat > 0 ? " " + flat + " linked cop" + (flat == 1 ? "y stays" : "ies stay") + " flat: no round surface there." : "");
            Debug.Log("[Studio] surface fit " + mode + " on " + image.name + ": " + wrapped + " of " + group.Count + " wrapped" +
                (fromWing ? " from a wing" : "") + (mode != ImageSurface.Flat && refusal != null ? ", " + refusal : ""));
        }

        // A flat image's stored point can drift off the hull after resizing, so look along its projection first.
        bool FindWrapUnder(PaintObject o, bool allowWing, out WrapSpot spot)
        {
            var viewOut = frames[o.view].normal;
            spot = default(WrapSpot);
            wrapRefusal = "no paintable surface under the image's centre";
            if (Raycast(new Ray(o.world + Shift + viewOut * 50, -viewOut), out Pick seen) && TryWrap(seen, allowWing, out spot)) return true;
            return Raycast(new Ray(o.world + Shift + o.normal * .22f, -o.normal), out Pick near) &&
                Vector3.ProjectOnPlane(near.point - o.world, viewOut).magnitude < CopySlack && TryWrap(near, allowWing, out spot);
        }
        string wrapRefusal = "";
        ImageWrap NoWrap(string reason) { wrapRefusal = reason; return null; }

        // Where a wrapped image goes for a point on the craft: the shell anchor, and the offset from it to that point.
        struct WrapSpot
        {
            public ImageWrap wrap;
            public Pick anchor;
            public Vector2 offset;
            public bool fromWing;
            public WingFloor wing;
        }

        bool TryWrap(Pick surface, bool allowWing, out WrapSpot spot)
        {
            spot = default(WrapSpot);
            var wrap = FindImageWrap(surface);
            if (wrap != null) { spot = new WrapSpot { wrap = wrap, anchor = surface }; return true; }
            return allowWing && FindWingWrap(surface, out spot);
        }

        // A wing has no shell of its own: wrap around a round part it is attached to, offset out to the clicked point.
        bool FindWingWrap(Pick surface, out WrapSpot spot)
        {
            spot = default(WrapSpot);
            if (surface.clone == null) return false;
            var wing = surface.clone.part;
            string reason = wrapRefusal;
            var axis = frames[0].up; var top = frames[0].normal;
            var hosts = new List<KeyValuePair<float, Part>>();
            foreach (int id in WrapNeighbours(wing))
            {
                var part = partIndex[id - 1];
                if (!TryPaintBounds(part, out Bounds b)) continue;
                var off = b.center - Shift - frames[0].centre;
                float reachAlong = Mathf.Abs(axis.x) * b.extents.x + Mathf.Abs(axis.y) * b.extents.y + Mathf.Abs(axis.z) * b.extents.z;
                float beyond = Mathf.Max(0, Mathf.Abs(Vector3.Dot(surface.point - (b.center - Shift), axis)) - reachAlong);
                // A fuselage on the centreline wins over a pod or tank out on the wing.
                hosts.Add(new KeyValuePair<float, Part>(Mathf.Round(Mathf.Abs(Vector3.Dot(off, frames[0].right)) * 4) * 100 + beyond, part));
            }
            hosts.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (var candidate in hosts)
            {
                var host = candidate.Value;
                if (Array.IndexOf(WrapNeighbours(host), surface.clone.partId) < 0 || !TryPaintBounds(host, out Bounds bounds) ||
                    Mathf.Abs(Vector3.Dot(host.transform.up, axis)) < .97f) continue;
                Vector3 middle = bounds.center - Shift, e = bounds.extents;
                float half = Mathf.Abs(e.x * axis.x) + Mathf.Abs(e.y * axis.y) + Mathf.Abs(e.z * axis.z);
                float beside = Mathf.Clamp(Vector3.Dot(surface.point - middle, axis), -half * .8f, half * .8f);
                // Anchor on top of the shell, level with the clicked point where the shell allows it.
                foreach (float along in new[] { beside, beside * .5f, 0, half * .4f, -half * .4f })
                {
                    if (!Raycast(new Ray(middle + axis * along + top * 50 + Shift, -top), out Pick anchor) ||
                        anchor.clone.part != host || anchor.view != 0) continue;
                    var wrap = FindImageWrap(anchor);
                    if (wrap == null) continue;
                    if (surface.view != 0)
                    {
                        wrapRefusal = FlyingSurface(surface.clone.partId, new Dictionary<int, bool>()) ? "from a wing, Wrap covers its top side only" : reason;
                        return false;
                    }
                    var floor = FloorFrom(surface);
                    var map = MapImage(wrap, anchor.point, anchor.view, floor);
                    if (!WrapCoordinates(wrap, true, map, surface, out float x, out float y) ||
                        !WrappedObjectPick(wrap, true, map, x, y, out Pick back) || (back.point - surface.point).sqrMagnitude > .04f) continue;
                    spot = new WrapSpot { wrap = wrap, anchor = anchor, offset = new Vector2(x, y), fromWing = true, wing = floor };
                    return true;
                }
            }
            wrapRefusal = FlyingSurface(surface.clone.partId, new Dictionary<int, bool>()) ?
                reason + ", and no round fuselage attached to " + wing.partInfo.title + " can wrap to that spot" : reason;
            return false;
        }

        void ChangeWrapScope(PaintObject image)
        {
            bool across = !image.wrapAcross;
            if (IsTemplate(image)) { image.wrapAcross = across; return; }
            var group = Twins(image);
            group.Insert(0, image);
            var onHost = new Pick[group.Count];
            if (!across)
                for (int i = 0; i < group.Count; i++)
                {
                    var o = group[i];
                    if (o.wrap?.part == null || o.wrapOffset == Vector2.zero) continue;
                    if (!WrappedPick(o.wrap, MapImage(o.wrap, o.world, o.view), o.wrapOffset.x, o.wrapOffset.y, out onHost[i]))
                    {
                        objectStatus = "Move the image's centre onto the fuselage before turning Across parts off.";
                        return;
                    }
                }
            ObjectUndoPoint();
            for (int i = 0; i < group.Count; i++)
            {
                var member = group[i];
                MarkObject(member);
                if (onHost[i].clone != null) { SetWrappedAnchor(member, onHost[i]); member.wrapOffset = Vector2.zero; }
                member.wrapAcross = across;
                member.wing = across && member.wrap?.part != null ? FloorUnder(member) : default(WingFloor);
                MarkObject(member);
            }
        }

        bool VisibleWrapHandle(PaintObject o, WrapMap map, P2 chart, Rect view, out Vector2 screen)
        {
            screen = default(Vector2);
            return WrappedObjectPoint(o, map, chart.x, chart.y, out Vector3 point) &&
                WrapPointVisible(point) && ToScreen(point, view, out screen) && view.Contains(screen);
        }

        // Nearby surfaces are sampled through real colliders. Nothing is drawn over a gap.
        bool WrappedObjectPoint(PaintObject o, WrapMap map, float x, float y, out Vector3 point)
        {
            return WrappedObjectPoint(o.wrap, o.wrapAcross, map, x + o.wrapOffset.x, y + o.wrapOffset.y, out point);
        }

        bool WrappedObjectPoint(ImageWrap wrap, bool across, WrapMap map, float x, float y, out Vector3 point)
        {
            bool found = WrappedObjectPick(wrap, across, map, x, y, out Pick pick);
            point = pick.point;
            return found;
        }

        bool WrappedObjectPick(ImageWrap wrap, bool across, WrapMap map, float x, float y, out Pick pick)
        {
            if (WrappedPick(wrap, map, x, y, out pick, across)) return true;
            if (!across) return false;
            // Past the shoulder the shell ends, so look straight through the attached surface.
            var axis = frames[0].up;
            float along = (map.arcHorizontal ? y : x) * map.axialSign;
            var origin = map.centre + axis * (Vector3.Dot(map.anchor - map.centre, axis) + along);
            var normal = frames[0].normal;
            map.WingReach(x, y, out Vector3 outwards, out float start, out float wanted);
            // Look straight through the wing, then correct the sideways distance until the chart agrees.
            for (int side = -1; side <= 1; side += 2)
            {
                float reach = start;
                for (int attempt = 0; attempt < 5 && reach > 0; attempt++)
                {
                    var estimate = origin + outwards * reach;
                    estimate += axis * Vector3.Dot(origin - estimate, axis);
                    estimate += normal * Vector3.Dot(map.centre - estimate, normal);
                    if (!Raycast(new Ray(estimate + Shift + normal * (side * 3 * map.radius), -normal * side), out Pick hit) ||
                        !WrapCoordinates(wrap, across, map, hit, out float u, out float v) ||
                        Mathf.Abs(map.arcHorizontal ? y - v : x - u) > .04f) break;
                    float miss = wanted - map.DistanceFromTop(u, v);
                    if (Mathf.Abs(miss) <= .03f) { pick = hit; return true; }
                    reach += miss;
                }
            }
            pick = default(Pick);
            return false;
        }

        WrapMap Map(PaintObject o) { return MapImage(o.wrap, o.world, o.view, o.wrapAcross ? o.wing : default(WingFloor)); }

        WingFloor FloorFrom(Pick onWing)
        {
            var top = frames[0].normal;
            var normal = Vector3.Dot(onWing.normal, top) < 0 ? -onWing.normal : onWing.normal;
            // A rounded edge gives a steep normal that says nothing about the wing's level.
            return new WingFloor { On = true, Point = onWing.point, Normal = Vector3.Dot(normal, top) > .9f ? normal : top };
        }

        // The wing under the image's centre, or no floor when the centre isn't on one.
        WingFloor FloorUnder(PaintObject o)
        {
            // Look with a shoulder-only limit first, so the belly can't answer for the wing.
            var map = MapImage(o.wrap, o.world, o.view, new WingFloor { On = true });
            return o.wrapAcross && WrappedObjectPick(o.wrap, true, map, o.wrapOffset.x, o.wrapOffset.y, out Pick centre) &&
                centre.clone.part != o.wrap.part && !RoundWrapNeighbours(o.wrap).Contains(centre.clone.partId) ?
                FloorFrom(centre) : default(WingFloor);
        }

        WrapMap MapImage(ImageWrap wrap, Vector3 anchor, int view, WingFloor wing = default(WingFloor))
        {
            var axis = frames[0].up;
            var centre = wrap.part.transform.TransformPoint(wrap.localCentre);
            var radial = Vector3.ProjectOnPlane(anchor - centre, axis).normalized;
            var tangent = Vector3.Cross(axis, radial);
            var frame = frames[view];
            bool horizontal = view < 2;
            return new WrapMap
            {
                profile = ProfileFor(wrap),
                wing = wing, top = frames[0].normal, anchor = anchor, centre = centre, axis = axis, radial = radial, tangent = tangent,
                radius = wrap.radius, arcHorizontal = horizontal,
                arcSign = wrap.arcSign != 0 ? wrap.arcSign : Vector3.Dot(tangent, horizontal ? frame.right : frame.up) < 0 ? -1 : 1,
                axialSign = wrap.axialSign != 0 ? wrap.axialSign : Vector3.Dot(axis, horizontal ? frame.up : frame.right) < 0 ? -1 : 1
            };
        }

        void PinWrapAxes(ImageWrap wrap, Vector3 point, int view)
        {
            if (wrap.part == null) return;
            var map = MapImage(wrap, point, view);
            wrap.arcSign = map.arcSign;
            wrap.axialSign = map.axialSign;
        }

        Vector3 WrappedImageUp(ImageWrap wrap, Vector3 point, int view, float rotation)
        {
            var map = MapImage(wrap, point, view);
            return Symmetry.PictureUp(map.Right, map.Up, rotation);
        }

        float WrappedImageAngle(ImageWrap wrap, Vector3 point, int view, Vector3 up)
        {
            var map = MapImage(wrap, point, view);
            return ObjectTransform.Wrap(Symmetry.RotationFor(up, map.Right, map.Up));
        }

        ImageWrap FindImageWrap(Pick pick)
        {
            if (pick.clone == null) return NoWrap("no paintable surface there");
            if (Mathf.Abs(Vector3.Dot(pick.normal, frames[0].up)) > .75f) return NoWrap("the surface there faces along the craft's length axis");
            var part = pick.clone.part;
            var axis = frames[0].up;
            if (Mathf.Abs(Vector3.Dot(part.transform.up, axis)) < .97f) return NoWrap(part.partInfo.title + " isn't lined up with the craft");
            var bounds = pick.clone.mesh.bounds;
            var transform = pick.clone.tf;
            var guess = transform.TransformPoint(bounds.center) - Shift;
            var span = new Vector2(
                ScaledExtent(transform, bounds.extents, frames[0].right),
                ScaledExtent(transform, bounds.extents, frames[0].normal));
            var station = guess + axis * Vector3.Dot(pick.point - guess, axis);
            bool fitted = SampleShell(part, station, Mathf.Max(span.x, span.y), out Vector3 centre, out float radius);
            if (!fitted)
            {
                // Too little of the surface is visible to measure it, so trust the outline if it is round.
                centre = guess;
                radius = Vector3.ProjectOnPlane(pick.point - centre, axis).magnitude;
                if (Mathf.Min(span.x, span.y) < .72f * Mathf.Max(span.x, span.y)) return NoWrap(part.partInfo.title + " isn't round enough");
            }
            else if (Mathf.Abs(Vector3.ProjectOnPlane(pick.point - centre, axis).magnitude - radius) > radius * .15f)
                return NoWrap("that spot is on a bulge, off the round shell of " + part.partInfo.title);
            if (radius < .12f) return NoWrap(part.partInfo.title + " isn't round enough");
            var wrap = new ImageWrap { part = part, localCentre = part.transform.InverseTransformPoint(centre), radius = radius,
                persistentId = part.persistentId, craftId = part.craftID, partName = part.partInfo.name, profiled = true };
            var map = MapImage(wrap, pick.point, pick.view);
            if (Vector3.Dot(map.radial, Vector3.ProjectOnPlane(pick.normal, axis).normalized) < .75f) return NoWrap("that spot on " + part.partInfo.title + " isn't on its round shell");
            // Verify the actual surface on either side of the hit before treating it as round.
            float probe = .55f * radius;
            if (!ShellThere(wrap, map, map.arcHorizontal ? probe : 0, map.arcHorizontal ? 0 : probe) ||
                !ShellThere(wrap, map, map.arcHorizontal ? -probe : 0, map.arcHorizontal ? 0 : -probe))
                return NoWrap(part.partInfo.title + " doesn't continue round on both sides of that spot");
            PinWrapAxes(wrap, pick.point, pick.view);
            return wrap;
        }

        readonly Dictionary<Part, ShellProfile> profiles = new Dictionary<Part, ShellProfile>();
        bool measuring;
        const float ProfileStep = .1f;

        // The host and the coaxial parts joined to it, measured station by station from the wrapped section outwards.
        ShellProfile ProfileFor(ImageWrap wrap)
        {
            if (!wrap.profiled || wrap.part == null || byCollider.Count == 0 || measuring) return null;
            if (profiles.TryGetValue(wrap.part, out var known)) return known;
            if (!partsBuilt) return null; // parts may still be missing
            measuring = true;
            try { return profiles[wrap.part] = MeasureProfile(wrap); }
            finally { measuring = false; }
        }

        ShellProfile MeasureProfile(ImageWrap wrap)
        {
            var axis = frames[0].up;
            var start = wrap.part.transform.TransformPoint(wrap.localCentre);
            var parts = new HashSet<Part> { wrap.part };
            foreach (int id in RoundWrapNeighbours(wrap)) parts.Add(partIndex[id - 1]);
            float low = 0, high = 0;
            foreach (var part in parts)
            {
                if (!TryPaintBounds(part, out Bounds b)) continue;
                float middle = Vector3.Dot(b.center - Shift - start, axis);
                float half = Mathf.Abs(axis.x) * b.extents.x + Mathf.Abs(axis.y) * b.extents.y + Mathf.Abs(axis.z) * b.extents.z;
                low = Mathf.Min(low, middle - half); high = Mathf.Max(high, middle + half);
            }
            float spacing = Mathf.Max(ProfileStep, (high - low) / 80);
            var found = new SortedList<float, KeyValuePair<Vector3, float>> { { 0, new KeyValuePair<Vector3, float>(Vector3.zero, wrap.radius) } };
            foreach (int way in new[] { 1, -1 })
            {
                Vector3 shift = Vector3.zero; float size = wrap.radius; int skipped = 0;
                for (float s = way * spacing; s >= low && s <= high; s += way * spacing)
                {
                    if (!MeasureStation(parts, start + axis * s + shift, size, skipped, out Vector3 move, out float next)) { skipped++; continue; }
                    shift += move; size = next; skipped = 0;
                    found.Add(s, new KeyValuePair<Vector3, float>(shift, size));
                }
            }
            if (found.Count < 2) return null;
            var at = new float[found.Count]; var offsets = new Vector3[found.Count]; var sizes = new float[found.Count];
            for (int i = 0; i < found.Count; i++) { at[i] = found.Keys[i]; offsets[i] = found.Values[i].Key; sizes[i] = found.Values[i].Value; }
            var profile = new ShellProfile(start, axis, at, offsets, sizes, spacing);
            Debug.Log("[Studio] wrap shell profile on " + wrap.partName + ": " + found.Count + " stations over " + (at[at.Length - 1] - at[0]).ToString("F2") +
                " m, radius " + Smallest(sizes).ToString("F3") + " to " + profile.Widest.ToString("F3"));
            return profile;
        }

        static float Smallest(float[] values) { float least = float.MaxValue; foreach (var v in values) least = Mathf.Min(least, v); return least; }

        // One cross-section near the last one. Glass counts: it is part of the shape even though it takes no paint.
        bool MeasureStation(HashSet<Part> parts, Vector3 middle, float size, int skipped, out Vector3 move, out float next)
        {
            move = Vector3.zero; next = size;
            var right = frames[0].right; var top = frames[0].normal;
            var ring = new Vector2[WrapMap.RingSamples]; var seen = new bool[ring.Length];
            var distances = new List<float>();
            for (int i = 0; i < ring.Length; i++)
            {
                float a = i * Mathf.PI * 2 / ring.Length;
                var outward = right * Mathf.Sin(a) + top * Mathf.Cos(a);
                if (!Physics.Raycast(new Ray(middle + outward * (size * 2 + .4f) + Shift, -outward), out RaycastHit hit, size * 2 + .4f, 1 << CloneLayer, QueryTriggerInteraction.Ignore) ||
                    !byCollider.TryGetValue(hit.collider, out Clone clone) || !parts.Contains(clone.part)) continue;
                var from = hit.point - Shift - middle;
                ring[i] = new Vector2(Vector3.Dot(from, right), Vector3.Dot(from, top)); seen[i] = true;
                distances.Add(ring[i].magnitude);
            }
            // The shell can only change so fast from one station to the next.
            float limit = (.03f + size * .2f) * (skipped + 1);
            if (WrapMap.FitShell(ring, seen, size, out Vector2 centre, out float fitted) && Mathf.Abs(fitted - size) <= limit && centre.magnitude <= limit)
            {
                move = right * centre.x + top * centre.y; next = fitted; return true;
            }
            if (distances.Count < 8) return false;
            // Not round enough to fit (a cockpit's flat top, say): follow its typical distance.
            distances.Sort();
            next = Mathf.Max(.08f, Mathf.Clamp(distances[distances.Count / 2], size - limit, size + limit));
            return true;
        }

        // The placement preview asks every repaint, so each cross-section is measured once.
        struct Shell { public bool found; public Vector3 centre; public float radius; }
        readonly Dictionary<string, Shell> shells = new Dictionary<string, Shell>();
        bool SampleShell(Part part, Vector3 station, float guess, out Vector3 centre, out float radius)
        {
            var axis = frames[0].up; var right = frames[0].right; var top = frames[0].normal;
            string key = partIndex.IndexOf(part) + ":" + Mathf.RoundToInt(Vector3.Dot(station, axis) * 20);
            if (!shells.TryGetValue(key, out Shell shell))
            {
                var ring = new Vector2[WrapMap.RingSamples]; var seen = new bool[WrapMap.RingSamples];
                for (int i = 0; i < ring.Length; i++)
                {
                    float a = i * Mathf.PI * 2 / ring.Length;
                    var outward = right * Mathf.Sin(a) + top * Mathf.Cos(a);
                    if (!Raycast(new Ray(station + outward * (guess * 3 + .5f) + Shift, -outward), out Pick hit) || hit.clone.part != part) continue;
                    var from = hit.point - station;
                    ring[i] = new Vector2(Vector3.Dot(from, right), Vector3.Dot(from, top)); seen[i] = true;
                }
                if (WrapMap.FitShell(ring, seen, guess, out Vector2 middle, out float size))
                {
                    shell = new Shell { found = true, centre = station + right * middle.x + top * middle.y, radius = size };
                    if (loggedShells.Add(part.partInfo.name + size.ToString("F2")))
                        Debug.Log("[Studio] wrap shell on " + part.partInfo.name + ": radius " + size.ToString("F3") + ", axis " + middle.magnitude.ToString("F3") + " m from the mesh outline's");
                }
                shells[key] = shell;
            }
            centre = shell.centre; radius = shell.radius;
            return shell.found;
        }

        readonly HashSet<string> loggedShells = new HashSet<string>();

        static float ScaledExtent(Transform transform, Vector3 extents, Vector3 direction)
        {
            var local = transform.localToWorldMatrix.transpose.MultiplyVector(direction);
            return Mathf.Abs(local.x) * extents.x + Mathf.Abs(local.y) * extents.y + Mathf.Abs(local.z) * extents.z;
        }

        // The host's shell exists at this chart spot, even where another part sits in front of it.
        bool ShellThere(ImageWrap wrap, WrapMap map, float x, float y)
        {
            float size = map.At(x, y).radius, reach = size * 1.3f + .02f;
            if (!map.Direction(x, y, out Vector3 origin, out Vector3 outward)) return false;
            foreach (var hit in Physics.RaycastAll(new Ray(origin + outward * reach + Shift, -outward), reach, 1 << CloneLayer, QueryTriggerInteraction.Ignore))
                if (byCollider.TryGetValue(hit.collider, out Clone clone) && (clone.part == wrap.part || SameShell(wrap, clone.partId)) &&
                    Vector3.Dot(hit.point - Shift - origin, outward) >= size * .75f) return true;
            return false;
        }


        bool WrappedPick(ImageWrap wrap, WrapMap map, float x, float y, out Pick pick, bool across = false)
        {
            pick = default(Pick);
            float size = map.At(x, y).radius;
            if (!map.Direction(x, y, out Vector3 origin, out Vector3 outward) ||
                !Raycast(new Ray(origin + outward * (size * 1.3f + .02f) + Shift, -outward), out Pick hit) ||
                (hit.clone.part != wrap.part && (across ? !AllowsWrapNeighbour(wrap, hit) : !SameShell(wrap, hit.clone.partId))) ||
                Vector3.Dot(hit.point - origin, outward) < size * .75f) return false;
            pick = hit;
            return true;
        }

        // False when too little of the outline could be drawn to show where the picture would go.
        bool DrawWrappedOutline(ImageWrap wrap, Pick pick, ObjectTransform.Box box, Rect view, Color colour,
            bool across = false, Vector2 offset = default(Vector2), WingFloor wing = default(WingFloor))
        {
            int segments = 0;
            var map = MapImage(wrap, pick.point, pick.view, wing);
            for (int edge = 0; edge < 4; edge++)
            {
                var start = ObjectTransform.HandlePoint(box, edge);
                var end = ObjectTransform.HandlePoint(box, (edge + 1) % 4);
                start = ObjectTransform.Rotate(start, box.Rotation);
                end = ObjectTransform.Rotate(end, box.Rotation);
                bool hadPoint = false;
                Vector3 previous = default(Vector3);
                for (int step = 0; step <= 16; step++)
                {
                    float t = step / 16f;
                    float x = Mathf.Lerp(start.x, end.x, t), y = Mathf.Lerp(start.y, end.y, t);
                    bool hit = WrappedObjectPoint(wrap, across, map, x + offset.x, y + offset.y, out Vector3 point);
                    hit = hit && WrapPointVisible(point);
                    if (hadPoint && hit) { GuideLine(previous, point, view, colour, 2); segments++; }
                    previous = point;
                    hadPoint = hit;
                }
            }
            return segments >= 24; // of 64
        }

        bool WrapPointVisible(Vector3 point)
        {
            Vector3 ray = point + Shift - cam.transform.position;
            return !Physics.Raycast(cam.transform.position, ray.normalized, Mathf.Max(0, ray.magnitude - .015f),
                1 << CloneLayer, QueryTriggerInteraction.Ignore);
        }

        void DrawWrappedCopies(ImageWrap sourceWrap, Pick sourceSurface, WrapSpot source, ObjectTransform.Box box, Rect view, bool across, bool allowWing)
        {
            Color colour = new Color(.4f, .9f, 1, .75f);
            Vector3 up = WrappedImageUp(sourceWrap, source.anchor.point, source.anchor.view, box.Rotation);
            int copies = RadialOn ? radialCount : 2;
            for (int slot = 1; slot < copies; slot++)
            {
                Pick surface;
                if (RadialOn ? !RadialPick(sourceSurface, slot, radialCount, out surface) : !RaycastMirror(sourceSurface, out surface)) continue;
                if ((surface.point - sourceSurface.point).sqrMagnitude < SameSpot * SameSpot || !TryWrap(surface, allowWing, out WrapSpot spot)) continue;
                var turned = RadialOn ? Symmetry.Spin(up, RadialDirection, 360f * slot / radialCount) : Symmetry.Reflect(up, MirrorNormal);
                box.Rotation = WrappedImageAngle(spot.wrap, spot.anchor.point, spot.anchor.view, turned);
                DrawWrappedOutline(spot.wrap, spot.anchor, box, view, colour, across || spot.fromWing, spot.offset, spot.wing);
            }
        }

        void WrappedRectangle(PaintObject o, int v, out int x0, out int y0, out int x1, out int y1)
        {
            var frame = frames[v];
            var axis = frames[0].up;
            var centre = o.wrap.part.transform.TransformPoint(o.wrap.localCentre);
            centre += axis * Vector3.Dot(o.world - centre, axis);
            var uv = UV(frame, centre);
            // A conservative rectangle around the axial span and shell, valid in every projection.
            float length = .5f * Mathf.Sqrt(o.widthM * o.widthM + o.heightM * o.heightM);
            var shape = ProfileFor(o.wrap);
            float radius = (shape == null ? o.wrap.radius : Mathf.Max(o.wrap.radius, shape.Widest) + shape.FarthestShift) * 1.3f;
            length += Mathf.Abs(o.view < 2 ? o.wrapOffset.y : o.wrapOffset.x);
            if (o.wrapAcross) radius += length + o.wrapOffset.magnitude;
            float halfWidth = v < 2 ? radius : length;
            float halfHeight = v < 2 ? length : radius;
            x0 = Mathf.Max(0, Mathf.FloorToInt((uv.x - halfWidth / frame.width) * cw[v]) - 2);
            x1 = Mathf.Min(cw[v] - 1, Mathf.CeilToInt((uv.x + halfWidth / frame.width) * cw[v]) + 2);
            y0 = Mathf.Max(0, Mathf.FloorToInt((uv.y - halfHeight / frame.height) * ch[v]) - 2);
            y1 = Mathf.Min(ch[v] - 1, Mathf.CeilToInt((uv.y + halfHeight / frame.height) * ch[v]) + 2);
        }

        void RasterWrappedImage(PaintObject o, int v, ObjectComposite.Source source, Color32[] dst,
            byte[] materials, int x0, int y0, int x1, int y1, int target = 0, int step = 1, ViewGrid grid = null)
        {
            int host = partIndex.IndexOf(o.wrap.part) + 1;
            if (host == 0) return;
            var map = Map(o);
            var frame = frames[v];
            if (grid == null) grid = WholeView(v);
            int width = grid.width;
            var owners = grid.owners;
            var depths = grid.depths;
            var origin = grid.origin;
            var dx = grid.dx;
            var dy = grid.dy;
            var round = RoundWrapNeighbours(o.wrap);
            IEnumerable<int> neighbours = o.wrapAcross ? (IEnumerable<int>)WrapNeighbours(o.wrap.part) : round;
            Vector2 shift = o.wrapOffset;
            // The other parts this view may paint, indexed by part number.
            var attachedHere = new bool[partIndex.Count + 1];
            bool onward = false;
            foreach (int id in neighbours) onward |= attachedHere[id] = !o.wrapAcross || WrapMap.AllowAttachedProjection(round.Contains(id), v);
            int filter = target != 0 ? target : o.wrapAcross || onward ? 0 : host;
            ObjectComposite.DrawSurface(source, dst, materials, owners, filter, width, x0, y0, x1, y1,
                (int x, int y, out float u, out float w) =>
                {
                    int i = y * width + x;
                    bool other = owners[i] != host, attached = other && o.wrapAcross;
                    u = w = 0;
                    if (other && !attachedHere[owners[i]]) return false;
                    if (!map.Coordinates(origin + dx * (x + .5f) + dy * (y + .5f) + frame.normal * depths[i], attached, out u, out w)) return false;
                    u -= shift.x; w -= shift.y;
                    return true;
                }, step);
        }
    }
}
