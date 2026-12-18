using System.Collections.Generic;
using UnityEngine;

namespace ReSekai
{
	/// <summary>Which typeface a text uses.</summary>
	public enum ReSekaiFont
	{
		/// <summary>
		/// Running text. The face is chosen for the whole string, never per character: the game's Rodin for a string of
		/// Latin letters, digits and signs or one with kana in it (as long as Rodin has every character of it), Source Han
		/// Sans for everything else (all Chinese).
		/// </summary>
		Ui,
		/// <summary>The wordmark and big numbers: Rodin's heavy face.</summary>
		Display,
		/// <summary>JetBrains Mono: paths, addresses, tokens, numbers in columns.</summary>
		Mono,
		/// <summary>
		/// Text from the game's data (a song title, a character's or an artist's name): Rodin whenever it has every
		/// character, so 星乃一歌 looks like 初音ミク beside it; Source Han Sans otherwise.
		/// </summary>
		Game,
		/// <summary>
		/// Always Source Han Sans: a label that stands in a group with Chinese ones ("30 | 60 原版 | 80", the page tabs), so
		/// the group is one design.
		/// </summary>
		Han
	}

	/// <summary>
	/// Shared IMGUI look: physical-size scaling, safe area, fonts, colours, touch-drag scrolling. The drawn controls are
	/// in ReSekaiGuiKit.cs, the start screen the apps share in ReSekaiLauncher.cs.
	/// </summary>
	public static partial class ReSekaiGui
	{
		/// <summary>The interface is drawn on a canvas 810 units tall (1440 × 810 at 16:9); sizes in the GUI code are in those units.</summary>
		private const float ReferenceHeight = 810f;
		private const float MinVirtualHeight = 360f;

		/// <summary>
		/// One set of colours. The apps' own pages, panels, drawers and dialogs use the page palette: <see cref="LightPalette"/>
		/// (lavender-white ground, white panels, navy-violet text, as the game's own menus) or, with 界面颜色 深色,
		/// <see cref="NightPalette"/> (the same design in deep violet grey). What lies on the stage picture or on a slate
		/// header band uses <see cref="SlatePalette"/> (translucent slate, white text). The colour names below (TextColor,
		/// Raised, Hairline…) read the palette in force, so the same drawing code serves all of them; code that draws on
		/// slate wraps itself in <c>using (G.Slate())</c>, and a page panel inside such a stretch in <c>using (G.Light())</c>.
		/// </summary>
		public sealed class Palette
		{
			/// <summary>On slate (white pills, translucent surfaces). Not the deep page palette: that is <see cref="Night"/>.</summary>
			public bool Dark;
			/// <summary>The deep page palette: drawn like the light one (accent fills, white knobs), in its own colours.</summary>
			public bool Night;
			public Color Ground, GroundLow, Panel, Raised, Button, Selected, SwitchOff, Hairline, HairlineStrong, PanelFill;
			public Color Text, TextDim, TextFaint, Key, Warn, Cut, DangerText;
			/// <summary>The edge of a white button or card, the trough of a segmented choice or a bar, a hovered and a pressed plain surface.</summary>
			public Color Edge, Trough, Hover, Press;
			/// <summary>The low hard shadow under a button or panel.</summary>
			public Color Drop;
			/// <summary>A filled notice: warning and danger grounds.</summary>
			public Color WarnFill, DangerFill;
			/// <summary>The empty part of a bar; a white button hovered and pressed; a soft surface pressed and hovered; a raised card hovered and pressed.</summary>
			public Color Track, ButtonHover, ButtonDown, SoftDown, SoftHover, RaisedHover, RaisedDown;
			/// <summary>A header band and its lighter slice; the open tab and the number discs; a page's bottom bar; a jacket's frame on a band.</summary>
			public Color Band, BandLight, TabOn, Foot, Frame;
			/// <summary>What dims a page under a question; the shade of a soft shadow (its alpha is the caller's).</summary>
			public Color Scrim, ShadowTint;
			/// <summary>The ground's faint shapes: the corner at the top left, the deeper one at the bottom right, the band at the right.</summary>
			public Color Corner, CornerDeep, Slice;
		}

		public static readonly Palette LightPalette = new Palette
		{
			Ground = Hex(0xF3F2FA), GroundLow = Hex(0xE7E5F3), Panel = Hex(0xFFFFFF), Raised = Hex(0xF6F5FB), Button = Hex(0xFFFFFF), Selected = Hex(0xECEAF6),
			SwitchOff = Hex(0xCFCDE4), Hairline = new Color(0.47f, 0.455f, 0.667f, 0.17f), HairlineStrong = new Color(0.47f, 0.455f, 0.667f, 0.3f),
			PanelFill = new Color(1f, 1f, 1f, 0.985f),
			Text = Hex(0x444466), TextDim = Hex(0x6C6A8E), TextFaint = Hex(0x8684A6), Key = Hex(0xD99200), Warn = Hex(0xB36B00), Cut = Hex(0xF2506A), DangerText = Hex(0xD63A55),
			Edge = Hex(0xCFCDE4), Trough = Hex(0xF1F0F8), Hover = new Color(0.31f, 0.3f, 0.43f, 0.07f), Press = new Color(0.31f, 0.3f, 0.43f, 0.13f),
			Drop = new Color(0.47f, 0.455f, 0.667f, 0.2f), WarnFill = Hex(0xFFF6E0), DangerFill = Hex(0xFFECEF),
			Track = Hex(0xE2E0EF), ButtonHover = Hex(0xF6F5FB), ButtonDown = Hex(0xECEAF6), SoftDown = Hex(0xECEAF6), SoftHover = Hex(0xE8E6F3),
			RaisedHover = Hex(0xEFEDF7), RaisedDown = Hex(0xE8E6F3),
			Band = Hex(0x55537A), BandLight = Hex(0x66638C), TabOn = Hex(0x4F4D6E), Foot = Hex(0xFAFAFE), Frame = Hex(0xFFFFFF),
			Scrim = new Color(0.165f, 0.16f, 0.25f, 0.5f), ShadowTint = new Color(0.24f, 0.22f, 0.42f, 1f),
			Corner = new Color(1f, 1f, 1f, 0.5f), CornerDeep = new Color(0.84f, 0.83f, 0.94f, 0.5f), Slice = new Color(1f, 1f, 1f, 0.42f)
		};

