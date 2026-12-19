using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Sekai.Core.Model;
using UnityEngine;
using UnityEngine.Rendering;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// Renders a range of the live to a video. Two passes: the range is played once in real time to record the mix
	/// and the MC voice levels, then every frame is rendered with a fixed simulation step, however long it takes.
	/// </summary>
	public class ReSekaiOfflineRecorder : MonoBehaviour
	{
		public enum OutputMode { Video, JpgSequence, PngSequence }

		public enum RecorderStage { Idle, RecordingAudio, RenderingVideo, Finishing }

		private const int MaxReadbacksInFlight = 3;
		private const double PrerollSec = 1.0;
		private const double AudioPrerollSec = 2.0;
		private const double AudioStrictToleranceSec = 0.04;
		private const double AudioToleranceSec = 0.12;
		private const double AudioStrictPeriodSec = 4.0;
		private const int RandomSeed = 20200930;

		/// <summary>The data of a finished request is gone one engine frame later, so it is copied the moment it arrives.</summary>
		private sealed class PendingReadback
		{
			private readonly ReSekaiFrameSink sink;
			public readonly int Index;
			public AsyncGPUReadbackRequest Request;

			public byte[] Data { get; private set; }
			public bool Done { get; private set; }

			public PendingReadback(ReSekaiFrameSink sink, int index)
			{
				this.sink = sink;
				Index = index;
			}

			public void Take(AsyncGPUReadbackRequest request)
			{
				if (Done) return;
				Done = true;
				if (request.hasError) return;
				var data = request.GetData<byte>();
				Data = sink.Rent(data.Length);
				data.CopyTo(Data);
			}

			public void Abandon()
			{
				Done = true;
			}
		}

		public int Width = 1920;
		public int Height = 1080;
		public int Fps = 60;
		public OutputMode Mode = OutputMode.Video;
		public bool IncludeAudio = true;
		/// <summary>Panorama layout of the next recording (Width × Height is then the whole panorama frame).</summary>
		public ReSekaiPanoramaKind Panorama = ReSekaiPanoramaKind.None;
		/// <summary>Distance between the eyes for 3D panoramas, in metres.</summary>
		public float Ipd = ReSekaiPanorama.DefaultIpd;
		/// <summary>
		/// Picture and encoder options of the running (or last) render: the rendering profile at start, with MSAA and
		/// supersampling cut down to what fits at the output size.
		/// </summary>
		public ReSekaiQualityProfile Quality { get; private set; }

		/// <summary>Renders per frame along each axis (see ReSekaiRenderQuality.JitterGrid); 1 = one render.</summary>
		public int JitterGrid { get; private set; } = 1;

		public float ChosenSuperSample { get; private set; } = 1f;

		/// <summary>Said in the status while the chosen supersampling is reached in several renders per frame.</summary>
		public string PassNote => panorama != null ? $"每帧渲染 {panorama.RendersPerFrame} 个方向拼成全景"
			: JitterGrid > 1 ? $"每帧分 {JitterGrid * JitterGrid} 次渲染合成 {ChosenSuperSample:0.##}× 超采样" : null;

		/// <summary>Size of the panorama's largest view at the current quality, for the dialog; zero for a normal recording.</summary>
		public Vector2Int PanoramaViewSize(ReSekaiQualityProfile wanted)
		{
			if (Panorama == ReSekaiPanoramaKind.None) return Vector2Int.zero;
			Vector2Int view = ReSekaiPanorama.BaseViewSize(Panorama, Width, Height);
			float scale = ReSekaiRenderQuality.Fit(wanted, view.x, view.y).superSample;
			return new Vector2Int(Mathf.RoundToInt(view.x * scale), Mathf.RoundToInt(view.y * scale));
		}

		private RenderTexture accumTarget;
		private Material accumMaterial;
		private ReSekaiPanorama panorama;

		private IReSekaiPlayer player;
		private Material captureMaterial;
		private RenderTexture captureTarget;
		private Texture2D fallbackReadback;
		private ReSekaiFrameSink sink;
		private ReSekaiRenderGuard renderGuard;
		private ReSekaiAudioCapture audioCapture;
		private ReSekaiLipSyncTrack lipSync;
		private readonly Queue<PendingReadback> readbacks = new Queue<PendingReadback>();
		private readonly Dictionary<MotionController, string> lipSyncKeys = new Dictionary<MotionController, string>();
		private string tempWavPath;
		private string runOutputRoot;
		private bool cancelRequested;
		private bool useKeyframes = true;
		private bool playbackStateSaved;
		private long savedTimeMs;
		private bool savedPath;
		private double simulationBaseSec;
		private int simulationStep;
		private double captureEndSec;
		private float stageStartTime;
		/// <summary>(time, frames captured) over the last minute, for the speed shown.</summary>
		private readonly Queue<KeyValuePair<float, int>> rateSamples = new Queue<KeyValuePair<float, int>>();

		/// <summary>How long a cancelled video may take to finish its file before ffmpeg is stopped.</summary>
		private const float CancelGraceSec = 10f;

		public RecorderStage CurrentStage { get; private set; } = RecorderStage.Idle;
		public bool IsBusy => CurrentStage != RecorderStage.Idle;
		public bool IsRenderingVideo => CurrentStage == RecorderStage.RenderingVideo;
		public float Progress { get; private set; }
		public string StatusText { get; private set; } = string.Empty;
		public string LastResult { get; private set; } = string.Empty;
		public string LastOutputPath { get; private set; } = string.Empty;
		public bool LastSucceeded { get; private set; }

		public void Setup(IReSekaiPlayer owner)
		{
			player = owner;
			LoadChoices();
		}

		private const string PrefOutputDir = "OUTPUT_DIR";

		// The recording choices of the 录制 drawer, kept between lives and runs (as OUTPUT_DIR): the drawer saves them when
		// one changes. The remote control's record tool sets the fields for its own run without saving; a later change in
		// the drawer during the same live saves all of them, the remote's values included. IPD has no drawer control (the
		// remote sets it) but is kept with the rest.
		private const string PrefFormat = "RECORD_FORMAT";
		private const string PrefWidth = "RECORD_WIDTH";
		private const string PrefHeight = "RECORD_HEIGHT";
		private const string PrefFps = "RECORD_FPS";
		private const string PrefAudio = "RECORD_AUDIO";
		private const string PrefPanorama = "RECORD_PANORAMA";
		private const string PrefIpd = "RECORD_IPD";
		/// <summary>Heights a flat (16:9) recording can have: the drawer's sizes and the remote's image sequences.</summary>
		private static readonly int[] FlatHeights = { 360, 540, 720, 1080, 1440, 2160, 2880, 4320 };

		/// <summary>Writes the current choices (format, size, frame rate, sound, panorama, eye distance) for the next live.</summary>
		public void SaveChoices()
		{
			PlayerPrefs.SetInt(PrefFormat, (int)Mode);
			PlayerPrefs.SetInt(PrefWidth, Width);
			PlayerPrefs.SetInt(PrefHeight, Height);
			PlayerPrefs.SetInt(PrefFps, Fps);
			PlayerPrefs.SetInt(PrefAudio, IncludeAudio ? 1 : 0);
			PlayerPrefs.SetString(PrefPanorama, ReSekaiPanorama.Key(Panorama));
			PlayerPrefs.SetFloat(PrefIpd, Ipd);
			PlayerPrefs.Save();
		}

		/// <summary>
		/// The choices saved last time; anything missing or no longer valid keeps its default. The size must be one the
		/// panorama kind (or a flat 16:9 recording) has, else that kind's first size (1080p when flat).
		/// </summary>
		private void LoadChoices()
		{
			int format = PlayerPrefs.GetInt(PrefFormat, (int)Mode);
			if (Enum.IsDefined(typeof(OutputMode), format)) Mode = (OutputMode)format;
			int fps = PlayerPrefs.GetInt(PrefFps, Fps);
			if (fps == 30 || fps == 60) Fps = fps;
			IncludeAudio = PlayerPrefs.GetInt(PrefAudio, IncludeAudio ? 1 : 0) != 0;
			int kind = Array.IndexOf(ReSekaiPanorama.Keys, PlayerPrefs.GetString(PrefPanorama, ReSekaiPanorama.Key(Panorama)));
			if (kind >= 0) Panorama = ReSekaiPanorama.Kinds[kind];
			float ipd = PlayerPrefs.GetFloat(PrefIpd, Ipd);
			if (ipd >= 0f && ipd <= 0.3f) Ipd = ipd;
			var size = new Vector2Int(PlayerPrefs.GetInt(PrefWidth, Width), PlayerPrefs.GetInt(PrefHeight, Height));
			bool valid = Panorama != ReSekaiPanoramaKind.None
				? Array.IndexOf(ReSekaiPanorama.Sizes(Panorama), size) >= 0
				: Array.IndexOf(FlatHeights, size.y) >= 0 && size.x == size.y * 16 / 9;
			if (!valid) size = Panorama != ReSekaiPanoramaKind.None ? ReSekaiPanorama.Sizes(Panorama)[0] : new Vector2Int(1920, 1080);
			Width = size.x;
			Height = size.y;
		}

		/// <summary>Where new recordings go: the folder chosen in the settings (desktop only), else the default.</summary>
		public static string OutputRoot
		{
			get
			{
				if (CanChooseOutputRoot)
				{
					string chosen = PlayerPrefs.GetString(PrefOutputDir, string.Empty);
					if (!string.IsNullOrEmpty(chosen)) return chosen;
				}
				return DefaultOutputRoot;
			}
		}

		public static string DefaultOutputRoot
		{
			get { return ReSekai.ReSekaiPaths.Videos; }
		}

		/// <summary>Phones keep the default: the MP4 goes to the gallery and app storage is the only other writable place.</summary>
		public static bool CanChooseOutputRoot
		{
			get
			{
#if UNITY_STANDALONE || UNITY_EDITOR
				return true;
#else
				return false;
#endif
			}
		}

		/// <summary>Use a folder for new recordings; empty goes back to the default. Returns why it was refused, or null.</summary>
		public static string SetOutputRoot(string folder)
		{
			if (!CanChooseOutputRoot) return "这个平台不能改保存位置";
			folder = (folder ?? string.Empty).Trim().Trim('"').Trim();
			try
			{
				if (folder.Length == 0)
				{
					PlayerPrefs.DeleteKey(PrefOutputDir);
				}
				else
				{
					if (!Path.IsPathRooted(folder)) return "请填写完整路径，例如 D:\\Videos";
					string full = Path.GetFullPath(folder);
					Directory.CreateDirectory(full);
					string probe = Path.Combine(full, ".vl_write_test");
					File.WriteAllText(probe, string.Empty);
					File.Delete(probe);
					PlayerPrefs.SetString(PrefOutputDir, full);
				}
				PlayerPrefs.Save();
			}
			catch (Exception ex)
			{
				return "不能使用这个文件夹：" + ex.Message;
			}
			freeBytesValidUntil = 0f;
			return null;
		}

		public bool CanEncodeVideo => VideoUnavailableReason == null;

		public string VideoUnavailableReason
		{
			get
			{
#if UNITY_STANDALONE || UNITY_EDITOR
				if (ReSekaiFfmpegSink.FindExecutable() != null) return null;
				return Application.platform == RuntimePlatform.OSXPlayer
					? "没有找到 ffmpeg（可用 Homebrew 安装：brew install ffmpeg）"
					: "没有找到 ffmpeg（放到程序同目录或加入 PATH）";
#elif UNITY_ANDROID
				return ReSekaiAndroidVideoSink.CanEncode(Width, Height) ? null : "这台设备的视频编码器不支持这个分辨率";
#else
				return "此平台不支持直接输出视频";
#endif
			}
		}

		/// <summary>Null when the profile's video encoder can run here.</summary>
		public static string EncoderUnavailableReason(ReSekaiQualityProfile q)
		{
#if UNITY_STANDALONE || UNITY_EDITOR
			if (q.hdr >= 3)
			{
				if (ReSekaiRenderQuality.HdrLabels.Length < 4) return "杜比视界视频只能在 macOS 上输出";
				return ReSekaiFfmpegSink.FindHdrEncoder() != null ? null : "这个程序里没有杜比视界编码组件（resekai-hdrenc）";
			}
			string argsProblem = ReSekaiEncoderArgs.Problem(q.encoderArgs);
			if (argsProblem != null) return argsProblem;
			if (q.hdr > 0) return ReSekaiRenderQuality.CanUseH265 ? null : "这个 ffmpeg 没有 libx265，不能输出 HDR 视频";
			if (q.codec == 1 && !ReSekaiRenderQuality.CanUseH265) return "这个 ffmpeg 没有 libx265，不能输出 H.265";
			if (q.codec == 2)
			{
				bool? gpu = ReSekaiRenderQuality.CanUseGpuEncoder;
				bool apple = ReSekaiRenderQuality.AppleEncoder;
				if (gpu == null) return apple ? "正在检测硬件编码器，稍等一两秒" : "正在检测显卡编码器，稍等一两秒";
				if (gpu == false) return apple ? "这台 Mac 不能用硬件编码（需要带 hevc_videotoolbox 的 ffmpeg）" : "这台电脑不能用显卡编码（需要 NVIDIA 显卡和带 hevc_nvenc 的 ffmpeg）";
				if (apple && q.chroma444) return "Mac 的硬件编码不支持 4:4:4，请关掉「4:4:4 全色度」或改用 H.265";
			}
#endif
			return null;
		}

		/// <summary>
		/// Null when a panorama MP4 can be written with the profile's dynamic range. Dolby Vision is refused there: its file
		/// comes from Apple's encoder (resekai-hdrenc), which was never tried at panorama sizes (up to 7680×3840 and
		/// 5760×5760), the spherical metadata has never been written into such a file, and no known 360° player shows Dolby
		/// Vision. HDR10 and HLG go through ffmpeg like the SDR panoramas.
		/// </summary>
		public static string PanoramaUnavailableReason(ReSekaiPanoramaKind kind, ReSekaiQualityProfile q)
		{
#if UNITY_STANDALONE || UNITY_EDITOR
			if (kind != ReSekaiPanoramaKind.None && q.hdr >= 3) return "全景视频不支持杜比视界，请改选 HDR10 或 HLG";
#endif
			return null;
		}

		public int CountFrames(long startMs, long endMs)
		{
			return Math.Max(1, (int)Math.Ceiling((endMs - startMs) / 1000.0 * Fps));
		}

		/// <summary>Rough size of the result, for the confirmation dialog.</summary>
		public long EstimateBytes(long startMs, long endMs)
		{
			double pixels = (double)Width * Height * CountFrames(startMs, endMs);
			ReSekaiQualityProfile q = ReSekaiRenderQuality.Record;
			double bytesPerPixel = Mode == OutputMode.Video ? (q.crf <= 14 ? 0.03 : 0.015) : (Mode == OutputMode.JpgSequence ? 0.25 : (q.png16 ? 3.2 : 1.6));
			return (long)(pixels * bytesPerPixel);
		}

		private static long freeBytes = -1L;
		private static float freeBytesValidUntil;

		/// <summary>-1 when unknown.</summary>
		public static long FreeBytes()
		{
			if (Time.realtimeSinceStartup < freeBytesValidUntil) return freeBytes;
			freeBytesValidUntil = Time.realtimeSinceStartup + 2f;
			try
			{
#if UNITY_ANDROID && !UNITY_EDITOR
				using (var stat = new AndroidJavaObject("android.os.StatFs", Application.persistentDataPath))
				{
					freeBytes = stat.Call<long>("getAvailableBytes");
				}
#else
				freeBytes = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(OutputRoot))).AvailableFreeSpace;
#endif
			}
			catch (Exception)
			{
				freeBytes = -1L;
			}
			return freeBytes;
		}

		/// <param name="useKeyframes">Fly along the camera keyframes (when there are two or more); otherwise keep the current camera.</param>
		/// <param name="quality">Options for this render; null takes the rendering profile.</param>
		/// <param name="outputDirectory">Folder for this render only; null takes <see cref="OutputRoot"/>.</param>
		/// <param name="forceGrid">For tests: this many renders per axis even when one render fits.</param>
		public void StartRender(long startMs, long endMs, bool useKeyframes = true, ReSekaiQualityProfile quality = null, string outputDirectory = null, int forceGrid = 0)
		{
			if (IsBusy) return;
			runOutputRoot = string.IsNullOrEmpty(outputDirectory) ? OutputRoot : outputDirectory;
			ReSekaiQualityProfile wanted = quality ?? ReSekaiRenderQuality.Record;
			if (Panorama != ReSekaiPanoramaKind.None)
			{
				// Every view is one render at the supersampling that fits; views are many already, so no jitter.
				Vector2Int view = ReSekaiPanorama.BaseViewSize(Panorama, Width, Height);
				Quality = ReSekaiRenderQuality.Fit(wanted, view.x, view.y);
				ChosenSuperSample = Quality.superSample;
				JitterGrid = 1;
			}
			else
			{
				Quality = ReSekaiRenderQuality.Fit(wanted, Width, Height);
				ChosenSuperSample = Mathf.Clamp(wanted.superSample, 1f, 4f);
				JitterGrid = ReSekaiRenderQuality.JitterGrid(wanted, Width, Height, out float renderScale);
				if (forceGrid > 1)
				{
					JitterGrid = Mathf.Min(forceGrid, 4);
					renderScale = Mathf.Max(1f, ChosenSuperSample / JitterGrid);
				}
				if (JitterGrid > 1) Quality.superSample = renderScale;
			}
			if (endMs - startMs < 100L)
			{
				LastSucceeded = false;
				LastResult = "范围太短";
				return;
			}
			if (Mode == OutputMode.Video && !CanEncodeVideo)
			{
				LastSucceeded = false;
				LastResult = VideoUnavailableReason;
				return;
			}
			string encoderProblem = Mode == OutputMode.Video ? EncoderUnavailableReason(Quality) ?? PanoramaUnavailableReason(Panorama, Quality) : null;
			if (encoderProblem != null)
			{
				LastSucceeded = false;
				LastResult = encoderProblem;
				return;
			}
			cancelRequested = false;
			this.useKeyframes = useKeyframes;
			LastResult = string.Empty;
			LastOutputPath = string.Empty;
			StartCoroutine(Drive(Run(startMs, endMs)));
		}

		public void Cancel()
		{
			if (!IsBusy) return;
			cancelRequested = true;
			StatusText = "正在停止…";
		}

		/// <summary>Stop right now and give everything back (leaving the live, playback error).</summary>
		public void Abort(string reason)
		{
			if (!IsBusy) return;
			StopAllCoroutines();
			Finish(false, "已中断：" + reason);
		}

		public void OnAppSuspended()
		{
			// Audio keeps real time, so a suspended app would leave a hole in it.
			if (CurrentStage == RecorderStage.RecordingAudio) Abort("应用切到后台");
		}

		private void OnDestroy()
		{
			Abort("已退出");
		}

		/// <summary>Runs the job and guarantees the cleanup, whatever goes wrong inside.</summary>
		private IEnumerator Drive(IEnumerator job)
		{
			while (true)
			{
				object current;
				try
				{
					if (!job.MoveNext()) break;
					current = job.Current;
				}
				catch (Exception ex)
				{
					Debug.LogException(ex);
					Finish(false, "失败：" + ex.Message);
					yield break;
				}
				yield return current;
			}
		}

		private IEnumerator Run(long startMs, long endMs)
		{
			startMs = Math.Max(player.Clock.StartMs, startMs);
			endMs = Math.Min(player.Clock.EndMs, endMs);
			SavePlaybackState();
			CurrentStage = RecorderStage.RecordingAudio;

			string name = $"{ReSekaiApp.Current.Code}{player.ContentId}_{ReSekaiClock.FormatClock(startMs - player.Clock.StartMs).Replace(':', '-')}_{Width}x{Height}_{Fps}fps_{DateTime.Now:yyyyMMdd_HHmmss}{ReSekaiPanorama.FileTag(Panorama)}";
			string directory = Mode == OutputMode.Video ? runOutputRoot : Path.Combine(runOutputRoot, name);
			Directory.CreateDirectory(directory);
			string wavPath = Path.Combine(directory, Mode == OutputMode.Video ? name + ".wav" : "audio.wav");
			tempWavPath = wavPath;

			bool hasAudio = false;
			if (IncludeAudio)
			{
				IEnumerator audioPass = RecordAudio(startMs, endMs, wavPath);
				while (audioPass.MoveNext()) yield return audioPass.Current;
				hasAudio = !cancelRequested;
				if (!hasAudio)
				{
					Finish(false, "已取消");
					yield break;
				}
			}

			if (Panorama != ReSekaiPanoramaKind.None)
			{
				panorama = new ReSekaiPanorama(Panorama, Width, Height, Quality.superSample, Quality.msaa, Ipd);
			}
			if (Mode == OutputMode.Video)
			{
#if UNITY_STANDALONE || UNITY_EDITOR
				sink = new ReSekaiFfmpegSink(ReSekaiFfmpegSink.FindExecutable(), Path.Combine(directory, name + ".mp4"), Width, Height, Fps, ReSekaiVideoOptions.From(Quality), hasAudio ? wavPath : null);
#elif UNITY_ANDROID
				sink = new ReSekaiAndroidVideoSink(name, Width, Height, Fps, hasAudio ? wavPath : null);
#endif
			}
			else
			{
				sink = new ReSekaiImageSequenceSink(directory, Width, Height, Mode == OutputMode.PngSequence, Quality.png16);
				WriteManifest(directory, startMs, endMs, hasAudio);
			}
			LastOutputPath = sink.OutputPath;

			int total = CountFrames(startMs, endMs);
			int captured = 0;
			IEnumerator videoPass = RenderVideo(startMs, total, n => captured = n);
			while (videoPass.MoveNext()) yield return videoPass.Current;

			EndVideoMode();
			CurrentStage = RecorderStage.Finishing;
			StatusText = "正在写入文件…";
			sink.CompleteAdding();
			// A slow encoder still holds dozens of frames (x265 at 8K: minutes). After a cancel, give it a few
			// seconds to close the file with what it has, then stop it.
			float giveUpAt = float.MaxValue;
			while (!sink.IsFinished)
			{
				if (cancelRequested && giveUpAt == float.MaxValue)
				{
					giveUpAt = Time.realtimeSinceStartup + CancelGraceSec;
					StatusText = "正在停止，等编码器收尾…";
				}
				if (Time.realtimeSinceStartup > giveUpAt)
				{
#if UNITY_STANDALONE || UNITY_EDITOR
					(sink as ReSekaiFfmpegSink)?.Kill();
#endif
					Finish(false, $"已停止：编码器 {CancelGraceSec:0} 秒内没收完尾，没有保留视频");
					yield break;
				}
				yield return null;
			}
			if (sink.Error != null) throw new IOException(sink.Error);
			LastOutputPath = sink.OutputPath;
			string note = string.Empty;
#if UNITY_STANDALONE || UNITY_EDITOR
			if (Mode == OutputMode.Video && Panorama != ReSekaiPanoramaKind.None && captured > 0)
			{
				StatusText = "正在写入全景信息…";
				string path = sink.OutputPath;
				ReSekaiPanoramaKind kind = Panorama;
				var mark = System.Threading.Tasks.Task.Run(() => ReSekaiSphericalMetadata.Inject(path, kind));
				while (!mark.IsCompleted) yield return null;
				if (mark.IsFaulted)
				{
					Exception error = mark.Exception?.GetBaseException();
					Debug.LogWarning($"[ReSekaiOfflineRecorder] spherical metadata: {error}");
					note = $"（没能写入全景信息：{error?.Message}；文件名里的 {ReSekaiPanorama.FileTag(kind).TrimStart('_')} 标记仍可让 VR 播放器识别）";
				}
			}
#endif
			bool complete = captured >= total;
			Finish(complete, (complete
				? $"完成：{total} 帧"
				: $"已停止，保留了前 {captured}/{total} 帧") + note);
		}

		// ------------------------------------------------------------------ pass 1: sound

		private IEnumerator RecordAudio(long startMs, long endMs, string wavPath)
		{
			StatusText = "准备录音…";
			Progress = 0f;
			player.SetSpeed(1f);
			player.SetPaused(false);
			audioCapture = new ReSekaiAudioCapture();

			// Wait out any hitch, then see how many samples per second the mixer really delivers.
			float settleEnd = Time.realtimeSinceStartup + 0.5f;
			while (Time.realtimeSinceStartup < settleEnd) yield return null;
			audioCapture.DrainFrames();
			float measureStart = Time.realtimeSinceStartup;
			long measuredFrames = 0L;
			while (Time.realtimeSinceStartup - measureStart < 1f)
			{
				yield return null;
				measuredFrames += audioCapture.DrainFrames();
			}
			float measured = Time.realtimeSinceStartup - measureStart;
			if (measuredFrames < 8000L) throw new InvalidOperationException("没有取到声音数据");
			if (!audioCapture.TryReadDriverRate()) audioCapture.SetMeasuredRate(measuredFrames / measured);
			Debug.Log($"[ReSekaiOfflineRecorder] mixer rate {audioCapture.SampleRate}, measured {measuredFrames / measured:F0}");

			lipSync = new ReSekaiLipSyncTrack();
			lipSyncKeys.Clear();
			MotionController.LipSyncRmsFilter = RecordLipSync;

			// A run-up lets the song and the clock find each other before the first recorded sample.
			double startSec = startMs / 1000.0;
			double endSec = endMs / 1000.0;
			(player as IReSekaiVoiceSource)?.BeginVoices(audioCapture, startSec);
			long runUpMs = (long)Math.Round(PrerollStart(startMs, AudioPrerollSec) * 1000.0);
			if (!player.SeekInternal(runUpMs, true)) throw new InvalidOperationException("无法跳到起点");
			yield return null;
			while (!cancelRequested && player.Clock.CurrentTimeSec < startSec) yield return null;
			audioCapture.BeginFile(wavPath);
			double strictUntil = startSec + AudioStrictPeriodSec;
			int lastState = player.CurrentChapterIndex;
			stageStartTime = Time.realtimeSinceStartup;
			while (!cancelRequested && player.Clock.CurrentTimeSec < endSec - 0.0005)
			{
				yield return null;
				double now = player.Clock.CurrentTimeSec;
				if (player.CurrentChapterIndex != lastState)
				{
					lastState = player.CurrentChapterIndex;
					strictUntil = now + AudioStrictPeriodSec;
				}
				audioCapture.Pump(now - startSec, now < strictUntil ? AudioStrictToleranceSec : AudioToleranceSec);
				Progress = Mathf.Clamp01((float)((now - startSec) / (endSec - startSec)));
				StatusText = $"第 1 步 录音（实时播放） {ReSekaiClock.FormatClock((long)((now - startSec) * 1000.0))} / {ReSekaiClock.FormatClock(endMs - startMs)}";
			}
			audioCapture.EndFile(endSec - startSec);
			(player as IReSekaiVoiceSource)?.EndVoices();
			Debug.Log($"[ReSekaiOfflineRecorder] audio done, peak {audioCapture.Peak:F2}, {audioCapture.CorrectedFrames} samples corrected");
			audioCapture.Dispose();
			audioCapture = null;
			MotionController.LipSyncRmsFilter = null;
		}

		private string LipSyncKey(MotionController motion)
		{
			if (lipSyncKeys.TryGetValue(motion, out string key)) return key;
			key = string.Empty;
			int index = player.CharacterIndexOf(motion);
			if (index >= 0)
			{
				key = index.ToString();
			}
			lipSyncKeys[motion] = key;
			return key;
		}

		private float? RecordLipSync(MotionController motion, float? rms)
		{
			if (rms.HasValue) lipSync.Record(LipSyncKey(motion), player.Clock.CurrentTimeSec, rms.Value);
			return rms;
		}

		private float? ReplayLipSync(MotionController motion, float? rms)
		{
			return lipSync != null ? lipSync.Sample(LipSyncKey(motion), player.Clock.CurrentTimeSec) : null;
		}

		// ------------------------------------------------------------------ pass 2: picture

		/// <summary>Called by the player at the start of every engine frame while rendering.</summary>
		public void PrepareSimulationStep()
		{
			player.Clock.SetTimeSec(simulationBaseSec + simulationStep * ReSekaiClock.SimulationStepSec);
			simulationStep++;
		}

		private IEnumerator RenderVideo(long startMs, int totalFrames, Action<int> onCaptured)
		{
			StatusText = "准备渲染…";
			Progress = 0f;
			CurrentStage = RecorderStage.RenderingVideo;
			player.SetPaused(false);
			player.SetSpeed(1f);
			player.RefreshAudioMute();
			// Only where the sink takes 16-bit frames (the desktop recorder): the phones' encoder stays SDR.
			ReSekaiRenderQuality.RenderingHdrVideo = Mode == OutputMode.Video && Quality.hdr > 0 && sink != null && sink.Format == ReSekaiFrameFormat.Rgba16;
			player.ApplyQuality(Quality);
			// A panorama renders its own views; the player's picture is only what the window shows meanwhile.
			if (panorama != null) player.SetOutputSize(1280, 720);
			else player.SetOutputSize(Width, Height);
			if (!useKeyframes) player.ReplayTimeline.PathPlaybackEnabled = false;
			else if (player.ReplayTimeline.Keyframes.Count >= 2) player.ReplayTimeline.PathPlaybackEnabled = true;
			lipSyncKeys.Clear();
			MotionController.LipSyncRmsFilter = ReplayLipSync;
			UnityEngine.Random.InitState(RandomSeed);
			PrepareCaptureTarget();
			renderGuard = new ReSekaiRenderGuard(player.MainCamera);

			// Let cloth and fades settle into the first frame, without crossing into the previous chapter.
			double startSec = startMs / 1000.0;
			int prerollSteps = (int)Math.Round((startSec - PrerollStart(startMs, PrerollSec)) * ReSekaiClock.SimulationFps);
			simulationBaseSec = startSec - prerollSteps * ReSekaiClock.SimulationStepSec;
			simulationStep = 0;
			if (!player.SeekInternal((long)Math.Round(simulationBaseSec * 1000.0), false)) throw new InvalidOperationException("无法跳到起点");
			player.Clock.BeginFixedStep();

			int stride = Math.Max(1, ReSekaiClock.SimulationFps / Fps);
			int captured = 0;
			var endOfFrame = new WaitForEndOfFrame();
			stageStartTime = Time.realtimeSinceStartup;
			rateSamples.Clear();
			// The current frame still has the old time step; the first simulated frame is the next one.
			simulationStep = 0;
			yield return endOfFrame;
			simulationStep = 0;
			while (captured < totalFrames && !cancelRequested)
			{
				yield return endOfFrame;
				int rendered = simulationStep - 1 - prerollSteps;
				if (rendered < 0)
				{
					StatusText = "预热…";
					continue;
				}
				if (rendered % stride != 0) continue;
				CaptureFrame(captured);
				captured++;
				onCaptured(captured);
				DrainReadbacks(MaxReadbacksInFlight);
				if (sink.Error != null) throw new IOException(sink.Error);

				float rate = RecentRate(captured);
				Progress = (float)captured / totalFrames;
				StatusText = $"第 2 步 渲染 {captured}/{totalFrames}  {rate:F1} 帧/秒  剩余 {ReSekaiClock.FormatClock((long)((totalFrames - captured) / Mathf.Max(0.01f, rate) * 1000f))}"
					+ (PassNote != null ? $"  （{PassNote}）" : string.Empty);
			}
			DrainReadbacks(0);
		}

		/// <summary>
		/// Frames per second over the last minute. The encoder swallows the first dozens of frames into its buffers
		/// without encoding them, so the average since the start promises far too much.
		/// </summary>
		private float RecentRate(int captured)
		{
			float now = Time.realtimeSinceStartup;
			rateSamples.Enqueue(new KeyValuePair<float, int>(now, captured));
			while (rateSamples.Count > 2 && now - rateSamples.Peek().Key > 60f) rateSamples.Dequeue();
			KeyValuePair<float, int> oldest = rateSamples.Peek();
			float span = now - oldest.Key;
			if (span < 5f) return captured / Mathf.Max(0.01f, now - stageStartTime);
			return (captured - oldest.Value) / span;
		}

		/// <summary>Where to start so that everything has settled at startMs, without crossing into the previous chapter.</summary>
		private double PrerollStart(long startMs, double lengthSec)
		{
			double from = Math.Max(player.Clock.StartMs / 1000.0, startMs / 1000.0 - lengthSec);
			var chapter = player.ReplayTimeline.GetChapterAt(startMs);
			return chapter != null ? Math.Max(from, chapter.startMs / 1000.0) : from;
		}

		private void PrepareCaptureTarget()
		{
			var shader = Resources.Load<Shader>("resekai/capture");
			if (shader == null || !shader.isSupported) throw new InvalidOperationException("录制着色器不可用");
			if (sink.Format == ReSekaiFrameFormat.Rgba16 && !SystemInfo.supportsAsyncGPUReadback) throw new InvalidOperationException("这台设备不能读回 16 位画面");
			captureMaterial = new Material(shader);
			captureTarget = sink.Format == ReSekaiFrameFormat.Nv12
				? new RenderTexture(Width / 4, Height * 3 / 2, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
				: new RenderTexture(Width, Height, 0, sink.Format == ReSekaiFrameFormat.Rgba16 ? RenderTextureFormat.ARGB64 : RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
			captureTarget.filterMode = FilterMode.Point;
			captureTarget.Create();
		}

		/// <summary>
		/// The frame again, grid × grid times, the camera moved by a fraction of a render pixel each time, each render
		/// shrunk to the output size and added up: the samples of one render at the chosen supersampling, without its
		/// memory. The game's post effects use no earlier frames (its motion blur is a directional blur by strength), and
		/// rendering again does not move the simulation.
		/// </summary>
		internal static RenderTexture RenderJittered(Camera camera, RenderTexture source, int width, int height, int grid,
			ref RenderTexture accumTarget, ref Material accumMaterial)
		{
			if (camera == null) return source;
			if (accumMaterial == null)
			{
				var shader = Resources.Load<Shader>("resekai/accumulate");
				if (shader == null || !shader.isSupported) throw new InvalidOperationException("分次渲染的着色器不可用");
				accumMaterial = new Material(shader);
			}
			if (accumTarget == null)
			{
				accumTarget = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "ReSekaiAccumulate" };
				if (!accumTarget.Create()) throw new InvalidOperationException("无法创建分次渲染纹理");
			}
			RenderTexture active = RenderTexture.active;
			try
			{
				RenderTexture.active = accumTarget;
				GL.Clear(false, true, Color.clear);
				RenderTexture.active = active;
				ReSekaiRenderQuality.Configure(accumMaterial, source, width, height, Color.clear, 0f, false);
				accumMaterial.SetFloat("_VLWeight", 1f / (grid * grid));
				for (int i = 0; i < grid * grid; i++)
				{
					camera.ResetProjectionMatrix();
					Matrix4x4 projection = camera.projectionMatrix;
					projection.m02 += ((i % grid + 0.5f) / grid - 0.5f) * 2f / source.width;
					projection.m12 += ((i / grid + 0.5f) / grid - 0.5f) * 2f / source.height;
					camera.projectionMatrix = projection;
					camera.Render();
					Graphics.Blit(source, accumTarget, accumMaterial);
				}
				return accumTarget;
			}
			finally
			{
				RenderTexture.active = active;
				camera.ResetProjectionMatrix();
			}
		}

		private void CaptureFrame(int index)
		{
			RenderTexture source = player.RenderTexture;
			if (source == null) throw new InvalidOperationException("画面纹理丢失");
			renderGuard.EnsureRendered();
			if (panorama != null) source = panorama.Render(player.MainCamera);
			else if (JitterGrid > 1) source = RenderJittered(player.MainCamera, source, Width, Height, JitterGrid, ref accumTarget, ref accumMaterial);
			ReSekaiFrameFormat format = sink.Format;
			float dither = Quality.dither && format != ReSekaiFrameFormat.Rgba16 ? 1f / 255f : 0f;
			ReSekaiRenderQuality.Configure(captureMaterial, source, Width, Height, player.FrontView.VisibleFade, dither, sink.TopRowFirst);
			// HDR is for videos: an image sequence stays the SDR picture.
			int hdr = Mode == OutputMode.Video && format == ReSekaiFrameFormat.Rgba16 ? Mathf.Clamp(Quality.hdr, 0, 3) : 0;
			if (hdr > 0) captureMaterial.SetVector("_VLHdr", new Vector4(ReSekaiRenderQuality.HdrReferenceWhite, ReSekaiRenderQuality.HdrPeakOf(Quality), hdr == 1 ? 1f : 2f, 0f));
			Graphics.Blit(source, captureTarget, captureMaterial, format == ReSekaiFrameFormat.Nv12 ? 1 : format == ReSekaiFrameFormat.Rgba16 ? (hdr > 0 ? 3 : 2) : 0);

			if (SystemInfo.supportsAsyncGPUReadback)
			{
				var pending = new PendingReadback(sink, index);
				pending.Request = format == ReSekaiFrameFormat.Rgba16
					? AsyncGPUReadback.Request(captureTarget, 0, pending.Take)
					: AsyncGPUReadback.Request(captureTarget, 0, TextureFormat.RGBA32, pending.Take);
				readbacks.Enqueue(pending);
			}
			else
			{
				SubmitSynchronously(index);
			}
		}

		/// <summary>Frames leave in order; waits only when more than the allowed number are still on the GPU.</summary>
		private void DrainReadbacks(int allowedInFlight)
		{
			while (readbacks.Count > 0)
			{
				PendingReadback next = readbacks.Peek();
				if (!next.Done)
				{
					if (readbacks.Count <= allowedInFlight) return;
					next.Request.WaitForCompletion();
					next.Take(next.Request);
				}
				readbacks.Dequeue();
				if (next.Data == null) throw new IOException($"读取第 {next.Index} 帧失败");
				sink.Submit(next.Data, next.Index);
			}
		}

		private void SubmitSynchronously(int index)
		{
			if (fallbackReadback == null)
			{
				fallbackReadback = new Texture2D(captureTarget.width, captureTarget.height, TextureFormat.RGBA32, false, true);
			}
			RenderTexture previous = RenderTexture.active;
			RenderTexture.active = captureTarget;
			fallbackReadback.ReadPixels(new Rect(0, 0, captureTarget.width, captureTarget.height), 0, 0, false);
			RenderTexture.active = previous;
			var data = fallbackReadback.GetRawTextureData<byte>();
			byte[] buffer = sink.Rent(data.Length);
			data.CopyTo(buffer);
			sink.Submit(buffer, index);
		}

		// ------------------------------------------------------------------ state

		private void SavePlaybackState()
		{
			savedTimeMs = player.Clock.CurrentTimeMs;
			savedPath = player.ReplayTimeline.PathPlaybackEnabled;
			playbackStateSaved = true;
		}

		private void EndVideoMode()
		{
			MotionController.LipSyncRmsFilter = null;
			if (player.Clock.IsFixedStep) player.Clock.EndFixedStep();
		}

		private void Finish(bool succeeded, string message)
		{
			LastSucceeded = succeeded;
			LastResult = message;
			StatusText = string.Empty;
			EndVideoMode();

			if (readbacks.Count > 0)
			{
				foreach (PendingReadback pending in readbacks) pending.Abandon();
				readbacks.Clear();
				// They still read from the capture texture that is about to be released.
				AsyncGPUReadback.WaitAllRequests();
			}
			renderGuard?.Dispose();
			renderGuard = null;
			if (audioCapture != null)
			{
				audioCapture.Dispose();
				audioCapture = null;
				(player as IReSekaiVoiceSource)?.EndVoices();
			}
			if (sink != null)
			{
				bool broken = !sink.IsFinished || sink.Error != null;
				sink.Dispose();
				if (broken && Mode == OutputMode.Video) TryDelete(sink.OutputPath);
				sink = null;
			}
			if (Mode == OutputMode.Video || CurrentStage == RecorderStage.RecordingAudio)
			{
				TryDelete(tempWavPath);
			}
			if (Mode != OutputMode.Video && tempWavPath != null)
			{
				TryDeleteEmptyDirectory(Path.GetDirectoryName(tempWavPath));
			}
			tempWavPath = null;
			if (captureTarget != null)
			{
				captureTarget.Release();
				Destroy(captureTarget);
				captureTarget = null;
			}
			if (accumTarget != null)
			{
				accumTarget.Release();
				Destroy(accumTarget);
				accumTarget = null;
			}
			if (accumMaterial != null) Destroy(accumMaterial);
			accumMaterial = null;
			panorama?.Dispose();
			panorama = null;
			if (captureMaterial != null) Destroy(captureMaterial);
			if (fallbackReadback != null) Destroy(fallbackReadback);
			captureMaterial = null;
			fallbackReadback = null;
			lipSync = null;
			lipSyncKeys.Clear();

			CurrentStage = RecorderStage.Idle;
			if (playbackStateSaved)
			{
				playbackStateSaved = false;
				if (player.Phase == ReSekaiPlayerPhase.Ready)
				{
					player.ReplayTimeline.PathPlaybackEnabled = savedPath;
					player.RefreshAudioMute();
					player.SetPaused(true);
					player.SeekInternal(savedTimeMs, false);
				}
			}
			ReSekaiRenderQuality.RenderingHdrVideo = false;
			if (player != null && player.Phase == ReSekaiPlayerPhase.Ready) player.ApplyQuality(ReSekaiRenderQuality.Preview);
		}

		private static void TryDeleteEmptyDirectory(string path)
		{
			try
			{
				if (Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length == 0) Directory.Delete(path);
			}
			catch (IOException ex)
			{
				Debug.LogWarning($"[ReSekaiOfflineRecorder] {ex.Message}");
			}
		}

		/// <summary>The encoder or a virus scanner may hold a file for a moment after it is done with it.</summary>
		private static void TryDelete(string path)
		{
			if (string.IsNullOrEmpty(path) || TryDeleteNow(path)) return;
			UniTask.RunOnThreadPool(() =>
			{
				for (int i = 0; i < 20; i++)
				{
					System.Threading.Thread.Sleep(500);
					if (TryDeleteNow(path)) return;
				}
				Debug.LogWarning($"[ReSekaiOfflineRecorder] left behind: {path}");
			}).Forget();
		}

		private static bool TryDeleteNow(string path)
		{
			try
			{
				if (File.Exists(path)) File.Delete(path);
				return true;
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				return false;
			}
		}

		private void WriteManifest(string directory, long startMs, long endMs, bool hasAudio)
		{
			bool png = Mode == OutputMode.PngSequence;
			string frames = $"frame_%06d.{(png ? "png" : "jpg")}";
			string audio = hasAudio ? " -i audio.wav -c:a aac -b:a 256k" : string.Empty;
			var meta = new
			{
				virtualLiveId = player.ContentId,
				virtualLiveName = player.ContentTitle,
				width = Width,
				height = Height,
				fps = Fps,
				startMs,
				endMs,
				totalFrames = CountFrames(startMs, endMs),
				bitsPerChannel = png && Quality.png16 ? 16 : 8,
				quality = Quality.Summary(),
				renderSize = panorama != null ? new[] { panorama.LargestView.x, panorama.LargestView.y }
					: new[] { Mathf.RoundToInt(Width * ReSekaiRenderQuality.EffectiveScale(Quality, Width, Height)) & ~1, Mathf.RoundToInt(Height * ReSekaiRenderQuality.EffectiveScale(Quality, Width, Height)) & ~1 },
				rendersPerFrame = panorama != null ? panorama.RendersPerFrame : JitterGrid * JitterGrid,
				panorama = ReSekaiPanorama.Key(Panorama),
				ipdMetres = ReSekaiPanorama.IsStereo(Panorama) ? Ipd : 0f,
				superSample = ChosenSuperSample,
				ffmpeg = $"ffmpeg -framerate {Fps} -i {frames}{audio} -c:v libx264 -crf 16 -pix_fmt yuv420p -shortest output.mp4"
			};
			File.WriteAllText(Path.Combine(directory, "render_meta.json"), JsonConvert.SerializeObject(meta, Formatting.Indented));
		}
	}
}
