using System;
using System.Collections;
using System.Collections.Generic;
using CP;
using ReSekai;
using Sekai.Core;
using Sekai.Core.Live;
using Sekai.Core.VirtualLive;
using Sekai.Rendering.Utility.System;
using UnityEngine;

namespace Sekai.VLPlayer
{
	/// <summary>
	/// Standalone Virtual Live player spawned inside Core.unity: loading, playback, seeking and the camera path.
	/// The on-screen controls live in <see cref="ReSekaiPlayerHud"/>, video output in <see cref="ReSekaiOfflineRecorder"/>.
	/// </summary>
	public class VLPlayerController : VirtualLiveController, IReSekaiPlayer, IReSekaiRetryable
	{
		private const double AudioRestartThresholdSec = 0.25;
		private const double AudioIgnoreThresholdSec = 0.012;
		private const float AudioRestartCooldownSec = 3f;
		private const long LiveScrubIntervalMs = 120L;

		private VLResourceManager vlResource;
		private StageManager stage;
		private ReSekaiFrontView vlFrontView;
		private VLFrontViewBridge frontViewBridge;
		private ReSekaiFreeCamera freeCamera;
		private ReSekaiOfflineRecorder recorder;
		private ReSekaiPlayerHud hud;

		private bool songAudioStale;
		private float nextAudioRestartTime;
		private float lastScrubTime;
		private bool released;
		private Vector2Int requestedResolution;
		private long pathAppliedMs = long.MinValue;
		private int pathAppliedRevision = -1;

		// Where to continue (from the start page, -1: from the top), and the last position watched (saved per live).
		private long resumeAt = -1L;
		private bool resumable;
		private long watchedMs = -1L;
		private long storedMs = -1L;
		private float nextResumeSave;

		public ReSekaiPlayerPhase Phase { get; private set; } = ReSekaiPlayerPhase.Loading;
		public string LoadingText { get; private set; } = string.Empty;
		public float LoadingProgress { get; private set; }
		/// <summary>What failed and a way forward, in plain words (<see cref="ReSekaiErrors.Describe(Exception)"/>).</summary>
		public string FailureText { get; private set; } = string.Empty;
		/// <summary>The exception behind <see cref="FailureText"/> (type and message, for 详细信息); empty when there is none.</summary>
		public string FailureDetail { get; private set; } = string.Empty;
		/// <summary>A failed load can be tried again: the live is known.</summary>
		public bool CanRetry => Phase == ReSekaiPlayerPhase.Failed && VirtualLiveId > 0;

		public ReSekaiClock Clock { get; private set; }
		public ReSekaiReplayTimeline ReplayTimeline { get; private set; }
		public LivePerformanceManager PerformanceManager { get; private set; }
		public ReSekaiFreeCamera FreeCamera => freeCamera;
		public ReSekaiOfflineRecorder Recorder => recorder;
		public ReSekaiScreenshot Screenshot { get; private set; }
		public ReSekaiFrontView VlFrontView => vlFrontView;
		public StageManager StageManager => stage;
		public int VirtualLiveId => BootData?.MasterVirtualLive?.id ?? 0;
		public string VirtualLiveName => BootData?.MasterVirtualLive?.name ?? string.Empty;

		// ------------------------------------------------------------------ IReSekaiPlayer (the shared player code)

		public int ContentId => VirtualLiveId;
		public string ContentTitle => VirtualLiveName;
		/// <summary>The HUD shows the chapter under the title instead.</summary>
		public string Subtitle => string.Empty;
		/// <summary>The game's FrontView is the bridge that hands its fades to this.</summary>
		ReSekaiFrontView IReSekaiPlayer.FrontView => vlFrontView;
		public Camera MainCamera => VirtualLiveCameraManager != null ? VirtualLiveCameraManager.Camera : null;
		public RenderTexture RenderTexture => VirtualLiveCameraManager != null ? VirtualLiveCameraManager.VLRenderTexture : null;
		public int CharacterCount => vlResource?.CharacterCount ?? 0;
		public Sekai.Core.CharacterModel GetCharacterAtIndex(int index) => vlResource?.GetCharacterAtIndex(index);
		/// <summary>A show has no other models of a performer (an MV has them in cut-ins).</summary>
		public Sekai.Core.CharacterModel GetShownCharacterAtIndex(int index) => GetCharacterAtIndex(index);

		/// <summary>The live wraps each performer's CharacterModel in a PerformerModel.</summary>
		public int CharacterIndexOf(Component motion)
		{
			var performer = motion.GetComponentInParent<PerformerModel>();
			if (performer == null || performer.Character == null || vlResource == null) return -1;
			for (int i = 0; i < vlResource.CharacterCount; i++)
			{
				if (vlResource.GetCharacterAtIndex(i) == performer.Character) return i;
			}
			return -1;
		}

		public int CurrentChapterIndex => PerformanceManager?.CurrentState?.Index ?? -1;

		/// <summary>A live has no camera of its own next to the free camera.</summary>
		public bool UseOriginalCamera
		{
			get => false;
			set { }
		}

