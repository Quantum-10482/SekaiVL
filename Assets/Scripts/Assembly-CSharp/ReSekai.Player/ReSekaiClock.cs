using System;
using System.Collections.Generic;
using UnityEngine;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// The single playback clock. It also owns Unity's engine time (timeScale / captureDeltaTime), so
	/// everything that runs on Time.deltaTime (tweens, UniTask delays, performer motion, wind, cloth)
	/// pauses, slows down and steps together with the timelines. DOTween's timeScale-independent tweens
	/// are switched to game time too while the clock owns it.
	/// </summary>
	public class ReSekaiClock
	{
		/// <summary>The game runs its cloth and look-at code once per frame, tuned for 60 fps.</summary>
		public const int SimulationFps = 60;

		public const double SimulationStepSec = 1.0 / SimulationFps;

		/// <summary>Long enough for DOTween to run zero-length tweens, short enough to be invisible.</summary>
		private const float SettleDeltaTime = 0.0002f;

		private double currentTimeSec;
		private int settleFrames;
		private int stepFrames;
		private float savedMaximumDeltaTime = -1f;
		private int savedTargetFrameRate;
		private int savedVSyncCount;

		public double CurrentTimeSec => currentTimeSec;
		public long CurrentTimeMs => (long)Math.Round(currentTimeSec * 1000.0);

		/// <summary>Playable range (the opening countdown and the logout countdown are outside it).</summary>
		public long StartMs { get; private set; }
		public long EndMs { get; private set; }

		public bool IsPaused { get; set; }
		public float PlaybackSpeed { get; set; } = 1f;

		/// <summary>A small factor on engine time that brings timelines running on their own back to the song (SekaiMV).</summary>
		public float DriftCorrection { get; set; } = 1f;

		/// <summary>Fixed-step mode used while rendering a video: every engine frame is exactly one simulation step.</summary>
		public bool IsFixedStep { get; private set; }

		public bool IsAtEnd => EndMs > 0L && CurrentTimeMs >= EndMs;

		public void SetRange(long startMs, long endMs)
		{
			StartMs = Math.Max(0L, startMs);
			EndMs = Math.Max(StartMs + 1L, endMs);
		}

		public void Reset(long startMs)
		{
			IsPaused = false;
			PlaybackSpeed = 1f;
			DriftCorrection = 1f;
			IsFixedStep = false;
			stepFrames = 0;
			stepActive = false;
			settleFrames = 0;
			settleActive = false;
			SetTimeMs(startMs);
		}

		/// <summary>Take over engine time. Must be paired with <see cref="ReleaseEngineTime"/>.</summary>
		public void AcquireEngineTime()
		{
			if (savedMaximumDeltaTime < 0f)
			{
				savedMaximumDeltaTime = Time.maximumDeltaTime;
				savedTargetFrameRate = Application.targetFrameRate;
				savedVSyncCount = QualitySettings.vSyncCount;
			}
			Time.maximumDeltaTime = 0.1f;
			ApplyLivePace();
			// The MC ends walks and turns with DOVirtual.DelayedCall, which ignores timeScale by default.
			global::DG.Tweening.Core.DOTweenComponent.IndependentUpdateFollowsGameTime = true;
			ApplyEngineTime();
		}

		/// <summary>Whether the clock holds Unity's time and frame pacing (between AcquireEngineTime and ReleaseEngineTime).</summary>
		public bool OwnsEngineTime => savedMaximumDeltaTime >= 0f;

		/// <summary>Frames per second asked for while watching (60, or the chosen rate).</summary>
		public static float LiveRate { get; private set; } = SimulationFps;

		private static readonly int[] OfferedRates = { 30, 120, 144, 165 };

		/// <summary>The display's real refresh rate (ReSekaiMac.RefreshRate: Unity's own number can be another mode's).</summary>
		public static double DisplayHz => ReSekaiMac.RefreshRate();

		/// <summary>
		/// The rates a viewer can pick (<see cref="ReSekaiQualityProfile.frameRate"/>), in order: 30, the game's 60 (0),
		/// half the display's refresh rate where that is above 60 (80 on a 160 Hz display: in step with it), then 120, 144,
		/// 165 up to the display's refresh rate, and the display's own rate when it is none of these.
		/// </summary>
		public static List<int> FrameRateChoices()
		{
			double hz = DisplayHz;
			var choices = new List<int>();
			foreach (int rate in OfferedRates)
			{
				if (rate > hz + 0.5) continue;
				choices.Add(rate);
			}
			int own = (int)Math.Round(hz);
			if (own > 60 && !choices.Contains(own)) choices.Add(own);
			int half = (int)Math.Round(hz / 2.0);
			if (half > 61 && !choices.Contains(half)) choices.Add(half);
			choices.Sort();
			choices.Insert(choices.FindIndex(r => r > 60) is int at && at >= 0 ? at : choices.Count, 0);
			return choices;
		}

		/// <summary>The rates of <see cref="FrameRateChoices"/> the display shows evenly (a whole fraction of its refresh rate), highest first.</summary>
		public static List<int> EvenRates()
		{
			var even = new List<int>();
			foreach (int rate in FrameRateChoices())
			{
				if (rate > 0 && SyncDivisor(rate) > 0) even.Add(rate);
			}
			even.Reverse();
			return even;
		}

		/// <summary>
		/// A saved rate as it applies on this display: one above the display's refresh rate (165 saved, the display now at
		/// 160 Hz) becomes the display's own rate instead of falling back to the game's 60.
		/// </summary>
		public static int EffectiveRate(int saved)
		{
			if (saved <= 0) return 0;
			List<int> choices = FrameRateChoices();
			if (choices.Contains(saved)) return saved;
			int own = (int)Math.Round(DisplayHz);
			return saved > own && choices.Contains(own) ? own : 0;
		}

		/// <summary>
		/// The vSyncCount (1-4) that gives this rate on the display, or 0 when no whole fraction of its refresh does. Always
		/// 0 on phones and in browsers: there vSyncCount is ignored (the system always waits for the display) and only
		/// targetFrameRate sets the rate.
		/// </summary>
		public static int SyncDivisor(int rate)
		{
			if (rate <= 0 || Application.isMobilePlatform || Application.platform == RuntimePlatform.WebGLPlayer) return 0;
			double hz = DisplayHz;
			for (int n = 1; n <= 4; n++)
			{
				if (Math.Abs(hz / n - rate) < 1.0) return n;
			}
			return 0;
		}

		/// <summary>
		/// How live frames are paced: the game's way (no vsync, 60 a second), or the viewer's rate from the picture
		/// options: in step with the display where a whole fraction of its refresh gives that rate (165 on a 165 Hz
		/// display), else by the engine's timer like the game's 60 (120 or 144 there: frames not quite evenly spaced). The
		/// engine's time is the real time between frames as before, and the spring bones (hair, cloth), which the game
		/// steps by 1/60 s a frame, step by the real time between frames instead (UTJ.SpringManager.FollowFrameTime). A
		/// saved rate the display cannot show (165 on a 60 Hz display) falls back to the game's. Not while rendering a
		/// video (fixed steps).
		/// </summary>
		public void ApplyLivePace()
		{
			if (IsFixedStep) return;
			int rate = EffectiveRate(ReSekaiRenderQuality.Preview.frameRate);
			if (rate > 0)
			{
				int divisor = SyncDivisor(rate);
				QualitySettings.vSyncCount = divisor;
				Application.targetFrameRate = divisor > 0 ? -1 : rate;
				UTJ.SpringManager.FollowFrameTime = true;
				LiveRate = divisor > 0 ? (float)(DisplayHz / divisor) : rate;
			}
			else
			{
				// The game's 60: in step with the display where a whole fraction of its refresh rate is 60 (60, 120, 240 Hz),
				// by the engine's timer elsewhere, as the game does.
				int divisor = SyncDivisor(SimulationFps);
				QualitySettings.vSyncCount = divisor;
				Application.targetFrameRate = divisor > 0 ? -1 : SimulationFps;
				UTJ.SpringManager.FollowFrameTime = false;
				LiveRate = SimulationFps;
			}
		}

		public void ReleaseEngineTime()
		{
			Time.captureDeltaTime = 0f;
			Time.timeScale = 1f;
			global::DG.Tweening.Core.DOTweenComponent.IndependentUpdateFollowsGameTime = false;
			if (savedMaximumDeltaTime >= 0f)
			{
				Time.maximumDeltaTime = savedMaximumDeltaTime;
				Application.targetFrameRate = savedTargetFrameRate;
				QualitySettings.vSyncCount = savedVSyncCount;
				savedMaximumDeltaTime = -1f;
				UTJ.SpringManager.FollowFrameTime = false;
				LiveRate = SimulationFps;
			}
		}

		public void BeginFixedStep()
		{
			IsFixedStep = true;
			stepFrames = 0;
			settleFrames = 0;
			QualitySettings.vSyncCount = 0;
			Application.targetFrameRate = -1;
			UTJ.SpringManager.FollowFrameTime = false;
			ApplyEngineTime();
		}

		public void EndFixedStep()
		{
			IsFixedStep = false;
			ApplyLivePace();
			ApplyEngineTime();
		}

		/// <summary>Let zero-length tweens and cloth catch up with a seek while paused, without moving the clock.</summary>
		public void RequestSettle(int frames = 3)
		{
			settleFrames = Math.Max(settleFrames, frames);
		}

		/// <summary>
		/// Run one simulation step while paused, in the frame after the next <see cref="ApplyEngineTime"/>. A few wait their
		/// turn, so quick presses count; a button held on a slow machine does not pile up more.
		/// </summary>
		public void RequestStep()
		{
			stepFrames = Math.Min(stepFrames + 1, 4);
		}

		/// <summary>A seek takes the place of the steps still waiting.</summary>
		public void ClearPendingSteps()
		{
			stepFrames = 0;
		}

		// Frame spacing while playing, for the log: how even the frames really are on this machine.
		private int paceFrames, paceLate;
		private double paceSum, paceSumSq;
		private float paceMin = float.MaxValue, paceMax, paceSince = -1f;
		private const float PaceLogEvery = 10f;

		/// <summary>
		/// Every ten seconds of live playback one line: frames, their mean spacing, the spread (standard deviation, shortest
		/// and longest), how many came later than one and a half times the mean, and what paces them. A run's Player.log
		/// then shows whether frames are uneven and why (12-15, user: 「有点jitter我感觉」).
		/// </summary>
		private void NotePace()
		{
			if (IsFixedStep || IsPaused || settleActive || stepActive)
			{
				paceSince = -1f;
				return;
			}
			float now = Time.realtimeSinceStartup, dt = Time.unscaledDeltaTime;
			if (paceSince < 0f)
			{
				paceSince = now;
				paceFrames = paceLate = 0;
				paceSum = paceSumSq = 0.0;
				paceMin = float.MaxValue;
				paceMax = 0f;
				return;
			}
			paceFrames++;
			paceSum += dt;
			paceSumSq += (double)dt * dt;
			paceMin = Mathf.Min(paceMin, dt);
			paceMax = Mathf.Max(paceMax, dt);
			double meanSoFar = paceSum / paceFrames;
			if (paceFrames > 10 && dt > 1.5 * meanSoFar) paceLate++;
			if (now - paceSince < PaceLogEvery) return;
			double mean = paceSum / paceFrames;
			double sd = Math.Sqrt(Math.Max(0.0, paceSumSq / paceFrames - mean * mean));
			string pacedBy = QualitySettings.vSyncCount > 0 ? $"vsync {QualitySettings.vSyncCount}" : $"timer {Application.targetFrameRate}";
			Debug.Log($"[ReSekaiPace] {now - paceSince:0.0} s: {paceFrames} frames ({paceFrames / (now - paceSince):0.0} fps), spacing mean {mean * 1000.0:0.00} ms, sd {sd * 1000.0:0.00}, "
				+ $"min {paceMin * 1000f:0.00}, max {paceMax * 1000f:0.00}, late {paceLate}; paced by {pacedBy}, display {DisplayHz:0.##} Hz ({1000.0 / DisplayHz:0.00} ms), speed {PlaybackSpeed:0.##}");
			paceSince = -1f;
		}

		/// <summary>
		/// Advance by the engine's own delta, which already includes pause, speed and the hitch cap. Also in the frame the
		/// player is paused in: the engine fixes a frame's delta when the frame begins, so the timelines and the Animators
		/// still make this step, and a clock that did not was a frame behind the picture after every pause.
		/// </summary>
		public void Advance()
		{
			NotePace();
			if (!IsFixedStep)
			{
				if (stepActive)
				{
					SetTimeSec(currentTimeSec + SimulationStepSec);
				}
				else if (!settleActive)
				{
					SetTimeSec(currentTimeSec + Time.deltaTime);
				}
			}
			PushShaderTime();
		}

		private bool settleActive;
		private bool stepActive;

		/// <summary>The engine moves everything on in this frame: playing (up to the frame of the pause), one step, or a recording.</summary>
		public bool IsMoving => IsFixedStep || stepActive || (!settleActive && Time.deltaTime > 0f);

		/// <summary>
		/// Call once per frame after Advance: decides what the next engine frame looks like. A step must not be armed
		/// anywhere else: the Update of the same frame would take it for its own, and the engine never ran it.
		/// </summary>
		public void ApplyEngineTime()
		{
			settleActive = false;
			stepActive = false;
			if (IsFixedStep)
			{
				Time.timeScale = 1f;
				Time.captureDeltaTime = (float)SimulationStepSec;
			}
			else if (IsPaused && stepFrames > 0 && !IsAtEnd)
			{
				stepFrames--;
				stepActive = true;
				Time.timeScale = 1f;
				Time.captureDeltaTime = (float)SimulationStepSec;
			}
			else if (IsPaused && settleFrames > 0)
			{
				settleFrames--;
				settleActive = true;
				Time.timeScale = 1f;
				Time.captureDeltaTime = SettleDeltaTime;
			}
			else
			{
				settleFrames = 0;
				stepFrames = 0;
				Time.captureDeltaTime = 0f;
				Time.timeScale = IsPaused ? 0f : PlaybackSpeed * DriftCorrection;
			}
		}

		/// <summary>Small correction towards the audio position.</summary>
		public void Nudge(double deltaSec)
		{
			SetTimeSec(currentTimeSec + deltaSec);
		}

		public void SetTimeMs(long targetMs)
		{
			SetTimeSec(targetMs / 1000.0);
		}

		public void SetTimeSec(double targetSec)
		{
			currentTimeSec = Math.Max(StartMs / 1000.0, targetSec);
			if (EndMs > 0L)
			{
				currentTimeSec = Math.Min(currentTimeSec, EndMs / 1000.0);
			}
			PushShaderTime();
		}

		/// <summary>
		/// The stage shaders' time follows the clock where the app drives it (SekaiVL); SekaiMV leaves it to the game
		/// (BaseLiveController.ApplyShaderPerformanceTime, on engine time).
		/// </summary>
		public void PushShaderTime()
		{
			if (ReSekaiPlayerApp.PushesShaderTime)
			{
				Shader.SetGlobalFloat(global::Sekai.ShaderPropertyID.PERFORMANCE_ELAPSED_TIME_ID, (float)currentTimeSec);
			}
		}

		public static string FormatTimeMs(long ms)
		{
			if (ms < 0L) ms = 0L;
			long totalSec = ms / 1000L;
			return $"{totalSec / 60L:00}:{totalSec % 60L:00}.{(ms % 1000L) / 10L:00}";
		}

		public static string FormatClock(long ms)
		{
			if (ms < 0L) ms = 0L;
			long totalSec = ms / 1000L;
			return $"{totalSec / 60L:00}:{totalSec % 60L:00}";
		}
	}
}
