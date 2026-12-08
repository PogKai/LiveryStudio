using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Area fill that follows the lines on the parts, with a preview of the section under the pointer.
    public sealed partial class Paint3D
    {
        bool fillLines = true; float fillDetail = .45f;
        readonly int[][] facet = new int[4][];
        SurfaceFill.View[] fillViews;
        Step lastAreaFill;
        bool fillAuto = true;
        bool fillShading; // sections follow gradients instead of matching the clicked colour
        int sectionStep; // steps from the automatic choice, for the spot being previewed
        int sectionShown, sectionChoices;
        bool Sectioning { get { return tool == Tool.Fill && fillLines || WandActive; } }

        // ---------- what the bare parts look like ----------
        void EnsureFillViews()
        {
            if (fillViews != null) return;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var made = new SurfaceFill.View[4];
            for (int v = 0; v < 4; v++)
                made[v] = new SurfaceFill.View { Width = cw[v], Height = ch[v], Owner = owner[v], Facing = facet[v], Depth = depth[v], Look = PictureParts(v) };
            var found = "";
            foreach (var view in made)
            {
                view.Edges = SurfaceFill.FindEdges(view);
                int surface = 0, lines = 0, limit = SurfaceFill.EdgeLimit(fillDetail);
                for (int i = 0; i < view.Owner.Length; i++) if (view.Owner[i] != 0) { surface++; if (view.Edges[i] > limit) lines++; }
                found += " " + (surface == 0 ? 0 : 100f * lines / surface).ToString("F1") + "%";
            }
            fillViews = made;
            Debug.Log("[Studio] fill: pictured the bare parts in " + timer.ElapsedMilliseconds + " ms; line pixels per view" + found);
        }

        // The unpainted craft as one view sees it, pixel for pixel with that view's canvas. Only the triangles that
        // belong to the view are drawn, so each pixel shows the same surface the canvas paints.
        Color32[] PictureParts(int v)
        {
            var swapped = new List<KeyValuePair<MeshFilter, Mesh>>();
            var states = new List<KeyValuePair<Renderer, bool>>();
            var temporary = new List<Mesh>();
            RenderTexture target = null; Texture2D read = null;
            bool wasOrtho = cam.orthographic, wasSoft = softLight;
            float wasSize = cam.orthographicSize, wasNear = cam.nearClipPlane, wasFar = cam.farClipPlane;
            var wasTarget = cam.targetTexture; var wasActive = RenderTexture.active;
            Vector3 wasPosition = cam.transform.position; var wasRotation = cam.transform.rotation;
            try
            {
                foreach (var clone in byCollider.Values)
                {
                    var renderer = clone.tf.GetComponent<MeshRenderer>();
                    states.Add(new KeyValuePair<Renderer, bool>(renderer, renderer.enabled));
                    // the preview, crisp markings and mask highlight all hang under the mesh
                    foreach (var child in clone.tf.GetComponentsInChildren<MeshRenderer>())
                        if (child != renderer && child.enabled) { states.Add(new KeyValuePair<Renderer, bool>(child, true)); child.enabled = false; }
                    renderer.enabled = false;
                    if (!clone.paintable) continue;
                    var part = Instantiate(clone.mesh); temporary.Add(part);
                    int triangle = 0; bool any = false;
                    for (int sub = 0; sub < clone.mesh.subMeshCount; sub++)
                    {
                        var all = clone.mesh.GetTriangles(sub); var kept = new List<int>();
                        for (int t = 0; t + 2 < all.Length; t += 3, triangle++)
                            if (triangle < clone.triView.Length && clone.triView[triangle] == v) { kept.Add(all[t]); kept.Add(all[t + 1]); kept.Add(all[t + 2]); any = true; }
                        part.SetTriangles(kept, sub);
                    }
                    if (!any) continue;
                    var filter = clone.tf.GetComponent<MeshFilter>();
                    swapped.Add(new KeyValuePair<MeshFilter, Mesh>(filter, filter.sharedMesh));
                    filter.sharedMesh = part; renderer.enabled = true;
                }
                var frame = frames[v];
                target = new RenderTexture(cw[v], ch[v], 24);
                softLight = false;
                cam.targetTexture = target; cam.orthographic = true; cam.orthographicSize = frame.height * .5f; cam.aspect = frame.width / frame.height;
                cam.nearClipPlane = .1f; cam.farClipPlane = 200;
                cam.transform.position = frame.centre + Shift + frame.normal * 80;
                cam.transform.rotation = Quaternion.LookRotation(-frame.normal, frame.up);
                bool mirrored = Vector3.Dot(cam.transform.right, frame.right) < 0;
                cam.Render();
                RenderTexture.active = target;
                read = new Texture2D(cw[v], ch[v], TextureFormat.RGBA32, false);
                read.ReadPixels(new Rect(0, 0, cw[v], ch[v]), 0, 0); read.Apply(false);
                var pixels = read.GetPixels32();
                if (mirrored)
                    for (int y = 0; y < ch[v]; y++) Array.Reverse(pixels, y * cw[v], cw[v]);
                return pixels;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Studio] fill: couldn't picture view " + v + ", so fill follows paint and shape only: " + e.Message);
                return null;
            }
            finally
            {
                foreach (var pair in swapped) pair.Key.sharedMesh = pair.Value;
                foreach (var pair in states) pair.Key.enabled = pair.Value;
                foreach (var mesh in temporary) Destroy(mesh);
                softLight = wasSoft;
                cam.targetTexture = wasTarget; cam.orthographic = wasOrtho; cam.orthographicSize = wasSize;
                cam.nearClipPlane = wasNear; cam.farClipPlane = wasFar;
                if (wasTarget != null) cam.aspect = wasTarget.width / (float)wasTarget.height;
                cam.transform.position = wasPosition; cam.transform.rotation = wasRotation;
                RenderTexture.active = wasActive;
                if (target != null) { target.Release(); Destroy(target); }
                if (read != null) Destroy(read);
            }
        }

        // ---------- sections ----------
        Color32[][] bare;
        SurfaceFill.Region SectionAt(Pick p, bool forMask = false)
        {
            var spot = ExploreAt(p, forMask);
            return spot == null ? null : spot.levels.SectionFor(fillViews, ChooseLevel(spot.levels));
        }

        bool PrepareSection(Pick p, bool forMask, out int view, out int at, out SurfaceFill.Rules rules)
        {
            view = p.view; at = 0; rules = default(SurfaceFill.Rules);
            if (Buried(p)) return false;
            EnsureFillViews();
            if (forMask && bare == null) { bare = new Color32[4][]; for (int v = 0; v < 4; v++) bare[v] = new Color32[cw[v] * ch[v]]; }
            // A fill stops at paint and at the mask. The wand looks only at the parts themselves.
            for (int v = 0; v < 4; v++) { Flush(v); fillViews[v].Paint = forMask ? bare[v] : ShownOn(p.clone, v); fillViews[v].Blocked = forMask ? null : keepOff[v]; }
            at = PixelAt(p, cw[view], ch[view]);
            if (owner[view][at] != p.clone.partId) return false;
            rules = new SurfaceFill.Rules { PaintTolerance = Mathf.RoundToInt(tolerance * 255 * 4), CreaseCosine = .64f, DepthStep = .06f, FollowShading = fillShading };
            return true;
        }

        Explored ExploreAt(Pick p, bool forMask)
        {
            SurfaceFill.Levels found = null;
            return PrepareSection(p, forMask, out int view, out int at, out SurfaceFill.Rules rules) &&
                (found = SurfaceFill.Explore(fillViews, view, at, rules, (v, i, offer) => OtherViews(p.clone.partId, v, i, offer))) != null
                ? new Explored { levels = found, part = p.clone.partId } : null;
        }

        // Automatic: the clearest outline found round this spot, or a step up or down from it. Otherwise the slider.
        int ChooseLevel(SurfaceFill.Levels levels)
        {
            var stops = levels.Stops(out int best);
            sectionChoices = stops.Count;
            if (!fillAuto)
            {
                int wanted = SurfaceFill.CoarsenessOf(fillDetail);
                sectionShown = 0; for (int i = 0; i < stops.Count; i++) if (Mathf.Abs(stops[i] - wanted) < Mathf.Abs(stops[sectionShown] - wanted)) sectionShown = i;
                return wanted;
            }
            sectionShown = Mathf.Clamp(best + sectionStep, 0, stops.Count - 1);
            sectionStep = sectionShown - best;
            fillDetail = SurfaceFill.DetailOf(stops[sectionShown]); // the slider shows what was chosen
            return stops[sectionShown];
        }

        // Where the surface leaves one view's coverage it carries on in another: find the same spot there.
        void OtherViews(int id, int view, int index, Action<int, int> offer)
        {
            Vector3 spot = PixelWorld(view, index % cw[view], index / cw[view]);
            for (int other = 0; other < 4; other++)
            {
                if (other == view) continue;
                var uv = UV(frames[other], spot);
                int cx0 = (int)(uv.x * cw[other]), cy0 = (int)(uv.y * ch[other]), best = -1;
                float near = .02f * .02f;
                for (int y = Mathf.Max(0, cy0 - 3); y <= Mathf.Min(ch[other] - 1, cy0 + 3); y++)
                    for (int x = Mathf.Max(0, cx0 - 3); x <= Mathf.Min(cw[other] - 1, cx0 + 3); x++)
                    {
                        int i = y * cw[other] + x;
                        if (owner[other][i] != id) continue;
                        float distance = (PixelWorld(other, x, y) - spot).sqrMagnitude;
                        if (distance < near) { near = distance; best = i; }
                    }
                if (best >= 0) offer(other, best);
            }
        }

        void FillSection(Pick p)
        {
            var section = SectionAt(p);
            if (section != null) PaintSection(section);
        }

        void PaintSection(SurfaceFill.Region section)
        {
            if (section.Count == 0) return;
            Color32 fill = new Color32((byte)(color.r * 255), (byte)(color.g * 255), (byte)(color.b * 255), (byte)(255 * opacity)); byte material = CurrentMaterial();
            for (int v = 0; v < 4; v++)
            {
                var mask = section.Mask[v]; if (mask == null) continue;
                Snapshot(v);
                var box = section.Box[v];
                for (int y = box[1]; y <= box[3]; y++) for (int x = box[0]; x <= box[2]; x++)
                {
                    int i = y * cw[v] + x;
                    if (mask[i]) { px[v][i] = fill; mi[v][i] = material; }
                }
                Mark(v, box[0], box[1], box[2], box[3]);
            }
            Debug.Log("[Studio] fill: " + section.Count + " px, detail " + fillDetail.ToString("F2") + (fillAuto ? " (auto)" : ""));
        }

        // Shift adds this click to the area fill just made, so one undo takes both back.
        void AreaFill(Pick p, List<Pick> copies)
        {
            bool join = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && lastAreaFill != null && undo.Count > 0 && undo[undo.Count - 1] == lastAreaFill;
            if (join) { undo.RemoveAt(undo.Count - 1); stroke = lastAreaFill; }
            var targets = new List<Pick>(copies); targets.Insert(0, p);
            var previewed = fillLines ? PreviewedSections(p) : null;
            ClearFillPreview();
            if (previewed != null) foreach (var section in previewed) PaintSection(section);
            else foreach (var target in targets) if (fillLines) FillSection(target); else FloodFill(target);
            lastAreaFill = stroke;
        }

        // ---------- preview ----------
        readonly bool[][] fillShown = new bool[4][];
        readonly int[][] fillShownBox = new int[4][];
        Vector2? fillPointer;
        long fillResting = -1; float fillRestingSince;
        struct FillState
        {
            public Tool tool; public MaskMode mask; public float detail, tolerance; public bool auto, lines, shading; public int symmetry, undo, redo;
            public bool Same(FillState o) { return tool == o.tool && mask == o.mask && detail.Equals(o.detail) && tolerance.Equals(o.tolerance) && auto == o.auto && lines == o.lines && shading == o.shading && symmetry == o.symmetry && undo == o.undo && redo == o.redo; }
        }
        // What the fill preview depends on. undo = -1 matches nothing, so the first frame clears the preview.
        FillState fillSettings = new FillState { undo = -1 };
        FillState FillSettings(float detail)
        {
            return new FillState { tool = tool, mask = maskMode, detail = detail, tolerance = tolerance, auto = fillAuto, lines = fillLines, shading = fillShading, symmetry = !mirror ? 0 : RadialOn ? 1 + radialCount : 1, undo = undo.Count, redo = redo.Count };
        }
        const float FillRest = .15f;
        static readonly Color32 FillTint = new Color32(60, 220, 255, 255);

        bool FillPreviewShown { get { return fillShown[0] != null || fillShown[1] != null || fillShown[2] != null || fillShown[3] != null; } }

        void ForgetPreview()
        {
            ClearHighlight();
            exploredSpots.Clear(); previewSections = null; previewSpot = -1; previewPointer = null; fillResting = -1;
        }

        void ClearFillPreview() { ForgetPreview(); }

        void ClearHighlight()
        {
            for (int v = 0; v < 4; v++)
            {
                if (fillShown[v] == null) continue;
                var box = fillShownBox[v];
                fillShown[v] = null; fillShownBox[v] = null;
                Mark(v, box[0], box[1], box[2], box[3]);
            }
        }

        sealed class Explored { public SurfaceFill.Levels levels; public int part; }
        readonly List<Explored> exploredSpots = new List<Explored>();
        List<SurfaceFill.Region> previewSections;
        long previewSpot = -1;
        Vector2? previewPointer;

        // The highlight is added only to what is uploaded for display, never to the paint.
        void UpdateFillPreview()
        {
            var settings = FillSettings(fillAuto ? -1 : fillDetail);
            if (!settings.Same(fillSettings)) { fillSettings = settings; ForgetPreview(); polyShownKey = ""; }
            if (PolygonActive) { PolyRefresh(); return; }
            // While a click is being made the preview stays, so the click takes exactly what is shown.
            if (Sectioning && MouseHeld && !orbiting && !panning) return;
            if (!Sectioning || fillPointer == null || orbiting || panning || !Raycast(ViewRay(fillPointer.Value), out Pick p))
            {
                if (FillPreviewShown || previewSpot >= 0) ForgetPreview();
                fillResting = -1;
                return;
            }
            int view = p.view, index = PixelAt(p, cw[view], ch[view]);
            // A shrunken section may no longer reach the pointer, so a still pointer keeps its preview too.
            if (previewSpot >= 0 && previewPointer != null && (fillPointer.Value - previewPointer.Value).sqrMagnitude < .000004f) return;
            if (fillShown[view] != null && fillShown[view][index]) return;
            long key = (long)view << 32 | (uint)index;
            if (key != fillResting)
            {
                if (FillPreviewShown) ForgetPreview();
                fillResting = key; fillRestingSince = Time.realtimeSinceStartup;
                return;
            }
            if (fillRestingSince < 0 || Time.realtimeSinceStartup - fillRestingSince < FillRest) return;
            fillRestingSince = -1; // once for this spot
            previewSpot = key; previewPointer = fillPointer; sectionStep = 0;
            exploredSpots.Clear();
            if (WandActive && Masked(p)) { ShowSections(PatchesAt(p)); previewSections = null; return; }
            var targets = new List<Pick>(SymmetryCopies(p)); targets.Insert(0, p);
            foreach (var target in targets)
            {
                var spot = ExploreAt(target, WandActive);
                if (spot != null) exploredSpots.Add(spot);
            }
            ShowExplored();
        }

        List<SurfaceFill.Region> PatchesAt(Pick p)
        {
            var targets = new List<Pick>(SymmetryCopies(p)); targets.Insert(0, p);
            var found = new List<SurfaceFill.Region>();
            foreach (var target in targets) { var patch = MaskedPatch(target); if (patch != null) found.Add(patch); }
            return found;
        }

        // The first spot decides the setting; mirrored and radial copies use the same one so they match.
        void ShowExplored()
        {
            ClearHighlight();
            var sections = new List<SurfaceFill.Region>();
            int level = -1;
            foreach (var spot in exploredSpots)
            {
                if (level < 0) level = ChooseLevel(spot.levels);
                sections.Add(spot.levels.SectionFor(fillViews, level));
            }
            previewSections = sections;
            ShowSections(sections);
            if (sections.Count > 0)
                status = (fillAuto ? "Section " + (sectionShown + 1) + " of " + sectionChoices : "Detail " + Mathf.RoundToInt(fillDetail * 100) + " %") +
                    ".  [ smaller, ] larger (or Shift+wheel).  Click to " + (WandActive ? "mask" : "fill") + " it.";
        }

        void ShowSections(List<SurfaceFill.Region> sections)
        {
            foreach (var section in sections)
                for (int v = 0; v < 4; v++)
                {
                    if (section.Mask[v] == null) continue;
                    var box = section.Box[v];
                    if (fillShown[v] == null) { fillShown[v] = (bool[])section.Mask[v].Clone(); fillShownBox[v] = (int[])box.Clone(); }
                    else
                    {
                        var have = fillShownBox[v];
                        for (int i = 0; i < fillShown[v].Length; i++) fillShown[v][i] |= section.Mask[v][i];
                        have[0] = Mathf.Min(have[0], box[0]); have[1] = Mathf.Min(have[1], box[1]); have[2] = Mathf.Max(have[2], box[2]); have[3] = Mathf.Max(have[3], box[3]);
                    }
                    Mark(v, box[0], box[1], box[2], box[3]);
                }
        }

        // What a click here would take, when it is the spot on show: the click does exactly what the preview showed.
        List<SurfaceFill.Region> PreviewedSections(Pick p)
        {
            if (previewSections == null || previewSections.Count == 0 || previewSpot < 0) return null;
            int index = PixelAt(p, cw[p.view], ch[p.view]);
            return (int)(previewSpot >> 32) == p.view && (int)(uint)previewSpot == index || previewSections[0].Has(p.view, index) ? previewSections : null;
        }

        // Smaller or larger: to the next clearly different section.
        void StepSection(int way)
        {
            if (exploredSpots.Count == 0) { status = "Rest the pointer on the craft first, then step the section."; return; }
            if (fillAuto) sectionStep += way;
            else
            {
                var stops = exploredSpots[0].levels.Stops(out int best);
                int now = SurfaceFill.CoarsenessOf(fillDetail), next = -1;
                // larger sections are coarser settings
                if (way > 0) { foreach (int k in stops) if (k > now) { next = k; break; } }
                else for (int i = stops.Count - 1; i >= 0; i--) if (stops[i] < now) { next = stops[i]; break; }
                if (next < 0) return;
                fillDetail = SurfaceFill.DetailOf(next);
                fillSettings = FillSettings(fillDetail);
            }
            ShowExplored();
        }

        static Color32 Highlight(Color32 c)
        {
            return new Color32((byte)((c.r * c.a / 255 + FillTint.r) / 2), (byte)((c.g * c.a / 255 + FillTint.g) / 2), (byte)((c.b * c.a / 255 + FillTint.b) / 2), (byte)Mathf.Max(150, c.a));
        }
    }
}
