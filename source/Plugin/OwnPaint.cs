using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace LiveryStudio
{
    // The paint path: pieces become meshes with baked projected UVs, drawn with our own shaders.
    static class OwnPaint
    {
        static Shader shader, cutoutShader, batchShader; static bool tried;
        internal const float DepthScale = 30f;
        public static int Seen, KeptTris, DroppedRect, DroppedDepth, DroppedSteep; // counters for the build log
        public static string Stats() { string t = "triangles seen " + Seen + ", kept " + KeptTris + ", off the picture " + DroppedRect + ", outside depth " + DroppedDepth + ", too steep " + DroppedSteep; Seen = KeptTris = DroppedRect = DroppedDepth = DroppedSteep = 0; return t; }

        public static bool Active { get { return Shader != null; } }
        public static bool CanBatch { get { return Active && batchShader != null && batchShader.isSupported && cutoutShader != null; } }

        static Shader Shader
        {
            get
            {
                if (tried) return shader; tried = true;
                // each platform has its own compiled bundle
                string name = Application.platform == RuntimePlatform.LinuxPlayer ? "liverystudio-linux" : Application.platform == RuntimePlatform.OSXPlayer ? "liverystudio-osx" : "liverystudio";
                string path = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/LiveryStudio/Shaders/" + name);
                if (!File.Exists(path)) { Debug.LogWarning("[OwnPaint] shader bundle missing: " + path); return null; }
                var bundle = AssetBundle.LoadFromFile(path);
                if (bundle == null) { Debug.LogWarning("[OwnPaint] shader bundle did not load"); return null; }
                var all = bundle.LoadAllAssets<Shader>(); shader = all.FirstOrDefault(x => x.name == "LiveryStudio/Overlay"); cutoutShader = all.FirstOrDefault(x => x.name == "LiveryStudio/Cutout"); batchShader = all.FirstOrDefault(x => x.name == "LiveryStudio/Cutout4");
                Debug.Log("[OwnPaint] shader " + (shader == null ? "not found in bundle" : shader.name + (shader.isSupported ? "" : " (not supported here)")) + "; cutout " + (cutoutShader == null ? "missing" : cutoutShader.isSupported ? "ok" : "unsupported") + "; batch " + (batchShader == null ? "missing" : batchShader.isSupported ? "ok" : "unsupported") + "; bundle holds " + all.Length + " shaders");
                if (shader != null && !shader.isSupported) shader = null;
                return shader;
            }
        }

        public static bool Eligible(Renderer r)
        {
            var m = r.sharedMaterial; if (m == null || m.shader == null) return false;
            string name = m.shader.name; if (name.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return m.renderQueue < 3000;
        }

        // True for gradients or see-through paint, which need blending. A smoothed hard edge alone is drawn solid.
        public static bool SoftAlpha(Texture2D t)
        {
            return t != null && SoftAlpha(t.GetPixels32(), t.width, t.height);
        }

        internal static bool SoftAlpha(Color32[] pixels, int w, int h)
        {
            const int Reach = 2; long visible = 0, broad = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte a = pixels[y * w + x].a; if (a < 8) continue;
                    visible++; if (a >= 247) continue;
                    bool solid = false, clear = false;
                    for (int ny = Math.Max(0, y - Reach); ny <= Math.Min(h - 1, y + Reach); ny++)
                        for (int nx = Math.Max(0, x - Reach); nx <= Math.Min(w - 1, x + Reach); nx++)
                        { byte n = pixels[ny * w + nx].a; solid |= n >= 247; clear |= n < 8; }
                    if (!solid || !clear) broad++;
                }
            return broad > Math.Max(32, Math.Min(visible / 50, 600));
        }

        // The solid shader's default, so blended and solid paint match.
        const float PaintBrightness = .77f;

        public static Material NewMaterial(Texture texture, float opacity, float cutoff, bool fullSkin, float spec, float gloss, float metal, Color tint, int order, bool solid)
        {
            Shader chosen = Shader; bool useCutout = solid && cutoutShader != null && cutoutShader.isSupported;
            var m = new Material(useCutout ? cutoutShader : chosen);
            m.SetTexture("_MainTex", texture); if (!useCutout) { m.SetFloat("_Opacity", opacity); m.SetFloat("_Cutoff", cutoff); } else m.SetFloat("_Cutoff", .5f);
            if (fullSkin) { m.SetColor("_SpecColor", new Color(.015f, .015f, .015f, 1)); m.SetFloat("_Shininess", .03f); }
            if (spec >= 0) PaintKit.ApplyPaintMaterial(m, spec, gloss, metal, tint);
            m.renderQueue = order >= 0 ? 2450 + Mathf.Clamp(order, 0, 49) : 2350; if (!useCutout) m.SetFloat("_Brightness", PaintBrightness);
            return m;
        }


        public static bool CanSplitSoft { get { return Active && cutoutShader != null && cutoutShader.isSupported; } }

        // The fully opaque part of a soft picture, drawn through the solid shader. See docs/design-notes.md, "Blended and solid paint".
        public static Material NewBodyMaterial(Texture texture, bool fullSkin, float spec, float gloss, float metal, Color tint, int order)
        {
            var m = NewMaterial(texture, 1, 0, fullSkin, spec, gloss, metal, tint, order, true);
            m.SetFloat("_Cutoff", .97f);
            return m;
        }
        // Puts a blended material just behind its solid body, so it shows only where the body has none.
        public static void SetBehindBody(Material m) { m.SetFloat("_Push", .0002f); m.SetFloat("_PushPerMetre", .000005f); }

        // One material for up to four pictures; the vertex slot picks which one.
        public static Material NewBatchMaterial(Texture[] textures, bool fullSkin, float spec, float gloss, float metal, Color tint, int order)
        {
            var m = new Material(batchShader);
            for (int i = 0; i < 4; i++) m.SetTexture("_Tex" + i, textures[i]);
            m.SetFloat("_Cutoff", .5f);
            if (fullSkin) { m.SetColor("_SpecColor", new Color(.015f, .015f, .015f, 1)); m.SetFloat("_Shininess", .03f); }
            if (spec >= 0) PaintKit.ApplyPaintMaterial(m, spec, gloss, metal, tint);
            m.renderQueue = order >= 0 ? 2450 + Mathf.Clamp(order, 0, 49) : 2350;
            return m;
        }

        // Joins the pieces' meshes into one; UV1.y carries each piece's slot.
        public static Mesh Combine(List<Mesh> meshes, List<int> slots)
        {
            var instances = new CombineInstance[meshes.Count]; int vertices = 0;
            for (int i = 0; i < meshes.Count; i++)
            {
                var uv2 = meshes[i].uv2; for (int k = 0; k < uv2.Length; k++) uv2[k].y = slots[i]; meshes[i].uv2 = uv2;
                instances[i] = new CombineInstance { mesh = meshes[i], transform = Matrix4x4.identity }; vertices += meshes[i].vertexCount;
            }
            var combined = new Mesh { name = "LiveryPaintBatch" };
            if (vertices > 65000) combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            combined.CombineMeshes(instances, true, false); combined.RecalculateBounds();
            return combined;
        }

        // The piece's frame: x and y span the picture (width, height), z is the depth. UV = (x, y) / size + 0.5. Depth goes to UV1 for the clip in the shader.
        // Triangles wholly outside the picture rectangle or the depth range, or too steep to the projection, are dropped. Returns null when nothing is left.
        public static Mesh Bake(Mesh source, Transform renderer, Transform frame, float width, float height, float depth, float steepLimit)
        {
            if (source == null || !source.isReadable) return null;
            var vertices = source.vertices; var normals = source.normals; var tris = source.GetTriangles(0);
            if (tris.Length == 0) return null;
            Matrix4x4 toFrame = frame.worldToLocalMatrix * renderer.localToWorldMatrix, toWorld = renderer.localToWorldMatrix; Vector3 direction = frame.forward;
            var q = new Vector3[vertices.Length]; var side = new byte[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 p = toFrame.MultiplyPoint3x4(vertices[i]); p.x /= width; p.y /= height; p.z = p.z / (depth * DepthScale); q[i] = p;
                side[i] = (byte)((p.x < -.501f ? 1 : 0) | (p.x > .501f ? 2 : 0) | (p.y < -.501f ? 4 : 0) | (p.y > .501f ? 8 : 0) | (p.z < -.5f ? 16 : 0) | (p.z > .5f ? 32 : 0));
            }
            var remap = new int[vertices.Length]; for (int i = 0; i < remap.Length; i++) remap[i] = -1;
            var keep = new List<int>(tris.Length); var order = new List<int>();
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                Seen++; byte common = (byte)(side[tris[i]] & side[tris[i + 1]] & side[tris[i + 2]]);
                if ((common & 15) != 0) { DroppedRect++; continue; }
                if ((common & 48) != 0) { DroppedDepth++; continue; }
                if (steepLimit > 0f)
                {
                    Vector3 a = toWorld.MultiplyPoint3x4(vertices[tris[i]]), b = toWorld.MultiplyPoint3x4(vertices[tris[i + 1]]), c = toWorld.MultiplyPoint3x4(vertices[tris[i + 2]]);
                    Vector3 n = Vector3.Cross(b - a, c - a); float length = n.magnitude;
                    if (length > 1e-12f && Mathf.Abs(Vector3.Dot(n / length, direction)) < steepLimit) { DroppedSteep++; continue; }
                }
                for (int k = 0; k < 3; k++) { int v = tris[i + k]; if (remap[v] < 0) { remap[v] = order.Count; order.Add(v); } keep.Add(remap[v]); }
            }
            KeptTris += keep.Count / 3;
            if (keep.Count == 0) return null;
            var positions = new Vector3[order.Count]; var outNormals = normals.Length == vertices.Length ? new Vector3[order.Count] : null;
            var uv = new Vector2[order.Count]; var uvDepth = new Vector2[order.Count];
            for (int i = 0; i < order.Count; i++)
            {
                int v = order[i]; positions[i] = vertices[v]; if (outNormals != null) outNormals[i] = normals[v];
                uv[i] = new Vector2(q[v].x + .5f, q[v].y + .5f); uvDepth[i] = new Vector2(q[v].z, 0);
            }
            var mesh = new Mesh { name = "LiveryPaint" };
            mesh.vertices = positions; if (outNormals != null) mesh.normals = outNormals; mesh.uv = uv; mesh.uv2 = uvDepth; mesh.SetTriangles(keep, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
