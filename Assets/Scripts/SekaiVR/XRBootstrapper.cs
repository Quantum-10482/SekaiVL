using Sekai.Core.VirtualLive;
using UnityEngine;
using Unity.XR.CoreUtils;

namespace Sekai.VR
{
	// Phase-1 generic OpenXR stereo rig (NO Meta SDK needed for binocular rendering). Builds a Unity
	// XR Origin at runtime and points it at Sekai's live camera so the OpenXR loader renders both
	// eyes with HMD head tracking on Quest. Only active on Android. Passthrough (real-world) is a
	// separate later step that needs com.meta.xr.sdk.core (OVRPassthroughLayer).
	public static class XRBootstrapper
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Init()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return;
			}
			GameObject go = new GameObject("SekaiVR XR Origin Root");
			Object.DontDestroyOnLoad(go);
			go.AddComponent<XRBootstrapperRunner>();
		}
	}

	internal sealed class XRBootstrapperRunner : MonoBehaviour
	{
		private XROrigin origin;
		private VirtualLiveController controller;
		private Camera bound;
		private float lastScan;

		private void Awake()
		{
			try
			{
				origin = gameObject.AddComponent<XROrigin>();
				origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;
			}
			catch (System.Exception e)
			{
				Debug.LogWarning("[SekaiVR] XROrigin create failed: " + e.Message);
			}
		}

		private void Update()
		{
			try
			{
				if (origin == null)
				{
					return;
				}
				if (Time.unscaledTime - lastScan > 0.5f)
				{
					lastScan = Time.unscaledTime;
					if (bound == null)
					{
						controller = FindObjectOfType<VirtualLiveController>();
						if (controller != null && controller.VirtualLiveCameraManager != null)
						{
							Camera cam = controller.VirtualLiveCameraManager.Camera;
							if (cam != null)
							{
								bind(cam);
							}
						}
					}
				}
			}
			catch (System.Exception e)
			{
				// Never let XR rig wiring hang/crash startup; log once-ish and continue.
				if (Time.unscaledTime - lastErr > 3f) { lastErr = Time.unscaledTime; Debug.LogWarning("[SekaiVR] XRBootstrapper: " + e.Message); }
			}
		}

		private float lastErr;

		private void bind(Camera cam)
		{
			// Make the live camera the XR eye camera; keep world scale so the live content is in view.
			cam.transform.SetParent(origin.transform, worldPositionStays: true);
			origin.Camera = cam;
			bound = cam;
			Debug.Log("[SekaiVR] bound live camera to XR Origin for stereo: " + cam.name);
		}
	}
}
