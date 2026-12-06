using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // The outline of what a sized tool will cover, lying on the craft's surface.
    public sealed partial class Paint3D
    {
        const int FootprintPoints = 64;
        readonly List<Pick> footprintCopies = new List<Pick>();

        void DrawFootprint(Rect view, Vector2 mouse)
        {
            if (Event.current.type != EventType.Repaint || ModalOpen || ui.PopupOpen || orbiting || panning) return;
            bool brush = tool == Tool.Brush || tool == Tool.Eraser || tool == Tool.Line;
            bool stamping = tool == Tool.Stamp && stampW > 0;
            bool maskBrush = tool == Tool.Protect && maskMode >= MaskMode.Magic && maskMode <= MaskMode.Erase;
            bool ball = maskBrush;
            if (!brush && !stamping && !ball) return;
            var at = new Vector2((mouse.x - view.x) / view.width, 1 - (mouse.y - view.y) / view.height);
            if (!Raycast(ViewRay(at), out Pick p) || (brush && !CanStroke(p))) return;

            footprintCopies.Clear();
            if (tool != Tool.Protect || maskBrush) footprintCopies.AddRange(SymmetryCopies(p));
            Footprint(p, ball, stamping, stampRotation, view, new Color(1, 1, 1, .85f));
            foreach (var copy in footprintCopies)
            {
                if (brush && !CanStroke(copy)) continue;
                float turned = !stamping ? 0 : RadialOn ? Turned(p.view, stampRotation, copy.view, RingAngle(p.point, copy.point))
                    : MirroredRotation(p.view, stampRotation, copy.view, MirrorNormal, true);
                Footprint(copy, ball, stamping, turned, view, new Color(.4f, .9f, 1, .75f));
            }
        }

        // The mask brush reaches a set distance through space. The paint tools and stamp cover what lies
        // under their shape as their view sees it. Each outline is traced the same way as its tool works.
        void Footprint(Pick p, bool ball, bool stamping, float rotation, Rect view, Color colour)
        {
            float radius = ball ? Mathf.Max(.006f, size * .5f) : size * .5f;
            bool previous = false, first = false;
            Vector3 last = default(Vector3), start = default(Vector3);
            Vector3 normal = p.normal.normalized;
            Vector3 side = Vector3.Cross(normal, Mathf.Abs(normal.y) < .9f ? Vector3.up : Vector3.right).normalized, other = Vector3.Cross(normal, side);
            var frame = frames[p.view];
            float turn = rotation * Mathf.Deg2Rad;
            Vector3 across = frame.right * Mathf.Cos(turn) + frame.up * Mathf.Sin(turn), upward = frame.up * Mathf.Cos(turn) - frame.right * Mathf.Sin(turn);
            for (int i = 0; i <= FootprintPoints; i++)
            {
                Vector3 point = default(Vector3);
                bool found;
                if (i == FootprintPoints) { found = first; point = start; }
                else
                {
                    float t = i / (float)FootprintPoints, angle = t * Mathf.PI * 2;
                    if (ball) found = OnBall(p.point, normal, side * Mathf.Cos(angle) + other * Mathf.Sin(angle), radius, out point);
                    else
                    {
                        Vector2 flat;
                        if (stamping) flat = Perimeter(t, stampSize * .5f, stampSize * stampH / stampW * .5f);
                        else if (tip == BrushTip.Square && tool != Tool.Line) flat = Perimeter(t, radius, radius);
                        else flat = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                        var offset = stamping ? across * flat.x + upward * flat.y : frame.right * flat.x + frame.up * flat.y;
                        found = UnderShape(p.point + offset, frame.normal, out point);
                    }
                    if (i == 0) { first = found; start = point; }
                }
                bool shown = found && WrapPointVisible(point);
                // a long jump means the outline has dropped to another surface, so the two are not joined
                if (shown && previous && (point - last).sqrMagnitude < Mathf.Max(.01f, radius * radius * .5f))
                {
                    GuideLine(last, point, view, new Color(0, 0, 0, .4f), 3.5f);
                    GuideLine(last, point, view, colour, 1.5f);
                }
                previous = shown; last = point;
            }
        }

        // A point of a rectangle's outline, going once round as t goes from 0 to 1.
        static Vector2 Perimeter(float t, float halfWidth, float halfHeight)
        {
            float s = t * 4; int edge = Mathf.Min(3, (int)s); float along = (s - edge) * 2 - 1;
            return edge == 0 ? new Vector2(along * halfWidth, -halfHeight) : edge == 1 ? new Vector2(halfWidth, along * halfHeight) :
                edge == 2 ? new Vector2(-along * halfWidth, halfHeight) : new Vector2(-halfWidth, -along * halfHeight);
        }

        bool UnderShape(Vector3 spot, Vector3 toViewer, out Vector3 point)
        {
            point = default(Vector3);
            if (!Physics.Raycast(spot + toViewer * 40 + Shift, -toViewer, out RaycastHit hit, 80, 1 << CloneLayer, QueryTriggerInteraction.Ignore)) return false;
            point = hit.point - Shift + hit.normal * .006f;
            return true;
        }

        // Where the surface leaves a ball of the given radius, in one direction from its centre.
        bool OnBall(Vector3 centre, Vector3 normal, Vector3 direction, float radius, out Vector3 point)
        {
            point = default(Vector3);
            float reach = radius;
            bool found = false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var from = centre + direction * reach + normal * (radius + .1f);
                if (!Physics.Raycast(from + Shift, -normal, out RaycastHit hit, radius * 2 + .5f, 1 << CloneLayer, QueryTriggerInteraction.Ignore)) { reach *= .75f; continue; }
                var surface = hit.point - Shift;
                float distance = (surface - centre).magnitude;
                point = surface + hit.normal * .006f; found = distance < radius * 1.3f;
                if (Mathf.Abs(distance - radius) < radius * .04f) return true;
                reach = Mathf.Clamp(reach * radius / Mathf.Max(.0001f, distance), radius * .15f, radius * 1.5f);
            }
            return found;
        }
    }
}
