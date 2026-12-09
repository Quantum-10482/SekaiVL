using System;
using Sekai.Core.VirtualLive;
using UnityEngine;

namespace Sekai.VR
{
	// Phase-1/2 XR rig bootstrap for Quest. Prefers Meta's OVRCameraRig (from com.meta.xr.sdk.core,
	// resolved via reflection so this compiles even if the SDK is absent) because OVRPassthroughLayer
	// underlay is designed around it; falls back to a generic Unity XROrigin (stereo only) otherwise.
	// The live Sekai camera (created at runtime) is reparented under the rig's center-eye anchor so
	// it is head-tracked. All reflection is guarded; failures never hang startup.
	public static class XRBootstrapper
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Init()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return;
			}
			GameObject go = new GameObject("SekaiVR XR Root");
			UnityEngine.Object.DontDestroyOnLoad(go);
			go.AddComponent<XRBootstrapperRunner>();
		}
	}

	internal sealed class XRBootstrapperRunner : MonoBehaviour
	{
		private bool metaRig;              // true = using OVRCameraRig; false = generic XROrigin
		private Transform centerEye;       // OVRCameraRig center eye anchor (meta) 
		private object xrOrigin;           // generic Unity.XR.CoreUtils.XROrigin (fallback)
		private VirtualLiveController controller;
		private Camera bound;
		private float lastScan;
		private float lastErr;

		private void Awake()
		{
			try
			{
				Type ovrRig = FindType("OVRCameraRig");
				if (ovrRig != null)
				{
					gameObject.AddComponent(ovrRig);          // OVRCameraRig builds its anchors in Awake
					metaRig = true;
					centerEye = FindCenterEyeAnchor();
					// Attach the passthrough underlay layer to the rig.
					PassthroughLayerInstaller.TryAttachOnRig(gameObject);
					Debug.Log("[SekaiVR] using Meta OVRCameraRig for stereo+passthrough");
					return;
				}
			}
			catch (Exception e) { LogErr("meta rig", e); }

			// Fallback: generic Unity XR Origin (stereo only, no passthrough).
			try
			{
				Type originType = FindType("XROrigin");
				if (originType != null)
				{
					xrOrigin = gameObject.AddComponent(originType);
					Debug.Log("[SekaiVR] using generic XROrigin (stereo only)");
				}
			}
			catch (Exception e) { LogErr("generic rig", e); }
		}

		private void Update()
		{
			try
			{
				if (Time.unscaledTime - lastScan < 0.5f) return;
				lastScan = Time.unscaledTime;
				if (bound != null) return;

				controller = FindObjectOfType<VirtualLiveController>();
				if (controller == null || controller.VirtualLiveCameraManager == null) return;
				Camera cam = controller.VirtualLiveCameraManager.Camera;
				if (cam == null) return;

				if (metaRig && centerEye != null)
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
				Debug.Log("[SekaiVR] bound live camera to " + (metaRig ? "OVRCameraRig center eye" : "XROrigin"));
			}
			catch (Exception e) { LogErr("bind", e); }
		}

		private Transform FindCenterEyeAnchor()
		{
			// OVRCameraRig exposes TrackingSpace/CenterEyeAnchor; find by name under the rig.
			Transform[] all = GetComponentsInChildren<Transform>(true);
			foreach (Transform t in all)
			{
				if (t.name == "CenterEyeAnchor") return t;
			}
			// Some layouts name it "CenterEyeAnchor" under "TrackingSpace"; if not found, use any eye anchor.
			foreach (Transform t in all)
			{
				if (t.name.IndexOf("EyeAnchor", StringComparison.OrdinalIgnoreCase) >= 0) return t;
			}
			return transform;
		}

		private static Type FindType(string simpleName)
		{
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				Type[] types;
				try { types = asm.GetTypes(); } catch { continue; }
				foreach (Type t in types)
				{
					if (t.Name == simpleName) return t;
				}
			}
			return null;
		}

		private void LogErr(string where, Exception e)
		{
			if (Time.unscaledTime - lastErr > 3f)
			{
				lastErr = Time.unscaledTime;
				Debug.LogWarning("[SekaiVR] XRBootstrapper " + where + ": " + e.Message);
			}
		}
	}
}
