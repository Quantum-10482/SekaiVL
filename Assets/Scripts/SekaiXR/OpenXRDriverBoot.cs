// Bootstraps the raw-OpenXR manual per-eye driver inside the SekaiVL fork (C1 = loop-in-fork validation).
// Spawns XRSandboxDriver (ported from D:\XRSandbox) once at boot on Android. The driver owns the OpenXR
// session/swapchains/frame loop, suppresses the app's own cameras, renders two eye cameras (currently with
// synthetic parallax cubes -> deterministic LR_meanAbsDiff>0) and presents via xrEndFrame.
// Android-only; inert elsewhere. Kill switch: PlayerPrefs.SetInt("SEKAI_OPENXR", 0).
using UnityEngine;

namespace XRSandbox
{
    public static class OpenXRDriverBoot
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
#if SEKAI_2D
            // 2D download build: never run the OpenXR driver (no VR session; it would disable the dashboard camera).
            return;
#else
            if (Application.platform != RuntimePlatform.Android) return;
            if (PlayerPrefs.GetInt("SEKAI_OPENXR", 1) != 1) { Debug.Log("[XRsb] driver disabled by flag"); return; }
            if (Object.FindObjectOfType<XRSandboxDriver>() != null) return; // single instance
            GameObject go = new GameObject("SekaiXR OpenXR Driver");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<XRSandboxDriver>();
            Debug.Log("[XRsb] driver spawned (C1 loop-in-fork; synthetic parallax content)");
#endif
        }
    }
}
