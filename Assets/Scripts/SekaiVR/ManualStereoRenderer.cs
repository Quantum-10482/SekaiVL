using System;
using System.Reflection;
using Sekai.Core.VirtualLive;
using UnityEngine;

namespace Sekai.VR
{
	// Plan B (minimal): manual per-eye stereo that BYPASSES Unity's XR auto-render (which triggers
	// GL_INVALID_OPERATION with the custom SekaiRenderer under multiview). On live:
	//   1. disable the Sekai live camera so Unity XR does not drive SekaiRenderer per-eye.
	//   2. render the same scene twice into two ARGB32 eye textures, offset by +/- IPD/2 (static IPD
	//      is enough to prove depth for this experiment).
	//   3. submit the pair via Meta OVRPlugin.EnqueueSubmitLayer (reflection; Core SDK installed).
	// Requires an active OVR session (provided by OVRCameraRig/OVRManager built by XRBootstrapper).
	// Android-only; inert elsewhere. If this shows two views with depth on-device, the compositor path
	// works and we build it out (real per-eye poses/projection, Sekai content, then passthrough).
	public static class ManualStereoBootstrapper
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Init()
		{
			if (Application.platform != RuntimePlatform.Android) return;
			// Off by default from C1: OVRPlugin manual path is dead (v74 no session); raw OpenXR driver supersedes it.
			if (PlayerPrefs.GetInt("SEKAI_MANUAL_OVR", 0) != 1) return;
			GameObject go = new GameObject("SekaiVR ManualStereo");
			UnityEngine.Object.DontDestroyOnLoad(go);
			go.AddComponent<ManualStereoRenderer>();
		}
	}

	internal sealed class ManualStereoRenderer : MonoBehaviour
	{
		private const float IPD = 0.064f;

		private Camera renderCam;
		private RenderTexture left, right;
		private IntPtr leftPtr, rightPtr;
		private MethodInfo submitLayer;   // OVRPlugin.EnqueueSubmitLayer
		private Type ovrPluginType;
		private bool ready;
		private int frameIndex;
		private float lastErr;

		private void Update()
		{
			try
			{
				if (ready) return;
				var ctrl = FindObjectOfType<VirtualLiveController>();
				if (ctrl == null || ctrl.VirtualLiveCameraManager == null) return;
				Camera live = ctrl.VirtualLiveCameraManager.Camera;
				if (live == null) return;

				SetupOvrPlugin();
				if (submitLayer == null) return;   // Meta SDK not present -> cannot submit manually

				renderCam = live;
				const int w = 1440, h = 1600;
				left = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "SekaiEyeL" };
				right = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "SekaiEyeR" };
				left.Create(); right.Create();
				leftPtr = left.GetNativeTexturePtr();
				rightPtr = right.GetNativeTexturePtr();

				ready = true;
				Debug.Log("[SekaiVR] ManualStereo ready (manual per-eye via OVRPlugin.EnqueueSubmitLayer)");
			}
			catch (Exception e) { LogErr(e); }
		}

		private void LateUpdate()
		{
			if (!ready || renderCam == null) return;
			try
			{
				renderCam.enabled = false; // stop Unity XR auto-rendering SekaiRenderer (GL spam source)

				Vector3 basePos = renderCam.transform.position;
				Vector3 rightVec = renderCam.transform.right;

				renderCam.targetTexture = left;
				renderCam.transform.position = basePos - rightVec * (IPD * 0.5f);
				renderCam.Render();

				renderCam.targetTexture = right;
				renderCam.transform.position = basePos + rightVec * (IPD * 0.5f);
				renderCam.Render();

				renderCam.transform.position = basePos;
				renderCam.targetTexture = null;

				Submit();
			}
			catch (Exception e) { LogErr(e); }
		}

		private void SetupOvrPlugin()
		{
			if (ovrPluginType != null) return;
			foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				Type t = asm.GetType("OVRPlugin");
				if (t == null)
				{
					try { foreach (var tt in asm.GetTypes()) if (tt.Name == "OVRPlugin") { t = tt; break; } }
					catch { }
				}
				if (t != null) { ovrPluginType = t; break; }
			}
			if (ovrPluginType == null) return;
			submitLayer = ovrPluginType.GetMethod("EnqueueSubmitLayer", BindingFlags.Public | BindingFlags.Static);
		}

		private void Submit()
		{
			ParameterInfo[] ps = submitLayer.GetParameters();
			object[] args = new object[ps.Length];
			for (int i = 0; i < ps.Length; i++) args[i] = Missing.Value;

			args[0] = false;            // onTop
			args[1] = false;            // headLocked
			args[2] = false;            // noDepthBufferTesting
			args[3] = leftPtr;
			args[4] = rightPtr;
			args[5] = 0;                // layerId
			args[6] = frameIndex;
			if (ps.Length > 7) args[7] = MakePosefIdentity();
			if (ps.Length > 8) args[8] = MakeVector3f(1f, 1f, 1f);

			submitLayer.Invoke(null, args);
			frameIndex++;
		}

		private object MakePosefIdentity()
		{
			Type poseT = FindOvrType("Posef");
			if (poseT == null) return null;
			object pose = Activator.CreateInstance(poseT);
			FieldInfo orientF = poseT.GetField("Orientation");
			if (orientF != null)
			{
				object orient = orientF.GetValue(pose);
				SetFloatField(orient, "x", 0f); SetFloatField(orient, "y", 0f); SetFloatField(orient, "z", 0f); SetFloatField(orient, "w", 1f);
				orientF.SetValue(pose, orient);
			}
			return pose;
		}

		private object MakeVector3f(float x, float y, float z)
		{
			Type t = FindOvrType("Vector3f");
			if (t == null) return null;
			object o = Activator.CreateInstance(t);
			SetFloatField(o, "x", x); SetFloatField(o, "y", y); SetFloatField(o, "z", z);
			return o;
		}

		private Type FindOvrType(string simpleName)
		{
			if (ovrPluginType == null) return null;
			try
			{
				foreach (var t in ovrPluginType.Assembly.GetTypes()) if (t.Name == simpleName) return t;
			}
			catch { }
			return null;
		}

		private static void SetFloatField(object o, string name, float v)
		{
			var f = o.GetType().GetField(name);
			if (f != null) f.SetValue(o, v);
		}

		private void LogErr(Exception e)
		{
			if (Time.unscaledTime - lastErr > 3f) { lastErr = Time.unscaledTime; Debug.LogWarning("[SekaiVR] ManualStereo: " + e.Message); }
		}
	}
}
