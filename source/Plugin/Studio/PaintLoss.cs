using System;
using System.Collections.Generic;

namespace LiveryStudio
{
    // Why paint on a scan cell will not reach the craft. Higher values win when layers disagree.
    public enum LossReason : byte { None, OffCraft, OtherSide, Blocked }

    public sealed class LossRegion
    {
        public LossReason Reason;
        public readonly List<int> Cells = new List<int>();
    }

    // Groups lost cells of one view into areas worth reporting.
    public static class PaintLoss
    {
        public const int MinCore = 6, MinCoreRim = 24, MinOff = 12;
        public const float OffShare = .9f;

        // art: cells with paint. lost: the reason per painted cell, None where it lands.
        public static List<LossRegion> Regions(int size, bool[] art, byte[] lost)
        {
            var result = new List<LossRegion>(); var seen = new bool[lost.Length]; var queue = new Queue<int>();
            var offAllowed = WholeElementsOff(size, art, lost);
            for (int start = 0; start < lost.Length; start++)
            {
                if (seen[start] || lost[start] == 0) continue;
                var region = new LossRegion { Reason = (LossReason)lost[start] }; int core = 0;
                seen[start] = true; queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int c = queue.Dequeue(), x = c % size, y = c / size; region.Cells.Add(c);
                    if (x > 0 && x < size - 1 && y > 0 && y < size - 1 && lost[c - 1] != 0 && lost[c + 1] != 0 && lost[c - size] != 0 && lost[c + size] != 0) core++;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= size || ny >= size) continue;
                        int n = ny * size + nx; if (!seen[n] && lost[n] == lost[start]) { seen[n] = true; queue.Enqueue(n); }
                    }
                }
                // outline fringes and panel lines are only a cell or two wide, so they have no core
                bool keep;
                if (region.Reason == LossReason.OffCraft) keep = region.Cells.Count >= MinOff && offAllowed[region.Cells[0]];
                else keep = core >= (region.Reason == LossReason.OtherSide ? MinCoreRim : MinCore);
                if (keep) result.Add(region);
            }
            result.Sort((a, b) => b.Cells.Count.CompareTo(a.Cells.Count));
            return result;
        }

        // Paint running past the outline is normal; it matters only when nearly a whole painted shape is off the craft.
        static bool[] WholeElementsOff(int size, bool[] art, byte[] lost)
        {
            var result = new bool[art.Length]; var seen = new bool[art.Length]; var queue = new Queue<int>(); var cells = new List<int>();
            for (int start = 0; start < art.Length; start++)
            {
                if (seen[start] || !art[start]) continue;
                cells.Clear(); int off = 0; seen[start] = true; queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int c = queue.Dequeue(), x = c % size, y = c / size; cells.Add(c); if (lost[c] == (byte)LossReason.OffCraft) off++;
                    if (x > 0) Visit(c - 1, art, seen, queue); if (x < size - 1) Visit(c + 1, art, seen, queue);
                    if (y > 0) Visit(c - size, art, seen, queue); if (y < size - 1) Visit(c + size, art, seen, queue);
                }
                if (off >= cells.Count * OffShare) foreach (var c in cells) result[c] = true;
            }
            return result;
        }
        static void Visit(int n, bool[] art, bool[] seen, Queue<int> queue) { if (!seen[n] && art[n]) { seen[n] = true; queue.Enqueue(n); } }

        public static string Short(LossReason reason)
        {
            return reason == LossReason.Blocked ? "part takes no paint" : reason == LossReason.OtherSide ? "faces another view" : "off the aircraft";
        }

        public static string Explain(LossReason reason, string part, string otherView)
        {
            switch (reason)
            {
                case LossReason.Blocked: return part == null ? "Apply never paints landing gear, weapons, rails or flight computers."
                    : "\"" + part + "\" is not one of the parts this livery paints, so Apply leaves it as it is.";
                case LossReason.OtherSide: return "This surface belongs to the " + otherView + " view, which has no paint here. Paint this spot from the " + otherView + " view.";
                default: return "This paint does not touch the aircraft, so it will not appear.";
            }
        }
    }
}