		public bool? AudienceVisible
		{
			get => Avatar != null ? Avatar.AudienceVisible : (bool?)null;
			set
			{
				if (Avatar != null && value.HasValue) Avatar.AudienceVisible = value.Value;
			}
		}

		public override IVLResourceManager VlResource => vlResource;
		public override IStageManager Stage => stage;
		public override long CurrentLiveElapsedTime => Clock != null ? Clock.CurrentTimeMs : 0L;
		public override bool IsExternalClockDriven => true;
		/// <summary>No song audio: rendering video, or playing at a speed the sound driver cannot follow.</summary>
		public override bool IsAudioMutedForRender => IsVideoRendering || !IsNormalSpeed;
		public override Transform CameraRootTransform => freeCamera != null ? freeCamera.AnchorTransform : base.CameraRootTransform;

		public bool IsVideoRendering => recorder != null && recorder.IsRenderingVideo;
		public bool IsRecorderBusy => recorder != null && recorder.IsBusy;
		public bool IsNormalSpeed => Clock == null || Mathf.Approximately(Clock.PlaybackSpeed, 1f);

		protected override void Setup()
		{
			ReSekaiPlayer.Current = this;
			Clock = new ReSekaiClock();
			ReplayTimeline = new ReSekaiReplayTimeline();
			hud = gameObject.AddComponent<ReSekaiPlayerHud>();
			hud.Setup(this);
			resumeAt = VLResume.TakeStart(VirtualLiveId);
			if (BootData == null)
			{
				Fail("没有选择演出，请返回列表重新进入。", null);
				return;
			}
			StartCoroutine(LoadRoutine());
		}

		protected override void OnLoad()
		{
		}

		private IEnumerator LoadRoutine()
		{
			var steps = new (string label, Action run)[]
			{
				("准备场景", LoadScene),
				("加载角色与特效", () => { vlResource.Load(); vlResource.InstanceMusicVideoModel(); }),
				("加载舞台", () => stage.Load()),
				("加载观众", () => { Avatar.Load(); stage.Reset(); RegisterMusicVideoModels(); }),
				("加载演出数据", () => PerformanceManager.Load()),
				("进入演出", FinishLoad)
			};
			for (int i = 0; i < steps.Length; i++)
			{
				LoadingText = steps[i].label;
				LoadingProgress = (float)i / steps.Length;
				// Two frames so the text is on screen before the main thread is busy.
				yield return null;
				yield return null;
				if (Phase != ReSekaiPlayerPhase.Loading) yield break;
				try
				{
					steps[i].run();
				}
				catch (Exception ex)
				{
					Fail($"{steps[i].label}失败", ex);
					yield break;
				}
			}
			LoadingProgress = 1f;
			Phase = ReSekaiPlayerPhase.Ready;
		}

		private void LoadScene()
		{
			global::Sekai.WaterEyePresetLoader.LoadPresetTable();

			vlResource = new VLResourceManager();
			vlResource.Setup(this, transform);

			stage = new StageManager();
			stage.Setup(this, transform);

			Avatar = new AvatarManager();
			Avatar.Setup(this, transform);

			LockOnModule = new LockOnModule();
			LockOnModule.AppendCameraOutCheckJointSettingList = null;

			var camPrefab = Resources.Load<GameObject>("Core/VirtualLive/Prefab/VirtualLiveCamera");
			VirtualLiveCameraManager = CP.GameObjectUtility.Instantiate(camPrefab, transform).GetComponent<VirtualLiveCameraManager>();
			VirtualLiveCameraManager.Setup(this, global::Sekai.VLQuality.High);
			VirtualLiveCameraManager.FreeCameraOverride = true;

			vlFrontView = gameObject.AddComponent<ReSekaiFrontView>();
			vlFrontView.InitializeDisplay(VirtualLiveCameraManager.VLRenderTexture);
			frontViewBridge = gameObject.AddComponent<VLFrontViewBridge>();
			frontViewBridge.View = vlFrontView;
			frontViewBridge.Setup(this);
			FrontView = frontViewBridge;

			freeCamera = gameObject.AddComponent<ReSekaiFreeCamera>();
			freeCamera.Setup(this, transform, VirtualLiveCameraManager.Camera);
			freeCamera.IsOverUi = hud.IsOverUi;

			recorder = gameObject.AddComponent<ReSekaiOfflineRecorder>();
			recorder.Setup(this);
			Screenshot = gameObject.AddComponent<ReSekaiScreenshot>();
			Screenshot.Setup(this);

			if (ReSekaiVR.Supported) gameObject.AddComponent<ReSekaiVR>().Setup(this);

			PerformanceManager = new LivePerformanceManager();
			PerformanceManager.Setup(this);

			SekaiCharacterReflectionOffSettings.Clear();
		}

		private void RegisterMusicVideoModels()
		{
			vlResource.RegisterMusicVideoCameraModel(VirtualLiveCameraManager.Camera, stage.SubCamera);
			vlResource.RegisterMusicVideoCharacterModel(vlResource);
			vlResource.RegisterMusicVideoLightModel(stage);
		}

