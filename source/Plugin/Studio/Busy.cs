using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LiveryStudio
{
    // One step of a long task: how far along, what it is doing, and how the runner should pace it.
    public struct WorkStep
    {
        public float Fraction; public string Label; public bool CanCancel, NextFrame, MustShow;
        public WorkStep(float fraction, string label, bool canCancel, bool nextFrame = false) { Fraction = fraction; Label = label; CanCancel = canCancel; NextFrame = nextFrame; MustShow = false; }
        // Announces a step that will stall a frame, so its label is on screen first.
        public static WorkStep Blocking(float fraction, string label) { return new WorkStep(fraction, label, false) { MustShow = true }; }
    }

    // Runs a long task a slice per frame behind a progress bar, with the editor locked.
    public sealed class BusyJob : MonoBehaviour
    {
        const float SliceMs = 60;
        static BusyJob current;
        public static bool Active { get { return current != null; } }

        IEnumerator<WorkStep> work; WorkStep step; string heading; Action<string> failed; Action cancelled; int frames; float started; bool cancelRequested;

        public static bool Run(string heading, IEnumerable<WorkStep> steps, Action<string> failed = null, Action cancelled = null)
        {
            if (current != null) return false;
            var job = new GameObject("LiveryBusy").AddComponent<BusyJob>(); current = job;
            job.heading = heading; job.work = steps.GetEnumerator(); job.failed = failed; job.cancelled = cancelled; job.started = Time.realtimeSinceStartup;
            job.step = new WorkStep(0, "Starting", false);
            EditorGuard.Hold("busy", false);
            return true;
        }

        void Update()
        {
            if (work == null || ++frames < 3) return; // the bar is on screen before any work starts
            if (cancelRequested && step.CanCancel) { Finish(); if (cancelled != null) cancelled(); return; }
            var slice = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                while (slice.ElapsedMilliseconds < SliceMs)
                {
                    if (!work.MoveNext()) { Debug.Log("[Studio] " + heading + ": " + (Time.realtimeSinceStartup - started).ToString("0.0") + " s"); Finish(); return; }
                    step = work.Current;
                    if (step.NextFrame || step.MustShow) break;
                }
            }
            catch (Exception e) { Debug.LogError("[Studio] " + heading + " failed: " + e); string message = e.Message; Finish(); if (failed != null) failed(message); }
        }

        void Finish()
        {
            var finished = work; work = null; if (finished != null) finished.Dispose();
            if (current == this) current = null;
            EditorGuard.Release("busy"); Destroy(gameObject);
        }
        void OnDestroy() { if (current == this) { current = null; if (work != null) work.Dispose(); EditorGuard.Release("busy"); } }

        void OnGUI()
        {
            GUI.depth = -1000;
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            Widgets.Fill(screen, new Color(.05f, .05f, .06f, Paint3D.Instance != null && Paint3D.Instance.Visible ? .55f : .8f));
            float scale = Mathf.Max(.75f, Screen.height / 1080f); var saved = GUI.matrix; GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float w = Screen.width / scale, h = Screen.height / scale; var panel = new Rect(w / 2 - 260, h / 2 - 76, 520, 152);
            Widgets.Fill(panel, Theme.Panel); Widgets.Outline(panel, Widgets.C(Theme.Hover));
            Widgets.Label(new Rect(panel.x + 20, panel.y + 10, 480, 30), heading, Theme.Text, 16, true);
            Bar(new Rect(panel.x + 20, panel.y + 48, 480, 40), step.Label, step.Fraction);
            Widgets.Label(new Rect(panel.x + 20, panel.y + 108, 300, 28), (Time.realtimeSinceStartup - started).ToString("0") + " s", Theme.Dim);
            if (cancelled != null)
            {
                var button = new Rect(panel.xMax - 130, panel.y + 108, 110, 30); bool can = step.CanCancel && !cancelRequested;
                Widgets.Fill(button, can && button.Contains(Event.current.mousePosition) ? Theme.Hover : Theme.Button);
                Widgets.Label(button, cancelRequested ? "Cancelling..." : "Cancel", can ? Theme.Text : Theme.Dim, 13, false, TextAnchor.MiddleCenter);
                if (can && Event.current.type == EventType.MouseDown && button.Contains(Event.current.mousePosition)) cancelRequested = true;
            }
            if (Event.current.isMouse || Event.current.isKey || Event.current.type == EventType.ScrollWheel) Event.current.Use();
            GUI.matrix = saved;
        }

        public static void Bar(Rect r, string label, float fraction)
        {
            Widgets.Label(new Rect(r.x, r.y, r.width - 50, 22), label, Theme.Text, 13);
            Widgets.Label(new Rect(r.xMax - 50, r.y, 50, 22), Mathf.RoundToInt(Mathf.Clamp01(fraction) * 100) + " %", Theme.Dim, 12, false, TextAnchor.MiddleRight);
            var track = new Rect(r.x, r.y + 26, r.width, 10); Widgets.Fill(track, Theme.Input); Widgets.Fill(new Rect(track.x, track.y, track.width * Mathf.Clamp01(fraction), track.height), Theme.Accent);
        }
    }

    // Keeps clicks and keys away from the editor while the studio or a task is up. The editor gets them back
    // only after every mouse button is released, so the click that closed the studio can't press a button underneath.
    public sealed class EditorGuard : MonoBehaviour
    {
        const string LockId = "LiveryStudio";
        static EditorGuard instance;
        readonly HashSet<string> holders = new HashSet<string>();
        readonly List<BaseRaycaster> muted = new List<BaseRaycaster>();
        bool locked, stockHidden; int freeFrames; float nextSweep;

        static EditorGuard Get() { if (instance == null) instance = new GameObject("LiveryEditorGuard").AddComponent<EditorGuard>(); return instance; }

        public static void Hold(string holder, bool hideStockUi)
        {
            var guard = Get(); guard.holders.Add(holder); guard.freeFrames = 0;
            guard.nextLabelLook = 0; if (!guard.locked) { guard.locked = true; InputLockManager.SetControlLock(ControlTypes.All, LockId); }
            guard.MuteRaycasters();
            if (hideStockUi && !guard.stockHidden) { guard.stockHidden = true; StockUi(false); guard.HideWingWindow(); guard.HideModLabels(); }
        }
        public static void Release(string holder) { if (instance != null) instance.holders.Remove(holder); }

        // B9 Procedural Wings draws its window above everything and ignores the hide-interface signal.
        static System.Reflection.FieldInfo wingWindow; static bool wingSearched; bool wingWindowWasOpen;
        void HideWingWindow()
        {
            if (!wingSearched)
            {
                wingSearched = true;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) { var type = assembly.GetType("WingProcedural.WingProcedural", false); if (type != null) { wingWindow = type.GetField("uiWindowActive"); break; } }
            }
            if (wingWindow != null && (bool)wingWindow.GetValue(null)) { wingWindowWasOpen = true; wingWindow.SetValue(null, false); }
        }

        // Editor Extensions draws its mirror and angle snap labels over everything, so it is switched off meanwhile.
        static Type labelMod; static bool labelSearched; readonly List<Behaviour> switchedOff = new List<Behaviour>(); float nextLabelLook;
        void HideModLabels()
        {
            if (!labelSearched)
            {
                labelSearched = true;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) { labelMod = assembly.GetType("EditorExtensionsRedux.EditorExtensions", false); if (labelMod != null) break; }
            }
            if (labelMod == null || Time.realtimeSinceStartup < nextLabelLook) return;
            nextLabelLook = Time.realtimeSinceStartup + .5f;
            foreach (var found in FindObjectsOfType(labelMod)) { var drawer = found as Behaviour; if (drawer != null && drawer.enabled) { drawer.enabled = false; switchedOff.Add(drawer); } }
        }

        // Without raycasters the stock buttons never receive the pointer.
        void MuteRaycasters()
        {
            foreach (var caster in FindObjectsOfType<BaseRaycaster>()) if (caster.enabled) { caster.enabled = false; muted.Add(caster); }
        }
        void Update()
        {
            if (!locked) return;
            if (holders.Count > 0)
            {
                if (stockHidden) { HideWingWindow(); HideModLabels(); }
                if (Time.realtimeSinceStartup > nextSweep) { nextSweep = Time.realtimeSinceStartup + .5f; MuteRaycasters(); } // loading a craft can add more
                return;
            }
            freeFrames = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2) ? 0 : freeFrames + 1;
            if (freeFrames >= 4) Restore();
        }
        void Restore()
        {
            if (!locked) return; locked = false;
            foreach (var caster in muted) if (caster != null) caster.enabled = true; muted.Clear();
            if (stockHidden) { stockHidden = false; StockUi(true); }
            if (wingWindowWasOpen) { wingWindowWasOpen = false; wingWindow.SetValue(null, true); }
            foreach (var drawer in switchedOff) if (drawer != null) drawer.enabled = true; switchedOff.Clear();
            InputLockManager.RemoveControlLock(LockId);
        }
        void OnDestroy() { Restore(); if (instance == this) instance = null; }

        static void StockUi(bool show)
        {
            try
            {
                if (show) GameEvents.onShowUI.Fire(); else GameEvents.onHideUI.Fire(); // other mods hide their windows on this, as with F2
                var master = KSP.UI.UIMasterController.Instance; if (master == null) return; if (show) master.ShowUI(); else master.HideUI();
            }
            catch (Exception e) { Debug.LogWarning("[Studio] stock UI: " + e.Message); }
        }
    }
}
