using System.Collections.Generic;
using UnityEngine;

namespace ReSekai
{
	public enum ReSekaiPlayerPhase { Loading, Ready, Failed, Exiting }

	/// <summary>
	/// What the shared player code (ReSekai.Player: on-screen controls, camera, keyframes, recorder, remote tools) needs
	/// from an app's player: SekaiVL's virtual live, SekaiMV's MV. What differs between the apps without a player
	/// running is in <c>ReSekaiPlayerApp</c>, a static partial class each app defines (see ReSekaiPlayerApp in the app).
	/// </summary>
	public interface IReSekaiPlayer
	{
		ReSekaiPlayerPhase Phase { get; }
		string LoadingText { get; }
		float LoadingProgress { get; }
		string FailureText { get; }

		ReSekaiClock Clock { get; }
		ReSekaiReplayTimeline ReplayTimeline { get; }
		ReSekaiFreeCamera FreeCamera { get; }
		ReSekaiOfflineRecorder Recorder { get; }
		ReSekaiScreenshot Screenshot { get; }
		ReSekaiFrontView FrontView { get; }

		/// <summary>The virtual live or song: names recordings and keyframe schemes.</summary>
		int ContentId { get; }
		string ContentTitle { get; }
		/// <summary>The line under the title when the app has no chapters (SekaiMV: the vocal version).</summary>
		string Subtitle { get; }

		/// <summary>The camera the picture is rendered with, and what it renders into.</summary>
		Camera MainCamera { get; }
		RenderTexture RenderTexture { get; }

		/// <summary>Performers, numbered from 0 here (from 1 in the UI and the remote tools): one number a person (see IReSekaiCast).</summary>
		int CharacterCount { get; }
		Sekai.Core.CharacterModel GetCharacterAtIndex(int index);
		/// <summary>The same performer as the picture shows them now: in an MV's cut-in the cut-in's own model, else the double on the set in the picture.</summary>
		Sekai.Core.CharacterModel GetShownCharacterAtIndex(int index);
		/// <summary>The performer a lip-sync motion belongs to, or -1.</summary>
		int CharacterIndexOf(Component motion);

		/// <summary>The chapter under the clock (index into the content's states, as ChapterInfo.stateIndex).</summary>
		int CurrentChapterIndex { get; }

		/// <summary>The content's own camera instead of the free camera and keyframes (ReSekaiPlayerApp.HasOriginalCamera).</summary>
		bool UseOriginalCamera { get; set; }
		/// <summary>The audience seats; null when there are none (SekaiMV, or a live entered without them).</summary>
		bool? AudienceVisible { get; set; }

		bool IsVideoRendering { get; }
		bool IsRecorderBusy { get; }
		bool IsNormalSpeed { get; }
		/// <summary>No song audio: rendering video, or playing at a speed the sound driver cannot follow.</summary>
		bool IsAudioMutedForRender { get; }
		/// <summary>The paused camera was moved away from the path and the change is not a keyframe yet.</summary>
		bool IsCameraOffPath { get; }

		void TogglePause();
		void SetPaused(bool paused);
		void SetSpeed(float speed);
		void RefreshAudioMute();
		void Seek(long targetMs);
		void ScrubPreview(long targetMs);
		bool SeekInternal(long targetMs, bool restartAudio);
		void StepFrame(int direction);
		void JumpChapter(int delta);

		ReSekaiReplayTimeline.CameraKeyframe CaptureKeyframe();
		ReSekaiReplayTimeline.CameraKeyframe CaptureKeyframeAt(long timeMs);
		void SaveKeyframes();

		ReSekaiQualityProfile ActiveQuality { get; }
		void ApplyQuality(ReSekaiQualityProfile quality);
		/// <summary>
		/// For one render outside the frame's own (ReSekaiScreenshot): the camera draws into <paramref name="target"/> with
		/// these picture options, at once. The size shown, the frame rate and the HDR display stay as they are. EndStill
		/// follows within the same call and puts everything back.
		/// </summary>
		void BeginStill(ReSekaiQualityProfile quality, RenderTexture target);
		void EndStill();
		/// <summary>0 = follow the window.</summary>
		int DisplayHeight { get; set; }
		/// <summary>The picture size (before supersampling).</summary>
		Vector2Int CurrentOutputSize { get; }
		/// <summary>The size actually rendered.</summary>
		Vector2Int RenderSize { get; }
		void SetOutputSize(int width, int height);

