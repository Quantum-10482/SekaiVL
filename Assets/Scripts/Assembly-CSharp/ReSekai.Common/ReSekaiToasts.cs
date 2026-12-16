using System.Collections.Generic;
using UnityEngine;
using G = ReSekai.ReSekaiGui;

namespace ReSekai
{
	/// <summary>What a message is about: its icon, colour and how long it stays.</summary>
	public enum ReSekaiToastKind
	{
		/// <summary>Plain news: 3.6 s.</summary>
		Info,
		/// <summary>An action worked (已复制, 已保存): 3.6 s, a tick.</summary>
		Success,
		/// <summary>Something to know (离线, a setting lowered): 7.2 s, yellow.</summary>
		Warn,
		/// <summary>Something failed: 8 s or until clicked, red.</summary>
		Error
	}

	/// <summary>
	/// Short messages at the top centre, below the header or the top bar (never over a bottom bar): up to three stacked,
	/// the newest last; each with the icon and colour of its kind, wrapped to at most three lines. A click dismisses one,
	/// and the pointer resting on one stops its clock. The same text again refreshes the one showing instead of stacking.
	/// One instance per screen (the start frame has one, a player HUD makes its own), so a message of the list does not
	/// float over the MV. Draw with <see cref="Draw"/> in OnGUI, after the page and before the tooltip.
	/// </summary>
	public sealed class ReSekaiToasts
	{
		public const float InfoSeconds = 3.6f;
		public const float WarnSeconds = 7.2f;
		public const float ErrorSeconds = 8f;
		public const int MaxShown = 3;
		private const float FadeIn = 0.15f, FadeOut = 0.35f;
		private const int TextSize = 14;

		private sealed class Item
		{
			public string Text;
			public ReSekaiToastKind Kind;
			public float Since, Until;
			public bool Held;
		}

		private readonly List<Item> items = new List<Item>();

		/// <summary>The newest message still showing (for tests and the remote status), or null.</summary>
		public string Latest
		{
			get
			{
				Prune();
				return items.Count > 0 ? items[items.Count - 1].Text : null;
			}
		}

		public bool Showing
		{
			get
			{
				Prune();
				return items.Count > 0;
			}
		}

		/// <summary>The kind a message reads as, for callers that only have the text (出错 / 失败 / 离线 …).</summary>
		public static ReSekaiToastKind Guess(string text)
		{
			if (string.IsNullOrEmpty(text)) return ReSekaiToastKind.Info;
			if (text.StartsWith("出错") || text.Contains("失败") || text.StartsWith("读不了") || text.StartsWith("无法") || text.StartsWith("错误")) return ReSekaiToastKind.Error;
			if (text.StartsWith("离线") || text.StartsWith("有空位") || text.StartsWith("注意")) return ReSekaiToastKind.Warn;
			if (text.StartsWith("已") && !text.StartsWith("已取消") && !text.StartsWith("已是")) return ReSekaiToastKind.Success;
			return ReSekaiToastKind.Info;
		}

		/// <summary>The time a kind stays.</summary>
		public static float SecondsFor(ReSekaiToastKind kind)
		{
			switch (kind)
			{
				case ReSekaiToastKind.Error: return ErrorSeconds;
				case ReSekaiToastKind.Warn: return WarnSeconds;
				default: return InfoSeconds;
			}
		}

		/// <summary>A message of the kind its text reads as (<see cref="Guess"/>).</summary>
		public void Show(string text) => Show(text, Guess(text));

		/// <summary>
		/// A message; <paramref name="seconds"/> 0 or less is the kind's time. The same text as the newest one refreshes it
		/// (new time and kind, no second copy).
		/// </summary>
		public void Show(string text, ReSekaiToastKind kind, float seconds = 0f)
		{
			if (string.IsNullOrEmpty(text)) return;
			Prune();
			float now = Time.unscaledTime;
			float until = now + (seconds > 0f ? seconds : SecondsFor(kind));
			Item last = items.Count > 0 ? items[items.Count - 1] : null;
			if (last != null && last.Text == text)
			{
				last.Kind = kind;
				last.Until = Mathf.Max(last.Until, until);
				last.Held = false;
				return;
			}
			items.Add(new Item { Text = text, Kind = kind, Since = now, Until = until });
			while (items.Count > MaxShown) items.RemoveAt(0);
		}

		/// <summary>
		/// A message that stays up while it is repeated every frame with changing text (a running count): replaces the
		/// held message's text in place and keeps it at least half a second longer, instead of stacking.
		/// </summary>
		public void Hold(string text, ReSekaiToastKind kind = ReSekaiToastKind.Info)
		{
			if (string.IsNullOrEmpty(text)) return;
			Prune();
			float now = Time.unscaledTime;
			for (int i = items.Count - 1; i >= 0; i--)
			{
				if (!items[i].Held) continue;
				items[i].Text = text;
				items[i].Kind = kind;
				items[i].Until = Mathf.Max(items[i].Until, now + 0.5f);
				return;
			}
			Show(text, kind);
			if (items.Count > 0 && items[items.Count - 1].Text == text) items[items.Count - 1].Held = true;
		}

