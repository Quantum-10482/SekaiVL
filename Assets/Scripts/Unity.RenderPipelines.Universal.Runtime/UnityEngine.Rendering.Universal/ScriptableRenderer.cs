using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using ReSekai.Decompiler;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using UnityEngine.VFX;

namespace UnityEngine.Rendering.Universal
{
	public abstract class ScriptableRenderer : global::System.IDisposable
	{
		private static class Profiling
		{
			public static class RenderBlock
			{
				private const string k_Name = "RenderPassBlock";

				public static readonly global::UnityEngine.Rendering.ProfilingSampler beforeRendering = new global::UnityEngine.Rendering.ProfilingSampler("RenderPassBlock.BeforeRendering");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler mainRenderingOpaque = new global::UnityEngine.Rendering.ProfilingSampler("RenderPassBlock.MainRenderingOpaque");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler mainRenderingTransparent = new global::UnityEngine.Rendering.ProfilingSampler("RenderPassBlock.MainRenderingTransparent");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler afterRendering = new global::UnityEngine.Rendering.ProfilingSampler("RenderPassBlock.AfterRendering");
			}

			public static class RenderPass
			{
				private const string k_Name = "ScriptableRenderPass";

				public static readonly global::UnityEngine.Rendering.ProfilingSampler configure = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderPass.Configure");

				public static readonly global::UnityEngine.Rendering.ProfilingSampler setRenderPassAttachments = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderPass.SetRenderPassAttachments");
			}

			public static readonly global::UnityEngine.Rendering.ProfilingSampler setMRTAttachmentsList = new global::UnityEngine.Rendering.ProfilingSampler("NativeRenderPass SetNativeRenderPassMRTAttachmentList");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler setAttachmentList = new global::UnityEngine.Rendering.ProfilingSampler("NativeRenderPass SetNativeRenderPassAttachmentList");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler execute = new global::UnityEngine.Rendering.ProfilingSampler("NativeRenderPass ExecuteNativeRenderPass");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler setupFrameData = new global::UnityEngine.Rendering.ProfilingSampler("NativeRenderPass SetupNativeRenderPassFrameData");

			private const string k_Name = "ScriptableRenderer";

