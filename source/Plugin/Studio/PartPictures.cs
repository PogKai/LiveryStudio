using System;
using System.Collections.Generic;
using UnityEngine;

namespace LiveryStudio
{
    // Parts that take paint on every face need their own copy of the loaded livery.
    public sealed partial class Paint3D
    {
        sealed class PartPicture { public Color32[] Under, Shown, Display; public byte[] Materials, DisplayMaterials; public Texture2D Texture; public readonly List<Clone> Users = new List<Clone>(); }
        readonly List<PartPicture>[] partPictures = { new List<PartPicture>(), new List<PartPicture>(), new List<PartPicture>(), new List<PartPicture>() };
        readonly Dictionary<int, long> pictureHashes = new Dictionary<int, long>();

        void BuildPartPictures(int v, List<LiveryPaintLayer> flat) { foreach (var step in PartPictureSteps(v, flat)) { } }

        // `flat` is the side's loaded layers as drawn; null or empty puts every part back on the shared canvas.
        // Yields after each slow step so opening can spread the work over frames.
        IEnumerable<int> PartPictureSteps(int v, List<LiveryPaintLayer> flat)
        {
            DropPartPictures(v);
            var painter = LiveryPainter.Instance; if (painter == null || flat == null || flat.Count == 0) yield break;
            foreach (var layer in flat) { Identity(layer); yield return 0; }
            var allowed = new List<bool[]>(); foreach (var layer in flat) allowed.Add(painter.AllowedParts(layer, partIndex));
            var byKey = new Dictionary<string, PartPicture>(); var key = new System.Text.StringBuilder(); var wanted = new List<LiveryPaintLayer>();
            foreach (var clone in byCollider.Values)
            {
                if (!clone.paintable || clone.skin == null || clone.overlay.GetIndexCount(v) == 0 || !painter.PaintsWholeSide(clone.part)) continue;
                key.Length = 0; wanted.Clear();
                for (int i = 0; i < flat.Count; i++) if (allowed[i][clone.partId - 1]) { wanted.Add(flat[i]); key.Append(Identity(flat[i])).Append(';'); }
                PartPicture picture;
                if (!byKey.TryGetValue(key.ToString(), out picture))
                {
                    picture = new PartPicture { Under = new Color32[cw[v] * ch[v]], Shown = new Color32[cw[v] * ch[v]], Materials = new byte[cw[v] * ch[v]], Texture = PaintKit.NewCanvas(cw[v], ch[v]) };
                    if (wanted.Count > 0) { var made = LiveryComposite.Render(wanted, cw[v], ch[v]); picture.Under = made.GetPixels32(); Destroy(made); }
                    byKey[key.ToString()] = picture; partPictures[v].Add(picture);
                    picture.Users.Add(clone); clone.skin[v].mainTexture = picture.Texture;
                    yield return 0;
                    continue;
                }
                picture.Users.Add(clone); clone.skin[v].mainTexture = picture.Texture;
            }
            int meshes = 0; foreach (var picture in partPictures[v]) meshes += picture.Users.Count;
            Debug.Log("[Studio] part pictures " + LiveryPainter.ViewNames[v] + ": " + partPictures[v].Count + " on " + meshes + " meshes");
        }

        // Copies of one picture on different pieces count as the same layer.
        string Identity(LiveryPaintLayer layer)
        {
            long hash = 0;
            if (layer.canvas != null && !pictureHashes.TryGetValue(layer.canvas.GetInstanceID(), out hash))
            {
                hash = unchecked((long)14695981039346656037UL);
                foreach (var c in layer.canvas.GetPixels32()) hash = unchecked((hash ^ (uint)(c.r | c.g << 8 | c.b << 16 | c.a << 24)) * 1099511628211L);
                pictureHashes[layer.canvas.GetInstanceID()] = hash;
            }
            return hash + "," + layer.offset.x + "," + layer.offset.y + "," + layer.scale + "," + layer.rotation + "," + layer.mirror + "," + layer.opacity + "," + layer.visible;
        }

