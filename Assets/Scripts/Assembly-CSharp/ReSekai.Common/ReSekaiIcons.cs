using System;
using System.Collections.Generic;
using UnityEngine;

namespace ReSekai
{
	public enum ReSekaiIcon
	{
		None, Back, Pencil, Camera, List, Record, Eye, EyeOff, Play, Pause, StepBack, StepForward, ChapterPrev, ChapterNext,
		KeyPrev, KeyNext, KeyAdd, Undo, Redo, Copy, Paste, Trash, ZoomOut, ZoomIn, Fit, ChevronUp, ChevronDown, ChevronLeft,
		ChevronRight, Close, Folder, Plus, Check, Diamond, Search, Mic, Music, Download, Upload, Refresh, Remote, File, Image,
		Warning, Star, StarFilled, Home, GitHub
	}

	/// <summary>
	/// Line icons on a 24-unit grid (the shapes of the mockup's SVGs), rasterised at the screen's pixel size so they
	/// stay sharp at any GUI scale. White with alpha; the caller tints them.
	/// </summary>
	public static class ReSekaiIcons
	{
		private const float Grid = 24f;
		private const float StrokeHalfWidth = 0.9f;

		private static readonly Dictionary<int, Texture2D> cache = new Dictionary<int, Texture2D>();
		private static Glyph[] glyphs;

		/// <summary>Draws the icon <paramref name="size"/> GUI units square, centred in <paramref name="rect"/>.</summary>
		public static void Draw(Rect rect, ReSekaiIcon icon, Color color, float size = 18f)
		{
			if (icon == ReSekaiIcon.None || Event.current.type != EventType.Repaint) return;
			Color tint = ReSekaiGui.Tint(color);
			if (tint.a <= 0.002f) return;
			float scale = ReSekaiGui.Scale;
			int px = Mathf.Clamp(Mathf.RoundToInt(size * scale), 6, 256);
			float side = px / scale;
			// On the device pixel grid, so a texel lands on a pixel.
			float x = Mathf.Round((rect.center.x - side / 2f) * scale) / scale;
			float y = Mathf.Round((rect.center.y - side / 2f) * scale) / scale;
			GUI.DrawTexture(new Rect(x, y, side, side), Get(icon, px), ScaleMode.StretchToFill, true, 0f, tint, 0f, 0f);
		}

		public static Texture2D Get(ReSekaiIcon icon, int px)
		{
			int key = (int)icon * 1024 + px;
			if (cache.TryGetValue(key, out Texture2D tex) && tex != null) return tex;
			if (glyphs == null) glyphs = Build();
			tex = Render(glyphs[(int)icon] ?? new Glyph(), px);
			cache[key] = tex;
			return tex;
		}

		private static Texture2D Render(Glyph g, int px)
		{
			var pixels = new Color32[px * px];
			float unit = Grid / px;
			for (int j = 0; j < px; j++)
			{
				for (int i = 0; i < px; i++)
				{
					var p = new Vector2((i + 0.5f) * unit, (j + 0.5f) * unit);
					float d = float.MaxValue;
					for (int s = 0; s < g.Segments.Count; s++) d = Mathf.Min(d, SegmentDistance(p, g.Segments[s]));
					for (int s = 0; s < g.Rings.Count; s++)
					{
						Vector3 c = g.Rings[s];
						d = Mathf.Min(d, Mathf.Abs(Vector2.Distance(p, c) - c.z));
					}
					float cover = d < float.MaxValue ? Mathf.Clamp01((StrokeHalfWidth - d) / unit + 0.5f) : 0f;
					for (int s = 0; s < g.Discs.Count; s++)
					{
						Vector3 c = g.Discs[s];
						cover = Mathf.Max(cover, Mathf.Clamp01(0.5f - (Vector2.Distance(p, c) - c.z) / unit));
					}
					for (int s = 0; s < g.Fills.Count; s++)
					{
						Vector2[] poly = g.Fills[s];
						float edge = float.MaxValue;
						for (int k = 0; k < poly.Length; k++)
						{
							Vector2 a = poly[k], b = poly[(k + 1) % poly.Length];
							edge = Mathf.Min(edge, SegmentDistance(p, new Vector4(a.x, a.y, b.x, b.y)));
						}
						float signed = Inside(p, poly) ? -edge : edge;
						cover = Mathf.Max(cover, Mathf.Clamp01(0.5f - signed / unit));
					}
					// Texture rows run bottom-up.
					pixels[(px - 1 - j) * px + i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(cover * 255f));
				}
			}
			var tex = new Texture2D(px, px, TextureFormat.RGBA32, false)
			{
				hideFlags = HideFlags.HideAndDontSave,
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear
			};
			tex.SetPixels32(pixels);
			tex.Apply(false, true);
			return tex;
		}

