using Sekai.Rendering.Utility.System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiAfterTransparentRenderPass : global::UnityEngine.Rendering.Universal.ScriptableRenderPass
	{
		public static int ExecCount; // C2z: counted at Execute entry (before _isExecutable gate) to see if this pass runs per live frame
		private SekaiBuffer _buffer;

		private bool _isExecutable;

		public SekaiAfterTransparentRenderPass()
		{
			renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents;
			profilingSampler = new global::UnityEngine.Rendering.ProfilingSampler("AfterTransparent");
		}

		public void Setup(SekaiBuffer buffer)
		{
			_buffer = null;
			_isExecutable = false;
			if (buffer != null)
			{
				_buffer = buffer;
				if (global::Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Rendering.LensFlareManager>.IsExistInstance)
				{
					global::Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Rendering.LensFlareManager>.Instance.SetupHandler(_buffer.DepthAttachment);
				}
			}
		}

		public override void Configure(global::UnityEngine.Rendering.CommandBuffer cmd, global::UnityEngine.RenderTextureDescriptor cameraTextureDescriptor)
		{
			SekaiBuffer buffer = _buffer;
			if (buffer != null)
			{
				ConfigureTarget(buffer.SekaiBufferColorHandle, _buffer.DepthAttachment);
				_isExecutable = true;
			}
		}

		public override void Execute(global::UnityEngine.Rendering.ScriptableRenderContext context, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			ExecCount++; // C2z forensic (runs even if _isExecutable gate below skips)
			if (_isExecutable && global::Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Rendering.LensFlareManager>.IsExistInstance)
			{
				global::UnityEngine.Rendering.CommandBuffer commandBuffer = global::UnityEngine.Rendering.CommandBufferPool.Get();
				global::UnityEngine.Rendering.ProfilingSampler sampler = profilingSampler;
				global::UnityEngine.Rendering.ProfilingScope profilingScope = default;
				using (new global::UnityEngine.Rendering.ProfilingScope(commandBuffer, sampler))
				{
					global::Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Rendering.LensFlareManager>.Instance.UpdateFlareElements(renderingData.cameraData);
					global::Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Rendering.LensFlareManager>.Instance.ComputeFlareOcclusion(commandBuffer, renderingData.cameraData);
					global::Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Rendering.LensFlareManager>.Instance.DrawFlares(commandBuffer, renderingData.cameraData);
				}
				((global::UnityEngine.Rendering.ScriptableRenderContext)context).ExecuteCommandBuffer(commandBuffer);
				commandBuffer.Clear();
				global::UnityEngine.Rendering.CommandBufferPool.Release(commandBuffer);
			}
		}

		public bool IsAvailableLensFlare()
		{
			if (LensFlareManager.IsAvailable())
			{
				return global::Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Rendering.LensFlareManager>.IsExistInstance;
			}
			return false;
		}
	}
}
