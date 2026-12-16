using System;
using System.Collections;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ReSekai
{
	/// <summary>
	/// A still of the stage as the camera draws it, without the interface, at a size and picture quality of its own. The
	/// player lends its camera for one render at the end of a frame (IReSekaiPlayer.BeginStill … EndStill, within one call),
	/// so neither the picture on screen nor the playback changes. Reading the picture back, encoding and writing it then go
	/// on by themselves, and finish even when the player is left meanwhile.
	/// </summary>
	public class ReSekaiScreenshot : MonoBehaviour
	{
		public enum ImageFormat { Png = 0, Jpg = 1 }
		public enum ResolutionPreset { MatchRecord = 0, MatchPreview = 1, P1080 = 2, P1440 = 3, Uhd4K = 4, Uhd8K = 5 }

		public static readonly string[] ResolutionLabels = { "同录制", "同观看", "1080p", "1440p", "4K", "8K" };
		public static readonly string[] FormatLabels = { "PNG", "JPG" };
		public static readonly string[] QualitySourceLabels = { "录制画质", "观看画质" };
		private const string PrefFormat = "SCREENSHOT_FORMAT";
		private const string PrefPng16 = "SCREENSHOT_PNG16";
		private const string PrefUseRecordQuality = "SCREENSHOT_USE_RECORD_QUALITY";
		private const string PrefResolution = "SCREENSHOT_RESOLUTION";

		/// <summary>What one still should be.</summary>
		public sealed class Options
		{
			public int Width, Height;
			public ImageFormat Format;
			public bool Png16;
			public ReSekaiQualityProfile Quality;
		}

		private IReSekaiPlayer player;
		/// <summary>The latest still. Static: it may outlive the player it was taken in, and the next one has to wait for it.</summary>
		private static Still current;
		private Still waiting;

		/// <summary>A still is being taken or saved; there is one at a time (an 8K one holds hundreds of megabytes).</summary>
		public static bool IsBusy => current != null && !current.Done;

		/// <summary>16-bit PNG needs a 16-bit target and a readback that takes its format (ReadPixels gives 8 bits).</summary>
		public static bool CanPng16 => SystemInfo.supportsAsyncGPUReadback && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB64);

		// ------------------------------------------------------------------ the choices of the 截屏 tab

		public ImageFormat Format
		{
			get => (ImageFormat)Mathf.Clamp(PlayerPrefs.GetInt(PrefFormat, 0), 0, FormatLabels.Length - 1);
			set { if (Format != value) SavePref(PrefFormat, (int)value); }
		}

		public bool Png16
		{
			get => PlayerPrefs.GetInt(PrefPng16, 0) != 0;
			set { if (Png16 != value) SavePref(PrefPng16, value ? 1 : 0); }
		}

		public bool UseRecordQuality
		{
			get => PlayerPrefs.GetInt(PrefUseRecordQuality, 1) != 0;
			set { if (UseRecordQuality != value) SavePref(PrefUseRecordQuality, value ? 1 : 0); }
		}

		public ResolutionPreset Resolution
		{
			get => (ResolutionPreset)Mathf.Clamp(PlayerPrefs.GetInt(PrefResolution, 0), 0, ResolutionLabels.Length - 1);
			set { if (Resolution != value) SavePref(PrefResolution, (int)value); }
		}

		private static void SavePref(string key, int value)
		{
			PlayerPrefs.SetInt(key, value);
			PlayerPrefs.Save();
		}

		public void Setup(IReSekaiPlayer owner) => player = owner;

		/// <summary>The still the tab's choices stand for right now.</summary>
		public Options Chosen()
		{
			Vector2Int size = ChosenSize();
			return new Options
			{
				Width = size.x, Height = size.y, Format = Format, Png16 = Png16,
				Quality = UseRecordQuality ? ReSekaiRenderQuality.Record : ReSekaiRenderQuality.Preview
			};
		}

		private Vector2Int ChosenSize()
		{
			switch (Resolution)
			{
				case ResolutionPreset.P1080: return new Vector2Int(1920, 1080);
				case ResolutionPreset.P1440: return new Vector2Int(2560, 1440);
				case ResolutionPreset.Uhd4K: return new Vector2Int(3840, 2160);
				case ResolutionPreset.Uhd8K: return new Vector2Int(7680, 4320);
				case ResolutionPreset.MatchPreview:
					Vector2Int watched = player.CurrentOutputSize;
					return watched.x >= 16 && watched.y >= 16 ? watched : new Vector2Int(1920, 1080);
				default: return new Vector2Int(player.Recorder.Width, player.Recorder.Height);
			}
		}

		// ------------------------------------------------------------------ taking one

		/// <summary>
		/// Takes a still at the end of this frame. <paramref name="done"/> hears on the main thread how it went, unless the
		/// player has been left by then. Throws when none can be taken now.
		/// </summary>
		public Still Take(Options options, Action<Still> done = null)
		{
			if (player == null || player.Phase != ReSekaiPlayerPhase.Ready) throw new InvalidOperationException("播放器未就绪");
			if (player.IsRecorderBusy) throw new InvalidOperationException("录制中不能截屏");
			if (IsBusy) throw new InvalidOperationException("上一张截屏还在保存");
			if (Math.Max(options.Width, options.Height) > SystemInfo.maxTextureSize) throw new InvalidOperationException("截屏分辨率超过设备上限");
			waiting = current = new Still(options);
			StartCoroutine(Run(current, done));
			return current;
		}

		private IEnumerator Run(Still still, Action<Still> done)
		{
			// The frame under way (a single step's, too) is finished first.
			yield return new WaitForEndOfFrame();
			waiting = null;
			try
			{
				Render(still);
			}
			catch (Exception ex)
			{
				still.Fail(ex);
			}
			while (!still.Done) yield return null;
			if (still.Error != null) Debug.LogException(still.Error);
			done?.Invoke(still);
		}

		private void OnDestroy() => waiting?.Fail(new OperationCanceledException("已退出播放"));

		private void Render(Still still)
		{
			if (player.Phase != ReSekaiPlayerPhase.Ready || player.IsRecorderBusy) throw new InvalidOperationException("播放器未就绪");
			Options wanted = still.Wanted;
			int width = wanted.Width, height = wanted.Height;
			Camera camera = player.MainCamera;
			RenderTexture watched = player.RenderTexture;
			if (camera == null || watched == null) throw new InvalidOperationException("画面纹理丢失");
			var shader = Resources.Load<Shader>("resekai/capture");
			if (shader == null || !shader.isSupported) throw new InvalidOperationException("截屏着色器不可用");

			// As the recorder: what fits the GPU at this size, in several passes when one is too much.
			ReSekaiQualityProfile quality = ReSekaiRenderQuality.Fit(wanted.Quality, width, height);
			int grid = ReSekaiRenderQuality.JitterGrid(wanted.Quality, width, height, out float passScale);
			if (grid > 1) quality.superSample = passScale;
			// A still is an SDR picture, also while the display is driven in HDR (which takes some of the bloom back).
			quality.hdrDisplay = false;

			RenderTextureDescriptor format = watched.descriptor;
			format.width = Mathf.RoundToInt(width * quality.superSample) & ~1;
			format.height = Mathf.RoundToInt(height * quality.superSample) & ~1;
			format.msaaSamples = Mathf.Max(1, quality.msaa);

			RenderTexture active = RenderTexture.active;
			RenderTexture target = null, accumTarget = null, picture = null;
			Material accumMaterial = null, captureMaterial = null;
			try
			{
				target = Create(new RenderTexture(format) { name = "ReSekaiStill" });
				RenderTexture source = target;
				try
				{
					player.BeginStill(quality, target);
					ReSekaiRenderGuard.RenderStageScreens(camera);
					if (grid > 1) source = ReSekaiOfflineRecorder.RenderJittered(camera, target, width, height, grid, ref accumTarget, ref accumMaterial);
					else camera.Render();
				}
				finally
				{
					player.EndStill();
				}

				picture = Create(new RenderTexture(width, height, 0, still.Deep ? RenderTextureFormat.ARGB64 : RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
				{
					name = "ReSekaiStillPicture", filterMode = FilterMode.Point
				});
				captureMaterial = new Material(shader);
				ReSekaiRenderQuality.Configure(captureMaterial, source, width, height, player.FrontView.VisibleFade, quality.dither && !still.Deep ? 1f / 255f : 0f, false);
				Graphics.Blit(source, picture, captureMaterial, still.Deep ? 2 : 0);

				long atMs = Math.Max(0L, player.Clock.CurrentTimeMs - player.Clock.StartMs);
				still.FileName = $"{ReSekaiApp.Current.Code}{player.ContentId}_{ReSekaiClock.FormatClock(atMs).Replace(':', '-')}_{width}x{height}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.{(wanted.Format == ImageFormat.Png ? "png" : "jpg")}";
				RenderTexture handed = picture;
				picture = null;
				still.Read(handed);
			}
			finally
			{
				RenderTexture.active = active;
				Free(target);
				Free(accumTarget);
				Free(picture);
				if (accumMaterial != null) Destroy(accumMaterial);
				if (captureMaterial != null) Destroy(captureMaterial);
			}
		}

		private static RenderTexture Create(RenderTexture texture)
		{
			if (texture.Create()) return texture;
			string size = $"{texture.width}×{texture.height}";
			Destroy(texture);
			throw new InvalidOperationException($"无法创建 {size} 的截屏纹理");
		}

		private static void Free(RenderTexture texture)
		{
			if (texture == null) return;
			texture.Release();
			Destroy(texture);
		}

		/// <summary>
		/// One picture on its way from the GPU to its file. It needs no component: the readback reports by itself on the main
		/// thread, and a worker thread encodes and writes.
		/// </summary>
		public sealed class Still
		{
			public readonly Options Wanted;
			/// <summary>16 bits per channel.</summary>
			public readonly bool Deep;
			public string FileName { get; internal set; } = string.Empty;
			/// <summary>Where it was saved (on Android 10 and later the gallery folder and name).</summary>
			public string SavedPath { get; private set; }
			public Exception Error { get; private set; }
			public bool Done => done;

			private volatile bool done;
			private RenderTexture picture;
#if UNITY_ANDROID && !UNITY_EDITOR
			private string tempPath;
			private AndroidJavaObject activity;
			private AndroidJavaClass saver;
			private IntPtr saveMethod;
#endif

			internal Still(Options options)
			{
				Wanted = options;
				Deep = options.Format == ImageFormat.Png && options.Png16 && CanPng16;
			}

			internal void Fail(Exception error)
			{
				Error = error;
				done = true;
			}

			/// <summary>Takes over the finished picture, and frees it.</summary>
			internal void Read(RenderTexture finished)
			{
				picture = finished;
				if (SystemInfo.supportsAsyncGPUReadback)
				{
					if (Deep) AsyncGPUReadback.Request(picture, 0, Arrived);
					else AsyncGPUReadback.Request(picture, 0, TextureFormat.RGBA32, Arrived);
					return;
				}
				var texture = new Texture2D(picture.width, picture.height, TextureFormat.RGBA32, false, true);
				RenderTexture active = RenderTexture.active;
				try
				{
					RenderTexture.active = picture;
					texture.ReadPixels(new Rect(0, 0, picture.width, picture.height), 0, 0, false);
					Save(texture.GetRawTextureData());
				}
				finally
				{
					RenderTexture.active = active;
					Destroy(texture);
					Free(picture);
				}
			}

			private void Arrived(AsyncGPUReadbackRequest request)
			{
				try
				{
					if (request.hasError) throw new IOException("从显卡读取截屏失败");
					Save(request.GetData<byte>().ToArray());
				}
				catch (Exception ex)
				{
					Fail(ex);
				}
				finally
				{
					Free(picture);
				}
			}

			private byte[] Encode(byte[] pixels)
			{
				if (Deep) return ReSekaiPng.EncodeRgb16(pixels, Wanted.Width, Wanted.Height);
				uint width = (uint)Wanted.Width, height = (uint)Wanted.Height;
				byte[] encoded = Wanted.Format == ImageFormat.Png
					? ImageConversion.EncodeArrayToPNG(pixels, GraphicsFormat.R8G8B8A8_UNorm, width, height)
					: ImageConversion.EncodeArrayToJPG(pixels, GraphicsFormat.R8G8B8A8_UNorm, width, height, 0, 95);
				if (encoded == null || encoded.Length == 0) throw new IOException("图片编码失败");
				return encoded;
			}

#if !UNITY_ANDROID || UNITY_EDITOR
			private void Save(byte[] pixels)
			{
				string path = Path.Combine(ReSekaiPaths.Pictures, FileName);
				new Thread(() =>
				{
					try
					{
						ReSekaiCache.WriteAllBytes(path, Encode(pixels));
						SavedPath = path;
						done = true;
					}
					catch (Exception ex)
					{
						Fail(ex);
					}
				}) { IsBackground = true, Name = "ReSekaiStill" }.Start();
			}
#else
			private void Save(byte[] pixels)
			{
				string folder = ReSekaiPaths.AndroidPictures;
				tempPath = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N") + ".tmp");
				try
				{
					// Looked up here: a worker thread's class loader does not know the app's own Java classes.
					saver = new AndroidJavaClass("com.resekai.player.ReSekaiImageSaver");
					using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
						activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
					if (activity == null) throw new IOException("找不到 Android 当前窗口");
					const string signature = "(Landroid/content/Context;Ljava/lang/String;Ljava/lang/String;Ljava/lang/String;Ljava/lang/String;)Ljava/lang/String;";
					saveMethod = AndroidJNI.GetStaticMethodID(saver.GetRawClass(), "saveFile", signature);
					ReSekaiAndroidVideoSink.ThrowJavaException();
					if (saveMethod == IntPtr.Zero) throw new IOException("找不到相册保存方法");
					new Thread(() => SaveToGallery(pixels, folder)) { IsBackground = true, Name = "ReSekaiStill" }.Start();
				}
				catch
				{
					activity?.Dispose();
					saver?.Dispose();
					throw;
				}
			}

			private void SaveToGallery(byte[] pixels, string folder)
			{
				try
				{
					if (AndroidJNI.AttachCurrentThread() != 0) throw new IOException("无法连接 Android 相册");
					try
					{
						using (activity)
						using (saver)
						{
							File.WriteAllBytes(tempPath, Encode(pixels));
							SavedPath = Publish(folder);
						}
					}
					finally
					{
						ReSekaiCache.TryDelete(tempPath);
						AndroidJNI.DetachCurrentThread();
					}
					done = true;
				}
				catch (Exception ex)
				{
					Fail(ex);
				}
			}

			private string Publish(string folder)
			{
				var args = new jvalue[5];
				try
				{
					args[0].l = activity.GetRawObject();
					args[1].l = AndroidJNI.NewStringUTF(folder);
					args[2].l = AndroidJNI.NewStringUTF(FileName);
					args[3].l = AndroidJNI.NewStringUTF(Wanted.Format == ImageFormat.Png ? "image/png" : "image/jpeg");
					args[4].l = AndroidJNI.NewStringUTF(tempPath);
					string path = AndroidJNI.CallStaticStringMethod(saver.GetRawClass(), saveMethod, args);
					ReSekaiAndroidVideoSink.ThrowJavaException();
					if (string.IsNullOrEmpty(path)) throw new IOException("相册未返回截屏路径");
					return path;
				}
				finally
				{
					for (int i = 1; i < args.Length; i++)
						if (args[i].l != IntPtr.Zero) AndroidJNI.DeleteLocalRef(args[i].l);
				}
			}
#endif
		}
	}
}
