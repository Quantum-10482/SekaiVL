using UnityEngine;

namespace Sekai.VR
{
	// Central runtime settings for the Quest fork: passthrough, background color and the
	// per-category layer visibility driven by LayerPanel. Everything is opt-in via flags so the
	// default (non-VR / flat) rendering path is byte-for-byte the original behaviour.
	public static class VRConfig
	{
		// ---- VR / passthrough ----
		public static bool VREnabled = false;       // master switch: XR rig + stereo
		public static bool Passthrough = false;     // see-through camera background

		// ---- Background (used when Passthrough == false) ----
		public static Color BackgroundColor = new Color(0f, 0f, 0f, 1f);
		// When Passthrough is on the background is fully transparent regardless of the colour.
		public static float BackgroundAlpha = 1f;

		// ---- Layer visibility (default all on) ----
		public static bool ShowStage = true;
		public static bool ShowCharacters = true;
		public static bool ShowEffects = true;
		public static bool ShowLights = true;
		public static bool ShowBackground = true;   // env/skybox meshes; camera clear still applies

		// Background colour presets exposed on the panel.
		public static readonly Color GreenScreen = new Color(0f, 0.8f, 0f, 1f);
		public static readonly Color Black = new Color(0f, 0f, 0f, 1f);
		public static readonly Color White = new Color(1f, 1f, 1f, 1f);

		private const string Pfx = "sekai.vr.";

		public static void Save()
		{
			PlayerPrefs.SetInt(Pfx + "vr", VREnabled ? 1 : 0);
			PlayerPrefs.SetInt(Pfx + "pt", Passthrough ? 1 : 0);
			PlayerPrefs.SetFloat(Pfx + "bgR", BackgroundColor.r);
			PlayerPrefs.SetFloat(Pfx + "bgG", BackgroundColor.g);
			PlayerPrefs.SetFloat(Pfx + "bgB", BackgroundColor.b);
			PlayerPrefs.SetFloat(Pfx + "bgA", BackgroundAlpha);
			PlayerPrefs.SetInt(Pfx + "stage", ShowStage ? 1 : 0);
			PlayerPrefs.SetInt(Pfx + "char", ShowCharacters ? 1 : 0);
			PlayerPrefs.SetInt(Pfx + "fx", ShowEffects ? 1 : 0);
			PlayerPrefs.SetInt(Pfx + "light", ShowLights ? 1 : 0);
			PlayerPrefs.SetInt(Pfx + "bg", ShowBackground ? 1 : 0);
			PlayerPrefs.Save();
		}

		public static void Load()
		{
			VREnabled = PlayerPrefs.GetInt(Pfx + "vr", 0) != 0;
			Passthrough = PlayerPrefs.GetInt(Pfx + "pt", 0) != 0;
			float r = PlayerPrefs.GetFloat(Pfx + "bgR", 0f);
			float g = PlayerPrefs.GetFloat(Pfx + "bgG", 0f);
			float b = PlayerPrefs.GetFloat(Pfx + "bgB", 0f);
			float a = PlayerPrefs.GetFloat(Pfx + "bgA", 1f);
			BackgroundColor = new Color(r, g, b, a);
			BackgroundAlpha = a;
			ShowStage = PlayerPrefs.GetInt(Pfx + "stage", 1) != 0;
			ShowCharacters = PlayerPrefs.GetInt(Pfx + "char", 1) != 0;
			ShowEffects = PlayerPrefs.GetInt(Pfx + "fx", 1) != 0;
			ShowLights = PlayerPrefs.GetInt(Pfx + "light", 1) != 0;
			ShowBackground = PlayerPrefs.GetInt(Pfx + "bg", 1) != 0;
		}

		// Alpha that the live camera should clear with this frame.
		public static float EffectiveClearAlpha
		{
			get { return Passthrough ? 0f : BackgroundAlpha; }
		}

		public static Color EffectiveClearColor
		{
			get
			{
				if (Passthrough) return new Color(0f, 0f, 0f, 0f);
				return new Color(BackgroundColor.r, BackgroundColor.g, BackgroundColor.b, BackgroundAlpha);
			}
		}
	}
}