			public static readonly global::UnityEngine.Rendering.ProfilingSampler setPerCameraShaderVariables = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.SetPerCameraShaderVariables");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler sortRenderPasses = new global::UnityEngine.Rendering.ProfilingSampler("Sort Render Passes");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler setupLights = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.SetupLights");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler setupCamera = new global::UnityEngine.Rendering.ProfilingSampler("Setup Camera Parameters");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler vfxProcessCamera = new global::UnityEngine.Rendering.ProfilingSampler("VFX Process Camera");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler addRenderPasses = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.AddRenderPasses");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler setupRenderPasses = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.SetupRenderPasses");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler clearRenderingState = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.ClearRenderingState");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler internalStartRendering = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.InternalStartRendering");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler internalFinishRendering = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.InternalFinishRendering");

			public static readonly global::UnityEngine.Rendering.ProfilingSampler drawGizmos = new global::UnityEngine.Rendering.ProfilingSampler("DrawGizmos");

			internal static readonly global::UnityEngine.Rendering.ProfilingSampler beginXRRendering = new global::UnityEngine.Rendering.ProfilingSampler("Begin XR Rendering");

			internal static readonly global::UnityEngine.Rendering.ProfilingSampler endXRRendering = new global::UnityEngine.Rendering.ProfilingSampler("End XR Rendering");
		}

		internal struct RenderPassDescriptor
		{
			internal int w;

			internal int h;

			internal int samples;

			internal int depthID;

			internal RenderPassDescriptor(int width, int height, int sampleCount, int rtID)
			{
				this.w = width;
				this.h = height;
				this.samples = sampleCount;
				this.depthID = rtID;
			}
		}

		public class RenderingFeatures
		{
			[global::System.ObsoleteAttribute("cameraStacking has been deprecated use SupportedCameraRenderTypes() in ScriptableRenderer instead.", false)]
			public bool cameraStacking { get; set; }

			public bool msaa { get; set; } = true;
		}

		private static class RenderPassBlock
		{
			public static readonly int BeforeRendering = 0;

			public static readonly int MainRenderingOpaque = 1;

			public static readonly int MainRenderingTransparent = 2;

			public static readonly int AfterRendering = 3;
		}

		internal struct RTHandleRenderTargetIdentifierCompat
		{
			public global::UnityEngine.Rendering.RTHandle handle;

			public global::UnityEngine.Rendering.RenderTargetIdentifier fallback;

			public bool useRTHandle => handle != null;

			public global::UnityEngine.Rendering.RenderTargetIdentifier nameID
			{
				get
				{
					global::UnityEngine.Rendering.RTHandle rTHandle = handle;
					global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier2;
					if (rTHandle != null)
					{
						global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = rTHandle.nameID;
						renderTargetIdentifier2 = default;
						renderTargetIdentifier2 = new global::UnityEngine.Rendering.RenderTargetIdentifier(renderTargetIdentifier, 0, global::UnityEngine.CubemapFace.Unknown, -1);
					}
					else
					{
						renderTargetIdentifier2 = fallback;
					}
					return renderTargetIdentifier2;
				}
			}
		}

		internal class VFXProcessCameraPassData
		{
			internal global::UnityEngine.Rendering.CullingResults cullResults;

			internal global::UnityEngine.Camera camera;
		}

		internal class DrawGizmosPassData
		{
			public RenderingData renderingData;

			public ScriptableRenderer renderer;

			public global::UnityEngine.Rendering.GizmoSubset gizmoSubset;
		}

		internal class BeginXRPassData
		{
			public RenderingData renderingData;

			public CameraData cameraData;
		}

		internal class EndXRPassData
		{
			public RenderingData renderingData;

			public CameraData cameraData;
		}

		internal class PassData
		{
			internal RenderingData renderingData;

			internal ScriptableRenderer renderer;

			internal CameraData cameraData;

			internal bool isTargetBackbuffer;
		}

		internal struct RenderBlocks : global::System.IDisposable
		{
			public struct BlockRange : global::System.IDisposable
			{
				internal int m_Current;

				internal int m_End;

				public int Current => m_Current;

				public BlockRange(int begin, int end)
				{
					this.m_Current = ((begin >= end) ? end : begin) + -1;
					this.m_End = ((end >= begin) ? end : begin);
				}

				public BlockRange GetEnumerator()
				{
					return this;
				}

				public bool MoveNext()
				{
					int current = m_Current;
					int end = m_End;
					m_Current = current + 1;
					return current + 1 < end;
				}

				public void Dispose()
				{
				}
			}

			private global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.Universal.RenderPassEvent> m_BlockEventLimits;

			internal global::Unity.Collections.NativeArray<int> m_BlockRanges;

			private global::Unity.Collections.NativeArray<int> m_BlockRangeLengths;

			public unsafe RenderBlocks(global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> activeRenderPassQueue)
			{
				global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.Universal.RenderPassEvent> nativeArray = default;
				m_BlockEventLimits = new global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.Universal.RenderPassEvent>(4, global::Unity.Collections.Allocator.Temp);
				int length = ((global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.Universal.RenderPassEvent>)m_BlockEventLimits).Length;
				global::Unity.Collections.NativeArray<int> nativeArray2 = default;
				m_BlockRanges = new global::Unity.Collections.NativeArray<int>(length + 1, global::Unity.Collections.Allocator.Temp);
				int length2 = ((global::Unity.Collections.NativeArray<int>)m_BlockRanges).Length;
				global::Unity.Collections.NativeArray<int> nativeArray3 = default;
				m_BlockRangeLengths = new global::Unity.Collections.NativeArray<int>(length2, global::Unity.Collections.Allocator.Temp);
				void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockEventLimits);
				*(RenderPassEvent*)((byte*)unsafeBufferPointerWithoutChecks + (RenderPassBlock.BeforeRendering & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(RenderPassEvent)) = RenderPassEvent.BeforeRenderingPrePasses;
				*(RenderPassEvent*)((byte*)unsafeBufferPointerWithoutChecks + (RenderPassBlock.MainRenderingOpaque & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(RenderPassEvent)) = RenderPassEvent.AfterRenderingOpaques;
				*(RenderPassEvent*)((byte*)unsafeBufferPointerWithoutChecks + (RenderPassBlock.MainRenderingTransparent & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(RenderPassEvent)) = RenderPassEvent.AfterRenderingPostProcessing;
				*(RenderPassEvent*)((byte*)unsafeBufferPointerWithoutChecks + (RenderPassBlock.AfterRendering & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(RenderPassEvent)) = (RenderPassEvent)int.MaxValue;
				FillBlockRanges(activeRenderPassQueue);
				this.m_BlockEventLimits.Dispose();
				if (((global::Unity.Collections.NativeArray<int>)m_BlockRanges).Length + -1 < 1)
				{
					return;
				}
				void* unsafeBufferPointerWithoutChecks2 = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockRanges);
				void* unsafeBufferPointerWithoutChecks3 = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockRangeLengths);
				long num = 0L;
				while (true)
				{
					int num2 = *(int*)((byte*)unsafeBufferPointerWithoutChecks2 + (num & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
					*(int*)((byte*)unsafeBufferPointerWithoutChecks3 + (num & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = *(int*)((byte*)unsafeBufferPointerWithoutChecks2 + ((num & 0x3FFFFFFFFFFFFFFFL) + 1L) * (uint)sizeof(int)) - num2;
					if (num + 1L >= ((global::Unity.Collections.NativeArray<int>)m_BlockRanges).Length + -1)
					{
						break;
					}
					num++;
				}
			}

			public void Dispose()
			{
				m_BlockRangeLengths.Dispose();
				m_BlockRanges.Dispose();
			}

			private unsafe void FillBlockRanges(global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> activeRenderPassQueue)
			{
				void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockRanges);
				*(int*)((byte*)unsafeBufferPointerWithoutChecks + 0L * (long)(uint)sizeof(int)) = 0;
				long num5;
				if (((global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.Universal.RenderPassEvent>)m_BlockEventLimits).Length + -1 >= 1)
				{
					long num = 0L;
					long num2 = 1L;
					int num3 = 0;
					int num4 = 1;
					while (true)
					{
						int count = activeRenderPassQueue.Count;
						while (num3 < count)
						{
							ScriptableRenderPass scriptableRenderPass = activeRenderPassQueue[num3];
							void* unsafeBufferPointerWithoutChecks2 = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockEventLimits);
							if (scriptableRenderPass.renderPassEvent >= *(RenderPassEvent*)((byte*)unsafeBufferPointerWithoutChecks2 + (num & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(RenderPassEvent)))
							{
								break;
							}
							count = activeRenderPassQueue.Count;
							num3++;
						}
						unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockRanges);
						*(int*)((byte*)unsafeBufferPointerWithoutChecks + (num2 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = num3;
						if (num + 1L >= ((global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.Universal.RenderPassEvent>)m_BlockEventLimits).Length + -1)
						{
							break;
						}
						num++;
						num2++;
						num4++;
					}
					num5 = num4 + 1;
				}
				else
				{
					num5 = 1L;
				}
				*(int*)((byte*)unsafeBufferPointerWithoutChecks + (num5 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = activeRenderPassQueue.Count;
			}

			public unsafe int GetLength(int index)
			{
				return *(int*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockRangeLengths) + (index & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
			}

			public unsafe BlockRange GetRange(int index)
			{
				void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(m_BlockRanges);
				int num = *(int*)((byte*)unsafeBufferPointerWithoutChecks + (index & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
				int num2 = *(int*)((byte*)unsafeBufferPointerWithoutChecks + ((index + 1) & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
				return new BlockRange
				{
					m_Current = ((num >= num2) ? num2 : num) + -1,
					m_End = ((num2 >= num) ? num2 : num)
				};
			}
		}

		private const int kRenderPassMapSize = 10;

		private const int kRenderPassMaxCount = 20;

		private int m_LastBeginSubpassPassIndex;

		private global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int[]> m_MergeableRenderPassesMap = new global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int[]>(10);

		private int[][] m_MergeableRenderPassesMapArrays;

		private global::UnityEngine.Hash128[] m_PassIndexToPassHash = new global::UnityEngine.Hash128[20];

		private global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int> m_RenderPassesAttachmentCount = new global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int>(10);

		private global::UnityEngine.Rendering.AttachmentDescriptor[] m_ActiveColorAttachmentDescriptors;

		private global::UnityEngine.Rendering.AttachmentDescriptor m_ActiveDepthAttachmentDescriptor;

		private bool[] m_IsActiveColorAttachmentTransient;

		internal global::UnityEngine.Rendering.RenderBufferStoreAction[] m_FinalColorStoreAction;

		internal global::UnityEngine.Rendering.RenderBufferStoreAction m_FinalDepthStoreAction;

		internal bool hasReleasedRTs;

		internal static ScriptableRenderer current = null;

		private StoreActionsOptimization m_StoreActionsOptimizationSetting;

		private static bool m_UseOptimizedStoreActions = false;

		private const int k_RenderPassBlockCount = 4;

		protected static readonly global::UnityEngine.Rendering.RTHandle k_CameraTarget = global::UnityEngine.Rendering.RTHandles.Alloc(global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget);

		private global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> m_ActiveRenderPassQueue;

		private global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature> m_RendererFeatures;

		private RTHandleRenderTargetIdentifierCompat m_CameraColorTarget;

		private RTHandleRenderTargetIdentifierCompat m_CameraDepthTarget;

		private RTHandleRenderTargetIdentifierCompat m_CameraResolveTarget;

		private bool m_FirstTimeCameraColorTargetIsBound;

		private bool m_FirstTimeCameraDepthTargetIsBound;

		private bool m_IsPipelineExecuting;

		internal bool disableNativeRenderPassInFeatures;

		internal bool useRenderPassEnabled;

		private static global::UnityEngine.Rendering.RenderTargetIdentifier[] m_ActiveColorAttachments;

		private static global::UnityEngine.Rendering.RenderTargetIdentifier m_ActiveDepthAttachment;

		private static global::UnityEngine.Rendering.RenderBufferStoreAction[] m_ActiveColorStoreActions;

		private static global::UnityEngine.Rendering.RenderBufferStoreAction m_ActiveDepthStoreAction;

		private static global::UnityEngine.Rendering.RenderTargetIdentifier[][] m_TrimmedColorAttachmentCopies;

		private static global::UnityEngine.Plane[] s_Planes;

		private static global::UnityEngine.Vector4[] s_VectorPlanes;

		[global::System.ComponentModel.EditorBrowsableAttribute(global::System.ComponentModel.EditorBrowsableState.Never)]
		[global::System.ObsoleteAttribute("cameraDepth has been renamed to cameraDepthTarget. (UnityUpgradable) -> cameraDepthTarget")]
		public global::UnityEngine.Rendering.RenderTargetIdentifier cameraDepth => m_CameraDepthTarget.nameID;

		protected global::UnityEngine.Rendering.ProfilingSampler profilingExecute { get; set; }

		internal DebugHandler DebugHandler { get; }

		[global::System.ObsoleteAttribute("Use cameraColorTargetHandle")]
		public global::UnityEngine.Rendering.RenderTargetIdentifier cameraColorTarget
		{
			get
			{
				if (m_IsPipelineExecuting)
				{
					return m_CameraColorTarget.nameID;
				}
				global::UnityEngine.Debug.LogError("You can only call cameraColorTarget inside the scope of a ScriptableRenderPass. Otherwise the pipeline camera target texture might have not been created or might have already been disposed.");
				return global::UnityEngine.Rendering.BuiltinRenderTextureType.None;
			}
		}

		public global::UnityEngine.Rendering.RTHandle cameraColorTargetHandle
		{
			get
			{
				if (m_IsPipelineExecuting)
				{
					return m_CameraColorTarget.handle;
				}
				global::UnityEngine.Debug.LogError("You can only call cameraColorTarget inside the scope of a ScriptableRenderPass. Otherwise the pipeline camera target texture might have not been created or might have already been disposed.");
				return null;
			}
		}

		[global::System.ObsoleteAttribute("Use cameraDepthTargetHandle")]
		public global::UnityEngine.Rendering.RenderTargetIdentifier cameraDepthTarget
		{
			get
			{
				if (m_IsPipelineExecuting)
				{
					return m_CameraDepthTarget.nameID;
				}
				global::UnityEngine.Debug.LogError("You can only call cameraDepthTarget inside the scope of a ScriptableRenderPass. Otherwise the pipeline camera target texture might have not been created or might have already been disposed.");
				return global::UnityEngine.Rendering.BuiltinRenderTextureType.None;
			}
		}

		public global::UnityEngine.Rendering.RTHandle cameraDepthTargetHandle
		{
			get
			{
				if (m_IsPipelineExecuting)
				{
					return m_CameraDepthTarget.handle;
				}
				global::UnityEngine.Debug.LogError("You can only call cameraDepthTarget inside the scope of a ScriptableRenderPass. Otherwise the pipeline camera target texture might have not been created or might have already been disposed.");
				return null;
			}
		}

		protected global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature> rendererFeatures => m_RendererFeatures;

		protected global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> activeRenderPassQueue => m_ActiveRenderPassQueue;

		public RenderingFeatures supportedRenderingFeatures { get; set; }

		public global::UnityEngine.Rendering.GraphicsDeviceType[] unsupportedGraphicsDeviceTypes { get; set; }

		internal bool useDepthPriming { get; set; }

		internal bool stripShadowsOffVariants { get; set; }

		internal bool stripAdditionalLightOffVariants { get; set; }

		internal void ResetNativeRenderPassFrameData()
		{
			int[][] mergeableRenderPassesMapArrays = m_MergeableRenderPassesMapArrays;
			if (mergeableRenderPassesMapArrays == null)
			{
				m_MergeableRenderPassesMapArrays = new int[10][];
				mergeableRenderPassesMapArrays = m_MergeableRenderPassesMapArrays;
			}
			long num = 0L;
			int num2 = 0;
			while (true)
			{
				if (mergeableRenderPassesMapArrays[(nint)num] == null)
				{
					mergeableRenderPassesMapArrays[(nint)num] = new int[20];
					mergeableRenderPassesMapArrays = m_MergeableRenderPassesMapArrays;
				}
				long num3 = 0L;
				while (true)
				{
					mergeableRenderPassesMapArrays[(nint)num][(nint)num3] = -1;
					if (num3 + 1L == 20L)
					{
						break;
					}
					num3++;
				}
				if (num2 + 1 == 10)
				{
					break;
				}
				num = (uint)(num2 + 1);
				num2++;
			}
		}

		internal void SetupNativeRenderPassFrameData(ref CameraData cameraData, bool isRenderPassEnabled)
		{
			global::UnityEngine.Rendering.ProfilingSampler setupFrameData = Profiling.setupFrameData;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, setupFrameData))
			{
				if (m_ActiveRenderPassQueue == null)
				{
					throw new global::System.NullReferenceException();
				}
				m_MergeableRenderPassesMap.Clear();
				m_RenderPassesAttachmentCount.Clear();
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list = m_ActiveRenderPassQueue;
				long num = 0L;
				int num2 = 0;
				int num3 = 0;
				int count;
				while (true)
				{
					count = list.Count;
					if (num >= count)
					{
						break;
					}
					ScriptableRenderPass scriptableRenderPass = list[num2];
					bool useNativeRenderPass = scriptableRenderPass.useNativeRenderPass;
					scriptableRenderPass.renderPassQueueIndex = num2;
					if (useNativeRenderPass && scriptableRenderPass.m_UsesRTHandles && useRenderPassEnabled)
					{
						RenderPassDescriptor desc = InitializeRenderPassDescriptor(ref cameraData, scriptableRenderPass);
						global::UnityEngine.Hash128 hash = CreateRenderPassHash(desc, (uint)num3);
						m_PassIndexToPassHash[(nint)num] = hash;
						bool flag = m_MergeableRenderPassesMap.ContainsKey(hash);
						global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int[]> mergeableRenderPassesMap = m_MergeableRenderPassesMap;
						if (flag)
						{
							if (num2 + -1 != mergeableRenderPassesMap[hash][GetValidPassIndexCount(m_MergeableRenderPassesMap[hash]) + -1])
							{
								hash = CreateRenderPassHash(desc, (uint)(num3 + 1));
								m_PassIndexToPassHash[(nint)num] = hash;
								global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int[]> mergeableRenderPassesMap2 = m_MergeableRenderPassesMap;
								mergeableRenderPassesMap2.Add(hash, m_MergeableRenderPassesMapArrays[mergeableRenderPassesMap2.Count]);
								m_RenderPassesAttachmentCount.Add(hash, 0);
								num3++;
							}
						}
						else
						{
							mergeableRenderPassesMap.Add(hash, m_MergeableRenderPassesMapArrays[mergeableRenderPassesMap.Count]);
							m_RenderPassesAttachmentCount.Add(hash, 0);
						}
						m_MergeableRenderPassesMap[hash][GetValidPassIndexCount(m_MergeableRenderPassesMap[hash])] = num2;
					}
					list = m_ActiveRenderPassQueue;
					num++;
					num2++;
				}
				if (count < 1)
				{
					return;
				}
				int num4 = 0;
				while (true)
				{
					ScriptableRenderPass scriptableRenderPass2 = list[num4];
					global::Unity.Collections.NativeArray<int> nativeArray = default;
					scriptableRenderPass2.m_ColorAttachmentIndices = new global::Unity.Collections.NativeArray<int>(8, global::Unity.Collections.Allocator.Temp);
					ScriptableRenderPass scriptableRenderPass3 = m_ActiveRenderPassQueue[num4];
					global::Unity.Collections.NativeArray<int> nativeArray2 = default;
					scriptableRenderPass3.m_InputAttachmentIndices = new global::Unity.Collections.NativeArray<int>(8, global::Unity.Collections.Allocator.Temp);
					list = m_ActiveRenderPassQueue;
					if (num4 + 1 >= list.Count)
					{
						break;
					}
					num4++;
				}
			}
		}

		internal void UpdateFinalStoreActions(int[] currentMergeablePasses, ref CameraData cameraData)
		{
			global::UnityEngine.Rendering.RenderBufferStoreAction[] finalColorStoreAction = m_FinalColorStoreAction;
			int num = finalColorStoreAction.Length;
			if ((long)((ulong)(uint)num << 32) >= 1L)
			{
				long num2 = 0L;
				while (true)
				{
					finalColorStoreAction[(nint)num2] = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
					if (num2 + 1L >= num)
					{
						break;
					}
					num2++;
				}
			}
			m_FinalDepthStoreAction = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
			if (currentMergeablePasses.Length < 1)
			{
				return;
			}
			long num3 = 0L;
			int num4 = 0;
			while (true)
			{
				int num5 = currentMergeablePasses[(nint)num3];
				if (num5 == -1 || !m_UseOptimizedStoreActions)
				{
					break;
				}
				ScriptableRenderPass scriptableRenderPass = m_ActiveRenderPassQueue[num5];
				global::UnityEngine.RenderTexture renderTexture;
				int msaaSamples;
				if (scriptableRenderPass.overrideCameraTarget)
				{
					renderTexture = GetFirstAllocatedRTHandle(scriptableRenderPass).rt;
				}
				else
				{
					if (!(cameraData.targetTexture != null))
					{
						msaaSamples = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).msaaSamples;
						goto IL_025d;
					}
					renderTexture = cameraData.targetTexture;
				}
				msaaSamples = renderTexture.descriptor.msaaSamples;
				IL_025d:
				global::UnityEngine.Rendering.RenderBufferStoreAction[] finalColorStoreAction2 = m_FinalColorStoreAction;
				int num6 = finalColorStoreAction2.Length;
				if ((long)((ulong)(uint)num6 << 32) >= 1L)
				{
					long num7 = 0L;
					int num8 = -32;
					while (true)
					{
						global::UnityEngine.Rendering.RenderBufferStoreAction renderBufferStoreAction = finalColorStoreAction2[(nint)num7];
						if ((renderBufferStoreAction | global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve) != global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve)
						{
							bool[] overriddenColorStoreActions = scriptableRenderPass.overriddenColorStoreActions;
							if ((uint)num7 >= (uint)overriddenColorStoreActions.Length)
							{
								throw new global::System.IndexOutOfRangeException();
							}
							if (!overriddenColorStoreActions[(nint)(num8 + 32L)])
							{
								goto IL_03a2;
							}
						}
						renderBufferStoreAction = (finalColorStoreAction2[(nint)num7] = scriptableRenderPass.colorStoreActions[(nint)num7]);
						IL_03a2:
						if (msaaSamples >= 2)
						{
							switch (renderBufferStoreAction)
							{
							case global::UnityEngine.Rendering.RenderBufferStoreAction.Store:
								finalColorStoreAction2[(nint)num7] = global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve;
								break;
							case global::UnityEngine.Rendering.RenderBufferStoreAction.DontCare:
								finalColorStoreAction2[(nint)num7] = global::UnityEngine.Rendering.RenderBufferStoreAction.Resolve;
								break;
							}
						}
						if (num7 + 1L >= num6)
						{
							break;
						}
						num7++;
						num8++;
					}
				}
				global::UnityEngine.Rendering.RenderBufferStoreAction finalDepthStoreAction = m_FinalDepthStoreAction;
				if (finalDepthStoreAction == global::UnityEngine.Rendering.RenderBufferStoreAction.Store || (finalDepthStoreAction == global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve && scriptableRenderPass.depthStoreAction == global::UnityEngine.Rendering.RenderBufferStoreAction.Resolve) || scriptableRenderPass.overriddenDepthStoreAction)
				{
					m_FinalDepthStoreAction = scriptableRenderPass.depthStoreAction;
				}
				if (num4 + 1 >= currentMergeablePasses.Length)
				{
					break;
				}
				num3 = (uint)(num4 + 1);
				num4++;
			}
		}

		internal unsafe void SetNativeRenderPassMRTAttachmentList(ScriptableRenderPass renderPass, ref CameraData cameraData, bool needCustomCameraColorClear, global::UnityEngine.Rendering.ClearFlag cameraClearFlag)
		{
			global::UnityEngine.Rendering.ProfilingSampler setMRTAttachmentsList = Profiling.setMRTAttachmentsList;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, setMRTAttachmentsList))
			{
				global::UnityEngine.Hash128[] passIndexToPassHash = m_PassIndexToPassHash;
				int renderPassQueueIndex = renderPass.renderPassQueueIndex;
				int num = passIndexToPassHash.Length;
				global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int[]> mergeableRenderPassesMap = m_MergeableRenderPassesMap;
				global::UnityEngine.Hash128 key = passIndexToPassHash[renderPassQueueIndex];
				int[] array = mergeableRenderPassesMap[key];
				if (array.First() != renderPassQueueIndex)
				{
					return;
				}
				m_RenderPassesAttachmentCount[key] = 0;
				UpdateFinalStoreActions(array, ref cameraData);
				if (array.Length < 1)
				{
					return;
				}
				bool flag = false;
				long num2 = 0L;
				int num3 = 0;
				global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor = default;
				int num4 = 0;
				long num5 = 0L;
				while (true)
				{
					int num6 = array[(nint)num5];
					if (num6 == -1)
					{
						break;
					}
					ScriptableRenderPass scriptableRenderPass = m_ActiveRenderPassQueue[num6];
					if (((global::Unity.Collections.NativeArray<int>)scriptableRenderPass.m_ColorAttachmentIndices).Length >= 1)
					{
						void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(scriptableRenderPass.m_ColorAttachmentIndices);
						long num7 = 0L;
						while (true)
						{
							*(int*)((byte*)unsafeBufferPointerWithoutChecks + (num7 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = -1;
							if (num7 + 1L >= ((global::Unity.Collections.NativeArray<int>)scriptableRenderPass.m_ColorAttachmentIndices).Length)
							{
								break;
							}
							num7++;
						}
					}
					if (((global::Unity.Collections.NativeArray<int>)scriptableRenderPass.m_InputAttachmentIndices).Length >= 1)
					{
						void* unsafeBufferPointerWithoutChecks2 = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(scriptableRenderPass.m_InputAttachmentIndices);
						long num8 = 0L;
						while (true)
						{
							*(int*)((byte*)unsafeBufferPointerWithoutChecks2 + (num8 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = -1;
							if (num8 + 1L >= ((global::Unity.Collections.NativeArray<int>)scriptableRenderPass.m_InputAttachmentIndices).Length)
							{
								break;
							}
							num8++;
						}
					}
					uint validColorBufferCount = RenderingUtils.GetValidColorBufferCount(scriptableRenderPass.colorAttachmentHandles);
					if (validColorBufferCount != 0)
					{
						long num9 = 0L;
						int num10 = 0;
						while (true)
						{
							global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat = scriptableRenderPass.renderTargetFormat[(nint)num9];
							if (graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None)
							{
								graphicsFormat = UniversalRenderPipeline.MakeRenderTextureGraphicsFormat(cameraData.isHdrEnabled, cameraData.hdrColorBufferPrecision, global::UnityEngine.Graphics.preserveFramebufferAlpha);
							}
							attachmentDescriptor = new global::UnityEngine.Rendering.AttachmentDescriptor(graphicsFormat);
							global::UnityEngine.Rendering.RTHandle referenceHolder = default;
							ref global::UnityEngine.Rendering.RTHandle reference = ref referenceHolder;
							if (!scriptableRenderPass.overrideCameraTarget)
							{
								reference = ref m_CameraColorTarget.handle;
							}
							else
							{
								global::UnityEngine.Rendering.RTHandle[] colorAttachmentHandles = scriptableRenderPass.colorAttachmentHandles;
								if ((uint)num10 >= (uint)colorAttachmentHandles.Length)
								{
									throw new global::System.IndexOutOfRangeException();
								}
								reference = ref colorAttachmentHandles[(nint)num9];
							}
							global::UnityEngine.Rendering.RTHandle rTHandle = reference;
							int num11 = FindAttachmentDescriptorIndexInList(rTHandle.nameID, m_ActiveColorAttachmentDescriptors);
							if (m_UseOptimizedStoreActions)
							{
								attachmentDescriptor.storeAction = m_FinalColorStoreAction[(nint)num9];
							}
							if (num11 != -1)
							{
								*(int*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(scriptableRenderPass.m_ColorAttachmentIndices) + (num9 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = num11;
							}
							else
							{
								global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors = m_ActiveColorAttachmentDescriptors;
								if ((uint)num3 >= (uint)activeColorAttachmentDescriptors.Length)
								{
									throw new global::System.IndexOutOfRangeException();
								}
								activeColorAttachmentDescriptors[(nint)num2] = attachmentDescriptor;
								global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors2 = m_ActiveColorAttachmentDescriptors;
								if (activeColorAttachmentDescriptors2 == null)
								{
									throw new global::System.NullReferenceException();
								}
								global::UnityEngine.Rendering.RenderTargetIdentifier nameID = rTHandle.nameID;
								global::UnityEngine.Rendering.ClearFlag clearFlag = scriptableRenderPass.clearFlag;
								if ((uint)num3 >= (uint)activeColorAttachmentDescriptors2.Length)
								{
									throw new global::System.IndexOutOfRangeException();
								}
								activeColorAttachmentDescriptors2[(nint)num2].ConfigureTarget(nameID, (clearFlag & global::UnityEngine.Rendering.ClearFlag.Color) == 0, storeResults: true);
								global::UnityEngine.Rendering.RTHandle[] colorAttachmentHandles2 = scriptableRenderPass.colorAttachmentHandles;
								if ((uint)num10 >= (uint)colorAttachmentHandles2.Length)
								{
									throw new global::System.IndexOutOfRangeException();
								}
								if ((cameraClearFlag & global::UnityEngine.Rendering.ClearFlag.Color) != 0 && colorAttachmentHandles2[(nint)num9] == m_CameraColorTarget.handle && needCustomCameraColorClear)
								{
									global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors3 = m_ActiveColorAttachmentDescriptors;
									if ((uint)num3 >= (uint)activeColorAttachmentDescriptors3.Length)
									{
										throw new global::System.IndexOutOfRangeException();
									}
									global::UnityEngine.Color backgroundColor = cameraData.backgroundColor;
									activeColorAttachmentDescriptors3[(nint)num2].ConfigureClear(backgroundColor);
								}
								else if ((clearFlag & global::UnityEngine.Rendering.ClearFlag.Color) != 0)
								{
									global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors4 = m_ActiveColorAttachmentDescriptors;
									if (activeColorAttachmentDescriptors4 == null)
									{
										throw new global::System.NullReferenceException();
									}
									global::UnityEngine.Color clearColor = global::UnityEngine.Rendering.CoreUtils.ConvertSRGBToActiveColorSpace(scriptableRenderPass.clearColor);
									if ((uint)num3 >= (uint)activeColorAttachmentDescriptors4.Length)
									{
										throw new global::System.IndexOutOfRangeException();
									}
									activeColorAttachmentDescriptors4[(nint)num2].ConfigureClear(clearColor);
								}
								*(int*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(scriptableRenderPass.m_ColorAttachmentIndices) + (num9 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = num3;
								global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int> renderPassesAttachmentCount = m_RenderPassesAttachmentCount;
								renderPassesAttachmentCount[key] += 1;
								num2 = (uint)(num3 + 1);
								num3++;
							}
							if (num10 + 1 >= validColorBufferCount)
							{
								break;
							}
							num9 = num10 + 1;
							num10++;
						}
					}
					if (PassHasInputAttachments(scriptableRenderPass))
					{
						SetupInputAttachmentIndices(scriptableRenderPass);
						flag = true;
					}
					global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat2 = global::UnityEngine.SystemInfo.GetGraphicsFormat(global::UnityEngine.Experimental.Rendering.DefaultFormat.DepthStencil);
					global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor2 = default;
					m_ActiveDepthAttachmentDescriptor = new global::UnityEngine.Rendering.AttachmentDescriptor(graphicsFormat2);
					global::UnityEngine.Rendering.RenderTargetIdentifier target = ((!scriptableRenderPass.overrideCameraTarget) ? m_CameraDepthTarget.nameID : scriptableRenderPass.depthAttachmentHandle.nameID);
					int num12 = (int)((((uint)cameraClearFlag >> 1) & 3) << 1);
					m_ActiveDepthAttachmentDescriptor.ConfigureTarget(target, num12 == 0, storeResults: true);
					if (num12 != 0)
					{
						m_ActiveDepthAttachmentDescriptor.ConfigureClear(new global::UnityEngine.Color
						{
							a = 1f
						});
					}
					if (m_UseOptimizedStoreActions)
					{
						global::UnityEngine.Rendering.RenderBufferStoreAction finalDepthStoreAction = m_FinalDepthStoreAction;
						m_ActiveDepthAttachmentDescriptor.storeAction = finalDepthStoreAction;
					}
					if (num4 + 1 >= array.Length)
					{
						break;
					}
					num5 = (uint)(num4 + 1);
					num4++;
				}
				if (flag)
				{
					SetupTransientInputAttachments(m_RenderPassesAttachmentCount[key]);
				}
			}
		}

		private bool IsDepthOnlyRenderTexture(global::UnityEngine.RenderTexture t)
		{
			return t.graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
		}

		internal unsafe void SetNativeRenderPassAttachmentList(ScriptableRenderPass renderPass, ref CameraData cameraData, global::UnityEngine.Rendering.RTHandle passColorAttachment, global::UnityEngine.Rendering.RTHandle passDepthAttachment, global::UnityEngine.Rendering.ClearFlag finalClearFlag, global::UnityEngine.Color finalClearColor)
		{
			global::UnityEngine.Rendering.ProfilingSampler setAttachmentList = Profiling.setAttachmentList;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, setAttachmentList))
			{
				global::UnityEngine.Hash128[] passIndexToPassHash = m_PassIndexToPassHash;
				int renderPassQueueIndex = renderPass.renderPassQueueIndex;
				int num = passIndexToPassHash.Length;
				global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int[]> mergeableRenderPassesMap = m_MergeableRenderPassesMap;
				global::UnityEngine.Hash128 key = passIndexToPassHash[renderPassQueueIndex];
				int[] array = mergeableRenderPassesMap[key];
				if (array.First() != renderPassQueueIndex)
				{
					return;
				}
				m_RenderPassesAttachmentCount[key] = 0;
				UpdateFinalStoreActions(array, ref cameraData);
				if (array.Length < 1)
				{
					return;
				}
				int num2 = 0;
				int num3 = 0;
				global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor = default;
				long num4 = 0L;
				while (true)
				{
					int num5 = array[(nint)num4];
					if (num5 == -1)
					{
						break;
					}
					ScriptableRenderPass scriptableRenderPass = m_ActiveRenderPassQueue[num5];
					if (((global::Unity.Collections.NativeArray<int>)scriptableRenderPass.m_ColorAttachmentIndices).Length >= 1)
					{
						void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(scriptableRenderPass.m_ColorAttachmentIndices);
						long num6 = 0L;
						while (true)
						{
							*(int*)((byte*)unsafeBufferPointerWithoutChecks + (num6 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = -1;
							if (num6 + 1L >= ((global::Unity.Collections.NativeArray<int>)scriptableRenderPass.m_ColorAttachmentIndices).Length)
							{
								break;
							}
							num6++;
						}
					}
					bool flag = cameraData.targetTexture != null;
					bool flag2;
					if (scriptableRenderPass.colorAttachmentHandle.rt != null)
					{
						global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat = scriptableRenderPass.colorAttachmentHandle.rt.graphicsFormat;
						if (graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None)
						{
							flag2 = graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
						}
						else
						{
							if (flag)
							{
								flag2 = cameraData.targetTexture.graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
								goto IL_03c5;
							}
							flag2 = graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
						}
					}
					else
					{
						if (flag)
						{
							flag2 = cameraData.targetTexture.graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
							goto IL_03c5;
						}
						flag2 = false;
					}
					IL_03c5:
					global::UnityEngine.Rendering.RenderTargetIdentifier nameID = passColorAttachment.nameID;
					global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = default;
					int msaaSamples;
					global::UnityEngine.Rendering.RenderTargetIdentifier target;
					if (new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID, 0) != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget)
					{
						global::UnityEngine.RenderTexture rt = passColorAttachment.rt;
						attachmentDescriptor = new global::UnityEngine.Rendering.AttachmentDescriptor((!flag2) ? rt.descriptor.graphicsFormat : rt.descriptor.depthStencilFormat);
						global::UnityEngine.RenderTextureDescriptor descriptor = passColorAttachment.rt.descriptor;
						target = passColorAttachment.nameID;
						msaaSamples = descriptor.msaaSamples;
					}
					else
					{
						global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat2 = scriptableRenderPass.renderTargetFormat[0];
						if (graphicsFormat2 == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None)
						{
							graphicsFormat2 = UniversalRenderPipeline.MakeRenderTextureGraphicsFormat(cameraData.isHdrEnabled, cameraData.hdrColorBufferPrecision, global::UnityEngine.Graphics.preserveFramebufferAlpha);
						}
						attachmentDescriptor = new global::UnityEngine.Rendering.AttachmentDescriptor(graphicsFormat2);
						msaaSamples = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).msaaSamples;
						if (flag)
						{
							global::UnityEngine.RenderTexture targetTexture = cameraData.targetTexture;
							target = default;
							target = new global::UnityEngine.Rendering.RenderTargetIdentifier(targetTexture);
						}
						else
						{
							target = global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget;
						}
					}
					attachmentDescriptor.ConfigureTarget(target, (finalClearFlag & global::UnityEngine.Rendering.ClearFlag.Color) == 0, storeResults: true);
					if (PassHasInputAttachments(scriptableRenderPass))
					{
						SetupInputAttachmentIndices(scriptableRenderPass);
					}
					global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat3 = global::UnityEngine.SystemInfo.GetGraphicsFormat(global::UnityEngine.Experimental.Rendering.DefaultFormat.DepthStencil);
					global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor2 = default;
					m_ActiveDepthAttachmentDescriptor = new global::UnityEngine.Rendering.AttachmentDescriptor(graphicsFormat3);
					global::UnityEngine.Rendering.RenderTargetIdentifier target2;
					if (passDepthAttachment.nameID != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget)
					{
						target2 = passDepthAttachment.nameID;
					}
					else if (flag)
					{
						global::UnityEngine.RenderBuffer depthBuffer = cameraData.targetTexture.depthBuffer;
						target2 = default;
						target2 = new global::UnityEngine.Rendering.RenderTargetIdentifier(depthBuffer);
					}
					else
					{
						target2 = global::UnityEngine.Rendering.BuiltinRenderTextureType.Depth;
					}
					m_ActiveDepthAttachmentDescriptor.ConfigureTarget(target2, (((uint)finalClearFlag >> 1) & 1) << 1 == 0, storeResults: true);
					if (finalClearFlag != global::UnityEngine.Rendering.ClearFlag.None)
					{
						if (((finalClearFlag & global::UnityEngine.Rendering.ClearFlag.Color) != 0 && flag2) || cameraData.renderType != CameraRenderType.Overlay)
						{
							attachmentDescriptor.ConfigureClear(finalClearColor);
						}
						if ((((uint)finalClearFlag >> 1) & 1) << 1 != 0)
						{
							m_ActiveDepthAttachmentDescriptor.ConfigureClear(new global::UnityEngine.Color
							{
								a = 1f
							});
						}
					}
					if (msaaSamples >= 2)
					{
						attachmentDescriptor.ConfigureResolveTarget(target);
						if (RenderingUtils.MultisampleDepthResolveSupported())
						{
							global::UnityEngine.Rendering.RenderTargetIdentifier loadStoreTarget = m_ActiveDepthAttachmentDescriptor.loadStoreTarget;
							m_ActiveDepthAttachmentDescriptor.ConfigureResolveTarget(loadStoreTarget);
						}
					}
					if (m_UseOptimizedStoreActions)
					{
						attachmentDescriptor.storeAction = m_FinalColorStoreAction[0];
						global::UnityEngine.Rendering.RenderBufferStoreAction finalDepthStoreAction = m_FinalDepthStoreAction;
						m_ActiveDepthAttachmentDescriptor.storeAction = finalDepthStoreAction;
					}
					int num7 = FindAttachmentDescriptorIndexInList(num3, attachmentDescriptor, m_ActiveColorAttachmentDescriptors);
					void* unsafeBufferPointerWithoutChecks2 = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(scriptableRenderPass.m_ColorAttachmentIndices);
					if (num7 != -1)
					{
						*(int*)((byte*)unsafeBufferPointerWithoutChecks2 + 0L * (long)(uint)sizeof(int)) = num7;
					}
					else
					{
						*(int*)((byte*)unsafeBufferPointerWithoutChecks2 + 0L * (long)(uint)sizeof(int)) = num3;
						global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors = m_ActiveColorAttachmentDescriptors;
						int num8 = activeColorAttachmentDescriptors.Length;
						activeColorAttachmentDescriptors[num3] = attachmentDescriptor;
						global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int> renderPassesAttachmentCount = m_RenderPassesAttachmentCount;
						renderPassesAttachmentCount[key] += 1;
						num3++;
					}
					if (num2 + 1 >= array.Length)
					{
						break;
					}
					num4 = (uint)(num2 + 1);
					num2++;
				}
			}
		}

		internal unsafe void ExecuteNativeRenderPass(global::UnityEngine.Rendering.ScriptableRenderContext context, ScriptableRenderPass renderPass, ref CameraData cameraData, ref RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ProfilingSampler execute = Profiling.execute;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, execute);
			try
			{
				global::UnityEngine.Hash128[] passIndexToPassHash = m_PassIndexToPassHash;
				int renderPassQueueIndex = renderPass.renderPassQueueIndex;
				int num = passIndexToPassHash.Length;
				global::System.Collections.Generic.Dictionary<global::UnityEngine.Hash128, int[]> mergeableRenderPassesMap = m_MergeableRenderPassesMap;
				global::UnityEngine.Hash128 key = passIndexToPassHash[renderPassQueueIndex];
				int[] array = mergeableRenderPassesMap[key];
				int num2 = m_RenderPassesAttachmentCount[key];
				bool flag;
				bool flag2;
				int num3;
				int num4;
				int length;
				if (!(renderPass.colorAttachmentHandle.rt != null) || renderPass.colorAttachmentHandle.rt.graphicsFormat != global::UnityEngine.Experimental.Rendering.GraphicsFormat.None)
				{
					if (cameraData.targetTexture != null && cameraData.targetTexture.graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None)
					{
						flag = false;
						flag2 = false;
						num3 = 0;
						num4 = 0;
						length = 1;
					}
					else if (renderPass.overrideCameraTarget)
					{
						if (renderPass.depthAttachmentHandle.nameID != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget)
						{
							length = num2 + 1;
							flag = false;
							flag2 = true;
							num3 = 1;
							num4 = 0;
						}
						else
						{
							flag = true;
							flag2 = true;
							num3 = 1;
							num4 = 1;
							length = 1;
						}
					}
					else
					{
						length = num2 + 1;
						flag = false;
						flag2 = true;
						num3 = 1;
						num4 = 0;
					}
				}
				else
				{
					flag = false;
					flag2 = false;
					num3 = 0;
					num4 = 0;
					length = 1;
				}
				global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.AttachmentDescriptor> nativeArray = default;
				nativeArray = new global::Unity.Collections.NativeArray<global::UnityEngine.Rendering.AttachmentDescriptor>(length, global::Unity.Collections.Allocator.Temp);
				if (num2 >= 1)
				{
					long num5 = 0L;
					while (true)
					{
						global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors = m_ActiveColorAttachmentDescriptors;
						if ((uint)num5 >= (uint)activeColorAttachmentDescriptors.Length)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor = activeColorAttachmentDescriptors[(nint)num5];
						*(global::UnityEngine.Rendering.AttachmentDescriptor*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(nativeArray) + num5 * (uint)sizeof(global::UnityEngine.Rendering.AttachmentDescriptor)) = attachmentDescriptor;
						if ((uint)num2 == num5 + 1L)
						{
							break;
						}
						num5++;
					}
				}
				if (!flag && flag2)
				{
					global::UnityEngine.Rendering.AttachmentDescriptor activeDepthAttachmentDescriptor = m_ActiveDepthAttachmentDescriptor;
					*(global::UnityEngine.Rendering.AttachmentDescriptor*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(nativeArray) + num2 * (uint)sizeof(global::UnityEngine.Rendering.AttachmentDescriptor)) = activeDepthAttachmentDescriptor;
				}
				RenderPassDescriptor renderPassDescriptor = InitializeRenderPassDescriptor(ref cameraData, renderPass);
				int validPassIndexCount = GetValidPassIndexCount(array);
				uint subPassAttachmentIndicesCount = GetSubPassAttachmentIndicesCount(renderPass);
				global::Unity.Collections.NativeArray<int> nativeArray2 = default;
				nativeArray2 = new global::Unity.Collections.NativeArray<int>((int)((num3 != 0) ? subPassAttachmentIndicesCount : 0), global::Unity.Collections.Allocator.Temp);
				if (num3 != 0 && subPassAttachmentIndicesCount != 0)
				{
					void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(renderPass.m_ColorAttachmentIndices);
					long num6 = 0L;
					int num7 = 1;
					while (true)
					{
						int num8 = *(int*)((byte*)unsafeBufferPointerWithoutChecks + (num6 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
						*(int*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(nativeArray2) + (num6 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = num8;
						if (num7 >= subPassAttachmentIndicesCount)
						{
							break;
						}
						num6 = num7;
						num7++;
					}
				}
				global::UnityEngine.Rendering.ScriptableRenderContext context2;
				if (validPassIndexCount != 1 && array[0] != renderPassQueueIndex)
				{
					if (AreAttachmentIndicesCompatible(m_ActiveRenderPassQueue[m_LastBeginSubpassPassIndex], m_ActiveRenderPassQueue[renderPassQueueIndex]))
					{
						if (!PassHasInputAttachments(m_ActiveRenderPassQueue[renderPassQueueIndex]))
						{
							context2 = context;
						}
						else
						{
							context2 = context;
							context2.EndSubPass();
							context2.BeginSubPass(inputs: m_ActiveRenderPassQueue[renderPassQueueIndex].m_InputAttachmentIndices, colors: nativeArray2);
							m_LastBeginSubpassPassIndex = renderPassQueueIndex;
						}
					}
					else
					{
						context2 = context;
						context2.EndSubPass();
						if (PassHasInputAttachments(m_ActiveRenderPassQueue[renderPassQueueIndex]))
						{
							context2.BeginSubPass(inputs: m_ActiveRenderPassQueue[renderPassQueueIndex].m_InputAttachmentIndices, colors: nativeArray2);
							m_LastBeginSubpassPassIndex = renderPassQueueIndex;
						}
						else
						{
							context2.BeginSubPass(nativeArray2);
							m_LastBeginSubpassPassIndex = renderPassQueueIndex;
						}
					}
				}
				else
				{
					if (PassHasInputAttachments(renderPass))
					{
						global::UnityEngine.Debug.LogWarning("First pass in a RenderPass should not have input attachments.");
					}
					int samples = global::System.Math.Max(renderPassDescriptor.samples, 1);
					context2 = context;
					context2.BeginRenderPass(renderPassDescriptor.w, renderPassDescriptor.h, samples, nativeArray, (num4 != 0) ? (-1) : ((num3 != 0) ? num2 : 0));
					nativeArray.Dispose();
					context2.BeginSubPass(nativeArray2);
					m_LastBeginSubpassPassIndex = renderPassQueueIndex;
				}
				nativeArray2.Dispose();
				renderPass.Execute(context2, ref renderingData);
				context2.ExecuteCommandBuffer(renderingData.commandBuffer);
				renderingData.commandBuffer.Clear();
				if (validPassIndexCount != 1)
				{
					if (array[validPassIndexCount + -1] == renderPassQueueIndex)
					{
						context2.EndSubPass();
						context2.EndRenderPass();
						m_LastBeginSubpassPassIndex = 0;
					}
				}
				else
				{
					context2.EndSubPass();
					context2.EndRenderPass();
					m_LastBeginSubpassPassIndex = 0;
				}
				global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors2 = m_ActiveColorAttachmentDescriptors;
				long num9 = 0L;
				int num10 = -32;
				while (num9 < activeColorAttachmentDescriptors2.Length)
				{
					global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment = RenderingUtils.emptyAttachment;
					if ((uint)num9 >= (uint)activeColorAttachmentDescriptors2.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					activeColorAttachmentDescriptors2[(nint)num9] = emptyAttachment;
					bool[] isActiveColorAttachmentTransient = m_IsActiveColorAttachmentTransient;
					if ((uint)num9 >= (uint)isActiveColorAttachmentTransient.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					isActiveColorAttachmentTransient[(nint)(num10 + 32L)] = false;
					activeColorAttachmentDescriptors2 = m_ActiveColorAttachmentDescriptors;
					num9++;
					num10++;
				}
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
			m_ActiveDepthAttachmentDescriptor = RenderingUtils.emptyAttachment;
			profilingScope.Dispose();
		}

		internal unsafe void SetupInputAttachmentIndices(ScriptableRenderPass pass)
		{
			int validInputAttachmentCount = GetValidInputAttachmentCount(pass);
			global::Unity.Collections.NativeArray<int> nativeArray = default;
			pass.m_InputAttachmentIndices = new global::Unity.Collections.NativeArray<int>(validInputAttachmentCount, global::Unity.Collections.Allocator.Temp);
			if (validInputAttachmentCount < 1)
			{
				return;
			}
			long num = 0L;
			int num2 = 0;
			while (true)
			{
				int num3 = FindAttachmentDescriptorIndexInList(pass.m_InputAttachments[(nint)num], m_ActiveColorAttachmentDescriptors);
				*(int*)((byte*)global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(pass.m_InputAttachmentIndices) + (num & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int)) = num3;
				if (num3 != -1)
				{
					bool[] isActiveColorAttachmentTransient = m_IsActiveColorAttachmentTransient;
					if (!isActiveColorAttachmentTransient[num3])
					{
						isActiveColorAttachmentTransient[num3] = pass.IsInputAttachmentTransient(num2);
					}
				}
				else
				{
					global::UnityEngine.Debug.LogWarning("RenderPass Input attachment not found in the current RenderPass");
				}
				if ((uint)validInputAttachmentCount == num + 1L)
				{
					break;
				}
				num++;
				num2++;
			}
		}

		internal void SetupTransientInputAttachments(int attachmentCount)
		{
			if (attachmentCount < 1)
			{
				return;
			}
			long num = 0L;
			int num2 = -32;
			while (true)
			{
				bool[] isActiveColorAttachmentTransient = m_IsActiveColorAttachmentTransient;
				if ((uint)num >= (uint)isActiveColorAttachmentTransient.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				if (isActiveColorAttachmentTransient[(nint)(num2 + 32L)])
				{
					global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors = m_ActiveColorAttachmentDescriptors;
					if ((uint)num >= (uint)activeColorAttachmentDescriptors.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					activeColorAttachmentDescriptors[(nint)num].loadAction = global::UnityEngine.Rendering.RenderBufferLoadAction.DontCare;
					global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors2 = m_ActiveColorAttachmentDescriptors;
					if ((uint)num >= (uint)activeColorAttachmentDescriptors2.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					activeColorAttachmentDescriptors2[(nint)num].storeAction = global::UnityEngine.Rendering.RenderBufferStoreAction.DontCare;
					global::UnityEngine.Rendering.AttachmentDescriptor[] activeColorAttachmentDescriptors3 = m_ActiveColorAttachmentDescriptors;
					if (activeColorAttachmentDescriptors3 == null)
					{
						throw new global::System.NullReferenceException();
					}
					global::UnityEngine.Rendering.RenderTargetIdentifier loadStoreTarget = global::UnityEngine.Rendering.BuiltinRenderTextureType.None;
					if ((uint)num >= (uint)activeColorAttachmentDescriptors3.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					activeColorAttachmentDescriptors3[(nint)num].loadStoreTarget = loadStoreTarget;
				}
				if ((uint)attachmentCount == num + 1L)
				{
					break;
				}
				num++;
				num2++;
			}
		}

		internal static uint GetSubPassAttachmentIndicesCount(ScriptableRenderPass pass)
		{
			uint num = 0u;
			global::Unity.Collections.NativeArray<int>.Enumerator enumerator = pass.m_ColorAttachmentIndices.GetEnumerator();
			try
			{
				while (enumerator.MoveNext())
				{
					if (enumerator.Current >= 0)
					{
						num++;
					}
				}
				return num;
			}
			finally
			{
				enumerator.Dispose();
			}
		}

		internal unsafe static bool AreAttachmentIndicesCompatible(ScriptableRenderPass lastSubPass, ScriptableRenderPass currentSubPass)
		{
			uint subPassAttachmentIndicesCount = GetSubPassAttachmentIndicesCount(lastSubPass);
			uint subPassAttachmentIndicesCount2 = GetSubPassAttachmentIndicesCount(currentSubPass);
			if (subPassAttachmentIndicesCount2 > subPassAttachmentIndicesCount)
			{
				return false;
			}
			int num3;
			if (subPassAttachmentIndicesCount2 != 0)
			{
				long num = 0L;
				int num2 = 0;
				num3 = 0;
				while (true)
				{
					if (subPassAttachmentIndicesCount != 0)
					{
						void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(currentSubPass.m_ColorAttachmentIndices);
						void* unsafeBufferPointerWithoutChecks2 = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(lastSubPass.m_ColorAttachmentIndices);
						int num4 = *(int*)((byte*)unsafeBufferPointerWithoutChecks + (num & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
						long num5 = 0L;
						int num6 = 1;
						int num7;
						while (true)
						{
							num7 = *(int*)((byte*)unsafeBufferPointerWithoutChecks2 + (num5 & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
							if (num6 >= subPassAttachmentIndicesCount)
							{
								break;
							}
							long num8 = num6;
							int num9 = num6 + 1;
							num3 = ((num4 == num7) ? (num3 + 1) : num3);
							num6 = num9;
							num5 = num8;
						}
						num3 = ((num4 == num7) ? (num3 + 1) : num3);
					}
					if (num2 + 1 >= subPassAttachmentIndicesCount2)
					{
						break;
					}
					num = num2 + 1;
					num2++;
				}
			}
			else
			{
				num3 = 0;
			}
			return num3 == (int)subPassAttachmentIndicesCount2;
		}

		internal static uint GetValidColorAttachmentCount(global::UnityEngine.Rendering.AttachmentDescriptor[] colorAttachments)
		{
			if (colorAttachments != null)
			{
				int num = colorAttachments.Length;
				if (num < 1)
				{
					return 0u;
				}
				long num2 = 0L;
				uint num3 = (uint)num;
				int num4 = 0;
				bool flag;
				while (true)
				{
					if ((uint)num2 >= num3)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					flag = colorAttachments[(nint)num2] != RenderingUtils.emptyAttachment;
					int num5 = colorAttachments.Length;
					if (num2 + 1L >= num5)
					{
						break;
					}
					num2++;
					num3 = (uint)num5;
					num4 += (flag ? 1 : 0);
				}
				return (uint)num4 + (flag ? 1u : 0u);
			}
			return 0u;
		}

		internal static int GetValidInputAttachmentCount(ScriptableRenderPass renderPass)
		{
			global::UnityEngine.Rendering.RTHandle[] inputAttachments = renderPass.m_InputAttachments;
			int num = inputAttachments.Length;
			if (num == 8)
			{
				long num2 = 0L;
				num = 0;
				while (true)
				{
					if (inputAttachments[(nint)num2] == null)
					{
						return num;
					}
					if (num == 7)
					{
						break;
					}
					num2++;
					num++;
				}
				num = 8;
			}
			return num;
		}

		internal static int FindAttachmentDescriptorIndexInList(int attachmentIdx, global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor, global::UnityEngine.Rendering.AttachmentDescriptor[] attachmentDescriptors)
		{
			int num;
			if ((uint)attachmentIdx >> 31 << 31 == 0)
			{
				num = 0;
				long num2 = 0L;
				global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor2 = attachmentDescriptor;
				while (true)
				{
					if ((uint)num >= (uint)attachmentDescriptors.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					global::UnityEngine.Rendering.AttachmentDescriptor attachmentDescriptor3 = attachmentDescriptors[(nint)num2];
					if (attachmentDescriptor3.loadStoreTarget == attachmentDescriptor2.loadStoreTarget && attachmentDescriptor3.graphicsFormat == attachmentDescriptor2.graphicsFormat)
					{
						break;
					}
					if (num + 1 <= attachmentIdx)
					{
						num2 = (uint)(num + 1);
						num++;
						continue;
					}
					num = -1;
					break;
				}
			}
			else
			{
				num = -1;
			}
			return num;
		}

		internal static int FindAttachmentDescriptorIndexInList(global::UnityEngine.Rendering.RenderTargetIdentifier target, global::UnityEngine.Rendering.AttachmentDescriptor[] attachmentDescriptors)
		{
			int num = attachmentDescriptors.Length;
			int num4;
			if (num >= 1)
			{
				long num2 = 0L;
				uint num3 = (uint)num;
				num4 = 0;
				while (true)
				{
					if ((uint)num2 >= num3)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					if (((global::UnityEngine.Rendering.AttachmentDescriptor)attachmentDescriptors[(nint)num2]).loadStoreTarget == target)
					{
						break;
					}
					int num5 = attachmentDescriptors.Length;
					if (num2 + 1L < num5)
					{
						num2++;
						num3 = (uint)num5;
						num4++;
						continue;
					}
					num4 = -1;
					break;
				}
			}
			else
			{
				num4 = -1;
			}
			return num4;
		}

		internal static int GetValidPassIndexCount(int[] array)
		{
			int num;
			if (array == null)
			{
				num = 0;
			}
			else
			{
				int num2 = array.Length;
				if (num2 < 1)
				{
					return num2 + -1;
				}
				long num3 = 0L;
				num = 0;
				while (array[(nint)num3] != -1)
				{
					if (num + 1 < num2)
					{
						num3++;
						num++;
						continue;
					}
					num = num2 + -1;
					break;
				}
			}
			return num;
		}

		internal static global::UnityEngine.Rendering.RTHandle GetFirstAllocatedRTHandle(ScriptableRenderPass pass)
		{
			int num = 0;
			global::UnityEngine.Rendering.RTHandle[] colorAttachmentHandles = pass.colorAttachmentHandles;
			while (num < colorAttachmentHandles.Length)
			{
				if (!(colorAttachmentHandles[num].rt != null))
				{
					colorAttachmentHandles = pass.colorAttachmentHandles;
					num++;
					continue;
				}
				return pass.colorAttachmentHandles[num];
			}
			return colorAttachmentHandles[0];
		}

		internal static bool PassHasInputAttachments(ScriptableRenderPass renderPass)
		{
			global::UnityEngine.Rendering.RTHandle[] inputAttachments = renderPass.m_InputAttachments;
			if (inputAttachments.Length == 8)
			{
				return inputAttachments[0] != null;
			}
			return true;
		}

		internal static global::UnityEngine.Hash128 CreateRenderPassHash(int width, int height, int depthID, int sample, uint hashIndex)
		{
			global::UnityEngine.Hash128 hash = default;
			return new global::UnityEngine.Hash128((uint)(height + ((width & 0xFFFFFFF) << 4)), (uint)depthID, (uint)sample, hashIndex);
		}

		internal static global::UnityEngine.Hash128 CreateRenderPassHash(RenderPassDescriptor desc, uint hashIndex)
		{
			global::UnityEngine.Hash128 hash = default;
			return new global::UnityEngine.Hash128((uint)(desc.h + ((desc.w & 0xFFFFFFF) << 4)), (uint)desc.depthID, (uint)desc.samples, hashIndex);
		}

		private RenderPassDescriptor InitializeRenderPassDescriptor(ref CameraData cameraData, ScriptableRenderPass renderPass)
		{
			global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor;
			if (renderPass.overrideCameraTarget && (!(renderPass.colorAttachmentHandle.rt == null) || !(renderPass.depthAttachmentHandle.rt == null)))
			{
				global::UnityEngine.Rendering.RTHandle firstAllocatedRTHandle = GetFirstAllocatedRTHandle(renderPass);
				renderTextureDescriptor = ((!(firstAllocatedRTHandle.rt != null)) ? renderPass.depthAttachmentHandle.rt.descriptor : firstAllocatedRTHandle.rt.descriptor);
			}
			else
			{
				renderTextureDescriptor = cameraData.cameraTargetDescriptor;
				if (cameraData.targetTexture != null)
				{
					int pixelWidth = cameraData.pixelWidth;
					int pixelHeight = cameraData.pixelHeight;
					global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor2 = renderTextureDescriptor;
					renderTextureDescriptor2.width = pixelWidth;
					renderTextureDescriptor2.height = pixelHeight;
					renderTextureDescriptor = renderTextureDescriptor2;
				}
			}
			global::UnityEngine.Rendering.RTHandle rTHandle = ((!renderPass.overrideCameraTarget) ? cameraDepthTargetHandle : renderPass.depthAttachmentHandle);
			if (renderTextureDescriptor.graphicsFormat == global::UnityEngine.Experimental.Rendering.GraphicsFormat.None && renderTextureDescriptor.depthStencilFormat != global::UnityEngine.Experimental.Rendering.GraphicsFormat.None)
			{
				int hashCode = renderPass.colorAttachmentHandle.GetHashCode();
				return new RenderPassDescriptor
				{
					w = renderTextureDescriptor.width,
					h = renderTextureDescriptor.height,
					samples = renderTextureDescriptor.msaaSamples,
					depthID = hashCode
				};
			}
			int hashCode2 = rTHandle.GetHashCode();
			return new RenderPassDescriptor
			{
				w = renderTextureDescriptor.width,
				h = renderTextureDescriptor.height,
				samples = renderTextureDescriptor.msaaSamples,
				depthID = hashCode2
			};
		}

		public virtual int SupportedCameraStackingTypes()
		{
			return 0;
		}

		public bool SupportsCameraStackingType(CameraRenderType cameraRenderType)
		{
			return (((uint)SupportedCameraStackingTypes() >> (int)cameraRenderType) & 1) != 0;
		}

		public static void SetCameraMatrices(global::UnityEngine.Rendering.CommandBuffer cmd, ref CameraData cameraData, bool setInverseMatrices)
		{
			SetCameraMatrices(cmd, ref cameraData, setInverseMatrices, cameraData.IsCameraProjectionMatrixFlipped());
		}

		internal static void SetCameraMatrices(global::UnityEngine.Rendering.CommandBuffer cmd, ref CameraData cameraData, bool setInverseMatrices, bool isTargetFlipped)
		{
			if (cameraData.xr.enabled)
			{
				cameraData.PushBuiltinShaderConstantsXR(cmd, renderIntoTexture: false);
				XRSystemUniversal.MarkShaderProperties(cmd, cameraData.xrUniversal, renderIntoTexture: false);
				return;
			}
			global::UnityEngine.Matrix4x4 viewMatrix = cameraData.GetViewMatrix();
			cmd.SetViewProjectionMatrices(viewMatrix, cameraData.GetProjectionMatrix());
			if (setInverseMatrices)
			{
				global::UnityEngine.Matrix4x4 gPUProjectionMatrix = cameraData.GetGPUProjectionMatrix(isTargetFlipped);
				global::UnityEngine.Matrix4x4 matrix4x = gPUProjectionMatrix * viewMatrix;
				global::UnityEngine.Matrix4x4 matrix4x2 = global::UnityEngine.Matrix4x4.Inverse(viewMatrix);
				global::UnityEngine.Matrix4x4 matrix4x3 = global::UnityEngine.Matrix4x4.Inverse(gPUProjectionMatrix);
				global::UnityEngine.Matrix4x4 value = matrix4x2 * matrix4x3;
				global::UnityEngine.Matrix4x4 value2 = global::UnityEngine.Matrix4x4.Scale(new global::UnityEngine.Vector3
				{
					x = 1f,
					y = 1f,
					z = -1f
				}) * viewMatrix;
				global::UnityEngine.Matrix4x4 inverse = value2.inverse;
				cmd.SetGlobalMatrix(ShaderPropertyId.worldToCameraMatrix, value2);
				cmd.SetGlobalMatrix(ShaderPropertyId.cameraToWorldMatrix, inverse);
				cmd.SetGlobalMatrix(ShaderPropertyId.inverseViewMatrix, matrix4x2);
				cmd.SetGlobalMatrix(ShaderPropertyId.inverseProjectionMatrix, matrix4x3);
				cmd.SetGlobalMatrix(ShaderPropertyId.inverseViewAndProjectionMatrix, value);
			}
		}

		private void SetPerCameraShaderVariables(global::UnityEngine.Rendering.CommandBuffer cmd, ref CameraData cameraData)
		{
			SetPerCameraShaderVariables(cmd, ref cameraData, cameraData.IsCameraProjectionMatrixFlipped());
		}

		private void SetPerCameraShaderVariables(global::UnityEngine.Rendering.CommandBuffer cmd, ref CameraData cameraData, bool isTargetFlipped)
		{
			global::UnityEngine.Rendering.ProfilingSampler setPerCameraShaderVariables = Profiling.setPerCameraShaderVariables;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, setPerCameraShaderVariables))
			{
				global::UnityEngine.Camera camera = cameraData.camera;
				int width = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).width;
				int height = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).height;
				int num = camera.pixelWidth;
				int num2 = camera.pixelHeight;
				if (cameraData.xr.enabled)
				{
					num = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).width;
					num2 = ((global::UnityEngine.RenderTextureDescriptor)cameraData.cameraTargetDescriptor).height;
					useRenderPassEnabled = false;
				}
				float num3;
				float num4;
				if (!camera.allowDynamicResolution)
				{
					num3 = width;
					num4 = height;
				}
				else
				{
					float widthScaleFactor = global::UnityEngine.ScalableBufferManager.widthScaleFactor;
					float heightScaleFactor = global::UnityEngine.ScalableBufferManager.heightScaleFactor;
					num3 = widthScaleFactor * (float)width;
					num4 = heightScaleFactor * (float)height;
				}
				float nearClipPlane = camera.nearClipPlane;
				float farClipPlane = camera.farClipPlane;
				float epsilon = global::UnityEngine.Mathf.Epsilon;
				bool orthographic = camera.orthographic;
				float w;
				float z;
				float y;
				float x;
				if (!global::UnityEngine.SystemInfo.usesReversedZBuffer)
				{
					float num5 = global::System.Math.Abs(0f - nearClipPlane);
					float num6 = global::System.Math.Abs(nearClipPlane);
					float num7 = 0f;
					float num8 = num6;
					uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num8);
					uint num10 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
					float num16;
					if (((num8 == num7) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 & num10)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num10 & 0x7FFFFFFF) > 2139095040 && (num10 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? (((num10 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num10)) : (((num10 & 0x7FFFFFFF) > 2139095040) ? (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num9)) : ((!(num8 > num7)) ? num7 : num8)))))) * 1E-06f > epsilon * 8f)
					{
						float num11 = global::System.Math.Abs(nearClipPlane);
						float num12 = 0f;
						float num13 = num11;
						uint num14 = (uint)global::System.BitConverter.SingleToInt32Bits(num13);
						uint num15 = (uint)global::System.BitConverter.SingleToInt32Bits(num12);
						num16 = ((num13 == num12) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 & num15)) : (((num14 & 0x7FFFFFFF) > 2139095040 && (num14 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : (((num15 & 0x7FFFFFFF) > 2139095040 && (num15 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num15 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040) ? (((num15 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num15)) : (((num15 & 0x7FFFFFFF) > 2139095040) ? (((num14 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num15 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num14)) : ((!(num13 > num12)) ? num12 : num13)))))) * 1E-06f;
					}
					else
					{
						num16 = epsilon * 8f;
					}
					float num17 = 1f - farClipPlane * ((!(num5 < num16)) ? (1f / nearClipPlane) : 0f);
					float num18 = global::System.Math.Abs(0f - nearClipPlane);
					float num19 = global::System.Math.Abs(nearClipPlane);
					float num20 = 0f;
					float num21 = num19;
					uint num22 = (uint)global::System.BitConverter.SingleToInt32Bits(num21);
					uint num23 = (uint)global::System.BitConverter.SingleToInt32Bits(num20);
					float num29;
					if (((num21 == num20) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 & num23)) : (((num22 & 0x7FFFFFFF) > 2139095040 && (num22 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 | 0x400000)) : (((num23 & 0x7FFFFFFF) > 2139095040 && (num23 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : (((num22 & 0x7FFFFFFF) > 2139095040) ? (((num23 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num23)) : (((num23 & 0x7FFFFFFF) > 2139095040) ? (((num22 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num22)) : ((!(num21 > num20)) ? num20 : num21)))))) * 1E-06f > epsilon * 8f)
					{
						float num24 = global::System.Math.Abs(nearClipPlane);
						float num25 = 0f;
						float num26 = num24;
						uint num27 = (uint)global::System.BitConverter.SingleToInt32Bits(num26);
						uint num28 = (uint)global::System.BitConverter.SingleToInt32Bits(num25);
						num29 = ((num26 == num25) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 & num28)) : (((num27 & 0x7FFFFFFF) > 2139095040 && (num27 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 | 0x400000)) : (((num28 & 0x7FFFFFFF) > 2139095040 && (num28 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : (((num27 & 0x7FFFFFFF) > 2139095040) ? (((num28 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num28)) : (((num28 & 0x7FFFFFFF) > 2139095040) ? (((num27 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num27)) : ((!(num26 > num25)) ? num25 : num26)))))) * 1E-06f;
					}
					else
					{
						num29 = epsilon * 8f;
					}
					float num30 = farClipPlane * ((!(num18 < num29)) ? (1f / nearClipPlane) : 0f);
					float num31 = global::System.Math.Abs(0f - nearClipPlane);
					float num32 = global::System.Math.Abs(nearClipPlane);
					float num33 = 0f;
					float num34 = num32;
					uint num35 = (uint)global::System.BitConverter.SingleToInt32Bits(num34);
					uint num36 = (uint)global::System.BitConverter.SingleToInt32Bits(num33);
					float num42;
					if (((num34 == num33) ? global::System.BitConverter.Int32BitsToSingle((int)(num35 & num36)) : (((num35 & 0x7FFFFFFF) > 2139095040 && (num35 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num35 | 0x400000)) : (((num36 & 0x7FFFFFFF) > 2139095040 && (num36 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num36 | 0x400000)) : (((num35 & 0x7FFFFFFF) > 2139095040) ? (((num36 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num35 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num36)) : (((num36 & 0x7FFFFFFF) > 2139095040) ? (((num35 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num36 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num35)) : ((!(num34 > num33)) ? num33 : num34)))))) * 1E-06f > epsilon * 8f)
					{
						float num37 = global::System.Math.Abs(nearClipPlane);
						float num38 = 0f;
						float num39 = num37;
						uint num40 = (uint)global::System.BitConverter.SingleToInt32Bits(num39);
						uint num41 = (uint)global::System.BitConverter.SingleToInt32Bits(num38);
						num42 = ((num39 == num38) ? global::System.BitConverter.Int32BitsToSingle((int)(num40 & num41)) : (((num40 & 0x7FFFFFFF) > 2139095040 && (num40 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num40 | 0x400000)) : (((num41 & 0x7FFFFFFF) > 2139095040 && (num41 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num41 | 0x400000)) : (((num40 & 0x7FFFFFFF) > 2139095040) ? (((num41 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num40 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num41)) : (((num41 & 0x7FFFFFFF) > 2139095040) ? (((num40 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num41 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num40)) : ((!(num39 > num38)) ? num38 : num39)))))) * 1E-06f;
					}
					else
					{
						num42 = epsilon * 8f;
					}
					float num43 = 1f - farClipPlane * ((!(num31 < num42)) ? (1f / nearClipPlane) : 0f);
					float num44 = global::System.Math.Abs(0f - farClipPlane);
					float num45 = global::System.Math.Abs(farClipPlane);
					float num46 = 0f;
					float num47 = num45;
					uint num48 = (uint)global::System.BitConverter.SingleToInt32Bits(num47);
					uint num49 = (uint)global::System.BitConverter.SingleToInt32Bits(num46);
					float num55;
					if (((num47 == num46) ? global::System.BitConverter.Int32BitsToSingle((int)(num48 & num49)) : (((num48 & 0x7FFFFFFF) > 2139095040 && (num48 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num48 | 0x400000)) : (((num49 & 0x7FFFFFFF) > 2139095040 && (num49 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num49 | 0x400000)) : (((num48 & 0x7FFFFFFF) > 2139095040) ? (((num49 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num48 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num49)) : (((num49 & 0x7FFFFFFF) > 2139095040) ? (((num48 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num49 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num48)) : ((!(num47 > num46)) ? num46 : num47)))))) * 1E-06f > epsilon * 8f)
					{
						float num50 = global::System.Math.Abs(farClipPlane);
						float num51 = 0f;
						float num52 = num50;
						uint num53 = (uint)global::System.BitConverter.SingleToInt32Bits(num52);
						uint num54 = (uint)global::System.BitConverter.SingleToInt32Bits(num51);
						num55 = ((num52 == num51) ? global::System.BitConverter.Int32BitsToSingle((int)(num53 & num54)) : (((num53 & 0x7FFFFFFF) > 2139095040 && (num53 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num53 | 0x400000)) : (((num54 & 0x7FFFFFFF) > 2139095040 && (num54 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num54 | 0x400000)) : (((num53 & 0x7FFFFFFF) > 2139095040) ? (((num54 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num53 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num54)) : (((num54 & 0x7FFFFFFF) > 2139095040) ? (((num53 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num54 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num53)) : ((!(num52 > num51)) ? num51 : num52)))))) * 1E-06f;
					}
					else
					{
						num55 = epsilon * 8f;
					}
					float num56 = num43 * ((!(num44 < num55)) ? (1f / farClipPlane) : 0f);
					float num57 = global::System.Math.Abs(0f - nearClipPlane);
					float num58 = global::System.Math.Abs(nearClipPlane);
					float num59 = 0f;
					float num60 = num58;
					uint num61 = (uint)global::System.BitConverter.SingleToInt32Bits(num60);
					uint num62 = (uint)global::System.BitConverter.SingleToInt32Bits(num59);
					float num68;
					if (((num60 == num59) ? global::System.BitConverter.Int32BitsToSingle((int)(num61 & num62)) : (((num61 & 0x7FFFFFFF) > 2139095040 && (num61 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num61 | 0x400000)) : (((num62 & 0x7FFFFFFF) > 2139095040 && (num62 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num62 | 0x400000)) : (((num61 & 0x7FFFFFFF) > 2139095040) ? (((num62 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num61 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num62)) : (((num62 & 0x7FFFFFFF) > 2139095040) ? (((num61 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num62 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num61)) : ((!(num60 > num59)) ? num59 : num60)))))) * 1E-06f > epsilon * 8f)
					{
						float num63 = global::System.Math.Abs(nearClipPlane);
						float num64 = 0f;
						float num65 = num63;
						uint num66 = (uint)global::System.BitConverter.SingleToInt32Bits(num65);
						uint num67 = (uint)global::System.BitConverter.SingleToInt32Bits(num64);
						num68 = ((num65 == num64) ? global::System.BitConverter.Int32BitsToSingle((int)(num66 & num67)) : (((num66 & 0x7FFFFFFF) > 2139095040 && (num66 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num66 | 0x400000)) : (((num67 & 0x7FFFFFFF) > 2139095040 && (num67 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num67 | 0x400000)) : (((num66 & 0x7FFFFFFF) > 2139095040) ? (((num67 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num66 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num67)) : (((num67 & 0x7FFFFFFF) > 2139095040) ? (((num66 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num67 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num66)) : ((!(num65 > num64)) ? num64 : num65)))))) * 1E-06f;
					}
					else
					{
						num68 = epsilon * 8f;
					}
					float num69 = farClipPlane * ((!(num57 < num68)) ? (1f / nearClipPlane) : 0f);
					float num70 = global::System.Math.Abs(0f - farClipPlane);
					float num71 = global::System.Math.Abs(farClipPlane);
					float num72 = 0f;
					float num73 = num71;
					uint num74 = (uint)global::System.BitConverter.SingleToInt32Bits(num73);
					uint num75 = (uint)global::System.BitConverter.SingleToInt32Bits(num72);
					float num81;
					if (((num73 == num72) ? global::System.BitConverter.Int32BitsToSingle((int)(num74 & num75)) : (((num74 & 0x7FFFFFFF) > 2139095040 && (num74 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num74 | 0x400000)) : (((num75 & 0x7FFFFFFF) > 2139095040 && (num75 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num75 | 0x400000)) : (((num74 & 0x7FFFFFFF) > 2139095040) ? (((num75 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num74 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num75)) : (((num75 & 0x7FFFFFFF) > 2139095040) ? (((num74 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num75 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num74)) : ((!(num73 > num72)) ? num72 : num73)))))) * 1E-06f > epsilon * 8f)
					{
						float num76 = global::System.Math.Abs(farClipPlane);
						float num77 = 0f;
						float num78 = num76;
						uint num79 = (uint)global::System.BitConverter.SingleToInt32Bits(num78);
						uint num80 = (uint)global::System.BitConverter.SingleToInt32Bits(num77);
						num81 = ((num78 == num77) ? global::System.BitConverter.Int32BitsToSingle((int)(num79 & num80)) : (((num79 & 0x7FFFFFFF) > 2139095040 && (num79 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num79 | 0x400000)) : (((num80 & 0x7FFFFFFF) > 2139095040 && (num80 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num80 | 0x400000)) : (((num79 & 0x7FFFFFFF) > 2139095040) ? (((num80 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num79 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num80)) : (((num80 & 0x7FFFFFFF) > 2139095040) ? (((num79 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num80 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num79)) : ((!(num78 > num77)) ? num77 : num78)))))) * 1E-06f;
					}
					else
					{
						num81 = epsilon * 8f;
					}
					w = num69 * ((!(num70 < num81)) ? (1f / farClipPlane) : 0f);
					z = num56;
					y = num30;
					x = num17;
				}
				else
				{
					float num82 = global::System.Math.Abs(0f - nearClipPlane);
					float num83 = global::System.Math.Abs(nearClipPlane);
					float num84 = 0f;
					float num85 = num83;
					uint num86 = (uint)global::System.BitConverter.SingleToInt32Bits(num85);
					uint num87 = (uint)global::System.BitConverter.SingleToInt32Bits(num84);
					float num93;
					if (((num85 == num84) ? global::System.BitConverter.Int32BitsToSingle((int)(num86 & num87)) : (((num86 & 0x7FFFFFFF) > 2139095040 && (num86 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num86 | 0x400000)) : (((num87 & 0x7FFFFFFF) > 2139095040 && (num87 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num87 | 0x400000)) : (((num86 & 0x7FFFFFFF) > 2139095040) ? (((num87 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num86 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num87)) : (((num87 & 0x7FFFFFFF) > 2139095040) ? (((num86 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num87 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num86)) : ((!(num85 > num84)) ? num84 : num85)))))) * 1E-06f > epsilon * 8f)
					{
						float num88 = global::System.Math.Abs(nearClipPlane);
						float num89 = 0f;
						float num90 = num88;
						uint num91 = (uint)global::System.BitConverter.SingleToInt32Bits(num90);
						uint num92 = (uint)global::System.BitConverter.SingleToInt32Bits(num89);
						num93 = ((num90 == num89) ? global::System.BitConverter.Int32BitsToSingle((int)(num91 & num92)) : (((num91 & 0x7FFFFFFF) > 2139095040 && (num91 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num91 | 0x400000)) : (((num92 & 0x7FFFFFFF) > 2139095040 && (num92 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num92 | 0x400000)) : (((num91 & 0x7FFFFFFF) > 2139095040) ? (((num92 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num91 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num92)) : (((num92 & 0x7FFFFFFF) > 2139095040) ? (((num91 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num92 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num91)) : ((!(num90 > num89)) ? num89 : num90)))))) * 1E-06f;
					}
					else
					{
						num93 = epsilon * 8f;
					}
					float num94 = -(1f - farClipPlane * ((!(num82 < num93)) ? (1f / nearClipPlane) : 0f));
					float num95 = global::System.Math.Abs(0f - nearClipPlane);
					float num96 = global::System.Math.Abs(nearClipPlane);
					float num97 = 0f;
					float num98 = num96;
					uint num99 = (uint)global::System.BitConverter.SingleToInt32Bits(num98);
					uint num100 = (uint)global::System.BitConverter.SingleToInt32Bits(num97);
					float num106;
					if (((num98 == num97) ? global::System.BitConverter.Int32BitsToSingle((int)(num99 & num100)) : (((num99 & 0x7FFFFFFF) > 2139095040 && (num99 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num99 | 0x400000)) : (((num100 & 0x7FFFFFFF) > 2139095040 && (num100 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num100 | 0x400000)) : (((num99 & 0x7FFFFFFF) > 2139095040) ? (((num100 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num99 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num100)) : (((num100 & 0x7FFFFFFF) > 2139095040) ? (((num99 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num100 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num99)) : ((!(num98 > num97)) ? num97 : num98)))))) * 1E-06f > epsilon * 8f)
					{
						float num101 = global::System.Math.Abs(nearClipPlane);
						float num102 = 0f;
						float num103 = num101;
						uint num104 = (uint)global::System.BitConverter.SingleToInt32Bits(num103);
						uint num105 = (uint)global::System.BitConverter.SingleToInt32Bits(num102);
						num106 = ((num103 == num102) ? global::System.BitConverter.Int32BitsToSingle((int)(num104 & num105)) : (((num104 & 0x7FFFFFFF) > 2139095040 && (num104 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num104 | 0x400000)) : (((num105 & 0x7FFFFFFF) > 2139095040 && (num105 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num105 | 0x400000)) : (((num104 & 0x7FFFFFFF) > 2139095040) ? (((num105 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num104 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num105)) : (((num105 & 0x7FFFFFFF) > 2139095040) ? (((num104 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num105 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num104)) : ((!(num103 > num102)) ? num102 : num103)))))) * 1E-06f;
					}
					else
					{
						num106 = epsilon * 8f;
					}
					float num107 = farClipPlane * ((!(num95 < num106)) ? (1f / nearClipPlane) : 0f);
					float num108 = global::System.Math.Abs(0f - nearClipPlane);
					float num109 = global::System.Math.Abs(nearClipPlane);
					float num110 = 0f;
					float num111 = num109;
					uint num112 = (uint)global::System.BitConverter.SingleToInt32Bits(num111);
					uint num113 = (uint)global::System.BitConverter.SingleToInt32Bits(num110);
					float num119;
					if (((num111 == num110) ? global::System.BitConverter.Int32BitsToSingle((int)(num112 & num113)) : (((num112 & 0x7FFFFFFF) > 2139095040 && (num112 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num112 | 0x400000)) : (((num113 & 0x7FFFFFFF) > 2139095040 && (num113 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num113 | 0x400000)) : (((num112 & 0x7FFFFFFF) > 2139095040) ? (((num113 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num112 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num113)) : (((num113 & 0x7FFFFFFF) > 2139095040) ? (((num112 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num113 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num112)) : ((!(num111 > num110)) ? num110 : num111)))))) * 1E-06f > epsilon * 8f)
					{
						float num114 = global::System.Math.Abs(nearClipPlane);
						float num115 = 0f;
						float num116 = num114;
						uint num117 = (uint)global::System.BitConverter.SingleToInt32Bits(num116);
						uint num118 = (uint)global::System.BitConverter.SingleToInt32Bits(num115);
						num119 = ((num116 == num115) ? global::System.BitConverter.Int32BitsToSingle((int)(num117 & num118)) : (((num117 & 0x7FFFFFFF) > 2139095040 && (num117 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num117 | 0x400000)) : (((num118 & 0x7FFFFFFF) > 2139095040 && (num118 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num118 | 0x400000)) : (((num117 & 0x7FFFFFFF) > 2139095040) ? (((num118 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num117 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num118)) : (((num118 & 0x7FFFFFFF) > 2139095040) ? (((num117 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num118 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num117)) : ((!(num116 > num115)) ? num115 : num116)))))) * 1E-06f;
					}
					else
					{
						num119 = epsilon * 8f;
					}
					float num120 = num107 + (1f - farClipPlane * ((!(num108 < num119)) ? (1f / nearClipPlane) : 0f));
					float num121 = global::System.Math.Abs(0f - nearClipPlane);
					float num122 = global::System.Math.Abs(nearClipPlane);
					float num123 = 0f;
					float num124 = num122;
					uint num125 = (uint)global::System.BitConverter.SingleToInt32Bits(num124);
					uint num126 = (uint)global::System.BitConverter.SingleToInt32Bits(num123);
					float num132;
					if (((num124 == num123) ? global::System.BitConverter.Int32BitsToSingle((int)(num125 & num126)) : (((num125 & 0x7FFFFFFF) > 2139095040 && (num125 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num125 | 0x400000)) : (((num126 & 0x7FFFFFFF) > 2139095040 && (num126 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num126 | 0x400000)) : (((num125 & 0x7FFFFFFF) > 2139095040) ? (((num126 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num125 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num126)) : (((num126 & 0x7FFFFFFF) > 2139095040) ? (((num125 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num126 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num125)) : ((!(num124 > num123)) ? num123 : num124)))))) * 1E-06f > epsilon * 8f)
					{
						float num127 = global::System.Math.Abs(nearClipPlane);
						float num128 = 0f;
						float num129 = num127;
						uint num130 = (uint)global::System.BitConverter.SingleToInt32Bits(num129);
						uint num131 = (uint)global::System.BitConverter.SingleToInt32Bits(num128);
						num132 = ((num129 == num128) ? global::System.BitConverter.Int32BitsToSingle((int)(num130 & num131)) : (((num130 & 0x7FFFFFFF) > 2139095040 && (num130 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num130 | 0x400000)) : (((num131 & 0x7FFFFFFF) > 2139095040 && (num131 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num131 | 0x400000)) : (((num130 & 0x7FFFFFFF) > 2139095040) ? (((num131 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num130 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num131)) : (((num131 & 0x7FFFFFFF) > 2139095040) ? (((num130 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num131 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num130)) : ((!(num129 > num128)) ? num128 : num129)))))) * 1E-06f;
					}
					else
					{
						num132 = epsilon * 8f;
					}
					float num133 = 1f - farClipPlane * ((!(num121 < num132)) ? (1f / nearClipPlane) : 0f);
					float num134 = global::System.Math.Abs(0f - farClipPlane);
					float num135 = global::System.Math.Abs(farClipPlane);
					float num136 = 0f;
					float num137 = num135;
					uint num138 = (uint)global::System.BitConverter.SingleToInt32Bits(num137);
					uint num139 = (uint)global::System.BitConverter.SingleToInt32Bits(num136);
					float num145;
					if (((num137 == num136) ? global::System.BitConverter.Int32BitsToSingle((int)(num138 & num139)) : (((num138 & 0x7FFFFFFF) > 2139095040 && (num138 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num138 | 0x400000)) : (((num139 & 0x7FFFFFFF) > 2139095040 && (num139 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num139 | 0x400000)) : (((num138 & 0x7FFFFFFF) > 2139095040) ? (((num139 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num138 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num139)) : (((num139 & 0x7FFFFFFF) > 2139095040) ? (((num138 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num139 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num138)) : ((!(num137 > num136)) ? num136 : num137)))))) * 1E-06f > epsilon * 8f)
					{
						float num140 = global::System.Math.Abs(farClipPlane);
						float num141 = 0f;
						float num142 = num140;
						uint num143 = (uint)global::System.BitConverter.SingleToInt32Bits(num142);
						uint num144 = (uint)global::System.BitConverter.SingleToInt32Bits(num141);
						num145 = ((num142 == num141) ? global::System.BitConverter.Int32BitsToSingle((int)(num143 & num144)) : (((num143 & 0x7FFFFFFF) > 2139095040 && (num143 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num143 | 0x400000)) : (((num144 & 0x7FFFFFFF) > 2139095040 && (num144 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num144 | 0x400000)) : (((num143 & 0x7FFFFFFF) > 2139095040) ? (((num144 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num143 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num144)) : (((num144 & 0x7FFFFFFF) > 2139095040) ? (((num143 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num144 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num143)) : ((!(num142 > num141)) ? num141 : num142)))))) * 1E-06f;
					}
					else
					{
						num145 = epsilon * 8f;
					}
					float num146 = -(num133 * ((!(num134 < num145)) ? (1f / farClipPlane) : 0f));
					float num147 = global::System.Math.Abs(0f - nearClipPlane);
					float num148 = global::System.Math.Abs(nearClipPlane);
					float num149 = 0f;
					float num150 = num148;
					uint num151 = (uint)global::System.BitConverter.SingleToInt32Bits(num150);
					uint num152 = (uint)global::System.BitConverter.SingleToInt32Bits(num149);
					float num158;
					if (((num150 == num149) ? global::System.BitConverter.Int32BitsToSingle((int)(num151 & num152)) : (((num151 & 0x7FFFFFFF) > 2139095040 && (num151 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num151 | 0x400000)) : (((num152 & 0x7FFFFFFF) > 2139095040 && (num152 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num152 | 0x400000)) : (((num151 & 0x7FFFFFFF) > 2139095040) ? (((num152 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num151 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num152)) : (((num152 & 0x7FFFFFFF) > 2139095040) ? (((num151 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num152 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num151)) : ((!(num150 > num149)) ? num149 : num150)))))) * 1E-06f > epsilon * 8f)
					{
						float num153 = global::System.Math.Abs(nearClipPlane);
						float num154 = 0f;
						float num155 = num153;
						uint num156 = (uint)global::System.BitConverter.SingleToInt32Bits(num155);
						uint num157 = (uint)global::System.BitConverter.SingleToInt32Bits(num154);
						num158 = ((num155 == num154) ? global::System.BitConverter.Int32BitsToSingle((int)(num156 & num157)) : (((num156 & 0x7FFFFFFF) > 2139095040 && (num156 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num156 | 0x400000)) : (((num157 & 0x7FFFFFFF) > 2139095040 && (num157 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num157 | 0x400000)) : (((num156 & 0x7FFFFFFF) > 2139095040) ? (((num157 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num156 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num157)) : (((num157 & 0x7FFFFFFF) > 2139095040) ? (((num156 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num157 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num156)) : ((!(num155 > num154)) ? num154 : num155)))))) * 1E-06f;
					}
					else
					{
						num158 = epsilon * 8f;
					}
					float num159 = farClipPlane * ((!(num147 < num158)) ? (1f / nearClipPlane) : 0f);
					float num160 = global::System.Math.Abs(0f - farClipPlane);
					float num161 = global::System.Math.Abs(farClipPlane);
					float num162 = 0f;
					float num163 = num161;
					uint num164 = (uint)global::System.BitConverter.SingleToInt32Bits(num163);
					uint num165 = (uint)global::System.BitConverter.SingleToInt32Bits(num162);
					float num171;
					if (((num163 == num162) ? global::System.BitConverter.Int32BitsToSingle((int)(num164 & num165)) : (((num164 & 0x7FFFFFFF) > 2139095040 && (num164 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num164 | 0x400000)) : (((num165 & 0x7FFFFFFF) > 2139095040 && (num165 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num165 | 0x400000)) : (((num164 & 0x7FFFFFFF) > 2139095040) ? (((num165 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num164 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num165)) : (((num165 & 0x7FFFFFFF) > 2139095040) ? (((num164 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num165 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num164)) : ((!(num163 > num162)) ? num162 : num163)))))) * 1E-06f > epsilon * 8f)
					{
						float num166 = global::System.Math.Abs(farClipPlane);
						float num167 = 0f;
						float num168 = num166;
						uint num169 = (uint)global::System.BitConverter.SingleToInt32Bits(num168);
						uint num170 = (uint)global::System.BitConverter.SingleToInt32Bits(num167);
						num171 = ((num168 == num167) ? global::System.BitConverter.Int32BitsToSingle((int)(num169 & num170)) : (((num169 & 0x7FFFFFFF) > 2139095040 && (num169 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num169 | 0x400000)) : (((num170 & 0x7FFFFFFF) > 2139095040 && (num170 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num170 | 0x400000)) : (((num169 & 0x7FFFFFFF) > 2139095040) ? (((num170 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num169 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num170)) : (((num170 & 0x7FFFFFFF) > 2139095040) ? (((num169 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num170 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num169)) : ((!(num168 > num167)) ? num167 : num168)))))) * 1E-06f;
					}
					else
					{
						num171 = epsilon * 8f;
					}
					float num172 = num159 * ((!(num160 < num171)) ? (1f / farClipPlane) : 0f);
					float num173 = global::System.Math.Abs(0f - nearClipPlane);
					float num174 = global::System.Math.Abs(nearClipPlane);
					float num175 = 0f;
					float num176 = num174;
					uint num177 = (uint)global::System.BitConverter.SingleToInt32Bits(num176);
					uint num178 = (uint)global::System.BitConverter.SingleToInt32Bits(num175);
					float num184;
					if (((num176 == num175) ? global::System.BitConverter.Int32BitsToSingle((int)(num177 & num178)) : (((num177 & 0x7FFFFFFF) > 2139095040 && (num177 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num177 | 0x400000)) : (((num178 & 0x7FFFFFFF) > 2139095040 && (num178 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num178 | 0x400000)) : (((num177 & 0x7FFFFFFF) > 2139095040) ? (((num178 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num177 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num178)) : (((num178 & 0x7FFFFFFF) > 2139095040) ? (((num177 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num178 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num177)) : ((!(num176 > num175)) ? num175 : num176)))))) * 1E-06f > epsilon * 8f)
					{
						float num179 = global::System.Math.Abs(nearClipPlane);
						float num180 = 0f;
						float num181 = num179;
						uint num182 = (uint)global::System.BitConverter.SingleToInt32Bits(num181);
						uint num183 = (uint)global::System.BitConverter.SingleToInt32Bits(num180);
						num184 = ((num181 == num180) ? global::System.BitConverter.Int32BitsToSingle((int)(num182 & num183)) : (((num182 & 0x7FFFFFFF) > 2139095040 && (num182 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num182 | 0x400000)) : (((num183 & 0x7FFFFFFF) > 2139095040 && (num183 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num183 | 0x400000)) : (((num182 & 0x7FFFFFFF) > 2139095040) ? (((num183 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num182 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num183)) : (((num183 & 0x7FFFFFFF) > 2139095040) ? (((num182 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num183 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num182)) : ((!(num181 > num180)) ? num180 : num181)))))) * 1E-06f;
					}
					else
					{
						num184 = epsilon * 8f;
					}
					float num185 = 1f - farClipPlane * ((!(num173 < num184)) ? (1f / nearClipPlane) : 0f);
					float num186 = global::System.Math.Abs(0f - farClipPlane);
					float num187 = global::System.Math.Abs(farClipPlane);
					float num188 = 0f;
					float num189 = num187;
					uint num190 = (uint)global::System.BitConverter.SingleToInt32Bits(num189);
					uint num191 = (uint)global::System.BitConverter.SingleToInt32Bits(num188);
					float num197;
					if (((num189 == num188) ? global::System.BitConverter.Int32BitsToSingle((int)(num190 & num191)) : (((num190 & 0x7FFFFFFF) > 2139095040 && (num190 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num190 | 0x400000)) : (((num191 & 0x7FFFFFFF) > 2139095040 && (num191 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num191 | 0x400000)) : (((num190 & 0x7FFFFFFF) > 2139095040) ? (((num191 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num190 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num191)) : (((num191 & 0x7FFFFFFF) > 2139095040) ? (((num190 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num191 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num190)) : ((!(num189 > num188)) ? num188 : num189)))))) * 1E-06f > epsilon * 8f)
					{
						float num192 = global::System.Math.Abs(farClipPlane);
						float num193 = 0f;
						float num194 = num192;
						uint num195 = (uint)global::System.BitConverter.SingleToInt32Bits(num194);
						uint num196 = (uint)global::System.BitConverter.SingleToInt32Bits(num193);
						num197 = ((num194 == num193) ? global::System.BitConverter.Int32BitsToSingle((int)(num195 & num196)) : (((num195 & 0x7FFFFFFF) > 2139095040 && (num195 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num195 | 0x400000)) : (((num196 & 0x7FFFFFFF) > 2139095040 && (num196 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num196 | 0x400000)) : (((num195 & 0x7FFFFFFF) > 2139095040) ? (((num196 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num195 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num196)) : (((num196 & 0x7FFFFFFF) > 2139095040) ? (((num195 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num196 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num195)) : ((!(num194 > num193)) ? num193 : num194)))))) * 1E-06f;
					}
					else
					{
						num197 = epsilon * 8f;
					}
					w = num172 + num185 * ((!(num186 < num197)) ? (1f / farClipPlane) : 0f);
					z = num146;
					y = num120;
					x = num94;
				}
				int projectionParams = ShaderPropertyId.projectionParams;
				global::UnityEngine.Vector4 value = new global::UnityEngine.Vector4
				{
					x = ((!isTargetFlipped) ? 1f : (-1f)),
					y = nearClipPlane,
					z = farClipPlane
				};
				float num198 = global::System.Math.Abs(0f - farClipPlane);
				float num199 = global::System.Math.Abs(farClipPlane);
				float num200 = 0f;
				float num201 = num199;
				uint num202 = (uint)global::System.BitConverter.SingleToInt32Bits(num201);
				uint num203 = (uint)global::System.BitConverter.SingleToInt32Bits(num200);
				float num209;
				if (((num201 == num200) ? global::System.BitConverter.Int32BitsToSingle((int)(num202 & num203)) : (((num202 & 0x7FFFFFFF) > 2139095040 && (num202 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num202 | 0x400000)) : (((num203 & 0x7FFFFFFF) > 2139095040 && (num203 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num203 | 0x400000)) : (((num202 & 0x7FFFFFFF) > 2139095040) ? (((num203 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num202 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num203)) : (((num203 & 0x7FFFFFFF) > 2139095040) ? (((num202 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num203 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num202)) : ((!(num201 > num200)) ? num200 : num201)))))) * 1E-06f > epsilon * 8f)
				{
					float num204 = global::System.Math.Abs(farClipPlane);
					float num205 = 0f;
					float num206 = num204;
					uint num207 = (uint)global::System.BitConverter.SingleToInt32Bits(num206);
					uint num208 = (uint)global::System.BitConverter.SingleToInt32Bits(num205);
					num209 = ((num206 == num205) ? global::System.BitConverter.Int32BitsToSingle((int)(num207 & num208)) : (((num207 & 0x7FFFFFFF) > 2139095040 && (num207 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num207 | 0x400000)) : (((num208 & 0x7FFFFFFF) > 2139095040 && (num208 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num208 | 0x400000)) : (((num207 & 0x7FFFFFFF) > 2139095040) ? (((num208 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num207 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num208)) : (((num208 & 0x7FFFFFFF) > 2139095040) ? (((num207 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num208 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num207)) : ((!(num206 > num205)) ? num205 : num206)))))) * 1E-06f;
				}
				else
				{
					num209 = epsilon * 8f;
				}
				value.w = ((!(num198 < num209)) ? (1f / farClipPlane) : 0f);
				cmd.SetGlobalVector(projectionParams, value);
				float orthographicSize = camera.orthographicSize;
				float aspectRatio = cameraData.aspectRatio;
				float orthographicSize2 = camera.orthographicSize;
				float x2 = cameraData.worldSpaceCameraPos.x;
				float y2 = cameraData.worldSpaceCameraPos.y;
				float z2 = cameraData.worldSpaceCameraPos.z;
				cmd.SetGlobalVector(ShaderPropertyId.worldSpaceCameraPos, new global::UnityEngine.Vector4
				{
					x = x2,
					y = y2,
					z = z2
				});
				cmd.SetGlobalVector(ShaderPropertyId.screenParams, new global::UnityEngine.Vector4
				{
					x = num,
					y = num2,
					z = 1f / (float)num + 1f,
					w = 1f / (float)num2 + 1f
				});
				cmd.SetGlobalVector(ShaderPropertyId.scaledScreenParams, new global::UnityEngine.Vector4
				{
					x = num3,
					y = num4,
					z = 1f / num3 + 1f,
					w = 1f / num4 + 1f
				});
				cmd.SetGlobalVector(ShaderPropertyId.zBufferParams, new global::UnityEngine.Vector4
				{
					x = x,
					y = y,
					z = z,
					w = w
				});
				cmd.SetGlobalVector(ShaderPropertyId.orthoParams, new global::UnityEngine.Vector4
				{
					x = orthographicSize * aspectRatio,
					y = orthographicSize2,
					w = ((!orthographic) ? 0f : 1f)
				});
				cmd.SetGlobalVector(ShaderPropertyId.screenSize, new global::UnityEngine.Vector4
				{
					x = num3,
					y = num4,
					z = 1f / num3,
					w = 1f / num4
				});
				global::UnityEngine.Rendering.CoreUtils.SetKeyword(cmd, "SCREEN_COORD_OVERRIDE", cameraData.useScreenCoordOverride);
				cmd.SetGlobalVector(ShaderPropertyId.screenSizeOverride, cameraData.screenSizeOverride);
				cmd.SetGlobalVector(ShaderPropertyId.screenCoordScaleBias, cameraData.screenCoordScaleBias);
				float num210 = global::System.Math.Min(global::System.Math.Min(-(float)global::System.Math.Log((float)num / num3, 2.0), 0f), global::System.Math.Min(cameraData.taaSettings.mipBias, 0f));
				int globalMipBias = ShaderPropertyId.globalMipBias;
				float y3 = global::ReSekai.Decompiler.NativeImports.exp2f(num210);
				cmd.SetGlobalVector(globalMipBias, new global::UnityEngine.Vector4
				{
					x = num210,
					y = y3
				});
				SetCameraMatrices(cmd, ref cameraData, setInverseMatrices: true, isTargetFlipped);
			}
		}

		private void SetPerCameraBillboardProperties(global::UnityEngine.Rendering.CommandBuffer cmd, ref CameraData cameraData)
		{
			global::UnityEngine.Matrix4x4 worldToCameraMatrix = cameraData.GetViewMatrix();
			float x = cameraData.worldSpaceCameraPos.x;
			float y = cameraData.worldSpaceCameraPos.y;
			float z = cameraData.worldSpaceCameraPos.z;
			global::UnityEngine.Rendering.CoreUtils.SetKeyword(cmd, "BILLBOARD_FACE_CAMERA_POS", global::UnityEngine.QualitySettings.billboardsFaceCameraPosition);
			CalculateBillboardProperties(in worldToCameraMatrix, out var billboardTangent, out var billboardNormal, out var cameraXZAngle);
			cmd.SetGlobalVector(ShaderPropertyId.billboardNormal, new global::UnityEngine.Vector4
			{
				x = billboardNormal.x,
				y = billboardNormal.y,
				z = billboardNormal.z
			});
			cmd.SetGlobalVector(ShaderPropertyId.billboardTangent, new global::UnityEngine.Vector4
			{
				x = billboardTangent.x,
				y = billboardTangent.y,
				z = billboardTangent.z
			});
			cmd.SetGlobalVector(ShaderPropertyId.billboardCameraParams, new global::UnityEngine.Vector4
			{
				x = x,
				y = y,
				z = z,
				w = cameraXZAngle
			});
		}

		private static void CalculateBillboardProperties(in global::UnityEngine.Matrix4x4 worldToCameraMatrix, out global::UnityEngine.Vector3 billboardTangent, out global::UnityEngine.Vector3 billboardNormal, out float cameraXZAngle)
		{
			global::UnityEngine.Matrix4x4 transpose = worldToCameraMatrix.transpose;
			float y = global::UnityEngine.Vector3.up.y;
			float z = global::UnityEngine.Vector3.up.z;
			float x = global::UnityEngine.Vector3.up.x;
			float epsilon = global::UnityEngine.Mathf.Epsilon;
			float num = global::System.Math.Abs(0f - ((transpose.m02 * y - transpose.m12 * x) * (transpose.m02 * y - transpose.m12 * x) + ((transpose.m12 * z - transpose.m22 * y) * (transpose.m12 * z - transpose.m22 * y) + (transpose.m22 * x - transpose.m02 * z) * (transpose.m22 * x - transpose.m02 * z))));
			float num2 = global::System.Math.Abs((transpose.m02 * y - transpose.m12 * x) * (transpose.m02 * y - transpose.m12 * x) + ((transpose.m12 * z - transpose.m22 * y) * (transpose.m12 * z - transpose.m22 * y) + (transpose.m22 * x - transpose.m02 * z) * (transpose.m22 * x - transpose.m02 * z)));
			float num3 = 0f;
			float num4 = num2;
			uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num4);
			uint num6 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
			float num12;
			if (((num4 == num3) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 & num6)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num6 & 0x7FFFFFFF) > 2139095040 && (num6 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? (((num6 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num6)) : (((num6 & 0x7FFFFFFF) > 2139095040) ? (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num5)) : ((!(num4 > num3)) ? num3 : num4)))))) * 1E-06f > epsilon * 8f)
			{
				float num7 = global::System.Math.Abs((transpose.m02 * y - transpose.m12 * x) * (transpose.m02 * y - transpose.m12 * x) + ((transpose.m12 * z - transpose.m22 * y) * (transpose.m12 * z - transpose.m22 * y) + (transpose.m22 * x - transpose.m02 * z) * (transpose.m22 * x - transpose.m02 * z)));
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
			float num13;
			float num14;
			float num15;
			if (num < num12)
			{
				float m = transpose.m00;
				float m2 = transpose.m10;
				num13 = transpose.m20;
				num14 = m2;
				num15 = m;
			}
			else if ((float)global::System.Math.Sqrt((transpose.m02 * y - transpose.m12 * x) * (transpose.m02 * y - transpose.m12 * x) + ((transpose.m12 * z - transpose.m22 * y) * (transpose.m12 * z - transpose.m22 * y) + (transpose.m22 * x - transpose.m02 * z) * (transpose.m22 * x - transpose.m02 * z))) > 1E-05f)
			{
				float num16 = (transpose.m12 * z - transpose.m22 * y) / (float)global::System.Math.Sqrt((transpose.m02 * y - transpose.m12 * x) * (transpose.m02 * y - transpose.m12 * x) + ((transpose.m12 * z - transpose.m22 * y) * (transpose.m12 * z - transpose.m22 * y) + (transpose.m22 * x - transpose.m02 * z) * (transpose.m22 * x - transpose.m02 * z)));
				float num17 = (transpose.m22 * x - transpose.m02 * z) / (float)global::System.Math.Sqrt((transpose.m02 * y - transpose.m12 * x) * (transpose.m02 * y - transpose.m12 * x) + ((transpose.m12 * z - transpose.m22 * y) * (transpose.m12 * z - transpose.m22 * y) + (transpose.m22 * x - transpose.m02 * z) * (transpose.m22 * x - transpose.m02 * z)));
				num13 = (transpose.m02 * y - transpose.m12 * x) / (float)global::System.Math.Sqrt((transpose.m02 * y - transpose.m12 * x) * (transpose.m02 * y - transpose.m12 * x) + ((transpose.m12 * z - transpose.m22 * y) * (transpose.m12 * z - transpose.m22 * y) + (transpose.m22 * x - transpose.m02 * z) * (transpose.m22 * x - transpose.m02 * z)));
				num14 = num17;
				num15 = num16;
			}
			else
			{
				num15 = global::UnityEngine.Vector3.zero.x;
				num14 = global::UnityEngine.Vector3.zero.y;
				num13 = global::UnityEngine.Vector3.zero.z;
			}
			billboardTangent = new global::UnityEngine.Vector3
			{
				x = num15,
				y = num14,
				z = num13
			};
			billboardNormal = new global::UnityEngine.Vector3
			{
				x = y * num13 - z * num14,
				y = z * num15 - x * num13,
				z = x * num14 - y * num15
			};
			float epsilon2 = global::UnityEngine.Mathf.Epsilon;
			float num18 = global::System.Math.Abs(0f - ((x * num14 - y * num15) * (x * num14 - y * num15) + ((y * num13 - z * num14) * (y * num13 - z * num14) + (z * num15 - x * num13) * (z * num15 - x * num13))));
			float num19 = global::System.Math.Abs((x * num14 - y * num15) * (x * num14 - y * num15) + ((y * num13 - z * num14) * (y * num13 - z * num14) + (z * num15 - x * num13) * (z * num15 - x * num13)));
			float num20 = 0f;
			float num21 = num19;
			uint num22 = (uint)global::System.BitConverter.SingleToInt32Bits(num21);
			uint num23 = (uint)global::System.BitConverter.SingleToInt32Bits(num20);
			float num29;
			if (((num21 == num20) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 & num23)) : (((num22 & 0x7FFFFFFF) > 2139095040 && (num22 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 | 0x400000)) : (((num23 & 0x7FFFFFFF) > 2139095040 && (num23 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : (((num22 & 0x7FFFFFFF) > 2139095040) ? (((num23 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num22 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num23)) : (((num23 & 0x7FFFFFFF) > 2139095040) ? (((num22 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num22)) : ((!(num21 > num20)) ? num20 : num21)))))) * 1E-06f > epsilon2 * 8f)
			{
				float num24 = global::System.Math.Abs((x * num14 - y * num15) * (x * num14 - y * num15) + ((y * num13 - z * num14) * (y * num13 - z * num14) + (z * num15 - x * num13) * (z * num15 - x * num13)));
				float num25 = 0f;
				float num26 = num24;
				uint num27 = (uint)global::System.BitConverter.SingleToInt32Bits(num26);
				uint num28 = (uint)global::System.BitConverter.SingleToInt32Bits(num25);
				num29 = ((num26 == num25) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 & num28)) : (((num27 & 0x7FFFFFFF) > 2139095040 && (num27 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 | 0x400000)) : (((num28 & 0x7FFFFFFF) > 2139095040 && (num28 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : (((num27 & 0x7FFFFFFF) > 2139095040) ? (((num28 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num27 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num28)) : (((num28 & 0x7FFFFFFF) > 2139095040) ? (((num27 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num27)) : ((!(num26 > num25)) ? num25 : num26)))))) * 1E-06f;
			}
			else
			{
				num29 = epsilon2 * 8f;
			}
			float z2;
			float y2;
			float x2;
			if (num18 < num29)
			{
				float m3 = transpose.m01;
				float m4 = transpose.m11;
				z2 = transpose.m21;
				y2 = m4;
				x2 = m3;
			}
			else
			{
				float x3 = billboardNormal.x;
				float y3 = billboardNormal.y;
				float z3 = billboardNormal.z;
				if ((float)global::System.Math.Sqrt(z3 * z3 + (x3 * x3 + y3 * y3)) > 1E-05f)
				{
					float num30 = x3 / (float)global::System.Math.Sqrt(z3 * z3 + (x3 * x3 + y3 * y3));
					float num31 = y3 / (float)global::System.Math.Sqrt(z3 * z3 + (x3 * x3 + y3 * y3));
					z2 = z3 / (float)global::System.Math.Sqrt(z3 * z3 + (x3 * x3 + y3 * y3));
					y2 = num31;
					x2 = num30;
				}
				else
				{
					x2 = global::UnityEngine.Vector3.zero.x;
					y2 = global::UnityEngine.Vector3.zero.y;
					z2 = global::UnityEngine.Vector3.zero.z;
				}
			}
			billboardNormal = new global::UnityEngine.Vector3
			{
				x = x2,
				y = y2,
				z = z2
			};
			float z4 = billboardTangent.z;
			float x4 = billboardTangent.x;
			float num32 = global::ReSekai.Decompiler.NativeImports.atan2f(z4 * 0f - x4, z4 + x4 * 0f);
			cameraXZAngle = ((!(num32 < 0f)) ? num32 : (num32 + (float)3.141592653589793 * 2f));
		}

		private void SetPerCameraClippingPlaneProperties(global::UnityEngine.Rendering.CommandBuffer cmd, ref CameraData cameraData)
		{
			SetPerCameraClippingPlaneProperties(cmd, in cameraData, cameraData.IsCameraProjectionMatrixFlipped());
		}

		private void SetPerCameraClippingPlaneProperties(global::UnityEngine.Rendering.CommandBuffer cmd, in CameraData cameraData, bool isTargetFlipped)
		{
			global::UnityEngine.Matrix4x4 worldToProjectionMatrix = global::UnityEngine.Rendering.CoreMatrixUtils.MultiplyProjectionMatrix(cameraData.GetGPUProjectionMatrix(isTargetFlipped), cameraData.GetViewMatrix(), cameraData.camera.orthographic);
			global::UnityEngine.Plane[] array = s_Planes;
			global::UnityEngine.GeometryUtility.CalculateFrustumPlanes(worldToProjectionMatrix, array);
			int num = array.Length;
			global::UnityEngine.Vector4[] array2 = s_VectorPlanes;
			if (num >= 1)
			{
				long num2 = 0L;
				uint num3 = (uint)num;
				while (true)
				{
					if ((uint)num2 >= num3)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					if ((uint)num2 >= (uint)array2.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					global::UnityEngine.Plane plane = array[(nint)num2];
					array2[(nint)num2] = new global::UnityEngine.Vector4
					{
						x = plane.normal.x,
						y = plane.normal.y,
						z = plane.normal.z,
						w = plane.distance
					};
					int num4 = array.Length;
					if (num2 + 1L >= num4)
					{
						break;
					}
					num2++;
					num3 = (uint)num4;
				}
				cmd.SetGlobalVectorArray(ShaderPropertyId.cameraWorldClipPlanes, array2);
			}
			else
			{
				cmd.SetGlobalVectorArray(ShaderPropertyId.cameraWorldClipPlanes, array2);
			}
		}

		private static void SetShaderTimeValues(global::UnityEngine.Rendering.CommandBuffer cmd, float time, float deltaTime, float smoothDeltaTime)
		{
			float sine = default;
			float cosine = default;
			global::ReSekai.Decompiler.NativeImports.sincosf(time, ref sine, ref cosine);
			if (cmd == null)
			{
				throw new global::System.NullReferenceException();
			}
			int time2 = ShaderPropertyId.time;
			float sine2 = default;
			float cosine2 = default;
			global::ReSekai.Decompiler.NativeImports.sincosf(time * 0.5f, ref sine2, ref cosine2);
			float sine3 = default;
			float cosine3 = default;
			global::ReSekai.Decompiler.NativeImports.sincosf(time * 0.25f, ref sine3, ref cosine3);
			float sine4 = default;
			float cosine4 = default;
			global::ReSekai.Decompiler.NativeImports.sincosf(time * 0.125f, ref sine4, ref cosine4);
			cmd.SetGlobalVector(time2, new global::UnityEngine.Vector4
			{
				x = time * 0.05f,
				y = time,
				z = time + time,
				w = time * 3f
			});
			cmd.SetGlobalVector(ShaderPropertyId.sinTime, new global::UnityEngine.Vector4
			{
				x = sine4,
				y = sine3,
				z = sine2,
				w = sine
			});
			cmd.SetGlobalVector(ShaderPropertyId.cosTime, new global::UnityEngine.Vector4
			{
				x = cosine4,
				y = cosine3,
				z = cosine2,
				w = cosine
			});
			cmd.SetGlobalVector(ShaderPropertyId.deltaTime, new global::UnityEngine.Vector4
			{
				x = deltaTime,
				y = 1f / deltaTime,
				z = smoothDeltaTime,
				w = 1f / smoothDeltaTime
			});
			cmd.SetGlobalVector(ShaderPropertyId.timeParameters, new global::UnityEngine.Vector4
			{
				x = time,
				y = sine,
				z = cosine
			});
		}

		internal virtual global::UnityEngine.Rendering.RTHandle GetCameraColorFrontBuffer(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			return null;
		}

		internal virtual global::UnityEngine.Rendering.RTHandle GetCameraColorBackBuffer(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			return null;
		}

		internal static void ConfigureActiveTarget(global::UnityEngine.Rendering.RenderTargetIdentifier colorAttachment, global::UnityEngine.Rendering.RenderTargetIdentifier depthAttachment)
		{
			m_ActiveColorAttachments[0] = colorAttachment;
			long num = 1L;
			long num2 = 0L;
			while (num < m_ActiveColorAttachments.Length)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = 0;
				if ((uint)num >= (uint)activeColorAttachments.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				activeColorAttachments[(nint)(num2 + 1L)] = renderTargetIdentifier;
				num++;
				num2++;
			}
			m_ActiveDepthAttachment = depthAttachment;
		}

		public ScriptableRenderer(ScriptableRendererData data)
		{
			global::UnityEngine.Rendering.AttachmentDescriptor[] array = new global::UnityEngine.Rendering.AttachmentDescriptor[8]
			{
				RenderingUtils.emptyAttachment,
				default,
				default,
				default,
				default,
				default,
				default,
				default
			};
			global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment = RenderingUtils.emptyAttachment;
			int num = array.Length;
			array[1] = emptyAttachment;
			global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment2 = RenderingUtils.emptyAttachment;
			int num2 = array.Length;
			array[2] = emptyAttachment2;
			global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment3 = RenderingUtils.emptyAttachment;
			int num3 = array.Length;
			array[3] = emptyAttachment3;
			global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment4 = RenderingUtils.emptyAttachment;
			int num4 = array.Length;
			array[4] = emptyAttachment4;
			global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment5 = RenderingUtils.emptyAttachment;
			int num5 = array.Length;
			array[5] = emptyAttachment5;
			global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment6 = RenderingUtils.emptyAttachment;
			int num6 = array.Length;
			array[6] = emptyAttachment6;
			global::UnityEngine.Rendering.AttachmentDescriptor emptyAttachment7 = RenderingUtils.emptyAttachment;
			int num7 = array.Length;
			array[7] = emptyAttachment7;
			m_ActiveColorAttachmentDescriptors = array;
			m_IsActiveColorAttachmentTransient = new bool[8];
			m_FinalColorStoreAction = new global::UnityEngine.Rendering.RenderBufferStoreAction[8];
			hasReleasedRTs = true;
			supportedRenderingFeatures = new RenderingFeatures();
			unsupportedGraphicsDeviceTypes = new global::UnityEngine.Rendering.GraphicsDeviceType[0];
			m_ActiveRenderPassQueue = new global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass>(32);
			m_RendererFeatures = new global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature>(10);
			m_FirstTimeCameraColorTargetIsBound = true;
			m_FirstTimeCameraDepthTargetIsBound = true;
			profilingExecute = new global::UnityEngine.Rendering.ProfilingSampler("ScriptableRenderer.Execute: " + data.name);
			foreach (ScriptableRendererFeature rendererFeature in data.m_RendererFeatures)
			{
				if (!(rendererFeature == null))
				{
					rendererFeature.Create();
					m_RendererFeatures.Add(rendererFeature);
				}
			}
			ResetNativeRenderPassFrameData();
			bool flag = data.useNativeRenderPass;
			if (flag)
			{
				flag = global::UnityEngine.SystemInfo.graphicsDeviceType != global::UnityEngine.Rendering.GraphicsDeviceType.OpenGLES2;
			}
			useRenderPassEnabled = flag;
			Clear(CameraRenderType.Base);
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list = m_ActiveRenderPassQueue;
			int count = list.Count;
			list.Clear();
			m_UseOptimizedStoreActions = ((!UniversalRenderPipeline.asset) ? m_StoreActionsOptimizationSetting : (m_StoreActionsOptimizationSetting = UniversalRenderPipeline.asset.storeActionsOptimization)) != StoreActionsOptimization.Store;
		}

		public void Dispose()
		{
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature> list = m_RendererFeatures;
			for (int num = 0; num < list.Count; num++)
			{
				if (!(list[num] == null))
				{
					m_RendererFeatures[num].Dispose();
				}
				list = m_RendererFeatures;
			}
			Dispose(disposing: true);
			hasReleasedRTs = true;
			global::System.GC.SuppressFinalize(this);
		}

		protected virtual void Dispose(bool disposing)
		{
			DebugHandler?.Dispose();
		}

		internal virtual void ReleaseRenderTargets()
		{
		}

		[global::System.ObsoleteAttribute("Use RTHandles for colorTarget and depthTarget")]
		public void ConfigureCameraTarget(global::UnityEngine.Rendering.RenderTargetIdentifier colorTarget, global::UnityEngine.Rendering.RenderTargetIdentifier depthTarget)
		{
			m_CameraColorTarget.handle = null;
			m_CameraColorTarget.fallback = colorTarget;
			m_CameraDepthTarget.handle = null;
			m_CameraDepthTarget.fallback = depthTarget;
		}

		public void ConfigureCameraTarget(global::UnityEngine.Rendering.RTHandle colorTarget, global::UnityEngine.Rendering.RTHandle depthTarget)
		{
			m_CameraColorTarget = new RTHandleRenderTargetIdentifierCompat
			{
				handle = colorTarget
			};
			m_CameraDepthTarget = new RTHandleRenderTargetIdentifierCompat
			{
				handle = depthTarget
			};
		}

		[global::System.ObsoleteAttribute("Use RTHandles for colorTarget, depthTarget and resolveTarget")]
		internal void ConfigureCameraTarget(global::UnityEngine.Rendering.RenderTargetIdentifier colorTarget, global::UnityEngine.Rendering.RenderTargetIdentifier depthTarget, global::UnityEngine.Rendering.RenderTargetIdentifier resolveTarget)
		{
			m_CameraColorTarget.handle = null;
			m_CameraColorTarget.fallback = colorTarget;
			m_CameraDepthTarget.handle = null;
			m_CameraDepthTarget.fallback = depthTarget;
			m_CameraResolveTarget.handle = null;
			m_CameraResolveTarget.fallback = resolveTarget;
		}

		internal void ConfigureCameraTarget(global::UnityEngine.Rendering.RTHandle colorTarget, global::UnityEngine.Rendering.RTHandle depthTarget, global::UnityEngine.Rendering.RTHandle resolveTarget)
		{
			m_CameraColorTarget = new RTHandleRenderTargetIdentifierCompat
			{
				handle = colorTarget
			};
			m_CameraDepthTarget = new RTHandleRenderTargetIdentifierCompat
			{
				handle = depthTarget
			};
			m_CameraResolveTarget = new RTHandleRenderTargetIdentifierCompat
			{
				handle = resolveTarget
			};
		}

		[global::System.ObsoleteAttribute("Use RTHandle for colorTarget")]
		internal void ConfigureCameraColorTarget(global::UnityEngine.Rendering.RenderTargetIdentifier colorTarget)
		{
			m_CameraColorTarget.handle = null;
			m_CameraColorTarget.fallback = colorTarget;
		}

		internal void ConfigureCameraColorTarget(global::UnityEngine.Rendering.RTHandle colorTarget)
		{
			m_CameraColorTarget = new RTHandleRenderTargetIdentifierCompat
			{
				handle = colorTarget
			};
		}

		public abstract void Setup(global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData);

		public virtual void SetupLights(global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
		}

		public virtual void SetupCullingParameters(ref global::UnityEngine.Rendering.ScriptableCullingParameters cullingParameters, ref CameraData cameraData)
		{
		}

		public virtual void FinishRendering(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
		}

		internal virtual void OnRecordRenderGraph(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
		}

		private void InitRenderGraphFrame(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, ref RenderingData renderingData)
		{
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder = default;
			renderGraphBuilder = renderGraph.AddRenderPass<PassData>("InitFrame", out var passData, Profiling.setupFrameData);
			RenderingData renderingData2 = renderingData;
			try
			{
				passData.renderingData = renderingData2;
				passData.renderer = this;
				renderGraphBuilder.AllowPassCulling(value: false);
				renderGraphBuilder.SetRenderFunc((PassData data, global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphContext rgContext) =>
				{
					global::UnityEngine.Rendering.CommandBuffer cmd = rgContext.cmd;
					float time = global::UnityEngine.Time.time;
					float deltaTime = global::UnityEngine.Time.deltaTime;
					float smoothDeltaTime = global::UnityEngine.Time.smoothDeltaTime;
					ClearRenderingState(cmd);
					SetShaderTimeValues(cmd, time, deltaTime, smoothDeltaTime);
					data.renderer.SetupLights(rgContext.renderContext, ref data.renderingData);
				});
			}
			finally
			{
				renderGraphBuilder.Dispose();
			}
		}

		internal void ProcessVFXCameraCommand(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, ref RenderingData renderingData)
		{
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder = default;
			VFXProcessCameraPassData passData;
			using global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder2 = renderGraph.AddRenderPass<VFXProcessCameraPassData>("ProcessVFXCameraCommand", out passData, Profiling.vfxProcessCamera);
			global::UnityEngine.Camera camera = renderingData.cameraData.camera;
			passData.camera = camera;
			global::UnityEngine.Rendering.CullingResults cullResults = renderingData.cullResults;
			passData.cullResults = cullResults;
			renderGraphBuilder2.AllowPassCulling(value: false);
			renderGraphBuilder2.SetRenderFunc((VFXProcessCameraPassData data, global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphContext context) =>
			{
				global::UnityEngine.VFX.VFXManager.ProcessCameraCommand(data.camera, context.cmd, default, data.cullResults);
			});
		}

		internal void SetupRenderGraphCameraProperties(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, ref RenderingData renderingData, bool isTargetBackbuffer)
		{
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder = default;
			PassData passData;
			using global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder2 = renderGraph.AddRenderPass<PassData>("SetupCameraProperties", out passData, Profiling.setupCamera);
			passData.renderer = this;
			RenderingData renderingData2 = renderingData;
			passData.renderingData = renderingData2;
			CameraData cameraData = renderingData.cameraData;
			passData.cameraData = cameraData;
			passData.isTargetBackbuffer = isTargetBackbuffer;
			renderGraphBuilder2.AllowPassCulling(value: false);
			renderGraphBuilder2.SetRenderFunc((PassData data, global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphContext context) =>
			{
				if (data.cameraData.renderType != CameraRenderType.Base)
				{
					data.renderer.SetPerCameraShaderVariables(context.cmd, ref data.cameraData, !data.isTargetBackbuffer);
					data.renderer.SetPerCameraClippingPlaneProperties(context.cmd, in data.cameraData, !data.isTargetBackbuffer);
					data.renderer.SetPerCameraBillboardProperties(context.cmd, ref data.cameraData);
				}
				else
				{
					if (context == null)
					{
						throw new global::System.NullReferenceException();
					}
					global::UnityEngine.Camera camera = data.cameraData.camera;
					context.renderContext.SetupCameraProperties(camera);
					data.renderer.SetPerCameraShaderVariables(context.cmd, ref data.cameraData, !data.isTargetBackbuffer);
				}
				SetShaderTimeValues(time: global::UnityEngine.Time.time, deltaTime: global::UnityEngine.Time.deltaTime, smoothDeltaTime: global::UnityEngine.Time.smoothDeltaTime, cmd: context.cmd);
			});
		}

		internal void DrawRenderGraphGizmos(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle color, global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle depth, global::UnityEngine.Rendering.GizmoSubset gizmoSubset, ref RenderingData renderingData)
		{
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder = default;
			DrawGizmosPassData passData;
			using global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder2 = renderGraph.AddRenderPass<DrawGizmosPassData>("Draw Gizmos Pass", out passData, Profiling.drawGizmos);
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle textureHandle = renderGraphBuilder2.UseColorBuffer((global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle)color, 0);
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle textureHandle2 = renderGraphBuilder2.UseDepthBuffer((global::UnityEngine.Experimental.Rendering.RenderGraphModule.TextureHandle)depth, global::UnityEngine.Experimental.Rendering.RenderGraphModule.DepthAccess.Read);
			RenderingData renderingData2 = renderingData;
			passData.renderingData = renderingData2;
			passData.renderer = this;
			passData.gizmoSubset = gizmoSubset;
			renderGraphBuilder2.AllowPassCulling(value: false);
			renderGraphBuilder2.SetRenderFunc((DrawGizmosPassData data, global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphContext rgContext) =>
			{
				if (data == null)
				{
					throw new global::System.NullReferenceException();
				}
			});
		}

		private void BeginRenderGraphXRRendering(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, ref RenderingData renderingData)
		{
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder = default;
			renderGraphBuilder = renderGraph.AddRenderPass<BeginXRPassData>("BeginXRRendering", out var passData, Profiling.beginXRRendering);
			RenderingData renderingData2 = renderingData;
			try
			{
				passData.renderingData = renderingData2;
				CameraData cameraData = renderingData.cameraData;
				passData.cameraData = cameraData;
				renderGraphBuilder.AllowPassCulling(value: false);
				renderGraphBuilder.SetRenderFunc((BeginXRPassData data, global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphContext context) =>
				{
					CameraData cameraData2 = data.cameraData;
					global::UnityEngine.Experimental.Rendering.XRPass xr = ((CameraData)data.cameraData).xr;
					global::UnityEngine.Rendering.CommandBuffer commandBuffer = data.renderingData.commandBuffer;
					if (xr.enabled)
					{
						if (cameraData2.xrUniversal.isLateLatchEnabled)
						{
							cameraData2.xrUniversal.canMarkLateLatch = true;
						}
						cameraData2.xr.StartSinglePass(commandBuffer);
						if (context == null)
						{
							throw new global::System.NullReferenceException();
						}
						context.renderContext.ExecuteCommandBuffer(commandBuffer);
						commandBuffer.Clear();
					}
				});
			}
			finally
			{
				renderGraphBuilder.Dispose();
			}
		}

		private void EndRenderGraphXRRendering(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, ref RenderingData renderingData)
		{
			global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphBuilder renderGraphBuilder = default;
			renderGraphBuilder = renderGraph.AddRenderPass<EndXRPassData>("EndXRRendering", out var passData, Profiling.endXRRendering);
			RenderingData renderingData2 = renderingData;
			try
			{
				passData.renderingData = renderingData2;
				CameraData cameraData = renderingData.cameraData;
				passData.cameraData = cameraData;
				renderGraphBuilder.AllowPassCulling(value: false);
				renderGraphBuilder.SetRenderFunc((EndXRPassData data, global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraphContext context) =>
				{
					global::UnityEngine.Experimental.Rendering.XRPass xr = ((CameraData)data.cameraData).xr;
					global::UnityEngine.Rendering.CommandBuffer commandBuffer = data.renderingData.commandBuffer;
					if (xr.enabled)
					{
						xr.StopSinglePass(commandBuffer);
						if (context == null)
						{
							throw new global::System.NullReferenceException();
						}
						context.renderContext.ExecuteCommandBuffer(commandBuffer);
						commandBuffer.Clear();
					}
				});
			}
			finally
			{
				renderGraphBuilder.Dispose();
			}
		}

		internal void RecordRenderGraph(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ProfilingSampler sortRenderPasses = Profiling.sortRenderPasses;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, sortRenderPasses);
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list = m_ActiveRenderPassQueue;
			try
			{
				SortStable(list);
			}
			finally
			{
				profilingScope.Dispose();
			}
			InitRenderGraphFrame(renderGraph, ref renderingData);
			BeginRenderGraphXRRendering(renderGraph, ref renderingData);
			OnRecordRenderGraph(renderGraph, context, ref renderingData);
			EndRenderGraphXRRendering(renderGraph, ref renderingData);
		}

		internal void FinishRenderGraphRendering(global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
			OnFinishRenderGraphRendering(context, ref renderingData);
			InternalFinishRendering(renderingData.cameraData.resolveFinalTarget, renderingData);
		}

		internal virtual void OnFinishRenderGraphRendering(global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
		}

		internal void RecordCustomRenderGraphPasses(global::UnityEngine.Experimental.Rendering.RenderGraphModule.RenderGraph renderGraph, global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData, RenderPassEvent injectionPoint)
		{
			int renderPassEventRange = ScriptableRenderPass.GetRenderPassEventRange(injectionPoint);
			foreach (ScriptableRenderPass item in m_ActiveRenderPassQueue)
			{
				RenderPassEvent renderPassEvent = item.renderPassEvent;
				if (renderPassEvent >= injectionPoint && renderPassEvent < renderPassEventRange + injectionPoint)
				{
					item.RecordRenderGraph(renderGraph, ref renderingData);
				}
			}
		}

		internal void SetPerCameraProperties(global::UnityEngine.Rendering.ScriptableRenderContext context, ref CameraData cameraData, global::UnityEngine.Camera camera, global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			if (cameraData.renderType != CameraRenderType.Base)
			{
				SetPerCameraShaderVariables(cmd, ref cameraData, cameraData.IsCameraProjectionMatrixFlipped());
				SetPerCameraClippingPlaneProperties(cmd, in cameraData, cameraData.IsCameraProjectionMatrixFlipped());
				SetPerCameraBillboardProperties(cmd, ref cameraData);
			}
			else
			{
				((global::UnityEngine.Rendering.ScriptableRenderContext)context).SetupCameraProperties(camera);
				SetPerCameraShaderVariables(cmd, ref cameraData, cameraData.IsCameraProjectionMatrixFlipped());
			}
		}

		public void Execute(global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ScriptableRenderContext context2 = context;
			if (global::UnityEngine.Rendering.DebugDisplaySettings<global::UnityEngine.Rendering.Universal.UniversalRenderPipelineDebugDisplaySettings>.Instance.renderingSettings == null)
			{
				throw new global::System.NullReferenceException();
			}
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature> list = m_RendererFeatures;
			hasReleasedRTs = false;
			m_IsPipelineExecuting = true;
			int count = list.Count;
			global::UnityEngine.Camera camera = renderingData.cameraData.camera;
			if (count != 0 && !renderingData.cameraData.isPreviewCamera)
			{
				SetupRenderPasses(in renderingData);
			}
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = global::UnityEngine.Rendering.CommandBufferPool.Get();
			bool enabled = ((CameraData)renderingData.cameraData).xr.enabled;
			global::UnityEngine.Rendering.ProfilingSampler sampler = profilingExecute;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope((!enabled) ? commandBuffer : null, sampler);
			try
			{
				InternalStartRendering(context, ref renderingData);
				float time = global::UnityEngine.Time.time;
				float deltaTime = global::UnityEngine.Time.deltaTime;
				float smoothDeltaTime = global::UnityEngine.Time.smoothDeltaTime;
				ClearRenderingState(commandBuffer);
				SetShaderTimeValues(commandBuffer, time, deltaTime, smoothDeltaTime);
				context2.ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
				global::UnityEngine.Rendering.ProfilingSampler sortRenderPasses = Profiling.sortRenderPasses;
				global::UnityEngine.Rendering.ProfilingScope profilingScope2 = default;
				profilingScope2 = new global::UnityEngine.Rendering.ProfilingScope(null, sortRenderPasses);
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list2 = m_ActiveRenderPassQueue;
				try
				{
					SortStable(list2);
				}
				finally
				{
					profilingScope2.Dispose();
				}
				global::UnityEngine.Rendering.ProfilingSampler configure = Profiling.RenderPass.configure;
				global::UnityEngine.Rendering.ProfilingScope profilingScope3 = default;
				using (new global::UnityEngine.Rendering.ProfilingScope(null, configure))
				{
					foreach (ScriptableRenderPass item in m_ActiveRenderPassQueue)
					{
						item.Configure(commandBuffer, renderingData.cameraData.cameraTargetDescriptor);
					}
					context2.ExecuteCommandBuffer(commandBuffer);
					commandBuffer.Clear();
				}
				SetupNativeRenderPassFrameData(ref renderingData.cameraData, isRenderPassEnabled: false);
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list3 = m_ActiveRenderPassQueue;
				RenderBlocks renderBlocks = default;
				renderBlocks = new RenderBlocks(list3);
				global::UnityEngine.Rendering.ProfilingSampler setupLights = Profiling.setupLights;
				try
				{
					global::UnityEngine.Rendering.ProfilingScope profilingScope4 = default;
					using (new global::UnityEngine.Rendering.ProfilingScope(null, setupLights))
					{
						SetupLights(context2, ref renderingData);
					}
					if (renderBlocks.GetLength(RenderPassBlock.BeforeRendering) >= 1)
					{
						global::UnityEngine.Rendering.ProfilingSampler beforeRendering = Profiling.RenderBlock.beforeRendering;
						global::UnityEngine.Rendering.ProfilingScope profilingScope5 = default;
						profilingScope5 = new global::UnityEngine.Rendering.ProfilingScope(null, beforeRendering);
						int beforeRendering2 = RenderPassBlock.BeforeRendering;
						try
						{
							ExecuteBlock(beforeRendering2, (RenderBlocks)renderBlocks, context2, ref renderingData);
						}
						finally
						{
							profilingScope5.Dispose();
						}
					}
					global::UnityEngine.Rendering.ProfilingSampler setupCamera = Profiling.setupCamera;
					global::UnityEngine.Rendering.ProfilingScope profilingScope6 = default;
					using (new global::UnityEngine.Rendering.ProfilingScope(null, setupCamera))
					{
						SetPerCameraProperties(context2, ref renderingData.cameraData, camera, commandBuffer);
						SetShaderTimeValues(commandBuffer, time, deltaTime, smoothDeltaTime);
					}
					context2.ExecuteCommandBuffer(commandBuffer);
					commandBuffer.Clear();
					BeginXRRendering(commandBuffer, context2, ref renderingData.cameraData);
					if (renderBlocks.GetLength(RenderPassBlock.MainRenderingOpaque) >= 1)
					{
						global::UnityEngine.Rendering.ProfilingSampler mainRenderingOpaque = Profiling.RenderBlock.mainRenderingOpaque;
						global::UnityEngine.Rendering.ProfilingScope profilingScope7 = default;
						profilingScope7 = new global::UnityEngine.Rendering.ProfilingScope(null, mainRenderingOpaque);
						int mainRenderingOpaque2 = RenderPassBlock.MainRenderingOpaque;
						try
						{
							ExecuteBlock(mainRenderingOpaque2, (RenderBlocks)renderBlocks, context2, ref renderingData);
						}
						finally
						{
							profilingScope7.Dispose();
						}
					}
					if (renderBlocks.GetLength(RenderPassBlock.MainRenderingTransparent) >= 1)
					{
						global::UnityEngine.Rendering.ProfilingSampler mainRenderingTransparent = Profiling.RenderBlock.mainRenderingTransparent;
						global::UnityEngine.Rendering.ProfilingScope profilingScope8 = default;
						profilingScope8 = new global::UnityEngine.Rendering.ProfilingScope(null, mainRenderingTransparent);
						int mainRenderingTransparent2 = RenderPassBlock.MainRenderingTransparent;
						try
						{
							ExecuteBlock(mainRenderingTransparent2, (RenderBlocks)renderBlocks, context2, ref renderingData);
						}
						finally
						{
							profilingScope8.Dispose();
						}
					}
					if (((CameraData)renderingData.cameraData).xr.enabled)
					{
						renderingData.cameraData.xrUniversal.canMarkLateLatch = false;
					}
					if (renderBlocks.GetLength(RenderPassBlock.AfterRendering) >= 1)
					{
						global::UnityEngine.Rendering.ProfilingSampler afterRendering = Profiling.RenderBlock.afterRendering;
						global::UnityEngine.Rendering.ProfilingScope profilingScope9 = default;
						profilingScope9 = new global::UnityEngine.Rendering.ProfilingScope(null, afterRendering);
						int afterRendering2 = RenderPassBlock.AfterRendering;
						try
						{
							ExecuteBlock(afterRendering2, (RenderBlocks)renderBlocks, context2, ref renderingData);
						}
						finally
						{
							profilingScope9.Dispose();
						}
					}
					EndXRRendering(commandBuffer, context2, ref renderingData.cameraData);
					InternalFinishRendering(context2, renderingData.cameraData.resolveFinalTarget, renderingData);
					global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list4 = m_ActiveRenderPassQueue;
					for (int num = 0; num < list4.Count; num++)
					{
						list4[num].m_ColorAttachmentIndices.Dispose();
						m_ActiveRenderPassQueue[num].m_InputAttachmentIndices.Dispose();
						list4 = m_ActiveRenderPassQueue;
					}
				}
				finally
				{
					renderBlocks.Dispose();
				}
			}
			finally
			{
				profilingScope.Dispose();
			}
			context2.ExecuteCommandBuffer(commandBuffer);
			global::UnityEngine.Rendering.CommandBufferPool.Release(commandBuffer);
		}

		public void EnqueuePass(ScriptableRenderPass pass)
		{
			m_ActiveRenderPassQueue.Add(pass);
			if (disableNativeRenderPassInFeatures)
			{
				pass.useNativeRenderPass = false;
			}
		}

		protected static global::UnityEngine.Rendering.ClearFlag GetCameraClearFlag(ref CameraData cameraData)
		{
			global::UnityEngine.CameraClearFlags clearFlags = cameraData.camera.clearFlags;
			if (cameraData.renderType == CameraRenderType.Overlay)
			{
				return cameraData.clearDepth ? global::UnityEngine.Rendering.ClearFlag.DepthStencil : global::UnityEngine.Rendering.ClearFlag.None;
			}
			DebugHandler renderer = cameraData.renderer.DebugHandler;
			if (renderer == null || !renderer.IsActiveForCamera(ref cameraData) || !renderer.IsScreenClearNeeded)
			{
				int result;
				switch (clearFlags)
				{
				case global::UnityEngine.CameraClearFlags.Skybox:
					if (global::UnityEngine.RenderSettings.skybox != null && cameraData.postProcessEnabled && cameraData.xr.enabled)
					{
						return global::UnityEngine.Rendering.ClearFlag.All;
					}
					if (!(global::UnityEngine.RenderSettings.skybox != null))
					{
						return (clearFlags != global::UnityEngine.CameraClearFlags.Nothing) ? global::UnityEngine.Rendering.ClearFlag.All : global::UnityEngine.Rendering.ClearFlag.DepthStencil;
					}
					return global::UnityEngine.Rendering.ClearFlag.DepthStencil;
				case global::UnityEngine.CameraClearFlags.Nothing:
					result = 6;
					break;
				default:
					result = 7;
					break;
				}
				return (global::UnityEngine.Rendering.ClearFlag)result;
			}
			return global::UnityEngine.Rendering.ClearFlag.All;
		}

		internal void OnPreCullRenderPasses(in CameraData cameraData)
		{
			global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature> list = m_RendererFeatures;
			for (int num = 0; num < list.Count; num++)
			{
				if (list[num].isActive)
				{
					m_RendererFeatures[num].OnCameraPreCull(this, in cameraData);
				}
				list = m_RendererFeatures;
			}
		}

		internal void AddRenderPasses(ref RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ProfilingSampler addRenderPasses = Profiling.addRenderPasses;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, addRenderPasses);
			int count;
			try
			{
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature> list = m_RendererFeatures;
				for (int num = 0; num < list.Count; num++)
				{
					if (list[num].isActive)
					{
						if (!m_RendererFeatures[num].SupportsNativeRenderPass())
						{
							disableNativeRenderPassInFeatures = true;
						}
						m_RendererFeatures[num].AddRenderPasses(this, ref renderingData);
						disableNativeRenderPassInFeatures = false;
					}
					list = m_RendererFeatures;
				}
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list2 = m_ActiveRenderPassQueue;
				count = list2.Count;
				if (count + -1 >= 0)
				{
					int num2 = count + -1;
					while (true)
					{
						if (list2[num2] == null)
						{
							m_ActiveRenderPassQueue.RemoveAt(num2);
						}
						if (num2 + -1 < 0)
						{
							break;
						}
						list2 = m_ActiveRenderPassQueue;
						num2 += -1;
					}
					goto IL_0288;
				}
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
			goto IL_02dd;
			IL_0288:
			if (count >= 1 && m_StoreActionsOptimizationSetting == StoreActionsOptimization.Auto)
			{
				m_UseOptimizedStoreActions = false;
			}
			IL_02dd:
			profilingScope.Dispose();
		}

		protected void SetupRenderPasses(in RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ProfilingSampler setupRenderPasses = Profiling.setupRenderPasses;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, setupRenderPasses))
			{
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRendererFeature> list = m_RendererFeatures;
				for (int num = 0; num < list.Count; num++)
				{
					if (list[num].isActive)
					{
						m_RendererFeatures[num].SetupRenderPasses(this, in renderingData);
					}
					list = m_RendererFeatures;
				}
			}
		}

		private static void ClearRenderingState(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
			global::UnityEngine.Rendering.ProfilingSampler clearRenderingState = Profiling.clearRenderingState;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, clearRenderingState))
			{
				cmd.DisableShaderKeyword("_MAIN_LIGHT_SHADOWS");
				cmd.DisableShaderKeyword("_MAIN_LIGHT_SHADOWS_CASCADE");
				cmd.DisableShaderKeyword("_ADDITIONAL_LIGHTS_VERTEX");
				cmd.DisableShaderKeyword("_ADDITIONAL_LIGHTS");
				cmd.DisableShaderKeyword("_FORWARD_PLUS");
				cmd.DisableShaderKeyword("_ADDITIONAL_LIGHT_SHADOWS");
				cmd.DisableShaderKeyword("_REFLECTION_PROBE_BLENDING");
				cmd.DisableShaderKeyword("_REFLECTION_PROBE_BOX_PROJECTION");
				cmd.DisableShaderKeyword("_SHADOWS_SOFT");
				cmd.DisableShaderKeyword("_SHADOWS_SOFT_LOW");
				cmd.DisableShaderKeyword("_SHADOWS_SOFT_MEDIUM");
				cmd.DisableShaderKeyword("_SHADOWS_SOFT_HIGH");
				cmd.DisableShaderKeyword("_MIXED_LIGHTING_SUBTRACTIVE");
				cmd.DisableShaderKeyword("LIGHTMAP_SHADOW_MIXING");
				cmd.DisableShaderKeyword("SHADOWS_SHADOWMASK");
				cmd.DisableShaderKeyword("_LINEAR_TO_SRGB_CONVERSION");
				cmd.DisableShaderKeyword("_LIGHT_LAYERS");
				cmd.SetGlobalVector(ScreenSpaceAmbientOcclusion.ScreenSpaceAmbientOcclusionPass.s_AmbientOcclusionParamID, global::UnityEngine.Vector4.zero);
			}
		}

		internal void Clear(CameraRenderType cameraType)
		{
			m_ActiveColorAttachments[0] = global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget;
			long num = 1L;
			long num2 = 0L;
			while (num < m_ActiveColorAttachments.Length)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = 0;
				if ((uint)num >= (uint)activeColorAttachments.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				activeColorAttachments[(nint)(num2 + 1L)] = renderTargetIdentifier;
				num++;
				num2++;
			}
			m_ActiveDepthAttachment = global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget;
			m_FirstTimeCameraColorTargetIsBound = cameraType == CameraRenderType.Base;
			m_FirstTimeCameraDepthTargetIsBound = true;
			global::UnityEngine.Rendering.RenderTargetIdentifier fallback = global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget;
			m_CameraColorTarget.handle = null;
			m_CameraColorTarget.fallback = fallback;
			global::UnityEngine.Rendering.RenderTargetIdentifier fallback2 = global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget;
			m_CameraDepthTarget.handle = null;
			m_CameraDepthTarget.fallback = fallback2;
		}

		private static int b1bBudget = 400; // B1b per-pass execution log budget (XR only, auto-stops)
		private unsafe void ExecuteBlock(int blockIndex, in RenderBlocks renderBlocks, global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData, bool submit = false)
		{
			void* unsafeBufferPointerWithoutChecks = global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeBufferPointerWithoutChecks(renderBlocks.m_BlockRanges);
			int num = *(int*)((byte*)unsafeBufferPointerWithoutChecks + (blockIndex & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
			int num2 = *(int*)((byte*)unsafeBufferPointerWithoutChecks + ((blockIndex + 1) & 0x3FFFFFFFFFFFFFFFL) * (uint)sizeof(int));
			for (int num3 = ((num >= num2) ? num2 : num); num3 < ((num2 >= num) ? num2 : num); num3++)
			{
				// B1b: bracket EACH pass's real GL execution (isXRMobile only, bounded budget) so the first
				// GL_INVALID_OPERATION in logcat can be attributed to the pass right after the last ">>>".
				global::UnityEngine.Rendering.Universal.ScriptableRenderPass b1bPass = m_ActiveRenderPassQueue[num3];
				bool b1bLog = global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile && b1bBudget > 0;
				if (b1bLog)
				{
					b1bBudget--;
					string b1bName = (b1bPass != null) ? b1bPass.GetType().Name : "null";
					string b1bEvt = (b1bPass != null) ? b1bPass.renderPassEvent.ToString() : "?";
					global::UnityEngine.Debug.Log("[SekaiVR][B1b] >>> f" + global::UnityEngine.Time.frameCount + " idx" + num3 + " " + b1bName + " evt=" + b1bEvt);
				}
				try
				{
					ExecuteRenderPass(context, m_ActiveRenderPassQueue[num3], ref renderingData);
				}
				catch (global::System.Exception ex)
				{
					if (ex == null)
					{
						break;
					}
					throw;
				}
				if (b1bLog)
				{
					global::UnityEngine.Debug.Log("[SekaiVR][B1b] <<< f" + global::UnityEngine.Time.frameCount + " idx" + num3 + " " + ((b1bPass != null) ? b1bPass.GetType().Name : "null"));
				}
			}
			if (submit)
			{
				((global::UnityEngine.Rendering.ScriptableRenderContext)context).Submit();
			}
		}

		private bool IsRenderPassEnabled(ScriptableRenderPass renderPass)
		{
			if (renderPass.useNativeRenderPass)
			{
				if (!renderPass.m_UsesRTHandles)
				{
					return false;
				}
				return useRenderPassEnabled;
			}
			return false;
		}

		private void ExecuteRenderPass(global::UnityEngine.Rendering.ScriptableRenderContext context, ScriptableRenderPass renderPass, ref RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ProfilingSampler profilingSampler = renderPass.profilingSampler;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			profilingScope = new global::UnityEngine.Rendering.ProfilingScope(null, profilingSampler);
			global::UnityEngine.Rendering.CommandBuffer commandBuffer = renderingData.commandBuffer;
			global::UnityEngine.Rendering.ProfilingSampler setRenderPassAttachments = Profiling.RenderPass.setRenderPassAttachments;
			try
			{
				global::UnityEngine.Rendering.ProfilingScope profilingScope2 = default;
				using (new global::UnityEngine.Rendering.ProfilingScope(null, setRenderPassAttachments))
				{
					SetRenderPassAttachments(commandBuffer, renderPass, ref renderingData.cameraData);
				}
				if (((CameraData)renderingData.cameraData).xr.supportsFoveatedRendering && (uint)(renderPass.renderPassEvent + -150) <= 399u)
				{
					commandBuffer.SetFoveatedRenderingMode(global::UnityEngine.Rendering.FoveatedRenderingMode.Enabled);
				}
				global::UnityEngine.Rendering.ScriptableRenderContext context2 = context;
				context2.ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
				if (renderPass.useNativeRenderPass)
				{
					if (!renderPass.m_UsesRTHandles)
					{
						renderPass.Execute(context2, ref renderingData);
						context2.ExecuteCommandBuffer(commandBuffer);
						commandBuffer.Clear();
					}
					else if (!useRenderPassEnabled)
					{
						renderPass.Execute(context2, ref renderingData);
						context2.ExecuteCommandBuffer(commandBuffer);
						commandBuffer.Clear();
					}
					else if (!renderingData.cameraData.isRenderPassSupportedCamera)
					{
						renderPass.Execute(context2, ref renderingData);
						context2.ExecuteCommandBuffer(commandBuffer);
						commandBuffer.Clear();
					}
					else
					{
						ExecuteNativeRenderPass(context2, renderPass, ref renderingData.cameraData, ref renderingData);
					}
				}
				else
				{
					renderPass.Execute(context2, ref renderingData);
					context2.ExecuteCommandBuffer(commandBuffer);
					commandBuffer.Clear();
				}
				if (((CameraData)renderingData.cameraData).xr.enabled)
				{
					if (((CameraData)renderingData.cameraData).xr.supportsFoveatedRendering)
					{
						commandBuffer.SetFoveatedRenderingMode(global::UnityEngine.Rendering.FoveatedRenderingMode.Disabled);
					}
					XRSystemUniversal.UnmarkShaderProperties(commandBuffer, renderingData.cameraData.xrUniversal);
					context2.ExecuteCommandBuffer(commandBuffer);
					commandBuffer.Clear();
				}
			}
			finally
			{
				profilingScope.Dispose();
			}
		}

		private void SetRenderPassAttachments(global::UnityEngine.Rendering.CommandBuffer cmd, ScriptableRenderPass renderPass, ref CameraData cameraData)
		{
			global::UnityEngine.Rendering.ClearFlag clearFlag2 = default;
			long num10 = default;
			global::UnityEngine.Color color = default;
			global::UnityEngine.Rendering.ClearFlag clearFlag = default;
			global::UnityEngine.Rendering.ClearFlag cameraClearFlag = GetCameraClearFlag(ref cameraData);
			if (RenderingUtils.GetValidColorBufferCount(renderPass.colorAttachments) == 0)
			{
				return;
			}
			int num;
			bool flag;
			bool needCustomCameraColorClear;
			bool flag3;
			if (RenderingUtils.IsMRT(renderPass.colorAttachments))
			{
				num = RenderingUtils.IndexOf(renderPass.colorAttachments, m_CameraColorTarget.nameID);
				int num2;
				if (num != -1)
				{
					if (!m_FirstTimeCameraColorTargetIsBound)
					{
						num2 = 0;
						flag = false;
						needCustomCameraColorClear = false;
					}
					else
					{
						m_FirstTimeCameraColorTargetIsBound = false;
						int num3;
						if ((renderPass.clearFlag & global::UnityEngine.Rendering.ClearFlag.Color) != 0 == ((cameraClearFlag & global::UnityEngine.Rendering.ClearFlag.Color) != 0))
						{
							float r = renderPass.clearColor.r;
							float g = renderPass.clearColor.g;
							float b = renderPass.clearColor.b;
							float a = renderPass.clearColor.a;
							float r2 = cameraData.backgroundColor.r;
							float g2 = cameraData.backgroundColor.g;
							float b2 = cameraData.backgroundColor.b;
							float a2 = cameraData.backgroundColor.a;
							num3 = ((!((a2 - a) * (a2 - a) + ((b2 - b) * (b2 - b) + ((r2 - r) * (r2 - r) + (g2 - g) * (g2 - g))) < 9.9999994E-11f)) ? 1 : 0) & 1;
						}
						else
						{
							num3 = 1;
						}
						uint num4 = ((num3 != 0) ? 1u : 0u) & 1u;
						bool flag2 = num3 != 0;
						needCustomCameraColorClear = num3 != 0;
						flag = flag2;
						num2 = (int)num4;
					}
				}
				else
				{
					num2 = 0;
					flag = false;
					needCustomCameraColorClear = false;
				}
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = m_CameraDepthTarget.nameID;
				if (cameraData.xr.enabled)
				{
					renderTargetIdentifier = new global::UnityEngine.Rendering.RenderTargetIdentifier(renderTargetIdentifier, 0, global::UnityEngine.CubemapFace.Unknown, -1);
				}
				if (renderPass.depthAttachment == renderTargetIdentifier && m_FirstTimeCameraDepthTargetIsBound)
				{
					m_FirstTimeCameraDepthTargetIsBound = false;
					int num5 = (int)((((((uint)renderPass.clearFlag >> 1) & 3) ^ (((uint)cameraClearFlag >> 1) & 3)) & 3) << 1);
					if (num2 != 0)
					{
						flag3 = num5 != 0;
						goto IL_048a;
					}
					flag3 = num5 != 0;
				}
				else
				{
					if (num2 != 0)
					{
						flag3 = false;
						goto IL_048a;
					}
					flag3 = false;
				}
				goto IL_0a5a;
			}
			global::UnityEngine.Rendering.RTHandle rTHandle;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier2;
			if (renderPass.m_UsesRTHandles)
			{
				rTHandle = renderPass.colorAttachmentHandle;
				renderTargetIdentifier2 = default;
			}
			else
			{
				renderTargetIdentifier2 = renderPass.colorAttachment;
				rTHandle = null;
			}
			global::UnityEngine.Rendering.RTHandle rTHandle2;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier3;
			if (renderPass.m_UsesRTHandles)
			{
				rTHandle2 = renderPass.depthAttachmentHandle;
				renderTargetIdentifier3 = default;
			}
			else
			{
				renderTargetIdentifier3 = renderPass.depthAttachment;
				rTHandle2 = null;
			}
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier4;
			if (renderPass.overrideCameraTarget)
			{
				if (rTHandle == null)
				{
					goto IL_1461;
				}
				global::UnityEngine.Rendering.RenderTargetIdentifier nameID = rTHandle.nameID;
				renderTargetIdentifier4 = default;
				renderTargetIdentifier4 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID, 0, global::UnityEngine.CubemapFace.Unknown, -1);
			}
			else
			{
				if (renderPass.renderPassEvent < RenderPassEvent.BeforeRenderingPrePasses)
				{
					return;
				}
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback = m_CameraColorTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback2 = m_CameraColorTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback3 = m_CameraColorTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback4 = m_CameraColorTarget.fallback;
				rTHandle2 = m_CameraDepthTarget.handle;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback5 = m_CameraColorTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback6 = m_CameraColorTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback7 = m_CameraColorTarget.fallback;
				rTHandle = m_CameraColorTarget.handle;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback8 = m_CameraDepthTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback9 = m_CameraDepthTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback10 = m_CameraDepthTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback11 = m_CameraDepthTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback12 = m_CameraDepthTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback13 = m_CameraDepthTarget.fallback;
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback14 = m_CameraDepthTarget.fallback;
				if (rTHandle == null)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier fallback15 = m_CameraColorTarget.fallback;
					renderTargetIdentifier3 = m_CameraDepthTarget.fallback;
					renderTargetIdentifier2 = fallback15;
					goto IL_1461;
				}
				global::UnityEngine.Rendering.RenderTargetIdentifier nameID2 = rTHandle.nameID;
				renderTargetIdentifier4 = default;
				renderTargetIdentifier4 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID2, 0, global::UnityEngine.CubemapFace.Unknown, -1);
				global::UnityEngine.Rendering.RenderTargetIdentifier fallback16 = m_CameraColorTarget.fallback;
				renderTargetIdentifier3 = m_CameraDepthTarget.fallback;
				renderTargetIdentifier2 = fallback16;
			}
			goto IL_14d3;
			IL_0d1b:
			if (RenderingUtils.SequenceEqual(renderPass.colorAttachments, m_ActiveColorAttachments))
			{
				bool flag4 = renderPass.depthAttachment != m_ActiveDepthAttachment;
				if (clearFlag == global::UnityEngine.Rendering.ClearFlag.None && !flag4)
				{
					return;
				}
			}
			int num6 = RenderingUtils.LastValid(renderPass.colorAttachments);
			if ((uint)num6 >> 31 << 31 != 0)
			{
				return;
			}
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array = m_TrimmedColorAttachmentCopies[num6 + 1];
			if (num6 + 1 >= 1)
			{
				long num7 = 0L;
				while (true)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments = renderPass.colorAttachments;
					if ((uint)num7 >= (uint)colorAttachments.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier5 = colorAttachments[(nint)num7];
					if ((uint)num7 >= (uint)array.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					array[(nint)num7] = renderTargetIdentifier5;
					if ((uint)(num6 + 1) == num7 + 1L)
					{
						break;
					}
					num7++;
				}
			}
			if (!renderPass.useNativeRenderPass || !renderPass.m_UsesRTHandles || !useRenderPassEnabled || !cameraData.isRenderPassSupportedCamera)
			{
				if (renderPass.m_UsesRTHandles)
				{
					global::UnityEngine.Rendering.RTHandle depthAttachment;
					if (renderPass.overrideCameraTarget)
					{
						depthAttachment = renderPass.depthAttachmentHandle;
					}
					else
					{
						depthAttachment = m_CameraDepthTarget.handle;
						m_FirstTimeCameraDepthTargetIsBound = false;
					}
					SetRenderTarget(cmd, array, depthAttachment, clearFlag, renderPass.clearColor);
				}
				else
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier depthAttachment2 = m_CameraDepthTarget.nameID;
					if (renderPass.overrideCameraTarget)
					{
						depthAttachment2 = renderPass.depthAttachment;
					}
					else
					{
						m_FirstTimeCameraDepthTargetIsBound = false;
					}
					SetRenderTarget(cmd, array, depthAttachment2, clearFlag, renderPass.clearColor);
				}
			}
			if (cameraData.xr.enabled)
			{
				int num8 = RenderingUtils.IndexOf(value: cameraData.xr.renderTarget, source: renderPass.colorAttachments);
				cameraData.PushBuiltinShaderConstantsXR(cmd, num8 == -1);
				XRSystemUniversal.MarkShaderProperties(cmd, cameraData.xrUniversal, num8 == -1);
			}
			return;
			IL_0c87:
			if (renderPass.m_UsesRTHandles && useRenderPassEnabled && cameraData.isRenderPassSupportedCamera)
			{
				SetNativeRenderPassMRTAttachmentList(renderPass, ref cameraData, needCustomCameraColorClear, clearFlag);
			}
			goto IL_0d1b;
			IL_19a3:
			DebugHandler debugHandler = DebugHandler;
			if (debugHandler != null && debugHandler.IsActiveForCamera(ref cameraData))
			{
				bool flag5 = DebugHandler.TryGetScreenClearColor(ref color);
			}
			long num9;
			if (renderPass.useNativeRenderPass)
			{
				if (!renderPass.m_UsesRTHandles)
				{
					num9 = 0L;
				}
				else if (!useRenderPassEnabled)
				{
					num9 = 0L;
				}
				else if (!cameraData.isRenderPassSupportedCamera)
				{
					num9 = 0L;
				}
				else
				{
					if (renderPass.m_UsesRTHandles)
					{
						SetNativeRenderPassAttachmentList(renderPass, ref cameraData, rTHandle, rTHandle2, (global::UnityEngine.Rendering.ClearFlag)(((int)(((ulong)num10 >> 1) & 3L) << 1) | (int)clearFlag2), color);
						return;
					}
					num9 = 0L;
				}
			}
			else
			{
				num9 = 0L;
			}
			while (true)
			{
				if (num9 < m_ActiveColorAttachments.Length)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments2 = renderPass.colorAttachments;
					if ((uint)num9 >= (uint)colorAttachments2.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier6 = colorAttachments2[(nint)num9];
					global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
					if ((uint)num9 >= (uint)activeColorAttachments.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					if (renderTargetIdentifier6 != activeColorAttachments[(nint)num9])
					{
						break;
					}
					num9++;
					continue;
				}
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier7;
				if (rTHandle != null)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier nameID3 = rTHandle.nameID;
					renderTargetIdentifier7 = default;
					renderTargetIdentifier7 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID3, 0, global::UnityEngine.CubemapFace.Unknown, -1);
				}
				else
				{
					renderTargetIdentifier7 = renderTargetIdentifier2;
				}
				if (renderTargetIdentifier7 != m_ActiveColorAttachments[0])
				{
					break;
				}
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier8;
				if (rTHandle2 != null)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier nameID4 = rTHandle2.nameID;
					renderTargetIdentifier8 = default;
					renderTargetIdentifier8 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID4, 0, global::UnityEngine.CubemapFace.Unknown, -1);
				}
				else
				{
					renderTargetIdentifier8 = renderTargetIdentifier3;
				}
				bool flag6 = renderTargetIdentifier8 != m_ActiveDepthAttachment;
				if ((((int)(((ulong)num10 >> 1) & 3L) << 1) | (int)clearFlag2) == 0 && !flag6 && renderPass.colorStoreActions[0] == m_ActiveColorStoreActions[0] && renderPass.depthStoreAction == m_ActiveDepthStoreAction)
				{
					return;
				}
				break;
			}
			if (rTHandle == null || rTHandle2 == null)
			{
				SetRenderTarget(cmd, renderTargetIdentifier2, renderTargetIdentifier3, (global::UnityEngine.Rendering.ClearFlag)(((int)(((ulong)num10 >> 1) & 3L) << 1) | (int)clearFlag2), color, renderPass.colorStoreActions[0], renderPass.depthStoreAction);
			}
			else
			{
				SetRenderTarget(cmd, rTHandle, rTHandle2, (global::UnityEngine.Rendering.ClearFlag)(((int)(((ulong)num10 >> 1) & 3L) << 1) | (int)clearFlag2), color, renderPass.colorStoreActions[0], renderPass.depthStoreAction);
			}
			if (cameraData.xr.enabled)
			{
				if (rTHandle != null)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier nameID5 = rTHandle.nameID;
					renderTargetIdentifier2 = default;
					renderTargetIdentifier2 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID5, 0, global::UnityEngine.CubemapFace.Unknown, -1);
				}
				bool renderIntoTexture = renderTargetIdentifier2 != cameraData.xr.renderTarget;
				cameraData.PushBuiltinShaderConstantsXR(cmd, renderIntoTexture);
				XRSystemUniversal.MarkShaderProperties(cmd, cameraData.xrUniversal, renderIntoTexture);
			}
			return;
			IL_0a5a:
			long num11 = ((!flag3) ? ((uint)renderPass.clearFlag) : ((uint)cameraClearFlag));
			int num12;
			bool flag7;
			if (flag)
			{
				bool useNativeRenderPass = renderPass.useNativeRenderPass;
				if (useNativeRenderPass)
				{
					if (renderPass.m_UsesRTHandles)
					{
						if (useRenderPassEnabled)
						{
							clearFlag = (global::UnityEngine.Rendering.ClearFlag)((int)(cameraClearFlag & global::UnityEngine.Rendering.ClearFlag.Color) | ((int)(((ulong)num11 >> 1) & 3L) << 1));
							goto IL_0c87;
						}
						num12 = 1;
						flag7 = false;
					}
					else
					{
						num12 = 1;
						flag7 = false;
					}
				}
				else
				{
					num12 = (useNativeRenderPass ? 1 : 0);
					flag7 = false;
				}
			}
			else
			{
				global::UnityEngine.Rendering.ClearFlag clearFlag3 = renderPass.clearFlag;
				bool num13 = renderPass.useNativeRenderPass;
				flag7 = (clearFlag3 & global::UnityEngine.Rendering.ClearFlag.Color) != 0;
				num12 = (num13 ? 1 : 0);
			}
			global::UnityEngine.Rendering.ClearFlag clearFlag4 = (global::UnityEngine.Rendering.ClearFlag)((int)(((ulong)num11 >> 1) & 3L) << 1);
			if (num12 != 0)
			{
				clearFlag = (global::UnityEngine.Rendering.ClearFlag)((flag7 ? 1 : 0) | (int)clearFlag4);
				goto IL_0c87;
			}
			clearFlag = (global::UnityEngine.Rendering.ClearFlag)((flag7 ? 1 : 0) | (int)clearFlag4);
			goto IL_0d1b;
			IL_14d3:
			if (renderTargetIdentifier4 == m_CameraColorTarget.nameID)
			{
				if (!m_FirstTimeCameraColorTargetIsBound)
				{
					global::UnityEngine.Rendering.ClearFlag clearFlag5 = renderPass.clearFlag;
					color = renderPass.clearColor;
					clearFlag2 = clearFlag5 & global::UnityEngine.Rendering.ClearFlag.Color;
				}
				else
				{
					m_FirstTimeCameraColorTargetIsBound = false;
					if (!global::UnityEngine.SystemInfo.usesLoadStoreActions)
					{
						clearFlag2 = cameraClearFlag & global::UnityEngine.Rendering.ClearFlag.Color;
					}
					else
					{
						global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier9;
						if (rTHandle != null)
						{
							global::UnityEngine.Rendering.RenderTargetIdentifier nameID6 = rTHandle.nameID;
							renderTargetIdentifier9 = default;
							renderTargetIdentifier9 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID6, 0, global::UnityEngine.CubemapFace.Unknown, -1);
						}
						else
						{
							renderTargetIdentifier9 = renderTargetIdentifier2;
						}
						global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier10 = default;
						clearFlag2 = ((new global::UnityEngine.Rendering.RenderTargetIdentifier(renderTargetIdentifier9, 0) != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget) ? (renderPass.clearFlag | (cameraClearFlag & global::UnityEngine.Rendering.ClearFlag.Color)) : (cameraClearFlag & global::UnityEngine.Rendering.ClearFlag.Color));
					}
					color = cameraData.backgroundColor;
					if (m_FirstTimeCameraDepthTargetIsBound)
					{
						m_FirstTimeCameraDepthTargetIsBound = false;
						clearFlag2 = (global::UnityEngine.Rendering.ClearFlag)((int)clearFlag2 | (int)((((uint)cameraClearFlag >> 1) & 3) << 1));
					}
				}
			}
			else
			{
				global::UnityEngine.Rendering.ClearFlag clearFlag5 = renderPass.clearFlag;
				color = renderPass.clearColor;
				clearFlag2 = clearFlag5 & global::UnityEngine.Rendering.ClearFlag.Color;
			}
			global::UnityEngine.Rendering.RenderTargetIdentifier nameID7 = m_CameraDepthTarget.nameID;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier11 = default;
			if (new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID7, 0) != global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier12;
				if (rTHandle2 != null)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier nameID8 = rTHandle2.nameID;
					renderTargetIdentifier12 = default;
					renderTargetIdentifier12 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID8, 0, global::UnityEngine.CubemapFace.Unknown, -1);
				}
				else
				{
					renderTargetIdentifier12 = renderTargetIdentifier3;
				}
				if (!(renderTargetIdentifier12 == m_CameraDepthTarget.nameID))
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier13;
					if (rTHandle != null)
					{
						global::UnityEngine.Rendering.RenderTargetIdentifier nameID9 = rTHandle.nameID;
						renderTargetIdentifier13 = default;
						renderTargetIdentifier13 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID9, 0, global::UnityEngine.CubemapFace.Unknown, -1);
					}
					else
					{
						renderTargetIdentifier13 = renderTargetIdentifier2;
					}
					if (!(renderTargetIdentifier13 == m_CameraDepthTarget.nameID))
					{
						num10 = (uint)renderPass.clearFlag;
						goto IL_19a3;
					}
				}
				if (!m_FirstTimeCameraDepthTargetIsBound)
				{
					num10 = (uint)renderPass.clearFlag;
				}
				else
				{
					m_FirstTimeCameraDepthTargetIsBound = false;
					num10 = (uint)cameraClearFlag;
				}
			}
			else
			{
				num10 = (uint)renderPass.clearFlag;
			}
			goto IL_19a3;
			IL_048a:
			if ((cameraClearFlag & global::UnityEngine.Rendering.ClearFlag.Color) != 0 && (!renderPass.useNativeRenderPass || !renderPass.m_UsesRTHandles || !useRenderPassEnabled || !cameraData.isRenderPassSupportedCamera))
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments3 = renderPass.colorAttachments;
				int num14 = colorAttachments3.Length;
				SetRenderTarget(cmd, colorAttachments3[num], renderPass.depthAttachment, global::UnityEngine.Rendering.ClearFlag.Color, cameraData.backgroundColor);
			}
			if ((byte)(sbyte)((byte)renderPass.clearFlag & (byte)1) != (byte)0)
			{
				uint num15 = RenderingUtils.CountDistinct(renderPass.colorAttachments, m_CameraColorTarget.nameID);
				global::UnityEngine.Rendering.RenderTargetIdentifier[] array2 = m_TrimmedColorAttachmentCopies[num15];
				global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments4 = renderPass.colorAttachments;
				long num16 = 0L;
				int num17 = 0;
				while (true)
				{
					int num18 = colorAttachments4.Length;
					if (num16 >= num18)
					{
						break;
					}
					if ((uint)num16 >= (uint)num18)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					if (colorAttachments4[(nint)num16] != m_CameraColorTarget.nameID)
					{
						global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments5 = renderPass.colorAttachments;
						if ((uint)num16 >= (uint)colorAttachments5.Length)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						if (colorAttachments5[(nint)num16] != 0)
						{
							global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments6 = renderPass.colorAttachments;
							if ((uint)num16 >= (uint)colorAttachments6.Length)
							{
								throw new global::System.IndexOutOfRangeException();
							}
							global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier14 = colorAttachments6[(nint)num16];
							int num19 = array2.Length;
							array2[num17] = renderTargetIdentifier14;
							num17++;
						}
					}
					colorAttachments4 = renderPass.colorAttachments;
					num16++;
				}
				if (num17 != num15)
				{
					global::UnityEngine.Debug.LogError("writeIndex and otherTargetsCount values differed. writeIndex:" + num17 + " otherTargetsCount:" + num15);
				}
				if (renderPass.useNativeRenderPass)
				{
					if (!renderPass.m_UsesRTHandles)
					{
						SetRenderTarget(cmd, array2, m_CameraDepthTarget.nameID, global::UnityEngine.Rendering.ClearFlag.Color, renderPass.clearColor);
					}
					else if (!useRenderPassEnabled)
					{
						SetRenderTarget(cmd, array2, m_CameraDepthTarget.nameID, global::UnityEngine.Rendering.ClearFlag.Color, renderPass.clearColor);
					}
					else if (!cameraData.isRenderPassSupportedCamera)
					{
						SetRenderTarget(cmd, array2, m_CameraDepthTarget.nameID, global::UnityEngine.Rendering.ClearFlag.Color, renderPass.clearColor);
					}
				}
				else
				{
					SetRenderTarget(cmd, array2, m_CameraDepthTarget.nameID, global::UnityEngine.Rendering.ClearFlag.Color, renderPass.clearColor);
				}
			}
			goto IL_0a5a;
			IL_1461:
			renderTargetIdentifier4 = renderTargetIdentifier2;
			rTHandle = null;
			goto IL_14d3;
		}

		private void BeginXRRendering(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.ScriptableRenderContext context, ref CameraData cameraData)
		{
			if (!cameraData.xr.enabled)
			{
				return;
			}
			if (cameraData.xrUniversal.isLateLatchEnabled)
			{
				cameraData.xrUniversal.canMarkLateLatch = true;
			}
			cameraData.xr.StartSinglePass(cmd);
			if (cameraData.xr.supportsFoveatedRendering)
			{
				cmd.ConfigureFoveatedRendering(cameraData.xr.foveatedRenderingInfo);
				if ((byte)(sbyte)((byte)(sbyte)((uint)(byte)global::UnityEngine.Experimental.Rendering.XRSystem.foveatedRenderingCaps >> (1 & 7)) & (byte)1) << 1 == 0)
				{
					((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(cmd);
					cmd.Clear();
				}
				else
				{
					cmd.EnableShaderKeyword("_FOVEATED_RENDERING_NON_UNIFORM_RASTER");
					((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(cmd);
					cmd.Clear();
				}
			}
			else
			{
				((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(cmd);
				cmd.Clear();
			}
		}

		private void EndXRRendering(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.ScriptableRenderContext context, ref CameraData cameraData)
		{
			if (!cameraData.xr.enabled)
			{
				return;
			}
			cameraData.xr.StopSinglePass(cmd);
			if (global::UnityEngine.Experimental.Rendering.XRSystem.foveatedRenderingCaps != global::UnityEngine.Rendering.FoveatedRenderingCaps.None)
			{
				if ((byte)(sbyte)((byte)(sbyte)((uint)(byte)global::UnityEngine.Experimental.Rendering.XRSystem.foveatedRenderingCaps >> (1 & 7)) & (byte)1) << 1 == 0)
				{
					cmd.ConfigureFoveatedRendering((nint)0);
				}
				else
				{
					cmd.DisableShaderKeyword("_FOVEATED_RENDERING_NON_UNIFORM_RASTER");
					cmd.ConfigureFoveatedRendering((nint)0);
				}
			}
			((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(cmd);
			cmd.Clear();
		}

		[global::System.ObsoleteAttribute("Use RTHandles for colorAttachment and depthAttachment")]
		internal static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RenderTargetIdentifier colorAttachment, global::UnityEngine.Rendering.RenderTargetIdentifier depthAttachment, global::UnityEngine.Rendering.ClearFlag clearFlag, global::UnityEngine.Color clearColor)
		{
			m_ActiveColorAttachments[0] = colorAttachment;
			long num = 1L;
			long num2 = 0L;
			while (num < m_ActiveColorAttachments.Length)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = 0;
				if ((uint)num >= (uint)activeColorAttachments.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				activeColorAttachments[(nint)(num2 + 1L)] = renderTargetIdentifier;
				num++;
				num2++;
			}
			m_ActiveColorStoreActions[0] = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
			m_ActiveDepthStoreAction = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
			long num3 = 9L;
			while (num3 + -8L < m_ActiveColorStoreActions.Length)
			{
				m_ActiveColorStoreActions[(nint)(num3 + -8L)] = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
				num3++;
			}
			m_ActiveDepthAttachment = depthAttachment;
			SetRenderTarget(cmd, colorAttachment, (global::UnityEngine.Rendering.RenderBufferLoadAction)((int)(clearFlag & global::UnityEngine.Rendering.ClearFlag.Color) << 1), global::UnityEngine.Rendering.RenderBufferStoreAction.Store, depthAttachment, (global::UnityEngine.Rendering.RenderBufferLoadAction)(((((((uint)clearFlag >> 1) & 3) << 1 != 0) ? 1 : 0) & 1) << 1), global::UnityEngine.Rendering.RenderBufferStoreAction.Store, clearFlag, clearColor);
		}

		internal static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RTHandle colorAttachment, global::UnityEngine.Rendering.RTHandle depthAttachment, global::UnityEngine.Rendering.ClearFlag clearFlag, global::UnityEngine.Color clearColor)
		{
			m_ActiveColorAttachments[0] = colorAttachment;
			long num = 1L;
			long num2 = 0L;
			while (num < m_ActiveColorAttachments.Length)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = 0;
				if ((uint)num >= (uint)activeColorAttachments.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				activeColorAttachments[(nint)(num2 + 1L)] = renderTargetIdentifier;
				num++;
				num2++;
			}
			m_ActiveColorStoreActions[0] = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
			m_ActiveDepthStoreAction = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
			long num3 = 9L;
			while (num3 + -8L < m_ActiveColorStoreActions.Length)
			{
				m_ActiveColorStoreActions[(nint)(num3 + -8L)] = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
				num3++;
			}
			m_ActiveDepthAttachment = depthAttachment;
			SetRenderTarget(cmd, colorAttachment, (global::UnityEngine.Rendering.RenderBufferLoadAction)((int)(clearFlag & global::UnityEngine.Rendering.ClearFlag.Color) << 1), global::UnityEngine.Rendering.RenderBufferStoreAction.Store, (!(colorAttachment.rt == null)) ? depthAttachment : ((depthAttachment.rt == null) ? ((depthAttachment.nameID == k_CameraTarget.nameID) ? colorAttachment : depthAttachment) : depthAttachment), (global::UnityEngine.Rendering.RenderBufferLoadAction)(((((((uint)clearFlag >> 1) & 3) << 1 != 0) ? 1 : 0) & 1) << 1), global::UnityEngine.Rendering.RenderBufferStoreAction.Store, clearFlag, clearColor);
		}

		[global::System.ObsoleteAttribute("Use RTHandles for colorAttachment and depthAttachment")]
		internal static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RenderTargetIdentifier colorAttachment, global::UnityEngine.Rendering.RenderTargetIdentifier depthAttachment, global::UnityEngine.Rendering.ClearFlag clearFlag, global::UnityEngine.Color clearColor, global::UnityEngine.Rendering.RenderBufferStoreAction colorStoreAction, global::UnityEngine.Rendering.RenderBufferStoreAction depthStoreAction)
		{
			m_ActiveColorAttachments[0] = colorAttachment;
			long num = 1L;
			long num2 = 0L;
			while (num < m_ActiveColorAttachments.Length)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = 0;
				if ((uint)num >= (uint)activeColorAttachments.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				activeColorAttachments[(nint)(num2 + 1L)] = renderTargetIdentifier;
				num++;
				num2++;
			}
			m_ActiveColorStoreActions[0] = colorStoreAction;
			m_ActiveDepthStoreAction = depthStoreAction;
			long num3 = 9L;
			while (num3 + -8L < m_ActiveColorStoreActions.Length)
			{
				m_ActiveColorStoreActions[(nint)(num3 + -8L)] = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
				num3++;
			}
			m_ActiveDepthAttachment = depthAttachment;
			bool useOptimizedStoreActions = m_UseOptimizedStoreActions;
			SetRenderTarget(cmd, colorAttachment, (global::UnityEngine.Rendering.RenderBufferLoadAction)((int)(clearFlag & global::UnityEngine.Rendering.ClearFlag.Color) << 1), useOptimizedStoreActions ? colorStoreAction : ((global::UnityEngine.Rendering.RenderBufferStoreAction)((((colorStoreAction == global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve) ? 1 : 0) & 1) << 1)), depthAttachment, (global::UnityEngine.Rendering.RenderBufferLoadAction)((((uint)clearFlag >> 1) & 1) << 1), useOptimizedStoreActions ? depthStoreAction : ((global::UnityEngine.Rendering.RenderBufferStoreAction)((((depthStoreAction == global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve) ? 1 : 0) & 1) << 1)), clearFlag, clearColor);
		}

		internal static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RTHandle colorAttachment, global::UnityEngine.Rendering.RTHandle depthAttachment, global::UnityEngine.Rendering.ClearFlag clearFlag, global::UnityEngine.Color clearColor, global::UnityEngine.Rendering.RenderBufferStoreAction colorStoreAction, global::UnityEngine.Rendering.RenderBufferStoreAction depthStoreAction)
		{
			m_ActiveColorAttachments[0] = colorAttachment;
			long num = 1L;
			long num2 = 0L;
			while (num < m_ActiveColorAttachments.Length)
			{
				global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
				global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = 0;
				if ((uint)num >= (uint)activeColorAttachments.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				activeColorAttachments[(nint)(num2 + 1L)] = renderTargetIdentifier;
				num++;
				num2++;
			}
			m_ActiveColorStoreActions[0] = colorStoreAction;
			m_ActiveDepthStoreAction = depthStoreAction;
			long num3 = 9L;
			while (num3 + -8L < m_ActiveColorStoreActions.Length)
			{
				m_ActiveColorStoreActions[(nint)(num3 + -8L)] = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
				num3++;
			}
			m_ActiveDepthAttachment = depthAttachment;
			bool useOptimizedStoreActions = m_UseOptimizedStoreActions;
			SetRenderTarget(cmd, colorAttachment, (global::UnityEngine.Rendering.RenderBufferLoadAction)((int)(clearFlag & global::UnityEngine.Rendering.ClearFlag.Color) << 1), useOptimizedStoreActions ? colorStoreAction : ((global::UnityEngine.Rendering.RenderBufferStoreAction)((((colorStoreAction == global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve) ? 1 : 0) & 1) << 1)), depthAttachment, (global::UnityEngine.Rendering.RenderBufferLoadAction)((((uint)clearFlag >> 1) & 1) << 1), useOptimizedStoreActions ? depthStoreAction : ((global::UnityEngine.Rendering.RenderBufferStoreAction)((((depthStoreAction == global::UnityEngine.Rendering.RenderBufferStoreAction.StoreAndResolve) ? 1 : 0) & 1) << 1)), clearFlag, clearColor);
		}

		[global::System.ObsoleteAttribute("Use RTHandle for colorAttachment")]
		private static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RenderTargetIdentifier colorAttachment, global::UnityEngine.Rendering.RenderBufferLoadAction colorLoadAction, global::UnityEngine.Rendering.RenderBufferStoreAction colorStoreAction, global::UnityEngine.Rendering.ClearFlag clearFlags, global::UnityEngine.Color clearColor)
		{
			global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, colorAttachment, colorLoadAction, colorStoreAction, clearFlags, clearColor);
		}

		private static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RTHandle colorAttachment, global::UnityEngine.Rendering.RenderBufferLoadAction colorLoadAction, global::UnityEngine.Rendering.RenderBufferStoreAction colorStoreAction, global::UnityEngine.Rendering.ClearFlag clearFlags, global::UnityEngine.Color clearColor)
		{
			global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, colorAttachment, colorLoadAction, colorStoreAction, clearFlags, clearColor);
		}

		[global::System.ObsoleteAttribute("Use RTHandles for colorAttachment and depthAttachment")]
		private static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RenderTargetIdentifier colorAttachment, global::UnityEngine.Rendering.RenderBufferLoadAction colorLoadAction, global::UnityEngine.Rendering.RenderBufferStoreAction colorStoreAction, global::UnityEngine.Rendering.RenderTargetIdentifier depthAttachment, global::UnityEngine.Rendering.RenderBufferLoadAction depthLoadAction, global::UnityEngine.Rendering.RenderBufferStoreAction depthStoreAction, global::UnityEngine.Rendering.ClearFlag clearFlags, global::UnityEngine.Color clearColor)
		{
			if (depthAttachment == global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget)
			{
				global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, colorAttachment, colorLoadAction, colorStoreAction, depthLoadAction, depthStoreAction, clearFlags, clearColor);
			}
			else
			{
				global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, colorAttachment, colorLoadAction, colorStoreAction, depthAttachment, depthLoadAction, depthStoreAction, clearFlags, clearColor);
			}
		}

		private static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RTHandle colorAttachment, global::UnityEngine.Rendering.RenderBufferLoadAction colorLoadAction, global::UnityEngine.Rendering.RenderBufferStoreAction colorStoreAction, global::UnityEngine.Rendering.RTHandle depthAttachment, global::UnityEngine.Rendering.RenderBufferLoadAction depthLoadAction, global::UnityEngine.Rendering.RenderBufferStoreAction depthStoreAction, global::UnityEngine.Rendering.ClearFlag clearFlags, global::UnityEngine.Color clearColor)
		{
			global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, colorAttachment, colorLoadAction, colorStoreAction, (depthAttachment.nameID == global::UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget) ? colorAttachment : depthAttachment, depthLoadAction, depthStoreAction, clearFlags, clearColor);
		}

		[global::System.ObsoleteAttribute("Use RTHandles for colorAttachments and depthAttachment")]
		private static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments, global::UnityEngine.Rendering.RenderTargetIdentifier depthAttachment, global::UnityEngine.Rendering.ClearFlag clearFlag, global::UnityEngine.Color clearColor)
		{
			m_ActiveColorAttachments = colorAttachments;
			m_ActiveDepthAttachment = depthAttachment;
			global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, colorAttachments, depthAttachment, clearFlag, clearColor);
		}

		[global::System.ObsoleteAttribute("Use RTHandle for colorAttachments")]
		private static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RenderTargetIdentifier[] colorAttachments, global::UnityEngine.Rendering.RTHandle depthAttachment, global::UnityEngine.Rendering.ClearFlag clearFlag, global::UnityEngine.Color clearColor)
		{
			m_ActiveColorAttachments = colorAttachments;
			m_ActiveDepthAttachment = depthAttachment.nameID;
			global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, m_ActiveColorAttachments, depthAttachment, clearFlag, clearColor);
		}

		private static void SetRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RTHandle[] colorAttachments, global::UnityEngine.Rendering.RTHandle depthAttachment, global::UnityEngine.Rendering.ClearFlag clearFlag, global::UnityEngine.Color clearColor)
		{
			int num = m_ActiveColorAttachments.Length;
			int num2 = colorAttachments.Length;
			if (num != num2)
			{
				m_ActiveColorAttachments = new global::UnityEngine.Rendering.RenderTargetIdentifier[num2];
				num2 = colorAttachments.Length;
			}
			if (num2 >= 1)
			{
				long num3 = 0L;
				int num4 = 0;
				while (true)
				{
					global::UnityEngine.Rendering.RenderTargetIdentifier nameID = colorAttachments[(nint)num3].nameID;
					global::UnityEngine.Rendering.RenderTargetIdentifier[] activeColorAttachments = m_ActiveColorAttachments;
					if ((uint)num4 >= (uint)activeColorAttachments.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					activeColorAttachments[(nint)num3] = nameID;
					if (num4 + 1 >= colorAttachments.Length)
					{
						break;
					}
					num3++;
					num4++;
				}
			}
			m_ActiveDepthAttachment = depthAttachment.nameID;
			global::UnityEngine.Rendering.CoreUtils.SetRenderTarget(cmd, m_ActiveColorAttachments, depthAttachment, clearFlag, clearColor);
		}

		internal virtual void SwapColorBuffer(global::UnityEngine.Rendering.CommandBuffer cmd)
		{
		}

		internal virtual void EnableSwapBufferMSAA(bool enable)
		{
		}

		[global::System.Diagnostics.ConditionalAttribute("UNITY_EDITOR")]
		private void DrawGizmos(global::UnityEngine.Rendering.ScriptableRenderContext context, global::UnityEngine.Camera camera, global::UnityEngine.Rendering.GizmoSubset gizmoSubset, ref RenderingData renderingData)
		{
		}

		[global::System.Diagnostics.ConditionalAttribute("UNITY_EDITOR")]
		private void DrawWireOverlay(global::UnityEngine.Rendering.ScriptableRenderContext context, global::UnityEngine.Camera camera)
		{
			((global::UnityEngine.Rendering.ScriptableRenderContext)context).DrawWireOverlay(camera);
		}

		private void InternalStartRendering(global::UnityEngine.Rendering.ScriptableRenderContext context, ref RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ProfilingSampler internalStartRendering = Profiling.internalStartRendering;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, internalStartRendering))
			{
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list = m_ActiveRenderPassQueue;
				for (int num = 0; num < list.Count; num++)
				{
					list[num].OnCameraSetup(renderingData.commandBuffer, ref renderingData);
					list = m_ActiveRenderPassQueue;
				}
			}
			((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(renderingData.commandBuffer);
			renderingData.commandBuffer.Clear();
		}

		private void InternalFinishRendering(bool resolveFinalTarget, RenderingData renderingData)
		{
			global::UnityEngine.Rendering.ProfilingSampler internalFinishRendering = Profiling.internalFinishRendering;
			global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
			using (new global::UnityEngine.Rendering.ProfilingScope(null, internalFinishRendering))
			{
				global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list = m_ActiveRenderPassQueue;
				int num = 0;
				int count;
				while (true)
				{
					count = list.Count;
					if (num >= count)
					{
						break;
					}
					list[num].FrameCleanup(renderingData.commandBuffer);
					list = m_ActiveRenderPassQueue;
					num++;
				}
				if (resolveFinalTarget)
				{
					if (count >= 1)
					{
						int num2 = 0;
						while (true)
						{
							list[num2].OnFinishCameraStackRendering(renderingData.commandBuffer);
							list = m_ActiveRenderPassQueue;
							if (num2 + 1 >= list.Count)
							{
								break;
							}
							num2++;
						}
						FinishRendering(renderingData.commandBuffer);
						list = m_ActiveRenderPassQueue;
						m_IsPipelineExecuting = false;
					}
					else
					{
						FinishRendering(renderingData.commandBuffer);
						list = m_ActiveRenderPassQueue;
						m_IsPipelineExecuting = false;
					}
				}
				int count2 = list.Count;
				list.Clear();
			}
		}

		private void InternalFinishRendering(global::UnityEngine.Rendering.ScriptableRenderContext context, bool resolveFinalTarget, RenderingData renderingData)
		{
			InternalFinishRendering(resolveFinalTarget, renderingData);
			ResetNativeRenderPassFrameData();
			((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(renderingData.commandBuffer);
			renderingData.commandBuffer.Clear();
		}

		internal static void SortStable(global::System.Collections.Generic.List<global::UnityEngine.Rendering.Universal.ScriptableRenderPass> list)
		{
			if (list.Count < 2)
			{
				return;
			}
			int num = 1;
			int num2 = 2;
			while (true)
			{
				ScriptableRenderPass scriptableRenderPass = list[num];
				int num3 = num2;
				int index;
				while (true)
				{
					if (!(scriptableRenderPass < list[num3 + -2]))
					{
						index = num3 + -1;
						break;
					}
					list[num3 + -1] = list[num3 + -2];
					if (num3 + -1 >= 2)
					{
						num3 += -1;
						continue;
					}
					index = 0;
					break;
				}
				list[index] = scriptableRenderPass;
				if (num + 1 >= list.Count)
				{
					break;
				}
				num++;
				num2++;
			}
		}

		static ScriptableRenderer()
		{
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array = new global::UnityEngine.Rendering.RenderTargetIdentifier[8]
			{
				0,
				default,
				default,
				default,
				default,
				default,
				default,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = 0;
			int num = array.Length;
			array[1] = renderTargetIdentifier;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier2 = 0;
			int num2 = array.Length;
			array[2] = renderTargetIdentifier2;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier3 = 0;
			int num3 = array.Length;
			array[3] = renderTargetIdentifier3;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier4 = 0;
			int num4 = array.Length;
			array[4] = renderTargetIdentifier4;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier5 = 0;
			int num5 = array.Length;
			array[5] = renderTargetIdentifier5;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier6 = 0;
			int num6 = array.Length;
			array[6] = renderTargetIdentifier6;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier7 = 0;
			int num7 = array.Length;
			array[7] = renderTargetIdentifier7;
			m_ActiveColorAttachments = array;
			m_ActiveColorStoreActions = new global::UnityEngine.Rendering.RenderBufferStoreAction[8];
			m_ActiveDepthStoreAction = global::UnityEngine.Rendering.RenderBufferStoreAction.Store;
			global::UnityEngine.Rendering.RenderTargetIdentifier[][] array2 = new global::UnityEngine.Rendering.RenderTargetIdentifier[9][]
			{
				new global::UnityEngine.Rendering.RenderTargetIdentifier[0],
				new global::UnityEngine.Rendering.RenderTargetIdentifier[1] { 0 },
				null,
				null,
				null,
				null,
				null,
				null,
				null
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array3 = new global::UnityEngine.Rendering.RenderTargetIdentifier[2]
			{
				0,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier8 = 0;
			int num8 = array3.Length;
			array3[1] = renderTargetIdentifier8;
			array2[2] = array3;
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array4 = new global::UnityEngine.Rendering.RenderTargetIdentifier[3]
			{
				0,
				default,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier9 = 0;
			int num9 = array4.Length;
			array4[1] = renderTargetIdentifier9;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier10 = 0;
			int num10 = array4.Length;
			array4[2] = renderTargetIdentifier10;
			array2[3] = array4;
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array5 = new global::UnityEngine.Rendering.RenderTargetIdentifier[4]
			{
				0,
				default,
				default,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier11 = 0;
			int num11 = array5.Length;
			array5[1] = renderTargetIdentifier11;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier12 = 0;
			int num12 = array5.Length;
			array5[2] = renderTargetIdentifier12;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier13 = 0;
			int num13 = array5.Length;
			array5[3] = renderTargetIdentifier13;
			array2[4] = array5;
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array6 = new global::UnityEngine.Rendering.RenderTargetIdentifier[5]
			{
				0,
				default,
				default,
				default,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier14 = 0;
			int num14 = array6.Length;
			array6[1] = renderTargetIdentifier14;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier15 = 0;
			int num15 = array6.Length;
			array6[2] = renderTargetIdentifier15;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier16 = 0;
			int num16 = array6.Length;
			array6[3] = renderTargetIdentifier16;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier17 = 0;
			int num17 = array6.Length;
			array6[4] = renderTargetIdentifier17;
			array2[5] = array6;
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array7 = new global::UnityEngine.Rendering.RenderTargetIdentifier[6]
			{
				0,
				default,
				default,
				default,
				default,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier18 = 0;
			int num18 = array7.Length;
			array7[1] = renderTargetIdentifier18;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier19 = 0;
			int num19 = array7.Length;
			array7[2] = renderTargetIdentifier19;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier20 = 0;
			int num20 = array7.Length;
			array7[3] = renderTargetIdentifier20;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier21 = 0;
			int num21 = array7.Length;
			array7[4] = renderTargetIdentifier21;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier22 = 0;
			int num22 = array7.Length;
			array7[5] = renderTargetIdentifier22;
			array2[6] = array7;
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array8 = new global::UnityEngine.Rendering.RenderTargetIdentifier[7]
			{
				0,
				default,
				default,
				default,
				default,
				default,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier23 = 0;
			int num23 = array8.Length;
			array8[1] = renderTargetIdentifier23;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier24 = 0;
			int num24 = array8.Length;
			array8[2] = renderTargetIdentifier24;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier25 = 0;
			int num25 = array8.Length;
			array8[3] = renderTargetIdentifier25;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier26 = 0;
			int num26 = array8.Length;
			array8[4] = renderTargetIdentifier26;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier27 = 0;
			int num27 = array8.Length;
			array8[5] = renderTargetIdentifier27;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier28 = 0;
			int num28 = array8.Length;
			array8[6] = renderTargetIdentifier28;
			array2[7] = array8;
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array9 = new global::UnityEngine.Rendering.RenderTargetIdentifier[8]
			{
				0,
				default,
				default,
				default,
				default,
				default,
				default,
				default
			};
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier29 = 0;
			int num29 = array9.Length;
			array9[1] = renderTargetIdentifier29;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier30 = 0;
			int num30 = array9.Length;
			array9[2] = renderTargetIdentifier30;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier31 = 0;
			int num31 = array9.Length;
			array9[3] = renderTargetIdentifier31;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier32 = 0;
			int num32 = array9.Length;
			array9[4] = renderTargetIdentifier32;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier33 = 0;
			int num33 = array9.Length;
			array9[5] = renderTargetIdentifier33;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier34 = 0;
			int num34 = array9.Length;
			array9[6] = renderTargetIdentifier34;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier35 = 0;
			int num35 = array9.Length;
			array9[7] = renderTargetIdentifier35;
			array2[8] = array9;
			m_TrimmedColorAttachmentCopies = array2;
			s_Planes = new global::UnityEngine.Plane[6];
			s_VectorPlanes = new global::UnityEngine.Vector4[6];
		}
	}
}
