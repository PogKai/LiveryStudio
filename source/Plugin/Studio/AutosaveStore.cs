using System;
using System.Collections.Generic;
using System.IO;

namespace LiveryStudio
{
    // Autosave folders: one per unsaved livery, replaced whole so a crash while writing keeps the previous copy.
    public static class AutosaveStore
    {
        public const string FileName = "autosave.cfg";
        public const float IdleSeconds = 3, GapSeconds = 30;
        const string Writing = ".writing", Old = ".old";

        // Waits for a pause after a change, and spaces the writes out.
        public static bool Due(float sinceChange, float sinceSave) { return sinceChange >= IdleSeconds && sinceSave >= GapSeconds; }

        public static string NewSlot(string root, DateTime now)
        {
            string stem = Path.Combine(root, now.ToString("yyyyMMdd-HHmmss")), slot = stem;
            for (int n = 2; Directory.Exists(slot) || Directory.Exists(slot + Writing); n++) slot = stem + "-" + n;
            return slot;
        }

        public static string Begin(string slot)
        {
            string writing = slot + Writing; Delete(writing); Directory.CreateDirectory(writing); return writing;
        }

        public static void Publish(string slot)
        {
            Delete(slot + Old);
            if (Directory.Exists(slot)) Directory.Move(slot, slot + Old);
            Directory.Move(slot + Writing, slot);
            Delete(slot + Old);
        }

        // Removes a slot and its leftovers. Only folders made by NewSlot are touched.
        public static void Remove(string slot) { Delete(slot); Delete(slot + Writing); Delete(slot + Old); }

        static void Delete(string folder) { if (Directory.Exists(folder) && IsSlotName(Path.GetFileName(folder))) Directory.Delete(folder, true); }

        public static bool IsSlotName(string name)
        {
            if (name.EndsWith(Writing)) name = name.Substring(0, name.Length - Writing.Length);
            else if (name.EndsWith(Old)) name = name.Substring(0, name.Length - Old.Length);
            return System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d{8}-\d{6}(-\d+)?$");
        }

        // Complete autosaves other than the one in use, newest first. Finishes a swap that was cut short.
        public static List<string> Leftovers(string root, string inUse)
        {
            var result = new List<string>(); if (!Directory.Exists(root)) return result;
            foreach (var old in Directory.GetDirectories(root, "*" + Old))
            {
                string slot = old.Substring(0, old.Length - Old.Length);
                if (!Directory.Exists(slot)) Directory.Move(old, slot);
            }
            foreach (var folder in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(folder);
                if (!IsSlotName(name) || name.EndsWith(Writing) || name.EndsWith(Old) || !File.Exists(Path.Combine(folder, FileName))) continue;
                if (inUse != null && string.Equals(Path.GetFullPath(folder), Path.GetFullPath(inUse), StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(folder);
            }
            result.Sort((a, b) => File.GetLastWriteTimeUtc(Path.Combine(b, FileName)).CompareTo(File.GetLastWriteTimeUtc(Path.Combine(a, FileName))));
            return result;
        }

        public static void Prune(string root, string inUse, int keep)
        {
            var list = Leftovers(root, inUse); for (int i = keep; i < list.Count; i++) Remove(list[i]);
        }
    }
}
