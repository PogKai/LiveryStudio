using System;
using UnityEngine;

namespace LiveryStudio
{
    // Skips paint pieces too small on screen to show, in flight only, never on the active vessel.
    // Detail paint under 3 px is skipped; base paint always draws.
    static class PaintCull
    {
        const float DetailPx = 3f, BasePx = 0f;

        // Screen pixels per metre at 1 m for this camera, from its projection so zoomed cameras keep their paint; 0 turns culling off.
        public static float Scale(Camera camera)
        {
            if (!HighLogic.LoadedSceneIsFlight || camera.orthographic) return 0f;
            return camera.projectionMatrix.m11 * camera.pixelHeight * .5f;
        }

        public static bool Culls(bool detail) { return (detail ? DetailPx : BasePx) > 0f; }

        public static bool TooSmall(float scale, Vector3 eye, Vector3 centre, float radius, bool detail, Part parent, Vessel active)
        {
            float limit = detail ? DetailPx : BasePx;
            if (scale <= 0f || limit <= 0f || radius <= 0f || (active != null && parent.vessel == active)) return false;
            float distance = Vector3.Distance(eye, centre) - radius;
            return distance > 0f && 2f * radius * scale / distance < limit;
        }
    }
}