		/// <summary>One chapter per setlist state: countdown, songs, MCs, voice messages, the end.</summary>
		private List<ReSekaiReplayTimeline.ChapterInfo> BuildChapters()
		{
			var chapters = new List<ReSekaiReplayTimeline.ChapterInfo>();
			LivePerformanceManager perfManager = PerformanceManager;
			if (perfManager?.States == null) return chapters;
			var states = perfManager.States;
			var mdm = CP.SingletonMonoBehaviour<global::Sekai.MasterDataManager>.Instance;

			int mcNum = 0;
			int songNum = 0;
			for (int i = 0; i < states.Length; i++)
			{
				var st = states[i];
				long startMs = perfManager.GetStateStartTimeMs(i);
				long endMs = startMs + st.Duration;
				string label;
				bool isAux = false;

				if (st is WaitState)
				{
					label = "开场倒计时";
					isAux = true;
				}
				else if (st is FinalState)
				{
					label = "散场";
					isAux = true;
				}
				else if (st is LiveState ls)
				{
					songNum++;
					string title = $"歌曲 {songNum}";
					if (ls.LiveData?.Vocal != null)
					{
						var mAll = mdm?.GetMasterMusicAll(ls.LiveData.Vocal.musicId);
						if (mAll?.music != null && !string.IsNullOrEmpty(mAll.music.title))
							title = mAll.music.title;
					}
					label = title;
				}
				else if (st is VirtualMessageState)
				{
					label = "语音留言";
				}
				else if (st is MCTimelineStateBase)
				{
					mcNum++;
					label = $"MC {mcNum}";
				}
				else if (st is MCState)
				{
					mcNum++;
					label = $"MC {mcNum}";
				}
				else
				{
					label = $"第 {i + 1} 段";
				}

				chapters.Add(new ReSekaiReplayTimeline.ChapterInfo
				{
					stateIndex = i,
					label = label,
					startMs = startMs,
					endMs = endMs,
					isWaitOrFinal = isAux
				});
			}
			return chapters;
		}

		private void FinishLoad()
		{
			PerformanceManager.OnFinishLive = OnPlaybackFinished;
			PerformanceManager.OnErrorLive = () => ReportProblem("切换章节时出错，可用滑条或章节列表跳到别处。", null);
			LockOnModule.GlobalSpotLight = stage.GlobalSpotLight;

			ReplayTimeline.SetChapters(BuildChapters());
			long startMs = ReplayTimeline.GetFirstMainContentStartMs();
			Clock.SetRange(startMs, ReplayTimeline.GetLastMainContentEndMs());
			// 继续观看 on the start page: the position the live was left at, if it still lies inside the show.
			long from = VLResume.IsInside(resumeAt, Clock.StartMs, Clock.EndMs) ? resumeAt : Clock.StartMs;
			Clock.Reset(from);
			Clock.AcquireEngineTime();
			ReSekaiAudio.Apply();

			string note = null;
			if (VirtualLiveId > 0)
			{
				try
				{
					if (ReplayTimeline.LoadFromDisk(VirtualLiveId))
					{
						note = $"已读取 {ReplayTimeline.Keyframes.Count} 个镜头关键帧";
					}
				}
				catch (Exception ex)
				{
					ReportProblem("关键帧文件损坏，已忽略。", ex);
				}
			}
			ApplyQuality(ReSekaiRenderQuality.Preview);
			if (from != Clock.StartMs)
			{
				try
				{
					PerformanceManager.ForceSeekToGlobalTimeMs(from);
					string resumed = $"已从 {VLResume.FormatOffset(from - Clock.StartMs)} 继续播放";
					note = note == null ? resumed : resumed + "，" + note;
				}
				catch (Exception ex)
				{
					// The saved position is no good: start from the top as a normal start does, and forget it.
					Debug.LogException(ex);
					VLResume.Forget(VirtualLiveId, true);
					from = Clock.StartMs;
					Clock.SetTimeMs(from);
					note = "无法从上次的位置继续，已从头开始";
				}
			}
			if (from == Clock.StartMs) PerformanceManager.ForceSeekToGlobalTimeMs(from);
			watchedMs = storedMs = from;
			resumable = true;
			nextResumeSave = Time.unscaledTime + VLResume.SaveEverySec;
			if (note != null) hud.Toast(note, from != Clock.StartMs ? 5f : 3f);
			FrameMessageSpeaker();
		}

		/// <summary>
		/// Remembers where this live was left (or forgets it near either end), so the start page can offer 继续观看.
		/// <paramref name="flush"/> writes the preferences to disk too (leaving, pausing, the app going away).
		/// </summary>
		private void StoreResume(bool flush)
		{
			if (!resumable || VirtualLiveId <= 0 || watchedMs < 0L) return;
			if (VLResume.IsInside(watchedMs, Clock.StartMs, Clock.EndMs))
			{
				VLResume.Save(VirtualLiveId, watchedMs, watchedMs - Clock.StartMs, ChapterLabelAt(watchedMs));
			}
			else
			{
				VLResume.Forget(VirtualLiveId, false);
			}
			storedMs = watchedMs;
			if (flush) PlayerPrefs.Save();
		}

