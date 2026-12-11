using System;
using Sekai.Core.VirtualLive;
using UnityEngine;
using UnityEngine.XR.Management;

namespace Sekai.VR
{
	// Plan A: the app boots as a normal 2D window (dashboard OnGUI + touch; no XR). XR is started only
	// when a live performance begins: start the OpenXR session, build the eye-camera rig, and hand the
	// live camera to it. This decouples the 2D launcher from the VR/passthrough module.
	//
	// Requires XRGeneralSettings.InitManagerOnStart == false (set by VRBuildTool) so Unity does NOT
	// auto-start XR at boot. Runtime start uses public APIs (InitializeLoaderSync/StartSubsystems).
	// NOTE: "2D boot -> switch to immersive XR at runtime on Quest" is the device-verified premise; if
	// Oculus refuses the promotion, fall back to an always-immersive launch with a world-space dashboard.
	public static class XRBootstrapper
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Init()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return;
			}
			// OFF from the raw-OpenXR era on: starting the Unity XR subsystem here would run a second XR display
			// next to XRSandboxDriver and makes PlatformAutoDetect.isXRMobile true (which trims/drops pieces of the
			// original rendering path). The raw driver owns XR now. Opt-in only.
			if (PlayerPrefs.GetInt("SEKAI_UNITY_XR", 0) != 1) { Debug.Log("[SekaiVR] XRBootstrapper disabled (raw OpenXR path)"); return; }
			GameObject go = new GameObject("SekaiVR XR Root");
			UnityEngine.Object.DontDestroyOnLoad(go);
			go.AddComponent<XRBootstrapperRunner>();
		}
	}

	internal sealed class XRBootstrapperRunner : MonoBehaviour
	{
		private VirtualLiveController controller;
		private Camera bound;
		private bool xrStarted;
		private bool rigBuilt;
		private Transform centerEye;
		private object xrOrigin;
		private float lastScan;
		private float lastErr;

		private void Update()
		{
			try
			{
				if (Time.unscaledTime - lastScan < 0.5f) return;
				lastScan = Time.unscaledTime;

				controller = FindObjectOfType<VirtualLiveController>();
				if (controller == null || controller.VirtualLiveCameraManager == null) return;
				Camera cam = controller.VirtualLiveCameraManager.Camera;
				if (cam == null) return;

				if (!xrStarted)
				{
					StartXRSession();
					xrStarted = true;
				}
				if (!rigBuilt)
				{
					BuildRig();
					rigBuilt = true;
				}
				if (bound == null)
				{
					Bind(cam);
				}
			}
			catch (Exception e) { LogErr(e); }
		}

		private void StartXRSession()
		{
			var mgr = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
			if (mgr == null) { Debug.LogWarning("[SekaiVR] no XR manager"); return; }
			if (!mgr.isInitializationComplete)
			{
				mgr.InitializeLoaderSync();
			}
			mgr.StartSubsystems();
			Debug.Log("[SekaiVR] XR session started at live (activeLoaders=" + mgr.activeLoaders.Count + ")");
		}

		private void BuildRig()
		{
			// Prefer Meta OVRCameraRig (eye cameras + OVRPassthroughLayer); else generic XROrigin.
			Type ovrRig = FindType("OVRCameraRig");
			if (ovrRig != null)
			{
				gameObject.AddComponent(ovrRig);
				centerEye = FindCenterEyeAnchor();
				PassthroughLayerInstaller.TryAttachOnRig(gameObject);
				Debug.Log("[SekaiVR] OVRCameraRig built at live");
				return;
			}
			Type originType = FindType("XROrigin");
			if (originType != null)
			{
				xrOrigin = gameObject.AddComponent(originType);
				Debug.Log("[SekaiVR] generic XROrigin built at live");
			}
		}

		private void Bind(Camera cam)
		{
			if (centerEye != null)
			{
				cam.transform.SetParent(centerEye, worldPositionStays: false);
				cam.transform.localPosition = Vector3.zero;
				cam.transform.localRotation = Quaternion.identity;
			}
			else if (xrOrigin != null)
			{
				cam.transform.SetParent(transform, worldPositionStays: true);
				var prop = xrOrigin.GetType().GetProperty("Camera");
				if (prop != null && prop.CanWrite) prop.SetValue(xrOrigin, cam);
			}
			bound = cam;
			Debug.Log("[SekaiVR] live camera bound to XR rig");
		}

		private Transform FindCenterEyeAnchor()
		{
			Transform[] all = GetComponentsInChildren<Transform>(true);
			foreach (Transform t in all) if (t.name == "CenterEyeAnchor") return t;
			foreach (Transform t in all) if (t.name.IndexOf("EyeAnchor", StringComparison.OrdinalIgnoreCase) >= 0) return t;
			return transform;
		}

		private static Type FindType(string simpleName)
		{
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				Type[] types; try { types = asm.GetTypes(); } catch { continue; }
				foreach (Type t in types) if (t.Name == simpleName) return t;
			}
			return null;
		}

		private void LogErr(Exception e)
		{
			if (Time.unscaledTime - lastErr > 3f)
			{
				lastErr = Time.unscaledTime;
				Debug.LogWarning("[SekaiVR] XRBootstrapper: " + e.Message);
			}
		}
	}
}
