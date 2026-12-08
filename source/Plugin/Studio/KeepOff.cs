using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // The keep-off mask: places no paint shows, studio or loaded livery, on screen or on Apply.
    public sealed partial class Paint3D
    {
        enum MaskMode { Wand, Magic, Brush, Erase, Polygon, Piece, Mesh }
        MaskMode lastAreaMask = MaskMode.Wand, lastSurfaceMask = MaskMode.Piece;
        float magicRange = 60; // how far from the starting colour the magic brush still takes
        Color32 magicColour; bool magicReady;
        MaskMode maskMode = MaskMode.Wand;
        bool maskAlwaysShown, maskWasShown;
        readonly bool[][] keepOff = new bool[4][];
        Step lastWand;
        bool glassMaskDone; // the automatic canopy mask was added once for this livery
        static readonly bool[] NoMask = new bool[0]; // in an undo step: the view had no mask

        bool HasMask { get { for (int v = 0; v < 4; v++) if (keepOff[v] != null && System.Array.IndexOf(keepOff[v], true) >= 0) return true; return false; } }
        bool MaskShown { get { return tool == Tool.Protect || maskAlwaysShown; } }
        bool WandActive { get { return tool == Tool.Protect && maskMode == MaskMode.Wand; } }
        bool MaskPainting { get { return tool == Tool.Protect && (maskMode <= MaskMode.Erase); } }

        // Where masked, the display shows the bare part.
        void HideMasked(int v, Color32[] shown, byte[] materials, int x0, int y0, int x1, int y1)
        {
            var mask = keepOff[v]; if (mask == null) return;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * cw[v] + x;
                    if (!mask[i]) continue;
                    shown[i] = default(Color32); materials[i] = 0;
                }
        }

        bool[] MaskToChange(int v)
        {
            maskSerial++;
            if (stroke != null && !stroke.keep.ContainsKey(v)) stroke.keep[v] = keepOff[v] == null ? NoMask : (bool[])keepOff[v].Clone();
            return keepOff[v] ?? (keepOff[v] = new bool[cw[v] * ch[v]]);
        }

        Step SwapMask(Step step, Step inverse)
        {
            if (step.keep.Count > 0) maskSerial++;
            foreach (var kv in step.keep)
            {
                int v = kv.Key;
                inverse.keep[v] = keepOff[v] == null ? NoMask : keepOff[v];
                keepOff[v] = kv.Value.Length == 0 ? null : kv.Value;
                MarkAll(v);
            }
            return inverse;
        }

        // ---------- tools ----------
        void MaskApply(Pick p, List<Pick> copies, bool first)
        {
            if (maskMode == MaskMode.Wand) { if (first) MaskWand(p, copies); return; }
            bool block = maskMode != MaskMode.Erase;
            if (maskMode == MaskMode.Magic)
            {
                if (first) PickMagicColour(p);
                if (!magicReady) return;
            }
            MaskDab(p, block);
            foreach (var copy in copies) MaskDab(copy, block);
        }

        // The colour under the pointer when the stroke starts is the only one the magic brush takes until it ends.
        void PickMagicColour(Pick p)
        {
            magicReady = false;
            if (Buried(p)) return;
            EnsureFillViews();
            var view = fillViews[p.view];
            int at = PixelAt(p, cw[p.view], ch[p.view]);
            if (view.Look == null || owner[p.view][at] == 0) { status = "The magic brush can't see this surface's colour. Use Brush here."; return; }
            magicColour = SurfaceFill.Typical(view, at); magicReady = true;
        }

        // A ball on the surface, not a disc on one canvas: it follows the surface from view to view, and never reaches
        // a surface further than the brush from where the pointer is.
        void MaskDab(Pick p, bool block)
        {
            if (Buried(p)) return;
            float radius = Mathf.Max(.006f, size * .5f);
            int pointed = SurfaceFill.Pack(p.normal.normalized);
            for (int v = 0; v < 4; v++)
            {
                if (!block && keepOff[v] == null) continue;
                int W = cw[v], H = ch[v];
                var uv = UV(frames[v], p.point);
                float reach = radius * W / frames[v].width + 1;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(uv.x * W - reach)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(uv.x * W + reach));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(uv.y * H - reach)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(uv.y * H + reach));
                bool[] mask = null;
                bool magic = maskMode == MaskMode.Magic;
                var look = magic ? fillViews[v].Look : null;
                if (magic && look == null) continue;
                var taken = magic ? new List<int>() : null;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = y * W + x;
                        // the facing test keeps the brush off the far side of thin wings
                        if (owner[v][i] == 0 || (PixelWorld(v, x, y) - p.point).sqrMagnitude > radius * radius || SurfaceFill.Cosine(facet[v][i], pointed) < .2f) continue;
                        if (magic) { if (!SurfaceFill.SameColour(look[i], magicColour, (int)magicRange)) continue; taken.Add(i); }
                        if (mask == null) mask = MaskToChange(v);
                        mask[i] = block;
                    }
                // one pixel into the blurred rim, so no bare hairline is left along the colour's edge
                if (magic && mask != null)
                    foreach (int i in taken)
                        foreach (int n in new[] { i - 1, i + 1, i - W, i + W })
                            if (n >= 0 && n < mask.Length && owner[v][n] == owner[v][i] && fillViews[v].Edges[n] > 20) mask[n] = true;
                if (mask != null) Mark(v, Mathf.Max(0, x0 - 1), Mathf.Max(0, y0 - 1), Mathf.Min(W - 1, x1 + 1), Mathf.Min(H - 1, y1 + 1));
            }
        }

        // Views paint from one direction each. A surface with another above it in its view shares that one's pixels, so
        // an edit made there would land on the surface above.
        bool ProjectionCovered(Pick p)
        {
            int v = p.view, W = cw[v];
            int at = PixelAt(p, W, ch[v]), x = at % W, y = at / W;
            float pickedDepth = Depth(frames[v], p.point);
            // a neighbour at the pointer's depth counts, so steep surfaces and edges don't read as buried
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= W || ny >= ch[v]) continue;
                    if (owner[v][ny * W + nx] != 0 && depth[v][ny * W + nx] - pickedDepth < StackGap) return false;
                }
            return true;
        }

        bool Buried(Pick p)
        {
            if (!ProjectionCovered(p)) return false;
            status = "This spot lies under another surface in the same view and shares its paint, so it can't be changed on its own.";
            return true;
        }

        // Click an open section to mask it, or a masked patch to clear it. Shift joins the last wand click.
        void MaskWand(Pick p, List<Pick> copies)
        {
            if (Buried(p)) return;
            var previewed = PreviewedSections(p);
            bool join = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && lastWand != null && undo.Count > 0 && undo[undo.Count - 1] == lastWand;
            if (join) { undo.RemoveAt(undo.Count - 1); stroke = lastWand; }
            ClearFillPreview();
            var targets = new List<Pick>(copies); targets.Insert(0, p);
            bool clear = Masked(p);
            int changed = 0;
            var sections = !clear && previewed != null ? previewed : new List<SurfaceFill.Region>();
            if (clear || previewed == null)
                foreach (var target in targets)
                {
                    if (Buried(target)) continue;
                    var found = clear ? MaskedPatch(target) : SectionAt(target, true);
                    if (found != null) sections.Add(found);
                }
            foreach (var section in sections)
            {

                if (section == null) continue;
                for (int v = 0; v < 4; v++)
                {
                    var picked = section.Mask[v]; if (picked == null) continue;
                    if (clear && keepOff[v] == null) continue;
                    var mask = MaskToChange(v);
                    var box = section.Box[v];
                    for (int y = box[1]; y <= box[3]; y++) for (int x = box[0]; x <= box[2]; x++)
                    {
                        int i = y * cw[v] + x;
                        if (picked[i] && mask[i] == clear) { mask[i] = !clear; changed++; }
                    }
                    Mark(v, box[0], box[1], box[2], box[3]);
                }
            }
            lastWand = stroke;
            status = clear ? "Unmasked that area." : "Masked that section: paint and pictures stay off it. Click it again to clear it.";
            var seen = fillViews == null || fillViews[p.view].Look == null ? "?" : fillViews[p.view].Look[PixelAt(p, cw[p.view], ch[p.view])].ToString();
            Debug.Log("[Studio] mask wand " + (clear ? "cleared " : "masked ") + changed + " px on " + p.clone.part.partInfo.title + ", detail " + fillDetail.ToString("F2") +
                (fillAuto ? " auto, choice " + (sectionShown + 1) + " of " + sectionChoices : " by slider") + ", view " + p.view + " pixel " + PixelAt(p, cw[p.view], ch[p.view]) + " colour " + seen);
        }

        static int PixelAt(Pick p, int w, int h)
        {
            return Mathf.Clamp((int)(p.uv.y * h), 0, h - 1) * w + Mathf.Clamp((int)(p.uv.x * w), 0, w - 1);
        }
        // Apply-time test for loaded livery: frame (u,v) of a view to this view's mask; null when it has none.
        public Func<float, float, bool> MaskCut(int v, LiveryFrame frame)
        {
            var mask = keepOff[v]; if (mask == null || System.Array.IndexOf(mask, true) < 0) return null;
            var f = frames[v]; int w = cw[v], h = ch[v];
            return (u, t) =>
            {
                var uv = UV(f, frame.Point(u, t));
                if (uv.x < 0 || uv.x >= 1 || uv.y < 0 || uv.y >= 1) return false;
                return mask[Mathf.Clamp((int)(uv.y * h), 0, h - 1) * w + Mathf.Clamp((int)(uv.x * w), 0, w - 1)];
            };
        }
        bool Masked(Pick p) { var mask = keepOff[p.view]; return mask != null && mask[PixelAt(p, cw[p.view], ch[p.view])]; }

        // The masked patch under a pick, however it was made.
        SurfaceFill.Region MaskedPatch(Pick p)
        {
            if (!Masked(p)) return null;
            EnsureFillViews();
            var views = new SurfaceFill.View[4];
            for (int v = 0; v < 4; v++)
            {
                var all = fillViews[v];
                var marks = new Color32[all.Owner.Length];
                if (keepOff[v] != null) for (int i = 0; i < marks.Length; i++) if (keepOff[v][i]) marks[i].a = 255;
                views[v] = new SurfaceFill.View { Width = all.Width, Height = all.Height, Owner = all.Owner, Facing = all.Facing, Depth = all.Depth, Paint = marks };
            }
            var rules = new SurfaceFill.Rules { EdgeLimit = 255, PaintTolerance = 0, CreaseCosine = -2, DepthStep = float.MaxValue };
            int id = p.clone.partId, at = PixelAt(p, cw[p.view], ch[p.view]);
            if (owner[p.view][at] != id) return null;
            return SurfaceFill.Grow(views, p.view, at, rules, (view, i, offer) => OtherViews(id, view, i, offer));
        }

        void InvertMask()
        {
            ClearFillPreview();
            BeginStroke();
            for (int v = 0; v < 4; v++)
            {
                var mask = MaskToChange(v);
                for (int i = 0; i < mask.Length; i++) if (owner[v][i] != 0) mask[i] = !mask[i];
                MarkAll(v);
            }
            EndStroke();
            status = "Mask inverted: paint now shows only where it was masked before.";
        }

        void ClearMask()
        {
            if (keepOff[0] == null && keepOff[1] == null && keepOff[2] == null && keepOff[3] == null) return;
            ClearFillPreview();
            BeginStroke();
            for (int v = 0; v < 4; v++) { if (keepOff[v] == null) continue; MaskToChange(v); keepOff[v] = null; MarkAll(v); }
            EndStroke();
            status = "Mask cleared. Everything under it shows again.";
        }

        // The tint is part of the display only, so it appears and goes with the setting.
        void UpdateMaskDisplay()
        {
            if (maskWasShown == MaskShown) return;
            maskWasShown = MaskShown;
            foreach (var clone in cloneOrder) if (clone.excluded != null) clone.excluded.enabled = MaskShown;
            for (int v = 0; v < 4; v++) if (keepOff[v] != null) MarkAll(v);
        }

        void ShowMaskNow() { UpdateMaskDisplay(); for (int v = 0; v < 4; v++) Flush(v, false); }

        static Color32 MaskTint(Color32 c, int x, int y)
        {
            bool stripe = ((x + y) >> 3 & 1) == 0;
            var tint = new Color32(235, 50, 80, 255);
            float a = stripe ? .62f : .34f, ca = c.a / 255f;
            return new Color32((byte)(c.r * ca * (1 - a) + tint.r * (ca > 0 ? a : 1)), (byte)(c.g * ca * (1 - a) + tint.g * (ca > 0 ? a : 1)),
                (byte)(c.b * ca * (1 - a) + tint.b * (ca > 0 ? a : 1)), (byte)Mathf.Max(c.a, a * 255));
        }

        // ---------- saving ----------
        void SaveMask(ConfigNode parent)
        {
            if (separateStacked) parent.AddValue("separateStacked", true);
            parent.AddValue("glassMasked", glassMaskDone);
            for (int v = 0; v < 4; v++)
            {
                var mask = keepOff[v];
                if (mask == null || System.Array.IndexOf(mask, true) < 0) continue;
                var f = frames[v]; var n = parent.AddNode("KEEPOFF");
                n.AddValue("view", v); n.AddValue("width", cw[v]); n.AddValue("height", ch[v]);
                n.AddValue("frame", ConfigNode.WriteVector(new Vector4(Vector3.Dot(f.centre, f.right), Vector3.Dot(f.centre, f.up), f.width, f.height)));
                n.AddValue("bits", KeepOffData.Write(mask));
            }
        }

        void LoadMask(ConfigNode parent)
        {
            separateStacked = B(parent, "separateStacked", false);
            glassMaskDone = B(parent, "glassMasked", false); maskSerial++;
            foreach (var n in parent.GetNodes("KEEPOFF"))
            {
                int v = (int)F(n, "view", -1), w = (int)F(n, "width", 0), h = (int)F(n, "height", 0);
                if (v < 0 || v > 3 || w < 1 || h < 1 || (long)w * h > 8192L * 8192 || !n.HasValue("bits") || !n.HasValue("frame")) continue;
                var saved = KeepOffData.Read(n.GetValue("bits"), w * h);
                if (saved == null) { Debug.LogWarning("[Studio] the keep-off mask of view " + v + " couldn't be read"); continue; }
                var was = ConfigNode.ParseVector4(n.GetValue("frame")); var f = frames[v];
                float x = Vector3.Dot(f.centre, f.right), y = Vector3.Dot(f.centre, f.up);
                bool same = w == cw[v] && h == ch[v] && Mathf.Abs(was.x - x) < .002f && Mathf.Abs(was.y - y) < .002f && Mathf.Abs(was.z - f.width) < .002f && Mathf.Abs(was.w - f.height) < .002f;
                keepOff[v] = same ? saved : KeepOffData.Reframe(saved, w, h, was.x, was.y, was.z, was.w, cw[v], ch[v], x, y, f.width, f.height);
            }
        }
    }
}
