using System;

namespace LiveryStudio
{
    // Studio regions in design units (1080 units tall at 100 % UI size).
    public struct Box2
    {
        public float x, y, w, h;
        public Box2(float x, float y, float w, float h) { this.x = x; this.y = y; this.w = w; this.h = h; }
        public float Right { get { return x + w; } }
        public float Bottom { get { return y + h; } }

        public bool TryViewportPoint(P2 pointer, out P2 point)
        {
            point = default(P2);
            if (w <= 0 || h <= 0 || pointer.x < x || pointer.y < y || pointer.x >= Right || pointer.y >= Bottom) return false;
            point = new P2((pointer.x - x) / w, 1 - (pointer.y - y) / h);
            return true;
        }
    }

    public struct StudioLayout
    {
        public const float TopBar = 38, OptionsBar = 46, ToolStrip = 52, SidePanel = 332, StatusBar = 28, PanelHeader = 28;
        public float Scale, Width, Height;
        public Box2 Top, Options, Tools, Side, View, Status;
        public Box2 Colour, Material, Properties, Layers;

        public static float ScaleFor(float screenW, float screenH, float uiSize)
        {
            // never so large that the layout drops below 1280 x 800 design units
            return Math.Max(.5f, Math.Min(screenH / 1080f * uiSize, Math.Min(screenW / 1280f, screenH / 800f)));
        }

        public static StudioLayout Make(float screenW, float screenH, float uiSize, bool colourOpen, bool materialOpen, bool materialShown = true)
        {
            var l = new StudioLayout(); l.Scale = ScaleFor(screenW, screenH, uiSize); l.Width = screenW / l.Scale; l.Height = screenH / l.Scale;
            float bodyY = TopBar + OptionsBar, bodyH = l.Height - bodyY - StatusBar;
            l.Top = new Box2(0, 0, l.Width, TopBar); l.Options = new Box2(0, TopBar, l.Width, OptionsBar);
            l.Tools = new Box2(0, bodyY, ToolStrip, bodyH); l.Side = new Box2(l.Width - SidePanel, bodyY, SidePanel, bodyH);
            l.View = new Box2(ToolStrip, bodyY, l.Width - ToolStrip - SidePanel, bodyH);
            l.Status = new Box2(0, l.Height - StatusBar, l.Width, StatusBar);
            float colour = colourOpen ? 292 : PanelHeader, material = !materialShown ? 0 : materialOpen ? 210 : PanelHeader;
            float rest = bodyH - colour - material, layers = Math.Max(150, rest * .42f);
            l.Colour = new Box2(l.Side.x, bodyY, SidePanel, colour); l.Material = new Box2(l.Side.x, l.Colour.Bottom, SidePanel, material);
            l.Properties = new Box2(l.Side.x, l.Material.Bottom, SidePanel, Math.Max(PanelHeader, rest - layers));
            l.Layers = new Box2(l.Side.x, l.Properties.Bottom, SidePanel, bodyY + bodyH - l.Properties.Bottom);
            return l;
        }
    }
}
