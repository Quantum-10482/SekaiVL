using Sekai.Rendering.Mysekai.Volumes;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace Sekai.Rendering.Mysekai
{
	public class MysekaiPostProcessingFeature2022 : global::UnityEngine.Rendering.Universal.ScriptableRendererFeature
	{
		[global::UnityEngine.SerializeField]
		private bool allowFinalPostProcess = true;

		[global::UnityEngine.SerializeField]
		private bool enabledFastDofInSceneView;

		private readonly UberMaterialLibrary _materialLibrary = new UberMaterialLibrary();

		private MysekaiTextureSetupPass _textureSetupPass;

		private FastDofPass _fastDofPass;

		private MysekaiUberPostProcessingPass2022 _uberPostProcessingPass;

		private MysekaiFinalPostProcessingPass _finalPostProcessingPass;

		private global::UnityEngine.Rendering.Universal.Internal.CopyColorPass _renderPhotoShotPass;

		private const global::UnityEngine.Rendering.Universal.RenderPassEvent TextureSetupEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRendering;

		private const global::UnityEngine.Rendering.Universal.RenderPassEvent DofEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)598;

		private const global::UnityEngine.Rendering.Universal.RenderPassEvent CopyColorEvent = (global::UnityEngine.Rendering.Universal.RenderPassEvent)599;

		private const global::UnityEngine.Rendering.Universal.RenderPassEvent PostProcessEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing;

		public override void Create()
		{
			_materialLibrary.Load();
			_fastDofPass = new FastDofPass();
			_textureSetupPass = new MysekaiTextureSetupPass();
			_uberPostProcessingPass = new MysekaiUberPostProcessingPass2022(_materialLibrary);
			_finalPostProcessingPass = new MysekaiFinalPostProcessingPass(_materialLibrary);
		}

		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing: false);
			_materialLibrary.Unload();
			_fastDofPass.Cleanup();
			_uberPostProcessingPass.Cleanup();
			MysekaiBuffer.Cleanup();
		}

		public override void SetupRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			base.SetupRenderPasses(renderer, in renderingData);
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return;
			if (!renderingData.cameraData.isPreviewCamera && renderingData.postProcessingEnabled)
			{
				MysekaiBuffer.ReAllocateTextureIfNeeded(in renderingData.cameraData.cameraTargetDescriptor);
				SetupPostProcessingPass(in renderingData);
			}
		}

		public override void AddRenderPasses(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, ref global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			// DIAGNOSTIC: skip custom Mysekai post passes under XR (isolate GL_INVALID_OPERATION).
			if (global::UnityEngine.Rendering.Universal.PlatformAutoDetect.isXRMobile) return;
			if (renderingData.cameraData.renderType != global::UnityEngine.Rendering.Universal.CameraRenderType.Overlay && !renderingData.cameraData.isPreviewCamera && renderingData.postProcessingEnabled)
			{
				global::UnityEngine.Rendering.VolumeStack stack = global::UnityEngine.Rendering.VolumeManager.instance.stack;
				global::UnityEngine.Camera camera = renderingData.cameraData.camera;
				AddTextureSetupPass(renderer);
				AddFastDofPass(renderer, renderingData);
				AddPostProcessingPass(renderer, stack, camera);
			}
		}

		private void AddTextureSetupPass(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer)
		{
			MysekaiTextureSetupPass textureSetupPass = _textureSetupPass;
			if (textureSetupPass != null)
			{
				textureSetupPass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRendering;
				renderer.EnqueuePass(textureSetupPass);
			}
			else
			{
				global::UnityEngine.Debug.LogError("TextureSetupPass is null.");
			}
		}

		private void SetupPostProcessingPass(in global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			MysekaiUberPostProcessingPass2022 uberPostProcessingPass = _uberPostProcessingPass;
			if (uberPostProcessingPass != null)
			{
				uberPostProcessingPass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing;
				global::UnityEngine.RenderTextureDescriptor cameraTargetDescriptor = renderingData.cameraData.cameraTargetDescriptor;
				uberPostProcessingPass.Setup(in renderingData.cameraData.cameraTargetDescriptor);
			}
			else
			{
				global::UnityEngine.Debug.LogError("_uberPostProcessingPass is null.");
			}
		}

		private void AddPostProcessingPass(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, global::UnityEngine.Rendering.VolumeStack volumeStack, global::UnityEngine.Camera camera)
		{
			MysekaiUberPostProcessingPass2022 uberPostProcessingPass = _uberPostProcessingPass;
			if (uberPostProcessingPass != null)
			{
				uberPostProcessingPass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing;
				renderer.EnqueuePass(uberPostProcessingPass);
				bool flag = MysekaiCameraCaptureBridge.IsCameraActive(camera);
				global::Sekai.Rendering.Mysekai.Volumes.FXAAVolume component = volumeStack.GetComponent<global::Sekai.Rendering.Mysekai.Volumes.FXAAVolume>();
				if (allowFinalPostProcess)
				{
					bool value = component.enable.value;
					if (flag || value)
					{
						MysekaiFinalPostProcessingPass finalPostProcessingPass = _finalPostProcessingPass;
						finalPostProcessingPass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingPostProcessing;
						renderer.EnqueuePass(finalPostProcessingPass);
					}
				}
			}
			else
			{
				global::UnityEngine.Debug.LogError("_uberPostProcessingPass is null.");
			}
		}

		private void AddFastDofPass(global::UnityEngine.Rendering.Universal.ScriptableRenderer renderer, global::UnityEngine.Rendering.Universal.RenderingData renderingData)
		{
			if (!(global::UnityEngine.Rendering.VolumeManager.instance.stack.GetComponent<FastDofVolume>().intensity.value > 0f))
			{
				return;
			}
			if (renderingData.cameraData.cameraType != global::UnityEngine.CameraType.Game)
			{
				if (renderingData.cameraData.cameraType == global::UnityEngine.CameraType.SceneView && enabledFastDofInSceneView)
				{
					FastDofPass fastDofPass = _fastDofPass;
					fastDofPass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingPostProcessing;
					renderer.EnqueuePass(fastDofPass);
				}
			}
			else
			{
				FastDofPass fastDofPass = _fastDofPass;
				fastDofPass.renderPassEvent = global::UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingPostProcessing;
				renderer.EnqueuePass(fastDofPass);
			}
		}

		private void SetupMaterials()
		{
			_materialLibrary.Load();
		}

		private void DisposeMaterials()
		{
			_materialLibrary.Unload();
		}
	}
}