		void ReturnToDashboard();
	}

	/// <summary>
	/// A player where one person can have a second model on another set (SekaiMV). Without it everyone has one model.
	/// </summary>
	public interface IReSekaiCast
	{
		/// <summary>Every model of a performer on the stage, their own first.</summary>
		IReadOnlyList<Sekai.Core.CharacterModel> ModelsOf(int index);
	}

	/// <summary>A player whose performers come in when they are due (SekaiCL) and that knows before who it will be.</summary>
	public interface IReSekaiProgramme
	{
		/// <summary>The character that comes to a place; 0 when that is not known or different ones do during the show.</summary>
		int CharacterDataIdAt(int index);
	}

	/// <summary>
	/// A player whose failed load can be tried again (SekaiVL's live): the HUD's failure panel then offers 重试 as its main
	/// button, with 返回列表 beside it and <see cref="FailureDetail"/> behind 详细信息. A player without it keeps the single
	/// 返回列表.
	/// </summary>
	public interface IReSekaiRetryable
	{
		/// <summary>The exception behind IReSekaiPlayer.FailureText (type and message); empty when there is none.</summary>
		string FailureDetail { get; }
		/// <summary>The failure can be tried again now.</summary>
		bool CanRetry { get; }
		/// <summary>Loads the same content again (leaving the failed player as the app needs).</summary>
		void Retry();
	}

	public static class ReSekaiPlayer
	{
		private static IReSekaiPlayer current;

		/// <summary>The player that runs now; null on the list page and once it is destroyed.</summary>
		public static IReSekaiPlayer Current
		{
			get => current is Object o && o != null ? current : null;
			set => current = value;
		}

		/// <summary>See <see cref="IReSekaiCast.ModelsOf"/>.</summary>
		public static IReadOnlyList<Sekai.Core.CharacterModel> ModelsOf(this IReSekaiPlayer player, int index)
		{
			return player is IReSekaiCast cast ? cast.ModelsOf(index) : new[] { player.GetCharacterAtIndex(index) };
		}

		/// <summary>The performer as the picture shows them, or their own model while it does not.</summary>
		public static Sekai.Core.CharacterModel ModelToFollow(this IReSekaiPlayer player, int index)
		{
			Sekai.Core.CharacterModel shown = player.GetShownCharacterAtIndex(index);
			return shown != null ? shown : player.GetCharacterAtIndex(index);
		}

		/// <summary>Who a number is: whoever has it now, else who it will be (see IReSekaiProgramme); 0 when nobody knows.</summary>
		public static int CharacterDataIdOf(this IReSekaiPlayer player, int index)
		{
			Sekai.Core.CharacterModel model = player.ModelToFollow(index);
			return model != null ? model.CharacterDataId : player is IReSekaiProgramme programme ? programme.CharacterDataIdAt(index) : 0;
		}

		/// <summary>Joins Chinese and Latin words with a space between them, as "退出 MV" but "退出演出".</summary>
		public static string Words(params string[] parts)
		{
			var text = new System.Text.StringBuilder();
			foreach (string part in parts)
			{
				if (string.IsNullOrEmpty(part)) continue;
				if (text.Length > 0 && (IsLatin(text[text.Length - 1]) && IsHan(part[0]) || IsHan(text[text.Length - 1]) && IsLatin(part[0])))
				{
					text.Append(' ');
				}
				text.Append(part);
			}
			return text.ToString();
		}

		private static bool IsLatin(char c) => c < 128 && char.IsLetterOrDigit(c);

		private static bool IsHan(char c) => c >= 0x4E00 && c <= 0x9FFF;
	}
}
