using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiDrawObjectsPass : global::UnityEngine.Rendering.Universal.ScriptableRenderPass
	{
		public static int ExecCount;      // C2y/C2z: increments each time this pass draws (driver logs to see if draw stops after frame1)
		public static int LastLayerMask;  // C2z: layer mask this pass was last Setup with
		public static string LastCamName = ""; // C2z: camera name the pass last executed for
		private global::UnityEngine.Rendering.FilteringSettings m_FilteringSettings;

		private global::UnityEngine.Rendering.RenderStateBlock m_RenderStateBlock;

		private global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> m_ShaderTagIdList;

		private global::UnityEngine.Rendering.ProfilingSampler m_ProfilingSampler;

		private bool m_IsOpaque;

		private SekaiBuffer m_Buffer;

		private static readonly int s_DrawObjectPassDataPropID = global::UnityEngine.Shader.PropertyToID("_DrawObjectPassData");

		public SekaiDrawObjectsPass(string profilerTag, global::UnityEngine.Rendering.ShaderTagId[] shaderTagIds, bool opaque, global::UnityEngine.Rendering.Universal.RenderPassEvent evt, global::UnityEngine.Rendering.RenderQueueRange renderQueueRange)
		{
			m_ShaderTagIdList = new global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId>();
			profilingSampler = new global::UnityEngine.Rendering.ProfilingSampler("SekaiDrawObjectsPass");
			renderPassEvent = evt;
			m_ProfilingSampler = new global::UnityEngine.Rendering.ProfilingSampler(profilerTag);
			m_ShaderTagIdList = shaderTagIds?.ToList();
			global::UnityEngine.Rendering.RenderQueueRange? renderQueueRange2 = null;
			renderQueueRange2 = renderQueueRange;
			global::UnityEngine.Rendering.FilteringSettings filteringSettings = default;
			m_FilteringSettings = new global::UnityEngine.Rendering.FilteringSettings(renderQueueRange2);
			global::UnityEngine.Rendering.RenderStateBlock renderStateBlock = default;
			m_RenderStateBlock = new global::UnityEngine.Rendering.RenderStateBlock(global::UnityEngine.Rendering.RenderStateMask.Nothing);
			m_IsOpaque = opaque;
		}

		public SekaiDrawObjectsPass(string profilerTag, SekaiShaderTagType shaderTagType, bool opaque, global::UnityEngine.Rendering.Universal.RenderPassEvent evt, global::UnityEngine.Rendering.RenderQueueRange renderQueueRange)
			: this(profilerTag, new global::UnityEngine.Rendering.ShaderTagId[1]
			{
				new global::UnityEngine.Rendering.ShaderTagId(SekaiShaderTag.GetTag(shaderTagType))
			}, opaque, evt, renderQueueRange)
		{
		}

		internal void Setup(global::UnityEngine.LayerMask layerMask, global::UnityEngine.Rendering.StencilState stencilState, int stencilReference, SekaiBuffer buffer)
		{
			int layerMask2 = layerMask;
			m_FilteringSettings.layerMask = layerMask2;
			m_Buffer = buffer;
			global::UnityEngine.Rendering.StencilState stencilState2 = stencilState;
			LastLayerMask = layerMask2; // C2z: which layer this pass draws (driver logs it to see if chars' layer is expected)
			if (stencilState2.enabled)
			{
				m_RenderStateBlock.stencilReference = stencilReference;
				m_RenderStateBlock.mask = global::UnityEngine.Rendering.RenderStateMask.Stencil;
				m_RenderStateBlock.stencilState = stencilState2;
			}
			if (!m_IsOpaque)
			{
				ConfigureColorStoreAction(global::UnityEngine.Rendering.RenderBufferStoreAction.Store);
				ConfigureDepthStoreAction(global::UnityEngine.Rendering.RenderBufferStoreAction.DontCare);
			}
		}

		public override void Configure(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.RenderTextureDescriptor cameraTextureDescriptor)
		{
			SekaiBuffer buffer = m_Buffer;
			if (buffer != null)
			{
				buffer.AllocSekaiBufferHandles(cameraTextureDescriptor);
				SekaiBuffer buffer2 = m_Buffer;
				ConfigureTarget(buffer2.SekaiBufferHandles, buffer2.DepthAttachment);
			}
		}

		public override void Execute(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ScriptableRenderContext scriptableRenderContext = context;
			ExecCount++; LastCamName = renderingData.cameraData.camera != null ? renderingData.cameraData.camera.name : "-"; // C2z forensic
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = global::UnityEngine.Rendering.CommandBufferPool.Get();
			global::UnityEngine.Rendering.ProfilingSampler sampler = m_ProfilingSampler;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, sampler);
			bool isOpaque = m_IsOpaque;
			try
			{
				commandBuffer.SetGlobalVector(s_DrawObjectPassDataPropID, new global::UnityEngine.Vector4
				{
					w = (isOpaque ? 1f : 0f)
				});
				bool flag = renderingData.cameraData.IsCameraProjectionMatrixFlipped();
				commandBuffer.SetGlobalVector(global::UnityEngine.Rendering.Universal.ShaderPropertyId.scaleBiasRt, new global::UnityEngine.Vector4
				{
					x = ((!flag) ? 1f : (-1f)),
					y = ((!flag) ? 0f : 1f),
					z = ((!flag) ? 1f : (-1f)),
					w = 1f
				});
				scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
				global::UnityEngine.Rendering.DrawingSettings drawingSettings = CreateDrawingSettings(m_ShaderTagIdList, ref renderingData, (!m_IsOpaque) ? global::UnityEngine.Rendering.SortingCriteria.CommonTransparent : renderingData.cameraData.defaultOpaqueSortFlags);
				global::UnityEngine.Rendering.FilteringSettings filteringSettings = m_FilteringSettings;
				scriptableRenderContext.DrawRenderers(renderingData.cullResults, ref drawingSettings, ref filteringSettings, ref m_RenderStateBlock);
			}
			finally
			{
				profilingScope.Dispose();
			}
			scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
			global::UnityEngine.Rendering.CommandBufferPool.Release(commandBuffer);
		}
	}
}
