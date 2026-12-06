using System;
using System.IO;
using UnityEngine;

namespace LiveryStudio
{
    public sealed partial class LiveryPainter
    {
        static void SaveThumbnail(string folder, byte[] thumbnail)
        {
            if (thumbnail == null) return;
            string path = Path.Combine(folder, "thumb.png"), temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                LiveryArchive.WriteNew(temp, thumbnail);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception e) { Debug.LogWarning("[Studio] saving thumbnail: " + e.Message); }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception e) { Debug.LogWarning("[Studio] cleaning up thumbnail: " + e.Message); }
            }
        }
    }

    public sealed partial class Paint3D
    {
        internal byte[] LiveryThumbnail()
        {
            if (cam == null || !ready) return null;
            const int width = 384, height = 196; // matches the explorer tile
            var original = cam.targetTexture;
            var active = RenderTexture.active;
            float aspect = cam.aspect, near = cam.nearClipPlane, far = cam.farClipPlane;
            float oldYaw = yaw, oldPitch = pitch, oldDistance = dist;
            Vector3 oldTarget = target;
            RenderTexture image = null;
            Texture2D pixels = null;
            bool wasShown = maskAlwaysShown; var wasTool = tool;
            try
            {
                // the mask highlight is a studio aid, not part of the livery
                if (MaskShown) { maskAlwaysShown = false; if (tool == Tool.Protect) tool = Tool.Select; ShowMaskNow(); }
                image = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
                cam.targetTexture = image;
                cam.aspect = (float)width / height;
                // aircraft: front left quarter, slightly above
                yaw = RocketLayout ? 215 : 122;
                pitch = RocketLayout ? 12 : 17;
                FrameCraft();
                UpdateCamera();
                cam.Render();
                RenderTexture.active = image;
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                return ImageConversion.EncodeToPNG(pixels);
            }
            catch (Exception e) { Debug.LogWarning("[Studio] capturing thumbnail: " + e.Message); return null; }
            finally
            {
                maskAlwaysShown = wasShown; tool = wasTool; ShowMaskNow();
                RestoreLight(cam);
                RenderTexture.active = active;
                cam.targetTexture = original;
                cam.aspect = aspect;
                yaw = oldYaw;
                pitch = oldPitch;
                dist = oldDistance;
                target = oldTarget;
                UpdateCamera();
                cam.nearClipPlane = near;
                cam.farClipPlane = far;
                if (pixels != null) Destroy(pixels);
                if (image != null) RenderTexture.ReleaseTemporary(image);
            }
        }
    }
}
