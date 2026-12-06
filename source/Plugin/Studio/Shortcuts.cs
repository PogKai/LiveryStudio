using System.Collections.Generic;

namespace LiveryStudio
{
    public enum Command
    {
        None, Move, Brush, Eraser, Fill, Gradient, Eyedropper, Shape, Line, Text, Image, Stamp, Mask,
        SwapColours, SizeDown, SizeUp, Undo, Redo, Copy, Cut, Paste, Duplicate, Delete, NudgeLeft, NudgeRight, NudgeUp, NudgeDown,
        Cancel, Open, Save, SaveAs, Frame, ViewTop, ViewSide, ViewThreeQuarter, ViewUnder, Help, FreeShape, Confirm, ViewLeft, Crop, UiLarger, UiSmaller, UiReset, SymmetryNext, SymmetryPrevious
    }

    // One table for the keys, the tooltips and the help window. Key names are Unity KeyCode names.
    public static class Shortcuts
    {
        public struct Binding
        {
            public string Key; public bool Ctrl, Shift; public Command Command; public string Label;
            public Binding(Command command, string key, string label, bool ctrl = false, bool shift = false) { Command = command; Key = key; Label = label; Ctrl = ctrl; Shift = shift; }
            public string Display
            {
                get
                {
                    string k = Key == "LeftBracket" ? "[" : Key == "RightBracket" ? "]" : Key.StartsWith("Alpha") ? Key.Substring(5) : Key == "LeftArrow" ? "Left" : Key == "RightArrow" ? "Right" : Key == "UpArrow" ? "Up" : Key == "DownArrow" ? "Down" : Key == "Escape" ? "Esc" : Key == "Equals" ? "+" : Key == "Minus" ? "-" : Key == "KeypadPlus" ? "Num +" : Key == "KeypadMinus" ? "Num -" : Key == "Delete" ? "Del" : Key;
                    return (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + k;
                }
            }
        }

        public static readonly Binding[] All =
        {
            new Binding(Command.Move, "V", "Move / select"), new Binding(Command.Brush, "B", "Brush"), new Binding(Command.Eraser, "E", "Eraser"),
            new Binding(Command.Fill, "G", "Fill"), new Binding(Command.Gradient, "G", "Gradient", false, true), new Binding(Command.Eyedropper, "I", "Eyedropper"),
            new Binding(Command.Shape, "U", "Shape"), new Binding(Command.Line, "U", "Line", false, true), new Binding(Command.Text, "T", "Text"),
            new Binding(Command.Image, "P", "Image"), new Binding(Command.Stamp, "P", "Stamp", false, true), new Binding(Command.Mask, "K", "Mask"),
            new Binding(Command.SwapColours, "Z", "Swap colours"), new Binding(Command.SymmetryNext, "X", "Next symmetry setting"), new Binding(Command.SymmetryPrevious, "X", "Previous symmetry setting", false, true), new Binding(Command.SizeDown, "LeftBracket", "Smaller brush"), new Binding(Command.SizeUp, "RightBracket", "Larger brush"),
            new Binding(Command.Undo, "Z", "Undo", true), new Binding(Command.Redo, "Y", "Redo", true), new Binding(Command.Redo, "Z", "Redo", true, true),
            new Binding(Command.Copy, "C", "Copy object", true), new Binding(Command.Cut, "X", "Cut object", true), new Binding(Command.Paste, "V", "Paste object", true), new Binding(Command.Duplicate, "D", "Duplicate object", true),
            new Binding(Command.Delete, "Delete", "Delete object"), new Binding(Command.Delete, "Backspace", "Delete object"),
            new Binding(Command.NudgeLeft, "LeftArrow", "Nudge (Shift: further)"), new Binding(Command.NudgeRight, "RightArrow", "Nudge"), new Binding(Command.NudgeUp, "UpArrow", "Nudge"), new Binding(Command.NudgeDown, "DownArrow", "Nudge"),
            new Binding(Command.Cancel, "Escape", "Cancel drag / close menu"), new Binding(Command.Open, "O", "Open livery", true), new Binding(Command.Save, "S", "Save livery", true), new Binding(Command.SaveAs, "S", "Save as", true, true),
            new Binding(Command.Frame, "F", "Frame aircraft"), new Binding(Command.ViewTop, "Alpha1", "Top view"), new Binding(Command.ViewLeft, "Alpha2", "Left side view"),
            new Binding(Command.ViewSide, "Alpha3", "Right side view"), new Binding(Command.ViewThreeQuarter, "Alpha4", "3/4 view"), new Binding(Command.ViewUnder, "Alpha5", "Under view"),
            new Binding(Command.Help, "F1", "Shortcut list"),
            new Binding(Command.FreeShape, "L", "Free-form shape"), new Binding(Command.Confirm, "Return", "Finish shape / corner editing"),
            new Binding(Command.Crop, "C", "Crop mode"),
            new Binding(Command.UiLarger, "Equals", "Larger interface (or Ctrl+wheel)", true), new Binding(Command.UiLarger, "KeypadPlus", "Larger interface", true),
            new Binding(Command.UiSmaller, "Minus", "Smaller interface (or Ctrl+wheel)", true), new Binding(Command.UiSmaller, "KeypadMinus", "Smaller interface", true),
            new Binding(Command.UiReset, "Alpha0", "Interface at 100 %", true)
        };

        static bool IsNudge(Command c) { return c >= Command.NudgeLeft && c <= Command.NudgeDown; }

        public static Command Find(string key, bool ctrl, bool shift)
        {
            foreach (var b in All) if (b.Key == key && b.Ctrl == ctrl && (b.Shift == shift || (shift && IsNudge(b.Command)))) return b.Command;
            return Command.None;
        }
        public static string For(Command command) { foreach (var b in All) if (b.Command == command) return b.Display; return ""; }
        public static string Tip(string name, Command command) { string k = For(command); return k.Length == 0 ? name : name + "  (" + k + ")"; }

        public static List<string> Duplicates()
        {
            var seen = new HashSet<string>(); var result = new List<string>();
            foreach (var b in All) if (!seen.Add(b.Display)) result.Add(b.Display);
            return result;
        }
    }
}
