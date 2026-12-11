using Sekai.Core.VirtualLive;
using UnityEngine;

namespace Sekai.VR
{
	// Turns on passthrough (see-through) rendering at runtime, Android/Quest only, and only while a
	// live performance is loaded (so the 2D boot/dashboard stays opaque). This is the render-side
	// foundation: it makes Sekai's custom URP renderer emit a transparent background. Compositing the
	// real-world camera underneath still needs the Meta passthrough layer (OVRPassthroughLayer /
	// meta-openxr) wired in the scene at build time (see BUILD.md §16).
	//
	// Cross-assembly: Assembly-CSharp auto-references the URP assembly, so this can set
	// Sekai.Rendering.SekaiPassthrough.Enabled, which the render passes read.
	public static class PassthroughBootstrapper
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Init()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return;
			}
			// OFF from C5a on: this legacy planar passthrough path nulls the skybox and rewrites every live camera's
			// clear color; the real-alpha coverage-mask path in XRSandboxDriver supersedes it. Opt-in only.
			if (PlayerPrefs.GetInt("SEKAI_LEGACY_PASSTHROUGH", 0) != 1) { Debug.Log("[SekaiVR] PassthroughBootstrapper disabled (C5a mask path)"); return; }
			GameObject go = new GameObject("SekaiVR Passthrough");
			Object.DontDestroyOnLoad(go);
			go.AddComponent<PassthroughRunner>();
		}
	}

	internal sealed class PassthroughRunner : MonoBehaviour
	{
		private const float ScanInterval = 0.5f;
		private VirtualLiveController controller;
		private float lastScan;

		private void LateUpdate()
		{
			try
			{
				if (Time.unscaledTime - lastScan > ScanInterval)
				{
					lastScan = Time.unscaledTime;
					controller = FindObjectOfType<VirtualLiveController>();
				}

				bool live = controller != null;
				global::Sekai.Rendering.SekaiPassthrough.Enabled = live;
				if (!live)
				{
					return;
				}

				RenderSettings.skybox = null;
				global::UnityEngine.Camera[] cams = controller.GetComponentsInChildren<global::UnityEngine.Camera>(true);
				for (int i = 0; i < cams.Length; i++)
				{
					global::UnityEngine.Camera c = cams[i];
					c.clearFlags = global::UnityEngine.CameraClearFlags.SolidColor;
					c.backgroundColor = new global::UnityEngine.Color(0f, 0f, 0f, 0f);
				}
				// OVRPassthroughLayer(underlay) is attached by XRBootstrapper on the rig; this runner
				// only makes the render transparent (clear a=0 + no skybox).
			}
			catch (System.Exception e)
			{
				if (Time.unscaledTime - lastErr > 3f) { lastErr = Time.unscaledTime; Debug.LogWarning("[SekaiVR] PassthroughRunner: " + e.Message); }
			}
		}

		private float lastErr;
	}
}
