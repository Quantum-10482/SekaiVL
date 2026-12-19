using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ReSekai
{
	/// <summary>
	/// Experiment: the MV on an HDR display, live. Needs a build that allows HDR output (macOS: -hdrdisplay).
	///
	/// The game renders SDR, in gamma space, and so does all of the interface. With the display in HDR mode the back
	/// buffer is 10-bit PQ (BT.2020): whatever is written there is taken as PQ, so an SDR white would come out at the
	/// display's peak. So while this is on, nothing draws to the screen directly:
	///   1. at the start of the interface pass the frame is redirected into a texture, which first gets the MV picture
	///      (resolved and faded like on screen, alpha 0);
	///   2. the interface (IMGUI: the player's controls, the remote pill) draws over it as always, leaving alpha where
	///      it drew;
	///   3. at the end of the frame that texture goes to the screen through capture.shader's pass 5: highlights
	///      expanded where there is no interface, everything put at the display's SDR white and encoded as PQ.
	/// The pipeline is told to leave the display mode alone (UniversalRenderPipeline.ReSekaiKeepDisplayHdr): it renders
	/// SDR and would switch HDR output off again.
	/// </summary>
	public sealed class ReSekaiHdrDisplay : MonoBehaviour
	{
		private static ReSekaiHdrDisplay instance;

		private IReSekaiPlayer player;
		private int peak = 600;
		private bool wanted;
		private RenderTexture frame;
		private Material present;
		private bool frameDrawn;
		private Coroutine presentLoop;

		/// <summary>Whether this build and this display can do HDR output at all.</summary>
		public static bool Available
		{
			get
			{
				if (!ReSekaiPlayerApp.HasHdr) return false;
				try { return HDROutputSettings.main.available; }
				catch (Exception) { return false; }
			}
		}

		/// <summary>Whether the player has asked for HDR output (the display follows a frame or so later).</summary>
		public static bool Wanted => instance != null && instance.wanted;

		/// <summary>Whether the display is in HDR mode for the player right now.</summary>
		public static bool Active => instance != null && instance.wanted && IsDisplayActive;

		private static bool IsDisplayActive
		{
			get
			{
				try { return HDROutputSettings.main.available && HDROutputSettings.main.active; }
				catch (Exception) { return false; }
			}
		}

		/// <summary>Follows the watching profile: on with <see cref="ReSekaiQualityProfile.hdrDisplay"/> where HDR output exists.</summary>
		public static void Apply(IReSekaiPlayer player, ReSekaiQualityProfile quality)
		{
			bool on = quality != null && quality.hdrDisplay && Available;
			if (!on)
			{
				Stop();
				return;
			}
			if (instance == null)
			{
				var go = new GameObject("ReSekaiHdrDisplay");
				DontDestroyOnLoad(go);
				instance = go.AddComponent<ReSekaiHdrDisplay>();
			}
			instance.player = player;
			instance.peak = ReSekaiRenderQuality.HdrPeakOf(quality);
			if (instance.wanted) return;
			instance.wanted = true;
			UniversalRenderPipeline.ReSekaiKeepDisplayHdr = true;
			try
			{
				HDROutputSettings.main.automaticHDRTonemapping = false;
				HDROutputSettings.main.RequestHDRModeChange(true);
				Debug.Log("[ReSekaiHdrDisplay] asked the display for HDR output");
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiHdrDisplay] HDR output refused: " + ex.Message);
				Stop();
			}
		}

		/// <summary>
		/// A build that allows HDR output also asks for it at launch (PlayerSettings.useHDRDisplay, which Unity needs
		/// before HDROutputSettings is available at all). The app draws SDR everywhere else, so the display is put back
		/// to SDR as early as scripts run; the pipeline does the same on its first frame.
		/// </summary>
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void SdrAtLaunch()
		{
			try
			{
				if (!HDROutputSettings.main.available) return;
				bool active = HDROutputSettings.main.active;
				if (active) HDROutputSettings.main.RequestHDRModeChange(false);
				Debug.Log($"[ReSekaiHdrDisplay] at launch: HDR output available, active {active}" + (active ? " -> asked for SDR" : string.Empty));
			}
			catch (Exception ex)
			{
				Debug.Log("[ReSekaiHdrDisplay] at launch: " + ex.Message);
			}
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void LogAfterLoad()
		{
			if (Available) Debug.Log($"[ReSekaiHdrDisplay] after the first scene: active {IsDisplayActive}");
		}

		/// <summary>Back to SDR output (leaving the MV, the option switched off).</summary>
		public static void Stop()
		{
			if (instance == null || !instance.wanted) return;
			instance.wanted = false;
			instance.player = null;
			try
			{
				if (HDROutputSettings.main.available) HDROutputSettings.main.RequestHDRModeChange(false);
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiHdrDisplay] " + ex.Message);
			}
			UniversalRenderPipeline.ReSekaiKeepDisplayHdr = false;
			Debug.Log("[ReSekaiHdrDisplay] back to SDR output");
		}

		private void OnEnable()
		{
			presentLoop = StartCoroutine(PresentLoop());
		}

		private void OnDisable()
		{
			presentLoop = null;
		}

		private void OnDestroy()
		{
			if (frame != null)
			{
				frame.Release();
				Destroy(frame);
			}
			if (present != null) Destroy(present);
			if (instance == this) instance = null;
		}

		// First of all OnGUI calls: from here on this frame's interface goes into the texture. IMGUI orders scripts by
		// GUI.depth (highest first) and leaves scripts of the same depth in no fixed order: with the default depth the
		// player's controls of a second MV (a new object) were drawn before this, straight to the screen, and covered by
		// the composed frame. Execution order does not decide it.
		private void OnGUI()
		{
			GUI.depth = 100000;
			if (Event.current.type != EventType.Repaint || !wanted || !IsDisplayActive) return;
			int width = Screen.width, height = Screen.height;
			if (width < 16 || height < 16) return;
			if (frame == null || frame.width != width || frame.height != height)
			{
				if (frame != null)
				{
					frame.Release();
					Destroy(frame);
				}
				frame = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { name = "ReSekaiHdrFrame" };
				frame.Create();
			}
			RenderTexture.active = frame;
			GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
			Texture source = player != null ? player.RenderTexture : null;
			Material resolve = ReSekaiRenderQuality.ResolveMaterial;
			if (source != null && resolve != null && source.height > 0)
			{
				// Fitted into the window like the player's own picture, and mirrored like it (the practice mirror flips
				// ReSekaiFrontView's RawImage, which this frame covers). The resolve's box filter is symmetric, so a
				// mirrored source rectangle keeps it exact.
				float aspect = (float)source.width / source.height;
				float w = Mathf.Min(width, height * aspect), h = w / aspect;
				ReSekaiRenderQuality.Configure(resolve, source, Mathf.RoundToInt(w), Mathf.RoundToInt(h), player.FrontView.VisibleFade, 0f, false);
				bool mirrored = player.FrontView != null && player.FrontView.Mirrored;
				Graphics.DrawTexture(new Rect((width - w) * 0.5f, (height - h) * 0.5f, w, h), source,
					mirrored ? new Rect(1f, 0f, -1f, 1f) : new Rect(0f, 0f, 1f, 1f), 0, 0, 0, 0, resolve, 4);
			}
			frameDrawn = true;
		}

		private IEnumerator PresentLoop()
		{
			var endOfFrame = new WaitForEndOfFrame();
			while (true)
			{
				yield return endOfFrame;
				if (!frameDrawn) continue;
				frameDrawn = false;
				RenderTexture.active = null;
				if (frame == null || !IsDisplayActive) continue;
				if (present == null)
				{
					var shader = Resources.Load<Shader>("resekai/capture");
					if (shader == null) continue;
					present = new Material(shader);
				}
				float white = 203f;
				try { white = Mathf.Clamp(HDROutputSettings.main.paperWhiteNits, 80f, 480f); }
				catch (Exception) { }
				// The same expansion as an HDR video: white at the display's SDR level, full white at peak / 203 times that.
				present.SetVector("_VLHdr", new Vector4(white, white * peak / ReSekaiRenderQuality.HdrReferenceWhite, 1f, 0f));
				Graphics.Blit(frame, (RenderTexture)null, present, 5);
			}
		}
	}
}
