using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Sekai;

namespace ReSekai
{
	/// <summary>Pixel layout a sink takes. Rgba8 and Rgba16 come bottom row first unless the sink asks otherwise.</summary>
	public enum ReSekaiFrameFormat { Rgba8, Nv12, Rgba16 }

	/// <summary>
	/// Receives frames from the main thread through a bounded queue and encodes them on worker threads.
	/// A full queue blocks the renderer, so memory stays bounded; any failure is reported through <see cref="Error"/>.
	/// </summary>
	public abstract class ReSekaiFrameSink : IDisposable
	{
		protected struct Frame
		{
			public byte[] Data;
			public int Index;
		}

		private readonly ConcurrentBag<byte[]> pool = new ConcurrentBag<byte[]>();
		private readonly List<Thread> workers = new List<Thread>();
		private int running;
		private bool disposed;
		protected readonly BlockingCollection<Frame> Queue;

		public abstract ReSekaiFrameFormat Format { get; }
		/// <summary>RGBA frames with the top row first (ffmpeg); otherwise Unity's bottom-first order.</summary>
		public virtual bool TopRowFirst => false;
		public abstract string OutputPath { get; }
		public volatile string Error;

		/// <summary>All frames handed over and everything written.</summary>
		public bool IsFinished => Queue.IsAddingCompleted && Volatile.Read(ref running) == 0;

		protected ReSekaiFrameSink(int capacity)
		{
			Queue = new BlockingCollection<Frame>(capacity);
		}

		protected void StartWorkers(int count, string name, Action loop)
		{
			running = count;
			for (int i = 0; i < count; i++)
			{
				var thread = new Thread(() =>
				{
					try
					{
						loop();
					}
					catch (Exception ex)
					{
						Error = Error ?? ex.Message;
					}
					finally
					{
						if (Interlocked.Decrement(ref running) == 0)
						{
							try
							{
								OnLastWorkerDone();
							}
							catch (Exception ex)
							{
								Error = Error ?? ex.Message;
							}
						}
					}
				})
				{ IsBackground = true, Name = name };
				workers.Add(thread);
				thread.Start();
			}
		}

		protected virtual void OnLastWorkerDone() { }

		public byte[] Rent(int size)
		{
			while (pool.TryTake(out byte[] buffer))
			{
				if (buffer.Length == size) return buffer;
			}
			return new byte[size];
		}

		protected void Return(byte[] buffer) => pool.Add(buffer);

		/// <summary>Blocks while the encoder is behind. Throws when the encoder failed.</summary>
		public void Submit(byte[] data, int index)
		{
			var frame = new Frame { Data = data, Index = index };
			while (true)
			{
				if (Error != null) throw new IOException(Error);
				if (Queue.TryAdd(frame, 100)) return;
			}
		}

		public void CompleteAdding()
		{
			if (!Queue.IsAddingCompleted) Queue.CompleteAdding();
		}

		public virtual void Dispose()
		{
			if (disposed) return;
			disposed = true;
			CompleteAdding();
			foreach (var worker in workers)
			{
				worker.Join(2000);
			}
		}
	}

	public sealed class ReSekaiImageSequenceSink : ReSekaiFrameSink
	{
		private readonly string directory;
		private readonly bool png;
		private readonly int width;
		private readonly int height;
		private readonly bool sixteenBit;

		public override ReSekaiFrameFormat Format => sixteenBit ? ReSekaiFrameFormat.Rgba16 : ReSekaiFrameFormat.Rgba8;
		public override string OutputPath => directory;

		public ReSekaiImageSequenceSink(string directory, int width, int height, bool png, bool sixteenBit = false) : base(6)
		{
			this.directory = directory;
			this.width = width;
			this.height = height;
			this.png = png;
			this.sixteenBit = png && sixteenBit;
			Directory.CreateDirectory(directory);
			StartWorkers(Mathf.Clamp(SystemInfo.processorCount - 2, 1, 6), "ReSekaiImageEncoder", Loop);
		}

