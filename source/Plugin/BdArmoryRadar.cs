using System;
using System.Reflection;
using UnityEngine;

namespace LiveryStudio
{
    internal static class BdArmoryRadar
    {
        static readonly FieldInfo RadarCamera = Type.GetType("BDArmory.Radar.RadarUtils, BDArmory", false)?
            .GetField("radarCam", BindingFlags.Static | BindingFlags.NonPublic);

        public static bool IsSampling(Camera camera)
        {
            return camera.name == "RadarCamera" && (RadarCamera?.GetValue(null) as Camera) == camera;
        }
    }
}
