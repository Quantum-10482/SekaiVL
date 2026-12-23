using System;
using UnityEngine;
using G = global::ReSekai.ReSekaiGui;
using Look = global::ReSekai.ReSekaiGui.Look;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// The 练习 drawer and the practice marks on the time bar: the loop with its two handles, bookmarks, the count-down
	/// before a repeat, and the practice keys. The practice state itself is <see cref="ReSekaiPractice"/>.
	/// </summary>
	public partial class ReSekaiPlayerHud
	{
		private const string BookmarkFieldName = "bookmark_name";
		private static readonly int LoopStartHint = "ReSekaiLoopStart".GetHashCode();
		private static readonly int LoopEndHint = "ReSekaiLoopEnd".GetHashCode();
		private static readonly string[] LoopButtonLabels = { "起点=现在", "终点=现在", "清除" };
		private static readonly string[] GapLabels = { "不停", "1 秒", "2 秒", "3 秒" };
		/// <summary>The loop's colour on the time bar, apart from the accent of what has played and the keyframes' yellow.</summary>
		private static readonly Color LoopColor = new Color32(0x4E, 0xD6, 0xC4, 0xFF);

		private ReSekaiPractice practice;
		private int loopStartControlId;
		private int loopEndControlId;
		private int selectedBookmark = -1;
		private string bookmarkNameInput = string.Empty;
		private string[] memberLabels;
		private readonly bool[] loopButtonsEnabled = { true, true, true };

		// ------------------------------------------------------------------ keys

		/// <summary>Watching: [ and ] set the loop at the playhead, L switches it, B adds a bookmark, P shows the stage map; M mirrors in any mode.</summary>
		private void HandlePracticeKeys(bool ctrl)
		{
			if (ctrl) return;
			if (ReSekaiInput.KeyDown(KeyCode.M)) ToggleMirror();
			// Editing, the brackets step through keyframes.
			if (editMode) return;
			if (ReSekaiInput.KeyDown(KeyCode.LeftBracket)) SetLoopPoint(true);
			if (ReSekaiInput.KeyDown(KeyCode.RightBracket)) SetLoopPoint(false);
			if (ReSekaiInput.KeyDown(KeyCode.L)) SetLoop(!practice.LoopEnabled);
			if (ReSekaiInput.KeyDown(KeyCode.B)) AddBookmarkHere();
			if (ReSekaiInput.KeyDown(KeyCode.P)) ToggleMap();
		}

		private void ToggleMirror()
		{
			practice.Mirror = !practice.Mirror;
			Toast(practice.Mirror ? "镜像：画面左右翻转（M 切换）" : "镜像已关闭", 2f);
		}

		private string TimeText(long ms) => ReSekaiClock.FormatTimeMs(ms - player.Clock.StartMs);

		private void SetLoopPoint(bool start)
		{
			long now = player.Clock.CurrentTimeMs;
			if (start) practice.SetLoopStart(now);
			else practice.SetLoopEnd(now);
			if (practice.LoopActive) Toast($"循环 {TimeText(practice.LoopStartMs)} – {TimeText(practice.LoopEndMs)}（L 关闭）", 2.5f);
			else Toast($"循环起点 {TimeText(practice.LoopStartMs)}，再按 ] 设终点", 2.5f);
		}

		/// <summary>Switching the loop on outside it starts at its beginning.</summary>
		private void SetLoop(bool on)
		{
			if (!practice.SetLoopEnabled(on))
			{
				Toast("先设循环起点和终点（[ 和 ]，或在「练习」里）", 3f);
				return;
			}
			long now = player.Clock.CurrentTimeMs;
			if (on && (now < practice.LoopStartMs || now >= practice.LoopEndMs)) player.Seek(practice.LoopStartMs);
			Toast(on ? $"循环 {TimeText(practice.LoopStartMs)} – {TimeText(practice.LoopEndMs)}" : "循环已关闭", 2f);
		}

		private void AddBookmarkHere()
		{
			var mark = practice.AddBookmark(player.Clock.CurrentTimeMs);
			Toast($"书签「{mark.label}」{TimeText(mark.timeMs)}", 2f);
		}

		// ------------------------------------------------------------------ count-down

		/// <summary>The play button and Space: from a pause, with the practice switch on, it counts down first.</summary>
		private void PlayOrPause()
		{
			if (practice != null && practice.TryResumeWithCountdown()) return;
			player.TogglePause();
		}

		private void DrawCountdown(Rect area)
		{
			if (!practice.CountingDown || Event.current.type != EventType.Repaint) return;
			ReSekaiCountdown effect = practice.CountdownEffect;
			if (effect != null)
			{
				// The live's own numbers over the whole screen, as in the live. Drawn in pixels, whether or not this call
				// follows the HUD's scale.
				Matrix4x4 matrix = GUI.matrix;
				GUI.matrix = Matrix4x4.identity;
				Graphics.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), effect.Texture, effect.BlendMaterial);
				GUI.matrix = matrix;
				return;
			}
			float remaining = practice.CountdownRemaining;
			int n = Mathf.Max(1, Mathf.CeilToInt(remaining - 0.001f));
			// Each number pops in and settles.
			float t = 1f - (remaining - Mathf.Floor(remaining - 0.001f));
			float size = Mathf.Lerp(150f, 128f, Mathf.Clamp01(t * 4f));
			Rect c = new Rect(area.center.x - size / 2f, area.center.y - size / 2f, size, size);
			G.Round(c, size / 2f, new Color(0f, 0f, 0f, 0.5f));
			G.RoundOutline(c, size / 2f, 3f, LoopColor);
			G.Text(c, n.ToString(), 64, Color.white, true, TextAnchor.MiddleCenter);
			if (!practice.CountdownIsResume) G.ShadowText(new Rect(area.center.x - 160f, c.yMax + 10f, 320f, 24f), "回到循环起点，准备", 14, Color.white, false, TextAnchor.MiddleCenter, true);
		}

		// ------------------------------------------------------------------ time bar

		/// <summary>The loop as a band over the bar and the bookmarks as ticks; drawn under the playhead.</summary>
		private void DrawPracticeMarks(Rect rect, float barY, float barH, Func<long, float> toX)
		{
			if (Event.current.type != EventType.Repaint) return;
			if (practice.HasLoopRange)
			{
				float x0 = toX(practice.LoopStartMs), x1 = toX(practice.LoopEndMs);
				bool active = practice.LoopActive;
				Rect band = new Rect(x0, barY - 4f, Mathf.Max(2f, x1 - x0), barH + 8f);
				G.Round(band, 4f, G.Alpha(LoopColor, active ? 0.3f : 0.12f));
				G.RoundOutline(band, 4f, 1f, G.Alpha(LoopColor, active ? 0.95f : 0.45f));
			}
			foreach (var mark in practice.Bookmarks)
			{
				float x = toX(mark.timeMs);
				G.Fill(new Rect(x - 1f, barY - 5f, 2f, barH + 10f), new Color(1f, 1f, 1f, 0.85f));
			}
		}

		/// <summary>
		/// The A and B handles under the bar: dragging one moves that end of the loop. Taken before the bar's own press,
		/// so a handle wins where they overlap. Returns true when the event was theirs.
		/// </summary>
		private bool LoopHandles(Rect rect, float barY, float barH, double span, Func<long, float> toX)
		{
			Event e = Event.current;
			int hot = GUIUtility.hotControl;
			bool dragging = hot != 0 && (hot == loopStartControlId || hot == loopEndControlId);
			if (!practice.HasLoopRange)
			{
				if (dragging) GUIUtility.hotControl = 0;
				return false;
			}
			float xa = toX(practice.LoopStartMs), xb = toX(practice.LoopEndMs);
			float top = barY + barH + 1f;
			if (e.type == EventType.Repaint)
			{
				DrawLoopHandle(xa, barY, top, "A", hot == loopStartControlId);
				DrawLoopHandle(xb, barY, top, "B", hot == loopEndControlId);
				if (dragging)
				{
					bool start = hot == loopStartControlId;
					long ms = start ? practice.LoopStartMs : practice.LoopEndMs;
					string text = (start ? "循环起点 " : "循环终点 ") + ReSekaiClock.FormatTimeMs(ms - player.Clock.StartMs);
					float w = G.Measure(text, 13) + 24f;
					Rect tip = new Rect(Mathf.Clamp(toX(ms) - w / 2f, rect.x, Mathf.Max(rect.x, rect.xMax - w)), rect.y - 44f, w, 30f);
					G.Round(tip, 15f, G.SlateDeep);
					G.RoundOutline(tip, 15f, 1.5f, LoopColor);
					G.Text(tip, text, 13, Color.white, false, TextAnchor.MiddleCenter);
				}
				return false;
			}
			switch (e.type)
			{
				case EventType.MouseDown:
				{
					if (!GUI.enabled || e.button != 0) return false;
					// Stops above the row of buttons under the panel's bar.
					Rect hitA = new Rect(xa - 16f, top - 4f, 32f, 22f), hitB = new Rect(xb - 16f, top - 4f, 32f, 22f);
					bool onA = hitA.Contains(e.mousePosition), onB = hitB.Contains(e.mousePosition);
					if (!onA && !onB) return false;
					bool start = onA && (!onB || Mathf.Abs(e.mousePosition.x - xa) <= Mathf.Abs(e.mousePosition.x - xb));
					GUIUtility.hotControl = start ? loopStartControlId : loopEndControlId;
					e.Use();
					return true;
				}
				case EventType.MouseDrag:
					if (!dragging) return false;
					float t = Mathf.Clamp01((e.mousePosition.x - rect.x) / rect.width);
					practice.DragLoopEnd(hot == loopStartControlId, player.Clock.StartMs + (long)(t * span));
					e.Use();
					return true;
				case EventType.MouseUp:
					if (!dragging) return false;
					GUIUtility.hotControl = 0;
					practice.Save();
					e.Use();
					return true;
			}
			return false;
		}

		private static void DrawLoopHandle(float x, float barY, float top, string letter, bool held)
		{
			G.Fill(new Rect(x - 0.75f, barY - 4f, 1.5f, top - barY + 6f), LoopColor);
			Rect tab = new Rect(x - 9f, top + 2f, 18f, 15f);
			G.Round(tab, 4f, held ? Color.white : LoopColor);
			G.Text(tab, letter, 10, new Color(0.05f, 0.07f, 0.09f, 1f), true, TextAnchor.MiddleCenter);
		}

		/// <summary>A press near a bookmark or an end of the loop lands exactly on it.</summary>
		private long SnapToPracticeMark(long ms, Rect rect, double span)
		{
			if (practice == null) return ms;
			long reach = (long)(8f / Mathf.Max(1f, rect.width) * span);
			long best = ms, bestGap = reach + 1L;
			void Try(long mark)
			{
				long gap = Math.Abs(mark - ms);
				if (mark >= 0L && gap < bestGap)
				{
					best = mark;
					bestGap = gap;
				}
			}
			foreach (var mark in practice.Bookmarks) Try(mark.timeMs);
			if (practice.HasLoopRange)
			{
				Try(practice.LoopStartMs);
				Try(practice.LoopEndMs);
			}
			return best;
		}

		// ------------------------------------------------------------------ drawer

		private string[] MemberLabels()
		{
			int count = player.CharacterCount;
			if (memberLabels != null && memberLabels.Length == count + 1) return memberLabels;
			memberLabels = new string[count + 1];
			memberLabels[0] = "不选";
			for (int i = 0; i < count; i++) memberLabels[i + 1] = (i + 1).ToString();
			return memberLabels;
		}

		private void DrawPracticeTab(float contentWidth)
		{
			bool mirror = G.LSwitchRow("镜像画面", practice.Mirror, "左右翻转，像照镜子（M）");
			if (mirror != practice.Mirror) practice.Mirror = mirror;
			DrawMapSection();

			G.LSeparator();
			DrawLoopSection();
			G.LSeparator();
			DrawBookmarkSection();
			G.LSeparator();
			DrawMemberSection(contentWidth);
			G.LSeparator();
			G.LHeading("画面干扰");
			bool stickersShown = practice.StickersShown;
			if (practice.HasStickers)
			{
				bool free = ReSekaiPlayerApp.HasOriginalCamera && !player.UseOriginalCamera;
				bool shown = G.LSwitchRow(ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "贴纸和画框"), stickersShown,
					free ? "自由镜头下始终隐藏" : ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "原镜头叠加的贴纸和文字"), false, true);
				if (shown != stickersShown) practice.StickersShown = shown;
			}
			bool effects = G.LSwitchRow("粒子和光斑", practice.EffectsShown, "关闭后动作更清楚", practice.HasStickers, true);
			if (effects != practice.EffectsShown) practice.EffectsShown = effects;
			bool freeCamera = ReSekaiPlayerApp.HasOriginalCamera && !player.UseOriginalCamera;
			bool blur = G.LSwitchRow("景深和模糊", practice.BlurShown, freeCamera ? "自由镜头下始终关闭" : "景深、柔焦、动态模糊和画面扭曲", true);
			if (blur != practice.BlurShown) practice.BlurShown = blur;
		}

		private void DrawLoopSection()
		{
			G.LHeading("区间循环", "[ 起点　] 终点　L 开关");
			Rect card = G.LRect(112f);
			G.Round(card, 14f, G.Raised);
			string state = practice.LoopActive ? "循环中" : practice.HasLoopRange ? "已关闭" : practice.LoopStartMs >= 0L ? "还差终点" : "未设置";
			G.Text(new Rect(card.x + 12f, card.y + 8f, card.width - 24f, 18f), state, 12, practice.LoopActive ? LoopColor : G.TextDim, practice.LoopActive);
			if (practice.HasLoopRange)
			{
				G.Text(new Rect(card.x + 12f, card.y + 8f, card.width - 24f, 18f), "时长 " + ReSekaiClock.FormatTimeMs(practice.LoopEndMs - practice.LoopStartMs), 12, G.TextDim, false, TextAnchor.MiddleRight, false, ReSekaiFont.Mono);
			}
			string a = practice.LoopStartMs >= 0L ? TimeText(practice.LoopStartMs) : "—";
			string b = practice.HasLoopRange ? TimeText(practice.LoopEndMs) : "—";
			float aw = G.Measure(a, 18, false, ReSekaiFont.Mono);
			G.Text(new Rect(card.x + 12f, card.y + 30f, aw + 2f, 28f), a, 18, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			ReSekaiIcons.Draw(new Rect(card.x + 12f + aw + 8f, card.y + 30f, 20f, 28f), ReSekaiIcon.ChevronRight, G.TextFaint, 16f);
			G.Text(new Rect(card.x + 12f + aw + 36f, card.y + 30f, card.width - aw - 60f, 28f), b, 18, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			loopButtonsEnabled[2] = practice.LoopStartMs >= 0L;
			int pick = G.ButtonRow(new Rect(card.x + 12f, card.y + 64f, card.width - 24f, 40f), LoopButtonLabels, null, loopButtonsEnabled, Look.Panel, 12);
			if (pick == 0) SetLoopPoint(true);
			else if (pick == 1) SetLoopPoint(false);
			else if (pick == 2) practice.ClearLoop();

			bool enabled = GUI.enabled;
			GUI.enabled = enabled && practice.HasLoopRange;
			bool on = G.LSwitchRow("循环播放", practice.LoopEnabled, practice.HasLoopRange ? "播到终点后回到起点（L）" : "请先设置起点和终点", false, true);
			GUI.enabled = enabled;
			if (on != practice.LoopEnabled) SetLoop(on);
			Rect gapRow = G.LRect(44f);
			G.Line(new Rect(gapRow.x, gapRow.y, 96f, gapRow.height), "重来前停顿", 12, G.TextDim);
			int gap = G.Segmented(new Rect(gapRow.x + 100f, gapRow.y, gapRow.width - 100f, gapRow.height), GapLabels, Array.IndexOf(ReSekaiPractice.Gaps, practice.GapSec), 12, -1, null, true);
			if (gap >= 0) practice.GapSec = ReSekaiPractice.Gaps[gap];
			G.LCaption("停顿时画面停在起点并倒数，便于摆好起始动作");
			bool resume = G.LSwitchRow("继续播放前倒数", practice.ResumeCountdown, "暂停后按播放，先倒数 3 秒");
			if (resume != practice.ResumeCountdown) practice.ResumeCountdown = resume;
		}

		private void DrawBookmarkSection()
		{
			var marks = practice.Bookmarks;
			G.LHeading($"分段书签 {marks.Count}", Application.isMobilePlatform ? null : "按 B 在当前时间加");
			if (G.LButton("在当前时间加书签", ReSekaiIcon.Plus)) AddBookmarkHere();
			if (marks.Count == 0)
			{
				G.LCaption("按段落（前奏、A 段、副歌等）加书签；点击跳转，右侧按钮循环该段。");
				return;
			}
			long now = player.Clock.CurrentTimeMs;
			int current = -1;
			for (int i = 0; i < marks.Count; i++)
			{
				if (marks[i].timeMs <= now) current = i;
			}
			if (selectedBookmark >= marks.Count) selectedBookmark = -1;
			int remove = -1, loop = -1;
			for (int i = 0; i < marks.Count; i++)
			{
				var mark = marks[i];
				Rect r = GUILayoutUtility.GetRect(10f, 40f, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(40f));
				if (G.ListRow(r, i == current, 0x5B00 + i, r.width - 84f, 10f))
				{
					player.Seek(mark.timeMs);
					selectedBookmark = i;
					bookmarkNameInput = mark.label;
					GUIUtility.keyboardControl = 0;
				}
				G.Text(new Rect(r.x + 12f, r.y, 70f, r.height), TimeText(mark.timeMs), 13, i == current ? G.AccentInk : G.TextDim, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
				G.Line(new Rect(r.x + 84f, r.y, r.width - 84f - 92f, r.height), mark.label, 14, G.TextColor, i == selectedBookmark);
				bool looping = practice.LoopActive && practice.LoopStartMs == mark.timeMs;
				if (G.Button(new Rect(r.xMax - 84f, r.y, 40f, 40f), null, ReSekaiIcon.Refresh, looping ? Look.Tinted : Look.Ghost, looping, "循环这一段（到下一个书签）", radius: 10f)) loop = i;
				if (G.Button(new Rect(r.xMax - 40f, r.y, 40f, 40f), null, ReSekaiIcon.Trash, Look.Ghost, tip: "删除书签", radius: 10f)) remove = i;
			}
			if (loop >= 0)
			{
				practice.LoopSection(loop);
				Toast($"循环「{marks[loop].label}」{TimeText(practice.LoopStartMs)} – {TimeText(practice.LoopEndMs)}", 2.5f);
			}
			if (remove >= 0)
			{
				practice.RemoveBookmark(remove);
				if (selectedBookmark == remove) selectedBookmark = -1;
				else if (selectedBookmark > remove) selectedBookmark--;
			}
			if (selectedBookmark >= 0 && selectedBookmark < marks.Count)
			{
				GUILayout.Space(2f);
				var row = new G.Row(G.LRect(40f), 6f);
				string clean = ReSekaiPractice.CleanLabel(bookmarkNameInput);
				bool enabled = GUI.enabled;
				GUI.enabled = enabled && clean.Length > 0 && clean != marks[selectedBookmark].label;
				if (G.Button(row.FromRight(64f), "改名", ReSekaiIcon.None, Look.Panel, fontSize: 13))
				{
					practice.RenameBookmark(selectedBookmark, clean);
					GUIUtility.keyboardControl = 0;
				}
				GUI.enabled = enabled;
				bookmarkNameInput = G.TextField(row.Rest(), BookmarkFieldName, bookmarkNameInput, 24, "书签名称", ReSekaiIcon.None, ReSekaiFont.Ui, true, TextAnchor.MiddleLeft, 13);
			}
			GUILayout.Space(2f);
			if (G.LButton("清除全部书签", ReSekaiIcon.Trash))
			{
				Ask($"删除这首的全部 {marks.Count} 个书签？", () =>
				{
					practice.ClearBookmarks();
					selectedBookmark = -1;
				});
			}
		}

		private bool nobody;

		/// <summary>A show without performers: decided in the layout pass, so the passes of one frame draw the same rows.</summary>
		private bool NobodyToPick()
		{
			ReSekaiFreeCamera cam = player.FreeCamera;
			if (Event.current.type == EventType.Layout) nobody = player.CharacterCount == 0 && practice.Member < 0 && cam.TrackCharacterIndex < 0 && cam.LockOnCharacterIndex < 0;
			return nobody;
		}

		private void DrawMemberSection(float contentWidth)
		{
			ReSekaiFreeCamera cam = player.FreeCamera;
			if (NobodyToPick())
			{
				G.LHeading("看谁");
				G.LCaption("现在台上没有演出者", (Color?)null);
				return;
			}
			G.LHeading("看谁", "只看一人、镜头跟拍");
			string[] labels = MemberLabels();
			int pick = Crowd ? DrawCrowd(contentWidth, labels[0], practice.Member) : G.LSegmented(labels, practice.Member + 1);
			if (pick >= 0 && pick - 1 != practice.Member)
			{
				practice.SetMember(pick - 1, practice.Solo);
				if (cam.TrackCharacterIndex >= 0)
				{
					if (pick > 0) cam.StartTracking(pick - 1, cam.TrackViewMode);
					else cam.StopTracking();
				}
			}
			// Always one line, so the switches below stay where they are when a member is picked.
			// Asked again each time: in some shows another performer takes the place.
			string who = practice.Member >= 0 ? ReSekaiPractice.MemberName(player.CharacterDataIdOf(practice.Member)) : null;
			string away = practice.Member >= 0 && !OnStageNow(practice.Member) ? " · 现在不在台上" : string.Empty;
			G.LCaption(who != null ? $"{practice.Member + 1} 号 · {who}{away}" : practice.Member >= 0 ? $"{practice.Member + 1} 号{away}" : "请先选择成员，再打开下面的开关",
				practice.Member >= 0 ? G.TextDim : (Color?)null);
			bool enabled = GUI.enabled;
			GUI.enabled = enabled && practice.Member >= 0;
			bool solo = G.LSwitchRow("只显示这个成员", practice.Solo, "其他成员不显示，录制时也一样", false, true);
			bool tracking = cam.TrackCharacterIndex >= 0;
			bool track = G.LSwitchRow("镜头跟拍", tracking, "镜头跟随成员，方向固定朝向舞台", true);
			GUI.enabled = enabled;
			if (solo != practice.Solo) practice.SetMember(practice.Member, solo);
			if (track != tracking) SetTracking(track);
			if (cam.TrackCharacterIndex < 0) return;
			GUILayout.Space(4f);
			int view = G.LSegmented(ReSekaiFreeCamera.TrackViewLabels, (int)cam.TrackViewMode);
			if (view >= 0)
			{
				cam.StartTracking(cam.TrackCharacterIndex, (ReSekaiFreeCamera.TrackView)view);
				cam.ResetTrackAngle();
			}
			cam.TrackDistance = G.LSliderRow("距离", $"{cam.TrackDistance:F1} 米", cam.TrackDistance, ReSekaiFreeCamera.MinTrackDistance, 12f);
			G.LCaption("正面：看脸；背面：在身后，与成员同向");
			G.LCaption(Input.touchSupported
				? "拖动右侧画面或左摇杆左右：环绕；摇杆前后或双指：远近"
				: "拖动画面或 A/D：环绕；W/S 或滚轮：远近；Q/E：升降");
		}

		/// <summary>The free camera follows the chosen member; the content's own camera and the keyframe path give way.</summary>
		private void SetTracking(bool on)
		{
			ReSekaiFreeCamera cam = player.FreeCamera;
			if (!on || practice.Member < 0)
			{
				cam.StopTracking();
				return;
			}
			player.UseOriginalCamera = false;
			Timeline.PathPlaybackEnabled = false;
			cam.StartTracking(practice.Member, cam.TrackViewMode);
		}
	}
}
