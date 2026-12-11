using System;
using UnityEngine.Experimental.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal.Internal
{
	public class FinalBlitPass : global::UnityEngine.Rendering.Universal.ScriptableRenderPass
	{
		public static int ExecCount; public static string LastCam = ""; public static string LastDst = ""; public static string LastSrc = ""; // C3x diag
		internal class PassData
		{
			internal global::UnityEngine.Material blitMaterial;

			internal global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle source;

			internal global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle destination;

			internal int sourceID;

			internal global::UnityEngine.Vector4 hdrOutputLuminanceParams;

			internal global::UnityEngine.Rendering.Universal.RenderingData renderingData;
		}

		private global::UnityEngine.Rendering.RTHandle m_Source;

		private global::UnityEngine.Material m_BlitMaterial;

		private global::UnityEngine.Material m_BlitHDRMaterial;

		public FinalBlitPass(global::UnityEngine.Rendering.Universal.RenderPassEvent evt, global::UnityEngine.Material blitMaterial, global::UnityEngine.Material blitHDRMaterial)
		{
			profilingSampler = new global::UnityEngine.Rendering.ProfilingSampler("FinalBlitPass");
			useNativeRenderPass = false;
			m_BlitMaterial = blitMaterial;
			m_BlitHDRMaterial = blitHDRMaterial;
			renderPassEvent = evt;
		}

		public void Dispose()
		{
		}

		[global::System.ObsoleteAttribute("Use RTHandles for colorHandle")]
		public void Setup(global::UnityEngine.RenderTextureDescriptor baseDescriptor, global::UnityEngine.Rendering.Universal.RenderTargetHandle colorHandle)
		{
			global::UnityEngine.Rendering.RTHandle source = m_Source;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier2;
			int num2;
			if (source != null)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier nameID = source.nameID;
				global::UnityEngine.Rendering.RenderTargetIdentifier? renderTargetIdentifier = null;
				renderTargetIdentifier = nameID;
				bool num = renderTargetIdentifier.HasValue;
				renderTargetIdentifier2 = renderTargetIdentifier.GetValueOrDefault();
				num2 = (num ? 1 : 0);
			}
			else
			{
				renderTargetIdentifier2 = default;
				num2 = 0;
			}
			global::UnityEngine.Rendering.Universal.RenderTargetHandle renderTargetHandle = colorHandle;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier3 = renderTargetHandle.Identifier();
			if (num2 != 0)
			{
				if (renderTargetIdentifier2 != renderTargetIdentifier3)
				{
					m_Source = global::UnityEngine.Rendering.RTHandles.Alloc(renderTargetHandle.Identifier());
				}
			}
			else
			{
				m_Source = global::UnityEngine.Rendering.RTHandles.Alloc(renderTargetHandle.Identifier());
			}
		}

		public void Setup(global::UnityEngine.RenderTextureDescriptor baseDescriptor, global::UnityEngine.Rendering.RTHandle colorHandle)
		{
			m_Source = colorHandle;
		}

		private static void SetupHDROutput(global::UnityEngine.ColorGamut hdrDisplayColorGamut, global::UnityEngine.Material material, global::UnityEngine.Rendering.HDROutputUtils.Operation hdrOperation, global::UnityEngine.Vector4 hdrOutputParameters)
		{
			material.SetVector(global::UnityEngine.Rendering.Universal.ShaderPropertyId.hdrOutputLuminanceParams, hdrOutputParameters);
			global::UnityEngine.Rendering.HDROutputUtils.ConfigureHDROutput(material, hdrDisplayColorGamut, hdrOperation);
		}

		public override void OnCameraSetup(global::UnityEngine.Rendering.CommandBuffer cmd, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			global::UnityEngine.Rendering.Universal.DebugHandler activeDebugHandler = global::UnityEngine.Rendering.Universal.ScriptableRenderPass.GetActiveDebugHandler(ref renderingData);
			if (activeDebugHandler != null && activeDebugHandler.WriteToDebugScreenTexture(ref renderingData.cameraData))
			{
				ConfigureTarget(activeDebugHandler.DebugScreenColorHandle, activeDebugHandler.DebugScreenDepthHandle);
			}
		}

		public override void Execute(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			ExecCount++; // C3x diag: does the Sekai final blit run for our per-eye camera, and where does it write?
			try { var _c = renderingData.cameraData.camera; LastCam = _c != null ? _c.name : "-"; LastDst = _c != null ? (_c.targetTexture != null ? _c.targetTexture.name : "screen") : "-"; LastSrc = m_Source != null ? m_Source.name : "null"; } catch { }
			bool isHDROutputActive = renderingData.cameraData.isHDROutputActive;
			global::UnityEngine.Material material = ((!isHDROutputActive) ? m_BlitMaterial : m_BlitHDRMaterial);
			if (material == null)
			{
				object[] array = new object[2] { material, null };
				string name = GetType().Name;
				if (name != null)
				{
					array[1] = name;
					global::UnityEngine.Debug.LogErrorFormat("Missing {0}. {1} render pass will not execute. Check for missing reference in the renderer resources.", array);
				}
				else
				{
					array[1] = name;
					global::UnityEngine.Debug.LogErrorFormat("Missing {0}. {1} render pass will not execute. Check for missing reference in the renderer resources.", array);
				}
				return;
			}
			global::UnityEngine.Rendering.RenderTargetIdentifier cameraTargetIdentifier = global::UnityEngine.Rendering.Universal.RenderingUtils.GetCameraTargetIdentifier(ref renderingData);
			global::UnityEngine.Rendering.Universal.DebugHandler activeDebugHandler = global::UnityEngine.Rendering.Universal.ScriptableRenderPass.GetActiveDebugHandler(ref renderingData);
			int num = ((activeDebugHandler != null && activeDebugHandler.WriteToDebugScreenTexture(ref renderingData.cameraData)) ? 1 : 0);
			global::UnityEngine.Rendering.RTHandleStaticHelpers.SetRTHandleStaticWrapper(cameraTargetIdentifier);
			global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer = renderingData.cameraData.renderer;
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = renderingData.commandBuffer;
			global::UnityEngine.Rendering.RTHandle source = m_Source;
			global::UnityEngine.Rendering.RTHandle s_RTHandleWrapper = global::UnityEngine.Rendering.RTHandleStaticHelpers.s_RTHandleWrapper;
			if (source == renderer.GetCameraColorFrontBuffer(commandBuffer))
			{
				m_Source = renderingData.cameraData.renderer.cameraColorTargetHandle;
			}
			global::UnityEngine.Rendering.ProfilingSampler sampler = global::UnityEngine.Rendering.ProfilingSampler.Get(global::UnityEngine.Rendering.Universal.URPProfileId.FinalBlit);
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, sampler))
			{
				material.enabledKeywords = null;
				global::UnityEngine.Rendering.CoreUtils.SetKeyword(commandBuffer, "_LINEAR_TO_SRGB_CONVERSION", renderingData.cameraData.requireSrgbConversion);
				if (isHDROutputActive)
				{
					global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.GetHDROutputLuminanceParameters(tonemapping: global::UnityEngine.Rendering.VolumeManager.instance.stack.GetComponent<global::UnityEngine.Rendering.Universal.Tonemapping>(), hdrDisplayInformation: renderingData.cameraData.hdrDisplayInformation, hdrDisplayColorGamut: renderingData.cameraData.hdrDisplayColorGamut, hdrOutputParameters: out var hdrOutputParameters);
					SetupHDROutput(renderingData.cameraData.hdrDisplayColorGamut, material, (global::UnityEngine.Rendering.HDROutputUtils.Operation)(((activeDebugHandler == null) ? 2 : ((!activeDebugHandler.HDRDebugViewIsActive(ref renderingData.cameraData)) ? 2 : 0)) | ((renderingData.cameraData.postProcessEnabled ? 1 : 0) ^ 1)), hdrOutputParameters);
				}
				global::UnityEngine.Rendering.RTHandle source2 = m_Source;
				if (num != 0)
				{
					global::UnityEngine.RenderTexture rt = source2.rt;
					int pass = ((rt is not null && rt.filterMode == global::UnityEngine.FilterMode.Bilinear) ? 1 : 0);
					global::UnityEngine.Rendering.RTHandle source3 = m_Source;
					float y;
					float x2;
					if (source3.useScaling)
					{
						global::UnityEngine.Rendering.RTHandleProperties rtHandleProperties = source3.rtHandleProperties;
						global::UnityEngine.Rendering.RTHandleProperties rtHandleProperties2 = m_Source.rtHandleProperties;
						float x = rtHandleProperties.rtHandleScale.x;
						y = rtHandleProperties2.rtHandleScale.y;
						x2 = x;
					}
					else
					{
						x2 = global::UnityEngine.Vector2.one.x;
						y = global::UnityEngine.Vector2.one.y;
					}
					global::UnityEngine.Rendering.Blitter.BlitTexture(commandBuffer, m_Source, new global::UnityEngine.Vector4
					{
						x = x2,
						y = y
					}, material, pass);
					renderingData.cameraData.renderer.ConfigureCameraTarget(activeDebugHandler.DebugScreenColorHandle, activeDebugHandler.DebugScreenDepthHandle);
				}
				else
				{
					ExecutePass(ref renderingData, material, s_RTHandleWrapper, source2);
					renderingData.cameraData.renderer.ConfigureCameraTarget(s_RTHandleWrapper, s_RTHandleWrapper);
				}
			}
		}

		private static void ExecutePass(ref global::UnityEngine.Rendering.Universal.RenderingData renderingData, global::UnityEngine.Material blitMaterial, global::UnityEngine.Rendering.RTHandle cameraTarget, global::UnityEngine.Rendering.RTHandle source)
		{
			global::UnityEngine.Rendering.Universal.CameraData cameraData = renderingData.cameraData;
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = renderingData.commandBuffer;
			bool isSceneViewCamera = cameraData.isSceneViewCamera;
			bool enabled = cameraData.xr.enabled;
			global::UnityEngine.RenderTexture rt = source.rt;
			global::UnityEngine.Rendering.Universal.RenderingUtils.FinalBlit(passIndex: (rt is not null && rt.filterMode == global::UnityEngine.FilterMode.Bilinear) ? 1 : 0, cmd: commandBuffer, cameraData: ref cameraData, source: source, destination: cameraTarget, loadAction: (!enabled) ? ((!isSceneViewCamera) ? ((global::UnityEngine.Rendering.RenderBufferLoadAction)((byte)((cameraData.isDefaultViewport ? 1 : 0) & 1) << 1)) : global::UnityEngine.Rendering.RenderBufferLoadAction.DontCare) : global::UnityEngine.Rendering.RenderBufferLoadAction.Load, storeAction: global::UnityEngine.Rendering.RenderBufferStoreAction.Store, material: blitMaterial);
		}

		internal void Render(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData, global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle src, global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle dest, global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle overlayUITexture)
		{
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder = default;
			PassData passData;
			using global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder2 = renderGraph.AddRenderPass<PassData>("Final Blit", out passData, profilingSampler);
			bool isHDROutputActive = renderingData.cameraData.isHDROutputActive;
			global::UnityEngine.Material blitMaterial = ((!isHDROutputActive) ? m_BlitMaterial : m_BlitHDRMaterial);
			passData.blitMaterial = blitMaterial;
			passData.source = src;
			passData.destination = dest;
			global::UnityEngine.Rendering.Universal.RenderingData renderingData2 = renderingData;
			passData.renderingData = renderingData2;
			int sourceTex = global::UnityEngine.Rendering.Universal.ShaderPropertyId.sourceTex;
			passData.sourceID = sourceTex;
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle textureHandle = renderGraphBuilder2.UseColorBuffer(in passData.destination, 0);
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle textureHandle2 = renderGraphBuilder2.ReadTexture(in passData.source);
			if (isHDROutputActive)
			{
				global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle textureHandle3 = overlayUITexture;
				if (!textureHandle3.IsValid())
				{
					passData.hdrOutputLuminanceParams = new global::UnityEngine.Vector4
					{
						x = -1f,
						y = -1f,
						z = -1f,
						w = -1f
					};
				}
				else
				{
					global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.GetHDROutputLuminanceParameters(tonemapping: global::UnityEngine.Rendering.VolumeManager.instance.stack.GetComponent<global::UnityEngine.Rendering.Universal.Tonemapping>(), hdrDisplayInformation: renderingData.cameraData.hdrDisplayInformation, hdrDisplayColorGamut: renderingData.cameraData.hdrDisplayColorGamut, hdrOutputParameters: out passData.hdrOutputLuminanceParams);
					global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle textureHandle4 = renderGraphBuilder2.ReadTexture(in textureHandle3);
				}
			}
			else
			{
				passData.hdrOutputLuminanceParams = new global::UnityEngine.Vector4
				{
					x = -1f,
					y = -1f,
					z = -1f,
					w = -1f
				};
			}
			global::UnityEngine.Rendering.CoreUtils.SetKeyword(renderingData.commandBuffer, "_LINEAR_TO_SRGB_CONVERSION", renderingData.cameraData.requireSrgbConversion);
			renderGraphBuilder2.SetRenderFunc((PassData data, global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphContext context) =>
			{
				int sourceID = data.sourceID;
				data.blitMaterial.SetTexture(sourceID, data.source);
				if (data.hdrOutputLuminanceParams.w >= 0f)
				{
					bool postProcessEnabled = data.renderingData.cameraData.postProcessEnabled;
					SetupHDROutput(data.renderingData.cameraData.hdrDisplayColorGamut, data.blitMaterial, (!postProcessEnabled) ? (global::UnityEngine.Rendering.HDROutputUtils.Operation.ColorConversion | global::UnityEngine.Rendering.HDROutputUtils.Operation.ColorEncoding) : global::UnityEngine.Rendering.HDROutputUtils.Operation.ColorEncoding, data.hdrOutputLuminanceParams);
				}
				ExecutePass(blitMaterial: data.blitMaterial, cameraTarget: data.destination, source: data.source, renderingData: ref data.renderingData);
			});
		}
	}
}
