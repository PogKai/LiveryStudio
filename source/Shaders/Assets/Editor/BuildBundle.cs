using System.IO;
using UnityEditor;
using UnityEngine.Rendering;

public static class BuildBundle
{
    // One bundle per platform, holding the graphics APIs KSP can run with there.
    [MenuItem("Livery Studio/Build Shader Bundles")]
    public static void Build()
    {
        foreach (var path in new[] { "Assets/Shaders/LiveryOverlay.shader", "Assets/Shaders/LiveryCutout.shader", "Assets/Shaders/LiveryCutout4.shader" }) AssetImporter.GetAtPath(path).assetBundleName = "liverystudio";
        One(BuildTarget.StandaloneWindows64, "liverystudio", GraphicsDeviceType.Direct3D11, GraphicsDeviceType.OpenGLCore);
        One(BuildTarget.StandaloneLinux64, "liverystudio-linux", GraphicsDeviceType.OpenGLCore, GraphicsDeviceType.Vulkan);
        One(BuildTarget.StandaloneOSX, "liverystudio-osx", GraphicsDeviceType.Metal, GraphicsDeviceType.OpenGLCore);
        UnityEngine.Debug.Log("Livery Studio shader bundles built for Windows, Linux, and macOS.");
    }

    static void One(BuildTarget target, string name, params GraphicsDeviceType[] apis)
    {
        PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
        PlayerSettings.SetGraphicsAPIs(target, apis);
        string folder = "Bundles/" + target;
        Directory.CreateDirectory(folder);
        if (BuildPipeline.BuildAssetBundles(folder, BuildAssetBundleOptions.ChunkBasedCompression, target) == null)
            throw new System.Exception("bundle build failed for " + target);
        File.Copy(folder + "/liverystudio", "Bundles/" + name, true);
    }
}