		/// <summary>
		/// 深紫灰, the page palette of 界面颜色 深色 (chosen 12-18 from the mockup): the light design in deep violet grey, of
		/// one family with the slate of the play bar. Every text tier stands at least 4.5 : 1 on its panel.
		/// </summary>
		public static readonly Palette NightPalette = new Palette
		{
			Night = true,
			Ground = Hex(0x181724), GroundLow = Hex(0x13121E), Panel = Hex(0x2A2943), Raised = Hex(0x343253), Button = Hex(0x3B395E), Selected = Hex(0x3E3C62),
			SwitchOff = Hex(0x55537A), Hairline = new Color(1f, 1f, 1f, 0.09f), HairlineStrong = new Color(1f, 1f, 1f, 0.16f),
			PanelFill = new Color(0.165f, 0.161f, 0.263f, 0.985f),
			Text = Hex(0xECEBF5), TextDim = Hex(0xBDBBD4), TextFaint = Hex(0xA09EBB), Key = Hex(0xFFD24A), Warn = Hex(0xF5C451), Cut = Hex(0xFF5E6C), DangerText = Hex(0xFFA3AC),
			Edge = Hex(0x5F5D8B), Trough = Hex(0x1A1929), Hover = new Color(1f, 1f, 1f, 0.07f), Press = new Color(0f, 0f, 0f, 0.18f),
			Drop = new Color(0f, 0f, 0f, 0.26f), WarnFill = new Color(0.96f, 0.77f, 0.32f, 0.16f), DangerFill = new Color(1f, 0.37f, 0.42f, 0.16f),
			Track = new Color(1f, 1f, 1f, 0.26f), ButtonHover = Hex(0x454369), ButtonDown = Hex(0x333157), SoftDown = Hex(0x141320), SoftHover = Hex(0x232237),
			RaisedHover = Hex(0x3B395E), RaisedDown = Hex(0x2E2C4A),
			Band = Hex(0x454369), BandLight = Hex(0x504E78), TabOn = Hex(0x5B598A), Foot = Hex(0x242339), Frame = new Color(1f, 1f, 1f, 0.34f),
			Scrim = new Color(0.031f, 0.031f, 0.055f, 0.58f), ShadowTint = new Color(0f, 0f, 0f, 1f),
			Corner = new Color(1f, 1f, 1f, 0.022f), CornerDeep = new Color(0.47f, 0.455f, 0.706f, 0.06f), Slice = new Color(1f, 1f, 1f, 0.018f)
		};

		public static readonly Palette SlatePalette = new Palette
		{
			Dark = true,
			Ground = Hex(0x2A2940), GroundLow = Hex(0x232238), Panel = new Color(0.282f, 0.275f, 0.408f, 0.94f), Raised = new Color(1f, 1f, 1f, 0.1f), Button = new Color(1f, 1f, 1f, 0.16f),
			Selected = new Color(1f, 1f, 1f, 0.22f), SwitchOff = new Color(1f, 1f, 1f, 0.3f), Hairline = new Color(1f, 1f, 1f, 0.16f), HairlineStrong = new Color(1f, 1f, 1f, 0.28f),
			PanelFill = new Color(0.282f, 0.275f, 0.408f, 0.94f),
			Text = Hex(0xFFFFFF), TextDim = Hex(0xE2E1EE), TextFaint = Hex(0xC2C0D8), Key = Hex(0xFFD24A), Warn = Hex(0xF5C451), Cut = Hex(0xFF5E6C), DangerText = Hex(0xFFA3AC),
			Edge = new Color(1f, 1f, 1f, 0.5f), Trough = new Color(0f, 0f, 0f, 0.22f), Hover = new Color(1f, 1f, 1f, 0.1f), Press = new Color(1f, 1f, 1f, 0.05f),
			Drop = new Color(0f, 0f, 0f, 0.2f), WarnFill = new Color(0.96f, 0.77f, 0.32f, 0.2f), DangerFill = new Color(1f, 0.37f, 0.42f, 0.22f)
		};

