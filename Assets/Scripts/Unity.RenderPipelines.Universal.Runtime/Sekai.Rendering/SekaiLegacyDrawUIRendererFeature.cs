using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiLegacyDrawUIRendererFeature : global::UnityEngine.Rendering.Universal.ScriptableRendererFeature
	{
		[global::System.SerializableAttribute]
		public class AreaCameraSettings
		{
			public int Event_DrawUI = 450;

			public int Event_CopyScreenToCapture = 500;
		}

		private static class ProfilerTag
		{
			public static class DefaultCamera
			{
				public static readonly string RenderUI = "Render UI [Sekai DefaultCamera]";
			}

			public static class UICamera
			{
				public static readonly string RenderBlurUI = "Render BlurUI [Sekai UICamera] ";

				public static readonly string ExecuteBlur = "Execute Blur [Sekai UICamera] ";

				public static readonly string RenderUI = "Render UI [Sekai UICamera]";
			}

			public static readonly string CopyScreenToCaptureTex = "Copy Screen to CaptureTex [Sekai]";
		}

		[global::System.SerializableAttribute]
		public class PassSettings
		{
			public int Event_DrawBlurUI = 450;

			public int Event_Blur = 500;

			public int Event_DrawUI = 501;
		}

		[global::System.SerializableAttribute]
		public class UIBlurSettings
		{
			public global::UnityEngine.LayerMask BlurLayerMask = -1;

			public global::UnityEngine.LayerMask UILayerMask = -1;

			public global::UnityEngine.Rendering.RenderQueueRange RenderQueueRange = global::UnityEngine.Rendering.RenderQueueRange.all;
		}

		[StructLayout((LayoutKind)3)]
		[global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
		private struct _003C_003Ec__DisplayClass18_0
		{
			public global::UnityEngine.Rendering.StencilState stencilState;

			public global::UnityEngine.Rendering.Universal.StencilStateData stencilData;

			public SekaiLegacyDrawUIRendererFeature _003C_003E4__this;
		}

		private SekaiUIBlurSetupPass m_SetupPass;

		private SekaiDrawUIPass m_DrawBlurUIPass;

		private SekaiUIBlurPass m_BlurPass;

		private SekaiDrawUIPass m_DrawUIPass;

		private SekaiCopyPass m_CopyScreenToCapture;

		[global::UnityEngine.SerializeField]
		private UIBlurSettings m_BlurSettings = new UIBlurSettings();

		[global::UnityEngine.SerializeField]
		private PassSettings m_PassSettings = new PassSettings();

		[global::UnityEngine.SerializeField]
		private AreaCameraSettings m_AreaCameraSettings = new AreaCameraSettings();

		public override void Create()
		{
			m_DrawBlurUIPass?.Cleanup();
			m_BlurPass?.Cleanup();
			m_DrawUIPass?.Cleanup();
			m_SetupPass = new SekaiUIBlurSetupPass();
			m_DrawBlurUIPass = new SekaiDrawUIPass(ProfilerTag.UICamera.RenderBlurUI);
			m_BlurPass = new SekaiUIBlurPass(ProfilerTag.UICamera.ExecuteBlur);
			m_DrawUIPass = new SekaiDrawUIPass(ProfilerTag.DefaultCamera.RenderUI);
			m_CopyScreenToCapture = new SekaiCopyPass(ProfilerTag.CopyScreenToCaptureTex);
		}

		public override void AddRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return; // B1: skip Sekai custom pass under XR
			if (SekaiUIEffectSettings.Blur.IsActive)
			{
				if (!renderingData.cameraData.camera.GetSekaiAdditionalCameraData().IsFinalCamera)
				{
					renderer.EnqueuePass(m_DrawUIPass);
				}
				else
				{
					AddUICameraPass(renderer);
				}
			}
			else
			{
				renderer.EnqueuePass(m_DrawUIPass);
			}
		}

		public override void SetupRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (renderer != null)
			{
				if (renderer is SekaiRenderer)
				{
					SekaiRenderer sekaiRenderer = renderer as SekaiRenderer;
					if (SekaiUIEffectSettings.Blur.IsActive)
					{
						bool isFinalCamera = renderingData.cameraData.camera.GetSekaiAdditionalCameraData().IsFinalCamera;
						global::UnityEngine.Rendering.RTHandle cameraColorRTHandle = sekaiRenderer.cameraColorTargetHandle;
						if (isFinalCamera)
						{
							SetupUICameraPass(cameraDepthTargetHandle: sekaiRenderer.cameraDepthTargetHandle, seskaiRenderer: sekaiRenderer, cameraColorTargetHandle: cameraColorRTHandle);
							return;
						}
						SetupDefaultCameraPass(sekaiRenderer, in cameraColorRTHandle, sekaiRenderer.cameraDepthTargetHandle);
					}
					else
					{
						SetupDefaultCameraPass(sekaiRenderer, sekaiRenderer.cameraColorTargetHandle, sekaiRenderer.cameraDepthTargetHandle);
					}
				}
				else
				{
					global::UnityEngine.Debug.LogWarning("[SekaiLegacyDrawUIRendererFeature] SekaiLegacyDrawUIPass is not support current renderer " + renderer.GetType().Name);
				}
			}
			else
			{
				global::UnityEngine.Debug.LogWarning("[SekaiLegacyDrawUIRendererFeature] SekaiLegacyDrawUIPass is not support current renderer " + null);
			}
		}

		private void AddDefaultCameraPass(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer)
		{
			renderer.EnqueuePass(m_DrawUIPass);
		}

		private void AddUICameraPass(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer)
		{
			renderer.EnqueuePass(m_SetupPass);
			renderer.EnqueuePass(m_CopyScreenToCapture);
			renderer.EnqueuePass(m_DrawBlurUIPass);
			renderer.EnqueuePass(m_BlurPass);
			renderer.EnqueuePass(m_DrawUIPass);
		}

		private void SetupDefaultCameraPass(SekaiRenderer sekaiRenderer, in global::UnityEngine.Rendering.RTHandle cameraColorRTHandle, in global::UnityEngine.Rendering.RTHandle cameraDepthRTHandle)
		{
			SekaiRendererData data = sekaiRenderer.Data;
			AreaCameraSettings areaCameraSettings = m_AreaCameraSettings;
			SekaiDrawUIPass drawUIPass = m_DrawUIPass;
			if (drawUIPass == null)
			{
				throw new global::System.NullReferenceException();
			}
			global::UnityEngine.LayerMask transparentLayerMask = data.transparentLayerMask;
			global::UnityEngine.Rendering.Universal.StencilStateData stencilData = sekaiRenderer.StencilData;
			int event_DrawUI = areaCameraSettings.Event_DrawUI;
			global::UnityEngine.Rendering.StencilState defaultStencilState = sekaiRenderer.DefaultStencilState;
			drawUIPass.renderPassEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)event_DrawUI;
			UIBlurSettings blurSettings = m_BlurSettings;
			drawUIPass.Setup(transparentLayerMask, defaultStencilState, stencilData.stencilReference, cameraColorRTHandle, cameraDepthRTHandle, true, blurSettings.RenderQueueRange);
		}

		private void SetupUICameraPass(SekaiRenderer seskaiRenderer, global::UnityEngine.Rendering.RTHandle cameraColorTargetHandle, global::UnityEngine.Rendering.RTHandle cameraDepthTargetHandle)
		{
			SekaiRendererData data = seskaiRenderer.Data;
			if (data is null)
			{
				throw new global::System.NullReferenceException();
			}
			global::UnityEngine.Rendering.StencilState defaultStencilState = seskaiRenderer.DefaultStencilState;
			global::UnityEngine.LayerMask transparentLayerMask = data.transparentLayerMask;
			global::UnityEngine.Rendering.Universal.StencilStateData stencilData = seskaiRenderer.StencilData;
			SekaiUIBlurSetupPass setupPass = m_SetupPass;
			SekaiUIBuffer sekaiUIBuffer = seskaiRenderer.SekaiUIBuffer;
			setupPass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRendering;
			setupPass.Setup(sekaiUIBuffer, cameraColorTargetHandle.rt.descriptor, cameraDepthTargetHandle.rt.descriptor);
			SekaiCopyPass copyScreenToCapture = m_CopyScreenToCapture;
			copyScreenToCapture.renderPassEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)1;
			copyScreenToCapture.Setup(cameraColorTargetHandle, SekaiUIBuffer.CaptureColorTexHandle);
			PassSettings passSettings = m_PassSettings;
			SekaiDrawUIPass drawBlurUIPass = m_DrawBlurUIPass;
			drawBlurUIPass.renderPassEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)passSettings.Event_DrawBlurUI;
			int num = transparentLayerMask;
			global::UnityEngine.LayerMask layerMask = (int)m_BlurSettings.BlurLayerMask & num;
			global::UnityEngine.Rendering.RTHandle captureColorTexHandle = SekaiUIBuffer.CaptureColorTexHandle;
			global::UnityEngine.Rendering.RTHandle captureDepthTexHandle = SekaiUIBuffer.CaptureDepthTexHandle;
			_003C_003Ec__DisplayClass18_0 obj = new _003C_003Ec__DisplayClass18_0
			{
				stencilState = defaultStencilState,
				stencilData = stencilData,
				_003C_003E4__this = this
			};
			_003CSetupUICameraPass_003Eg__SetupDrawUIPass_007C18_0(drawBlurUIPass, layerMask, captureColorTexHandle, captureDepthTexHandle, false, ref obj);
			global::UnityEngine.Rendering.RTHandle uIBlurTexHandle = SekaiUIBuffer.UIBlurTexHandle;
			if (uIBlurTexHandle != null)
			{
				PassSettings passSettings2 = m_PassSettings;
				SekaiUIBlurPass blurPass = m_BlurPass;
				blurPass.renderPassEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)passSettings2.Event_Blur;
				blurPass.Setup(SekaiUIBuffer.CaptureColorTexHandle, uIBlurTexHandle);
				PassSettings passSettings3 = m_PassSettings;
				SekaiDrawUIPass drawUIPass = m_DrawUIPass;
				drawUIPass.renderPassEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)passSettings3.Event_DrawUI;
				int num2 = transparentLayerMask;
				_003CSetupUICameraPass_003Eg__SetupDrawUIPass_007C18_0(drawUIPass, (int)m_BlurSettings.UILayerMask & num2, cameraColorTargetHandle, cameraDepthTargetHandle, true, ref obj);
			}
			else
			{
				global::UnityEngine.Debug.LogError("CaptureTexがnullです");
			}
		}

		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing: false);
			m_SetupPass?.Dispose();
		}

		[global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
		private void _003CSetupUICameraPass_003Eg__SetupDrawUIPass_007C18_0(SekaiDrawUIPass pass, global::UnityEngine.LayerMask layerMask, global::UnityEngine.Rendering.RTHandle targetColorHandle, global::UnityEngine.Rendering.RTHandle targetDepthHandle, bool isCameraRT, ref _003C_003Ec__DisplayClass18_0 P_5)
		{
			global::UnityEngine.Rendering.Universal.StencilStateData stencilStateData = P_5.stencilData;
			pass.Setup(layerMask, P_5.stencilState, stencilStateData.stencilReference, targetColorHandle, targetDepthHandle, isCameraRT, m_BlurSettings.RenderQueueRange);
		}
	}
}
