using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReSekai
{
	/// <summary>
	/// Aids for learning the dance: a mirrored picture, an A-B loop with a pause and count-down before each repeat,
	/// section bookmarks, one member alone on the stage, and the MV's camera stickers, the effects and the screen blur left out.
	/// Leaving something out only stops its renderers from drawing (Renderer.forceRenderingOff): the content's own
	/// show/hide state (mesh-off tracks, activations) is never touched, so nothing is out of step when it is shown again.
	/// The loop points and bookmarks are kept per content beside the camera keyframes.
	/// </summary>
	// After the player and the free camera: the loop sees this frame's time, the hiding covers what appeared this frame.
	[DefaultExecutionOrder(31000)]
	public class ReSekaiPractice : MonoBehaviour
	{
		/// <summary>The shortest loop.</summary>
		public const long MinLoopMs = 300L;
		/// <summary>The pauses offered before a repeat, in seconds.</summary>
		public static readonly int[] Gaps = { 0, 1, 2, 3 };
		/// <summary>Playback moves less than this in a frame; a bigger jump past the end of the loop is a seek, not a repeat.</summary>
		private const long MaxFrameAdvanceMs = 400L;
		private const float ScanInterval = 0.25f;

		private const string MirrorPref = "PRACTICE_MIRROR";
		private const string GapPref = "PRACTICE_LOOP_GAP";
		private const string StickersPref = "PRACTICE_STICKERS";
		private const string EffectsPref = "PRACTICE_EFFECTS";
		private const string BlurPref = "PRACTICE_BLUR";
		private const string ResumeCountdownPref = "PRACTICE_RESUME_COUNTDOWN";
		/// <summary>The count-down before playing on from a pause, as the live's after its pause menu.</summary>
		public const int ResumeCountdownSec = 3;

		/// <summary>The screen effects that blur or bend the picture (<see cref="BlurNow"/> bits), for the remote control.</summary>
		public static readonly string[] BlurKinds = { "depth_of_field", "soft_focus", "motion_blur", "distortion" };

		[Serializable]
		public class Bookmark
		{
			public long timeMs;
			public string label;
		}

		[Serializable]
		private class PracticeFile
		{
			public int contentId;
			public string contentName;
			public long loopStartMs = -1L;
			public long loopEndMs = -1L;
			public List<Bookmark> bookmarks = new List<Bookmark>();
		}

		private IReSekaiPlayer player;
		private ReSekaiPlayerHud hud;
		private bool loaded;
		private long lastTimeMs = long.MinValue;
		private float countdownUntil = -1f;
		private float countdownLength;
		/// <summary>The count-down is the one before playing on from a pause, not the loop's.</summary>
		private bool countdownResume;
		private ReSekaiCountdown countdownView;

		private readonly HashSet<Renderer> hidden = new HashSet<Renderer>();
		/// <summary>The shadow casting of what is hidden, given back when it is shown again.</summary>
		private readonly Dictionary<Renderer, ShadowCastingMode> castModes = new Dictionary<Renderer, ShadowCastingMode>();
		private readonly HashSet<Renderer> wanted = new HashSet<Renderer>();
		private readonly List<Renderer> scratch = new List<Renderer>();
		private float nextScan;
		private bool rescan = true;
		private bool hasStickers;
		/// <summary>The volumes the content's post effects (PostEffectV2) write every frame.</summary>
		private readonly List<VolumeProfile> postProfiles = new List<VolumeProfile>();

		public List<Bookmark> Bookmarks { get; } = new List<Bookmark>();

		/// <summary>-1 when not set.</summary>
		public long LoopStartMs { get; private set; } = -1L;
		public long LoopEndMs { get; private set; } = -1L;
		public bool LoopEnabled { get; private set; }

		/// <summary>Both ends set and switched on.</summary>
		public bool LoopActive => LoopEnabled && HasLoopRange;
		public bool HasLoopRange => LoopStartMs >= 0L && LoopEndMs > LoopStartMs;

		/// <summary>The member practised (0-based), -1 for nobody; <see cref="Solo"/> leaves the others out.</summary>
		public int Member { get; private set; } = -1;
		public bool Solo { get; private set; }

		/// <summary>Whether the content has camera stickers (SekaiMV's CameraDecoration) to leave out.</summary>
		public bool HasStickers => hasStickers;

		/// <summary>Number of renderers left out right now.</summary>
		public int HiddenCount => hidden.Count;

		/// <summary>Which of <see cref="BlurKinds"/> the content asks for this frame (bits), whether or not they are left out.</summary>
		public int BlurNow { get; private set; }

		public bool CountingDown => countdownUntil > 0f;
		public float CountdownRemaining => CountingDown ? Mathf.Max(0f, countdownUntil - Time.unscaledTime) : 0f;
		public float CountdownLength => countdownLength;
		public bool CountdownIsResume => CountingDown && countdownResume;

		/// <summary>The live's count-down effect while it shows (the HUD lays it over the screen); null: the HUD draws numbers.</summary>
		public ReSekaiCountdown CountdownEffect => countdownView != null && countdownView.Texture != null ? countdownView : null;

		/// <summary>The effect's state in words, for the remote control.</summary>
		public string CountdownDebug => countdownView != null ? countdownView.Describe() : "none";

		public void Setup(IReSekaiPlayer owner, ReSekaiPlayerHud owningHud)
		{
			player = owner;
			hud = owningHud;
			countdownView = gameObject.AddComponent<ReSekaiCountdown>();
		}

		/// <summary>The practice part of a player (it lives beside the HUD on the player's object).</summary>
		public static ReSekaiPractice Of(IReSekaiPlayer p) => p is Component c && c != null ? c.GetComponent<ReSekaiPractice>() : null;

		private bool Ready => player != null && player.Phase == ReSekaiPlayerPhase.Ready;

		// ------------------------------------------------------------------ settings kept between runs

		private int mirror = -1, gap = -1, stickers = -1, effects = -1, blur = -1, resumeCountdown = -1;

		private static bool Pref(ref int cache, string key, bool fallback)
		{
			if (cache < 0) cache = PlayerPrefs.GetInt(key, fallback ? 1 : 0) != 0 ? 1 : 0;
			return cache != 0;
		}

		private static void SetPref(ref int cache, string key, bool value)
		{
			cache = value ? 1 : 0;
			PlayerPrefs.SetInt(key, cache);
		}

		/// <summary>Left and right swapped on screen, as in a dance mirror. Screenshots and recordings stay as they are.</summary>
		public bool Mirror
		{
			get => Pref(ref mirror, MirrorPref, false);
			set
			{
				SetPref(ref mirror, MirrorPref, value);
				ApplyMirror();
			}
		}

		/// <summary>Seconds paused (with a count-down) at the start of the loop before each repeat.</summary>
		public int GapSec
		{
			get
			{
				if (gap < 0) gap = Mathf.Clamp(PlayerPrefs.GetInt(GapPref, 2), 0, 5);
				return gap;
			}
			set
			{
				gap = Mathf.Clamp(value, 0, 5);
				PlayerPrefs.SetInt(GapPref, gap);
			}
		}

		/// <summary>Play after a pause counts down <see cref="ResumeCountdownSec"/> seconds first.</summary>
		public bool ResumeCountdown
		{
			get => Pref(ref resumeCountdown, ResumeCountdownPref, false);
			set => SetPref(ref resumeCountdown, ResumeCountdownPref, value);
		}

		/// <summary>The MV's stickers and frames with its own camera; with the free camera they are always left out.</summary>
		public bool StickersShown
		{
			get => Pref(ref stickers, StickersPref, true);
			set
			{
				SetPref(ref stickers, StickersPref, value);
				rescan = true;
			}
		}

		/// <summary>Particles and lens flares.</summary>
		public bool EffectsShown
		{
			get => Pref(ref effects, EffectsPref, true);
			set
			{
				SetPref(ref effects, EffectsPref, value);
				rescan = true;
			}
		}

		/// <summary>Depth of field, soft focus, motion and radial blur and screen distortion (the content's post effects).</summary>
		public bool BlurShown
		{
			get => Pref(ref blur, BlurPref, true);
			set => SetPref(ref blur, BlurPref, value);
		}

		/// <summary>
		/// The blur is left out: switched off, or with SekaiMV's free camera, where the MV's focus distance and its blurred
		/// cuts belong to shots that are not on screen.
		/// </summary>
		public bool BlurOut => !BlurShown || (ReSekaiPlayerApp.HasOriginalCamera && !player.UseOriginalCamera);

		public void SetMember(int index, bool solo)
		{
			if (index < -1 || index >= Math.Max(0, player.CharacterCount)) index = -1;
			Member = index;
			Solo = solo && index >= 0;
			rescan = true;
		}

		// ------------------------------------------------------------------ loop

		private long FirstMs => player.Clock.StartMs;
		/// <summary>A little before the end, so the content's own end (which pauses) never comes first.</summary>
		private long LastMs => Math.Max(player.Clock.StartMs + MinLoopMs, player.Clock.EndMs - 100L);

		/// <summary>A start after the end clears the end; with an end already set the loop switches on.</summary>
		public void SetLoopStart(long ms)
		{
			ms = Clamp(ms, FirstMs, LastMs - MinLoopMs);
			LoopStartMs = ms;
			if (LoopEndMs >= 0L && LoopEndMs - ms < MinLoopMs)
			{
				LoopEndMs = -1L;
				LoopEnabled = false;
			}
			else if (LoopEndMs >= 0L)
			{
				LoopEnabled = true;
			}
			Save();
		}

		/// <summary>An end before the start clears the start; without a start the loop runs from the beginning. Switches the loop on.</summary>
		public void SetLoopEnd(long ms)
		{
			ms = Clamp(ms, FirstMs + MinLoopMs, LastMs);
			LoopEndMs = ms;
			if (LoopStartMs < 0L || ms - LoopStartMs < MinLoopMs) LoopStartMs = FirstMs;
			LoopEnabled = true;
			Save();
		}

		public void SetLoopRange(long startMs, long endMs, bool save = true)
		{
			startMs = Clamp(startMs, FirstMs, LastMs - MinLoopMs);
			endMs = Clamp(endMs, startMs + MinLoopMs, LastMs);
			LoopStartMs = startMs;
			LoopEndMs = endMs;
			LoopEnabled = true;
			if (save) Save();
		}

		/// <summary>Moves one end while it is dragged, keeping the other in place.</summary>
		public void DragLoopEnd(bool start, long ms)
		{
			if (!HasLoopRange) return;
			if (start) LoopStartMs = Clamp(ms, FirstMs, LoopEndMs - MinLoopMs);
			else LoopEndMs = Clamp(ms, LoopStartMs + MinLoopMs, LastMs);
		}

		public bool SetLoopEnabled(bool on)
		{
			if (on && !HasLoopRange) return false;
			LoopEnabled = on;
			if (!on) EndCountdown();
			return true;
		}

		public void ClearLoop()
		{
			LoopStartMs = LoopEndMs = -1L;
			LoopEnabled = false;
			EndCountdown();
			Save();
		}

		/// <summary>The section from bookmark <paramref name="index"/> to the next one (or the end) as the loop.</summary>
		public void LoopSection(int index)
		{
			if (index < 0 || index >= Bookmarks.Count) return;
			long start = Bookmarks[index].timeMs;
			long end = index + 1 < Bookmarks.Count ? Bookmarks[index + 1].timeMs : LastMs;
			SetLoopRange(start, end);
			player.Seek(LoopStartMs);
		}

		private void CancelCountdown()
		{
			countdownUntil = -1f;
			countdownResume = false;
		}

		/// <summary>
		/// Play pressed while paused, with <see cref="ResumeCountdown"/> on: counts down, then plays. False when playing
		/// should simply go on (switched off, not paused, or already counting: a second press skips the count-down).
		/// </summary>
		public bool TryResumeWithCountdown()
		{
			return ResumeCountdown && StartResumeCountdown();
		}

		/// <summary>Counts down <see cref="ResumeCountdownSec"/> seconds from a pause, then plays. False when not paused or busy.</summary>
		public bool StartResumeCountdown()
		{
			if (!Ready || CountingDown || !player.Clock.IsPaused || player.IsRecorderBusy) return false;
			countdownResume = true;
			countdownLength = ResumeCountdownSec;
			countdownUntil = Time.unscaledTime + ResumeCountdownSec;
			return true;
		}

		/// <summary>The loop went away during its pause: playback goes on from where it waits.</summary>
		private void EndCountdown()
		{
			if (!CountingDown || countdownResume) return;
			CancelCountdown();
			if (Ready && player.Clock.IsPaused && !player.IsRecorderBusy) player.SetPaused(false);
		}

		private void Update()
		{
			UpdatePlayback();
			ShowCountdown();
		}

		/// <summary>The live's numbers for 3, 2 and 1; a longer count-down starts with the HUD's own.</summary>
		private void ShowCountdown()
		{
			if (countdownView == null) return;
			float remaining = CountdownRemaining;
			int digit = CountingDown ? Mathf.Max(1, Mathf.CeilToInt(remaining - 0.001f)) : 0;
			countdownView.Show(digit, digit - remaining);
		}

		private void UpdatePlayback()
		{
			if (!Ready)
			{
				lastTimeMs = long.MinValue;
				CancelCountdown();
				return;
			}
			if (!loaded)
			{
				loaded = true;
				Load();
				if (Mirror) hud.Toast("画面是镜像的（M 切换）");
			}
			ReSekaiClock clock = player.Clock;
			long now = clock.CurrentTimeMs;
			if (CountingDown)
			{
				// Played by hand, recording, or the loop switched off: the count-down is over.
				if (player.IsRecorderBusy || !clock.IsPaused || (!countdownResume && !LoopActive)) CancelCountdown();
				else if (Time.unscaledTime >= countdownUntil)
				{
					CancelCountdown();
					player.SetPaused(false);
				}
				lastTimeMs = now;
				return;
			}
			if (LoopActive && !clock.IsPaused && !clock.IsFixedStep && !player.IsRecorderBusy && lastTimeMs != long.MinValue
				&& lastTimeMs < LoopEndMs && now >= LoopEndMs && now - lastTimeMs <= MaxFrameAdvanceMs)
			{
				Repeat();
				now = player.Clock.CurrentTimeMs;
			}
			lastTimeMs = now;
		}

		/// <summary>Back to the start of the loop; with a gap it waits there, paused, counting down.</summary>
		private void Repeat()
		{
			int gap = GapSec;
			if (gap <= 0)
			{
				player.Seek(LoopStartMs);
				return;
			}
			player.SetPaused(true);
			player.Seek(LoopStartMs);
			countdownResume = false;
			countdownLength = gap;
			countdownUntil = Time.unscaledTime + gap;
		}

		// ------------------------------------------------------------------ bookmarks

		public Bookmark AddBookmark(long ms, string label = null)
		{
			ms = Clamp(ms, FirstMs, player.Clock.EndMs);
			Bookmark existing = Bookmarks.FirstOrDefault(b => Math.Abs(b.timeMs - ms) < 50L);
			if (existing != null)
			{
				if (!string.IsNullOrWhiteSpace(label)) existing.label = CleanLabel(label);
				Save();
				return existing;
			}
			var mark = new Bookmark { timeMs = ms, label = string.IsNullOrWhiteSpace(label) ? NextLabel() : CleanLabel(label) };
			Bookmarks.Add(mark);
			Bookmarks.Sort((x, y) => x.timeMs.CompareTo(y.timeMs));
			Save();
			return mark;
		}

		public void RenameBookmark(int index, string label)
		{
			if (index < 0 || index >= Bookmarks.Count) return;
			string clean = CleanLabel(label);
			if (clean.Length == 0 || clean == Bookmarks[index].label) return;
			Bookmarks[index].label = clean;
			Save();
		}

		public void RemoveBookmark(int index)
		{
			if (index < 0 || index >= Bookmarks.Count) return;
			Bookmarks.RemoveAt(index);
			Save();
		}

		public void ClearBookmarks()
		{
			Bookmarks.Clear();
			Save();
		}

		private string NextLabel()
		{
			for (int n = Bookmarks.Count + 1; ; n++)
			{
				string label = "段落 " + n;
				if (Bookmarks.All(b => b.label != label)) return label;
			}
		}

		public static string CleanLabel(string label)
		{
			string clean = (label ?? string.Empty).Replace('\n', ' ').Replace('\r', ' ').Trim();
			return clean.Length > 24 ? clean.Substring(0, 24) : clean;
		}

		// ------------------------------------------------------------------ file

		private string FilePath => Path.Combine(ReSekaiReplayTimeline.ReplayDirectory, $"{ReSekaiApp.Current.Code.ToLowerInvariant()}_{player.ContentId}_practice.json");

		private void Load()
		{
			if (player.ContentId <= 0) return;
			try
			{
				string path = FilePath;
				if (!File.Exists(path)) return;
				var file = JsonConvert.DeserializeObject<PracticeFile>(File.ReadAllText(path));
				if (file == null) return;
				Bookmarks.Clear();
				if (file.bookmarks != null)
				{
					foreach (Bookmark b in file.bookmarks)
					{
						if (b == null || b.timeMs < FirstMs || b.timeMs > player.Clock.EndMs) continue;
						b.label = CleanLabel(b.label);
						if (b.label.Length == 0) b.label = NextLabel();
						Bookmarks.Add(b);
					}
					Bookmarks.Sort((x, y) => x.timeMs.CompareTo(y.timeMs));
				}
				if (file.loopStartMs >= 0L && file.loopEndMs - file.loopStartMs >= MinLoopMs && file.loopEndMs <= player.Clock.EndMs)
				{
					LoopStartMs = Clamp(file.loopStartMs, FirstMs, LastMs - MinLoopMs);
					LoopEndMs = Clamp(file.loopEndMs, LoopStartMs + MinLoopMs, LastMs);
				}
				// The range comes back, the repeating does not: opening a song never starts in a loop.
				LoopEnabled = false;
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				hud.Toast("练习书签文件损坏，已忽略。", 5f);
			}
		}

		/// <summary>Written through a temp file, as the keyframes are.</summary>
		public void Save()
		{
			if (!Ready || player.ContentId <= 0) return;
			try
			{
				var file = new PracticeFile
				{
					contentId = player.ContentId, contentName = player.ContentTitle ?? string.Empty,
					loopStartMs = HasLoopRange ? LoopStartMs : -1L, loopEndMs = HasLoopRange ? LoopEndMs : -1L, bookmarks = Bookmarks
				};
				string path = FilePath;
				string temp = path + ".tmp";
				File.WriteAllText(temp, JsonConvert.SerializeObject(file, Formatting.Indented));
				if (File.Exists(path)) File.Delete(path);
				File.Move(temp, path);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				hud.Toast("练习书签保存失败：" + ex.Message, 5f);
			}
		}

		// ------------------------------------------------------------------ mirror and hiding

		private void ApplyMirror()
		{
			if (!Ready) return;
			bool mirror = Mirror;
			if (player.FrontView != null) player.FrontView.Mirrored = mirror;
			if (player.FreeCamera != null) player.FreeCamera.Mirrored = mirror;
		}

		private void LateUpdate()
		{
			if (!Ready) return;
			ApplyMirror();
			if (rescan || Time.unscaledTime >= nextScan)
			{
				rescan = false;
				nextScan = Time.unscaledTime + ScanInterval;
				Scan();
			}
			// Kept off every frame, in case something turned one back on.
			foreach (Renderer r in hidden)
			{
				if (r != null && !r.forceRenderingOff) Hide(r);
			}
			ApplyBlur();
		}

		/// <summary>
		/// PostEffectV2 writes its volume in its own LateUpdate, before this one, and the frame is drawn from it afterwards:
		/// zeroing the strengths here leaves the blur out of this frame, and the content's values come back with the next.
		/// </summary>
		private void ApplyBlur()
		{
			bool off = BlurOut;
			int now = 0;
			foreach (VolumeProfile profile in postProfiles)
			{
				if (profile == null) continue;
				if (profile.TryGet(out Sekai.Rendering.Components.SekaiDof dof) && dof.focalLength.value > Mathf.Epsilon)
				{
					now |= 1;
					if (off) dof.focalLength.value = 0f;
				}
				if (profile.TryGet(out Sekai.Rendering.Components.SaturationBlur soft) && soft.alpha.value > 0f)
				{
					now |= 2;
					if (off) soft.alpha.value = 0f;
				}
				if (profile.TryGet(out Sekai.Rendering.Components.DirectionalBlur motion) && motion.blurStrength.value > 0f)
				{
					now |= 4;
					if (off) motion.blurStrength.value = 0f;
				}
				if (profile.TryGet(out Sekai.Rendering.Components.ScreenDistortion distortion) && distortion.IntensityAmount.value > 0f)
				{
					now |= 8;
					if (off) distortion.IntensityAmount.value = 0f;
				}
			}
			BlurNow = now;
		}

		/// <summary>What should be left out now; whatever no longer is gets drawn again.</summary>
		private void Scan()
		{
			if (postProfiles.Count == 0 || postProfiles.Any(x => x == null))
			{
				postProfiles.Clear();
				foreach (Sekai.Core.Graphics.PostEffectV2 post in FindObjectsOfType<Sekai.Core.Graphics.PostEffectV2>())
				{
					if (post.TryGetComponent(out Volume volume) && volume.HasInstantiatedProfile()) postProfiles.Add(volume.profile);
				}
			}
			wanted.Clear();
			if (Solo && Member >= 0)
			{
				for (int i = 0; i < player.CharacterCount; i++)
				{
					if (i == Member) continue;
					foreach (Sekai.Core.CharacterModel ch in player.ModelsOf(i))
					{
						if (ch != null) Collect(ch.gameObject);
					}
				}
			}
			Camera main = player.MainCamera;
			var decorations = main != null ? main.GetComponentsInChildren<Sekai.CameraDecoration>(true) : new Sekai.CameraDecoration[0];
			hasStickers = decorations.Length > 0;
			// With the free camera the stickers, made for the MV's own shots, only get in the way.
			bool stickersOut = !StickersShown || (ReSekaiPlayerApp.HasOriginalCamera && !player.UseOriginalCamera);
			if (stickersOut)
			{
				foreach (var d in decorations) Collect(d.gameObject);
			}
			if (!EffectsShown)
			{
				foreach (ParticleSystemRenderer p in FindObjectsOfType<ParticleSystemRenderer>(true))
				{
					if (countdownView == null || !countdownView.Owns(p)) wanted.Add(p);
				}
				foreach (Sekai.Core.MeshFlareParaController f in FindObjectsOfType<Sekai.Core.MeshFlareParaController>(true)) Collect(f.gameObject);
			}
			foreach (Renderer r in hidden)
			{
				if (r != null && !wanted.Contains(r)) Show(r);
			}
			hidden.Clear();
			if (castModes.Count > 0 && castModes.Keys.Any(r => r == null))
			{
				foreach (Renderer gone in castModes.Keys.Where(r => r == null).ToList()) castModes.Remove(gone);
			}
			foreach (Renderer r in wanted)
			{
				if (r != null) hidden.Add(r);
			}
		}

		private void Collect(GameObject root)
		{
			scratch.Clear();
			root.GetComponentsInChildren(true, scratch);
			foreach (Renderer r in scratch) wanted.Add(r);
		}

		/// <summary>Not drawn, and no shadow on the floor either.</summary>
		private void Hide(Renderer r)
		{
			r.forceRenderingOff = true;
			if (r.shadowCastingMode != ShadowCastingMode.Off && !castModes.ContainsKey(r))
			{
				castModes[r] = r.shadowCastingMode;
				r.shadowCastingMode = ShadowCastingMode.Off;
			}
		}

		private void Show(Renderer r)
		{
			r.forceRenderingOff = false;
			if (castModes.TryGetValue(r, out ShadowCastingMode mode))
			{
				r.shadowCastingMode = mode;
				castModes.Remove(r);
			}
		}

		private void RestoreAll()
		{
			foreach (Renderer r in hidden)
			{
				if (r != null) Show(r);
			}
			hidden.Clear();
			castModes.Clear();
		}

		private void OnDisable()
		{
			RestoreAll();
			if (player?.FrontView != null) player.FrontView.Mirrored = false;
			rescan = true;
		}

		/// <summary>Name from the game's character table (e.g. 初音ミク); null when it is not loaded.</summary>
		public static string MemberName(int characterDataId)
		{
			if (characterDataId <= 0) return null;
			try
			{
				Sekai.MasterGameCharacter m = CP.SingletonMonoBehaviour<Sekai.MasterDataManager>.Instance?.GetMasterGameCharacter(characterDataId);
				string name = m != null ? (m.firstName ?? string.Empty) + (m.givenName ?? string.Empty) : string.Empty;
				return name.Length > 0 ? name : null;
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static long Clamp(long v, long min, long max) => v < min ? min : v > max ? max : v;
	}
}
