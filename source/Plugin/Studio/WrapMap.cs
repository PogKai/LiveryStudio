using System;
using UnityEngine;

namespace LiveryStudio
{
    // Set when an image runs out along a wing. The point and upward normal describe that wing's top surface.
    internal struct WingFloor
    {
        public bool On;
        public Vector3 Point, Normal;
    }

    // A shell's radius and centre along its axis, evenly spaced, so tapering parts keep a true surface distance.
    internal sealed class ShellProfile
    {
        public Vector3 origin, axis;
        readonly float start, step;
        readonly float[] radius;
        readonly Vector3[] shift; // from the straight line through the origin to the shell's centre
        public readonly float Widest, FarthestShift;

        // Stations must be in rising order. Gaps (windows, wings in the way) are bridged in a straight line.
        public ShellProfile(Vector3 origin, Vector3 axis, float[] at, Vector3[] offsets, float[] sizes, float spacing)
        {
            this.origin = origin; this.axis = axis; start = at[0]; step = spacing;
            int count = Math.Max(2, (int)Math.Ceiling((at[at.Length - 1] - at[0]) / spacing) + 1);
            radius = new float[count]; shift = new Vector3[count];
            for (int i = 0, k = 0; i < count; i++)
            {
                float s = start + i * spacing;
                while (k < at.Length - 2 && at[k + 1] < s) k++;
                int next = Math.Min(at.Length - 1, k + 1);
                float t = at[next] - at[k] < .0001f ? 0 : Mathf.Clamp01((s - at[k]) / (at[next] - at[k]));
                radius[i] = sizes[k] + (sizes[next] - sizes[k]) * t;
                shift[i] = offsets[k] + (offsets[next] - offsets[k]) * t;
                Widest = Mathf.Max(Widest, radius[i]);
                FarthestShift = Mathf.Max(FarthestShift, Mathf.Sqrt(Vector3.Dot(shift[i], shift[i])));
            }
        }

        // Past either end the end's size is held.
        public void At(float s, out Vector3 centre, out float size)
        {
            float place = Mathf.Clamp((s - start) / step, 0, radius.Length - 1.0001f);
            int i = (int)place; float t = place - i;
            size = radius[i] + (radius[i + 1] - radius[i]) * t;
            centre = origin + axis * s + shift[i] + (shift[i + 1] - shift[i]) * t;
        }
    }

    // The two paint coordinates are longitudinal distance and distance along the shell.
    internal struct WrapMap
    {
        public Vector3 anchor, centre, axis, radial, tangent;
        public Vector3 top; // the craft's upward direction; the anchor's own direction when unset
        public float radius, arcSign, axialSign;
        public bool arcHorizontal;
        // When set, centre and radius follow it along the axis; the fields above describe the anchor's station.
        public ShellProfile profile;
        // With a wing floor, the shell is painted down to where that wing meets it, not round the belly.
        public WingFloor wing;
        const float Shoulder = Mathf.PI * .5f, NoFloorLimit = 100 * Mathf.PI / 180, FloorSlack = .04f;

        // The anchor's angle from the craft's top, and the sideways direction in which that angle grows.
        float TopAngle(out Vector3 up, out Vector3 side)
        {
            up = top.sqrMagnitude > .5f ? top : radial;
            float angle = Mathf.Atan2(Vector3.Dot(up, tangent), Vector3.Dot(up, radial));
            side = tangent * Mathf.Cos(angle) - radial * Mathf.Sin(angle);
            return angle;
        }

        // Shell below the level where the wing meets it belongs under the wing.
        bool UnderWing(Vector3 shellPoint)
        {
            if (!wing.On) return false;
            TopAngle(out Vector3 up, out Vector3 side);
            Vector3 from = shellPoint - centre;
            float height = Vector3.Dot(from, up);
            if (wing.Normal.sqrMagnitude < .5f)
                return Mathf.Abs(Mathf.Atan2(Vector3.Dot(from, side), height)) > NoFloorLimit;
            Vector3 onWing = wing.Point - centre;
            float wingSide = Vector3.Dot(onWing, side), wingHeight = Vector3.Dot(onWing, up);
            float slope = -Vector3.Dot(wing.Normal, side) / Mathf.Max(.5f, Vector3.Dot(wing.Normal, up));
            // Follow the wing's slope in to the shell to find the height of the join.
            float join = wingHeight, edge = wingSide < 0 ? -radius : radius;
            for (int i = 0; i < 3; i++)
            {
                join = Mathf.Clamp(wingHeight + slope * (edge - wingSide), -radius, radius * .95f);
                edge = (wingSide < 0 ? -1 : 1) * Mathf.Sqrt(Mathf.Max(0, radius * radius - join * join));
            }
            return height < join - FloorSlack;
        }