		/// <summary>
		/// The dark palette of the interface before 12-15, kept for what is made as a picture of its own with its own dark
		/// design (SekaiSL's result card): <c>using (G.Dark())</c>.
		/// </summary>
		public static readonly Palette DarkPalette = new Palette
		{
			Dark = true,
			Ground = Hex(0x0B0D12), GroundLow = Hex(0x0B0D12), Panel = Hex(0x11141B), Raised = Hex(0x181C25), Button = Hex(0x212633), Selected = Hex(0x262C3A), SwitchOff = Hex(0x2B3140),
			Hairline = new Color(1f, 1f, 1f, 0.07f), HairlineStrong = new Color(1f, 1f, 1f, 0.12f), PanelFill = new Color(0.067f, 0.078f, 0.106f, 0.97f),
			Text = Hex(0xE9EDF4), TextDim = Hex(0xBAC2CE), TextFaint = Hex(0xA0A8B6), Key = Hex(0xFFD24A), Warn = Hex(0xF5C451), Cut = Hex(0xFF5E6C), DangerText = Hex(0xFF9AA3),
			Edge = new Color(1f, 1f, 1f, 0.3f), Trough = new Color(0.035f, 0.04f, 0.055f, 0.72f), Hover = new Color(1f, 1f, 1f, 0.07f), Press = new Color(1f, 1f, 1f, 0.03f),
			Drop = new Color(0f, 0f, 0f, 0.3f), WarnFill = new Color(0.96f, 0.77f, 0.32f, 0.16f), DangerFill = new Color(1f, 0.37f, 0.42f, 0.16f)
		};

		/// <summary>The slate of header bands, selected tabs and what floats on the stage; and the lighter slice across a band.</summary>
		public static readonly Color SlateColor = Hex(0x55537A);
		public static readonly Color SlateLight = Hex(0x66638C);
		public static readonly Color SlateDeep = Hex(0x4F4D6E);

		private static Palette palette = LightPalette;

		/// <summary>The palette in force.</summary>
		public static Palette Colors => palette;

		/// <summary>True while 界面颜色 puts the pages in 深色 (decided at each <see cref="Begin"/>; see ReSekaiGuiTheme.cs).</summary>
		public static bool Night { get; private set; }

		/// <summary>The palette of the pages, panels and drawers: light or 深紫灰.</summary>
		public static Palette Page => Night ? NightPalette : LightPalette;

		/// <summary>True while the slate palette is in force (white text on slate).</summary>
		public static bool OnSlate => palette.Dark;

		/// <summary>Puts a palette in force until disposed: <c>using (G.Slate()) { … }</c>.</summary>
		public readonly struct PaletteScope : System.IDisposable
		{
			private readonly Palette before;

			internal PaletteScope(Palette next)
			{
				before = palette;
				palette = next;
			}

			public void Dispose() => palette = before;
		}

		/// <summary>White text on slate: the play bar, the title plate, a header band, a message, a tip.</summary>
		public static PaletteScope Slate() => new PaletteScope(SlatePalette);

		/// <summary>The page palette (light or 深紫灰): a page panel drawn from inside a slate stretch.</summary>
		public static PaletteScope Light() => new PaletteScope(Page);

		/// <summary>The dark palette of before 12-15 (see <see cref="DarkPalette"/>).</summary>
		public static PaletteScope Dark() => new PaletteScope(DarkPalette);

		/// <summary>
		/// A colour of the app's own (a difficulty, a unit, a mark) made strong enough to read: as text on white at
		/// <paramref name="ratio"/> : 1 (4.5 for small text, 3 for large or bold), or as a ground for white text at 3 : 1.
		/// Its hue is kept. On slate the colour is returned as it is; on the deep pages it is lightened until it reads on a
		/// panel.
		/// </summary>
		public static Color Readable(Color c, float ratio = 4.5f)
		{
			if (palette.Dark) return c;
			if (palette.Night)
			{
				Color light = Lighten(new Color(c.r, c.g, c.b, 1f), ratio, palette.Panel);
				light.a = c.a;
				return light;
			}
			Color deep = Deepen(new Color(c.r, c.g, c.b, 1f), ratio, 0.85f, 0.45f);
			deep.a = c.a;
			return deep;
		}

		// Surfaces, from the back to the front.
		public static Color Ground => palette.Ground;
		public static Color PanelColor => palette.Panel;
		public static Color Raised => palette.Raised;
		public static Color ButtonColor => palette.Button;
		public static Color SelectedColor => palette.Selected;
		public static Color SwitchOff => palette.SwitchOff;
		public static Color Hairline => palette.Hairline;
		public static Color HairlineStrong => palette.HairlineStrong;
		/// <summary>A panel floating on the stage picture: white, a drawer.</summary>
		public static Color PanelFill => palette.PanelFill;
		/// <summary>A control floating on the stage picture: translucent slate, whatever the palette.</summary>
		public static readonly Color OverlayFill = new Color(0.282f, 0.275f, 0.408f, 0.9f);
		/// <summary>What dims a page under a question or a dialog.</summary>
		public static Color ModalScrim => Page.Scrim;
		/// <summary>The open tab of a row of tabs, a member's number disc: deep slate (a lighter one on the deep pages).</summary>
		public static Color TabOnColor => Page.TabOn;
		/// <summary>A page's bottom bar.</summary>
		public static Color FootColor => Page.Foot;
		/// <summary>The thin frame of a jacket on a header band.</summary>
		public static Color FrameColor => Page.Frame;
		/// <summary>The thin light edge of something slate on the picture.</summary>
		public static readonly Color OverlayEdge = new Color(1f, 1f, 1f, 0.28f);

