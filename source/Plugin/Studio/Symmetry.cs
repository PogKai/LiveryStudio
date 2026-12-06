using System;
using UnityEngine;

namespace LiveryStudio
{
    // Radial symmetry about a rocket's vertical (Y) axis. Plain arithmetic.
    public static class Symmetry
    {
        public static readonly int[] Counts = { 2, 3, 4, 6, 8 };

        // Turns a vector about +Y the way Unity's AngleAxis does: +Z moves towards +X.
        public static Vector3 Spin(Vector3 v, float degrees)
        {
            double r = degrees * Math.PI / 180; float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            return new Vector3(v.x * c + v.z * s, v.y, -v.x * s + v.z * c);
        }

        public static Vector3 Around(Vector3 point, Vector3 axis, float degrees)
        {
            var turned = Spin(new Vector3(point.x - axis.x, 0, point.z - axis.z), degrees);
            return new Vector3(axis.x + turned.x, point.y, axis.z + turned.z);
        }

        public static Vector3 Unit(Vector3 v, Vector3 fallback)
        {
            double length = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            return double.IsNaN(length) || double.IsInfinity(length) || length < .00001 ? fallback : new Vector3((float)(v.x / length), (float)(v.y / length), (float)(v.z / length));
        }
        public static Vector3 Reflect(Vector3 v, Vector3 normal)
        {
            var n = Unit(normal, Vector3.right); float d = 2 * (v.x * n.x + v.y * n.y + v.z * n.z);
            return new Vector3(v.x - d * n.x, v.y - d * n.y, v.z - d * n.z);
        }
        public static Vector3 Spin(Vector3 v, Vector3 direction, float degrees)
        {
            var n = Unit(direction, Vector3.up);
            double r = degrees * Math.PI / 180; float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            float d = (v.x * n.x + v.y * n.y + v.z * n.z) * (1 - c);
            return new Vector3(v.x * c + (n.y * v.z - n.z * v.y) * s + n.x * d,
                v.y * c + (n.z * v.x - n.x * v.z) * s + n.y * d, v.z * c + (n.x * v.y - n.y * v.x) * s + n.z * d);
        }
        public static Vector3 Around(Vector3 point, Vector3 pivot, Vector3 direction, float degrees)
        {
            return pivot + Spin(point - pivot, direction, degrees);
        }
        public static Vector3 Direction(int axis, float heading, float tilt)
        {
            var start = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
            var turnAxis = axis == 1 ? Vector3.right : Vector3.up;
            var tiltAxis = axis == 2 ? Vector3.right : Vector3.forward;
            return Unit(Spin(Spin(start, turnAxis, heading), tiltAxis, tilt), start);
        }

        // The world direction of a picture's top, for a picture turned by "rotation" on a view's right and up axes.
        public static Vector3 PictureUp(Vector3 right, Vector3 up, float rotation)
        {
            double r = rotation * Math.PI / 180; float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            return new Vector3(up.x * c - right.x * s, up.y * c - right.y * s, up.z * c - right.z * s);
        }

        // The rotation that points a picture's top along "top" on another view.
        public static float RotationFor(Vector3 top, Vector3 right, Vector3 up)
        {
            double x = top.x * right.x + top.y * right.y + top.z * right.z, y = top.x * up.x + top.y * up.y + top.z * up.z;
            return (float)(Math.Atan2(-x, y) * 180 / Math.PI);
        }

        // The editor's setting: extra copies beyond the original, and whether it is radial.
        public static void FromEditor(int extraCopies, bool radialMethod, out bool on, out bool radial, out int count)
        {
            on = extraCopies > 0; radial = on && radialMethod;
            count = radial ? Math.Max(2, Math.Min(8, extraCopies + 1)) : 4;
        }
    }
}