		public static string FileName(int index, bool png) => $"frame_{index:D6}.{(png ? "png" : "jpg")}";

		private void Loop()
		{
			foreach (Frame frame in Queue.GetConsumingEnumerable())
			{
				if (Error != null) continue;
				byte[] encoded = sixteenBit ? ReSekaiPng.EncodeRgb16(frame.Data, width, height)
					: png ? ImageConversion.EncodeArrayToPNG(frame.Data, GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height)
					: ImageConversion.EncodeArrayToJPG(frame.Data, GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height, 0, 95);
				Return(frame.Data);
				File.WriteAllBytes(Path.Combine(directory, FileName(frame.Index, png)), encoded);
			}
		}
	}

#if UNITY_STANDALONE || UNITY_EDITOR
	public struct ReSekaiVideoOptions
	{
		/// <summary>0 H.264 (libx264), 1 H.265 (libx265), 2 H.265 on the encoder chip (<see cref="ReSekaiRenderQuality.GpuEncoderName"/>).</summary>
		public int Codec;
		public int Crf;
		/// <summary>Index into <see cref="ReSekaiRenderQuality.EncoderPresets"/>.</summary>
		public int Preset;
		public bool TenBit;
		public bool Chroma444;
		/// <summary>0 SDR, 1 HDR10 (PQ), 2 HLG, 3 Dolby Vision 8.4 through <see cref="ReSekaiFfmpegSink.FindHdrEncoder"/> (macOS).</summary>
		public int Hdr;
		/// <summary>Nits of a full white in an HDR video.</summary>
		public int HdrPeak;
		/// <summary>Checked options of the player's own (<see cref="ReSekaiEncoderArgs"/>).</summary>
		public string ExtraArgs;
		/// <summary>Stored in the file's comment tag.</summary>
		public string Comment;

		public static ReSekaiVideoOptions From(ReSekaiQualityProfile q)
		{
			return new ReSekaiVideoOptions
			{
				Codec = q.codec,
				Crf = Mathf.Clamp(q.crf, 0, 51),
				Preset = Mathf.Clamp(q.encoderPreset, 0, ReSekaiRenderQuality.EncoderPresets.Length - 1),
				TenBit = q.tenBit,
				Chroma444 = q.chroma444,
				Hdr = Mathf.Clamp(q.hdr, 0, 3),
				HdrPeak = ReSekaiRenderQuality.HdrPeakOf(q),
				ExtraArgs = q.encoderArgs,
				Comment = ReSekai.ReSekaiApp.Product + ": " + q.Summary() + (string.IsNullOrEmpty(q.encoderArgs) ? string.Empty : " " + q.encoderArgs)
			};
		}

		/// <summary>8-bit 4:2:0 is packed on the GPU; everything else goes through 16-bit RGB and ffmpeg's converter.</summary>
		public bool NeedsRgb16 => TenBit || Chroma444 || Hdr > 0;
	}

	/// <summary>Streams raw frames into ffmpeg and muxes the captured audio in the same run.</summary>
	public sealed class ReSekaiFfmpegSink : ReSekaiFrameSink
	{
		private readonly ReSekaiChildProcess process;
		private readonly string path;
		private readonly StringBuilder log = new StringBuilder();
		private readonly ReSekaiFrameFormat format;
		private volatile bool aborted;

		public override ReSekaiFrameFormat Format => format;
		public override bool TopRowFirst => true;
		public override string OutputPath => path;

