using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using G = global::ReSekai.ReSekaiGui;
using Look = global::ReSekai.ReSekaiGui.Look;
using KeyEase = ReSekai.ReSekaiReplayTimeline.KeyEase;
using PadControl = ReSekai.ReSekaiGamepad.Control;
using ReSekai;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// On-screen controls of the player. Never part of the rendered picture. Camera editing is in ReSekaiCameraEditor.cs,
	/// the drawn controls in ReSekaiGuiKit.cs. What only one app has (chapters, the content's own camera, the stage fade)
	/// is switched by ReSekaiPlayerApp.
	/// Watching: a bar of buttons at the top (镜头, 章节, 练习, 录制, 设置 open a drawer at the right), the transport in a
	/// panel at the bottom (playback, time, speed, volume, the camera switch); all of it fades out while playing untouched.
	/// The settings drawer and the settings page share their drawing code (ReSekaiPlayerSettings).
	/// </summary>
	public partial class ReSekaiPlayerHud : MonoBehaviour
	{
		/// <summary>
		/// The drawer that is open. Output is the 录制 drawer (the name is kept for the test scripts that open it by name);
		/// VR is SekaiVL's (Windows and Quest, ReSekaiVRHud.cs).
		/// </summary>
		private enum Drawer { None, Camera, Chapters, Practice, VR, Output, Settings }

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
		/// <summary>
		/// A drawer opened while the pad's ring shows: its first control takes the ring once it is drawn. Moved down from
		/// the top bar, the ring would take the bottom panel instead, in line with the button, rather than the drawer beside it.
		/// </summary>
		private bool navIntoDrawer;
		/// <summary>Messages at the top centre (the kit's, as on the start page).</summary>
		private readonly ReSekaiToasts toasts = new ReSekaiToasts();
		/// <summary>One line under them for a state a button steps through (机位, 看向, 音量 …): the newest replaces the last.</summary>
		private readonly ReSekaiToasts readouts = new ReSekaiToasts();
		private float readoutSince = -100f;
		// With the controls hidden (often to record the screen) a message goes away sooner, and fades out.
		private const float HiddenToastSec = 1.2f;
		private static bool hideHintShown;
		private bool scrubbing;
		private long scrubTargetMs;
		private string confirmText;
		private Action confirmAction;
		/// <summary>The frame the question opened in: the Return that opened it does not answer it.</summary>
		private int confirmFrame;
		private long rangeStartMs = -1L;
		private long rangeEndMs = -1L;
		/// <summary>Height taken at the bottom by the transport controls or the camera editor.</summary>
		private float bottomReserved = 141f;
		private static readonly int ScrubberHint = "ReSekaiScrubber".GetHashCode();
		private static readonly int TimelineHint = "ReSekaiCameraTimeline".GetHashCode();
		private static readonly int VolumeHint = "ReSekaiVolumeSlider".GetHashCode();
		private int scrubberControlId;
		private int timelineControlId;
		private int volumeControlId;
		private bool speedMenuOpen;
		private Rect speedButtonRect;
		/// <summary>The bottom bar's volume pop-up, over its 音量 button.</summary>
		private bool volumeMenuOpen;
		private Rect volumeButtonRect;
		/// <summary>Tab of the 录制 drawer: 输出, 画质, 截屏.</summary>
		private int outputTab;
		private ReSekaiScreenshot.ImageFormat shownScreenshotFormat;
		// A choice that swaps the drawer's content is taken up at the next layout pass, so that every event is drawn
		// with the controls it was laid out with.
		private int pendingOutputTab = -1;
		/// <summary>When the 视野 slider's remembered value goes to disk (once the drag is over).</summary>
		private float fovSaveAt = -1f;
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
			heldStep = 0;
			ReSekaiPlayerSettings.Flush();
			ReSekaiPlayerSettings.CancelCapture();
			if (fovSaveAt > 0f)
			{
				fovSaveAt = -1f;
				PlayerPrefs.Save();
			}
			ShowCursor(true);
			Input.imeCompositionMode = IMECompositionMode.Auto;
		}

		private void SetHudVisible(bool visible)
		{
			if (hudVisible == visible) return;
			hudVisible = visible;
			heldStep = 0;
			speedMenuOpen = false;
			volumeMenuOpen = false;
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
			toasts.Clear();
			readouts.Clear();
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
			bool keep = (player.Clock.IsPaused && !practice.CountingDown) || editMode || drawer != Drawer.None || confirmText != null || speedMenuOpen || volumeMenuOpen || typingInField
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

		/// <summary>
		/// A message at the top centre, of the kind its text reads as (ReSekaiToasts.Guess: 失败 / 出错 … red). A short note
		/// keeps the time asked for; a warning or an error stays at least its kind's time.
		/// </summary>
		public void Toast(string message, float seconds = 3f)
		{
			Toast(message, ReSekaiToasts.Guess(message), seconds);
		}

		public void Toast(string message, ReSekaiToastKind kind, float seconds = 0f)
		{
			bool serious = kind == ReSekaiToastKind.Warn || kind == ReSekaiToastKind.Error;
			toasts.Show(message, kind, serious ? Mathf.Max(seconds, ReSekaiToasts.SecondsFor(kind)) : seconds);
		}

		/// <summary>
		/// A state that a button steps through (机位, 看向, 原镜头 …): replaces the readout showing instead of stacking a
		/// message per press.
		/// </summary>
		private void Readout(string text)
		{
			float now = Time.unscaledTime;
			// With the controls hidden a message shows only briefly from when it first appeared: a burst of presses starts a
			// fresh one now and then, so the latest state is never cut short.
			bool brief = !hudVisible && !player.IsRecorderBusy;
			if (readouts.Showing && (!brief || now - readoutSince < 0.9f))
			{
				readouts.Hold(text);
				return;
			}
			readouts.Clear();
			readouts.Hold(text);
			readoutSince = now;
		}

		private void ToastSink(string text, ReSekaiToastKind kind) => Toast(text, kind);

		private Action<string, ReSekaiToastKind> toastSink;

		private Action<string, ReSekaiToastKind> ToastSinkAction => toastSink ?? (toastSink = ToastSink);

		public bool IsOverUi(Vector2 screenPoint)
		{
			if (confirmText != null || IsScrubbing || timelineDrag != TimelineDrag.None) return true;
			Vector2 p = ReSekaiGui.ScreenToGui(screenPoint);
			return mapRect.Contains(p) || OverControls(p);
		}

		/// <summary>On a button or panel of the HUD (the stage map lies under these).</summary>
		private bool OverControls(Vector2 p)
		{
			for (int i = 0; i < hitRects.Count; i++)
			{
				if (hitRects[i].Contains(p)) return true;
			}
			return false;
		}

		/// <summary>
		/// The player's keys (ReSekaiInput: the keyboard and the test queue). Esc / the mouse's back button close the innermost
		/// thing (Back); Return answers an open question. While a text field has the keyboard, Esc and Return only leave it.
		/// Single-letter keys are ignored while Command is held (⌘H, ⌘Q … are the system's).
		/// </summary>
		public void HandleKeyboard()
		{
			if (typingInField)
			{
				if (ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Back) || ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Confirm))
				{
					GUIUtility.keyboardControl = 0;
				}
				return;
			}
			if (ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Back)) Back();
			else if (confirmText != null && confirmFrame != Time.frameCount && ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Confirm)) Confirm();
			if (confirmText != null || player.IsRecorderBusy) return;
			bool shift = ReSekaiInput.Shift;
			bool ctrl = ReSekaiInput.Control;
			bool command = ReSekaiInput.Key(KeyCode.LeftCommand) || ReSekaiInput.Key(KeyCode.RightCommand);
			if (!command)
			{
				if (ReSekaiInput.KeyDown(KeyCode.F12)) TakeScreenshot();
				if (ReSekaiInput.KeyDown(KeyCode.H)) SetHudVisible(!hudVisible);
				if (ReSekaiInput.KeyDown(KeyCode.Space)) PlayOrPause();
				if (ReSekaiInput.KeyDown(KeyCode.K)) CaptureAndSelect();
				if (ReSekaiPlayerApp.HasOriginalCamera && !ctrl && ReSekaiInput.KeyDown(KeyCode.C)) ToggleOriginalCamera();
				if (ReSekaiInput.KeyDown(KeyCode.LeftArrow)) { if (shift) player.Seek(player.Clock.CurrentTimeMs - 5000L); else player.StepFrame(-1); }
				if (ReSekaiInput.KeyDown(KeyCode.RightArrow)) { if (shift) player.Seek(player.Clock.CurrentTimeMs + 5000L); else player.StepFrame(1); }
				if (!ctrl && ReSekaiInput.Repeated(ReSekaiAction.Up) && ReSekaiInput.Key(KeyCode.UpArrow)) StepVolume(0.05f);
				if (!ctrl && ReSekaiInput.Repeated(ReSekaiAction.Down) && ReSekaiInput.Key(KeyCode.DownArrow)) StepVolume(-0.05f);
				bool chapters = ReSekaiPlayerApp.HasChapters;
				if (chapters)
				{
					if (ReSekaiInput.KeyDown(KeyCode.PageUp)) JumpChapter(-1);
					if (ReSekaiInput.KeyDown(KeyCode.PageDown)) JumpChapter(1);
				}
			}
			HandlePracticeKeys(ctrl || command);
			HandleEditKeys(ctrl, shift);
		}

		/// <summary>↑ / ↓ (held: repeating): the volume in steps, with a readout.</summary>
		private void StepVolume(float step)
		{
			ReSekaiAudio.Volume = Mathf.Clamp01(Mathf.Round((ReSekaiAudio.Volume + step) * 20f) / 20f);
			Readout($"音量 {ReSekaiAudio.Volume * 100f:F0}%");
		}

		/// <summary>The content's own camera on or off (C, the bar's switch).</summary>
		private void ToggleOriginalCamera()
		{
			player.UseOriginalCamera = !player.UseOriginalCamera;
		}

		/// <summary>
		/// 上一章 / 下一章 (buttons, PageUp / PageDown): at the first or the last chapter there is nothing to jump to, so it
		/// says so instead of doing nothing. The same rule as the player's JumpChapter ("previous" in the first 3 s of a
		/// chapter goes to the one before; the opening count-down and the ending are not chapters to land on).
		/// </summary>
		private void JumpChapter(int delta)
		{
			var chapters = Timeline.Chapters;
			if (chapters.Count == 0)
			{
				Toast(delta < 0 ? "已是第一章" : "已是最后一章", 1.5f);
				return;
			}
			long now = player.Clock.CurrentTimeMs;
			int current = 0;
			for (int i = 0; i < chapters.Count; i++)
			{
				if (now >= chapters[i].startMs) current = i;
			}
			int target = delta < 0 && now - chapters[current].startMs > 3000L ? current : current + delta;
			if (target < 0 || target >= chapters.Count || chapters[target].isWaitOrFinal)
			{
				Toast(delta < 0 ? "已是第一章" : "已是最后一章", 1.5f);
				return;
			}
			player.JumpChapter(delta);
		}

		// ---- gamepad (the sticks steer the free camera itself: ReSekaiFreeCamera)

		private int padPreset = -1;
		private float padScrub;
		private float padPathToastAt = -100f;

		private bool padHintShown;

		/// <summary>The pad drives the interface (entered with Menu): focus ring, the camera ignores the pad.</summary>
		private bool padUi;

		/// <summary>The drawer's scrolling content, for the focus ring (G.NavKeepVisible).</summary>
		private const int DrawerNavGroup = 0x0D7A;

		/// <summary>
		/// Gamepad buttons. Base layer: A play/pause, B back, X add a keyframe, Y the content's own camera / free camera
		/// (SekaiMV) or the next chapter (SekaiVL, which has no camera of its own), D-pad left and right camera presets, up
		/// and down who to look at, View camera path on/off, Menu controls on/off, stick clicks fast moves / level the
		/// horizon. LB held: D-pad left and right previous / next keyframe, up and down 5 s on / back, right stick frame by
		/// frame, A overwrite the selected keyframe with this shot, X delete it, Y undo, B redo, View its easing. Steering
		/// while the content's own camera is on takes over from where it is.
		/// </summary>
		public void HandleGamepad()
		{
			if (!ReSekaiGamepad.Connected || typingInField)
			{
				ReSekaiGamepad.InterfaceMode = false;
				return;
			}
			if (!padHintShown)
			{
				padHintShown = true;
				Toast($"已识别手柄：按 {ReSekaiGamepad.Name(ReSekaiGamepad.Button.Start)} 用手柄操作界面；按键可在「设置」里更改", 4f);
			}
			if (ReSekaiPlayerSettings.Capturing)
			{
				// The 设置 drawer waits for the control to give a role: every press goes there (ReSekaiGamepad.Capturing).
				ReSekaiGamepad.InterfaceMode = true;
				lastActivity = Time.unscaledTime;
				ReSekaiPlayerSettings.Tick();
				return;
			}
			// Dialogs, leaving the interface and going back use the physical buttons, whatever the mapping: a mapping can
			// never lock the menus.
			if (confirmText != null)
			{
				ReSekaiGamepad.InterfaceMode = true;
				if (ReSekaiGamepad.RawPressed(PadControl.South))
				{
					Confirm();
				}
				else if (ReSekaiGamepad.RawPressed(PadControl.East))
				{
					confirmText = null;
				}
				return;
			}
			if (player.IsRecorderBusy)
			{
				ReSekaiGamepad.InterfaceMode = false;
				if (ReSekaiGamepad.RawPressed(PadControl.East)) Back();
				return;
			}
			// Only Menu hands the pad to the interface: a panel opened with the mouse leaves the pad on the camera (moving
			// the camera with the pad while the camera drawer shows the keyframes).
			if (padUi)
			{
				HandleGamepadInterface();
				return;
			}
			ReSekaiGamepad.InterfaceMode = false;
			bool fn = ReSekaiGamepad.FunctionHeld;
			ReSekaiFreeCamera cam = player.FreeCamera;
			if (ReSekaiGamepad.Steering && cam != null)
			{
				if (player.ReplayTimeline.PathPlaybackEnabled && !player.Clock.IsPaused)
				{
					if (Time.unscaledTime - padPathToastAt > 4f)
					{
						padPathToastAt = Time.unscaledTime;
						Readout($"镜头路径正在控制镜头：按 {ReSekaiGamepad.Name(ReSekaiGamepad.Button.Select)} 关闭后可手动操作");
					}
				}
				else if (ReSekaiPlayerApp.HasOriginalCamera && player.UseOriginalCamera)
				{
					player.UseOriginalCamera = false;
					Readout($"已切到自由镜头（按 {ReSekaiGamepad.Name(ReSekaiGamepad.Button.North)} 切回原镜头）");
				}
			}
			for (int b = 0; b <= (int)ReSekaiGamepad.Button.RightStick; b++)
			{
				if (ReSekaiGamepad.Pressed((ReSekaiGamepad.Button)b)) lastActivity = Time.unscaledTime;
			}
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Start))
			{
				EnterPadInterface();
				return;
			}
			if (fn) HandleGamepadKeyframes(cam);
			else HandleGamepadBase(cam);
		}

		/// <summary>Menu: the interface takes the pad, the ring on the first control.</summary>
		private void EnterPadInterface()
		{
			padUi = true;
			ReSekaiGamepad.InterfaceMode = true;
			if (!hudVisible) SetHudVisible(true);
			lastActivity = Time.unscaledTime;
			G.NavStart();   // on the play button (NavPrefer), never the back button
		}

		private void LeavePadInterface()
		{
			padUi = false;
			speedMenuOpen = false;
			volumeMenuOpen = false;
			drawer = Drawer.None;
			G.NavClear();
			ReSekaiGamepad.InterfaceMode = false;
		}

		/// <summary>
		/// The pad on the interface: D-pad or left stick move the ring, south presses (ReSekaiPadNav), east closes the menu or
		/// panel and then leaves, Menu leaves at once. The camera ignores the pad meanwhile.
		/// </summary>
		private void HandleGamepadInterface()
		{
			// The controls hidden (A on the eye button): the pad goes back to the camera; Menu shows them again.
			if (!hudVisible)
			{
				LeavePadInterface();
				return;
			}
			ReSekaiGamepad.InterfaceMode = true;
			lastActivity = Time.unscaledTime;
			if (!G.NavShown && ReSekaiGamepad.RawPressed(PadControl.South)) G.NavStart();   // the mouse had hidden the ring
			// The physical Menu button only: had the role been mapped onto a face button or the D-pad, every confirm or
			// move would leave.
			if (ReSekaiGamepad.RawPressed(PadControl.Start))
			{
				LeavePadInterface();
				return;
			}
			if (ReSekaiGamepad.RawPressed(PadControl.East))
			{
				if (speedMenuOpen) speedMenuOpen = false;
				else if (volumeMenuOpen) volumeMenuOpen = false;
				else if (drawer != Drawer.None) drawer = Drawer.None;
				else LeavePadInterface();
				return;
			}
			// The pop-ups have no controls of their own for the ring: the D-pad sets them, south or east closes them.
			if (volumeMenuOpen)
			{
				if (ReSekaiGamepad.RawPressed(PadControl.Left) || ReSekaiGamepad.RawPressed(PadControl.Down)) StepVolume(-0.05f);
				if (ReSekaiGamepad.RawPressed(PadControl.Right) || ReSekaiGamepad.RawPressed(PadControl.Up)) StepVolume(0.05f);
				if (ReSekaiGamepad.RawPressed(PadControl.South)) volumeMenuOpen = false;
				return;
			}
			if (speedMenuOpen)
			{
				int at = Array.IndexOf(Speeds, player.Clock.PlaybackSpeed);
				if (at < 0) at = Array.IndexOf(Speeds, 1f);
				if (ReSekaiGamepad.RawPressed(PadControl.Up) || ReSekaiGamepad.RawPressed(PadControl.Right)) SetSpeed(Speeds[Mathf.Min(Speeds.Length - 1, at + 1)]);
				if (ReSekaiGamepad.RawPressed(PadControl.Down) || ReSekaiGamepad.RawPressed(PadControl.Left)) SetSpeed(Speeds[Mathf.Max(0, at - 1)]);
				if (ReSekaiGamepad.RawPressed(PadControl.South)) speedMenuOpen = false;
				return;
			}
			ReSekaiPadNav.Feed();
		}

		private void HandleGamepadBase(ReSekaiFreeCamera cam)
		{
			padScrub = 0f;
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.East)) Back();
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.South)) PlayOrPause();
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.West))
			{
				CaptureAndSelect();
				ReSekaiGamepad.Pulse();
			}
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.North))
			{
				if (ReSekaiPlayerApp.HasOriginalCamera)
				{
					ToggleOriginalCamera();
					Readout(player.UseOriginalCamera ? "原镜头" : "自由镜头");
				}
				else if (ReSekaiPlayerApp.HasChapters)
				{
					NextChapter();
				}
			}
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Select))
			{
				var tl = player.ReplayTimeline;
				tl.PathPlaybackEnabled = !tl.PathPlaybackEnabled;
				Readout(tl.PathPlaybackEnabled ? $"镜头路径：开（{tl.Keyframes.Count} 个关键帧）" : "镜头路径：关");
			}
			if (cam == null) return;
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Left)) CyclePreset(cam, -1);
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Right)) CyclePreset(cam, 1);
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Up)) CycleLookAt(cam, 1);
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Down)) CycleLookAt(cam, -1);
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.LeftStick))
			{
				cam.GamepadFast = !cam.GamepadFast;
				Readout(cam.GamepadFast ? "快速移动" : "正常移动");
			}
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.RightStick))
			{
				cam.Roll = 0f;
				Readout("已摆正（侧倾归零）");
			}
		}

		private void HandleGamepadKeyframes(ReSekaiFreeCamera cam)
		{
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Left)) { JumpKeyframe(-1); ReSekaiGamepad.Pulse(0.15f, 0.2f, 0.05f); }
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Right)) { JumpKeyframe(1); ReSekaiGamepad.Pulse(0.15f, 0.2f, 0.05f); }
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Up)) player.Seek(player.Clock.CurrentTimeMs + 5000L);
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Down)) player.Seek(player.Clock.CurrentTimeMs - 5000L);
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.South))
			{
				if (selectedKey != null) { OverwriteKey(); ReSekaiGamepad.Pulse(); }
				else Toast("没有选中的关键帧（先用十字键左右跳到一个）", 2f);
			}
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.West))
			{
				if (selectedKey != null) DeleteSelectedKey();
				else Toast("没有选中的关键帧", 1.5f);
			}
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.North)) History(true);
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.East)) RedoEdit();
			if (ReSekaiGamepad.Pressed(ReSekaiGamepad.Button.Select)) CycleKeyEase();
			// Frame by frame: a light push steps a few frames a second, a full push about forty.
			float scrub = ReSekaiGamepad.Scrub;
			if (scrub == 0f)
			{
				padScrub = 0f;
				return;
			}
			padScrub += scrub * (4f + 36f * Mathf.Abs(scrub)) * Mathf.Min(Time.unscaledDeltaTime, 0.1f);
			while (Mathf.Abs(padScrub) >= 1f)
			{
				int step = padScrub > 0f ? 1 : -1;
				player.StepFrame(step);
				padScrub -= step;
			}
		}

		private void CyclePreset(ReSekaiFreeCamera cam, int direction)
		{
			if (player.ReplayTimeline.PathPlaybackEnabled && !player.Clock.IsPaused)
			{
				Readout($"镜头路径正在控制镜头：按 {ReSekaiGamepad.Name(ReSekaiGamepad.Button.Select)} 关闭后再切换机位");
				return;
			}
			var presets = ReSekaiFreeCamera.Presets;
			padPreset = ((padPreset < 0 && direction < 0 ? 0 : padPreset + direction) % presets.Length + presets.Length) % presets.Length;
			player.UseOriginalCamera = false;
			cam.StopTracking();
			cam.LockOnCharacterIndex = -1;
			cam.ApplyPreset(presets[padPreset]);
			Readout($"机位：{presets[padPreset].Label}（{padPreset + 1}/{presets.Length}）");
		}

		/// <summary>
		/// SekaiVL's North: no camera of the live's own to switch to, so the next chapter (song, MC, voice message), as the
		/// 下一章 button and PageDown do; the pad has no other coarse jump in a show of half an hour or more. The target is
		/// found as JumpChapter finds it (the last chapter already begun, the first when none has), whose toast says
		/// 已是最后一章 at the end.
		/// </summary>
		private void NextChapter()
		{
			var chapters = Timeline.Chapters;
			long now = player.Clock.CurrentTimeMs;
			int current = 0;
			for (int i = 0; i < chapters.Count; i++)
			{
				if (now >= chapters[i].startMs) current = i;
			}
			// Before the jump, so that a failed seek's own message (跳转失败) comes after it.
			if (current + 1 < chapters.Count && !chapters[current + 1].isWaitOrFinal) Readout($"下一章：{chapters[current + 1].label}");
			JumpChapter(1);
		}

		private void CycleLookAt(ReSekaiFreeCamera cam, int direction)
		{
			int count = player.CharacterCount;
			if (count <= 0) return;
			// -1 (free), 0 .. count-1, round and round; of a crowd only who is on stage now.
			int next = cam.LockOnCharacterIndex;
			do next = ((next + 1 + direction) % (count + 1) + count + 1) % (count + 1) - 1;
			while (Crowd && next >= 0 && !OnStageNow(next));
			if (player.UseOriginalCamera) player.UseOriginalCamera = false;
			cam.LockOnCharacterIndex = next;
			if (next >= 0) cam.StopTracking();
			Readout(next < 0 ? "看向：自由" : $"看向：{MemberTitle(next)}");
		}

		private void CycleKeyEase()
		{
			if (selectedKey == null)
			{
				Toast("没有选中的关键帧", 1.5f);
				return;
			}
			KeyEase[] order = { KeyEase.Smooth, KeyEase.Linear, KeyEase.Ease, KeyEase.Cut };
			int i = Array.IndexOf(order, selectedKey.ease);
			KeyEase next = order[(i + 1) % order.Length];
			SetKeyEase(next);
			Readout($"关键帧进入方式：{EaseLabel(next)}");
		}

		/// <summary>Frames per second really drawn, smoothed over about two seconds (for the frame-rate choice's warning).</summary>
		private float measuredRate;
		/// <summary>Playing below the chosen rate (set in Update, so every pass of a frame sees the same).</summary>
		private bool rateWarning;
		/// <summary>Since when the chosen rate has not been reached (-1: it is), and whether this show has said so.</summary>
		private float rateLowSince = -1f;
		private bool rateLowTold;

		/// <summary>The failure panel has put the focus ring on its button (once: from then on the pad moves it).</summary>
		private bool failureNavStarted;
		/// <summary>The failure panel's 详细信息 is unfolded (IReSekaiRetryable.FailureDetail).</summary>
		private bool failureDetailOpen;

		private void Update()
		{
			float frameSec = Time.unscaledDeltaTime;
			if (frameSec > 0f && frameSec < 1f)
			{
				measuredRate = measuredRate <= 0f ? 1f / frameSec : Mathf.Lerp(measuredRate, 1f / frameSec, 1f - Mathf.Exp(-frameSec * 0.5f));
			}
			// Saves a changed quality profile once the drag is over; takes the pad control chosen in the 设置 drawer.
			ReSekaiPlayerSettings.Tick();
			if (fovSaveAt > 0f && Time.unscaledTime >= fovSaveAt && !Input.GetMouseButton(0))
			{
				fovSaveAt = -1f;
				PlayerPrefs.Save();
			}
			if (player.Phase != ReSekaiPlayerPhase.Ready)
			{
				ShowCursor(true);
				rateLowSince = -1f;
				rateLowTold = false;
				// The controls show for a while once the show starts.
				lastActivity = Time.unscaledTime;
				// HandleGamepad runs only once the show is ready: a pad alone must still get out of loading or a failure.
				// The physical east, whatever the mapping, as on every panel; the failure panel's main button (重试 where
				// the app can load again) takes the ring, south presses it.
				bool pad = (player.Phase == ReSekaiPlayerPhase.Loading || player.Phase == ReSekaiPlayerPhase.Failed) && ReSekaiGamepad.Connected;
				if (pad && player.Phase == ReSekaiPlayerPhase.Failed)
				{
					ReSekaiGamepad.InterfaceMode = true;
					if (!failureNavStarted)
					{
						failureNavStarted = true;
						G.NavStart();
					}
					ReSekaiPadNav.Feed();
				}
				// Esc (and the pad's east) 返回列表; on the failure panel Return is 重试 when there is one.
				if (ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Back) || (pad && ReSekaiGamepad.RawPressed(PadControl.East)))
				{
					player.ReturnToDashboard();
				}
				else if (player.Phase == ReSekaiPlayerPhase.Failed && player is IReSekaiRetryable retryable && retryable.CanRetry
					&& ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Confirm))
				{
					retryable.Retry();
				}
				return;
			}
			// Measured while playing at the watching rate: the 设置 drawer warns when the chosen rate is not reached.
			rateWarning = !player.IsRecorderBusy && !player.Clock.IsPaused && measuredRate > 1f && measuredRate < ReSekaiClock.LiveRate * 0.93f;
			// Said once per show, without opening the drawer: frames that cannot keep the chosen rate come unevenly spaced,
			// which reads as jitter (12-15: 120 asked at MSAA 4x on a 5K window, about 80 reached).
			if (!rateWarning) rateLowSince = -1f;
			else if (rateLowSince < 0f) rateLowSince = Time.unscaledTime;
			else if (!rateLowTold && Time.unscaledTime - rateLowSince > 4f)
			{
				rateLowTold = true;
				Toast($"当前画质下只有约 {measuredRate:0} 帧，达不到所选的 {ReSekaiClock.LiveRate:0.#} 帧，画面间隔会不均匀。可在「设置」里降低画质，或改选较低的帧率。", ReSekaiToastKind.Warn);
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
			// (The output folder is on the 录制 drawer's 输出 tab, the encoder options on its 画质 tab, the bookmark name on 练习, the scheme name on 镜头.)
			bool fieldShown = hudVisible && !player.IsRecorderBusy
				&& (focusedField == OutputFieldName ? drawer == Drawer.Output && outputTab == 0
					: focusedField == ReSekaiPlayerSettings.EncoderArgsField ? drawer == Drawer.Output && outputTab == 1
					: drawer == (focusedField == BookmarkFieldName ? Drawer.Practice : Drawer.Camera));
			if (typingInField && (!fieldShown || ((Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) && !IsOverUi(Input.mousePosition))))
			{
				GUIUtility.keyboardControl = 0;
				typingInField = false;
			}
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
			if (ReSekaiPlayerSettings.TakeBack()) return;
			if (confirmText != null) { confirmText = null; return; }
			if (player.IsRecorderBusy) { Ask("停止录制？", player.Recorder.Cancel); return; }
			if (!hudVisible) { SetHudVisible(true); return; }
			if (speedMenuOpen) { speedMenuOpen = false; return; }
			if (volumeMenuOpen) { volumeMenuOpen = false; return; }
			if (drawer != Drawer.None) { drawer = Drawer.None; return; }
			if (editMode) { SetEditMode(false); return; }
			Ask(ReSekaiPlayer.Words("退出", ReSekaiPlayerApp.Noun, "，返回列表？"), player.ReturnToDashboard);
		}

		private void Ask(string text, Action action)
		{
			confirmText = text;
			confirmAction = action;
			confirmFrame = Time.frameCount;
			speedMenuOpen = false;
			volumeMenuOpen = false;
		}

		/// <summary>The question's 确定 (its button, Return, a pad's south button).</summary>
		private void Confirm()
		{
			Action action = confirmAction;
			confirmText = null;
			confirmAction = null;
			action?.Invoke();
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
			typingInField = focusedField == OutputFieldName || focusedField == SchemeFieldName || focusedField == BookmarkFieldName
				|| focusedField == ReSekaiPlayerSettings.EncoderArgsField;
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
			G.GroundFill(G.Full);
			Rect area = G.Area;
			float w = Mathf.Min(460f, area.width - 48f);
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - 84f, w, 168f);
			G.Line(new Rect(box.x, box.y, w, 34f), player.ContentTitle, 22, G.TextColor, true, TextAnchor.MiddleCenter, ReSekaiFont.Game);
			G.Line(new Rect(box.x, box.y + 40f, w, 22f), player.LoadingText + "…", 13, G.TextDim, false, TextAnchor.MiddleCenter);
			G.ProgressBar(new Rect(box.x, box.y + 78f, w, 6f), player.LoadingProgress);
			string percent = Mathf.RoundToInt(Mathf.Clamp01(player.LoadingProgress) * 100f) + "%";
			G.Text(new Rect(box.x, box.y + 90f, w, 20f), percent, 12, G.TextFaint, false, TextAnchor.MiddleCenter, false, ReSekaiFont.Mono);
			if (G.Button(new Rect(box.center.x - 60f, box.y + 124f, 120f, 44f), "取消", ReSekaiIcon.None, Look.Line, fontSize: 14)) player.ReturnToDashboard();
		}

		/// <summary>
		/// The load failed: what went wrong in plain words and the way on. A player that can load again
		/// (<see cref="IReSekaiRetryable"/>) offers 重试 as the main button (Return; the pad's ring starts on it) with
		/// 返回列表 at its left (Esc, the pad's east), and the exception behind a 详细信息 toggle; any other player keeps
		/// the single 返回列表.
		/// </summary>
		private void DrawFailure()
		{
			G.GroundFill(G.Full);
			Rect area = G.Area;
			var retryable = player as IReSekaiRetryable;
			bool canRetry = retryable != null && retryable.CanRetry;
			string detail = retryable?.FailureDetail;
			bool hasDetail = !string.IsNullOrEmpty(detail);
			bool detailOpen = hasDetail && failureDetailOpen;
			float w = Mathf.Min(640f, area.width - 40f);
			// The fixed parts (margins, title, buttons) take 220 with some air; the toggle row 48 more.
			float room = Mathf.Max(44f, area.height - 220f - (hasDetail ? 48f : 0f));
			float textHeight = Mathf.Clamp(G.ParagraphHeight(player.FailureText, 14, w - 56f), 44f, room);
			float detailHeight = detailOpen ? Mathf.Clamp(G.ParagraphHeight(detail, 12, w - 80f) + 24f, 44f, Mathf.Max(44f, room - textHeight - 8f)) : 0f;
			float h = 28f + 44f + 16f + textHeight + (hasDetail ? 12f + 36f : 0f) + (detailOpen ? 8f + detailHeight : 0f) + 24f + 48f + 28f;
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
			G.Panel(box, 20f);
			Rect tile = new Rect(box.x + 28f, box.y + 28f, 44f, 44f);
			G.Round(tile, 22f, G.Colors.DangerFill);
			ReSekaiIcons.Draw(tile, ReSekaiIcon.Warning, G.DangerText, 22f);
			G.Line(new Rect(tile.xMax + 14f, tile.y, w - 114f, 44f), ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "加载失败"), 18, G.TextColor, true);
			G.Paragraph(new Rect(box.x + 28f, tile.yMax + 16f, w - 56f, textHeight), player.FailureText, 14, G.TextDim);
			float y = tile.yMax + 16f + textHeight;
			if (hasDetail)
			{
				// One label in both states (the button keeps the pad's ring); the chevron says which.
				const string label = "详细信息";
				float tw = G.ButtonWidth(label, ReSekaiIcon.None, 13, 36f, null, ReSekaiIcon.ChevronDown, null, false, 12f);
				if (G.Button(new Rect(box.x + 28f, y + 12f, tw, 36f), label, ReSekaiIcon.None, Look.Line, false, detailOpen ? "收起详细信息" : "显示出错的详细信息",
					null, 13, detailOpen ? ReSekaiIcon.ChevronUp : ReSekaiIcon.ChevronDown))
				{
					failureDetailOpen = !failureDetailOpen;
				}
				y += 12f + 36f;
				if (detailOpen)
				{
					Rect panel = new Rect(box.x + 28f, y + 8f, w - 56f, detailHeight);
					G.Round(panel, 12f, G.Raised);
					G.Paragraph(new Rect(panel.x + 12f, panel.y + 12f, panel.width - 24f, panel.height - 24f), detail, 12, G.TextDim);
				}
			}
			float by = box.yMax - 28f - 48f;
			if (canRetry)
			{
				float backW = Mathf.Max(148f, G.ButtonWidth("返回列表", ReSekaiIcon.Back, 15, 48f, null, ReSekaiIcon.None, null, false, 24f));
				float retryW = Mathf.Max(132f, G.ButtonWidth("重试", ReSekaiIcon.Refresh, 15, 48f, null, ReSekaiIcon.None, null, true, 24f));
				float free = w - 56f - 12f;
				if (backW + retryW > free) backW = retryW = Mathf.Floor(free / 2f);
				Rect retryRect = new Rect(box.xMax - 28f - retryW, by, retryW, 48f);
				// 返回列表 first: the ring's preferred place is the control drawn just before NavPrefer.
				if (G.Button(new Rect(retryRect.x - 12f - backW, by, backW, 48f), "返回列表", ReSekaiIcon.Back, Look.Panel, false, "返回列表（Esc）", null, 15)) player.ReturnToDashboard();
				if (G.Button(retryRect, "重试", ReSekaiIcon.Refresh, Look.Accent, false, "再次加载（Return）", null, 15)) retryable.Retry();
				G.NavPrefer();
			}
			else
			{
				if (G.Button(new Rect(box.xMax - 28f - 148f, by, 148f, 48f), "返回列表", ReSekaiIcon.Back, Look.Accent, fontSize: 15)) player.ReturnToDashboard();
				G.NavPrefer();
			}
			// The gamepad's focus ring (fed in Update) is drawn here.
			G.DrawTooltip();
		}

		private void DrawPlayer()
		{
			// Taken first, so a drag keeps its id in every pass even when the panels above gain or lose buttons
			// (selecting a keyframe adds the inspector's).
			scrubberControlId = GUIUtility.GetControlID(ScrubberHint, FocusType.Passive);
			timelineControlId = GUIUtility.GetControlID(TimelineHint, FocusType.Passive);
			volumeControlId = GUIUtility.GetControlID(VolumeHint, FocusType.Passive);
			loopStartControlId = GUIUtility.GetControlID(LoopStartHint, FocusType.Passive);
			loopEndControlId = GUIUtility.GetControlID(LoopEndHint, FocusType.Passive);
			mapControlId = GUIUtility.GetControlID(MapHint, FocusType.Passive);
			bool modal = confirmText != null;
			GUI.enabled = !modal;
			Rect area = G.Area;
			DrawStageMap(area);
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
			StageMapInput(area);
			GUI.enabled = true;
			DrawCountdown(area);
			DrawToasts(area);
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
			if (volumeMenuOpen && !editMode) VolumeMenuInput();

			// A soft shade at the top of the stage under the round buttons (the title has its own plate, DrawTitlePlate).
			Rect full = G.Full;
			G.Scrim(new Rect(full.x, full.y, full.width, area.y - full.y + 130f), true, 0.3f);

			// On a low screen the drawer lies over the end of the bottom panel: drawn after it, and a press there is the drawer's.
			bool covering = drawer != Drawer.None && CoversBottom(area);
			bool pressUnder = covering && (e.type == EventType.MouseDown || e.type == EventType.ScrollWheel) && DrawerRect(area).Contains(e.mousePosition);
			DrawTopBar(stage);
			DrawMovePad(area, interactive);
			if (drawer != Drawer.None && !covering) DrawDrawer(area);
			// The panel under it does not see that press, but is gone through all the same: its controls have to take their ids in
			// every pass. Left out, the drawer's controls could get other ids for the press than for the release, and no button answered.
			EventType seen = e.type;
			if (pressUnder) e.type = EventType.Ignore;
			if (editMode) DrawCameraEditor(EditPanelRect(area, stage));
			else DrawWatchControls(area, stage);
			if (pressUnder) e.type = seen;
			if (covering) DrawDrawer(area);
			if (speedMenuOpen && !editMode) DrawSpeedMenu();
			if (volumeMenuOpen && !editMode) DrawVolumeMenu();

			GUI.color = saved;
			claimEnabled = true;
		}

		private void DrawRecorderBanner(Rect area)
		{
			holdUpRect = holdDownRect = Rect.zero;
			float w = Mathf.Min(600f, area.width - Margin * 2f);
			Rect box = Claim(new Rect(area.center.x - w / 2f, area.y + Margin, w, 108f));
			using var onSlate = G.Slate();
			G.Round(box, 20f, G.OverlayFill);
			G.RoundOutline(box, 20f, 1.5f, G.OverlayEdge);
			G.Dot(box.x + 27f, box.y + 29f, 5f, G.CutColor);
			G.Line(new Rect(box.x + 42f, box.y + 15f, w - 62f, 28f), player.Recorder.StatusText, 14, G.TextColor, true);
			G.ProgressBar(new Rect(box.x + 20f, box.y + 52f, w - 40f, 6f), player.Recorder.Progress);
			G.Line(new Rect(box.x + 20f, box.y + 64f, w - 150f, 36f), "录制期间请不要切到后台", 12, G.TextDim);
			if (G.Button(new Rect(box.xMax - 16f - 96f, box.y + 64f, 96f, 36f), "停止", ReSekaiIcon.Close, Look.Danger)) Ask("停止录制？已渲染的部分会保留。", player.Recorder.Cancel);
		}

		// ------------------------------------------------------------------ top bar

		// The top bar's group: the drawers (镜头编辑 opens from the 镜头 drawer; while it is on, 完成编辑 leads the group).
		// SekaiVL adds VR (Windows and Quest: shown while the player has a ReSekaiVR).
		private static readonly string[] TopLabels = { "完成编辑", "镜头", "章节", "练习", "VR", "录制", "设置" };
		/// <summary>Short tips on a narrow bar, where the buttons show their icons only.</summary>
		private static readonly string[] TopTips = { "退出镜头编辑（Esc）", "镜头", "章节", "练习", "VR 观看方式与显示内容", "录制视频、图片序列，截屏设置", "画质、帧率、声音、手柄与键盘" };
		private static readonly ReSekaiIcon[] TopIcons = { ReSekaiIcon.Check, ReSekaiIcon.Camera, ReSekaiIcon.List, ReSekaiIcon.Music, ReSekaiIcon.Eye, ReSekaiIcon.Record, ReSekaiIcon.None };
		private static readonly Drawer[] TopDrawers = { Drawer.None, Drawer.Camera, Drawer.Chapters, Drawer.Practice, Drawer.VR, Drawer.Output, Drawer.Settings };
		private readonly float[] topWidths = new float[7];

		private void TakeScreenshot()
		{
			if (ReSekaiScreenshot.IsBusy)
			{
				Toast("上一张截屏还在保存");
				return;
			}
			ReSekaiScreenshot.Options options = player.Screenshot.Chosen();
			try
			{
				player.Screenshot.Take(options, still =>
				{
					if (still.Error == null) Toast($"截屏已保存：{still.FileName}", ReSekaiToastKind.Success);
					else Toast("截屏失败：" + still.Error.Message, ReSekaiToastKind.Error);
				});
			}
			catch (InvalidOperationException ex)
			{
				Toast(ex.Message, ReSekaiToastKind.Warn);
				return;
			}
			// Big ones take a few seconds to encode.
			if (options.Height >= 2160) Toast("正在保存截屏…");
		}

		private void DrawTopBar(Rect stage)
		{
			bool compact = stage.width < CompactWidth;
			float y = stage.y;
			if (G.Button(Claim(new Rect(stage.x, y + 2f, TopRowHeight, TopRowHeight)), null, ReSekaiIcon.Back, Look.Panel, tip: "返回列表（Esc）", radius: 22f))
			{
				Ask(ReSekaiPlayer.Words("退出", ReSekaiPlayerApp.Noun, "，返回列表？"), player.ReturnToDashboard);
			}
			Rect hide = Claim(new Rect(stage.xMax - TopRowHeight, y + 2f, TopRowHeight, TopRowHeight));
			if (G.Button(hide, null, ReSekaiIcon.EyeOff, Look.Panel, tip: "隐藏界面（H）", radius: 22f)) SetHudVisible(false);

			Rect shot = Claim(new Rect(hide.x - 12f - TopRowHeight, hide.y, TopRowHeight, TopRowHeight));
			if (G.Button(shot, null, ReSekaiIcon.Image, Look.Panel, tip: "截屏，不含界面（F12）", radius: 22f)) TakeScreenshot();

			// One group for what opens: the drawers, and the way out of the camera editor while it is on.
			float width = 4f;
			for (int i = 0; i < TopLabels.Length; i++)
			{
				bool isEdit = TopDrawers[i] == Drawer.None;
				bool has = isEdit ? editMode
					: TopDrawers[i] == Drawer.Chapters ? ReSekaiPlayerApp.HasChapters
					: TopDrawers[i] != Drawer.VR || VR != null;
				// Narrow: icons only (设置 has none of its own, so it keeps its word).
				bool iconOnly = compact && TopIcons[i] != ReSekaiIcon.None;
				topWidths[i] = !has ? 0f : iconOnly ? 44f : G.ButtonWidth(TopLabels[i], TopIcons[i], 14, 40f, null, ReSekaiIcon.None, null, true, 16f);
				if (has) width += topWidths[i] + 4f;
			}
			Rect group = Claim(new Rect(shot.x - 12f - width, y, width, 48f));
			// A pill of the page panel (white, or 深紫灰) with its low shadow and an edge (a bright frame must not swallow it); the open tab is slate.
			G.Drop(group, 24f, 3f, new Color(0f, 0f, 0f, 0.18f));
			G.Round(group, 24f, G.Page.Panel);
			G.RoundOutline(group, 24f, 1.5f, G.Colors.Edge);
			float x = group.x + 4f;
			for (int i = 0; i < TopLabels.Length; i++)
			{
				if (topWidths[i] <= 0f) continue;
				Rect r = new Rect(x, group.y + 4f, topWidths[i], 40f);
				x += topWidths[i] + 4f;
				bool isEdit = TopDrawers[i] == Drawer.None;
				bool open = isEdit ? editMode : drawer == TopDrawers[i];
				bool iconOnly = compact && TopIcons[i] != ReSekaiIcon.None;
				Look look = isEdit ? Look.Accent : open ? Look.Selected : Look.Ghost;
				if (!G.Button(r, iconOnly ? null : TopLabels[i], TopIcons[i], look, false, iconOnly ? TopTips[i] : isEdit ? TopTips[i] : null, null, 14, ReSekaiIcon.None, null, open, 20f)) continue;
				if (isEdit) SetEditMode(false);
				else OpenDrawer(open ? Drawer.None : TopDrawers[i]);
			}

			float plateX = stage.x + TopRowHeight + 8f;
			float right = group.x - 12f;
			// The mark of the remote control, in front of the group: only its dot when the title would be left with too little.
			float mark = ReSekaiRemote.BadgeWidth();
			if (mark > 0f && right - plateX - mark - 12f < 160f) mark = ReSekaiRemote.BadgeWidth(true);
			if (mark > 0f && right - plateX >= mark)
			{
				ReSekaiRemote.DrawBadge(new Rect(right - mark, y + 2f + (TopRowHeight - ReSekaiRemote.BadgeHeight) / 2f, mark, ReSekaiRemote.BadgeHeight));
				right -= mark + 12f;
			}
			string subtitle = editMode ? "镜头编辑 · 暂停时摆好机位，按 K 记录"
				: ReSekaiPlayerApp.HasChapters ? ChapterSubtitle(Timeline.GetChapterAt(player.Clock.CurrentTimeMs)) : player.Subtitle;
			if (!editMode && practice.Mirror) subtitle = "镜像 · " + subtitle;
			if (Event.current.type != EventType.Repaint) return;
			DrawTitlePlate(new Rect(plateX, y, Mathf.Max(0f, right - plateX), 48f), player.ContentTitle, subtitle);
		}

		/// <summary>Space between the title plate's edge and its text.</summary>
		private const float TitlePlatePad = 14f;

		/// <summary>
		/// The title and the line under it (members, the chapter, the editor's hint) on a plate as wide as the longer of the
		/// two, in the top bar's surface, so a bright scene never swallows them. Only drawn: a press there goes to the stage.
		/// On a phone the member list runs into the buttons: it ends in an ellipsis rather than a name cut in half.
		/// </summary>
		private static void DrawTitlePlate(Rect room, string title, string subtitle)
		{
			float textRoom = room.width - TitlePlatePad * 2f;
			if (textRoom < 40f) return;
			string shownTitle = G.Fit(title, textRoom, 15, true, ReSekaiFont.Game);
			string shownSubtitle = string.IsNullOrEmpty(subtitle) ? null : G.Fit(subtitle, textRoom, 12, false, ReSekaiFont.Game);
			float textWidth = Mathf.Max(G.Measure(shownTitle, 15, true, ReSekaiFont.Game), shownSubtitle != null ? G.Measure(shownSubtitle, 12, false, ReSekaiFont.Game) : 0f);
			Rect plate = new Rect(room.x, room.y, Mathf.Min(room.width, Mathf.Ceil(textWidth) + 2f + TitlePlatePad * 2f), room.height);
			using var onSlate = G.Slate();
			G.Round(plate, 18f, G.OverlayFill);
			G.RoundOutline(plate, 18f, 1.5f, G.OverlayEdge);
			float x = plate.x + TitlePlatePad, w = plate.width - TitlePlatePad * 2f + 2f;
			if (shownSubtitle == null)
			{
				G.Text(new Rect(x, plate.y, w, plate.height), shownTitle, 15, G.TextColor, true, TextAnchor.MiddleLeft, true, ReSekaiFont.Game);
				return;
			}
			G.Text(new Rect(x, plate.y + 3f, w, 23f), shownTitle, 15, G.TextColor, true, TextAnchor.MiddleLeft, true, ReSekaiFont.Game);
			G.Text(new Rect(x, plate.y + 25f, w, 19f), shownSubtitle, 12, G.TextDim, false, TextAnchor.MiddleLeft, true, ReSekaiFont.Game);
		}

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
			navIntoDrawer = target != Drawer.None && G.NavShown;
			schemeCache = null;
			speedMenuOpen = false;
			volumeMenuOpen = false;
			GUIUtility.keyboardControl = 0;
		}

		/// <summary>
		/// The free camera's 上升 / 下降 buttons at the left (held: the camera keeps moving; desktop also has Q/E; on touch the
		/// stick appears under the thumb). Only while the free camera is in use: the content's own camera ignores them.
		/// </summary>
		private void DrawMovePad(Rect area, bool interactive)
		{
			ReSekaiFreeCamera cam = player.FreeCamera;
			bool free = !(ReSekaiPlayerApp.HasOriginalCamera && player.UseOriginalCamera);
			if (free)
			{
				const float size = 56f;
				float y = Mathf.Max(area.y + BelowTopBar, area.yMax - bottomReserved - 2f * size - 28f);
				Rect up = new Rect(area.x + Margin, y, size, size);
				Rect down = new Rect(area.x + Margin, y + size + 8f, size, size);
				holdUpRect = interactive ? Claim(up) : Rect.zero;
				holdDownRect = interactive ? Claim(down) : Rect.zero;
				float hold = cam.HoldVertical;
				PadButton(up, ReSekaiIcon.ChevronUp, "上升", hold > 0f);
				PadButton(down, ReSekaiIcon.ChevronDown, "下降", hold < 0f);
				if (interactive && Event.current.type == EventType.Repaint && !Application.isMobilePlatform)
				{
					if (G.Hover(up)) G.SetTip("按住上升（E）");
					else if (G.Hover(down)) G.SetTip("按住下降（Q）");
				}
			}
			else
			{
				holdUpRect = holdDownRect = Rect.zero;
			}
			if (cam.StickActive)
			{
				float r = ReSekaiFreeCamera.StickRadiusPixels / G.Scale;
				Vector2 origin = G.ScreenToGui(cam.StickOrigin);
				Vector2 knob = origin + Vector2.ClampMagnitude(G.ScreenToGui(cam.StickPosition) - origin, r);
				G.Round(new Rect(origin.x - r, origin.y - r, r * 2f, r * 2f), r, new Color(1f, 1f, 1f, 0.12f));
				G.Round(new Rect(knob.x - 18f, knob.y - 18f, 36f, 36f), 18f, new Color(1f, 1f, 1f, 0.45f));
			}
		}

		private static void PadButton(Rect r, ReSekaiIcon icon, string caption, bool held)
		{
			G.Round(r, 16f, held ? G.AccentFill : G.OverlayFill);
			if (!held) G.RoundOutline(r, 16f, 1.5f, G.OverlayEdge);
			ReSekaiIcons.Draw(new Rect(r.x, r.y + 4f, r.width, 28f), icon, Color.white, 22f);
			G.Text(new Rect(r.x, r.y + 31f, r.width, 20f), caption, 12, held ? Color.white : G.SlatePalette.TextDim, false, TextAnchor.MiddleCenter);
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
			float radius = r.height / 2f;
			G.Round(r, radius, down ? G.Colors.Press : hover ? G.Colors.Hover : outlined ? Color.clear : G.OnSlate ? G.Colors.Button : G.Colors.Trough);
			if (outlined) G.RoundOutline(r, radius, 2f, G.OnSlate ? G.Colors.Edge : G.AccentLight);
			if (hover && tip != null) G.SetTip(tip);
			float x = r.x + 14f;
			ReSekaiIcons.Draw(new Rect(x, r.y, 12f, r.height), ReSekaiIcon.Diamond, G.KeyColor, 12f);
			x += 12f;
			if (text != null) G.Text(new Rect(x + 9f, r.y, r.xMax - x - 9f, r.height), text, 13, G.TextColor);
			if (tail == null) return clicked;
			float tw = KeyTailWidth(tail, outlined);
			float th = outlined ? 22f : 28f;
			Rect t = new Rect(r.xMax - 8f - tw, r.center.y - th / 2f, tw, th);
			G.Round(t, outlined ? 6f : 14f, G.OnSlate ? G.Colors.Trough : G.SelectedColor);
			G.Text(t, tail, 12, outlined ? G.TextDim : G.KeyColor, false, TextAnchor.MiddleCenter, false, ReSekaiFont.Mono);
			return clicked;
		}

		private int heldStep;
		private int stepFinger = -1;
		private bool stepRepeated;
		private float repeatStepAt;

		/// <summary>
		/// A frame per click, and one after another while held. The kit's button keeps the press and its cancelling; holds
		/// are counted on Repaint only, since Layout and mouse events can run several times in one engine frame.
		/// </summary>
		private void DrawStepButton(Rect rect, int direction, Look look)
		{
			Event e = Event.current;
			bool enabled = GUI.enabled;
			GUI.enabled = enabled && !player.IsRecorderBusy;
			bool inside = rect.Contains(e.mousePosition);
			bool down = e.type == EventType.MouseDown && e.button == 0 && inside && GUI.enabled && claimEnabled;
			bool up = e.rawType == EventType.MouseUp && e.button == 0;
			bool forward = direction > 0;
			bool clicked = G.Button(Claim(rect), null, forward ? ReSekaiIcon.StepForward : ReSekaiIcon.StepBack, look,
				tip: forward ? "下一帧，按住按钮连续走（→；Shift+→ 前进 5 秒）" : "上一帧，按住按钮连续走（←；Shift+← 后退 5 秒）");
			bool usable = GUI.enabled && claimEnabled;
			GUI.enabled = enabled;
			if (down)
			{
				heldStep = direction;
				// IMGUI maps a tap to the primary mouse button. Follow that same finger during a hold,
				// rather than whichever other touch happens to be moving the free camera.
				stepFinger = -1;
				for (int i = 0; i < Input.touchCount; i++)
				{
					Touch touch = Input.GetTouch(i);
					if (!rect.Contains(G.ScreenToGui(touch.position))) continue;
					stepFinger = touch.fingerId;
					break;
				}
				stepRepeated = false;
				repeatStepAt = Time.realtimeSinceStartup + 0.35f;
			}
			if (clicked && !up)
			{
				// Not a pointer: a gamepad's confirm on the focused button.
				player.StepFrame(direction);
				return;
			}
			if (heldStep != direction) return;
			if (up || !usable || e.rawType == EventType.Ignore)
			{
				heldStep = 0;
				if (usable && inside && clicked && !stepRepeated) player.StepFrame(direction);
				return;
			}
			if (e.type != EventType.Repaint) return;
			if (stepFinger >= 0)
			{
				inside = false;
				for (int i = 0; i < Input.touchCount; i++)
				{
					Touch touch = Input.GetTouch(i);
					if (touch.fingerId != stepFinger) continue;
					if (touch.phase == TouchPhase.Canceled) heldStep = 0;
					inside = touch.phase != TouchPhase.Ended && heldStep != 0 && rect.Contains(G.ScreenToGui(touch.position));
					break;
				}
			}
			else if (!Input.GetMouseButton(0)) return;
			float now = Time.realtimeSinceStartup;
			if (!inside || now < repeatStepAt) return;
			stepRepeated = true;
			repeatStepAt = now + 0.06f;
			player.StepFrame(direction);
		}

		private void DrawWatchControls(Rect area, Rect stage)
		{
			ReSekaiClock clock = player.Clock;
			float h = WatchPanelHeight;
			Rect panel = Claim(new Rect(stage.x, area.yMax - Margin - h, stage.width, h));
			// Slate, almost opaque: the stage's own lettering must not show between the controls. Everything in it is drawn in
			// the slate palette (white text; the main control and the chosen camera are white pills).
			using var onSlate = G.Slate();
			G.Round(panel, 24f, G.OverlayFill);
			G.RoundOutline(panel, 24f, 1.5f, G.OverlayEdge);
			bool compact = panel.width < CompactWidth;
			float left = panel.x + 18f, right = panel.xMax - 18f;

			// Time, the show split at its chapters, length.
			long shown = (IsScrubbing ? scrubTargetMs : clock.CurrentTimeMs) - clock.StartMs;
			string now = ReSekaiClock.FormatTimeMs(shown);
			string total = ReSekaiClock.FormatClock(clock.EndMs - clock.StartMs);
			// The times in Rodin: its digits are all one width, so the running time does not shake.
			float nowW = G.Measure(now, 13) + 2f, totalW = G.Measure(total, 13) + 2f;
			float top = panel.y + 14f;
			G.Text(new Rect(left, top + 2f, nowW, 22f), now, 13, G.TextColor);
			G.Text(new Rect(right - totalW, top + 2f, totalW, 22f), total, 13, G.TextDim, false, TextAnchor.MiddleRight);
			DrawScrubber(new Rect(left + nowW + 14f, top, right - left - nowW - totalW - 28f, h - 86f), false);

			// Playback at the left: ⏮ ◀ ▶/⏸ ▶ ⏭; at the right the camera switch, the volume, the speed and 关键帧.
			// A 16:9 phone with the interface enlarged: the camera switch leaves too little, so it says 自由, the volume goes
			// without its level and the gaps are smaller.
			bool tight = ReSekaiPlayerApp.HasOriginalCamera && panel.width < TightBarWidth;
			var row = new G.Row(left, right, panel.yMax - 14f - 48f, 48f, tight ? 4f : 6f);
			if (ReSekaiPlayerApp.HasChapters)
			{
				if (G.Button(row.Left(44f, 44f), null, ReSekaiIcon.ChapterPrev, Look.Soft, tip: "上一章（PageUp）", radius: 22f)) JumpChapter(-1);
			}
			// SekaiMV: one song, no chapters to jump between, only back to the start.
			else if (G.Button(row.Left(44f, 44f), null, ReSekaiIcon.ChapterPrev, Look.Soft, tip: "回到开头", radius: 22f)) player.Seek(clock.StartMs);
			DrawStepButton(row.Left(44f, 44f), -1, Look.Soft);
			bool paused = clock.IsPaused;
			string playText = compact ? null : paused ? "播放" : "暂停";
			float playW = compact ? 60f : G.ButtonWidth("播放", ReSekaiIcon.Play, 14, 48f, null, ReSekaiIcon.None, null, true, 20f);
			bool playPressed = G.Button(row.Left(playW), playText, paused ? ReSekaiIcon.Play : ReSekaiIcon.Pause, Look.Accent, tip: "播放 / 暂停（空格）", fontSize: 14, radius: 24f);
			G.NavPrefer();   // a gamepad's ring starts here (and comes back here when its control is gone)
			if (playPressed)
			{
				PlayOrPause();
			}
			DrawStepButton(row.Left(44f, 44f), 1, Look.Soft);
			if (ReSekaiPlayerApp.HasChapters && G.Button(row.Left(44f, 44f), null, ReSekaiIcon.ChapterNext, Look.Soft, tip: "下一章（PageDown）", radius: 22f)) JumpChapter(1);

			// The camera: both choices in sight, the one in use lit (the keyframe path and the editor are in the 镜头 drawer).
			if (ReSekaiPlayerApp.HasOriginalCamera)
			{
				string[] modes = tight ? CameraModeTight : compact ? CameraModeShort : CameraModeLabels;
				int mode = G.Segmented(row.FromRight(G.SegmentedWidth(modes, 13) + 8f, 44f), modes, player.UseOriginalCamera ? 0 : 1, 13, -1, CameraModeTips, true);
				if (mode >= 0 && (mode == 0) != player.UseOriginalCamera) ToggleOriginalCamera();
			}
			// The label stays the same (the button keeps the pad's ring); the level is its small note.
			string volumeLevel = tight ? null : $"{ReSekaiAudio.Volume * 100f:F0}%";
			volumeButtonRect = row.FromRight(G.ButtonWidth("音量", ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.ChevronDown, tight ? null : "100%", false, 14f), 44f);
			if (G.Button(volumeButtonRect, "音量", ReSekaiIcon.None, volumeMenuOpen ? Look.Tinted : Look.Line, false, volumeMenuOpen ? null : "音量（↑ ↓；手柄：打开后按左右）", null, 14, ReSekaiIcon.ChevronDown, volumeLevel, null, 22f))
			{
				volumeMenuOpen = !volumeMenuOpen;
				speedMenuOpen = false;
			}
			string speedText = SpeedText(clock.PlaybackSpeed);
			speedButtonRect = row.FromRight(G.ButtonWidth(speedText, ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.ChevronDown, null, false, 14f), 44f);
			if (G.Button(speedButtonRect, speedText, ReSekaiIcon.None, speedMenuOpen ? Look.Tinted : Look.Line, false, speedMenuOpen ? null : "播放速度", null, 14, ReSekaiIcon.ChevronDown, null, null, 22f))
			{
				speedMenuOpen = !speedMenuOpen;
				volumeMenuOpen = false;
			}
			// 关键帧: records this shot at the current time, paused or playing. On the bar and not only in the 镜头 drawer, which
			// covers the side of a phone's screen that turns the camera. A narrow bar shows the mark and the count, or the
			// mark alone.
			string keyText = compact ? null : "关键帧";
			string keyCount = Timeline.Keyframes.Count.ToString();
			if (compact && KeyButtonWidth(null, keyCount, false) > row.Free) keyCount = null;
			if (KeyButton(row.FromRight(KeyButtonWidth(keyText, keyCount, false), 44f), keyText, keyCount, false, "在当前时间记录机位（K）；右侧是已有关键帧的数量"))
			{
				CaptureAndSelect();
			}
		}

		/// <summary>A play bar narrower than this has no room for its controls at their usual width (SekaiMV).</summary>
		private const float TightBarWidth = 690f;

		private static readonly string[] CameraModeShort = { "原镜头", "自由镜头" };
		private static readonly string[] CameraModeTight = { "原镜头", "自由" };
		private static readonly string[] CameraModeTips =
		{
			ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "自带的运镜（C 切换）"), "自己操作的镜头，或关键帧路径（C 切换）"
		};

		// ---- the volume pop-up over the bottom bar's 音量 button

		private const float VolumeMenuWidth = 300f;
		private const float VolumeMenuHeight = 76f;

		private Rect VolumeMenuRect
		{
			get
			{
				Rect area = G.Area;
				float x = Mathf.Clamp(volumeButtonRect.center.x - VolumeMenuWidth / 2f, area.x + Margin, Mathf.Max(area.x + Margin, area.xMax - Margin - VolumeMenuWidth));
				return new Rect(x, volumeButtonRect.y - 8f - VolumeMenuHeight, VolumeMenuWidth, VolumeMenuHeight);
			}
		}

		private static Rect VolumeTrack(Rect menu) => new Rect(menu.x + 22f, menu.y + 44f, menu.width - 44f, 18f);

		private static void SetVolumeAt(float x, Rect track)
		{
			ReSekaiAudio.Volume = Mathf.Round(Mathf.Clamp01((x - track.x) / track.width) * 100f) / 100f;
		}

		/// <summary>
		/// Taken before anything is drawn, as the speed menu: the pop-up lies on top, so what is under it must not see its
		/// presses. Dragging along it sets the volume; the wheel over it steps it; a press elsewhere closes it.
		/// </summary>
		private void VolumeMenuInput()
		{
			Event e = Event.current;
			if (!GUI.enabled) return;
			Rect menu = VolumeMenuRect;
			Rect track = VolumeTrack(menu);
			int id = volumeControlId;
			switch (e.GetTypeForControl(id))
			{
				case EventType.MouseDown:
					if (menu.Contains(e.mousePosition))
					{
						if (e.button == 0)
						{
							GUIUtility.hotControl = id;
							SetVolumeAt(e.mousePosition.x, track);
						}
						e.Use();
					}
					else if (!volumeButtonRect.Contains(e.mousePosition))
					{
						volumeMenuOpen = false;
					}
					break;
				case EventType.MouseDrag:
					if (GUIUtility.hotControl == id)
					{
						SetVolumeAt(e.mousePosition.x, track);
						e.Use();
					}
					break;
				case EventType.MouseUp:
					if (GUIUtility.hotControl == id)
					{
						GUIUtility.hotControl = 0;
						PlayerPrefs.Save();
						e.Use();
					}
					break;
				case EventType.ScrollWheel:
					if (menu.Contains(e.mousePosition) || volumeButtonRect.Contains(e.mousePosition))
					{
						float step = e.delta.y > 0f ? -0.05f : e.delta.y < 0f ? 0.05f : 0f;
						ReSekaiAudio.Volume = Mathf.Clamp01(Mathf.Round((ReSekaiAudio.Volume + step) * 20f) / 20f);
						e.Use();
					}
					break;
			}
		}

		private void DrawVolumeMenu()
		{
			Rect menu = Claim(VolumeMenuRect);
			if (Event.current.type != EventType.Repaint) return;
			G.Drop(menu, 16f, 3f, new Color(0f, 0f, 0f, 0.2f));
			G.Round(menu, 16f, G.Page.Panel);
			float volume = ReSekaiAudio.Volume;
			G.Text(new Rect(menu.x + 22f, menu.y + 12f, 120f, 24f), "音量", 13, G.TextDim);
			G.Text(new Rect(menu.xMax - 22f - 80f, menu.y + 12f, 80f, 24f), $"{volume * 100f:F0}%", 13, G.TextColor, false, TextAnchor.MiddleRight);
			Rect track = VolumeTrack(menu);
			Rect bar = new Rect(track.x, track.center.y - 3f, track.width, 6f);
			G.Round(bar, 3f, G.TrackColor);
			float cx = track.x + volume * track.width;
			if (cx - bar.x > 3f) G.Gradient(new Rect(bar.x, bar.y, cx - bar.x, 6f), 3f, G.AccentLight, G.AccentFill);
			G.Round(new Rect(cx - 9f, track.center.y - 8f, 18f, 18f), 9f, new Color(0f, 0f, 0f, 0.16f));
			G.Round(new Rect(cx - 9f, track.center.y - 9f, 18f, 18f), 9f, Color.white);
			G.RoundOutline(new Rect(cx - 9f, track.center.y - 9f, 18f, 18f), 9f, 1.5f, G.Colors.Edge);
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
			G.Drop(menu, 16f, 3f, new Color(0f, 0f, 0f, 0.2f));
			G.Round(menu, 16f, G.Page.Panel);
			for (int k = 0; k < Speeds.Length; k++)
			{
				float speed = Speeds[Speeds.Length - 1 - k];
				Rect item = new Rect(menu.x + 4f, menu.y + 4f + k * SpeedItemHeight, menu.width - 8f, SpeedItemHeight);
				bool on = Mathf.Approximately(player.Clock.PlaybackSpeed, speed);
				if (on) G.AccentSurface(item, 12f);
				else if (G.Hover(item)) G.Round(item, 12f, G.Colors.Hover);
				G.Text(item, SpeedText(speed), 14, on ? G.OnAccent : G.TextColor, on, TextAnchor.MiddleCenter);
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
				Color rest = new Color(1f, 1f, 1f, 0.28f);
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
					Bar(x0, x1, barY, barH, fillTo, ch.isWaitOrFinal ? new Color(1f, 1f, 1f, 0.14f) : rest);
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
				G.Round(tip, 15f, G.SlateDeep);
				G.RoundOutline(tip, 15f, 1.5f, G.OverlayEdge);
				G.Text(tip, text, 13, Color.white, false, TextAnchor.MiddleCenter);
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

		/// <summary>The 录制 drawer's tabs: what to record (and where), the recording's picture quality and encoder, and stills.</summary>
		private static readonly string[] OutputTabLabels = { "输出", "画质", "截屏" };

		private string DrawerTitle => drawer == Drawer.Camera ? "镜头" : drawer == Drawer.Chapters ? "章节" : drawer == Drawer.Practice ? "练习"
			: drawer == Drawer.VR ? "VR" : drawer == Drawer.Settings ? "设置" : "录制";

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
				pendingOutputTab = -1;
			}
			Rect box = Claim(DrawerRect(area));
			G.NavCover(box);   // the bottom panel's controls under the drawer cannot take the ring
			if (navIntoDrawer && Event.current.type == EventType.Repaint)
			{
				// The control nearest the top of the content (a tab, the first row), from the next frame on; a third of the way
				// in, so the hide button just left of the drawer is never nearer.
				navIntoDrawer = false;
				Vector2 at = GUIUtility.GUIToScreenPoint(new Vector2(box.x + box.width * 0.3f, box.y + 84f));
				G.NavStart(new Vector2(at.x / Screen.width, at.y / Screen.height));
			}
			// A page panel (solid: the stage or the bottom panel must not show through), its title on a slate band.
			G.Drop(box, 20f, 4f, new Color(0f, 0f, 0f, 0.2f));
			G.Round(box, 20f, G.Page.Panel);
			G.HeaderBand(new Rect(box.x, box.y, box.width, 52f), 20f);
			using (G.Slate())
			{
				G.Text(new Rect(box.x + 20f, box.y, box.width - 80f, 52f), DrawerTitle, 16, G.TextColor, true);
				if (G.Button(new Rect(box.xMax - 10f - 40f, box.y + 6f, 40f, 40f), null, ReSekaiIcon.Close, Look.Ghost, tip: "关闭（Esc）", radius: 20f))
				{
					drawer = Drawer.None;
					return;
				}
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
				// The start button stays in sight whatever the settings above it scroll to (on 输出 and 画质, which is the recording's too).
				bottom = (outputTab == 2 ? DrawScreenshotFooter(box) : DrawRecordFooter(box)) - 10f;
			}
			// The content keeps the same margin on both sides; the scroll bar, when there is one, lives in the right one.
			Rect inner = new Rect(box.x + 16f, top, box.width - 20f, Mathf.Max(40f, bottom - top));
			drawerScroll = G.DragScroll(1, inner, drawerScroll);
			G.NavKeepVisible(ref drawerScroll, inner, DrawerNavGroup);
			// The mouse wheel in screen distance, the same on every platform and window size (the kit's step).
			G.WheelScroll(DrawerNavGroup, inner, ref drawerScroll);
			GUILayout.BeginArea(inner);
			drawerScroll = GUILayout.BeginScrollView(drawerScroll, false, false, GUI.skin.horizontalScrollbar, G.ThinScrollbar, GUIStyle.none);
			G.NavGroupBegin(DrawerNavGroup, drawerScroll);
			float contentWidth = box.width - 32f;
			GUILayout.BeginVertical(GUILayout.Width(contentWidth));
			if (drawer == Drawer.Camera) DrawCameraTab(contentWidth);
			else if (drawer == Drawer.Chapters) DrawChaptersTab();
			else if (drawer == Drawer.Practice) DrawPracticeTab(contentWidth);
			else if (drawer == Drawer.VR) DrawVRTab();
			else if (drawer == Drawer.Settings) ReSekaiPlayerSettings.DrawSettingsDrawer(contentWidth, player, rateWarning, measuredRate, ToastSinkAction);
			else if (outputTab == 0) DrawRecordTab();
			else if (outputTab == 2) DrawScreenshotTab();
			else ReSekaiPlayerSettings.DrawRecordQuality(contentWidth, player, ToastSinkAction);
			GUILayout.Space(6f);
			GUILayout.EndVertical();
			GUILayout.EndScrollView();
			G.NavGroupEnd();
			GUILayout.EndArea();
		}

		private string[] FollowLabels()
		{
			int count = player.CharacterCount;
			if (followLabels != null && followLabels.Length == count + 1) return followLabels;
			followLabels = new string[count + 1];
			followLabels[0] = "自由";
			for (int i = 0; i < count; i++) followLabels[i + 1] = (i + 1).ToString();
			return followLabels;
		}

		/// <summary>So many fit into one row of numbers; with more on stage (エメラルド has 26) everyone is picked by name.</summary>
		private const int NumbersAtMost = 6;

		private bool Crowd => player.CharacterCount > NumbersAtMost;

		/// <summary>On the set in the picture, as the map has it: some MVs keep people drawn on another set, far off.</summary>
		private bool OnStageNow(int index)
		{
			if (!MapVisible && stageCentreFrame != Time.frameCount)
			{
				stageCentreFrame = Time.frameCount;
				ReSekaiStageMap.FindCentre(player);
			}
			return ReSekaiStageMap.TryRead(player, index, out _, out _);
		}

		private int stageCentreFrame;

		/// <summary>"3 号"; in a crowd also by name, as that is how they are picked.</summary>
		private string MemberTitle(int index)
		{
			string name = Crowd ? ReSekaiPractice.MemberName(player.CharacterDataIdOf(index)) : null;
			return name != null ? $"{index + 1} 号 {name}" : $"{index + 1} 号";
		}

		/// <summary>
		/// Everybody on stage by name, with the number they have on the map, after a cell for nobody. Who is not on stage now
		/// is paler, and it says so. Returns the cell picked (0 for nobody), or -1.
		/// </summary>
		private int DrawCrowd(float width, string nobody, int selected)
		{
			const float gap = 6f;
			int count = player.CharacterCount + 1, across = Mathf.Max(1, Mathf.FloorToInt((width + gap) / (82f + gap)));
			float cell = (width - gap * (across - 1)) / across;
			int picked = -1;
			Rect row = default;
			for (int i = 0; i < count; i++)
			{
				int column = i % across;
				if (column == 0)
				{
					GUILayout.Space(4f);
					row = G.LRect(36f);
				}
				Rect r = new Rect(row.x + column * (cell + gap), row.y, cell, row.height);
				if (G.Click(r, 0x4D00 + i, out bool hover, out bool down)) picked = i;
				if (Event.current.type != EventType.Repaint) continue;
				bool on = i == selected + 1;
				Color ink = on ? G.OnAccent : i == 0 || OnStageNow(i - 1) ? G.TextColor : G.TextDim;
				if (on) G.AccentSurface(r, 12f, hover, down);
				else G.Round(r, 12f, down ? G.Colors.Press : hover ? G.Colors.Hover : G.Colors.Trough);
				if (i > 0) G.Text(new Rect(r.x + 6f, r.y + 1f, 20f, 12f), i.ToString(), 9, on ? ink : G.TextDim);
				string name = i == 0 ? nobody : ReSekaiStageMap.MemberName(player.CharacterDataIdOf(i - 1));
				G.Line(new Rect(r.x + 3f, i > 0 ? r.y + 5f : r.y, r.width - 6f, i > 0 ? r.height - 5f : r.height), name ?? i.ToString(), 13, ink, on, TextAnchor.MiddleCenter, i == 0 ? ReSekaiFont.Ui : ReSekaiFont.Game);
			}
			G.LCaption("颜色淡的现在不在台上");
			return picked;
		}

		private static readonly string[] CameraModeLabels = { ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "原镜头"), "自由镜头" };

		/// <summary>
		/// The 镜头 drawer: the camera editor, the keyframes and the path at the top; then the camera mode, the presets,
		/// field of view, tilt, speed, who to look at; the keyframe list (undo, redo, clear) and the saved schemes.
		/// </summary>
		private void DrawCameraTab(float contentWidth)
		{
			ReSekaiFreeCamera cam = player.FreeCamera;
			ReSekaiReplayTimeline tl = Timeline;
			// One label in both states (the button keeps the pad's ring); lit while the editor is open.
			if (G.LButton("镜头编辑（时间轴）", ReSekaiIcon.Pencil, Look.Panel, editMode, G.LargeControlHeight,
				editMode ? "再按一次回到播放控制栏（Esc）" : "在底部打开关键帧时间轴：拖动关键帧、设置切镜和进入方式"))
			{
				SetEditMode(!editMode);
			}
			GUILayout.Space(2f);
			var top = new G.Row(G.LRect(44f), 8f);
			string count = tl.Keyframes.Count.ToString();
			if (KeyButton(top.Left(KeyButtonWidth("记录关键帧", count, false), 44f), "记录关键帧", count, false, "在当前时间记录机位（K）；右侧是已有关键帧的数量")) CaptureAndSelect();
			if (G.SwitchButton(top.Rest(44f), "镜头路径", tl.PathPlaybackEnabled, Look.Panel, 13, "开启后按关键帧自动运镜", 12f))
			{
				tl.PathPlaybackEnabled = !tl.PathPlaybackEnabled;
			}
			G.LSeparator();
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
			DrawFovRow(cam);
			cam.Roll = G.LSliderRow("倾斜", $"{cam.Roll:F0}°", cam.Roll, -45f, 45f, "点一下归零");
			cam.MoveSpeed = G.LSliderRow("移动速度", $"{cam.MoveSpeed:F1}", cam.MoveSpeed, 1f, 20f);
			if (Input.touchSupported) G.LCaption("左侧拖动：移动；左侧上升 / 下降：升降；右侧拖动：转视角；双指：视野");

			if (NobodyToPick()) G.LCaption("看向角色：现在台上没有演出者");
			else DrawFollowRow(contentWidth, cam);

			G.LSeparator();
			DrawKeyframeList();
			DrawSchemeSection();
		}

		private void DrawFollowRow(float contentWidth, ReSekaiFreeCamera cam)
		{
			Rect follow = G.LRect(Crowd ? 24f : 44f);
			float followLabel = Mathf.Ceil(G.Measure("看向角色", 12)) + 6f;
			G.Line(new Rect(follow.x, follow.y, followLabel, follow.height), "看向角色", 12, G.TextDim);
			int pick = Crowd ? DrawCrowd(contentWidth, "自由", cam.LockOnCharacterIndex) : G.Segmented(new Rect(follow.x + followLabel + 8f, follow.y, follow.width - followLabel - 8f, follow.height), FollowLabels(), cam.LockOnCharacterIndex + 1, 13, -1, null, true);
			if (pick >= 0)
			{
				cam.LockOnCharacterIndex = pick - 1;
				if (pick > 0) cam.StopTracking();
			}
			if (cam.TrackCharacterIndex >= 0) G.LCaption($"正在跟拍 {MemberTitle(cam.TrackCharacterIndex)}（在「练习」里关闭）");
		}

		private const string FovLabel = "视野（FOV）";
		private static readonly int FovResetHint = "ReSekaiFovReset".GetHashCode();

		/// <summary>
		/// 视野（FOV）: the free camera's field of view, usable at any time. On the content's own camera the row shows that
		/// camera's, and a change first takes the shot over (pose and field of view, as the remote's camera fov does) and
		/// then applies, so nothing jumps. The value the user picks is remembered for the presets
		/// (ReSekaiFreeCamera.RememberedFieldOfView, on disk once the drag is over); the value button goes back to 50° and
		/// forgets it, so the presets keep their own again. While the keyframe path drives the camera it writes the field of
		/// view every frame, so the row is dimmed; paused, a change sticks and K or 覆盖 stores it in a keyframe. Built here
		/// rather than with G.LSliderRow, whose label column (60) is narrower than the name.
		/// </summary>
		private void DrawFovRow(ReSekaiFreeCamera cam)
		{
			bool original = ReSekaiPlayerApp.HasOriginalCamera && player.UseOriginalCamera;
			bool driven = cam.DrivenByReplayPath;
			float shown = Mathf.Clamp(original && player.MainCamera != null ? player.MainCamera.fieldOfView : cam.FieldOfView, 10f, 110f);
			const float valueWidth = 46f;
			float labelWidth = Mathf.Max(60f, Mathf.Ceil(G.Measure(FovLabel, 12)) + 2f);
			bool was = GUI.enabled;
			GUI.enabled = was && !driven;
			Rect r = G.LRect(30f);
			G.Line(new Rect(r.x, r.y, labelWidth, r.height), FovLabel, 12, G.TextDim);
			// The value is the reset button, drawn like G.Button's Ghost look but known by a fixed hint: G.Button takes its
			// identity from its text, and on the MV camera the number follows the shot every frame, which would lose a
			// click or the gamepad's ring between press and release.
			Rect v = new Rect(r.xMax - valueWidth, r.y, valueWidth, r.height);
			bool reset = G.Click(v, FovResetHint, out bool hover, out bool down);
			if (Event.current.type == EventType.Repaint)
			{
				if (hover) G.Round(v, v.height * 0.5f, down ? G.Colors.Press : G.Colors.Hover);
				G.Text(v, $"{shown:F0}°", 13, G.TextColor, false, TextAnchor.MiddleCenter);
				if (hover) G.SetTip("点一下恢复默认（50°），机位预设也改回各自的视野");
			}
			float picked = G.Slider(new Rect(r.x + labelWidth + 8f, r.y + 3f, r.width - labelWidth - valueWidth - 18f, 24f), shown, 10f, 110f);
			GUI.enabled = was;
			if (driven)
			{
				// Also keeps a gamepad's step on a slider focused before playing from reaching the camera.
				G.LCaption("镜头路径正在控制视野，暂停后可调整");
				return;
			}
			if (!reset && Mathf.Abs(picked - shown) < 0.001f) return;
			// Taking the shot over gives the free camera the shot's field of view, so it comes first.
			if (original) player.UseOriginalCamera = false;
			cam.FieldOfView = reset ? ReSekaiFreeCamera.DefaultFieldOfView : picked;
			ReSekaiFreeCamera.RememberedFieldOfView = reset ? 0f : picked;
			fovSaveAt = Time.unscaledTime + 1f;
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
				G.Text(new Rect(r.x + 12f, r.y, 58f, r.height), ReSekaiClock.FormatClock(chapter.startMs - player.Clock.StartMs), 13, on ? G.AccentInk : G.TextDim, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
				G.Line(new Rect(r.x + 74f, r.y, r.width - 84f, r.height), chapter.label, 14, G.TextColor, on);
			}
		}

		/// <summary>How a picture of this size is rendered with a profile: in one go, or in several passes put together.</summary>
		private static string RenderDescription(ReSekaiQualityProfile q, int width, int height)
		{
			int grid = ReSekaiRenderQuality.JitterGrid(q, width, height, out float scale);
			string size = $"{Mathf.RoundToInt(width * scale) & ~1}×{Mathf.RoundToInt(height * scale) & ~1}";
			return grid > 1 ? $"每帧分 {grid * grid} 次按 {size} 渲染合成" : $"按 {size} 渲染";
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
			string notice = null;
			if (fits + 0.01f < q.superSample)
			{
				notice = $"显卡内存不够按 {q.superSample:0.##}× 超采样观看 {size.x}×{size.y}，已降到 {fits:0.##}×（录制会分次渲染，画质不降）";
			}
			else
			{
				// The card's own MSAA limit, or its memory (MsaaLowered tells them apart).
				notice = ReSekaiPlayerSettings.MsaaLowered(q, size.x, size.y, "观看已降到");
			}
			string key = notice == null ? null : notice + size;
			if (key == previewFitShown) return;
			previewFitShown = key;
			if (notice == null) return;
			Debug.Log("[ReSekaiPlayerHud] " + notice);
			Toast(notice, ReSekaiToastKind.Warn, 6f);
		}

		// ---- 录制

		private void DrawScreenshotTab()
		{
			ReSekaiScreenshot shot = player.Screenshot;
			if (Event.current.type == EventType.Layout) shownScreenshotFormat = shot.Format;
			G.LLabel("格式");
			int pick = G.LSegmented(ReSekaiScreenshot.FormatLabels, (int)shot.Format);
			if (pick >= 0) shot.Format = (ReSekaiScreenshot.ImageFormat)pick;
			if (shownScreenshotFormat == ReSekaiScreenshot.ImageFormat.Png && ReSekaiScreenshot.CanPng16)
			{
				shot.Png16 = G.LSwitchRow("16 位色深", shot.Png16, "文件大一倍，给后期调色用");
			}

			GUILayout.Space(6f);
			ReSekaiScreenshot.Options chosen = shot.Chosen();
			G.LLabel("分辨率", $"{chosen.Width}×{chosen.Height}");
			// Three to a line (six do not fit one line on a narrow drawer), in one trough as the tab's other choices are:
			// equal cells, the chosen one filled with the accent.
			string[] labels = ReSekaiScreenshot.ResolutionLabels;
			const int perLine = 3;
			const float cell = 36f, pad = 4f;
			int lines = (labels.Length + perLine - 1) / perLine;
			Rect grid = G.LRect(pad + lines * (cell + pad));
			if (Event.current.type == EventType.Repaint)
			{
				G.Round(grid, cell * 0.5f + pad, G.Colors.Trough);
				G.RoundOutline(grid, cell * 0.5f + pad, 1f, G.Hairline);
			}
			float cellWidth = (grid.width - pad * 2f) / perLine;
			for (int i = 0; i < labels.Length; i++)
			{
				bool selected = i == (int)shot.Resolution;
				var at = new Rect(grid.x + pad + cellWidth * (i % perLine), grid.y + pad + (cell + pad) * (i / perLine), cellWidth, cell);
				if (G.Button(at, labels[i], ReSekaiIcon.None, Look.Ghost, selected, bold: selected))
					shot.Resolution = (ReSekaiScreenshot.ResolutionPreset)i;
			}
			GUILayout.Space(4f);

			GUILayout.Space(6f);
			G.LLabel("画质");
			pick = G.LSegmented(ReSekaiScreenshot.QualitySourceLabels, shot.UseRecordQuality ? 0 : 1);
			if (pick >= 0) shot.UseRecordQuality = pick == 0;
			string lowered = ReSekaiPlayerSettings.MsaaLowered(chosen.Quality, chosen.Width, chosen.Height, "截屏降到");
			G.LCaption($"{chosen.Quality.Summary()}。{RenderDescription(chosen.Quality, chosen.Width, chosen.Height)}"
				+ (lowered != null ? $"。{lowered}。" : "。"), G.TextDim);

			GUILayout.Space(6f);
#if UNITY_ANDROID && !UNITY_EDITOR
			G.LCaption("存到相册 " + ReSekaiPaths.AndroidPictures + "（Android 9 及更早存到应用目录）");
#else
			G.LLabel("保存到");
			G.LCaption(ReSekaiPaths.Pictures, G.TextDim);
			if (G.LButton("打开文件夹", ReSekaiIcon.Folder)) OpenFolder(ReSekaiPaths.Pictures);
#endif
		}

		private float DrawScreenshotFooter(Rect box)
		{
			var button = new Rect(box.x + 16f, box.yMax - 16f - 48f, box.width - 32f, 48f);
			G.Fill(new Rect(button.x, button.y - 10f, button.width, 1f), G.Hairline);
			if (G.Button(button, Application.isMobilePlatform ? "截屏" : "截屏（F12）", ReSekaiIcon.Image, Look.Accent, fontSize: 15)) TakeScreenshot();
			return button.y - 10f;
		}

		private void DrawRecordTab()
		{
			ReSekaiOfflineRecorder rec = player.Recorder;
			EnsureRange();
			// SekaiVL: the choices below are kept for the next live and the next start (ReSekaiOfflineRecorder.SaveChoices).
			bool changed = false;
			G.LLabel("格式");
			int pick = G.LSegmented(ModeLabels, Array.IndexOf(Modes, rec.Mode));
			if (pick >= 0 && Modes[pick] != rec.Mode)
			{
				rec.Mode = Modes[pick];
				changed = true;
			}
			GUILayout.Space(4f);
			G.LLabel("画面");
			// The note under the choice follows the kind as this pass was laid out, so a pick does not add or drop a line
			// within its own event.
			ReSekaiPanoramaKind laidOut = rec.Panorama;
			pick = G.LSegmented(ReSekaiPanorama.KindLabels, Array.IndexOf(ReSekaiPanorama.Kinds, rec.Panorama));
			if (pick >= 0 && ReSekaiPanorama.Kinds[pick] != rec.Panorama)
			{
				rec.Panorama = ReSekaiPanorama.Kinds[pick];
				Vector2Int first = rec.Panorama == ReSekaiPanoramaKind.None ? RecordSizes[1] : ReSekaiPanorama.Sizes(rec.Panorama)[0];
				rec.Width = first.x;
				rec.Height = first.y;
				changed = true;
			}
			if (laidOut != ReSekaiPanoramaKind.None) G.LCaption(PanoramaNote(laidOut));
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
			if (pick >= 0 && pick != sizeIndex)
			{
				rec.Width = sizes[pick].x;
				rec.Height = sizes[pick].y;
				changed = true;
			}
			GUILayout.Space(4f);
			G.LLabel("帧率");
			int fpsIndex = rec.Fps == 30 ? 0 : rec.Fps == 60 ? 1 : -1;
			pick = G.LSegmented(FpsLabels, fpsIndex);
			if (pick >= 0 && pick != fpsIndex)
			{
				rec.Fps = pick == 0 ? 30 : 60;
				changed = true;
			}
			GUILayout.Space(6f);
			bool audio = G.LSwitchRow(ReSekaiPlayerApp.HasLipSync ? "录声音和 MC 口型" : "录声音", rec.IncludeAudio, "要先实时播放一遍");
			if (audio != rec.IncludeAudio)
			{
				rec.IncludeAudio = audio;
				changed = true;
			}
			if (changed) rec.SaveChoices();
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
				? rec.VideoUnavailableReason ?? ReSekaiOfflineRecorder.EncoderUnavailableReason(ReSekaiRenderQuality.Record)
					?? ReSekaiOfflineRecorder.PanoramaUnavailableReason(rec.Panorama, ReSekaiRenderQuality.Record) : null;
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
			if (G.Button(new Rect(foot.x, foot.yMax - 48f, w, 48f), "开始录制", ReSekaiIcon.Record, Look.Accent, fontSize: 15))
			{
				string audioNote = rec.IncludeAudio ? $"先实时播放 {ReSekaiClock.FormatClock(rangeEndMs - rangeStartMs)} 录声音，再逐帧渲染。" : "不含声音，MC 嘴不会动。";
				string renderNote;
				if (rec.Panorama != ReSekaiPanoramaKind.None)
				{
					Vector2Int view = rec.PanoramaViewSize(ReSekaiRenderQuality.Record);
					Vector2Int baseView = ReSekaiPanorama.BaseViewSize(rec.Panorama, rec.Width, rec.Height);
					renderNote = $"{ReSekaiPanorama.Describe(rec.Panorama)}：每帧渲染 {ReSekaiPanorama.RenderCount(rec.Panorama, rec.Width, rec.Height)} 个方向（最大 {view.x}×{view.y}）再拼起来，比普通录制慢得多。"
						+ ReSekaiPlayerSettings.MsaaCut(ReSekaiRenderQuality.Record, baseView.x, baseView.y);
				}
				else
				{
					int grid = ReSekaiRenderQuality.JitterGrid(ReSekaiRenderQuality.Record, rec.Width, rec.Height, out float scale);
					renderNote = (grid > 1
						? $"显卡内存放不下一次 {ReSekaiRenderQuality.Record.superSample:0.##}× 超采样：每帧分 {grid * grid} 次按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染再合成，画质不变，比一次渲染稍慢（像素总量一样，多出每次渲染的固定开销）。"
						: scale > 1.01f ? $"按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染。" : string.Empty)
						+ ReSekaiPlayerSettings.MsaaCut(ReSekaiRenderQuality.Record, rec.Width, rec.Height);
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

		/// <summary>
		/// The messages (the kit's toasts) at the top centre of the stage, under the top bar or the recording banner; with
		/// the controls hidden (often to record the screen) each shows only briefly.
		/// </summary>
		private void DrawToasts(Rect area)
		{
			bool recording = player.IsRecorderBusy;
			bool bars = hudVisible && !recording;
			Rect stage = bars ? StageRect(area) : new Rect(area.x + Margin, area.y + Margin, area.width - Margin * 2f, area.height - Margin * 2f);
			float top = area.y + (recording ? 136f : BelowTopBar);
			float brief = hudVisible || recording ? 0f : HiddenToastSec;
			float used = toasts.Draw(stage, top, 560f, brief);
			readouts.Draw(stage, top + used, 560f, brief);
		}

		private void DrawConfirm(Rect area)
		{
			G.Fill(G.Full, G.ModalScrim);
			float w = Mathf.Min(440f, area.width - 40f);
			float textHeight = Mathf.Max(48f, G.ParagraphHeight(confirmText, 15, w - 56f));
			float h = 28f + textHeight + 24f + 48f + 24f;
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
			G.FloatingPanel(box, 20f);
			G.Paragraph(new Rect(box.x + 28f, box.y + 28f, w - 56f, textHeight), confirmText, 15, G.TextColor, false, TextAnchor.MiddleCenter);
			float bw = (w - 48f - 12f) / 2f;
			float by = box.yMax - 24f - 48f;
			if (G.Button(new Rect(box.x + 24f, by, bw, 48f), "取消", ReSekaiIcon.None, Look.Panel, false, "取消（Esc）", null, 14, bold: true)) confirmText = null;
			// Return answers yes (HandleKeyboard), Esc no.
			if (G.Button(new Rect(box.x + 36f + bw, by, bw, 48f), "确定", ReSekaiIcon.None, Look.Accent, false, "确定（Return）", null, 14)) Confirm();
		}
	}
}
