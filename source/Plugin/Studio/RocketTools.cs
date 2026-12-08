using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Fills worked out in craft space (bands, camouflage), and views of a rocket's two ends.
    public sealed partial class Paint3D
    {
        bool bandOnePart, bandFuselage = true;
        float camoScale = SplinterBaseScale, camoDensity = 1; int camoSeed = SplinterBaseSeed, camoCount = 3; bool camoUnderside = true;

        // Paints every surface between two stations along the craft: heights on a rocket, nose to tail on a plane.
        void ApplyBand(Vector3 a, Vector3 b, int partId)
        {
            bool rocket = RocketLayout; var axis = rocket ? Vector3.up : frames[0].up;
            float from = Vector3.Dot(a, axis), to = Vector3.Dot(b, axis), low = Mathf.Min(from, to), high = Mathf.Max(from, to);
            if (high - low < .05f) { low = from - size * .5f; high = from + size * .5f; }
            var wings = new Dictionary<int, bool>(); var timer = System.Diagnostics.Stopwatch.StartNew();
            byte matIndex = CurrentMaterial(); var paint = new Color32((byte)(color.r * 255 + .5f), (byte)(color.g * 255 + .5f), (byte)(color.b * 255 + .5f), 255);
            for (int v = 0; v < 4; v++)
            {
                int W = cw[v], H = ch[v]; float pixel = frames[v].width / W; bool touched = false; int minx = W, miny = H, maxx = -1, maxy = -1;
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
                {
                    int i = y * W + x, id = owner[v][i]; if (id == 0 || (partId != 0 && id != partId)) continue;
                    if (!rocket && bandFuselage && FlyingSurface(id, wings)) continue;
                    float height = Vector3.Dot(PixelWorld(v, x, y), axis), cover = Mathf.Clamp01(Mathf.Min(height - low, high - height) / pixel + .5f) * opacity; if (cover <= 0) continue;
                    if (!touched) { Snapshot(v); touched = true; }
                    Blend(ref px[v][i], paint, cover); if (cover > .35f) mi[v][i] = matIndex;
                    if (x < minx) minx = x; if (x > maxx) maxx = x; if (y < miny) miny = y; if (y > maxy) maxy = y;
                }
                if (touched) Mark(v, minx, miny, maxx, maxy);
            }
            objectStatus = "Band painted, " + (high - low).ToString("0.00") + (rocket ? " m tall." : " m long.");
            Debug.Log("[Studio] band " + timer.Elapsed.TotalMilliseconds.ToString("0") + " ms");
        }

        // Wings, tails, canards and slats.
        bool FlyingSurface(int id, Dictionary<int, bool> known)
        {
            bool flying;
            if (known.TryGetValue(id, out flying)) return flying;
            var part = partIndex[id - 1];
            flying = part.FindModuleImplementing<ModuleLiftingSurface>() != null || part.partInfo.name.StartsWith("B9.Aero.Wing");
            return known[id] = flying;
        }

        const string CamoLayer = "Camouflage";
        CamoPattern.Mix2 camoPattern; HashSet<int> camoFins; List<CamoPattern.CamoShape> camoShapes; Color32[] camoList; Vector3[][] camoSamples;
        Sheet CamoSheet() { return sheets.Find(s => s.name == CamoLayer); }

        // The pattern for the card's settings. refit places new shapes; otherwise the ones there are kept.
        void PrepareCamo(bool refit)
        {
            camoList = CamoList();
            var top = frames[0]; int downward = SurfaceFill.Pack(-top.normal);
            bool splinter = camoStyle == CamoPattern.Style.Splinter, digital = camoStyle == CamoPattern.Style.Digital;
            float metres = splinter ? camoScale : camoScale * (digital ? 1.9f : camoStyle == CamoPattern.Style.Aggressor ? .95f : 1.7f);
            bool patches = camoStyle == CamoPattern.Style.Patches;
            if (refit)
            {
                camoLegacyPatches = false;
                if (!patches || camoCount != 3) camoArctic = false;
                else if (MatchesCamoPalette(ArcticPatches)) camoArctic = true;
                if (!digital || camoCount != 4) camoWoodland = false;
                else if (MatchesCamoPalette(DigitalWoodland)) camoWoodland = true;
            }
            CamoPattern.Mix2.UseFlow = patches && camoFlow;
            camoPattern = new CamoPattern.Mix2(camoStyle, camoList.Length, metres, camoSeed, camoDensity, camoArctic, camoWoodland);
            camoFins = new HashSet<int>();
            if (splinter || (patches && !camoLegacyPatches))
            {
                float[] surface = CamoSurface(top, downward, splinter, camoFins, out float[] underSurface, out float[] physicalTop);
                camoPattern.MeasureSurface(physicalTop, RocketLayout);
                if (!splinter || refit || camoShapes == null) camoPattern.Fit(surface, camoUnderside ? underSurface : null, camoAggressorBaseline, camoDensity);
                else camoPattern.Use(camoShapes);
                if (splinter) camoShapes = new List<CamoPattern.CamoShape>(camoPattern.Shapes);
            }
            if (!splinter) camoShapes = null;
            // Digital squares keep hard edges: one sample, no in-between colours to store.
            camoSamples = new Vector3[4][];
            for (int v = 0; v < 4; v++)
            {
                float quarter = frames[v].width / cw[v] * .25f; var right = frames[v].right * quarter; var up = frames[v].up * quarter;
                camoSamples[v] = digital ? new[] { Vector3.zero } : new[] { -right - up, right + up, right - up, up - right };
            }
        }

        // The pattern's colour at one pixel of a view.
        // The underside reads the same pattern from a far-off place, so it matches in style but not in shape.
        Vector3 UndersideShift(LiveryFrame top) { return top.right * CamoPattern.Mix2.UnderShift; }

        Color32 CamoPixel(int view, int x, int y, bool under = false)
        {
            var top = frames[0]; var centre = PixelWorld(view, x, y) - top.centre + (under ? UndersideShift(top) : Vector3.zero); var offsets = camoSamples[view];
            bool fin = camoFins.Contains(owner[view][y * cw[view] + x]); int r = 0, g = 0, b = 0, n = offsets.Length;
            foreach (var offset in offsets)
            {
                var p = centre + offset; float across = Vector3.Dot(p, top.right), height = Vector3.Dot(p, top.normal);
                if (fin) CamoPattern.Mix2.Unfold(ref across, ref height);
                var c = camoList[camoPattern.At(across, height, Vector3.Dot(p, top.up), under)];
                r += c.r; g += c.g; b += c.b;
            }
            return new Color32((byte)((r + n / 2) / n), (byte)((g + n / 2) / n), (byte)((b + n / 2) / n), 255);
        }

        // Paints the camouflage layer afresh, as one undo step. It goes under the other paint; the underside is left alone on a plane unless Underside is on.
        void RebuildCamo(bool refit)
        {
            FinishDrag(); EndSheetTransform(true);
            var sheet = CamoSheet(); var painter = LiveryPainter.Instance;
            if (sheet == null && sheets.Count >= MaxSheets) { status = "Camouflage needs a free paint layer. Merge or delete one first."; return; }
            var timer = System.Diagnostics.Stopwatch.StartNew(); PrepareCamo(refit);
            byte matIndex = CurrentMaterial(); bool rocket = RocketLayout; int downward = SurfaceFill.Pack(-frames[0].normal);
            BeginStroke(); stroke.hasCamo = true; stroke.camo = painter.CamoSettings;
            if (sheet == null) { stroke.sheetList = ListNow(); sheet = NewSheet(CamoLayer); sheets.Insert(0, sheet); }
            for (int v = 0; v < 4; v++)
            {
                if (!rocket && v == 1 && !camoUnderside) continue;
                int view = v, W = cw[v], H = ch[v], key = sheet.id * 4 + v;
                var into = new Color32[W * H]; var intoMaterial = new byte[W * H]; var map = owner[v]; var facing = facet[v]; float strength = opacity;
                stroke.px[key] = PixelsOf(sheet, v) ?? new Color32[W * H]; stroke.mi[key] = MaterialsOf(sheet, v) ?? new byte[W * H];
                System.Threading.Tasks.Parallel.For(0, H, y =>
                {
                    for (int x = 0; x < W; x++)
                    {
                        int i = y * W + x; if (map[i] == 0) continue;
                        bool under = !rocket && SurfaceFill.Cosine(facing[i], downward) > .35f; if (under && !camoUnderside) continue;
                        var c = CamoPixel(view, x, y, under); c.a = (byte)(strength * 255 + .5f); into[i] = c; intoMaterial[i] = matIndex;
                    }
                });
                SetPixels(sheet, v, into, intoMaterial); MarkAll(v);
            }
            RememberCamo(true); EndStroke();
            objectStatus = camoStyle + " camouflage painted."; status = "Camouflage is on its own layer, under your other paint.";
            Debug.Log("[Studio] camo " + camoStyle + " " + timer.Elapsed.TotalMilliseconds.ToString("0") + " ms");
        }

        // One point per 15 cm of painted surface, and the flying surfaces that stand upright.
        float[] CamoSurface(LiveryFrame top, int downward, bool unfoldFins, HashSet<int> fins, out float[] underFlat, out float[] physicalTop)
        {
            var points = new List<Vector3>(); var ids = new List<int>(); var below = new List<bool>(); var seen = new HashSet<Vector3Int>(); var wings = new Dictionary<int, bool>();
            var lean = new Dictionary<int, Vector2>(); int sideways = SurfaceFill.Pack(top.right);
            for (int v = 0; v < 4; v++)
            {
                if (!RocketLayout && v == 1 && !camoUnderside) continue;
                for (int y = 1; y < ch[v]; y += 3) for (int x = 1; x < cw[v]; x += 3)
                {
                    int i = y * cw[v] + x, id = owner[v][i]; if (id == 0 || (keepOff[v] != null && keepOff[v][i])) continue;
                    bool under = !RocketLayout && SurfaceFill.Cosine(facet[v][i], downward) > .35f; if (under && !camoUnderside) continue;
                    var p = PixelWorld(v, x, y) - top.centre + (under ? UndersideShift(top) : Vector3.zero); if (!seen.Add(Vector3Int.RoundToInt(p / .15f))) continue;
                    points.Add(new Vector3(Vector3.Dot(p, top.right), Vector3.Dot(p, top.normal), Vector3.Dot(p, top.up))); ids.Add(id); below.Add(under);
                    if (unfoldFins && !under)
                    {
                        Vector2 sum; lean.TryGetValue(id, out sum); lean[id] = sum + new Vector2(Mathf.Abs(SurfaceFill.Cosine(facet[v][i], sideways)), 1);
                    }
                }
            }
            if (unfoldFins && !RocketLayout) foreach (var part in lean) if (part.Value.x / part.Value.y > .6f && FlyingSurface(part.Key, wings)) fins.Add(part.Key);
            int upper = 0; foreach (bool b in below) if (!b) upper++;
            var flat = new float[upper * 3]; physicalTop = new float[flat.Length]; underFlat = new float[(points.Count - upper) * 3]; int a = 0, u = 0;
            for (int i = 0; i < points.Count; i++)
            {
                float across = points[i].x, height = points[i].y;
                if (fins.Contains(ids[i])) CamoPattern.Mix2.Unfold(ref across, ref height);
                var into = below[i] ? underFlat : flat; int at = below[i] ? u++ : a++;
                if (!below[i])
                {
                    physicalTop[at * 3] = points[i].x; physicalTop[at * 3 + 1] = points[i].y; physicalTop[at * 3 + 2] = points[i].z;
                }
                into[at * 3] = across; into[at * 3 + 1] = height; into[at * 3 + 2] = points[i].z;
            }
            return flat;
        }

        void ShowEnd(bool nose) { Face(nose ? Vector3.up : Vector3.down); FrameCraft(); }
    }
}