		public ReSekaiFfmpegSink(string ffmpeg, string path, int width, int height, int fps, ReSekaiVideoOptions options, string wavPath) : base(8)
		{
			this.path = path;
			format = options.NeedsRgb16 ? ReSekaiFrameFormat.Rgba16 : ReSekaiFrameFormat.Nv12;
			if (options.Hdr > 0)
			{
				process = StartHdr(ffmpeg, path, width, height, fps, options, wavPath);
				new Thread(ReadLog) { IsBackground = true, Name = "ReSekaiFfmpegLog" }.Start();
				StartWorkers(1, "ReSekaiFfmpegWriter", Loop);
				return;
			}
			string audioIn = wavPath != null ? $"-i \"{wavPath}\" " : string.Empty;
			string audioOut = wavPath != null ? "-map 0:v -map 1:a -af apad -shortest -c:a aac -b:a 256k " : string.Empty;
			const string tags = "-color_range tv -colorspace bt709 -color_primaries bt709 -color_trc bt709 ";
			string input = format == ReSekaiFrameFormat.Nv12
				? $"-f rawvideo -pix_fmt nv12 -s {width}x{height} -r {fps} " + tags + "-i - "
				: $"-f rawvideo -pix_fmt rgba64le -s {width}x{height} -r {fps} -i - ";
			bool gpu = options.Codec == 2;
			string pixFmt = gpu
				// The NVIDIA encoder takes 10-bit 4:2:0 only as P010 and 10-bit 4:4:4 only as 16-bit planes.
				? options.Chroma444 ? (options.TenBit ? "yuv444p16le" : "yuv444p") : (options.TenBit ? "p010le" : "nv12")
				: (options.Chroma444 ? "yuv444p" : "yuv420p") + (options.TenBit ? "10le" : string.Empty);
			string convert = format == ReSekaiFrameFormat.Nv12 ? string.Empty
				: $"-vf scale=out_color_matrix=bt709:out_range=tv:flags=accurate_rnd+full_chroma_int+full_chroma_inp,format={pixFmt},{FrameTags("bt709", "bt709", "bt709")} ";
			string preset = ReSekaiRenderQuality.EncoderPresets[options.Preset];
			string encoder;
			if (gpu && ReSekaiRenderQuality.AppleEncoder)
			{
				encoder = $"-c:v hevc_videotoolbox -profile:v {(options.TenBit ? "main10" : "main")} " + AppleQuality(options.Crf, (double)width * height * fps) +
					"-tag:v hvc1 " + ReSekaiEncoderArgs.Build(options.ExtraArgs);
			}
			else if (gpu)
			{
				// Constant quality like CRF (0 would mean "automatic" here, so at least 1); B-frames, lookahead and
				// adaptive quantisation as in the slower software presets.
				string profile = options.Chroma444 ? "rext" : options.TenBit ? "main10" : "main";
				encoder = $"-c:v hevc_nvenc -preset {ReSekaiRenderQuality.GpuEncoderPresets[options.Preset]} -tune hq -profile:v {profile} " +
					$"-rc vbr -cq {Mathf.Max(1, options.Crf)} -b:v 0 -bf 3 -rc-lookahead 32 -spatial-aq 1 -temporal-aq 1 -tag:v hvc1 " + ReSekaiEncoderArgs.Build(options.ExtraArgs);
			}
			else if (options.Codec == 1)
			{
				encoder = $"-c:v libx265 -preset {preset} -crf {options.Crf} -tag:v hvc1 " + ReSekaiEncoderArgs.Build(options.ExtraArgs, "log-level=error");
			}
			else
			{
				encoder = $"-c:v libx264 -preset {preset} -crf {options.Crf} " + ReSekaiEncoderArgs.Build(options.ExtraArgs);
			}
			string comment = string.IsNullOrEmpty(options.Comment) ? string.Empty : $"-metadata comment=\"{options.Comment.Replace("\"", "'")}\" ";
			process = ReSekaiChildProcess.Start(ffmpeg, "-y -hide_banner -loglevel warning " + input + audioIn + audioOut + convert + encoder +
				$"-pix_fmt {pixFmt} " + tags + comment + "-movflags +faststart " + $"\"{path}\"", true, false, true);
			new Thread(ReadLog) { IsBackground = true, Name = "ReSekaiFfmpegLog" }.Start();
			StartWorkers(1, "ReSekaiFfmpegWriter", Loop);
		}

		/// <summary>The colour description on the converted frames: newer versions of ffmpeg take it from there, not from the output options.</summary>
		private static string FrameTags(string primaries, string transfer, string matrix) =>
			$"setparams=range=tv:color_primaries={primaries}:color_trc={transfer}:colorspace={matrix}";

		/// <summary>CRF on the scale of Apple's encoder (as <see cref="StartHdr"/> does for Dolby Vision), or about the bitrate x265 would end up with.</summary>
		private static string AppleQuality(int crf, double pixelsPerSecond)
		{
			if (!ReSekaiRenderQuality.GpuEncoderNeedsBitrate) return $"-q:v {Mathf.Clamp(Mathf.RoundToInt(100f - crf / 0.45f), 25, 100)} ";
			double bits = pixelsPerSecond * 0.1 * Math.Pow(2.0, (18 - crf) / 6.0);
			return $"-b:v {(long)Math.Min(400e6, Math.Max(2e6, bits)) / 1000}k ";
		}

		/// <summary>
		/// HDR videos: the frames arrive as BT.2020 R'G'B' already in PQ or HLG (capture.shader, pass 3), 16 bits a
		/// channel. Always H.265 Main 10, 4:2:0. HDR10 and HLG through libx265 with the colour description in the stream
		/// and, for HDR10, the mastering-display and content-light messages players read. Dolby Vision through Apple's
		/// encoder (Native~/macOS/resekai-hdrenc.swift), which makes the Dolby metadata itself: ffmpeg turns the frames
		/// into 10-bit 4:2:0 and pipes them on.
		/// </summary>
		private static ReSekaiChildProcess StartHdr(string ffmpeg, string path, int width, int height, int fps, ReSekaiVideoOptions options, string wavPath)
		{
			bool pq = options.Hdr == 1;
			string input = $"-f rawvideo -pix_fmt rgba64le -s {width}x{height} -r {fps} -i - ";
			const string scale = "scale=out_color_matrix=bt2020nc:out_range=tv:flags=accurate_rnd+full_chroma_int+full_chroma_inp";
			if (options.Hdr == 3)
			{
				// One shell line, so the two programs share a pipe; from a file, so no path has to survive two rounds of quoting.
				string script = Path.Combine(Application.temporaryCachePath, "resekai-dolby-" + Guid.NewGuid().ToString("N") + ".sh");
				float quality = Mathf.Clamp(1f - options.Crf / 45f, 0.25f, 1f);
				string audio = wavPath != null ? " --audio " + ShellQuote(wavPath) : string.Empty;
				File.WriteAllText(script, "set -o pipefail\nrm -f " + ShellQuote(script) + "\n" +
					ShellQuote(ffmpeg) + " -hide_banner -loglevel warning " + input + $"-vf {scale},format=p010le -f rawvideo - | " +
					ShellQuote(FindHdrEncoder()) + " --out " + ShellQuote(path) + $" --width {width} --height {height} --fps {fps} --quality " +
					quality.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + audio + "\n");
				return ReSekaiChildProcess.Start("/bin/bash", "\"" + script + "\"", true, false, true);
			}
			string audioIn = wavPath != null ? $"-i \"{wavPath}\" " : string.Empty;
			string audioOut = wavPath != null ? "-map 0:v -map 1:a -af apad -shortest -c:a aac -b:a 256k " : string.Empty;
			string transfer = pq ? "smpte2084" : "arib-std-b67";
			string tags = $"-color_range tv -colorspace bt2020nc -color_primaries bt2020 -color_trc {transfer} ";
			// Mastering display: P3 primaries with a D65 white (what such videos are graded on), its peak the chosen
			// one; the brightest pixel is at most that peak, the frame average is not known in advance (0 = not given).
			string x265 = $"log-level=error:repeat-headers=1:colorprim=bt2020:transfer={transfer}:colormatrix=bt2020nc" + (pq
				? $":hdr10=1:hdr10-opt=1:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L({options.HdrPeak * 10000},1):max-cll={options.HdrPeak},0"
				: string.Empty);
			string preset = ReSekaiRenderQuality.EncoderPresets[options.Preset];
			string comment = string.IsNullOrEmpty(options.Comment) ? string.Empty : $"-metadata comment=\"{options.Comment.Replace("\"", "'")}\" ";
			return ReSekaiChildProcess.Start(ffmpeg, "-y -hide_banner -loglevel warning " + input + audioIn + audioOut + $"-vf {scale},format=yuv420p10le,{FrameTags("bt2020", transfer, "bt2020nc")} " +
				$"-c:v libx265 -preset {preset} -crf {options.Crf} -tag:v hvc1 " + ReSekaiEncoderArgs.Build(options.ExtraArgs, x265) +
				"-pix_fmt yuv420p10le " + tags + comment + "-movflags +faststart " + $"\"{path}\"", true, false, true);
		}

		private static string ShellQuote(string text) => "'" + text.Replace("'", "'\\''") + "'";

		/// <summary>The Dolby Vision encoder inside the app (macOS builds put it in Contents/Helpers), or null.</summary>
		public static string FindHdrEncoder()
		{
			if (Application.platform != RuntimePlatform.OSXPlayer && Application.platform != RuntimePlatform.OSXEditor) return null;
			string tool = Path.Combine(Application.dataPath, "Helpers", "resekai-hdrenc");
			return File.Exists(tool) ? tool : null;
		}

		private void ReadLog()
		{
			try
			{
				using (var reader = new StreamReader(process.StandardError))
				{
					string line;
					while ((line = reader.ReadLine()) != null)
					{
						lock (log)
						{
							if (log.Length < 4000) log.AppendLine(line);
						}
					}
				}
			}
			catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
			{
			}
		}

		private void Loop()
		{
			Stream input = process.StandardInput;
			try
			{
				foreach (Frame frame in Queue.GetConsumingEnumerable())
				{
					if (!aborted) input.Write(frame.Data, 0, frame.Data.Length);
					Return(frame.Data);
				}
				input.Flush();
				input.Close();
			}
			catch (IOException)
			{
				Error = "ffmpeg 中途退出：" + LogTail();
				return;
			}
			process.WaitForExit(-1);
			if (process.ExitCode != 0) Error = $"ffmpeg 退出码 {process.ExitCode}：" + LogTail();
		}

		private string LogTail()
		{
			lock (log)
			{
				string text = log.ToString().Trim();
				return text.Length > 300 ? text.Substring(text.Length - 300) : text;
			}
		}

		/// <summary>
		/// Stops ffmpeg now, without finishing the file. Package managers install launchers, and killing only the
		/// launcher leaves the real ffmpeg behind, still encoding with the file open, so the whole tree goes.
		/// </summary>
		public void Kill()
		{
			aborted = true;
			process.Kill();
		}

		public override void Dispose()
		{
			// Ending the input lets ffmpeg finish the file by itself; killing it is the last resort.
			aborted = true;
			CompleteAdding();
			if (!IsFinished && !process.WaitForExit(8000)) Kill();
			base.Dispose();
			process.Dispose();
		}

		/// <summary>One black 10-bit frame through the encoder chip, at a size that needs a recent one.</summary>
		public static string GpuEncoderTestArgs(string quality) =>
			$"-hide_banner -loglevel error -f lavfi -i color=black:s=4096x2304:r=1 -frames:v 1 -pix_fmt p010le -c:v {ReSekaiRenderQuality.GpuEncoderName} -profile:v main10 {quality} -f null -";

		/// <summary>Runs ffmpeg with these arguments and says whether it succeeded within 20 s. Call off the main thread.</summary>
		public static bool TestEncode(string exe, string arguments)
		{
			try
			{
				using (var p = ReSekaiChildProcess.Start(exe, arguments, false, false, true))
				{
					string errors = new StreamReader(p.StandardError).ReadToEnd();
					if (!p.WaitForExit(20000))
					{
						p.Kill();
						return false;
					}
					if (p.ExitCode != 0) UnityEngine.Debug.Log($"[ReSekaiFfmpegSink] no GPU encoder: {errors.Trim()}");
					return p.ExitCode == 0;
				}
			}
			catch (Exception ex)
			{
				UnityEngine.Debug.LogWarning($"[ReSekaiFfmpegSink] encoder test: {ex.Message}");
				return false;
			}
		}

		private static string encoderList;

		/// <summary>Whether this ffmpeg has the encoder (e.g. libx265). Asks ffmpeg once.</summary>
		public static bool HasEncoder(string name)
		{
			if (encoderList == null)
			{
				encoderList = string.Empty;
				string exe = FindExecutable();
				if (exe == null) return false;
				try
				{
					using (var p = ReSekaiChildProcess.Start(exe, "-hide_banner -encoders", false, true, false))
					{
						encoderList = new StreamReader(p.StandardOutput).ReadToEnd();
						p.WaitForExit(5000);
					}
				}
				catch (Exception ex)
				{
					UnityEngine.Debug.LogWarning($"[ReSekaiFfmpegSink] encoder list: {ex.Message}");
				}
			}
			return encoderList.Contains(" " + name + " ");
		}

		private static string cachedPath;

		/// <summary>
		/// Next to the player first, then PATH, then (macOS) where Homebrew and MacPorts install it: an app started from the
		/// Finder or the Dock gets only the system's PATH (/usr/bin:/bin:/usr/sbin:/sbin), so Homebrew's ffmpeg was not found
		/// there although the same app started from a terminal found it. Null when there is none.
		/// </summary>
		public static string FindExecutable()
		{
			if (cachedPath != null) return cachedPath.Length > 0 ? cachedPath : null;
			string exe = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor ? "ffmpeg.exe" : "ffmpeg";
			var candidates = new List<string> { Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", exe) };
			string env = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
			foreach (string dir in env.Split(Path.PathSeparator))
			{
				if (dir.Trim().Length == 0) continue;
				try { candidates.Add(Path.Combine(dir.Trim().Trim('"'), exe)); }
				catch (ArgumentException) { }
			}
			if (Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor)
			{
				candidates.Add("/opt/homebrew/bin/ffmpeg");   // Homebrew on Apple silicon
				candidates.Add("/usr/local/bin/ffmpeg");      // Homebrew on Intel, manual installs
				candidates.Add("/opt/local/bin/ffmpeg");      // MacPorts
			}
			cachedPath = string.Empty;
			foreach (string candidate in candidates)
			{
				if (File.Exists(candidate))
				{
					cachedPath = candidate;
					UnityEngine.Debug.Log($"[ReSekaiFfmpegSink] ffmpeg: {candidate}");
					break;
				}
			}
			return cachedPath.Length > 0 ? cachedPath : null;
		}
	}
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
	/// <summary>Hardware encoder of the phone; the finished video appears in the gallery (Movies/<product>).</summary>
	public sealed class ReSekaiAndroidVideoSink : ReSekaiFrameSink
	{
		private readonly string name;
		private readonly int width;
		private readonly int height;
		private readonly int fps;
		private readonly string wavPath;
		private readonly AndroidJavaObject encoder;
		// Looked up on the main thread: other threads cannot see the app's own Java classes.
		private readonly IntPtr startMethod;
		private readonly IntPtr writeMethod;
		private readonly IntPtr finishMethod;
		private readonly IntPtr releaseMethod;
		private volatile string outputPath;
		private volatile bool aborted;

		private static readonly Dictionary<(int, int), bool> supportedSizes = new Dictionary<(int, int), bool>();

		public override ReSekaiFrameFormat Format => ReSekaiFrameFormat.Nv12;
		public override string OutputPath => outputPath ?? ReSekai.ReSekaiPaths.AndroidMovies + "/" + name + ".mp4";

		public static bool CanEncode(int width, int height)
		{
			if (!supportedSizes.TryGetValue((width, height), out bool supported))
			{
				using (var type = new AndroidJavaClass("com.resekai.player.ReSekaiVideoEncoder"))
				{
					supported = type.CallStatic<bool>("canEncode", width, height);
				}
				supportedSizes[(width, height)] = supported;
			}
			return supported;
		}

		public ReSekaiAndroidVideoSink(string name, int width, int height, int fps, string wavPath) : base(6)
		{
			this.name = name;
			this.width = width;
			this.height = height;
			this.fps = fps;
			this.wavPath = wavPath;
			using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
			using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
			{
				encoder = new AndroidJavaObject("com.resekai.player.ReSekaiVideoEncoder", activity);
			}
			IntPtr type = encoder.GetRawClass();
			startMethod = AndroidJNI.GetMethodID(type, "start", "(Ljava/lang/String;Ljava/lang/String;IIIILjava/lang/String;)Ljava/lang/String;");
			writeMethod = AndroidJNI.GetMethodID(type, "writeFrame", "(Ljava/nio/ByteBuffer;I)V");
			finishMethod = AndroidJNI.GetMethodID(type, "finish", "()V");
			releaseMethod = AndroidJNI.GetMethodID(type, "release", "()V");
			StartWorkers(1, "ReSekaiMediaCodec", Loop);
		}

		private void Loop()
		{
			AndroidJNI.AttachCurrentThread();
			IntPtr target = encoder.GetRawObject();
			try
			{
				Start(target);
				foreach (Frame frame in Queue.GetConsumingEnumerable())
				{
					if (aborted) return;
					Write(target, frame);
					Return(frame.Data);
				}
				if (!aborted)
				{
					AndroidJNI.CallVoidMethod(target, finishMethod, new jvalue[0]);
					ThrowJavaException();
				}
			}
			finally
			{
				AndroidJNI.ExceptionClear();
				AndroidJNI.CallVoidMethod(target, releaseMethod, new jvalue[0]);
				AndroidJNI.ExceptionClear();
				AndroidJNI.DetachCurrentThread();
			}
		}

		private void Start(IntPtr target)
		{
			IntPtr folderString = AndroidJNI.NewStringUTF(ReSekai.ReSekaiPaths.AndroidMovies);
			IntPtr nameString = AndroidJNI.NewStringUTF(name);
			IntPtr wavString = AndroidJNI.NewStringUTF(wavPath ?? string.Empty);
			try
			{
				var args = new jvalue[7];
				args[0].l = folderString;
				args[1].l = nameString;
				args[2].i = width;
				args[3].i = height;
				args[4].i = fps;
				args[5].i = (int)Math.Min(80000000L, (long)width * height * fps / 8);
				args[6].l = wavString;
				string path = AndroidJNI.CallStringMethod(target, startMethod, args);
				ThrowJavaException();
				outputPath = path;
			}
			finally
			{
				AndroidJNI.DeleteLocalRef(folderString);
				AndroidJNI.DeleteLocalRef(nameString);
				AndroidJNI.DeleteLocalRef(wavString);
			}
		}

		private unsafe void Write(IntPtr target, Frame frame)
		{
			fixed (byte* data = frame.Data)
			{
				IntPtr buffer = AndroidJNI.NewDirectByteBuffer(data, frame.Data.Length);
				try
				{
					var args = new jvalue[2];
					args[0].l = buffer;
					args[1].i = frame.Index;
					AndroidJNI.CallVoidMethod(target, writeMethod, args);
					ThrowJavaException();
				}
				finally
				{
					AndroidJNI.DeleteLocalRef(buffer);
				}
			}
		}

		internal static void ThrowJavaException()
		{
			IntPtr exception = AndroidJNI.ExceptionOccurred();
			if (exception == IntPtr.Zero) return;
			AndroidJNI.ExceptionClear();
			IntPtr type = AndroidJNI.GetObjectClass(exception);
			IntPtr toString = AndroidJNI.GetMethodID(type, "toString", "()Ljava/lang/String;");
			string text = AndroidJNI.CallStringMethod(exception, toString, new jvalue[0]);
			AndroidJNI.DeleteLocalRef(type);
			AndroidJNI.DeleteLocalRef(exception);
			throw new IOException(text);
		}

		public override void Dispose()
		{
			aborted = true;
			base.Dispose();
			encoder.Dispose();
		}
	}
#endif
}
