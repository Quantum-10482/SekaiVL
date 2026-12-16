using System;
using System.Collections.Generic;
using ReSekai.Decompiler;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine.Experimental.GlobalIllumination;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal
{
	public sealed class UniversalRenderPipeline : global::UnityEngine.Rendering.RenderPipeline
	{
		private static class Profiling
		{
			public static class Pipeline
			{
				public static class Renderer
				{
					private const string k_Name = "ScriptableRenderer";

					public static readonly global::UnityEngine.Rendering.ProfilingSampler setupCullingParameters = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.SetupCullingParameters");

					public static readonly global::UnityEngine.Rendering.ProfilingSampler setup = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.Setup");
				}

				public static class Context
				{
					private const string k_Name = "ScriptableRenderContext";

					public static readonly global::UnityEngine.Rendering.ProfilingSampler submit = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderContext.Submit");
				}

				public static readonly global::UnityEngine.Rendering.ProfilingSampler beginContextRendering = new global::UnityEngine.Rendering.ProfilingSampler("RenderPipeline.BeginContextRendering");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler endContextRendering = new global::UnityEngine.Rendering.ProfilingSampler("RenderPipeline.EndContextRendering");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler beginCameraRendering = new global::UnityEngine.Rendering.ProfilingSampler("RenderPipeline.BeginCameraRendering");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler endCameraRendering = new global::UnityEngine.Rendering.ProfilingSampler("RenderPipeline.EndCameraRendering");

				private const string k_Name = "UniversalRenderPipeline";

				public static readonly global::UnityEngine.Rendering.ProfilingSampler initializeCameraData = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.InitializeCameraData");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler initializeStackedCameraData = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.InitializeStackedCameraData");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler initializeAdditionalCameraData = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.InitializeAdditionalCameraData");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler initializeRenderingData = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.InitializeRenderingData");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler initializeShadowData = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.InitializeShadowData");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler initializeLightData = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.InitializeLightData");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler getPerObjectLightFlags = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.GetPerObjectLightFlags");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler getMainLightIndex = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.GetMainLightIndex");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler setupPerFrameShaderConstants = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.SetupPerFrameShaderConstants");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler setupPerCameraShaderConstants = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.SetupPerCameraShaderConstants");
			}

			private static global::System.Collections.Generic.Dictionary<int, global::UnityEngine.Rendering.ProfilingSampler> s_HashSamplerCache = new global::System.Collections.Generic.Dictionary<int, global::UnityEngine.Rendering.ProfilingSampler>();

			public static readonly global::UnityEngine.Rendering.ProfilingSampler unknownSampler = new global::UnityEngine.Rendering.ProfilingSampler("Unknown");

			public static global::UnityEngine.Rendering.ProfilingSampler TryGetOrAddCameraSampler(global::UnityEngine.Camera camera)
			{
				int hashCode = camera.GetHashCode();
				global::UnityEngine.Rendering.ProfilingSampler profilingSampler;
				if (s_HashSamplerCache.TryGetValue(hashCode, out var value))
				{
					profilingSampler = value;
				}
				else
				{
					profilingSampler = new global::UnityEngine.Rendering.ProfilingSampler("UniversalRenderPipeline.RenderSingleCameraInternal: " + camera.name);
					s_HashSamplerCache.Add(hashCode, profilingSampler);
				}
				return profilingSampler;
			}
		}

		public class SingleCameraRequest
		{
			public global::UnityEngine.RenderTexture destination;

			public int mipLevel;

			public global::UnityEngine.CubemapFace face = global::UnityEngine.CubemapFace.Unknown;

			public int slice;
		}

		public const string k_ShaderTagName = "UniversalPipeline";

		internal const int k_DefaultRenderingLayerMask = 1;

		private readonly global::UnityEngine.Rendering.DebugDisplaySettingsUI m_DebugDisplaySettingsUI = new global::UnityEngine.Rendering.DebugDisplaySettingsUI();

		private UniversalRenderPipelineGlobalSettings m_GlobalSettings;

		internal static bool cameraStackRequiresDepthForPostprocessing = false;

		internal static global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph s_RenderGraph;

		internal static RTHandleResourcePool s_RTHandlePool;

		private static bool useRenderGraph;

		private readonly UniversalRenderPipelineAsset pipelineAsset;

		internal bool enableHDROnce = true;

		private static global::UnityEngine.Vector4 k_DefaultLightPosition = new global::UnityEngine.Vector4
		{
			z = 1f
		};

		private static global::UnityEngine.Vector4 k_DefaultLightColor = new global::UnityEngine.Vector4
		{
			w = 1f
		};

		private static global::UnityEngine.Vector4 k_DefaultLightAttenuation = new global::UnityEngine.Vector4
		{
			y = 1f,
			w = 1f
		};

		private static global::UnityEngine.Vector4 k_DefaultLightSpotDirection = new global::UnityEngine.Vector4
		{
			z = 1f
		};

		private static global::UnityEngine.Vector4 k_DefaultLightsProbeChannel = default;

		private static global::System.Collections.Generic.List<global::UnityEngine.Vector4> m_ShadowBiasData = new global::System.Collections.Generic.List<global::UnityEngine.Vector4>();

		private static global::System.Collections.Generic.List<int> m_ShadowResolutionData = new global::System.Collections.Generic.List<int>();

		private global::System.Comparison<global::UnityEngine.Camera> cameraComparison = (global::UnityEngine.Camera camera1, global::UnityEngine.Camera camera2) =>
		{
			float depth = camera1.depth;
			float depth2 = camera2.depth;
			int num3;
			if (depth == float.PositiveInfinity)
			{
				num3 = int.MinValue;
			}
			else
			{
				float num4 = depth;
				num3 = ((num4 == num4) ? ((!(num4 < 2.1474836E+09f)) ? int.MaxValue : ((num4 > -2.1474836E+09f) ? ((int)num4) : int.MinValue)) : 0);
			}
			int num5 = num3;
			int num6;
			if (depth2 == float.PositiveInfinity)
			{
				num6 = int.MinValue;
			}
			else
			{
				float num7 = depth2;
				num6 = ((num7 == num7) ? ((!(num7 < 2.1474836E+09f)) ? int.MaxValue : ((num7 > -2.1474836E+09f) ? ((int)num7) : int.MinValue)) : 0);
			}
			return num5 - num6;
		};

		private unsafe static global::UnityEngine.Experimental.GlobalIllumination.Lightmapping.RequestLightsDelegate lightsDelegate = (global::UnityEngine.Light[] requests, global::Unity.Collections.NativeArray<global::UnityEngine.Experimental.GlobalIllumination.LightDataGI> lightsOutput) =>
		{
			if (global::UnityEngine.Rendering.SupportedRenderingFeatures.active.enlighten)
			{
				if (global::UnityEngine.Rendering.SupportedRenderingFeatures.active == null)
				{
					throw new global::System.NullReferenceException();
				}
				if (requests.Length >= 1)
				{
					int num = 0;
					global::UnityEngine.Experimental.GlobalIllumination.LightDataGI lightDataGI = default;
					long num2 = 0L;
					while (true)
					{
						global::UnityEngine.Light light = requests[(nint)num2];
						global::UnityEngine.LightType type = light.type;
						if (!((uint)type > 4u))
						{
							global::UnityEngine.Experimental.GlobalIllumination.SpotLight spot;
							float innerSpotAngle;
							global::UnityEngine.Experimental.GlobalIllumination.SpotLight spotLight;
							global::UnityEngine.Experimental.GlobalIllumination.SpotLight light2;
							switch (type)
							{
							case global::UnityEngine.LightType.Point:
								break;
							case global::UnityEngine.LightType.Directional:
								goto IL_0154;
							default:
								spot = default;
								global::UnityEngine.Experimental.GlobalIllumination.LightmapperUtils.Extract(light, ref spot);
								innerSpotAngle = light.innerSpotAngle;
								spotLight = spot;
								spotLight.innerConeAngle = innerSpotAngle * ((float)3.141592653589793 / 180f);
								spotLight.angularFalloff = global::UnityEngine.Experimental.GlobalIllumination.AngularFalloffType.AnalyticAndInnerAngle;
								light2 = spotLight;
								lightDataGI.Init(ref light2);
								goto IL_0217;
							case global::UnityEngine.LightType.Area:
							case global::UnityEngine.LightType.Disc:
								goto IL_01f7;
							}
							global::UnityEngine.Experimental.GlobalIllumination.PointLight point = default;
							global::UnityEngine.Experimental.GlobalIllumination.LightmapperUtils.Extract(light, ref point);
							lightDataGI.Init(ref point);
							goto IL_0217;
						}
						IL_01f7:
						lightDataGI.InitNoBake(light.GetInstanceID());
						goto IL_0217;
						IL_0154:
						global::UnityEngine.Experimental.GlobalIllumination.DirectionalLight dir = default;
						global::UnityEngine.Experimental.GlobalIllumination.LightmapperUtils.Extract(light, ref dir);
						lightDataGI.Init(ref dir);
						IL_0217:
						global::UnityEngine.Experimental.GlobalIllumination.LightDataGI lightDataGI2 = lightDataGI;
						lightDataGI2.falloff = global::UnityEngine.Experimental.GlobalIllumination.FalloffType.InverseSquared;
						*(global::UnityEngine.Experimental.GlobalIllumination.LightDataGI*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(lightsOutput) + num * (uint)sizeof(global::UnityEngine.Experimental.GlobalIllumination.LightDataGI)) = lightDataGI2;
						int num3 = requests.Length;
						global::UnityEngine.Experimental.GlobalIllumination.LightDataGI lightDataGI3 = lightDataGI;
						lightDataGI3.falloff = global::UnityEngine.Experimental.GlobalIllumination.FalloffType.InverseSquared;
						if (num + 1 >= num3)
						{
							break;
						}
						num2 = (uint)(num + 1);
						lightDataGI = lightDataGI3;
						num++;
					}
				}
			}
			else if (requests.Length >= 1)
			{
				int num4 = 0;
				global::UnityEngine.Experimental.GlobalIllumination.LightDataGI lightDataGI4 = default;
				long num5 = 0L;
				while (true)
				{
					lightDataGI4.InitNoBake(requests[(nint)num5].GetInstanceID());
					*(global::UnityEngine.Experimental.GlobalIllumination.LightDataGI*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(lightsOutput) + num4 * (uint)sizeof(global::UnityEngine.Experimental.GlobalIllumination.LightDataGI)) = lightDataGI4;
					if (num4 + 1 >= requests.Length)
					{
						break;
					}
					num5 = (uint)(num4 + 1);
					num4++;
				}
			}
		};

		public static float maxShadowBias => 10f;

		public static float minRenderScale => 0.1f;

		public static float maxRenderScale => 2f;

		public static int maxNumIterationsEnclosingSphere => 1000;

		public static int maxPerObjectLights => (global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2) ? 8 : 4;

		public static int maxVisibleAdditionalLights
		{
			get
			{
				bool flag = global::UnityEngine.Rendering.GraphicsSettings.HasShaderDefine(global::UnityEngine.Rendering.BuiltinShaderDefine.SHADER_API_MOBILE);
				global::UnityEngine.Rendering.GraphicsDeviceType graphicsDeviceType = global::UnityEngine.SystemInfo.graphicsDeviceType;
				if (flag)
				{
					if (graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2)
					{
						if (global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3)
						{
							if (global::UnityEngine.Graphics.minOpenGLESVersion <= global::UnityEngine.Rendering.OpenGLESVersion.OpenGLES30)
							{
								return 16;
							}
							return 32;
						}
						return 32;
					}
					return 16;
				}
				if (graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore)
				{
					return 32;
				}
				if (global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2)
				{
					return 32;
				}
				if (global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3)
				{
					return 32;
				}
				return 256;
			}
		}

		internal static int lightsPerTile
		{
			get
			{
				int num = maxVisibleAdditionalLights;
				return (int)((uint)((num + 31 >= 0) ? (num + 31) : (num + 62)) >> 5 << 5);
			}
		}

		internal static int maxZBinWords => 4096;

		internal static int maxTileWords => (maxVisibleAdditionalLights >= 33) ? 16384 : 4096;

		internal static int maxVisibleReflectionProbes => global::System.Math.Min(maxVisibleAdditionalLights, 64);

		public override global::UnityEngine.Rendering.RenderPipelineGlobalSettings defaultSettings => m_GlobalSettings;

		public static UniversalRenderPipelineAsset asset
		{
			get
			{
				global::UnityEngine.Rendering.RenderPipelineAsset currentRenderPipeline = global::UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
				if (currentRenderPipeline is null)
				{
					return null;
				}
				if (!(currentRenderPipeline is UniversalRenderPipelineAsset))
				{
					return null;
				}
				return currentRenderPipeline as UniversalRenderPipelineAsset;
			}
		}

		public override string ToString()
		{
			return pipelineAsset?.ToString();
		}

		public UniversalRenderPipeline(UniversalRenderPipelineAsset asset)
		{
			pipelineAsset = asset;
			m_GlobalSettings = UniversalRenderPipelineGlobalSettings.instance;
			SetSupportedRenderingFeatures(pipelineAsset);
			global::UnityEngine.Rendering.RTHandles.Initialize(global::UnityEngine.Screen.width, global::UnityEngine.Screen.height, useLegacyDynamicResControl: true);
			global::UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching = asset.useSRPBatcher;
			int num = ((global::UnityEngine.QualitySettings.antiAliasing < 1) ? 1 : global::UnityEngine.QualitySettings.antiAliasing);
			MsaaQuality msaaSampleCount = (MsaaQuality)asset.msaaSampleCount;
			if (num != (int)msaaSampleCount)
			{
				global::UnityEngine.QualitySettings.antiAliasing = (int)msaaSampleCount;
			}
			int num2 = global::UnityEngine.Mathf.NextPowerOfTwo(global::UnityEngine.QualitySettings.antiAliasing);
			global::UnityEngine.Experimental.Rendering.XRSystem.SetDisplayMSAASamples((((num2 >= 8) ? 8 : num2) <= 1) ? global::UnityEngine.Rendering.MSAASamples.None : ((num2 >= 8) ? global::UnityEngine.Rendering.MSAASamples.MSAA8x : ((global::UnityEngine.Rendering.MSAASamples)num2)));
			global::UnityEngine.Experimental.Rendering.XRSystem.SetRenderScale(asset.renderScale);
			global::UnityEngine.Shader.globalRenderPipeline = "UniversalPipeline";
			global::UnityEngine.Experimental.GlobalIllumination.Lightmapping.SetDelegate(lightsDelegate);
			global::UnityEngine.Rendering.CameraCaptureBridge.enabled = true;
			RenderingUtils.ClearSystemInfoCache();
			DecalProjector.defaultMaterial = asset.decalMaterial;
			s_RenderGraph = new global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph("URPRenderGraph");
			useRenderGraph = false;
			s_RTHandlePool = new RTHandleResourcePool();
			global::UnityEngine.Rendering.DebugManager.instance.RefreshEditor();
			m_DebugDisplaySettingsUI.RegisterDebug(global::UnityEngine.Rendering.DebugDisplaySettings<global::UnityEngine.Rendering.Universal.UniversalRenderPipelineDebugDisplaySettings>.Instance);
			global::UnityEngine.QualitySettings.enableLODCrossFade = asset.enableLODCrossFade;
		}

		protected override void Dispose(bool disposing)
		{
			m_DebugDisplaySettingsUI.UnregisterDebug();
			global::UnityEngine.Rendering.Blitter.Cleanup();
			base.Dispose(disposing: false);
			pipelineAsset.DestroyRenderers();
			global::UnityEngine.Shader.globalRenderPipeline = string.Empty;
			global::UnityEngine.Rendering.SupportedRenderingFeatures.active = new global::UnityEngine.Rendering.SupportedRenderingFeatures();
			ShaderData.instance.Dispose();
			global::UnityEngine.Experimental.Rendering.XRSystem.Dispose();
			s_RenderGraph.Cleanup();
			s_RenderGraph = null;
			s_RTHandlePool.Cleanup();
			s_RTHandlePool = null;
			global::UnityEngine.Experimental.GlobalIllumination.Lightmapping.ResetDelegate();
			global::UnityEngine.Rendering.CameraCaptureBridge.enabled = false;
			DisposeAdditionalCameraData();
		}

		private void DisposeAdditionalCameraData()
		{
			global::UnityEngine.Camera[] allCameras = global::UnityEngine.Camera.allCameras;
			if (allCameras.Length < 1)
			{
				return;
			}
			long num = 0L;
			int num2 = 0;
			while (true)
			{
				if (allCameras[(nint)num].TryGetComponent<UniversalAdditionalCameraData>(out var component))
				{
					component.taaPersistentData?.DeallocateTargets();
				}
				if (num2 + 1 >= allCameras.Length)
				{
					break;
				}
				num = (uint)(num2 + 1);
				num2++;
			}
		}

		protected override void Render(global::UnityEngine.Rendering.ScriptableRenderContext renderContext, global::UnityEngine.Camera[] cameras)
		{
			Render(renderContext, new global::System.Collections.Generic.List<global::UnityEngine.Camera>(cameras));
		}

		protected override void Render(global::UnityEngine.Rendering.ScriptableRenderContext renderContext, global::System.Collections.Generic.List<global::UnityEngine.Camera> cameras)
		{
			useRenderGraph = false;
			SetHDRState(null);
			global::UnityEngine.Rendering.SupportedRenderingFeatures.active.rendersUIOverlay = HDROutputForAnyDisplayIsActive();
			global::UnityEngine.Rendering.ProfilingSampler sampler = global::UnityEngine.Rendering.ProfilingSampler.Get(URPProfileId.UniversalRenderTotal);
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, sampler);
			global::UnityEngine.Rendering.ProfilingSampler beginContextRendering = Profiling.Pipeline.beginContextRendering;
			try
			{
				global::UnityEngine.Rendering.ProfilingScope profilingScope2 = default;
				using (new global::UnityEngine.Rendering.ProfilingScope(null, beginContextRendering))
				{
					global::UnityEngine.Rendering.RenderPipeline.BeginContextRendering(renderContext, cameras);
				}
				global::UnityEngine.Rendering.GraphicsSettings.lightsUseLinearIntensity = global::UnityEngine.QualitySettings.activeColorSpace == global::UnityEngine.ColorSpace.Linear;
				global::UnityEngine.Rendering.GraphicsSettings.lightsUseColorTemperature = true;
				global::UnityEngine.Rendering.GraphicsSettings.defaultRenderingLayerMask = 1u;
				SetupPerFrameShaderConstants();
				global::UnityEngine.Experimental.Rendering.XRSystem.SetDisplayMSAASamples((global::UnityEngine.Rendering.MSAASamples)asset.msaaSampleCount);
				SortCameras(cameras);
				if (cameras.Count >= 1)
				{
					int num = 0;
					while (true)
					{
						global::UnityEngine.Camera camera = cameras[num];
						if (IsGameCamera(camera))
						{
							camera.GetSekaiAdditionalCameraData().Setup(num, cameras.Count);
						}
						if (IsGameCamera(camera))
						{
							RenderCameraStack(renderContext, camera);
						}
						else
						{
							global::UnityEngine.Rendering.ProfilingSampler beginCameraRendering = Profiling.Pipeline.beginCameraRendering;
							global::UnityEngine.Rendering.ProfilingScope profilingScope3 = default;
							using (new global::UnityEngine.Rendering.ProfilingScope(null, beginCameraRendering))
							{
								global::UnityEngine.Rendering.RenderPipeline.BeginCameraRendering(renderContext, camera);
							}
							UpdateVolumeFramework(camera, null);
							RenderSingleCameraInternal(renderContext, camera);
							global::UnityEngine.Rendering.ProfilingSampler endCameraRendering = Profiling.Pipeline.endCameraRendering;
							global::UnityEngine.Rendering.ProfilingScope profilingScope4 = default;
							using (new global::UnityEngine.Rendering.ProfilingScope(null, endCameraRendering))
							{
								global::UnityEngine.Rendering.RenderPipeline.EndCameraRendering(renderContext, camera);
							}
						}
						if (num + 1 >= cameras.Count)
						{
							break;
						}
						num++;
					}
				}
				s_RenderGraph.EndFrame();
				s_RTHandlePool.PurgeUnusedResources(global::UnityEngine.Time.frameCount);
				global::UnityEngine.Rendering.ProfilingSampler endContextRendering = Profiling.Pipeline.endContextRendering;
				global::UnityEngine.Rendering.ProfilingScope profilingScope5 = default;
				using (new global::UnityEngine.Rendering.ProfilingScope(null, endContextRendering))
				{
					global::UnityEngine.Rendering.RenderPipeline.EndContextRendering(renderContext, cameras);
				}
			}
			finally
			{
				profilingScope.Dispose();
			}
		}

		protected override bool IsRenderRequestSupported<RequestData>(global::UnityEngine.Camera camera, RequestData data)
		{
			object obj = data;
			if (obj != null && obj is global::UnityEngine.Rendering.RenderPipeline.StandardRequest)
			{
				global::UnityEngine.Rendering.RenderPipeline.StandardRequest standardRequest = obj as global::UnityEngine.Rendering.RenderPipeline.StandardRequest;
				return true;
			}
			object obj2 = data;
			if (obj2 == null)
			{
				return false;
			}
			bool flag = obj2 is SingleCameraRequest;
			if (!flag)
			{
				return false;
			}
			SingleCameraRequest singleCameraRequest = obj2 as SingleCameraRequest;
			return flag;
		}

		protected override void ProcessRenderRequests<RequestData>(global::UnityEngine.Rendering.ScriptableRenderContext context, global::UnityEngine.Camera camera, RequestData renderRequest)
		{
			object obj = renderRequest;
			global::UnityEngine.Rendering.RenderPipeline.StandardRequest standardRequest = obj as global::UnityEngine.Rendering.RenderPipeline.StandardRequest;
			SingleCameraRequest singleCameraRequest = obj as SingleCameraRequest;
			int mipLevel;
			global::UnityEngine.RenderTexture destination;
			int slice;
			global::UnityEngine.CubemapFace face;
			if (standardRequest == null)
			{
				if (singleCameraRequest == null)
				{
					global::UnityEngine.Debug.LogWarning("The given RenderRequest type: " + typeof(RequestData).FullName + ", is either invalid or unsupported by the current pipeline");
					return;
				}
				mipLevel = singleCameraRequest.mipLevel;
				destination = singleCameraRequest.destination;
				slice = singleCameraRequest.slice;
				face = singleCameraRequest.face;
			}
			else
			{
				mipLevel = standardRequest.mipLevel;
				destination = standardRequest.destination;
				slice = standardRequest.slice;
				face = standardRequest.face;
			}
			global::UnityEngine.RenderTexture targetTexture = camera.targetTexture;
			global::UnityEngine.RenderTextureDescriptor desc = destination.descriptor;
			if (destination.dimension == global::UnityEngine.Rendering.TextureDimension.Cube)
			{
				desc = default;
			}
			desc.colorFormat = destination.format;
			desc.volumeDepth = 1;
			int msaaSamples = destination.descriptor.msaaSamples;
			desc.dimension = global::UnityEngine.Rendering.TextureDimension.Tex2D;
			desc.msaaSamples = msaaSamples;
			int width = destination.width;
			double num = global::System.Math.Pow(2.0, mipLevel);
			int num2;
			if (num == double.PositiveInfinity)
			{
				num2 = int.MinValue;
			}
			else
			{
				double num3 = num;
				num2 = ((num3 == num3) ? ((!(num3 < 2147483648.0)) ? int.MaxValue : ((num3 > -2147483648.0) ? ((int)num3) : int.MinValue)) : 0);
			}
			int num4 = num2;
			int num5 = width;
			int num6 = num4;
			int num7 = num5;
			width = num6 switch
			{
				0 => 0, 
				-1 => -num7, 
				_ => num7 / num6, 
			};
			int height = destination.height;
			num = global::System.Math.Pow(2.0, mipLevel);
			int num8;
			if (num == double.PositiveInfinity)
			{
				num8 = int.MinValue;
			}
			else
			{
				double num9 = num;
				num8 = ((num9 == num9) ? ((!(num9 < 2147483648.0)) ? int.MaxValue : ((num9 > -2147483648.0) ? ((int)num9) : int.MinValue)) : 0);
			}
			num4 = num8;
			int num10 = height;
			int num11 = num4;
			int num12 = num10;
			height = num11 switch
			{
				0 => 0, 
				-1 => -num12, 
				_ => num12 / num11, 
			};
			desc.width = ((width <= 1) ? 1 : width);
			desc.height = ((height <= 1) ? 1 : height);
			global::UnityEngine.Rendering.TextureDimension dimension = destination.dimension;
			global::UnityEngine.RenderTexture renderTexture = null;
			if (dimension != global::UnityEngine.Rendering.TextureDimension.Tex2D || mipLevel != 0)
			{
				renderTexture = global::UnityEngine.RenderTexture.GetTemporary(desc);
			}
			camera.targetTexture = ((!renderTexture) ? destination : renderTexture);
			if (standardRequest != null)
			{
				Render(context, new global::UnityEngine.Camera[1] { camera });
			}
			else
			{
				RenderSingleCameraInternal(context, camera);
			}
			if ((bool)renderTexture)
			{
				dimension = destination.dimension;
				if (dimension != global::UnityEngine.Rendering.TextureDimension.Tex2D && dimension != global::UnityEngine.Rendering.TextureDimension.Tex3D && dimension != global::UnityEngine.Rendering.TextureDimension.Tex2DArray)
				{
					if (dimension != global::UnityEngine.Rendering.TextureDimension.Cube && dimension != global::UnityEngine.Rendering.TextureDimension.CubeArray)
					{
						camera.targetTexture = targetTexture;
						global::UnityEngine.Graphics.SetRenderTarget(targetTexture);
						global::UnityEngine.RenderTexture.ReleaseTemporary(renderTexture);
					}
					else
					{
						global::UnityEngine.Graphics.CopyTexture(renderTexture, 0, 0, destination, (int)(face + slice * 6), mipLevel);
						camera.targetTexture = targetTexture;
						global::UnityEngine.Graphics.SetRenderTarget(targetTexture);
						global::UnityEngine.RenderTexture.ReleaseTemporary(renderTexture);
					}
				}
				else
				{
					global::UnityEngine.Graphics.CopyTexture(renderTexture, 0, 0, destination, slice, mipLevel);
					camera.targetTexture = targetTexture;
					global::UnityEngine.Graphics.SetRenderTarget(targetTexture);
					global::UnityEngine.RenderTexture.ReleaseTemporary(renderTexture);
				}
			}
			else
			{
				camera.targetTexture = targetTexture;
				global::UnityEngine.Graphics.SetRenderTarget(targetTexture);
				global::UnityEngine.RenderTexture.ReleaseTemporary(renderTexture);
			}
		}

		[global::System.ObsoleteAttribute("RenderSingleCamera is obsolete, please use RenderPipeline.SubmitRenderRequest with UniversalRenderer.SingleCameraRequest as RequestData type", false)]
		public static void RenderSingleCamera(global::UnityEngine.Rendering.ScriptableRenderContext context, global::UnityEngine.Camera camera)
		{
			RenderSingleCameraInternal(context, camera);
		}

		internal static void RenderSingleCameraInternal(global::UnityEngine.Rendering.ScriptableRenderContext context, global::UnityEngine.Camera camera)
		{
			UniversalAdditionalCameraData universalAdditionalCameraData;
			UniversalAdditionalCameraData universalAdditionalCameraData2;
			if (IsGameCamera(camera))
			{
				bool flag = camera.gameObject.TryGetComponent<UniversalAdditionalCameraData>(out var component);
				universalAdditionalCameraData = component;
				universalAdditionalCameraData2 = component;
			}
			else
			{
				universalAdditionalCameraData = null;
				universalAdditionalCameraData2 = null;
			}
			if (universalAdditionalCameraData != null && universalAdditionalCameraData2.renderType != CameraRenderType.Base)
			{
				global::UnityEngine.Debug.LogWarning("Only Base cameras can be rendered with standalone RenderSingleCamera. Camera will be skipped.");
				return;
			}
			InitializeCameraData(camera, universalAdditionalCameraData2, resolveFinalTarget: false, out var cameraData);
			CameraData cameraData2 = cameraData;
			InitializeAdditionalCameraData(camera, universalAdditionalCameraData2, resolveFinalTarget: true, ref cameraData2);
			RenderSingleCamera(context, ref cameraData2);
		}

		private static bool TryGetCullingParameters(CameraData cameraData, out global::UnityEngine.Rendering.ScriptableCullingParameters cullingParams)
		{
			if (cameraData.xr.enabled)
			{
				cullingParams = cameraData.xr.cullingParams;
				if (!cameraData.camera.usePhysicalProperties)
				{
					if (global::UnityEngine.Rendering.XRGraphicsAutomatedTests.enabled)
					{
						return true;
					}
					float num = global::ReSekai.Decompiler.NativeImports.atanf(1f / cullingParams.stereoProjectionMatrix.m11);
					cameraData.camera.fieldOfView = num * 57.29578f + num * 57.29578f;
				}
				return true;
			}
			return cameraData.camera.TryGetCullingParameters(stereoAware: false, out cullingParams);
		}

		private static void RenderSingleCamera(global::UnityEngine.Rendering.ScriptableRenderContext context, ref CameraData cameraData)
		{
			global::UnityEngine.Rendering.ScriptableRenderContext context2 = context;
			global::UnityEngine.Rendering.ScriptableCullingParameters cullingParams = default;
			ScriptableRenderer renderer = cameraData.renderer;
			global::UnityEngine.Camera camera = cameraData.camera;
			if (renderer != null)
			{
				if (!TryGetCullingParameters(cameraData, out cullingParams))
				{
					return;
				}
				ScriptableRenderer.current = renderer;
				bool isSceneViewCamera = cameraData.isSceneViewCamera;
				global::UnityEngine.Rendering.CommandBuffer commandBuffer = global::UnityEngine.Rendering.CommandBufferPool.Get();
				bool enabled = cameraData.xr.enabled;
				global::UnityEngine.Rendering.ProfilingSampler sampler = Profiling.TryGetOrAddCameraSampler(camera);
				global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
				profilingScope = new global::UnityEngine.Rendering.ProfilingScope((!enabled) ? commandBuffer : null, sampler);
				CameraRenderType renderType = cameraData.renderType;
				try
				{
					renderer.Clear(renderType);
					global::UnityEngine.Rendering.ProfilingSampler setupCullingParameters = Profiling.Pipeline.Renderer.setupCullingParameters;
					global::UnityEngine.Rendering.ProfilingScope profilingScope2 = default;
					using (new global::UnityEngine.Rendering.ProfilingScope(null, setupCullingParameters))
					{
						renderer.OnPreCullRenderPasses(in cameraData);
						renderer.SetupCullingParameters(ref cullingParams, ref cameraData);
					}
					context2.ExecuteCommandBuffer(commandBuffer);
					commandBuffer.Clear();
					SetupPerCameraShaderConstants(commandBuffer);
					if (camera.cameraType != global::UnityEngine.CameraType.Reflection)
					{
						if (camera.cameraType == global::UnityEngine.CameraType.Preview)
						{
							global::UnityEngine.Rendering.ScriptableRenderContext.EmitGeometryForCamera(camera);
						}
					}
					else
					{
						global::UnityEngine.Rendering.ScriptableRenderContext.EmitGeometryForCamera(camera);
					}
					if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var component))
					{
						component.motionVectorsPersistentData.Update(ref cameraData);
					}
					if (cameraData.taaPersistentData != null)
					{
						UpdateTemporalAATargets(ref cameraData);
					}
					global::UnityEngine.Rendering.RTHandles.SetReferenceSize(((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).width, ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).height);
					global::UnityEngine.Rendering.CullingResults cullResults = context2.Cull(ref cullingParams);
					InitializeRenderingData(asset, ref cameraData, ref cullResults, commandBuffer, out var renderingData);
					RenderingData renderingData2 = renderingData;
					renderer.AddRenderPasses(ref renderingData2);
					if (useRenderGraph)
					{
						RecordAndExecuteRenderGraph(s_RenderGraph, context2, ref renderingData2);
						renderer.FinishRenderGraphRendering(context2, ref renderingData2);
					}
					else
					{
						global::UnityEngine.Rendering.ProfilingSampler setup = Profiling.Pipeline.Renderer.setup;
						global::UnityEngine.Rendering.ProfilingScope profilingScope3 = default;
						using (new global::UnityEngine.Rendering.ProfilingScope(null, setup))
						{
							renderer.Setup(context2, ref renderingData2);
						}
						renderer.Execute(context2, ref renderingData2);
					}
				}
				finally
				{
					profilingScope.Dispose();
				}
				context2.ExecuteCommandBuffer(commandBuffer);
				global::UnityEngine.Rendering.CommandBufferPool.Release(commandBuffer);
				using (new global::UnityEngine.Rendering.ProfilingScope(null, Profiling.Pipeline.Context.submit))
				{
					if (renderer.useRenderPassEnabled && !context2.SubmitForRenderPassValidation())
					{
						renderer.useRenderPassEnabled = false;
						global::UnityEngine.Rendering.CoreUtils.SetKeyword(commandBuffer, "_RENDER_PASS_ENABLED", state: false);
						global::UnityEngine.Debug.LogWarning("Rendering command not supported inside a native RenderPass found. Falling back to non-RenderPass rendering path");
					}
					context2.Submit();
				}
				ScriptableRenderer.current = null;
			}
			else
			{
				global::UnityEngine.Debug.LogWarning($"Trying to render {camera.name} with an invalid renderer. Camera rendering will be skipped.");
			}
		}

		private static void RenderCameraStack(global::UnityEngine.Rendering.ScriptableRenderContext context, global::UnityEngine.Camera baseCamera)
		{
			global::UnityEngine.Rendering.ProfilingSampler sampler = global::UnityEngine.Rendering.ProfilingSampler.Get(URPProfileId.RenderCameraStack);
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, sampler))
			{
				bool flag = baseCamera.TryGetComponent<UniversalAdditionalCameraData>(out var component);
				global::System.Collections.Generic.List<global::UnityEngine.Camera> list;
				ScriptableRenderer scriptableRenderer;
				if (component != null)
				{
					if (component.renderType == CameraRenderType.Overlay)
					{
						return;
					}
				}
				else if (component is null)
				{
					list = null;
					scriptableRenderer = null;
					goto IL_0162;
				}
				scriptableRenderer = component.scriptableRenderer;
				if (scriptableRenderer == null)
				{
					list = null;
					scriptableRenderer = null;
				}
				else
				{
					bool flag2 = scriptableRenderer.SupportsCameraStackingType(CameraRenderType.Base);
					list = ((component is not null) ? (flag2 ? component.cameraStack : null) : null);
				}
				IL_0162:
				bool flag3 = component != null && component.renderPostProcessing;
				bool flag4 = HDROutputForMainDisplayIsActive();
				if (asset.m_RendererDataList == null)
				{
					throw new global::System.NullReferenceException();
				}
				int num;
				if (list != null)
				{
					global::System.Type type = component?.scriptableRenderer.GetType();
					cameraStackRequiresDepthForPostprocessing = false;
					if (list.Count < 1)
					{
						num = -1;
					}
					else
					{
						int num2 = 0;
						bool flag5 = false;
						num = -1;
						while (true)
						{
							global::UnityEngine.Camera camera = list[num2];
							if (camera == null)
							{
								flag5 = true;
							}
							else if (camera.isActiveAndEnabled)
							{
								bool flag6 = camera.TryGetComponent<UniversalAdditionalCameraData>(out var component2);
								global::System.Type type2 = component2?.scriptableRenderer.GetType();
								if (type2 != type)
								{
									global::UnityEngine.Debug.LogWarning("Only cameras with compatible renderer types can be stacked. The camera: " + camera.name + " are using the renderer " + type2.Name + ", but the base camera: " + baseCamera.name + " are using " + type.Name + ". Will skip rendering");
								}
								else if ((((uint)component2.scriptableRenderer.SupportedCameraStackingTypes() >> 1) & 1) << 1 == 0)
								{
									global::UnityEngine.Debug.LogWarning("The camera: " + camera.name + " is using a renderer of type " + scriptableRenderer.GetType().Name + " which does not support Overlay cameras in it's current state.");
								}
								else if (!(component2 == null) && component2.renderType == CameraRenderType.Overlay)
								{
									cameraStackRequiresDepthForPostprocessing = cameraStackRequiresDepthForPostprocessing | CheckPostProcessForDepth();
									bool renderPostProcessing = component2.renderPostProcessing;
									int num3 = num2;
									flag3 = flag3 || renderPostProcessing;
									num = num3;
								}
								else
								{
									global::UnityEngine.Debug.LogWarning("Stack can only contain Overlay cameras. The camera: " + camera.name + " " + $"has a type {component2.renderType} that is not supported. Will skip rendering.");
								}
							}
							if (num2 + 1 >= list.Count)
							{
								break;
							}
							num2++;
						}
						if (flag5)
						{
							component.UpdateCameraStack();
						}
					}
				}
				else
				{
					num = -1;
				}
				global::UnityEngine.Rendering.GraphicsDeviceType graphicsDeviceType = global::UnityEngine.SystemInfo.graphicsDeviceType;
				int num4 = ((component is null || component.allowXRRendering) ? 1 : 0);
				global::UnityEngine.Experimental.Rendering.XRLayout xRLayout = global::UnityEngine.Experimental.Rendering.XRSystem.NewLayout();
				xRLayout.AddCamera(baseCamera, num4 != 0);
				global::System.Collections.Generic.List<(global::UnityEngine.Camera, global::UnityEngine.Experimental.Rendering.XRPass)>.Enumerator enumerator = xRLayout.GetActivePasses().GetEnumerator();
				bool flag7 = false;
				try
				{
					while (enumerator.MoveNext())
					{
						(global::UnityEngine.Camera, global::UnityEngine.Experimental.Rendering.XRPass) current = enumerator.Current;
						bool flag8;
						if (!current.Item2.enabled)
						{
							flag8 = flag7;
						}
						else
						{
							flag7 = true;
							UpdateCameraStereoMatrices(baseCamera, current.Item2);
							flag8 = true;
						}
						global::UnityEngine.Rendering.ProfilingSampler beginCameraRendering = Profiling.Pipeline.beginCameraRendering;
						global::UnityEngine.Rendering.ProfilingScope profilingScope2 = default;
						flag7 = flag8;
						profilingScope2 = new global::UnityEngine.Rendering.ProfilingScope(null, beginCameraRendering);
						try
						{
							global::UnityEngine.Rendering.RenderPipeline.BeginCameraRendering(context, baseCamera);
						}
						finally
						{
							flag7 = flag8;
							profilingScope2.Dispose();
							flag7 = flag8;
						}
						UpdateVolumeFramework(baseCamera, component);
						flag7 = flag8;
						InitializeCameraData(baseCamera, component, resolveFinalTarget: false, out var cameraData);
						flag7 = flag8;
						CameraData baseCameraData;
						if (!current.Item2.enabled)
						{
							baseCameraData = cameraData;
						}
						else
						{
							flag7 = flag8;
							CameraData cameraData2 = cameraData;
							cameraData2.xr = current.Item2;
							baseCameraData = cameraData2;
							global::UnityEngine.Experimental.Rendering.XRPass xr = current.Item2;
							flag7 = flag8;
							UpdateCameraData(ref baseCameraData, in xr);
							flag7 = flag8;
							xRLayout.ReconfigurePass(baseCameraData.xr, baseCamera);
							flag7 = flag8;
							XRPassUniversal xrUniversal = baseCameraData.xrUniversal;
							flag7 = flag8;
							XRSystemUniversal.BeginLateLatching(baseCamera, xrUniversal);
						}
						flag7 = flag8;
						InitializeAdditionalCameraData(baseCamera, component, num == -1, ref baseCameraData);
						bool flag9 = cameraStackRequiresDepthForPostprocessing;
						flag7 = flag8;
						bool flag10;
						if (!current.Item2.enabled)
						{
							flag10 = flag4;
						}
						else
						{
							flag7 = flag8;
							flag10 = current.Item2.isHDRDisplayOutputActive;
						}
						flag7 = flag8;
						UniversalRenderPipelineAsset universalRenderPipelineAsset = asset;
						flag7 = flag8;
						bool supportsHDR = universalRenderPipelineAsset.supportsHDR;
						bool stackLastCameraOutputToHDR;
						if (flag10 && supportsHDR)
						{
							flag7 = flag8;
							global::UnityEngine.RenderTexture targetTexture = baseCamera.targetTexture;
							flag7 = flag8;
							if (targetTexture == null)
							{
								flag7 = flag8;
								if (baseCamera.cameraType != global::UnityEngine.CameraType.Game)
								{
									flag7 = flag8;
									if (baseCamera.cameraType != global::UnityEngine.CameraType.VR)
									{
										stackLastCameraOutputToHDR = false;
										goto IL_0b9f;
									}
								}
								stackLastCameraOutputToHDR = baseCameraData.allowHDROutput;
								goto IL_0b9f;
							}
						}
						stackLastCameraOutputToHDR = false;
						IL_0b9f:
						CameraData cameraData3 = baseCameraData;
						cameraData3.postProcessingRequiresDepthTexture = flag9 | baseCameraData.postProcessingRequiresDepthTexture;
						cameraData3.stackLastCameraOutputToHDR = stackLastCameraOutputToHDR;
						cameraData3.stackAnyPostProcessingEnabled = flag3 && graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2;
						CameraData cameraData4 = cameraData3;
						flag7 = flag8;
						RenderSingleCamera(context, ref cameraData4);
						global::UnityEngine.Rendering.ProfilingSampler endCameraRendering = Profiling.Pipeline.endCameraRendering;
						global::UnityEngine.Rendering.ProfilingScope profilingScope3 = default;
						flag7 = flag8;
						profilingScope3 = new global::UnityEngine.Rendering.ProfilingScope(null, endCameraRendering);
						try
						{
							global::UnityEngine.Rendering.RenderPipeline.EndCameraRendering(context, baseCamera);
						}
						finally
						{
							flag7 = flag8;
							profilingScope3.Dispose();
							flag7 = flag8;
						}
						flag7 = flag8;
						if (cameraData4.xr.enabled)
						{
							flag7 = flag8;
							XRPassUniversal xrUniversal2 = cameraData4.xrUniversal;
							flag7 = flag8;
							XRSystemUniversal.EndLateLatching(baseCamera, xrUniversal2);
						}
						if (num != -1)
						{
							flag7 = flag8;
							if (list.Count >= 1)
							{
								int num5 = 0;
								while (true)
								{
									flag7 = flag8;
									global::UnityEngine.Camera camera2 = list[num5];
									flag7 = flag8;
									flag7 = flag8;
									global::UnityEngine.Rendering.ProfilingScope profilingScope5;
									global::System.Exception ex2;
									if (camera2.isActiveAndEnabled)
									{
										flag7 = flag8;
										bool flag11 = camera2.TryGetComponent<UniversalAdditionalCameraData>(out var component3);
										flag7 = flag8;
										if (component3 != null)
										{
											flag7 = flag8;
											flag7 = flag8;
											flag7 = flag8;
											flag7 = flag8;
											global::UnityEngine.Camera camera3 = component3.camera;
											flag7 = flag8;
											UpdateCameraStereoMatrices(camera3, current.Item2);
											global::UnityEngine.Rendering.ProfilingSampler beginCameraRendering2 = Profiling.Pipeline.beginCameraRendering;
											global::UnityEngine.Rendering.ProfilingScope profilingScope4 = default;
											flag7 = flag8;
											profilingScope4 = new global::UnityEngine.Rendering.ProfilingScope(null, beginCameraRendering2);
											try
											{
												global::UnityEngine.Rendering.RenderPipeline.BeginCameraRendering(context, camera2);
											}
											finally
											{
												flag7 = flag8;
												profilingScope4.Dispose();
												flag7 = flag8;
											}
											UpdateVolumeFramework(camera2, component3);
											CameraData cameraData5 = cameraData4;
											cameraData5.camera = camera2;
											cameraData5.baseCamera = baseCamera;
											CameraData cameraData6 = cameraData5;
											flag7 = flag8;
											InitializeAdditionalCameraData(camera2, component3, num == num5, ref cameraData6);
											flag7 = flag8;
											xRLayout.ReconfigurePass(cameraData6.xr, camera2);
											CameraData cameraData7 = cameraData6;
											cameraData7.stackLastCameraOutputToHDR = stackLastCameraOutputToHDR;
											cameraData7.stackAnyPostProcessingEnabled = flag3 && graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2;
											CameraData cameraData8 = cameraData7;
											flag7 = flag8;
											RenderSingleCamera(context, ref cameraData8);
											global::UnityEngine.Rendering.ProfilingSampler endCameraRendering2 = Profiling.Pipeline.endCameraRendering;
											profilingScope5 = default;
											flag7 = flag8;
											profilingScope5 = new global::UnityEngine.Rendering.ProfilingScope(null, endCameraRendering2);
											try
											{
												global::UnityEngine.Rendering.RenderPipeline.EndCameraRendering(context, camera2);
											}
											catch (global::System.Exception ex)
											{
												ex2 = ex;
												goto IL_0fe0;
											}
											ex2 = null;
											goto IL_0fe0;
										}
									}
									goto IL_1020;
									IL_0fe0:
									flag7 = flag8;
									profilingScope5.Dispose();
									if (ex2 != null)
									{
										flag7 = flag8;
										throw ex2;
									}
									IL_1020:
									if (num5 + 1 >= list.Count)
									{
										break;
									}
									num5++;
								}
							}
						}
						flag7 = flag8;
						flag7 = flag8;
						bool enabled = cameraData4.xr.enabled;
						flag7 = flag8;
					}
				}
				finally
				{
					enumerator.Dispose();
				}
				if (flag7)
				{
					global::UnityEngine.Rendering.CommandBuffer commandBuffer = global::UnityEngine.Rendering.CommandBufferPool.Get();
					global::UnityEngine.Experimental.Rendering.XRSystem.RenderMirrorView(commandBuffer, baseCamera);
					global::UnityEngine.Rendering.ScriptableRenderContext scriptableRenderContext = context;
					scriptableRenderContext.ExecuteCommandBuffer(commandBuffer);
					scriptableRenderContext.Submit();
					global::UnityEngine.Rendering.CommandBufferPool.Release(commandBuffer);
				}
				global::UnityEngine.Experimental.Rendering.XRSystem.EndLayout();
			}
		}

		private static void UpdateCameraData(ref CameraData baseCameraData, in global::UnityEngine.Experimental.Rendering.XRPass xr)
		{
			global::UnityEngine.Rect rect = baseCameraData.camera.rect;
			global::UnityEngine.Rect viewport = xr.GetViewport();
			baseCameraData.pixelRect = new global::UnityEngine.Rect(viewport.x + rect.x * viewport.width, viewport.y + rect.y * viewport.height, rect.width * viewport.width, rect.height * viewport.height);
			double num3;
			if (!(rect.width * viewport.width + (viewport.x + rect.x * viewport.width) >= 0f))
			{
				if ((((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) != global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width))) ? ((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) - global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width))) : (((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) == 0.0) ? ((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width))) : ((!((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) < 0.0)) ? 0.0 : -0.0))) == -0.5)
				{
					double num = -1.0;
					double num2 = global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width));
					num3 = (((((num2 != num2) ? 0L : ((!(num2 < 9.223372036854776E+18)) ? long.MaxValue : ((num2 > -9.223372036854776E+18) ? ((long)num2) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) + num) : global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)));
				}
				else
				{
					num3 = global::System.Math.Ceiling((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) + -0.5);
				}
			}
			else if ((((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) != global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width))) ? ((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) - global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width))) : (((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) == 0.0) ? ((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width))) : ((!((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) < 0.0)) ? 0.0 : -0.0))) == 0.5)
			{
				double num = 1.0;
				double num4 = global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width));
				num3 = (((((num4 != num4) ? 0L : ((!(num4 < 9.223372036854776E+18)) ? long.MaxValue : ((num4 > -9.223372036854776E+18) ? ((long)num4) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) + num) : global::System.Math.Truncate(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)));
			}
			else
			{
				num3 = global::System.Math.Floor((double)(rect.width * viewport.width + (viewport.x + rect.x * viewport.width)) + 0.5);
			}
			double num7;
			if (!(viewport.x + rect.x * viewport.width >= 0f))
			{
				if ((((double)(viewport.x + rect.x * viewport.width) != global::System.Math.Truncate(viewport.x + rect.x * viewport.width)) ? ((double)(viewport.x + rect.x * viewport.width) - global::System.Math.Truncate(viewport.x + rect.x * viewport.width)) : (((double)(viewport.x + rect.x * viewport.width) == 0.0) ? ((double)(viewport.x + rect.x * viewport.width)) : ((!((double)(viewport.x + rect.x * viewport.width) < 0.0)) ? 0.0 : -0.0))) == -0.5)
				{
					double num5 = -1.0;
					double num6 = global::System.Math.Truncate(viewport.x + rect.x * viewport.width);
					num7 = (((((num6 != num6) ? 0L : ((!(num6 < 9.223372036854776E+18)) ? long.MaxValue : ((num6 > -9.223372036854776E+18) ? ((long)num6) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(viewport.x + rect.x * viewport.width) + num5) : global::System.Math.Truncate(viewport.x + rect.x * viewport.width));
				}
				else
				{
					num7 = global::System.Math.Ceiling((double)(viewport.x + rect.x * viewport.width) + -0.5);
				}
			}
			else if ((((double)(viewport.x + rect.x * viewport.width) != global::System.Math.Truncate(viewport.x + rect.x * viewport.width)) ? ((double)(viewport.x + rect.x * viewport.width) - global::System.Math.Truncate(viewport.x + rect.x * viewport.width)) : (((double)(viewport.x + rect.x * viewport.width) == 0.0) ? ((double)(viewport.x + rect.x * viewport.width)) : ((!((double)(viewport.x + rect.x * viewport.width) < 0.0)) ? 0.0 : -0.0))) == 0.5)
			{
				double num5 = 1.0;
				double num8 = global::System.Math.Truncate(viewport.x + rect.x * viewport.width);
				num7 = (((((num8 != num8) ? 0L : ((!(num8 < 9.223372036854776E+18)) ? long.MaxValue : ((num8 > -9.223372036854776E+18) ? ((long)num8) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(viewport.x + rect.x * viewport.width) + num5) : global::System.Math.Truncate(viewport.x + rect.x * viewport.width));
			}
			else
			{
				num7 = global::System.Math.Floor((double)(viewport.x + rect.x * viewport.width) + 0.5);
			}
			int num9;
			if (num3 == double.PositiveInfinity)
			{
				num9 = int.MinValue;
			}
			else
			{
				double num10 = num3;
				num9 = ((num10 == num10) ? ((!(num10 < 2147483648.0)) ? int.MaxValue : ((num10 > -2147483648.0) ? ((int)num10) : int.MinValue)) : 0);
			}
			int num11 = num9;
			int num12;
			if (num7 == double.PositiveInfinity)
			{
				num12 = int.MinValue;
			}
			else
			{
				double num13 = num7;
				num12 = ((num13 == num13) ? ((!(num13 < 2147483648.0)) ? int.MaxValue : ((num13 > -2147483648.0) ? ((int)num13) : int.MinValue)) : 0);
			}
			baseCameraData.pixelWidth = num11 - num12;
			double num16;
			if (!(rect.height * viewport.height + (viewport.y + rect.y * viewport.height) >= 0f))
			{
				if ((((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) != global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height))) ? ((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) - global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height))) : (((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) == 0.0) ? ((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height))) : ((!((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) < 0.0)) ? 0.0 : -0.0))) == -0.5)
				{
					double num14 = -1.0;
					double num15 = global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height));
					num16 = (((((num15 != num15) ? 0L : ((!(num15 < 9.223372036854776E+18)) ? long.MaxValue : ((num15 > -9.223372036854776E+18) ? ((long)num15) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) + num14) : global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)));
				}
				else
				{
					num16 = global::System.Math.Ceiling((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) + -0.5);
				}
			}
			else if ((((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) != global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height))) ? ((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) - global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height))) : (((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) == 0.0) ? ((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height))) : ((!((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) < 0.0)) ? 0.0 : -0.0))) == 0.5)
			{
				double num14 = 1.0;
				double num17 = global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height));
				num16 = (((((num17 != num17) ? 0L : ((!(num17 < 9.223372036854776E+18)) ? long.MaxValue : ((num17 > -9.223372036854776E+18) ? ((long)num17) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) + num14) : global::System.Math.Truncate(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)));
			}
			else
			{
				num16 = global::System.Math.Floor((double)(rect.height * viewport.height + (viewport.y + rect.y * viewport.height)) + 0.5);
			}
			double num20;
			if (!(viewport.y + rect.y * viewport.height >= 0f))
			{
				if ((((double)(viewport.y + rect.y * viewport.height) != global::System.Math.Truncate(viewport.y + rect.y * viewport.height)) ? ((double)(viewport.y + rect.y * viewport.height) - global::System.Math.Truncate(viewport.y + rect.y * viewport.height)) : (((double)(viewport.y + rect.y * viewport.height) == 0.0) ? ((double)(viewport.y + rect.y * viewport.height)) : ((!((double)(viewport.y + rect.y * viewport.height) < 0.0)) ? 0.0 : -0.0))) == -0.5)
				{
					double num18 = -1.0;
					double num19 = global::System.Math.Truncate(viewport.y + rect.y * viewport.height);
					num20 = (((((num19 != num19) ? 0L : ((!(num19 < 9.223372036854776E+18)) ? long.MaxValue : ((num19 > -9.223372036854776E+18) ? ((long)num19) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(viewport.y + rect.y * viewport.height) + num18) : global::System.Math.Truncate(viewport.y + rect.y * viewport.height));
				}
				else
				{
					num20 = global::System.Math.Ceiling((double)(viewport.y + rect.y * viewport.height) + -0.5);
				}
			}
			else if ((((double)(viewport.y + rect.y * viewport.height) != global::System.Math.Truncate(viewport.y + rect.y * viewport.height)) ? ((double)(viewport.y + rect.y * viewport.height) - global::System.Math.Truncate(viewport.y + rect.y * viewport.height)) : (((double)(viewport.y + rect.y * viewport.height) == 0.0) ? ((double)(viewport.y + rect.y * viewport.height)) : ((!((double)(viewport.y + rect.y * viewport.height) < 0.0)) ? 0.0 : -0.0))) == 0.5)
			{
				double num18 = 1.0;
				double num21 = global::System.Math.Truncate(viewport.y + rect.y * viewport.height);
				num20 = (((((num21 != num21) ? 0L : ((!(num21 < 9.223372036854776E+18)) ? long.MaxValue : ((num21 > -9.223372036854776E+18) ? ((long)num21) : long.MinValue))) & 1L) != 0L) ? (global::System.Math.Truncate(viewport.y + rect.y * viewport.height) + num18) : global::System.Math.Truncate(viewport.y + rect.y * viewport.height));
			}
			else
			{
				num20 = global::System.Math.Floor((double)(viewport.y + rect.y * viewport.height) + 0.5);
			}
			int pixelWidth = baseCameraData.pixelWidth;
			int num22;
			if (num16 == double.PositiveInfinity)
			{
				num22 = int.MinValue;
			}
			else
			{
				double num23 = num16;
				num22 = ((num23 == num23) ? ((!(num23 < 2147483648.0)) ? int.MaxValue : ((num23 > -2147483648.0) ? ((int)num23) : int.MinValue)) : 0);
			}
			int num24 = num22;
			int num25;
			if (num20 == double.PositiveInfinity)
			{
				num25 = int.MinValue;
			}
			else
			{
				double num26 = num20;
				num25 = ((num26 == num26) ? ((!(num26 < 2147483648.0)) ? int.MaxValue : ((num26 > -2147483648.0) ? ((int)num26) : int.MinValue)) : 0);
			}
			baseCameraData.pixelHeight = num24 - num25;
			float num27 = pixelWidth;
			int num28;
			if (num16 == double.PositiveInfinity)
			{
				num28 = int.MinValue;
			}
			else
			{
				double num29 = num16;
				num28 = ((num29 == num29) ? ((!(num29 < 2147483648.0)) ? int.MaxValue : ((num29 > -2147483648.0) ? ((int)num29) : int.MinValue)) : 0);
			}
			int num30 = num28;
			int num31;
			if (num20 == double.PositiveInfinity)
			{
				num31 = int.MinValue;
			}
			else
			{
				double num32 = num20;
				num31 = ((num32 == num32) ? ((!(num32 < 2147483648.0)) ? int.MaxValue : ((num32 > -2147483648.0) ? ((int)num32) : int.MinValue)) : 0);
			}
			baseCameraData.aspectRatio = num27 / (float)(num30 - num31);
			global::UnityEngine.RenderTextureDescriptor cameraTargetDescriptor = baseCameraData.cameraTargetDescriptor;
			baseCameraData.cameraTargetDescriptor = xr.renderTargetDesc;
			if (baseCameraData.isHdrEnabled)
			{
				global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat = cameraTargetDescriptor.graphicsFormat;
				baseCameraData.cameraTargetDescriptor.graphicsFormat = graphicsFormat;
			}
			bool isDefaultViewport = baseCameraData.isDefaultViewport;
			baseCameraData.cameraTargetDescriptor.msaaSamples = cameraTargetDescriptor.msaaSamples;
			if (!isDefaultViewport)
			{
				int pixelWidth2 = baseCameraData.pixelWidth;
				int pixelHeight = baseCameraData.pixelHeight;
				baseCameraData.cameraTargetDescriptor.width = pixelWidth2;
				baseCameraData.cameraTargetDescriptor.height = pixelHeight;
			}
			baseCameraData.cameraTargetDescriptor.useDynamicScale = isDefaultViewport;
			sbyte b;
			if (viewport.x < 0f)
			{
				b = 0;
			}
			else if (viewport.x > 0f)
			{
				b = 0;
			}
			else if (viewport.y < 0f)
			{
				b = 0;
			}
			else if (viewport.y > 0f)
			{
				b = 0;
			}
			else
			{
				int width = xr.renderTargetDesc.width;
				if (global::System.Math.Abs(viewport.width) < (float)width)
				{
					b = 0;
				}
				else
				{
					int height = xr.renderTargetDesc.height;
					b = (sbyte)(byte)(((!(global::System.Math.Abs(viewport.height) < (float)height)) ? 1 : 0) & 1);
				}
			}
			baseCameraData.isDefaultViewport = (byte)(sbyte)((baseCameraData.isDefaultViewport ? 1u : 0u) & (uint)(byte)b) != 0;
		}

		private static void UpdateVolumeFramework(global::UnityEngine.Camera camera, UniversalAdditionalCameraData additionalCameraData)
		{
			global::UnityEngine.Rendering.ProfilingSampler sampler = global::UnityEngine.Rendering.ProfilingSampler.Get(URPProfileId.UpdateVolumeFramework);
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, sampler))
			{
				global::UnityEngine.CameraType cameraType = camera.cameraType;
				if (!((additionalCameraData != null && additionalCameraData.requiresVolumeFrameworkUpdate) | (cameraType == global::UnityEngine.CameraType.SceneView)) && (bool)additionalCameraData)
				{
					if (additionalCameraData.volumeStack == null)
					{
						camera.UpdateVolumeStack(additionalCameraData);
					}
					global::UnityEngine.Rendering.VolumeManager.instance.stack = additionalCameraData.volumeStack;
					return;
				}
				if ((bool)additionalCameraData && additionalCameraData.volumeStack != null)
				{
					((global::UnityEngine.Camera)null).DestroyVolumeStack(additionalCameraData);
				}
				camera.GetVolumeLayerMaskAndTrigger(additionalCameraData, out var layerMask, out var trigger);
				global::UnityEngine.Rendering.VolumeManager.instance.ResetMainStack();
				global::UnityEngine.Rendering.VolumeManager.instance.Update(trigger, layerMask);
			}
		}

		private static bool CheckPostProcessForDepth(ref CameraData cameraData)
		{
			if (cameraData.postProcessEnabled)
			{
				if (cameraData.antialiasing == AntialiasingMode.SubpixelMorphologicalAntiAliasing || cameraData.IsTemporalAAEnabled())
				{
					if (cameraData.renderType != CameraRenderType.Base)
					{
						return CheckPostProcessForDepth();
					}
					return true;
				}
				return CheckPostProcessForDepth();
			}
			return false;
		}

		private static bool CheckPostProcessForDepth()
		{
			global::UnityEngine.Rendering.VolumeStack stack = global::UnityEngine.Rendering.VolumeManager.instance.stack;
			if (stack.GetComponent<DepthOfField>().IsActive())
			{
				return true;
			}
			return stack.GetComponent<MotionBlur>().IsActive();
		}

		private static void SetSupportedRenderingFeatures(UniversalRenderPipelineAsset pipelineAsset)
		{
			global::UnityEngine.Rendering.SupportedRenderingFeatures.active.supportsHDR = pipelineAsset.supportsHDR;
		}

		private static void InitializeCameraData(global::UnityEngine.Camera camera, UniversalAdditionalCameraData additionalCameraData, bool resolveFinalTarget, out CameraData cameraData)
		{
			global::UnityEngine.Rendering.ProfilingSampler initializeCameraData = Profiling.Pipeline.initializeCameraData;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, initializeCameraData);
			cameraData = default;
			global::UnityEngine.RenderTextureDescriptor cameraTargetDescriptor;
			try
			{
				InitializeStackedCameraData(camera, additionalCameraData, ref cameraData);
				cameraData.camera = camera;
				int num;
				if (additionalCameraData is not null)
				{
					ScriptableRenderer scriptableRenderer = additionalCameraData.scriptableRenderer;
					num = ((scriptableRenderer != null && scriptableRenderer.supportedRenderingFeatures.msaa) ? 1 : 0);
				}
				else
				{
					num = 0;
				}
				int msaaSamples = ((((camera.allowMSAA ? (((asset.msaaSampleCount > 1) ? 1 : 0) & 1) : 0) & num) == 0) ? 1 : ((!(camera.targetTexture != null)) ? asset.msaaSampleCount : camera.targetTexture.antiAliasing));
				if ((num & (cameraData.xrRendering ? 1 : 0)) != 0 && camera.targetTexture == null)
				{
					msaaSamples = (int)global::UnityEngine.Experimental.Rendering.XRSystem.GetDisplayMSAASamples();
				}
				cameraTargetDescriptor = CreateRenderTextureDescriptor(needsAlpha: global::UnityEngine.Graphics.preserveFramebufferAlpha, requestHDRColorBufferPrecision: cameraData.hdrColorBufferPrecision = (asset ? asset.hdrColorBufferPrecision : HDRColorBufferPrecision._32Bits), camera: camera, renderScale: cameraData.renderScale, isHdrEnabled: cameraData.isHdrEnabled, msaaSamples: msaaSamples, requiresOpaqueTexture: false);
			}
			catch (global::System.Exception ex)
			{
				profilingScope.Dispose();
				if (ex == null)
				{
					return;
				}
				throw;
			}
			cameraData.cameraTargetDescriptor = cameraTargetDescriptor;
			profilingScope.Dispose();
		}

		private static void InitializeStackedCameraData(global::UnityEngine.Camera baseCamera, UniversalAdditionalCameraData baseAdditionalCameraData, ref CameraData cameraData)
		{
			global::UnityEngine.Rendering.ProfilingSampler initializeStackedCameraData = Profiling.Pipeline.initializeStackedCameraData;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, initializeStackedCameraData))
			{
				UniversalRenderPipelineAsset universalRenderPipelineAsset = asset;
				cameraData.targetTexture = baseCamera.targetTexture;
				cameraData.cameraType = baseCamera.cameraType;
				bool allowHDROutput;
				if (cameraData.isSceneViewCamera)
				{
					cameraData.volumeLayerMask = 1;
					cameraData.volumeTrigger = null;
					cameraData.isStopNaNEnabled = false;
					cameraData.isDitheringEnabled = false;
					cameraData.antialiasing = AntialiasingMode.None;
					cameraData.antialiasingQuality = AntialiasingQuality.High;
					cameraData.xrRendering = false;
					allowHDROutput = false;
				}
				else if (baseAdditionalCameraData != null)
				{
					cameraData.volumeLayerMask = baseAdditionalCameraData.volumeLayerMask;
					cameraData.volumeTrigger = ((!(baseAdditionalCameraData.volumeTrigger == null)) ? baseAdditionalCameraData.volumeTrigger : baseCamera.transform);
					bool flag = baseAdditionalCameraData.stopNaN;
					if (flag)
					{
						flag = global::UnityEngine.SystemInfo.graphicsShaderLevel > 34;
					}
					cameraData.isStopNaNEnabled = flag;
					cameraData.isDitheringEnabled = baseAdditionalCameraData.dithering;
					AntialiasingMode antialiasing = baseAdditionalCameraData.antialiasing;
					AntialiasingQuality antialiasingQuality = baseAdditionalCameraData.antialiasingQuality;
					cameraData.antialiasing = antialiasing;
					cameraData.antialiasingQuality = antialiasingQuality;
					bool flag2 = baseAdditionalCameraData.allowXRRendering;
					if (flag2)
					{
						flag2 = global::UnityEngine.Experimental.Rendering.XRSystem.displayActive;
					}
					cameraData.xrRendering = flag2;
					allowHDROutput = baseAdditionalCameraData.allowHDROutput;
				}
				else
				{
					cameraData.volumeLayerMask = 1;
					cameraData.volumeTrigger = null;
					cameraData.isStopNaNEnabled = false;
					cameraData.isDitheringEnabled = false;
					cameraData.antialiasing = AntialiasingMode.None;
					cameraData.antialiasingQuality = AntialiasingQuality.High;
					cameraData.xrRendering = global::UnityEngine.Experimental.Rendering.XRSystem.displayActive;
					allowHDROutput = true;
				}
				cameraData.allowHDROutput = allowHDROutput;
				if (baseCamera.allowHDR)
				{
					cameraData.isHdrEnabled = universalRenderPipelineAsset.supportsHDR;
				}
				else
				{
					cameraData.isHdrEnabled = false;
				}
				bool allowHDROutput2 = cameraData.allowHDROutput;
				cameraData.allowHDROutput = universalRenderPipelineAsset.supportsHDR & allowHDROutput2;
				global::UnityEngine.Rect rect = baseCamera.rect;
				cameraData.pixelRect = baseCamera.pixelRect;
				cameraData.pixelWidth = baseCamera.pixelWidth;
				int pixelHeight = baseCamera.pixelHeight;
				int pixelWidth = cameraData.pixelWidth;
				cameraData.pixelHeight = pixelHeight;
				cameraData.aspectRatio = (float)pixelWidth / (float)pixelHeight;
				CameraData referenceHolder = default;
				ref CameraData reference = ref referenceHolder;
				bool isDefaultViewport;
				if (rect.x != 0f)
				{
					float x = rect.x;
					float num = 0f;
					if (!(!(x >= num) & !(x <= num)))
					{
						reference = ref cameraData;
						isDefaultViewport = false;
						goto IL_0595;
					}
				}
				if (rect.y != 0f)
				{
					float y = rect.y;
					float num2 = 0f;
					if (!(!(y >= num2) & !(y <= num2)))
					{
						reference = ref cameraData;
						isDefaultViewport = false;
						goto IL_0595;
					}
				}
				isDefaultViewport = !(global::System.Math.Abs(rect.width) < 1f) && !(global::System.Math.Abs(rect.height) < 1f);
				reference = ref cameraData;
				IL_0595:
				reference.isDefaultViewport = isDefaultViewport;
				global::UnityEngine.CameraType cameraType = cameraData.cameraType;
				int num3 = cameraType switch
				{
					global::UnityEngine.CameraType.SceneView => 1, 
					global::UnityEngine.CameraType.Preview => 1, 
					_ => ((cameraType == global::UnityEngine.CameraType.Reflection) ? 1 : 0) & 1, 
				};
				float renderScale = universalRenderPipelineAsset.renderScale;
				int pixelWidth2 = cameraData.pixelWidth;
				cameraData.renderScale = (((num3 | (((global::System.Math.Abs(1f - renderScale) < 0.05f) ? 1 : 0) & 1)) != 0) ? 1f : renderScale);
				int pixelHeight2 = cameraData.pixelHeight;
				ImageUpscalingFilter imageUpscalingFilter = ResolveUpscalingFilterSelection(selection: universalRenderPipelineAsset.upscalingFilter, imageSize: new global::UnityEngine.Vector2
				{
					x = pixelWidth2,
					y = pixelHeight2
				}, renderScale: ((num3 | (((global::System.Math.Abs(1f - renderScale) < 0.05f) ? 1 : 0) & 1)) != 0) ? 1f : renderScale);
				float renderScale2 = cameraData.renderScale;
				cameraData.upscalingFilter = imageUpscalingFilter;
				if (renderScale2 > 1f)
				{
					cameraData.imageScalingMode = ImageScalingMode.Downscaling;
				}
				else if ((num3 != 0 || imageUpscalingFilter != ImageUpscalingFilter.FSR) && !(renderScale2 < 1f))
				{
					cameraData.imageScalingMode = ImageScalingMode.None;
				}
				else
				{
					cameraData.imageScalingMode = ImageScalingMode.Upscaling;
				}
				cameraData.fsrOverrideSharpness = universalRenderPipelineAsset.fsrOverrideSharpness;
				cameraData.fsrSharpness = universalRenderPipelineAsset.fsrSharpness;
				cameraData.xr = global::UnityEngine.Experimental.Rendering.XRSystem.emptyPass;
				global::UnityEngine.Experimental.Rendering.XRSystem.SetRenderScale(cameraData.renderScale);
				bool hasHiddenSurfaceRemovalOnGPU = global::UnityEngine.SystemInfo.hasHiddenSurfaceRemovalOnGPU;
				global::UnityEngine.Rendering.OpaqueSortMode opaqueSortMode = baseCamera.opaqueSortMode;
				cameraData.defaultOpaqueSortFlags = ((hasHiddenSurfaceRemovalOnGPU && opaqueSortMode == global::UnityEngine.Rendering.OpaqueSortMode.Default) ? (global::UnityEngine.Rendering.SortingCriteria.SortingLayer | global::UnityEngine.Rendering.SortingCriteria.RenderQueue | global::UnityEngine.Rendering.SortingCriteria.OptimizeStateChanges | global::UnityEngine.Rendering.SortingCriteria.CanvasOrder) : ((baseCamera.opaqueSortMode != global::UnityEngine.Rendering.OpaqueSortMode.NoDistanceSort) ? global::UnityEngine.Rendering.SortingCriteria.CommonOpaque : (global::UnityEngine.Rendering.SortingCriteria.SortingLayer | global::UnityEngine.Rendering.SortingCriteria.RenderQueue | global::UnityEngine.Rendering.SortingCriteria.OptimizeStateChanges | global::UnityEngine.Rendering.SortingCriteria.CanvasOrder)));
				cameraData.captureActions = global::UnityEngine.Rendering.CameraCaptureBridge.GetCaptureActions(baseCamera);
			}
		}

		private static void InitializeAdditionalCameraData(global::UnityEngine.Camera camera, UniversalAdditionalCameraData additionalCameraData, bool resolveFinalTarget, ref CameraData cameraData)
		{
			global::UnityEngine.Rendering.ProfilingSampler initializeAdditionalCameraData = Profiling.Pipeline.initializeAdditionalCameraData;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, initializeAdditionalCameraData);
			bool isHDROutputActive;
			try
			{
				UniversalRenderPipelineAsset universalRenderPipelineAsset = asset;
				int num = ((universalRenderPipelineAsset.supportsMainLightShadows || universalRenderPipelineAsset.supportsAdditionalLightShadows) ? 1 : 0);
				float shadowDistance = universalRenderPipelineAsset.shadowDistance;
				float farClipPlane = camera.farClipPlane;
				cameraData.maxShadowDistance = ((!(shadowDistance < farClipPlane)) ? farClipPlane : shadowDistance);
				float maxShadowDistance;
				if (num == 0)
				{
					maxShadowDistance = 0f;
				}
				else
				{
					float nearClipPlane = camera.nearClipPlane;
					maxShadowDistance = ((((!(shadowDistance < farClipPlane)) ? farClipPlane : shadowDistance) >= nearClipPlane) ? cameraData.maxShadowDistance : 0f);
				}
				cameraData.maxShadowDistance = maxShadowDistance;
				bool isSceneViewCamera = cameraData.isSceneViewCamera;
				global::UnityEngine.Vector2 vector;
				float z;
				float w;
				if (isSceneViewCamera)
				{
					cameraData.renderType = CameraRenderType.Base;
					cameraData.clearDepth = true;
					cameraData.postProcessEnabled = global::UnityEngine.Rendering.CoreUtils.ArePostProcessesEnabled(camera);
					cameraData.requiresDepthTexture = universalRenderPipelineAsset.supportsCameraDepthTexture;
					cameraData.requiresOpaqueTexture = universalRenderPipelineAsset.supportsCameraOpaqueTexture;
					cameraData.renderer = asset.scriptableRenderer;
					cameraData.useScreenCoordOverride = false;
					float width = ((global::UnityEngine.Rect)cameraData.pixelRect).width;
					float height = ((global::UnityEngine.Rect)cameraData.pixelRect).height;
					cameraData.screenSizeOverride = new global::UnityEngine.Vector4
					{
						x = width,
						y = height
					};
					vector = global::UnityEngine.Vector2.one;
					z = 0f;
					w = 0f;
				}
				else if (additionalCameraData != null)
				{
					cameraData.clearDepth = (cameraData.renderType = additionalCameraData.renderType) == CameraRenderType.Base || additionalCameraData.clearDepth;
					cameraData.postProcessEnabled = additionalCameraData.renderPostProcessing;
					cameraData.maxShadowDistance = ((!additionalCameraData.renderShadows) ? 0f : cameraData.maxShadowDistance);
					cameraData.requiresDepthTexture = additionalCameraData.requiresDepthTexture;
					cameraData.requiresOpaqueTexture = additionalCameraData.requiresColorTexture;
					cameraData.renderer = additionalCameraData.scriptableRenderer;
					cameraData.useScreenCoordOverride = additionalCameraData.useScreenCoordOverride;
					cameraData.screenSizeOverride = additionalCameraData.screenSizeOverride;
					z = additionalCameraData.screenCoordScaleBias.z;
					w = additionalCameraData.screenCoordScaleBias.w;
					float x = additionalCameraData.screenCoordScaleBias.x;
					float y = additionalCameraData.screenCoordScaleBias.y;
					vector = new global::UnityEngine.Vector2
					{
						x = x,
						y = y
					};
				}
				else
				{
					cameraData.renderType = CameraRenderType.Base;
					cameraData.clearDepth = true;
					cameraData.postProcessEnabled = false;
					cameraData.requiresDepthTexture = universalRenderPipelineAsset.supportsCameraDepthTexture;
					cameraData.requiresOpaqueTexture = universalRenderPipelineAsset.supportsCameraOpaqueTexture;
					cameraData.renderer = asset.scriptableRenderer;
					cameraData.useScreenCoordOverride = false;
					float width2 = ((global::UnityEngine.Rect)cameraData.pixelRect).width;
					float height2 = ((global::UnityEngine.Rect)cameraData.pixelRect).height;
					cameraData.screenSizeOverride = new global::UnityEngine.Vector4
					{
						x = width2,
						y = height2
					};
					vector = global::UnityEngine.Vector2.one;
					z = 0f;
					w = 0f;
				}
				bool postProcessEnabled = cameraData.postProcessEnabled;
				cameraData.screenCoordScaleBias = new global::UnityEngine.Vector4
				{
					x = vector.x,
					y = vector.y,
					z = z,
					w = w
				};
				global::UnityEngine.Rendering.GraphicsDeviceType graphicsDeviceType = global::UnityEngine.SystemInfo.graphicsDeviceType;
				bool requiresDepthTexture = cameraData.requiresDepthTexture;
				cameraData.postProcessEnabled = postProcessEnabled && graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2;
				cameraData.requiresDepthTexture = requiresDepthTexture | isSceneViewCamera;
				bool postProcessingRequiresDepthTexture = CheckPostProcessForDepth(ref cameraData);
				CameraRenderType renderType = cameraData.renderType;
				cameraData.postProcessingRequiresDepthTexture = postProcessingRequiresDepthTexture;
				cameraData.resolveFinalTarget = resolveFinalTarget;
				if (renderType == CameraRenderType.Overlay)
				{
					cameraData.requiresOpaqueTexture = false;
				}
				if (additionalCameraData != null)
				{
					UpdateTemporalAAData(ref cameraData, additionalCameraData);
				}
				global::UnityEngine.Matrix4x4 projectionMatrix = camera.projectionMatrix;
				float m;
				if (renderType != CameraRenderType.Overlay)
				{
					m = projectionMatrix.m00;
				}
				else if (camera.orthographic)
				{
					m = projectionMatrix.m00;
				}
				else
				{
					float x2 = ((global::UnityEngine.Rect)cameraData.pixelRect).x;
					float y2 = ((global::UnityEngine.Rect)cameraData.pixelRect).y;
					float width3 = ((global::UnityEngine.Rect)cameraData.pixelRect).width;
					float height3 = ((global::UnityEngine.Rect)cameraData.pixelRect).height;
					global::UnityEngine.Rect pixelRect = camera.pixelRect;
					if (x2 == pixelRect.x && height3 == pixelRect.height && y2 == pixelRect.y && width3 == pixelRect.width)
					{
						m = projectionMatrix.m00;
					}
					else
					{
						global::UnityEngine.Matrix4x4 projectionMatrix2 = camera.projectionMatrix;
						float aspect = camera.aspect;
						float aspectRatio = cameraData.aspectRatio;
						m = projectionMatrix2.m00 * aspect / aspectRatio;
					}
				}
				ApplyTaaRenderingDebugOverrides(ref cameraData.taaSettings);
				cameraData.SetViewProjectionAndJitterMatrix(jitterMatrix: TemporalAA.CalculateJitterMatrix(ref cameraData), viewMatrix: camera.worldToCameraMatrix, projectionMatrix: new global::UnityEngine.Matrix4x4
				{
					m00 = m,
					m10 = projectionMatrix.m10,
					m20 = projectionMatrix.m20,
					m30 = projectionMatrix.m30,
					m01 = projectionMatrix.m01,
					m11 = projectionMatrix.m11,
					m21 = projectionMatrix.m21,
					m31 = projectionMatrix.m31,
					m02 = projectionMatrix.m02,
					m12 = projectionMatrix.m12,
					m22 = projectionMatrix.m22,
					m32 = projectionMatrix.m32,
					m03 = projectionMatrix.m03,
					m13 = projectionMatrix.m13,
					m23 = projectionMatrix.m23,
					m33 = projectionMatrix.m33
				});
				cameraData.worldSpaceCameraPos = camera.transform.position;
				global::UnityEngine.Color backgroundColor = global::UnityEngine.Rendering.CoreUtils.ConvertSRGBToActiveColorSpace(camera.backgroundColor);
				bool postProcessEnabled2 = cameraData.postProcessEnabled;
				cameraData.backgroundColor = backgroundColor;
				cameraData.stackAnyPostProcessingEnabled = postProcessEnabled2;
				isHDROutputActive = cameraData.isHDROutputActive;
			}
			catch (global::System.Exception ex)
			{
				profilingScope.Dispose();
				if (ex == null)
				{
					return;
				}
				throw;
			}
			cameraData.stackLastCameraOutputToHDR = isHDROutputActive;
			profilingScope.Dispose();
		}

		private unsafe static void InitializeRenderingData(UniversalRenderPipelineAsset settings, ref CameraData cameraData, ref global::UnityEngine.Rendering.CullingResults cullResults, global::UnityEngine.Rendering.CommandBuffer cmd, out RenderingData renderingData)
		{
			renderingData = default;
			global::UnityEngine.Rendering.ProfilingSampler initializeRenderingData = Profiling.Pipeline.initializeRenderingData;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, initializeRenderingData))
			{
				ScriptableRenderer renderer = cameraData.renderer;
				bool isForwardPlus;
				int num2;
				if (renderer != null && renderer is UniversalRenderer)
				{
					RenderingMode renderingModeActual = (renderer as UniversalRenderer).renderingModeActual;
					uint num = ((renderingModeActual == RenderingMode.ForwardPlus) ? 1u : 0u) & 1u;
					isForwardPlus = renderingModeActual == RenderingMode.ForwardPlus;
					num2 = (int)num;
				}
				else
				{
					num2 = 0;
					isForwardPlus = false;
				}
				global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.VisibleLight> visibleLights = cullResults.visibleLights;
				int mainLightIndex = GetMainLightIndex(settings, visibleLights);
				bool mainLightCastShadows;
				bool flag;
				if (cameraData.maxShadowDistance > 0f)
				{
					int num3 = ((mainLightIndex != -1) ? ((((global::UnityEngine.Rendering.VisibleLight)(*(global::UnityEngine.Rendering.VisibleLight*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(visibleLights) + mainLightIndex * (uint)sizeof(global::UnityEngine.Rendering.VisibleLight)))).light != null) ? (((((global::UnityEngine.Rendering.VisibleLight)(*(global::UnityEngine.Rendering.VisibleLight*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(visibleLights) + mainLightIndex * (uint)sizeof(global::UnityEngine.Rendering.VisibleLight)))).light.shadows != global::UnityEngine.LightShadows.None) ? 1 : 0) & 1) : 0) : 0);
					if (settings.supportsAdditionalLightShadows)
					{
						if ((num2 | (((settings.additionalLightsRenderingMode == LightRenderingMode.PerPixel) ? 1 : 0) & 1)) == 0)
						{
							mainLightCastShadows = num3 != 0;
							flag = false;
						}
						else if (visibleLights.Length < 1)
						{
							mainLightCastShadows = num3 != 0;
							flag = false;
						}
						else
						{
							int num4 = 0;
							while (true)
							{
								if (mainLightIndex != num4)
								{
									ref global::UnityEngine.Rendering.VisibleLight reference = ref visibleLights.UnsafeElementAtMutable(num4);
									global::UnityEngine.Light light = reference.light;
									if ((reference.lightType == global::UnityEngine.LightType.Spot || reference.lightType == global::UnityEngine.LightType.Point) && light != null && light.shadows != global::UnityEngine.LightShadows.None)
									{
										mainLightCastShadows = num3 != 0;
										flag = true;
										break;
									}
								}
								if (visibleLights.Length != num4 + 1)
								{
									num4++;
									continue;
								}
								mainLightCastShadows = num3 != 0;
								flag = false;
								break;
							}
						}
					}
					else
					{
						mainLightCastShadows = num3 != 0;
						flag = false;
					}
				}
				else
				{
					flag = false;
					mainLightCastShadows = false;
				}
				renderingData.cullResults = cullResults;
				renderingData.cameraData = cameraData;
				InitializeLightData(settings, visibleLights, mainLightIndex, out renderingData.lightData);
				InitializeShadowData(settings, visibleLights, mainLightCastShadows, flag && ((renderingData.lightData.shadeAdditionalLightsPerVertex ? 1 : 0) ^ 1) != 0, isForwardPlus, out renderingData.shadowData);
				InitializePostProcessingData(settings, cameraData.stackLastCameraOutputToHDR, out renderingData.postProcessingData);
				bool supportsDynamicBatching = settings.supportsDynamicBatching;
				int additionalLightsCount = renderingData.lightData.additionalLightsCount;
				renderingData.supportsDynamicBatching = supportsDynamicBatching;
				renderingData.perObjectData = GetPerObjectLightFlags(additionalLightsCount, isForwardPlus);
				renderingData.postProcessingEnabled = cameraData.stackAnyPostProcessingEnabled;
				renderingData.commandBuffer = cmd;
				CheckAndApplyDebugSettings(ref renderingData);
			}
		}

		private static void InitializeShadowData(UniversalRenderPipelineAsset settings, global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.VisibleLight> visibleLights, bool mainLightCastShadows, bool additionalLightsCastShadows, bool isForwardPlus, out ShadowData shadowData)
		{
			shadowData = default;
			global::UnityEngine.Rendering.ProfilingSampler initializeShadowData = Profiling.Pipeline.initializeShadowData;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, initializeShadowData);
			bool supportsShadows;
			try
			{
				m_ShadowBiasData.Clear();
				m_ShadowResolutionData.Clear();
				if (visibleLights.Length >= 1)
				{
					int num = 0;
					while (true)
					{
						global::UnityEngine.Light light = visibleLights.UnsafeElementAtMutable(num).light;
						UniversalAdditionalLightData universalAdditionalLightData;
						if (!(light != null))
						{
							universalAdditionalLightData = null;
						}
						else
						{
							bool flag = light.gameObject.TryGetComponent<UniversalAdditionalLightData>(out var component);
							universalAdditionalLightData = component;
						}
						if ((bool)universalAdditionalLightData && !universalAdditionalLightData.usePipelineSettings)
						{
							global::System.Collections.Generic.List<global::UnityEngine.Vector4> shadowBiasData = m_ShadowBiasData;
							float shadowBias = light.shadowBias;
							float shadowNormalBias = light.shadowNormalBias;
							shadowBiasData.Add(new global::UnityEngine.Vector4
							{
								x = shadowBias,
								y = shadowNormalBias
							});
						}
						else
						{
							global::System.Collections.Generic.List<global::UnityEngine.Vector4> shadowBiasData2 = m_ShadowBiasData;
							float shadowDepthBias = settings.shadowDepthBias;
							float shadowNormalBias2 = settings.shadowNormalBias;
							shadowBiasData2.Add(new global::UnityEngine.Vector4
							{
								x = shadowDepthBias,
								y = shadowNormalBias2
							});
						}
						if ((bool)universalAdditionalLightData && universalAdditionalLightData.additionalLightsShadowResolutionTier == UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierCustom)
						{
							m_ShadowResolutionData.Add((int)light.shadowResolution);
						}
						else if ((bool)universalAdditionalLightData && universalAdditionalLightData.additionalLightsShadowResolutionTier != UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierCustom)
						{
							int additionalLightsShadowResolutionTier = universalAdditionalLightData.additionalLightsShadowResolutionTier;
							int additionalLightsShadowResolutionTierHigh = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierHigh;
							int additionalLightsShadowResolutionTierLow = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
							m_ShadowResolutionData.Add(settings.GetAdditionalLightsShadowResolution((additionalLightsShadowResolutionTier < additionalLightsShadowResolutionTierLow) ? additionalLightsShadowResolutionTierLow : ((additionalLightsShadowResolutionTier <= additionalLightsShadowResolutionTierHigh) ? additionalLightsShadowResolutionTier : additionalLightsShadowResolutionTierHigh)));
						}
						else
						{
							m_ShadowResolutionData.Add(settings.GetAdditionalLightsShadowResolution(UniversalAdditionalLightData.AdditionalLightsShadowDefaultResolutionTier));
						}
						if (visibleLights.Length == num + 1)
						{
							break;
						}
						num++;
					}
				}
				shadowData.bias = m_ShadowBiasData;
				shadowData.resolution = m_ShadowResolutionData;
				bool flag2 = settings.supportsMainLightShadows;
				if (flag2)
				{
					flag2 = settings.mainLightRenderingMode == LightRenderingMode.PerPixel;
				}
				shadowData.mainLightShadowsEnabled = flag2;
				bool flag3 = global::UnityEngine.SystemInfo.supportsShadows && shadowData.mainLightShadowsEnabled;
				shadowData.requiresScreenSpaceShadowResolve = false;
				shadowData.supportsMainLightShadows = mainLightCastShadows && flag3;
				float x;
				float y;
				float z;
				if (global::UnityEngine.SystemInfo.graphicsDeviceType == global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2)
				{
					shadowData.mainLightShadowCascadesCount = 1;
					shadowData.mainLightShadowmapHeight = (shadowData.mainLightShadowmapWidth = (int)settings.MainLightShadowmapResolution);
					x = 1f;
					y = 0f;
					z = 0f;
				}
				else
				{
					int num2 = (shadowData.mainLightShadowCascadesCount = settings.shadowCascadeCount);
					shadowData.mainLightShadowmapHeight = (shadowData.mainLightShadowmapWidth = (int)settings.MainLightShadowmapResolution);
					switch (num2)
					{
					case 2:
						x = settings.cascade2Split;
						y = 1f;
						z = 0f;
						break;
					default:
						x = settings.cascade4Split.x;
						y = settings.cascade4Split.y;
						z = settings.cascade4Split.z;
						break;
					case 3:
						x = settings.cascade3Split.x;
						y = settings.cascade3Split.y;
						z = 0f;
						break;
					case 1:
						x = 1f;
						y = 0f;
						z = 0f;
						break;
					}
				}
				shadowData.mainLightShadowCascadesSplit = new global::UnityEngine.Vector3
				{
					x = x,
					y = y,
					z = z
				};
				shadowData.mainLightShadowCascadeBorder = settings.cascadeBorder;
				bool flag4 = settings.supportsAdditionalLightShadows;
				if (flag4)
				{
					flag4 = settings.additionalLightsRenderingMode == LightRenderingMode.PerPixel || isForwardPlus;
				}
				shadowData.additionalLightShadowsEnabled = flag4;
				supportsShadows = global::UnityEngine.SystemInfo.supportsShadows;
			}
			catch (global::System.Exception ex)
			{
				profilingScope.Dispose();
				if (ex == null)
				{
					return;
				}
				throw;
			}
			bool flag5 = supportsShadows && shadowData.additionalLightShadowsEnabled;
			shadowData.supportsAdditionalLightShadows = additionalLightsCastShadows && flag5;
			shadowData.additionalLightsShadowmapHeight = (shadowData.additionalLightsShadowmapWidth = settings.additionalLightsShadowmapResolution);
			shadowData.supportsSoftShadows = settings.supportsSoftShadows && (shadowData.supportsMainLightShadows | (additionalLightsCastShadows && flag5));
			shadowData.shadowmapDepthBufferBits = 16;
			shadowData.isKeywordAdditionalLightShadowsEnabled = false;
			shadowData.isKeywordSoftShadowsEnabled = false;
			profilingScope.Dispose();
		}

		private static void InitializePostProcessingData(UniversalRenderPipelineAsset settings, bool isHDROutputActive, out PostProcessingData postProcessingData)
		{
			postProcessingData = default;
			bool supportsHDR = settings.supportsHDR;
			ColorGradingMode colorGradingMode = (supportsHDR ? settings.colorGradingMode : (supportsHDR ? ColorGradingMode.HighDynamicRange : ColorGradingMode.LowDynamicRange));
			postProcessingData.gradingMode = (isHDROutputActive ? ColorGradingMode.HighDynamicRange : colorGradingMode);
			postProcessingData.lutSize = settings.colorGradingLutSize;
			postProcessingData.useFastSRGBLinearConversion = settings.useFastSRGBLinearConversion;
			postProcessingData.supportDataDrivenLensFlare = settings.supportDataDrivenLensFlare;
		}

		private static void InitializeLightData(UniversalRenderPipelineAsset settings, global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.VisibleLight> visibleLights, int mainLightIndex, out LightData lightData)
		{
			lightData = default;
			global::UnityEngine.Rendering.ProfilingSampler initializeLightData = Profiling.Pipeline.initializeLightData;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, initializeLightData);
			bool flag;
			try
			{
				global::UnityEngine.Rendering.GraphicsDeviceType graphicsDeviceType = global::UnityEngine.SystemInfo.graphicsDeviceType;
				int val = maxVisibleAdditionalLights;
				lightData.mainLightIndex = mainLightIndex;
				LightRenderingMode additionalLightsRenderingMode = settings.additionalLightsRenderingMode;
				if (additionalLightsRenderingMode != LightRenderingMode.Disabled)
				{
					lightData.additionalLightsCount = global::System.Math.Min(visibleLights.Length - (((mainLightIndex != -1) ? 1 : 0) & 1), val);
					lightData.maxPerObjectAdditionalLightsCount = global::System.Math.Min(settings.maxAdditionalLightsCount, (graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2) ? 8 : 4);
					additionalLightsRenderingMode = settings.additionalLightsRenderingMode;
				}
				else
				{
					lightData.additionalLightsCount = 0;
					lightData.maxPerObjectAdditionalLightsCount = 0;
				}
				lightData.supportsAdditionalLights = additionalLightsRenderingMode != LightRenderingMode.Disabled;
				lightData.shadeAdditionalLightsPerVertex = additionalLightsRenderingMode == LightRenderingMode.PerVertex;
				lightData.visibleLights = visibleLights;
				lightData.supportsMixedLighting = settings.supportsMixedLighting;
				lightData.reflectionProbeBlending = settings.reflectionProbeBlending;
				lightData.reflectionProbeBoxProjection = settings.reflectionProbeBoxProjection;
				flag = RenderingUtils.SupportsLightLayers(global::UnityEngine.SystemInfo.graphicsDeviceType);
			}
			catch (global::System.Exception ex)
			{
				profilingScope.Dispose();
				if (ex == null)
				{
					return;
				}
				throw;
			}
			lightData.supportsLightLayers = flag && settings.supportsLightLayers;
			profilingScope.Dispose();
		}

		private static void ApplyTaaRenderingDebugOverrides(ref TemporalAA.Settings taaSettings)
		{
			switch (global::UnityEngine.Rendering.DebugDisplaySettings<global::UnityEngine.Rendering.Universal.UniversalRenderPipelineDebugDisplaySettings>.Instance.renderingSettings.taaDebugMode)
			{
			case DebugDisplaySettingsRendering.TaaDebugMode.ShowClampedHistory:
				taaSettings.frameInfluence = 0f;
				break;
			case DebugDisplaySettingsRendering.TaaDebugMode.ShowRawFrameNoJitter:
				taaSettings.frameInfluence = 1f;
				taaSettings.jitterScale = 0f;
				break;
			case DebugDisplaySettingsRendering.TaaDebugMode.ShowRawFrame:
				taaSettings.frameInfluence = 1f;
				break;
			}
		}

		private static void UpdateTemporalAAData(ref CameraData cameraData, UniversalAdditionalCameraData additionalCameraData)
		{
			cameraData.taaPersistentData = additionalCameraData.taaPersistentData;
			cameraData.taaPersistentData.Init(((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).width, ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).height, ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).volumeDepth, cameraData.cameraTargetDescriptor.graphicsFormat, texDim: ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).dimension, vrUsage: ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).vrUsage);
			cameraData.taaSettings = additionalCameraData.m_TaaSettings;
			int resetHistoryFrames = additionalCameraData.m_TaaSettings.resetHistoryFrames;
			additionalCameraData.m_TaaSettings.resetHistoryFrames = resetHistoryFrames - (((resetHistoryFrames > 0) ? 1 : 0) & 1);
		}

		private static void UpdateTemporalAATargets(ref CameraData cameraData)
		{
			if (cameraData.IsTemporalAAEnabled())
			{
				bool flag = cameraData.xr.enabled && !cameraData.xr.singlePassEnabled;
				if (cameraData.taaPersistentData.AllocateTargets(flag))
				{
					int resetHistoryFrames = cameraData.taaSettings.resetHistoryFrames;
					cameraData.taaSettings.resetHistoryFrames = resetHistoryFrames + ((!flag) ? 1 : 2);
				}
			}
			else
			{
				cameraData.taaPersistentData.DeallocateTargets();
			}
		}

		private static void UpdateCameraStereoMatrices(global::UnityEngine.Camera camera, global::UnityEngine.Experimental.Rendering.XRPass xr)
		{
			if (!xr.enabled)
			{
				return;
			}
			if (xr.singlePassEnabled)
			{
				if (xr.viewCount < 1)
				{
					return;
				}
				int num = 0;
				while (true)
				{
					camera.SetStereoProjectionMatrix((global::UnityEngine.Camera.StereoscopicEye)num, xr.GetProjMatrix(num));
					camera.SetStereoViewMatrix((global::UnityEngine.Camera.StereoscopicEye)num, xr.GetViewMatrix(num));
					int viewCount = xr.viewCount;
					if (num + 1 >= ((viewCount >= 2) ? 2 : viewCount))
					{
						break;
					}
					num++;
				}
			}
			else
			{
				camera.SetStereoProjectionMatrix((global::UnityEngine.Camera.StereoscopicEye)xr.multipassId, xr.GetProjMatrix());
				camera.SetStereoViewMatrix((global::UnityEngine.Camera.StereoscopicEye)xr.multipassId, xr.GetViewMatrix());
			}
		}

		private static global::UnityEngine.Rendering.PerObjectData GetPerObjectLightFlags(int additionalLightsCount, bool isForwardPlus)
		{
			global::UnityEngine.Rendering.ProfilingSampler getPerObjectLightFlags = Profiling.Pipeline.getPerObjectLightFlags;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, getPerObjectLightFlags);
			int result;
			if (additionalLightsCount < 1)
			{
				result = ((!isForwardPlus) ? 1307 : 1289);
			}
			else
			{
				if (!isForwardPlus)
				{
					try
					{
						result = ((!RenderingUtils.useStructuredBuffer) ? (((!isForwardPlus) ? 27 : 9) | 0x540) : ((!isForwardPlus) ? 1307 : 1289));
					}
					finally
					{
						profilingScope.Dispose();
					}
					return (global::UnityEngine.Rendering.PerObjectData)result;
				}
				result = ((!isForwardPlus) ? 1307 : 1289);
			}
			profilingScope.Dispose();
			return (global::UnityEngine.Rendering.PerObjectData)result;
		}

		private static int GetMainLightIndex(UniversalRenderPipelineAsset settings, global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.VisibleLight> visibleLights)
		{
			global::UnityEngine.Rendering.ProfilingSampler getMainLightIndex = Profiling.Pipeline.getMainLightIndex;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, getMainLightIndex);
			int result;
			if (visibleLights.Length != 0)
			{
				try
				{
					if (settings.mainLightRenderingMode != LightRenderingMode.PerPixel)
					{
						result = -1;
					}
					else
					{
						global::UnityEngine.Light sun = global::UnityEngine.RenderSettings.sun;
						if (visibleLights.Length < 1)
						{
							result = -1;
						}
						else
						{
							int num = 0;
							float num2 = 0f;
							result = -1;
							while (true)
							{
								ref global::UnityEngine.Rendering.VisibleLight reference = ref visibleLights.UnsafeElementAtMutable(num);
								global::UnityEngine.Light light = reference.light;
								if (light == null)
								{
									break;
								}
								if (reference.lightType == global::UnityEngine.LightType.Directional)
								{
									if (light == sun)
									{
										result = num;
										break;
									}
									if (light.intensity > num2)
									{
										num2 = light.intensity;
										result = num;
									}
								}
								if (visibleLights.Length == num + 1)
								{
									break;
								}
								num++;
							}
						}
					}
				}
				finally
				{
					profilingScope.Dispose();
				}
			}
			else
			{
				result = -1;
				profilingScope.Dispose();
			}
			return result;
		}

		private static void SetupPerFrameShaderConstants()
		{
			global::UnityEngine.Rendering.ProfilingSampler setupPerFrameShaderConstants = Profiling.Pipeline.setupPerFrameShaderConstants;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, setupPerFrameShaderConstants);
			int rendererColor = ShaderPropertyId.rendererColor;
			try
			{
				global::UnityEngine.Shader.SetGlobalColor(rendererColor, new global::UnityEngine.Color
				{
					r = 1f,
					g = 1f,
					b = 1f,
					a = 1f
				});
				if (asset.lodCrossFadeDitheringType != LODCrossFadeDitheringType.BayerMatrix)
				{
					if (asset.lodCrossFadeDitheringType == LODCrossFadeDitheringType.BlueNoise)
					{
						global::UnityEngine.Shader.SetGlobalFloat(ShaderPropertyId.ditheringTextureInvSize, 1f / (float)asset.textures.blueNoise64LTex.width);
						global::UnityEngine.Shader.SetGlobalTexture(ShaderPropertyId.ditheringTexture, asset.textures.blueNoise64LTex);
					}
				}
				else
				{
					global::UnityEngine.Shader.SetGlobalFloat(ShaderPropertyId.ditheringTextureInvSize, 1f / (float)asset.textures.bayerMatrixTex.width);
					global::UnityEngine.Shader.SetGlobalTexture(ShaderPropertyId.ditheringTexture, asset.textures.bayerMatrixTex);
				}
			}
			finally
			{
				profilingScope.Dispose();
			}
		}

		private static void SetupPerCameraShaderConstants(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			global::UnityEngine.Rendering.ProfilingSampler setupPerCameraShaderConstants = Profiling.Pipeline.setupPerCameraShaderConstants;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, setupPerCameraShaderConstants))
			{
				global::UnityEngine.Rendering.SphericalHarmonicsL2 ambientProbe = global::UnityEngine.RenderSettings.ambientProbe;
				float num = ambientProbe[0, 0];
				float num2 = ambientProbe[1, 0];
				float num3 = ambientProbe[2, 0];
				float reflectionIntensity = global::UnityEngine.RenderSettings.reflectionIntensity;
				global::UnityEngine.Color color = global::UnityEngine.Rendering.CoreUtils.ConvertLinearToActiveColorSpace(new global::UnityEngine.Color
				{
					r = num * reflectionIntensity,
					g = num2 * reflectionIntensity,
					b = num3 * reflectionIntensity,
					a = reflectionIntensity
				});
				cmd.SetGlobalVector(ShaderPropertyId.glossyEnvironmentColor, new global::UnityEngine.Vector4
				{
					x = color.r,
					y = color.g,
					z = color.b,
					w = color.a
				});
				cmd.SetGlobalTexture(ShaderPropertyId.glossyEnvironmentCubeMap, global::UnityEngine.ReflectionProbe.defaultTexture);
				cmd.SetGlobalVector(ShaderPropertyId.glossyEnvironmentCubeMapHDR, global::UnityEngine.ReflectionProbe.defaultTextureHDRDecodeValues);
				int ambientSkyColor = ShaderPropertyId.ambientSkyColor;
				global::UnityEngine.Color color2 = global::UnityEngine.Rendering.CoreUtils.ConvertSRGBToActiveColorSpace(global::UnityEngine.RenderSettings.ambientSkyColor);
				cmd.SetGlobalVector(ambientSkyColor, new global::UnityEngine.Vector4
				{
					x = color2.r,
					y = color2.g,
					z = color2.b,
					w = color2.a
				});
				int ambientEquatorColor = ShaderPropertyId.ambientEquatorColor;
				global::UnityEngine.Color color3 = global::UnityEngine.Rendering.CoreUtils.ConvertSRGBToActiveColorSpace(global::UnityEngine.RenderSettings.ambientEquatorColor);
				cmd.SetGlobalVector(ambientEquatorColor, new global::UnityEngine.Vector4
				{
					x = color3.r,
					y = color3.g,
					z = color3.b,
					w = color3.a
				});
				int ambientGroundColor = ShaderPropertyId.ambientGroundColor;
				global::UnityEngine.Color color4 = global::UnityEngine.Rendering.CoreUtils.ConvertSRGBToActiveColorSpace(global::UnityEngine.RenderSettings.ambientGroundColor);
				cmd.SetGlobalVector(ambientGroundColor, new global::UnityEngine.Vector4
				{
					x = color4.r,
					y = color4.g,
					z = color4.b,
					w = color4.a
				});
				int subtractiveShadowColor = ShaderPropertyId.subtractiveShadowColor;
				global::UnityEngine.Color color5 = global::UnityEngine.Rendering.CoreUtils.ConvertSRGBToActiveColorSpace(global::UnityEngine.RenderSettings.subtractiveShadowColor);
				cmd.SetGlobalVector(subtractiveShadowColor, new global::UnityEngine.Vector4
				{
					x = color5.r,
					y = color5.g,
					z = color5.b,
					w = color5.a
				});
			}
		}

		private static void CheckAndApplyDebugSettings(ref RenderingData renderingData)
		{
			UniversalRenderPipelineDebugDisplaySettings instance = global::UnityEngine.Rendering.DebugDisplaySettings<global::UnityEngine.Rendering.Universal.UniversalRenderPipelineDebugDisplaySettings>.Instance;
			if (instance.AreAnySettingsActive && !renderingData.cameraData.isPreviewCamera)
			{
				DebugDisplaySettingsRendering renderingSettings = instance.renderingSettings;
				bool enableMsaa = renderingSettings.enableMsaa;
				int msaaSamples = ((global::UnityEngine.RenderTextureDescriptor)renderingData.cameraData.cameraTargetDescriptor).msaaSamples;
				if (!renderingSettings.enableHDR)
				{
					renderingData.cameraData.isHdrEnabled = false;
				}
				if (!instance.IsPostProcessingAllowed)
				{
					renderingData.cameraData.postProcessEnabled = false;
				}
				HDRColorBufferPrecision hDRColorBufferPrecision = (asset ? asset.hdrColorBufferPrecision : HDRColorBufferPrecision._32Bits);
				renderingData.cameraData.hdrColorBufferPrecision = hDRColorBufferPrecision;
				global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat = MakeRenderTextureGraphicsFormat(renderingData.cameraData.isHdrEnabled, hDRColorBufferPrecision, needsAlpha: true);
				renderingData.cameraData.cameraTargetDescriptor.graphicsFormat = graphicsFormat;
				renderingData.cameraData.cameraTargetDescriptor.msaaSamples = ((!enableMsaa) ? 1 : msaaSamples);
			}
		}

		private static ImageUpscalingFilter ResolveUpscalingFilterSelection(global::UnityEngine.Vector2 imageSize, float renderScale, UpscalingFilterSelection selection)
		{
			if (selection != UpscalingFilterSelection.Auto)
			{
				if (selection == UpscalingFilterSelection.Point)
				{
					return ImageUpscalingFilter.Point;
				}
				if (selection != UpscalingFilterSelection.FSR)
				{
					return ImageUpscalingFilter.Linear;
				}
				if (global::UnityEngine.Rendering.FSRUtils.IsSupported())
				{
					return ImageUpscalingFilter.FSR;
				}
			}
			float epsilon = global::UnityEngine.Mathf.Epsilon;
			float num = global::System.Math.Abs(0f - (1f / renderScale - (float)global::System.Math.Floor(1f / renderScale)));
			float num2 = global::System.Math.Abs(1f / renderScale - (float)global::System.Math.Floor(1f / renderScale));
			float num3 = 0f;
			float num4 = num2;
			uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num4);
			uint num6 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
			float num12;
			if (((num4 == num3) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 & num6)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num6 & 0x7FFFFFFF) > 2139095040 && (num6 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? (((num6 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num6)) : (((num6 & 0x7FFFFFFF) > 2139095040) ? (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num5)) : ((!(num4 > num3)) ? num3 : num4)))))) * 1E-06f > epsilon * 8f)
			{
				float num7 = global::System.Math.Abs(1f / renderScale - (float)global::System.Math.Floor(1f / renderScale));
				float num8 = 0f;
				float num9 = num7;
				uint num10 = (uint)global::System.BitConverter.SingleToInt32Bits(num9);
				uint num11 = (uint)global::System.BitConverter.SingleToInt32Bits(num8);
				num12 = ((num9 == num8) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 & num11)) : (((num10 & 0x7FFFFFFF) > 2139095040 && (num10 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : (((num11 & 0x7FFFFFFF) > 2139095040 && (num11 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : (((num10 & 0x7FFFFFFF) > 2139095040) ? (((num11 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num11)) : (((num11 & 0x7FFFFFFF) > 2139095040) ? (((num10 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num10)) : ((!(num9 > num8)) ? num8 : num9)))))) * 1E-06f;
			}
			else
			{
				num12 = epsilon * 8f;
			}
			if (!(num < num12))
			{
				return ImageUpscalingFilter.Linear;
			}
			float num13 = global::System.Math.Abs(0f - (imageSize.x / (1f / renderScale) - (float)global::System.Math.Floor(imageSize.x / (1f / renderScale))));
			float num14 = global::System.Math.Abs(imageSize.x / (1f / renderScale) - (float)global::System.Math.Floor(imageSize.x / (1f / renderScale)));
			float num15 = 0f;
			float num16 = num14;
			uint num17 = (uint)global::System.BitConverter.SingleToInt32Bits(num16);
			uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(num15);
			float num24;
			if (((num16 == num15) ? global::System.BitConverter.Int32BitsToSingle((int)(num17 & num18)) : (((num17 & 0x7FFFFFFF) > 2139095040 && (num17 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num17 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num17 & 0x7FFFFFFF) > 2139095040) ? (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num17 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num18)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? (((num17 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num17)) : ((!(num16 > num15)) ? num15 : num16)))))) * 1E-06f > epsilon * 8f)
			{
				float num19 = global::System.Math.Abs(imageSize.x / (1f / renderScale) - (float)global::System.Math.Floor(imageSize.x / (1f / renderScale)));
				float num20 = 0f;
				float num21 = num19;
				uint num22 = (uint)global::System.BitConverter.SingleToInt32Bits(num21);
				uint num23 = (uint)global::System.BitConverter.SingleToInt32Bits(num20);
				num24 = ((num21 == num20) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 & num23)) : (((num22 & 0x7FFFFFFF) > 2139095040 && (num22 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 | 0x400000)) : (((num23 & 0x7FFFFFFF) > 2139095040 && (num23 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : (((num22 & 0x7FFFFFFF) > 2139095040) ? (((num23 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num23)) : (((num23 & 0x7FFFFFFF) > 2139095040) ? (((num22 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num22)) : ((!(num21 > num20)) ? num20 : num21)))))) * 1E-06f;
			}
			else
			{
				num24 = epsilon * 8f;
			}
			if (!(num13 < num24))
			{
				return ImageUpscalingFilter.Linear;
			}
			float num25 = global::System.Math.Abs(0f - (imageSize.y / (1f / renderScale) - (float)global::System.Math.Floor(imageSize.y / (1f / renderScale))));
			float num26 = global::System.Math.Abs(imageSize.y / (1f / renderScale) - (float)global::System.Math.Floor(imageSize.y / (1f / renderScale)));
			float num27 = 0f;
			float num28 = num26;
			uint num29 = (uint)global::System.BitConverter.SingleToInt32Bits(num28);
			uint num30 = (uint)global::System.BitConverter.SingleToInt32Bits(num27);
			float num36;
			if (((num28 == num27) ? global::System.BitConverter.Int32BitsToSingle((int)(num29 & num30)) : (((num29 & 0x7FFFFFFF) > 2139095040 && (num29 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num29 | 0x400000)) : (((num30 & 0x7FFFFFFF) > 2139095040 && (num30 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num30 | 0x400000)) : (((num29 & 0x7FFFFFFF) > 2139095040) ? (((num30 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num29 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num30)) : (((num30 & 0x7FFFFFFF) > 2139095040) ? (((num29 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num30 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num29)) : ((!(num28 > num27)) ? num27 : num28)))))) * 1E-06f > epsilon * 8f)
			{
				float num31 = global::System.Math.Abs(imageSize.y / (1f / renderScale) - (float)global::System.Math.Floor(imageSize.y / (1f / renderScale)));
				float num32 = 0f;
				float num33 = num31;
				uint num34 = (uint)global::System.BitConverter.SingleToInt32Bits(num33);
				uint num35 = (uint)global::System.BitConverter.SingleToInt32Bits(num32);
				num36 = ((num33 == num32) ? global::System.BitConverter.Int32BitsToSingle((int)(num34 & num35)) : (((num34 & 0x7FFFFFFF) > 2139095040 && (num34 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num34 | 0x400000)) : (((num35 & 0x7FFFFFFF) > 2139095040 && (num35 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num35 | 0x400000)) : (((num34 & 0x7FFFFFFF) > 2139095040) ? (((num35 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num34 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num35)) : (((num35 & 0x7FFFFFFF) > 2139095040) ? (((num34 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num35 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num34)) : ((!(num33 > num32)) ? num32 : num33)))))) * 1E-06f;
			}
			else
			{
				num36 = epsilon * 8f;
			}
			if (num25 < num36)
			{
				return ImageUpscalingFilter.Point;
			}
			return ImageUpscalingFilter.Linear;
		}

		internal static bool HDROutputForMainDisplayIsActive()
		{
			bool flag = (global::UnityEngine.SystemInfo.hdrDisplaySupportFlags & global::UnityEngine.HDRDisplaySupportFlags.Supported) != 0 && asset.supportsHDR;
			return (byte)(sbyte)((byte)(((global::UnityEngine.HDROutputSettings.main.available && global::UnityEngine.HDROutputSettings.main.active) & flag) ? ((sbyte)1) : ((sbyte)0)) & (byte)(sbyte)(~(global::UnityEngine.Application.isMobilePlatform ? 1 : 0))) != 0;
		}

		internal static bool HDROutputForAnyDisplayIsActive()
		{
			bool flag = HDROutputForMainDisplayIsActive();
			if (global::UnityEngine.Experimental.Rendering.XRSystem.displayActive)
			{
				bool isHDRDisplayOutputActive = global::UnityEngine.Experimental.Rendering.XRSystem.isHDRDisplayOutputActive;
				flag = flag || isHDRDisplayOutputActive;
			}
			return flag;
		}

		/// <summary>
		/// ReSekai: the player has asked the display for HDR output itself and writes the frame for it; the pipeline
		/// (which renders SDR here) must not switch the display back or change how the engine converts the frame.
		/// </summary>
		public static bool ReSekaiKeepDisplayHdr;

		private void SetHDRState(global::System.Collections.Generic.List<global::UnityEngine.Camera> cameras)
		{
			if (ReSekaiKeepDisplayHdr)
			{
				return;
			}
			bool flag = global::UnityEngine.HDROutputSettings.main.available && global::UnityEngine.HDROutputSettings.main.active;
			bool flag2 = (((uint)global::UnityEngine.SystemInfo.hdrDisplaySupportFlags >> 1) & 1) << 1 != 0 && !asset.supportsHDR;
			if (flag && flag2)
			{
				global::UnityEngine.HDROutputSettings.main.RequestHDRModeChange(enabled: false);
			}
			if (flag)
			{
				global::UnityEngine.HDROutputSettings.main.automaticHDRTonemapping = false;
			}
		}

		internal static void GetHDROutputLuminanceParameters(global::UnityEngine.Rendering.HDROutputUtils.HDRDisplayInformation hdrDisplayInformation, global::UnityEngine.ColorGamut hdrDisplayColorGamut, Tonemapping tonemapping, out global::UnityEngine.Vector4 hdrOutputParameters)
		{
			float num = ((!tonemapping.detectPaperWhite.value) ? tonemapping.paperWhite.value : hdrDisplayInformation.paperWhiteNits);
			float y;
			float x;
			if (tonemapping.detectBrightnessLimits.value)
			{
				float num2 = hdrDisplayInformation.minToneMapLuminance;
				y = hdrDisplayInformation.maxToneMapLuminance;
				x = num2;
			}
			else
			{
				x = tonemapping.minNits.value;
				y = tonemapping.maxNits.value;
			}
			hdrOutputParameters = new global::UnityEngine.Vector4
			{
				x = x,
				y = y,
				z = num,
				w = 1f / num
			};
		}

		internal static void GetHDROutputGradingParameters(Tonemapping tonemapping, out global::UnityEngine.Vector4 hdrOutputParameters)
		{
			NeutralRangeReductionMode neutralRangeReductionMode;
			float y;
			switch (tonemapping.mode.value)
			{
			case TonemappingMode.Neutral:
				neutralRangeReductionMode = tonemapping.neutralHDRRangeReductionMode.value;
				y = tonemapping.hueShiftAmount.value;
				break;
			default:
				neutralRangeReductionMode = (NeutralRangeReductionMode)0;
				y = 0f;
				break;
			case TonemappingMode.ACES:
				neutralRangeReductionMode = (NeutralRangeReductionMode)tonemapping.acesPreset.value;
				y = 0f;
				break;
			}
			hdrOutputParameters = new global::UnityEngine.Vector4
			{
				x = (float)neutralRangeReductionMode,
				y = y
			};
		}

		public static bool IsGameCamera(global::UnityEngine.Camera camera)
		{
			if (!(camera == null))
			{
				global::UnityEngine.CameraType cameraType = camera.cameraType;
				if (cameraType == global::UnityEngine.CameraType.Game)
				{
					return (byte)(cameraType & (global::UnityEngine.CameraType)0xFF) != 0;
				}
				return camera.cameraType == global::UnityEngine.CameraType.VR;
			}
			throw new global::System.ArgumentNullException("camera");
		}

		[global::System.ObsoleteAttribute("Please use CameraData.xr.enabled instead.", true)]
		public static bool IsStereoEnabled(global::UnityEngine.Camera camera)
		{
			if (!(camera == null))
			{
				if (IsGameCamera(camera))
				{
					return camera.stereoTargetEye == global::UnityEngine.StereoTargetEyeMask.Both;
				}
				return false;
			}
			throw new global::System.ArgumentNullException("camera");
		}

		private void SortCameras(global::System.Collections.Generic.List<global::UnityEngine.Camera> cameras)
		{
			if (cameras.Count >= 2)
			{
				cameras.Sort(cameraComparison);
			}
		}

		internal static global::UnityEngine.Experimental.Rendering.GraphicsFormat MakeRenderTextureGraphicsFormat(bool isHdrEnabled, HDRColorBufferPrecision requestHDRColorBufferPrecision, bool needsAlpha)
		{
			global::UnityEngine.Experimental.Rendering.DefaultFormat format;
			if (isHdrEnabled)
			{
				if (requestHDRColorBufferPrecision != HDRColorBufferPrecision._64Bits && !needsAlpha && RenderingUtils.SupportsGraphicsFormat(global::UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32, global::UnityEngine.Experimental.Rendering.FormatUsage.Blend))
				{
					return global::UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32;
				}
				if (RenderingUtils.SupportsGraphicsFormat(global::UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat, global::UnityEngine.Experimental.Rendering.FormatUsage.Blend))
				{
					return global::UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat;
				}
				format = global::UnityEngine.Experimental.Rendering.DefaultFormat.HDR;
			}
			else
			{
				format = global::UnityEngine.Experimental.Rendering.DefaultFormat.LDR;
			}
			return global::UnityEngine.SystemInfo.GetGraphicsFormat(format);
		}

		internal static global::UnityEngine.Experimental.Rendering.GraphicsFormat MakeUnormRenderTextureGraphicsFormat()
		{
			return (!RenderingUtils.SupportsGraphicsFormat(global::UnityEngine.Experimental.Rendering.GraphicsFormat.A2B10G10R10_UNormPack32, global::UnityEngine.Experimental.Rendering.FormatUsage.Blend)) ? global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm : global::UnityEngine.Experimental.Rendering.GraphicsFormat.A2B10G10R10_UNormPack32;
		}

		private static global::UnityEngine.RenderTextureDescriptor CreateRenderTextureDescriptor(global::UnityEngine.Camera camera, float renderScale, bool isHdrEnabled, HDRColorBufferPrecision requestHDRColorBufferPrecision, int msaaSamples, bool needsAlpha, bool requiresOpaqueTexture)
		{
			float num = (float)camera.pixelWidth * renderScale;
			int num2;
			if (num == float.PositiveInfinity)
			{
				num2 = int.MinValue;
			}
			else
			{
				float num3 = num;
				num2 = ((num3 == num3) ? ((!(num3 < 2.1474836E+09f)) ? int.MaxValue : ((num3 > -2.1474836E+09f) ? ((int)num3) : int.MinValue)) : 0);
			}
			int num4 = num2;
			float num5 = (float)camera.pixelHeight * renderScale;
			int num6;
			if (num5 == float.PositiveInfinity)
			{
				num6 = int.MinValue;
			}
			else
			{
				float num7 = num5;
				num6 = ((num7 == num7) ? ((!(num7 < 2.1474836E+09f)) ? int.MaxValue : ((num7 > -2.1474836E+09f) ? ((int)num7) : int.MinValue)) : 0);
			}
			int num8 = num6;
			global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor;
			if (camera.targetTexture == null)
			{
				renderTextureDescriptor = new global::UnityEngine.RenderTextureDescriptor(camera.pixelWidth, camera.pixelHeight);
				renderTextureDescriptor.width = num4;
				renderTextureDescriptor.height = num8;
				renderTextureDescriptor.graphicsFormat = MakeRenderTextureGraphicsFormat(isHdrEnabled, requestHDRColorBufferPrecision, needsAlpha);
				renderTextureDescriptor.depthBufferBits = 32;
				renderTextureDescriptor.msaaSamples = msaaSamples;
				renderTextureDescriptor.sRGB = global::UnityEngine.QualitySettings.activeColorSpace == global::UnityEngine.ColorSpace.Linear;
			}
			else
			{
				renderTextureDescriptor = camera.targetTexture.descriptor;
				renderTextureDescriptor.width = num4;
				renderTextureDescriptor.height = num8;
				renderTextureDescriptor.msaaSamples = msaaSamples;
				if (camera.cameraType == global::UnityEngine.CameraType.SceneView && !isHdrEnabled)
				{
					renderTextureDescriptor.graphicsFormat = global::UnityEngine.SystemInfo.GetGraphicsFormat(global::UnityEngine.Experimental.Rendering.DefaultFormat.LDR);
				}
			}
			renderTextureDescriptor.width = ((num4 <= 1) ? 1 : num4);
			renderTextureDescriptor.height = ((num8 <= 1) ? 1 : num8);
			renderTextureDescriptor.enableRandomWrite = false;
			renderTextureDescriptor.bindMS = false;
			renderTextureDescriptor.useDynamicScale = camera.allowDynamicResolution;
			renderTextureDescriptor.msaaSamples = global::UnityEngine.SystemInfo.GetRenderTextureSupportedMSAASampleCount(renderTextureDescriptor);
			if (!global::UnityEngine.SystemInfo.supportsStoreAndResolveAction)
			{
				renderTextureDescriptor.msaaSamples = 1;
			}
			return renderTextureDescriptor;
		}

		public static void GetLightAttenuationAndSpotDirection(global::UnityEngine.LightType lightType, float lightRange, global::UnityEngine.Matrix4x4 lightLocalToWorldMatrix, float spotAngle, float? innerSpotAngle, out global::UnityEngine.Vector4 lightAttenuation, out global::UnityEngine.Vector4 lightSpotDir)
		{
			lightAttenuation = k_DefaultLightAttenuation;
			lightSpotDir = k_DefaultLightSpotDirection;
			if (lightType != global::UnityEngine.LightType.Directional)
			{
				float num = lightRange * lightRange;
				float num2 = 0.0001f;
				float num3 = num;
				uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
				uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
				lightAttenuation.x = 1f / ((num3 == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 & num5)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : ((!(num3 > num2)) ? num2 : num3))))));
				lightAttenuation.y = -(lightRange * lightRange) / (lightRange * lightRange * 0.64000005f - lightRange * lightRange);
				if (lightType == global::UnityEngine.LightType.Spot)
				{
					global::UnityEngine.Vector4 column = ((global::UnityEngine.Matrix4x4)lightLocalToWorldMatrix).GetColumn(2);
					lightSpotDir = new global::UnityEngine.Vector4
					{
						x = -column.x,
						y = -column.y,
						z = -column.z
					};
					GetSpotAngleAttenuation(spotAngle, innerSpotAngle, ref lightAttenuation);
				}
			}
		}

		internal static void GetPunctualLightDistanceAttenuation(float lightRange, ref global::UnityEngine.Vector4 lightAttenuation)
		{
			float num = lightRange * lightRange;
			float num2 = 0.0001f;
			float num3 = num;
			uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
			uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
			lightAttenuation.x = 1f / ((num3 == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 & num5)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : ((!(num3 > num2)) ? num2 : num3))))));
			lightAttenuation.y = -(lightRange * lightRange) / (lightRange * lightRange * 0.64000005f - lightRange * lightRange);
		}

		internal static void GetSpotAngleAttenuation(float spotAngle, float? innerSpotAngle, ref global::UnityEngine.Vector4 lightAttenuation)
		{
			float num = global::ReSekai.Decompiler.NativeImports.cosf(spotAngle * ((float)3.141592653589793 / 180f) * 0.5f);
			float num2;
			if (innerSpotAngle.HasValue)
			{
				num2 = ((float?)innerSpotAngle).Value * ((float)3.141592653589793 / 180f);
			}
			else
			{
				float num3 = global::ReSekai.Decompiler.NativeImports.atanf(global::ReSekai.Decompiler.NativeImports.tanf(spotAngle * 0.5f * ((float)3.141592653589793 / 180f)) * 46f * (1f / 64f));
				num2 = num3 + num3;
			}
			float num4 = global::ReSekai.Decompiler.NativeImports.cosf(num2 * 0.5f);
			float num5 = num4 - num;
			float num6 = 0.001f;
			float num7 = num5;
			uint num8 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
			uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num6);
			lightAttenuation.z = 1f / ((num7 == num6) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 & num9)) : (((num8 & 0x7FFFFFFF) > 2139095040 && (num8 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num8 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : ((!(num7 > num6)) ? num6 : num7))))));
			float num10 = num4 - num;
			float num11 = 0.001f;
			float num12 = num10;
			uint num13 = (uint)global::System.BitConverter.SingleToInt32Bits(num12);
			uint num14 = (uint)global::System.BitConverter.SingleToInt32Bits(num11);
			lightAttenuation.w = 1f / ((num12 == num11) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 & num14)) : (((num13 & 0x7FFFFFFF) > 2139095040 && (num13 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040 && (num14 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : (((num13 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : ((!(num12 > num11)) ? num11 : num12)))))) * -num;
		}

		internal static void GetSpotDirection(ref global::UnityEngine.Matrix4x4 lightLocalToWorldMatrix, out global::UnityEngine.Vector4 lightSpotDir)
		{
			global::UnityEngine.Vector4 column = lightLocalToWorldMatrix.GetColumn(2);
			lightSpotDir = new global::UnityEngine.Vector4
			{
				x = -column.x,
				y = -column.y,
				z = -column.z
			};
		}

		public static void InitializeLightConstants_Common(global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.VisibleLight> lights, int lightIndex, out global::UnityEngine.Vector4 lightPos, out global::UnityEngine.Vector4 lightColor, out global::UnityEngine.Vector4 lightAttenuation, out global::UnityEngine.Vector4 lightSpotDir, out global::UnityEngine.Vector4 lightOcclusionProbeChannel)
		{
			lightPos = k_DefaultLightPosition;
			lightColor = k_DefaultLightColor;
			lightOcclusionProbeChannel = k_DefaultLightsProbeChannel;
			lightAttenuation = k_DefaultLightAttenuation;
			lightSpotDir = k_DefaultLightSpotDirection;
			if ((uint)lightIndex >> 31 << 31 != 0)
			{
				return;
			}
			ref global::UnityEngine.Rendering.VisibleLight reference = ref lights.UnsafeElementAtMutable(lightIndex);
			global::UnityEngine.Light light = reference.light;
			global::UnityEngine.Matrix4x4 localToWorldMatrix = reference.localToWorldMatrix;
			global::UnityEngine.LightType lightType = reference.lightType;
			if (lightType == global::UnityEngine.LightType.Directional)
			{
				ref global::UnityEngine.Vector4 reference2 = ref lightPos;
				global::UnityEngine.Vector4 column = localToWorldMatrix.GetColumn(2);
				reference2 = new global::UnityEngine.Vector4
				{
					x = -column.x,
					y = -column.y,
					z = -column.z
				};
			}
			else
			{
				global::UnityEngine.Vector4 column2 = localToWorldMatrix.GetColumn(3);
				lightPos = new global::UnityEngine.Vector4
				{
					x = column2.x,
					y = column2.y,
					z = column2.z,
					w = 1f
				};
				float range = reference.range;
				float num = range * range;
				float num2 = 0.0001f;
				float num3 = num;
				uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
				uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
				lightAttenuation.x = 1f / ((num3 == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 & num5)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : ((!(num3 > num2)) ? num2 : num3))))));
				lightAttenuation.y = -(range * range) / (range * range * 0.64000005f - range * range);
				if (lightType == global::UnityEngine.LightType.Spot)
				{
					float spotAngle = reference.spotAngle;
					float? num6;
					if (light is not null)
					{
						float innerSpotAngle = light.innerSpotAngle;
						num6 = null;
						num6 = innerSpotAngle;
					}
					else
					{
						num6 = null;
					}
					GetSpotAngleAttenuation(spotAngle, num6, ref lightAttenuation);
					ref global::UnityEngine.Vector4 reference2 = ref lightSpotDir;
					global::UnityEngine.Vector4 column = localToWorldMatrix.GetColumn(2);
					reference2 = new global::UnityEngine.Vector4
					{
						x = -column.x,
						y = -column.y,
						z = -column.z
					};
				}
			}
			global::UnityEngine.Color finalColor = reference.finalColor;
			lightColor = new global::UnityEngine.Vector4
			{
				x = finalColor.r,
				y = finalColor.g,
				z = finalColor.b,
				w = finalColor.a
			};
			if (light != null && light.bakingOutput.lightmapBakeType == global::UnityEngine.LightmapBakeType.Mixed && (uint)light.bakingOutput.occlusionMaskChannel >> 31 << 31 == 0 && light.bakingOutput.occlusionMaskChannel <= 3)
			{
				global::UnityEngine.LightBakingOutput bakingOutput = light.bakingOutput;
				if ((uint)bakingOutput.occlusionMaskChannel > 3u)
				{
					throw new global::System.IndexOutOfRangeException("Invalid Vector4 index!");
				}
				switch (bakingOutput.occlusionMaskChannel)
				{
				case 3:
					lightOcclusionProbeChannel.w = 1f;
					break;
				case 2:
					lightOcclusionProbeChannel.z = 1f;
					break;
				case 1:
					lightOcclusionProbeChannel.y = 1f;
					break;
				default:
					lightOcclusionProbeChannel.x = 1f;
					break;
				}
			}
		}

		private static void RecordRenderGraph(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
			renderingData.cameraData.renderer.RecordRenderGraph(renderGraph, context, ref renderingData);
		}

		private static void RecordAndExecuteRenderGraph(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = renderingData.commandBuffer;
			string name = Profiling.TryGetOrAddCameraSampler(renderingData.cameraData.camera).name;
			int frameCount = global::UnityEngine.Time.frameCount;
			using (renderGraph.RecordAndExecute(new global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphParameters
			{
				executionName = name,
				currentFrameIndex = frameCount,
				scriptableRenderContext = context,
				commandBuffer = commandBuffer
			}))
			{
				RecordRenderGraph(renderGraph, context, ref renderingData);
			}
		}
	}
}