		/// <summary>Takes every message down.</summary>
		public void Clear() => items.Clear();

		private void Prune()
		{
			float now = Time.unscaledTime;
			items.RemoveAll(i => now >= i.Until);
		}

		/// <summary>
		/// Draws the messages centred in <paramref name="area"/> from <paramref name="top"/> down (GUI units, at the top
		/// level of OnGUI after ReSekaiGui.Begin). <paramref name="maxWidth"/> caps their width; <paramref name="briefSeconds"/>
		/// above 0 shows each for at most that long after it appeared (a player whose bars are hidden). Returns the height
		/// they take (0 when none).
		/// </summary>
		public float Draw(Rect area, float top, float maxWidth = 600f, float briefSeconds = 0f)
		{
			Prune();
			if (items.Count == 0) return 0f;
			bool repaint = Event.current.type == EventType.Repaint;
			float now = Time.unscaledTime;
			float maxW = Mathf.Min(maxWidth, area.width - 32f);
			float y = top;
			Item dismissed = null, paused = null;
			for (int k = 0; k < items.Count; k++)
			{
				Item item = items[k];
				float until = briefSeconds > 0f ? Mathf.Min(item.Until, item.Since + briefSeconds) : item.Until;
				if (now >= until) continue;
				float textMax = maxW - 64f;
				float single = G.Measure(item.Text, TextSize);
				float textW = Mathf.Min(single, textMax);
				float lineH = G.ParagraphHeight("字", TextSize, 200f);
				float textH = Mathf.Min(G.ParagraphHeight(item.Text, TextSize, textW), lineH * 3f);
				float h = Mathf.Max(46f, textH + 22f);
				float w = textW + 64f;
				Rect r = new Rect(area.center.x - w / 2f, y, w, h);
				y += h + 8f;
				// Not a control of the focus ring (a pad or the keyboard never lands on a message): a press on it takes it down.
				Event e = Event.current;
				bool hover = r.Contains(e.mousePosition);
				if (e.type == EventType.MouseDown && e.button == 0 && hover)
				{
					dismissed = item;
					e.Use();
				}
				if (hover && !Application.isMobilePlatform) paused = item;
				if (!repaint) continue;
				bool cut = textH < G.ParagraphHeight(item.Text, TextSize, textW) - 1f;
				if (cut && hover) G.SetTip(item.Text);
				float alpha = Mathf.Clamp01((now - item.Since) / FadeIn) * Mathf.Clamp01((until - now) / FadeOut);
				Color saved = GUI.color;
				GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * alpha);
				// A message is slate with white text wherever it shows: over a page as over the stage picture.
				using (G.Slate())
				{
					Color tint = TintOf(item.Kind);
					float radius = Mathf.Min(23f, h / 2f);
					G.Drop(r, radius, 3f, new Color(0f, 0f, 0f, 0.18f));
					G.Round(r, radius, new Color(G.SlateDeep.r, G.SlateDeep.g, G.SlateDeep.b, 0.97f));
					G.RoundOutline(r, radius, 1.5f, item.Kind == ReSekaiToastKind.Info || item.Kind == ReSekaiToastKind.Success ? G.OverlayEdge : G.Alpha(tint, 0.8f));
					Rect icon = new Rect(r.x + 14f, r.y, 22f, h);
					if (item.Kind == ReSekaiToastKind.Info) G.Dot(icon.center.x, r.center.y, 4f, tint);
					else ReSekaiIcons.Draw(icon, item.Kind == ReSekaiToastKind.Success ? ReSekaiIcon.Check : ReSekaiIcon.Warning, tint, 18f);
					Rect text = new Rect(r.x + 44f, r.y + (h - textH) / 2f, textW + 4f, textH);
					if (textH <= lineH + 1f) G.Text(text, item.Text, TextSize, G.TextColor);
					else G.Paragraph(text, item.Text, TextSize, G.TextColor);
				}
				GUI.color = saved;
			}
			if (dismissed != null) items.Remove(dismissed);
			// The pointer resting on a message holds it (its clock stops while hovered).
			if (paused != null && repaint) paused.Until = Mathf.Max(paused.Until, now + FadeOut + 0.05f);
			return y - top;
		}

		private static Color TintOf(ReSekaiToastKind kind)
		{
			switch (kind)
			{
				case ReSekaiToastKind.Error: return G.CutColor;
				case ReSekaiToastKind.Warn: return G.WarnColor;
				default: return G.OnSlate ? Color.Lerp(G.AccentColor, Color.white, 0.35f) : G.AccentColor;
			}
		}
	}
}
