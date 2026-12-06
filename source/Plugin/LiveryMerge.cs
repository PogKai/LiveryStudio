using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Folds every painter decal of a craft into ONE master part (ModuleLiveryMaster) and back. Both directions keep each piece's parent, local transform,
    // size, depth, order, material and picture, so the render is identical; only the number of parts changes.
    public static class LiveryMerge
    {
        public const string MasterName = "liverystudio-paint";
        // Temporary separate pieces used while merging; they never reach a saved craft.
        public const string PieceName = "liverystudio-piece", PieceModule = "ModuleLiveryPiece";
        const uint BaseId = 3100000000, MasterPid = 3100099999;

        // True for the painter's own parts, which are never paint targets.
        public static bool IsLiveryPart(Part part)
        {
            if (part == null) return false;
            if (part.GetComponent<ModuleLiveryMaster>() != null) return true;
            // Decal parts of the separate Conformal Decals mod are left alone: never painted, never used.
            return part.partInfo != null && part.partInfo.name.StartsWith("conformaldecals-");
        }

        static ConfigNode Module(ConfigNode part, string name) { foreach (var m in part.GetNodes("MODULE")) if (m.GetValue("name") == name) return m; return null; }
        static string Or(string value, string fallback) { return string.IsNullOrEmpty(value) ? fallback : value; }

        public static void Count(IList<Part> parts, out int decals, out int masters, out int pieces)
        {
            decals = masters = pieces = 0;
            foreach (var part in parts)
            {
                if (part == null) continue;
                if (part.partInfo != null && part.partInfo.name == PieceName) decals++;
                var master = part.GetComponent<ModuleLiveryMaster>(); if (master != null) { masters++; pieces += master.PieceCount; }
            }
        }

        // Returns the number of decals folded into the master part (0 when there was nothing to merge).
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
            ConfigNode root = parts[0]; string rootId = root.GetValue("part"), masterId = MasterName + "_" + MasterPid;
            var master = new ConfigNode("PART");
            master.AddValue("part", masterId); master.AddValue("partName", "Part"); master.AddValue("persistentId", MasterPid.ToString());
            master.AddValue("pos", root.GetValue("pos")); master.AddValue("attPos", "0,0,0"); master.AddValue("attPos0", "0,0,0");
            master.AddValue("rot", "0,0,0,1"); master.AddValue("attRot", "0,0,0,1"); master.AddValue("attRot0", "0,0,0,1"); master.AddValue("mir", "1,1,1"); master.AddValue("symMethod", "Mirror");
            master.AddValue("autostrutMode", "Off"); master.AddValue("rigidAttachment", "False"); master.AddValue("istg", "-1"); master.AddValue("resPri", "0"); master.AddValue("dstg", "0"); master.AddValue("sidx", "-1");
            master.AddValue("sqor", "-1"); master.AddValue("sepI", "-1"); master.AddValue("attm", "1"); master.AddValue("sameVesselCollision", "False"); master.AddValue("modCost", "0"); master.AddValue("modMass", "0"); master.AddValue("modSize", "0,0,0");
            master.AddValue("srfN", "srfAttach," + rootId + ",section,0|0|0.100000001,0|0|-1,0|0|0.100000001");
            var module = master.AddNode("MODULE"); module.AddValue("name", "ModuleLiveryMaster"); module.AddValue("isEnabled", "True");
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
            root.AddValue("link", masterId); craft.AddNode(master);
            return merged;
        }

        static void StripLinks(ConfigNode craft, HashSet<string> ids)
        {
            foreach (var p in craft.GetNodes("PART"))
                for (int i = p.values.Count - 1; i >= 0; i--) if (p.values[i].name == "link" && ids.Contains(p.values[i].value)) p.values.Remove(p.values[i]);
        }

        public static bool IsMaster(ConfigNode part) { return Module(part, "ModuleLiveryMaster") != null; }
        public static bool IsNewer(ConfigNode part) { var m = Module(part, "ModuleLiveryMaster"); return m != null && !PaintFormat.Reads(m); }

        // Returns the number of decals recreated from master parts.
        public static int Expand(ConfigNode craft)
        {
            var parts = craft.GetNodes("PART"); var masters = new List<ConfigNode>();
            foreach (var p in parts) if (IsMaster(p) && !IsNewer(p)) masters.Add(p);
            if (masters.Count == 0) return 0;
            var byId = new Dictionary<string, ConfigNode>(); var byPid = new Dictionary<string, ConfigNode>(); var used = new HashSet<string>();
            foreach (var p in parts) { byId[p.GetValue("part")] = p; used.Add(p.GetValue("part")); string pid = p.GetValue("persistentId"); if (pid != null) { byPid[pid] = p; used.Add(pid); } }
            uint next = BaseId; int count = 0; var removed = new HashSet<string>();
            foreach (var master in masters)
            {
                removed.Add(master.GetValue("part")); var module = Module(master, "ModuleLiveryMaster"); if (module == null) continue;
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
            foreach (var master in masters) craft.RemoveNode(master);
            StripLinks(craft, removed);
            return count;
        }
    }
}