        // Fits a cross-section's round shell to points taken all round it. Intakes, pods and gaps are left out:
        // a shell needs one unbroken arc of at least a quarter turn and enough points in all.
        public const int RingSamples = 24;
        public static bool FitShell(Vector2[] ring, bool[] seen, float guess, out Vector2 middle, out float size)
        {
            middle = default(Vector2); size = 0;
            int count = ring.Length, best = 0;
            float bestError = float.MaxValue;
            var inlier = new bool[count]; var chosen = new bool[count];
            for (int spread = 2; spread <= count / 3; spread++)
                for (int i = 0; i < count; i++)
                {
                    int j = (i + spread) % count, k = (i + spread * 2) % count;
                    if (!seen[i] || !seen[j] || !seen[k] || !FitCircle(ring[i], ring[j], ring[k], out Vector2 c, out float r) ||
                        r < guess * .4f || r > guess * 1.6f) continue;
                    int total = 0, run = 0, longest = 0; float error = 0;
                    for (int n = 0; n < count * 2; n++)
                    {
                        int at = n % count; bool on = false;
                        if (seen[at])
                        {
                            float dx = ring[at].x - c.x, dy = ring[at].y - c.y, off = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - r);
                            on = off <= r * .035f;
                            if (n < count && on) { total++; error += off; }
                        }
                        if (n < count) inlier[at] = on;
                        run = on ? run + 1 : 0;
                        longest = Math.Max(longest, Math.Min(run, count));
                    }
                    if (total < 9 || longest < 7 || total < best || (total == best && error >= bestError)) continue;
                    best = total; bestError = error; middle = c; size = r;
                    Array.Copy(inlier, chosen, count);
                }
            if (best == 0) return false;
            LeastSquaresCircle(ring, chosen, ref middle, ref size);
            return true;
        }

        static void LeastSquaresCircle(Vector2[] points, bool[] use, ref Vector2 middle, ref float size)
        {
            double mx = 0, my = 0; int n = 0;
            for (int i = 0; i < points.Length; i++) if (use[i]) { mx += points[i].x; my += points[i].y; n++; }
            mx /= n; my /= n;
            double uu = 0, uv = 0, vv = 0, uz = 0, vz = 0, z = 0;
            for (int i = 0; i < points.Length; i++)
            {
                if (!use[i]) continue;
                double u = points[i].x - mx, v = points[i].y - my, s = u * u + v * v;
                uu += u * u; uv += u * v; vv += v * v; uz += u * s; vz += v * s; z += s;
            }
            double d = uu * vv - uv * uv;
            if (Math.Abs(d) < 1e-12) return;
            double a = (uz * vv - vz * uv) / (2 * d), b = (vz * uu - uz * uv) / (2 * d);
            middle = new Vector2((float)(a + mx), (float)(b + my));
            size = (float)Math.Sqrt(a * a + b * b + z / n);
        }

        // The circle through three points of a cross-section. False when they are nearly in a line.
        public static bool FitCircle(Vector2 a, Vector2 b, Vector2 c, out Vector2 middle, out float size)
        {
            middle = default(Vector2); size = 0;
            float d = 2 * (a.x * (b.y - c.y) + b.x * (c.y - a.y) + c.x * (a.y - b.y));
            if (Mathf.Abs(d) < .0001f) return false;
            float aa = a.x * a.x + a.y * a.y, bb = b.x * b.x + b.y * b.y, cc = c.x * c.x + c.y * c.y;
            middle = new Vector2((aa * (b.y - c.y) + bb * (c.y - a.y) + cc * (a.y - b.y)) / d,
                (aa * (c.x - b.x) + bb * (a.x - c.x) + cc * (b.x - a.x)) / d);
            float dx = a.x - middle.x, dy = a.y - middle.y;
            size = Mathf.Sqrt(dx * dx + dy * dy);
            return true;
        }
        public Vector3 Right { get { return arcHorizontal ? tangent * arcSign : axis * axialSign; } }
        public Vector3 Up { get { return arcHorizontal ? axis * axialSign : tangent * arcSign; } }

        public static bool AllowAttachedProjection(bool roundNeighbour, int view) { return roundNeighbour || view == 0; }

        public bool Coordinates(Vector3 point, out float x, out float y)
        {
            return Coordinates(point, false, out x, out y);
        }

        // The plain cylinder that matches the shell at one distance along the profile's axis.
        public WrapMap Station(float s)
        {
            if (profile == null) return this;
            var local = this;
            profile.At(s, out local.centre, out local.radius);
            local.profile = null;
            return local;
        }

        // The station of a chart position, measured from the anchor.
        float StationOf(float x, float y) { return Vector3.Dot(anchor - profile.origin, axis) + (arcHorizontal ? y : x) * axialSign; }
        public WrapMap At(float x, float y) { return profile == null ? this : Station(StationOf(x, y)); }

