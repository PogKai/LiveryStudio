using UnityEngine;

namespace LiveryStudio
{
    // Right-drag orbit from raw mouse motion, so a mod that pins the cursor cannot stall it (design-notes "Orbit input").
    public sealed partial class Paint3D
    {
        const float OrbitDegreesPerUnit = .4f, DefaultPixelsPerAxis = 10;
        float pixelsPerAxis;
        Vector2 lastPointer; bool pointerSeen;

        // Learns screen pixels per raw-axis unit from free movement; no button is held, so no mod is pinning the cursor.
        void LearnMouseScale()
        {
            Vector2 now = Input.mousePosition, moved = now - lastPointer; bool had = pointerSeen;
            lastPointer = now; pointerSeen = true;
            if (!had || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2)) return;
            float axis = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")).magnitude, pixels = moved.magnitude;
            if (axis < 1e-4f || pixels < 3) return;
            float ratio = Mathf.Clamp(pixels / axis, .5f, 500);
            pixelsPerAxis = pixelsPerAxis <= 0 ? ratio : Mathf.Lerp(pixelsPerAxis, ratio, .1f);
        }

        // Same speed as the old drag-delta orbit: degrees per studio layout unit.
        void OrbitFromAxes(float layoutScale)
        {
            if (!orbiting || layoutScale <= 0) return;
            float units = (pixelsPerAxis > 0 ? pixelsPerAxis : DefaultPixelsPerAxis) / layoutScale;
            var d = new Vector2(Input.GetAxisRaw("Mouse X"), -Input.GetAxisRaw("Mouse Y")) * units;
            if (d.sqrMagnitude > 4) polyRightMoved = true;
            yaw += d.x * OrbitDegreesPerUnit; pitch += d.y * OrbitDegreesPerUnit;
        }
    }
}
