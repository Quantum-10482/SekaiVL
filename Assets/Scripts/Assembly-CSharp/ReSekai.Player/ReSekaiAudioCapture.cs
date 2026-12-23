using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using CriWare;
using UnityEngine;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// Writes the whole game mix to a WAV while the live plays in real time. The file is indexed by the playback
	/// clock: samples from loading hitches are dropped and gaps are filled, so it lines up with the rendered video.
	/// </summary>
	public sealed class ReSekaiAudioCapture : IDisposable
	{
		/// <summary>
		/// Sound of the content that does not go through the mixer: added to stereo samples just before they are written
		/// (the samples, the first frame of them to fill, that frame's place in the file, frames per second).
		/// </summary>
		public Action<List<short>, int, long, int> MixIn { get; set; }

		private const int HeaderBytes = 44;

		private readonly object sync = new object();
		private readonly Thread pumpThread;
		// Filled by the pump thread, taken over by the main thread once per frame.
		private List<short> incoming = new List<short>(48000);
		private List<short> pending = new List<short>(48000);
		private volatile bool stopping;
		private CriAtomExOutputAnalyzer analyzer;
		private FileStream stream;
		private long framesWritten;

		public int SampleRate { get; private set; } = 48000;
		public bool IsWriting => stream != null;
		public float Peak { get; private set; }
		/// <summary>Frames dropped or filled in to stay on the playback clock.</summary>
		public long CorrectedFrames { get; private set; }

		public ReSekaiAudioCapture()
		{
			analyzer = new CriAtomExOutputAnalyzer(new CriAtomExOutputAnalyzer.Config
			{
				enablePcmCapture = true,
				enablePcmCaptureCallback = true,
				numCapturedPcmSamples = 8192,
				numSpectrumAnalyzerBands = 8
			});
			analyzer.SetPcmCaptureCallback(OnPcm);
			if (!analyzer.AttachDspBus(ReSekaiAudio.MasterBusName))
			{
				analyzer.Dispose();
				analyzer = null;
				throw new InvalidOperationException("无法接入音频总线");
			}
			// The driver keeps only a few dozen milliseconds; emptying it once per rendered frame loses samples on every hitch.
			pumpThread = new Thread(PumpLoop) { IsBackground = true, Name = "ReSekaiAudioCapture" };
			pumpThread.Start();
		}

		private void PumpLoop()
		{
			while (!stopping)
			{
				analyzer.ExecutePcmCaptureCallback();
				Thread.Sleep(4);
			}
		}

		private void TakeIncoming()
		{
			lock (sync)
			{
				if (pending.Count == 0)
				{
					(incoming, pending) = (pending, incoming);
				}
				else
				{
					pending.AddRange(incoming);
					incoming.Clear();
				}
			}
		}

		/// <summary>Frames received since the last call; used to measure the mixer's sample rate.</summary>
		public int DrainFrames()
		{
			TakeIncoming();
			int frames = pending.Count / 2;
			pending.Clear();
			return frames;
		}

		/// <summary>True when the driver tells its output rate; otherwise it has to be measured.</summary>
		public bool TryReadDriverRate()
		{
#if UNITY_STANDALONE_WIN
			try
			{
				int rate = criAtomUnity_GetOutputSamplingRate();
				if (rate >= 8000 && rate <= 192000)
				{
					SampleRate = rate;
					return true;
				}
			}
			catch (EntryPointNotFoundException)
			{
			}
#endif
			return false;
		}

#if UNITY_STANDALONE_WIN
		[DllImport("cri_ware_unity", EntryPoint = "CRIWARE01A2ECB0")]
		private static extern int criAtomUnity_GetOutputSamplingRate();
#endif

		public void SetMeasuredRate(double framesPerSecond)
		{
			SampleRate = Math.Abs(framesPerSecond - 44100.0) < Math.Abs(framesPerSecond - 48000.0) ? 44100 : 48000;
		}

		public void BeginFile(string path)
		{
			DrainFrames();
			framesWritten = 0L;
			Peak = 0f;
			CorrectedFrames = 0L;
			stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
			stream.Write(new byte[HeaderBytes], 0, HeaderBytes);
		}

		/// <param name="positionSec">Playback position since the start of the file.</param>
		/// <param name="toleranceSec">How far the file may run ahead of or behind the clock before it is corrected.</param>
		public void Pump(double positionSec, double toleranceSec)
		{
			if (stream == null) return;
			TakeIncoming();
			long target = (long)Math.Round(positionSec * SampleRate);
			long tolerance = (long)(toleranceSec * SampleRate);
			long available = pending.Count / 2;

			long ahead = framesWritten + available - target;
			int skip = 0;
			if (ahead > tolerance)
			{
				skip = (int)Math.Min(available, ahead);
				CorrectedFrames += skip;
			}
			MixIn?.Invoke(pending, skip, framesWritten, SampleRate);
			WritePending(skip);
			pending.Clear();

			long behind = target - framesWritten;
			if (behind > tolerance)
			{
				WriteSilence(behind);
				CorrectedFrames += behind;
			}
		}

		public void EndFile(double totalSec)
		{
			if (stream == null) return;
			long total = (long)Math.Round(totalSec * SampleRate);
			if (total > framesWritten) WriteSilence(total - framesWritten);
			stream.Flush();
			WriteHeader(total);
			stream.SetLength(HeaderBytes + total * 4L);
			stream.Dispose();
			stream = null;
		}

		private void OnPcm(float[] left, float[] right, int channels, int count)
		{
			lock (sync)
			{
				for (int i = 0; i < count; i++)
				{
					float l = left[i];
					float r = channels > 1 ? right[i] : l;
					incoming.Add(ToShort(l));
					incoming.Add(ToShort(r));
				}
			}
		}

		private short ToShort(float value)
		{
			float abs = value < 0f ? -value : value;
			if (abs > Peak) Peak = abs;
			float clamped = value > 1f ? 1f : (value < -1f ? -1f : value);
			return (short)(clamped * 32767f);
		}

		private void WritePending(int skipFrames)
		{
			int start = skipFrames * 2;
			int count = pending.Count - start;
			if (count <= 0) return;
			var bytes = new byte[count * 2];
			for (int i = 0; i < count; i++)
			{
				short s = pending[start + i];
				bytes[i * 2] = (byte)s;
				bytes[i * 2 + 1] = (byte)(s >> 8);
			}
			stream.Write(bytes, 0, bytes.Length);
			framesWritten += count / 2;
		}

		private void WriteSilence(long frames)
		{
			var zeros = new byte[4096];
			long bytes = frames * 4L;
			while (bytes > 0L)
			{
				int n = (int)Math.Min(bytes, zeros.Length);
				stream.Write(zeros, 0, n);
				bytes -= n;
			}
			framesWritten += frames;
		}

		private void WriteHeader(long frames)
		{
			int dataBytes = (int)Math.Min(int.MaxValue - HeaderBytes, frames * 4L);
			using (var ms = new MemoryStream(HeaderBytes))
			using (var w = new BinaryWriter(ms))
			{
				w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
				w.Write(dataBytes + 36);
				w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
				w.Write(16);
				w.Write((short)1);
				w.Write((short)2);
				w.Write(SampleRate);
				w.Write(SampleRate * 4);
				w.Write((short)4);
				w.Write((short)16);
				w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
				w.Write(dataBytes);
				w.Flush();
				stream.Position = 0L;
				stream.Write(ms.GetBuffer(), 0, HeaderBytes);
			}
		}

		public void Dispose()
		{
			if (stream != null)
			{
				stream.Dispose();
				stream = null;
			}
			if (analyzer != null)
			{
				stopping = true;
				pumpThread?.Join();
				analyzer.DetachDspBus();
				analyzer.Dispose();
				analyzer = null;
			}
		}
	}

	/// <summary>A player whose content also sounds outside the mixer (SekaiCL: the performers' talk).</summary>
	public interface IReSekaiVoiceSource
	{
		/// <summary>From now on until <see cref="EndVoices"/>: what sounds from <paramref name="startSec"/> on goes into the file.</summary>
		void BeginVoices(ReSekaiAudioCapture capture, double startSec);
		void EndVoices();
	}

	/// <summary>Voice levels per performer, recorded with the audio so silent video rendering can still move the mouths.</summary>
	public sealed class ReSekaiLipSyncTrack
	{
		private const double HoldSec = 0.1;

		private readonly Dictionary<string, List<(double time, float rms)>> curves = new Dictionary<string, List<(double, float)>>();

		public void Record(string key, double timeSec, float rms)
		{
			if (!curves.TryGetValue(key, out var curve))
			{
				curve = new List<(double, float)>();
				curves[key] = curve;
			}
			if (curve.Count > 0 && curve[curve.Count - 1].time >= timeSec) return;
			curve.Add((timeSec, rms));
		}

		public float? Sample(string key, double timeSec)
		{
			if (!curves.TryGetValue(key, out var curve) || curve.Count == 0) return null;
			int lo = 0, hi = curve.Count - 1;
			while (lo < hi)
			{
				int mid = (lo + hi + 1) / 2;
				if (curve[mid].time <= timeSec) lo = mid;
				else hi = mid - 1;
			}
			double age = timeSec - curve[lo].time;
			return age >= -ReSekaiClock.SimulationStepSec && age <= HoldSec ? curve[lo].rms : (float?)null;
		}
	}
}