		private string ChapterLabelAt(long timeMs)
		{
			string label = string.Empty;
			foreach (ReSekaiReplayTimeline.ChapterInfo chapter in ReplayTimeline.Chapters)
			{
				if (timeMs >= chapter.startMs) label = chapter.label;
			}
			return label;
		}

		/// <summary>Follows the watched position; written to disk now and then, in case the app does not leave cleanly.</summary>
		private void TrackResume()
		{
			if (!resumable || Clock.IsFixedStep || IsRecorderBusy) return;
			watchedMs = Clock.CurrentTimeMs;
			if (Time.unscaledTime < nextResumeSave) return;
			nextResumeSave = Time.unscaledTime + VLResume.SaveEverySec;
			if (Math.Abs(watchedMs - storedMs) >= 1000L) StoreResume(true);
		}

		/// <summary>A voice message has one performer standing close to the viewer, outside the default stage view.</summary>
		private void FrameMessageSpeaker()
		{
			if (!(PerformanceManager.CurrentState is VirtualMessageState) || vlResource.CharacterCount == 0) return;
			CharacterModel speaker = vlResource.GetCharacterAtIndex(0);
			if (speaker == null || speaker.HeadJoint == null) return;
			Vector3 head = speaker.HeadJoint.transform.position;
			freeCamera.ApplyPreset(head + speaker.transform.forward * 2.6f + Vector3.up * 0.1f, head + Vector3.down * 0.25f, 40f);
		}

		/// <summary>The step that failed and what went wrong in plain words; the exception itself goes to the log and <see cref="FailureDetail"/>.</summary>
		private void Fail(string message, Exception ex)
		{
			if (ex != null) Debug.LogException(ex);
			FailureText = ex != null ? $"{message}：{ReSekaiErrors.Describe(ex)}" : message;
			FailureDetail = ex != null ? $"{ex.GetType().Name}: {ex.Message}" : string.Empty;
			Phase = ReSekaiPlayerPhase.Failed;
		}

		/// <summary>
		/// 重试 on the failure panel: back to the start page, which downloads, prepares and enters the same live again
		/// (with the same audience choice and, if it was continued, from the same position).
		/// </summary>
		public void Retry()
		{
			if (!CanRetry) return;
			VLResume.RequestRetry(VirtualLiveId, BootData.IncludeAudienceAvatars, resumeAt);
			ReturnToDashboard();
		}

		private void ReportProblem(string message, Exception ex)
		{
			if (ex != null) Debug.LogException(ex);
			hud.Toast(message, 6f);
		}

		private void Update()
		{
			if (Phase != ReSekaiPlayerPhase.Ready) return;
			hud.HandleKeyboard();
			hud.HandleGamepad();
			// The keys can leave the live (Escape; the pad's B, then A on 退出演出，返回列表？): Release has unloaded the
			// performance, the stage and the camera manager and handed engine time back, so the rest of this frame must touch
			// none of them. Going on would tick the unloaded PerformanceManager, and ApplyEngineTime would set timeScale 0
			// again for a paused live, which in SekaiMV kept the scene change from running on (grey screen, 2026-12-13).
			if (Phase != ReSekaiPlayerPhase.Ready) return;
			ApplyDisplayResolution();

			if (Clock.IsFixedStep)
			{
				recorder.PrepareSimulationStep();
			}
			else
			{
				Clock.Advance();
				FollowAudio();
			}

			LockOnModule?.Update();
			if (!Clock.IsPaused || Clock.IsMoving)
			{
				try
				{
					PerformanceManager.OnUpdate();
				}
				catch (Exception ex)
				{
					recorder.Abort("演出数据出错：" + ex.Message);
					SetPaused(true);
					ReportProblem("演出数据出错，已暂停。", ex);
				}
			}
			if (!Clock.IsPaused && !Clock.IsFixedStep && Clock.IsAtEnd)
			{
				OnPlaybackFinished();
			}
			ApplyReplayCamera();
			Clock.ApplyEngineTime();
			// A live has only the free camera, so "follow the camera" always places the speakers at the stage.
			ReSekaiSpatialAudio.Follow(MainCamera, true, freeCamera != null && freeCamera.Mirrored);
			TrackResume();
		}

		/// <summary>The original reads the song position from the sound driver; pull the clock gently towards it.</summary>
		private void FollowAudio()
		{
			if (Clock.IsPaused || IsAudioMutedForRender || Time.deltaTime <= 0f) return;
			if (!PerformanceManager.TryGetAudioDriftSec(out double drift)) return;
			double size = Math.Abs(drift);
			if (size < AudioIgnoreThresholdSec) return;
			if (size > AudioRestartThresholdSec)
			{
				// Too far apart to bend the clock (long hitch): put the song where the picture is.
				if (Time.unscaledTime >= nextAudioRestartTime)
				{
					nextAudioRestartTime = Time.unscaledTime + AudioRestartCooldownSec;
					PerformanceManager.RestartSongAudio();
				}
				return;
			}
			double limit = Time.deltaTime * 0.25;
			Clock.Nudge(Math.Max(-limit, Math.Min(limit, drift * 0.1)));
		}

