using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace Sekai.Rendering
{
	public sealed class SekaiRenderer : global::UnityEngine.Rendering.Universal.ScriptableRenderer
	{
		private static class Profiling
		{
			private const string k_Name = "SekaiRenderer";

			public static readonly global::UnityEngine.Rendering.ProfilingSampler createCameraRenderTarget = new global::UnityEngine.Rendering.ProfilingSampler("SekaiRenderer.CreateCameraRenderTarget");
		}

		private struct RenderPassInputSummary
		{
			internal bool requiresDepthTexture;

			internal bool requiresDepthPrepass;

			internal bool requiresNormalsTexture;

			internal bool requiresColorTexture;

			internal bool requiresColorTextureCreated;

			internal bool requiresMotionVectors;

			internal global::UnityEngine.Rendering.Universal.RenderPassEvent requiresDepthNormalAtEvent;

			internal global::UnityEngine.Rendering.Universal.RenderPassEvent requiresDepthTextureEarliestEvent;
		}

		private const global::UnityEngine.Experimental.Rendering.GraphicsFormat k_DepthStencilFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt;

		private const int k_DepthBufferBits = 24;

		private const int k_FinalBlitPassQueueOffset = 1;

		private const int k_AfterFinalBlitPassQueueOffset = 2;

		private static readonly global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> k_DepthNormalsOnly;

		private bool m_Clustering;

		private global::UnityEngine.Rendering.Universal.Internal.DepthOnlyPass m_DepthPrepass;

		private global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass m_PrimedDepthCopyPass;

		private global::UnityEngine.Rendering.Universal.Internal.DrawObjectsWithRenderingLayersPass m_RenderOpaqueForwardWithRenderingLayersPass;

		private global::UnityEngine.Rendering.Universal.DrawSkyboxPass m_DrawSkyboxPass;

		private global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass m_CopyDepthPass;

		private global::UnityEngine.Rendering.Universal.InvokeOnRenderObjectCallbackPass m_OnRenderObjectCallbackPass;

		private global::UnityEngine.Rendering.Universal.Internal.FinalBlitPass m_FinalBlitPass;

		private global::UnityEngine.Rendering.Universal.CapturePass m_CapturePass;

		private global::UnityEngine.Rendering.Universal.XROcclusionMeshPass m_XROcclusionMeshPass;

		private global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass m_XRCopyDepthPass;

		private global::UnityEngine.Rendering.Universal.DrawScreenSpaceUIPass m_DrawOffscreenUIPass;

		private global::UnityEngine.Rendering.Universal.DrawScreenSpaceUIPass m_DrawOverlayUIPass;

		internal SekaiRenderTargetBufferSystem m_ColorBufferSystem;

		internal global::UnityEngine.Rendering.RTHandle m_ActiveCameraColorAttachment;

		private global::UnityEngine.Rendering.RTHandle m_ColorFrontBuffer;

		internal global::UnityEngine.Rendering.RTHandle m_ActiveCameraDepthAttachment;

		internal global::UnityEngine.Rendering.RTHandle m_CameraDepthAttachment;

		private global::UnityEngine.Rendering.RTHandle m_XRTargetHandleAlias;

		internal global::UnityEngine.Rendering.RTHandle m_DepthTexture;

		private global::UnityEngine.Rendering.RTHandle m_NormalsTexture;

		private global::UnityEngine.Rendering.RTHandle m_DecalLayersTexture;

		private global::UnityEngine.Rendering.RTHandle m_OpaqueColor;

		private global::UnityEngine.Rendering.RTHandle m_MotionVectorColor;

		private global::UnityEngine.Rendering.RTHandle m_MotionVectorDepth;

		private global::UnityEngine.Rendering.Universal.Internal.ForwardLights m_ForwardLights;

		private global::UnityEngine.Rendering.Universal.Internal.DeferredLights m_DeferredLights;

		private global::UnityEngine.Rendering.Universal.RenderingMode m_RenderingMode;

		private global::UnityEngine.Rendering.Universal.DepthPrimingMode m_DepthPrimingMode;

		private global::UnityEngine.Rendering.Universal.CopyDepthMode m_CopyDepthMode;

		private bool m_DepthPrimingRecommended;

		private global::UnityEngine.Rendering.StencilState m_DefaultStencilState;

		private global::UnityEngine.Rendering.Universal.LightCookieManager m_LightCookieManager;

		private global::UnityEngine.Rendering.Universal.IntermediateTextureMode m_IntermediateTextureMode;

		private bool m_VulkanEnablePreTransform;

		private global::UnityEngine.Material m_BlitMaterial;

		private global::UnityEngine.Material m_BlitHDRMaterial;

		private global::UnityEngine.Material m_CopyDepthMaterial;

		private global::UnityEngine.Material m_SamplingMaterial;

		private global::UnityEngine.Material m_StencilDeferredMaterial;

		private global::UnityEngine.Material m_CameraMotionVecMaterial;

		private global::UnityEngine.Material m_ObjectMotionVecMaterial;

		private global::UnityEngine.Rendering.Universal.PostProcessPasses m_PostProcessPasses;

		internal global::UnityEngine.Rendering.Universal.RenderingMode renderingModeRequested => m_RenderingMode;

		internal global::UnityEngine.Rendering.Universal.RenderingMode renderingModeActual
		{
			get
			{
				global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = m_RenderingMode;
				if (renderingMode == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					if (!global::UnityEngine.GL.wireframe)
					{
						global::UnityEngine.Rendering.Universal.DebugHandler debugHandler = DebugHandler;
						if (debugHandler != null && debugHandler.IsActiveModeUnsupportedForDeferred)
						{
							renderingMode = global::UnityEngine.Rendering.Universal.RenderingMode.Forward;
						}
						else
						{
							global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights = m_DeferredLights;
							if (deferredLights == null)
							{
								return global::UnityEngine.Rendering.Universal.RenderingMode.Forward;
							}
							renderingMode = (deferredLights.IsRuntimeSupportedThisFrame() ? ((!m_DeferredLights.IsOverlay) ? m_RenderingMode : global::UnityEngine.Rendering.Universal.RenderingMode.Forward) : global::UnityEngine.Rendering.Universal.RenderingMode.Forward);
						}
					}
					else
					{
						renderingMode = global::UnityEngine.Rendering.Universal.RenderingMode.Forward;
					}
				}
				return renderingMode;
			}
		}

		internal bool accurateGbufferNormals
		{
			get
			{
				global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights = m_DeferredLights;
				if (deferredLights != null)
				{
					return deferredLights.AccurateGbufferNormals;
				}
				return false;
			}
		}

		public global::UnityEngine.Rendering.Universal.DepthPrimingMode depthPrimingMode
		{
			get
			{
				return m_DepthPrimingMode;
			}
			set
			{
				m_DepthPrimingMode = value;
			}
		}

		internal SekaiRendererData Data { get; }

		internal bool ApplySekaiPostProcess { get; }

		internal global::UnityEngine.Rendering.StencilState DefaultStencilState => m_DefaultStencilState;

		internal global::UnityEngine.Rendering.Universal.StencilStateData StencilData { get; }

		internal global::UnityEngine.Rendering.RTHandle ActiveCameraColorAttachment => m_ActiveCameraColorAttachment;
		// C2r: last composed color RT (set during Setup) for the VR driver to blit into eye RTs.
		public static global::UnityEngine.Rendering.RTHandle LastColorAttachmentStatic;
		public static int SetupCount; // C2s evidence
		public static int LiveInstanceID; // C2y: instance id of the SekaiRenderer that last ran Setup (detects renderer recreation)
		public static bool ManualNoRelease; // C2y: when raw-OpenXR manual stereo is active, skip per-Dispose ReleaseMRT so _ColorBuffer survives

		internal global::UnityEngine.Material BlitMaterial => m_BlitMaterial;

		internal SekaiUIBuffer SekaiUIBuffer { get; }

		internal SekaiBuffer SekaiBuffer { get; }

		internal global::UnityEngine.Rendering.Universal.Internal.ColorGradingLutPass colorGradingLutPass => ((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).colorGradingLutPass;

		internal global::UnityEngine.Rendering.Universal.PostProcessPass postProcessPass => ((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).postProcessPass;

		internal global::UnityEngine.Rendering.Universal.PostProcessPass finalPostProcessPass => ((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).finalPostProcessPass;

		internal global::UnityEngine.Rendering.RTHandle colorGradingLut => m_PostProcessPasses.m_ColorGradingLut;

		internal global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights => m_DeferredLights;

		public override int SupportedCameraStackingTypes()
		{
			global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = m_RenderingMode;
			if ((uint)renderingMode <= 2u)
			{
				return renderingMode switch
				{
					global::UnityEngine.Rendering.Universal.RenderingMode.Forward => 3, 
					global::UnityEngine.Rendering.Universal.RenderingMode.Deferred => 1, 
					_ => 3, 
				};
			}
			return 0;
		}

		public SekaiRenderer(SekaiRendererData data)
			: base(data)
		{
			global::UnityEngine.Rendering.Universal.PlatformAutoDetect.Initialize();
			m_BlitMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(data.shaders.coreBlitPS);
			m_BlitHDRMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(data.shaders.blitHDROverlay);
			m_CopyDepthMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(data.shaders.copyDepthPS);
			m_SamplingMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(data.shaders.samplingPS);
			m_StencilDeferredMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(data.shaders.stencilDeferredPS);
			m_CameraMotionVecMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(data.shaders.cameraMotionVector);
			m_ObjectMotionVecMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(data.shaders.objectMotionVector);
			StencilData = data.defaultStencilState;
			m_DefaultStencilState = global::UnityEngine.Rendering.StencilState.defaultValue;
			bool overrideStencilState = StencilData.overrideStencilState;
			m_DefaultStencilState.enabled = overrideStencilState;
			global::UnityEngine.Rendering.CompareFunction stencilCompareFunction = StencilData.stencilCompareFunction;
			m_DefaultStencilState.SetCompareFunction(stencilCompareFunction);
			global::UnityEngine.Rendering.StencilOp passOperation = StencilData.passOperation;
			m_DefaultStencilState.SetPassOperation(passOperation);
			global::UnityEngine.Rendering.StencilOp failOperation = StencilData.failOperation;
			m_DefaultStencilState.SetFailOperation(failOperation);
			global::UnityEngine.Rendering.StencilOp zFailOperation = StencilData.zFailOperation;
			m_DefaultStencilState.SetZFailOperation(zFailOperation);
			global::UnityEngine.Rendering.Universal.IntermediateTextureMode intermediateTextureMode = data.intermediateTextureMode;
			Data = data;
			m_IntermediateTextureMode = intermediateTextureMode;
			ApplySekaiPostProcess = data.useSekaiPostProcess;
			SekaiUIBuffer = new SekaiUIBuffer();
			SekaiBuffer = ((!ApplySekaiPostProcess) ? null : new SekaiBuffer());
			global::UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset asset = global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
			if (asset is not null && asset.supportsLightCookies)
			{
				global::UnityEngine.Rendering.Universal.LightCookieManager.Settings settings = global::UnityEngine.Rendering.Universal.LightCookieManager.Settings.Create();
				global::UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset asset2 = global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
				if ((bool)asset2)
				{
					global::UnityEngine.Experimental.Rendering.GraphicsFormat additionalLightsCookieFormat = asset2.additionalLightsCookieFormat;
					global::UnityEngine.Vector2Int additionalLightsCookieResolution = asset2.additionalLightsCookieResolution;
					settings = new global::UnityEngine.Rendering.Universal.LightCookieManager.Settings
					{
						atlas = 
						{
							resolution = additionalLightsCookieResolution,
							format = additionalLightsCookieFormat,
							useMips = settings.atlas.useMips
						},
						maxAdditionalLights = settings.maxAdditionalLights,
						cubeOctahedralSizeScale = settings.cubeOctahedralSizeScale,
						useStructuredBuffer = settings.useStructuredBuffer
					};
				}
				global::UnityEngine.Rendering.Universal.LightCookieManager.Settings settings2 = settings;
				m_LightCookieManager = new global::UnityEngine.Rendering.Universal.LightCookieManager(ref settings2);
			}
			stripShadowsOffVariants = true;
			stripAdditionalLightOffVariants = true;
			bool isXRMobile = global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile;
			global::UnityEngine.Rendering.Universal.LightCookieManager lightCookieManager = m_LightCookieManager;
			stripAdditionalLightOffVariants = (byte)(sbyte)((isXRMobile ? 1u : 0u) ^ 1u) != 0;
			global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = data.renderingMode;
			m_Clustering = renderingMode == global::UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus;
			m_ForwardLights = new global::UnityEngine.Rendering.Universal.Internal.ForwardLights(new global::UnityEngine.Rendering.Universal.Internal.ForwardLights.InitParams
			{
				lightCookieManager = lightCookieManager,
				forwardPlus = (renderingMode == global::UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus)
			});
			global::UnityEngine.Rendering.Universal.RenderingMode renderingMode2 = data.renderingMode;
			global::UnityEngine.Rendering.Universal.DepthPrimingMode depthPrimingMode = data.depthPrimingMode;
			m_RenderingMode = renderingMode2;
			m_DepthPrimingMode = depthPrimingMode;
			m_CopyDepthMode = data.copyDepthMode;
			bool flag = data.useNativeRenderPass;
			if (flag)
			{
				flag = global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2;
			}
			useRenderPassEnabled = flag;
			m_DepthPrimingRecommended = false;
			m_XROcclusionMeshPass = new global::UnityEngine.Rendering.Universal.XROcclusionMeshPass(global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingOpaques);
			m_XRCopyDepthPass = new global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass((global::UnityEngine.Rendering.Universal.RenderPassEvent)1002, m_CopyDepthMaterial);
			m_DepthPrepass = new global::UnityEngine.Rendering.Universal.Internal.DepthOnlyPass(global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingPrePasses, global::UnityEngine.Rendering.RenderQueueRange.opaque, data.opaqueLayerMask);
			if ((m_RenderingMode | global::UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus) == global::UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus)
			{
				m_PrimedDepthCopyPass = new global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass(global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPrePasses, m_CopyDepthMaterial, shouldClear: true);
			}
			global::UnityEngine.Rendering.RenderQueueRange opaque = global::UnityEngine.Rendering.RenderQueueRange.opaque;
			global::UnityEngine.Rendering.Universal.StencilStateData stencilStateData = StencilData;
			if (stencilStateData == null)
			{
				throw new global::System.NullReferenceException();
			}
			m_RenderOpaqueForwardWithRenderingLayersPass = new global::UnityEngine.Rendering.Universal.Internal.DrawObjectsWithRenderingLayersPass(stencilState: m_DefaultStencilState, profilerTag: global::UnityEngine.Rendering.Universal.URPProfileId.DrawOpaqueObjects, opaque: true, evt: global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingOpaques, renderQueueRange: opaque, layerMask: data.opaqueLayerMask, stencilReference: stencilStateData.stencilReference);
			global::UnityEngine.Rendering.Universal.CopyDepthMode copyDepthMode = m_CopyDepthMode;
			global::UnityEngine.Material copyDepthMaterial = m_CopyDepthMaterial;
			bool flag2 = global::UnityEngine.Rendering.Universal.RenderingUtils.MultisampleDepthResolveSupported();
			m_CopyDepthPass = new global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass((copyDepthMode != global::UnityEngine.Rendering.Universal.CopyDepthMode.AfterTransparents) ? global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingSkybox : global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents, copyDepthMaterial, shouldClear: true, copyToDepth: false, copyDepthMode == global::UnityEngine.Rendering.Universal.CopyDepthMode.AfterTransparents && flag2);
			m_DrawSkyboxPass = new global::UnityEngine.Rendering.Universal.DrawSkyboxPass(global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingSkybox);
			m_OnRenderObjectCallbackPass = new global::UnityEngine.Rendering.Universal.InvokeOnRenderObjectCallbackPass(global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingPostProcessing);
			m_DrawOffscreenUIPass = new global::UnityEngine.Rendering.Universal.DrawScreenSpaceUIPass(global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingPostProcessing, renderOffscreen: true);
			m_DrawOverlayUIPass = new global::UnityEngine.Rendering.Universal.DrawScreenSpaceUIPass((global::UnityEngine.Rendering.Universal.RenderPassEvent)1002, renderOffscreen: false);
			global::UnityEngine.Rendering.Universal.PostProcessParams postProcessParams = global::UnityEngine.Rendering.Universal.PostProcessParams.Create();
			global::UnityEngine.Material blitMaterial = m_BlitMaterial;
			global::UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset asset3 = global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
			global::UnityEngine.Rendering.Universal.PostProcessParams postProcessParams2;
			if (!asset3)
			{
				postProcessParams2 = new global::UnityEngine.Rendering.Universal.PostProcessParams
				{
					blitMaterial = blitMaterial,
					requestHDRFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32
				};
			}
			else
			{
				global::UnityEngine.Experimental.Rendering.GraphicsFormat requestHDRFormat = global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.MakeRenderTextureGraphicsFormat(asset3.supportsHDR, asset3.hdrColorBufferPrecision, needsAlpha: false);
				postProcessParams2 = new global::UnityEngine.Rendering.Universal.PostProcessParams
				{
					blitMaterial = blitMaterial,
					requestHDRFormat = requestHDRFormat
				};
			}
			global::UnityEngine.Rendering.Universal.PostProcessData postProcessData = data.postProcessData;
			global::UnityEngine.Rendering.Universal.PostProcessPasses postProcessPasses = default;
			m_PostProcessPasses = new global::UnityEngine.Rendering.Universal.PostProcessPasses(postProcessData, ref postProcessParams2);
			m_CapturePass = new global::UnityEngine.Rendering.Universal.CapturePass(global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRendering);
			m_FinalBlitPass = new global::UnityEngine.Rendering.Universal.Internal.FinalBlitPass((global::UnityEngine.Rendering.Universal.RenderPassEvent)1001, m_BlitMaterial, m_BlitHDRMaterial);
			m_ColorBufferSystem = new SekaiRenderTargetBufferSystem("_CameraColorAttachment");
			supportedRenderingFeatures = new global::UnityEngine.Rendering.Universal.ScriptableRenderer.RenderingFeatures();
			if (m_RenderingMode == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
			{
				supportedRenderingFeatures.msaa = false;
				unsupportedGraphicsDeviceTypes = new global::UnityEngine.Rendering.GraphicsDeviceType[3]
				{
					global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore,
					global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2,
					global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3
				};
			}
			global::UnityEngine.Rendering.LensFlareCommonSRP.maxLensFlareWithOcclusionTemporalSample = 1;
			global::UnityEngine.Rendering.LensFlareCommonSRP.mergeNeeded = 0;
			global::UnityEngine.Rendering.LensFlareCommonSRP.Initialize();
			m_VulkanEnablePreTransform = global::UnityEngine.Rendering.GraphicsSettings.HasShaderDefine(global::UnityEngine.Rendering.BuiltinShaderDefine.UNITY_PRETRANSFORM_TO_DISPLAY_ORIENTATION);
		}

		protected override void Dispose(bool disposing)
		{
			m_ForwardLights.Cleanup();
			m_PostProcessPasses.Dispose();
			m_FinalBlitPass?.Dispose();
			m_DrawOffscreenUIPass?.Dispose();
			m_DrawOverlayUIPass?.Dispose();
			m_XRTargetHandleAlias?.Release();
			if (!ManualNoRelease) SekaiBuffer?.ReleaseMRT();
			ReleaseRenderTargets();
			base.Dispose(disposing: false);
			global::UnityEngine.Rendering.CoreUtils.Destroy(m_BlitMaterial);
			global::UnityEngine.Rendering.CoreUtils.Destroy(m_BlitHDRMaterial);
			global::UnityEngine.Rendering.CoreUtils.Destroy(m_CopyDepthMaterial);
			global::UnityEngine.Rendering.CoreUtils.Destroy(m_SamplingMaterial);
			global::UnityEngine.Rendering.CoreUtils.Destroy(m_StencilDeferredMaterial);
			global::UnityEngine.Rendering.CoreUtils.Destroy(m_CameraMotionVecMaterial);
			global::UnityEngine.Rendering.CoreUtils.Destroy(m_ObjectMotionVecMaterial);
			global::UnityEngine.Rendering.LensFlareCommonSRP.Dispose();
		}

		internal override void ReleaseRenderTargets()
		{
			m_ColorBufferSystem.PeekBackBuffer()?.Release();
			m_PostProcessPasses.ReleaseRenderTargets();
			m_CameraDepthAttachment?.Release();
			m_DepthTexture?.Release();
			m_NormalsTexture?.Release();
			m_DecalLayersTexture?.Release();
			m_OpaqueColor?.Release();
			m_MotionVectorColor?.Release();
			m_MotionVectorDepth?.Release();
			hasReleasedRTs = true;
		}

		private void SetupFinalPassDebug(ref global::UnityEngine.Rendering.Universal.CameraData cameraData)
		{
			global::UnityEngine.Rendering.Universal.DebugHandler debugHandler = DebugHandler;
			if (debugHandler == null || !debugHandler.IsActiveForCamera(ref cameraData))
			{
				return;
			}
			if (DebugHandler.TryGetFullscreenDebugMode(out var debugFullScreenMode, out var textureHeightPercent))
			{
				if (debugFullScreenMode == global::UnityEngine.Rendering.Universal.DebugFullScreenMode.ReflectionProbeAtlas && !m_Clustering)
				{
					DebugHandler.ResetDebugRenderTarget();
					return;
				}
				global::UnityEngine.Camera camera = cameraData.camera;
				int pixelWidth = camera.pixelWidth;
				int pixelHeight = camera.pixelHeight;
				float num14;
				float num15;
				if (debugFullScreenMode != global::UnityEngine.Rendering.Universal.DebugFullScreenMode.ReflectionProbeAtlas)
				{
					float num6;
					if (!((float)textureHeightPercent / 100f < 0f))
					{
						float num = (float)textureHeightPercent / 100f;
						float num2 = 1f;
						float num3 = num;
						uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
						uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
						num6 = ((num3 == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | num5)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : ((!(num3 < num2)) ? num2 : num3))))));
					}
					else
					{
						num6 = 0f;
					}
					float num7 = num6 * (float)pixelWidth;
					float num13;
					if (!((float)textureHeightPercent / 100f < 0f))
					{
						float num8 = (float)textureHeightPercent / 100f;
						float num9 = 1f;
						float num10 = num8;
						uint num11 = (uint)global::System.BitConverter.SingleToInt32Bits(num10);
						uint num12 = (uint)global::System.BitConverter.SingleToInt32Bits(num9);
						num13 = ((num10 == num9) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | num12)) : (((num11 & 0x7FFFFFFF) > 2139095040 && (num11 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : (((num12 & 0x7FFFFFFF) > 2139095040 && (num12 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num12 | 0x400000)) : (((num11 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : (((num12 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num12 | 0x400000)) : ((!(num10 < num9)) ? num9 : num10))))));
					}
					else
					{
						num13 = 0f;
					}
					num14 = num13 * (float)pixelHeight;
					num15 = num7;
				}
				else
				{
					global::UnityEngine.RenderTexture atlasRT = m_ForwardLights.reflectionProbeManager.atlasRT;
					int width = atlasRT.width;
					int height = atlasRT.height;
					float num21;
					if (!((float)textureHeightPercent / 100f < 0f))
					{
						float num16 = (float)textureHeightPercent / 100f;
						float num17 = 1f;
						float num18 = num16;
						uint num19 = (uint)global::System.BitConverter.SingleToInt32Bits(num18);
						uint num20 = (uint)global::System.BitConverter.SingleToInt32Bits(num17);
						num21 = ((num18 == num17) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | num20)) : (((num19 & 0x7FFFFFFF) > 2139095040 && (num19 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num20 & 0x7FFFFFFF) > 2139095040 && (num20 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num20 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num20 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num20 | 0x400000)) : ((!(num18 < num17)) ? num17 : num18))))));
					}
					else
					{
						num21 = 0f;
					}
					float num22 = num21 * (float)pixelHeight * (float)width / (float)height;
					float num28;
					if (!((float)textureHeightPercent / 100f < 0f))
					{
						float num23 = (float)textureHeightPercent / 100f;
						float num24 = 1f;
						float num25 = num23;
						uint num26 = (uint)global::System.BitConverter.SingleToInt32Bits(num25);
						uint num27 = (uint)global::System.BitConverter.SingleToInt32Bits(num24);
						num28 = ((num25 == num24) ? global::System.BitConverter.Int32BitsToSingle((int)(num26 | num27)) : (((num26 & 0x7FFFFFFF) > 2139095040 && (num26 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num26 | 0x400000)) : (((num27 & 0x7FFFFFFF) > 2139095040 && (num27 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 | 0x400000)) : (((num26 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num26 | 0x400000)) : (((num27 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 | 0x400000)) : ((!(num25 < num24)) ? num24 : num25))))));
					}
					else
					{
						num28 = 0f;
					}
					if (!(num22 > num28 * (float)pixelWidth))
					{
						float num34;
						if (!((float)textureHeightPercent / 100f < 0f))
						{
							float num29 = (float)textureHeightPercent / 100f;
							float num30 = 1f;
							float num31 = num29;
							uint num32 = (uint)global::System.BitConverter.SingleToInt32Bits(num31);
							uint num33 = (uint)global::System.BitConverter.SingleToInt32Bits(num30);
							num34 = ((num31 == num30) ? global::System.BitConverter.Int32BitsToSingle((int)(num32 | num33)) : (((num32 & 0x7FFFFFFF) > 2139095040 && (num32 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num32 | 0x400000)) : (((num33 & 0x7FFFFFFF) > 2139095040 && (num33 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num33 | 0x400000)) : (((num32 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num32 | 0x400000)) : (((num33 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num33 | 0x400000)) : ((!(num31 < num30)) ? num30 : num31))))));
						}
						else
						{
							num34 = 0f;
						}
						float num35 = num34 * (float)pixelHeight * (float)width / (float)height;
						float num41;
						if (!((float)textureHeightPercent / 100f < 0f))
						{
							float num36 = (float)textureHeightPercent / 100f;
							float num37 = 1f;
							float num38 = num36;
							uint num39 = (uint)global::System.BitConverter.SingleToInt32Bits(num38);
							uint num40 = (uint)global::System.BitConverter.SingleToInt32Bits(num37);
							num41 = ((num38 == num37) ? global::System.BitConverter.Int32BitsToSingle((int)(num39 | num40)) : (((num39 & 0x7FFFFFFF) > 2139095040 && (num39 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num39 | 0x400000)) : (((num40 & 0x7FFFFFFF) > 2139095040 && (num40 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num40 | 0x400000)) : (((num39 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num39 | 0x400000)) : (((num40 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num40 | 0x400000)) : ((!(num38 < num37)) ? num37 : num38))))));
						}
						else
						{
							num41 = 0f;
						}
						num14 = num41 * (float)pixelHeight;
						num15 = num35;
					}
					else
					{
						int height2 = atlasRT.height;
						int width2 = atlasRT.width;
						float num47;
						if (!((float)textureHeightPercent / 100f < 0f))
						{
							float num42 = (float)textureHeightPercent / 100f;
							float num43 = 1f;
							float num44 = num42;
							uint num45 = (uint)global::System.BitConverter.SingleToInt32Bits(num44);
							uint num46 = (uint)global::System.BitConverter.SingleToInt32Bits(num43);
							num47 = ((num44 == num43) ? global::System.BitConverter.Int32BitsToSingle((int)(num45 | num46)) : (((num45 & 0x7FFFFFFF) > 2139095040 && (num45 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num45 | 0x400000)) : (((num46 & 0x7FFFFFFF) > 2139095040 && (num46 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num46 | 0x400000)) : (((num45 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num45 | 0x400000)) : (((num46 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num46 | 0x400000)) : ((!(num44 < num43)) ? num43 : num44))))));
						}
						else
						{
							num47 = 0f;
						}
						float num48 = num47 * (float)pixelWidth;
						float num54;
						if (!((float)textureHeightPercent / 100f < 0f))
						{
							float num49 = (float)textureHeightPercent / 100f;
							float num50 = 1f;
							float num51 = num49;
							uint num52 = (uint)global::System.BitConverter.SingleToInt32Bits(num51);
							uint num53 = (uint)global::System.BitConverter.SingleToInt32Bits(num50);
							num54 = ((num51 == num50) ? global::System.BitConverter.Int32BitsToSingle((int)(num52 | num53)) : (((num52 & 0x7FFFFFFF) > 2139095040 && (num52 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num52 | 0x400000)) : (((num53 & 0x7FFFFFFF) > 2139095040 && (num53 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num53 | 0x400000)) : (((num52 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num52 | 0x400000)) : (((num53 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num53 | 0x400000)) : ((!(num51 < num50)) ? num50 : num51))))));
						}
						else
						{
							num54 = 0f;
						}
						num14 = num54 * (float)pixelWidth * (float)height2 / (float)width2;
						num15 = num48;
					}
				}
				switch (debugFullScreenMode)
				{
				case global::UnityEngine.Rendering.Universal.DebugFullScreenMode.Depth:
				{
					global::UnityEngine.Rendering.RTHandle depthTexture = m_DepthTexture;
					global::UnityEngine.Rendering.Universal.DebugHandler debugHandler3 = DebugHandler;
					global::UnityEngine.Rendering.RenderTargetIdentifier nameID = depthTexture.nameID;
					if (debugHandler3 == null)
					{
						throw new global::System.NullReferenceException();
					}
					debugHandler3.SetDebugRenderTarget(nameID, new global::UnityEngine.Rect(1f - num15 / (float)pixelWidth, 1f - num14 / (float)pixelHeight, num15 / (float)pixelWidth, num14 / (float)pixelHeight), supportsStereo: true);
					break;
				}
				case global::UnityEngine.Rendering.Universal.DebugFullScreenMode.ReflectionProbeAtlas:
				{
					global::UnityEngine.RenderTexture atlasRT2 = m_ForwardLights.reflectionProbeManager.atlasRT;
					global::UnityEngine.Rendering.Universal.DebugHandler debugHandler2 = DebugHandler;
					global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = atlasRT2;
					if (debugHandler2 == null)
					{
						throw new global::System.NullReferenceException();
					}
					debugHandler2.SetDebugRenderTarget(renderTargetIdentifier, new global::UnityEngine.Rect(1f - num15 / (float)pixelWidth, 1f - num14 / (float)pixelHeight, num15 / (float)pixelWidth, num14 / (float)pixelHeight), supportsStereo: false);
					break;
				}
				}
			}
			else
			{
				DebugHandler.ResetDebugRenderTarget();
			}
		}

		private bool IsDepthPrimingEnabled(ref global::UnityEngine.Rendering.Universal.CameraData cameraData)
		{
			if (CanCopyDepth(ref cameraData))
			{
				bool depthPrimingRecommended = m_DepthPrimingRecommended;
				global::UnityEngine.Rendering.Universal.DepthPrimingMode depthPrimingMode = m_DepthPrimingMode;
				global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = m_RenderingMode;
				bool flag = cameraData.renderType == global::UnityEngine.Rendering.Universal.CameraRenderType.Base || cameraData.clearDepth;
				global::UnityEngine.CameraType cameraType = cameraData.cameraType;
				return flag && ((depthPrimingRecommended && depthPrimingMode == global::UnityEngine.Rendering.Universal.DepthPrimingMode.Auto) || depthPrimingMode == global::UnityEngine.Rendering.Universal.DepthPrimingMode.Forced) && ((int)(renderingMode & global::UnityEngine.Rendering.Universal.RenderingMode.Deferred) | (int)((uint)renderingMode >> 2 << 2)) == 0 && cameraType != global::UnityEngine.CameraType.Reflection;
			}
			return false;
		}

		private bool IsWebGL()
		{
			return false;
		}

		private bool IsGLESDevice()
		{
			if (global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2)
			{
				return true;
			}
			return global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3;
		}

		private bool IsGLDevice()
		{
			if (global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2)
			{
				if (global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3)
				{
					return true;
				}
				return global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore;
			}
			return true;
		}

		public override void Setup(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			// C2s evidence: count Setup calls so the VR driver can tell whether manual liveCam.Render() actually
			// drives SekaiRenderer (if this stalls, manual Render of a disabled cam isn't running the pipeline).
			SetupCount++;
			LiveInstanceID = GetHashCode(); // C2y: ScriptableRenderer has no GetInstanceID; hash is identity-stable per instance (renderer recreation changes it)
			if (SetupCount % 120 == 1)
				global::UnityEngine.Debug.Log("[XRsb] SekaiRenderer.Setup count=" + SetupCount + " inst=" + LiveInstanceID + " cam=" + renderingData.cameraData.camera.name);
			int num26 = default;
			bool flag12 = default;
			int num18 = default;
			int num13 = default;
			int num11 = default;
			bool flag9 = default;
			bool flag8 = default;
			m_ForwardLights.PreSetup(ref renderingData);
			global::UnityEngine.RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
			int width = ((global::UnityEngine.RenderTextureDescriptor)renderingData.cameraData.cameraTargetDescriptor).width;
			int height = ((global::UnityEngine.RenderTextureDescriptor)renderingData.cameraData.cameraTargetDescriptor).height;
			int msaaSamples = ((global::UnityEngine.RenderTextureDescriptor)renderingData.cameraData.cameraTargetDescriptor).msaaSamples;
			int volumeDepth = ((global::UnityEngine.RenderTextureDescriptor)renderingData.cameraData.cameraTargetDescriptor).volumeDepth;
			global::UnityEngine.Camera camera = renderingData.cameraData.camera;
			global::UnityEngine.Rendering.Universal.DebugHandler debugHandler = DebugHandler;
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = renderingData.commandBuffer;
			if (debugHandler != null && debugHandler.IsActiveForCamera(ref renderingData.cameraData))
			{
				if (DebugHandler.WriteToDebugScreenTexture(ref renderingData.cameraData))
				{
					global::UnityEngine.RenderTextureDescriptor descriptor2 = renderingData.cameraData.cameraTargetDescriptor;
					global::UnityEngine.Rendering.Universal.DebugHandler.ConfigureColorDescriptorForDebugScreen(ref descriptor2, renderingData.cameraData.pixelWidth, renderingData.cameraData.pixelHeight);
					bool flag = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref DebugHandler.DebugScreenColorHandle, in descriptor2, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Repeat, isShadowMap: false, 1, 0f, "_DebugScreenColor");
					global::UnityEngine.RenderTextureDescriptor descriptor3 = renderingData.cameraData.cameraTargetDescriptor;
					global::UnityEngine.Rendering.Universal.DebugHandler.ConfigureDepthDescriptorForDebugScreen(ref descriptor3, 24, renderingData.cameraData.pixelWidth, renderingData.cameraData.pixelHeight);
					bool flag2 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref DebugHandler.DebugScreenDepthHandle, in descriptor3, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Repeat, isShadowMap: false, 1, 0f, "_DebugScreenDepth");
				}
				if (DebugHandler.HDRDebugViewIsActive(ref renderingData.cameraData))
				{
					global::UnityEngine.Rendering.Universal.DebugHandler debugHandler2 = DebugHandler;
					global::UnityEngine.Rendering.Universal.DebugDisplaySettingsLighting lightingSettings = debugHandler2.DebugDisplaySettings.lightingSettings;
					debugHandler2.hdrDebugViewPass.Setup(hdrdebugMode: lightingSettings.hdrDebugMode, cameraData: ref renderingData.cameraData);
					EnqueuePass(DebugHandler.hdrDebugViewPass);
				}
			}
			if (renderingData.cameraData.cameraType != global::UnityEngine.CameraType.Game)
			{
				useRenderPassEnabled = false;
			}
			EnqueuePass(m_DrawSkyboxPass);
			bool isPreviewCamera = renderingData.cameraData.isPreviewCamera;
			bool flag3 = (rendererFeatures.Count != 0 && m_IntermediateTextureMode == global::UnityEngine.Rendering.Universal.IntermediateTextureMode.Always && !isPreviewCamera) || (global::UnityEngine.Application.isEditor && m_Clustering);
			RenderPassInputSummary renderPassInputs = GetRenderPassInputs(ref renderingData);
			bool flag4 = global::UnityEngine.Rendering.Universal.RenderingLayerUtils.RequireRenderingLayers(this, rendererFeatures, msaaSamples, out var combinedEvent, out var combinedMaskSize);
			bool flag5 = IsGLDevice();
			int num;
			bool flag6;
			bool flag7;
			int num3;
			bool hasNormalPrepass;
			if (flag4 && !flag5)
			{
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					num = 0;
					flag6 = false;
					byte b = (byte)((renderPassInputs.requiresNormalsTexture ? 1u : 0u) & 1u);
					byte num2 = (byte)((renderPassInputs.requiresNormalsTexture ? 1u : 0u) & 1u);
					flag7 = renderPassInputs.requiresNormalsTexture;
					num3 = num2;
					hasNormalPrepass = b != 0;
				}
				else
				{
					switch (combinedEvent)
					{
					case global::UnityEngine.Rendering.Universal.RenderingLayerUtils.Event.Opaque:
					{
						num = 1;
						flag6 = true;
						byte b2 = (byte)((renderPassInputs.requiresNormalsTexture ? 1u : 0u) & 1u);
						byte num4 = (byte)((renderPassInputs.requiresNormalsTexture ? 1u : 0u) & 1u);
						flag7 = renderPassInputs.requiresNormalsTexture;
						num3 = num4;
						hasNormalPrepass = b2 != 0;
						break;
					}
					default:
						throw new global::System.ArgumentOutOfRangeException();
					case global::UnityEngine.Rendering.Universal.RenderingLayerUtils.Event.DepthNormalPrePass:
						hasNormalPrepass = true;
						num3 = 1;
						num = 0;
						flag6 = false;
						flag7 = true;
						break;
					}
				}
			}
			else
			{
				num = 0;
				flag6 = false;
				byte b3 = (byte)((renderPassInputs.requiresNormalsTexture ? 1u : 0u) & 1u);
				byte num5 = (byte)((renderPassInputs.requiresNormalsTexture ? 1u : 0u) & 1u);
				flag7 = renderPassInputs.requiresNormalsTexture;
				num3 = num5;
				hasNormalPrepass = b3 != 0;
			}
			global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights = m_DeferredLights;
			if (deferredLights != null)
			{
				deferredLights.UseDecalLayers = flag4 && !flag5;
				deferredLights.RenderingLayerMaskSize = combinedMaskSize;
				deferredLights.HasNormalPrepass = hasNormalPrepass;
				deferredLights.ResolveMixedLightingMode(ref renderingData);
				global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights2 = m_DeferredLights;
				global::UnityEngine.Rendering.Universal.CameraRenderType renderType = renderingData.cameraData.renderType;
				bool useRenderPass = deferredLights2.UseRenderPass;
				deferredLights2.IsOverlay = renderType == global::UnityEngine.Rendering.Universal.CameraRenderType.Overlay;
				if (useRenderPass)
				{
					foreach (global::UnityEngine.Rendering.Universal.ScriptableRenderPass item in activeRenderPassQueue)
					{
						if ((uint)(item.renderPassEvent + -220) > 10u)
						{
							continue;
						}
						m_DeferredLights.DisableFramebufferFetchInput();
						break;
					}
				}
			}
			int num6 = ((renderingData.cameraData.postProcessEnabled && m_PostProcessPasses.isCreated) ? 1 : 0);
			int num7;
			int num8;
			if (renderingData.postProcessingEnabled)
			{
				bool isCreated = m_PostProcessPasses.isCreated;
				if (num6 == 0)
				{
					num7 = (isCreated ? 1 : 0);
					num8 = 0;
					goto IL_0936;
				}
				num7 = (isCreated ? 1 : 0);
			}
			else
			{
				if (num6 == 0)
				{
					num7 = 0;
					num8 = 0;
					goto IL_0936;
				}
				num7 = 0;
			}
			num8 = (renderingData.cameraData.postProcessingRequiresDepthTexture ? 1 : 0);
			goto IL_0936;
			IL_1ff2:
			int count = rendererFeatures.Count;
			if (!isPreviewCamera && count != 0)
			{
				ConfigureCameraColorTarget(m_ColorBufferSystem.PeekBackBuffer());
			}
			ConfigureCameraTarget(m_ActiveCameraColorAttachment, m_ActiveCameraDepthAttachment);
			global::UnityEngine.Rendering.Universal.ScriptableRenderPass scriptableRenderPass = activeRenderPassQueue.Find((global::UnityEngine.Rendering.Universal.ScriptableRenderPass x) => x.renderPassEvent == global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing);
			int num9 = ((!flag8 && !flag9) ? (((num8 | (renderingData.cameraData.requiresDepthTexture ? 1 : 0)) != 0) ? 1 : ((byte)((renderPassInputs.requiresDepthTexture ? 1 : 0) & 1))) : 0);
			global::UnityEngine.Rendering.Universal.DebugHandler debugHandler3 = DebugHandler;
			bool flag10;
			int num14;
			int num15;
			if (debugHandler3 == null)
			{
				int num10 = num9 & num11;
				int num12 = num13 | ((flag9 ? 1 : 0) & 1);
				flag10 = flag8 || flag9;
				num14 = num12;
				num15 = num10;
			}
			else if (!debugHandler3.IsActiveForCamera(ref renderingData.cameraData))
			{
				int num16 = num9 & num11;
				int num17 = num13 | ((flag9 ? 1 : 0) & 1);
				flag10 = flag8 || flag9;
				num14 = num17;
				num15 = num16;
			}
			else
			{
				bool flag11 = DebugHandler.TryGetFullscreenDebugMode(out var debugFullScreenMode);
				bool isLightingActive = DebugHandler.IsLightingActive;
				int num20;
				if (num18 != 0)
				{
					int num19 = num9 & num11;
					num20 = num13 | ((flag9 ? 1 : 0) & 1) | (((debugFullScreenMode == global::UnityEngine.Rendering.Universal.DebugFullScreenMode.Depth) ? 1 : 0) & 1);
					num15 = num19;
				}
				else if (isLightingActive)
				{
					int num21 = num9 & num11;
					num20 = num13 | ((flag9 ? 1 : 0) & 1) | (((debugFullScreenMode == global::UnityEngine.Rendering.Universal.DebugFullScreenMode.Depth) ? 1 : 0) & 1);
					num15 = num21;
				}
				else
				{
					useDepthPriming = false;
					num15 = 0;
					num20 = 0;
					flag12 = false;
				}
				if (!useRenderPassEnabled)
				{
					uint num22 = ((num20 != 0) ? 1u : 0u) & 1u;
					flag10 = num20 != 0;
					num14 = (int)num22;
				}
				else
				{
					useRenderPassEnabled = DebugHandler.IsRenderPassSupported;
					uint num23 = ((num20 != 0) ? 1u : 0u) & 1u;
					flag10 = num20 != 0;
					num14 = (int)num23;
				}
			}
			renderingData.cameraData.renderer.useDepthPriming = useDepthPriming;
			global::UnityEngine.Rendering.ScriptableRenderContext scriptableRenderContext;
			if ((((renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred) ? ((useRenderPassEnabled ? 1 : 0) ^ 1) : 0) | ((((num15 != 0) ? 1 : 0) & 1) | num14)) == 0)
			{
				scriptableRenderContext = context;
			}
			else
			{
				global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat;
				global::UnityEngine.Experimental.Rendering.GraphicsFormat depthStencilFormat;
				int depthBufferBits;
				if (num14 == 0 || renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					if (!global::UnityEngine.Rendering.Universal.RenderingUtils.SupportsGraphicsFormat(global::UnityEngine.Experimental.Rendering.GraphicsFormat.R32_SFloat, global::UnityEngine.Experimental.Rendering.FormatUsage.Render))
					{
						graphicsFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
						depthStencilFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt;
						depthBufferBits = 24;
					}
					else
					{
						graphicsFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.R32_SFloat;
						depthStencilFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
						depthBufferBits = 0;
					}
				}
				else
				{
					graphicsFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
					depthStencilFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt;
					depthBufferBits = 24;
				}
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor = descriptor;
				renderTextureDescriptor.graphicsFormat = graphicsFormat;
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor2 = renderTextureDescriptor;
				renderTextureDescriptor2.depthStencilFormat = depthStencilFormat;
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor3 = renderTextureDescriptor2;
				renderTextureDescriptor3.depthBufferBits = depthBufferBits;
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor4 = renderTextureDescriptor3;
				renderTextureDescriptor4.msaaSamples = 1;
				bool flag13 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref m_DepthTexture, (global::UnityEngine.RenderTextureDescriptor)renderTextureDescriptor4, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Clamp, isShadowMap: false, 1, 0f, "_CameraDepthTexture");
				global::UnityEngine.Rendering.RTHandle depthTexture = m_DepthTexture;
				commandBuffer.SetGlobalTexture(value: depthTexture.nameID, name: depthTexture.name);
				scriptableRenderContext = context;
				scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
			}
			if ((flag4 && !flag5) || (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred && m_DeferredLights.UseRenderingLayers))
			{
				string name;
				global::UnityEngine.Rendering.RTHandle decalLayersTextureHolder = default;
				ref global::UnityEngine.Rendering.RTHandle decalLayersTexture = ref decalLayersTextureHolder;
				global::UnityEngine.Rendering.RTHandle decalLayersTexture2Holder = default;
				ref global::UnityEngine.Rendering.RTHandle decalLayersTexture2 = ref decalLayersTexture2Holder;
				global::UnityEngine.Rendering.RTHandle referenceHolder = default;
				ref global::UnityEngine.Rendering.RTHandle reference = ref referenceHolder;
				if (renderingModeActual != global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					decalLayersTexture = ref m_DecalLayersTexture;
					name = "_CameraRenderingLayersTexture";
					reference = ref decalLayersTexture;
				}
				else if (!m_DeferredLights.UseRenderingLayers)
				{
					decalLayersTexture2 = ref m_DecalLayersTexture;
					name = "_CameraRenderingLayersTexture";
					reference = ref decalLayersTexture2;
				}
				else
				{
					global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights3 = m_DeferredLights;
					global::UnityEngine.Rendering.RTHandle[] gbufferAttachments = deferredLights3.GbufferAttachments;
					int gBufferRenderingLayers = deferredLights3.GBufferRenderingLayers;
					name = gbufferAttachments[gBufferRenderingLayers].name;
					reference = ref gbufferAttachments[gBufferRenderingLayers];
				}
				global::UnityEngine.RenderTextureDescriptor descriptor4 = descriptor;
				descriptor4.depthBufferBits = 0;
				if (!flag6)
				{
					global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor5 = descriptor4;
					renderTextureDescriptor5.msaaSamples = 1;
					descriptor4 = renderTextureDescriptor5;
				}
				global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat2;
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					if (!m_DeferredLights.UseRenderingLayers)
					{
						graphicsFormat2 = global::UnityEngine.Rendering.Universal.RenderingLayerUtils.GetFormat(combinedMaskSize);
					}
					else
					{
						global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights4 = m_DeferredLights;
						graphicsFormat2 = deferredLights4.GetGBufferFormat(deferredLights4.GBufferRenderingLayers);
					}
				}
				else
				{
					graphicsFormat2 = global::UnityEngine.Rendering.Universal.RenderingLayerUtils.GetFormat(combinedMaskSize);
				}
				descriptor4.graphicsFormat = graphicsFormat2;
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					if (!m_DeferredLights.UseRenderingLayers)
					{
						bool flag14 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref reference, in descriptor4, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Clamp, isShadowMap: false, 1, 0f, name);
					}
					else
					{
						global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights5 = m_DeferredLights;
						deferredLights5.ReAllocateGBufferIfNeeded(gbufferIndex: deferredLights5.GBufferRenderingLayers, gbufferSlice: descriptor4);
					}
				}
				else
				{
					bool flag14 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref reference, in descriptor4, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Clamp, isShadowMap: false, 1, 0f, name);
				}
				global::UnityEngine.Rendering.RTHandle rTHandle = reference;
				commandBuffer.SetGlobalTexture(value: rTHandle.nameID, name: rTHandle.name);
				global::UnityEngine.Rendering.Universal.RenderingLayerUtils.SetupProperties(commandBuffer, combinedMaskSize);
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					commandBuffer.SetGlobalTexture("_CameraRenderingLayersTexture", reference.nameID);
				}
				scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
			}
			if (num3 != 0 && flag10)
			{
				string name2;
				global::UnityEngine.Rendering.RTHandle normalsTextureHolder = default;
				ref global::UnityEngine.Rendering.RTHandle normalsTexture = ref normalsTextureHolder;
				global::UnityEngine.Rendering.RTHandle reference2Holder = default;
				ref global::UnityEngine.Rendering.RTHandle reference2 = ref reference2Holder;
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights6 = m_DeferredLights;
					global::UnityEngine.Rendering.RTHandle[] gbufferAttachments2 = deferredLights6.GbufferAttachments;
					int gBufferNormalSmoothnessIndex = deferredLights6.GBufferNormalSmoothnessIndex;
					name2 = gbufferAttachments2[gBufferNormalSmoothnessIndex].name;
					reference2 = ref gbufferAttachments2[gBufferNormalSmoothnessIndex];
				}
				else
				{
					normalsTexture = ref m_NormalsTexture;
					name2 = "_CameraNormalsTexture";
					reference2 = ref normalsTexture;
				}
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor6 = descriptor;
				renderTextureDescriptor6.depthBufferBits = 0;
				bool flag15 = useDepthPriming;
				global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat3;
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights7 = m_DeferredLights;
					graphicsFormat3 = deferredLights7.GetGBufferFormat(deferredLights7.GBufferNormalSmoothnessIndex);
				}
				else
				{
					graphicsFormat3 = global::UnityEngine.Rendering.Universal.Internal.DepthNormalOnlyPass.GetGraphicsFormat();
				}
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor7 = renderTextureDescriptor6;
				renderTextureDescriptor7.msaaSamples = ((!flag15) ? 1 : descriptor.msaaSamples);
				global::UnityEngine.RenderTextureDescriptor descriptor5 = renderTextureDescriptor7;
				descriptor5.graphicsFormat = graphicsFormat3;
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					global::UnityEngine.Rendering.Universal.Internal.DeferredLights deferredLights8 = m_DeferredLights;
					deferredLights8.ReAllocateGBufferIfNeeded(gbufferIndex: deferredLights8.GBufferNormalSmoothnessIndex, gbufferSlice: descriptor5);
				}
				else
				{
					bool flag16 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref reference2, in descriptor5, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Clamp, isShadowMap: false, 1, 0f, name2);
				}
				global::UnityEngine.Rendering.RTHandle rTHandle2 = reference2;
				commandBuffer.SetGlobalTexture(value: rTHandle2.nameID, name: rTHandle2.name);
				if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					commandBuffer.SetGlobalTexture("_CameraNormalsTexture", reference2.nameID);
				}
				scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
			}
			if (!flag7 && flag10 && renderingModeActual != global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
			{
				m_DepthPrepass.Setup(descriptor, m_DepthTexture);
				EnqueuePass(m_DepthPrepass);
			}
			if (useDepthPriming)
			{
				m_PrimedDepthCopyPass.Setup(m_ActiveCameraDepthAttachment, m_DepthTexture);
				EnqueuePass(m_PrimedDepthCopyPass);
			}
			if (flag12)
			{
				((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).colorGradingLutPass.ConfigureDescriptor(in renderingData.postProcessingData, out var descriptor6, out var filterMode);
				bool flag17 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref m_PostProcessPasses.m_ColorGradingLut, (global::UnityEngine.RenderTextureDescriptor)descriptor6, filterMode, global::UnityEngine.TextureWrapMode.Clamp, isShadowMap: false, 0, 0f, "_InternalGradingLut");
				((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).colorGradingLutPass.Setup((global::UnityEngine.Rendering.RTHandle)m_PostProcessPasses.m_ColorGradingLut);
				EnqueuePass(((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).colorGradingLutPass);
			}
			if (((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr.hasValidOcclusionMesh)
			{
				EnqueuePass(m_XROcclusionMeshPass);
			}
			// Sekai custom RT chain runs (raw OpenXR per-eye is single-view, NOT Unity XR multiview -> no GL
			// conflict; the earlier !isXRMobile guard was a B1 diagnostic and would drop Sekai visuals if XR).
			// C2v: ensure the SekaiBuffer physical RTs (_ColorBuffer/_DepthBuffer/_BrightnessBuffer) exist BEFORE
			// Setup clears them. Normally SekaiDrawObjectsPass.Execute allocates them, but that runs AFTER this
			// Setup-clear, and ReleaseMRT frees them each frame -> on the manual per-eye path frame2+ SetRenderTarget
			// hits a freed name ("temporary render texture not found") -> black. Allocate up front here.
			if (SekaiBuffer != null)
			{
				global::UnityEngine.RenderTextureDescriptor sekaiDesc = default;
				var colorRt = m_ActiveCameraColorAttachment != null ? m_ActiveCameraColorAttachment.rt : null;
				int cw = colorRt != null ? colorRt.width : 1;
				int ch = colorRt != null ? colorRt.height : 1;
				sekaiDesc = new global::UnityEngine.RenderTextureDescriptor(cw, ch,
					global::UnityEngine.QualitySettings.activeColorSpace == global::UnityEngine.ColorSpace.Linear
						? global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB
						: global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, 0); // C6g: match SekaiBuffer ctor
				sekaiDesc.msaaSamples = colorRt != null ? colorRt.antiAliasing : 1;
				SekaiBuffer.AllocSekaiBufferHandles(sekaiDesc);
			}
			SekaiBuffer?.Setup(commandBuffer, m_ActiveCameraDepthAttachment);
			bool resolveFinalTarget = renderingData.cameraData.resolveFinalTarget;
			if (renderingModeActual != global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
			{
				if (((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr.enabled && ((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr == null)
				{
					throw new global::System.NullReferenceException();
				}
				if (descriptor.msaaSamples >= 2 && num15 != 0 && global::UnityEngine.Rendering.Universal.RenderingUtils.MultisampleDepthResolveSupported() && m_CopyDepthPass == null)
				{
					throw new global::System.NullReferenceException();
				}
				if (num != 0)
				{
					m_RenderOpaqueForwardWithRenderingLayersPass.Setup(m_ActiveCameraColorAttachment, m_DecalLayersTexture, m_ActiveCameraDepthAttachment);
				}
				global::UnityEngine.Rendering.Universal.ScriptableRenderPass scriptableRenderPass2 = activeRenderPassQueue.Find((global::UnityEngine.Rendering.Universal.ScriptableRenderPass x) => x.renderPassEvent <= global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingOpaques && !x.overrideCameraTarget);
			}
			if (camera.clearFlags == global::UnityEngine.CameraClearFlags.Skybox && renderingData.cameraData.renderType != global::UnityEngine.Rendering.Universal.CameraRenderType.Overlay)
			{
				if (!(global::UnityEngine.RenderSettings.skybox != null))
				{
					if (camera.TryGetComponent<global::UnityEngine.Skybox>(out var component) && component.material != null)
					{
						EnqueuePass(m_DrawSkyboxPass);
					}
				}
				else
				{
					EnqueuePass(m_DrawSkyboxPass);
				}
			}
			if (num15 != 0)
			{
				if (renderingModeActual != global::UnityEngine.Rendering.Universal.RenderingMode.Deferred || renderPassInputs.requiresDepthTexture || !useRenderPassEnabled)
				{
					m_CopyDepthPass.Setup(m_ActiveCameraDepthAttachment, m_DepthTexture);
					EnqueuePass(m_CopyDepthPass);
				}
			}
			else
			{
				global::UnityEngine.Rendering.Universal.CameraRenderType renderType2 = renderingData.cameraData.renderType;
				if (!flag10 && renderType2 == global::UnityEngine.Rendering.Universal.CameraRenderType.Base)
				{
					global::UnityEngine.Shader.SetGlobalTexture("_CameraDepthTexture", (!global::UnityEngine.SystemInfo.usesReversedZBuffer) ? global::UnityEngine.Texture2D.whiteTexture : global::UnityEngine.Texture2D.blackTexture);
				}
			}
			EnqueuePass(m_OnRenderObjectCallbackPass);
			bool rendersOverlayUI = renderingData.cameraData.rendersOverlayUI;
			bool isHDROutputActive = renderingData.cameraData.isHDROutputActive;
			if (rendersOverlayUI && isHDROutputActive)
			{
				m_DrawOffscreenUIPass.Setup(ref renderingData.cameraData, 24);
				EnqueuePass(m_DrawOffscreenUIPass);
			}
			global::System.Collections.Generic.IEnumerator<global::System.Action<global::UnityEngine.Rendering.RenderTargetIdentifier, global::UnityEngine.Rendering.CommandBuffer>> captureActions = renderingData.cameraData.captureActions;
			int num24;
			bool hasFinalPass;
			if ((num7 & (resolveFinalTarget ? 1 : 0)) != 0)
			{
				if (renderingData.cameraData.antialiasing != global::UnityEngine.Rendering.Universal.AntialiasingMode.FastApproximateAntialiasing)
				{
					if (renderingData.cameraData.imageScalingMode == global::UnityEngine.Rendering.Universal.ImageScalingMode.Upscaling && renderingData.cameraData.upscalingFilter != global::UnityEngine.Rendering.Universal.ImageUpscalingFilter.Linear)
					{
						num24 = 1;
						hasFinalPass = true;
					}
					else if (!renderingData.cameraData.IsTemporalAAEnabled())
					{
						num24 = 0;
						hasFinalPass = false;
					}
					else
					{
						float contrastAdaptiveSharpening = renderingData.cameraData.taaSettings.contrastAdaptiveSharpening;
						uint num25 = ((contrastAdaptiveSharpening > 0f) ? 1u : 0u) & 1u;
						hasFinalPass = contrastAdaptiveSharpening > 0f;
						num24 = (int)num25;
					}
				}
				else
				{
					num24 = 1;
					hasFinalPass = true;
				}
			}
			else
			{
				num24 = 0;
				hasFinalPass = false;
			}
			global::UnityEngine.Rendering.Universal.DebugHandler debugHandler4 = DebugHandler;
			bool flag18 = debugHandler4 == null || !debugHandler4.HDRDebugViewIsActive(ref renderingData.cameraData);
			global::UnityEngine.RenderTextureDescriptor baseDescriptor;
			if (num6 != 0)
			{
				baseDescriptor = descriptor;
				global::UnityEngine.RenderTextureDescriptor descriptor7 = global::UnityEngine.Rendering.Universal.PostProcessPass.GetCompatibleDescriptor(format: baseDescriptor.graphicsFormat, desc: descriptor, width: descriptor.width, height: descriptor.height);
				bool flag19 = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref m_PostProcessPasses.m_AfterPostProcessColor, in descriptor7, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Clamp, isShadowMap: false, 1, 0f, "_AfterPostProcessTexture");
				if (!resolveFinalTarget)
				{
					global::UnityEngine.Rendering.Universal.PostProcessPass postProcessPass = ((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).postProcessPass;
					global::UnityEngine.Rendering.RTHandle internalLut = m_PostProcessPasses.m_ColorGradingLut;
					postProcessPass.Setup(in baseDescriptor, in m_ActiveCameraColorAttachment, resolveToScreen: false, in m_ActiveCameraDepthAttachment, in internalLut, in m_MotionVectorColor, hasFinalPass: false, enableColorEncoding: false);
					EnqueuePass(((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).postProcessPass);
					return;
				}
				SetupFinalPassDebug(ref renderingData.cameraData);
				global::UnityEngine.Rendering.Universal.PostProcessPass postProcessPass2 = ((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).postProcessPass;
				global::UnityEngine.Rendering.RTHandle internalLut2 = m_PostProcessPasses.m_ColorGradingLut;
				postProcessPass2.Setup((global::UnityEngine.RenderTextureDescriptor)baseDescriptor, in m_ActiveCameraColorAttachment, ((((captureActions == null || !resolveFinalTarget) && scriptableRenderPass == null) ? (num24 ^ 1) : 0) & 0xFF) != 0, in m_ActiveCameraDepthAttachment, in internalLut2, in m_MotionVectorColor, hasFinalPass, (byte)(sbyte)((flag18 ? 1u : 0u) & (uint)(byte)((((captureActions == null || !resolveFinalTarget) && scriptableRenderPass == null) ? (num24 ^ 1) : 0) & 0xFF)) != 0);
				EnqueuePass(((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).postProcessPass);
			}
			else
			{
				if (!resolveFinalTarget)
				{
					return;
				}
				SetupFinalPassDebug(ref renderingData.cameraData);
				baseDescriptor = descriptor;
			}
			global::UnityEngine.Rendering.RTHandle activeCameraColorAttachment = m_ActiveCameraColorAttachment;
			// C2r: expose the composed final color RT so the raw-OpenXR driver can blit it into its eye RTs
			// (SekaiRenderer writes here, not to camera.targetTexture, under GLES manual per-eye render).
			LastColorAttachmentStatic = activeCameraColorAttachment;
			if (num24 != 0)
			{
				((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).finalPostProcessPass.SetupFinalPass((global::UnityEngine.Rendering.RTHandle)activeCameraColorAttachment, useSwapBuffer: true, flag18);
				EnqueuePass(((global::UnityEngine.Rendering.Universal.PostProcessPasses)m_PostProcessPasses).finalPostProcessPass);
			}
			if (renderingData.cameraData.captureActions != null)
			{
				EnqueuePass(m_CapturePass);
			}
			if (num24 == 0 && (num6 == 0 || scriptableRenderPass != null || (captureActions != null && resolveFinalTarget)) && !(m_ActiveCameraColorAttachment.nameID == m_XRTargetHandleAlias.nameID))
			{
				m_FinalBlitPass.Setup(baseDescriptor, activeCameraColorAttachment);
				EnqueuePass(m_FinalBlitPass);
			}
			if (!isHDROutputActive && rendersOverlayUI)
			{
				EnqueuePass(m_DrawOverlayUIPass);
			}
			if (((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr.enabled && !(m_ActiveCameraDepthAttachment.nameID == ((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr.renderTarget) && ((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr.copyDepth)
			{
				m_XRCopyDepthPass.Setup(m_ActiveCameraDepthAttachment, m_XRTargetHandleAlias);
				global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass xRCopyDepthPass = m_XRCopyDepthPass;
				xRCopyDepthPass.CopyToDepth = true;
				EnqueuePass(xRCopyDepthPass);
			}
			return;
			IL_1dce:
			CreateCameraRenderTarget(context, ref descriptor, primedDepth: false, commandBuffer, ref renderingData.cameraData);
			if (num26 != 0)
			{
				m_ActiveCameraColorAttachment = m_ColorBufferSystem.PeekBackBuffer();
				goto IL_1e84;
			}
			m_ActiveCameraColorAttachment = m_XRTargetHandleAlias;
			goto IL_1e84;
			IL_0936:
			flag12 = renderingData.cameraData.postProcessEnabled && m_PostProcessPasses.isCreated;
			num18 = ((renderingData.cameraData.isSceneViewCamera || renderingData.cameraData.isPreviewCamera) ? 1 : 0);
			useDepthPriming = IsDepthPrimingEnabled(ref renderingData.cameraData);
			int num27 = (renderPassInputs.requiresDepthTexture ? 1 : (renderingData.cameraData.requiresDepthTexture ? 1 : (((m_DepthPrimingMode == global::UnityEngine.Rendering.Universal.DepthPrimingMode.Forced) ? 1 : 0) & 1)));
			int num28;
			if ((num27 | num8) == 0)
			{
				num28 = num27 | num8;
			}
			else
			{
				global::UnityEngine.Rendering.Universal.CopyDepthMode copyDepthMode = m_CopyDepthMode;
				bool flag20 = CanCopyDepth(ref renderingData.cameraData);
				num28 = ((copyDepthMode == global::UnityEngine.Rendering.Universal.CopyDepthMode.ForcePrepass || !flag20) ? 1 : 0) & 1;
			}
			if ((((isPreviewCamera ? 1 : ((byte)((renderPassInputs.requiresDepthPrepass ? 1 : 0) & 1))) & 1) | num3 | num18 | num28) != 0)
			{
				global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = renderingModeActual;
				bool num29 = renderingMode != global::UnityEngine.Rendering.Universal.RenderingMode.Deferred || flag7;
				num13 = (((renderingMode != global::UnityEngine.Rendering.Universal.RenderingMode.Deferred) ? 1 : 0) & 1) | num3;
				flag8 = num29;
			}
			else
			{
				flag8 = false;
				num13 = 0;
			}
			flag9 = useDepthPriming;
			if (num27 != 0)
			{
				global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass copyDepthPass = m_CopyDepthPass;
				global::UnityEngine.Rendering.Universal.CopyDepthMode copyDepthMode2 = m_CopyDepthMode;
				copyDepthPass.renderPassEvent = ((!renderPassInputs.requiresDepthTexture) ? ((copyDepthMode2 != global::UnityEngine.Rendering.Universal.CopyDepthMode.AfterTransparents) ? global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingOpaques : global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents) : ((renderPassInputs.requiresDepthTextureEarliestEvent + -1 >= global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents) ? global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents : (renderPassInputs.requiresDepthTextureEarliestEvent + -1)));
			}
			else if ((num18 | num8) != 0)
			{
				global::UnityEngine.Rendering.Universal.Internal.CopyDepthPass copyDepthPass = m_CopyDepthPass;
				global::UnityEngine.Rendering.Universal.RenderPassEvent renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents;
				num27 = 0;
				copyDepthPass.renderPassEvent = renderPassEvent;
			}
			else
			{
				num27 = 0;
			}
			bool flag21 = RequiresIntermediateColorTexture(ref renderingData.cameraData);
			bool resolveFinalTarget2 = renderingData.cameraData.resolveFinalTarget;
			int num30 = ((renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred) ? ((useRenderPassEnabled ? 1 : 0) ^ 1) : 0);
			global::UnityEngine.Experimental.Rendering.XRPass xr = ((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr;
			if (xr == null)
			{
				throw new global::System.NullReferenceException();
			}
			bool flag22 = useDepthPriming;
			bool enabled = xr.enabled;
			num26 = ((global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.Vulkan) ? ((((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | (((((enabled ? (((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0)) : 0) | ((((flag3 || renderPassInputs.requiresColorTexture || renderPassInputs.requiresColorTextureCreated || flag21) && !isPreviewCamera) ? 1 : 0) & 1)) != 0) ? 1 : 0) & 1)) != 0) ? 1 : 0) & 1) : (m_VulkanEnablePreTransform ? ((((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | (((((enabled ? (((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0)) : 0) | ((((flag3 || renderPassInputs.requiresColorTexture || renderPassInputs.requiresColorTextureCreated || flag21) && !isPreviewCamera) ? 1 : 0) & 1)) != 0) ? 1 : 0) & 1)) != 0) ? 1 : 0) & 1) : (((((enabled ? (((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0)) : 0) | ((((flag3 || renderPassInputs.requiresColorTexture || renderPassInputs.requiresColorTextureCreated || flag21) && !isPreviewCamera) ? 1 : 0) & 1)) != 0) ? 1 : 0) & 1)));
			if (global::UnityEngine.Rendering.RTHandles.rtHandleProperties.rtHandleScale.x == 1f)
			{
				if (global::UnityEngine.Rendering.RTHandles.rtHandleProperties.rtHandleScale.y != 1f)
				{
					num26 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0) ? 1 : 0) & 1;
				}
			}
			else
			{
				num26 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0) ? 1 : 0) & 1;
			}
			if (global::UnityEngine.Rendering.RTHandles.rtHandleProperties.rtHandleScale.x == 1f)
			{
				if (global::UnityEngine.Rendering.RTHandles.rtHandleProperties.rtHandleScale.y != 1f)
				{
					num26 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0) ? 1 : 0) & 1;
				}
			}
			else
			{
				num26 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0) ? 1 : 0) & 1;
			}
			if (!useRenderPassEnabled)
			{
				if (useDepthPriming)
				{
					num26 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0) ? 1 : 0) & 1;
				}
			}
			else
			{
				num26 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0) ? 1 : 0) & 1;
			}
			global::UnityEngine.RenderTextureDescriptor desc = descriptor;
			desc.useMipMap = false;
			desc.autoGenerateMips = false;
			desc.depthBufferBits = 0;
			m_ColorBufferSystem.SetCameraSettings(desc, global::UnityEngine.FilterMode.Bilinear);
			if (renderingData.cameraData.renderType != global::UnityEngine.Rendering.Universal.CameraRenderType.Base)
			{
				bool flag23 = renderingData.cameraData.baseCamera.TryGetComponent<global::UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(out var component2);
				SekaiRenderer sekaiRenderer = (SekaiRenderer)component2.scriptableRenderer;
				SekaiRenderTargetBufferSystem colorBufferSystem = m_ColorBufferSystem;
				SekaiRenderTargetBufferSystem colorBufferSystem2 = sekaiRenderer.m_ColorBufferSystem;
				if (colorBufferSystem != colorBufferSystem2)
				{
					global::UnityEngine.Rendering.RTHandle rTHandle3 = colorBufferSystem.PeekBackBuffer();
					if (rTHandle3 != null)
					{
						rTHandle3.Release();
						colorBufferSystem2 = sekaiRenderer.m_ColorBufferSystem;
					}
					m_ColorBufferSystem = colorBufferSystem2;
					colorBufferSystem = m_ColorBufferSystem;
				}
				m_ActiveCameraColorAttachment = colorBufferSystem.PeekBackBuffer();
				m_ActiveCameraDepthAttachment = sekaiRenderer.m_ActiveCameraDepthAttachment;
				m_XRTargetHandleAlias = sekaiRenderer.m_XRTargetHandleAlias;
				num11 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0)) != 0) ? 1 : 0) & 1;
				goto IL_1ff2;
			}
			global::UnityEngine.Camera.SceneViewFilterMode sceneViewFilterMode = camera.sceneViewFilterMode;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget;
			if (((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr.enabled)
			{
				renderTargetIdentifier = ((global::UnityEngine.Rendering.Universal.CameraData)renderingData.cameraData).xr.renderTarget;
			}
			global::UnityEngine.Rendering.RTHandle xRTargetHandleAlias = m_XRTargetHandleAlias;
			if (xRTargetHandleAlias != null)
			{
				if (!(xRTargetHandleAlias.nameID != renderTargetIdentifier))
				{
					if ((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0 && sceneViewFilterMode != global::UnityEngine.Camera.SceneViewFilterMode.ShowFiltered)
					{
						goto IL_1dce;
					}
				}
				else
				{
					global::UnityEngine.Rendering.RTHandleStaticHelpers.SetRTHandleUserManagedWrapper(ref m_XRTargetHandleAlias, renderTargetIdentifier);
					if ((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0 && sceneViewFilterMode != global::UnityEngine.Camera.SceneViewFilterMode.ShowFiltered)
					{
						goto IL_1dce;
					}
				}
			}
			else
			{
				m_XRTargetHandleAlias = global::UnityEngine.Rendering.RTHandles.Alloc(renderTargetIdentifier);
				if ((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0 && sceneViewFilterMode != global::UnityEngine.Camera.SceneViewFilterMode.ShowFiltered)
				{
					goto IL_1dce;
				}
			}
			if (num26 != 0)
			{
				m_ActiveCameraColorAttachment = m_ColorBufferSystem.PeekBackBuffer();
			}
			else
			{
				m_ActiveCameraColorAttachment = m_XRTargetHandleAlias;
			}
			IL_1e84:
			m_ActiveCameraDepthAttachment = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) == 0) ? m_XRTargetHandleAlias : m_CameraDepthAttachment);
			num11 = (((((resolveFinalTarget2 ? 1 : 0) ^ 1) | ((((num27 | num8) != 0 && !(flag8 || flag9)) ? 1 : 0) & 1) | num | num30 | (flag22 ? 1 : 0) | num26) != 0) ? 1 : 0) & 1;
			goto IL_1ff2;
		}

		public override void SetupLights(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			m_ForwardLights.Setup(context, ref renderingData);
			if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
			{
				m_DeferredLights.SetupLights(context, ref renderingData);
			}
		}

		public override void SetupCullingParameters(ref global::UnityEngine.Rendering.ScriptableCullingParameters cullingParameters, ref global::UnityEngine.Rendering.Universal.CameraData cameraData)
		{
			if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus)
			{
				cullingParameters.cullingOptions |= global::UnityEngine.Rendering.CullingOptions.DisablePerObjectCulling;
			}
			int num = ((!global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.supportsMainLightShadows) ? ((global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.supportsAdditionalLightShadows ? 1 : 0) ^ 1) : 0);
			float maxShadowDistance = cameraData.maxShadowDistance;
			float epsilon = global::UnityEngine.Mathf.Epsilon;
			int num2 = num;
			float num3 = global::System.Math.Abs(0f - maxShadowDistance);
			float num4 = global::System.Math.Abs(maxShadowDistance);
			float num5 = 0f;
			float num6 = num4;
			uint num7 = (uint)global::System.BitConverter.SingleToInt32Bits(num6);
			uint num8 = (uint)global::System.BitConverter.SingleToInt32Bits(num5);
			float num14;
			if (((num6 == num5) ? global::System.BitConverter.Int32BitsToSingle((int)(num7 & num8)) : (((num7 & 0x7FFFFFFF) > 2139095040 && (num7 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num7 | 0x400000)) : (((num8 & 0x7FFFFFFF) > 2139095040 && (num8 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num7 & 0x7FFFFFFF) > 2139095040) ? (((num8 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num7 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num8)) : (((num8 & 0x7FFFFFFF) > 2139095040) ? (((num7 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num7)) : ((!(num6 > num5)) ? num5 : num6)))))) * 1E-06f > epsilon * 8f)
			{
				float num9 = global::System.Math.Abs(maxShadowDistance);
				float num10 = 0f;
				float num11 = num9;
				uint num12 = (uint)global::System.BitConverter.SingleToInt32Bits(num11);
				uint num13 = (uint)global::System.BitConverter.SingleToInt32Bits(num10);
				num14 = ((num11 == num10) ? global::System.BitConverter.Int32BitsToSingle((int)(num12 & num13)) : (((num12 & 0x7FFFFFFF) > 2139095040 && (num12 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num12 | 0x400000)) : (((num13 & 0x7FFFFFFF) > 2139095040 && (num13 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num12 & 0x7FFFFFFF) > 2139095040) ? (((num13 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num12 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num13)) : (((num13 & 0x7FFFFFFF) > 2139095040) ? (((num12 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num12)) : ((!(num11 > num10)) ? num10 : num11)))))) * 1E-06f;
			}
			else
			{
				num14 = epsilon * 8f;
			}
			if ((num2 | (((num3 < num14) ? 1 : 0) & 1)) != 0)
			{
				global::UnityEngine.Rendering.CullingOptions cullingOptions = cullingParameters.cullingOptions;
				cullingParameters.cullingOptions = (global::UnityEngine.Rendering.CullingOptions)((int)(cullingOptions & (global::UnityEngine.Rendering.CullingOptions.ForceEvenIfCameraIsNotActive | global::UnityEngine.Rendering.CullingOptions.OcclusionCull | global::UnityEngine.Rendering.CullingOptions.NeedsLighting | global::UnityEngine.Rendering.CullingOptions.NeedsReflectionProbes | global::UnityEngine.Rendering.CullingOptions.Stereo | global::UnityEngine.Rendering.CullingOptions.DisablePerObjectCulling)) | (int)((uint)cullingOptions >> 7 << 7));
			}
			if (renderingModeActual == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
			{
				cullingParameters.maximumVisibleLights = 65535;
			}
			else
			{
				global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = renderingModeActual;
				int maxVisibleAdditionalLights = global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.maxVisibleAdditionalLights;
				if (renderingMode == global::UnityEngine.Rendering.Universal.RenderingMode.ForwardPlus)
				{
					cullingParameters.maximumVisibleLights = maxVisibleAdditionalLights;
					cullingParameters.reflectionProbeSortingCriteria = global::UnityEngine.Rendering.ReflectionProbeSortingCriteria.ImportanceThenSize;
				}
				else
				{
					cullingParameters.maximumVisibleLights = maxVisibleAdditionalLights + 1;
				}
			}
			cullingParameters.shadowDistance = cameraData.maxShadowDistance;
			cullingParameters.conservativeEnclosingSphere = global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.conservativeEnclosingSphere;
			cullingParameters.numIterationsEnclosingSphere = global::UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.numIterationsEnclosingSphere;
		}

		public override void FinishRendering(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			if (m_ColorBufferSystem == null)
			{
				throw new global::System.NullReferenceException();
			}
			m_ActiveCameraColorAttachment = null;
			m_ActiveCameraDepthAttachment = null;
		}

		private RenderPassInputSummary GetRenderPassInputs(ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = m_RenderingMode;
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list = activeRenderPassQueue;
			int num = 0;
			bool flag = false;
			sbyte b = 0;
			sbyte b2 = 0;
			sbyte b3 = 0;
			bool requiresColorTextureCreated = false;
			uint num2 = 250u;
			uint num3 = 550u;
			sbyte b4 = 0;
			sbyte b5 = 0;
			long num4 = 2362232013050L;
			while (num < list.Count)
			{
				global::UnityEngine.Rendering.Universal.ScriptableRenderPass scriptableRenderPass = list[num];
				if (scriptableRenderPass is global::UnityEngine.Rendering.Universal.DBufferRenderPass)
				{
					global::UnityEngine.Rendering.Universal.DBufferRenderPass dBufferRenderPass = scriptableRenderPass as global::UnityEngine.Rendering.Universal.DBufferRenderPass;
					requiresColorTextureCreated = true;
				}
				global::UnityEngine.Rendering.Universal.RenderPassEvent renderPassEvent = scriptableRenderPass.renderPassEvent;
				global::UnityEngine.Rendering.Universal.ScriptableRenderPassInput input = scriptableRenderPass.input;
				if ((input & global::UnityEngine.Rendering.Universal.ScriptableRenderPassInput.Depth) != 0)
				{
					ulong num5 = num2 | ((ulong)(((int)renderPassEvent >= (int)num3) ? num3 : ((uint)renderPassEvent)) << 32);
					num3 = (((int)renderPassEvent >= (int)num3) ? num3 : ((uint)renderPassEvent));
					num4 = (long)num5;
				}
				global::UnityEngine.Rendering.Universal.ScriptableRenderPassInput scriptableRenderPassInput = input & global::UnityEngine.Rendering.Universal.ScriptableRenderPassInput.Depth;
				global::UnityEngine.Rendering.Universal.ScriptableRenderPassInput scriptableRenderPassInput2 = (global::UnityEngine.Rendering.Universal.ScriptableRenderPassInput)(((uint)input >> 1) & 1);
				int num6 = (int)(scriptableRenderPassInput2 | scriptableRenderPassInput);
				list = activeRenderPassQueue;
				if (list == null)
				{
					throw new global::System.NullReferenceException();
				}
				int num7 = num + 1;
				bool num8 = (((uint)input >> 3) & 1) != 0 || flag;
				sbyte b6 = (sbyte)((byte)b | (byte)((((int)scriptableRenderPassInput2 << 1 != 0) ? 1 : (((scriptableRenderPassInput != global::UnityEngine.Rendering.Universal.ScriptableRenderPassInput.None && (int)renderPassEvent <= ((renderingMode != global::UnityEngine.Rendering.Universal.RenderingMode.Deferred) ? 250 : 210)) ? 1 : 0) & 1)) & 0xFF));
				sbyte b7 = (sbyte)((byte)b2 | (byte)scriptableRenderPassInput2);
				sbyte b8 = (sbyte)((byte)(((uint)input >> 2) & 1) | (byte)b3);
				uint num9 = (uint)(((num6 != 0) ? ((long)((((int)renderPassEvent >= (int)num2) ? num2 : ((uint)renderPassEvent)) | ((ulong)num3 << 32))) : num4) & 0xFFFFFFFFL);
				uint num10 = (uint)((ulong)((num6 != 0) ? ((long)((((int)renderPassEvent >= (int)num2) ? num2 : ((uint)renderPassEvent)) | ((ulong)num3 << 32))) : num4) >> 32);
				sbyte b9 = (sbyte)((byte)b4 | (byte)scriptableRenderPassInput);
				sbyte b10 = (sbyte)((byte)(((uint)input >> 3) & 1) | (byte)b5);
				num4 = ((num6 != 0) ? ((long)((((int)renderPassEvent >= (int)num2) ? num2 : ((uint)renderPassEvent)) | ((ulong)num3 << 32))) : num4);
				b5 = b10;
				b4 = b9;
				num3 = num10;
				num2 = num9;
				b3 = b8;
				b2 = b7;
				b = b6;
				flag = num8;
				num = num7;
			}
			if (renderingData.cameraData.IsTemporalAAEnabled())
			{
				b5 = 1;
				b4 = 1;
			}
			else if (flag)
			{
				b4 = 1;
			}
			return new RenderPassInputSummary
			{
				requiresDepthTexture = ((byte)b4 != 0),
				requiresDepthPrepass = ((byte)b != 0),
				requiresNormalsTexture = ((byte)b2 != 0),
				requiresColorTexture = ((byte)b3 != 0),
				requiresColorTextureCreated = requiresColorTextureCreated,
				requiresMotionVectors = ((byte)b5 != 0),
				requiresDepthNormalAtEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)num2,
				requiresDepthTextureEarliestEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)num3
			};
		}

		private void CreateCameraRenderTarget(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.RenderTextureDescriptor descriptor, bool primedDepth, global::UnityEngine.Rendering.CommandBuffer cmd, ref global::UnityEngine.Rendering.Universal.CameraData cameraData)
		{
			global::UnityEngine.Rendering.ProfilingSampler createCameraRenderTarget = Profiling.createCameraRenderTarget;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, createCameraRenderTarget))
			{
				SekaiRenderTargetBufferSystem colorBufferSystem = m_ColorBufferSystem;
				global::UnityEngine.Rendering.RTHandle rTHandle = colorBufferSystem.PeekBackBuffer();
				if (rTHandle != null)
				{
					if (!(rTHandle.nameID != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget))
					{
						goto IL_0155;
					}
					colorBufferSystem = m_ColorBufferSystem;
				}
				colorBufferSystem.ReAllocate(cmd);
				m_ActiveCameraColorAttachment = colorBufferSystem.PeekBackBuffer();
				ConfigureCameraColorTarget(m_ActiveCameraColorAttachment);
				cmd.SetGlobalTexture("_CameraColorTexture", m_ActiveCameraColorAttachment.nameID);
				cmd.SetGlobalTexture("_AfterPostProcessTexture", m_ActiveCameraColorAttachment.nameID);
				IL_0155:
				global::UnityEngine.Rendering.RTHandle cameraDepthAttachment = m_CameraDepthAttachment;
				if (cameraDepthAttachment == null || cameraDepthAttachment.nameID != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget)
				{
					global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor = descriptor;
					renderTextureDescriptor.useMipMap = false;
					renderTextureDescriptor.autoGenerateMips = false;
					renderTextureDescriptor.bindMS = false;
					if (renderTextureDescriptor.msaaSamples >= 2 && global::UnityEngine.SystemInfo.supportsMultisampledTextures != 0)
					{
						if (IsDepthPrimingEnabled(ref cameraData))
						{
							renderTextureDescriptor.bindMS = true;
						}
						else
						{
							renderTextureDescriptor.bindMS = !global::UnityEngine.Rendering.Universal.RenderingUtils.MultisampleDepthResolveSupported() || m_CopyDepthMode != global::UnityEngine.Rendering.Universal.CopyDepthMode.AfterTransparents;
						}
					}
					if (global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2)
					{
						if (global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3)
						{
							renderTextureDescriptor.bindMS = false;
						}
					}
					else
					{
						renderTextureDescriptor.bindMS = false;
					}
					renderTextureDescriptor.graphicsFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
					if (!(cameraData.camera.gameObject.name == "FrontCamera") || !cameraData.camera.transform.parent.name.Contains("FrontMusicVideoView"))
					{
						global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor2 = renderTextureDescriptor;
						renderTextureDescriptor2.depthStencilFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.D24_UNorm_S8_UInt;
						bool flag = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref m_CameraDepthAttachment, (global::UnityEngine.RenderTextureDescriptor)renderTextureDescriptor2, global::UnityEngine.FilterMode.Point, global::UnityEngine.TextureWrapMode.Clamp, isShadowMap: false, 1, 0f, "_CameraDepthAttachment");
						global::UnityEngine.Rendering.RTHandle cameraDepthAttachment2 = m_CameraDepthAttachment;
						cmd.SetGlobalTexture(value: cameraDepthAttachment2.nameID, name: cameraDepthAttachment2.name);
					}
				}
			}
			((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(cmd);
			cmd.Clear();
		}

		private bool PlatformRequiresExplicitMsaaResolve()
		{
			if (global::UnityEngine.SystemInfo.supportsMultisampleAutoResolve)
			{
				if (!global::UnityEngine.Application.isMobilePlatform)
				{
					return global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.Metal;
				}
				return false;
			}
			return global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.Metal;
		}

		private bool RequiresIntermediateColorTexture(ref global::UnityEngine.Rendering.Universal.CameraData cameraData)
		{
			if (cameraData.renderType != global::UnityEngine.Rendering.Universal.CameraRenderType.Base || cameraData.resolveFinalTarget)
			{
				global::UnityEngine.Rendering.Universal.RenderingMode renderingMode = renderingModeActual;
				if (renderingMode == global::UnityEngine.Rendering.Universal.RenderingMode.Deferred)
				{
					return (byte)(renderingMode & (global::UnityEngine.Rendering.Universal.RenderingMode)0xFF) != 0;
				}
				bool isSceneViewCamera = cameraData.isSceneViewCamera;
				global::UnityEngine.Rendering.Universal.ImageScalingMode imageScalingMode = cameraData.imageScalingMode;
				global::UnityEngine.Rendering.TextureDimension dimension = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).dimension;
				int num = ((((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).msaaSamples >= 2 && PlatformRequiresExplicitMsaaResolve()) ? 1 : 0);
				bool flag = cameraData.targetTexture != null;
				global::UnityEngine.Experimental.Rendering.XRPass xr = cameraData.xr;
				global::System.Collections.Generic.IEnumerator<global::System.Action<global::UnityEngine.Rendering.RenderTargetIdentifier, global::UnityEngine.Rendering.CommandBuffer>> captureActions = cameraData.captureActions;
				int num2;
				bool flag3;
				if (!xr.enabled)
				{
					bool flag2 = imageScalingMode != global::UnityEngine.Rendering.Universal.ImageScalingMode.None;
					num2 = ((dimension == global::UnityEngine.Rendering.TextureDimension.Tex2D) ? 1 : 0) & 1;
					flag3 = flag2;
				}
				else
				{
					global::UnityEngine.Rendering.TextureDimension dimension2 = cameraData.xr.renderTargetDesc.dimension;
					num2 = ((dimension2 == dimension) ? 1 : 0) & 1;
					flag3 = false;
				}
				bool flag4;
				byte result;
				if (((((!cameraData.postProcessEnabled) ? cameraData.requiresOpaqueTexture : (m_PostProcessPasses.isCreated || cameraData.requiresOpaqueTexture)) ? 1 : 0) | num) != 0)
				{
					flag4 = true;
					result = 1;
				}
				else
				{
					bool isDefaultViewport = cameraData.isDefaultViewport;
					bool flag5 = !isDefaultViewport;
					result = (byte)(((!isDefaultViewport) ? 1u : 0u) & 1u);
					flag4 = flag5;
				}
				if (!isSceneViewCamera && flag)
				{
					return result != 0;
				}
				if ((((flag3 || isSceneViewCamera || flag4) ? 1 : (cameraData.isHdrEnabled ? 1 : (num2 ^ 1))) | (((captureActions != null) ? 1 : 0) & 1)) != 0)
				{
					return true;
				}
				return cameraData.requireSrgbConversion;
			}
			return true;
		}

		private bool CanCopyDepth(ref global::UnityEngine.Rendering.Universal.CameraData cameraData)
		{
			int msaaSamples = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).msaaSamples;
			global::UnityEngine.Rendering.CopyTextureSupport copyTextureSupport = global::UnityEngine.SystemInfo.copyTextureSupport;
			bool flag = global::UnityEngine.Rendering.Universal.RenderingUtils.SupportsRenderTextureFormat(global::UnityEngine.RenderTextureFormat.Depth);
			int num = ((msaaSamples >= 2) ? (((global::UnityEngine.SystemInfo.supportsMultisampledTextures != 0) ? 1 : 0) & 1) : 0);
			int num2 = ((global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2) ? 1 : (((global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3) ? 1 : 0) & 1));
			return (num | ((((copyTextureSupport != global::UnityEngine.Rendering.CopyTextureSupport.None || flag) && msaaSamples < 2) ? 1 : 0) & 1)) != 0 && (num2 & num) == 0;
		}

		internal override void SwapColorBuffer(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			m_ColorBufferSystem.Swap();
			bool flag = m_ActiveCameraDepthAttachment.nameID != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget;
			SekaiRenderTargetBufferSystem colorBufferSystem = m_ColorBufferSystem;
			colorBufferSystem.ReAllocate(cmd);
			global::UnityEngine.Rendering.RTHandle colorTarget = colorBufferSystem.PeekBackBuffer();
			// C2s: the composed final image lives in the POST-swap back buffer; expose it every frame so the VR
			// driver blits the current buffer (not a stale pre-swap handle).
			LastColorAttachmentStatic = colorTarget;
			if (flag)
			{
				ConfigureCameraTarget(colorTarget, m_ColorBufferSystem.PeekBackBuffer());
			}
			else
			{
				ConfigureCameraColorTarget(colorTarget);
			}
			SekaiRenderTargetBufferSystem colorBufferSystem2 = m_ColorBufferSystem;
			colorBufferSystem2.ReAllocate(cmd);
			m_ActiveCameraColorAttachment = colorBufferSystem2.PeekBackBuffer();
			cmd.SetGlobalTexture("_CameraColorTexture", m_ActiveCameraColorAttachment.nameID);
			cmd.SetGlobalTexture("_AfterPostProcessTexture", m_ActiveCameraColorAttachment.nameID);
		}

		internal override global::UnityEngine.Rendering.RTHandle GetCameraColorFrontBuffer(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			SekaiRenderTargetBufferSystem colorBufferSystem = m_ColorBufferSystem;
			colorBufferSystem.ReAllocate(cmd);
			return colorBufferSystem.PeekBackBuffer();
		}

		internal override global::UnityEngine.Rendering.RTHandle GetCameraColorBackBuffer(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			SekaiRenderTargetBufferSystem colorBufferSystem = m_ColorBufferSystem;
			colorBufferSystem.ReAllocate(cmd);
			return colorBufferSystem.PeekBackBuffer();
		}

		internal override void EnableSwapBufferMSAA(bool enable)
		{
			m_ColorBufferSystem.EnableMSAA(enable);
		}

		static SekaiRenderer()
		{
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId> list = new global::System.Collections.Generic.List<global::UnityEngine.Rendering.ShaderTagId>();
			global::UnityEngine.Rendering.ShaderTagId shaderTagId = default;
			list.Add(new global::UnityEngine.Rendering.ShaderTagId("DepthNormalsOnly"));
			k_DepthNormalsOnly = list;
		}
	}
}
