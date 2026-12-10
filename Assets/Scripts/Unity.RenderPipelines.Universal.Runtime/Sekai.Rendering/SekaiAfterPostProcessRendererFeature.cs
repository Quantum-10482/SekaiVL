using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiAfterPostProcessRendererFeature : global::UnityEngine.Rendering.Universal.ScriptableRendererFeature
	{
		[global::UnityEngine.SerializeField]
		private global::UnityEngine.LayerMask _targetLayer;

		[global::UnityEngine.SerializeField]
		private global::UnityEngine.Shader _fadeOutBlendShader;

		private SekaiAfterPostProcessRenderPass _pass;

		public override void Create()
		{
			if (!(_fadeOutBlendShader == null))
			{
				global::UnityEngine.Material material = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(_fadeOutBlendShader);
				if (!(material == null))
				{
					_pass = new SekaiAfterPostProcessRenderPass(name, _targetLayer, material);
				}
			}
		}

		public override void AddRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return; // B1: skip Sekai custom pass under XR
			if (renderer != null && _pass != null && renderer is SekaiRenderer)
			{
				EnqueuePasses(renderer as SekaiRenderer);
			}
		}

		private void EnqueuePasses<T>(T renderer) where T : global::UnityEngine.Rendering.Universal.ScriptableRenderer
		{
			SekaiAfterPostProcessRenderPass pass = _pass;
			renderer.EnqueuePass(pass);
		}

		public override void SetupRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (renderer != null && renderer is SekaiRenderer)
			{
				SekaiRenderer sekaiRenderer = renderer as SekaiRenderer;
				global::UnityEngine.Rendering.RTHandle activeCameraColorAttachment = sekaiRenderer.m_ActiveCameraColorAttachment;
				global::UnityEngine.Rendering.RTHandle cameraDepthTargetHandle = sekaiRenderer.cameraDepthTargetHandle;
				if (activeCameraColorAttachment != null && cameraDepthTargetHandle != null)
				{
					_pass.Setup(activeCameraColorAttachment, cameraDepthTargetHandle, sekaiRenderer.SekaiBuffer);
				}
			}
		}
	}
}