        // Same paint and objects as the shared canvas, over each picture's own layers.
        void UpdatePartPictures(int v, int x0, int y0, int x1, int y1, int step)
        {
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            foreach (var picture in partPictures[v])
            {
                ComposePart(v, picture, picture.Shown, picture.Materials, x0, y0, x1, y1, step, null);
                var shown = picture.Shown;
                if (shownPx[v] == null) { picture.Display = null; picture.DisplayMaterials = null; }
                else
                {
                    if (picture.Display == null) { picture.Display = (Color32[])picture.Shown.Clone(); picture.DisplayMaterials = (byte[])picture.Materials.Clone(); }
                    if (Overlays(v, x0, y0, x1, y1)) ComposePart(v, picture, picture.Display, picture.DisplayMaterials, x0, y0, x1, y1, step, crispShown[v]);
                    else CopyRows(picture.Shown, picture.Display, cw[v], x0, y0, x1, y1);
                    shown = picture.Display;
                }
                Upload(picture.Texture, shown, v, x0, y0, w, h);
            }
        }

        void ComposePart(int v, PartPicture picture, Color32[] dst, byte[] dstMi, int x0, int y0, int x1, int y1, int step, Dictionary<int, CrispShown> skip)
        {
            int W = cw[v], w = x1 - x0 + 1;
            for (int y = y0; y <= y1; y++) { Array.Copy(picture.Under, y * W + x0, dst, y * W + x0, w); Array.Clear(dstMi, y * W + x0, w); }
            foreach (var s in sheets) if (s.visible) LayOver(dst, dstMi, PixelsOf(s, v), MaterialsOf(s, v), W, x0, y0, x1, y1);
            foreach (var o in paintObjects) if (!Overlaid(skip, o)) CompositeObject(o, v, dst, dstMi, x0, y0, x1, y1, step);
            HideMasked(v, dst, dstMi, picture.Under, x0, y0, x1, y1);
        }

        // A large block upload would allocate a large array every frame; the whole buffer needs none.
        void Upload(Texture2D texture, Color32[] pixels, int v, int x0, int y0, int w, int h)
        {
            var shown = fillShown[v]; var hatch = MaskShown ? keepOff[v] : null;
            if (shown == null && hatch == null && (long)w * h * 4 >= (long)cw[v] * ch[v]) texture.SetPixels32(pixels);
            else
            {
                var block = new Color32[w * h];
                for (int y = 0; y < h; y++) Array.Copy(pixels, (y0 + y) * cw[v] + x0, block, y * w, w);
                if (hatch != null)
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        if (hatch[(y0 + y) * cw[v] + x0 + x]) block[y * w + x] = MaskTint(block[y * w + x], x0 + x, y0 + y);
                if (shown != null)
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                        if (shown[(y0 + y) * cw[v] + x0 + x]) block[y * w + x] = Highlight(block[y * w + x]);
                texture.SetPixels32(x0, y0, w, h, block);
            }
            texture.Apply(false);
        }

        // The pixels a part actually shows in a view: its own picture, or the shared canvas.
        Color32[] ShownOn(Clone clone, int v)
        {
            foreach (var picture in partPictures[v]) if (picture.Users.Contains(clone)) return picture.Shown;
            return cx[v];
        }

        void DropPartPictures(int v)
        {
            foreach (var picture in partPictures[v])
            {
                foreach (var clone in picture.Users) if (clone.skin != null && clone.skin[v] != null) clone.skin[v].mainTexture = preview[v];
                Destroy(picture.Texture);
            }
            partPictures[v].Clear();
        }

        // Loaded art that belongs to single wing or fin pieces can't become shared brush paint without losing it.
        bool HasPartArt(int v, IList<LiveryPaintLayer> layers)
        {
            var painter = LiveryPainter.Instance;
            foreach (var layer in layers)
            {
                var shown = painter.Effective(layer, v); if (string.IsNullOrEmpty(shown.hostPart)) continue;
                var allowed = painter.AllowedParts(shown, partIndex);
                for (int i = 0; i < allowed.Length; i++) if (allowed[i] && painter.PaintsWholeSide(partIndex[i])) return true;
            }
            return false;
        }
    }
}
