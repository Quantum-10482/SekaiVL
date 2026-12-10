using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiBeforePostProcessRendererFeature : global::UnityEngine.Rendering.Universal.ScriptableRendererFeature
	{
		[global::System.SerializableAttribute]
		protected class SekaiBeforePostProcessSettings
		{
			public global::UnityEngine.Rendering.Universal.RenderPassEvent Event = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingPostProcessing;

			public global::UnityEngine.Experimental.Rendering.Universal.RenderQueueType RenderQueueType = global::UnityEngine.Experimental.Rendering.Universal.RenderQueueType.Transparent;

			public bool UseCustomRenderQueueRange;

			public int RenderQueueLowerBound;

			public int RenderQueueUpperBound;
		}

		[global::UnityEngine.SerializeField]
		private SekaiBeforePostProcessSettings m_BeforePostProcessSettings = new SekaiBeforePostProcessSettings();

		private SekaiMeshFlareParaPass m_meshFlareParaPass;

		public override void Create()
		{
			m_meshFlareParaPass = new SekaiMeshFlareParaPass();
		}

		public override void AddRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return; // B1: skip Sekai custom pass under XR
			if (renderer != null)
			{
				SekaiMeshFlareParaPass meshFlareParaPass = m_meshFlareParaPass;
				if (meshFlareParaPass != null)
				{
					renderer.EnqueuePass(meshFlareParaPass);
				}
			}
		}

		public override void SetupRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			SetupRenderPass(in m_BeforePostProcessSettings, renderer);
		}

		protected void SetupRenderPass<T>(in SekaiBeforePostProcessSettings settings, T renderer) where T : global::UnityEngine.Rendering.Universal.ScriptableRenderer
		{
			if (settings == null)
			{
				return;
			}
			string profilerId = name;
			SekaiBeforePostProcessSettings sekaiBeforePostProcessSettings = settings;
			bool useCustomRenderQueueRange = sekaiBeforePostProcessSettings.UseCustomRenderQueueRange;
			global::UnityEngine.Rendering.Universal.RenderPassEvent evt = sekaiBeforePostProcessSettings.Event;
			global::UnityEngine.Experimental.Rendering.Universal.RenderQueueType renderQueueType = sekaiBeforePostProcessSettings.RenderQueueType;
			global::UnityEngine.Rendering.RenderQueueRange renderQueueRange;
			if (useCustomRenderQueueRange)
			{
				int renderQueueLowerBound = sekaiBeforePostProcessSettings.RenderQueueLowerBound;
				int renderQueueUpperBound = sekaiBeforePostProcessSettings.RenderQueueUpperBound;
				renderQueueRange = default;
				renderQueueRange = new global::UnityEngine.Rendering.RenderQueueRange(renderQueueLowerBound, renderQueueUpperBound);
				if (renderer == null)
				{
					goto IL_012b;
				}
			}
			else
			{
				renderQueueRange = ((renderQueueType == global::UnityEngine.Experimental.Rendering.Universal.RenderQueueType.Opaque) ? global::UnityEngine.Rendering.RenderQueueRange.opaque : global::UnityEngine.Rendering.RenderQueueRange.transparent);
				if (renderer == null)
				{
					goto IL_012b;
				}
			}
			if (!(renderer is SekaiRenderer))
			{
				global::UnityEngine.Debug.LogWarning("[SekaiMeshFlareParaPass] SekaiMeshFlareParaPass is not support current renderer " + renderer.GetType().Name);
				return;
			}
			SekaiRenderer sekaiRenderer = renderer as SekaiRenderer;
			SekaiRendererData data = sekaiRenderer.Data;
			global::UnityEngine.Rendering.Universal.StencilStateData stencilData = sekaiRenderer.StencilData;
			if (stencilData == null)
			{
				throw new global::System.NullReferenceException();
			}
			SekaiMeshFlareParaPass meshFlareParaPass = m_meshFlareParaPass;
			if (meshFlareParaPass == null)
			{
				throw new global::System.NullReferenceException();
			}
			meshFlareParaPass.Setup(layerMask: (renderQueueType != global::UnityEngine.Experimental.Rendering.Universal.RenderQueueType.Opaque) ? data.transparentLayerMask : data.opaqueLayerMask, buffer: sekaiRenderer.SekaiBuffer, profilerId: profilerId, stencilState: sekaiRenderer.DefaultStencilState, stencilReference: stencilData.stencilReference, evt: evt, renderQueueRange: renderQueueRange, shaderTagType: SekaiShaderTagType.MeshFlarePara, opaque: renderQueueType == global::UnityEngine.Experimental.Rendering.Universal.RenderQueueType.Opaque);
			return;
			IL_012b:
			global::UnityEngine.Debug.LogWarning("[SekaiMeshFlareParaPass] SekaiMeshFlareParaPass is not support current renderer " + null);
		}
	}
}
