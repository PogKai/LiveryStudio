namespace LiveryStudio
{
    // Version of the paint records in a part's paint module; no value means the first format.
    public static class PaintFormat
    {
        public const string Key = "paintFormat", Current = "1";
        public const string Newer = "This craft's paint was saved by a newer Livery Studio. Update the mod to see it; it is kept as it is.";

        public static bool Reads(ConfigNode module) { string v = module.GetValue(Key); return v == null || v.Trim() == Current; }

        // Copies a held module back, leaving what the game has already written.
        public static void Keep(ConfigNode held, ConfigNode into)
        {
            foreach (ConfigNode.Value v in held.values) if (!into.HasValue(v.name)) into.AddValue(v.name, v.value);
            foreach (ConfigNode child in held.nodes)
                if (child.name != "EVENTS" && child.name != "ACTIONS" && child.name != "UPGRADESAPPLIED") into.AddNode(child.CreateCopy());
        }
    }
}
