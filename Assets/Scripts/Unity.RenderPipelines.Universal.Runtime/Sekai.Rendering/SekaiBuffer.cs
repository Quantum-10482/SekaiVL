using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiBuffer
	{
		internal enum BufferHandles
		{
			Color,
			Depth,
			Brightness,
			Count
		}

		private static class RenderTargetNames
		{
			public const string Color = "_ColorBuffer";

			public const string Depth = "_DepthBuffer";

			public const string Brightness = "_BrightnessBuffer";
		}

		private readonly global::UnityEngine.Rendering.RTHandle[] sekaiBufferHandles;

		private global::UnityEngine.Rendering.RTHandle depthAttachment;

		internal global::UnityEngine.Rendering.RTHandle[] SekaiBufferHandles => sekaiBufferHandles;

		internal global::UnityEngine.Rendering.RTHandle SekaiBufferColorHandle => sekaiBufferHandles[0];

		internal global::UnityEngine.Rendering.RTHandle SekaiBufferDepthHandle => sekaiBufferHandles[1];

		internal global::UnityEngine.Rendering.RTHandle SekaiBufferBrightnessHandle => sekaiBufferHandles[2];

		internal global::UnityEngine.Rendering.RTHandle DepthAttachment => depthAttachment;

		internal global::UnityEngine.Experimental.Rendering.GraphicsFormat[] SekaiBufferHandleFormats { get; }

		public global::UnityEngine.FilterMode[] BufferFilterModes { get; }

		internal SekaiBuffer()
		{
			global::UnityEngine.ColorSpace activeColorSpace = global::UnityEngine.QualitySettings.activeColorSpace;
			SekaiBufferHandleFormats = new global::UnityEngine.Experimental.Rendering.GraphicsFormat[3];
			global::UnityEngine.Experimental.Rendering.GraphicsFormat[] array = SekaiBufferHandleFormats;
			int num = array.Length;
			array[0] = ((activeColorSpace != global::UnityEngine.ColorSpace.Linear) ? global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm : global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB);
			if (num == 1)
			{
				throw new global::System.IndexOutOfRangeException();
			}
			array[1] = ((activeColorSpace != global::UnityEngine.ColorSpace.Linear) ? global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm : global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB);
			array[2] = ((activeColorSpace != global::UnityEngine.ColorSpace.Linear) ? global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm : global::UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB);
			BufferFilterModes = new global::UnityEngine.FilterMode[3];
			global::UnityEngine.FilterMode[] array2 = BufferFilterModes;
			int num2 = array2.Length;
			array2[0] = global::UnityEngine.FilterMode.Point;
			array2[1] = global::UnityEngine.FilterMode.Point;
			array2[2] = global::UnityEngine.FilterMode.Point;
			SetupBufferAttachments(ref sekaiBufferHandles);
		}

		public void Setup(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RTHandle depthAttachment)
		{
			this.depthAttachment = depthAttachment;
			global::UnityEngine.Rendering.RTHandle[] array = sekaiBufferHandles;
			if (array == null)
			{
				return;
			}
			int num = array.Length;
			if (num == 0 || num < 1)
			{
				return;
			}
			long num2 = 0L;
			while (true)
			{
				if ((uint)num2 >= (uint)num)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				ClearRenderTarget(cmd, array[(nint)num2]);
				array = sekaiBufferHandles;
				num = array.Length;
				if (num2 + 1L >= num)
				{
					break;
				}
				num2++;
			}
		}

		private void ClearRenderTarget(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.Rendering.RTHandle handle)
		{
			cmd.SetRenderTarget(handle.nameID);
			cmd.ClearRenderTarget(clearDepth: false, clearColor: true, new global::UnityEngine.Color
			{
				a = global::Sekai.Rendering.SekaiPassthrough.Enabled ? 0f : 1f
			});
		}

		public void AllocSekaiBufferHandles(global::UnityEngine.RenderTextureDescriptor cameraTextureDescriptor)
		{
			global::UnityEngine.Rendering.RTHandle[] array = sekaiBufferHandles;
			int num = 0;
			long num2 = 0L;
			while (true)
			{
				if (num >= array.Length)
				{
					return;
				}
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor = cameraTextureDescriptor;
				renderTextureDescriptor.depthBufferBits = 0;
				global::UnityEngine.Experimental.Rendering.GraphicsFormat graphicsFormat = SekaiBufferHandleFormats[(nint)num2];
				global::UnityEngine.RenderTextureDescriptor renderTextureDescriptor2 = renderTextureDescriptor;
				renderTextureDescriptor2.stencilFormat = global::UnityEngine.Experimental.Rendering.GraphicsFormat.None;
				global::UnityEngine.RenderTextureDescriptor descriptor = renderTextureDescriptor2;
				descriptor.graphicsFormat = graphicsFormat;
				global::UnityEngine.FilterMode[] array2 = BufferFilterModes;
				if ((uint)num >= (uint)array2.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				global::UnityEngine.Rendering.RTHandle[] array3 = sekaiBufferHandles;
				global::UnityEngine.Rendering.RTHandle rTHandle = array3[(nint)num2];
				if (rTHandle == null)
				{
					throw new global::System.NullReferenceException();
				}
				global::UnityEngine.FilterMode filterMode = array2[(nint)num2];
				string name = rTHandle.name;
				if ((uint)num >= (uint)array3.Length)
				{
					break;
				}
				bool flag = global::UnityEngine.Rendering.Universal.RenderingUtils.ReAllocateIfNeeded(ref array3[(nint)num2], in descriptor, filterMode, global::UnityEngine.TextureWrapMode.Repeat, isShadowMap: false, 1, 0f, name);
				array = sekaiBufferHandles;
				num++;
				num2++;
			}
			throw new global::System.IndexOutOfRangeException();
		}

		public void ReleaseMRT()
		{
			global::UnityEngine.Rendering.RTHandle[] array = sekaiBufferHandles;
			if (array != null)
			{
				int num = 0;
				long num2 = 0L;
				while (num < array.Length)
				{
					array[(nint)num2].Release();
					array = sekaiBufferHandles;
					num++;
					num2++;
				}
			}
		}

		private void SetupBufferAttachments(ref global::UnityEngine.Rendering.RTHandle[] sekaiBufferHandles)
		{
			sekaiBufferHandles = new global::UnityEngine.Rendering.RTHandle[3];
			string[] array = new string[3] { "_ColorBuffer", "_DepthBuffer", "_BrightnessBuffer" };
			int nameID = global::UnityEngine.Shader.PropertyToID("_ColorBuffer");
			int nameID2 = global::UnityEngine.Shader.PropertyToID("_DepthBuffer");
			int nameID3 = global::UnityEngine.Shader.PropertyToID("_BrightnessBuffer");
			global::UnityEngine.Rendering.RenderTargetIdentifier[] array2 = new global::UnityEngine.Rendering.RenderTargetIdentifier[3];
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier = default;
			array2[0] = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID);
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier2 = default;
			renderTargetIdentifier2 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID2);
			int num = array2.Length;
			array2[1] = renderTargetIdentifier2;
			global::UnityEngine.Rendering.RenderTargetIdentifier renderTargetIdentifier3 = default;
			renderTargetIdentifier3 = new global::UnityEngine.Rendering.RenderTargetIdentifier(nameID3);
			int num2 = array2.Length;
			array2[2] = renderTargetIdentifier3;
			global::UnityEngine.Rendering.RTHandle[] array3 = sekaiBufferHandles;
			long num3 = 0L;
			while (true)
			{
				if (num3 >= array3.Length)
				{
					return;
				}
				if ((uint)num3 >= (uint)array2.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				global::UnityEngine.Rendering.RTHandle rTHandle = global::UnityEngine.Rendering.RTHandles.Alloc(array2[(nint)num3], array[(nint)num3]);
				if (rTHandle != null)
				{
					object obj = rTHandle;
					if (((!array3.GetType().GetElementType().IsInstanceOfType(obj)) ? null : obj) == null)
					{
						break;
					}
				}
				array3[(nint)num3] = rTHandle;
				array3 = sekaiBufferHandles;
				num3++;
			}
			throw new global::System.ArrayTypeMismatchException();
		}
	}
}
