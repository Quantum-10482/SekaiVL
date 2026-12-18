using System.Collections.Generic;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// The drawn controls: rounded surfaces, icon buttons, segmented choices, switches, sliders, fields, tags and tooltips.
	/// Everything is drawn by hand so it can be rounded and tinted; GUI.color fades it all together.
	/// </summary>
	public static partial class ReSekaiGui
	{
		/// <summary>
		/// How a button is drawn. On the page palette (pages, panels, drawers: light or 深紫灰) and on the slate one (the play
		/// bar, a header band; see <see cref="Slate"/>) each look has its own surface; the main action is the accent on a
		/// page and a white pill on slate.
		/// </summary>
		public enum Look
		{
			/// <summary>Floating on the stage picture with nothing behind it: translucent slate, white text.</summary>
			Overlay,
			/// <summary>The ordinary button: white with a lavender edge (on slate: a faint light surface).</summary>
			Panel,
			/// <summary>No surface until hovered.</summary>
			Ghost,
			/// <summary>The main action: the accent with white text (on slate: a white pill).</summary>
			Accent,
			/// <summary>A button with an accent ring and accent words: the second action beside a main one, something to notice.</summary>
			Outline,
			Danger,
			/// <summary>A thin outline only: a quiet action next to louder ones.</summary>
			Line,
			/// <summary>The confirming button of a question that deletes something.</summary>
			Destructive,
			/// <summary>A quiet filled surface without an edge (the trough colour).</summary>
			Soft,
			/// <summary>Something open or chosen that is not the main action: a tint of the accent, accent text.</summary>
			Tinted,
			/// <summary>The tab that is open, in a white pill of tabs: slate with white text, on either palette.</summary>
			Selected
		}

		public const string ThinScrollbarName = "cpthinbar";

		// Sizes for the apps' own layouts (GUI units), so controls are alike everywhere and big enough to hit by touch.
		/// <summary>A button or field in a panel or a toolbar.</summary>
		public const float ControlHeight = 40f;
		/// <summary>A main button, a button of a drawer (LButton), a segmented choice of a card.</summary>
		public const float LargeControlHeight = 44f;
		/// <summary>A segmented choice of a drawer or card.</summary>
		public const float SegmentedHeight = 40f;
		/// <summary>The least height of a list row (ListRow).</summary>
		public const float ListRowMinHeight = 48f;
		/// <summary>LSwitchRow.</summary>
		public const float SwitchRowHeight = 56f;
		/// <summary>LSliderRow.</summary>
		public const float SliderRowHeight = 36f;
		/// <summary>The least size anything clickable should offer to a finger.</summary>
		public const float MinHitSize = 40f;

		/// <summary>
		/// A rectangle grown to at least <see cref="MinHitSize"/> each way about its centre: the area to give Click or
		/// Switch for a small control where its neighbours leave room (the kit does not grow controls by itself, so
		/// neighbours never overlap).
		/// </summary>
		public static Rect HitArea(Rect r, float min = MinHitSize)
		{
			float w = Mathf.Max(r.width, min), h = Mathf.Max(r.height, min);
			return new Rect(r.center.x - w / 2f, r.center.y - h / 2f, w, h);
		}

		private static readonly GUIContent tempContent = new GUIContent();
		private static readonly Dictionary<int, GUIStyle> textStyles = new Dictionary<int, GUIStyle>();
		private static readonly Dictionary<int, GUIStyle> fieldStyles = new Dictionary<int, GUIStyle>();
		private static readonly Dictionary<int, Texture2D> cornerTextures = new Dictionary<int, Texture2D>();
		private static readonly Dictionary<string, string> fitted = new Dictionary<string, string>();
		private static readonly Dictionary<string, string> wrapped = new Dictionary<string, string>();
		private static readonly float[] segmentWidths = new float[16];
		private static bool? shaderRounding;
		private static Texture2D fadeDown;
		private static Texture2D fadeUp;
		private static Texture2D fadeRight;
		private static Texture2D fadeLinear;
		private static Texture2D stripeTexture;
		private static Texture2D sliceTexture;
		private static Texture2D cornerTexture;
		private static Texture2D glowTexture;
		private static Texture2D dashTexture;
		private static GUIStyle shadowStyle;
		private static GUIStyle sliderNone;
		private static GUIStyle thumbNone;
		private static GUIStyle cell;
		private static readonly GUIStyle[] joinedCells = new GUIStyle[4];
		private static GUIStyle caption;
		private static GUIStyle notice;
		private static string frameTip;
		private static string shownTip;
		private static float tipSince;
		private static int scrollDepth;
		/// <summary>What shows of the innermost BeginScroll, in its content coordinates.</summary>
		private static Rect scrollVisible;

		public static GUIStyle ThinScrollbar { get; private set; }

		// ------------------------------------------------------------------ setup

		private static void ResetKitStyles()
		{
			textStyles.Clear();
			fieldStyles.Clear();
		}

		/// <summary>Called by EnsureSkin once the skin and its fonts exist.</summary>
		private static void EnsureKit()
		{
			fadeDown = Ramp(1, 64, (x, y) => y);
			fadeUp = Ramp(1, 64, (x, y) => 1f - y);
			fadeRight = Ramp(64, 1, (x, y) => (1f - x) * (1f - x));
			fadeLinear = Ramp(64, 1, (x, y) => 1f - x);
			// The small leaning bar before a section title: a rounded bar sheared by a quarter of its width.
			stripeTexture = Ramp(40, 96, (x, y) =>
			{
				float px = x * 39f, py = y * 95f;
				float u = px - 19.5f - (py - 47.5f) * 0.25f, v = py - 47.5f;
				float dx = Mathf.Abs(u) - 3f, dy = Mathf.Abs(v) - 37f;
				float d = Mathf.Min(Mathf.Max(dx, dy), 0f) + new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude - 8f;
				return Mathf.Clamp01(0.5f - d);
			});
			// The lighter slice across a header band: a leaning stripe from 70 to 82 % of the width.
			sliceTexture = Ramp(1024, 64, (x, y) =>
			{
				float px = x * 1023f, lean = (y - 0.5f) * 46f;
				return Mathf.Clamp01(px - (716f + lean)) * Mathf.Clamp01(840f + lean - px);
			});
			// A right triangle filling the texture below its diagonal, for the faint shapes of the ground.
			cornerTexture = Ramp(512, 512, (x, y) => Mathf.Clamp01((1f - x - y) * 511f + 0.5f));
			glowTexture = Ramp(96, 96, (x, y) =>
			{
				float d = Mathf.Clamp01(Vector2.Distance(new Vector2(x, y), new Vector2(0.5f, 0.5f)) * 2f);
				return (1f - d) * (1f - d);
			});
			// A soft rounded shadow, nine-sliced: 24 texels of falloff around a solid middle.
			Texture2D shadow = Ramp(96, 96, (x, y) =>
			{
				float px = x * 95f, py = y * 95f;
				float dx = Mathf.Max(0f, Mathf.Max(36f - px, px - 59f));
				float dy = Mathf.Max(0f, Mathf.Max(36f - py, py - 59f));
				float d = Mathf.Max(0f, Mathf.Sqrt(dx * dx + dy * dy) - 12f);
				float a = Mathf.Clamp01(1f - d / 24f);
				return a * a;
			});
			shadowStyle = new GUIStyle { border = new RectOffset(40, 40, 40, 40) };
			shadowStyle.normal.background = shadow;

			dashTexture = new Texture2D(8, 1, TextureFormat.RGBA32, false)
			{
				hideFlags = HideFlags.HideAndDontSave,
				wrapMode = TextureWrapMode.Repeat,
				filterMode = FilterMode.Point
			};
			for (int i = 0; i < 8; i++) dashTexture.SetPixel(i, 0, new Color(1f, 1f, 1f, i < 4 ? 1f : 0f));
			dashTexture.Apply();

			sliderNone = new GUIStyle { fixedHeight = 0f };
			thumbNone = new GUIStyle { fixedWidth = 18f, fixedHeight = 22f };
			cell = new GUIStyle { margin = new RectOffset(0, 0, 3, 3) };
			for (int i = 0; i < 4; i++) joinedCells[i] = new GUIStyle { margin = new RectOffset(0, 0, (i & 1) != 0 ? 0 : 3, (i & 2) != 0 ? 0 : 3) };
			caption = new GUIStyle(skin.label)
			{
				fontSize = TypeSize(12), wordWrap = true, richText = false, alignment = TextAnchor.UpperLeft,
				padding = new RectOffset(2, 2, 2, 4), margin = new RectOffset(0, 0, 2, 4), clipping = TextClipping.Overflow
			};
			caption.normal.textColor = LightPalette.TextDim;
			caption.font = faces[FaceHan];
			// A caption on a tinted ground (a warning): the same text style in a rounded box, tinted through GUI.backgroundColor.
			Texture2D box = PillTexture(24, Color.white);
			box.filterMode = FilterMode.Bilinear;
			notice = new GUIStyle(caption) { padding = new RectOffset(12, 12, 8, 10), margin = new RectOffset(0, 0, 4, 6), border = new RectOffset(12, 12, 12, 12) };
			notice.normal.background = box;

			skin.settings.cursorColor = AccentFill;
			skin.settings.selectionColor = Accent(0.35f);

			// A thin rounded scrollbar; GUI finds its thumb and buttons by name in the skin.
			Texture2D pill = PillTexture(6, new Color(0.45f, 0.44f, 0.63f, 0.5f));
			ThinScrollbar = new GUIStyle { name = ThinScrollbarName, fixedWidth = 6f, margin = new RectOffset(6, 0, 0, 0) };
			var thumb = new GUIStyle { name = ThinScrollbarName + "thumb", fixedWidth = 6f, border = new RectOffset(3, 3, 3, 3) };
			thumb.normal.background = pill;
			var up = new GUIStyle { name = ThinScrollbarName + "upbutton", fixedHeight = 0f, fixedWidth = 6f };
			var down = new GUIStyle { name = ThinScrollbarName + "downbutton", fixedHeight = 0f, fixedWidth = 6f };
			var custom = new List<GUIStyle>(skin.customStyles ?? new GUIStyle[0]) { ThinScrollbar, thumb, up, down };
			skin.customStyles = custom.ToArray();
		}

		/// <summary>A white texture whose alpha comes from <paramref name="alpha"/>(x, y), both 0..1 with y up.</summary>
		private static Texture2D Ramp(int width, int height, System.Func<float, float, float> alpha)
		{
			var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
			{
				hideFlags = HideFlags.HideAndDontSave,
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear
			};
			var pixels = new Color32[width * height];
			for (int j = 0; j < height; j++)
			{
				for (int i = 0; i < width; i++)
				{
					float a = alpha(width > 1 ? i / (float)(width - 1) : 0f, height > 1 ? j / (float)(height - 1) : 0f);
					pixels[j * width + i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
				}
			}
			tex.SetPixels32(pixels);
			tex.Apply();
			return tex;
		}

		private static Texture2D PillTexture(int size, Color color)
		{
			var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
			float r = size / 2f;
			for (int y = 0; y < size; y++)
			{
				for (int x = 0; x < size; x++)
				{
					float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
					tex.SetPixel(x, y, new Color(color.r, color.g, color.b, color.a * Mathf.Clamp01(r - d + 0.5f)));
				}
			}
			tex.Apply();
			return tex;
		}

		/// <summary>Unity draws rounded rectangles with a built-in shader; if a build lacks it, corners come from textures.</summary>
		private static bool ShaderRounding
		{
			get
			{
				if (shaderRounding == null)
				{
					shaderRounding = Shader.Find("Hidden/Internal-GUIRoundedRect") != null;
					Debug.Log("[ReSekaiGui] rounded corners: " + (shaderRounding.Value ? "GUI shader" : "texture fallback"));
				}
				return shaderRounding.Value;
			}
		}

		// ------------------------------------------------------------------ painting

		/// <summary>The colour as it will show: times GUI.color (the HUD fade) and halved while disabled.</summary>
		public static Color Tint(Color c)
		{
			Color g = GUI.color;
			return new Color(c.r * g.r, c.g * g.g, c.b * g.b, c.a * g.a * (GUI.enabled ? 1f : 0.5f));
		}

		public static void Round(Rect r, float radius, Color color)
		{
			if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
			Color c = Tint(color);
			if (c.a <= 0.002f) return;
			radius = Mathf.Clamp(radius, 0f, Mathf.Min(r.width, r.height) * 0.5f);
			if (radius < 0.5f)
			{
				GUI.DrawTexture(r, White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
			}
			else if (ShaderRounding)
			{
				GUI.DrawTexture(r, White, ScaleMode.StretchToFill, true, 0f, c, 0f, radius);
			}
			else
			{
				RoundFromTextures(r, radius, c);
			}
		}

		public static void RoundOutline(Rect r, float radius, float width, Color color)
		{
			if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
			Color c = Tint(color);
			if (c.a <= 0.002f) return;
			radius = Mathf.Clamp(radius, 0f, Mathf.Min(r.width, r.height) * 0.5f);
			if (ShaderRounding)
			{
				GUI.DrawTexture(r, White, ScaleMode.StretchToFill, true, 0f, c, width, radius);
				return;
			}
			GUI.DrawTexture(new Rect(r.x + radius, r.y, r.width - 2f * radius, width), White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
			GUI.DrawTexture(new Rect(r.x + radius, r.yMax - width, r.width - 2f * radius, width), White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
			GUI.DrawTexture(new Rect(r.x, r.y + radius, width, r.height - 2f * radius), White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
			GUI.DrawTexture(new Rect(r.xMax - width, r.y + radius, width, r.height - 2f * radius), White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
		}

		private static void RoundFromTextures(Rect r, float radius, Color c)
		{
			int px = Mathf.Clamp(Mathf.RoundToInt(radius * Scale), 1, 128);
			if (!cornerTextures.TryGetValue(px, out Texture2D disc) || disc == null)
			{
				disc = PillTexture(px * 2, Color.white);
				disc.filterMode = FilterMode.Bilinear;
				cornerTextures[px] = disc;
			}
			Color saved = GUI.color;
			GUI.color = c;
			GUI.DrawTextureWithTexCoords(new Rect(r.x, r.y, radius, radius), disc, new Rect(0f, 0.5f, 0.5f, 0.5f));
			GUI.DrawTextureWithTexCoords(new Rect(r.xMax - radius, r.y, radius, radius), disc, new Rect(0.5f, 0.5f, 0.5f, 0.5f));
			GUI.DrawTextureWithTexCoords(new Rect(r.x, r.yMax - radius, radius, radius), disc, new Rect(0f, 0f, 0.5f, 0.5f));
			GUI.DrawTextureWithTexCoords(new Rect(r.xMax - radius, r.yMax - radius, radius, radius), disc, new Rect(0.5f, 0f, 0.5f, 0.5f));
			GUI.color = saved;
			GUI.DrawTexture(new Rect(r.x + radius, r.y, r.width - 2f * radius, radius), White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
			GUI.DrawTexture(new Rect(r.x, r.y + radius, r.width, r.height - 2f * radius), White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
			GUI.DrawTexture(new Rect(r.x + radius, r.yMax - radius, r.width - 2f * radius, radius), White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
		}

		/// <summary>A rectangle with its own radius at each corner (top left, top right, bottom right, bottom left).</summary>
		public static void RoundCorners(Rect r, Vector4 radii, Color color)
		{
			if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
			Color c = Tint(color);
			if (c.a <= 0.002f) return;
			if (ShaderRounding) GUI.DrawTexture(r, White, ScaleMode.StretchToFill, true, 0f, c, Vector4.zero, radii);
			else GUI.DrawTexture(r, White, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
		}

		/// <summary>The low hard shadow of the game's panels and buttons: the same shape a few units lower.</summary>
		public static void Drop(Rect r, float radius, float depth = 4f, Color? color = null)
		{
			Round(new Rect(r.x, r.y + depth, r.width, r.height), radius, color ?? palette.Drop);
		}

		/// <summary>A panel of the start screens: white on the lavender ground, with its low hard shadow.</summary>
		public static void Panel(Rect r, float radius = 20f)
		{
			if (palette.Dark)
			{
				Round(r, radius, PanelColor);
				RoundOutline(r, radius, 1.5f, OverlayEdge);
				return;
			}
			Drop(r, radius, 5f);
			Round(r, radius, PanelColor);
		}

		/// <summary>A panel or dialog over other content: a soft shadow around it as well.</summary>
		public static void FloatingPanel(Rect r, float radius = 20f)
		{
			Shadow(r, 0.5f);
			Panel(r, radius);
		}

		/// <summary>A quiet card inside a panel (a row of a list, a group of switches).</summary>
		public static void Card(Rect r, float radius = 14f)
		{
			Round(r, radius, Raised);
		}

		/// <summary>
		/// The slate band at the top of a panel (its title), with the lighter leaning slice of the game's headers. The top
		/// corners follow the panel's radius. Draw its content inside <c>using (G.Slate())</c>.
		/// </summary>
		public static void HeaderBand(Rect r, float topRadius = 20f, float bottomRadius = 0f)
		{
			if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
			var radii = new Vector4(topRadius, topRadius, bottomRadius, bottomRadius);
			RoundCorners(r, radii, Page.Band);
			if (ShaderRounding) GUI.DrawTexture(r, sliceTexture, ScaleMode.StretchToFill, true, 0f, Tint(Page.BandLight), Vector4.zero, radii);
		}

		/// <summary>The small leaning accent bar before a section title; <paramref name="r"/> is its box (about 8 x 18).</summary>
		public static void Stripe(Rect r, Color? color = null)
		{
			if (Event.current.type != EventType.Repaint) return;
			GUI.DrawTexture(r, stripeTexture, ScaleMode.StretchToFill, true, 0f, Tint(color ?? AccentColor), 0f, 0f);
		}

		/// <summary>A section title with its stripe; returns the width used.</summary>
		public static float Title(Rect r, string text, int size = 14)
		{
			float stripe = Mathf.Round(TypeSize(size) * 0.62f);
			Stripe(new Rect(r.x, r.center.y - TypeSize(size) * 0.66f, stripe, TypeSize(size) * 1.32f));
			Text(new Rect(r.x + stripe + 6f, r.y, r.width - stripe - 6f, r.height), text, size, TextColor, true);
			return stripe + 6f + Measure(text, size, true);
		}

		/// <summary>The width <see cref="Title"/> takes.</summary>
		public static float TitleWidth(string text, int size = 14) => Mathf.Round(TypeSize(size) * 0.62f) + 6f + Measure(text, size, true);

		/// <summary>A filled surface running from one colour at the left to another at the right.</summary>
		public static void Gradient(Rect r, float radius, Color left, Color right)
		{
			if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
			Round(r, radius, right);
			radius = Mathf.Clamp(radius, 0f, Mathf.Min(r.width, r.height) * 0.5f);
			if (ShaderRounding) GUI.DrawTexture(r, fadeLinear, ScaleMode.StretchToFill, true, 0f, Tint(left), 0f, radius);
		}

		/// <summary>The accent as a surface for white text: light at the left, the full colour at the right.</summary>
		public static void AccentSurface(Rect r, float radius, bool hover = false, bool down = false)
		{
			Gradient(r, radius, down ? AccentFill : hover ? Color.Lerp(AccentLight, Color.white, 0.18f) : AccentLight, down ? AccentPressed : hover ? AccentHover : AccentFill);
		}

		/// <summary>
		/// The ground of a page: lavender white (深色: deep violet grey), a little deeper towards the bottom, with the faint
		/// leaning shapes of the game's menus (a light corner at the top left, a deeper one at the bottom right, a light band
		/// at the right).
		/// </summary>
		public static void GroundFill(Rect full)
		{
			if (Event.current.type != EventType.Repaint) return;
			Palette page = Page;
			Fill(full, page.Ground);
			GUI.DrawTexture(full, fadeUp, ScaleMode.StretchToFill, true, 0f, Tint(page.GroundLow), 0f, 0f);
			Color saved = GUI.color;
			float w = Mathf.Min(full.width * 0.46f, full.height * 0.95f), h = w * 0.62f;
			GUI.color = Tint(page.Corner);
			GUI.DrawTextureWithTexCoords(new Rect(full.x, full.y, w, h), cornerTexture, new Rect(0f, 1f, 1f, -1f));
			GUI.color = Tint(page.CornerDeep);
			GUI.DrawTextureWithTexCoords(new Rect(full.xMax - w * 0.8f, full.yMax - h * 0.8f, w * 0.8f, h * 0.8f), cornerTexture, new Rect(1f, 0f, -1f, 1f));
			GUI.color = saved;
			GUI.DrawTexture(new Rect(full.x + full.width * 0.2f, full.y, full.width * 1.1f, full.height), sliceTexture, ScaleMode.StretchToFill, true, 0f, Tint(page.Slice), 0f, 0f);
		}

		public static void Shadow(Rect r, float alpha = 0.55f)
		{
			if (Event.current.type != EventType.Repaint) return;
			Color saved = GUI.color;
			// A violet shade rather than black on the lavender-white ground; black on the deep one.
			GUI.color = Tint(Alpha(Page.ShadowTint, alpha * 0.42f));
			shadowStyle.Draw(new Rect(r.x - 28f, r.y - 14f, r.width + 56f, r.height + 60f), false, false, false, false);
			GUI.color = saved;
		}

		/// <summary>The colour at full strength on the left, gone at the right; <paramref name="topRadius"/> rounds the two top corners.</summary>
		public static void FadeRight(Rect r, Color color, float topRadius = 0f)
		{
			if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
			if (topRadius > 0.5f && ShaderRounding)
			{
				GUI.DrawTexture(r, fadeRight, ScaleMode.StretchToFill, true, 0f, Tint(color), Vector4.zero, new Vector4(topRadius, topRadius, 0f, 0f));
			}
			else
			{
				GUI.DrawTexture(r, fadeRight, ScaleMode.StretchToFill, true, 0f, Tint(color), 0f, 0f);
			}
		}

		/// <summary>A soft round light, brightest at the centre of the rectangle.</summary>
		public static void Glow(Rect r, Color color)
		{
			if (Event.current.type != EventType.Repaint) return;
			GUI.DrawTexture(r, glowTexture, ScaleMode.StretchToFill, true, 0f, Tint(color), 0f, 0f);
		}

		/// <summary>Black fading to clear: darkest at the top, or at the bottom.</summary>
		public static void Scrim(Rect r, bool darkAtTop, float alpha)
		{
			if (Event.current.type != EventType.Repaint) return;
			GUI.DrawTexture(r, darkAtTop ? fadeDown : fadeUp, ScaleMode.StretchToFill, true, 0f, Tint(new Color(0f, 0f, 0f, alpha)), 0f, 0f);
		}

		/// <summary>A horizontal dashed line, 4 on and 4 off.</summary>
		public static void Dashed(Rect r, Color color)
		{
			if (Event.current.type != EventType.Repaint || r.width <= 0f) return;
			Color saved = GUI.color;
			GUI.color = Tint(color);
			GUI.DrawTextureWithTexCoords(r, dashTexture, new Rect(0f, 0f, r.width / 8f, 1f));
			GUI.color = saved;
		}

		public static void Dot(float centerX, float centerY, float radius, Color color)
		{
			Round(new Rect(centerX - radius, centerY - radius, radius * 2f, radius * 2f), radius, color);
		}

		/// <summary>The empty part of a bar or slider: readable on a white panel and on slate.</summary>
		public static Color TrackColor => palette.Dark ? new Color(1f, 1f, 1f, 0.28f) : palette.Track;

		public static void ProgressBar(Rect r, float value)
		{
			Round(r, r.height / 2f, TrackColor);
			float w = r.width * Mathf.Clamp01(value);
			if (w > 0.5f) Gradient(new Rect(r.x, r.y, Mathf.Max(w, r.height), r.height), r.height / 2f, AccentLight, AccentFill);
		}

		/// <summary>The refresh icon turning: something is in progress. Only outside scroll views.</summary>
		public static void Spinner(Rect r, Color color, float size = 16f)
		{
			if (Event.current.type != EventType.Repaint) return;
			Matrix4x4 saved = GUI.matrix;
			Vector3 pivot = new Vector3(r.center.x * Scale, r.center.y * Scale, 0f);
			float angle = Time.unscaledTime * 300f % 360f;
			GUI.matrix = Matrix4x4.TRS(pivot, Quaternion.Euler(0f, 0f, angle), Vector3.one) * Matrix4x4.TRS(-pivot, Quaternion.identity, Vector3.one) * saved;
			ReSekaiIcons.Draw(r, ReSekaiIcon.Refresh, color, size);
			GUI.matrix = saved;
		}

		// ------------------------------------------------------------------ text

		/// <summary>The style of a text whose words are not known here: Source Han Sans (see <see cref="ReSekaiFont"/>; Mono is Mono).</summary>
		public static GUIStyle TextStyle(int size, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft, bool clip = false,
			ReSekaiFont font = ReSekaiFont.Ui, bool wrap = false)
		{
			return FaceStyle(FaceFor(null, font, bold), size, anchor, clip, wrap);
		}

		private static GUIStyle FaceStyle(int face, int size, TextAnchor anchor, bool clip, bool wrap)
		{
			int key = (size << 12) | (face << 8) | ((int)anchor << 4) | (clip ? 2 : 0) | (wrap ? 1 : 0);
			if (textStyles.TryGetValue(key, out GUIStyle style)) return style;
			bool heavy = face == FaceHanBold || face == FaceRodinBold;
			int pixels = face == FaceMono ? size : TypeSize(size);
			// Without the app's own fonts (they are missing, or this is the Web page) text is the system's: its CJK glyphs
			// sit low, so a little more room below, and bold is Unity's thickened copy of the regular face.
			bool system = !ownHan && face != FaceMono && face != FaceLatin;
			style = new GUIStyle(skin.label)
			{
				font = faces[face],
				fontSize = pixels,
				fontStyle = heavy && !ownHan ? FontStyle.Bold : FontStyle.Normal,
				alignment = anchor,
				wordWrap = wrap,
				richText = false,
				padding = system ? new RectOffset(0, 0, 1, 3) : new RectOffset(0, 0, 0, 0),
				margin = new RectOffset(0, 0, 0, 0),
				clipping = clip ? TextClipping.Clip : TextClipping.Overflow,
				contentOffset = FaceShift(face, pixels, anchor)
			};
			textStyles[key] = style;
			return style;
		}

		public static void Text(Rect r, string text, int size, Color color, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft, bool clip = false,
			ReSekaiFont font = ReSekaiFont.Ui)
		{
			if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
			GUIStyle style = FaceStyle(FaceFor(text, font, bold), size, anchor, clip, false);
			style.normal.textColor = color;
			GUI.Label(r, text, style);
		}

		/// <summary>One line that ends in an ellipsis when it does not fit the rectangle.</summary>
		public static void Line(Rect r, string text, int size, Color color, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft,
			ReSekaiFont font = ReSekaiFont.Ui)
		{
			if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
			Text(r, Fit(text, r.width, size, bold, font), size, color, bold, anchor, false, font);
		}

		/// <summary>The text, or its longest beginning plus an ellipsis, that fits <paramref name="width"/>.</summary>
		public static string Fit(string text, float width, int size, bool bold = false, ReSekaiFont font = ReSekaiFont.Ui)
		{
			if (string.IsNullOrEmpty(text)) return text;
			// One face for the full text and every shorter try, so the cut text is drawn as it was measured.
			int face = FaceFor(text, font, bold);
			if (MeasureFace(text, size, face) <= width) return text;
			string key = text + "\u0001" + Mathf.FloorToInt(width) + "\u0001" + size + (bold ? "b" : "n") + (int)font;
			if (fitted.TryGetValue(key, out string cut))
			{
				SameFace(cut, text);
				return cut;
			}
			int lo = 0, hi = text.Length;
			while (lo < hi)
			{
				int mid = (lo + hi + 1) / 2;
				if (MeasureFace(text.Substring(0, mid) + "…", size, face) <= width) lo = mid;
				else hi = mid - 1;
			}
			cut = lo > 0 ? text.Substring(0, lo).TrimEnd() + "…" : "…";
			if (fitted.Count > 600) fitted.Clear();
			fitted[key] = cut;
			SameFace(cut, text);
			return cut;
		}

		/// <summary>Wrapped text from the top left of the rectangle. Always Source Han Sans (Rodin's line box is two em tall).</summary>
		public static void Paragraph(Rect r, string text, int size, Color color, bool bold = false, TextAnchor anchor = TextAnchor.UpperLeft)
		{
			if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
			GUIStyle style = FaceStyle(bold ? FaceHanBold : FaceHan, size, anchor, true, true);
			style.normal.textColor = color;
			GUI.Label(r, Wrap(text, r.width, size, bold), style);
		}

		public static float ParagraphHeight(string text, int size, float width, bool bold = false)
		{
			if (string.IsNullOrEmpty(text)) return 0f;
			tempContent.text = Wrap(text, width, size, bold);
			return Mathf.Ceil(FaceStyle(bold ? FaceHanBold : FaceHan, size, TextAnchor.UpperLeft, true, true).CalcHeight(tempContent, width));
		}

		/// <summary>How wide the widest line of that paragraph is.</summary>
		public static float ParagraphWidth(string text, int size, float width, bool bold = false)
		{
			if (string.IsNullOrEmpty(text)) return 0f;
			float widest = 0f;
			foreach (string line in Wrap(text, width, size, bold).Split('\n')) widest = Mathf.Max(widest, MeasureFace(line, size, bold ? FaceHanBold : FaceHan));
			return Mathf.Min(widest, width);
		}

		private const string NoLineStart = "，。、；：！？）」』】》…·,.;:!?)";
		private const string NoLineEnd = "（「『【《(";

		private static bool IsWide(char c) => c >= 0x2E80;

		/// <summary>Katakana, with its long-vowel mark: a run of it is one (loan) word.</summary>
		private static bool IsKatakana(char c) => c >= 0x30A1 && c <= 0x30FF && c != 0x30FB;

		/// <summary>
		/// The end of one piece that stays on a line: a CJK character, a katakana word (up to 12 characters), or a run of
		/// other characters; with the closing punctuation and spaces after it.
		/// </summary>
		private static int PieceEnd(string s, int i)
		{
			if (IsKatakana(s[i]))
			{
				int limit = Mathf.Min(s.Length, i + 12);
				while (i < limit && IsKatakana(s[i])) i++;
			}
			else if (IsWide(s[i])) i++;
			else while (i < s.Length && !IsWide(s[i]) && s[i] != ' ') i++;
			while (i < s.Length && (s[i] == ' ' || NoLineStart.IndexOf(s[i]) >= 0)) i++;
			return i;
		}

		/// <summary>The pieces of the paragraph being wrapped, and the first piece of each line after the first.</summary>
		private static readonly List<string> wrapPieces = new List<string>();
		private static readonly List<int> wrapBreaks = new List<int>();

		/// <summary>Letters, digits and CJK characters in the text: what is left without spaces and punctuation.</summary>
		private static int Visible(string s)
		{
			int n = 0;
			foreach (char c in s)
			{
				if (!char.IsWhiteSpace(c) && NoLineStart.IndexOf(c) < 0 && NoLineEnd.IndexOf(c) < 0) n++;
			}
			return n;
		}

		private static string JoinPieces(int from, int to)
		{
			if (to - from == 1) return wrapPieces[from];
			var b = new System.Text.StringBuilder();
			for (int i = from; i < to; i++) b.Append(wrapPieces[i]);
			return b.ToString();
		}

		/// <summary>
		/// Line breaks put in by hand. The GUI's own wrapping breaks at a space whenever what follows it does not fit,
		/// and Chinese has no spaces: a line with one Latin word in it ends early and ragged. Here a line may break
		/// after any CJK character and at spaces, never before closing punctuation or after an opening bracket, and a
		/// paragraph never ends in a line of one character (「关。」 alone): the line before gives it its last piece. The
		/// number of lines stays the same, so a height measured with ParagraphHeight still holds.
		/// </summary>
		private static string Wrap(string text, float width, int size, bool bold)
		{
			int face = bold ? FaceHanBold : FaceHan;
			if (width < 40f || (text.IndexOf('\n') < 0 && MeasureFace(text, size, face) <= width)) return text;
			string key = text + "\u0001" + Mathf.FloorToInt(width) + "\u0001" + size + (bold ? "b" : "n");
			if (wrapped.TryGetValue(key, out string done)) return done;
			float limit = width - 2f;
			var result = new System.Text.StringBuilder(text.Length + 8);
			string[] paragraphs = text.Split('\n');
			for (int p = 0; p < paragraphs.Length; p++)
			{
				string s = paragraphs[p];
				if (p > 0) result.Append('\n');
				wrapPieces.Clear();
				wrapBreaks.Clear();
				string line = string.Empty;
				for (int i = 0; i < s.Length;)
				{
					int start = i;
					i = PieceEnd(s, i);
					while (i < s.Length && NoLineEnd.IndexOf(s[i - 1]) >= 0) i = PieceEnd(s, i);
					string piece = s.Substring(start, i - start);
					if (line.Length > 0 && MeasureFace((line + piece).TrimEnd(), size, face) > limit)
					{
						wrapBreaks.Add(wrapPieces.Count);
						line = piece;
					}
					else
					{
						line += piece;
					}
					wrapPieces.Add(piece);
				}
				if (wrapBreaks.Count > 0)
				{
					// The last line's one character takes company from the line before, as long as that keeps a piece and the two fit.
					int last = wrapBreaks[wrapBreaks.Count - 1];
					int lineBefore = wrapBreaks.Count > 1 ? wrapBreaks[wrapBreaks.Count - 2] : 0;
					string tail = JoinPieces(last, wrapPieces.Count);
					while (Visible(tail) < 2 && last - 1 > lineBefore)
					{
						string longer = wrapPieces[last - 1] + tail;
						if (MeasureFace(longer.TrimEnd(), size, face) > limit) break;
						last--;
						tail = longer;
					}
					wrapBreaks[wrapBreaks.Count - 1] = last;
				}
				int from = 0;
				for (int b = 0; b <= wrapBreaks.Count; b++)
				{
					int to = b < wrapBreaks.Count ? wrapBreaks[b] : wrapPieces.Count;
					if (b > 0) result.Append('\n');
					if (to > from) result.Append(JoinPieces(from, to).TrimEnd());
					from = to;
				}
			}
			done = result.ToString();
			if (wrapped.Count > 300) wrapped.Clear();
			wrapped[key] = done;
			return done;
		}

		/// <summary>Text over the stage picture, with a soft shadow so bright scenes do not swallow it.</summary>
		public static void ShadowText(Rect r, string text, int size, Color color, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft, bool clip = false,
			ReSekaiFont font = ReSekaiFont.Ui)
		{
			// A dark halo and a drop shadow: this text sits on the picture, which may be a white spotlight.
			var halo = new Color(0f, 0f, 0f, 0.3f);
			for (int i = 0; i < 4; i++)
			{
				Text(new Rect(r.x + (i < 2 ? -1f : 1f), r.y + (i % 2 == 0 ? -1f : 1f), r.width, r.height), text, size, halo, bold, anchor, clip, font);
			}
			Text(new Rect(r.x, r.y + 1.5f, r.width, r.height), text, size, new Color(0f, 0f, 0f, 0.6f), bold, anchor, clip, font);
			Text(r, text, size, color, bold, anchor, clip, font);
		}

		public static float Measure(string text, int size, bool bold = false, ReSekaiFont font = ReSekaiFont.Ui)
		{
			if (string.IsNullOrEmpty(text)) return 0f;
			return MeasureFace(text, size, FaceFor(text, font, bold));
		}

		private static float MeasureFace(string text, int size, int face)
		{
			if (string.IsNullOrEmpty(text)) return 0f;
			tempContent.text = text;
			return FaceStyle(face, size, TextAnchor.MiddleLeft, false, false).CalcSize(tempContent).x;
		}

		// ------------------------------------------------------------------ input

		private static int Hint(string text, int salt) => ((text != null ? text.GetHashCode() : 0) * 31) ^ salt;

		/// <summary>Inside a scroll view only what shows can be pointed at; rows scrolled out of sight must not catch a click meant for what lies below the view.</summary>
		private static bool Reachable(Vector2 mouse) => scrollDepth <= 0 || scrollVisible.Contains(mouse);

		/// <summary>A press that counts when released over the same rectangle, like GUI.Button; true on that release.</summary>
		private static bool Press(int id, Rect r, int hint)
		{
			if (NavControl(hint, r)) return true;   // a gamepad's confirm on the focused control (ReSekaiGuiNav)
			Event e = Event.current;
			switch (e.GetTypeForControl(id))
			{
				case EventType.MouseDown:
					if (GUI.enabled && e.button == 0 && r.Contains(e.mousePosition) && Reachable(e.mousePosition))
					{
						GUIUtility.hotControl = id;
						e.Use();
					}
					break;
				case EventType.MouseDrag:
					if (GUIUtility.hotControl == id) e.Use();
					break;
				case EventType.MouseUp:
					if (GUIUtility.hotControl == id)
					{
						GUIUtility.hotControl = 0;
						e.Use();
						return r.Contains(e.mousePosition);
					}
					break;
			}
			return false;
		}

		/// <summary>Hover only exists for a mouse.</summary>
		public static bool Hover(Rect r)
		{
			Vector2 mouse = Event.current.mousePosition;
			return !Application.isMobilePlatform && GUI.enabled && GUIUtility.hotControl == 0 && r.Contains(mouse) && Reachable(mouse);
		}

		/// <summary>
		/// A clickable area the caller draws itself (a row, a card): true when clicked. <paramref name="hover"/> and
		/// <paramref name="down"/> are for the drawing.
		/// </summary>
		public static bool Click(Rect r, int hint, out bool hover, out bool down)
		{
			int id = GUIUtility.GetControlID(hint, FocusType.Passive);
			bool clicked = Press(id, r, hint);
			down = GUIUtility.hotControl == id;
			hover = down || Hover(r);
			return clicked;
		}

		// ------------------------------------------------------------------ buttons

		private static float IconSizeFor(int fontSize) => fontSize >= 14 ? 18f : 17f;

		public static float ButtonWidth(string text, ReSekaiIcon icon = ReSekaiIcon.None, int fontSize = 14, float height = ControlHeight, string badge = null, ReSekaiIcon trail = ReSekaiIcon.None, string hint = null,
			bool bold = false, float pad = 12f)
		{
			bool hasText = !string.IsNullOrEmpty(text);
			if (!hasText && badge == null && trail == ReSekaiIcon.None) return height;
			float w = 0f;
			if (icon != ReSekaiIcon.None) w += IconSizeFor(fontSize) + (hasText ? 6f : 0f);
			if (hasText) w += Measure(text, fontSize, bold);
			if (hint != null) w += 5f + Measure(hint, 11);
			if (badge != null) w += 6f + BadgeWidth(badge);
			if (trail != ReSekaiIcon.None) w += 3f + 15f;
			return Mathf.Ceil(w + (icon != ReSekaiIcon.None ? pad - 3f : pad) + (trail != ReSekaiIcon.None ? pad - 4f : pad));
		}

		private static float BadgeWidth(string badge) => Mathf.Max(18f, Measure(badge, 12) + 12f);

		/// <summary>Buttons, fields and segmented choices are pills.</summary>
		private static float RadiusFor(Rect r) => r.height * 0.5f;

		/// <summary>How a button's surface is drawn in one state.</summary>
		private struct Surface
		{
			public Color Fill, Ink, Edge;
			/// <summary>The left colour of a gradient ending in <see cref="Fill"/>; clear for a flat surface.</summary>
			public Color FillLeft;
			public float EdgeWidth;
			/// <summary>The low hard shadow (and the press that sinks the button into it); clear for none.</summary>
			public Color Drop;
		}

		private static readonly Color DropOnPicture = new Color(0f, 0f, 0f, 0.2f);

		/// <summary>
		/// The main thing on slate, a white pill: with the deep pages a light lavender grey, so it does not glare (not in
		/// the old dark palette of a picture of its own, SekaiSL's result card, which looks the same either way).
		/// </summary>
		private static Color SlatePill(bool hover, bool down) => SoftPill
			? (down ? Hex(0xC8C6DA) : hover ? Hex(0xE2E0EE) : Hex(0xD6D4E6))
			: (down ? Hex(0xE4E2F0) : hover ? Hex(0xF6F5FB) : Color.white);

		/// <summary>The label on <see cref="SlatePill"/>.</summary>
		private static Color SlatePillInk => SoftPill ? Hex(0x2E2D48) : LightPalette.Text;

		private static bool SoftPill => Night && palette == SlatePalette;

		private static Surface SurfaceFor(Look look, bool on, bool hover, bool down)
		{
			var s = new Surface { Ink = TextColor };
			bool slate = palette.Dark;
			if (on || look == Look.Accent)
			{
				if (slate)
				{
					// On slate the main thing is a white pill.
					s.Fill = SlatePill(hover, down);
					s.Ink = SlatePillInk;
					s.Drop = DropOnPicture;
				}
				else
				{
					s.Fill = down ? AccentPressed : hover ? AccentHover : AccentFill;
					s.FillLeft = down ? AccentFill : hover ? Color.Lerp(AccentLight, Color.white, 0.18f) : AccentLight;
					s.Ink = OnAccent;
					s.Drop = new Color(0f, 0f, 0f, 0.14f);
				}
				return s;
			}
			switch (look)
			{
				case Look.Overlay:
					if (slate)
					{
						s.Fill = new Color(1f, 1f, 1f, down ? 0.1f : hover ? 0.24f : 0.16f);
					}
					else
					{
						s.Fill = down ? new Color(0.22f, 0.215f, 0.33f, 0.92f) : hover ? new Color(0.36f, 0.35f, 0.5f, 0.92f) : OverlayFill;
						s.Edge = OverlayEdge;
						s.EdgeWidth = 1.5f;
					}
					s.Ink = Color.white;
					break;
				case Look.Outline:
					if (slate)
					{
						s.Fill = new Color(1f, 1f, 1f, down ? 0.1f : hover ? 0.24f : 0.16f);
						s.Edge = palette.Edge;
						s.Ink = Color.white;
					}
					else
					{
						s.Fill = down ? Accent(0.16f) : hover ? Accent(0.08f) : palette.Button;
						s.Edge = AccentLight;
						s.Ink = AccentInk;
						s.Drop = palette.Drop;
					}
					s.EdgeWidth = 2f;
					break;
				case Look.Ghost:
					s.Fill = down ? palette.Press : hover ? palette.Hover : Color.clear;
					break;
				case Look.Line:
					s.Fill = down ? palette.Press : hover ? palette.Hover : Color.clear;
					s.Edge = palette.Edge;
					s.EdgeWidth = 2f;
					s.Ink = slate ? TextColor : TextDim;
					break;
				case Look.Danger:
					s.Fill = Alpha(CutColor, down ? 0.1f : hover ? 0.24f : 0.15f);
					s.Ink = DangerText;
					break;
				case Look.Destructive:
					s.Fill = down ? Hex(0xD9435A) : hover ? Hex(0xFF7084) : Hex(0xF2506A);
					s.Ink = Color.white;
					s.Drop = new Color(0f, 0f, 0f, 0.14f);
					break;
				case Look.Soft:
					s.Fill = slate ? new Color(1f, 1f, 1f, down ? 0.1f : hover ? 0.24f : 0.16f) : down ? palette.SoftDown : hover ? palette.SoftHover : palette.Trough;
					break;
				case Look.Tinted:
					s.Fill = slate ? new Color(1f, 1f, 1f, down ? 0.16f : hover ? 0.3f : 0.24f) : Accent(down ? 0.12f : hover ? 0.24f : 0.16f);
					s.Ink = slate ? TextColor : AccentInk;
					break;
				case Look.Selected:
					s.Fill = Night ? (down ? Hex(0x504E7E) : hover ? Hex(0x66649A) : Hex(0x5B598A)) : down ? SlateDeep : hover ? SlateLight : SlateColor;
					s.Ink = Color.white;
					break;
				default:
					if (slate)
					{
						s.Fill = new Color(1f, 1f, 1f, down ? 0.1f : hover ? 0.24f : 0.16f);
					}
					else
					{
						s.Fill = down ? palette.ButtonDown : hover ? palette.ButtonHover : palette.Button;
						s.Edge = palette.Edge;
						s.EdgeWidth = 2f;
						s.Drop = palette.Drop;
					}
					break;
			}
			return s;
		}

		/// <summary>
		/// Draws a button's surface and returns where its content goes: a button with a hard shadow sinks into it while
		/// pressed. Small buttons (under 30 units) have no shadow.
		/// </summary>
		private static Rect DrawSurface(Rect r, float radius, Surface s, bool down)
		{
			if (s.Drop.a > 0f && r.height >= 30f)
			{
				float depth = Mathf.Clamp(r.height * 0.075f, 2f, 3.5f);
				if (down) r.y += depth - 1f;
				else Round(new Rect(r.x, r.y + depth, r.width, r.height), radius, s.Drop);
			}
			if (s.FillLeft.a > 0f) Gradient(r, radius, s.FillLeft, s.Fill);
			else Round(r, radius, s.Fill);
			if (s.EdgeWidth > 0f) RoundOutline(r, radius, s.EdgeWidth, s.Edge);
			return r;
		}

		/// <summary>
		/// Icon and/or text on a rounded surface. <paramref name="fontSize"/> 0 means 14 on the stage, 13 in panels.
		/// <paramref name="hint"/> is a small dim note after the text (a shortcut key); <paramref name="badge"/> a count pill.
		/// The main action and anything switched on are bold; <paramref name="bold"/> overrides that.
		/// </summary>
		public static bool Button(Rect r, string text, ReSekaiIcon icon = ReSekaiIcon.None, Look look = Look.Panel, bool on = false, string tip = null,
			string badge = null, int fontSize = 0, ReSekaiIcon trail = ReSekaiIcon.None, string hint = null, bool? bold = null, float radius = -1f)
		{
			int key = Hint(text, (int)icon * 7919 + 0x5A17);
			int id = GUIUtility.GetControlID(key, FocusType.Passive);
			bool clicked = Press(id, r, key);
			if (Event.current.type != EventType.Repaint) return clicked;
			bool focused = LastControlFocused;

			if (fontSize <= 0) fontSize = look == Look.Overlay || look == Look.Outline ? 14 : 13;
			bool down = GUIUtility.hotControl == id;
			bool hover = down || Hover(r);
			if (radius < 0f) radius = RadiusFor(r);
			Surface surface = SurfaceFor(look, on, hover, down);
			Rect face = DrawSurface(r, radius, surface, down);
			bool solid = on || look == Look.Accent || look == Look.Destructive;
			// White buttons carry bold labels, as the game's do.
			bool cut = DrawContent(face, text, icon, surface.Ink, bold ?? (solid || (look == Look.Panel && !palette.Dark)), fontSize, badge, trail, hint, solid);
			// A label cut short shows in full as the tip (after the button's own tip, if it has one).
			Tip(cut ? (tip != null ? text + "\n" + tip : text) : tip, hover, focused);
			return clicked;
		}

		/// <summary>Draws a button's content; true when its text did not fit and ends in an ellipsis.</summary>
		private static bool DrawContent(Rect r, string text, ReSekaiIcon icon, Color ink, bool bold, int fontSize, string badge, ReSekaiIcon trail, string hint, bool onAccent)
		{
			bool hasText = !string.IsNullOrEmpty(text);
			float iconSize = IconSizeFor(fontSize);
			float textW = hasText ? Measure(text, fontSize, bold) : 0f;
			float rest = icon != ReSekaiIcon.None ? iconSize + (hasText ? 6f : 0f) : 0f;
			float hintW = hint != null ? Measure(hint, 11) : 0f;
			if (hint != null) rest += 5f + hintW;
			if (badge != null) rest += 6f + BadgeWidth(badge);
			if (trail != ReSekaiIcon.None) rest += 3f + 15f;
			bool cut = false;
			if (hasText)
			{
				float room = r.width - 12f - rest;
				if (textW > room + 0.5f)
				{
					text = Fit(text, Mathf.Max(0f, room), fontSize, bold);
					textW = Measure(text, fontSize, bold);
					cut = true;
				}
			}
			float w = rest + textW;
			float x = Mathf.Max(r.x + 6f, r.center.x - w / 2f);
			if (icon != ReSekaiIcon.None)
			{
				ReSekaiIcons.Draw(new Rect(x, r.y, iconSize, r.height), icon, ink, iconSize);
				x += iconSize + (hasText ? 6f : 0f);
			}
			if (hasText)
			{
				Rect label = new Rect(x, r.y, Mathf.Min(textW + 4f, r.xMax - x), r.height);
				// White on the accent: a faint shade under the letters keeps them clear on the lighter accents (green, teal, blue).
				if (onAccent && !palette.Dark) Text(new Rect(label.x, label.y + 1f, label.width, label.height), text, fontSize, new Color(0f, 0f, 0f, 0.14f), bold, TextAnchor.MiddleLeft, true);
				Text(label, text, fontSize, ink, bold, TextAnchor.MiddleLeft, true);
				x += textW;
			}
			if (hint != null)
			{
				Text(new Rect(x + 5f, r.y, hintW + 2f, r.height), hint, 11, onAccent ? ink : new Color(ink.r, ink.g, ink.b, 0.55f));
				x += 5f + hintW;
			}
			if (badge != null)
			{
				float bw = BadgeWidth(badge);
				Rect b = new Rect(x + 6f, r.center.y - 9f, bw, 18f);
				Round(b, 9f, onAccent ? new Color(0f, 0f, 0f, 0.15f) : palette.Dark || palette.Night ? new Color(1f, 1f, 1f, 0.16f) : palette.Selected);
				Text(b, badge, 12, ink, false, TextAnchor.MiddleCenter);
				x += 6f + bw;
			}
			if (trail != ReSekaiIcon.None) ReSekaiIcons.Draw(new Rect(x + 3f, r.y, 15f, r.height), trail, ink, 15f);
			return cut;
		}

		public static void DrawSwitch(Rect s, bool on)
		{
			if (on) Gradient(s, s.height / 2f, AccentLight, AccentFill);
			else Round(s, s.height / 2f, SwitchOff);
			float knob = s.height - 6f;
			Rect k = new Rect(on ? s.xMax - 3f - knob : s.x + 3f, s.y + 3f, knob, knob);
			Round(new Rect(k.x, k.y + 1f, k.width, k.height), knob / 2f, new Color(0f, 0f, 0f, 0.16f));
			Round(k, knob / 2f, Color.white);
		}

		/// <summary>A bare switch; returns the new state. Its label is the caller's.</summary>
		public static bool Switch(Rect s, bool on, int hint, string tip = null)
		{
			// A little more to hit than what shows.
			Rect hit = new Rect(s.x - 6f, s.y - 8f, s.width + 12f, s.height + 16f);
			if (Click(hit, hint ^ 0x51D3, out bool hover, out _)) on = !on;
			Tip(tip, hover, LastControlFocused);
			if (Event.current.type == EventType.Repaint) DrawSwitch(s, on);
			return on;
		}

		/// <summary>One focusable target for the whole row, including the label.</summary>
		public static bool CheckRow(Rect rect, string label, bool value, int hint)
		{
			if (Click(rect, hint, out bool hover, out bool down)) value = !value;
			if (Event.current.type != EventType.Repaint) return value;
			if (hover) Round(rect, 8f, down ? palette.Press : palette.Hover);
			Rect box = new Rect(rect.x + 6f, rect.center.y - 10f, 20f, 20f);
			if (value)
			{
				AccentSurface(box, 5f, hover, down);
				ReSekaiIcons.Draw(box, ReSekaiIcon.Check, OnAccent, 16f);
			}
			else RoundOutline(box, 5f, 1.5f, TextDim);
			Line(new Rect(box.xMax + 10f, rect.y, rect.width - 42f, rect.height), label, 13, TextColor);
			return value;
		}

		public static float SwitchButtonWidth(string text, int fontSize = 14) => Mathf.Ceil(14f + Measure(text, fontSize) + 10f + 38f + 10f);

		/// <summary>A label with a switch at its right end; the whole surface toggles it.</summary>
		public static bool SwitchButton(Rect r, string text, bool on, Look look = Look.Overlay, int fontSize = 14, string tip = null, float radius = -1f)
		{
			int hint = Hint(text, 0x2B1D);
			int id = GUIUtility.GetControlID(hint, FocusType.Passive);
			bool clicked = Press(id, r, hint);
			if (Event.current.type != EventType.Repaint) return clicked;
			bool focused = LastControlFocused;
			bool down = GUIUtility.hotControl == id;
			bool hover = down || Hover(r);
			r = DrawSurface(r, radius >= 0f ? radius : RadiusFor(r), SurfaceFor(look, false, hover, down), down);
			float room = r.width - 66f;
			string shown = Fit(text, room, fontSize);
			Tip(shown != text ? (tip != null ? text + "\n" + tip : text) : tip, hover, focused);
			Text(new Rect(r.x + 14f, r.y, room + 2f, r.height), shown, fontSize, SurfaceFor(look, false, false, false).Ink, false, TextAnchor.MiddleLeft, true);
			DrawSwitch(new Rect(r.xMax - 10f - 38f, r.center.y - 11f, 38f, 22f), on);
			return clicked;
		}

		// ------------------------------------------------------------------ segmented choice, chips, tags

		public static float SegmentedWidth(string[] labels, int fontSize = 13)
		{
			float w = 8f;
			ReSekaiFont font = GroupFont(labels);
			for (int i = 0; i < labels.Length; i++) w += Mathf.Ceil(Measure(labels[i], fontSize, true, font)) + 22f;
			return w;
		}

		/// <summary>
		/// One of several, side by side, in a pill-shaped trough. Returns the index clicked this event, or -1. The choice has
		/// one look everywhere: a pill filled with the accent, its label white and bold (on slate: a white pill, dark
		/// label); <paramref name="dangerIndex"/> is shown in red (a cut), filled red when chosen.
		/// <paramref name="neutral"/> is kept for the callers and does not change the look.
		/// </summary>
		public static int Segmented(Rect r, string[] labels, int selected, int fontSize = 13, int dangerIndex = -1, string[] tips = null, bool neutral = false)
		{
			int n = Mathf.Min(labels.Length, segmentWidths.Length);
			if (n == 0) return -1;
			bool repaint = Event.current.type == EventType.Repaint;
			float radius = RadiusFor(r);
			if (repaint)
			{
				Round(r, radius, palette.Trough);
				if (!palette.Dark) RoundOutline(r, radius, 1f, Hairline);
			}
			// One face for the whole group (Source Han Sans as soon as one label is Chinese).
			ReSekaiFont font = GroupFont(labels);
			float total = 0f;
			for (int i = 0; i < n; i++)
			{
				segmentWidths[i] = Mathf.Ceil(Measure(labels[i], fontSize, true, font)) + 22f;
				total += segmentWidths[i];
			}
			const float pad = 4f;
			float spare = r.width - pad * 2f - total;
			int result = -1;
			float x = r.x + pad;
			for (int i = 0; i < n; i++)
			{
				float w = spare >= 0f ? segmentWidths[i] + spare / n : segmentWidths[i] * (r.width - pad * 2f) / total;
				Rect s = new Rect(x, r.y + pad, w, r.height - pad * 2f);
				x += w;
				int hint = Hint(labels[i], 0x3C9 + i);
				int id = GUIUtility.GetControlID(hint, FocusType.Passive);
				if (Press(id, s, hint)) result = i;
				if (!repaint) continue;
				bool focused = LastControlFocused;
				bool on = i == selected;
				bool down = GUIUtility.hotControl == id;
				bool hover = down || Hover(s);
				bool danger = i == dangerIndex;
				float inner = s.height * 0.5f;
				if (on && danger) Round(s, inner, Hex(0xF2506A));
				else if (on && palette.Dark) Round(s, inner, SlatePill(false, false));
				else if (on) AccentSurface(s, inner, hover, down);
				else if (hover) Round(s, inner, down ? palette.Press : palette.Hover);
				string label = Fit(labels[i], s.width - 8f, fontSize, on, font);
				string segmentTip = tips != null && i < tips.Length ? tips[i] : null;
				if (label != labels[i]) segmentTip = segmentTip != null ? labels[i] + "\n" + segmentTip : labels[i];
				Tip(segmentTip, hover, focused);
				Color ink = on ? (palette.Dark && !danger ? SlatePillInk : OnAccent) : danger ? DangerText : palette.Dark ? TextDim : TextColor;
				Text(s, label, fontSize, ink, on, TextAnchor.MiddleCenter, true, font);
			}
			return result;
		}

		public static float ChipWidth(string text, string count, int fontSize = 13)
		{
			return Mathf.Ceil(14f + Measure(text, fontSize, true) + (string.IsNullOrEmpty(count) ? 0f : 5f + Measure(count, 12, false, ReSekaiFont.Mono)) + 14f);
		}

		/// <summary>A filter pill with an optional count: lit when it is the one applied.</summary>
		public static bool Chip(Rect r, string text, string count, bool on, int fontSize = 13)
		{
			bool clicked = Click(r, Hint(text, 0x7C11), out bool hover, out bool down);
			if (Event.current.type != EventType.Repaint) return clicked;
			float radius = r.height / 2f;
			if (on && palette.Dark) Round(r, radius, SlatePill(false, false));
			else if (on) AccentSurface(r, radius, hover, down);
			else if (hover) Round(r, radius, down ? palette.Press : palette.Hover);
			float textW = Measure(text, fontSize, on);
			float countW = string.IsNullOrEmpty(count) ? 0f : 5f + Measure(count, 12, false, ReSekaiFont.Mono);
			float x = r.center.x - (textW + countW) / 2f;
			Color ink = on ? (palette.Dark ? SlatePillInk : OnAccent) : TextColor;
			Text(new Rect(x, r.y, textW + 2f, r.height), text, fontSize, ink, on);
			if (countW > 0f) Text(new Rect(x + textW + 5f, r.y, countW, r.height), count, 12, on ? Alpha(ink, 0.85f) : TextFaint, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			return clicked;
		}

		public static float TagWidth(string text, int fontSize = 12, ReSekaiFont font = ReSekaiFont.Ui, bool bold = false, ReSekaiIcon icon = ReSekaiIcon.None)
		{
			return Mathf.Ceil(Measure(text, fontSize, bold, font) + 18f + (icon != ReSekaiIcon.None ? 18f : 0f));
		}

		/// <summary>A small label on a tinted surface: a number, a source, a state. Not clickable.</summary>
		public static void Tag(Rect r, string text, Color ink, Color fill, int fontSize = 12, ReSekaiFont font = ReSekaiFont.Ui, bool bold = false, ReSekaiIcon icon = ReSekaiIcon.None)
		{
			if (Event.current.type != EventType.Repaint) return;
			Round(r, Mathf.Min(7f, r.height / 2f), fill);
			float x = r.x + 9f;
			if (icon != ReSekaiIcon.None)
			{
				ReSekaiIcons.Draw(new Rect(x - 2f, r.y, 16f, r.height), icon, ink, 14f);
				x += 18f;
			}
			Text(new Rect(x, r.y, r.xMax - x, r.height), text, fontSize, ink, bold, TextAnchor.MiddleLeft, false, font);
		}

		// ------------------------------------------------------------------ slider, field, rows

		/// <summary>GUI's own slider for the dragging, drawn as a thin track with a round knob.</summary>
		public static float Slider(Rect r, float value, float min, float max)
		{
			// Focused by a gamepad, left and right move it by a twentieth of its range.
			NavControl(0x51D3, r, true, out int navKey);
			value = NavSlider(navKey, value, min, max);
			value = GUI.HorizontalSlider(r, value, min, max, sliderNone, thumbNone);
			if (Event.current.type == EventType.Repaint)
			{
				float t = Mathf.InverseLerp(min, max, value);
				float cx = r.x + 9f + t * (r.width - 18f);
				Rect track = new Rect(r.x, r.center.y - 3f, r.width, 6f);
				Round(track, 3f, TrackColor);
				if (cx - track.x > 3f) Gradient(new Rect(track.x, track.y, cx - track.x, 6f), 3f, AccentLight, AccentFill);
				// A white knob with a lavender rim and a small shadow: it reads on the white panel and on slate.
				Round(new Rect(cx - 9f, r.center.y - 8f, 18f, 18f), 9f, new Color(0f, 0f, 0f, 0.16f));
				Round(new Rect(cx - 9f, r.center.y - 9f, 18f, 18f), 9f, Color.white);
				if (!palette.Dark) RoundOutline(new Rect(cx - 9f, r.center.y - 9f, 18f, 18f), 9f, 1.5f, palette.Edge);
			}
			return value;
		}

		private static GUIStyle FieldStyle(int size, ReSekaiFont font, TextAnchor anchor, int left)
		{
			int key = (size << 18) | (palette.Dark ? 1 << 16 : palette.Night ? 2 << 16 : 0) | ((int)font << 12) | ((int)anchor << 8) | left;
			if (fieldStyles.TryGetValue(key, out GUIStyle style)) return style;
			style = new GUIStyle(skin.textField)
			{
				// What is typed mixes scripts: a field is Source Han Sans (or Mono) whatever it holds.
				font = faces[font == ReSekaiFont.Mono ? FaceMono : FaceHan], fontSize = font == ReSekaiFont.Mono ? size : TypeSize(size), alignment = anchor, wordWrap = false, richText = false, clipping = TextClipping.Clip,
				padding = new RectOffset(left, 12, 0, font != ReSekaiFont.Mono && !ownHan ? 2 : 0), margin = new RectOffset(0, 0, 0, 0), border = new RectOffset(0, 0, 0, 0),
				contentOffset = FaceShift(font == ReSekaiFont.Mono ? FaceMono : FaceHan, font == ReSekaiFont.Mono ? size : TypeSize(size), anchor)
			};
			foreach (GUIStyleState state in new[] { style.normal, style.hover, style.focused, style.active, style.onNormal, style.onHover, style.onFocused, style.onActive })
			{
				state.background = null;
				state.textColor = TextColor;
			}
			fieldStyles[key] = style;
			return style;
		}

		/// <summary>
		/// One line of editable text. <paramref name="inset"/> is for a field that sits on a raised card (darker than its
		/// surroundings instead of lighter).
		/// </summary>
		public static string TextField(Rect r, string controlName, string value, int maxLength, string placeholder = null, ReSekaiIcon icon = ReSekaiIcon.None,
			ReSekaiFont font = ReSekaiFont.Ui, bool inset = false, TextAnchor anchor = TextAnchor.MiddleLeft, int fontSize = 14)
		{
			float radius = Mathf.Min(22f, r.height * 0.5f);
			int left = icon != ReSekaiIcon.None ? 44 : 16;
			bool focused = GUI.GetNameOfFocusedControl() == controlName;
			// Esc and Return go to the field while it has the keyboard (ReSekaiInput.Typing); a path or an address (the
			// monospaced fields) is typed without an input method, which in Chinese mode turns "/" and "\" into other marks.
			if (focused) ReSekaiInput.NoteTyping();
			AsciiInput(controlName, focused && font == ReSekaiFont.Mono);
			if (Event.current.type == EventType.Repaint)
			{
				if (focused) Round(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, r.height + 6f), radius + 3f, Accent(0.2f));
				// One trough colour wherever the field sits (inset is kept for the callers).
				Round(r, radius, palette.Dark ? new Color(0f, 0f, 0f, 0.22f) : palette.Trough);
				RoundOutline(r, radius, focused ? 2f : 1f, focused ? AccentColor : Hairline);
				if (icon != ReSekaiIcon.None) ReSekaiIcons.Draw(new Rect(r.x + 14f, r.y, 20f, r.height), icon, TextFaint, 18f);
				if (string.IsNullOrEmpty(value) && placeholder != null)
				{
					float room = r.width - left - 16f;
					string shown = Fit(placeholder, room, fontSize, false, font);
					if (shown != placeholder && Hover(r)) SetTip(placeholder);
					Text(new Rect(r.x + left + 1f, r.y, room, r.height), shown, fontSize, TextFaint, false, anchor, true, font);
				}
			}
			GUI.SetNextControlName(controlName);
			return GUI.TextField(r, value ?? string.Empty, maxLength, FieldStyle(fontSize, font, anchor, left));
		}

		private static string imeOffField;
		private static int imeOffFrame;

		/// <summary>The input method off while the named field has the keyboard, back to automatic once it has not.</summary>
		private static void AsciiInput(string field, bool off)
		{
			if (off)
			{
				if (Input.imeCompositionMode != IMECompositionMode.Off) Input.imeCompositionMode = IMECompositionMode.Off;
				imeOffField = field;
				imeOffFrame = Time.frameCount;
			}
			else if (imeOffField == field)
			{
				RestoreIme();
			}
		}

		/// <summary>From Begin: a field that turned the input method off and is no longer drawn with the keyboard gives it back.</summary>
		private static void CheckIme()
		{
			if (imeOffField != null && Time.frameCount - imeOffFrame > 2) RestoreIme();
		}

		private static void RestoreIme()
		{
			imeOffField = null;
			Input.imeCompositionMode = IMECompositionMode.Auto;
		}

		/// <summary>A selectable row; draw its content after. Only the left <paramref name="hitWidth"/> reacts, so a button at the right end stays reachable.</summary>
		public static bool ListRow(Rect r, bool selected, int hint, float hitWidth = -1f, float radius = 14f)
		{
			return ListRow(r, selected, hint, out _, hitWidth, radius);
		}

		private static int doubleClickId;

		/// <summary>
		/// A selectable row that can also be started from: <paramref name="activate"/> is true for a double click, and for
		/// the focus ring's confirm (Return, a pad's A) on a row that is already <paramref name="selected"/> (so the first
		/// Return selects, the second starts). The returned click is true in both cases too. Rows should be at least
		/// <see cref="ListRowMinHeight"/> tall.
		/// </summary>
		public static bool ListRow(Rect r, bool selected, int hint, out bool activate, float hitWidth = -1f, float radius = 14f)
		{
			activate = false;
			Rect hit = hitWidth > 0f ? new Rect(r.x, r.y, Mathf.Min(hitWidth, r.width), r.height) : r;
			int id = GUIUtility.GetControlID(hint, FocusType.Passive);
			Event e = Event.current;
			if (e.GetTypeForControl(id) == EventType.MouseDown && e.button == 0 && e.clickCount >= 2 && GUI.enabled && hit.Contains(e.mousePosition) && Reachable(e.mousePosition))
			{
				doubleClickId = id;
			}
			bool clicked = Press(id, hit, hint);
			if (clicked)
			{
				activate = (LastControlConfirmed && selected) || doubleClickId == id;
				if (doubleClickId == id) doubleClickId = 0;
			}
			if (Event.current.type == EventType.Repaint)
			{
				bool down = GUIUtility.hotControl == id;
				if (selected)
				{
					// The chosen row: a tint of the accent fading to the right, in an accent frame.
					Gradient(r, radius, Accent(palette.Dark ? 0.34f : palette.Night ? 0.3f : 0.2f), Accent(palette.Dark ? 0.2f : palette.Night ? 0.13f : 0.07f));
					RoundOutline(r, radius, 2f, palette.Dark ? Accent(0.9f) : palette.Night ? Accent(0.8f) : AccentLight);
				}
				else if (down || Hover(hit)) Round(r, radius, down ? palette.Press : palette.Hover);
			}
			return clicked;
		}

		// ------------------------------------------------------------------ GUILayout wrappers (scrolling drawers)

		/// <summary>A full-width layout slot with 3 units above and below.</summary>
		public static Rect LRect(float height)
		{
			return GUILayoutUtility.GetRect(10f, height, cell, GUILayout.ExpandWidth(true), GUILayout.Height(height));
		}

		public static void LHeading(string text, string note = null)
		{
			Rect r = LRect(26f);
			float w = Title(r, text, 14);
			if (note != null) Line(new Rect(r.x + w + 10f, r.y + 1f, r.width - w - 10f, r.height), note, 12, TextFaint, false, TextAnchor.MiddleRight);
		}

		/// <summary>A small dim label over a control, with an optional value at the right end.</summary>
		public static void LLabel(string text, string value = null, ReSekaiFont valueFont = ReSekaiFont.Mono)
		{
			Rect r = GUILayoutUtility.GetRect(10f, 20f, joinedCells[2], GUILayout.ExpandWidth(true), GUILayout.Height(20f));
			float valueWidth = value != null ? Measure(value, 12, false, valueFont) + 4f : 0f;
			Line(new Rect(r.x, r.y, r.width - valueWidth - (value != null ? 8f : 0f), r.height), text, 12, TextDim);
			if (value != null) Text(new Rect(r.xMax - valueWidth, r.y, valueWidth, r.height), value, 12, TextColor, false, TextAnchor.MiddleRight, false, valueFont);
		}

		public static void LCaption(string text, Color? color = null)
		{
			// A warning or an error stands on its tinted ground (12 units of padding each side: wrap the text for that).
			if (color.HasValue && (color.Value == palette.Warn || color.Value == palette.DangerText))
			{
				notice.normal.textColor = color.Value;
				Color saved = GUI.backgroundColor;
				GUI.backgroundColor = Tint(color.Value == palette.Warn ? palette.WarnFill : palette.DangerFill);
				GUILayout.Label(text, notice);
				GUI.backgroundColor = saved;
				return;
			}
			caption.normal.textColor = color ?? TextFaint;
			GUILayout.Label(text, caption);
		}

		public static void LSeparator()
		{
			Rect r = LRect(13f);
			if (Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(r.x, r.center.y, r.width, 1f), White, ScaleMode.StretchToFill, true, 0f, Tint(Hairline), 0f, 0f);
		}

		public static bool LButton(string text, ReSekaiIcon icon = ReSekaiIcon.None, Look look = Look.Panel, bool on = false, float height = LargeControlHeight, string tip = null)
		{
			return Button(LRect(height), text, icon, look, on, tip);
		}

		/// <summary>Buttons sharing one row equally.</summary>
		public static int LButtonRow(string[] labels, ReSekaiIcon[] icons = null, float height = LargeControlHeight, bool[] enabled = null, Look look = Look.Panel)
		{
			return ButtonRow(LRect(height), labels, icons, enabled, look);
		}

		/// <summary>Buttons sharing a rectangle equally; returns the one clicked or -1.</summary>
		public static int ButtonRow(Rect row, string[] labels, ReSekaiIcon[] icons = null, bool[] enabled = null, Look look = Look.Panel, int fontSize = 13)
		{
			int n = labels.Length;
			float w = (row.width - 6f * (n - 1)) / n;
			int clicked = -1;
			bool was = GUI.enabled;
			for (int i = 0; i < n; i++)
			{
				GUI.enabled = was && (enabled == null || enabled[i]);
				if (Button(new Rect(row.x + i * (w + 6f), row.y, w, row.height), labels[i], icons != null ? icons[i] : ReSekaiIcon.None, look, false, null, null, fontSize)) clicked = i;
			}
			GUI.enabled = was;
			return clicked;
		}

		/// <summary>
		/// A choice of a drawer (GUILayout), in the one selected look of <see cref="Segmented"/>; <paramref name="accent"/> is
		/// kept for the callers and no longer changes the look.
		/// </summary>
		public static int LSegmented(string[] labels, int selected, float height = 44f, int dangerIndex = -1, bool accent = false)
		{
			return Segmented(LRect(height), labels, selected, labels.Length > 4 ? 12 : 13, dangerIndex, null, !accent);
		}

		public static float LSlider(string label, string valueText, float value, float min, float max)
		{
			LLabel(label, valueText);
			return Slider(LRect(24f), value, min, max);
		}

		/// <summary>
		/// Label, slider and value on one line. With <paramref name="resetTip"/> the value is a button that puts the
		/// slider back to <paramref name="resetTo"/>.
		/// </summary>
		public static float LSliderRow(string label, string valueText, float value, float min, float max, string resetTip = null, float resetTo = 0f)
		{
			const float labelWidth = 64f, valueWidth = 50f;
			Rect r = LRect(SliderRowHeight);
			string shown = Fit(label, labelWidth, 12);
			if (shown != label && Event.current.type == EventType.Repaint && Hover(new Rect(r.x, r.y, labelWidth, r.height))) SetTip(label);
			Text(new Rect(r.x, r.y, labelWidth + 2f, r.height), shown, 12, TextDim);
			Rect v = new Rect(r.xMax - valueWidth, r.y, valueWidth, r.height);
			bool reset = resetTip != null && Button(v, valueText, ReSekaiIcon.None, Look.Ghost, false, resetTip, null, 13);
			// The value in the interface's face, like the value buttons of the rows beside it (Rodin's digits are one width).
			if (resetTip == null) Text(v, valueText, 13, TextColor, false, TextAnchor.MiddleRight);
			value = Slider(new Rect(r.x + labelWidth + 8f, r.center.y - 14f, r.width - labelWidth - valueWidth - 18f, 28f), value, min, max);
			return reset ? resetTo : value;
		}

		/// <summary>
		/// A switch with its label on a raised card. Rows that follow each other with <paramref name="joinAbove"/> /
		/// <paramref name="joinBelow"/> share one card, split by hairlines.
		/// </summary>
		public static bool LSwitchRow(string label, bool on, string note = null, bool joinAbove = false, bool joinBelow = false)
		{
			const float h = SwitchRowHeight;
			Rect r = GUILayoutUtility.GetRect(10f, h, joinedCells[(joinAbove ? 1 : 0) | (joinBelow ? 2 : 0)], GUILayout.ExpandWidth(true), GUILayout.Height(h));
			int hint = Hint(label, 0x51);
			int id = GUIUtility.GetControlID(hint, FocusType.Passive);
			if (Press(id, r, hint)) on = !on;
			if (Event.current.type == EventType.Repaint)
			{
				bool focused = LastControlFocused;
				bool down = GUIUtility.hotControl == id;
				bool hover = Hover(r);
				float room = r.width - 14f - 68f;
				bool cut = Measure(label, 14) > room || (note != null && Measure(note, 12) > room);
				if (cut) Tip(note != null ? label + "\n" + note : label, hover, focused);
				Color face = down ? (palette.Dark ? palette.Press : palette.RaisedDown) : hover ? (palette.Dark ? palette.Selected : palette.RaisedHover) : Raised;
				Round(r, 14f, face);
				if (joinAbove) Fill(new Rect(r.x, r.y, r.width, 14f), face);
				if (joinBelow)
				{
					Fill(new Rect(r.x, r.yMax - 14f, r.width, 14f), face);
					Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), Hairline);
				}
				float textW = r.width - 14f - 68f;
				if (note == null)
				{
					Line(new Rect(r.x + 14f, r.y, textW, r.height), label, 14, TextColor);
				}
				else
				{
					Line(new Rect(r.x + 14f, r.y + 6f, textW, 24f), label, 14, TextColor);
					Line(new Rect(r.x + 14f, r.y + 30f, textW, 20f), note, 12, TextFaint);
				}
				DrawSwitch(new Rect(r.xMax - 12f - 44f, r.center.y - 13f, 44f, 26f), on);
			}
			return on;
		}

		public static string LTextField(string controlName, string value, int maxLength = 260)
		{
			return TextField(LRect(40f), controlName, value, maxLength, null, ReSekaiIcon.None, ReSekaiFont.Ui, true);
		}

		// ------------------------------------------------------------------ tooltip

		/// <summary>The tip of the control under the pointer, for controls drawn by hand; shown by <see cref="DrawTooltip"/>.</summary>
		public static void SetTip(string tip)
		{
			if (!Application.isMobilePlatform)
			{
				frameTip = tip;
				frameTipFocus = false;
			}
		}

		/// <summary>
		/// The tip of the control that holds the focus ring, shown under it: a keyboard or a pad has no pointer to hover
		/// with (on phones too). Kit controls do this themselves; for controls drawn by hand, call it in the repaint pass
		/// when <see cref="LastControlFocused"/>.
		/// </summary>
		public static void SetFocusTip(string tip)
		{
			frameTip = tip;
			frameTipFocus = true;
		}

		/// <summary>The tip of a control: under the pointer while hovered, under the control while it holds the ring.</summary>
		private static void Tip(string tip, bool hover, bool focused)
		{
			if (tip == null) return;
			if (hover) SetTip(tip);
			else if (focused) SetFocusTip(tip);
		}

		private static bool frameTipFocus, shownTipFocus;

		/// <summary>
		/// Call last in OnGUI: the hovered control's tip, after a short rest, next to the pointer (or the focused control's,
		/// under it). Long tips wrap.
		/// </summary>
		public static void DrawTooltip()
		{
			if (Event.current.type != EventType.Repaint) return;
			DrawNavRing();
			if (frameTip != shownTip || frameTipFocus != shownTipFocus)
			{
				shownTip = frameTip;
				shownTipFocus = frameTipFocus;
				tipSince = Time.unscaledTime;
			}
			frameTip = null;
			if (shownTip == null || Time.unscaledTime - tipSince < 0.45f) return;
			float maxText = Mathf.Min(420f, Full.width - 48f);
			float single = Measure(shownTip, 12);
			bool oneLine = single <= maxText && shownTip.IndexOf('\n') < 0;
			float textW = Mathf.Min(single, maxText);
			float h = oneLine ? 30f : ParagraphHeight(shownTip, 12, textW) + 12f;
			float w = textW + 22f;
			Rect r;
			if (shownTipFocus && navHasFocus)
			{
				Vector2 a = GUIUtility.ScreenToGUIPoint(navFocusRect.min), b = GUIUtility.ScreenToGUIPoint(navFocusRect.max);
				r = new Rect((a.x + b.x) / 2f - w / 2f, b.y + 12f, w, h);
				if (r.yMax > Full.yMax - 4f) r.y = a.y - h - 12f;
			}
			else
			{
				Vector2 m = ScreenToGui(Input.mousePosition);
				r = new Rect(m.x + 12f, m.y + 22f, w, h);
				if (r.yMax > Full.yMax - 4f) r.y = m.y - h - 8f;
			}
			r.x = Mathf.Clamp(r.x, Full.x + 4f, Full.xMax - w - 4f);
			Round(new Rect(r.x, r.y + 2f, r.width, r.height), 10f, new Color(0f, 0f, 0f, 0.18f));
			Round(r, 10f, SlateDeep);
			if (oneLine) Text(r, shownTip, 12, Color.white, false, TextAnchor.MiddleCenter);
			else Paragraph(new Rect(r.x + 11f, r.y + 6f, textW, h - 12f), shownTip, 12, Color.white);
		}

		// ------------------------------------------------------------------ row layout

		/// <summary>Lays a toolbar out by hand: items taken from the left or the right end of one line.</summary>
		public struct Row
		{
			public float X;
			public float Right;
			public readonly float Y;
			public readonly float H;
			public readonly float Gap;

			public Row(float x, float right, float y, float h, float gap)
			{
				X = x;
				Right = right;
				Y = y;
				H = h;
				Gap = gap;
			}

			public Row(Rect r, float gap) : this(r.x, r.xMax, r.y, r.height, gap)
			{
			}

			public float Free => Right - X;

			public Rect Left(float width, float height = -1f)
			{
				float h = height > 0f ? height : H;
				Rect r = new Rect(X, Y + (H - h) / 2f, width, h);
				X += width + Gap;
				return r;
			}

			public Rect FromRight(float width, float height = -1f)
			{
				float h = height > 0f ? height : H;
				Right -= width;
				Rect r = new Rect(Right, Y + (H - h) / 2f, width, h);
				Right -= Gap;
				return r;
			}

			/// <summary>What is left between the two ends.</summary>
			public Rect Rest(float height = -1f)
			{
				float h = height > 0f ? height : H;
				return new Rect(X, Y + (H - h) / 2f, Mathf.Max(0f, Right - X), h);
			}

			public void Space(float width) => X += width;

			public void Separator()
			{
				Fill(new Rect(X + 2f, Y + H * 0.22f, 1f, H * 0.56f), HairlineStrong);
				X += 5f + Gap;
			}

			public void SeparatorFromRight()
			{
				Right -= 5f;
				Fill(new Rect(Right + 2f, Y + H * 0.22f, 1f, H * 0.56f), HairlineStrong);
				Right -= Gap;
			}
		}

		/// <summary>Lays content out by hand from the top down: each item takes a full-width strip.</summary>
		public struct Column
		{
			public readonly float X;
			public readonly float W;
			public float Y;

			public Column(float x, float y, float w)
			{
				X = x;
				Y = y;
				W = w;
			}

			public Column(Rect r) : this(r.x, r.y, r.width)
			{
			}

			public Rect Take(float height, float gapAfter = 0f)
			{
				Rect r = new Rect(X, Y, W, height);
				Y += height + gapAfter;
				return r;
			}

			public void Space(float height) => Y += height;
		}
	}
}
