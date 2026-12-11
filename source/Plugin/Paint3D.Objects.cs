using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    // Image / text / shape paintObjects: placed on the craft, kept editable (move, scale, stretch, crop, rotate, flip, tint, opacity, material) until baked or the window closes.
    public sealed partial class Paint3D
    {
        enum ObjKind { Image, Text, Shape }
        static readonly string[] ShapeNames = ShapeGeometry.Names;
        static readonly string[] AlignNames = { "Left", "Centre", "Right" };

        sealed class PaintObject
        {
            public int id, pairId, ring, slot, slots; public ObjKind kind; public string name = "Object"; public bool visible = true;
            public bool hasSymmetry; public Vector3 symPivot, symDirection;
            public int view; public Vector3 world, normal; public Vector2 uv;
            public float widthM = 1, heightM = 1, rotation, opacity = 1; public bool flipH, flipV, lockAspect = true;
            public float cropL, cropR, cropT, cropB;
            public Color tint = Color.white; public bool useTint; public byte mat;
            public Color32[] src; public int sw, sh; public string path = "";
            public ImageWrap wrap;
            public ImageSurface surfaceFit = ImageSurface.Flat;
            public bool wrapAcross;
            public WingFloor wing;
            // mirrorArt: the mirrored partner shows a mirror image of the picture. reflected: this one is the mirror image.
            public bool mirrorArt, reflected;
            // On: covered wings and fins behind a flat object in a side view take it too.
            public bool paintBehind;
            // Symmetry was on but no copy fitted; one is added as soon as the object is moved somewhere it does.
            public bool awaitsCopy;
            public Vector2 wrapOffset;
            public string text = "Text"; public string font = "Arial"; public float fontPx = 120; public bool bold, italic; public Color textColor = Color.white, outlineColor = Color.black; public float outlineW; public int align = 1; public float spacing, lineSpacing = 1;
            public int shape; public Color fill = Color.white, outline = Color.black; public float shapeOutline;
            public float[] points; // free-form corners; always replaced, never changed in place, because undo shares it
            public bool renamed;
            // A row: rowCount > 0 on its first object; a copy has rowOf = that object's id, a copy's mirrored partner the negative.
            public int rowOf, rowCount, rowRows = 1; public Vector2 rowSpan; public Vector3 rowEye, rowRight, rowUp;
            public PaintObject Copy() { return (PaintObject)MemberwiseClone(); }
        }

        List<PaintObject> paintObjects = new List<PaintObject>(); PaintObject selected; int nextObjectId = 1;
        readonly PaintObject[] templates = { new PaintObject { kind = ObjKind.Image, mirrorArt = true }, new PaintObject { kind = ObjKind.Text }, new PaintObject { kind = ObjKind.Shape } };
        PaintObject template { get { return templates[(int)creating]; } }
        ObjKind creating = ObjKind.Text;
        int dragFromView; float dragFromRotation;
        bool cropMode;
        bool objectDrag, movePending, handleMoved; int handleDrag = -1; ObjectTransform.Drag drag; Vector3 dragCentre, dragPairCentre;
        P2 wrapGrab;
        string browseDir = ""; Vector2 fontScroll; string fontFilter = ""; string[] fontNames;
        string objectStatus { get { return status; } set { status = value; } }

        static bool IsObjectTool(Tool t) { return t == Tool.Select || t == Tool.Image || t == Tool.Text || t == Tool.Shape; }

        // ---------- sources ----------
        
        // ---------- pictures, fonts and shapes: Unity only, so they behave the same on Windows, macOS and Linux ----------
        static bool LoadImagePixels(string path, out Color32[] pixels, out int w, out int h)
        {
            string error; if (ReadPictureFile(path, out pixels, out w, out h, out error)) return true;
            Debug.LogWarning("[Paint3D] could not read " + path + ": " + error); return false;
        }
        static bool ReadPictureFile(string path, out Color32[] pixels, out int w, out int h, out string error)
        {
            pixels = null; w = h = 0; byte[] data;
            try
            {
                if (new FileInfo(path).Length > ImageFile.MaxBytes) { error = "The file is over " + ImageFile.MaxBytes / 1000000 + " MB. Save a smaller copy."; return false; }
                data = File.ReadAllBytes(path);
            }
            catch (Exception e) { error = "The file can't be opened: " + e.Message; return false; }
            return ReadPicture(data, Path.GetFileName(path), out pixels, out w, out h, out error);
        }
        static bool LoadImageBytes(byte[] data, out Color32[] pixels, out int w, out int h)
        {
            string error; if (ReadPicture(data, null, out pixels, out w, out h, out error)) return true;
            Debug.LogWarning("[Paint3D] saved picture could not be read: " + error); return false;
        }
        // Unity reads PNG and JPG; ImageFile reads the rest. Pictures over 2048 px are shrunk so they stay cheap to composite.
        static bool ReadPicture(byte[] data, string name, out Color32[] pixels, out int w, out int h, out string error)
        {
            pixels = null; w = h = 0;
            try
            {
                ImageFile.Kind kind; error = ImageFile.Problem(data, name, out kind); if (error != null) return false;
                ImageFile.Picture picture;
                if (kind == ImageFile.Kind.Png || kind == ImageFile.Kind.Jpeg)
                {
                    int dw, dh; ImageFile.Size(data, kind, out dw, out dh);
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    try
                    {
                        // a file Unity can't decode may still "load" as a small placeholder, so the size must match the header
                        if (!PaintKit.LoadPng(t, data) || t.width != dw || t.height != dh) { error = "The game can't read this " + (kind == ImageFile.Kind.Png ? "PNG" : "JPG") + ". Open it in a paint program and save it again as PNG."; return false; }
                        var all = t.GetPixels32();
                        if (Mathf.Max(dw, dh) <= PictureLimit) { pixels = all; w = dw; h = dh; return true; }
                        picture = new ImageFile.Picture { Width = dw, Height = dh, Rgba = new byte[all.Length * 4] };
                        for (int i = 0; i < all.Length; i++) { picture.Rgba[i * 4] = all[i].r; picture.Rgba[i * 4 + 1] = all[i].g; picture.Rgba[i * 4 + 2] = all[i].b; picture.Rgba[i * 4 + 3] = all[i].a; }
                    }
                    finally { Destroy(t); }
                }
                else picture = ImageFile.Decode(data, kind);
                picture = ImageFile.Fit(picture, PictureLimit); w = picture.Width; h = picture.Height; pixels = new Color32[w * h];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(picture.Rgba[i * 4], picture.Rgba[i * 4 + 1], picture.Rgba[i * 4 + 2], picture.Rgba[i * 4 + 3]);
                return true;
            }
            catch (InvalidDataException e) { error = e.Message; return false; }
            catch (OutOfMemoryException) { error = "There isn't enough memory for this picture. Shrink it and try again."; return false; }
            catch (Exception e) { error = "The picture couldn't be read: " + e.Message; return false; }
        }
        const int PictureLimit = 2048;

        string[] FontNames()
        {
            if (fontNames != null) return fontNames;
            try { var list = new List<string>(Font.GetOSInstalledFontNames()); list.Sort(StringComparer.OrdinalIgnoreCase); list.AddRange(FileFonts.Keys); fontNames = list.ToArray(); }
            catch (Exception e) { Debug.LogWarning("[Paint3D] fonts unavailable: " + e.Message); fontNames = new string[0]; }
            return fontNames;
        }
        // A font that exists on this machine: the requested one, else a common sans-serif.
        string ResolveFont(string wanted)
        {
            var names = FontNames(); foreach (var n in names) if (string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase)) return n;
            foreach (var pick in new[] { "Arial", "Helvetica", "Helvetica Neue", "Liberation Sans", "DejaVu Sans", "Noto Sans", "Ubuntu", "Verdana", "Tahoma" }) foreach (var n in names) if (string.Equals(n, pick, StringComparison.OrdinalIgnoreCase)) return n;
            return names.Length > 0 ? names[0] : wanted;
        }
        readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();
        Font GetFont(string name) { Font f; if (fontCache.TryGetValue(name, out f) && f != null) return f; f = Font.CreateDynamicFontFromOSFont(name, 64); fontCache[name] = f; return f; }

        static void ReadTexture(Texture2D tex, out Color32[] pixels, out int w, out int h)
        {
            w = tex.width; h = tex.height; var rtmp = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear); var prev = RenderTexture.active;
            Graphics.Blit(tex, rtmp); RenderTexture.active = rtmp; var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, true); copy.ReadPixels(new Rect(0, 0, w, h), 0, 0); copy.Apply();
            pixels = copy.GetPixels32(); RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rtmp); Destroy(copy);
        }
        static float AtlasAlpha(Color32[] a, int aw, int ah, Vector2 uv)
        {
            float x = uv.x * aw - .5f, y = uv.y * ah - .5f; int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y); float tx = x - x0, ty = y - y0; x0 = Mathf.Clamp(x0, 0, aw - 1); y0 = Mathf.Clamp(y0, 0, ah - 1); int x1 = Mathf.Min(aw - 1, x0 + 1), y1 = Mathf.Min(ah - 1, y0 + 1);
            return ((a[y0 * aw + x0].a * (1 - tx) + a[y0 * aw + x1].a * tx) * (1 - ty) + (a[y1 * aw + x0].a * (1 - tx) + a[y1 * aw + x1].a * tx) * ty) / 255f;
        }

        // Exact euclidean distance (pixels) from every pixel to the nearest true pixel; used for text and shape outlines.
        static float[] DistanceToTrue(bool[] mask, int w, int h)
        {
            const float INF = 1e10f; int n = Mathf.Max(w, h); var f = new float[n]; var d = new float[n]; var v = new int[n]; var z = new float[n + 1]; var grid = new float[w * h];
            for (int i = 0; i < grid.Length; i++) grid[i] = mask[i] ? 0 : INF;
            for (int x = 0; x < w; x++) { for (int y = 0; y < h; y++) f[y] = grid[y * w + x]; Edt1D(f, h, d, v, z); for (int y = 0; y < h; y++) grid[y * w + x] = d[y]; }
            for (int y = 0; y < h; y++) { for (int x = 0; x < w; x++) f[x] = grid[y * w + x]; Edt1D(f, w, d, v, z); for (int x = 0; x < w; x++) grid[y * w + x] = Mathf.Sqrt(d[x]); }
            return grid;
        }
        static void Edt1D(float[] f, int n, float[] d, int[] v, float[] z)
        {
            const float INF = 1e10f; int k = 0; v[0] = 0; z[0] = -INF; z[1] = INF;
            for (int q = 1; q < n; q++)
            {
                float s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2f * q - 2f * v[k]);
                while (s <= z[k]) { k--; s = ((f[q] + q * q) - (f[v[k]] + v[k] * v[k])) / (2f * q - 2f * v[k]); }
                k++; v[k] = q; z[k] = s; z[k + 1] = INF;
            }
            k = 0; for (int q = 0; q < n; q++) { while (z[k + 1] < q) k++; d[q] = (q - v[k]) * (q - v[k]) + f[v[k]]; }
        }

        // Text: OS fonts through Unity's dynamic fonts; outline, alignment and spacing are done here.
        bool RenderText(PaintObject o)
        {
            try
            {
                int S = Mathf.Clamp(Mathf.RoundToInt(o.fontPx), 8, 400);
                FileFont file;
                if (o.font != null && FileFonts.TryGetValue(o.font, out file))
                {
                    var rows = (string.IsNullOrEmpty(o.text) ? " " : o.text).Replace("\r", "").Split('\n'); int fw, fh;
                    var filled = file.Font.Text(rows, S, o.spacing * S * .1f, o.lineSpacing, o.align, Mathf.Ceil(o.outlineW) + 3, o.bold, o.italic, out fw, out fh);
                    if ((long)fw * fh > 8000000) { objectStatus = "That text is too large. Lower Sharpness or shorten it."; return false; }
                    ColourText(o, filled, fw, fh); return true;
                }
                var font = GetFont(ResolveFont(o.font)); // a font this computer lacks is drawn in Arial, its name kept
                FontStyle style = o.bold ? (o.italic ? FontStyle.BoldAndItalic : FontStyle.Bold) : (o.italic ? FontStyle.Italic : FontStyle.Normal);
                var lines = (string.IsNullOrEmpty(o.text) ? " " : o.text).Replace("\r", "").Split('\n'); var distinct = new HashSet<char> { ' ', 'H', 'g' }; foreach (var l in lines) foreach (char c in l) distinct.Add(c);
                var sb = new System.Text.StringBuilder(); foreach (char c in distinct) sb.Append(c); font.RequestCharactersInTexture(sb.ToString(), S, style);
                var infos = new Dictionary<char, CharacterInfo>(); foreach (char c in distinct) { CharacterInfo ci; if (font.GetCharacterInfo(c, out ci, S, style)) infos[c] = ci; }
                Color32[] atlas; int aw, ah; ReadTexture((Texture2D)font.material.mainTexture, out atlas, out aw, out ah);
                // Some platforms keep glyph coverage in the colour channels; use it when alpha is flat.
                bool alphaVaries = false; for (int i = 0; i < atlas.Length && !alphaVaries; i += 97) if (atlas[i].a < 250) alphaVaries = true;
                if (!alphaVaries) for (int i = 0; i < atlas.Length; i++) atlas[i].a = atlas[i].r;
                float top = 0, bottom = 0; foreach (var c in new[] { 'H', 'g' }) { CharacterInfo ci; if (infos.TryGetValue(c, out ci)) { top = Mathf.Max(top, ci.maxY); bottom = Mathf.Min(bottom, ci.minY); } }
                if (top <= 0) { top = S * .8f; bottom = -S * .2f; }
                float lineH = (top - bottom) * 1.22f * o.lineSpacing, spacingPx = o.spacing * S * .1f, pad = Mathf.Ceil(o.outlineW) + 3; var widths = new float[lines.Length]; float maxW = 1;
                for (int i = 0; i < lines.Length; i++) { float wsum = 0; foreach (char c in lines[i]) { CharacterInfo ci; if (infos.TryGetValue(c, out ci)) wsum += ci.advance; } widths[i] = wsum + spacingPx * Mathf.Max(0, lines[i].Length - 1); maxW = Mathf.Max(maxW, widths[i]); }
                int bw = Mathf.CeilToInt(maxW + pad * 2), bh = Mathf.CeilToInt(lineH * lines.Length + pad * 2 + (top - (top - bottom) * 1f)); bw = Mathf.Max(8, bw); bh = Mathf.Max(8, bh);
                var cover = new float[bw * bh];
                for (int li = 0; li < lines.Length; li++)
                {
                    float pen = o.align == 0 ? pad : o.align == 2 ? bw - pad - widths[li] : (bw - widths[li]) / 2f, baseline = pad + li * lineH + top;
                    foreach (char c in lines[li])
                    {
                        CharacterInfo ci; if (!infos.TryGetValue(c, out ci)) continue;
                        float gx0 = pen + ci.minX, gx1 = pen + ci.maxX, rowTop = baseline - ci.maxY, rowBottom = baseline - ci.minY;
                        if (gx1 > gx0 && rowBottom > rowTop)
                            for (int y = Mathf.Max(0, Mathf.FloorToInt(rowTop)); y < Mathf.Min(bh, Mathf.CeilToInt(rowBottom)); y++) for (int x = Mathf.Max(0, Mathf.FloorToInt(gx0)); x < Mathf.Min(bw, Mathf.CeilToInt(gx1)); x++)
                            {
                                float fx = (x + .5f - gx0) / (gx1 - gx0), fy = (rowBottom - (y + .5f)) / (rowBottom - rowTop); if (fx < 0 || fx > 1 || fy < 0 || fy > 1) continue;
                                Vector2 uv = ci.uvBottomLeft + (ci.uvBottomRight - ci.uvBottomLeft) * fx + (ci.uvTopLeft - ci.uvBottomLeft) * fy; float a = AtlasAlpha(atlas, aw, ah, uv); if (a > cover[y * bw + x]) cover[y * bw + x] = a;
                            }
                        pen += ci.advance + spacingPx;
                    }
                }
                ColourText(o, cover, bw, bh); return true;
            }
            catch (Exception e) { objectStatus = "Text could not be drawn: " + e.Message; Debug.LogWarning("[Paint3D] text: " + e); return false; }
        }
        void ColourText(PaintObject o, float[] cover, int bw, int bh)
        {
                float[] outline = null;
                if (o.outlineW > .05f) { var mask = new bool[bw * bh]; for (int i = 0; i < mask.Length; i++) mask[i] = cover[i] > .5f; var dist = DistanceToTrue(mask, bw, bh); outline = new float[bw * bh]; for (int i = 0; i < outline.Length; i++) outline[i] = Mathf.Clamp01(o.outlineW - dist[i] + .5f); }
                var result = new Color32[bw * bh]; Color tc = o.textColor, oc = o.outlineColor;
                for (int y = 0; y < bh; y++) for (int x = 0; x < bw; x++)
                {
                    int i = y * bw + x; float ta = cover[i] * tc.a, oa = outline != null ? outline[i] * oc.a : 0, al = ta + oa * (1 - ta); if (al <= 0) continue;
                    float r = (tc.r * ta + oc.r * oa * (1 - ta)) / al, g = (tc.g * ta + oc.g * oa * (1 - ta)) / al, b = (tc.b * ta + oc.b * oa * (1 - ta)) / al;
                    result[(bh - 1 - y) * bw + x] = new Color32((byte)(r * 255 + .5f), (byte)(g * 255 + .5f), (byte)(b * 255 + .5f), (byte)(al * 255 + .5f));
                }
                o.src = result; o.sw = bw; o.sh = bh;
        }

        static Vector2[] ShapePoints(int shape, float s)
        {
            return Convert(ShapeGeometry.Points(shape, s));
        }
        static Vector2[] Convert(P2[] points)
        {
            var result = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++) result[i] = new Vector2(points[i].x, points[i].y);
            return result;
        }
        // Scanline fill with 4 sub-rows per pixel row and exact horizontal coverage.
        static float[] FillCoverage(Vector2[] poly, int S)
        {
            var cov = new float[S * S]; var xs = new List<float>(); const int sub = 4;
            for (int y = 0; y < S; y++) for (int sy = 0; sy < sub; sy++)
            {
                float yy = y + (sy + .5f) / sub; xs.Clear();
                for (int i = 0; i < poly.Length; i++) { Vector2 p = poly[i], q = poly[(i + 1) % poly.Length]; if ((p.y <= yy && q.y > yy) || (q.y <= yy && p.y > yy)) xs.Add(p.x + (yy - p.y) * (q.x - p.x) / (q.y - p.y)); }
                xs.Sort();
                for (int i = 0; i + 1 < xs.Count; i += 2)
                {
                    float x0 = Mathf.Clamp(xs[i], 0, S), x1 = Mathf.Clamp(xs[i + 1], 0, S); int i0 = (int)x0, i1 = Mathf.Min(S - 1, (int)x1);
                    for (int x = i0; x <= i1; x++) cov[y * S + x] += (Mathf.Min(x + 1, x1) - Mathf.Max(x, x0)) / sub;
                }
            }
            return cov;
        }
        bool RenderShape(PaintObject o)
        {
            try
            {
                // free-form corners stay crisp on large shapes; a coarser picture is used while dragging them
                int S = IsFree(o) && vertexDrag < 0 ? 1024 : 512; var poly = IsFree(o) ? Convert(FreeShape.Picture(o.points, S)) : ShapePoints(o.shape, S); var cover = FillCoverage(poly, S); float[] ring = null;
                if (o.shapeOutline > .1f)
                {
                    var inside = new bool[S * S]; for (int i = 0; i < inside.Length; i++) inside[i] = cover[i] > .5f; var edge = new bool[S * S];
                    for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) { int i = y * S + x; if (!inside[i]) continue; if (x == 0 || y == 0 || x == S - 1 || y == S - 1 || !inside[i - 1] || !inside[i + 1] || !inside[i - S] || !inside[i + S]) edge[i] = true; }
                    var dist = DistanceToTrue(edge, S, S); ring = new float[S * S]; for (int i = 0; i < ring.Length; i++) ring[i] = Mathf.Clamp01(o.shapeOutline * S / 1024f - dist[i] + .5f);
                }
                var result = new Color32[S * S]; Color fc = o.fill, oc = o.outline;
                for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
                {
                    int i = y * S + x; float fa = Mathf.Clamp01(cover[i]) * fc.a, oa = ring != null ? ring[i] * oc.a : 0, al = oa + fa * (1 - oa); if (al <= 0) continue;
                    float r = (oc.r * oa + fc.r * fa * (1 - oa)) / al, g = (oc.g * oa + fc.g * fa * (1 - oa)) / al, b = (oc.b * oa + fc.b * fa * (1 - oa)) / al;
                    result[(S - 1 - y) * S + x] = new Color32((byte)(r * 255 + .5f), (byte)(g * 255 + .5f), (byte)(b * 255 + .5f), (byte)(al * 255 + .5f));
                }
                o.src = result; o.sw = S; o.sh = S; return true;
            }
            catch (Exception e) { objectStatus = "Shape could not be drawn: " + e.Message; Debug.LogWarning("[Paint3D] shape: " + e); return false; }
        }
        bool Regenerate(PaintObject o)
        {
            int oldW = o.src == null ? 0 : o.sw, oldH = o.src == null ? 0 : o.sh;
            bool ok = o.kind == ObjKind.Text ? RenderText(o) : o.kind == ObjKind.Shape ? RenderShape(o) : true;
            if (ok && o.kind != ObjKind.Image && o.sw > 0) o.heightM = ObjectTransform.Reheight(o.widthM, o.heightM, oldW, oldH, o.sw, o.sh);
            return ok;
        }

        // ---------- geometry ----------
        float PxPerM(int v) { return cw[v] / frames[v].width; }
        // visible box in local metres (x right, y up) before rotation, relative to the object's centre
        void LocalBox(PaintObject o, out float x0, out float x1, out float y0, out float y1)
        {
            ObjectTransform.Visible(BoxOf(o), out x0, out x1, out y0, out y1);
        }
        static ObjectTransform.Box BoxOf(PaintObject o) { return new ObjectTransform.Box { W = o.widthM, H = o.heightM, CropL = o.cropL, CropR = o.cropR, CropT = o.cropT, CropB = o.cropB, Rotation = o.rotation }; }
        Vector3 LocalToWorld(PaintObject o, Vector2 local)
        {
            float c = Mathf.Cos(o.rotation * Mathf.Deg2Rad), s = Mathf.Sin(o.rotation * Mathf.Deg2Rad); var f = frames[o.view];
            return o.world + f.right * (local.x * c - local.y * s) + f.up * (local.x * s + local.y * c);
        }
        Vector2 WorldToLocal(PaintObject o, Vector3 world)
        {
            var f = frames[o.view]; Vector3 d = world - o.world; float x = Vector3.Dot(d, f.right), y = Vector3.Dot(d, f.up), c = Mathf.Cos(-o.rotation * Mathf.Deg2Rad), s = Mathf.Sin(-o.rotation * Mathf.Deg2Rad);
            return new Vector2(x * c - y * s, x * s + y * c);
        }
        void SetCentre(PaintObject o, Vector3 world)
        {
            if (o.wrap != null)
            {
                if (o.wrapAcross && o.wrap.part != null)
                {
                    var f = frames[o.view]; var d = world - o.world;
                    o.wrapOffset += new Vector2(Vector3.Dot(d, f.right), Vector3.Dot(d, f.up));
                    return;
                }
                if (o.wrap.part != null && WrappedPick(o.wrap, MapImage(o.wrap, world, o.view), 0, 0, out Pick hit))
                    SetWrappedAnchor(o, hit);
                return;
            }
            o.world = world; o.uv = UV(frames[o.view], world);
        }
        void SetWrappedAnchor(PaintObject o, Pick pick)
        {
            o.world = pick.point;
            o.normal = pick.normal;
            o.uv = UV(frames[o.view], o.world);
        }
        void ObjectRect(PaintObject o, out int rx0, out int ry0, out int rx1, out int ry1)
        {
            int v = o.view; float pm = PxPerM(v), cxp = o.uv.x * cw[v], cyp = o.uv.y * ch[v]; float x0, x1, y0, y1; LocalBox(o, out x0, out x1, out y0, out y1);
            float c = Mathf.Abs(Mathf.Cos(o.rotation * Mathf.Deg2Rad)), s = Mathf.Abs(Mathf.Sin(o.rotation * Mathf.Deg2Rad)), hx = Mathf.Max(Mathf.Abs(x0), Mathf.Abs(x1)) * pm, hy = Mathf.Max(Mathf.Abs(y0), Mathf.Abs(y1)) * pm;
            float ex = hx * c + hy * s + 2, ey = hx * s + hy * c + 2; rx0 = Mathf.Max(0, (int)(cxp - ex)); rx1 = Mathf.Min(cw[v] - 1, (int)(cxp + ex)); ry0 = Mathf.Max(0, (int)(cyp - ey)); ry1 = Mathf.Min(ch[v] - 1, (int)(cyp + ey));
        }
        bool PaintsView(PaintObject o, int v) { return o.wrap != null ? o.wrap.part != null : o.view == v; }
        void BoundsInView(PaintObject o, int v, out int a, out int b, out int c, out int d)
        {
            if (o.wrap != null) WrappedRectangle(o, v, out a, out b, out c, out d);
            else ObjectRect(o, out a, out b, out c, out d);
        }
        void MarkObject(PaintObject o)
        {
            if (o == null || o.src == null) return;
            for (int v = 0; v < 4; v++)
            {
                if (!PaintsView(o, v)) continue;
                BoundsInView(o, v, out int a, out int b, out int c, out int d);
                Mark(v, a, b, c, d);
            }
        }

        ObjectComposite.Source SourceOf(PaintObject o, int v)
        {
            return new ObjectComposite.Source { Pixels = o.src, Width = o.sw, Height = o.sh, Box = BoxOf(o), FlipH = o.flipH, FlipV = o.flipV, Reflect = o.reflected, UseTint = o.useTint, Tint = o.tint, Opacity = o.opacity, CentreX = o.uv.x * cw[v], CentreY = o.uv.y * ch[v], PxPerM = PxPerM(v), Material = o.mat };
        }

        void CompositeObject(PaintObject o, int v, Color32[] dst, byte[] dstMi, int x0, int y0, int x1, int y1, int step, int wrapTarget = 0)
        {
            if (!o.visible || o.src == null || !PaintsView(o, v)) return;
            BoundsInView(o, v, out int a, out int b, out int c, out int d);
            a = Mathf.Max(a, x0); b = Mathf.Max(b, y0); c = Mathf.Min(c, x1); d = Mathf.Min(d, y1);
            var source = SourceOf(o, v);
            if (o.wrap != null) RasterWrappedImage(o, v, source, dst, dstMi, a, b, c, d, wrapTarget, step);
            else ObjectComposite.Draw(source, dst, dstMi, owner[v], cw[v], a, b, c, d, step, true);
        }

        // Object pixels a redraw of this rectangle has to sample, counting what makes wrapped ones dearer.
        const int WrappedCost = 4;
        long ObjectArea(int v, int x0, int y0, int x1, int y1)
        {
            long area = 0;
            foreach (var o in paintObjects)
            {
                if (!o.visible || !PaintsView(o, v) || o.src == null) continue;
                BoundsInView(o, v, out int a, out int b, out int c, out int d); long w = Mathf.Min(c, x1) - Mathf.Max(a, x0) + 1, h = Mathf.Min(d, y1) - Mathf.Max(b, y0) + 1; if (w > 0 && h > 0) area += w * h * (o.wrap != null ? WrappedCost : 1);
            }
            return area;
        }
        // Preview/commit buffers: paint plus paintObjects, rebuilt for the dirty rectangle only.
        void RecompositeRect(int v, int x0, int y0, int x1, int y1, int step) { Compose(v, cx[v], cmi[v], x0, y0, x1, y1, step, null); }

        // Objects drawn over the view in their own picture are left out through skip.
        void Compose(int v, Color32[] dst, byte[] dstMi, int x0, int y0, int x1, int y1, int step, Dictionary<int, CrispShown> skip)
        {
            int W = cw[v];
            var below = under[v]; var single = below == null && sheets.Count == 1 && active.visible;
            for (int y = y0; y <= y1; y++)
            {
                int row = y * W, count = x1 - x0 + 1;
                if (single) { Array.Copy(px[v], row + x0, dst, row + x0, count); Array.Copy(mi[v], row + x0, dstMi, row + x0, count); continue; }
                if (below != null) Array.Copy(below, row + x0, dst, row + x0, count); else Array.Clear(dst, row + x0, count);
                Array.Clear(dstMi, row + x0, count);
            }
            if (!single && !FromDragCache(v, dst, dstMi, x0, y0, x1, y1)) foreach (var s in sheets) if (s.visible) LayOver(dst, dstMi, PixelsOf(s, v), MaterialsOf(s, v), W, x0, y0, x1, y1);
            foreach (var o in paintObjects) if (!Overlaid(skip, o)) CompositeObject(o, v, dst, dstMi, x0, y0, x1, y1, step);
            HideMasked(v, dst, dstMi, x0, y0, x1, y1);
        }

        static bool Overlaid(Dictionary<int, CrispShown> skip, PaintObject o) { return skip != null && skip.TryGetValue(o.id, out var item) && item.pictures > 0; }

        // ---------- object operations ----------
        List<PaintObject> SnapshotObjects() { var list = new List<PaintObject>(paintObjects.Count); foreach (var o in paintObjects) list.Add(o.Copy()); return list; }
        void ObjectUndoPoint() { Touch(); if (stroke != null) { if (stroke.objs == null) stroke.objs = SnapshotObjects(); return; } var step = new Step { objs = SnapshotObjects() }; undo.Add(step); redo.Clear(); TrimUndo(); }
        PaintObject NewObject(PaintObject from, Pick p)
        {
            var o = from.Copy(); o.id = nextObjectId++; o.pairId = 0; o.reflected = false; o.view = p.view; o.world = p.point; o.normal = p.normal; o.uv = p.uv; o.mat = CurrentMaterial();
            o.renamed = false; o.name = DefaultName(o);
            if (o.kind != ObjKind.Image) { o.src = null; Regenerate(o); }
            else if (o.src != null && o.sw > 0) o.heightM = o.widthM * o.sh / o.sw;
            return o;
        }
        static string Short(string s) { s = (s ?? "").Replace("\n", " "); return s.Length > 18 ? s.Substring(0, 18) + "..." : s; }

        void PlaceObject(Pick p, bool mirrorCopy)
        {
            if (creating == ObjKind.Image && (template.src == null || string.IsNullOrEmpty(template.path))) { ChooseImage(false); return; }
            var spot = default(WrapSpot);
            var fit = Wraps(creating) ? SurfaceFor(creating) : ImageSurface.Flat;
            if (fit != ImageSurface.Flat && !TryWrap(p, fit == ImageSurface.Wrap, out spot) && fit == ImageSurface.Wrap)
            { Warn("Nothing was placed. Can't wrap here: " + wrapRefusal + ". Try Auto or Flat."); Debug.Log("[Studio] surface fit Wrap refused while placing: " + wrapRefusal); return; }
            ObjectUndoPoint(); var o = NewObject(template, spot.wrap != null ? spot.anchor : p); if (o.src == null) return;
            o.wrap = spot.wrap; o.wrapOffset = spot.offset; o.wing = spot.wing; if (spot.fromWing) o.wrapAcross = true;
            if (Wraps(creating)) o.surfaceFit = fit;
            paintObjects.Add(o); selected = o; MarkObject(o);
            if (mirrorCopy) AddCopies(o, p);
            tool = Tool.Select; colourTarget = ColourTarget.Paint; RememberColour(o.kind == ObjKind.Text ? o.textColor : o.kind == ObjKind.Shape ? o.fill : color); if (!o.awaitsCopy) objectStatus = "Placed. Drag it, use its handles, or edit it in Properties.";
        }
        // Gives an unlinked object the copies the current symmetry calls for. Returns why none could be made.
        string AddCopies(PaintObject o, Pick source)
        {
            string problem = null;
            if (RadialOn) { AddRadialCopies(o); if (o.ring == 0) problem = "no matching surface round the rocket"; }
            else problem = AddMirrorObject(o, source);
            o.awaitsCopy = problem != null;
            if (problem != null) status = "No symmetry copy yet: " + problem + ". Move the image and one is added where it fits.";
            return problem;
        }

        // Where the object's centre sits now, as if it had just been clicked.
        Pick CentreOf(PaintObject o)
        {
            if (o.wrap?.part != null && WrappedObjectPick(o.wrap, o.wrapAcross, Map(o), o.wrapOffset.x, o.wrapOffset.y, out Pick centre)) return centre;
            return new Pick { point = o.world, normal = o.normal, view = o.view, uv = o.uv };
        }

        // A mirrored spot on glass or another unpaintable face still gets its flat copy: the picture covers what is round it.
        bool MirroredSpot(Pick source, bool wrapped, out Pick hit)
        {
            if (RaycastMirror(source, out hit)) return true;
            if (wrapped || !LegacyMirror(MirrorNormal)) return false;
            Vector3 point = MirrorPoint(source.point), normal = Symmetry.Reflect(source.normal, MirrorNormal);
            if (!Physics.Raycast(new Ray(point + normal * .3f + Shift, -normal), out RaycastHit solid, .6f, 1 << CloneLayer, QueryTriggerInteraction.Ignore)) return false;
            int view = frames[0].ViewOf(normal);
            hit = new Pick { point = solid.point - Shift, normal = normal, view = view, uv = UV(frames[view], solid.point - Shift) };
            return true;
        }

        string AddMirrorObject(PaintObject original, Pick source)
        {
            RememberSymmetry(original, false);
            if (!MirroredSpot(source, original.wrap != null, out Pick hit)) return "there is no surface at the mirrored spot";
            var spot = default(WrapSpot);
            if (original.wrap != null)
            {
                if ((hit.point - source.point).sqrMagnitude < SameSpot * SameSpot) return "the image is on the centreline";
                if (!TryWrap(hit, original.surfaceFit == ImageSurface.Wrap, out spot)) return "the other side can't wrap there (" + wrapRefusal + ")";
                hit = spot.anchor;
            }
            var copy = original.Copy(); ClearRow(copy); copy.id = nextObjectId++; copy.pairId = 0; copy.ring = 0; copy.view = hit.view; copy.world = hit.point; copy.normal = hit.normal; copy.uv = hit.uv;
            copy.wrap = spot.wrap; copy.wrapOffset = spot.offset; if (spot.fromWing) { copy.wrapAcross = true; copy.wing = spot.wing; }
            copy.pairId = original.id; original.pairId = copy.id;
            copy.hasSymmetry = original.hasSymmetry; copy.symPivot = original.symPivot; copy.symDirection = original.symDirection;
            Mirrorize(copy, original);
            if (original.wrapAcross && original.wrap?.part != null && copy.wrap?.part != null)
                SetPartnerWrapOffset(copy, Symmetry.Reflect(WrapOffsetDirection(original), GroupDirection(original)));
            copy.awaitsCopy = original.awaitsCopy = false;
            paintObjects.Add(copy); MarkObject(copy);
            return null;
        }
        PaintObject Pair(PaintObject o) { if (o == null || o.pairId == 0) return null; foreach (var q in paintObjects) if (q.id == o.pairId) return q; return null; }
        // Copies the look (not the position) to the mirrored partner.
        void SyncPair(PaintObject o)
        {
            if (o != null && o.ring != 0) { foreach (var member in Twins(o)) SyncRingMember(o, member); return; }
            var q = Pair(o); if (q == null) return; MarkObject(q);
            Vector3 w = q.world, n = q.normal; Vector2 uv = q.uv; int view = q.view, id = q.id, pid = q.pairId; var copy = o.Copy(); copy.id = id; copy.pairId = pid; copy.world = w; copy.normal = n; copy.uv = uv; copy.view = view; copy.wrap = q.wrap; copy.wrapOffset = q.wrapOffset; copy.name = o.name; KeepRow(copy, q); Mirrorize(copy, o);
            int i = paintObjects.IndexOf(q); paintObjects[i] = copy; if (selected == q) selected = copy; MarkObject(copy);
        }
        void MovePair(PaintObject o)
        {
            if (o != null && o.ring != 0) { MoveRing(o); return; }
            var q = Pair(o); if (q == null) return; Pick fake = new Pick { point = o.world, normal = o.normal, view = o.view }; Pick m;
            if (o.wrapAcross && o.wrap?.part != null && q.wrap?.part != null)
            {
                MarkObject(q);
                q.wing = MirrorFloor(o.wing, GroupPivot(o), GroupDirection(o));
                SetPartnerWrapOffset(q, Symmetry.Reflect(WrapOffsetDirection(o), GroupDirection(o)));
                MarkObject(q);
                return;
            }
            if (!RaycastMirror(fake, out m, o) || (q.wrap != null && m.clone.part != q.wrap.part)) return;
            MarkObject(q);
            if (q.wrap != null) SetWrappedAnchor(q, m);
            else { q.view = m.view; q.world = m.point; q.normal = m.normal; q.uv = m.uv; Mirrorize(q, o); }
            MarkObject(q);
        }
        void DeleteObject(PaintObject o)
        {
            if (o == null) return; ObjectUndoPoint(); var twins = Twins(o); if (o.rowCount > 0) RemoveRow(o); foreach (var q in twins) if (q.rowCount > 0) RemoveRow(q); MarkObject(o); paintObjects.Remove(o); foreach (var q in twins) { MarkObject(q); paintObjects.Remove(q); }
            if (selected == o || twins.Contains(selected)) selected = null;
        }
        void DuplicateObject(PaintObject o)
        {
            if (o == null) return; ObjectUndoPoint(); var c = o.Copy(); c.id = nextObjectId++; c.pairId = 0; c.ring = 0; c.name = o.name + " copy"; SetCentre(c, o.world + frames[o.view].right * .3f + frames[o.view].up * -.3f); paintObjects.Add(c); selected = c; MarkObject(c);
        }
        void MoveObjectInOrder(PaintObject o, int dir)
        {
            int i = paintObjects.IndexOf(o), j = i + dir; if (o == null || j < 0 || j >= paintObjects.Count) return; ObjectUndoPoint(); paintObjects[i] = paintObjects[j]; paintObjects[j] = o; MarkObject(o);
        }
        // Writes the object into the paint (it stops being editable) so strokes can go over it.
        void BakeObject(PaintObject o)
        {
            if (o == null) return; EndSheetTransform(true); bool ownStroke = stroke == null; if (ownStroke) BeginStroke();
            ObjectUndoPoint();
            var twins = Twins(o);
            foreach (var first in new List<PaintObject>(twins) { o }) if (first.rowCount > 0) foreach (var q in RowCopies(first, true)) BakeObjectPixels(q);
            BakeObjectPixels(o);
            foreach (var q in twins) BakeObjectPixels(q);
            if (selected == o || twins.Contains(selected)) selected = null;
            if (ownStroke) EndStroke();
        }
        void BakeObjectPixels(PaintObject o)
        {
            for (int v = 0; v < 4; v++)
            {
                if (!PaintsView(o, v)) continue;
                BoundsInView(o, v, out int a, out int b, out int c, out int d);
                Snapshot(v);
                CompositeObject(o, v, px[v], mi[v], a, b, c, d, 1);
                Mark(v, a, b, c, d);
            }
            paintObjects.Remove(o);
        }
        void BakeAll()
        {
            bool ownStroke = stroke == null; if (ownStroke) BeginStroke();
            foreach (var o in new List<PaintObject>(paintObjects)) if (paintObjects.Contains(o)) BakeObject(o);
            if (ownStroke) EndStroke();
        }

        // ---------- tool input ----------
        PaintObject HitObject(Pick p)
        {
            for (int i = paintObjects.Count - 1; i >= 0; i--)
            {
                var o = paintObjects[i]; if (!o.visible || !PaintsView(o, p.view) || o.src == null) continue;
                Vector2 l;
                if (o.wrap == null) l = WorldToLocal(o, p.point);
                else
                {
                    if (!WrapCoordinates(o, Map(o), p, out float x, out float y)) continue;
                    var local = ObjectTransform.Rotate(new P2(x - o.wrapOffset.x, y - o.wrapOffset.y), -o.rotation);
                    l = new Vector2(local.x, local.y);
                }
                float x0, x1, y0, y1; LocalBox(o, out x0, out x1, out y0, out y1); if (l.x >= x0 && l.x <= x1 && l.y >= y0 && l.y <= y1) return o;
            }
            return null;
        }
        void ObjectToolApply(Pick p, bool first)
        {
            if (tool == Tool.Select)
            {
                if (first)
                {
                    var hit = HitObject(p); group = null; selected = hit; objectDrag = movePending = hit != null;
                    wrapGrab = default(P2);
                    if (hit != null) { dragFromView = hit.view; dragFromRotation = hit.rotation; }
                    if (hit != null && hit.wrap != null && WrapCoordinates(hit, Map(hit), p, out float x, out float y))
                        wrapGrab = new P2(x - hit.wrapOffset.x, y - hit.wrapOffset.y);
                }
                else if (objectDrag && selected != null)
                {
                    if (selected.wrap != null && selected.wrapAcross)
                    {
                        // Pointing below the fuselage's shoulder asks to wrap on round the belly.
                        var map = Map(selected);
                        map.wing = default(WingFloor);
                        if (!WrapCoordinates(selected, map, p, out float x, out float y)) return;
                        var limited = Map(selected);
                        bool belly = p.clone.part == selected.wrap.part && !limited.Coordinates(p.point, out _, out _);
                        if (movePending) { ObjectUndoPoint(); movePending = false; }
                        MarkObject(selected);
                        selected.wrapOffset = new Vector2(x - wrapGrab.x, y - wrapGrab.y);
                        selected.wing = belly ? default(WingFloor) : FloorUnder(selected);
                        MovePair(selected); MarkObject(selected);
                        return;
                    }
                    if (selected.wrap != null &&
                        (selected.wrap.part != p.clone.part ||
                         !WrappedPick(selected.wrap, MapImage(selected.wrap, p.point, selected.view), -wrapGrab.x, -wrapGrab.y, out p))) return;
                    if (movePending) { ObjectUndoPoint(); movePending = false; } // selecting alone adds no undo step
                    MarkObject(selected);
                    if (selected.wrap == null) { selected.rotation = CarriedRotation(dragFromView, dragFromRotation, p.view); selected.view = p.view; selected.world = p.point; selected.uv = p.uv; }
                    else SetWrappedAnchor(selected, p);
                    selected.normal = p.normal; MovePair(selected); MarkObject(selected);
                }
            }
            else if (first) { creating = tool == Tool.Image ? ObjKind.Image : tool == Tool.Text ? ObjKind.Text : ObjKind.Shape; PlaceObject(p, mirror); }
        }

        // ---------- on-craft handles ----------
        // 0..3 corners (bl, br, tr, tl), 4..7 edges (left, right, top, bottom), 8 rotate
        Vector2 HandleLocal(PaintObject o, int h) { P2 p = ObjectTransform.HandlePoint(BoxOf(o), h); return new Vector2(p.x, p.y); }
        bool ToScreen(Vector3 world, Rect view, out Vector2 p)
        {
            Vector3 s = cam.WorldToScreenPoint(world + Shift); p = new Vector2(view.x + s.x * view.width / rt.width, view.y + (rt.height - s.y) * view.height / rt.height); return s.z > 0;
        }
        bool TryHandleScreen(PaintObject o, int h, Rect view, out Vector2 screen)
        {
            if (o.wrap == null) return ToScreen(LocalToWorld(o, HandleLocal(o, h)), view, out screen);
            screen = default(Vector2);
            if (o.wrap.part == null) return false;
            var map = Map(o);
            var chart = ObjectTransform.Rotate(ObjectTransform.HandlePoint(BoxOf(o), h), o.rotation);
            if (VisibleWrapHandle(o, map, chart, view, out screen)) return true;
            if (h != ObjectTransform.RotateHandle ||
                !TryHandleScreen(o, 6, view, out Vector2 edge) ||
                !WrappedObjectPoint(o, map, 0, 0, out Vector3 anchor) ||
                !ToScreen(anchor, view, out Vector2 centre)) return false;
            screen = edge + (edge - centre).normalized * 18;
            return view.Contains(screen);
        }
        static void Line(Vector2 a, Vector2 b, Color c, float w)
        {
            if (Event.current.type != EventType.Repaint) return;
            var saved = GUI.matrix; var color = GUI.color; GUI.color = c; float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, len = (b - a).magnitude;
            GUI.matrix = saved * Matrix4x4.TRS(a, Quaternion.Euler(0, 0, angle), Vector3.one); // works with the scaled studio matrix
            GUI.DrawTexture(new Rect(0, -w / 2, len, w), Texture2D.whiteTexture); GUI.matrix = saved; GUI.color = color;
        }
        void DrawSelection(Rect view)
        {
            var o = selected; if (!IsObjectTool(tool) || PointMode || o == null || !o.visible || o.src == null) return;
            if (o.rowCount > 0) { DrawRowBox(o, view); return; }
            if (o.wrap != null)
            {
                if (o.wrap.part == null || Event.current.type != EventType.Repaint) return;
                DrawWrappedOutline(o.wrap, new Pick { point = o.world, view = o.view }, BoxOf(o), view, new Color(1f, .85f, .2f, .95f),
                    o.wrapAcross, o.wrapOffset, o.wrapAcross ? o.wing : default(WingFloor));
            }
            else
                for (int i = 0; i < 4; i++)
                    if (TryHandleScreen(o, i, view, out Vector2 a) && TryHandleScreen(o, (i + 1) % 4, view, out Vector2 b))
                        Line(a, b, new Color(1f, .85f, .2f, .95f), 2);
            if (cropMode) DrawUncroppedOutline(o, view);
            if (!cropMode && TryHandleScreen(o, 6, view, out Vector2 top) && TryHandleScreen(o, 8, view, out Vector2 rot))
                Line(top, rot, new Color(1f, .85f, .2f, .8f), 1);
            for (int h = 0; h <= (cropMode ? 7 : 8); h++)
            {
                if (!TryHandleScreen(o, h, view, out Vector2 p)) continue;
                float s = h == 8 ? 6 : h < 4 ? 5 : 4;
                var colour = GUI.color;
                GUI.color = cropMode ? new Color(1f, .5f, .1f) : h == 8 ? new Color(.3f, 1f, .5f) : Color.white;
                GUI.DrawTexture(new Rect(p.x - s, p.y - s, s * 2, s * 2), Texture2D.whiteTexture);
                GUI.color = colour;
            }
        }
        // The whole picture, so the trimmed part stays visible while cropping.
        void DrawUncroppedOutline(PaintObject o, Rect view)
        {
            var colour = new Color(1f, 1f, 1f, .45f);
            if (o.wrap != null)
            {
                var box = BoxOf(o); box.CropL = box.CropR = box.CropT = box.CropB = 0;
                DrawWrappedOutline(o.wrap, new Pick { point = o.world, view = o.view }, box, view, colour,
                    o.wrapAcross, o.wrapOffset, o.wrapAcross ? o.wing : default(WingFloor));
                return;
            }
            float w = o.widthM / 2, h = o.heightM / 2;
            var corners = new[] { new Vector2(-w, -h), new Vector2(w, -h), new Vector2(w, h), new Vector2(-w, h) };
            for (int i = 0; i < 4; i++)
                if (ToScreen(LocalToWorld(o, corners[i]), view, out Vector2 a) && ToScreen(LocalToWorld(o, corners[(i + 1) % 4]), view, out Vector2 b))
                    Line(a, b, colour, 1);
        }
        int HandleAt(Vector2 mouse, Rect view)
        {
            if (PointMode || selected == null || !selected.visible || selected.src == null || selected.rowCount > 0) return -1;
            int best = -1; float bd = 11;
            for (int h = 0; h <= (cropMode ? 7 : 8); h++)
            {
                if (!TryHandleScreen(selected, h, view, out Vector2 pos)) continue;
                float d = (pos - mouse).magnitude;
                if (d < bd) { bd = d; best = h; }
            }
            return best;
        }
        Vector2 dragWrapOffset;
        bool HandleCoordinates(PaintObject o, Vector3 centre, Vector2 offset, Vector2 normalised, out P2 point)
        {
            if (o.wrap == null) return PlanePoint(o.view, centre, normalised, out point);
            point = default(P2);
            if (o.wrap.part == null) return false;
            var map = MapImage(o.wrap, centre, o.view, o.wrapAcross ? o.wing : default(WingFloor));
            var ray = ViewRay(normalised);
            float x = 0, y = 0;
            bool found = Raycast(ray, out Pick hit) && WrapCoordinates(o, map, hit, out x, out y);
            if (!found && map.wing.On && WrappedObjectPick(o.wrap, true, map, offset.x, offset.y, out Pick level))
            {
                var plane = new Plane(frames[0].normal, level.point + Shift);
                found = plane.Raycast(ray, out float far) && map.Coordinates(ray.GetPoint(far) - Shift, true, out x, out y);
            }
            if (found || map.Pointer(ray.origin - Shift, ray.direction, out x, out y))
            {
                point = new P2(x - offset.x, y - offset.y);
                return true;
            }
            return false;
        }
        // Mouse position on a view plane through origin, as (right, up) from that origin.
        bool PlanePoint(int view, Vector3 origin, Vector2 normalised, out P2 point)
        {
            point = new P2(0, 0); var f = frames[view]; Ray ray = ViewRay(normalised); var plane = new Plane(f.normal, origin + Shift); float t;
            if (!plane.Raycast(ray, out t)) return false; Vector3 d = ray.GetPoint(t) - Shift - origin; point = new P2(Vector3.Dot(d, f.right), Vector3.Dot(d, f.up)); return true;
        }
        void BeginHandle(int h, Vector2 normalised)
        {
            var o = selected; P2 press; if (o == null || !HandleCoordinates(o, o.world, o.wrapOffset, normalised, out press)) return;
            handleDrag = h; handleMoved = false; dragCentre = o.world; var q = Pair(o); if (q != null) dragPairCentre = q.world;
            dragWrapOffset = o.wrapOffset;
            drag = new ObjectTransform.Drag(BoxOf(o), h, press);
        }
        // Shift: invert "keep proportions" (snap when rotating). Alt: resize from the centre.
        void DragHandle(Vector2 normalised, bool shift, bool alt)
        {
            var o = selected; P2 p; if (o == null || drag == null || !HandleCoordinates(o, dragCentre, dragWrapOffset, normalised, out p)) return;
            if (!handleMoved) { ObjectUndoPoint(); handleMoved = true; o = selected; } MarkObject(o);
            if (handleDrag == ObjectTransform.RotateHandle) o.rotation = drag.Turn(p, shift);
            else if (cropMode) { drag.Crop(p, out o.cropL, out o.cropR, out o.cropT, out o.cropB); SyncPair(o); MarkObject(o); return; }
            else
            {
                drag.Resize(p, o.lockAspect != shift, alt, out float w, out float h, out P2 c);
                if (o.wrapAcross && o.wrap != null) o.wrapOffset = dragWrapOffset + new Vector2(c.x, c.y);
                else if (o.wrap != null)
                {
                    if (WrappedPick(o.wrap, MapImage(o.wrap, dragCentre, o.view), c.x, c.y, out Pick hit)) SetWrappedAnchor(o, hit);
                    else { MarkObject(o); return; }
                }
                else { var f = frames[o.view]; SetCentre(o, dragCentre + f.right * c.x + f.up * c.y); }
                o.widthM = w; o.heightM = h;
            }
            if (o.wrap != null)
            {
                if (handleDrag != ObjectTransform.RotateHandle) MovePair(o);
                SyncPair(o);
            }
            else { SyncSize(o); FollowPair(o); }
            MarkObject(o);
        }
        // The mirrored copy moves by the mirror image of the same offset.
        void FollowPair(PaintObject o)
        {
            if (o != null && o.wrapAcross && o.wrap != null) { MovePair(o); return; }
            if (o != null && o.ring != 0) { MoveRing(o); return; }
            var q = Pair(o); if (q == null) return; MarkObject(q); Vector3 d = o.world - dragCentre;
            SetCentre(q, dragPairCentre + Symmetry.Reflect(d, GroupDirection(o))); MarkObject(q);
        }
        void SyncSize(PaintObject o) { if (o != null && o.ring != 0) { foreach (var member in Twins(o)) { MarkObject(member); member.widthM = o.widthM; member.heightM = o.heightM; MarkObject(member); } return; } var q = Pair(o); if (q == null) return; MarkObject(q); q.widthM = o.widthM; q.heightM = o.heightM; Mirrorize(q, o); MarkObject(q); }

        // Special folders can be empty on macOS and Linux; fall back to the same-named folder in the home directory, then the home directory itself.
        static string FirstFolder(string name, Environment.SpecialFolder special)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), dir = Environment.GetFolderPath(special);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && (special != Environment.SpecialFolder.UserProfile || name == "Home")) return dir;
            if (!string.IsNullOrEmpty(home)) { string combined = Path.Combine(home, name); if (Directory.Exists(combined)) return combined; if (Directory.Exists(home)) return home; }
            return string.IsNullOrEmpty(dir) ? "/" : dir;
        }

        bool LoadImageInto(PaintObject o, string file)
        {
            Color32[] pixels; int w, h; string error; if (!ReadPictureFile(file, out pixels, out w, out h, out error)) { objectStatus = fileError = error; Debug.LogWarning("[Studio] picture refused: " + Path.GetFileName(file) + ": " + error); return false; }
            SetPicture(o, pixels, w, h, file);
            return true;
        }
        void SetPicture(PaintObject o, Color32[] pixels, int w, int h, string file)
        {
            o.src = pixels; o.sw = w; o.sh = h; o.path = file; o.heightM = o.widthM * h / w;
            if (o.heightM > ObjectTransform.MaxSize) { o.widthM *= ObjectTransform.MaxSize / o.heightM; o.heightM = ObjectTransform.MaxSize; } // very tall pictures start within the size limit
            if (!o.renamed) o.name = "Image: " + Path.GetFileName(file); objectStatus = "Loaded " + Path.GetFileName(file) + " (" + w + " x " + h + ").";
        }

        // ---------- saving objects in the livery file ----------
        static string Flt(float v) { return v.ToString("0.#####", CultureInfo.InvariantCulture); }
        ConfigNode ObjectToNode(PaintObject o, out byte[] png)
        {
            png = null; var n = new ConfigNode("OBJECT"); var pm = mats[Mathf.Clamp(o.mat, 0, mats.Count - 1)];
            n.AddValue("id", o.id); n.AddValue("pairId", o.pairId); if (o.ring != 0) { n.AddValue("ring", o.ring); n.AddValue("slot", o.slot); n.AddValue("slots", o.slots); } n.AddValue("kind", o.kind.ToString()); n.AddValue("name", o.name); n.AddValue("renamed", o.renamed); n.AddValue("visible", o.visible); n.AddValue("view", o.view);
            if (o.hasSymmetry) { n.AddValue("symPivot", ConfigNode.WriteVector(o.symPivot)); n.AddValue("symDirection", ConfigNode.WriteVector(o.symDirection)); }
            if (o.wrap != null)
            {
                n.AddValue("wrapPart", o.wrap.partName); n.AddValue("wrapPid", o.wrap.persistentId); n.AddValue("wrapCraftId", o.wrap.craftId);
                n.AddValue("wrapCentre", ConfigNode.WriteVector(o.wrap.localCentre)); n.AddValue("wrapRadius", Flt(o.wrap.radius));
                if (o.wrap.profiled) n.AddValue("wrapProfiled", true);
                n.AddValue("wrapArc", Flt(o.wrap.arcSign)); n.AddValue("wrapAxial", Flt(o.wrap.axialSign));
                n.AddValue("wrapOffset", ConfigNode.WriteVector(o.wrapOffset));
            }
            if (Wraps(o.kind)) { n.AddValue("surfaceFit", o.surfaceFit); n.AddValue("wrapAcross", o.wrapAcross); if (o.wing.On) { n.AddValue("wingPoint", ConfigNode.WriteVector(o.wing.Point)); n.AddValue("wingNormal", ConfigNode.WriteVector(o.wing.Normal)); } }
            n.AddValue("world", ConfigNode.WriteVector(o.world)); n.AddValue("normal", ConfigNode.WriteVector(o.normal)); n.AddValue("size", ConfigNode.WriteVector(new Vector2(o.widthM, o.heightM)));
            if (o.rowOf != 0) n.AddValue("rowOf", o.rowOf);
            if (o.rowCount > 0) { n.AddValue("rowCount", o.rowCount); n.AddValue("rowRows", o.rowRows); n.AddValue("rowSpan", ConfigNode.WriteVector(o.rowSpan)); n.AddValue("rowEye", ConfigNode.WriteVector(o.rowEye)); n.AddValue("rowRight", ConfigNode.WriteVector(o.rowRight)); n.AddValue("rowUp", ConfigNode.WriteVector(o.rowUp)); }
            n.AddValue("paintBehind", o.paintBehind); n.AddValue("rotation", Flt(o.rotation)); n.AddValue("opacity", Flt(o.opacity)); n.AddValue("flipH", o.flipH); n.AddValue("flipV", o.flipV); if (o.awaitsCopy) n.AddValue("awaitsCopy", true); if (o.mirrorArt) n.AddValue("mirrorArt", true); if (o.reflected) n.AddValue("reflected", true); n.AddValue("lockAspect", o.lockAspect);
            n.AddValue("crop", ConfigNode.WriteVector(new Vector4(o.cropL, o.cropR, o.cropT, o.cropB))); n.AddValue("tint", ConfigNode.WriteColor(o.tint)); n.AddValue("useTint", o.useTint);
            n.AddValue("matSpec", Flt(pm.spec)); n.AddValue("matGloss", Flt(pm.gloss)); n.AddValue("matMetal", Flt(pm.metal));
            if (o.kind == ObjKind.Text)
            {
                n.AddValue("text", (o.text ?? "").Replace("\r", "").Replace("\n", "\\n")); n.AddValue("font", o.font); n.AddValue("fontPx", Flt(o.fontPx)); n.AddValue("bold", o.bold); n.AddValue("italic", o.italic);
                n.AddValue("textColor", ConfigNode.WriteColor(o.textColor)); n.AddValue("outlineColor", ConfigNode.WriteColor(o.outlineColor)); n.AddValue("outlineW", Flt(o.outlineW)); n.AddValue("align", o.align); n.AddValue("spacing", Flt(o.spacing)); n.AddValue("lineSpacing", Flt(o.lineSpacing));
            }
            else if (o.kind == ObjKind.Shape) { if (IsFree(o)) n.AddValue("points", FreeShape.Write(o.points)); n.AddValue("shape", o.shape); n.AddValue("fill", ConfigNode.WriteColor(o.fill)); n.AddValue("outline", ConfigNode.WriteColor(o.outline)); n.AddValue("shapeOutline", Flt(o.shapeOutline)); }
            else if (o.src != null)
            {
                n.AddValue("path", o.path ?? ""); var tex = PaintKit.NewCanvas(o.sw, o.sh); tex.SetPixels32(o.src); tex.Apply(); png = ImageConversion.EncodeToPNG(tex); Destroy(tex);
            }
            return n;
        }
        static float F(ConfigNode n, string key, float fallback) { return Num(n.GetValue(key), fallback); }
        static bool B(ConfigNode n, string key, bool fallback) { string v = n.GetValue(key); return v == null ? fallback : v == "True"; }
        PaintObject ObjectFromNode(ConfigNode n, byte[] png)
        {
            ObjKind kind; try { kind = (ObjKind)Enum.Parse(typeof(ObjKind), n.GetValue("kind") ?? "Text"); } catch { kind = ObjKind.Text; }
            var o = new PaintObject { kind = kind, id = (int)F(n, "id", 0), pairId = (int)F(n, "pairId", 0), ring = (int)F(n, "ring", 0), slot = (int)F(n, "slot", 0), slots = (int)F(n, "slots", 0), name = n.GetValue("name") ?? "Object", renamed = B(n, "renamed", false), visible = B(n, "visible", true), view = Mathf.Clamp((int)F(n, "view", 0), 0, 3) };
            o.hasSymmetry = n.HasValue("symPivot") && n.HasValue("symDirection");
            if (o.hasSymmetry) { o.symPivot = ConfigNode.ParseVector3(n.GetValue("symPivot")); o.symDirection = Symmetry.Unit(ConfigNode.ParseVector3(n.GetValue("symDirection")), o.ring != 0 ? Vector3.up : Vector3.right); }
            o.world = ConfigNode.ParseVector3(n.GetValue("world") ?? "0,0,0"); o.normal = ConfigNode.ParseVector3(n.GetValue("normal") ?? "0,1,0"); var size = ConfigNode.ParseVector2(n.GetValue("size") ?? "1,1"); o.widthM = size.x; o.heightM = size.y;
            o.paintBehind = B(n, "paintBehind", true); o.rotation = F(n, "rotation", 0); o.opacity = F(n, "opacity", 1); o.flipH = B(n, "flipH", false); o.flipV = B(n, "flipV", false); o.awaitsCopy = B(n, "awaitsCopy", false); o.mirrorArt = B(n, "mirrorArt", false); o.reflected = B(n, "reflected", false); o.lockAspect = B(n, "lockAspect", true);
            if (n.HasValue("crop")) { var c = ConfigNode.ParseVector4(n.GetValue("crop")); o.cropL = c.x; o.cropR = c.y; o.cropT = c.z; o.cropB = c.w; }
            if (n.HasValue("tint")) o.tint = ConfigNode.ParseColor(n.GetValue("tint")); o.useTint = B(n, "useTint", false);
            float spec = F(n, "matSpec", -1); o.mat = spec >= 0 ? MaterialIndex(spec, F(n, "matGloss", .5f), F(n, "matMetal", 0), true) : (byte)0;
            o.uv = UV(frames[o.view], o.world);
            if (kind == ObjKind.Text)
            {
                o.text = (n.GetValue("text") ?? "Text").Replace("\\n", "\n"); o.font = n.GetValue("font") ?? "Arial"; o.fontPx = F(n, "fontPx", 120); o.bold = B(n, "bold", false); o.italic = B(n, "italic", false);
                if (n.HasValue("textColor")) o.textColor = ConfigNode.ParseColor(n.GetValue("textColor")); if (n.HasValue("outlineColor")) o.outlineColor = ConfigNode.ParseColor(n.GetValue("outlineColor"));
                o.outlineW = F(n, "outlineW", 0); o.align = (int)F(n, "align", 1); o.spacing = F(n, "spacing", 0); o.lineSpacing = F(n, "lineSpacing", 1); if (!RenderText(o)) return null;
            }
            else if (kind == ObjKind.Shape)
            {
                o.shape = (int)F(n, "shape", 0); o.points = FreeShape.Read(n.GetValue("points")); if (o.shape == ShapeGeometry.Custom && o.points == null) return null; if (n.HasValue("fill")) o.fill = ConfigNode.ParseColor(n.GetValue("fill")); if (n.HasValue("outline")) o.outline = ConfigNode.ParseColor(n.GetValue("outline")); o.shapeOutline = F(n, "shapeOutline", 0); if (!RenderShape(o)) return null;
            }
            else
            {
                o.path = n.GetValue("path") ?? ""; Color32[] px_; int w, h; if (png == null || !LoadImageBytes(png, out px_, out w, out h)) return null; o.src = px_; o.sw = w; o.sh = h;
            }
            if (Wraps(kind)) LoadWrap(n, o);
            return o;
        }
        void LoadWrap(ConfigNode n, PaintObject o)
        {
            float radius = F(n, "wrapRadius", 0);
            if (n.HasValue("wrapPart") && radius >= .12f && !float.IsInfinity(radius) && n.HasValue("wrapCentre"))
            {
                uint.TryParse(n.GetValue("wrapPid"), out uint pid);
                uint.TryParse(n.GetValue("wrapCraftId"), out uint cid);
                string name = n.GetValue("wrapPart");
                var host = partIndex.Find(p => p.partInfo.name == name && pid != 0 && p.persistentId == pid) ??
                    partIndex.Find(p => p.partInfo.name == name && cid != 0 && p.craftID == cid);
                // Reidentified parts can recover from the saved point on a matching surface.
                if (host == null && Raycast(new Ray(o.world + Shift + o.normal * .16f, -o.normal), out Pick nearby) &&
                    nearby.clone.part.partInfo.name == name && (nearby.point - o.world).sqrMagnitude < .0144f)
                {
                    host = nearby.clone.part;
                    pid = host.persistentId;
                    cid = host.craftID;
                }
                o.wrap = new ImageWrap { part = host, persistentId = pid, craftId = cid, partName = name,
                    radius = radius, localCentre = ConfigNode.ParseVector3(n.GetValue("wrapCentre")), profiled = B(n, "wrapProfiled", false),
                    arcSign = SavedWrapSign(n, "wrapArc"), axialSign = SavedWrapSign(n, "wrapAxial") };
                PinWrapAxes(o.wrap, o.world, o.view);
                if (n.HasValue("wrapOffset")) o.wrapOffset = ConfigNode.ParseVector2(n.GetValue("wrapOffset"));
            }
            o.surfaceFit = Enum.TryParse(n.GetValue("surfaceFit"), out ImageSurface fit) && Enum.IsDefined(typeof(ImageSurface), fit) ?
                fit : o.wrap != null ? ImageSurface.Wrap : ImageSurface.Flat;
            o.wrapAcross = B(n, "wrapAcross", false);
            int.TryParse(n.GetValue("rowOf"), out o.rowOf);
            if (int.TryParse(n.GetValue("rowCount"), out o.rowCount) && o.rowCount > 0 && n.HasValue("rowSpan") && n.HasValue("rowEye") && n.HasValue("rowRight") && n.HasValue("rowUp"))
            {
                if (!int.TryParse(n.GetValue("rowRows"), out o.rowRows)) o.rowRows = 1;
                o.rowSpan = ConfigNode.ParseVector2(n.GetValue("rowSpan")); o.rowEye = ConfigNode.ParseVector3(n.GetValue("rowEye")); o.rowRight = ConfigNode.ParseVector3(n.GetValue("rowRight")); o.rowUp = ConfigNode.ParseVector3(n.GetValue("rowUp"));
            }
            else o.rowCount = 0;
            if (n.HasValue("wingPoint") && n.HasValue("wingNormal"))
                o.wing = new WingFloor { On = true, Point = ConfigNode.ParseVector3(n.GetValue("wingPoint")), Normal = ConfigNode.ParseVector3(n.GetValue("wingNormal")) };
        }
        static float SavedWrapSign(ConfigNode node, string key)
        {
            float value = F(node, key, 0);
            return value == 1 || value == -1 ? value : 0;
        }
        void LoadObjects(LiveryPainter painter)
        {
            foreach (var rec in painter.ObjectRecords)
            {
                try { var o = ObjectFromNode(rec.node, rec.png); if (o == null) continue; if (o.id <= 0) o.id = nextObjectId; nextObjectId = Mathf.Max(nextObjectId, o.id + 1); paintObjects.Add(o); }
                catch (Exception e) { Debug.LogWarning("[Paint3D] could not restore an object: " + e.Message); }
            }
            if (paintObjects.Count > 0) { for (int v = 0; v < 4; v++) MarkAll(v); }
        }

    }
}
