using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    public static partial class CamoPattern
    {
        public sealed partial class Mix2
        {
            // Shape data uses across and nose-to-tail coordinates normalized to the airframe.
            static readonly float[][] AggressorUpper =
            {
                new float[] { 1, -.20f,.27f, -.06f,.28f, .08f,.48f, -.29f,.56f, -.33f,.49f },
                new float[] { 1, -.22f,.45f, .11f,.36f, .22f,.43f, .15f,.57f, -.28f,.59f },
                new float[] { 1, -.97f,.72f, -.29f,.52f, -.35f,.59f, -.65f,.75f },
                new float[] { 1, -.94f,.75f, -.66f,.67f, -.64f,.76f, -.96f,.81f },
                new float[] { 1, -.68f,.75f, -.26f,.64f, -.16f,.68f, -.52f,.81f },
                new float[] { 1, .26f,.50f, .37f,.53f, .45f,.65f, .20f,.61f },
                new float[] { 1, .47f,.59f, .83f,.68f, .79f,.75f, .40f,.68f },
                new float[] { 1, .50f,.70f, .76f,.67f, .94f,.73f, .85f,.77f },
                new float[] { 1, -.19f,.62f, .12f,.58f, .17f,.69f, -.13f,.81f, -.24f,.76f },
                new float[] { 1, -.15f,.74f, .15f,.68f, .18f,.86f, -.05f,.98f, -.21f,.90f },
                new float[] { 1, -.10f,.76f, -.47f,.89f, -.34f,.95f, -.02f,.85f },
                new float[] { 1, .19f,.83f, .47f,.91f, .49f,.99f, .25f,.98f },
                new float[] { 2, -.20f,.16f, -.12f,.16f, -.13f,.29f, -.27f,.31f },
                new float[] { 2, -.26f,.53f, -.14f,.51f, -.18f,.70f, -.32f,.76f, -.33f,.67f },
                new float[] { 2, -.96f,.67f, -.72f,.66f, -.67f,.73f, -.99f,.75f },
                new float[] { 2, -.96f,.82f, -.63f,.77f, -.65f,.84f, -.98f,.88f },
                new float[] { 2, -.65f,.64f, -.54f,.58f, -.41f,.61f, -.48f,.65f },
                new float[] { 2, .23f,.52f, .37f,.59f, .35f,.68f, .23f,.66f },
                new float[] { 2, .23f,.63f, .36f,.61f, .44f,.71f, .60f,.77f, .32f,.79f },
                new float[] { 2, .35f,.75f, .51f,.74f, .62f,.82f, .43f,.88f },
                new float[] { 2, -.40f,.91f, -.29f,.89f, -.21f,.96f, -.29f,.99f },
                new float[] { 2, .23f,.88f, .35f,.90f, .22f,1.00f, .17f,.99f }
            };

            static readonly float[][] AggressorLower =
            {
                new float[] { 1, -.17f,.23f, .02f,.21f, .19f,.28f, .25f,.42f, -.10f,.45f },
                new float[] { 1, -.11f,.36f, .21f,.34f, .29f,.52f, .16f,.68f, -.19f,.58f },
                new float[] { 1, -.18f,.55f, .18f,.53f, .21f,.78f, .04f,.87f, -.21f,.68f },
                new float[] { 1, -.10f,.72f, .18f,.74f, .19f,.94f, -.02f,.99f, -.16f,.89f },
                new float[] { 1, -.80f,.72f, -.56f,.61f, -.28f,.51f, -.29f,.64f, -.57f,.77f },
                new float[] { 1, -.94f,.74f, -.66f,.76f, -.40f,.69f, -.48f,.80f, -.96f,.83f },
                new float[] { 1, .27f,.54f, .68f,.63f, .55f,.69f, .32f,.63f },
                new float[] { 1, .57f,.64f, .82f,.74f, .68f,.79f, .48f,.71f },
                new float[] { 1, .31f,.60f, .46f,.58f, .34f,.75f, .24f,.71f },
                new float[] { 1, -.44f,.86f, -.29f,.88f, -.32f,.99f, -.52f,.99f },
                new float[] { 1, .33f,.89f, .52f,.96f, .42f,1.01f, .23f,.96f },
                new float[] { 2, -.23f,.23f, -.15f,.19f, -.08f,.22f, -.18f,.27f },
                new float[] { 2, -.99f,.70f, -.68f,.68f, -.47f,.55f, -.60f,.62f, -.98f,.77f },
                new float[] { 2, -.88f,.84f, -.64f,.70f, -.53f,.72f, -.73f,.85f },
                new float[] { 2, -.53f,.76f, -.25f,.74f, -.27f,.83f, -.42f,.90f },
                new float[] { 2, -.27f,.61f, -.16f,.65f, -.16f,.90f, -.26f,.85f },
                new float[] { 2, .72f,.66f, .99f,.65f, .99f,.81f, .87f,.75f },
                new float[] { 2, .32f,.76f, .62f,.80f, .47f,.84f, .30f,.81f },
                new float[] { 2, -.44f,.85f, -.32f,.90f, -.20f,.98f, -.29f,.98f },
                new float[] { 2, .39f,.87f, .50f,.91f, .39f,.97f, .29f,.95f }
            };

            void FitAggressorBaseline(float[] points, SurfaceFeatures frame, float shift, float density)
            {
                float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
                for (int i = 1; i < points.Length; i += 3)
                {
                    bottom = Math.Min(bottom, points[i]);
                    top = Math.Max(top, points[i]);
                }

                var layout = shift == 0 ? AggressorUpper : AggressorLower;
                double halfSpan = frame.Span * .5;
                double sizeScale = Clamp(size, .5f, 2f);
                double widthScale = sizeScale * Math.Sqrt(Clamp(density, .5f, 1.8f));
                double rootShift = Clamp((frame.Nose - frame.Root) / frame.Length - .57f, -.13f, .10f);
                foreach (var stencil in layout)
                {
                    int count = (stencil.Length - 1) / 2;
                    double centreX = 0, centreZ = 0;
                    for (int i = 1; i < stencil.Length; i += 2)
                    {
                        centreX += stencil[i];
                        centreZ += stencil[i + 1];
                    }
                    centreX /= count;
                    centreZ /= count;
                    double rootWeight = Math.Max(0, 1 - Math.Abs(centreZ - .57) / .43);
                    double x = frame.Center + shift + centreX * halfSpan;
                    double z = frame.Nose - (centreZ + rootShift * rootWeight) * frame.Length;
                    var outline = new List<Point2>(count);
                    for (int i = 1; i < stencil.Length; i += 2)
                    {
                        outline.Add(new Point2(x + (stencil[i] - centreX) * halfSpan * widthScale,
                            z - (stencil[i + 1] - centreZ) * frame.Length * sizeScale));
                    }
                    var polygon = ConvexOutline(outline);
                    if (polygon.Count >= 3)
                        Export(polygon, ((int)stencil[0] - 1) % (colours - 1) + 1, bottom, top, .12f);
                }
            }

            static List<Point2> ConvexOutline(List<Point2> points)
            {
                points.Sort((a, b) => a.X == b.X ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
                var hull = new List<Point2>(points.Count * 2);
                for (int i = 0; i < points.Count; i++) AddHullPoint(hull, points[i], 0);
                int lower = hull.Count - 1;
                for (int i = points.Count - 2; i >= 0; i--) AddHullPoint(hull, points[i], lower);
                hull.RemoveAt(hull.Count - 1);
                return hull;
            }

            static void AddHullPoint(List<Point2> hull, Point2 point, int floor)
            {
                while (hull.Count > floor + 1)
                {
                    var a = hull[hull.Count - 2];
                    var b = hull[hull.Count - 1];
                    if ((b.X - a.X) * (point.Z - a.Z) - (b.Z - a.Z) * (point.X - a.X) > 1e-10) break;
                    hull.RemoveAt(hull.Count - 1);
                }
                hull.Add(point);
            }
        }
    }
}
