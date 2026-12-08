using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    public static partial class CamoPattern
    {
        public sealed partial class Mix2
        {
            SurfaceFeatures features;
            IColourField upperPatches, lowerPatches;

            public void MeasureSurface(float[] samples, bool rocket)
            {
                if (samples != null && samples.Length >= 60) features = new SurfaceFeatures(samples, rocket);
            }

            public void Fit(float[] top, float[] under = null, bool aggressorBaseline = false, float density = 1)
            {
                if (style != Style.Splinter && style != Style.Patches) return;
                stencils.Clear();
                upperPatches = lowerPatches = null;
                if (top == null || top.Length < 60) return;
                var shape = features ?? new SurfaceFeatures(top, false);
                int lowerSeed = unchecked(seed * 31 + 17);
                if (style == Style.Splinter)
                {
                    if (aggressorBaseline && shape.Wings)
                    {
                        FitAggressorBaseline(top, shape, 0, density);
                        if (under != null && under.Length >= 60) FitAggressorBaseline(under, shape, UnderShift, density);
                    }
                    else
                    {
                        if (!(UseSquare && FitSquare(top, shape, 0, seed)) && !(UseLayered && FitLayered(top, shape, 0, seed))) FitDomain(top, shape, 0, new PatternRandom(seed));
                        if (under != null && under.Length >= 60 && !(UseSquare && FitSquare(under, shape, UnderShift, lowerSeed)) && !(UseLayered && FitLayered(under, shape, UnderShift, lowerSeed))) FitDomain(under, shape, UnderShift, new PatternRandom(lowerSeed));
                    }
                }
                else
                {
                    upperPatches = UseFlow ? (IColourField)new FlowDomain(top, shape, 0, size, seed, share) : UseSweep ? (IColourField)new SweepDomain(top, shape, 0, size, seed, share) : new PatchDomain(top, shape, 0, size, seed, share);
                    if (under != null && under.Length >= 3) lowerPatches = UseFlow && SolidUnder ? (IColourField)new SolidField() : UseFlow ? (IColourField)new FlowDomain(under, shape, UnderShift, size, lowerSeed, share) : UseSweep ? (IColourField)new SweepDomain(under, shape, UnderShift, size, lowerSeed, share) : new PatchDomain(under, shape, UnderShift, size, lowerSeed, share);
                }
            }

            static float Clamp(float value, float min, float max) { return Math.Max(min, Math.Min(max, value)); }
            static float Percentile(float[] sorted, float rank) { return sorted[(int)((sorted.Length - 1) * rank)]; }
            sealed class SurfaceFeatures
            {
                public readonly float Center, Span, Nose, Tail, Diameter, CenterHeight, Root;
                public readonly float LeftAngle, RightAngle, BandWidth;
                public readonly bool Wings, Rocket;
                public float Length { get { return Nose - Tail; } }

                public SurfaceFeatures(float[] samples, bool rocket)
                {
                    Rocket = rocket;
                    int count = samples.Length / 3;
                    var across = new float[count];
                    var height = new float[count];
                    var along = new float[count];
                    for (int i = 0; i < count; i++)
                    {
                        across[i] = samples[i * 3];
                        height[i] = samples[i * 3 + 1];
                        along[i] = samples[i * 3 + 2];
                    }
                    Array.Sort(across); Array.Sort(height); Array.Sort(along);
                    float left = Percentile(across, .01f), right = Percentile(across, .99f);
                    Center = (left + right) * .5f;
                    Span = Math.Max(.2f, right - left);
                    CenterHeight = (Percentile(height, .05f) + Percentile(height, .95f)) * .5f;
                    Nose = Percentile(along, .98f);
                    Tail = Math.Min(Nose - .2f, Percentile(along, .02f));
                    var bodyHeight = new List<float>();
                    for (int i = 0; i < samples.Length; i += 3)
                        if (Math.Abs(samples[i] - Center) <= Span * .13f &&
                            samples[i + 2] > Tail + Length * .2f && samples[i + 2] < Nose - Length * .2f)
                            bodyHeight.Add(samples[i + 1]);
                    var body = bodyHeight.ToArray();
                    Array.Sort(body);
                    Diameter = Math.Max(Span * .08f, body.Length >= 10 ? Percentile(body, .88f) - Percentile(body, .12f) : Span * .24f);
                    Wings = !rocket && Span >= Diameter * 1.65f && Span >= Length * .35f;
                    float leftChord = 0, rightChord = 0, leftRoot = 0, rightRoot = 0;
                    LeftAngle = Wings ? SweepSide(samples, -1, out leftChord, out leftRoot) : .78f;
                    RightAngle = Wings ? SweepSide(samples, 1, out rightChord, out rightRoot) : -.78f;
                    if (Wings)
                    {
                        float chord = (leftChord + rightChord) * .5f;
                        BandWidth = Clamp(.45f * chord + .25f * Diameter, .10f * Span, .22f * Span);
                        Root = Clamp((leftRoot + rightRoot) * .5f, Nose - .65f * Length, Nose - .45f * Length);
                    }
                    else
                    {
                        BandWidth = Clamp(.85f * Diameter, .08f * Length, .30f * Length);
                        Root = Nose - Length * .54f;
                    }
                }

                float SweepSide(float[] points, int side, out float chord, out float root)
                {
                    const int bins = 6;
                    var edges = new List<float>[bins];
                    for (int i = 0; i < bins; i++) edges[i] = new List<float>();
                    for (int i = 0; i < points.Length; i += 3)
                    {
                        float fraction = (points[i] - Center) * side / (Span * .5f);
                        int bin = (int)Math.Floor((fraction - .23f) / .11f);
                        if (bin >= 0 && bin < bins) edges[bin].Add(points[i + 2]);
                    }
                    double sx = 0, sz = 0, sxx = 0, sxz = 0;
                    float chords = 0, rootHint = float.NaN;
                    int count = 0;
                    for (int i = 0; i < bins; i++)
                    {
                        if (edges[i].Count < 4) continue;
                        float[] values = edges[i].ToArray();
                        Array.Sort(values);
                        float front = Percentile(values, .92f), back = Percentile(values, .08f);
                        float x = (.285f + i * .11f) * Span * .5f * side;
                        sx += x; sz += front; sxx += x * x; sxz += x * front;
                        chords += front - back;
                        if (float.IsNaN(rootHint)) rootHint = (front + back) * .5f;
                        count++;
                    }
                    chord = count == 0 ? Length * .32f : Math.Max(Length * .12f, chords / count);
                    root = count == 0 ? Nose - Length * .54f : rootHint;
                    if (count < 3) return -side * .7f;
                    double slope = (count * sxz - sx * sz) / Math.Max(1e-9, count * sxx - sx * sx);
                    float angle = (float)Math.Atan(slope);
                    return Math.Abs(angle) < .2f ? -side * .45f : angle;
                }
            }

            struct PatternRandom
            {
                uint state;
                public PatternRandom(int seed) { state = unchecked((uint)seed ^ 0x9E3779B9u); if (state == 0) state = 1; }
                public float Next(float min, float max)
                {
                    state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                    return min + (max - min) * ((state >> 8) / 16777216f);
                }
            }

            readonly struct Point2
            {
                public readonly double X, Z;
                public Point2(double x, double z) { X = x; Z = z; }
            }

            sealed class CellRegion
            {
                public readonly List<Point2> Polygon;
                public readonly List<int> Points;
                public readonly float Angle;
                public readonly int Side;
                public readonly int[] Zones = new int[6];
                public int Colour;
                public bool Finished;
                public CellRegion(List<Point2> polygon, List<int> points, float angle, int side)
                { Polygon = polygon; Points = points; Angle = angle; Side = side; }
            }

            void FitDomain(float[] points, SurfaceFeatures shape, float shift, PatternRandom random)
            {
                float minX = float.MaxValue, minY = minX, minZ = minX;
                float maxX = float.MinValue, maxY = maxX, maxZ = maxX;
                var sampleIds = new List<int>(points.Length / 3);
                for (int i = 0; i + 2 < points.Length; i += 3)
                {
                    minX = Math.Min(minX, points[i]); maxX = Math.Max(maxX, points[i]);
                    minY = Math.Min(minY, points[i + 1]); maxY = Math.Max(maxY, points[i + 1]);
                    minZ = Math.Min(minZ, points[i + 2]); maxZ = Math.Max(maxZ, points[i + 2]);
                    sampleIds.Add(i);
                }
                float width = Math.Max(.08f, shape.BandWidth * size), pad = width * .22f + .12f;
                int target = (int)Clamp((float)Math.Round(16 / (size * size)), 8, 32);
                int minimum = Math.Max(3, (int)(sampleIds.Count * .015f));
                var outline = new List<Point2> { new Point2(minX-pad,minZ-pad), new Point2(maxX+pad,minZ-pad),
                    new Point2(maxX+pad,maxZ+pad), new Point2(minX-pad,maxZ+pad) };
                float left = shape.LeftAngle + random.Next(-.28f,.28f), right = shape.RightAngle + random.Next(-.28f,.28f);
                var centre = new CellRegion(outline, sampleIds, left, 0);
                var regions = new List<CellRegion> { centre };
                float divide = shape.Center + shift + random.Next(-.12f,.12f) * width;
                if (shape.Wings && TryCut(centre, points, 1, 0, divide, minimum, width, out var a, out var b))
                {
                    regions.Clear();
                    regions.Add(new CellRegion(a.Polygon,a.Points,right,1));
                    regions.Add(new CellRegion(b.Polygon,b.Points,left,-1));
                }
                var domains = regions.ToArray();
                int primaryCutsPerSide = (target - target / 3 - domains.Length) / domains.Length;
                foreach (var side in domains)
                {
                    double nx = -Math.Sin(side.Angle), nz = Math.Cos(side.Angle);
                    double low = double.PositiveInfinity, high = double.NegativeInfinity;
                    foreach (int i in side.Points)
                    {
                        double offset = nx * points[i] + nz * points[i + 2];
                        low = Math.Min(low,offset); high = Math.Max(high,offset);
                    }
                    int cuts = 0;
                    for (double offset = low + random.Next(.55f,1.05f) * width;
                        offset < high - width * .35f && cuts < primaryCutsPerSide;
                        offset += random.Next(.65f,1.35f) * width)
                    {
                        for (int j = regions.Count - 1; j >= 0 && cuts < primaryCutsPerSide; j--)
                        {
                            var cell = regions[j];
                            if (cell.Side == side.Side && TryCut(cell,points,nx,nz,offset,minimum,width,out var first,out var second))
                            {
                                regions[j] = first;
                                regions.Add(second);
                                cuts++;
                            }
                        }
                    }
                }
                while (regions.Count < target)
                {
                    int largest = -1;
                    for (int i = 0; i < regions.Count; i++)
                        if (!regions[i].Finished && regions[i].Points.Count >= minimum * 2 &&
                            (largest < 0 || regions[i].Points.Count > regions[largest].Points.Count)) largest = i;
                    if (largest < 0) break;
                    var parent = regions[largest];
                    CellRegion bestA = null, bestB = null;
                    double score = double.NegativeInfinity;
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        double angle = parent.Angle + random.Next(.61f,1.31f) * (random.Next(0,1) < .5f ? -1 : 1);
                        if (attempt == 7) angle = random.Next(-.24f,.24f);
                        double nx = -Math.Sin(angle), nz = Math.Cos(angle);
                        var offsets = new double[parent.Points.Count];
                        for (int i = 0; i < offsets.Length; i++) offsets[i] = nx*points[parent.Points[i]] + nz*points[parent.Points[i]+2];
                        Array.Sort(offsets);
                        double offset = offsets[(int)((offsets.Length-1)*random.Next(.28f,.72f))];
                        if (!TryCut(parent,points,nx,nz,offset,minimum,width,out var first,out var second)) continue;
                        double ratio = first.Points.Count / (double)parent.Points.Count;
                        double boundary = SharedEdge(first.Polygon,second.Polygon);
                        double merit = 2 * (1-Math.Abs(ratio-.4)*2) + Math.Min(2,boundary/width);
                        if (merit > score) { score = merit; bestA = first; bestB = second; }
                    }
                    if (bestA == null) parent.Finished = true;
                    else { regions[largest] = bestA; regions.Add(bestB); }
                }
                foreach (var region in regions)
                    foreach (int i in region.Points)
                    {
                        int zone = points[i] < divide ? 0 : 3;
                        zone += Math.Min(2, (int)(Clamp((points[i+2]-shape.Tail)/shape.Length,0,.999f)*3));
                        region.Zones[zone]++;
                    }
                ColourRegions(regions,sampleIds.Count,width);
                foreach (var region in regions)
                {
                    if (region.Colour == 0) continue;
                    for (int first = 1; first < region.Polygon.Count-1; first += 6)
                    {
                        int last = Math.Min(region.Polygon.Count-1,first+6);
                        var piece = new List<Point2> { region.Polygon[0] };
                        for (int i = first; i <= last; i++) piece.Add(region.Polygon[i]);
                        Export(piece, region.Colour, minY, maxY, pad);
                    }
                }
            }

            static bool TryCut(CellRegion parent,float[] points,double nx,double nz,double offset,int minimum,float width,out CellRegion a,out CellRegion b)
            {
                a = b = null;
                var positive = new List<int>(); var negative = new List<int>();
                foreach (int i in parent.Points)
                    (nx*points[i] + nz*points[i+2] >= offset ? positive : negative).Add(i);
                if (positive.Count < minimum || negative.Count < minimum) return false;
                var p = Clip(parent.Polygon,nx,nz,offset);
                var q = Clip(parent.Polygon,-nx,-nz,-offset);
                if (p.Count < 3 || q.Count < 3 || EffectiveWidth(p) < .13f*width || EffectiveWidth(q) < .13f*width ||
                    SharedEdge(p,q) < .12f*width) return false;
                a = new CellRegion(p,positive,parent.Angle,parent.Side);
                b = new CellRegion(q,negative,parent.Angle,parent.Side);
                return true;
            }

            static List<Point2> Clip(List<Point2> polygon,double nx,double nz,double offset)
            {
                var output = new List<Point2>(polygon.Count+1);
                var a = polygon[polygon.Count-1];
                double da = nx*a.X + nz*a.Z - offset;
                foreach (var b in polygon)
                {
                    double db = nx*b.X + nz*b.Z - offset;
                    if ((da < 0) != (db < 0))
                    {
                        double t = da/(da-db);
                        output.Add(new Point2(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t));
                    }
                    if (db >= 0) output.Add(b);
                    a = b; da = db;
                }
                for (int i = output.Count-1; i >= 0 && output.Count > 2; i--)
                {
                    a = output[(i+output.Count-1)%output.Count]; var b = output[i]; var c = output[(i+1)%output.Count];
                    if (Math.Abs((b.X-a.X)*(c.Z-b.Z) - (b.Z-a.Z)*(c.X-b.X)) < 1e-9) output.RemoveAt(i);
                }
                return output;
            }

            static double EffectiveWidth(List<Point2> p)
            {
                double area = 0, perimeter = 0;
                for (int i = 0; i < p.Count; i++)
                {
                    var a = p[i]; var b = p[(i+1)%p.Count];
                    area += a.X*b.Z - a.Z*b.X;
                    perimeter += Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
                }
                return Math.Abs(area)/Math.Max(1e-9,perimeter);
            }

            static double SharedEdge(List<Point2> p,List<Point2> q)
            {
                double shared = 0;
                for (int i = 0; i < p.Count; i++)
                {
                    var a = p[i]; var b = p[(i+1)%p.Count]; double x = b.X-a.X, z = b.Z-a.Z;
                    double length = Math.Sqrt(x*x+z*z);
                    if (length < 1e-8) continue;
                    x /= length; z /= length;
                    for (int j = 0; j < q.Count; j++)
                    {
                        var c = q[j]; var d = q[(j+1)%q.Count];
                        if (Math.Abs(x*(c.Z-a.Z)-z*(c.X-a.X)) > 1e-6 || Math.Abs(x*(d.Z-a.Z)-z*(d.X-a.X)) > 1e-6) continue;
                        double u = x*(c.X-a.X)+z*(c.Z-a.Z), v = x*(d.X-a.X)+z*(d.Z-a.Z);
                        shared += Math.Max(0, Math.Min(length,Math.Max(u,v))-Math.Max(0,Math.Min(u,v)));
                    }
                }
                return shared;
            }

            void ColourRegions(List<CellRegion> regions,int total,float width)
            {
                regions.Sort((a,b) => a.Points.Count != b.Points.Count ? b.Points.Count.CompareTo(a.Points.Count) : a.Points[0].CompareTo(b.Points[0]));
                int n = regions.Count;
                var shared = new double[n,n];
                for (int i = 0; i < n; i++)
                    for (int j = i+1; j < n; j++) shared[i,j] = shared[j,i] = SharedEdge(regions[i].Polygon,regions[j].Polygon);
                var assigned = new int[colours];
                foreach (var region in regions)
                {
                    int winner = 0;
                    for (int k = 1; k < colours; k++)
                        if (share[k]*total-assigned[k] > share[winner]*total-assigned[winner]) winner = k;
                    assigned[winner] += region.Points.Count;
                    region.Colour = winner;
                }
                var zones = new int[6,colours];
                var totals = new int[6];
                foreach (var region in regions)
                    for (int j = 0; j < totals.Length; j++) totals[j] += region.Zones[j];
                var seen = new bool[n];
                var queue = new int[n];
                double Cost()
                {
                    Array.Clear(assigned,0,assigned.Length); Array.Clear(zones,0,zones.Length);
                    Array.Clear(seen,0,seen.Length);
                    double cost = 0;
                    for (int i = 0; i < n; i++)
                    {
                        var r = regions[i];
                        assigned[r.Colour] += r.Points.Count;
                        for (int j = 0; j < totals.Length; j++) zones[j,r.Colour] += r.Zones[j];
                        for (int j = i+1; j < n; j++)
                            if (r.Colour == regions[j].Colour) cost += .015 * Math.Min(2,shared[i,j]/width)/n;
                        if (seen[i]) continue;
                        int tail = 1, weight = 0; queue[0] = i; seen[i] = true;
                        for (int head = 0; head < tail; head++)
                        {
                            int a = queue[head]; weight += regions[a].Points.Count;
                            for (int j = 0; j < n; j++)
                                if (!seen[j] && regions[j].Colour == r.Colour && shared[a,j] > width*.07)
                                { seen[j] = true; queue[tail++] = j; }
                        }
                        double limit = Math.Max(.30, share[r.Colour]*.78);
                        double excess = Math.Max(0,weight/(double)total-limit);
                        cost += 2*excess*excess;
                    }
                    for (int k = 0; k < colours; k++)
                    {
                        double error = assigned[k]/(double)total-share[k];
                        cost += 8*error*error;
                        for (int j = 0; j < totals.Length; j++)
                            if (totals[j] > total*.05f)
                            {
                                double zone = zones[j,k]/(double)totals[j]-share[k];
                                cost += .29 * zone*zone*totals[j]/total;
                            }
                    }
                    return cost;
                }
                double best = Cost();
                for (int pass = 0; pass < 6; pass++)
                    for (int i = 0; i < n; i++)
                    {
                        var r = regions[(i+pass*3)%n];
                        int kept = r.Colour;
                        for (int k = 0; k < colours; k++)
                        {
                            if (k == kept) continue;
                            r.Colour = k; double score = Cost();
                            if (score+1e-10 < best) { best = score; kept = k; }
                        }
                        r.Colour = kept;
                    }
            }

            void Export(List<Point2> piece,int colour,float minY,float maxY,float pad)
            {
                double cx = 0, cz = 0;
                foreach (var p in piece) { cx += p.X; cz += p.Z; }
                cx /= piece.Count; cz /= piece.Count;
                var vertices = new float[piece.Count*2];
                for (int i = 0; i < piece.Count; i++) { vertices[i*2] = (float)(piece[i].X-cx); vertices[i*2+1] = (float)(piece[i].Z-cz); }
                float depth = (maxY-minY)*.5f+pad;
                stencils.Add(new CamoShape((float)cx,(minY+maxY)*.5f,(float)cz,depth,depth,vertices) { Colour = colour });
            }

            sealed class PatchDomain : IColourField
            {
                readonly Mass[][] fields;
                readonly float[] thresholds;
                readonly float frequency;
                readonly int seed;

                readonly struct Mass
                {
                    readonly float x,y,z,ux,uz,vx,vz,vertical,strength;
                    public Mass(float x,float y,float z,float across,float along,float angle,float vertical,float strength)
                    {
                        this.x=x; this.y=y; this.z=z;
                        float cos=(float)Math.Cos(angle), sin=(float)Math.Sin(angle);
                        ux=cos/across; uz=sin/across; vx=-sin/along; vz=cos/along;
                        this.vertical=vertical; this.strength=strength;
                    }
                    public float At(float x,float y,float z)
                    {
                        float a=x-this.x, b=z-this.z, u=a*ux+b*uz, v=a*vx+b*vz, h=(y-this.y)*vertical;
                        return 1-u*u-v*v-h*h+strength;
                    }
                }

                public PatchDomain(float[] samples,SurfaceFeatures shape,float shift,float size,int seed,float[] shares)
                {
                    this.seed=seed;
                    float change=Clamp(size/1.7f,.5f,2);
                    frequency=1/Math.Max(.14f,shape.BandWidth*.48f*change);
                    fields=new Mass[shares.Length][]; thresholds=new float[shares.Length];
                    var rng=new PatternRandom(seed);
                    for (int k=1; k<shares.Length; k++)
                    {
                        var anchors=new List<Mass>();
                        bool dark=k==shares.Length-1;
                        int n=dark ? 3 : k==1 ? 5 : 4;
                        for (int i=0; i<n; i++)
                        {
                            float length=shape.Length;
                            float z=dark ? i==0 ? shape.Nose-.23f*length : i==1 ? shape.Root : shape.Nose-.83f*length
                                : shape.Nose-(.12f+.76f*i/(n-1))*length;
                            z+=rng.Next(-.043f,.043f)*length;
                            float width=dark ? i==1 ? (shape.Wings ? shape.Span*.48f : shape.Diameter*2) : shape.Diameter*rng.Next(1.0f,1.6f)
                                : Math.Max(shape.Diameter,shape.Span*rng.Next(.18f,.32f));
                            float x=shape.Center+shape.Diameter*rng.Next(-.16f,.16f);
                            if (!dark && shape.Wings) x+=shape.Span*rng.Next(.08f,.28f)*(i%2==0 ? -1 : 1);
                            float axial=length*rng.Next(.14f,.27f);
                            float spread=change*rng.Next(.8f,1.25f);
                            float angle=shape.Rocket ? 0 : rng.Next(-.3f,.3f) + (!dark && shape.Wings ? (x<shape.Center ? .27f : -.27f) : 0);
                            if (shape.Rocket) x=shape.Center;
                            float radius=Math.Max(.1f,width*spread*.5f);
                            float v=shape.Rocket ? 1/radius : 0;
                            anchors.Add(new Mass(x,shape.CenterHeight,z,radius,Math.Max(.1f,axial*spread*.5f),angle,v,rng.Next(-.1f,.1f)));
                            if (!shape.Rocket && rng.Next(0,1)<.7f)
                                anchors.Add(new Mass(x+width*rng.Next(-.26f,.26f),shape.CenterHeight,z+axial*rng.Next(-.28f,.28f),radius*.72f,
                                    Math.Max(.08f,axial*spread*.34f),-angle,0,rng.Next(-.15f,.08f)));
                        }
                        fields[k]=anchors.ToArray();
                    }
                    int sampleCount=samples.Length/3, count=Math.Min(12000,sampleCount);
                    var scores=new float[shares.Length][];
                    for (int k=1;k<shares.Length;k++) scores[k]=new float[count];
                    for (int i=0;i<count;i++)
                    {
                        int at=(int)((long)i*sampleCount/count)*3;
                        float x=samples[at]-shift,y=samples[at+1],z=samples[at+2],edge=Edge(x,y,z);
                        for (int k=1;k<shares.Length;k++) scores[k][i]=Score(k,x,y,z,edge);
                    }
                    var remaining=new bool[count];
                    var ranked=new float[count];
                    for (int k=shares.Length-1;k>0;k--)
                    {
                        int open=0;
                        for (int i=0;i<count;i++) if (!remaining[i]) ranked[open++]=scores[k][i];
                        int want=Math.Min(open,(int)Math.Round(shares[k]*count));
                        if (want==0) { thresholds[k]=float.PositiveInfinity; continue; }
                        if (want==open) thresholds[k]=float.NegativeInfinity;
                        else
                        {
                            Array.Sort(ranked,0,open);
                            float a=ranked[open-want-1],b=ranked[open-want];
                            thresholds[k]=a+(b-a)*.5f;
                        }
                        for (int i=0;i<count;i++) if (!remaining[i] && scores[k][i]>thresholds[k]) remaining[i]=true;
                    }
                }

                float Edge(float x,float y,float z)
                {
                    x*=frequency; y*=frequency; z*=frequency;
                    return .34f*(Noise(x,y,z,seed)-.5f)+.10f*(Noise(x*2.1f,y*2.1f,z*2.1f,seed+23)-.5f);
                }
                float Score(int k,float x,float y,float z,float edge)
                {
                    float max=float.NegativeInfinity;
                    foreach (var mass in fields[k]) max=Math.Max(max,mass.At(x,y,z));
                    return max+(k==fields.Length-1 ? edge : -.7f*edge);
                }
                public int At(float x,float y,float z)
                {
                    float edge=Edge(x,y,z);
                    for (int k=fields.Length-1;k>0;k--) if (Score(k,x,y,z,edge)>thresholds[k]) return k;
                    return 0;
                }
            }
        }
    }
}
