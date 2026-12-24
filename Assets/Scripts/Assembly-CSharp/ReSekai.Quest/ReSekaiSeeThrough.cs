using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ReSekai
{
	/// <summary>
	/// Eye pictures the room shows through: black where nothing was drawn, with the drawn part as their alpha. The game's
	/// last passes write alpha 1 everywhere, so it is taken from the scene's depth instead, right after the solid things
	/// (the performers with their hair and faces) are drawn. Light, smoke and fire leave no depth: they are added to the room.
	/// </summary>
	public sealed class ReSekaiSeeThrough : IDisposable
	{
		private sealed class CoveragePass : ScriptableRenderPass
		{
			public Material Material;
			public RTHandle Target;

			public CoveragePass()
			{
				renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
			}

			public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData renderingData)
			{
				ConfigureTarget(Target, renderingData.cameraData.renderer.cameraDepthTargetHandle);
				ConfigureClear(ClearFlag.Color, Color.white);
			}

			public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
			{
				CommandBuffer cmd = CommandBufferPool.Get("ReSekaiSeeThrough");
				cmd.DrawProcedural(Matrix4x4.identity, Material, 0, MeshTopology.Triangles, 3);
				context.ExecuteCommandBuffer(cmd);
				CommandBufferPool.Release(cmd);
			}
		}

		private static readonly int CoverageId = Shader.PropertyToID("_ReSekaiCoverage");
		private static readonly int FlipId = Shader.PropertyToID("_ReSekaiFlip");

		private readonly CoveragePass pass = new CoveragePass();
		private RenderTexture coverage;
		private Camera camera;
		private CameraClearFlags savedFlags;
		private Color savedBackground;

		public ReSekaiSeeThrough()
		{
			pass.Material = new Material(Resources.Load<Shader>("resekai/seethrough")) { hideFlags = HideFlags.HideAndDontSave };
		}

		/// <summary>Before the eyes; <paramref name="size"/> and <paramref name="msaa"/> are those of the pictures they render to.</summary>
		public void Begin(Camera eyeCamera, Vector2Int size, int msaa)
		{
			if (coverage == null || coverage.width != size.x || coverage.height != size.y || coverage.antiAliasing != msaa)
			{
				Release();
				coverage = new RenderTexture(size.x, size.y, 0, RenderTextureFormat.R8) { name = "ReSekaiCoverage", antiAliasing = msaa };
				coverage.Create();
				pass.Target = RTHandles.Alloc(coverage);
			}
			camera = eyeCamera;
			savedFlags = camera.clearFlags;
			savedBackground = camera.backgroundColor;
			camera.clearFlags = CameraClearFlags.SolidColor;
			camera.backgroundColor = Color.clear;
			RenderPipelineManager.beginCameraRendering += AddPass;
		}

		/// <summary>One eye's render with its coverage as alpha; <paramref name="flip"/>: left and right swapped.</summary>
		public void Copy(RenderTexture render, RenderTexture picture, bool flip)
		{
			pass.Material.SetFloat(FlipId, flip ? 1f : 0f);
			pass.Material.SetTexture(CoverageId, coverage);
			Graphics.Blit(render, picture, pass.Material, 1);
		}

		/// <summary>After the eyes.</summary>
		public void End()
		{
			if (camera == null) return;
			RenderPipelineManager.beginCameraRendering -= AddPass;
			camera.clearFlags = savedFlags;
			camera.backgroundColor = savedBackground;
			camera = null;
		}

		private void AddPass(ScriptableRenderContext context, Camera rendered)
		{
			if (rendered == camera) camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
		}

		private void Release()
		{
			pass.Target?.Release();
			pass.Target = null;
			if (coverage == null) return;
			coverage.Release();
			UnityEngine.Object.Destroy(coverage);
			coverage = null;
		}

		public void Dispose()
		{
			RenderPipelineManager.beginCameraRendering -= AddPass;
			End();
			Release();
			UnityEngine.Object.Destroy(pass.Material);
		}
	}
}
