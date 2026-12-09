using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OverdrawForURP
{
	public class MysekaiOverdrawPass : global::UnityEngine.Rendering.Universal.ScriptableRenderPass
	{
		private string profilerTag;

		private global::UnityEngine.Rendering.FilteringSettings filteringSettings;

		private global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> tagIdList = new global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId>();

		private global::UnityEngine.Rendering.ProfilingSampler sampler;

		private bool isOpaque;

		private global::UnityEngine.Material material;

		public MysekaiOverdrawPass(string profilerTag, global::UnityEngine.Rendering.RenderQueueRange renderQueueRange, global::UnityEngine.Shader shader, bool isOpaque)
		{
			this.profilerTag = profilerTag;
			this.isOpaque = isOpaque;
			profilingSampler = new global::UnityEngine.Rendering.ProfilingSampler("MysekaiOverdrawPass");
			sampler = new global::UnityEngine.Rendering.ProfilingSampler(profilerTag);
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> list = tagIdList;
			global::UnityEngine.Rendering.ShaderTagId shaderTagId = default;
			list.Add(new global::UnityEngine.Rendering.ShaderTagId("UniversalForward"));
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> list2 = tagIdList;
			global::UnityEngine.Rendering.ShaderTagId shaderTagId2 = default;
			list2.Add(new global::UnityEngine.Rendering.ShaderTagId("LightweightForward"));
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> list3 = tagIdList;
			global::UnityEngine.Rendering.ShaderTagId shaderTagId3 = default;
			list3.Add(new global::UnityEngine.Rendering.ShaderTagId("SRPDefaultUnlit"));
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> list4 = tagIdList;
			global::UnityEngine.Rendering.ShaderTagId shaderTagId4 = default;
			list4.Add(new global::UnityEngine.Rendering.ShaderTagId("MysekaiObject"));
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> list5 = tagIdList;
			global::UnityEngine.Rendering.ShaderTagId shaderTagId5 = default;
			list5.Add(new global::UnityEngine.Rendering.ShaderTagId("MysekaiEffect"));
			global::UnityEngine.Rendering.RenderQueueRange? renderQueueRange2 = null;
			renderQueueRange2 = renderQueueRange;
			int layerMask = global::UnityEngine.LayerMask.NameToLayer("Everything");
			global::UnityEngine.Rendering.FilteringSettings filteringSettings = default;
			this.filteringSettings = new global::UnityEngine.Rendering.FilteringSettings(renderQueueRange2, layerMask);
			material = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(shader);
		}

		public override void Execute(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ScriptableRenderContext scriptableRenderContext = context;
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = global::UnityEngine.Rendering.CommandBufferPool.Get();
			global::UnityEngine.Rendering.ProfilingSampler profilingSampler = sampler;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, profilingSampler))
			{
				if (isOpaque)
				{
					global::UnityEngine.Camera camera = renderingData.cameraData.camera;
					if (!renderingData.cameraData.isSceneViewCamera)
					{
						if (camera.TryGetComponent<global::UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(out var component) && component.renderType == global::UnityEngine.Rendering.Universal.CameraRenderType.Base)
						{
							commandBuffer.ClearRenderTarget(clearDepth: true, clearColor: true, new global::UnityEngine.Color
							{
								a = global::Sekai.Rendering.SekaiPassthrough.Enabled ? 0f : 1f
							});
						}
					}
					else
					{
						commandBuffer.ClearRenderTarget(clearDepth: true, clearColor: true, new global::UnityEngine.Color
						{
							a = global::Sekai.Rendering.SekaiPassthrough.Enabled ? 0f : 1f
						});
					}
				}
				scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
				global::UnityEngine.Rendering.DrawingSettings drawingSettings = CreateDrawingSettings(tagIdList, ref renderingData, (!isOpaque) ? global::UnityEngine.Rendering.SortingCriteria.CommonTransparent : renderingData.cameraData.defaultOpaqueSortFlags);
				drawingSettings.overrideMaterial = material;
				scriptableRenderContext.DrawRenderers(renderingData.cullResults, ref drawingSettings, ref filteringSettings);
			}
			scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
			global::UnityEngine.Rendering.CommandBufferPool.Release(commandBuffer);
		}
	}
}