        public bool Coordinates(Vector3 point, bool attachedSurface, out float x, out float y)
        {
            if (profile != null) return Station(Vector3.Dot(point - profile.origin, axis)).Coordinates(point, attachedSurface, out x, out y);
            x = y = 0;
            Vector3 fromAxis = point - centre;
            float along = Vector3.Dot(point - anchor, axis) * axialSign;
            float u = Vector3.Dot(fromAxis, radial), v = Vector3.Dot(fromAxis, tangent);
            float squared = u * u + v * v;
            if (squared < radius * radius * .6f || (!attachedSurface && squared > radius * radius * 1.6f)) return false;
            float angle = Mathf.Atan2(v, u);
            if (!attachedSurface && UnderWing(point)) return false;
            float arc = angle * radius;
            if (attachedSurface && squared > radius * radius) arc = AlongWing(angle, Mathf.Sqrt(squared));
            arc *= arcSign;
            x = arcHorizontal ? arc : along;
            y = arcHorizontal ? along : arc;
            return true;
        }

        // Distance over the shell to where a wing at this height leaves it, then straight out along the wing.
        float AlongWing(float angle, float reach)
        {
            float anchorAngle = TopAngle(out _, out _);
            float fromTop = angle - anchorAngle;
            if (fromTop > Mathf.PI) fromTop -= Mathf.PI * 2; else if (fromTop < -Mathf.PI) fromTop += Mathf.PI * 2;
            float height = reach * Mathf.Cos(fromTop), side = reach * Mathf.Abs(Mathf.Sin(fromTop)), unrolled;
            if (Mathf.Abs(height) >= radius)
                unrolled = fromTop * radius + (reach - radius) * Mathf.Clamp(fromTop / Shoulder, -1, 1);
            else
            {
                float leaves = Mathf.Acos(height / radius);
                unrolled = Mathf.Sign(fromTop) * (leaves * radius + side - radius * Mathf.Sin(leaves));
            }
            return anchorAngle * radius + unrolled;
        }

        // For a chart position past the shell: which way is out along the wing, how far to start looking, and the
        // distance from the craft's top that a surface there must reproduce.
        public void WingReach(float x, float y, out Vector3 outwards, out float reach, out float distance)
        {
            if (profile != null) { At(x, y).WingReach(x, y, out outwards, out reach, out distance); return; }
            float anchorAngle = TopAngle(out _, out Vector3 side);
            float fromTop = (arcHorizontal ? x : y) * arcSign + anchorAngle * radius;
            outwards = side * (fromTop < 0 ? -1 : 1);
            distance = Mathf.Abs(fromTop);
            reach = radius + Mathf.Max(0, distance - radius * Shoulder);
        }

        public float DistanceFromTop(float x, float y)
        {
            if (profile != null) return At(x, y).DistanceFromTop(x, y);
            return Mathf.Abs((arcHorizontal ? x : y) * arcSign + TopAngle(out _, out _) * radius);
        }

        // Resolve a pointer beyond a clipped model edge on the nominal shell.
        public bool Pointer(Vector3 origin, Vector3 direction, out float x, out float y)
        {
            x = y = 0;
            if (profile == null) return PointerOnCylinder(origin, direction, out x, out y, out _);
            // Each try measures where it landed and takes the shell's size there.
            float s = Vector3.Dot(anchor - profile.origin, axis);
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (!Station(s).PointerOnCylinder(origin, direction, out x, out y, out float landed)) return false;
                s += landed; // a station sits level with s
            }
            return true;
        }

        bool PointerOnCylinder(Vector3 origin, Vector3 direction, out float x, out float y, out float axialHit)
        {
            x = y = axialHit = 0;
            Vector3 offset = origin - centre;
            Vector3 start = offset - axis * Vector3.Dot(offset, axis);
            Vector3 slope = direction - axis * Vector3.Dot(direction, axis);
            float a = Vector3.Dot(slope, slope);
            if (a < .000001f) return false;
            float b = Vector3.Dot(start, slope);
            float discriminant = b * b - a * (Vector3.Dot(start, start) - radius * radius);
            float t = (-b - Mathf.Sqrt(Mathf.Max(0, discriminant))) / a;
            if (t < 0 && discriminant > 0) t = (-b + Mathf.Sqrt(discriminant)) / a;
            if (t < 0) return false;
            Vector3 radialHit = start + slope * t;
            if (radialHit.sqrMagnitude < .000001f) return false;
            float axial = Vector3.Dot(offset + direction * t, axis);
            // Measured from this map's own centre, which a station keeps level with the original's.
            axialHit = axial;
            return Coordinates(centre + axis * axial + radialHit.normalized * radius, out x, out y);
        }

        public bool Direction(float x, float y, out Vector3 origin, out Vector3 outward)
        {
            if (profile != null) return At(x, y).Direction(x, y, out origin, out outward);
            float angle = (arcHorizontal ? x : y) * arcSign / radius;
            float axial = (arcHorizontal ? y : x) * axialSign;
            origin = centre + axis * (Vector3.Dot(anchor - centre, axis) + axial);
            outward = radial * Mathf.Cos(angle) + tangent * Mathf.Sin(angle);
            return Mathf.Abs(angle) <= Mathf.PI && !UnderWing(origin + outward * radius);
        }
    }

}