		private static float SegmentDistance(Vector2 p, Vector4 s)
		{
			var a = new Vector2(s.x, s.y);
			var ab = new Vector2(s.z - s.x, s.w - s.y);
			float len = ab.sqrMagnitude;
			float t = len > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len) : 0f;
			return Vector2.Distance(p, a + ab * t);
		}

		private static bool Inside(Vector2 p, Vector2[] poly)
		{
			bool inside = false;
			for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
			{
				if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
				{
					inside = !inside;
				}
			}
			return inside;
		}

		private static Glyph[] Build()
		{
			var g = new Glyph[Enum.GetValues(typeof(ReSekaiIcon)).Length];
			g[(int)ReSekaiIcon.Back] = new Glyph().Line(15, 5, 8, 12, 15, 19);
			g[(int)ReSekaiIcon.ChevronLeft] = new Glyph().Line(15, 6, 9, 12, 15, 18);
			g[(int)ReSekaiIcon.ChevronRight] = new Glyph().Line(9, 6, 15, 12, 9, 18);
			g[(int)ReSekaiIcon.ChevronUp] = new Glyph().Line(6, 15, 12, 9, 18, 15);
			g[(int)ReSekaiIcon.ChevronDown] = new Glyph().Line(6, 9, 12, 15, 18, 9);
			g[(int)ReSekaiIcon.Pencil] = new Glyph().Closed(4, 20, 8, 20, 19, 9, 15, 5, 4, 16).Line(13, 7, 17, 11);
			g[(int)ReSekaiIcon.Camera] = new Glyph().RoundRect(3, 7, 13, 10, 2).Closed(16, 11, 21, 8, 21, 16, 16, 13);
			g[(int)ReSekaiIcon.List] = new Glyph().Line(9, 6, 20, 6).Line(9, 12, 20, 12).Line(9, 18, 20, 18)
				.Disc(4.5f, 6, 1.2f).Disc(4.5f, 12, 1.2f).Disc(4.5f, 18, 1.2f);
			g[(int)ReSekaiIcon.Record] = new Glyph().Ring(12, 12, 8).Disc(12, 12, 3);
			g[(int)ReSekaiIcon.Eye] = new Glyph().Quad(2, 12, 12, 2, 22, 12).Quad(2, 12, 12, 22, 22, 12).Ring(12, 12, 3);
			g[(int)ReSekaiIcon.EyeOff] = new Glyph().Quad(2, 12, 12, 2, 22, 12).Quad(2, 12, 12, 22, 22, 12).Line(4, 4, 20, 20);
			g[(int)ReSekaiIcon.Play] = new Glyph().Fill(8, 5, 19, 12, 8, 19);
			g[(int)ReSekaiIcon.Pause] = new Glyph().Fill(7, 5, 10, 5, 10, 19, 7, 19).Fill(14, 5, 17, 5, 17, 19, 14, 19);
			g[(int)ReSekaiIcon.StepBack] = new Glyph().Line(13, 6, 7, 12, 13, 18).Line(17, 6, 17, 18);
			g[(int)ReSekaiIcon.StepForward] = new Glyph().Line(11, 6, 17, 12, 11, 18).Line(7, 6, 7, 18);
			g[(int)ReSekaiIcon.ChapterPrev] = new Glyph().Line(6, 5, 6, 19).Fill(19, 5, 9, 12, 19, 19);
			g[(int)ReSekaiIcon.ChapterNext] = new Glyph().Line(18, 5, 18, 19).Fill(5, 5, 15, 12, 5, 19);
			g[(int)ReSekaiIcon.KeyPrev] = new Glyph().Line(3, 12, 10, 12).Line(6, 9, 3, 12, 6, 15).Closed(16, 7, 21, 12, 16, 17, 11, 12);
			g[(int)ReSekaiIcon.KeyNext] = g[(int)ReSekaiIcon.KeyPrev].Mirror();
			g[(int)ReSekaiIcon.KeyAdd] = new Glyph().Closed(11, 4, 16, 9, 11, 14, 6, 9).Line(18, 15, 18, 21).Line(15, 18, 21, 18);
			g[(int)ReSekaiIcon.Undo] = new Glyph().Line(9, 14, 4, 9, 9, 4).Line(4, 9, 14, 9).Arc(14, 15, 6, -90f, 90f).Line(14, 21, 11, 21);
			g[(int)ReSekaiIcon.Redo] = g[(int)ReSekaiIcon.Undo].Mirror();
			g[(int)ReSekaiIcon.Copy] = new Glyph().RoundRect(8, 8, 12, 12, 2).Line(16, 8, 16, 5.5f, 14.5f, 4, 5.5f, 4, 4, 5.5f, 4, 14.5f, 5.5f, 16, 8, 16);
			g[(int)ReSekaiIcon.Paste] = new Glyph().RoundRect(6, 5, 12, 16, 2).Line(9, 5, 9, 3, 15, 3, 15, 5);
			g[(int)ReSekaiIcon.Trash] = new Glyph().Line(4, 7, 20, 7).Line(9, 7, 9, 4, 15, 4, 15, 7).Line(6, 7, 7, 20, 17, 20, 18, 7);
			g[(int)ReSekaiIcon.ZoomOut] = new Glyph().Ring(11, 11, 6).Line(8.5f, 11, 13.5f, 11).Line(20, 20, 15.5f, 15.5f);
			g[(int)ReSekaiIcon.ZoomIn] = new Glyph().Ring(11, 11, 6).Line(8.5f, 11, 13.5f, 11).Line(11, 8.5f, 11, 13.5f).Line(20, 20, 15.5f, 15.5f);
			g[(int)ReSekaiIcon.Fit] = new Glyph().Line(4, 9, 4, 4, 9, 4).Line(20, 9, 20, 4, 15, 4).Line(4, 15, 4, 20, 9, 20).Line(20, 15, 20, 20, 15, 20);
			g[(int)ReSekaiIcon.Close] = new Glyph().Line(6, 6, 18, 18).Line(18, 6, 6, 18);
			g[(int)ReSekaiIcon.Folder] = new Glyph().Closed(3, 6.5f, 9, 6.5f, 11, 9, 21, 9, 21, 19, 3, 19);
			g[(int)ReSekaiIcon.Plus] = new Glyph().Line(12, 5, 12, 19).Line(5, 12, 19, 12);
			g[(int)ReSekaiIcon.Check] = new Glyph().Line(5, 12.5f, 10, 17, 19, 7);
			g[(int)ReSekaiIcon.Diamond] = new Glyph().Fill(12, 2.5f, 21.5f, 12, 12, 21.5f, 2.5f, 12);
			g[(int)ReSekaiIcon.Search] = new Glyph().Ring(11, 11, 6.5f).Line(16, 16, 20.5f, 20.5f);
			g[(int)ReSekaiIcon.Mic] = new Glyph().RoundRect(9, 3, 6, 11, 3).Arc(12, 11, 6.5f, 0f, 180f).Line(12, 17.5f, 12, 21);
			g[(int)ReSekaiIcon.Music] = new Glyph().Line(9, 18, 9, 5.5f, 20, 3.5f, 20, 16).Ring(6.5f, 18, 2.5f).Ring(17.5f, 16, 2.5f);
			g[(int)ReSekaiIcon.Download] = new Glyph().Line(12, 4, 12, 15).Line(7.5f, 10.5f, 12, 15, 16.5f, 10.5f).Line(5, 20, 19, 20);
			g[(int)ReSekaiIcon.Upload] = new Glyph().Line(12, 15, 12, 4).Line(7.5f, 8.5f, 12, 4, 16.5f, 8.5f).Line(5, 20, 19, 20);
			g[(int)ReSekaiIcon.Refresh] = new Glyph().Arc(12, 12, 8, 180f, 318f).Line(20.5f, 3.5f, 20.5f, 8, 16, 8)
				.Arc(12, 12, 8, 0f, 138f).Line(3.5f, 20.5f, 3.5f, 16, 8, 16);
			g[(int)ReSekaiIcon.Remote] = new Glyph().Disc(12, 12, 1.8f).Arc(12, 12, 5, -50f, 50f).Arc(12, 12, 5, 130f, 230f)
				.Arc(12, 12, 9, -50f, 50f).Arc(12, 12, 9, 130f, 230f);
			g[(int)ReSekaiIcon.File] = new Glyph().Closed(6, 3, 14, 3, 19, 8, 19, 21, 6, 21).Line(14, 3, 14, 8, 19, 8);
			g[(int)ReSekaiIcon.Image] = new Glyph().RoundRect(3, 5, 18, 14, 2).Ring(8.5f, 10, 1.6f).Line(20.5f, 15, 16, 10.5f, 7.5f, 19);
			g[(int)ReSekaiIcon.Warning] = new Glyph().Closed(12, 3.5f, 21.5f, 20, 2.5f, 20).Line(12, 9.5f, 12, 14).Disc(12, 17, 1.1f);
			g[(int)ReSekaiIcon.Star] = new Glyph().Closed(12, 3.1f, 14.47f, 9.2f, 21.04f, 9.66f, 15.99f, 13.9f, 17.58f, 20.29f, 12, 16.8f, 6.42f, 20.29f, 8.01f, 13.9f, 2.96f, 9.66f, 9.53f, 9.2f);
			g[(int)ReSekaiIcon.StarFilled] = new Glyph().Closed(12, 3.1f, 14.47f, 9.2f, 21.04f, 9.66f, 15.99f, 13.9f, 17.58f, 20.29f, 12, 16.8f, 6.42f, 20.29f, 8.01f, 13.9f, 2.96f, 9.66f, 9.53f, 9.2f).Fill(12, 3.1f, 14.47f, 9.2f, 21.04f, 9.66f, 15.99f, 13.9f, 17.58f, 20.29f, 12, 16.8f, 6.42f, 20.29f, 8.01f, 13.9f, 2.96f, 9.66f, 9.53f, 9.2f);
			g[(int)ReSekaiIcon.Home] = new Glyph().Closed(4, 11, 12, 4, 20, 11, 20, 20, 15, 20, 15, 14, 9, 14, 9, 20, 4, 20);
			g[(int)ReSekaiIcon.GitHub] = new Glyph().Line(9, 19, 7.3f, 19.3f, 6.1f, 19, 5.3f, 18.4f, 4.7f, 17.7f, 4.2f, 17, 3.5f, 16.6f)
				.Line(15, 21, 15, 17.6f, 15, 16.8f, 14.9f, 16.2f, 14.5f, 15.6f, 15.9f, 15.4f, 17.2f, 14.9f, 18.3f, 14.2f, 19.2f, 13.1f, 19.8f, 11.6f, 20, 9.6f,
					19.9f, 8.9f, 19.8f, 8.2f, 19.5f, 7.6f, 19.2f, 6.9f, 18.7f, 6.4f, 18.9f, 5.8f, 19, 5.1f, 18.9f, 4.5f, 18.8f, 3.8f, 18.6f, 3.2f, 17.8f, 3.3f,
					17.1f, 3.5f, 16.3f, 3.8f, 15.2f, 4.5f, 14, 4.2f, 12.7f, 4.1f, 11.5f, 4.1f, 10.2f, 4.2f, 9, 4.5f, 7.9f, 3.8f, 7.1f, 3.5f, 6.4f, 3.2f,
					5.9f, 3.2f, 5.4f, 3.8f, 5.3f, 4.5f, 5.2f, 5.1f, 5.3f, 5.8f, 5.5f, 6.4f, 5, 6.9f, 4.7f, 7.6f, 4.4f, 8.2f, 4.3f, 8.9f, 4.2f, 9.6f,
					4.4f, 11.6f, 5, 13.1f, 5.9f, 14.2f, 7, 14.9f, 8.3f, 15.4f, 9.7f, 15.6f, 9.4f, 15.9f, 9.2f, 16.5f, 9.2f, 17.2f, 9.2f, 21);
			return g;
		}