		/// <summary>
		/// Playing or recording, the path drives the camera every frame. Paused, it places the camera only when the time
		/// or the keyframes change and leaves it free in between, so a shot can be adjusted and recorded with K (as in MMD).
		/// </summary>
		private void ApplyReplayCamera()
		{
			bool usePath = ReplayTimeline.PathPlaybackEnabled && ReplayTimeline.Keyframes.Count >= 1;
			bool adjustable = Clock.IsPaused && !IsRecorderBusy;
			freeCamera.DrivenByReplayPath = usePath && !adjustable;
			if (!usePath)
			{
				pathAppliedMs = long.MinValue;
				return;
			}
			long now = Clock.CurrentTimeMs;
			if (adjustable && now == pathAppliedMs && ReplayTimeline.Revision == pathAppliedRevision) return;
			pathAppliedMs = now;
			pathAppliedRevision = ReplayTimeline.Revision;
			if (ReplayTimeline.Evaluate(Clock.CurrentTimeSec * 1000.0, out Vector3 pos, out Quaternion rot, out float fov, out float roll, out int lockOnIdx))
			{
				freeCamera.SetPoseImmediate(pos, rot, fov, roll, lockOnIdx);
				if (lockOnIdx >= 0)
				{
					freeCamera.UpdateLockOnAim();
					freeCamera.ApplyToCamera();
				}
			}
		}

		/// <summary>The paused camera was moved away from the path and the change is not a keyframe yet.</summary>
		public bool IsCameraOffPath
		{
			get
			{
				if (!ReplayTimeline.PathPlaybackEnabled || !Clock.IsPaused || ReplayTimeline.Keyframes.Count == 0) return false;
				if (!ReplayTimeline.Evaluate(Clock.CurrentTimeSec * 1000.0, out Vector3 pos, out Quaternion rot, out float fov, out float roll, out int lockOnIdx)) return false;
				if (lockOnIdx != freeCamera.LockOnCharacterIndex) return true;
				if ((pos - freeCamera.Position).sqrMagnitude > 1e-4f || Mathf.Abs(fov - freeCamera.FieldOfView) > 0.05f || Mathf.Abs(roll - freeCamera.Roll) > 0.05f) return true;
				return lockOnIdx < 0 && Quaternion.Angle(Quaternion.Euler(rot.eulerAngles.x, rot.eulerAngles.y, roll), freeCamera.CurrentRotation) > 0.1f;
			}
		}

		// ------------------------------------------------------------------ transport

		public void TogglePause()
		{
			if (Phase != ReSekaiPlayerPhase.Ready || IsRecorderBusy) return;
			if (Clock.IsPaused && Clock.IsAtEnd)
			{
				Seek(Clock.StartMs);
			}
			SetPaused(!Clock.IsPaused);
		}

		public void SetPaused(bool paused)
		{
			if (Clock.IsPaused == paused) return;
			Clock.IsPaused = paused;
			ReSekaiAudio.SetPaused(paused);
			if (paused && resumable && !IsRecorderBusy && !Clock.IsFixedStep)
			{
				watchedMs = Clock.CurrentTimeMs;
				StoreResume(true);
			}
			if (!paused && songAudioStale)
			{
				songAudioStale = false;
				PerformanceManager.RestartSongAudio();
			}
			Clock.ApplyEngineTime();
		}

		public void SetSpeed(float speed)
		{
			if (Mathf.Approximately(Clock.PlaybackSpeed, speed)) return;
			Clock.PlaybackSpeed = speed;
			RefreshAudioMute();
			// Also silences the song when leaving normal speed.
			if (!Clock.IsPaused) PerformanceManager.RestartSongAudio();
			else songAudioStale = true;
			Clock.ApplyEngineTime();
		}

		public void RefreshAudioMute()
		{
			ReSekaiAudio.SetMuted(IsAudioMutedForRender);
		}

		public void Seek(long targetMs)
		{
			if (Phase != ReSekaiPlayerPhase.Ready || IsRecorderBusy) return;
			SeekInternal(targetMs, restartAudio: !Clock.IsPaused);
		}

		/// <summary>Preview while the slider is held. Only moves inside the running song; everything else waits for release.</summary>
		public void ScrubPreview(long targetMs)
		{
			if (Phase != ReSekaiPlayerPhase.Ready || IsRecorderBusy) return;
			if (Time.unscaledTime - lastScrubTime < LiveScrubIntervalMs / 1000f) return;
			if (!PerformanceManager.IsSameLiveState(targetMs)) return;
			lastScrubTime = Time.unscaledTime;
			SeekInternal(targetMs, restartAudio: false);
		}

		public bool SeekInternal(long targetMs, bool restartAudio)
		{
			Clock.ClearPendingSteps();
			Clock.SetTimeMs(targetMs);
			try
			{
				PerformanceManager.ForceSeekToGlobalTimeMs(Clock.CurrentTimeMs, restartAudio && !IsAudioMutedForRender);
			}
			catch (Exception ex)
			{
				SetPaused(true);
				ReportProblem("跳转失败：" + ex.Message, ex);
				return false;
			}
			songAudioStale = !restartAudio;
			nextAudioRestartTime = Time.unscaledTime + 1f;
			if (Clock.IsPaused) Clock.RequestSettle();
			ApplyReplayCamera();
			return true;
		}