		public static Color TextColor => palette.Text;
		public static Color TextDim => palette.TextDim;
		public static Color TextFaint => palette.TextFaint;
		/// <summary>Text on the accent colour.</summary>
		public static readonly Color OnAccent = Hex(0xFFFFFF);
		public static Color KeyColor => palette.Key;
		public static Color WarnColor => palette.Warn;
		/// <summary>Danger, and a cut in the camera path.</summary>
		public static Color CutColor => palette.Cut;
		public static Color DangerText => palette.DangerText;

		/// <summary>The running app's colour (ReSekaiApp.Info.Accent).</summary>
		public static Color AccentColor { get; private set; } = Hex(0x39C5BB);
		private static Color AccentHover = Hex(0x55D5CB);
		private static Color AccentPressed = Hex(0x2CA69D);
		/// <summary>The light end of a filled accent surface (its left; the right is <see cref="AccentFill"/>).</summary>
		public static Color AccentLight { get; private set; } = Hex(0x6FD8D0);
		/// <summary>The accent as a ground for white text: the accent itself, deepened where white would not read on it (green, teal).</summary>
		public static Color AccentFill { get; private set; } = Hex(0x39C5BB);
		private static Color accentInkLight = Hex(0x1F8F87), accentInkSlate = Hex(0xCFF3EF), accentInkNight = Hex(0x7FDDD6);
		/// <summary>The accent as a text colour: deepened on white, a light tint of it on slate and on the deep pages.</summary>
		public static Color OutlineText => palette.Dark ? accentInkSlate : palette.Night ? accentInkNight : accentInkLight;
		/// <summary>The same under its clearer name.</summary>
		public static Color AccentInk => OutlineText;

		private static GUISkin skin;
		// The faces text is drawn with. A string is drawn in one face from end to end (see ReSekaiFont).
		private const int FaceHan = 0, FaceHanBold = 1, FaceRodin = 2, FaceRodinBold = 3, FaceMono = 4, FaceLatin = 5, FaceCount = 6;
		private static readonly Font[] faces = new Font[FaceCount];
		/// <summary>The app's own Source Han Sans subsets are loaded (not on the Web page, which brings its font as a bundle).</summary>
		private static bool ownHan;
		/// <summary>The game's Rodin (both weights) and the list of its characters are loaded.</summary>
		private static bool ownRodin;
		/// <summary>One bit per character of the basic plane: Rodin has it (Resources/resekai/rodin-coverage, made from the font's cmap).</summary>
		private static byte[] rodinHas;
		private static readonly Dictionary<int, Vector2> scrollVelocity = new Dictionary<int, Vector2>();

		public static float Scale { get; private set; } = 1f;
		/// <summary>Usable area in GUI units (safe area).</summary>
		public static Rect Area { get; private set; }
		/// <summary>The whole screen in GUI units.</summary>
		public static Rect Full { get; private set; }
		public static Texture2D White => Texture2D.whiteTexture;

		private static Matrix4x4 savedMatrix;
		private static GUISkin savedSkin;