		private sealed class Glyph
		{
			public readonly List<Vector4> Segments = new List<Vector4>();
			public readonly List<Vector2[]> Fills = new List<Vector2[]>();
			public readonly List<Vector3> Rings = new List<Vector3>();
			public readonly List<Vector3> Discs = new List<Vector3>();

			/// <summary>An open polyline through x0, y0, x1, y1, …</summary>
			public Glyph Line(params float[] xy)
			{
				for (int i = 2; i + 1 < xy.Length; i += 2) Segments.Add(new Vector4(xy[i - 2], xy[i - 1], xy[i], xy[i + 1]));
				return this;
			}

			public Glyph Closed(params float[] xy)
			{
				Line(xy);
				Segments.Add(new Vector4(xy[xy.Length - 2], xy[xy.Length - 1], xy[0], xy[1]));
				return this;
			}

			/// <summary>A filled polygon; its outline is stroked too, which rounds the corners like the SVG's round joins.</summary>
			public Glyph Fill(params float[] xy)
			{
				var poly = new Vector2[xy.Length / 2];
				for (int i = 0; i < poly.Length; i++) poly[i] = new Vector2(xy[2 * i], xy[2 * i + 1]);
				Fills.Add(poly);
				return Closed(xy);
			}

			public Glyph Ring(float x, float y, float r)
			{
				Rings.Add(new Vector3(x, y, r));
				return this;
			}

