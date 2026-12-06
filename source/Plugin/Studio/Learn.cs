namespace LiveryStudio
{
    // Words for the guide, tool tips panel and tooltips, plus the layer reorder rule. No Unity types.
    public static class Learn
    {
        public struct Line { public Icon Icon; public string Text; public Line(Icon icon, string text) { Icon = icon; Text = text; } }
        public struct Page { public string Title; public Line[] Lines; public Page(string title, params Line[] lines) { Title = title; Lines = lines; } }

        public static readonly Page[] Guide =
        {
            new Page("Welcome to Livery Studio",
                new Line(Icon.Brush, "Tools are on the left. The bar above the aircraft holds settings for the tool you pick."),
                new Line(Icon.Frame, "Right-drag turns the view, middle-drag moves it and the wheel zooms. F brings the aircraft back."),
                new Line(Icon.Undo, "Anything you do on the aircraft can be undone with Ctrl+Z."),
                new Line(Icon.Eye, "Hover over any button to see what it does and its key.")),
            new Page("Painting",
                new Line(Icon.Brush, "Brush and eraser: drag to paint, [ ] to resize. Shift+click joins a straight line."),
                new Line(Icon.Fill, "Fill an area, a whole part or the whole aircraft, or drag a gradient."),
                new Line(Icon.Eyedropper, "Eyedropper takes a colour from the paint."),
                new Line(Icon.Mirror, "Mirror paints both sides at once. Turn it off for one side only.")),
            new Page("Shapes, text and pictures",
                new Line(Icon.Shapes, "Pick a shape, text or image, then click the aircraft to place it."),
                new Line(Icon.Move, "Drag it to move. White squares resize, the green dot rotates."),
                new Line(Icon.Lock, "Shift flips Keep proportions. Alt resizes from the centre. Arrow keys nudge."),
                new Line(Icon.FreeShape, "Free-form: click each corner. Edit points reshapes any shape, such as into a trapezoid.")),
            new Page("Layers and your existing livery",
                new Line(Icon.NewLayer, "Add paint layers; link some to move them together. Drag object rows to reorder."),
                new Line(Icon.Move, "Under Loaded livery, select any named layer to move, resize or turn it."),
                new Line(Icon.Eraser, "To erase imported paint, select its layer and choose Convert to paint."),
                new Line(Icon.Mask, "Mask keeps paint off a surface, such as an intake cone.")),
            new Page("Saving and using your livery",
                new Line(Icon.Duplicate, "File > Save livery keeps your work. The studio asks before replacing a saved livery."),
                new Line(Icon.Bake, "Apply to craft puts the paint on the aircraft. Then save the craft in the editor."),
                new Line(Icon.Undo, "Craft > Undo last apply restores the aircraft from before."),
                new Line(Icon.Text, "Something wrong? Help > Write diagnostic report to KSP.log, then report it on GitHub.")),
        };

        // What each tool button does, shown in its tooltip after the key.
        public static string About(Command tool)
        {
            switch (tool)
            {
                case Command.Move: return "select, move and resize objects";
                case Command.Brush: return "paint by dragging";
                case Command.Eraser: return "remove your brush paint";
                case Command.Line: return "draw straight or connected lines";
                case Command.Fill: return "fill an area, part or aircraft, or add a gradient";
                case Command.Eyedropper: return "take a colour from the paint";
                case Command.Shape: return "place shapes or draw your own";
                case Command.Text: return "place lettering and numbers";
                case Command.Image: return "place or stamp a picture";
                case Command.Mask: return "keep paint off a surface";
                default: return "";
            }
        }

        // A layer list shows the top object first. Moving the row at list index 'from' into the gap above display row
        // 'gap' (0..count) gives the object this new list index (0 = bottom).
        public static int Reordered(int count, int from, int gap)
        {
            int shown = count - 1 - from, target = gap > shown ? gap - 1 : gap;
            target = target < 0 ? 0 : target > count - 1 ? count - 1 : target;
            return count - 1 - target;
        }
    }
}
