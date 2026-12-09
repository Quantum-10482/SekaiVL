using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using G = global::ReSekai.ReSekaiGui;
using Look = global::ReSekai.ReSekaiGui.Look;
using ReSekai;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// On-screen controls of the player. Never part of the rendered picture. Camera editing is in ReSekaiCameraEditor.cs,
	/// the drawn controls in ReSekaiGuiKit.cs. What only one app has (chapters, the content's own camera, the stage fade)
	/// is switched by ReSekaiPlayerApp.
	/// Watching: a bar of buttons at the top, the transport in a panel at the bottom, a drawer at the right; all of it
	/// fades out while playing untouched.
	/// </summary>
	public partial class ReSekaiPlayerHud : MonoBehaviour
	{
		private enum Drawer { None, Camera, Chapters, Practice, Output }

		public static readonly float[] Speeds = { 0.25f, 0.5f, 0.75f, 1f, 2f };
		private static readonly string[] ModeLabels = { "MP4", "JPG 序列", "PNG 序列" };
		private static readonly ReSekaiOfflineRecorder.OutputMode[] Modes =
		{
			ReSekaiOfflineRecorder.OutputMode.Video, ReSekaiOfflineRecorder.OutputMode.JpgSequence, ReSekaiOfflineRecorder.OutputMode.PngSequence
		};
		private static readonly string[] SizeLabels = { "720p", "1080p", "1440p", "4K", "8K" };
		private static readonly Vector2Int[] RecordSizes =
			{ new Vector2Int(1280, 720), new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(3840, 2160), new Vector2Int(7680, 4320) };
		private static readonly string[] FpsLabels = { "30 帧", "60 帧" };
		private static readonly string[] QualityTargetLabels = { "观看画质", "录制画质" };
		private static readonly string[] SuperSampleLabels = { "关", "1.5×", "2×", "3×", "4×" };
		private static readonly string[] MsaaLabels = { "关", "2×", "4×", "8×" };
		private static readonly int[] MsaaValues = { 1, 2, 4, 8 };
		private static readonly string[] AnisoLabels = { "关", "2×", "4×", "8×", "16×" };
		private static readonly int[] AnisoValues = { 0, 2, 4, 8, 16 };
		private static readonly string[] CodecLabels = { "H.264", "H.265", "H.265 显卡" };
		private static readonly string[] EncoderPresetLabels = { "快", "中", "慢", "最慢" };
		/// <summary>The last one is always the whole show.</summary>
		private static readonly string[] RangeLabels = ReSekaiPlayerApp.HasChapters
			? new[] { "起点=现在", "终点=现在", "本章节", "全场" } : new[] { "起点=现在", "终点=现在", "整首" };

		// Layout, in GUI units.
		private const float Margin = 16f;
		/// <summary>The round back and hide buttons; the group between them is 4 taller.</summary>
		private const float TopRowHeight = 44f;
		/// <summary>Where the stage's own area starts under the top bar.</summary>
		private const float BelowTopBar = 76f;
		private const float DrawerWidth = 400f;
		/// <summary>A bar narrower than this shows icons instead of labels.</summary>
		private const float CompactWidth = 900f;
		/// <summary>From this width an open drawer takes the full height and the bars make room for it.</summary>
		private const float DockWidth = 1240f;

		private IReSekaiPlayer player;
		private bool hudVisible = true;
		private Drawer drawer = Drawer.None;
		private Vector2 drawerScroll;
		private string toast = string.Empty;
		private float toastAt;
		private float toastUntil;
		// With the controls hidden (often to record the screen) a message goes away sooner, and fades out.
		private const float HiddenToastSec = 1.2f;
		private const float ToastFadeSec = 0.3f;
		private static bool hideHintShown;
		private bool scrubbing;
		private long scrubTargetMs;
		private string confirmText;
		private Action confirmAction;
		private long rangeStartMs = -1L;
		private long rangeEndMs = -1L;
		/// <summary>Height taken at the bottom by the transport controls or the camera editor.</summary>
		private float bottomReserved = 141f;
		private static readonly int ScrubberHint = "ReSekaiScrubber".GetHashCode();
		private static readonly int TimelineHint = "ReSekaiCameraTimeline".GetHashCode();
		private int scrubberControlId;
		private int timelineControlId;
		private bool speedMenuOpen;
		private Rect speedButtonRect;
		/// <summary>Tab of the 画面与录制 drawer: 画面, 画质, 录制.</summary>
		private int outputTab;
		private int qualityTarget;
		// A choice that swaps the drawer's content is taken up at the next layout pass, so that every event is drawn
		// with the controls it was laid out with.
		private int pendingOutputTab = -1;
		private int pendingQualityTarget = -1;
		private float qualitySaveAt = -1f;
		private string[] displayLabels;
		private int[] displayHeights;
		private string[] followLabels;
		private readonly bool[] buttonEnabled = new bool[4];

		// Rectangles the HUD owns, in GUI units. Built while drawing, read by the camera on the next touch.
		private readonly List<Rect> hitRects = new List<Rect>();
		private readonly List<Rect> nextHitRects = new List<Rect>();
		private bool claimEnabled = true;
		private Rect holdUpRect;
		private Rect holdDownRect;

		// While playing untouched the controls fade out; any input brings them back.
		private const float IdleFadeSec = 3f;
		private const float IdleFadeTouchSec = 4f;
		private float hudAlpha = 1f;
		private float lastActivity;
		private Vector3 activityMouse;

		// Hidden HUD: the restore button fades out, and comes back while the pointer is near it or after a tap there.
		private const float RevealAfterHideSec = 1f;
		private const float RevealAfterTapSec = 3f;
		private const float RevealLingerSec = 0.6f;
		private const float CursorIdleSec = 2f;
		private float revealUntil;
		private float restoreAlpha;
		private Vector3 lastMousePosition;
		private float mouseMovedAt;
		private bool cursorHidden;

		// Text fields (recording folder, scheme name). Shortcut keys stay off while one has the keyboard.
		private const string OutputFieldName = "output_dir";
		private string outputDirInput;
		private string focusedField = string.Empty;
		private bool typingInField;

		public void Setup(IReSekaiPlayer owner)
		{
			player = owner;
			practice = gameObject.AddComponent<ReSekaiPractice>();
			practice.Setup(owner, this);
		}

		private void OnDisable()
		{
			if (qualitySaveAt > 0f)
			{
				qualitySaveAt = -1f;
				ReSekaiRenderQuality.Save();
			}
			ShowCursor(true);
			Input.imeCompositionMode = IMECompositionMode.Auto;
		}

		private void SetHudVisible(bool visible)
		{
			if (hudVisible == visible) return;
			hudVisible = visible;
			speedMenuOpen = false;
			float now = Time.unscaledTime;
			if (visible)
			{
				lastActivity = now;
				hudAlpha = 1f;
				ShowCursor(true);
				return;
			}
			revealUntil = now + RevealAfterHideSec;
			restoreAlpha = 1f;
			mouseMovedAt = now;
			lastMousePosition = Input.mousePosition;
			toastUntil = 0f;
			// Once per run: after that the screen goes clean right away.
			if (!hideHintShown) Toast(Application.isMobilePlatform ? "轻点右上角恢复界面" : "鼠标移到右上角或按 H 恢复界面");
			hideHintShown = true;
		}

		/// <summary>Hiding is applied every frame: Unity shows the cursor again when the window regains focus.</summary>
		private void ShowCursor(bool show)
		{
			if (show && !cursorHidden) return;
			cursorHidden = !show;
			Cursor.visible = show;
		}

		/// <summary>A path needs no input method; with one in Chinese mode a typed "\" never reaches the field. Scheme names may be Chinese.</summary>
		private void UpdateImeForField()
		{
			IMECompositionMode wanted = typingInField && focusedField == OutputFieldName ? IMECompositionMode.Off : IMECompositionMode.Auto;
			if (Input.imeCompositionMode != wanted) Input.imeCompositionMode = wanted;
		}

		private static Rect RestoreButtonRect => new Rect(ReSekaiGui.Area.xMax - Margin - 124f, ReSekaiGui.Area.y + Margin + 2f, 124f, TopRowHeight);

		private static Rect RevealZone => new Rect(ReSekaiGui.Area.xMax - 260f, ReSekaiGui.Area.y, 260f, 160f);

		private void UpdateHiddenHud()
		{
			float now = Time.unscaledTime;
			Rect zone = RevealZone;
			if (Application.isMobilePlatform)
			{
				// No hover on a touch screen: a tap in the corner brings the button back for a moment.
				for (int i = 0; i < Input.touchCount; i++)
				{
					Touch touch = Input.GetTouch(i);
					if (touch.phase == TouchPhase.Began && zone.Contains(ReSekaiGui.ScreenToGui(touch.position)))
					{
						revealUntil = now + RevealAfterTapSec;
					}
				}
			}
			else
			{
				Vector3 mouse = Input.mousePosition;
				bool dragging = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
				if (dragging || (mouse - lastMousePosition).sqrMagnitude > 0.25f) mouseMovedAt = now;
				lastMousePosition = mouse;
				// Dragging looks around with the free camera, so only a resting pointer near the corner counts.
				if (!dragging && zone.Contains(ReSekaiGui.ScreenToGui(mouse)))
				{
					revealUntil = Mathf.Max(revealUntil, now + RevealLingerSec);
				}
				ShowCursor(now < revealUntil || now - mouseMovedAt < CursorIdleSec);
			}
			float target = now < revealUntil ? 1f : 0f;
			float speed = target > restoreAlpha ? 8f : 4f;
			restoreAlpha = Mathf.MoveTowards(restoreAlpha, target, speed * Time.unscaledDeltaTime);
		}

		/// <summary>
		/// Fades the controls out after a few seconds of playing with no input, like a video player. Paused, editing,
		/// a drawer open or the pointer resting on a control keep them.
		/// </summary>
		private void UpdateAutoFade()
		{
			float now = Time.unscaledTime;
			Vector3 mouse = Input.mousePosition;
			bool active = Input.touchCount > 0 || Input.anyKeyDown || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2)
				|| Input.mouseScrollDelta.sqrMagnitude > 0f || (mouse - activityMouse).sqrMagnitude > 4f;
			activityMouse = mouse;
			if (active) lastActivity = now;
			bool mobile = Application.isMobilePlatform;
			// The pause before a loop repeats is part of playing: the controls stay away.
			bool keep = (player.Clock.IsPaused && !practice.CountingDown) || editMode || drawer != Drawer.None || confirmText != null || speedMenuOpen || typingInField
				|| IsScrubbing || now - lastActivity < (mobile ? IdleFadeTouchSec : IdleFadeSec) || (!mobile && IsOverUi(mouse));
			hudAlpha = Mathf.MoveTowards(hudAlpha, keep ? 1f : 0f, (keep ? 6f : 2f) * Time.unscaledDeltaTime);
		}

		private void DrawRestoreButton()
		{
			if (restoreAlpha <= 0.01f) return;
			bool usable = restoreAlpha > 0.5f;
			Color previous = GUI.color;
			GUI.color = new Color(previous.r, previous.g, previous.b, previous.a * restoreAlpha);
			Rect rect = usable ? Claim(RestoreButtonRect) : RestoreButtonRect;
			if (ReSekaiGui.Button(rect, "显示界面", ReSekaiIcon.Eye, Look.Overlay, radius: 22f) && usable) SetHudVisible(true);
			GUI.color = previous;
		}

		public void Toast(string message, float seconds = 3f)
		{
			toast = message;
			toastAt = Time.realtimeSinceStartup;
			toastUntil = toastAt + seconds;
		}

		public bool IsOverUi(Vector2 screenPoint)
		{
			if (confirmText != null || IsScrubbing || timelineDrag != TimelineDrag.None) return true;
			Vector2 p = ReSekaiGui.ScreenToGui(screenPoint);
			for (int i = 0; i < hitRects.Count; i++)
			{
				if (hitRects[i].Contains(p)) return true;
			}
			return false;
		}

		public void HandleKeyboard()
		{
			if (typingInField)
			{
				if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
				{
					GUIUtility.keyboardControl = 0;
				}
				return;
			}
			if (Input.GetKeyDown(KeyCode.Escape)) Back();
			if (confirmText != null || player.IsRecorderBusy) return;
			if (Input.GetKeyDown(KeyCode.H)) SetHudVisible(!hudVisible);
			if (Input.GetKeyDown(KeyCode.Space)) PlayOrPause();
			if (Input.GetKeyDown(KeyCode.K)) CaptureAndSelect();
			bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
			bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
			if (ReSekaiPlayerApp.HasOriginalCamera && !ctrl && Input.GetKeyDown(KeyCode.C)) player.UseOriginalCamera = !player.UseOriginalCamera;
			if (Input.GetKeyDown(KeyCode.LeftArrow)) { if (shift) player.Seek(player.Clock.CurrentTimeMs - 5000L); else player.StepFrame(-1); }
			if (Input.GetKeyDown(KeyCode.RightArrow)) { if (shift) player.Seek(player.Clock.CurrentTimeMs + 5000L); else player.StepFrame(1); }
			HandlePracticeKeys(ctrl);
			HandleEditKeys(ctrl, shift);
		}

		private void Update()
		{
			if (qualitySaveAt > 0f && Time.unscaledTime >= qualitySaveAt && !Input.GetMouseButton(0))
			{
				qualitySaveAt = -1f;
				ReSekaiRenderQuality.Save();
			}
			if (player.Phase != ReSekaiPlayerPhase.Ready)
			{
				ShowCursor(true);
				// The controls show for a while once the show starts.
				lastActivity = Time.unscaledTime;
				if (Input.GetKeyDown(KeyCode.Escape)) player.ReturnToDashboard();
				return;
			}
			UpdateAutoFade();
			CheckPreviewFit();
			if (player.IsRecorderBusy)
			{
				ShowCursor(true);
			}
			else if (hudVisible)
			{
				// Faded out while playing: the pointer goes too, until it moves.
				ShowCursor(hudAlpha > 0.01f || Application.isMobilePlatform);
			}
			else
			{
				UpdateHiddenHud();
			}
			// A text field keeps the keyboard until something else is clicked; a click on the stage counts too.
			bool fieldShown = hudVisible && !player.IsRecorderBusy && drawer == (focusedField == OutputFieldName ? Drawer.Output : focusedField == BookmarkFieldName ? Drawer.Practice : Drawer.Camera);
			if (typingInField && (!fieldShown || ((Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) && !IsOverUi(Input.mousePosition))))
			{
				GUIUtility.keyboardControl = 0;
				typingInField = false;
			}
			UpdateImeForField();
			player.FreeCamera.InputLocked = player.IsVideoRendering || confirmText != null || typingInField;
			// Raw touches, so holding a button works while another finger looks around.
			float vertical = 0f;
			if (hudVisible)
			{
				if (Input.touchCount > 0)
				{
					for (int i = 0; i < Input.touchCount; i++)
					{
						Vector2 p = ReSekaiGui.ScreenToGui(Input.GetTouch(i).position);
						if (holdUpRect.Contains(p)) vertical += 1f;
						if (holdDownRect.Contains(p)) vertical -= 1f;
					}
				}
				else if (Input.GetMouseButton(0))
				{
					Vector2 p = ReSekaiGui.ScreenToGui(Input.mousePosition);
					if (holdUpRect.Contains(p)) vertical += 1f;
					if (holdDownRect.Contains(p)) vertical -= 1f;
				}
			}
			player.FreeCamera.HoldVertical = vertical;
		}

		/// <summary>Android back / Escape: closes the innermost thing first, leaving asks.</summary>
		private void Back()
		{
			if (confirmText != null) { confirmText = null; return; }
			if (player.IsRecorderBusy) { Ask("停止录制？", player.Recorder.Cancel); return; }
			if (!hudVisible) { SetHudVisible(true); return; }
			if (speedMenuOpen) { speedMenuOpen = false; return; }
			if (drawer != Drawer.None) { drawer = Drawer.None; return; }
			if (editMode) { SetEditMode(false); return; }
			Ask(ReSekaiPlayer.Words("退出", ReSekaiPlayerApp.Noun, "，返回列表？"), player.ReturnToDashboard);
		}

		private void Ask(string text, Action action)
		{
			confirmText = text;
			confirmAction = action;
		}

		/// <summary>Marks a rectangle as the HUD's, so the camera leaves touches there alone. Not while faded out.</summary>
		private Rect Claim(Rect rect)
		{
			if (claimEnabled && Event.current.type == EventType.Repaint) nextHitRects.Add(rect);
			return rect;
		}

		private void OnGUI()
		{
			ReSekaiGui.Begin();
			focusedField = GUI.GetNameOfFocusedControl();
			typingInField = focusedField == OutputFieldName || focusedField == SchemeFieldName || focusedField == BookmarkFieldName;
			switch (player.Phase)
			{
				// SekaiMV: while loading, the game's own MV start (song title, loading) is on screen, as in the game.
				case ReSekaiPlayerPhase.Loading: if (ReSekaiPlayerApp.HasLoadingPanel) DrawLoading(); break;
				case ReSekaiPlayerPhase.Failed: DrawFailure(); break;
				case ReSekaiPlayerPhase.Ready: DrawPlayer(); break;
			}
			ReSekaiGui.End();
			if (Event.current.type == EventType.Repaint)
			{
				hitRects.Clear();
				hitRects.AddRange(nextHitRects);
				nextHitRects.Clear();
			}
		}

		private void DrawLoading()
		{
			G.Fill(G.Full, G.Ground);
			Rect area = G.Area;
			G.Glow(new Rect(area.center.x - 520f, area.center.y - 360f, 1040f, 720f), G.Accent(0.12f));
			float w = Mathf.Min(460f, area.width - 48f);
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - 84f, w, 168f);
			G.Line(new Rect(box.x, box.y, w, 34f), player.ContentTitle, 22, G.TextColor, true, TextAnchor.MiddleCenter);
			G.Line(new Rect(box.x, box.y + 40f, w, 22f), player.LoadingText + "…", 13, G.TextDim, false, TextAnchor.MiddleCenter);
			G.ProgressBar(new Rect(box.x, box.y + 78f, w, 6f), player.LoadingProgress);
			string percent = Mathf.RoundToInt(Mathf.Clamp01(player.LoadingProgress) * 100f) + "%";
			G.Text(new Rect(box.x, box.y + 90f, w, 20f), percent, 12, G.TextFaint, false, TextAnchor.MiddleCenter, false, ReSekaiFont.Mono);
			if (G.Button(new Rect(box.center.x - 60f, box.y + 124f, 120f, 44f), "取消", ReSekaiIcon.None, Look.Line, fontSize: 14)) player.ReturnToDashboard();
		}

		private void DrawFailure()
		{
			G.Fill(G.Full, G.Ground);
			Rect area = G.Area;
			float w = Mathf.Min(640f, area.width - 40f);
			float textHeight = Mathf.Clamp(G.ParagraphHeight(player.FailureText, 14, w - 56f), 44f, Mathf.Max(44f, area.height - 220f));
			float h = 28f + 44f + 16f + textHeight + 24f + 48f + 28f;
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
			G.Panel(box, 20f);
			Rect tile = new Rect(box.x + 28f, box.y + 28f, 44f, 44f);
			G.Round(tile, 12f, G.Alpha(G.CutColor, 0.15f));
			ReSekaiIcons.Draw(tile, ReSekaiIcon.Warning, G.DangerText, 22f);
			G.Line(new Rect(tile.xMax + 14f, tile.y, w - 114f, 44f), ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "加载失败"), 18, G.TextColor, true);
			G.Paragraph(new Rect(box.x + 28f, tile.yMax + 16f, w - 56f, textHeight), player.FailureText, 14, G.TextDim);
			if (G.Button(new Rect(box.xMax - 28f - 148f, box.yMax - 28f - 48f, 148f, 48f), "返回列表", ReSekaiIcon.Back, Look.Accent, fontSize: 15)) player.ReturnToDashboard();
		}

		private void DrawPlayer()
		{
			// Taken first, so a drag keeps its id in every pass even when the panels above gain or lose buttons
			// (selecting a keyframe adds the inspector's).
			scrubberControlId = GUIUtility.GetControlID(ScrubberHint, FocusType.Passive);
			timelineControlId = GUIUtility.GetControlID(TimelineHint, FocusType.Passive);
			loopStartControlId = GUIUtility.GetControlID(LoopStartHint, FocusType.Passive);
			loopEndControlId = GUIUtility.GetControlID(LoopEndHint, FocusType.Passive);
			bool modal = confirmText != null;
			GUI.enabled = !modal;
			Rect area = G.Area;
			if (player.IsRecorderBusy)
			{
				DrawRecorderBanner(area);
			}
			else if (!hudVisible)
			{
				holdUpRect = holdDownRect = Rect.zero;
				DrawRestoreButton();
			}
			else
			{
				DrawHud(area);
			}
			GUI.enabled = true;
			DrawCountdown(area);
			DrawToast(area);
			if (modal) DrawConfirm(area);
			G.DrawTooltip();
		}

		/// <summary>Wide and tall enough for an open drawer to take the full height, with the bars making room for it.</summary>
		private static bool Docks(Rect area) => area.width >= DockWidth && area.height >= 520f;

		/// <summary>Where the top bar and the bottom panel go: the screen less the margin, and less a docked drawer.</summary>
		private Rect StageRect(Rect area)
		{
			float drawerSide = drawer != Drawer.None && Docks(area) ? DrawerWidth + Margin : 0f;
			return new Rect(area.x + Margin, area.y + Margin, area.width - Margin * 2f - drawerSide, area.height - Margin * 2f);
		}

		private static float WatchPanelHeight => ReSekaiPlayerApp.HasChapters ? 125f : 112f;

		private void DrawHud(Rect area)
		{
			bool interactive = hudAlpha > 0.6f;
			if (!interactive) holdUpRect = holdDownRect = Rect.zero;
			if (hudAlpha <= 0.005f) return;
			// Fading: shown, but clicks go to the stage (the first one just brings the controls back).
			Event e = Event.current;
			if (!interactive && (e.isMouse || e.type == EventType.ScrollWheel)) return;

			Color saved = GUI.color;
			GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * hudAlpha);
			claimEnabled = interactive;
			Rect stage = StageRect(area);
			bottomReserved = (editMode ? EditPanelHeight(area) : WatchPanelHeight) + Margin;
			if (speedMenuOpen && !editMode) SpeedMenuInput();

			// The title sits on the picture itself.
			Rect full = G.Full;
			G.Scrim(new Rect(full.x, full.y, full.width, area.y - full.y + 130f), true, 0.55f);

			// On a low screen the drawer lies over the end of the bottom panel: drawn after it, and a press there is the drawer's.
			bool covering = drawer != Drawer.None && CoversBottom(area);
			bool pressUnder = covering && (e.type == EventType.MouseDown || e.type == EventType.ScrollWheel) && DrawerRect(area).Contains(e.mousePosition);
			DrawTopBar(stage);
			DrawMovePad(area, interactive);
			if (drawer != Drawer.None && !covering) DrawDrawer(area);
			if (!pressUnder)
			{
				if (editMode) DrawCameraEditor(EditPanelRect(area, stage));
				else DrawWatchControls(area, stage);
			}
			if (covering) DrawDrawer(area);
			if (speedMenuOpen && !editMode) DrawSpeedMenu();

			GUI.color = saved;
			claimEnabled = true;
		}

		private void DrawRecorderBanner(Rect area)
		{
			holdUpRect = holdDownRect = Rect.zero;
			float w = Mathf.Min(600f, area.width - Margin * 2f);
			Rect box = Claim(new Rect(area.center.x - w / 2f, area.y + Margin, w, 108f));
			G.Round(box, 18f, G.PanelFill);
			G.RoundOutline(box, 18f, 1f, G.Hairline);
			G.Dot(box.x + 27f, box.y + 29f, 5f, G.CutColor);
			G.Line(new Rect(box.x + 42f, box.y + 15f, w - 62f, 28f), player.Recorder.StatusText, 14, G.TextColor, true);
			G.ProgressBar(new Rect(box.x + 20f, box.y + 52f, w - 40f, 6f), player.Recorder.Progress);
			G.Line(new Rect(box.x + 20f, box.y + 64f, w - 150f, 36f), "录制期间请不要切到后台", 12, G.TextDim);
			if (G.Button(new Rect(box.xMax - 16f - 96f, box.y + 64f, 96f, 36f), "停止", ReSekaiIcon.Close, Look.Danger)) Ask("停止录制？已渲染的部分会保留。", player.Recorder.Cancel);
		}

		// ------------------------------------------------------------------ top bar

		private static readonly string[] TopLabels = { "镜头编辑", "镜头", "章节", "练习", "画面与录制" };
		private static readonly ReSekaiIcon[] TopIcons = { ReSekaiIcon.Pencil, ReSekaiIcon.Camera, ReSekaiIcon.List, ReSekaiIcon.Music, ReSekaiIcon.Record };
		private static readonly Drawer[] TopDrawers = { Drawer.None, Drawer.Camera, Drawer.Chapters, Drawer.Practice, Drawer.Output };
		private readonly float[] topWidths = new float[5];

		private void DrawTopBar(Rect stage)
		{
			bool compact = stage.width < CompactWidth;
			float y = stage.y;
			if (G.Button(Claim(new Rect(stage.x, y + 2f, TopRowHeight, TopRowHeight)), null, ReSekaiIcon.Back, Look.Overlay, tip: "返回列表（Esc）", radius: 22f))
			{
				Ask(ReSekaiPlayer.Words("退出", ReSekaiPlayerApp.Noun, "，返回列表？"), player.ReturnToDashboard);
			}
			Rect hide = Claim(new Rect(stage.xMax - TopRowHeight, y + 2f, TopRowHeight, TopRowHeight));
			if (G.Button(hide, null, ReSekaiIcon.EyeOff, Look.Overlay, tip: "隐藏界面（H）", radius: 22f)) SetHudVisible(false);

			// One group for what opens: the camera editor and the drawers.
			float width = 4f;
			for (int i = 0; i < TopLabels.Length; i++)
			{
				bool has = TopDrawers[i] != Drawer.Chapters || ReSekaiPlayerApp.HasChapters;
				topWidths[i] = !has ? 0f : compact ? 40f : G.ButtonWidth(TopLabels[i], TopIcons[i], 13, 40f, null, ReSekaiIcon.None, null, true, 14f);
				if (has) width += topWidths[i] + 4f;
			}
			Rect group = Claim(new Rect(hide.x - 12f - width, y, width, 48f));
			G.Round(group, 16f, G.OverlayFill);
			G.RoundOutline(group, 16f, 1f, G.Hairline);
			float x = group.x + 4f;
			for (int i = 0; i < TopLabels.Length; i++)
			{
				if (topWidths[i] <= 0f) continue;
				Rect r = new Rect(x, group.y + 4f, topWidths[i], 40f);
				x += topWidths[i] + 4f;
				bool isEdit = TopDrawers[i] == Drawer.None;
				bool open = isEdit ? editMode : drawer == TopDrawers[i];
				Look look = open && !isEdit ? Look.Tinted : Look.Ghost;
				if (!G.Button(r, compact ? null : TopLabels[i], TopIcons[i], look, isEdit && open, compact ? TopLabels[i] : null, null, 13, ReSekaiIcon.None, null, open, 12f)) continue;
				if (isEdit) SetEditMode(!editMode);
				else OpenDrawer(open ? Drawer.None : TopDrawers[i]);
			}

			float tx = stage.x + TopRowHeight + 12f;
			float right = group.x - 12f;
			// The mark of the remote control, in front of the group: only its dot when the title would be left with too little.
			float mark = ReSekaiRemote.BadgeWidth();
			if (mark > 0f && right - tx - mark - 12f < 160f) mark = ReSekaiRemote.BadgeWidth(true);
			if (mark > 0f && right - tx >= mark)
			{
				ReSekaiRemote.DrawBadge(new Rect(right - mark, y + 2f + (TopRowHeight - ReSekaiRemote.BadgeHeight) / 2f, mark, ReSekaiRemote.BadgeHeight));
				right -= mark + 12f;
			}
			float tw = Mathf.Max(0f, right - tx);
			string subtitle = editMode ? "镜头编辑 · 暂停时摆好机位，按 K 记录"
				: ReSekaiPlayerApp.HasChapters ? ChapterSubtitle(Timeline.GetChapterAt(player.Clock.CurrentTimeMs)) : player.Subtitle;
			if (!editMode && practice.Mirror) subtitle = "镜像 · " + subtitle;
			if (Event.current.type != EventType.Repaint) return;
			// On a phone the member list runs into the buttons: end it in an ellipsis rather than cut a name in half.
			G.ShadowText(new Rect(tx, y + 3f, tw, 22f), G.Fit(player.ContentTitle, tw, 15, true), 15, G.TextColor, true, TextAnchor.MiddleLeft, true);
			G.ShadowText(new Rect(tx, y + 25f, tw, 18f), G.Fit(subtitle, tw, 12), 12, SubtitleColor, false, TextAnchor.MiddleLeft, true);
		}

		private static readonly Color SubtitleColor = new Color32(0xC9, 0xD0, 0xDB, 0xFF);

		/// <summary>"2 / 5 · label" among the playable chapters.</summary>
		private string ChapterSubtitle(ReSekaiReplayTimeline.ChapterInfo chapter)
		{
			if (chapter == null) return string.Empty;
			if (chapter.isWaitOrFinal) return chapter.label;
			int index = 0, count = 0;
			foreach (var c in Timeline.Chapters)
			{
				if (c.isWaitOrFinal) continue;
				count++;
				if (c == chapter) index = count;
			}
			return index > 0 ? $"{index} / {count} · {chapter.label}" : chapter.label;
		}

		private void OpenDrawer(Drawer target)
		{
			drawer = target;
			drawerScroll = Vector2.zero;
			schemeCache = null;
			speedMenuOpen = false;
			GUIUtility.keyboardControl = 0;
		}

		private void DrawMovePad(Rect area, bool interactive)
		{
			// Desktop has Q/E; on touch the stick appears under the thumb and only up/down need buttons.
			const float size = 48f;
			float y = Mathf.Max(area.y + BelowTopBar, area.yMax - bottomReserved - 2f * size - 28f);
			Rect up = new Rect(area.x + Margin, y, size, size);
			Rect down = new Rect(area.x + Margin, y + size + 8f, size, size);
			holdUpRect = interactive ? Claim(up) : Rect.zero;
			holdDownRect = interactive ? Claim(down) : Rect.zero;
			float hold = player.FreeCamera.HoldVertical;
			PadButton(up, ReSekaiIcon.ChevronUp, hold > 0f);
			PadButton(down, ReSekaiIcon.ChevronDown, hold < 0f);
			ReSekaiFreeCamera cam = player.FreeCamera;
			if (cam.StickActive)
			{
				float r = ReSekaiFreeCamera.StickRadiusPixels / G.Scale;
				Vector2 origin = G.ScreenToGui(cam.StickOrigin);
				Vector2 knob = origin + Vector2.ClampMagnitude(G.ScreenToGui(cam.StickPosition) - origin, r);
				G.Round(new Rect(origin.x - r, origin.y - r, r * 2f, r * 2f), r, new Color(1f, 1f, 1f, 0.12f));
				G.Round(new Rect(knob.x - 18f, knob.y - 18f, 36f, 36f), 18f, new Color(1f, 1f, 1f, 0.45f));
			}
		}

		private static void PadButton(Rect r, ReSekaiIcon icon, bool held)
		{
			G.Round(r, 14f, held ? G.AccentColor : G.OverlayFill);
			if (!held) G.RoundOutline(r, 14f, 1f, G.Hairline);
			ReSekaiIcons.Draw(r, icon, held ? G.OnAccent : G.TextColor, 22f);
		}

		// ------------------------------------------------------------------ watching: transport

		private static string SpeedText(float speed) => $"{speed:0.##}×";

		private static float KeyTailWidth(string tail, bool keyCap) => Mathf.Max(keyCap ? 22f : 28f, G.Measure(tail, 12, false, ReSekaiFont.Mono) + (keyCap ? 12f : 16f));

		private static float KeyButtonWidth(string text, string tail, bool outlined)
		{
			return Mathf.Ceil(14f + 12f + (text != null ? 9f + G.Measure(text, 13) : 0f) + (tail != null ? 9f + KeyTailWidth(tail, outlined) + 8f : 14f));
		}

		/// <summary>
		/// The yellow diamond that stands for a keyframe, a label, and at the end the number of keyframes or the key that
		/// records one. <paramref name="outlined"/>: the editor's toolbar, where it is the main action.
		/// </summary>
		private static bool KeyButton(Rect r, string text, string tail, bool outlined, string tip)
		{
			bool clicked = G.Click(r, outlined ? 0x4B31 : 0x4B32, out bool hover, out bool down);
			if (Event.current.type != EventType.Repaint) return clicked;
			float radius = outlined ? Mathf.Min(12f, r.height * 0.29f) : r.height / 2f;
			G.Round(r, radius, new Color(1f, 1f, 1f, down ? 0.05f : hover ? 0.14f : outlined ? 0f : 0.08f));
			if (outlined) G.RoundOutline(r, radius, 1.5f, G.AccentColor);
			if (hover && tip != null) G.SetTip(tip);
			float x = r.x + 14f;
			ReSekaiIcons.Draw(new Rect(x, r.y, 12f, r.height), ReSekaiIcon.Diamond, G.KeyColor, 12f);
			x += 12f;
			if (text != null) G.Text(new Rect(x + 9f, r.y, r.xMax - x - 9f, r.height), text, 13, G.TextColor);
			if (tail == null) return clicked;
			float tw = KeyTailWidth(tail, outlined);
			float th = outlined ? 22f : 28f;
			Rect t = new Rect(r.xMax - 8f - tw, r.center.y - th / 2f, tw, th);
			G.Round(t, outlined ? 6f : 14f, outlined ? G.ButtonColor : G.Ground);
			G.Text(t, tail, 12, outlined ? G.TextDim : G.KeyColor, false, TextAnchor.MiddleCenter, false, ReSekaiFont.Mono);
			return clicked;
		}

		private void DrawWatchControls(Rect area, Rect stage)
		{
			ReSekaiClock clock = player.Clock;
			ReSekaiReplayTimeline tl = Timeline;
			float h = WatchPanelHeight;
			Rect panel = Claim(new Rect(stage.x, area.yMax - Margin - h, stage.width, h));
			G.Round(panel, 20f, G.Alpha(G.Ground, 0.8f));
			G.RoundOutline(panel, 20f, 1f, G.Hairline);
			bool compact = panel.width < CompactWidth;
			float left = panel.x + 18f, right = panel.xMax - 18f;

			// Time, the show split at its chapters, length.
			long shown = (IsScrubbing ? scrubTargetMs : clock.CurrentTimeMs) - clock.StartMs;
			string now = ReSekaiClock.FormatTimeMs(shown);
			string total = ReSekaiClock.FormatClock(clock.EndMs - clock.StartMs);
			float nowW = G.Measure(now, 14, false, ReSekaiFont.Mono) + 2f, totalW = G.Measure(total, 14, false, ReSekaiFont.Mono) + 2f;
			float top = panel.y + 14f;
			G.Text(new Rect(left, top + 2f, nowW, 22f), now, 14, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			G.Text(new Rect(right - totalW, top + 2f, totalW, 22f), total, 14, G.TextDim, false, TextAnchor.MiddleRight, false, ReSekaiFont.Mono);
			DrawScrubber(new Rect(left + nowW + 14f, top, right - left - nowW - totalW - 28f, h - 86f), false);

			var row = new G.Row(left, right, panel.yMax - 14f - 48f, 48f, 6f);
			if (ReSekaiPlayerApp.HasChapters)
			{
				if (G.Button(row.Left(44f, 44f), null, ReSekaiIcon.ChapterPrev, Look.Soft, tip: "上一章", radius: 22f)) player.JumpChapter(-1);
			}
			// SekaiMV: one song, no chapters to jump between, only back to the start.
			else if (G.Button(row.Left(44f, 44f), null, ReSekaiIcon.ChapterPrev, Look.Soft, tip: "回到开头", radius: 22f)) player.Seek(clock.StartMs);
			if (G.Button(row.Left(44f, 44f), null, ReSekaiIcon.StepBack, Look.Soft, tip: "上一帧（←）", radius: 22f)) player.StepFrame(-1);
			bool paused = clock.IsPaused;
			string playText = compact ? null : paused ? "播放" : "暂停";
			float playW = compact ? 60f : G.ButtonWidth("播放", ReSekaiIcon.Play, 14, 48f, null, ReSekaiIcon.None, null, true, 20f);
			if (G.Button(row.Left(playW), playText, paused ? ReSekaiIcon.Play : ReSekaiIcon.Pause, Look.Accent, tip: "播放 / 暂停（空格）", fontSize: 14, radius: 24f))
			{
				PlayOrPause();
			}
			if (G.Button(row.Left(44f, 44f), null, ReSekaiIcon.StepForward, Look.Soft, tip: "下一帧（→）", radius: 22f)) player.StepFrame(1);
			if (ReSekaiPlayerApp.HasChapters && G.Button(row.Left(44f, 44f), null, ReSekaiIcon.ChapterNext, Look.Soft, tip: "下一章", radius: 22f)) player.JumpChapter(1);

			if (ReSekaiPlayerApp.HasOriginalCamera)
			{
				string originalText = compact ? "原镜头" : ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "原镜头");
				if (G.SwitchButton(row.FromRight(G.SwitchButtonWidth(originalText, 13), 44f), originalText, player.UseOriginalCamera, Look.Soft, 13,
					ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "自带运镜 / 自由镜头（C）"), 22f))
				{
					player.UseOriginalCamera = !player.UseOriginalCamera;
				}
			}
			string pathText = compact ? "路径" : "镜头路径";
			if (G.SwitchButton(row.FromRight(G.SwitchButtonWidth(pathText, 13), 44f), pathText, tl.PathPlaybackEnabled, Look.Soft, 13, "按关键帧自动运镜", 22f))
			{
				tl.PathPlaybackEnabled = !tl.PathPlaybackEnabled;
			}
			string keyText = compact ? null : "关键帧";
			string count = tl.Keyframes.Count.ToString();
			if (KeyButton(row.FromRight(KeyButtonWidth(keyText, count, false), 44f), keyText, count, false, "在当前时间记录机位（K）")) CaptureAndSelect();
			string speedText = SpeedText(clock.PlaybackSpeed);
			speedButtonRect = row.FromRight(G.ButtonWidth(speedText, ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.ChevronDown, null, false, 14f), 44f);
			if (G.Button(speedButtonRect, speedText, ReSekaiIcon.None, speedMenuOpen ? Look.Tinted : Look.Soft, false, speedMenuOpen ? null : "播放速度", null, 14, ReSekaiIcon.ChevronDown, null, null, 22f))
			{
				speedMenuOpen = !speedMenuOpen;
			}
		}

		private const float SpeedItemHeight = 38f;

		private Rect SpeedMenuRect
		{
			get
			{
				float h = Speeds.Length * SpeedItemHeight + 8f;
				return new Rect(speedButtonRect.center.x - 52f, speedButtonRect.y - 8f - h, 104f, h);
			}
		}

		/// <summary>Taken before anything is drawn: the menu lies on top, so what is under it must not see its clicks.</summary>
		private void SpeedMenuInput()
		{
			Event e = Event.current;
			if (e.type != EventType.MouseDown || !GUI.enabled) return;
			Rect menu = SpeedMenuRect;
			if (menu.Contains(e.mousePosition))
			{
				int i = Mathf.Clamp((int)((e.mousePosition.y - menu.y - 4f) / SpeedItemHeight), 0, Speeds.Length - 1);
				SetSpeed(Speeds[Speeds.Length - 1 - i]);
				speedMenuOpen = false;
				e.Use();
			}
			else if (!speedButtonRect.Contains(e.mousePosition))
			{
				speedMenuOpen = false;
			}
		}

		private void DrawSpeedMenu()
		{
			Rect menu = Claim(SpeedMenuRect);
			G.Shadow(menu, 0.4f);
			G.Round(menu, 14f, G.PanelColor);
			G.RoundOutline(menu, 14f, 1f, G.HairlineStrong);
			for (int k = 0; k < Speeds.Length; k++)
			{
				float speed = Speeds[Speeds.Length - 1 - k];
				Rect item = new Rect(menu.x + 4f, menu.y + 4f + k * SpeedItemHeight, menu.width - 8f, SpeedItemHeight);
				bool on = Mathf.Approximately(player.Clock.PlaybackSpeed, speed);
				if (on) G.Round(item, 10f, G.Accent(0.18f));
				else if (G.Hover(item)) G.Round(item, 10f, new Color(1f, 1f, 1f, 0.07f));
				G.Text(item, SpeedText(speed), 14, on ? G.AccentColor : G.TextColor, on, TextAnchor.MiddleCenter);
			}
		}

		private void SetSpeed(float speed)
		{
			player.SetSpeed(speed);
			if (!player.IsNormalSpeed) Toast(player.IsAudioMutedForRender ? "这个倍速没有声音，恢复 1× 后有声音" : "变速播放，音调不变");
		}

		/// <summary>
		/// The whole show as one bar split at chapters. Watching: keyframe marks above it, a knob, and the chapters' names
		/// under it when the rectangle is tall enough; editing: the stretch the camera timeline shows is outlined.
		/// </summary>
		private void DrawScrubber(Rect rect, bool edit)
		{
			ReSekaiClock clock = player.Clock;
			double span = Math.Max(1L, clock.EndMs - clock.StartMs);
			float ToX(long ms) => rect.x + (float)((ms - clock.StartMs) / span) * rect.width;
			float barH = edit ? 4f : 6f;
			float barY = edit ? rect.center.y - barH / 2f : rect.y + 10f;
			// Watching: the bar and the marks above it take the clicks, the names under it do not.
			Rect hit = edit ? new Rect(rect.x, rect.y - 4f, rect.width, rect.height + 8f) : new Rect(rect.x, rect.y - 2f, rect.width, 26f);
			long shown = IsScrubbing ? scrubTargetMs : clock.CurrentTimeMs;
			float head = ToX(shown);
			Event e = Event.current;

			if (e.type == EventType.Repaint)
			{
				Color rest = new Color(1f, 1f, 1f, 0.17f);
				float gap = edit ? 1.5f : 2f;
				float fillTo = edit ? float.MinValue : head;
				var chapters = Timeline.Chapters;
				bool any = false;
				for (int i = 0; i < chapters.Count; i++)
				{
					var ch = chapters[i];
					float x0 = ToX(Math.Max(clock.StartMs, ch.startMs)) + gap, x1 = ToX(Math.Min(clock.EndMs, ch.endMs)) - gap;
					if (x1 - x0 < 1f) continue;
					any = true;
					Bar(x0, x1, barY, barH, fillTo, ch.isWaitOrFinal ? new Color(1f, 1f, 1f, 0.09f) : rest);
					if (edit || rect.height < 34f || x1 - x0 < 30f) continue;
					bool current = shown >= ch.startMs && shown < ch.endMs;
					G.Line(new Rect(x0, rect.y + 23f, x1 - x0 - 2f, 16f), ch.label, 11, current ? G.TextColor : ch.isWaitOrFinal ? G.TextFaint : G.TextDim);
				}
				if (!any) Bar(rect.x, rect.xMax, barY, barH, fillTo, rest);
				if (edit)
				{
					// The part of the show the camera timeline is looking at.
					float v0 = Mathf.Max(rect.x, ToX((long)viewStartMs)), v1 = Mathf.Min(rect.xMax, ToX((long)(viewStartMs + viewSpanMs)));
					Rect window = new Rect(v0 - 1f, rect.y, Mathf.Max(8f, v1 - v0 + 2f), rect.height);
					G.Round(window, 5f, G.Accent(0.18f));
					G.RoundOutline(window, 5f, 1.5f, G.AccentColor);
				}
			}

			if (!edit)
			{
				DrawPracticeMarks(rect, barY, barH, ToX);
				if (LoopHandles(rect, barY, barH, span, ToX)) return;
				var keyframes = Timeline.Keyframes;
				for (int i = 0; i < keyframes.Count; i++)
				{
					var k = keyframes[i];
					float x = ToX(k.timeMs);
					Color mark = k == selectedKey ? Color.white : i > 0 && k.ease == ReSekaiReplayTimeline.KeyEase.Cut ? G.CutColor : G.KeyColor;
					ReSekaiIcons.Draw(new Rect(x - 5f, rect.y - 2f, 10f, 10f), ReSekaiIcon.Diamond, mark, 9f);
					if (GUI.enabled && e.type == EventType.MouseDown && e.button == 0 && new Rect(x - 7f, rect.y - 5f, 14f, 14f).Contains(e.mousePosition))
					{
						GoToKeyframe(k);
						e.Use();
						return;
					}
				}
			}

			if (e.type == EventType.Repaint)
			{
				float cy = barY + barH / 2f;
				if (edit)
				{
					G.Round(new Rect(head - 1f, rect.y - 1f, 2f, rect.height + 2f), 1f, Color.white);
				}
				else
				{
					G.Round(new Rect(head - 12f, cy - 12f, 24f, 24f), 12f, G.Accent(0.4f));
					G.Round(new Rect(head - 8f, cy - 8f, 16f, 16f), 8f, Color.white);
				}
			}

			int id = scrubberControlId;
			switch (e.GetTypeForControl(id))
			{
				case EventType.MouseDown:
					if (GUI.enabled && e.button == 0 && hit.Contains(e.mousePosition))
					{
						GUIUtility.hotControl = id;
						scrubbing = true;
						Scrub(e.mousePosition.x, rect, span);
						e.Use();
					}
					break;
				case EventType.MouseDrag:
					if (GUIUtility.hotControl == id)
					{
						Scrub(e.mousePosition.x, rect, span);
						e.Use();
					}
					break;
				case EventType.MouseUp:
					if (GUIUtility.hotControl == id)
					{
						GUIUtility.hotControl = 0;
						scrubbing = false;
						player.Seek(scrubTargetMs);
						e.Use();
					}
					break;
			}
			if (scrubbing && GUIUtility.hotControl != id && e.type == EventType.Repaint)
			{
				scrubbing = false;
			}
			if (scrubbing)
			{
				var chapter = Timeline.GetChapterAt(scrubTargetMs);
				string text = $"{ReSekaiClock.FormatClock(scrubTargetMs - clock.StartMs)}  {chapter?.label}";
				float w = G.Measure(text, 13) + 24f;
				Rect tip = new Rect(Mathf.Clamp(ToX(scrubTargetMs) - w / 2f, rect.x, Mathf.Max(rect.x, rect.xMax - w)), rect.y - 44f, w, 30f);
				G.Round(tip, 9f, new Color(0.02f, 0.024f, 0.04f, 0.96f));
				G.RoundOutline(tip, 9f, 1f, G.HairlineStrong);
				G.Text(tip, text, 13, G.TextColor, false, TextAnchor.MiddleCenter);
			}
		}

		private static void Bar(float x0, float x1, float y, float h, float head, Color rest)
		{
			G.Round(new Rect(x0, y, x1 - x0, h), h / 2f, rest);
			if (head > x0 + 1f) G.Round(new Rect(x0, y, Mathf.Min(x1, head) - x0, h), h / 2f, G.AccentColor);
		}

		private void Scrub(float mouseX, Rect rect, double span)
		{
			float t = Mathf.Clamp01((mouseX - rect.x) / rect.width);
			scrubTargetMs = SnapToPracticeMark(player.Clock.StartMs + (long)(t * span), rect, span);
			player.ScrubPreview(scrubTargetMs);
		}

		// ------------------------------------------------------------------ drawer

		private static readonly string[] OutputTabLabels = { "画面", "画质", "录制" };

		private string DrawerTitle => drawer == Drawer.Camera ? "镜头" : drawer == Drawer.Chapters ? "章节" : drawer == Drawer.Practice ? "练习" : "画面与录制";

		/// <summary>A phone held sideways: too low to fit a drawer between the bars, so it runs down to the edge.</summary>
		private static bool CoversBottom(Rect area) => !Docks(area) && area.height < 520f;

		private Rect DrawerRect(Rect area)
		{
			if (Docks(area)) return new Rect(area.xMax - Margin - DrawerWidth, area.y + Margin, DrawerWidth, area.height - Margin * 2f);
			// Too small for that: under the top bar, over the stage.
			float w = Mathf.Min(DrawerWidth, area.width - Margin * 2f);
			float top = area.y + BelowTopBar - 4f;
			float bottom = CoversBottom(area) ? area.yMax - Margin : area.yMax - bottomReserved - 8f;
			return new Rect(area.xMax - Margin - w, top, w, Mathf.Max(180f, bottom - top));
		}

		private void DrawDrawer(Rect area)
		{
			if (Event.current.type == EventType.Layout)
			{
				if (pendingOutputTab >= 0)
				{
					outputTab = pendingOutputTab;
					drawerScroll = Vector2.zero;
				}
				if (pendingQualityTarget >= 0) qualityTarget = pendingQualityTarget;
				pendingOutputTab = pendingQualityTarget = -1;
			}
			Rect box = Claim(DrawerRect(area));
			// Over the bottom panel (a low screen) it is solid, or the panel's time and switches show through.
			G.Round(box, 20f, CoversBottom(area) ? G.PanelColor : G.PanelFill);
			G.RoundOutline(box, 20f, 1f, G.Hairline);
			G.Text(new Rect(box.x + 20f, box.y + 12f, box.width - 80f, 40f), DrawerTitle, 16, G.TextColor, true);
			if (G.Button(new Rect(box.xMax - 12f - 40f, box.y + 12f, 40f, 40f), null, ReSekaiIcon.Close, Look.Ghost, tip: "关闭（Esc）", radius: 20f))
			{
				drawer = Drawer.None;
				return;
			}
			float top = box.y + 60f;
			float bottom = box.yMax - 16f;
			if (drawer == Drawer.Output)
			{
				int tab = G.Segmented(new Rect(box.x + 16f, top, box.width - 32f, 48f), OutputTabLabels, outputTab, 14);
				if (tab >= 0 && tab != outputTab)
				{
					pendingOutputTab = tab;
					GUIUtility.keyboardControl = 0;
				}
				top += 48f + 12f;
				// The start button stays in sight whatever the settings above it scroll to.
				if (outputTab == 2) bottom = DrawRecordFooter(box) - 10f;
			}
			// The content keeps the same margin on both sides; the scroll bar, when there is one, lives in the right one.
			Rect inner = new Rect(box.x + 16f, top, box.width - 20f, Mathf.Max(40f, bottom - top));
			drawerScroll = G.DragScroll(1, inner, drawerScroll);
			GUILayout.BeginArea(inner);
			drawerScroll = GUILayout.BeginScrollView(drawerScroll, false, false, GUI.skin.horizontalScrollbar, G.ThinScrollbar, GUIStyle.none);
			GUILayout.BeginVertical(GUILayout.Width(box.width - 32f));
			if (drawer == Drawer.Camera) DrawCameraTab();
			else if (drawer == Drawer.Chapters) DrawChaptersTab();
			else if (drawer == Drawer.Practice) DrawPracticeTab();
			else if (outputTab == 0) DrawViewTab();
			else if (outputTab == 1) DrawQualityTab();
			else DrawRecordTab();
			GUILayout.Space(6f);
			GUILayout.EndVertical();
			GUILayout.EndScrollView();
			GUILayout.EndArea();
		}

		private string[] FollowLabels(int count)
		{
			if (followLabels != null && followLabels.Length == count + 1) return followLabels;
			followLabels = new string[count + 1];
			followLabels[0] = "自由";
			for (int i = 0; i < count; i++) followLabels[i + 1] = (i + 1).ToString();
			return followLabels;
		}

		private static readonly string[] CameraModeLabels = { ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "原镜头"), "自由镜头" };

		private void DrawCameraTab()
		{
			ReSekaiFreeCamera cam = player.FreeCamera;
			if (ReSekaiPlayerApp.HasOriginalCamera)
			{
				int mode = G.LSegmented(CameraModeLabels, player.UseOriginalCamera ? 0 : 1, 48f, -1, true);
				if (mode >= 0) player.UseOriginalCamera = mode == 0;
				GUILayout.Space(4f);
			}
			Rect chips = G.LRect(40f);
			int n = ReSekaiFreeCamera.Presets.Length;
			float cw = (chips.width - 6f * (n - 1)) / n;
			for (int i = 0; i < n; i++)
			{
				Rect chip = new Rect(chips.x + i * (cw + 6f), chips.y, cw, chips.height);
				if (G.Button(chip, ReSekaiFreeCamera.Presets[i].Label, ReSekaiIcon.None, Look.Panel, fontSize: 13))
				{
					player.UseOriginalCamera = false;
					cam.ApplyPreset(ReSekaiFreeCamera.Presets[i]);
				}
			}
			GUILayout.Space(4f);
			cam.FieldOfView = G.LSliderRow("视角", $"{cam.FieldOfView:F0}°", cam.FieldOfView, 10f, 110f);
			cam.Roll = G.LSliderRow("倾斜", $"{cam.Roll:F0}°", cam.Roll, -45f, 45f, "点一下归零");
			cam.MoveSpeed = G.LSliderRow("移动速度", $"{cam.MoveSpeed:F1}", cam.MoveSpeed, 1f, 20f);
			if (Input.touchSupported) G.LCaption("左边拖动：前后左右移动；左边上下箭头：升降；右边拖动：转视角；双指：视角大小");

			Rect follow = G.LRect(42f);
			G.Line(new Rect(follow.x, follow.y, 60f, follow.height), "看向角色", 12, G.TextDim);
			string[] labels = FollowLabels(Math.Min(6, player.CharacterCount));
			int pick = G.Segmented(new Rect(follow.x + 68f, follow.y, follow.width - 68f, follow.height), labels, cam.LockOnCharacterIndex + 1, 13, -1, null, true);
			if (pick >= 0)
			{
				cam.LockOnCharacterIndex = pick - 1;
				if (pick > 0) cam.StopTracking();
			}
			if (cam.TrackCharacterIndex >= 0) G.LCaption($"正在跟拍 {cam.TrackCharacterIndex + 1} 号（在「练习」里关）");

			G.LSeparator();
			DrawKeyframeList();
			DrawSchemeSection();
		}

		private void DrawChaptersTab()
		{
			int current = player.CurrentChapterIndex;
			int k = 0;
			foreach (var chapter in player.ReplayTimeline.Chapters)
			{
				if (chapter.isWaitOrFinal) continue;
				Rect r = G.LRect(44f);
				bool on = chapter.stateIndex == current;
				if (G.ListRow(r, on, 0x7C00 + k++)) player.Seek(chapter.startMs);
				G.Text(new Rect(r.x + 12f, r.y, 58f, r.height), ReSekaiClock.FormatClock(chapter.startMs - player.Clock.StartMs), 13, on ? G.AccentColor : G.TextDim, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
				G.Line(new Rect(r.x + 74f, r.y, r.width - 84f, r.height), chapter.label, 14, G.TextColor, on);
			}
		}

		private void EnsureDisplayChoices()
		{
			if (displayLabels != null) return;
			var labels = new List<string> { "跟随窗口" };
			var heights = new List<int> { 0 };
			if (Application.isMobilePlatform) { labels.Add("540p"); heights.Add(540); }
			labels.Add("720p"); heights.Add(720);
			labels.Add("1080p"); heights.Add(1080);
			if (!Application.isMobilePlatform) { labels.Add("1440p"); heights.Add(1440); }
			displayLabels = labels.ToArray();
			displayHeights = heights.ToArray();
		}

		// ---- 画面: what is seen and heard while watching

		private void DrawViewTab()
		{
			ReSekaiAudio.Volume = G.LSlider("音量", $"{ReSekaiAudio.Volume * 100f:F0}%", ReSekaiAudio.Volume, 0f, 1f);

			GUILayout.Space(10f);
			Vector2Int size = player.CurrentOutputSize;
			Vector2Int render = player.RenderSize;
			G.LLabel("观看分辨率", $"{size.x}×{size.y}");
			EnsureDisplayChoices();
			int pick = G.LSegmented(displayLabels, Array.IndexOf(displayHeights, player.DisplayHeight));
			if (pick >= 0) player.DisplayHeight = displayHeights[pick];
			if (render != size) G.LCaption($"按 {render.x}×{render.y} 渲染（画质里的超采样）");

			bool? audience = player.AudienceVisible;
			if (audience.HasValue || ReSekaiPlayerApp.HasStageFade) GUILayout.Space(10f);
			if (audience.HasValue)
			{
				bool wanted = G.LSwitchRow("显示观众席", audience.Value, null, false, ReSekaiPlayerApp.HasStageFade);
				if (wanted != audience.Value) player.AudienceVisible = wanted;
			}
			if (ReSekaiPlayerApp.HasStageFade)
			{
				player.FrontView.FadeEnabled = G.LSwitchRow("转场淡入淡出", player.FrontView.FadeEnabled, null, audience.HasValue);
			}
			DrawVR();
		}

		private ReSekaiVR vr;

		private void DrawVR()
		{
			if (vr == null && player is Component owner) vr = owner.GetComponent<ReSekaiVR>();
			if (vr == null) return;
			GUILayout.Space(10f);
			G.LLabel("VR");
			int pick = G.LSegmented(ReSekaiVR.ModeLabels, (int)vr.Mode);
			if (pick >= 0 && pick != (int)vr.Mode) vr.SetMode((ReSekaiVRMode)pick);
			if (vr.StatusText != null) G.LCaption(vr.StatusText);
			if (vr.Mode == ReSekaiVRMode.Off) return;
			G.LLabel("清晰度");
			pick = G.LSegmented(ReSekaiVR.ScaleLabels, vr.ScaleIndex);
			if (pick >= 0) vr.ScaleIndex = pick;
			G.LCaption(vr.Mode == ReSekaiVRMode.Preview ? ReSekaiVR.PreviewHelp : ReSekaiVR.HeadsetHelp);
		}

		// ---- 画质: one set for watching, one for recording

		private void DrawQualityTab()
		{
			int pick = G.LSegmented(QualityTargetLabels, qualityTarget);
			if (pick >= 0) pendingQualityTarget = pick;
			bool forRecording = qualityTarget == 1;
			ReSekaiQualityProfile q = forRecording ? ReSekaiRenderQuality.Record : ReSekaiRenderQuality.Preview;
			string before = JsonUtility.ToJson(q);
			G.LCaption(forRecording ? "录制时用，不在乎速度，可以开到最高" : "看的时候用，开太高会卡");
			DrawQualityInUse(q, forRecording);

			G.LLabel("预设");
			pick = G.LSegmented(ReSekaiRenderQuality.PresetLabels, -1);
			if (pick >= 0) JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(ReSekaiRenderQuality.Preset(pick, forRecording)), q);
			G.LCaption(q.Summary(), G.TextDim);

			G.LLabel("超采样 · 按几倍分辨率渲染再缩小");
			pick = G.LSegmented(SuperSampleLabels, Array.FindIndex(ReSekaiRenderQuality.SuperSampleSteps, v => Mathf.Abs(v - q.superSample) < 0.01f));
			if (pick >= 0) q.superSample = ReSekaiRenderQuality.SuperSampleSteps[pick];
			Vector2Int target = forRecording ? new Vector2Int(player.Recorder.Width, player.Recorder.Height) : player.CurrentOutputSize;
			float fits = ReSekaiRenderQuality.EffectiveScale(q, target.x, target.y);
			if (fits + 0.01f < q.superSample)
			{
				if (forRecording)
				{
					int grid = ReSekaiRenderQuality.JitterGrid(q, target.x, target.y, out float renderScale);
					G.LCaption($"{target.x}×{target.y} 下显卡内存放不下一次 {q.superSample:0.##}×：录制时每帧分 {grid * grid} 次按 {renderScale:0.##}× 渲染再合成，画质不变，比一次渲染稍慢", G.WarnColor);
				}
				else
				{
					G.LCaption($"{target.x}×{target.y} 下显卡内存只够 {fits:0.##}×，预览已降到 {fits:0.##}×（录制不受影响）", G.WarnColor);
				}
			}

			GUILayout.Space(4f);
			Rect pair = G.LRect(68f);
			float half = (pair.width - 10f) / 2f;
			G.Line(new Rect(pair.x, pair.y, half, 18f), "MSAA · 只管模型轮廓", 12, G.TextDim);
			G.Line(new Rect(pair.x + half + 10f, pair.y, half, 18f), "各向异性过滤", 12, G.TextDim);
			pick = G.Segmented(new Rect(pair.x, pair.y + 24f, half, 44f), MsaaLabels, Array.IndexOf(MsaaValues, q.msaa), 12, -1, null, true);
			if (pick >= 0) q.msaa = MsaaValues[pick];
			pick = G.Segmented(new Rect(pair.x + half + 10f, pair.y + 24f, half, 44f), AnisoLabels, Array.IndexOf(AnisoValues, q.aniso), 12, -1, null, true);
			if (pick >= 0) q.aniso = AnisoValues[pick];
			int msaaFits = ReSekaiRenderQuality.EffectiveMsaa(q, target.x, target.y);
			if (msaaFits < q.msaa) G.LCaption($"{target.x}×{target.y} 下显卡内存不够 MSAA {q.msaa}×，会降到 " + (msaaFits > 1 ? $"{msaaFits}×" : "关"), G.WarnColor);

			GUILayout.Space(6f);
			q.smaa = G.LSwitchRow("SMAA 边缘抗锯齿", q.smaa, "游戏自带，几乎不费性能", false, true);
			q.dither = G.LSwitchRow("去色带抖动", q.dither, "渐变处加一点点噪点，避免一圈圈色带", true);
			GUILayout.Space(6f);
			q.lodBias = Mathf.Round(G.LSlider("模型细节（原版 0.3）", q.lodBias.ToString("0.0"), q.lodBias, 0.3f, 8f) * 10f) / 10f;
			q.bloom = Mathf.Round(G.LSlider("泛光强度", q.bloom.ToString("0.00") + "×", q.bloom, 0f, 3f) * 20f) / 20f;
			G.LLabel("舞台大屏清晰度");
			pick = G.LSegmented(ReSekaiRenderQuality.MonitorLabels, q.monitor);
			if (pick >= 0) q.monitor = pick;

			if (forRecording)
			{
				G.LSeparator();
				G.LLabel("视频编码（MP4）");
				pick = G.LSegmented(CodecLabels, q.codec);
				if (pick >= 0) q.codec = pick;
				string encoderProblem = ReSekaiOfflineRecorder.EncoderUnavailableReason(q);
				if (encoderProblem != null) G.LCaption(encoderProblem, G.WarnColor);
				else if (q.codec == 2) G.LCaption("用显卡的编码芯片：8K 每帧零点几秒（x265 要十几秒），CRF 一样时文件大一些");
				else if (q.codec == 1 && target.y >= 2160 && q.encoderPreset >= 2) G.LCaption("x265 慢档编 4K/8K 很慢，每帧可能要几秒到二十秒", G.WarnColor);
				G.LLabel("编码速度 · 越慢同样大小越清晰");
				pick = G.LSegmented(EncoderPresetLabels, q.encoderPreset);
				if (pick >= 0) q.encoderPreset = pick;
				q.crf = Mathf.RoundToInt(G.LSlider("压缩 CRF（越小越清晰、文件越大）", q.crf.ToString(), q.crf, 0f, 30f));
				GUILayout.Space(6f);
				q.tenBit = G.LSwitchRow("10 位色深", q.tenBit, "渐变更细腻，老剪辑软件可能打不开", false, true);
				q.chroma444 = G.LSwitchRow("4:4:4 全色度", q.chroma444, "彩色细节更锐，兼容性最差", true, true);
				q.png16 = G.LSwitchRow("PNG 序列存 16 位", q.png16, "文件大一倍，给后期调色用", true);
			}

			if (JsonUtility.ToJson(q) != before)
			{
				qualitySaveAt = Time.unscaledTime + 1f;
				if (!forRecording && !player.IsRecorderBusy) player.ApplyQuality(ReSekaiRenderQuality.Preview);
			}
		}

		/// <summary>What the settings come to right now, and when a change takes effect: nothing about quality is hidden.</summary>
		private void DrawQualityInUse(ReSekaiQualityProfile q, bool forRecording)
		{
			if (forRecording)
			{
				ReSekaiOfflineRecorder rec = player.Recorder;
				if (rec.Panorama != ReSekaiPanoramaKind.None)
				{
					Vector2Int view = rec.PanoramaViewSize(q);
					Vector2Int baseView = ReSekaiPanorama.BaseViewSize(rec.Panorama, rec.Width, rec.Height);
					G.LCaption($"录 {rec.Width}×{rec.Height} 全景时：每帧 {ReSekaiPanorama.RenderCount(rec.Panorama, rec.Width, rec.Height)} 次渲染，最大 {view.x}×{view.y}。{MsaaCut(q, baseView.x, baseView.y)}改动在下次开始录制时生效" + (rec.IsBusy ? "（这次录制照开始时的设置）" : string.Empty) + "。", G.TextDim);
					return;
				}
				int grid = ReSekaiRenderQuality.JitterGrid(q, rec.Width, rec.Height, out float scale);
				string how = grid > 1 ? $"每帧分 {grid * grid} 次按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染合成"
					: $"按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染";
				G.LCaption($"录 {rec.Width}×{rec.Height} 时：{how}。{MsaaCut(q, rec.Width, rec.Height)}改动在下次开始录制时生效" + (rec.IsBusy ? "（这次录制照开始时的设置）" : string.Empty) + "。", G.TextDim);
				return;
			}
			Vector2Int size = player.CurrentOutputSize;
			Vector2Int render = player.RenderSize;
			int msaa = ReSekaiRenderQuality.EffectiveMsaa(q, size.x, size.y);
			string state = player.IsRecorderBusy ? "录制中，改动在录制结束后生效" : "改动立即生效";
			G.LCaption($"正在用：按 {render.x}×{render.y} 渲染（超采样 {render.x / (float)Mathf.Max(1, size.x):0.##}×，MSAA {(msaa > 1 ? msaa + "×" : "关")}），输出 {size.x}×{size.y}。{state}。", G.TextDim);
		}

		/// <summary>Said wherever a recording's settings are shown when its MSAA has to come down (MSAA cannot be split into passes).</summary>
		private static string MsaaCut(ReSekaiQualityProfile q, int width, int height)
		{
			int wanted = q.msaa >= 8 ? 8 : q.msaa >= 4 ? 4 : q.msaa >= 2 ? 2 : 1;
			int msaa = ReSekaiRenderQuality.EffectiveMsaa(q, width, height);
			return msaa < wanted ? $"显卡内存不够 MSAA {wanted}×，录制降到 {(msaa > 1 ? msaa + "×" : "关")}。" : string.Empty;
		}

		private string previewFitShown;

		/// <summary>A toast whenever watching cannot get the chosen supersampling or MSAA (the panel also says so in red).</summary>
		private void CheckPreviewFit()
		{
			if (player.IsRecorderBusy) return;
			ReSekaiQualityProfile q = ReSekaiRenderQuality.Preview;
			Vector2Int size = player.CurrentOutputSize;
			if (size.x < 16 || size.y < 16) return;
			float fits = ReSekaiRenderQuality.EffectiveScale(q, size.x, size.y);
			int msaa = ReSekaiRenderQuality.EffectiveMsaa(q, size.x, size.y);
			string notice = null;
			if (fits + 0.01f < q.superSample)
			{
				notice = $"显卡内存不够按 {q.superSample:0.##}× 超采样预览 {size.x}×{size.y}，已降到 {fits:0.##}×（录制会分次渲染，画质不降）";
			}
			else if (msaa < q.msaa)
			{
				notice = $"显卡内存不够 MSAA {q.msaa}×，预览已降到 " + (msaa > 1 ? msaa + "×" : "关");
			}
			string key = notice == null ? null : notice + size;
			if (key == previewFitShown) return;
			previewFitShown = key;
			if (notice == null) return;
			Debug.Log("[ReSekaiPlayerHud] " + notice);
			Toast(notice, 6f);
		}

		// ---- 录制

		private void DrawRecordTab()
		{
			ReSekaiOfflineRecorder rec = player.Recorder;
			EnsureRange();
			G.LLabel("输出");
			int pick = G.LSegmented(ModeLabels, Array.IndexOf(Modes, rec.Mode));
			if (pick >= 0) rec.Mode = Modes[pick];
			GUILayout.Space(4f);
			G.LLabel("画面");
			pick = G.LSegmented(ReSekaiPanorama.KindLabels, Array.IndexOf(ReSekaiPanorama.Kinds, rec.Panorama));
			if (pick >= 0 && ReSekaiPanorama.Kinds[pick] != rec.Panorama)
			{
				rec.Panorama = ReSekaiPanorama.Kinds[pick];
				Vector2Int first = rec.Panorama == ReSekaiPanoramaKind.None ? RecordSizes[1] : ReSekaiPanorama.Sizes(rec.Panorama)[0];
				rec.Width = first.x;
				rec.Height = first.y;
			}
			if (rec.Panorama != ReSekaiPanoramaKind.None) G.LCaption(PanoramaNote(rec.Panorama));
			Vector2Int[] sizes = rec.Panorama == ReSekaiPanoramaKind.None ? RecordSizes : ReSekaiPanorama.Sizes(rec.Panorama);
			string[] sizeLabels = rec.Panorama == ReSekaiPanoramaKind.None ? SizeLabels : ReSekaiPanorama.SizeLabels(rec.Panorama);
			int sizeIndex = -1;
			for (int i = 0; i < sizes.Length; i++)
			{
				if (rec.Width == sizes[i].x && rec.Height == sizes[i].y) sizeIndex = i;
			}
			GUILayout.Space(4f);
			G.LLabel("分辨率", $"{rec.Width}×{rec.Height}");
			pick = G.LSegmented(sizeLabels, sizeIndex);
			if (pick >= 0)
			{
				rec.Width = sizes[pick].x;
				rec.Height = sizes[pick].y;
			}
			GUILayout.Space(4f);
			G.LLabel("帧率");
			pick = G.LSegmented(FpsLabels, rec.Fps == 30 ? 0 : rec.Fps == 60 ? 1 : -1);
			if (pick >= 0) rec.Fps = pick == 0 ? 30 : 60;
			GUILayout.Space(6f);
			rec.IncludeAudio = G.LSwitchRow(ReSekaiPlayerApp.HasLipSync ? "录声音和 MC 口型" : "录声音", rec.IncludeAudio, "要先实时播放一遍");
			GUILayout.Space(6f);

			// From where to where.
			long origin = player.Clock.StartMs;
			Rect card = G.LRect(126f);
			G.Round(card, 14f, G.Raised);
			G.Text(new Rect(card.x + 12f, card.y + 10f, 80f, 18f), "范围", 12, G.TextDim);
			G.Text(new Rect(card.x + 12f, card.y + 10f, card.width - 24f, 18f), "时长 " + ReSekaiClock.FormatClock(rangeEndMs - rangeStartMs), 12, G.TextDim, false, TextAnchor.MiddleRight, false, ReSekaiFont.Mono);
			string startText = ReSekaiClock.FormatTimeMs(rangeStartMs - origin), endText = ReSekaiClock.FormatTimeMs(rangeEndMs - origin);
			float startW = G.Measure(startText, 18, false, ReSekaiFont.Mono);
			G.Text(new Rect(card.x + 12f, card.y + 34f, startW + 2f, 28f), startText, 18, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			ReSekaiIcons.Draw(new Rect(card.x + 12f + startW + 8f, card.y + 34f, 20f, 28f), ReSekaiIcon.ChevronRight, G.TextFaint, 16f);
			G.Text(new Rect(card.x + 12f + startW + 36f, card.y + 34f, card.width - startW - 60f, 28f), endText, 18, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			pick = G.ButtonRow(new Rect(card.x + 12f, card.y + 74f, card.width - 24f, 40f), RangeLabels, null, null, Look.Panel, 12);
			if (pick == 0)
			{
				rangeStartMs = player.Clock.CurrentTimeMs;
				if (rangeEndMs <= rangeStartMs) rangeEndMs = Math.Min(player.Clock.EndMs, rangeStartMs + 10000L);
			}
			else if (pick == 1)
			{
				rangeEndMs = player.Clock.CurrentTimeMs;
				if (rangeEndMs <= rangeStartMs) rangeStartMs = Math.Max(origin, rangeEndMs - 10000L);
			}
			else if (pick == RangeLabels.Length - 1) { rangeStartMs = origin; rangeEndMs = player.Clock.EndMs; }
			else if (pick == 2) SetRangeToChapter();

			GUILayout.Space(6f);
			DrawOutputFolder();

			if (string.IsNullOrEmpty(rec.LastResult)) return;
			G.LSeparator();
			G.LCaption(rec.LastResult, G.TextColor);
			if (string.IsNullOrEmpty(rec.LastOutputPath)) return;
			G.LCaption(rec.LastOutputPath);
#if UNITY_STANDALONE || UNITY_EDITOR
			if (G.LButton("打开所在文件夹", ReSekaiIcon.Folder))
			{
				string folder = Directory.Exists(rec.LastOutputPath) ? rec.LastOutputPath : Path.GetDirectoryName(rec.LastOutputPath);
				if (Directory.Exists(folder)) Application.OpenURL("file:///" + folder.Replace('\\', '/'));
			}
#endif
		}

		private static string PanoramaNote(ReSekaiPanoramaKind kind)
		{
			string what;
			switch (kind)
			{
				case ReSekaiPanoramaKind.Mono360: what = "以机位为中心录下四周，B站、YouTube、手机和头显都能转着看。"; break;
				case ReSekaiPanoramaKind.Mono180: what = "只录机位前方的半圈（单眼）。"; break;
				case ReSekaiPanoramaKind.Stereo180: what = "左右眼各录前方半圈，用头显看有立体感。"; break;
				default: what = "左右眼都录四周，用头显看有立体感；每帧要渲染约 60 次，比其他慢得多。"; break;
			}
			return what + "画面朝机位的水平方向、保持水平；暗角、镜头光晕这类屏幕效果不录。建议固定机位，戴头显时镜头移动容易晕。";
		}

		/// <summary>How much the recording will take and the button that starts it, at the bottom of the drawer. Returns its top.</summary>
		private float DrawRecordFooter(Rect box)
		{
			ReSekaiOfflineRecorder rec = player.Recorder;
			EnsureRange();
			long bytes = rec.EstimateBytes(rangeStartMs, rangeEndMs);
			long free = ReSekaiOfflineRecorder.FreeBytes();
			int frames = rec.CountFrames(rangeStartMs, rangeEndMs);
			string info = $"{frames} 帧，约 {Gb(bytes)}" + (free >= 0L ? $"，剩余空间 {Gb(free)}" : string.Empty);
			bool noSpace = free >= 0L && bytes > free - (1L << 30);
			string blocked = rec.Mode == ReSekaiOfflineRecorder.OutputMode.Video
				? rec.VideoUnavailableReason ?? ReSekaiOfflineRecorder.EncoderUnavailableReason(ReSekaiRenderQuality.Record) : null;
			string warn = blocked ?? (noSpace ? "空间不足（会预留 1 GB）" : null);

			float w = box.width - 32f;
			float warnHeight = warn != null ? G.ParagraphHeight(warn, 12, w) + 4f : 0f;
			float h = 20f + warnHeight + 8f + 48f;
			Rect foot = new Rect(box.x + 16f, box.yMax - 16f - h, w, h);
			G.Fill(new Rect(foot.x, foot.y - 10f, w, 1f), G.Hairline);
			G.Line(new Rect(foot.x, foot.y, w, 20f), info, 12, G.TextDim);
			if (warn != null) G.Paragraph(new Rect(foot.x, foot.y + 20f, w, warnHeight), warn, 12, G.WarnColor);

			bool enabled = GUI.enabled;
			GUI.enabled = enabled && blocked == null && !noSpace && rangeEndMs > rangeStartMs;
			if (G.Button(new Rect(foot.x, foot.yMax - 48f, w, 48f), "开始录制", ReSekaiIcon.Record, Look.Accent, fontSize: 15, radius: 14f))
			{
				string audioNote = rec.IncludeAudio ? $"先实时播放 {ReSekaiClock.FormatClock(rangeEndMs - rangeStartMs)} 录声音，再逐帧渲染。" : "不含声音，MC 嘴不会动。";
				string renderNote;
				if (rec.Panorama != ReSekaiPanoramaKind.None)
				{
					Vector2Int view = rec.PanoramaViewSize(ReSekaiRenderQuality.Record);
					Vector2Int baseView = ReSekaiPanorama.BaseViewSize(rec.Panorama, rec.Width, rec.Height);
					renderNote = $"{ReSekaiPanorama.Describe(rec.Panorama)}：每帧渲染 {ReSekaiPanorama.RenderCount(rec.Panorama, rec.Width, rec.Height)} 个方向（最大 {view.x}×{view.y}）再拼起来，比普通录制慢得多。"
						+ MsaaCut(ReSekaiRenderQuality.Record, baseView.x, baseView.y);
				}
				else
				{
					int grid = ReSekaiRenderQuality.JitterGrid(ReSekaiRenderQuality.Record, rec.Width, rec.Height, out float scale);
					renderNote = (grid > 1
						? $"显卡内存放不下一次 {ReSekaiRenderQuality.Record.superSample:0.##}× 超采样：每帧分 {grid * grid} 次按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染再合成，画质不变，比一次渲染稍慢（像素总量一样，多出每次渲染的固定开销）。"
						: scale > 1.01f ? $"按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染。" : string.Empty)
						+ MsaaCut(ReSekaiRenderQuality.Record, rec.Width, rec.Height);
				}
				Ask($"{rec.Width}×{rec.Height} {rec.Fps} 帧，{frames} 帧，约 {Gb(bytes)}。{renderNote}\n{audioNote}", () => rec.StartRender(rangeStartMs, rangeEndMs));
			}
			GUI.enabled = enabled;
			return foot.y - 10f;
		}

		private void DrawOutputFolder()
		{
			if (!ReSekaiOfflineRecorder.CanChooseOutputRoot)
			{
				G.LCaption("MP4 存到相册 " + ReSekaiPaths.AndroidMovies + "，图片序列存到应用目录");
				return;
			}
			string current = ReSekaiOfflineRecorder.OutputRoot;
			if (outputDirInput == null) outputDirInput = current;
			G.LLabel("保存到（新录制生效）");
			var row = new G.Row(G.LRect(40f), 6f);
			string typed = outputDirInput.Trim();
			// A folder typed in is taken with the button that otherwise goes back to the default one.
			bool changed = typed.Length > 0 && typed != current;
			bool enabled = GUI.enabled;
			GUI.enabled = enabled && (changed || current != ReSekaiOfflineRecorder.DefaultOutputRoot);
			if (G.Button(row.FromRight(78f), changed ? "使用" : "恢复默认", ReSekaiIcon.None, changed ? Look.Accent : Look.Panel, fontSize: 12))
			{
				ApplyOutputFolder(changed ? outputDirInput : string.Empty);
			}
			GUI.enabled = enabled;
#if UNITY_STANDALONE || UNITY_EDITOR
			if (G.Button(row.FromRight(40f), null, ReSekaiIcon.Folder, Look.Panel, tip: "打开文件夹")) OpenFolder(current);
#endif
			outputDirInput = G.TextField(row.Rest(), OutputFieldName, outputDirInput, 260, null, ReSekaiIcon.None, ReSekaiFont.Mono, true, TextAnchor.MiddleLeft, 12);
		}

		private void ApplyOutputFolder(string folder)
		{
			string refused = ReSekaiOfflineRecorder.SetOutputRoot(folder);
			if (refused != null)
			{
				Toast(refused, 6f);
				return;
			}
			outputDirInput = ReSekaiOfflineRecorder.OutputRoot;
			GUIUtility.keyboardControl = 0;
			Toast("新录制会保存到 " + outputDirInput, 4f);
		}

		private void EnsureRange()
		{
			if (rangeStartMs >= 0L) return;
			SetRangeToChapter();
		}

		private void SetRangeToChapter()
		{
			var chapter = player.ReplayTimeline.GetChapterAt(player.Clock.CurrentTimeMs);
			rangeStartMs = Math.Max(player.Clock.StartMs, chapter?.startMs ?? player.Clock.StartMs);
			rangeEndMs = Math.Min(player.Clock.EndMs, chapter?.endMs ?? player.Clock.EndMs);
		}

		private static string Gb(long bytes)
		{
			return bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):F1} GB" : $"{bytes / (double)(1L << 20):F0} MB";
		}

		// ------------------------------------------------------------------ toast and dialog

		private void DrawToast(Rect area)
		{
			bool bars = hudVisible && !player.IsRecorderBusy;
			float until = hudVisible || player.IsRecorderBusy ? toastUntil : Mathf.Min(toastUntil, toastAt + HiddenToastSec);
			float left = until - Time.realtimeSinceStartup;
			if (left <= 0f || string.IsNullOrEmpty(toast)) return;
			Color previous = GUI.color;
			GUI.color = new Color(previous.r, previous.g, previous.b, previous.a * Mathf.Clamp01(left / ToastFadeSec));
			Rect stage = bars ? StageRect(area) : new Rect(area.x + Margin, area.y + Margin, area.width - Margin * 2f, area.height - Margin * 2f);
			float maxW = Mathf.Min(560f, stage.width - 24f);
			float w = Mathf.Clamp(G.Measure(toast, 14) + 40f, 160f, Mathf.Max(160f, maxW));
			float h = Mathf.Max(40f, G.ParagraphHeight(toast, 14, w - 36f) + 18f);
			Rect r = new Rect(stage.center.x - w / 2f, area.y + (player.IsRecorderBusy ? 136f : BelowTopBar), w, h);
			float radius = Mathf.Min(14f, h / 2f);
			G.Round(r, radius, new Color(0.02f, 0.024f, 0.04f, 0.94f));
			G.RoundOutline(r, radius, 1f, G.HairlineStrong);
			G.Paragraph(new Rect(r.x + 18f, r.y + 8f, w - 36f, h - 18f), toast, 14, G.TextColor, false, TextAnchor.MiddleCenter);
			GUI.color = previous;
		}

		private void DrawConfirm(Rect area)
		{
			G.Fill(G.Full, new Color(0f, 0f, 0f, 0.6f));
			float w = Mathf.Min(440f, area.width - 40f);
			float textHeight = Mathf.Max(48f, G.ParagraphHeight(confirmText, 15, w - 56f));
			float h = 28f + textHeight + 24f + 48f + 24f;
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
			G.FloatingPanel(box, 20f);
			G.Paragraph(new Rect(box.x + 28f, box.y + 28f, w - 56f, textHeight), confirmText, 15, G.TextColor, false, TextAnchor.MiddleCenter);
			float bw = (w - 48f - 12f) / 2f;
			float by = box.yMax - 24f - 48f;
			if (G.Button(new Rect(box.x + 24f, by, bw, 48f), "取消", ReSekaiIcon.None, Look.Panel, fontSize: 14, bold: true)) confirmText = null;
			if (G.Button(new Rect(box.x + 36f + bw, by, bw, 48f), "确定", ReSekaiIcon.None, Look.Accent, fontSize: 14))
			{
				Action action = confirmAction;
				confirmText = null;
				confirmAction = null;
				action?.Invoke();
			}
		}
	}
}
