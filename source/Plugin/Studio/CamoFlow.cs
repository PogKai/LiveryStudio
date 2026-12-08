using System;

namespace LiveryStudio
{
    public static partial class CamoPattern
    {
        public sealed partial class Mix2
        {
            public static bool UseFlow, SolidUnder;

            sealed class SolidField : IColourField { public int At(float x, float y, float z) { return 0; } }

            // Stretched, warped noise along the airflow direction; colours ranked per field so tongues interlock.
            sealed class FlowDomain : IColourField
            {
                readonly SurfaceFeatures shape; readonly int seed;
                readonly float width, length, sweep, warp;
                readonly float[] thresholds;
                const float BodyShare = .065f, BodyStretch = 1.25f;

                public FlowDomain(float[] samples, SurfaceFeatures shape, float shift, float size, int seed, float[] shares)
                {
                    this.shape = shape; this.seed = seed;
                    var rng = new PatternRandom(seed);
                    float span = shape.Span, body = shape.Length, dia = shape.Diameter;
                    // Capped by body length so long crafts are not covered by a few blocks (design-notes "Flow size").
                    float baseWidth = Math.Min(BodyShare * body, shape.Wings ? Math.Min(Math.Min(1.05f * shape.BandWidth, .14f * span), 1.4f * dia) : .8f * dia);
                    width = Math.Max(.2f, baseWidth * Clamp(size, .4f, 2.5f));
                    length = width * rng.Next(1.7f, 2.1f);
                    sweep = shape.Wings ? .65f : 0;
                    warp = width * .6f;
                    thresholds = new float[shares.Length];
                    int sampleCount = samples.Length / 3, count = Math.Min(12000, sampleCount);
                    var scores = new float[shares.Length][];
                    for (int k = 1; k < shares.Length; k++) scores[k] = new float[count];
                    for (int i = 0; i < count; i++)
                    {
                        int at = (int)((long)i * sampleCount / count) * 3;
                        for (int k = 1; k < shares.Length; k++) scores[k][i] = Score(k, samples[at] - shift, samples[at + 1], samples[at + 2]);
                    }
                    var taken = new bool[count]; var ranked = new float[count];
                    for (int k = shares.Length - 1; k > 0; k--)
                    {
                        int open = 0;
                        for (int i = 0; i < count; i++) if (!taken[i]) ranked[open++] = scores[k][i];
                        int want = Math.Min(open, (int)Math.Round(shares[k] * count));
                        if (want == 0) { thresholds[k] = float.PositiveInfinity; continue; }
                        if (want == open) thresholds[k] = float.NegativeInfinity;
                        else { Array.Sort(ranked, 0, open); thresholds[k] = (ranked[open - want - 1] + ranked[open - want]) * .5f; }
                        for (int i = 0; i < count; i++) if (!taken[i] && scores[k][i] > thresholds[k]) taken[i] = true;
                    }
                }

                float Score(int k, float x, float y, float z)
                {
                    float u = x - shape.Center, h = y - shape.CenterHeight, t = z - shape.Root;
                    float wing = shape.Wings ? Math.Min(1, Math.Max(0, (Math.Abs(u) - shape.Diameter * .5f) / Math.Max(.1f, shape.BandWidth))) : 0;
                    float turn = wing * Math.Abs(u) * (sweep + .12f * (Noise(u / shape.Span * 3, 0, t / shape.Length * 3, seed + 61) - .5f) * 2);
                    // Shorter stretch on the fuselage, so a long body breaks into patches instead of one band.
                    float wl = width * (1 - .22f * wing), ll = width * BodyStretch + (length * .78f - width * BodyStretch) * wing;
                    float a = u + width * (.6f + .35f * wing) * (Noise(u / (width * 2), h / width, t / (length * 2), seed + 3) - .5f) * 2
                        + width * .35f * (Noise(t / (width * 2), h / width, u / (width * 4), seed + 73) - .5f) * 2;
                    float b = t + turn + length * .45f * (Noise(u / (width * 2), h / width, t / (length * 2), seed + 9) - .5f) * 2;
                    // Colours share one smooth field with a small private term, so the paints form connected nested shapes.
                    float shared = Noise(a / wl, h / width * .5f, b / ll, seed) * .9f + Noise(a / (wl * .45f), h / width, b / (ll * .45f), seed + 21) * .1f;
                    float own = Noise(a / (wl * 1.3f), h / width * .5f, b / (ll * 1.3f), seed + 131 * k);
                    return shared * .8f + own * .2f;
                }

                public int At(float x, float y, float z)
                {
                    for (int k = thresholds.Length - 1; k > 0; k--) if (Score(k, x, y, z) > thresholds[k]) return k;
                    return 0;
                }
            }
        }
    }
}
