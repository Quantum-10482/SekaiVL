using System.Collections.Generic;
using System.Text;
using CriWare;
using UnityEngine;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// Whole-mix control. The game's own pause only covers the virtual live players, so MC BGM and voices
	/// kept running; here the mixer output itself is paused or muted and nothing has to be restarted.
	/// </summary>
	public static class ReSekaiAudio
	{
		public const string MasterBusName = "MasterOut";
		private const string PrefVolume = "MASTER_VOLUME";

		private static bool paused;
		private static bool muted;
		private static bool holding;
		// Category ids paused by the hold, and the category indexes it lets through.
		private static readonly List<int> held = new List<int>();
		private static readonly List<int> heard = new List<int>();
		private static float volume = -1f;

		public static float Volume
		{
			get
			{
				if (volume < 0f)
				{
					volume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefVolume, 1f));
				}
				return volume;
			}
			set
			{
				float clamped = Mathf.Clamp01(value);
				if (Mathf.Approximately(clamped, Volume)) return;
				volume = clamped;
				PlayerPrefs.SetFloat(PrefVolume, clamped);
				Apply();
			}
		}

		public static bool IsPaused => paused;

		public static void SetPaused(bool value)
		{
			HookAppResume();
			if (paused == value) return;
			paused = value;
			if (holding) ReleaseHold();
			else CriAtomExAsr.PauseOutputVoice(value);
		}

		private static CriAtomServer hookedServer;

		/// <summary>
		/// A phone coming back from the background: CriAtomServer's own resume (CriAtomPlugin.Pause(false)) lets the whole
		/// output play again, the output this pause had stopped, so the song went on under the paused picture. The pause is
		/// put back right after it, in the same call.
		/// </summary>
		private static void HookAppResume()
		{
			CriAtomServer server = CriAtomServer.instance;
			if (server == null || server == hookedServer) return;
			server.onApplicationPausePostProcess += OnAppPause;
			hookedServer = server;
		}

		private static void OnAppPause(bool appPause)
		{
			// A hold keeps the output running on purpose (its other categories are paused on their own).
			if (!appPause && paused && !holding) CriAtomExAsr.PauseOutputVoice(true);
		}

		public static bool IsHolding => holding;

		/// <summary>
		/// While paused, lets one cue be heard: the practice count-down's beep, which the live plays while only its song is
		/// paused. The output pause held the beeps back until the song went on, and then they all sounded at once. Here every
		/// other category of the ACF is paused on its own and the output runs. False (still held) when the cue is not loaded
		/// or has no category.
		/// </summary>
		public static bool HoldAllBut(string cueName)
		{
			if (holding) return true;
			if (!paused || !CueCategories(cueName, heard)) return false;
			int count = CriAtomExAcf.GetNumCategories();
			for (int i = 0; i < count; i++)
			{
				if (heard.Contains(i) || !CriAtomExAcf.GetCategoryInfoByIndex((ushort)i, out CriAtomExAcf.CategoryInfo info)) continue;
				if (CriAtomExCategory.IsPaused((int)info.id)) continue;
				CriAtomExCategory.Pause((int)info.id, true);
				held.Add((int)info.id);
			}
			holding = true;
			CriAtomExAsr.PauseOutputVoice(false);
			return true;
		}

		/// <summary>Ends the hold: back to the plain pause, where what the hold let through is stopped; or, from <see cref="SetPaused"/>, to playing.</summary>
		public static void ReleaseHold()
		{
			if (!holding) return;
			holding = false;
			if (paused)
			{
				foreach (int index in heard)
				{
					if (CriAtomExAcf.GetCategoryInfoByIndex((ushort)index, out CriAtomExAcf.CategoryInfo info)) CriAtomExCategory.Stop((int)info.id);
				}
				CriAtomExAsr.PauseOutputVoice(true);
			}
			foreach (int id in held) CriAtomExCategory.Pause(id, false);
			held.Clear();
			heard.Clear();
		}

		/// <summary>For the remote control's status.</summary>
		public static string DescribeHold()
		{
			if (!holding) return paused ? "paused" : "running";
			var text = new StringBuilder("hold, heard:");
			foreach (int index in heard)
			{
				if (CriAtomExAcf.GetCategoryInfoByIndex((ushort)index, out CriAtomExAcf.CategoryInfo info)) text.Append(' ').Append(info.name);
			}
			return text.Append(", paused ").Append(held.Count).Append(" categories").ToString();
		}

		private static bool CueCategories(string cueName, List<int> into)
		{
			into.Clear();
			if (!CP.SingletonMonoBehaviour<SoundManager>.ExistsInstance
				|| !CP.SingletonMonoBehaviour<SoundManager>.Instance.TryGetCueInfo(cueName, out CP.CRI.CueInfo cue)
				|| cue.AtomExInfo.categories == null)
			{
				return false;
			}
			int count = CriAtomExAcf.GetNumCategories();
			foreach (ushort index in cue.AtomExInfo.categories)
			{
				if (index < count && !into.Contains(index)) into.Add(index);
			}
			return into.Count > 0;
		}

		public static void SetMuted(bool value)
		{
			muted = value;
			Apply();
		}

		public static void Apply()
		{
			// The settings page may change the volume before the sound library has started; the player applies it on start.
			if (!CriAtomPlugin.IsLibraryInitialized()) return;
			CriAtomExAsr.SetBusVolume(MasterBusName, muted ? 0f : Volume);
		}

		/// <summary>Back to the state the rest of the app expects.</summary>
		public static void Reset()
		{
			SetPaused(false);
			SetMuted(false);
		}
	}
}
