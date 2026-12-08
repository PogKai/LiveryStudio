using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    public sealed class PaintFinding
    {
        public int View, OtherView = -1;
        public LossReason Reason;
        public string Part = "";
        public bool Equipment; // weapons, gear and the like, which Apply never paints
        public float Area;
        public Vector3 Centre, Normal;
        public readonly List<Vector3> Points = new List<Vector3>(), Normals = new List<Vector3>();
    }

    // Works out, without applying, where the livery's paint would not reach the craft.
    public partial class LiveryPainter
    {
        sealed class CheckLayer { public LiveryPaintLayer Layer; public Color32[] Pixels; public int W, H; public HashSet<Part> Allowed; public float Cos, Sin; }

        static bool HasArt(CheckLayer c, float u, float v)
        {
            var layer = c.Layer; float x = u - .5f - layer.offset.x, y = v - .5f - layer.offset.y;
            float a = (x * c.Cos + y * c.Sin) / layer.scale + .5f, b = (-x * c.Sin + y * c.Cos) / layer.scale + .5f;
            if (layer.mirror) a = Mathf.Abs(a - .5f) + .5f;
            if (a < 0 || a >= 1 || b < 0 || b >= 1) return false;
            return c.Pixels[Mathf.Min(c.H - 1, (int)(b * c.H)) * c.W + Mathf.Min(c.W - 1, (int)(a * c.W))].a >= 127;
        }

        List<CheckLayer> CheckLayers(int view, IList<Part> parts)
        {
            var result = new List<CheckLayer>();
            foreach (var stored in stacks[view])
            {
                var layer = Effective(stored, view); if (!layer.visible || layer.opacity <= 0 || layer.canvas == null) continue;
                var may = AllowedParts(layer, parts); var set = new HashSet<Part>();
                for (int i = 0; i < parts.Count; i++) if (may[i] && TakesPaint(parts[i])) set.Add(parts[i]);
                float angle = layer.rotation * Mathf.Deg2Rad;
                result.Add(new CheckLayer { Layer = layer, Pixels = layer.canvas.GetPixels32(), W = layer.canvas.width, H = layer.canvas.height, Allowed = set, Cos = Mathf.Cos(angle), Sin = Mathf.Sin(angle) });
            }
            return result;
        }

        // Parts Apply never paints: wheels and launch clamps, plus gear, rails, BDArmory weapons and flight computers by name.
        public static bool NeverPainted(Part part)
        {
            // not every landing gear says so in its name; the wheel module does (stock and KSPWheel)
            if (part.Modules.Contains("ModuleWheelBase") || part.Modules.Contains("KSPWheelBase") || part.Modules.Contains("LaunchClamp")) return true;
            string name = part.partInfo.name.ToLowerInvariant();
            return name.Contains("gear") || name.Contains("rail") || name.Contains("baha") || name.Contains("controller") || name.Contains("pilotai");
        }
        static bool TakesPaint(Part part) { return !NeverPainted(part) && !LiveryMerge.IsLiveryPart(part); }
        // In a livery with its own part list, procedural wings get a decal on every face, seen or not.
        public bool PaintsWholeSide(Part part) { return targetParts.Count > 0 && IsWing(part); }
        internal static bool SharesOccludedFinPaint(Part part, int view)
        {
            // Any wing or fin, so covered twin fins of every kind (stock, modded, B9 procedural) take side paint.
            return view >= 2 && (part.FindModuleImplementing<ModuleLiftingSurface>() != null || part.partInfo.name.StartsWith("B9.Aero.Wing"));
        }
        // Whether Apply will paint this part with the livery as it stands.
        public bool PaintsPart(Part part, IList<Part> parts)
        {
            return TakesPaint(part) && (targetParts.Count == 0 || targetParts.Contains(part.partInfo.name)) && !PaintExcluded(part, parts);
        }

        public IEnumerable<WorkStep> CheckPaintSteps(List<PaintFinding> findings)
        {
            var parts = Parts; var open = new HashSet<Part>(); // parts that take paint from this livery at all
            foreach (var part in parts) if (PaintsPart(part, parts)) open.Add(part);
            var frames = new LiveryFrame[4]; var views = new List<CheckLayer>[4];
            for (int v = 0; v < 4; v++) { frames[v] = LiveryFrame.Make(v, parts); views[v] = CheckLayers(v, parts); }
            const int size = SurfaceCache.Scan;
            using (var cache = new SurfaceCache(parts))
            for (int v = 0; v < 4; v++)
            {
                if (views[v].Count == 0) continue;
                var frame = frames[v]; string label = "Checking the " + ViewNames[v].ToLowerInvariant() + " paint";
                foreach (var scanned in cache.ScanView(frame)) yield return new WorkStep((v + .6f * scanned) / 4, label, true);
                var art = new bool[size * size]; var lands = new bool[size * size]; var lost = new byte[size * size];
                var point = new Vector3[size * size]; var normal = new Vector3[size * size]; var blocker = new Part[size * size]; var other = new int[size * size];
                for (int y = 0; y < size; y++)
                {
                    if (y % 32 == 0) { yield return new WorkStep((v + .6f + .4f * y / size) / 4, label, true); Physics.SyncTransforms(); }
                    for (int x = 0; x < size; x++)
                    {
                        float u = (x + .5f) / size, w = (y + .5f) / size; int cell = y * size + x;
                        foreach (var layer in views[v])
                        {
                            if (lands[cell]) break;
                            if (!HasArt(layer, u, w)) continue;
                            art[cell] = true;
                            SurfaceCache.Candidate[] under; int at;
                            LossReason reason = LossReason.None; Vector3 where = frame.Point(u, w), facing = frame.normal; Part by = null; int to = -1;
                            if (cache.Nearest(v, cell, layer.Allowed, out under, out at))
                            {
                                where = under[at].Hit.point; facing = under[at].Hit.normal;
                                lands[cell] = true;
                            }
                            else if (under != null)
                            {
                                // a layer's own part limits are on purpose; a part closed to the whole livery is worth reporting
                                if (!open.Contains(under[0].Owner)) { reason = LossReason.Blocked; by = under[0].Owner; where = under[0].Hit.point; facing = under[0].Hit.normal; }
                                else lands[cell] = true;
                            }
                            else
                            {
                                RaycastHit hit;
                                if (!frame.AnyHit(u, w, cache.Proxies, out hit)) reason = LossReason.OffCraft;
                                else
                                {
                                    int side = frame.ViewOf(hit.normal);
                                    if (side != v && !PaintedAt(views[side], frames[side], hit.point)) { reason = LossReason.OtherSide; to = side; where = hit.point; facing = hit.normal; }
                                    else lands[cell] = true;
                                }
                            }
                            if ((byte)reason > lost[cell]) { lost[cell] = (byte)reason; point[cell] = where; normal[cell] = facing; blocker[cell] = by; other[cell] = to; }
                        }
                        if (lands[cell]) lost[cell] = 0;
                    }
                }
                float cellArea = frame.width / size * (frame.height / size);
                foreach (var region in PaintLoss.Regions(size, art, lost))
                {
                    var finding = new PaintFinding { View = v, Reason = region.Reason, Area = region.Cells.Count * cellArea };
                    Vector3 sum = Vector3.zero, facing = Vector3.zero; foreach (var c in region.Cells) { sum += point[c]; facing += normal[c]; }
                    Vector3 middle = sum / region.Cells.Count; float best = float.MaxValue; int mid = region.Cells[0];
                    foreach (var c in region.Cells) { float d = (point[c] - middle).sqrMagnitude; if (d < best) { best = d; mid = c; } }
                    finding.Centre = point[mid]; finding.Normal = facing.normalized; finding.OtherView = other[mid];
                    if (blocker[mid] != null) { finding.Equipment = !TakesPaint(blocker[mid]); if (!finding.Equipment) finding.Part = blocker[mid].partInfo.title; }
                    int skip = Mathf.Max(1, region.Cells.Count / 250); for (int i = 0; i < region.Cells.Count; i += skip) { finding.Points.Add(point[region.Cells[i]]); finding.Normals.Add(normal[region.Cells[i]]); }
                    findings.Add(finding);
                }
            }
            GroupBlocked(findings);
            foreach (var f in findings) Debug.Log("[PaintCheck] " + ViewNames[f.View] + " " + PaintLoss.Short(f.Reason) + (f.Equipment ? " (equipment)" : "") + " " + f.Area.ToString("0.00") + " m2 at " + f.Centre.ToString("F2") + (f.Part.Length > 0 ? " " + f.Part : "") + (f.OtherView >= 0 ? " -> " + ViewNames[f.OtherView] : ""));
            Debug.Log("[PaintCheck] " + findings.Count + " areas");
        }

        // One row for all equipment and one per part left out of the livery; unexpected losses come first.
        static void GroupBlocked(List<PaintFinding> findings)
        {
            findings.Sort((a, b) => b.Area.CompareTo(a.Area));
            var groups = new Dictionary<string, PaintFinding>(); var result = new List<PaintFinding>(); var blocked = new List<PaintFinding>();
            foreach (var f in findings)
            {
                if (f.Reason != LossReason.Blocked) { result.Add(f); continue; }
                string key = f.Equipment ? "" : f.Part; PaintFinding group;
                if (!groups.TryGetValue(key, out group)) { groups[key] = f; blocked.Add(f); continue; }
                group.Area += f.Area; group.Points.AddRange(f.Points); group.Normals.AddRange(f.Normals);
                if (group.View != f.View) group.OtherView = -2; // spans several views
            }
            blocked.Sort((a, b) => a.Equipment != b.Equipment ? (a.Equipment ? 1 : -1) : b.Area.CompareTo(a.Area));
            findings.Clear(); findings.AddRange(result); findings.AddRange(blocked);
        }

        static bool PaintedAt(List<CheckLayer> layers, LiveryFrame frame, Vector3 world)
        {
            Vector3 from = world - frame.centre; float u = Vector3.Dot(from, frame.right) / frame.width + .5f, v = Vector3.Dot(from, frame.up) / frame.height + .5f;
            foreach (var layer in layers) if (HasArt(layer, u, v)) return true;
            return false;
        }
    }
}
