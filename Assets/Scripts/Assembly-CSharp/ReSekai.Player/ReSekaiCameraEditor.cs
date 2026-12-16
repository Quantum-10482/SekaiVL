using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using CamKey = ReSekai.ReSekaiReplayTimeline.CameraKeyframe;
using KeyEase = ReSekai.ReSekaiReplayTimeline.KeyEase;
using G = global::ReSekai.ReSekaiGui;
using Look = global::ReSekai.ReSekaiGui.Look;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// Camera editing mode of the HUD: a panel at the bottom with a toolbar, the selected keyframe's settings, the whole
	/// show, and a zoomable keyframe timeline with shots and chapters. Undo / redo, copy / paste of a camera pose, and
	/// named schemes.
	/// </summary>
	public partial class ReSekaiPlayerHud
	{
		private enum TimelineDrag { None, Scrub, Key, Pan }

		private const double MinViewSpanMs = 1000.0;
		private const string SchemeFieldName = "scheme_name";

		private static readonly string[] EaseLabels = { "平滑", "线性", "缓动", "切镜" };
		private static readonly string[] EaseTips =
		{
			"平滑（1）：自然加减速，连着前后关键帧走",
			"线性（2）：匀速直线过去",
			"缓动（3）：从静止慢慢起步，再慢慢停下",
			"切镜（4）：上一个镜头停住，到这一帧直接跳过来"
		};
		private static readonly string[] ZoomLabels = { "−", "+", "本章" };
		private static readonly string[] ZoomTips = { "缩小时间轴（滚轮）", "放大时间轴（滚轮）", "显示整个当前章节" };
		private static readonly string[] HistoryLabels = { "撤销", "重做", "清空" };
		private static readonly ReSekaiIcon[] HistoryIcons = { ReSekaiIcon.Undo, ReSekaiIcon.Redo, ReSekaiIcon.Trash };
		private static readonly double[] RulerSteps = { 100, 200, 500, 1000, 2000, 5000, 10000, 15000, 30000, 60000, 120000, 300000, 600000 };

		private bool editMode;
		private CamKey selectedKey;
		private CamKey copiedPose;
		private double viewStartMs;
		private double viewSpanMs = 30000.0;
		private TimelineDrag timelineDrag;
		private float dragStartX;
		private bool keyMoved;
		private bool offPathShown;
		private string schemeNameInput;
		private List<string> schemeCache;
		private string[] chapterTags;

		private bool IsScrubbing => scrubbing || timelineDrag == TimelineDrag.Scrub;

		private ReSekaiReplayTimeline Timeline => player.ReplayTimeline;

		private void SetEditMode(bool on)
		{
			if (editMode == on) return;
			editMode = on;
			timelineDrag = TimelineDrag.None;
			speedMenuOpen = false;
			volumeMenuOpen = false;
			if (!on) return;
			ReSekaiClock clock = player.Clock;
			viewSpanMs = 30000.0;
			viewStartMs = clock.CurrentTimeMs - viewSpanMs / 3.0;
			ClampView();
			// The path is what is being edited: with it on, every seek shows the shot at that time.
			Timeline.PathPlaybackEnabled = true;
			Toast(Timeline.Keyframes.Count == 0 ? "暂停后摆好机位，按 K 记录关键帧" : "暂停时可以调整机位，按 K 记录；点菱形选中，拖动改时间", 4f);
		}

		private static string EaseLabel(KeyEase ease)
		{
			int i = (int)ease;
			return i >= 0 && i < EaseLabels.Length ? EaseLabels[i] : "线性";
		}

		/// <summary>Text colour for an interpolation name: only a cut stands out.</summary>
		private static Color EaseInk(KeyEase ease) => ease == KeyEase.Cut ? G.DangerText : G.TextDim;

		private long FrameOf(long ms) => (long)Math.Round((ms - player.Clock.StartMs) / ReSekaiReplayTimeline.FrameMs);

		private string FormatEditTime(long ms) => $"{ReSekaiClock.FormatTimeMs(ms - player.Clock.StartMs)}（{FrameOf(ms)}帧）";

		/// <summary>On the 60 fps grid from the start of the show.</summary>
		private long SnapMs(double ms)
		{
			ReSekaiClock clock = player.Clock;
			double frames = Math.Round((ms - clock.StartMs) / ReSekaiReplayTimeline.FrameMs);
			long t = clock.StartMs + (long)Math.Round(frames * ReSekaiReplayTimeline.FrameMs);
			return Math.Max(clock.StartMs, Math.Min(clock.EndMs, t));
		}

		// ------------------------------------------------------------------ view

		private void ClampView()
		{
			ReSekaiClock clock = player.Clock;
			double total = Math.Max(MinViewSpanMs, clock.EndMs - clock.StartMs);
			viewSpanMs = Math.Max(MinViewSpanMs, Math.Min(viewSpanMs, total));
			viewStartMs = Math.Max(clock.StartMs, Math.Min(viewStartMs, clock.StartMs + total - viewSpanMs));
		}

		private void ZoomView(double factor, double pivotMs)
		{
			double fraction = (pivotMs - viewStartMs) / viewSpanMs;
			viewSpanMs *= factor;
			ClampView();
			viewStartMs = pivotMs - fraction * viewSpanMs;
			ClampView();
		}

		private void FitChapter()
		{
			var chapter = Timeline.GetChapterAt(player.Clock.CurrentTimeMs);
			if (chapter == null) return;
			double length = Math.Max(MinViewSpanMs, chapter.endMs - chapter.startMs);
			viewSpanMs = length * 1.04;
			viewStartMs = chapter.startMs - length * 0.02;
			ClampView();
		}

		/// <summary>Keeps the playhead in view: pages along while playing, recentres after a jump.</summary>
		private void FollowPlayhead()
		{
			if (timelineDrag != TimelineDrag.None) return;
			long now = player.Clock.CurrentTimeMs;
			double end = viewStartMs + viewSpanMs;
			if (!player.Clock.IsPaused)
			{
				if (now < viewStartMs || now > viewStartMs + viewSpanMs * 0.95) viewStartMs = now - viewSpanMs * 0.05;
			}
			else if (now < viewStartMs || now > end)
			{
				viewStartMs = now - viewSpanMs * 0.3;
			}
			ClampView();
		}

		// ------------------------------------------------------------------ actions

		private void Select(CamKey key)
		{
			if (key != null) selectedKey = key;
		}

		private void GoToKeyframe(int index)
		{
			if (index >= 0 && index < Timeline.Keyframes.Count) GoToKeyframe(Timeline.Keyframes[index]);
		}

		private void GoToKeyframe(CamKey key)
		{
			if (key == null) return;
			selectedKey = key;
			player.Seek(key.timeMs);
			player.UseOriginalCamera = false;
			player.FreeCamera.SetPoseImmediate(key.Position, key.Rotation, key.fov, key.roll, key.lockOnCharIndex);
		}

		private void JumpKeyframe(int direction)
		{
			long now = player.Clock.CurrentTimeMs;
			var keys = Timeline.Keyframes;
			CamKey target = direction > 0
				? keys.FirstOrDefault(k => k.timeMs > now + ReSekaiReplayTimeline.SameKeyframeMs)
				: keys.LastOrDefault(k => k.timeMs < now - ReSekaiReplayTimeline.SameKeyframeMs);
			if (target != null) GoToKeyframe(target);
			else Toast(direction > 0 ? "后面没有关键帧了" : "前面没有关键帧了", 1.5f);
		}

		private void CaptureAndSelect()
		{
			CamKey key = player.CaptureKeyframe();
			if (key != null) selectedKey = key;
		}

		private void NudgeKey(int direction)
		{
			if (selectedKey == null) return;
			long t = SnapMs(selectedKey.timeMs + direction * ReSekaiReplayTimeline.FrameMs);
			if (t == selectedKey.timeMs) return;
			if (!Timeline.MoveKeyframe(selectedKey, t))
			{
				Toast("那一帧已经有关键帧", 1.5f);
				return;
			}
			player.SaveKeyframes();
		}

		private void SetKeyEase(KeyEase ease)
		{
			if (selectedKey == null) return;
			Timeline.SetEase(selectedKey, ease);
			player.SaveKeyframes();
			if (ease == KeyEase.Cut && Timeline.Keyframes.IndexOf(selectedKey) == 0) Toast("这是第一个关键帧，前面没有镜头可切", 3f);
		}

		private void OverwriteKey()
		{
			if (selectedKey == null) return;
			Select(player.CaptureKeyframeAt(selectedKey.timeMs));
		}

		private void DeleteSelectedKey()
		{
			if (selectedKey == null) return;
			Timeline.RemoveKeyframe(selectedKey);
			selectedKey = null;
			player.SaveKeyframes();
			Toast("已删除关键帧（Ctrl+Z 撤销）", 2f);
		}

		private CamKey CurrentCameraPose()
		{
			ReSekaiFreeCamera cam = player.FreeCamera;
			return new CamKey
			{
				Position = cam.Position,
				Rotation = cam.CurrentRotation,
				fov = cam.FieldOfView,
				roll = cam.Roll,
				lockOnCharIndex = cam.LockOnCharacterIndex
			};
		}

		private void CopyPose()
		{
			copiedPose = selectedKey != null ? selectedKey.Clone() : CurrentCameraPose();
			Toast(selectedKey != null ? $"已复制关键帧 #{Timeline.Keyframes.IndexOf(selectedKey) + 1} 的机位" : "已复制当前机位", 1.5f);
		}

		/// <summary>Puts the copied pose on the camera and records it at the current time.</summary>
		private void PastePose()
		{
			if (copiedPose == null)
			{
				Toast("还没有复制机位", 1.5f);
				return;
			}
			player.UseOriginalCamera = false;
			player.FreeCamera.SetPoseImmediate(copiedPose.Position, copiedPose.Rotation, copiedPose.fov, copiedPose.roll, copiedPose.lockOnCharIndex);
			CaptureAndSelect();
		}

		private void UndoEdit() => History(true);

		private void RedoEdit() => History(false);

		private void History(bool undo)
		{
			long selectedTime = selectedKey?.timeMs ?? long.MinValue;
			int selectedIndex = selectedKey != null ? Timeline.Keyframes.IndexOf(selectedKey) : -1;
			int countBefore = Timeline.Keyframes.Count;
			if (!(undo ? Timeline.Undo() : Timeline.Redo()))
			{
				Toast(undo ? "没有可以撤销的操作" : "没有可以重做的操作", 1.5f);
				return;
			}
			// Same frame if it is still there (a pose edit), else the same place in the list when nothing was added or
			// removed (a move); after undoing an add nothing stays selected.
			selectedKey = selectedTime != long.MinValue ? Timeline.FindAt(selectedTime) : null;
			if (selectedKey == null && selectedIndex >= 0 && Timeline.Keyframes.Count == countBefore) selectedKey = Timeline.Keyframes[selectedIndex];
			player.SaveKeyframes();
			Toast($"{(undo ? "已撤销" : "已重做")}（{Timeline.Keyframes.Count} 个关键帧）", 1.5f);
		}

		/// <summary>Editing shortcuts; the caller has already ruled out typing, dialogs and recording.</summary>
		private void HandleEditKeys(bool ctrl, bool shift)
		{
			if (ctrl && ReSekaiInput.KeyDown(KeyCode.Z)) History(!shift);
			if (ctrl && ReSekaiInput.KeyDown(KeyCode.Y)) RedoEdit();
			if (!editMode) return;
			if (ReSekaiInput.KeyDown(KeyCode.Delete) || ReSekaiInput.KeyDown(KeyCode.Backspace)) DeleteSelectedKey();
			if (ctrl && ReSekaiInput.KeyDown(KeyCode.C)) CopyPose();
			if (ctrl && ReSekaiInput.KeyDown(KeyCode.V)) PastePose();
			if (ReSekaiInput.KeyDown(KeyCode.LeftBracket)) JumpKeyframe(-1);
			if (ReSekaiInput.KeyDown(KeyCode.RightBracket)) JumpKeyframe(1);
			if (!ctrl && selectedKey != null)
			{
				if (ReSekaiInput.KeyDown(KeyCode.Alpha1)) SetKeyEase(KeyEase.Smooth);
				if (ReSekaiInput.KeyDown(KeyCode.Alpha2)) SetKeyEase(KeyEase.Linear);
				if (ReSekaiInput.KeyDown(KeyCode.Alpha3)) SetKeyEase(KeyEase.Ease);
				if (ReSekaiInput.KeyDown(KeyCode.Alpha4)) SetKeyEase(KeyEase.Cut);
			}
		}

		// ------------------------------------------------------------------ panel

		/// <summary>Shorter on low screens (phones in landscape), so some stage stays visible.</summary>
		private static float EditPanelHeight(Rect area) => area.height < 560f ? 220f : 294f;

		private static Rect EditPanelRect(Rect area, Rect stage)
		{
			float h = EditPanelHeight(area);
			return new Rect(stage.x, area.yMax - Margin - h, stage.width, h);
		}

		private void DrawCameraEditor(Rect panel)
		{
			Claim(panel);
			// The editor lies on the picture like the play bar: slate, everything in it in the slate palette.
			using var onSlate = G.Slate();
			G.Round(panel, 24f, G.OverlayFill);
			G.RoundOutline(panel, 24f, 1.5f, G.OverlayEdge);
			if (Event.current.type == EventType.Layout) offPathShown = player.IsCameraOffPath;
			if (selectedKey != null && !Timeline.Keyframes.Contains(selectedKey)) selectedKey = null;

			bool compact = panel.height < 260f;
			float gap = compact ? 6f : 10f;
			var col = new G.Column(panel.x + 18f, panel.y + (compact ? 8f : 14f), panel.width - 36f);
			DrawEditTools(col.Take(compact ? 36f : 44f, gap), panel.width);
			DrawKeyInspector(col.Take(compact ? 40f : 52f, gap), panel.width);
			DrawOverview(col.Take(compact ? 12f : 14f, gap));
			DrawTimeline(new Rect(col.X, col.Y, col.W, panel.yMax - (compact ? 10f : 16f) - col.Y));
		}

		private void DrawEditTools(Rect line, float panelWidth)
		{
			ReSekaiClock clock = player.Clock;
			ReSekaiReplayTimeline tl = Timeline;
			bool narrow = panelWidth < 1000f, tiny = panelWidth < 800f;
			float h = line.height, bh = h - 4f;
			var row = new G.Row(line.x, line.xMax, line.y, h, 6f);
			bool paused = clock.IsPaused;
			string playText = tiny ? null : paused ? "播放" : "暂停";
			float playW = tiny ? h + 10f : G.ButtonWidth("播放", ReSekaiIcon.Play, 14, h, null, ReSekaiIcon.None, null, true, 16f);
			if (G.Button(row.Left(playW), playText, paused ? ReSekaiIcon.Play : ReSekaiIcon.Pause, Look.Accent, tip: "播放 / 暂停（空格）", fontSize: 14, radius: h / 2f)) player.TogglePause();
			DrawStepButton(row.Left(bh, bh), -1, Look.Panel);
			DrawStepButton(row.Left(bh, bh), 1, Look.Panel);
			row.Separator();
			if (G.Button(row.Left(bh, bh), null, ReSekaiIcon.KeyPrev, Look.Panel, tip: "上一个关键帧（[）")) JumpKeyframe(-1);
			if (G.Button(row.Left(bh, bh), null, ReSekaiIcon.KeyNext, Look.Panel, tip: "下一个关键帧（]）")) JumpKeyframe(1);
			string keyText = tiny ? null : narrow ? "关键帧" : "记录关键帧";
			string keyCap = tiny ? null : "K";
			if (KeyButton(row.Left(KeyButtonWidth(keyText, keyCap, true), bh), keyText, keyCap, true, "在当前时间记录机位（K）")) CaptureAndSelect();
			row.Separator();
			bool enabled = GUI.enabled;
			GUI.enabled = enabled && tl.CanUndo;
			if (G.Button(row.Left(bh, bh), null, ReSekaiIcon.Undo, Look.Ghost, tip: "撤销（Ctrl+Z）")) UndoEdit();
			GUI.enabled = enabled && tl.CanRedo;
			if (G.Button(row.Left(bh, bh), null, ReSekaiIcon.Redo, Look.Ghost, tip: "重做（Ctrl+Y）")) RedoEdit();
			GUI.enabled = enabled;
			if (G.Button(row.Left(bh, bh), null, ReSekaiIcon.Copy, Look.Ghost, tip: "复制机位（Ctrl+C）")) CopyPose();
			GUI.enabled = enabled && copiedPose != null;
			if (G.Button(row.Left(bh, bh), null, ReSekaiIcon.Paste, Look.Ghost, tip: "把复制的机位记到当前时间（Ctrl+V）")) PastePose();
			GUI.enabled = enabled;

			string pathText = tiny ? "路径" : "镜头路径";
			if (G.SwitchButton(row.FromRight(G.SwitchButtonWidth(pathText, 13), bh), pathText, tl.PathPlaybackEnabled, Look.Ghost, 13, "按关键帧自动运镜"))
			{
				tl.PathPlaybackEnabled = !tl.PathPlaybackEnabled;
			}
			double pivot = IsScrubbing ? scrubTargetMs : clock.CurrentTimeMs;
			int zoom = G.Segmented(row.FromRight(G.SegmentedWidth(ZoomLabels), bh + 2f), ZoomLabels, -1, 13, -1, ZoomTips, true);
			if (zoom == 0) ZoomView(1.6, pivot);
			else if (zoom == 1) ZoomView(1.0 / 1.6, pivot);
			else if (zoom == 2) FitChapter();
		}

		/// <summary>The selected keyframe on a card: where it is, how the camera gets to it, replace, delete.</summary>
		private void DrawKeyInspector(Rect line, float panelWidth)
		{
			ReSekaiReplayTimeline tl = Timeline;
			bool narrow = panelWidth < 1000f, tiny = panelWidth < 800f;
			float bh = line.height >= 50f ? 40f : 32f;
			G.Round(line, 14f, G.Raised);
			var row = new G.Row(line.x + 14f, line.xMax - (line.height - bh) / 2f, line.y, line.height, 8f);
			if (offPathShown)
			{
				string warn = narrow ? "按 K 记录机位" : "机位已改动 · 按 K 记录";
				Rect chip = row.FromRight(G.Measure(warn, 13) + 36f, 28f);
				G.Round(chip, 9f, G.Alpha(G.WarnColor, 0.14f));
				G.Dot(chip.x + 15.5f, chip.center.y, 3.5f, G.WarnColor);
				G.Text(new Rect(chip.x + 25f, chip.y, chip.width - 27f, chip.height), warn, 13, G.WarnColor);
			}
			if (selectedKey == null)
			{
				string hint = tl.Keyframes.Count == 0
					? "暂停后摆好机位，按 K 或「记录关键帧」记下第一个镜头"
					: "点时间轴上的菱形选中关键帧，拖动改时间；滚轮缩放，右键拖动平移";
				G.Line(new Rect(row.X, row.Y, Mathf.Max(0f, row.Free), row.H), hint, 13, G.TextDim);
				return;
			}

			int index = tl.Keyframes.IndexOf(selectedKey);
			Rect mark = row.Left(14f);
			ReSekaiIcons.Draw(mark, ReSekaiIcon.Diamond, G.AccentColor, 18f);
			ReSekaiIcons.Draw(mark, ReSekaiIcon.Diamond, Color.white, 11f);
			string number = tiny && offPathShown ? $"#{index + 1}" : $"关键帧 #{index + 1}";
			G.Text(row.Left(G.Measure(number, 14, true) + 2f), number, 14, G.TextColor, true);
			string time = ReSekaiClock.FormatTimeMs(selectedKey.timeMs - player.Clock.StartMs);
			G.Text(row.Left(G.Measure(time, 14, false, ReSekaiFont.Mono) + 2f), time, 14, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			if (!tiny)
			{
				string frame = $"第 {FrameOf(selectedKey.timeMs)} 帧";
				G.Text(row.Left(G.Measure(frame, 12) + 2f), frame, 12, G.TextDim);
			}
			if (G.Button(row.Left(G.ButtonWidth("提前", ReSekaiIcon.None, 13, bh), bh), "提前", ReSekaiIcon.None, Look.Panel, tip: "提前一帧")) NudgeKey(-1);
			if (G.Button(row.Left(G.ButtonWidth("延后", ReSekaiIcon.None, 13, bh), bh), "延后", ReSekaiIcon.None, Look.Panel, tip: "延后一帧")) NudgeKey(1);

			string delete = tiny ? null : "删除";
			if (G.Button(row.FromRight(G.ButtonWidth(delete, ReSekaiIcon.Trash, 13, bh), bh), delete, ReSekaiIcon.Trash, Look.Danger, tip: "删除关键帧（Delete）"))
			{
				DeleteSelectedKey();
				return;
			}
			string overwrite = narrow ? "覆盖" : "用当前机位覆盖";
			if (G.Button(row.FromRight(G.ButtonWidth(overwrite, ReSekaiIcon.Camera, 13, bh), bh), overwrite, ReSekaiIcon.Camera, Look.Panel, tip: "用现在的机位替换这个关键帧"))
			{
				OverwriteKey();
			}
			int ease = G.Segmented(row.FromRight(G.SegmentedWidth(EaseLabels), bh), EaseLabels, (int)selectedKey.ease, 13, (int)KeyEase.Cut, EaseTips, true);
			if (ease >= 0) SetKeyEase((KeyEase)ease);
			if (!narrow) G.Text(row.FromRight(G.Measure("进入方式", 12) + 2f), "进入方式", 12, G.TextDim);
		}

		/// <summary>The whole show over the timeline, with the time at its right end.</summary>
		private void DrawOverview(Rect line)
		{
			ReSekaiClock clock = player.Clock;
			long shown = (IsScrubbing ? scrubTargetMs : clock.CurrentTimeMs) - clock.StartMs;
			string time = ReSekaiClock.FormatTimeMs(shown) + " / " + ReSekaiClock.FormatClock(clock.EndMs - clock.StartMs);
			float timeW = G.Measure(time, 12, false, ReSekaiFont.Mono) + 4f;
			DrawScrubber(new Rect(line.x, line.y, line.width - timeW - 12f, line.height), true);
			G.Text(new Rect(line.xMax - timeW, line.y - 4f, timeW, line.height + 8f), time, 12, G.TextDim, false, TextAnchor.MiddleRight, false, ReSekaiFont.Mono);
		}

		// ------------------------------------------------------------------ timeline

		private void DrawTimeline(Rect r)
		{
			ReSekaiClock clock = player.Clock;
			Event e = Event.current;
			if (e.type == EventType.Repaint) FollowPlayhead();
			ClampView();

			bool small = r.height < 110f;
			Rect ruler = new Rect(r.x, r.y, r.width, small ? 18f : 22f);
			Rect chapters = new Rect(r.x, ruler.yMax + (small ? 2f : 6f), r.width, small ? 16f : 22f);
			float trackTop = chapters.yMax + (small ? 4f : 8f);
			// Under the track: how the camera gets to each keyframe.
			Rect track = new Rect(r.x, trackTop, r.width, Mathf.Max(24f, r.yMax - 16f - trackTop));
			double start = viewStartMs, span = viewSpanMs, end = start + span;
			float X(double ms) => r.x + (float)((ms - start) / span * r.width);
			double Ms(float x) => start + (x - r.x) / r.width * span;
			bool Visible(double a, double b) => b >= start && a <= end;

			if (e.type == EventType.Repaint)
			{
				long head = IsScrubbing ? scrubTargetMs : clock.CurrentTimeMs;
				bool headShown = Visible(head, head);
				float hx = X(head);
				string tag = headShown ? ReSekaiClock.FormatTimeMs(head - clock.StartMs) : null;
				float tw = headShown ? G.Measure(tag, 11, false, ReSekaiFont.Mono) + 14f : 0f;
				Rect tagRect = new Rect(Mathf.Clamp(hx - tw / 2f, r.x, r.xMax - tw), ruler.y - 3f, tw, 18f);
				DrawRuler(ruler, X, tagRect);
				DrawChapterStrip(chapters, X, Visible);
				DrawShots(track, X, Visible);
				if (headShown)
				{
					G.Fill(new Rect(hx - 1f, ruler.y + 8f, 2f, track.yMax - ruler.y - 8f), G.AccentColor);
					G.Round(tagRect, 6f, G.AccentFill);
					G.Text(tagRect, tag, 11, G.OnAccent, false, TextAnchor.MiddleCenter, false, ReSekaiFont.Mono);
				}
				if (timelineDrag == TimelineDrag.Key && keyMoved && selectedKey != null)
				{
					string text = FormatEditTime(selectedKey.timeMs);
					float w = G.Measure(text, 13) + 24f;
					Rect tip = new Rect(Mathf.Clamp(X(selectedKey.timeMs) - w / 2f, r.x, r.xMax - w), track.y - 34f, w, 28f);
					G.Round(tip, 8f, G.SlateDeep);
					G.RoundOutline(tip, 8f, 1.5f, G.OverlayEdge);
					G.Text(tip, text, 13, G.TextColor, false, TextAnchor.MiddleCenter);
				}
			}
			HandleTimelineInput(r, track, X, Ms);
		}

		/// <summary>Ticks and times; a time that the playhead's own time would cover is left out.</summary>
		private void DrawRuler(Rect ruler, Func<double, float> X, Rect covered)
		{
			ReSekaiClock clock = player.Clock;
			double step = RulerSteps[RulerSteps.Length - 1];
			double wanted = viewSpanMs / Math.Max(1f, ruler.width / 96f);
			for (int i = 0; i < RulerSteps.Length; i++)
			{
				if (RulerSteps[i] >= wanted)
				{
					step = RulerSteps[i];
					break;
				}
			}
			double minor = step / 5.0;
			double first = Math.Ceiling((viewStartMs - clock.StartMs) / minor) * minor + clock.StartMs;
			double end = viewStartMs + viewSpanMs;
			int guard = 0;
			for (double t = first; t <= end && guard < 400; t += minor, guard++)
			{
				long rel = (long)Math.Round(t - clock.StartMs);
				bool major = Math.Abs(rel / step - Math.Round(rel / step)) < 1e-6;
				float x = X(t);
				G.Fill(new Rect(x, major ? ruler.y + 2f : ruler.yMax - 4f, 1f, major ? ruler.height - 2f : 4f), new Color(1f, 1f, 1f, major ? 0.17f : 0.12f));
				if (major)
				{
					long totalCs = rel / 10L;
					string text = step < 1000.0
						? $"{totalCs / 6000L:00}:{totalCs / 100L % 60L:00}.{totalCs / 10L % 10L}"
						: $"{rel / 60000L:00}:{rel / 1000L % 60L:00}";
					float textWidth = step < 1000.0 ? 50f : 36f;
					if (covered.width > 0f && x + 5f < covered.xMax + 3f && x + 5f + textWidth > covered.x - 3f) continue;
					G.Text(new Rect(x + 5f, ruler.y, 70f, ruler.height - 4f), text, 11, G.TextDim, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
				}
			}
			// Frame ticks once a frame is wide enough to aim at.
			double pxPerFrame = ruler.width / viewSpanMs * ReSekaiReplayTimeline.FrameMs;
			if (pxPerFrame >= 6.0)
			{
				double f0 = Math.Ceiling((viewStartMs - clock.StartMs) / ReSekaiReplayTimeline.FrameMs);
				for (double f = f0; clock.StartMs + f * ReSekaiReplayTimeline.FrameMs <= end; f++)
				{
					G.Fill(new Rect(X(clock.StartMs + f * ReSekaiReplayTimeline.FrameMs), ruler.yMax - 2f, 1f, 2f), new Color(1f, 1f, 1f, 0.3f));
				}
			}
		}

		/// <summary>"02 · name" for every chapter that plays; the waits in between keep their bare name.</summary>
		private string ChapterTag(int index)
		{
			var chapters = Timeline.Chapters;
			if (chapterTags == null || chapterTags.Length != chapters.Count)
			{
				chapterTags = new string[chapters.Count];
				int number = 0;
				for (int i = 0; i < chapters.Count; i++)
				{
					chapterTags[i] = chapters[i].isWaitOrFinal ? chapters[i].label : $"{++number:00} · {chapters[i].label}";
				}
			}
			return chapterTags[index];
		}

		private void DrawChapterStrip(Rect strip, Func<double, float> X, Func<double, double, bool> visible)
		{
			var chapters = Timeline.Chapters;
			long now = IsScrubbing ? scrubTargetMs : player.Clock.CurrentTimeMs;
			for (int i = 0; i < chapters.Count; i++)
			{
				var ch = chapters[i];
				if (!visible(ch.startMs, ch.endMs)) continue;
				float x0 = Mathf.Max(strip.x, X(ch.startMs)), x1 = Mathf.Min(strip.xMax, X(ch.endMs));
				if (x1 - x0 < 3f) continue;
				Rect block = new Rect(x0, strip.y, x1 - x0 - 2f, strip.height);
				G.Round(block, 6f, ch.isWaitOrFinal ? G.Alpha(G.Raised, 0.55f) : G.Raised);
				if (block.width < 34f) continue;
				bool current = now >= ch.startMs && now < ch.endMs;
				G.Text(new Rect(block.x + 8f, block.y, block.width - 12f, block.height), ChapterTag(i), 11, current ? G.TextColor : G.TextDim, false, TextAnchor.MiddleLeft, true);
			}
		}

		/// <summary>
		/// A shot runs from its first keyframe to the last one before the next cut: a block. From there the camera holds
		/// still until the cut (or the end of the show): a dashed stretch. Under each keyframe, how the camera gets to it.
		/// </summary>
		private void DrawShots(Rect track, Func<double, float> X, Func<double, double, bool> visible)
		{
			ReSekaiClock clock = player.Clock;
			var keys = Timeline.Keyframes;
			G.Round(track, 10f, G.Ground);
			G.RoundOutline(track, 10f, 1f, G.Hairline);
			float midY = track.y + track.height * 0.62f;
			Rect lane = new Rect(track.x + 3f, track.y + 4f, track.width - 6f, track.height - 8f);

			int shot = 0;
			for (int first = 0; first < keys.Count; shot++)
			{
				int last = first;
				while (last + 1 < keys.Count && keys[last + 1].ease != KeyEase.Cut) last++;
				double a = keys[first].timeMs, b = keys[last].timeMs;
				double holdEnd = last + 1 < keys.Count ? keys[last + 1].timeMs : clock.EndMs;
				if (b > a && visible(a, b)) ShotBlock(lane, X(a), X(b), shot + 1, false, false);
				if (holdEnd > b && visible(b, holdEnd)) ShotBlock(lane, X(b), X(holdEnd), shot + 1, true, b > a);
				first = last + 1;
			}

			float labelFrom = float.MinValue;
			for (int i = 0; i < keys.Count; i++)
			{
				CamKey k = keys[i];
				if (!visible(k.timeMs, k.timeMs)) continue;
				float x = X(k.timeMs);
				bool cut = i > 0 && k.ease == KeyEase.Cut;
				if (cut) G.Fill(new Rect(x - 1f, track.y - 2f, 2f, track.height + 4f), G.CutColor);
				Rect at = new Rect(x - 10f, midY - 10f, 20f, 20f);
				if (k == selectedKey)
				{
					ReSekaiIcons.Draw(at, ReSekaiIcon.Diamond, G.AccentColor, 20f);
					ReSekaiIcons.Draw(at, ReSekaiIcon.Diamond, Color.white, 13f);
				}
				else
				{
					ReSekaiIcons.Draw(at, ReSekaiIcon.Diamond, G.KeyColor, 13f);
				}
				// Names that would run into each other are left out.
				if (i == 0 || x - 20f < labelFrom) continue;
				G.Text(new Rect(x - 30f, track.yMax + 1f, 60f, 15f), EaseLabel(k.ease), 11, EaseInk(k.ease), false, TextAnchor.MiddleCenter);
				labelFrom = x + 20f;
			}
		}

		private static readonly string[] shotNames = new string[64];

		private static void ShotBlock(Rect lane, float x0, float x1, int number, bool hold, bool afterShot)
		{
			x0 = Mathf.Max(lane.x, x0);
			x1 = Mathf.Min(lane.xMax, x1);
			if (x1 - x0 < 3f) return;
			Rect block = new Rect(x0 + 1f, lane.y, x1 - x0 - 2f, lane.height);
			if (hold)
			{
				Color dash = new Color(1f, 1f, 1f, 0.2f);
				G.Dashed(new Rect(block.x, block.y, block.width, 1f), dash);
				G.Dashed(new Rect(block.x, block.yMax - 1f, block.width, 1f), dash);
			}
			else
			{
				G.Round(block, 7f, G.ButtonColor);
			}
			if (block.width < 54f) return;
			string label;
			if (hold && afterShot)
			{
				label = "停住";
			}
			else
			{
				int slot = Mathf.Min(number, shotNames.Length - 1);
				label = shotNames[slot] ?? (shotNames[slot] = $"镜头 {number}");
			}
			G.Text(new Rect(block.x + 8f, block.y + 1f, block.width - 12f, 15f), label, 11, hold ? G.TextFaint : G.TextDim, false, TextAnchor.MiddleLeft, true);
		}

		private CamKey HitKey(Vector2 mouse, Rect track, Func<double, float> X)
		{
			if (mouse.y < track.y - 6f || mouse.y > track.yMax + 6f) return null;
			CamKey best = null;
			float bestDistance = 10f;
			foreach (CamKey k in Timeline.Keyframes)
			{
				float d = Mathf.Abs(X(k.timeMs) - mouse.x);
				if (d < bestDistance || (k == selectedKey && d <= bestDistance + 0.5f))
				{
					best = k;
					bestDistance = d;
				}
			}
			return best;
		}

		private void HandleTimelineInput(Rect area, Rect track, Func<double, float> X, Func<float, double> Ms)
		{
			Event e = Event.current;
			int id = timelineControlId;
			switch (e.GetTypeForControl(id))
			{
				case EventType.ScrollWheel:
					if (!GUI.enabled || !area.Contains(e.mousePosition)) break;
					if (e.shift || Mathf.Abs(e.delta.x) > Mathf.Abs(e.delta.y))
					{
						float amount = Mathf.Abs(e.delta.x) > Mathf.Abs(e.delta.y) ? e.delta.x : e.delta.y;
						viewStartMs += amount * viewSpanMs * 0.04;
						ClampView();
					}
					else
					{
						ZoomView(Math.Pow(1.15, e.delta.y), Ms(e.mousePosition.x));
					}
					e.Use();
					break;
				case EventType.MouseDown:
					if (!GUI.enabled || !area.Contains(e.mousePosition)) break;
					GUIUtility.hotControl = id;
					dragStartX = e.mousePosition.x;
					if (e.button != 0)
					{
						timelineDrag = TimelineDrag.Pan;
					}
					else
					{
						CamKey hit = HitKey(e.mousePosition, track, X);
						if (hit != null)
						{
							selectedKey = hit;
							keyMoved = false;
							timelineDrag = TimelineDrag.Key;
						}
						else
						{
							if (track.Contains(e.mousePosition)) selectedKey = null;
							timelineDrag = TimelineDrag.Scrub;
							ScrubTimeline(Ms(e.mousePosition.x));
						}
					}
					e.Use();
					break;
				case EventType.MouseDrag:
					if (GUIUtility.hotControl != id) break;
					if (timelineDrag == TimelineDrag.Pan)
					{
						viewStartMs -= e.delta.x / area.width * viewSpanMs;
						ClampView();
					}
					else if (timelineDrag == TimelineDrag.Key && selectedKey != null)
					{
						if (!keyMoved && Mathf.Abs(e.mousePosition.x - dragStartX) > 4f)
						{
							keyMoved = true;
							Timeline.BeginDrag();
						}
						if (keyMoved) Timeline.MoveKeyframe(selectedKey, SnapMs(Ms(e.mousePosition.x)));
					}
					else if (timelineDrag == TimelineDrag.Scrub)
					{
						ScrubTimeline(Ms(e.mousePosition.x));
					}
					e.Use();
					break;
				case EventType.MouseUp:
					if (GUIUtility.hotControl != id) break;
					GUIUtility.hotControl = 0;
					FinishTimelineDrag(true);
					e.Use();
					break;
				case EventType.Repaint:
					// Lost the mouse to something else (a dialog, the window losing focus).
					if (timelineDrag != TimelineDrag.None && GUIUtility.hotControl != id) FinishTimelineDrag(false);
					break;
			}
		}

		private void ScrubTimeline(double ms)
		{
			scrubTargetMs = SnapMs(ms);
			player.ScrubPreview(scrubTargetMs);
		}

		private void FinishTimelineDrag(bool released)
		{
			TimelineDrag drag = timelineDrag;
			timelineDrag = TimelineDrag.None;
			if (drag == TimelineDrag.Key && selectedKey != null)
			{
				if (keyMoved)
				{
					Timeline.EndDrag();
					player.SaveKeyframes();
					Toast($"关键帧移到 {FormatEditTime(selectedKey.timeMs)}", 1.5f);
				}
				else if (released)
				{
					GoToKeyframe(selectedKey);
				}
				keyMoved = false;
			}
			else if (drag == TimelineDrag.Scrub && released)
			{
				player.Seek(scrubTargetMs);
			}
		}

		// ------------------------------------------------------------------ keyframe list and schemes (camera drawer)

		private void DrawKeyframeList()
		{
			ReSekaiReplayTimeline tl = Timeline;
			var keyframes = tl.Keyframes;
			G.LHeading($"关键帧 {keyframes.Count}", "自动保存");
			if (!editMode && keyframes.Count == 0) G.LCaption("暂停后摆好机位，按 K 记录。上方「镜头编辑」打开时间轴，可拖动关键帧、设置切镜和进入方式。");
			int remove = -1;
			for (int i = 0; i < keyframes.Count; i++)
			{
				CamKey k = keyframes[i];
				Rect r = GUILayoutUtility.GetRect(10f, 40f, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(40f));
				bool cut = i > 0 && k.ease == KeyEase.Cut;
				bool selected = k == selectedKey;
				if (G.ListRow(r, selected, 0x4B00 + i, r.width - 42f, 10f)) GoToKeyframe(k);
				ReSekaiIcons.Draw(new Rect(r.x + 10f, r.y, 12f, r.height), ReSekaiIcon.Diamond, selected ? (G.OnSlate ? Color.white : G.AccentInk) : cut ? G.CutColor : G.KeyColor, 10f);
				G.Text(new Rect(r.x + 32f, r.y, 76f, r.height), ReSekaiClock.FormatTimeMs(k.timeMs - player.Clock.StartMs), 13, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
				G.Text(new Rect(r.x + 112f, r.y, 80f, r.height), $"视角 {k.fov:F0}°", 12, G.TextDim);
				if (i > 0) G.Text(new Rect(r.xMax - 104f, r.y, 58f, r.height), EaseLabel(k.ease), 12, EaseInk(k.ease), false, TextAnchor.MiddleRight);
				if (G.Button(new Rect(r.xMax - 40f, r.y, 40f, 40f), null, ReSekaiIcon.Trash, Look.Ghost, tip: "删除这个关键帧", radius: 10f)) remove = i;
			}
			if (remove >= 0)
			{
				CamKey k = keyframes[remove];
				tl.RemoveKeyframeAt(remove);
				if (k == selectedKey) selectedKey = null;
				player.SaveKeyframes();
			}
			GUILayout.Space(2f);
			buttonEnabled[0] = tl.CanUndo;
			buttonEnabled[1] = tl.CanRedo;
			buttonEnabled[2] = keyframes.Count > 0;
			int pick = G.LButtonRow(HistoryLabels, HistoryIcons, 40f, buttonEnabled);
			if (pick == 0) UndoEdit();
			else if (pick == 1) RedoEdit();
			else if (pick == 2)
			{
				Ask($"删除全部 {keyframes.Count} 个关键帧？（可以撤销）", () =>
				{
					tl.ClearKeyframes();
					selectedKey = null;
					player.SaveKeyframes();
				});
			}
		}

		private void DrawSchemeSection()
		{
			int liveId = player.ContentId;
			if (liveId <= 0) return;
			G.LSeparator();
			G.LHeading("镜头方案", "留下多个版本，载入后可以撤销");
			if (schemeNameInput == null) schemeNameInput = $"方案 {DateTime.Now:MMdd-HHmm}";
			string clean = ReSekaiReplayTimeline.CleanSchemeName(schemeNameInput);
			var row = new G.Row(G.LRect(40f), 6f);
#if UNITY_STANDALONE || UNITY_EDITOR
			if (G.Button(row.FromRight(40f), null, ReSekaiIcon.Folder, Look.Panel, tip: "打开方案文件夹")) OpenFolder(ReSekaiReplayTimeline.GetSchemeDirectory(liveId));
#endif
			bool enabled = GUI.enabled;
			GUI.enabled = enabled && clean.Length > 0 && Timeline.Keyframes.Count > 0;
			if (G.Button(row.FromRight(G.ButtonWidth("另存为方案", ReSekaiIcon.None, 13, 40f, null, ReSekaiIcon.None, null, false, 14f)), "另存为方案", ReSekaiIcon.None, Look.Panel, fontSize: 13)) SaveScheme(clean);
			GUI.enabled = enabled;
			schemeNameInput = G.TextField(row.Rest(), SchemeFieldName, schemeNameInput, 40, "方案名称", ReSekaiIcon.None, ReSekaiFont.Ui, true, TextAnchor.MiddleLeft, 13);

			if (schemeCache == null) RefreshSchemes();
			if (schemeCache.Count == 0) G.LCaption("还没有保存的方案");
			for (int i = 0; i < schemeCache.Count; i++)
			{
				string scheme = schemeCache[i];
				Rect r = G.LRect(40f);
				G.Round(r, 10f, G.Raised);
				G.Line(new Rect(r.x + 12f, r.y, r.width - 116f, r.height), scheme, 13, G.TextColor);
				if (G.Button(new Rect(r.xMax - 40f - 58f, r.y + 4f, 54f, 32f), "载入", ReSekaiIcon.None, Look.Panel, fontSize: 12))
				{
					Ask($"载入方案「{scheme}」？\n当前关键帧会被替换（可以撤销）。", () => LoadScheme(scheme));
				}
				if (G.Button(new Rect(r.xMax - 40f, r.y, 40f, 40f), null, ReSekaiIcon.Trash, Look.Ghost, tip: "删除方案", radius: 10f))
				{
					Ask($"删除方案「{scheme}」？", () => DeleteScheme(scheme));
				}
			}
		}

		private void RefreshSchemes()
		{
			try
			{
				schemeCache = ReSekaiReplayTimeline.ListSchemes(player.ContentId);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				schemeCache = new List<string>();
			}
		}

		private void SaveScheme(string name)
		{
			if (schemeCache != null && schemeCache.Any(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase)))
			{
				Ask($"方案「{name}」已存在，覆盖它？", () => WriteScheme(name));
				return;
			}
			WriteScheme(name);
		}

		private void WriteScheme(string name)
		{
			try
			{
				Timeline.SaveScheme(player.ContentId, player.ContentTitle, name);
				GUIUtility.keyboardControl = 0;
				schemeNameInput = null;
				Toast($"已保存方案「{name}」", 2f);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				Toast("保存失败：" + ex.Message, 5f);
			}
			schemeCache = null;
		}

		private void LoadScheme(string name)
		{
			try
			{
				Timeline.LoadScheme(player.ContentId, name);
				selectedKey = null;
				Timeline.PathPlaybackEnabled = true;
				player.SaveKeyframes();
				Toast($"已载入方案「{name}」（{Timeline.Keyframes.Count} 个关键帧，可以撤销）", 3f);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				Toast("载入失败：" + ex.Message, 5f);
				schemeCache = null;
			}
		}

		private void DeleteScheme(string name)
		{
			try
			{
				ReSekaiReplayTimeline.DeleteScheme(player.ContentId, name);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				Toast("删除失败：" + ex.Message, 5f);
			}
			schemeCache = null;
		}

		private void OpenFolder(string folder)
		{
			try
			{
				Directory.CreateDirectory(folder);
				Application.OpenURL("file:///" + folder.Replace('\\', '/'));
			}
			catch (Exception ex)
			{
				Toast("打不开：" + ex.Message, 5f);
			}
		}
	}
}