		public void StepFrame(int direction)
		{
			if (Phase != ReSekaiPlayerPhase.Ready || IsRecorderBusy) return;
			SetPaused(true);
			if (direction > 0)
			{
				// One real simulation step: cloth, tweens and performer motion move along.
				songAudioStale = true;
				Clock.RequestStep();
			}
			else
			{
				SeekInternal((long)Math.Round((Clock.CurrentTimeSec - ReSekaiClock.SimulationStepSec) * 1000.0), restartAudio: false);
			}
		}

		public void JumpChapter(int delta)
		{
			var chapters = ReplayTimeline.Chapters;
			if (chapters.Count == 0) return;
			long now = Clock.CurrentTimeMs;
			int current = 0;
			for (int i = 0; i < chapters.Count; i++)
			{
				if (now >= chapters[i].startMs) current = i;
			}
			// Like a music player: "previous" first returns to the start of the current chapter.
			int target = delta < 0 && now - chapters[current].startMs > 3000L ? current : current + delta;
			target = Mathf.Clamp(target, 0, chapters.Count - 1);
			if (chapters[target].isWaitOrFinal) return;
			Seek(chapters[target].startMs);
		}

		private void OnPlaybackFinished()
		{
			if (IsRecorderBusy) return;
			SetPaused(true);
			// Watched to the end: the start page offers no 继续观看 for it.
			if (VirtualLiveId > 0 && resumable) VLResume.Forget(VirtualLiveId, true);
			hud.Toast("演出结束，按播放从头开始。");
		}

		// ------------------------------------------------------------------ camera keyframes

		public ReSekaiReplayTimeline.CameraKeyframe CaptureKeyframe() => CaptureKeyframeAt(Clock.CurrentTimeMs);

		/// <summary>The current camera as the keyframe at this time (a new one, or the pose of the one already there).</summary>
		public ReSekaiReplayTimeline.CameraKeyframe CaptureKeyframeAt(long timeMs)
		{
			if (Phase != ReSekaiPlayerPhase.Ready || IsRecorderBusy) return null;
			bool existed = ReplayTimeline.FindAt(timeMs) != null;
			var kf = ReplayTimeline.AddOrUpdateKeyframe(timeMs, freeCamera.Position, freeCamera.CurrentRotation,
				freeCamera.FieldOfView, freeCamera.Roll, freeCamera.LockOnCharacterIndex);
			SaveKeyframes();
			hud.Toast($"{(existed ? "已更新" : "已添加")}关键帧 {ReSekaiClock.FormatTimeMs(timeMs - Clock.StartMs)}（共 {ReplayTimeline.Keyframes.Count} 个）");
			return kf;
		}

		public void SaveKeyframes()
		{
			if (VirtualLiveId <= 0) return;
			try
			{
				ReplayTimeline.SaveToDisk(VirtualLiveId, VirtualLiveName);
			}
			catch (Exception ex)
			{
				ReportProblem("关键帧保存失败：" + ex.Message, ex);
			}
		}

		// ------------------------------------------------------------------ output size

		/// <summary>0 = follow the window.</summary>
		public int DisplayHeight
		{
			get => PlayerPrefs.GetInt("DISPLAY_HEIGHT", Application.isMobilePlatform ? 720 : 0);
			set
			{
				PlayerPrefs.SetInt("DISPLAY_HEIGHT", value);
				ApplyDisplayResolution();
			}
		}

		/// <summary>The picture size (before supersampling).</summary>
		public Vector2Int CurrentOutputSize
		{
			get
			{
				var rt = VirtualLiveCameraManager != null ? VirtualLiveCameraManager.VLRenderTexture : null;
				if (rt == null) return Vector2Int.zero;
				return requestedResolution.x > 0 ? requestedResolution : new Vector2Int(rt.width, rt.height);
			}
		}

		/// <summary>The size the stage is actually rendered at.</summary>
		public Vector2Int RenderSize
		{
			get
			{
				var rt = VirtualLiveCameraManager != null ? VirtualLiveCameraManager.VLRenderTexture : null;
				return rt != null ? new Vector2Int(rt.width, rt.height) : Vector2Int.zero;
			}
		}

		private ReSekaiQualityProfile activeQuality;

		/// <summary>The picture options in use (a copy of the watching or the rendering profile).</summary>
		public ReSekaiQualityProfile ActiveQuality => activeQuality;

		/// <summary>Switch picture options. While a video renders, the recorder sets the output size itself.</summary>
		public void ApplyQuality(ReSekaiQualityProfile quality)
		{
			activeQuality = quality.Clone();
			// The watching frame rate (the recorder's fixed step paces itself and leaves this alone).
			if (Clock != null && Clock.OwnsEngineTime) Clock.ApplyLivePace();
			// Before the bloom below: EffectiveBloom asks whether the display is in HDR.
			ReSekaiHdrDisplay.Apply(this, activeQuality);
			int msaa = ApplyPicture(activeQuality);
			VirtualLiveCameraManager?.SetRenderFormat(msaa);
			requestedResolution = Vector2Int.zero;
			ApplyDisplayResolution();
		}

