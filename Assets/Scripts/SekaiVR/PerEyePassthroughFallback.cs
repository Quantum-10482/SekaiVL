using UnityEngine;

namespace Sekai.VR
{
	// ⚠️ SKELETON ONLY — NOT wired into any live path. Phase-2 fallback for when OVRPassthroughLayer
	// underlay does not composite correctly under forced OpenGLES3 (alpha / color space issues).
	//
	// Strategy (mirrors upstream ReSekaiVR.cs which renders each eye manually because the Sekai
	// shaders are GL-only): drive a single base camera, render left/right into RGBA RenderTextures at
	// the XR eye size, then submit those textures to the XR/OpenXR compositor with the head pose. The
	// ARGB32 (alpha-carrying) eye textures are what a passthrough underlay needs.
	//
	// To activate: install com.meta.xr.sdk.core (or Unity OpenXR), pick the eye textures as the XR
	// source, and hook the submit into the render thread. The OVR/OpenXR submit call is left as a TODO
	// (SDK-specific types) so this file compiles today.
	public sealed class PerEyePassthroughFallback : MonoBehaviour
	{
		[Tooltip("Set true only while testing this fallback; requires a bound base camera + XR session.")]
		public bool enabledPath = false;

		public Camera baseCamera;              // the live Sekai camera to drive
		public RenderTexture[] eyeRt = new RenderTexture[2];  // left, right — ARGB32 (has alpha)
		public Vector2 eyeSize = new Vector2(1440, 1600);

		public void EnsureEyeTextures()
		{
			for (int eye = 0; eye < 2; eye++)
			{
				if (eyeRt[eye] != null && eyeRt[eye].width == (int)eyeSize.x) continue;
				if (eyeRt[eye] != null) { eyeRt[eye].Release(); Object.Destroy(eyeRt[eye]); }
				eyeRt[eye] = new RenderTexture((int)eyeSize.x, (int)eyeSize.y, 24,
					RenderTextureFormat.ARGB32) { name = "SekaiVREye" + eye };
				eyeRt[eye].Create();
			}
		}

		// Render both eyes into ARGB32 textures with per-eye projection/pose. Call from an
		// end-of-frame or render-thread hook. Poses come from the XR device (InputDevices / OpenXR).
		public void RenderBothEyes()
		{
			if (!enabledPath || baseCamera == null) return;
			EnsureEyeTextures();

			var saved = baseCamera.targetTexture;
			try
			{
				for (int eye = 0; eye < 2; eye++)
				{
					baseCamera.targetTexture = eyeRt[eye];
					// TODO(SDK): set baseCamera.worldToCameraMatrix + projectionMatrix from the XR eye
					// pose before Render(); then submit eyeRt[eye] to the compositor with that pose.
					baseCamera.Render();
				}
			}
			finally
			{
				baseCamera.targetTexture = saved;
			}
		}

		private void OnDisable()
		{
			for (int eye = 0; eye < 2; eye++)
			{
				if (eyeRt[eye] != null) { eyeRt[eye].Release(); Object.Destroy(eyeRt[eye]); eyeRt[eye] = null; }
			}
		}
	}
}
