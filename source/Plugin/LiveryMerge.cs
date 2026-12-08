using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Folds every painter decal of a craft into one ModuleLiveryMaster on the root part, and back. Both directions keep each piece's parent, local transform,
    // size, depth, order, material and picture, so the render is identical. Crafts from 1.0.1 and older hold it on a separate part, LegacyPartName.
    public static class LiveryMerge
    {
        public const string LegacyPartName = "liverystudio-paint", MasterModule = "ModuleLiveryMaster";
        // Temporary separate pieces used while merging; they never reach a saved craft.
        public const string PieceName = "liverystudio-piece", PieceModule = "ModuleLiveryPiece";
        const uint BaseId = 3100000000;

        // True for the painter's own parts, which are never paint targets.
        public static bool IsLiveryPart(Part part)
        {
            if (part == null || part.partInfo == null) return false;
            // Decal parts of the separate Conformal Decals mod are left alone: never painted, never used.
            return part.partInfo.name == LegacyPartName || part.partInfo.name.StartsWith("conformaldecals-");
        }

        static bool IsLegacy(ConfigNode part) { string id = part.GetValue("part"); return id != null && id.StartsWith(LegacyPartName + "_"); }

        static ConfigNode Module(ConfigNode part, string name) { foreach (var m in part.GetNodes("MODULE")) if (m.GetValue("name") == name) return m; return null; }
        static string Or(string value, string fallback) { return string.IsNullOrEmpty(value) ? fallback : value; }

        public static void Count(IList<Part> parts, out int decals, out int holders, out int pieces)
        {
            decals = holders = pieces = 0;
            foreach (var part in parts)
            {
                if (part == null) continue;
                if (part.partInfo != null && part.partInfo.name == PieceName) decals++;
                var master = part.GetComponent<ModuleLiveryMaster>(); if (master != null && master.Holds) { holders++; pieces += master.PieceCount; }
            }
        }

        // Returns the number of decals folded into the root part's paint module (0 when there was nothing to merge).
        public static int Merge(ConfigNode craft)
        {
            Expand(craft);
            var parts = craft.GetNodes("PART"); if (parts.Length == 0) return 0;
            var byId = new Dictionary<string, ConfigNode>(); foreach (var p in parts) byId[p.GetValue("part")] = p;
            var decals = new List<ConfigNode>();
            foreach (var p in parts)
            {
                string id = p.GetValue("part"); if (id == null || !id.StartsWith(PieceName)) continue;
                var m = Module(p, PieceModule); if (m != null && !string.IsNullOrEmpty(m.GetValue("liveryLayer"))) decals.Add(p);
            }
            if (decals.Count == 0) return 0;
            ConfigNode root = parts[0];
            var module = new ConfigNode("MODULE"); module.AddValue("name", MasterModule); module.AddValue("isEnabled", "True");
            module.AddValue(PaintFormat.Key, PaintFormat.Current);
            var removed = new HashSet<string>(); int merged = 0;
            foreach (var d in decals)
            {
                var m = Module(d, PieceModule); string[] srf = (d.GetValue("srfN") ?? "").Split(','); if (srf.Length < 2) continue;
                ConfigNode parent; if (!byId.TryGetValue(srf[1], out parent)) continue;
                var piece = module.AddNode("PIECE");
                piece.AddValue("parent", srf[1]); piece.AddValue("parentPid", Or(parent.GetValue("persistentId"), "0")); piece.AddValue("pos", d.GetValue("attPos0")); piece.AddValue("rot", d.GetValue("attRot0"));
                piece.AddValue("scale", Or(m.GetValue("scale"), "1")); piece.AddValue("depth", Or(m.GetValue("depth"), ".1")); piece.AddValue("opacity", Or(m.GetValue("opacity"), "1")); piece.AddValue("cutoff", Or(m.GetValue("cutoff"), "0")); piece.AddValue("wear", Or(m.GetValue("wear"), "0"));
                piece.AddValue("order", Or(m.GetValue("liveryOrder"), "-1")); piece.AddValue("layer", m.GetValue("liveryLayer")); piece.AddValue("preset", m.GetValue("liveryPreset") ?? ""); piece.AddValue("element", m.GetValue("liveryElement") ?? ""); piece.AddValue("hide", m.GetValue("liveryHide") ?? "");
                piece.AddValue("fullSkin", Or(m.GetValue("liveryFullSkin"), "False"));
                piece.AddValue("spec", Or(m.GetValue("matSpec"), "-1")); piece.AddValue("gloss", Or(m.GetValue("matGloss"), "0.5")); piece.AddValue("metal", Or(m.GetValue("matMetal"), "0")); piece.AddValue("tint", Or(m.GetValue("matTint"), "1,1,1"));
                piece.AddValue("data", m.GetValue("drawData")); removed.Add(d.GetValue("part")); merged++;
            }
            if (merged == 0) return 0;
            foreach (var d in decals) if (removed.Contains(d.GetValue("part"))) craft.RemoveNode(d);
            StripLinks(craft, removed);
            root.AddNode(module);
            return merged;
        }

        // Takes all stored paint off a craft: paint parts and paint modules. Adds the removed part ids to removed.
        public static void RemovePaint(ConfigNode craft, HashSet<string> removed)
        {
            foreach (var p in craft.GetNodes("PART"))
            {
                if (IsLegacy(p)) { removed.Add(p.GetValue("part")); craft.RemoveNode(p); continue; }
                ConfigNode m; while ((m = Module(p, MasterModule)) != null) p.RemoveNode(m);
            }
        }

        // Moves paint from 1.0.1-style paint parts onto the part each was attached to and removes those parts. Returns how many moved.
        public static int Migrate(ConfigNode craft)
        {
            var parts = craft.GetNodes("PART"); if (parts.Length == 0) return 0;
            var byId = new Dictionary<string, ConfigNode>(); foreach (var p in parts) { string id = p.GetValue("part"); if (id != null) byId[id] = p; }
            var removed = new HashSet<string>();
            foreach (var legacy in parts)
            {
                if (!IsLegacy(legacy)) continue;
                string[] srf = (legacy.GetValue("srfN") ?? "").Split(','); ConfigNode host = null;
                if (srf.Length > 1) byId.TryGetValue(srf[1].Trim(), out host);
                if (host == null || IsLegacy(host)) host = parts[0];
                if (IsLegacy(host) || !Adopt(host, Module(legacy, MasterModule))) continue;
                removed.Add(legacy.GetValue("part")); craft.RemoveNode(legacy);
            }
            StripLinks(craft, removed);
            return removed.Count;
        }

        // The same for a saved vessel, whose parts refer to each other by list index.
        public static int MigrateVessel(ConfigNode vessel)
        {
            int moved = 0; var kept = new HashSet<ConfigNode>();
            while (true)
            {
                var parts = vessel.GetNodes("PART"); int at = -1;
                for (int i = 0; i < parts.Length; i++) if (parts[i].GetValue("name") == LegacyPartName && !kept.Contains(parts[i])) { at = i; break; }
                if (at < 0) return moved;
                int host = Index(parts[at].GetValue("parent"), parts); if (host < 0) host = Index(vessel.GetValue("root"), parts);
                if (host < 0 || host == at || !Adopt(parts[host], Module(parts[at], MasterModule))) { kept.Add(parts[at]); continue; }
                // parts that hung from the paint part hang from its parent instead
                string above = parts[at].GetValue("parent") ?? "-1";
                foreach (var p in parts) if (p != parts[at] && (p.GetValue("parent") ?? "").Trim() == at.ToString()) p.SetValue("parent", above);
                vessel.RemoveNode(parts[at]); Reindex(vessel, at); moved++;
            }
        }

        // A part index that names a real part other than a paint part, else -1.
        static int Index(string value, ConfigNode[] parts)
        {
            int i; return int.TryParse(value, out i) && i >= 0 && i < parts.Length && parts[i].GetValue("name") != LegacyPartName ? i : -1;
        }

        // Puts a paint module onto a part, joining paint the part already holds. False when either was saved by a newer version.
        static bool Adopt(ConfigNode host, ConfigNode module)
        {
            if (module == null) return true;
            var own = Module(host, MasterModule);
            if (own == null) { host.AddNode(module.CreateCopy()); return true; }
            if (!PaintFormat.Reads(own) || !PaintFormat.Reads(module)) return false;
            if (!own.HasValue(PaintFormat.Key)) own.AddValue(PaintFormat.Key, PaintFormat.Current);
            foreach (var piece in module.GetNodes("PIECE")) own.AddNode(piece.CreateCopy());
            return true;
        }

        // Shifts the part indices of a vessel after the part at gone was removed.
        static void Reindex(ConfigNode vessel, int gone)
        {
            foreach (ConfigNode.Value v in vessel.values) if (v.name == "root") v.value = Shift(v.value, gone);
            foreach (var p in vessel.GetNodes("PART"))
                foreach (ConfigNode.Value v in p.values)
                {
                    if (v.name == "parent" || v.name == "sym") v.value = Shift(v.value, gone);
                    else if (v.name == "srfN" || v.name == "attN")
                    {
                        int comma = v.value.IndexOf(','); if (comma < 0) continue;
                        int end = v.value.IndexOf(',', comma + 1); if (end < 0) end = v.value.Length;
                        v.value = v.value.Substring(0, comma) + ", " + Shift(v.value.Substring(comma + 1, end - comma - 1), gone) + v.value.Substring(end);
                    }
                }
        }

        static string Shift(string index, int gone)
        {
            int i; if (!int.TryParse(index.Trim(), out i)) return index;
            return (i == gone ? -1 : i > gone ? i - 1 : i).ToString();
        }

        static void StripLinks(ConfigNode craft, HashSet<string> ids)
        {
            foreach (var p in craft.GetNodes("PART"))
                for (int i = p.values.Count - 1; i >= 0; i--) if (p.values[i].name == "link" && ids.Contains(p.values[i].value)) p.values.Remove(p.values[i]);
        }

        public static bool HasPaintModule(ConfigNode part) { return Module(part, MasterModule) != null; }
        public static bool IsNewer(ConfigNode part) { var m = Module(part, MasterModule); return m != null && !PaintFormat.Reads(m); }

        // Returns the number of decals recreated from paint modules.
        public static int Expand(ConfigNode craft)
        {
            var parts = craft.GetNodes("PART"); var holders = new List<ConfigNode>();
            foreach (var p in parts) if (HasPaintModule(p) && !IsNewer(p)) holders.Add(p);
            if (holders.Count == 0) return 0;
            var byId = new Dictionary<string, ConfigNode>(); var byPid = new Dictionary<string, ConfigNode>(); var used = new HashSet<string>();
            foreach (var p in parts) { byId[p.GetValue("part")] = p; used.Add(p.GetValue("part")); string pid = p.GetValue("persistentId"); if (pid != null) { byPid[pid] = p; used.Add(pid); } }
            uint next = BaseId; int count = 0; var removed = new HashSet<string>();
            foreach (var master in holders)
            {
                var module = Module(master, MasterModule);
                foreach (var piece in module.GetNodes("PIECE"))
                {
                    ConfigNode parent; if (!byId.TryGetValue(piece.GetValue("parent") ?? "", out parent) && !byPid.TryGetValue(piece.GetValue("parentPid") ?? "", out parent)) continue;
                    string parentId = parent.GetValue("part");
                    do { next += 2; } while (used.Contains(PieceName + "_" + next) || used.Contains((next + 1).ToString()));
                    string partId = PieceName + "_" + next; used.Add(partId); used.Add((next + 1).ToString());
                    Vector3 lp = ConfigNode.ParseVector3(piece.GetValue("pos")); Quaternion lr = ConfigNode.ParseQuaternion(piece.GetValue("rot"));
                    Vector3 pp = ConfigNode.ParseVector3(parent.GetValue("pos")); Quaternion pr = ConfigNode.ParseQuaternion(parent.GetValue("rot"));
                    var node = new ConfigNode("PART");
                    node.AddValue("part", partId); node.AddValue("partName", "Part"); node.AddValue("persistentId", (next + 1).ToString());
                    node.AddValue("pos", ConfigNode.WriteVector(pp + pr * lp)); node.AddValue("attPos", piece.GetValue("pos")); node.AddValue("attPos0", piece.GetValue("pos"));
                    node.AddValue("rot", ConfigNode.WriteQuaternion(pr * lr)); node.AddValue("attRot", "0,0,0,1"); node.AddValue("attRot0", piece.GetValue("rot"));
                    node.AddValue("mir", "1,1,1"); node.AddValue("symMethod", "Mirror"); node.AddValue("istg", "-1"); node.AddValue("dstg", "0"); node.AddValue("sidx", "-1"); node.AddValue("sqor", "-1"); node.AddValue("sepI", "-1"); node.AddValue("attm", "1");
                    node.AddValue("srfN", "srfAttach," + parentId + ",section,0|0|0.1,0|0|-1,0|0|0.1");
                    var m = node.AddNode("MODULE"); m.AddValue("name", PieceModule); m.AddValue("isEnabled", "True"); m.AddValue("drawData", piece.GetValue("data")); m.AddValue("drawWidth", "0"); m.AddValue("drawHeight", "0");
                    m.AddValue("scale", piece.GetValue("scale")); m.AddValue("depth", piece.GetValue("depth")); m.AddValue("opacity", Or(piece.GetValue("opacity"), "1")); m.AddValue("cutoff", Or(piece.GetValue("cutoff"), "0")); m.AddValue("wear", Or(piece.GetValue("wear"), "0")); m.AddValue("projectMultiple", "False");
                    m.AddValue("liveryOrder", Or(piece.GetValue("order"), "-1")); m.AddValue("liveryElement", piece.GetValue("element") ?? ""); m.AddValue("liveryHide", piece.GetValue("hide") ?? ""); m.AddValue("liveryFullSkin", Or(piece.GetValue("fullSkin"), "False")); m.AddValue("liveryLayer", piece.GetValue("layer")); m.AddValue("liveryPreset", piece.GetValue("preset") ?? "");
                    string spec = Or(piece.GetValue("spec"), "-1"); if (spec != "-1") { m.AddValue("matSpec", spec); m.AddValue("matGloss", Or(piece.GetValue("gloss"), "0.5")); m.AddValue("matMetal", Or(piece.GetValue("metal"), "0")); m.AddValue("matTint", Or(piece.GetValue("tint"), "1,1,1")); }
                    parent.AddValue("link", partId); craft.AddNode(node); count++;
                }
            }
            foreach (var master in holders)
                if (IsLegacy(master)) { removed.Add(master.GetValue("part")); craft.RemoveNode(master); } else master.RemoveNode(Module(master, MasterModule));
            StripLinks(craft, removed);
            return count;
        }
    }
}
