using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    // Keeps the livery's stored part colours in step with colours changed in the hangar or the studio.
    public partial class LiveryPainter
    {
        sealed class ColourSection { public Part Part; public int Module; public string Key, Set, Data; public ConfigNode Values; }

        readonly ColourMemory colourMemory = new ColourMemory();
        bool craftReloaded, ownReload;

        IEnumerable<ColourSection> LiveSections()
        {
            if (EditorLogic.fetch == null || EditorLogic.fetch.ship == null) yield break;
            foreach (var part in EditorLogic.fetch.ship.Parts)
            {
                if (part == null || LiveryMerge.IsLiveryPart(part)) continue;
                for (int i = 0; i < part.Modules.Count; i++)
                {
                    var module = part.Modules[i]; if (module.moduleName != "KSPTextureSwitch") continue;
                    var values = new ConfigNode("MODULE"); module.Save(values);
                    yield return new ColourSection
                    {
                        Part = part, Module = i, Key = part.persistentId + "/" + i, Values = values,
                        Set = values.GetValue("currentTextureSet"), Data = values.GetValue("persistentData")
                    };
                }
            }
        }

        void NoteColours() { foreach (var s in LiveSections()) colourMemory.Note(s.Key, s.Set, s.Data); }
        void ResetColourMemory() { colourMemory.Clear(); NoteColours(); }

        public int PendingColourChanges
        {
            get { int n = 0; foreach (var s in LiveSections()) if (colourMemory.Changed(s.Key, s.Set, s.Data)) n++; return n; }
        }


        ConfigNode ColourNode(ColourSection s, ConfigNode values, Bounds bounds)
        {
            var node = new ConfigNode("BASECOLOR"); node.AddValue("part", s.Part.partInfo.name); node.AddValue("role", Role(s.Part.partInfo.name));
            node.AddValue("position", ConfigNode.WriteVector(Normalize(s.Part.transform.position, bounds)));
            node.AddValue("module", s.Module); node.AddValue("section", Section(s.Part.Modules[s.Module])); node.AddNode(values.CreateCopy());
            return node;
        }

        // The colours Apply and Save use: the stored ones, with the user's later changes in place of them.
        // Worked out fresh each time, so undoing a change also takes it back out.
        List<ConfigNode> EffectiveColours(out int changed)
        {
            var sections = new List<ColourSection>(LiveSections()); changed = 0;
            foreach (var s in sections) if (colourMemory.Changed(s.Key, s.Set, s.Data)) changed++;
            if (changed == 0) return new List<ConfigNode>(colors);
            var result = new List<ConfigNode>(); Bounds bounds = CraftBounds(Parts);
            foreach (var s in sections)
            {
                ConfigNode stored = colors.Count == 0 || colourMemory.Changed(s.Key, s.Set, s.Data) ? null : StoredColour(s.Part, s.Module, bounds);
                result.Add(ColourNode(s, stored ?? s.Values, bounds));
            }
            return result;
        }

        // Makes the pending changes part of the stored colours. Call before the craft is rebuilt.
        int CommitColours()
        {
            int changed; var effective = EffectiveColours(out changed);
            if (changed > 0) { colors.Clear(); colors.AddRange(effective); ResetColourMemory(); unsavedWork = true; }
            return changed;
        }

        // A craft that already wears this livery is newer than the file: its colours include anything changed in the hangar.
        int AdoptCraftColours()
        {
            string linked = LinkedPreset();
            if (colors.Count == 0 || linked == null || presetName == null || !string.Equals(linked, SafeName(presetName), StringComparison.OrdinalIgnoreCase)) return 0;
            int differ = 0; Bounds bounds = CraftBounds(Parts); var worn = new List<ConfigNode>();
            foreach (var s in LiveSections())
            {
                var stored = StoredColour(s.Part, s.Module, bounds);
                if (stored != null && !ColourMemory.Same(stored.GetValue("currentTextureSet"), stored.GetValue("persistentData"), s.Set, s.Data)) differ++;
                worn.Add(ColourNode(s, s.Values, bounds));
            }
            if (differ > 0) { colors.Clear(); colors.AddRange(worn); unsavedWork = true; }
            ResetColourMemory(); return differ;
        }

        // Called whenever the studio opens and before Apply.
        public int SyncColours()
        {
            int adopted = 0;
            if (craftReloaded) { craftReloaded = false; adopted = AdoptCraftColours(); }
            NoteColours();
            return adopted + PendingColourChanges;
        }

        // Craft menu: drop hangar changes and go back to what the livery file stores.
        public void UseSavedColours()
        {
            string path = presetName == null ? null : Path.Combine(DirectoryPath, SafeName(presetName) + ".cfg");
            if (path == null || !File.Exists(path)) throw new InvalidOperationException("This livery has no saved file yet.");
            var preset = ConfigNode.Load(path).GetNode("LIVERY_PRESET");
            colors.Clear(); foreach (var color in preset.GetNodes("BASECOLOR")) colors.Add(color.CreateCopy());
            craftReloaded = false; ResetColourMemory(); unsavedWork = true;
            status = colors.Count == 0 ? "The saved livery stores no part colours; Apply leaves the parts as they are." : "Using the livery's saved part colours. Apply to put them on the craft.";
        }

        void OnCraftLoaded(ShipConstruct ship, KSP.UI.Screens.CraftBrowserDialog.LoadType type)
        {
            if (ownReload) return; // the painter's own rebuild resets the memory once it has settled
            craftReloaded = true; ResetColourMemory();
        }
        void OnShipModified(ShipConstruct ship) { if (!ownReload) NoteColours(); }
    }
}
