using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Standard views: each looks straight at its side and backs off until the whole aircraft shows.
    public sealed partial class Paint3D
    {
        readonly List<Vector3> fitPoints = new List<Vector3>();
        bool frameWhenSized;

        void AddFitPoints(Bounds b)
        {
            for (int k = 0; k < 8; k++) fitPoints.Add(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
        }

        // Looks at the face of the craft whose outward direction is n, whichever way the hangar builds it.
        void Face(Vector3 n)
        {
            bool upright = Mathf.Abs(n.x) < .001f && Mathf.Abs(n.z) < .001f;
            Look(upright ? 0 : Mathf.Atan2(-n.x, -n.z) * Mathf.Rad2Deg, Mathf.Clamp(Mathf.Asin(Mathf.Clamp(n.y, -1, 1)) * Mathf.Rad2Deg, -85, 85));
        }
        void ShowSide(int view) { Face(frames[view].normal); FrameCraft(); }
        void ShowThreeQuarter() { Look(35, Mathf.Abs(frames[0].normal.y) > .5f ? 25 : 15); FrameCraft(); }

        void FrameCraft()
        {
            target = craftBounds.center + Shift;
            if (cam == null || fitPoints.Count == 0) { dist = craftBounds.size.magnitude * 1.05f; return; }
            float tan = Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad), wide = tan * cam.aspect * .93f, tall = tan * .88f; // the view buttons cover the top edge
            var back = Quaternion.Inverse(Quaternion.Euler(Mathf.Clamp(pitch, -85, 85), yaw, 0)); float need = .5f;
            foreach (var point in fitPoints) { Vector3 c = back * (point - craftBounds.center); need = Mathf.Max(need, ViewFit.Distance(c.x, c.y, c.z, wide, tall)); }
            dist = Mathf.Min(need, 150);
        }
    }
}
