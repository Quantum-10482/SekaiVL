using System;
using Sekai.Rendering.Components;
using Sekai.Rendering.PostPrcessV2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiAfterPostProcessRenderPass : global::UnityEngine.Rendering.Universal.ScriptableRenderPass
	{
		public static int ExecCount; // C3v diag: does this Sekai post pass run for our per-eye render?
		public static string LastCam = "";
		private static readonly int s_DrawObjectPassDataPropID = global::UnityEngine.Shader.PropertyToID("_DrawObjectPassData");

		private global::UnityEngine.Rendering.ShaderTagId _shaderTagId;

		private global::UnityEngine.Rendering.FilteringSettings _opaqueFilteringSettings;

		private global::UnityEngine.Rendering.FilteringSettings _transparentFilteringSettings;

		private global::UnityEngine.Rendering.RenderStateBlock _renderStateBlock;

		private global::UnityEngine.Rendering.RTHandle _destColorHandle;

		private global::UnityEngine.Rendering.RTHandle _destDepthHandle;

		private SekaiBuffer _buffer;

		private global::UnityEngine.Material _fadeOutBlendMaterial;

		private bool _isEnablePostProcess;

		public SekaiAfterPostProcessRenderPass(string profilerId, global::UnityEngine.LayerMask targetLayer, global::UnityEngine.Material fadeOutBlendMaterial)
		{
			_isEnablePostProcess = false;
			renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing;
			profilingSampler = new global::UnityEngine.Rendering.ProfilingSampler(profilerId);
			string tag = SekaiShaderTag.GetTag(SekaiShaderTagType.Default);
			global::UnityEngine.Rendering.ShaderTagId shaderTagId = default;
			_shaderTagId = new global::UnityEngine.Rendering.ShaderTagId(tag);
			global::UnityEngine.Rendering.RenderQueueRange opaque = global::UnityEngine.Rendering.RenderQueueRange.opaque;
			global::UnityEngine.Rendering.RenderQueueRange? renderQueueRange = null;
			renderQueueRange = opaque;
			int layerMask = targetLayer;
			global::UnityEngine.Rendering.FilteringSettings filteringSettings = default;
			_opaqueFilteringSettings = new global::UnityEngine.Rendering.FilteringSettings(renderQueueRange, layerMask);
			global::UnityEngine.Rendering.RenderQueueRange transparent = global::UnityEngine.Rendering.RenderQueueRange.transparent;
			global::UnityEngine.Rendering.RenderQueueRange? renderQueueRange2 = null;
			renderQueueRange2 = transparent;
			int layerMask2 = targetLayer;
			global::UnityEngine.Rendering.FilteringSettings filteringSettings2 = default;
			_transparentFilteringSettings = new global::UnityEngine.Rendering.FilteringSettings(renderQueueRange2, layerMask2);
			global::UnityEngine.Rendering.RenderStateBlock renderStateBlock = default;
			_renderStateBlock = new global::UnityEngine.Rendering.RenderStateBlock(global::UnityEngine.Rendering.RenderStateMask.Nothing);
			_fadeOutBlendMaterial = fadeOutBlendMaterial;
		}

		public void Setup(global::UnityEngine.Rendering.RTHandle destColorHandle, global::UnityEngine.Rendering.RTHandle destDepthHandle, SekaiBuffer buffer)
		{
			_destColorHandle = destColorHandle;
			_destDepthHandle = destDepthHandle;
			_buffer = buffer;
		}

		public override void Configure(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.RenderTextureDescriptor cameraTextureDescriptor)
		{
			bool flag = (_isEnablePostProcess = global::Sekai.Rendering.Components.EnablePostEffectToCameraDecoration.EnablePostEffect);
			renderPassEvent = (flag ? global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents : global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing);
			global::UnityEngine.Rendering.RTHandle rTHandle;
			global::UnityEngine.Rendering.RTHandle rTHandle2;
			if (flag)
			{
				rTHandle = _buffer.SekaiBufferColorHandle;
				rTHandle2 = _buffer.SekaiBufferDepthHandle;
			}
			else
			{
				rTHandle = _destColorHandle;
				rTHandle2 = _destDepthHandle;
			}
			ConfigureTarget(rTHandle, rTHandle2);
			ConfigureClear(global::UnityEngine.Rendering.ClearFlag.Depth, default);
		}

		public override void Execute(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			ExecCount++; LastCam = renderingData.cameraData.camera != null ? renderingData.cameraData.camera.name : "-"; // C3v diag
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = global::UnityEngine.Rendering.CommandBufferPool.Get();
			global::UnityEngine.Rendering.ProfilingSampler sampler = profilingSampler;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, sampler))
			{
				DrawContext(commandBuffer, context, ref renderingData, isOpaque: true);
				DrawContext(commandBuffer, context, ref renderingData, isOpaque: false);
			}
			global::UnityEngine.Rendering.ScriptableRenderContext scriptableRenderContext = context;
			scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
			commandBuffer.Clear();
			global::Sekai.Rendering.Components.FadeOut component = global::UnityEngine.Rendering.VolumeManager.instance.stack.GetComponent<global::Sekai.Rendering.Components.FadeOut>();
			bool flag;
			if (component != null)
			{
				if (!component.IsActive())
				{
					profilingScope = new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, profilingSampler);
					flag = true;
				}
				else
				{
					global::UnityEngine.Rendering.ProfilingSampler sampler2 = profilingSampler;
					SekaiBuffer buffer = _buffer;
					profilingScope = new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, sampler2);
					if (buffer != null)
					{
						try
						{
							Blit(cmd: commandBuffer, source: _destColorHandle, destination: _buffer.SekaiBufferColorHandle);
							flag = false;
						}
						finally
						{
							profilingScope.Dispose();
						}
						goto IL_022d;
					}
					flag = true;
				}
			}
			else
			{
				profilingScope = new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, profilingSampler);
				flag = true;
			}
			profilingScope.Dispose();
			IL_022d:
			scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
			commandBuffer.Clear();
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, profilingSampler);
			if (!flag)
			{
				try
				{
					float value = component.fadeOut.value;
					float value2 = component.fadeOutLerp.value;
					_fadeOutBlendMaterial.SetVector(global::Sekai.Rendering.PostPrcessV2.Property.FadeOutParams, new global::UnityEngine.Vector4
					{
						x = value + value + -1f,
						y = value2 + value2 + -1f
					});
					global::UnityEngine.Rendering.Blitter.BlitCameraTexture(commandBuffer, _buffer.SekaiBufferColorHandle, _destColorHandle, _fadeOutBlendMaterial, 0);
				}
				finally
				{
					profilingScope.Dispose();
				}
			}
			else
			{
				profilingScope.Dispose();
			}
			scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
			commandBuffer.Clear();
			global::UnityEngine.Rendering.CommandBufferPool.Release(commandBuffer);
		}

		private void DrawContext(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData, bool isOpaque)
		{
			cmd.SetGlobalVector(s_DrawObjectPassDataPropID, new global::UnityEngine.Vector4
			{
				w = ((!isOpaque) ? 0f : 1f)
			});
			bool flag = renderingData.cameraData.IsCameraProjectionMatrixFlipped();
			cmd.SetGlobalVector(global::UnityEngine.Rendering.Universal.ShaderPropertyId.scaleBiasRt, new global::UnityEngine.Vector4
			{
				x = ((!flag) ? 1f : (-1f)),
				y = ((!flag) ? 0f : 1f),
				z = ((!flag) ? 1f : (-1f)),
				w = 1f
			});
			global::UnityEngine.Rendering.ScriptableRenderContext scriptableRenderContext = context;
			scriptableRenderContext.ExecuteCommandBuffer(cmd);
			cmd.Clear();
			global::UnityEngine.Rendering.FilteringSettings filteringSettings;
			global::UnityEngine.Rendering.DrawingSettings drawingSettings;
			global::UnityEngine.Rendering.CullingResults cullResults;
			if (isOpaque)
			{
				global::UnityEngine.Rendering.SortingCriteria defaultOpaqueSortFlags = renderingData.cameraData.defaultOpaqueSortFlags;
				filteringSettings = _opaqueFilteringSettings;
				drawingSettings = CreateDrawingSettings(_shaderTagId, ref renderingData, defaultOpaqueSortFlags);
				cullResults = renderingData.cullResults;
			}
			else
			{
				filteringSettings = _transparentFilteringSettings;
				drawingSettings = CreateDrawingSettings(_shaderTagId, ref renderingData, global::UnityEngine.Rendering.SortingCriteria.CommonTransparent);
				cullResults = renderingData.cullResults;
			}
			scriptableRenderContext.DrawRenderers(cullResults, ref drawingSettings, ref filteringSettings, ref _renderStateBlock);
		}

		private void ChangeRenderPassEvent(bool isEnablePostProcess)
		{
			_isEnablePostProcess = isEnablePostProcess;
			renderPassEvent = ((!isEnablePostProcess) ? global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing : global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents);
		}
	}
}
