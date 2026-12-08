using System;

namespace LiveryStudio
{
    public static partial class CamoPattern
    {
        public sealed partial class Mix2
        {
            public static bool UseSweep;

            interface IColourField { int At(float x, float y, float z); }

            // Diagonal colour bands that bend across the wings; cuts are ranked so each colour hits its share.
            sealed class SweepDomain : IColourField
            {
                readonly SurfaceFeatures shape; readonly int seed, colours;
                readonly float period, offset, lean, wingBend, bendLength, noiseFreq, noiseAmount;
                readonly float[] cuts; readonly float edgeFreq, edgeAmount;
                float Edge(int k, float x, float y, float z) { return edgeAmount * (Noise(x * edgeFreq, y * edgeFreq, z * edgeFreq, seed + 97 * k) - .5f) * 2; }

                public SweepDomain(float[] samples, SurfaceFeatures shape, float shift, float size, int seed, float[] shares)
                {
                    this.shape = shape; this.seed = seed; colours = shares.Length;
                    var rng = new PatternRandom(seed);
                    period = Math.Max(.2f, shape.BandWidth * Clamp(size, .4f, 2.5f) * 1.8f);
                    offset = rng.Next(0f, 1f);
                    lean = shape.Rocket ? 0 : rng.Next(.2f, .6f);
                    wingBend = shape.Wings ? rng.Next(.35f, .65f) : 0;
                    bendLength = Math.Max(.2f, shape.Length * .25f);
                    noiseFreq = 1 / Math.Max(.3f, period * 1.6f);
                    noiseAmount = period * .36f; edgeFreq = 1 / Math.Max(.3f, period * 2.2f); edgeAmount = .09f;
                    int sampleCount = samples.Length / 3, count = Math.Min(12000, sampleCount);
                    var px = new float[count][];
                    var phases = new float[count]; var q = new float[count];
                    for (int i = 0; i < count; i++)
                    {
                        int at = (int)((long)i * sampleCount / count) * 3;
                        px[i] = new[] { samples[at] - shift, samples[at + 1], samples[at + 2] };
                        phases[i] = Phase(px[i][0], px[i][1], px[i][2]);
                    }
                    cuts = new float[colours];
                    cuts[colours - 1] = float.PositiveInfinity;
                    float cumulative = 0;
                    for (int k = 0; k < colours - 1; k++)
                    {
                        cumulative += shares[k];
                        for (int i = 0; i < count; i++) q[i] = phases[i] - Edge(k, px[i][0], px[i][1], px[i][2]);
                        var sorted = (float[])q.Clone(); Array.Sort(sorted);
                        int index = Math.Max(1, Math.Min(count - 1, (int)Math.Round(cumulative * count)));
                        cuts[k] = (sorted[index - 1] + sorted[Math.Min(count - 1, index)]) * .5f;
                    }
                    // Edge offsets overlap neighbouring ranges slightly, so nudge each cut toward its target count.
                    for (int pass = 0; pass < 4; pass++)
                    {
                        float want = 0;
                        for (int k = 0; k < colours - 1; k++)
                        {
                            want += shares[k]; int have = 0;
                            for (int i = 0; i < count; i++) if (Pick(phases[i], px[i][0], px[i][1], px[i][2]) <= k) have++;
                            cuts[k] += (want - have / (float)count) * .5f;
                        }
                    }
                }

                static float Bend(float t, float length) { float e = (float)Math.Exp(2 * Clamp(t / length, -8, 8)); return length * (e - 1) / (e + 1); }

                float Phase(float x, float y, float z)
                {
                    float u = x - shape.Center, h = y - shape.CenterHeight, t = z - shape.Root;
                    if (shape.Rocket)
                    {
                        int cycles = Math.Max(2, (int)Math.Round(Math.PI * shape.Diameter / period));
                        float angle = (float)(Math.Atan2(h, u) / (2 * Math.PI));
                        return Frac(cycles * angle + .35f * t / period + offset + .5f * Noise(x * noiseFreq, y * noiseFreq, z * noiseFreq, seed + 5));
                    }
                    float r = Math.Max(.1f, shape.Diameter * .5f);
                    float wing = shape.Wings ? Clamp((Math.Abs(u) - r) / Math.Max(.1f, shape.BandWidth), 0, 1) : 0;
                    wing = wing * wing * (3 - 2 * wing);
                    float side = u < 0 ? -1 : 1;
                    float d = u + lean * t + wing * side * wingBend * Bend(t, bendLength);
                    d += noiseAmount * (Noise(x * noiseFreq, y * noiseFreq, z * noiseFreq, seed + 5) - .5f) * 2;
                    d += .35f * noiseAmount * (Noise(x * noiseFreq * 2.3f, y * noiseFreq * 2.3f, z * noiseFreq * 2.3f, seed + 41) - .5f) * 2;
                    d += .4f * h;
                    return Frac(d / period + offset);
                }

                static float Frac(float v) { return v - (float)Math.Floor(v); }

                public int At(float x, float y, float z)
                {
                    return Pick(Phase(x, y, z), x, y, z);
                }

                int Pick(float p, float x, float y, float z)
                {
                    for (int k = 0; k < colours - 1; k++) if (p - Edge(k, x, y, z) <= cuts[k]) return k;
                    return colours - 1;
                }
            }
        }
    }
}