		/// <summary>The options that change how the stage is drawn, apart from the size and samples of the target; returns the samples.</summary>
		private int ApplyPicture(ReSekaiQualityProfile quality)
		{
			int msaa = ReSekaiRenderQuality.ApplyGlobal(quality);
			var cameras = VirtualLiveCameraManager;
			if (cameras != null)
			{
				if (cameras.Camera != null) cameras.Camera.allowMSAA = msaa > 1;
				cameras.PostEffect?.SetQuality(quality.smaa, ReSekaiRenderQuality.EffectiveBloom(quality));
			}
			int monitor = Mathf.Clamp(quality.monitor, 0, MonitorSizes.Length - 1);
			// Resizing the screens rebuilds their render textures, so only when it changes (sliders apply every frame).
			if (stage != null && monitor != appliedMonitor)
			{
				appliedMonitor = monitor;
				stage.SetMonitorResolution(MonitorSizes[monitor].x, MonitorSizes[monitor].y);
			}
			return msaa;
		}

		public void BeginStill(ReSekaiQualityProfile quality, RenderTexture target)
		{
			ApplyPicture(quality);
			VirtualLiveCameraManager.SetTarget(target);
		}

		public void EndStill()
		{
			VirtualLiveCameraManager.SetTarget(VirtualLiveCameraManager.VLRenderTexture);
			ApplyPicture(activeQuality);
		}

		/// <summary>Stage screens for ReSekaiPlayerApp.MonitorLabels: low, medium (the game), high, highest.</summary>
		private static readonly Vector2Int[] MonitorSizes =
			{ new Vector2Int(512, 256), new Vector2Int(1024, 512), new Vector2Int(2048, 1024), new Vector2Int(4096, 2048) };
		private int appliedMonitor = -1;

		private void ApplyDisplayResolution()
		{
			if (IsVideoRendering) return;
			int limit = Application.isMobilePlatform ? 1080 : 2160;
			int height = DisplayHeight > 0 ? DisplayHeight : Mathf.Min(Screen.height, limit);
			// Keep the window's shape so nothing is cropped or stretched.
			int width = Mathf.RoundToInt(height * (float)Screen.width / Mathf.Max(1, Screen.height));
			SetOutputSize(width & ~1, height & ~1);
		}

		public void SetOutputSize(int width, int height)
		{
			var wanted = new Vector2Int(width, height);
			if (wanted == requestedResolution || width < 16 || height < 16) return;
			requestedResolution = wanted;
			float scale = activeQuality != null ? ReSekaiRenderQuality.EffectiveScale(activeQuality, width, height) : 1f;
			VirtualLiveCameraManager.SetCustomResolution(Mathf.RoundToInt(width * scale) & ~1, Mathf.RoundToInt(height * scale) & ~1);
			vlFrontView.SetRenderTexture(VirtualLiveCameraManager.VLRenderTexture, wanted, activeQuality);
		}

		// ------------------------------------------------------------------ leaving

		protected override void OnSystemPause(bool pause)
		{
			if (!pause || Phase != ReSekaiPlayerPhase.Ready) return;
			recorder.OnAppSuspended();
			if (!IsRecorderBusy) SetPaused(true);
			// A phone may end the app while it is in the background.
			Guard(() => StoreResume(true));
		}

		private void OnApplicationQuit()
		{
			// Quitting from the player never reaches Release.
			if (Phase == ReSekaiPlayerPhase.Ready) Guard(() => StoreResume(true));
		}

		public void ReturnToDashboard()
		{
			if (Phase == ReSekaiPlayerPhase.Exiting) return;
			PreExit();
			CP.SingletonMonoBehaviour<global::Sekai.SceneManager>.Instance.RequestScene(global::Sekai.SceneManager.Scene.VLBoot);
		}

		protected override void PreExit()
		{
			Phase = ReSekaiPlayerPhase.Exiting;
			Release();
		}

		private void Release()
		{
			if (released) return;
			released = true;
			StopAllCoroutines();
			// Before anything is unloaded: where the live was left, for 继续观看 on the start page.
			Guard(() => StoreResume(true));
			// Each part is independent: one failing must not leave the app muted, frozen or in fixed-step time.
			Guard(() => recorder?.Abort("已退出"));
			Guard(() => Clock.ReleaseEngineTime());
			Guard(ReSekaiHdrDisplay.Stop);
			Guard(ReSekaiSpatialAudio.Rest);
			Guard(ReSekaiAudio.Reset);
			Guard(() => PerformanceManager?.Unload());
			Guard(() => stage?.Unload());
			Guard(() => Avatar?.OnExit());
			Guard(() => { if (VirtualLiveCameraManager != null) VirtualLiveCameraManager.Unload(); });
			Guard(() => vlResource?.Unload());
			Guard(ReSekaiRenderQuality.RestoreGlobal);
			Guard(() => CP.SingletonMonoBehaviour<global::Sekai.SoundManager>.Instance?.StopBGM(0f));
			Guard(() => CP.SingletonMonoBehaviour<global::Sekai.SoundManager>.Instance?.StopVoiceAll(requreCallback: false));
		}

