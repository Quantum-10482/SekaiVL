using System;
using System.Runtime.CompilerServices;
using CP;
using ReSekai.Decompiler;
using Sekai.Core;
using Sekai.Core.VirtualLive;
using Sekai.Live;
using Sekai.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sekai.VirtualLive.Graphics
{
	[global::UnityEngine.RequireComponent(typeof(global::UnityEngine.Camera))]
	[global::UnityEngine.ExecuteAlways]
	public class VirtualLivePostEffect : global::UnityEngine.MonoBehaviour
	{
		private struct ScreenSize
		{
			public int Width;

			public int Height;

			public float Aspect => (float)Width / (float)Height;

			public ScreenSize(int width, int height)
			{
				this.Width = width;
				this.Height = height;
			}
		}

		[global::UnityEngine.RangeAttribute(0f, 1f)]
		[global::UnityEngine.SerializeField]
		private float bloomIntensity = 0.1f;

		[global::UnityEngine.SerializeField]
		[global::UnityEngine.RangeAttribute(0f, 3f)]
		private float bloomScatter = 2f;

		private global::UnityEngine.RenderTexture destinationTexture;

		private global::UnityEngine.Camera currentCamera;

		public static int FireCount;   // C3u diag: how many beginCameraRendering calls matched currentCamera (app liveCam)
		public static string LastCam = "";

		private ScreenSize screenSize;

		private global::Sekai.Rendering.SekaiVolume volume = new global::Sekai.Rendering.SekaiVolume();

		private void SetupRenderTexture(ref global::UnityEngine.RenderTexture renderTexture, int width, int height, int depth = 0)
		{
			if (renderTexture != null)
			{
				renderTexture.Release();
			}
			renderTexture = new global::UnityEngine.RenderTexture(width, height, depth, global::UnityEngine.RenderTextureFormat.ARGB32);
		}

		private void SetupTempTextures()
		{
			int width = global::UnityEngine.Screen.width;
			int height = global::UnityEngine.Screen.height;
			screenSize = new ScreenSize
			{
				Width = width,
				Height = height
			};
			global::Sekai.Live.ScreenConfig.ScreenSize renderTextureSize = global::Sekai.Live.LiveConfig.GetRenderTextureSize(global::Sekai.Core.VirtualLive.VirtualLiveConfig.IsHighQuality ? global::Sekai.MVQualityType.High : global::Sekai.MVQualityType.VirtualLiveDefault);
			if (destinationTexture == null)
			{
				global::UnityEngine.Screen.SetResolution(renderTextureSize.width, renderTextureSize.height, fullscreen: true);
			}
			currentCamera.targetTexture = destinationTexture;
		}

		private void SetupTempTextures(global::Sekai.VLQuality quality)
		{
			int width = global::UnityEngine.Screen.width;
			int height = global::UnityEngine.Screen.height;
			screenSize = new ScreenSize
			{
				Width = width,
				Height = height
			};
			global::System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(global::Sekai.Live.ScreenConfig).TypeHandle);
			global::Sekai.Live.ScreenConfig.ResolutionQuality resolutionQuality;
			int frameRate;
			if (quality != global::Sekai.VLQuality.Low)
			{
				if (quality == global::Sekai.VLQuality.High)
				{
					global::System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(global::Sekai.Live.ScreenConfig).TypeHandle);
					resolutionQuality = global::Sekai.Live.ScreenConfig.ResolutionQuality.High;
				}
				else
				{
					resolutionQuality = global::Sekai.Live.ScreenConfig.ResolutionQuality.Middle;
				}
				frameRate = 60;
			}
			else
			{
				global::System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(global::Sekai.Live.ScreenConfig).TypeHandle);
				frameRate = 30;
				resolutionQuality = global::Sekai.Live.ScreenConfig.ResolutionQuality.Low;
			}
			global::CP.FramerateUtility.SetFrameRate(frameRate);
			if (destinationTexture == null)
			{
				global::Sekai.Live.ScreenConfig.DownResolution(resolutionQuality);
			}
			currentCamera.targetTexture = destinationTexture;
		}

		public void Setup(global::UnityEngine.Camera cam, global::UnityEngine.RenderTexture destination = null)
		{
			currentCamera = cam;
			bloomIntensity = 0.07f;
			bloomScatter = 2f;
			destinationTexture = destination;
			SetupTempTextures();
			volume.SetupVolume(gameObject, "LegacyVL");
		}

		public void Setup(global::UnityEngine.Camera camera, global::Sekai.VLQuality quality, global::UnityEngine.RenderTexture destination = null)
		{
			currentCamera = camera;
			bloomIntensity = 0.07f;
			bloomScatter = 2f;
			destinationTexture = destination;
			SetupTempTextures(quality);
			volume.SetupVolume(gameObject, "LegacyVL");
		}

		private bool smaaEnabled;

		/// <summary>SekaiVL quality options: SMAA in the game's own post chain, and a multiplier on its bloom.</summary>
		public void SetQuality(bool smaa, float bloomScale)
		{
			smaaEnabled = smaa;
			bloomIntensity = 0.07f * global::UnityEngine.Mathf.Max(0f, bloomScale);
			if (smaa) volume.EnsureAntialiasing();
			if (currentCamera != null && currentCamera.TryGetComponent<global::UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(out var data))
			{
				data.antialiasingQuality = global::UnityEngine.Rendering.Universal.AntialiasingQuality.High;
			}
		}

		/// <summary>Swap the output without touching the volume, frame rate or screen resolution.</summary>
		public void SetDestination(global::UnityEngine.RenderTexture destination)
		{
			destinationTexture = destination;
			currentCamera.targetTexture = destination;
		}

		private void OnRenderCamera(global::UnityEngine.Rendering.ScriptableRenderContext context, global::UnityEngine.Camera camera)
		{
			if (!(camera != currentCamera))
			{
				FireCount++; LastCam = camera != null ? camera.name : "-"; // C3u diag
				volume.SekaiDof.Disable();
				volume.Bloom.intensity.value = bloomIntensity;
				volume.Bloom.scatter.value = bloomScatter;
				volume.Bloom.useNewBlend.value = true;
				if (volume.Antialiasing != null)
				{
					volume.Antialiasing.mode.value = smaaEnabled ? global::UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing : global::UnityEngine.Rendering.Universal.AntialiasingMode.None;
					volume.Antialiasing.antialiasingQuality.value = global::UnityEngine.Rendering.Universal.AntialiasingQuality.High;
				}
				(global::UnityEngine.Color, float, global::UnityEngine.Vector2) flareLightFactor = GetFlareLightFactor(currentCamera);
				volume.IncidentLight.incidentLightColor.value = new global::UnityEngine.Color
				{
					r = flareLightFactor.Item1.r * flareLightFactor.Item1.a,
					g = flareLightFactor.Item1.g * flareLightFactor.Item1.a,
					b = flareLightFactor.Item1.b * flareLightFactor.Item1.a,
					a = flareLightFactor.Item1.a * flareLightFactor.Item1.a
				};
				volume.IncidentLight.incidentLightPosition.value = flareLightFactor.Item3;
				volume.IncidentLight.incidentLightLength.value = flareLightFactor.Item2;
			}
		}

		private void OnEnable()
		{
			global::UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += OnRenderCamera;
		}

		private void OnDisable()
		{
			global::UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= OnRenderCamera;
			if (destinationTexture == null)
			{
				global::UnityEngine.Screen.SetResolution(screenSize.Width, screenSize.Height, fullscreen: true);
			}
		}

		private (global::UnityEngine.Color, float, global::UnityEngine.Vector2) GetFlareLightFactor(global::UnityEngine.Camera camera)
		{
			global::UnityEngine.Vector3 position = camera.transform.position;
			float x = global::Sekai.Core.SekaiFlareLight.Parameter.LightPosition.x;
			float y = global::Sekai.Core.SekaiFlareLight.Parameter.LightPosition.y;
			float z = global::Sekai.Core.SekaiFlareLight.Parameter.LightPosition.z;
			float num3;
			float num4;
			float num5;
			if ((float)global::System.Math.Sqrt((position.z - z) * (position.z - z) + ((position.x - x) * (position.x - x) + (position.y - y) * (position.y - y))) > 1E-05f)
			{
				float num = (position.y - y) / (float)global::System.Math.Sqrt((position.z - z) * (position.z - z) + ((position.x - x) * (position.x - x) + (position.y - y) * (position.y - y)));
				float num2 = (position.x - x) / (float)global::System.Math.Sqrt((position.z - z) * (position.z - z) + ((position.x - x) * (position.x - x) + (position.y - y) * (position.y - y)));
				num3 = (position.z - z) / (float)global::System.Math.Sqrt((position.z - z) * (position.z - z) + ((position.x - x) * (position.x - x) + (position.y - y) * (position.y - y)));
				num4 = num2;
				num5 = num;
			}
			else
			{
				num4 = global::UnityEngine.Vector3.zero.x;
				num5 = global::UnityEngine.Vector3.zero.y;
				num3 = global::UnityEngine.Vector3.zero.z;
			}
			global::UnityEngine.Vector3 forward = camera.transform.forward;
			float value;
			if (!(num5 * -forward.y - num4 * forward.x - num3 * forward.z < 0f))
			{
				float num6 = num5 * -forward.y - num4 * forward.x - num3 * forward.z;
				float num7 = 1f;
				float num8 = num6;
				uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num8);
				uint num10 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
				value = ((num8 == num7) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | num10)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num10 & 0x7FFFFFFF) > 2139095040 && (num10 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num10 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : ((!(num8 < num7)) ? num7 : num8))))));
			}
			else
			{
				value = 0f;
			}
			float num11 = global::ReSekai.Decompiler.NativeImports.powf(value, 10f);
			global::UnityEngine.Vector3 vector = camera.transform.InverseTransformPoint(global::Sekai.Core.SekaiFlareLight.Parameter.LightPosition);
			float num13;
			float num14;
			if ((float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y)) > 1E-05f)
			{
				float num12 = vector.x / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y));
				num13 = vector.y / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y));
				num14 = num12;
			}
			else
			{
				num14 = global::UnityEngine.Vector3.zero.x;
				num13 = global::UnityEngine.Vector3.zero.y;
			}
			float b = global::Sekai.Core.SekaiFlareLight.Parameter.LightColor.b;
			float a = global::Sekai.Core.SekaiFlareLight.Parameter.LightColor.a;
			float lightSize = global::Sekai.Core.SekaiFlareLight.Parameter.LightSize;
			float r = global::Sekai.Core.SekaiFlareLight.Parameter.LightColor.r;
			float g = global::Sekai.Core.SekaiFlareLight.Parameter.LightColor.g;
			(global::UnityEngine.Color, float, global::UnityEngine.Vector2) result = default;
			global::UnityEngine.Color item = new global::UnityEngine.Color
			{
				r = r,
				g = g,
				b = b
			};
			float num20;
			if (!(num5 * -forward.y - num4 * forward.x - num3 * forward.z < 0f))
			{
				float num15 = num5 * -forward.y - num4 * forward.x - num3 * forward.z;
				float num16 = 1f;
				float num17 = num15;
				uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(num17);
				uint num19 = (uint)global::System.BitConverter.SingleToInt32Bits(num16);
				num20 = ((num17 == num16) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | num19)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040 && (num19 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : ((!(num17 < num16)) ? num16 : num17))))));
			}
			else
			{
				num20 = 0f;
			}
			item.a = (num20 * 0.7f + 0.3f) * ((1f - num11) * 0.5f + a * 0.5f);
			result = (item, (float)global::System.Math.Sqrt(lightSize / (1f - num11)), new global::UnityEngine.Vector2
			{
				x = (1f - num11) * num14 + (1f - num11) * num14,
				y = (1f - num11) * num13 + (1f - num11) * num13
			});
			return result;
		}
	}
}