		/// <summary>Relative luminance (WCAG) of an opaque colour given in sRGB.</summary>
		private static float Luminance(Color c)
		{
			float L(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
			return 0.2126f * L(c.r) + 0.7152f * L(c.g) + 0.0722f * L(c.b);
		}

		/// <summary>
		/// The colour made stronger, keeping its hue, until white text stands <paramref name="ratio"/> : 1 against it: first
		/// more saturated (it stays bright: the pastel pink becomes the game's vivid pink), then darker, down to
		/// <paramref name="floor"/> of its brightness (a green or teal would otherwise turn muddy before it gets there).
		/// </summary>
		private static Color Deepen(Color c, float ratio, float saturation = 0.7f, float floor = 0.74f)
		{
			Color.RGBToHSV(c, out float h, out float sat, out float v);
			float least = v * floor;
			for (int i = 0; i < 60 && 1.05f / (Luminance(c) + 0.05f) < ratio; i++)
			{
				if (sat < saturation) sat = Mathf.Min(saturation, sat + 0.02f);
				else if (v > least) v = Mathf.Max(least, v - 0.01f);
				else break;
				c = Color.HSVToRGB(h, sat, v);
			}
			return c;
		}

		/// <summary>
		/// The colour made lighter towards white, keeping its hue, until it stands <paramref name="ratio"/> : 1 against
		/// <paramref name="ground"/> (a dark one).
		/// </summary>
		private static Color Lighten(Color c, float ratio, Color ground)
		{
			float back = Luminance(ground) + 0.05f;
			Color start = c;
			for (int i = 1; i <= 25 && (Luminance(c) + 0.05f) / back < ratio; i++) c = Color.Lerp(start, Color.white, i * 0.04f);
			return c;
		}

		public static Color Hex(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 0xFF);

		/// <summary>The colour at another opacity.</summary>
		public static Color Alpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

		/// <summary>The accent at an opacity: tinted surfaces and rings.</summary>
		public static Color Accent(float a) => new Color(AccentColor.r, AccentColor.g, AccentColor.b, a);

		public static void Begin()
		{
			// Every pass starts on the page palette: a slate stretch cut short (an exception, GUIUtility.ExitGUI) cannot leak
			// into the next.
			Night = ThemeIsNight();
			palette = Page;
			NavBeginPass();
			CheckIme();
			EnsureSkin();
			skin.label.normal.textColor = palette.Text;
			savedMatrix = GUI.matrix;
			savedSkin = GUI.skin;
			GUI.skin = skin;
			Scale = ComputeScale();
			GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
			Full = new Rect(0f, 0f, Screen.width / Scale, Screen.height / Scale);
			Rect safe = Screen.safeArea;
			Area = new Rect(safe.x / Scale, (Screen.height - safe.yMax) / Scale, safe.width / Scale, safe.height / Scale);
		}

		public static void End()
		{
			GUI.matrix = savedMatrix;
			GUI.skin = savedSkin;
		}

		/// <summary>The interface sizes offered on the settings page.</summary>
		public static readonly string[] SizeNames = { "很小", "小", "标准", "大", "很大" };
		private static readonly float[] SizeFactors = { 0.72f, 0.85f, 1f, 1.15f, 1.3f };
		private const string SizePref = "RESEKAI_UI_SIZE5";
		/// <summary>The first card's three sizes (小 / 标准 / 大 = 0..2), now 1..3.</summary>
		private const string OldSizePref = "RESEKAI_UI_SIZE";
		private static int sizeIndex = -1;

		/// <summary>Index into <see cref="SizeNames"/>; applies from the next frame.</summary>
		public static int SizeIndex
		{
			get
			{
				if (sizeIndex < 0)
				{
					int saved = PlayerPrefs.HasKey(SizePref) ? PlayerPrefs.GetInt(SizePref, 2) : PlayerPrefs.GetInt(OldSizePref, 1) + 1;
					saved = ReSekaiShared.Int(ReSekaiShared.UiSize, saved);
					sizeIndex = Mathf.Clamp(saved, 0, SizeFactors.Length - 1);
				}
				return sizeIndex;
			}
			set
			{
				sizeIndex = Mathf.Clamp(value, 0, SizeFactors.Length - 1);
				PlayerPrefs.SetInt(SizePref, sizeIndex);
				PlayerPrefs.Save();
				ReSekaiShared.Follow(ReSekaiShared.UiSize, sizeIndex);
			}
		}

		private static float ComputeScale()
		{
			float scale = Screen.height / ReferenceHeight;
			if (Application.isMobilePlatform && Screen.dpi > 1f)
			{
				// 36 units tall buttons come out at about 5 mm.
				scale = Mathf.Max(scale, Screen.dpi / 180f);
			}
			// A Mac counts points: the interface does not shrink with the window below a readable size.
			scale = Mathf.Max(scale, ReSekaiMac.MinInterfaceScale);
			float factor = SizeFactors[SizeIndex];
			return Mathf.Clamp(scale * factor, 0.75f * factor, Mathf.Max(1f, Screen.height / MinVirtualHeight));
		}

		public static Vector2 ScreenToGui(Vector2 screenPoint)
		{
			return new Vector2(screenPoint.x / Scale, (Screen.height - screenPoint.y) / Scale);
		}

		/// <summary>A flat rectangle; fades with GUI.color like everything else.</summary>
		public static void Fill(Rect rect, Color color)
		{
			if (Event.current.type != EventType.Repaint) return;
			GUI.DrawTexture(rect, White, ScaleMode.StretchToFill, true, 0f, Tint(color), 0f, 0f);
		}

		private static void EnsureSkin()
		{
			if (skin != null && faces[FaceHan] != null) return;
			skin = Object.Instantiate(GUI.skin);
			skin.hideFlags = HideFlags.HideAndDontSave;
			LoadFaces();
			skin.font = faces[FaceHan];

			AccentColor = ReSekaiApp.Current.Accent;
			// White text must read on a filled accent surface: the fill is the accent deepened until white stands 3 : 1
			// against it (large bold text), and accent-coloured text on white the accent deepened to 4.5 : 1.
			AccentFill = Deepen(AccentColor, 3f);
			AccentLight = Color.Lerp(AccentFill, Color.white, 0.3f);
			AccentHover = Color.Lerp(AccentFill, Color.white, 0.14f);
			AccentPressed = Color.Lerp(AccentFill, Color.black, 0.12f);
			accentInkLight = Deepen(AccentColor, 4.5f, 0.85f, 0.5f);
			accentInkSlate = Color.Lerp(AccentColor, Color.white, 0.76f);
			accentInkNight = Color.Lerp(AccentColor, Color.white, 0.35f);

			var label = new GUIStyle(skin.label) { fontSize = TypeSize(14), wordWrap = false, richText = false, alignment = TextAnchor.MiddleLeft };
			label.normal.textColor = LightPalette.Text;
			skin.label = label;
			EnsureKit();
		}

		/// <summary>
		/// The fonts, all carried by the app (the same faces on every system, and their line metrics are known):
		/// Source Han Sans SC Medium and Bold as subsets (Resources/resekai/ReSekaiCJK-*, OFL) for Chinese, the game's own
		/// Rodin DB and EB (Resources/font, in every ReSekai project) for Latin, digits and Japanese, JetBrains Mono. Bold is
		/// always a real heavy face. System fonts are not used: Unity's macOS player only reads /System/Library/Fonts and
		/// /Library/Fonts (no PingFang), and Hiragino Sans GB through a dynamic font sat low in every control and lost
		/// strokes in its heavy face (12-14, 「字不完整 而且UI怎么普遍感觉不居中」). Only if the app's own fonts are missing
		/// does text fall back to the system's, by name, with Unity's synthesised bold.
		/// </summary>
		private static void LoadFaces()
		{
			faces[FaceLatin] = LoadFont("resekai/SpaceGrotesk-Bold");
			faces[FaceMono] = LoadFont("resekai/JetBrainsMono-Medium");
			bool web = ReSekaiWeb.Active;
			Font han = web ? null : Resources.Load<Font>("resekai/ReSekaiCJK-Medium");
			Font hanBold = web ? null : Resources.Load<Font>("resekai/ReSekaiCJK-Bold");
			ownHan = han != null && hanBold != null;
			if (ownHan)
			{
				faces[FaceHan] = han;
				faces[FaceHanBold] = hanBold;
			}
			else
			{
				// The page has no system fonts: its CJK font arrives as a bundle, until then the Latin one stands in.
				faces[FaceHan] = web ? ReSekaiWeb.UiFont ?? faces[FaceLatin] : Font.CreateDynamicFontFromOSFont(SystemFamilies, 15);
				faces[FaceHanBold] = faces[FaceHan];
				if (web && ReSekaiWeb.UiFont == null) ReSekaiWeb.FontLoaded += ResetSkin;
				if (!web) Debug.LogWarning("[ReSekaiGui] the app's own CJK fonts are missing: system fonts, synthesised bold");
			}
			Font rodin = ownHan ? Resources.Load<Font>("font/fot-rodinntlgpro-db") : null;
			Font rodinBold = ownHan ? Resources.Load<Font>("font/fot-rodinntlgpro-eb") : null;
			TextAsset cover = ownHan ? Resources.Load<TextAsset>("resekai/rodin-coverage") : null;
			rodinHas = cover != null ? cover.bytes : null;
			ownRodin = rodin != null && rodinBold != null && rodinHas != null && rodinHas.Length >= 8192;
			faces[FaceRodin] = ownRodin ? rodin : faces[FaceHan];
			faces[FaceRodinBold] = ownRodin ? rodinBold : faces[FaceHanBold];
			if (!fontsLogged)
			{
				fontsLogged = true;
				Debug.Log($"[ReSekaiGui] fonts: Chinese {(ownHan ? "ReSekai CJK Medium/Bold (own)" : web ? "page font" : "system")}, Latin and Japanese {(ownRodin ? "Rodin DB/EB (the game's)" : "as Chinese")}");
			}
		}

		/// <summary>Builds the skin and the cached styles again (the page's font has arrived).</summary>
		private static void ResetSkin()
		{
			ReSekaiWeb.FontLoaded -= ResetSkin;
			if (skin != null) Object.Destroy(skin);
			skin = null;
			faces[FaceHan] = null;
			ResetKitStyles();
		}

		private static bool fontsLogged;

		/// <summary>The system's families asked for by name when the app's own fonts are missing (they never should be).</summary>
		private static readonly string[] SystemFamilies =
		{
			"Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC", "PingFang SC", "Droid Sans Fallback", "sans-serif", "Arial"
		};

		/// <summary>Bold is a face of its own (not Unity's smeared copy of the regular one).</summary>
		public static bool HasBoldFace => ownHan;

		private static bool RodinHas(char c) => c < ' ' || (rodinHas[c >> 3] & (1 << (c & 7))) != 0;

		/// <summary>Kana and the marks only Japanese writes (々 〆 ヶ): what tells a Japanese string from a Chinese one. Not ・ and ー, which Chinese text borrows.</summary>
		private static bool IsJapaneseMark(char c) => (c >= 0x3041 && c <= 0x30FA) || (c >= 0x30FD && c <= 0x30FF) || c == 0x3005 || c == 0x3006;

		private static bool IsIdeograph(char c) => (c >= 0x3400 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF);

		/// <summary>Per string: bit 0 Rodin has every character, bit 1 Rodin as running text (<see cref="ReSekaiFont.Ui"/>).</summary>
		private static readonly Dictionary<string, byte> rodinFor = new Dictionary<string, byte>();

		private static byte RodinUse(string text)
		{
			if (rodinFor.TryGetValue(text, out byte use)) return use;
			bool all = true, japanese = false, ideographs = false;
			for (int i = 0; i < text.Length && all; i++)
			{
				char c = text[i];
				all = RodinHas(c);
				japanese |= IsJapaneseMark(c);
				ideographs |= IsIdeograph(c);
			}
			use = (byte)(!all ? 0 : japanese || !ideographs ? 3 : 1);
			if (rodinFor.Count > 4000) rodinFor.Clear();
			rodinFor[text] = use;
			return use;
		}

		/// <summary>
		/// The face a text is drawn in, decided from the whole string (a word never mixes two designs): see
		/// <see cref="ReSekaiFont"/>. A string cut short by <see cref="Fit"/> keeps the face of the full one.
		/// </summary>
		private static int FaceFor(string text, ReSekaiFont font, bool bold)
		{
			if (font == ReSekaiFont.Mono) return FaceMono;
			// Without Rodin (the Web page, or the fonts are missing) the wordmark and big numbers stay Space Grotesk, as before.
			if (font == ReSekaiFont.Display && !ownRodin) return FaceLatin;
			bool rodin = false;
			if (ownRodin && font != ReSekaiFont.Han && !string.IsNullOrEmpty(text))
			{
				byte use = RodinUse(text);
				rodin = font == ReSekaiFont.Ui ? (use & 2) != 0 : (use & 1) != 0;
			}
			if (font == ReSekaiFont.Display) bold = true;
			return rodin ? (bold ? FaceRodinBold : FaceRodin) : (bold ? FaceHanBold : FaceHan);
		}

		/// <summary>A piece of a longer text (cut by Fit, a line of a paragraph) is drawn in the face of the whole.</summary>
		/// <summary>
		/// The font for the labels of one group (a segmented choice, a row of tabs): the usual choice when every label would
		/// be Rodin, else Source Han Sans for all of them.
		/// </summary>
		public static ReSekaiFont GroupFont(string[] labels)
		{
			if (!ownRodin) return ReSekaiFont.Ui;
			foreach (string label in labels)
			{
				if (!string.IsNullOrEmpty(label) && (RodinUse(label) & 2) == 0) return ReSekaiFont.Han;
			}
			return ReSekaiFont.Ui;
		}

		private static void SameFace(string piece, string whole)
		{
			if (!ownRodin || string.IsNullOrEmpty(piece) || string.IsNullOrEmpty(whole) || ReferenceEquals(piece, whole)) return;
			rodinFor[piece] = RodinUse(whole);
		}

		// Where a face's glyphs sit in the line box Unity lays out, in em (font units / 1000), from the fonts' own tables
		// and from what Unity reports (probe "fontlog", 12-15): Source Han Sans has ascender 1160 and descender 288, so a
		// line is 1.448 em tall with the baseline 1.16 em down; its ideographs fill the em box from 880 above the baseline
		// to 120 below and its capitals are 733 tall. Rodin has ascender 880, descender 120 and a line gap of 1000: one line
		// is laid out 1 em tall (CalcSize), the gap only counts between lines (GUIStyle.lineHeight is 2 em, which is why
		// wrapped text is never Rodin). A label centred by Unity centres the line box, not the glyphs, so each face is
		// moved by the difference (GUIStyle.contentOffset, a fraction of the type size, so it holds at every interface
		// scale), and Rodin's upper and lower anchors are moved to where Source Han's baseline would be. Checked by
		// picture at 1600x900 and 5120x2576 (run/ui2-card-*); tune with probe "sset" + "call …ResetKitStyles".
		/// <summary>Source Han: how far below the middle of its line box the middle of its glyphs is.</summary>
		private static float hanMiddle = 0.056f;
		/// <summary>Rodin, middle anchors: the same (its 1 em line box is the em box: next to nothing).</summary>
		private static float rodinMiddle = -0.005f;
		/// <summary>Rodin, upper anchors: how far its baseline is above where Source Han's would be.</summary>
		private static float rodinUpper = 0.28f;
		/// <summary>Rodin, lower anchors: the same from the bottom of the line box (negative: Rodin's is lower).</summary>
		private static float rodinLower = -0.168f;

		/// <summary>The move (GUI units, down positive) that puts a face's glyphs where the anchor means them to be.</summary>
		private static Vector2 FaceShift(int face, int pixelSize, TextAnchor anchor)
		{
			int row = (int)anchor / 3;   // 0 upper, 1 middle, 2 lower
			float em;
			if (face == FaceRodin || face == FaceRodinBold) em = !ownRodin ? (row == 1 && ownHan ? -hanMiddle : 0f) : row == 0 ? rodinUpper : row == 1 ? -rodinMiddle : rodinLower;
			else if (face == FaceHan || face == FaceHanBold) em = ownHan && row == 1 ? -hanMiddle : 0f;
			else em = 0f;
			return new Vector2(0f, em * pixelSize);
		}

		/// <summary>
		/// The type ramp: the size a text asked for, as drawn. Small sizes grow most so the tiers stay apart and nothing is
		/// below 12 (8 → 12, 11 → 13, 12 → 14, 14 → 16, 18 → 20, 20-23 one more, 24 and up unchanged). Applied where the
		/// styles are made (text, field and caption styles), so measuring and drawing always agree. Mono is not ramped.
		/// </summary>
		public static int TypeSize(int requested)
		{
			if (requested >= 24) return requested;
			if (requested >= 20) return requested + 1;
			return Mathf.Max(12, requested + 2);
		}

		private static Font LoadFont(string resource)
		{
			Font font = Resources.Load<Font>(resource);
			if (font != null) return font;
			Debug.LogWarning("[ReSekaiGui] font missing: " + resource);
			return faces[FaceHan];
		}

		/// <summary>Finger movement (GUI units) before a touch counts as scrolling or as sliding sideways.</summary>
		private const float ScrollSlop = 8f;

		/// <summary>The finger a scroll area has taken: it scrolls that area until lifted, wherever it goes.</summary>
		private static int scrollFinger = -1, scrollOwner;

		/// <summary>A finger that went down inside a scroll area and has not yet moved far enough to say what it is doing.</summary>
		private static int pendingFinger = -1, pendingOwner;
		private static Vector2 pendingStart;

		/// <summary>
		/// Scroll view for touch, with inertia. A finger that goes down inside and first moves up or down scrolls it, and
		/// keeps scrolling it outside the view until lifted (the press under it is let go). One that first moves sideways
		/// is left to a slider or bar under it, and one that went down outside (on the play bar, say) is never taken.
		/// Taps still reach the buttons.
		/// </summary>
		public static Vector2 DragScroll(int id, Rect viewport, Vector2 scroll)
		{
			if (Event.current.type == EventType.Repaint)
			{
				if (Input.touchCount != 1)
				{
					// No finger, or a second one: whatever was held is let go.
					scrollFinger = pendingFinger = -1;
				}
				else
				{
					Touch t = Input.GetTouch(0);
					Vector2 at = ScreenToGui(t.position);
					bool lifted = t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled;
					if (t.phase == TouchPhase.Began && scrollFinger < 0 && viewport.Contains(at))
					{
						pendingFinger = t.fingerId;
						pendingOwner = id;
						pendingStart = at;
						scrollVelocity[id] = Vector2.zero;
					}
					if (pendingFinger == t.fingerId && pendingOwner == id && !lifted)
					{
						Vector2 moved = at - pendingStart;
						if (Mathf.Abs(moved.y) > ScrollSlop && Mathf.Abs(moved.y) > Mathf.Abs(moved.x))
						{
							pendingFinger = -1;
							scrollFinger = t.fingerId;
							scrollOwner = id;
							// The content catches up with the finger, and the button under it is no longer pressed.
							scroll.y -= moved.y;
							GUIUtility.hotControl = 0;
						}
						else if (Mathf.Abs(moved.x) > ScrollSlop)
						{
							pendingFinger = -1;
						}
					}
					else if (scrollFinger == t.fingerId && scrollOwner == id && t.phase == TouchPhase.Moved)
					{
						float delta = t.deltaPosition.y / Scale;
						scroll.y += delta;
						scrollVelocity[id] = new Vector2(0f, delta / Mathf.Max(0.001f, t.deltaTime));
					}
					if (lifted)
					{
						if (scrollFinger == t.fingerId) scrollFinger = -1;
						if (pendingFinger == t.fingerId) pendingFinger = -1;
					}
				}
				bool held = scrollFinger >= 0 && scrollOwner == id;
				if (!held && scrollVelocity.TryGetValue(id, out Vector2 v) && Mathf.Abs(v.y) > 5f)
				{
					scroll.y += v.y * Time.unscaledDeltaTime;
					scrollVelocity[id] = v * Mathf.Exp(-5f * Time.unscaledDeltaTime);
				}
			}
			scroll.y = Mathf.Max(0f, scroll.y);
			return scroll;
		}

		/// <summary>
		/// A vertical scroll area drawn by rectangles: returns the width left for the content (a thin bar takes 12 units
		/// when the content is taller than the view). Coordinates inside start at 0, 0. Close with <see cref="EndScroll"/>.
		/// Not nested, and <paramref name="view"/> is in screen GUI units (not inside a group).
		/// </summary>
		public static float BeginScroll(int id, Rect view, ref Vector2 scroll, float contentHeight)
		{
			bool bar = contentHeight > view.height + 0.5f;
			float width = view.width - (bar ? 12f : 0f);
			scroll = DragScroll(id, view, scroll);
			WheelScroll(id, view, ref scroll);
			NavScrollBegin(id, view, ref scroll);
			scroll.y = Mathf.Clamp(scroll.y, 0f, Mathf.Max(0f, contentHeight - view.height));
			scroll = GUI.BeginScrollView(view, scroll, new Rect(0f, 0f, width, contentHeight), false, false, GUIStyle.none, ThinScrollbar);
			scrollDepth++;
			scrollVisible = new Rect(scroll.x, scroll.y, view.width, view.height);
			return width;
		}

		/// <summary>Screen pixels one line of the mouse wheel scrolls, off macOS.</summary>
		public const float WheelPixelsPerLine = 40f;

		private static readonly Dictionary<int, int> wheelFrames = new Dictionary<int, int>();

		/// <summary>
		/// The mouse wheel over a scroll view, at the same distance on screen whatever the window and interface size (GUI's
		/// own step is in GUI units, so a notch jumped further the bigger the window): <see cref="WheelPixelsPerLine"/>
		/// screen pixels a line; on macOS a line is ten points, so a trackpad moves the content with the fingers. Applied
		/// once a frame (in its first pass); the wheel events over the view are used up here, so the GUI's scroll view does
		/// not scroll them a second time. Kit scroll views do this themselves; call it just before a GUILayout scroll view
		/// with that view's rectangle (in this OnGUI's GUI coordinates) and any id of its own. True when it scrolled.
		/// </summary>
		public static bool WheelScroll(int id, Rect view, ref Vector2 scroll)
		{
			Event e = Event.current;
			bool over = view.Contains(e.mousePosition);
			if (e.type == EventType.ScrollWheel)
			{
				if (over) e.Use();
				return false;
			}
			if (e.type != EventType.Layout) return false;
			Vector2 lines = Input.mouseScrollDelta;
			if (lines == Vector2.zero) return false;
			if (wheelFrames.TryGetValue(id, out int frame) && frame == Time.frameCount) return false;
			// The pointer from the input system: a layout pass's mouse position may be a frame old.
			Vector3 m = Input.mousePosition;
			Vector2 at = GUIUtility.ScreenToGUIPoint(new Vector2(m.x, Screen.height - m.y));
			if (!view.Contains(at)) return false;
			wheelFrames[id] = Time.frameCount;
			float unit = Mathf.Max(0.01f, GUI.matrix.m11);   // screen pixels per GUI unit here
			float pixels = ReSekaiMac.Active ? ReSekaiMacInput.PointsPerLine * ReSekaiMac.PixelsPerPoint() : WheelPixelsPerLine;
			if (lines.y == 0f) return false;
			scroll.y = Mathf.Max(0f, scroll.y - lines.y * pixels / unit);
			return true;
		}

		public static void EndScroll()
		{
			scrollDepth--;
			NavScrollEnd();
			GUI.EndScrollView();
		}
	}
}
