using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiDrawObjectsRendererFeature : global::UnityEngine.Rendering.Universal.ScriptableRendererFeature
	{
		[global::System.SerializableAttribute]
		protected enum SekaiDrawObjectsRenderQueueType
		{
			opaque,
			transparent
		}

		[global::System.SerializableAttribute]
		protected class SekaiDrawObjectsSettings
		{
			public global::UnityEngine.Rendering.Universal.RenderPassEvent Event = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingOpaques;

			public SekaiDrawObjectsRenderQueueType RenderQueueType;

			public bool UseCustomRenderQueueRange;

			public int RenderQueueLowerBound;

			public int RenderQueueUpperBound;

			public SekaiShaderTagType[] ShaderTagTypes = new SekaiShaderTagType[1];
		}

		[global::UnityEngine.SerializeField]
		private SekaiDrawObjectsSettings m_Settings = new SekaiDrawObjectsSettings();

		private SekaiDrawObjectsPass[] m_Passes;

		protected SekaiDrawObjectsSettings Settings => m_Settings;

		protected SekaiDrawObjectsPass[] Passes => m_Passes;

		public override void Create()
		{
			CreatePasses(in m_Settings, out m_Passes);
		}

		public override void AddRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return; // B1: skip Sekai custom pass under XR
			if (renderer != null && m_Passes != null)
			{
				EnqueuePasses(in m_Passes, renderer);
			}
		}

		public override void SetupRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (renderer != null && renderer is SekaiRenderer)
			{
				SetupRenderPass(in m_Settings, in m_Passes, renderer as SekaiRenderer);
			}
		}

		protected void CreatePasses(in SekaiDrawObjectsSettings settings, out SekaiDrawObjectsPass[] passes)
		{
			SekaiDrawObjectsSettings sekaiDrawObjectsSettings = settings;
			if (sekaiDrawObjectsSettings != null)
			{
				SekaiShaderTagType[] shaderTagTypes = sekaiDrawObjectsSettings.ShaderTagTypes;
				if (shaderTagTypes == null)
				{
					passes = null;
					return;
				}
				if (shaderTagTypes.Length <= 0)
				{
					passes = null;
					return;
				}
				string profilerTag = name;
				SekaiDrawObjectsSettings sekaiDrawObjectsSettings2 = settings;
				global::UnityEngine.Rendering.Universal.RenderPassEvent evt = sekaiDrawObjectsSettings2.Event;
				bool useCustomRenderQueueRange = sekaiDrawObjectsSettings2.UseCustomRenderQueueRange;
				SekaiDrawObjectsRenderQueueType renderQueueType = sekaiDrawObjectsSettings2.RenderQueueType;
				global::UnityEngine.Rendering.RenderQueueRange renderQueueRange;
				if (!useCustomRenderQueueRange)
				{
					renderQueueRange = ((renderQueueType == SekaiDrawObjectsRenderQueueType.opaque) ? global::UnityEngine.Rendering.RenderQueueRange.opaque : global::UnityEngine.Rendering.RenderQueueRange.transparent);
				}
				else
				{
					int renderQueueLowerBound = sekaiDrawObjectsSettings2.RenderQueueLowerBound;
					int renderQueueUpperBound = sekaiDrawObjectsSettings2.RenderQueueUpperBound;
					renderQueueRange = default;
					renderQueueRange = new global::UnityEngine.Rendering.RenderQueueRange(renderQueueLowerBound, renderQueueUpperBound);
				}
				int num = settings.ShaderTagTypes.Length;
				passes = new SekaiDrawObjectsPass[num];
				if (num < 1)
				{
					return;
				}
				long num2 = 8L;
				int num3 = 0;
				while (true)
				{
					SekaiShaderTagType shaderTagType = settings.ShaderTagTypes[(nint)(num2 + -8L)];
					SekaiDrawObjectsPass[] array = passes;
					SekaiDrawObjectsPass sekaiDrawObjectsPass = new SekaiDrawObjectsPass(profilerTag, shaderTagType, renderQueueType == SekaiDrawObjectsRenderQueueType.opaque, evt, renderQueueRange);
					if (array == null)
					{
						throw new global::System.NullReferenceException();
					}
					if (sekaiDrawObjectsPass != null)
					{
						object obj = sekaiDrawObjectsPass;
						if (((!array.GetType().GetElementType().IsInstanceOfType(obj)) ? null : obj) == null)
						{
							throw new global::System.ArrayTypeMismatchException();
						}
					}
					if ((uint)(num2 + -8L) >= (uint)array.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					array[num3] = sekaiDrawObjectsPass;
					if (0L - (long)(uint)num + (num2 + 1L) == 8L)
					{
						break;
					}
					num2++;
					num3++;
				}
			}
			else
			{
				passes = null;
			}
		}

		protected void EnqueuePasses(in SekaiDrawObjectsPass[] passes, global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer)
		{
			SekaiDrawObjectsPass[] array = passes;
			if (array == null)
			{
				return;
			}
			for (long num = 0L; num < array.Length; num++)
			{
				SekaiDrawObjectsPass sekaiDrawObjectsPass = array[(nint)num];
				if (sekaiDrawObjectsPass != null)
				{
					renderer.EnqueuePass(sekaiDrawObjectsPass);
					array = passes;
				}
			}
		}

		private void SetupRenderPass<T>(in SekaiDrawObjectsSettings settings, in SekaiDrawObjectsPass[] passes, T renderer) where T : global::UnityEngine.Rendering.Universal.ScriptableRenderer
		{
			SekaiDrawObjectsSettings sekaiDrawObjectsSettings = settings;
			if (sekaiDrawObjectsSettings == null)
			{
				return;
			}
			SekaiDrawObjectsPass[] array = passes;
			if (array == null)
			{
				return;
			}
			string text;
			if (renderer != null)
			{
				if (renderer is SekaiRenderer)
				{
					SekaiRenderer sekaiRenderer = renderer as SekaiRenderer;
					SekaiRendererData data = sekaiRenderer.Data;
					if (data is null)
					{
						throw new global::System.NullReferenceException();
					}
					SekaiDrawObjectsRenderQueueType renderQueueType = sekaiDrawObjectsSettings.RenderQueueType;
					global::UnityEngine.Rendering.Universal.StencilStateData stencilData = sekaiRenderer.StencilData;
					global::UnityEngine.Rendering.StencilState defaultStencilState = sekaiRenderer.DefaultStencilState;
					global::UnityEngine.LayerMask layerMask = ((renderQueueType != SekaiDrawObjectsRenderQueueType.opaque) ? data.transparentLayerMask : data.opaqueLayerMask);
					SekaiBuffer sekaiBuffer = sekaiRenderer.SekaiBuffer;
					for (long num = 0L; num < array.Length; num++)
					{
						SekaiDrawObjectsPass sekaiDrawObjectsPass = array[(nint)num];
						if (sekaiDrawObjectsPass != null)
						{
							sekaiDrawObjectsPass.Setup(layerMask, defaultStencilState, stencilData.stencilReference, sekaiBuffer);
							array = passes;
						}
					}
					return;
				}
				text = renderer.GetType().Name;
			}
			else
			{
				text = null;
			}
			global::UnityEngine.Debug.LogWarning("[SekaiDrawObjectsRendererFeature] SekaiDrawObjectsRendererPass is not support current renderer " + text);
		}
	}
}
