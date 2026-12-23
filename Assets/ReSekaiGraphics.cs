using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
[InitializeOnLoad]
#endif
static class ReSekaiGraphics
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Configure() => GraphicsSettings.useScriptableRenderPipelineBatching = false;
    #if UNITY_EDITOR
    static ReSekaiGraphics()
    {
        Set(BuildTarget.StandaloneWindows64, GraphicsDeviceType.OpenGLCore);
        Set(BuildTarget.StandaloneLinux64, GraphicsDeviceType.OpenGLCore);
        Set(BuildTarget.Android, GraphicsDeviceType.OpenGLES3);
        // macOS: Metal only. Unity has no OpenGLCore on Apple Silicon; the bundles come from the iOS route (Metal programs).
        Set(BuildTarget.StandaloneOSX, GraphicsDeviceType.Metal);
        Configure();
    }
    static void Set(BuildTarget target, GraphicsDeviceType api)
    {
        var current = PlayerSettings.GetGraphicsAPIs(target);
        if (PlayerSettings.GetUseDefaultGraphicsAPIs(target) || current.Length != 1 || current[0] != api)
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
            PlayerSettings.SetGraphicsAPIs(target, new[] { api });
        }
    }
    #endif
}