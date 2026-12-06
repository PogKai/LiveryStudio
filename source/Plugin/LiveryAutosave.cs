using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace LiveryStudio
{
    // Where a livery's pictures go while it is written: straight to disk, or gathered for a background thread.
    class LiveryFiles
    {
        public virtual void Picture(string path, Texture2D canvas) { File.WriteAllBytes(path, ImageConversion.EncodeToPNG(canvas)); }
        public virtual void Pixels(string path, Color32[] pixels, int w, int h)
        {
            var tex = PaintKit.NewCanvas(w, h); tex.SetPixels32(pixels); tex.Apply();
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex)); UnityEngine.Object.Destroy(tex);
        }
        public virtual void Bytes(string path, byte[] data) { File.WriteAllBytes(path, data); }
    }

    sealed class DeferredFiles : LiveryFiles
    {
        readonly List<Action> jobs = new List<Action>();
        readonly Dictionary<int, byte[]> known; // pictures that never change are encoded once
        public DeferredFiles(Dictionary<int, byte[]> cache) { known = cache; }
        public override void Picture(string path, Texture2D canvas)
        {
            int id = canvas.GetInstanceID(); byte[] done;
            lock (known) if (known.TryGetValue(id, out done)) { Bytes(path, done); return; }
            var pixels = canvas.GetPixels32(); int w = canvas.width, h = canvas.height;
            jobs.Add(() => { var png = Encode(pixels, w, h); lock (known) known[id] = png; File.WriteAllBytes(path, png); });
        }
        public override void Pixels(string path, Color32[] pixels, int w, int h) { jobs.Add(() => File.WriteAllBytes(path, Encode(pixels, w, h))); }
        public override void Bytes(string path, byte[] data) { jobs.Add(() => File.WriteAllBytes(path, data)); }
        static byte[] Encode(Color32[] pixels, int w, int h) { return ImageConversion.EncodeArrayToPNG(pixels, GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h); }
        public void Run() { foreach (var job in jobs) job(); }
    }

    public sealed class AutosaveInfo { public string Slot, Title, Craft, Preset, Time; }

    public partial class LiveryPainter
    {
        string autosaveSlot; Thread autosaveThread; volatile string autosaveError;
        readonly Dictionary<int, byte[]> autosavePictures = new Dictionary<int, byte[]>();

        const string AutosaveFolder = "autosave";
        public static string AutosaveRoot { get { return Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio/PluginData/" + AutosaveFolder); } }
        public bool AutosaveWriting { get { return autosaveThread != null && autosaveThread.IsAlive; } }
        public string AutosaveSlot { get { return autosaveSlot; } }
        public string TakeAutosaveError() { string e = autosaveError; autosaveError = null; return e; }

        // Writes the livery as it is now. The saved livery, its name and the colour memory stay untouched.
        public bool Autosave()
        {
            if (!HasCraft || AutosaveWriting) return false;
            if (autosaveSlot == null) autosaveSlot = AutosaveStore.NewSlot(AutosaveRoot, DateTime.Now);
            string slot = autosaveSlot, writing = AutosaveStore.Begin(slot), folder = Path.Combine(writing, "livery");
            Directory.CreateDirectory(folder);
            var files = new DeferredFiles(autosavePictures); var preset = new ConfigNode("LIVERY_PRESET"); int changed;
            foreach (var step in WritePreset(preset, SafeName(title), "livery", folder, files, EffectiveColours(out changed))) { }
            var info = preset.AddNode("AUTOSAVE");
            info.AddValue("title", title); info.AddValue("craft", EditorLogic.fetch.ship.shipName ?? "");
            info.AddValue("preset", presetName ?? ""); info.AddValue("time", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            var root = new ConfigNode(); root.AddNode(preset); root.Save(Path.Combine(writing, AutosaveStore.FileName));
            autosaveThread = new Thread(() =>
            {
                try { files.Run(); AutosaveStore.Publish(slot); }
                catch (Exception e) { autosaveError = e.Message; Debug.LogWarning("[Studio] autosave: " + e); }
            }) { IsBackground = true };
            autosaveThread.Start();
            AutosaveStore.Prune(AutosaveRoot, slot, 5);
            return true;
        }

        void FinishAutosaveThread() { if (autosaveThread != null) { autosaveThread.Join(); autosaveThread = null; } }

        // The work is saved or thrown away: its autosave goes.
        public void ClearAutosave()
        {
            FinishAutosaveThread();
            if (autosaveSlot != null) { try { AutosaveStore.Remove(autosaveSlot); } catch (Exception e) { Debug.LogWarning("[Studio] autosave: " + e.Message); } }
            autosaveSlot = null;
        }
        // The painter moves to other work: the old autosave stays and can be recovered.
        void ReleaseAutosave() { FinishAutosaveThread(); autosaveSlot = null; lock (autosavePictures) autosavePictures.Clear(); }

        public List<AutosaveInfo> AutosaveLeftovers()
        {
            var result = new List<AutosaveInfo>();
            try
            {
                foreach (var slot in AutosaveStore.Leftovers(AutosaveRoot, autosaveSlot))
                {
                    var root = ConfigNode.Load(Path.Combine(slot, AutosaveStore.FileName)); var preset = root == null ? null : root.GetNode("LIVERY_PRESET");
                    var info = preset == null ? null : preset.GetNode("AUTOSAVE"); if (info == null) continue;
                    result.Add(new AutosaveInfo { Slot = slot, Title = info.GetValue("title") ?? "My livery", Craft = info.GetValue("craft") ?? "", Preset = info.GetValue("preset") ?? "", Time = info.GetValue("time") ?? "" });
                }
            }
            catch (Exception e) { Debug.LogWarning("[Studio] autosave list: " + e.Message); }
            return result;
        }

        public string RecoveredNotice; // shown once by the reopened studio
        public IEnumerable<WorkStep> RecoverSteps(AutosaveInfo info)
        {
            foreach (var step in LoadPresetSteps(Path.Combine(info.Slot, AutosaveStore.FileName), false, true)) yield return step;
            title = info.Title; presetName = info.Preset.Length == 0 ? null : info.Preset; presetTitle = title; unsavedWork = true; autosaveSlot = info.Slot;
            status = "Recovered \"" + title + "\" from " + info.Time + ". Save or apply to keep it."; RecoveredNotice = status;
            Debug.Log("[Studio] recovered autosave " + Path.GetFileName(info.Slot));
        }
    }
}
