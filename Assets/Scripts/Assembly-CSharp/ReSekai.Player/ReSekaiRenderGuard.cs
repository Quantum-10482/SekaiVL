using System;
using UnityEngine;
using UnityEngine.Rendering;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// Unity stops rendering cameras while its window is minimised or not on a desktop, but the simulation goes on.
	/// For captures that would mean the same stale picture again and again, so the missing frame is rendered here.
	/// </summary>
	public sealed class ReSekaiRenderGuard : IDisposable
	{
		private readonly Camera main;
		private int renderedFrame = -1;

		public ReSekaiRenderGuard(Camera main)
		{
			this.main = main;
			RenderPipelineManager.endCameraRendering += OnRendered;
		}

		private void OnRendered(ScriptableRenderContext context, Camera camera)
		{
			if (camera == main) renderedFrame = Time.frameCount;
		}

		/// <summary>Call at the end of the frame, before reading the picture.</summary>
		public void EnsureRendered()
		{
			if (main == null || renderedFrame == Time.frameCount) return;
			RenderTargets(null);
		}

		/// <summary>
		/// Draws what the stage screens show, now, for a render outside the frame's own. The screens first take up a
		/// texture that was replaced (by themselves they look once a frame, after Update).
		/// </summary>
		public static void RenderStageScreens(Camera main)
		{
			Sekai.Rendering.Utility.System.SingletonMonoBehaviour<Sekai.Core.LiveMonitorManager>.Instance.Refresh();
			RenderTargets(main);
		}

		private static void RenderTargets(Camera except)
		{
			Camera[] cameras = Camera.allCameras;
			Array.Sort(cameras, (a, b) => a.depth.CompareTo(b.depth));
			foreach (Camera camera in cameras)
			{
				if (camera != except && camera.targetTexture != null) camera.Render();
			}
		}

		public void Dispose()
		{
			RenderPipelineManager.endCameraRendering -= OnRendered;
		}
	}
}