			public Glyph Disc(float x, float y, float r)
			{
				Discs.Add(new Vector3(x, y, r));
				return this;
			}

			/// <summary>Angles in degrees, y down: -90 is straight up.</summary>
			public Glyph Arc(float cx, float cy, float r, float fromDeg, float toDeg)
			{
				return Line(ArcPoints(cx, cy, r, fromDeg, toDeg, true).ToArray());
			}

			public Glyph Quad(float ax, float ay, float cx, float cy, float bx, float by)
			{
				var xy = new List<float>();
				for (int i = 0; i <= 16; i++)
				{
					float t = i / 16f, u = 1f - t;
					xy.Add(u * u * ax + 2f * u * t * cx + t * t * bx);
					xy.Add(u * u * ay + 2f * u * t * cy + t * t * by);
				}
				return Line(xy.ToArray());
			}

			public Glyph RoundRect(float x, float y, float w, float h, float r)
			{
				var xy = new List<float>();
				xy.AddRange(ArcPoints(x + w - r, y + r, r, -90f, 0f, true));
				xy.AddRange(ArcPoints(x + w - r, y + h - r, r, 0f, 90f, true));
				xy.AddRange(ArcPoints(x + r, y + h - r, r, 90f, 180f, true));
				xy.AddRange(ArcPoints(x + r, y + r, r, 180f, 270f, true));
				return Closed(xy.ToArray());
			}