		private static void Guard(Action action)
		{
			try
			{
				action();
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
			}
		}

		private void OnDestroy()
		{
			if (ReSekaiPlayer.Current == (IReSekaiPlayer)this) ReSekaiPlayer.Current = null;
			Guard(() => Clock?.ReleaseEngineTime());
			// Destroyed without PreExit, the display would otherwise stay in HDR with nothing to present.
			Guard(ReSekaiHdrDisplay.Stop);
			Guard(ReSekaiSpatialAudio.Rest);
			Guard(ReSekaiAudio.Reset);
		}

		public override void OnUpdateSettings() { }
	}

	/// <summary>
	/// Where each live was left (one PlayerPrefs entry per live: the time on its timeline, the time into the show and the
	/// chapter), and what the start page hands to the player it starts (statics survive the scene change): the position
	/// to continue from, and a failed load to try again.
	/// </summary>
	internal static class VLResume
	{
		private const string PrefPrefix = "RESUME_LIVE_";
		/// <summary>Closer than this to either end of the show counts as not started or as finished.</summary>
		internal const long EdgeMs = 10000L;
		/// <summary>How often the position is written to disk while watching (leaving and pausing write it at once).</summary>
		internal const float SaveEverySec = 30f;

		internal struct Spot
		{
			/// <summary>On the live's timeline (what the player seeks to).</summary>
			public long TimeMs;
			/// <summary>From the start of the show (what the player's clock shows).</summary>
			public long OffsetMs;
			/// <summary>The chapter: a song title, MC 2, 语音留言; may be empty.</summary>
			public string Chapter;
		}

		/// <summary>A position worth continuing from: inside the show and not within <see cref="EdgeMs"/> of either end.</summary>
		internal static bool IsInside(long timeMs, long startMs, long endMs)
		{
			return timeMs >= 0L && timeMs - startMs >= EdgeMs && endMs - timeMs >= EdgeMs;
		}

		internal static bool TryGet(int liveId, out Spot spot)
		{
			spot = default;
			if (liveId <= 0) return false;
			string text = PlayerPrefs.GetString(PrefPrefix + liveId, string.Empty);
			if (string.IsNullOrEmpty(text)) return false;
			// "time|offset|chapter" (the chapter may contain the separator itself).
			int a = text.IndexOf('|');
			int b = a >= 0 ? text.IndexOf('|', a + 1) : -1;
			if (b < 0) return false;
			if (!long.TryParse(text.Substring(0, a), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out spot.TimeMs)
				|| !long.TryParse(text.Substring(a + 1, b - a - 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out spot.OffsetMs)
				|| spot.TimeMs < 0L || spot.OffsetMs < EdgeMs)
			{
				return false;
			}
			spot.Chapter = text.Substring(b + 1);
			return true;
		}

		internal static void Save(int liveId, long timeMs, long offsetMs, string chapter)
		{
			if (liveId <= 0) return;
			string Inv(long v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
			PlayerPrefs.SetString(PrefPrefix + liveId, Inv(timeMs) + "|" + Inv(offsetMs) + "|" + (chapter ?? string.Empty));
		}

		internal static void Forget(int liveId, bool flush)
		{
			string key = PrefPrefix + liveId;
			if (!PlayerPrefs.HasKey(key)) return;
			PlayerPrefs.DeleteKey(key);
			if (flush) PlayerPrefs.Save();
		}

		/// <summary>12:34, or 1:02:03 past an hour.</summary>
		internal static string FormatOffset(long ms)
		{
			long s = Math.Max(0L, ms) / 1000L;
			return s >= 3600L ? $"{s / 3600L}:{s / 60L % 60L:00}:{s % 60L:00}" : $"{s / 60L:00}:{s % 60L:00}";
		}

		// ------------------------------------------------------------------ the start page → the player

		private static int startLive;
		private static long startAt = -1L;

		/// <summary>The next player of <paramref name="liveId"/> starts at <paramref name="timeMs"/> (-1: from the top).</summary>
		internal static void SetStart(int liveId, long timeMs)
		{
			startLive = liveId;
			startAt = timeMs;
		}

		/// <summary>Where the player of <paramref name="liveId"/> starts (-1: from the top); once.</summary>
		internal static long TakeStart(int liveId)
		{
			long at = liveId > 0 && startLive == liveId ? startAt : -1L;
			startLive = 0;
			startAt = -1L;
			return at;
		}

		// ------------------------------------------------------------------ 重试 after a failed load

		private static int retryLive;
		private static bool retryAudience;
		private static long retryAt = -1L;

		internal static void RequestRetry(int liveId, bool audience, long timeMs)
		{
			retryLive = liveId;
			retryAudience = audience;
			retryAt = timeMs;
		}

		/// <summary>The live to enter again on the start page; once.</summary>
		internal static bool TakeRetry(out int liveId, out bool audience, out long timeMs)
		{
			liveId = retryLive;
			audience = retryAudience;
			timeMs = retryAt;
			retryLive = 0;
			retryAt = -1L;
			return liveId > 0;
		}
	}
}
