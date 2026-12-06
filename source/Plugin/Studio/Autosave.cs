using System;
using UnityEngine;

namespace LiveryStudio
{
    // When the studio autosaves, and offering unsaved work back.
    public sealed partial class Paint3D
    {
        int changeSerial, autosavedSerial; float changedAt, autosavedAt = -1000;
        bool discarding, applying;

        void MarkChanged() { changeSerial++; changedAt = Time.realtimeSinceStartup; }

        // Autosaving ends transforms and reads every canvas, so it waits until nothing is in progress.
        bool EditInProgress()
        {
            return stroking || xf != null || lineActive || gradDrag || handleDrag >= 0 || vertexDrag >= 0 || groupDrag >= 0 || sheetDrag >= 0
                || freeHeld || freePoints.Count > 0 || dialog != null || (ui != null && ui.ActiveDrag != null)
                || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2) || BusyJob.Active;
        }

        void AutosaveTick()
        {
            var painter = LiveryPainter.Instance; if (painter == null) return;
            string error = painter.TakeAutosaveError(); if (error != null) { status = "Autosave failed: " + error; autosavedSerial = -1; }
            if (!unsaved || changeSerial == autosavedSerial) return;
            float now = Time.realtimeSinceStartup;
            if (!AutosaveStore.Due(now - changedAt, now - autosavedAt) || EditInProgress() || painter.AutosaveWriting) return;
            AutosaveNow();
        }

        void AutosaveNow()
        {
            var painter = LiveryPainter.Instance; var clock = System.Diagnostics.Stopwatch.StartNew();
            autosavedAt = Time.realtimeSinceStartup;
            try
            {
                Commit(); if (!painter.Autosave()) return;
                autosavedSerial = changeSerial; Debug.Log("[Studio] autosave started in " + clock.ElapsedMilliseconds + " ms");
            }
            catch (Exception e) { status = "Autosave failed: " + e.Message; Debug.LogWarning("[Studio] autosave: " + e); }
        }

        // Closing with unsaved work keeps it in memory only, so it is autosaved too.
        void KeepAutosave()
        {
            var painter = LiveryPainter.Instance; if (painter == null) return;
            if (!unsaved) { if (!baselineUnsaved) painter.ClearAutosave(); return; }
            if (changeSerial != autosavedSerial) { try { if (painter.Autosave()) autosavedSerial = changeSerial; } catch (Exception e) { Debug.LogWarning("[Studio] autosave: " + e); } }
        }


        void OfferRecovery()
        {
            var painter = LiveryPainter.Instance; var found = painter.AutosaveLeftovers();
            if (found.Count > 0) AskRecover(found[0], found.Count);
        }

        void AskRecover(AutosaveInfo info, int count)
        {
            var painter = LiveryPainter.Instance;
            string craft = EditorLogic.fetch.ship.shipName;
            string message = "\"" + info.Title + "\" was not saved. Autosaved " + info.Time + " on " + info.Craft + ".";
            if (!string.Equals(craft, info.Craft, StringComparison.Ordinal)) message += " The craft loaded now is " + craft + ".";
            if (count > 1) message += " File > Recover autosaved work lists " + (count - 1) + " more.";
            Debug.Log("[Studio] offering recovery of " + info.Title);
            Ask("Recover unsaved work?", message,
                new Choice("Recover", () => SwitchLivery(p => p.RecoverSteps(info)), Theme.Accent),
                new Choice("Delete it", () => Ask("Delete this autosave?", "The unsaved work in it will be gone.",
                    new Choice("Delete", () => { AutosaveStore.Remove(info.Slot); status = "Autosave deleted."; }, Theme.Danger), new Choice("Cancel", null)), Theme.Danger),
                new Choice("Later", () => status = "Kept. It is under File > Recover autosaved work."));
        }
    }
}