			/// <summary>The same shapes flipped left to right.</summary>
			public Glyph Mirror()
			{
				var m = new Glyph();
				foreach (Vector4 s in Segments) m.Segments.Add(new Vector4(Grid - s.x, s.y, Grid - s.z, s.w));
				foreach (Vector2[] f in Fills)
				{
					var poly = new Vector2[f.Length];
					for (int i = 0; i < f.Length; i++) poly[i] = new Vector2(Grid - f[i].x, f[i].y);
					m.Fills.Add(poly);
				}
				foreach (Vector3 c in Rings) m.Rings.Add(new Vector3(Grid - c.x, c.y, c.z));
				foreach (Vector3 c in Discs) m.Discs.Add(new Vector3(Grid - c.x, c.y, c.z));
				return m;
			}

			private static List<float> ArcPoints(float cx, float cy, float r, float fromDeg, float toDeg, bool includeEnd)
			{
				var xy = new List<float>();
				int n = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(toDeg - fromDeg) / 10f));
				for (int i = 0; i <= n; i++)
				{
					if (i == n && !includeEnd) break;
					float a = Mathf.Lerp(fromDeg, toDeg, i / (float)n) * Mathf.Deg2Rad;
					xy.Add(cx + r * Mathf.Cos(a));
					xy.Add(cy + r * Mathf.Sin(a));
				}
				return xy;
			}
		}
	}
}
