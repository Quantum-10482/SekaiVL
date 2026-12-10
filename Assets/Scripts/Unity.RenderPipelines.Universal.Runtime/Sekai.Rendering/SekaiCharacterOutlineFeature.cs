using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Sekai.Rendering
{
	public class SekaiCharacterOutlineFeature : global::UnityEngine.Rendering.Universal.ScriptableRendererFeature
	{
		[global::UnityEngine.SerializeField]
		private SekaiCharacterOutlinePass.OutlineSettings settings = new SekaiCharacterOutlinePass.OutlineSettings();

		private SekaiCharacterOutlinePass pass;

		public override void Create()
		{
			pass = new SekaiCharacterOutlinePass();
		}

		public override void AddRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return; // B1: skip Sekai custom pass under XR
			renderer.EnqueuePass(pass);
		}

		public override void SetupRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			pass.Setup(settings);
			pass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRendering;
		}
	}
}
