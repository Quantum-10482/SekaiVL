using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CP;
using Sekai.Core.Rendering;
using Sekai.Live;
using Sekai.VirtualLive.Graphics;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Sekai.Core.VirtualLive
{
	public class VirtualLiveCameraManager : MonoBehaviour
	{
		private VirtualLiveCameraType defaultCameraType;

		[SerializeField]
		private Camera camera;

		[SerializeField]
		private Camera uiCamera;

		private Dictionary<VirtualLiveCameraType, IVirtualLiveCamera> cameraInstances = new Dictionary<VirtualLiveCameraType, IVirtualLiveCamera>();
		private VirtualLivePostEffect postEffect;
		private GyroCamera gyroCamera;
		private RenderTexture vlRenderTexture;
		private bool freeCameraOverride;

		public Camera Camera => camera;
		public Camera UICamera => uiCamera;
		public VirtualLiveCameraType CameraType { get; private set; }
		public Transform TargetTransform { get; private set; }
		public RenderTexture VLRenderTexture => vlRenderTexture;
		public IVirtualLiveCamera VirtualLiveCamera { get; private set; }
		public VirtualLivePostEffect PostEffect => postEffect;

		public bool FreeCameraOverride
		{
			get => freeCameraOverride;
			set => freeCameraOverride = value;
		}

		public void Setup(VirtualLiveController controller, global::Sekai.VLQuality quality)
		{
			SetupRenderTexture(quality);
			postEffect = camera.gameObject.AddComponent<VirtualLivePostEffect>();
			postEffect.Setup(camera, quality, vlRenderTexture);
			RenderConfig.lookAtTargetCamera = camera;

			gyroCamera = new GyroCamera();
			if (controller.BootData?.VirtualLiveDataList != null &&
				controller.BootData.VirtualLiveDataList.Any(data => data is global::Sekai.VirtualMessageData))
			{
				var vmData = controller.BootData.VirtualLiveDataList.OfType<global::Sekai.VirtualMessageData>().First();
				var c3d = CP.SingletonMonoBehaviour<global::Sekai.MasterDataManager>.Instance.GetCharacter3D(vmData.Character3dIds[0]);
				if (c3d != null && VirtualMessageConfig.VirtualMessageCharacterIdCameraHeightOffsetDic.TryGetValue(c3d.characterId, out var value))
				{
					gyroCamera.InitVirtualMessageCamera(value / 100f, VirtualMessageConfig.VirtualMessageCameraZoomRate);
				}
			}
			gyroCamera.SetupCamera(this);
			gyroCamera.Set(controller.LockOnModule);
			cameraInstances[gyroCamera.GetCameraType()] = gyroCamera;
			controller.LockOnModule.camera = camera;
			if (uiCamera != null)
			{
				var uacd = uiCamera.GetComponent<UniversalAdditionalCameraData>();
				if (uacd != null) uacd.SetRenderer(6);
			}
			SwitchCameraType(defaultCameraType);
		}

		private int msaaSamples = 1;

		/// <summary>SekaiVL: MSAA samples of the render target (1 = off). Recreates the target when it changes.</summary>
		public void SetRenderFormat(int msaa)
		{
			msaa = msaa >= 8 ? 8 : msaa >= 4 ? 4 : msaa >= 2 ? 2 : 1;
			if (msaa == msaaSamples) return;
			msaaSamples = msaa;
			if (vlRenderTexture != null)
			{
				int width = vlRenderTexture.width, height = vlRenderTexture.height;
				vlRenderTexture = RecreateTarget(width, height);
			}
		}

		public void SetCustomResolution(int width, int height)
		{
			int max = Mathf.Max(4096, SystemInfo.maxTextureSize);
			width = Mathf.Clamp(width, 320, max);
			height = Mathf.Clamp(height, 180, max);
			if (vlRenderTexture != null && vlRenderTexture.width == width && vlRenderTexture.height == height)
			{
				return;
			}
			vlRenderTexture = RecreateTarget(width, height);
		}

		private RenderTexture RecreateTarget(int width, int height)
		{
			RenderTexture previous = vlRenderTexture;
			vlRenderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
			{
				antiAliasing = msaaSamples
			};
			vlRenderTexture.Create();
			SetTarget(vlRenderTexture);
			if (previous != null)
			{
				previous.Release();
				Destroy(previous);
			}
			return vlRenderTexture;
		}

		/// <summary>SekaiVL: what the camera and its post effects draw into. VLRenderTexture, except while a still is taken.</summary>
		public void SetTarget(RenderTexture target)
		{
			if (postEffect != null)
			{
				postEffect.SetDestination(target);
			}
			else if (camera != null)
			{
				camera.targetTexture = target;
			}
		}

		private void SetupRenderTexture(global::Sekai.VLQuality quality)
		{
			RuntimeHelpers.RunClassConstructor(typeof(ScreenConfig).TypeHandle);
			int height, width;
			switch (quality)
			{
				case global::Sekai.VLQuality.High:
					height = ScreenConfig.HighDPISize.height;
					width = ScreenConfig.HighDPISize.width;
					break;
				case global::Sekai.VLQuality.Low:
					height = ScreenConfig.LowDPISize.height;
					width = ScreenConfig.LowDPISize.width;
					break;
				default:
					height = ScreenConfig.VirtualLiveDefaultDPISize.height;
					width = ScreenConfig.VirtualLiveDefaultDPISize.width;
					break;
			}
			if (width <= 0 || height <= 0)
			{
				width = Mathf.Max(Screen.width, 1280);
				height = Mathf.Max(Screen.height, 720);
			}
			ReleaseVirtualLiveRT();
			vlRenderTexture = new RenderTexture(width, height, 24);
		}

		private void ReleaseVirtualLiveRT()
		{
			if (vlRenderTexture != null)
			{
				vlRenderTexture.Release();
				Destroy(vlRenderTexture);
				vlRenderTexture = null;
			}
		}

		public void OnUpdateRenderQuality(global::Sekai.VLQuality quality)
		{
			SetupRenderTexture(quality);
			postEffect?.Setup(camera, quality, vlRenderTexture);
		}

		public void SwitchCameraType(VirtualLiveCameraType cameraType)
		{
			if (cameraInstances.ContainsKey(cameraType))
			{
				VirtualLiveCamera?.OnExit();
				CameraType = cameraType;
				VirtualLiveCamera = cameraInstances[cameraType];
				VirtualLiveCamera.OnSwitch();
			}
		}

		public void SetTarget(Transform target)
		{
			TargetTransform = target;
			VirtualLiveCamera?.OnSwitch();
		}

		public void Unload()
		{
			RenderConfig.lookAtTargetCamera = null;
			VirtualLiveCamera?.OnExit();
			VirtualLiveCamera = null;
			// Disable while the target still exists: with a null target it switches the window to fullscreen.
			if (postEffect != null) postEffect.enabled = false;
			if (camera != null) camera.enabled = false;
			ReleaseVirtualLiveRT();
		}

		public void ShakeVertical(float amount, int count, float duration)
		{
			gyroCamera?.ShakeVertical(amount, count, duration);
		}

		private void LateUpdate()
		{
			if (!freeCameraOverride)
			{
				VirtualLiveCamera?.UpdateCamera();
			}
		}

		private void OnDestroy()
		{
			RenderConfig.lookAtTargetCamera = null;
			VirtualLiveCamera?.OnExit();
			gyroCamera = null;
			ReleaseVirtualLiveRT();
		}
	}
}
