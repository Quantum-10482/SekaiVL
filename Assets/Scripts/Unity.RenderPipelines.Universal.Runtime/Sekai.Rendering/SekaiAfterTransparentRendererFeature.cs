using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiAfterTransparentRendererFeature : global::UnityEngine.Rendering.Universal.ScriptableRendererFeature
	{
		private const string DistortionLightMode = "DistortedUvBuffer";

		private SekaiAfterTransparentRenderPass _pass;

		private ApplyDistortionPass _applyDistortionPass;

		private DistortedUvBufferPass _distortedUvBufferPass;

		private global::UnityEngine.Shader _applyDistortionShader;

		private global::UnityEngine.Rendering.RTHandle _distortedUvBufferRTHandle;

		private global::UnityEngine.Rendering.RTHandle _dest;

		public override void Create()
		{
			_pass = new SekaiAfterTransparentRenderPass();
			_applyDistortionShader = global::UnityEngine.Shader.Find("Hidden/Sekai/Live/ApplyDistortion");
			if (_applyDistortionShader == null)
			{
				global::UnityEngine.Debug.LogWarning("Hidden/Sekai/Live/ApplyDistortionのShaderが見つかりませんでした");
				return;
			}
			_distortedUvBufferPass = new DistortedUvBufferPass("DistortedUvBuffer");
			_applyDistortionPass = new ApplyDistortionPass(_applyDistortionShader);
		}

		public override void AddRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return; // B1: skip Sekai custom pass under XR
			if (renderer == null)
			{
				return;
			}
			if (renderer is SekaiRenderer)
			{
				SekaiRenderer sekaiRenderer = renderer as SekaiRenderer;
				if (sekaiRenderer.SekaiBuffer != null)
				{
					SekaiAfterTransparentRenderPass pass = _pass;
					if (pass != null && pass.IsAvailableLensFlare())
					{
						sekaiRenderer.EnqueuePass(_pass);
					}
				}
			}
			if (_distortedUvBufferPass != null && _applyDistortionPass != null && EffectDistortionManager.Instance.EnableUseEffectDistortion)
			{
				renderer.EnqueuePass(_distortedUvBufferPass);
				renderer.EnqueuePass(_applyDistortionPass);
			}
		}

		public override void SetupRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			SekaiAfterTransparentRenderPass pass = _pass;
			if (pass == null)
			{
				return;
			}
			pass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents;
			if (renderer != null && renderer is SekaiRenderer)
			{
				SetupRenderPass(renderer as SekaiRenderer);
			}
			if (!(_applyDistortionShader == null))
			{
				global::UnityEngine.CameraType cameraType = renderingData.cameraData.cameraType;
				if (cameraType != global::UnityEngine.CameraType.Preview && cameraType != global::UnityEngine.CameraType.Reflection)
				{
					global::UnityEngine.RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
					descriptor.depthBufferBits = 0;
					descriptor.colorFormat = global::UnityEngine.RenderTextureFormat.ARGB32;
					bool flag = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref _distortedUvBufferRTHandle, in descriptor);
					_distortedUvBufferPass.Setup(_distortedUvBufferRTHandle);
					global::UnityEngine.RenderTextureDescriptor descriptor2 = renderingData.cameraData.cameraTargetDescriptor;
					descriptor2.depthBufferBits = 0;
					descriptor2.colorFormat = global::UnityEngine.RenderTextureFormat.ARGB32;
					bool flag2 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref _dest, in descriptor2);
					_applyDistortionPass.Setup(_distortedUvBufferRTHandle, _dest);
				}
			}
		}

		private void SetupRenderPass<T>(T renderer) where T : global::UnityEngine.Rendering.Universal.ScriptableRenderer
		{
			if (renderer != null && renderer is SekaiRenderer)
			{
				SekaiBuffer sekaiBuffer = (renderer as SekaiRenderer).SekaiBuffer;
				if (sekaiBuffer != null)
				{
					_pass.Setup(sekaiBuffer);
				}
			}
		}

		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing: false);
			_distortedUvBufferRTHandle?.Release();
			_dest?.Release();
			_applyDistortionPass?.Dispose();
		}
	}
}
