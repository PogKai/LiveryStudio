using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace LiveryStudio
{
    // Studio lifetime: opening, saving, applying and discarding, the imported-livery underlay and the view lighting.
    public sealed partial class Paint3D
    {
        // What survives the studio rebuilding its scene (mask changes, loading another livery).
        sealed class Carry { public bool Mirror = true, Radial; public int Count = 4; public LiveryPainter.State Baseline; public bool Dirty, BaselineDirty, AdjustImported, CamoOnly; public Tool Tool; public Color Colour, Second; public Dictionary<string, TuState> Recoloured; }
        static Carry carry;

        LiveryPainter.State baseline; bool unsaved, baselineUnsaved;
        Dictionary<string, TuState> recoloured = new Dictionary<string, TuState>(); // part colours as they were when the studio opened
        bool gestureOpen; PaintObject pendingRender;

        public bool Visible { get { return visible; } }

        public static void Open()
        {
            if (Instance != null) { if (Instance.ready) { Instance.visible = true; Instance.focusStale = true; } return; }
            var painter = LiveryPainter.Instance; if (painter == null) return;
            if (!painter.HasCraft) { painter.Notify("Load a craft first, then open Livery Studio."); return; }
            BusyJob.Run("Opening Livery Studio", OpenSteps(), message => OpenFailed(message));
        }

        static IEnumerable<WorkStep> OpenSteps()
        {
            var painter = LiveryPainter.Instance; var keep = carry;
            if (carry == null)
            {
                var load = painter.PrepareForStudio().GetEnumerator(); string problem = null;
                while (true)
                {
                    bool more;
                    try { more = load.MoveNext(); } catch (Exception e) { problem = "Could not open this craft's livery: " + e.Message; Debug.LogWarning("[Studio] " + e); more = false; }
                    if (!more) break;
                    yield return new WorkStep(.3f * load.Current.Fraction, load.Current.Label, false);
                }
                if (problem != null) painter.Notify(problem);
            }
            while (Instance != null) yield return new WorkStep(.3f, "Closing the previous view", false, true);
            var studio = new GameObject("Paint3D").AddComponent<Paint3D>(); studio.visible = false;
            foreach (var step in studio.BuildSteps()) yield return new WorkStep(.3f + .7f * step.Fraction, step.Label, false);
            bool fresh = keep == null;
            studio.FinishOpen();
            if (painter.ColourNotice != null) studio.status = painter.ColourNotice;
            if (painter.RecoveredNotice != null) { studio.status = painter.RecoveredNotice; painter.RecoveredNotice = null; }
            if (keep != null && keep.AdjustImported && !keep.CamoOnly && studio.importedLayers > 0) studio.FocusImportedLayers();
            if (keep != null && keep.AdjustImported && painter.CamoSettings != null) studio.RefitCamo();
            if (fresh) studio.OfferRecovery();
            if (painter.MissingLivery != null) studio.ExplainMissingLivery(painter.MissingLivery);
        }
        static void OpenFailed(string message)
        {
            if (Instance != null) { Instance.visible = false; Destroy(Instance.gameObject); }
            carry = null;
            if (LiveryPainter.Instance != null) LiveryPainter.Instance.Notify("Livery Studio could not open: " + message);
        }
        void FinishOpen()
        {
            StartSession();
            try { Directory.CreateDirectory(StampDir); stampFiles = Array.FindAll(Directory.GetFiles(StampDir), f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)); } catch (Exception e) { Debug.LogWarning("[Studio] stamps: " + e.Message); }
            ready = true; visible = true; focusStale = true;
        }

        void StartSession()
        {
            var painter = LiveryPainter.Instance;
            if (carry != null)
            {
                baseline = carry.Baseline; unsaved = carry.Dirty; baselineUnsaved = carry.BaselineDirty; tool = carry.Tool; SetColour(carry.Colour); color2 = carry.Second; recoloured = carry.Recoloured; if (painter.SymmetrySettings == null) { mirror = carry.Mirror; radialMode = carry.Radial; radialCount = carry.Count; } carry = null;
            }
            else if (painter != null) { baseline = painter.TakeState(); unsaved = baselineUnsaved = painter.HasUnsavedWork; }
            LoadPrefs(); sessionStarted = true; if (unsaved && painter != null && painter.AutosaveSlot == null) MarkChanged();
            bool showGuide = !guideSeen;
            if (showGuide) { guideSeen = true; guidePage = 0; SavePrefs(); } // shown once, then under Help
            Camera.onPreCull += LightForStudio; Camera.onPostRender += RestoreLight;
            EditorGuard.Hold("studio", true);
        }
        bool sessionStarted;
        void EndSession()
        {
            if (!sessionStarted) return; sessionStarted = false;
            Camera.onPreCull -= LightForStudio; Camera.onPostRender -= RestoreLight; RestoreLight(cam);
            EditorGuard.Release("studio");
        }

        void Touch() { unsaved = true; changeStamp++; MarkChanged(); if (!pinApplying) EndPins(); }

        // ---------- view lighting ----------
        bool softLight;
        bool lightSwapped; AmbientMode savedMode; Color savedAmbient; SphericalHarmonicsL2 savedProbe; float savedReflection; bool savedFog;
        readonly List<Light> mutedLights = new List<Light>(); Light[] sceneLights = new Light[0]; float lightsListedAt = -10;

        // Flat: white ambient light only, so no shadows, shine or glow hide the paint. Soft adds the studio lamp to preview materials.
        void LightForStudio(Camera camera)
        {
            if (camera != cam || cam == null || lightSwapped) return;
            lightSwapped = true;
            savedMode = RenderSettings.ambientMode; savedAmbient = RenderSettings.ambientLight; savedProbe = RenderSettings.ambientProbe; savedReflection = RenderSettings.reflectionIntensity; savedFog = RenderSettings.fog;
            float level = softLight ? .65f : 1f;
            var probe = new SphericalHarmonicsL2(); probe.AddAmbientLight(new Color(level, level, level));
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(level, level, level); RenderSettings.ambientProbe = probe;
            RenderSettings.reflectionIntensity = softLight ? .35f : 0; RenderSettings.fog = false;
            if (Time.realtimeSinceStartup - lightsListedAt > 1) { sceneLights = FindObjectsOfType<Light>(); lightsListedAt = Time.realtimeSinceStartup; }
            mutedLights.Clear();
            foreach (var light in sceneLights)
                if (light != null && light.enabled && (light.cullingMask & (1 << CloneLayer)) != 0 && (light != lamp || !softLight)) { light.enabled = false; mutedLights.Add(light); }
            if (lamp != null) { lamp.intensity = .5f; lamp.shadows = LightShadows.None; }
        }
        void RestoreLight(Camera camera)
        {
            if (!lightSwapped || (camera != cam && camera != null)) return;
            lightSwapped = false;
            foreach (var light in mutedLights) if (light != null) light.enabled = true; mutedLights.Clear();
            RenderSettings.ambientMode = savedMode; RenderSettings.ambientLight = savedAmbient; RenderSettings.ambientProbe = savedProbe; RenderSettings.reflectionIntensity = savedReflection; RenderSettings.fog = savedFog;
        }

        // The render matches the on-screen view exactly, so nothing is stretched.
        void FitRender(int width, int height)
        {
            width = Mathf.Clamp(width, 320, 4096); height = Mathf.Clamp(height, 240, 4096);
            if (cam == null || (rt != null && rt.width == width && rt.height == height)) return;
            var old = rt; rt = new RenderTexture(width, height, 24) { antiAliasing = 4 }; cam.targetTexture = rt; cam.aspect = width / (float)height;
            if (old != null) { old.Release(); Destroy(old); }
        }

        // ---------- imported livery underlay ----------
        // The livery's own layers stay as they are (keeping their part targeting); they are only drawn under the 3D paint here.
        readonly Color32[][] under = new Color32[4][];
        int importedLayers; bool showImported = true;

        void RebuildUnderlay() { foreach (var step in UnderlaySteps()) { } }
        IEnumerable<float> UnderlaySteps()
        {
            var painter = LiveryPainter.Instance; importedLayers = 0;
            for (int v = 0; v < 4; v++)
            {
                under[v] = null;
                var flat = painter == null ? null : painter.FlatLayersOf(v);
                if (flat != null && flat.Count > 0)
                {
                    importedLayers += flat.Count;
                    if (showImported) { under[v] = ImportedPicture(v, flat); yield return (v + .4f) / 4f; }
                }
                foreach (var step in PartPictureSteps(v, under[v] == null ? null : EffectiveLayers(v, flat))) yield return (v + .7f) / 4f;
                MarkAll(v); yield return (v + 1) / 4f;
            }
        }

        List<LiveryPaintLayer> EffectiveLayers(int v, List<LiveryPaintLayer> stored)
        {
            var list = new List<LiveryPaintLayer>(); foreach (var layer in stored) list.Add(LiveryPainter.Instance.Effective(layer, v));
            return list;
        }

        // The imported layers of one view, each kept to the parts it may paint.
        Color32[] ImportedPicture(int v, List<LiveryPaintLayer> stored)
        {
            var painter = LiveryPainter.Instance; var picture = new Color32[cw[v] * ch[v]];
            var flat = new List<LiveryPaintLayer>(); foreach (var layer in stored) flat.Add(painter.Effective(layer, v));
            for (int start = 0; start < flat.Count;)
            {
                int end = start + 1; while (end < flat.Count && LiveryPainter.LimitKey(flat[end]) == LiveryPainter.LimitKey(flat[start])) end++;
                var tex = LiveryComposite.Render(flat.GetRange(start, end - start), cw[v], ch[v]); var pixels = tex.GetPixels32(); Destroy(tex);
                var allowed = painter.AllowedParts(flat[start], partIndex);
                for (int i = 0; i < pixels.Length; i++)
                {
                    var c = pixels[i]; int id = owner[v][i]; if (c.a == 0 || id == 0 || !allowed[id - 1]) continue;
                    if (c.a == 255 || picture[i].a == 0) picture[i] = c; else Blend(ref picture[i], c, c.a / 255f);
                }
                start = end;
            }
            return picture;
        }

        // "Make editable": turns imported layers (all, or one named layer) into brush paint. Undo puts them back.
        void ImportFlatLayers() { ImportFlatLayers(null); }
        void ImportFlatLayers(string only)
        {
            var painter = LiveryPainter.Instance; if (painter == null) return;
            EndSheetTransform(true); var working = active; Activate(sheets[0]);
            BeginStroke(); int count = 0; var kept = new List<string>();
            for (int v = 0; v < 4; v++)
            {
                var all = painter.FlatLayersOf(v); if (all.Count == 0) continue;
                var wanted = only == null ? all : all.FindAll(l => l.name == only); if (wanted.Count == 0) continue;
                if (HasPartArt(v, wanted)) { kept.Add(LiveryPainter.ViewNames[v].ToLowerInvariant()); continue; }
                var below = ImportedPicture(v, wanted);
                if (only != null)
                {
                    // leave out whatever the layers above it cover, so nothing changes appearance
                    var above = all.GetRange(all.LastIndexOf(wanted[wanted.Count - 1]) + 1, all.Count - 1 - all.LastIndexOf(wanted[wanted.Count - 1]));
                    if (above.Count > 0) { var cover = ImportedPicture(v, above); for (int i = 0; i < below.Length; i++) if (cover[i].a > 0) below[i].a = (byte)(below[i].a * (255 - cover[i].a) / 255); }
                }
                Snapshot(v);
                for (int i = 0; i < below.Length; i++)
                {
                    if (below[i].a == 0) continue;
                    if (px[v][i].a == 0) { px[v][i] = below[i]; mi[v][i] = 0; }
                    else { var top = px[v][i]; var mixed = below[i]; Blend(ref mixed, top, top.a / 255f); px[v][i] = mixed; }
                }
                if (only == null) stroke.flat[v] = painter.TakeFlatLayers(v); else stroke.named[v] = painter.TakeNamed(v, only);
                count += wanted.Count;
            }
            EndStroke(); Activate(working); RebuildUnderlay();
            status = count == 0 ? "There is no imported livery to convert." : "Converted " + (only ?? count + " imported layers") + " into brush paint. Undo restores " + (only == null ? "them." : "it.");
            if (kept.Count > 0) status = (count == 0 ? "Nothing converted. " : "Converted " + count + " layers. ") + "Kept as loaded: " + string.Join(" and ", kept.ToArray()) + " (brush paint would lose the fin art).";
            Debug.Log("[Studio] make editable: " + count + " layers" + (only == null ? "" : " (" + only + ")") + (kept.Count > 0 ? ", kept " + string.Join(",", kept.ToArray()) : ""));
        }

        // ---------- saving and closing ----------
        // A name in use gets a prompt; keeping both numbers the new one.
        void WithOverwriteCheck(Action proceed)
        {
            var painter = LiveryPainter.Instance;
            if (!painter.NameTaken) { proceed(); return; }
            string name = painter.SafeTitle, free = painter.FreeName(name), owner = painter.OtherOwner;
            string why = owner != null ? "It was last saved from the aircraft \"" + owner + "\". Replacing it changes what that aircraft opens for editing."
                : "A saved livery already has this name. Replacing it overwrites that file.";
            Ask("\"" + name + "\" is already in use", why + " Keep both saves this one as \"" + free + "\".",
                new Choice("Keep both", () => { painter.Title = free; proceed(); }, Theme.Accent),
                new Choice("Replace it", () => { painter.AllowReplace(); proceed(); }, Theme.Danger),
                new Choice("Other name...", () => AskSaveAs(proceed)),
                new Choice("Cancel", null));
        }
        // Saving under another name makes a second livery, so ask which was meant.
        void WithSameFileCheck(Action proceed)
        {
            var painter = LiveryPainter.Instance; string source = painter.OtherFileOnSave;
            if (source == null) { WithOverwriteCheck(proceed); return; }
            Ask("Update \"" + source + "\" or save a copy?", "This work came from the saved livery \"" + source + "\", but it is now named \"" + painter.SafeTitle + "\". Updating replaces that file and keeps its name. A copy leaves it as it was and adds a second livery.",
                new Choice("Update it", () => { painter.Title = source; painter.AllowReplace(); proceed(); }, Theme.Accent),
                new Choice("Save a copy", () => WithOverwriteCheck(proceed)),
                new Choice("Cancel", null));
        }
        void AskSaveAs(Action then)
        {
            var painter = LiveryPainter.Instance;
            AskText("Save livery as", "Name for the new livery:", painter.FreeName(painter.SafeTitle + " edit"), name =>
            {
                if (string.IsNullOrEmpty(name.Trim())) return;
                painter.Title = name.Trim(); WithOverwriteCheck(then);
            });
        }

        void Save() { WithSameFileCheck(SaveNow); }
        void SaveNow() { BusyJob.Run("Saving the livery", SaveSteps(), message => status = "Save failed: " + message); }
        IEnumerable<WorkStep> SaveSteps()
        {
            var painter = LiveryPainter.Instance; Commit();
            foreach (var step in painter.SavePresetSteps()) yield return new WorkStep(step.Fraction, step.Label, false);
            unsaved = baselineUnsaved = false; baseline = painter.TakeState(); recoloured.Clear(); status = "Saved \"" + painter.SafeTitle + "\".";
        }

        static string MissingText(string name) { return "This aircraft's paint comes from the livery \"" + name + "\", which isn't in your Liveries folder. The paint still displays, but the studio can't show or edit it."; }
        bool missingNoticePending;
        void ExplainPendingMissingLivery()
        {
            if (!missingNoticePending || ModalOpen) return;
            missingNoticePending = false;
            string lost = LiveryPainter.Instance.MissingLivery;
            if (lost != null) ExplainMissingLivery(lost);
        }
        void ExplainMissingLivery(string name)
        {
            status = "The paint from \"" + name + "\" can't be edited: its livery files aren't here.";
            // Recovery gets the first question; show this one when it finishes.
            if (ModalOpen) { missingNoticePending = true; return; }
            missingNoticePending = false;
            Debug.Log("[Studio] missing livery \"" + name + "\": explaining");
            Ask("This paint can't be edited here", MissingText(name) + " To edit it, copy that livery's .cfg file and folder into GameData/LiveryStudio/PluginData/Liveries.", new Choice("OK", null, Theme.Accent));
        }
        void ApplyToCraft()
        {
            var painter = LiveryPainter.Instance; string lost = painter.MissingLivery;
            if (painter.HasNewerPaint) { Ask("Can't apply to this craft", PaintFormat.Newer, new Choice("OK", null, Theme.Accent)); return; }
            var craft = EditorLogic.fetch.ship;
            if (lost == null) { ConfirmPaintOrientation(craft, null); return; }
            Ask("Replace this aircraft's paint?", MissingText(lost) + " Applying removes that paint and puts on only what you see here.",
                new Choice("Replace the paint", () => ConfirmPaintOrientation(craft, lost), Theme.Danger),
                new Choice("Cancel", null));
        }
        void ConfirmPaintOrientation(ShipConstruct craft, string missingPreset)
        {
            if (!LiveryPainter.Instance.HasMisorientedPaint()) { ApplyConfirmed(craft, missingPreset, false); return; }
            Ask("Existing paint faces a different direction",
                "The craft or a painted part may have turned since the paint was applied. Reapplying can move or remove paint. Cancel to keep the current paint, or replace it with the livery shown in the studio.",
                new Choice("Cancel", null, Theme.Accent),
                new Choice("Replace the paint", () => ApplyConfirmed(craft, missingPreset, true), Theme.Danger));
        }
        void ApplyConfirmed(ShipConstruct craft, string missingPreset, bool misorientedPaint)
        {
            var painter = LiveryPainter.Instance;
            string presetToReuse = unsaved ? null : painter.UnchangedPresetForApply;
            void ApplyCurrent()
            {
                Debug.Log("[Studio] apply"); Commit();
                painter.RequestStudioApply(craft, missingPreset, misorientedPaint, presetToReuse, presetToReuse == null ? LiveryThumbnail() : null);
                applying = true; Shut();
            }

            if (presetToReuse != null) ApplyCurrent();
            else WithSameFileCheck(ApplyCurrent);
        }

        // Keeps the work in the painter, then runs a command that reloads the craft.
        void CloseThen(Action<LiveryPainter> action)
        {
            var painter = LiveryPainter.Instance; Commit(); Shut();
            BusyJob.Run("Updating the craft", CraftSteps(painter, action), message => painter.Notify(message));
        }
        static IEnumerable<WorkStep> CraftSteps(LiveryPainter painter, Action<LiveryPainter> action)
        {
            yield return WorkStep.Blocking(.3f, "Reloading the craft");
            action(painter);
            for (int wait = 0; wait < 30; wait++) yield return new WorkStep(.6f, "Placing the paint on the craft", false, true);
            while (ModuleLiveryMaster.Building) yield return new WorkStep(.6f + .4f * ModuleLiveryMaster.BuildProgress, "Placing the paint on the craft", false, true);
        }

        void RequestClose()
        {
            if (!unsaved) { Shut(); return; }
            Ask("Close Livery Studio?", "This livery has changes that haven't been saved to a file.",
                new Choice("Apply to craft", ApplyToCraft, Theme.Accent),
                new Choice("Keep and close", () => { Commit(); Shut(); LiveryPainter.Instance.Notify("Changes kept for this session. Apply or save to make them permanent."); }),
                new Choice("Discard", Discard, Theme.Danger),
                new Choice("Cancel", null));
        }
        void Discard()
        {
            Debug.Log("[Studio] discard");
            foreach (var original in recoloured.Values) TuSet(original.module, original.section, original.colors);
            if (LiveryPainter.Instance != null && baseline != null) LiveryPainter.Instance.RestoreState(baseline);
            if (!baselineUnsaved && LiveryPainter.Instance != null) LiveryPainter.Instance.ClearAutosave();
            discarding = true; unsaved = baselineUnsaved; Shut();
        }
        void Shut()
        {
            if (!discarding && !applying) KeepAutosave();
            visible = false; var painter = LiveryPainter.Instance; if (painter != null) painter.StudioClosed(unsaved);
            Destroy(gameObject);
        }

        void OpenLivery(string path)
        {
            if (!System.IO.File.Exists(path))
            {
                Warn("Livery file is missing: " + System.IO.Path.GetFileName(path));
                return;
            }
            if (!LiveryPainter.Instance.MadeForAnotherAircraft(path)) { SwitchLivery(p => p.LoadPresetSteps(path)); return; }
            if (LiveryPainter.Instance.CamoOnly(path)) { FitLivery(path, true); return; }
            Ask("This livery was made for a different aircraft", "Fit it to this aircraft? The sides stretch to fit, with saved layer adjustments carried over. Original part limits are cleared. You can fine-tune the copy in Layers before applying.",
                new Choice("Fit to this aircraft", () => FitLivery(path), Theme.Accent),
                new Choice("Open unchanged", () => SwitchLivery(p => p.LoadPresetSteps(path))),
                new Choice("Cancel", null));
        }
        void FitLivery(string path, bool camoOnly = false) { SwitchLivery(p => p.LoadPresetSteps(path, true), true, camoOnly); }


        // Replaces the livery being edited and rebuilds the studio around it.
        void SwitchLivery(Func<LiveryPainter, IEnumerable<WorkStep>> load, bool adjustImported = false, bool camoOnly = false)
        {
            Action go = () =>
            {
                var painter = LiveryPainter.Instance; IEnumerable<WorkStep> steps;
                try { steps = load(painter); } catch (Exception e) { Warn(e.Message); Debug.LogWarning("[Studio] " + e.Message); return; }
                foreach (var original in recoloured.Values) TuSet(original.module, original.section, original.colors);
                if (unsaved) painter.ClearAutosave(); // the user chose to drop this work
                var keep = new Carry { Mirror = mirror, Radial = radialMode, Count = radialCount, Tool = tool, Colour = color, Second = color2, AdjustImported = adjustImported, CamoOnly = camoOnly, Recoloured = new Dictionary<string, TuState>() };
                visible = false; ready = false; Destroy(gameObject);
                BusyJob.Run("Opening the livery", SwitchSteps(painter, steps, keep), message => OpenFailed(message));
            };
            if (!unsaved) go();
            else Ask("Discard unsaved changes?", "Opening another livery drops the changes you haven't saved.", new Choice("Discard and open", go, Theme.Danger), new Choice("Cancel", null));
        }
        static IEnumerable<WorkStep> SwitchSteps(LiveryPainter painter, IEnumerable<WorkStep> load, Carry keep)
        {
            foreach (var step in load) yield return new WorkStep(.4f * step.Fraction, step.Label, false);
            keep.Baseline = painter.TakeState(); keep.Dirty = keep.BaselineDirty = painter.HasUnsavedWork; carry = keep;
            foreach (var step in OpenSteps()) yield return new WorkStep(.4f + .6f * step.Fraction, step.Label, false, step.NextFrame);
        }
        static IEnumerable<WorkStep> NewSteps(LiveryPainter painter) { painter.NewLivery(); yield break; }

        // ---------- editing objects ----------
        PaintObject Subject()
        {
            if (IsObjectTool(tool) && selected != null) return selected;
            if (tool == Tool.Image || tool == Tool.Text || tool == Tool.Shape || tool == Tool.FreeShape)
            {
                creating = tool == Tool.Image ? ObjKind.Image : tool == Tool.Text ? ObjKind.Text : ObjKind.Shape; return template;
            }
            return null;
        }
        bool IsTemplate(PaintObject o) { return Array.IndexOf(templates, o) >= 0; }

        // Every change to an object goes through here: one undo step per mouse gesture, taken before the change.
        void Edit(PaintObject o, Action change, bool rerender = false)
        {
            if (o == null) return;
            if (IsTemplate(o)) { change(); return; }
            if (!gestureOpen) { ObjectUndoPoint(); gestureOpen = true; Touch(); }
            MarkObject(o); change();
            if (rerender)
            {
                if (ui.ActiveDrag != null) pendingRender = o; // at most once per frame while dragging
                else Rerender(o);
            }
            MarkObject(o); SyncPair(o);
        }
        void Rerender(PaintObject o)
        {
            if (!paintObjects.Contains(o)) return;
            MarkObject(o); if (o.kind != ObjKind.Image) Regenerate(o);
            if (!o.renamed) o.name = DefaultName(o);
            MarkObject(o); SyncPair(o);
        }
        void RenderPending() { if (pendingRender != null) { var o = pendingRender; pendingRender = null; Rerender(o); } }
        static string DefaultName(PaintObject o)
        {
            if (IsFree(o)) return "Free-form shape";
            return o.kind == ObjKind.Text ? "Text: " + Short(o.text) : o.kind == ObjKind.Shape ? ShapeNames[Mathf.Clamp(o.shape, 0, ShapeNames.Length - 1)] : "Image: " + Path.GetFileName(o.path);
        }

        void Nudge(float right, float up)
        {
            var o = selected; if (o == null) return; gestureOpen = false;
            var q = Pair(o); dragCentre = o.world; if (q != null) dragPairCentre = q.world;
            Edit(o, () => { SetCentre(o, o.world + frames[o.view].right * right + frames[o.view].up * up); });
            FollowPair(o); gestureOpen = false;
        }

        PaintObject clipboard;
        bool pasteOnClick;
        void CopyObject() { if (selected != null) { clipboard = selected.Copy(); status = "Copied " + selected.name + "."; } }
        void CutObject() { if (selected == null) return; CopyObject(); DeleteObject(selected); status = "Cut object."; }
        void BeginPaste()
        {
            if (clipboard == null) return;
            SetTool(Tool.Select);
            pasteOnClick = true;
            status = "Click a paintable surface to paste the object.";
        }

        void PasteAtPointer(Vector2 pointer)
        {
            if (clipboard == null) return;
            if (!ui.Over(Widgets.R(layout.View)) || ui.PopupOpen) { status = "Point at a paintable surface to paste the object."; return; }
            PasteAtView(pointer);
        }

        // pointer is in design units over the aircraft view.
        void PasteAtView(Vector2 pointer)
        {
            if (clipboard == null) return;
            if (!layout.View.TryViewportPoint(new P2(pointer.x, pointer.y), out P2 target) ||
                !Raycast(ViewRay(new Vector2(target.x, target.y)), out Pick hit))
            {
                status = "Point at a paintable surface to paste the object.";
                return;
            }

            var copy = clipboard.Copy();
            copy.pairId = copy.ring = copy.slot = copy.slots = 0;
            copy.hasSymmetry = false;
            copy.symPivot = copy.symDirection = Vector3.zero;
            copy.view = hit.view; copy.world = hit.point; copy.normal = hit.normal; copy.uv = hit.uv;
            var spot = default(WrapSpot);
            if (Wraps(copy.kind) && copy.surfaceFit != ImageSurface.Flat) TryWrap(hit, copy.surfaceFit == ImageSurface.Wrap, out spot);
            copy.wrap = spot.wrap; copy.wrapOffset = spot.offset;
            if (spot.wrap != null) { copy.view = spot.anchor.view; copy.world = spot.anchor.point; copy.normal = spot.anchor.normal; copy.uv = spot.anchor.uv; }
            copy.wing = spot.wing; if (spot.fromWing) copy.wrapAcross = true;
            bool flatFallback = copy.wrap == null && copy.surfaceFit == ImageSurface.Wrap;
            if (flatFallback) { copy.surfaceFit = ImageSurface.Flat; copy.wrapAcross = false; }
            copy.rotation = CarriedRotation(clipboard.view, clipboard.rotation, copy.view);

            FinishDrag();
            SetTool(Tool.Select);
            LeavePointMode();
            group = null;
            pasteOnClick = false;
            ObjectUndoPoint();
            copy.id = nextObjectId++;
            paintObjects.Add(copy);
            selected = copy;
            MarkObject(copy);
            status = flatFallback ? "Pasted flat: " + wrapRefusal + "." : "Pasted at the pointer.";
            copy.awaitsCopy = false;
            string problem = mirror ? AddCopies(copy, hit) : null;
            Debug.Log("[Studio] paste " + copy.name + " on " + hit.clone.part.partInfo.title + " (view " + hit.view + ", " + copy.surfaceFit + "): symmetry " +
                SymmetryName() + (!mirror ? "" : problem == null ? ", copies made" : ", no copy: " + problem));
        }

        // Restores the state from before the current drag.
        bool CancelDrag()
        {
            if (freePoints.Count > 0) { CancelFree(); status = "Shape cancelled."; return true; }
            if (!stroking && handleDrag < 0 && !lineActive && !gradDrag && vertexDrag < 0) return false;
            if (vertexDrag >= 0) { vertexDrag = -1; pointRender = null; if (vertexMoved) Undo(); return true; }
            if (lineActive) { lineActive = false; ResetLineRects(); }
            gradDrag = false; stroking = false; shiftPending = false; handleDrag = -1; objectDrag = false; movePending = false;
            if (stroke != null && !stroke.Empty) { var step = stroke; stroke = null; Swap(step); } else stroke = null;
            return true;
        }
        // A button released outside the window sends no event; finish the drag here.
        int framesReleased;
        void ReleaseStuckDrags()
        {
            framesReleased = MouseHeld ? 0 : framesReleased + 1;
            if (!Input.GetMouseButton(1)) orbiting = false;
            if (!Input.GetMouseButton(2)) panning = false;
            if (framesReleased < 4) return;
            freeHeld = false; if (stroking || handleDrag >= 0 || lineActive || gradDrag || vertexDrag >= 0 || groupDrag >= 0 || sheetDrag >= 0) FinishDrag();
            if (ui != null && ui.ActiveDrag != null) { ui.ActiveDrag = null; gestureOpen = false; } // typing keeps its single undo step
        }
        // An object still waiting for its symmetry copy gets it when a move ends somewhere one fits (same undo step).
        void AddAwaitedCopy()
        {
            if ((objectDrag && !movePending || handleDrag >= 0 && handleMoved) && selected != null && selected.awaitsCopy && mirror && Twins(selected).Count == 0)
                AddCopies(selected, CentreOf(selected));
        }
        void FinishDrag()
        {
            AddAwaitedCopy();
            EndVertex(); EndGroupDrag(); EndFitBoxDrag(); EndPinDrag(); sheetDrag = -1;
            if (lineActive) FinishLine();
            gradDrag = false; shiftPending = false; if (stroke != null) EndStroke();
            stroking = false; handleDrag = -1; objectDrag = false; movePending = false;
        }

        // ---------- preferences ----------
        float uiSize = 1; bool guideSeen;
        static bool? lmpChoice, lmpLoaded;
        // On by default when LunaMultiplayer is installed.
        internal static bool LmpSizeCheck
        {
            get
            {
                if (lmpChoice.HasValue) return lmpChoice.Value;
                if (!lmpLoaded.HasValue) { lmpLoaded = false; foreach (var a in AssemblyLoader.loadedAssemblies) if (a.assembly != null && a.assembly.GetName().Name == "LmpClient") lmpLoaded = true; }
                return lmpLoaded.Value;
            }
            set { lmpChoice = value; }
        }
        const float UiSmallest = .5f, UiLargest = 1.5f; float uiPending, uiWheelAt;

        void SetUiSize(float size)
        {
            uiSize = Mathf.Clamp(size, UiSmallest, UiLargest); SavePrefs();
            bool held = StudioLayout.ScaleFor(Screen.width, Screen.height, uiSize) < Screen.height / 1080f * uiSize - .001f;
            status = "Interface size " + Mathf.RoundToInt(uiSize * 100) + " %" + (held ? " (this screen limits how large it gets)." : ".");
        }
        // One notch or key press moves to the next ten percent.
        void StepUiSize(int way) { SetUiSize((Mathf.Round(uiSize * 10) + way) / 10f); }
        static string PrefsFile { get { return Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio/PluginData/studio.cfg"); } }
        void LoadPrefs()
        {
            try { if (!File.Exists(PrefsFile)) return; var node = ConfigNode.Load(PrefsFile); uiSize = Mathf.Clamp(Num(node.GetValue("uiSize"), 1), UiSmallest, UiLargest); softLight = node.GetValue("softLight") == "True"; guideSeen = node.GetValue("guideSeen") == "True"; string lmp = node.GetValue("lmpSizeCheck"); if (lmp != null) lmpChoice = lmp == "True"; recentImages.Clear(); foreach (var file in node.GetValues("recentImage")) if (recentImages.Count < RecentLimit) recentImages.Add(file); }
            catch (Exception e) { Debug.LogWarning("[Studio] preferences: " + e.Message); }
        }
        void SavePrefs()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(PrefsFile)); var node = new ConfigNode(); node.AddValue("uiSize", Flt(uiSize)); node.AddValue("softLight", softLight); node.AddValue("guideSeen", guideSeen); if (lmpChoice.HasValue) node.AddValue("lmpSizeCheck", lmpChoice.Value); foreach (var file in recentImages) node.AddValue("recentImage", file); node.Save(PrefsFile); }
            catch (Exception e) { Debug.LogWarning("[Studio] preferences: " + e.Message); }
        }

        void WriteReport()
        {
            var o = selected;
            Debug.Log("[Studio] report: screen " + Screen.width + "x" + Screen.height + " scale " + layout.Scale.ToString("0.###") + " render " + (rt == null ? "none" : rt.width + "x" + rt.height)
                + " | tool " + tool + " size " + size.ToString("0.###") + " mirror " + mirror + " soft light " + softLight
                + " | objects " + paintObjects.Count + " selected " + (o == null ? "none" : o.name + " " + o.kind + " " + o.widthM.ToString("0.###") + "x" + o.heightM.ToString("0.###") + " rot " + o.rotation.ToString("0.#") + " view " + o.view)
                + " | imported layers " + importedLayers + " undo " + undo.Count + " unsaved " + unsaved + " | " + LiveryPainter.Instance.CraftReport());
            status = "Report written to KSP.log (search for [Studio] report).";
        }
    }
}
