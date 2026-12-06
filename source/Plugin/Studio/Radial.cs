using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace LiveryStudio
{
    // Symmetry: off, left/right mirror, or radial copies around a rocket. "mirror" is the on switch for both.
    public sealed partial class Paint3D
    {
        bool radialMode; int radialCount = 4; Vector3 symmetryAxis;
        int mirrorBasis, radialBasis = 1; float mirrorHeading, mirrorTilt, radialHeading, radialTilt;
        bool symmetryOpen, symmetryGuides;
        Vector3 MirrorNormal { get { return Symmetry.Direction(mirrorBasis, mirrorHeading, mirrorTilt); } }
        Vector3 RadialDirection { get { return Symmetry.Direction(radialBasis, radialHeading, radialTilt); } }
        static bool LegacyMirror(Vector3 normal) { return Mathf.Abs(Vector3.Dot(normal, Vector3.right)) > .99999f; }
        Vector3 MirrorPivot
        {
            get
            {
                var centre = frames[0].centre;
                // Launch clamps can shift the bounds away from the rocket's centreline.
                return RocketLayout && !LegacyMirror(MirrorNormal) ? new Vector3(symmetryAxis.x, centre.y, symmetryAxis.z) : centre;
            }
        }
        Vector3 GroupDirection(PaintObject o) { return o != null && o.hasSymmetry ? o.symDirection : o != null && o.ring != 0 ? Vector3.up : Vector3.right; }
        Vector3 GroupPivot(PaintObject o) { return o != null && o.hasSymmetry ? o.symPivot : o != null && o.ring != 0 ? symmetryAxis : frames[0].centre; }
        void RememberSymmetry(PaintObject o, bool around)
        {
            o.hasSymmetry = true; o.symDirection = around ? RadialDirection : MirrorNormal; o.symPivot = around ? symmetryAxis : MirrorPivot;
        }
        ConfigNode SaveSymmetry()
        {
            var n = new ConfigNode("SYMMETRY"); n.AddValue("enabled", mirror); n.AddValue("radial", radialMode); n.AddValue("count", radialCount);
            n.AddValue("mirrorAxis", mirrorBasis); n.AddValue("mirrorTurn", Flt(mirrorHeading)); n.AddValue("mirrorTilt", Flt(mirrorTilt));
            n.AddValue("radialAxis", radialBasis); n.AddValue("radialTurn", Flt(radialHeading)); n.AddValue("radialTilt", Flt(radialTilt)); SaveMask(n); return n;
        }
        void LoadSymmetry(ConfigNode n)
        {
            mirror = B(n, "enabled", true); radialMode = B(n, "radial", false); radialCount = Mathf.Clamp((int)F(n, "count", 4), 2, 8);
            mirrorBasis = Mathf.Clamp((int)F(n, "mirrorAxis", 0), 0, 2); radialBasis = Mathf.Clamp((int)F(n, "radialAxis", 1), 0, 2);
            mirrorHeading = SafeAngle(F(n, "mirrorTurn", 0)); mirrorTilt = SafeAngle(F(n, "mirrorTilt", 0));
            radialHeading = SafeAngle(F(n, "radialTurn", 0)); radialTilt = SafeAngle(F(n, "radialTilt", 0));
        }
        static float SafeAngle(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? 0 : Mathf.Clamp(v, -180, 180); }
        bool RocketLayout { get { return Mathf.Abs(frames[0].normal.y) < .5f; } }
        bool RadialOn { get { return mirror && radialMode; } }
        const float CopySlack = .25f, SameSpot = .02f;

        // The axis runs through the root part. A rocket starts with the editor's own symmetry.
        void InitSymmetry(IList<Part> parts, bool fresh)
        {
            var rootPart = EditorLogic.RootPart != null ? EditorLogic.RootPart : parts[0];
            symmetryAxis = rootPart.transform.position;
            var saved = LiveryPainter.Instance.SymmetrySettings;
            if (saved != null) { LoadSymmetry(saved); LoadMask(saved); return; }
            if (!fresh || !RocketLayout) return;
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var copies = typeof(EditorLogic).GetField("symmetryMode", any); var method = typeof(EditorLogic).GetField("symmetryMethod", any);
            if (copies == null) return;
            bool on, around; int count; object how = method == null ? null : method.GetValue(EditorLogic.fetch);
            Symmetry.FromEditor(System.Convert.ToInt32(copies.GetValue(EditorLogic.fetch)), how == null || how.ToString() == "Radial", out on, out around, out count);
            mirror = on; radialMode = around || !on; radialCount = count;
            Debug.Log("[Studio] symmetry from the editor: " + SymmetryName());
        }

        float RingAngle(Vector3 from, Vector3 to)
        {
            Vector3 n = RadialDirection, a = Vector3.ProjectOnPlane(from - symmetryAxis, n), b = Vector3.ProjectOnPlane(to - symmetryAxis, n);
            return Mathf.Atan2(Vector3.Dot(n, Vector3.Cross(a, b)), Vector3.Dot(a, b)) * Mathf.Rad2Deg;
        }
        string SymmetryName() { return !mirror ? "off" : RadialOn ? "radial x" + radialCount : "mirror"; }

        // The surface point "step" radial places round from a pick. Misses and hits on some farther surface don't count.
        bool RadialPick(Pick p, int step, int count, out Pick copy, PaintObject owner = null)
        {
            float degrees = 360f * step / count;
            Vector3 pivot = owner == null ? symmetryAxis : GroupPivot(owner), direction = owner == null ? RadialDirection : GroupDirection(owner);
            Vector3 point = Symmetry.Around(p.point, pivot, direction, degrees), normal = Symmetry.Spin(p.normal, direction, degrees);
            return Raycast(new Ray(point + normal * .3f + Shift, -normal), out copy) && (copy.point - point).sqrMagnitude < CopySlack * CopySlack;
        }

        // Every other place the current symmetry paints.
        readonly List<Pick> copyPicks = new List<Pick>();
        List<Pick> SymmetryCopies(Pick p)
        {
            copyPicks.Clear();
            if (!mirror) return copyPicks;
            Pick m;
            if (!RadialOn) { if (RaycastMirror(p, out m)) copyPicks.Add(m); return copyPicks; }
            for (int k = 1; k < radialCount; k++)
            {
                if (!RadialPick(p, k, radialCount, out m) || (m.point - p.point).sqrMagnitude < SameSpot * SameSpot) continue; // on the axis the copies are the original
                bool seen = false; foreach (var other in copyPicks) if ((other.point - m.point).sqrMagnitude < SameSpot * SameSpot) seen = true;
                if (!seen) copyPicks.Add(m);
            }
            return copyPicks;
        }

        // A turn that keeps a picture's top pointing the same way round the craft on another view.
        float Turned(int fromView, float rotation, int toView, float degrees, Vector3? direction = null)
        {
            var a = frames[fromView]; var b = frames[toView];
            return ObjectTransform.Wrap(Symmetry.RotationFor(Symmetry.Spin(Symmetry.PictureUp(a.right, a.up, rotation), direction ?? RadialDirection, degrees), b.right, b.up));
        }

        // A picture keeps its heading on the craft when it moves onto another view; opposite sides both stay upright.
        float CarriedRotation(int from, float rotation, int to)
        {
            var a = frames[from]; var b = frames[to];
            if (from == to || Vector3.Dot(a.normal, b.normal) < -.9f) return rotation;
            var up = Quaternion.FromToRotation(a.normal, b.normal) * Symmetry.PictureUp(a.right, a.up, rotation);
            return ObjectTransform.Wrap(Symmetry.RotationFor(up, b.right, b.up));
        }

        // Every other member of an object's linked group: its mirror partner or its radial copies.
        List<PaintObject> Twins(PaintObject o)
        {
            var list = new List<PaintObject>(); if (o == null) return list;
            if (o.ring != 0) { foreach (var q in paintObjects) if (q.ring == o.ring && q.id != o.id) list.Add(q); return list; }
            var pair = Pair(o); if (pair != null) list.Add(pair);
            return list;
        }
        string LinkLabel(PaintObject o) { return o.ring != 0 ? "  (radial x" + o.slots + ")" : o.pairId != 0 ? "  (mirrored)" : ""; }

        // Places linked radial copies of a new object that is already in the list.
        void AddRadialCopies(PaintObject o)
        {
            RememberSymmetry(o, true);
            var origin = new Pick { point = o.world, normal = o.normal, view = o.view };
            var made = new List<PaintObject>();
            for (int k = 1; k < radialCount; k++)
            {
                Pick m; if (!RadialPick(origin, k, radialCount, out m) || (m.point - o.world).sqrMagnitude < SameSpot * SameSpot) continue;
                var q = o.Copy(); q.id = nextObjectId++; q.pairId = 0; q.ring = o.id; q.slot = k; q.slots = radialCount;
                if (o.wrap != null && (q.wrap = FindImageWrap(m)) == null) continue;
                q.view = m.view; q.world = m.point; q.normal = m.normal; q.uv = m.uv; q.rotation = Turned(o.view, o.rotation, m.view, 360f * k / radialCount);
                if (q.wrap != null) q.rotation = WrappedRingRotation(o, q, 360f * k / radialCount, RadialDirection);
                if (o.wrapAcross && o.wrap?.part != null && q.wrap?.part != null)
                    SetPartnerWrapOffset(q, Symmetry.Spin(WrapOffsetDirection(o), RadialDirection, 360f * k / radialCount));
                q.wing = SpinFloor(o.wing, symmetryAxis, RadialDirection, 360f * k / radialCount);
                made.Add(q);
            }
            if (made.Count == 0) return;
            o.ring = o.id; o.slot = 0; o.slots = radialCount;
            foreach (var q in made) { paintObjects.Add(q); MarkObject(q); }
            if (made.Count < radialCount - 1) status = "Placed " + (made.Count + 1) + " of " + radialCount + " copies: the others had no matching surface.";
        }

        // Copies the look (not the place) of one ring member to another.
        void SyncRingMember(PaintObject o, PaintObject q)
        {
            var copy = o.Copy(); copy.id = q.id; copy.pairId = 0; copy.ring = q.ring; copy.slot = q.slot; copy.slots = q.slots;
            copy.world = q.world; copy.normal = q.normal; copy.uv = q.uv; copy.view = q.view; copy.wrap = q.wrap; copy.wrapOffset = q.wrapOffset; copy.name = o.name;
            float degrees = 360f * (q.slot - o.slot) / o.slots;
            copy.rotation = o.wrap != null && o.wrap.part != null && copy.wrap != null && copy.wrap.part != null ?
                WrappedRingRotation(o, copy, degrees, GroupDirection(o)) : Turned(o.view, o.rotation, q.view, degrees, GroupDirection(o));
            MarkObject(q); paintObjects[paintObjects.IndexOf(q)] = copy; if (selected == q) selected = copy; MarkObject(copy);
        }

        // Puts every other ring member the right way round from one that moved.
        void MoveRing(PaintObject o)
        {
            var origin = new Pick { point = o.world, normal = o.normal, view = o.view };
            foreach (var q in Twins(o))
            {
                float degrees = 360f * (q.slot - o.slot) / o.slots;
                if (o.wrapAcross && o.wrap?.part != null && q.wrap?.part != null)
                {
                    MarkObject(q);
                    q.wing = SpinFloor(o.wing, GroupPivot(o), GroupDirection(o), degrees);
                    SetPartnerWrapOffset(q, Symmetry.Spin(WrapOffsetDirection(o), GroupDirection(o), degrees));
                    MarkObject(q);
                    continue;
                }
                Pick m; if (!RadialPick(origin, q.slot - o.slot, o.slots, out m, o) || (q.wrap != null && m.clone.part != q.wrap.part)) continue;
                MarkObject(q);
                if (q.wrap != null) SetWrappedAnchor(q, m);
                else { q.view = m.view; q.world = m.point; q.normal = m.normal; q.uv = m.uv; q.rotation = Turned(o.view, o.rotation, m.view, degrees, GroupDirection(o)); }
                MarkObject(q);
            }
        }
        static WingFloor SpinFloor(WingFloor f, Vector3 pivot, Vector3 direction, float degrees)
        {
            if (f.On) { f.Point = Symmetry.Around(f.Point, pivot, direction, degrees); f.Normal = Symmetry.Spin(f.Normal, direction, degrees); }
            return f;
        }
        static WingFloor MirrorFloor(WingFloor f, Vector3 pivot, Vector3 direction)
        {
            if (f.On) { f.Point = pivot + Symmetry.Reflect(f.Point - pivot, direction); f.Normal = Symmetry.Reflect(f.Normal, direction); }
            return f;
        }
        float WrappedRingRotation(PaintObject source, PaintObject copy, float degrees, Vector3 direction)
        {
            var up = WrappedImageUp(source.wrap, source.world, source.view, source.rotation);
            return WrappedImageAngle(copy.wrap, copy.world, copy.view, Symmetry.Spin(up, direction, degrees));
        }


    }
}
