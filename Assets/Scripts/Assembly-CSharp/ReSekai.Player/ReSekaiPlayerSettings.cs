using System;
using System.Collections.Generic;
using UnityEngine;
using G = global::ReSekai.ReSekaiGui;
using Look = global::ReSekai.ReSekaiGui.Look;
using PadControl = ReSekai.ReSekaiGamepad.Control;

namespace ReSekai
{
	/// <summary>
	/// The player's settings, drawn by one piece of code in two places: as cards on the start frame's settings page (no
	/// player needed: the saved watching quality, frame rate, HDR, volume, spatial audio, gamepad mapping, keyboard
	/// shortcuts) and in the player's 设置 drawer (the same, plus what needs the running player: the picture size in use,
	/// 观看分辨率, the audience and the stage fade). The 录制 drawer draws the recording quality with the same code.
	/// Everything is laid out in fixed-height strips (<see cref="Form.Take"/>): the page takes them from its card
	/// (ReSekaiLauncher.Sheet), the drawer from GUILayout, so both look and behave the same. The pref keys and the remote
	/// control's quality schema are those of ReSekaiRenderQuality, ReSekaiAudio, ReSekaiSpatialAudio and ReSekaiGamepad.
	/// </summary>
	public static class ReSekaiPlayerSettings
	{
		// ------------------------------------------------------------------ the drawing surface

		/// <summary>
		/// Where the settings are drawn: a card column of the settings page, or the drawer's scrolling GUILayout area. All
		/// controls take a full-width strip of a known height (computed from <see cref="Width"/>, never from the strip: in
		/// GUILayout's layout pass it is a placeholder). What hangs under a control (rows a switch reveals) is decided from
		/// the state before the control is drawn, so the layout pass and the event after it ask for the same strips.
		/// </summary>
		public sealed class Form
		{
			private ReSekaiLauncher.Sheet sheet;
			private float width;
			private int cards;

			/// <summary>The running player in the drawer; null on the settings page.</summary>
			public IReSekaiPlayer Player { get; private set; }
			/// <summary>Watching cannot keep the chosen frame rate (the drawer measures it); false on the page.</summary>
			public bool RateWarning;
			/// <summary>Frames a second measured while watching, for the warning's text.</summary>
			public float MeasuredRate;

			public bool OnPage => sheet != null;

			/// <summary>Width of a strip.</summary>
			public float Width => sheet != null ? sheet.Width : width;

			internal void Reset(ReSekaiLauncher.Sheet onPage, float drawerWidth, IReSekaiPlayer player, Action<string, ReSekaiToastKind> say)
			{
				sheet = onPage;
				width = drawerWidth;
				Player = player;
				RateWarning = false;
				MeasuredRate = 0f;
				cards = 0;
				ReSekaiPlayerSettings.say = say;
				ApplyPendingToggles();
			}

			/// <summary>A full-width strip of this height, then a gap.</summary>
			public Rect Take(float height, float gapAfter = 10f)
			{
				if (sheet != null) return sheet.Take(height, gapAfter);
				Rect r = GUILayoutUtility.GetRect(10f, height, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.Height(height));
				if (gapAfter > 0f) GUILayout.Space(gapAfter);
				return r;
			}

			/// <summary>A card on the page (after a section heading, when given); a heading with a hairline above it in the drawer.</summary>
			public void BeginCard(string key, string title, string section = null)
			{
				if (sheet != null)
				{
					if (section != null) sheet.Section(section);
					sheet.Begin(key, title);
					return;
				}
				if (cards++ > 0)
				{
					GUILayout.Space(8f);
					G.Fill(Take(1f, 16f), G.Hairline);
				}
				G.Title(Take(24f, 12f), title, 15);
			}

			public void EndCard()
			{
				if (sheet != null) sheet.End();
				else GUILayout.Space(4f);
			}

			/// <summary>A small dim label over a control, with an optional value at its right end.</summary>
			public void Label(string text, string value = null)
			{
				Rect r = Take(20f, 6f);
				float valueWidth = value != null ? G.Measure(value, 12, false, ReSekaiFont.Mono) + 4f : 0f;
				G.Line(new Rect(r.x, r.y, r.width - valueWidth - (value != null ? 8f : 0f), r.height), text, 12, G.TextDim);
				if (value != null) G.Text(new Rect(r.xMax - valueWidth, r.y, valueWidth, r.height), value, 12, G.TextColor, false, TextAnchor.MiddleRight, false, ReSekaiFont.Mono);
			}

			/// <summary>Wrapped small text. Callers keep it non-empty whenever they draw it, so the strip count stays the same.</summary>
			public void Note(string text, Color? color = null, float gapAfter = 10f)
			{
				if (string.IsNullOrEmpty(text)) text = " ";
				float h = Mathf.Max(18f, G.ParagraphHeight(text, 12, Width));
				G.Paragraph(Take(h, gapAfter), text, 12, color ?? G.TextFaint);
			}

			/// <summary>
			/// One short line with a 说明 button at its right end; the button opens <paramref name="details"/> under it (收起
			/// closes them). Long explanations stay out of the way until asked for.
			/// </summary>
			public void Explain(string brief, string details, Color? color = null)
			{
				string id = "explain\u0001" + brief;
				bool open = Opened(id);
				// One label in both states (the button keeps the pad's ring); tinted while open.
				const string label = "说明";
				float bw = G.ButtonWidth(label, ReSekaiIcon.None, 13, 32f, null, ReSekaiIcon.None, null, false, 12f);
				Rect row = Take(32f, open ? 4f : 10f);
				Rect text = new Rect(row.x, row.y, row.width - bw - 8f, row.height);
				G.Line(text, brief, 12, color ?? G.TextFaint);
				if (Event.current.type == EventType.Repaint && G.Fit(brief, text.width, 12) != brief && G.Hover(text)) G.SetTip(brief);
				if (G.Button(new Rect(row.xMax - bw, row.y, bw, row.height), label, ReSekaiIcon.None, open ? Look.Tinted : Look.Ghost, false, open ? "收起说明" : "展开说明", null, 13)) Toggle(id);
				if (open) Note(details, G.TextFaint);
			}

			/// <summary>One of several, side by side (the kit's one selected look). Returns the index clicked, or -1.</summary>
			public int Choice(string[] labels, int selected, string[] tips = null, int dangerIndex = -1)
			{
				return G.Segmented(Take(44f, 10f), labels, selected, labels.Length > 4 ? 12 : 13, dangerIndex, tips, true);
			}

			/// <summary>Label and value over a slider.</summary>
			public float Slider(string label, string valueText, float value, float min, float max)
			{
				Label(label, valueText);
				return G.Slider(Take(30f, 10f), value, min, max);
			}

			/// <summary>A switch with its label (and a one-line note) on a raised strip; the whole strip toggles it.</summary>
			public bool Switch(string label, bool on, string note = null)
			{
				float h = note != null ? G.SwitchRowHeight : 48f;
				Rect r = Take(h, 8f);
				bool clicked = G.Click(r, ("ReSekaiSettingSwitch" + label).GetHashCode(), out bool hover, out bool down);
				if (clicked) on = !on;
				if (Event.current.type != EventType.Repaint) return on;
				bool focused = G.LastControlFocused;
				G.Round(r, 14f, down ? G.SelectedColor : hover ? Color.Lerp(G.Raised, G.SelectedColor, 0.5f) : G.Raised);
				float textW = r.width - 14f - 68f;
				bool cut = G.Measure(label, 14) > textW || (note != null && G.Measure(note, 12) > textW);
				if (cut)
				{
					string tip = note != null ? label + "\n" + note : label;
					if (hover) G.SetTip(tip);
					else if (focused) G.SetFocusTip(tip);
				}
				if (note == null)
				{
					G.Line(new Rect(r.x + 14f, r.y, textW, r.height), label, 14, G.TextColor);
				}
				else
				{
					G.Line(new Rect(r.x + 14f, r.y + 6f, textW, 24f), label, 14, G.TextColor);
					G.Line(new Rect(r.x + 14f, r.y + 30f, textW, 20f), note, 12, G.TextFaint);
				}
				G.DrawSwitch(new Rect(r.xMax - 12f - 44f, r.center.y - 13f, 44f, 26f), on);
				return on;
			}

			public bool Button(string text, ReSekaiIcon icon = ReSekaiIcon.None, Look look = Look.Panel, string tip = null)
			{
				return G.Button(Take(G.LargeControlHeight, 10f), text, icon, look, false, tip, null, 13);
			}

			/// <summary>
			/// A row that shows or hides a group of settings under it, with a chevron; true while open (as of the last
			/// layout pass). Opening applies from the next layout pass.
			/// </summary>
			public bool Expander(string id, string label)
			{
				bool open = Opened(id);
				Rect r = Take(40f, open ? 12f : 10f);
				// One label in both states (the button keeps the pad's ring); the chevron says which.
				if (G.Button(r, label, ReSekaiIcon.None, Look.Line, false, open ? "收起" : "展开", null, 13, open ? ReSekaiIcon.ChevronUp : ReSekaiIcon.ChevronDown)) Toggle(id);
				return open;
			}
		}

		// Open explanations and groups, shared by the page and the drawer; changes wait for the next layout pass.
		private static readonly HashSet<string> opened = new HashSet<string> { "record-advanced" };
		private static readonly List<string> pendingToggles = new List<string>();

		/// <summary>Every group and explanation open (for pictures: a test probe sets it; never saved).</summary>
		public static bool ExpandAll;

		private static bool Opened(string id) => ExpandAll || opened.Contains(id);

		private static void Toggle(string id)
		{
			if (!pendingToggles.Contains(id)) pendingToggles.Add(id);
		}

		private static void ApplyPendingToggles()
		{
			if (pendingToggles.Count == 0 || Event.current == null || Event.current.type != EventType.Layout) return;
			foreach (string id in pendingToggles)
			{
				if (!opened.Remove(id)) opened.Add(id);
			}
			pendingToggles.Clear();
		}

		private static readonly Form pageForm = new Form();
		private static readonly Form drawerForm = new Form();
		private static Action<string, ReSekaiToastKind> say;
		private static readonly Action<string, ReSekaiToastKind> pageSay = (text, kind) =>
		{
			ReSekaiLauncher launcher = ReSekaiLauncher.Shown;
			if (launcher != null) launcher.Say(text, kind);
		};

		private static void Say(string text, ReSekaiToastKind kind = ReSekaiToastKind.Info) => say?.Invoke(text, kind);

		// ------------------------------------------------------------------ entry points

		/// <summary>
		/// The player's cards on the settings page (ReSekaiLauncher host.LeftCards): 画质与帧率 under the page's 显示, then
		/// 声音 and 操作 (手柄与键盘), each under its own section heading. Works with no MV loaded: it shows and saves the
		/// watching profile, which the next MV starts with.
		/// </summary>
		public static void DrawSettingsPageCards(ReSekaiLauncher.Sheet s)
		{
			Form f = pageForm;
			f.Reset(s, 0f, ReSekaiPlayer.Current, pageSay);
			DrawQualityCard(f);
			DrawSoundCard(f, "声音");
			DrawControlsCard(f, "操作");
			Tick();
		}

		/// <summary>
		/// The player's 设置 drawer, inside its GUILayout scroll area <paramref name="width"/> wide: the same cards as the
		/// settings page, with what needs the running player added.
		/// </summary>
		public static void DrawSettingsDrawer(float width, IReSekaiPlayer player, bool rateWarning, float measuredRate, Action<string, ReSekaiToastKind> toast)
		{
			Form f = drawerForm;
			f.Reset(null, width, player, toast);
			f.RateWarning = rateWarning;
			f.MeasuredRate = measuredRate;
			DrawQualityCard(f);
			DrawSoundCard(f, null);
			DrawControlsCard(f, null);
		}

		/// <summary>The 录制 drawer's 画质 tab: the recording profile, with the same controls as the watching one plus the encoder.</summary>
		public static void DrawRecordQuality(float width, IReSekaiPlayer player, Action<string, ReSekaiToastKind> toast)
		{
			Form f = drawerForm;
			f.Reset(null, width, player, toast);
			if (player == null) return;
			ReSekaiQualityProfile q = ReSekaiRenderQuality.Record;
			string before = JsonUtility.ToJson(q);
			f.BeginCard("rs-record-quality", "录制画质");
			DrawProfile(f, true);
			f.EndCard();
			DrawEncoder(f, q);
			if (JsonUtility.ToJson(q) != before) QualityChanged(f, true);
		}

		// ------------------------------------------------------------------ saving, gamepad capture (once a frame)

		private static float saveAt = -1f;
		private static int tickFrame = -1;
		private static bool quitHooked;

		/// <summary>
		/// Once a frame (the HUD's Update, the settings page's drawing): writes a changed quality profile once the drag is
		/// over, and takes the gamepad control being chosen for a role.
		/// </summary>
		public static void Tick()
		{
			if (tickFrame == Time.frameCount) return;
			tickFrame = Time.frameCount;
			if (saveAt > 0f && Time.unscaledTime >= saveAt && !Input.GetMouseButton(0)) Flush();
			TickCapture();
		}

		/// <summary>Writes a pending quality change now (the HUD going away, the app quitting).</summary>
		public static void Flush()
		{
			if (saveAt <= 0f) return;
			saveAt = -1f;
			ReSekaiRenderQuality.Save();
		}

		private static void QualityChanged(Form f, bool forRecording)
		{
			saveAt = Time.unscaledTime + 1f;
			if (!quitHooked)
			{
				quitHooked = true;
				Application.quitting += Flush;
			}
			IReSekaiPlayer p = f.Player;
			if (!forRecording && p != null && !p.IsRecorderBusy) p.ApplyQuality(ReSekaiRenderQuality.Preview);
		}

		private static int captureRole = -1;
		private static int captureFrame;
		private static float captureUntil;
		private static int padRowsFrame = -10;

		/// <summary>A gamepad role is waiting for the control the user presses for it (ReSekaiGamepad.Capturing meanwhile).</summary>
		public static bool Capturing => captureRole >= 0;

		/// <summary>
		/// Back (Esc, Android back) while a role waits for its control: cancels that and returns true, so the caller goes
		/// no further back. The pad's own buttons are taken by the capture itself.
		/// </summary>
		public static bool TakeBack()
		{
			if (captureRole < 0) return false;
			CancelCapture("已取消");
			return true;
		}

		public static void CancelCapture(string message = null)
		{
			if (captureRole < 0) return;
			captureRole = -1;
			ReSekaiGamepad.Capturing = false;
			if (message != null) Say(message);
		}

		private static void StartCapture(int role)
		{
			captureRole = role;
			captureFrame = Time.frameCount;
			captureUntil = Time.unscaledTime + 6f;
			padRowsFrame = Time.frameCount;
			ReSekaiGamepad.Capturing = true;
		}

		/// <summary>The next control pressed goes to the role (the one that had it takes the role's old control); 6 s, Esc or leaving the rows cancel.</summary>
		private static void TickCapture()
		{
			if (captureRole < 0) return;
			if (Time.frameCount - padRowsFrame > 3)
			{
				CancelCapture();
				return;
			}
			if (Time.frameCount <= captureFrame) return;   // the press that started it
			if (!ReSekaiGamepad.Connected)
			{
				CancelCapture("手柄已断开，已取消");
				return;
			}
			if (Time.unscaledTime > captureUntil)
			{
				CancelCapture("没有按下按键，已取消");
				return;
			}
			if (!ReSekaiGamepad.TryCapture(out PadControl control)) return;
			var role = (ReSekaiGamepad.Button)captureRole;
			captureRole = -1;
			ReSekaiGamepad.Capturing = false;
			int other = ReSekaiGamepad.Assign(role, control);
			string name = ReSekaiGamepad.ControlName(control);
			Say(other >= 0
				? $"「{RoleBase[(int)role]}」改为 {name}，「{RoleBase[other]}」换到 {ReSekaiGamepad.Name((ReSekaiGamepad.Button)other)}"
				: $"「{RoleBase[(int)role]}」：{name}", ReSekaiToastKind.Success);
			ReSekaiGamepad.Pulse();
		}

		// ------------------------------------------------------------------ 画质与帧率

		private static readonly string[] SuperSampleLabels = { "关", "1.5×", "2×", "3×", "4×" };
		private static readonly string[] AnisoLabels = { "关", "2×", "4×", "8×", "16×" };
		private static readonly int[] AnisoValues = { 0, 2, 4, 8, 16 };
		private static readonly string[] HdrPeakLabels = { "400", "600", "1000" };
		private static readonly string[] CodecLabels = { "H.264", "H.265", ReSekaiRenderQuality.AppleEncoder ? "H.265 硬件" : "H.265 显卡" };
		/// <summary>The text field on 录制 › 画质.</summary>
		public const string EncoderArgsField = "rs-encoder-args";
		private static readonly string[] EncoderPresetLabels = { "快", "中", "慢", "最慢" };

		private static void DrawQualityCard(Form f)
		{
			f.BeginCard("rs-player-quality", "画质与帧率");
			DrawProfile(f, false);
			DrawFrameRate(f);
			if (f.Player != null) DrawView(f);
			DrawHdrDisplay(f);
			f.EndCard();
		}

		/// <summary>
		/// A quality profile: what it comes to now (with a player), the preset, a summary, and every option behind 全部画质
		/// 选项. Recording adds the encoder. A change is saved a second after the drag ends; watching applies it at once.
		/// </summary>
		private static void DrawProfile(Form f, bool forRecording)
		{
			IReSekaiPlayer p = f.Player;
			if (forRecording && p == null) return;
			ReSekaiQualityProfile q = forRecording ? ReSekaiRenderQuality.Record : ReSekaiRenderQuality.Preview;
			string before = JsonUtility.ToJson(q);

			if (p != null) f.Note(InUse(p, q, forRecording), G.TextDim);
			else f.Note(ReSekaiPlayer.Words("观看", ReSekaiPlayerApp.Noun, "时使用，下次播放时生效；录制画质在播放界面的「录制」中设置。"), G.TextFaint);

			f.Label("预设");
			int pick = f.Choice(ReSekaiRenderQuality.PresetLabels, MatchingPreset(q, forRecording, before));
			if (pick >= 0) ApplyPreset(q, pick, forRecording);
			f.Note(q.Summary(), G.TextDim);

			// Open as of the last layout pass (a click opens it from the next one).
			if (f.Expander(forRecording ? "record-advanced" : "watch-advanced", "全部画质选项")) DrawAdvanced(f, q, forRecording);

			if (JsonUtility.ToJson(q) != before) QualityChanged(f, forRecording);
		}

		/// <summary>Supersampling, anisotropic filtering, SMAA, dithering, model detail, bloom, the stage screens.</summary>
		private static void DrawAdvanced(Form f, ReSekaiQualityProfile q, bool forRecording)
		{
			IReSekaiPlayer p = f.Player;
			Vector2Int target = p == null ? Vector2Int.zero : forRecording ? new Vector2Int(p.Recorder.Width, p.Recorder.Height) : p.CurrentOutputSize;
			bool sized = target.x >= 16 && target.y >= 16;
			// Decided before the controls, so a change does not add or drop a line within this event.
			bool fitWarn = sized && ReSekaiRenderQuality.EffectiveScale(q, target.x, target.y) + 0.01f < q.superSample;

			f.Label("超采样（按几倍分辨率渲染再缩小）");
			int pick = f.Choice(SuperSampleLabels, Array.FindIndex(ReSekaiRenderQuality.SuperSampleSteps, v => Mathf.Abs(v - q.superSample) < 0.01f));
			if (pick >= 0) q.superSample = ReSekaiRenderQuality.SuperSampleSteps[pick];
			if (fitWarn)
			{
				float fits = sized ? ReSekaiRenderQuality.EffectiveScale(q, target.x, target.y) : 1f;
				string text;
				if (forRecording)
				{
					int grid = ReSekaiRenderQuality.JitterGrid(q, target.x, target.y, out float renderScale);
					text = $"{target.x}×{target.y} 下显卡内存放不下一次 {q.superSample:0.##}×：每帧分 {grid * grid} 次按 {renderScale:0.##}× 渲染再合成，画质不变，稍慢。";
				}
				else
				{
					text = $"{target.x}×{target.y} 下显卡内存只够 {fits:0.##}×，观看已降到 {fits:0.##}×（录制不受影响）。";
				}
				f.Note(text, G.WarnColor);
			}

			f.Label("各向异性过滤");
			pick = f.Choice(AnisoLabels, Array.IndexOf(AnisoValues, q.aniso));
			if (pick >= 0) q.aniso = AnisoValues[pick];

			q.smaa = f.Switch("SMAA 边缘抗锯齿", q.smaa, "游戏自带，几乎不费性能");
			q.dither = f.Switch("去色带抖动", q.dither, "渐变处加少量噪点，避免色带");
			q.lodBias = Mathf.Round(f.Slider("模型细节（原版 0.3）", q.lodBias.ToString("0.0"), q.lodBias, 0.3f, 8f) * 10f) / 10f;
			q.bloom = Mathf.Round(f.Slider("泛光强度", q.bloom.ToString("0.00") + "×", q.bloom, 0f, 3f) * 20f) / 20f;
			if (ReSekaiRenderQuality.MonitorLabels.Length < 2) return;
			f.Label("舞台大屏清晰度");
			pick = f.Choice(ReSekaiRenderQuality.MonitorLabels, q.monitor);
			if (pick >= 0) q.monitor = pick;
		}

		/// <summary>Recording only: the MP4 encoder, its speed and quality, colour depth, and HDR video.</summary>
		private static void DrawEncoder(Form f, ReSekaiQualityProfile q)
		{
			IReSekaiPlayer p = f.Player;
			Vector2Int target = new Vector2Int(p.Recorder.Width, p.Recorder.Height);
			string argsProblem = ReSekaiEncoderArgs.Problem(q.encoderArgs);
			string encoderProblem = ReSekaiOfflineRecorder.EncoderUnavailableReason(q);
			if (encoderProblem == argsProblem) encoderProblem = null; // said under its own field
			string[] hdrLabels = ReSekaiRenderQuality.HdrLabels;
			bool hdrVideo = q.hdr > 0 && hdrLabels.Length > 1;
			// SekaiVL: 录制 › 画面 can be a panorama, which takes no Dolby Vision (as the state was before the controls).
			string panoramaProblem = hdrVideo ? ReSekaiOfflineRecorder.PanoramaUnavailableReason(p.Recorder.Panorama, q) : null;
			string encoderNote = encoderProblem
				?? (q.codec == 2 ? ReSekaiRenderQuality.AppleEncoder ? "使用 Mac 的编码芯片，比 x265 快得多；编码速度不起作用，CRF 按近似画质换算。"
					: "使用显卡的编码芯片：8K 每帧零点几秒（x265 要十几秒）；CRF 相同时文件稍大。"
				: q.codec == 1 && target.y >= 2160 && q.encoderPreset >= 2 ? "x265 慢档编码 4K/8K 很慢，每帧可能要几秒到二十秒。" : null);

			f.BeginCard("rs-player-encoder", "视频编码（MP4）");
			int pick = f.Choice(CodecLabels, q.codec);
			if (pick >= 0) q.codec = pick;
			if (encoderNote != null) f.Note(encoderNote, encoderProblem != null || q.codec == 1 ? G.WarnColor : G.TextFaint);
			f.Label("编码速度（越慢，同样大小越清晰）");
			pick = f.Choice(EncoderPresetLabels, q.encoderPreset);
			if (pick >= 0) q.encoderPreset = pick;
			q.crf = Mathf.RoundToInt(f.Slider("压缩 CRF（越小越清晰，文件越大）", q.crf.ToString(), q.crf, 0f, 30f));
			q.tenBit = f.Switch("10 位色深", q.tenBit, "渐变更细腻，旧剪辑软件可能打不开");
			q.chroma444 = f.Switch("4:4:4 全色度", q.chroma444, "彩色细节更锐，兼容性最差");
			q.png16 = f.Switch("PNG 序列存 16 位", q.png16, "文件大一倍，供后期调色");
			f.Label("附加编码参数（ffmpeg 写法，可不填）");
			q.encoderArgs = G.TextField(f.Take(40f, 6f), EncoderArgsField, q.encoderArgs ?? string.Empty, ReSekaiEncoderArgs.MaxLength, "例如 -maxrate 40M -bufsize 80M", ReSekaiIcon.None, ReSekaiFont.Mono, true, TextAnchor.MiddleLeft, 12);
			f.Note(argsProblem ?? "接在上面的设置之后，同一项以这里为准。只接受调整编码器的选项，不能改输入、输出和滤镜。", argsProblem != null ? G.WarnColor : G.TextFaint);

			if (hdrLabels.Length > 1)
			{
				f.Label("动态范围（MP4）");
				pick = f.Choice(hdrLabels, Mathf.Clamp(q.hdr, 0, hdrLabels.Length - 1));
				if (pick >= 0) q.hdr = pick;
			}
			if (hdrVideo)
			{
				f.Note(q.hdr >= 3
					? "由系统编码器输出 H.265 10 位（HLG 加杜比视界 8.4 元数据），不支持杜比视界的设备按 HLG 播放；上面的编码器、速度、色度选项和附加参数不起作用，CRF 按近似画质换算。"
					: "固定用 x265 输出 H.265 10 位 4:2:0，上面的编码器与色度选项不起作用。");
				if (panoramaProblem != null) f.Note(panoramaProblem, G.WarnColor);
				f.Label("高光峰值（尼特）");
				pick = f.Choice(HdrPeakLabels, Array.IndexOf(ReSekaiRenderQuality.HdrPeakValues, ReSekaiRenderQuality.HdrPeakOf(q)));
				if (pick >= 0) q.hdrPeak = ReSekaiRenderQuality.HdrPeakValues[pick];
				DrawHdrBloom(f, q);
				f.Explain("游戏画面本身是 SDR，HDR 视频由它扩展高光得到。", "暗部与大部分中间调亮度基本不变，越亮的颜色（包括饱和的亮色）提得越多，纯白达到所选峰值。图片序列仍是 SDR。");
			}
			f.EndCard();
		}

		/// <summary>The glow under HDR, as a share of 泛光强度.</summary>
		private static void DrawHdrBloom(Form f, ReSekaiQualityProfile q)
		{
			float value = Mathf.Clamp(q.hdrBloom, 0f, 2f);
			q.hdrBloom = Mathf.Round(f.Slider("HDR 下泛光强度（乘在泛光强度上）", value.ToString("0.00") + "×", value, 0f, 2f) * 20f) / 20f;
			f.Explain("调低更接近真正 HDR 的观感。", "游戏的泛光正落在被提亮的亮部，HDR 下容易变成一片光雾。");
		}

		/// <summary>The size rendered and shown now, and when a change takes effect.</summary>
		private static string InUse(IReSekaiPlayer p, ReSekaiQualityProfile q, bool forRecording)
		{
			if (forRecording)
			{
				ReSekaiOfflineRecorder rec = p.Recorder;
				// SekaiVL: a panorama is many views a frame, each at the supersampling that fits it (ReSekaiOfflineRecorder.StartRender).
				if (rec.Panorama != ReSekaiPanoramaKind.None)
				{
					Vector2Int view = rec.PanoramaViewSize(q);
					Vector2Int baseView = ReSekaiPanorama.BaseViewSize(rec.Panorama, rec.Width, rec.Height);
					return $"录制 {rec.Width}×{rec.Height} 全景时每帧渲染 {ReSekaiPanorama.RenderCount(rec.Panorama, rec.Width, rec.Height)} 次，最大 {view.x}×{view.y}。"
						+ $"{MsaaCut(q, baseView.x, baseView.y)}改动从下次开始录制时生效" + (rec.IsBusy ? "（本次录制沿用开始时的设置）" : string.Empty) + "。";
				}
				int grid = ReSekaiRenderQuality.JitterGrid(q, rec.Width, rec.Height, out float scale);
				string how = grid > 1 ? $"每帧分 {grid * grid} 次按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染合成"
					: $"按 {Mathf.RoundToInt(rec.Width * scale)}×{Mathf.RoundToInt(rec.Height * scale)} 渲染";
				return $"录制 {rec.Width}×{rec.Height} 时{how}。{MsaaCut(q, rec.Width, rec.Height)}改动从下次开始录制时生效" + (rec.IsBusy ? "（本次录制沿用开始时的设置）" : string.Empty) + "。";
			}
			Vector2Int size = p.CurrentOutputSize;
			Vector2Int render = p.RenderSize;
			string state = p.IsRecorderBusy ? "录制中，改动在录制结束后生效" : "改动立即生效";
			return $"当前按 {render.x}×{render.y} 渲染（超采样 {render.x / (float)Mathf.Max(1, size.x):0.##}×），输出 {size.x}×{size.y}。{state}。";
		}

		private static string presetJson;
		private static bool presetForRecording;
		private static int presetMatch = -1;

		/// <summary>The preset the profile equals (apart from what a preset leaves alone), or -1: the preset row shows which one is in use.</summary>
		private static int MatchingPreset(ReSekaiQualityProfile q, bool forRecording, string json)
		{
			if (json == presetJson && forRecording == presetForRecording) return presetMatch;
			presetJson = json;
			presetForRecording = forRecording;
			presetMatch = -1;
			for (int i = 0; i < ReSekaiRenderQuality.PresetLabels.Length; i++)
			{
				ReSekaiQualityProfile preset = ReSekaiRenderQuality.Preset(i, forRecording);
				KeepOwn(preset, q);
				if (JsonUtility.ToJson(preset) == json)
				{
					presetMatch = i;
					break;
				}
			}
			return presetMatch;
		}

		/// <summary>A preset is about the picture: the frame rate and the HDR choices stay.</summary>
		private static void ApplyPreset(ReSekaiQualityProfile q, int index, bool forRecording)
		{
			ReSekaiQualityProfile own = q.Clone();
			JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(ReSekaiRenderQuality.Preset(index, forRecording)), q);
			KeepOwn(q, own);
		}

		private static void KeepOwn(ReSekaiQualityProfile into, ReSekaiQualityProfile from)
		{
			into.frameRate = from.frameRate;
			into.hdrDisplay = from.hdrDisplay;
			into.hdr = from.hdr;
			into.hdrPeak = from.hdrPeak;
			into.hdrBloom = from.hdrBloom;
			into.encoderArgs = from.encoderArgs;
		}

		private static double ratesHz = -1.0;
		private static List<int> rates;
		private static string[] rateLabels;

		/// <summary>ReSekaiClock.FrameRateChoices with labels, built again only when the display's rate changes.</summary>
		private static List<int> FrameRates()
		{
			double hz = ReSekaiClock.DisplayHz;
			if (rates != null && Math.Abs(hz - ratesHz) < 0.01) return rates;
			ratesHz = hz;
			rates = ReSekaiClock.FrameRateChoices();
			rateLabels = new string[rates.Count];
			for (int i = 0; i < rates.Count; i++) rateLabels[i] = rates[i] == 0 ? "60 原版" : rates[i].ToString();
			return rates;
		}

		/// <summary>"；改选 160 或 80 可与显示器同步" for the rates this display shows evenly, or nothing when it has none above 30.</summary>
		private static string EvenRatesText()
		{
			List<int> even = ReSekaiClock.EvenRates();
			even.RemoveAll(r => r <= 30);
			if (even.Count == 0) return string.Empty;
			return "；改选 " + string.Join(" 或 ", even) + " 可与显示器同步";
		}

		/// <summary>Frame rate while watching: 30, the game's 60, then 120, 144, 165 up to the display's rate.</summary>
		private static void DrawFrameRate(Form f)
		{
			ReSekaiQualityProfile q = ReSekaiRenderQuality.Preview;
			List<int> choices = FrameRates();
			if (choices.Count <= 1) return;
			string before = JsonUtility.ToJson(q);
			// A saved rate above the display's (165 saved, the display at 160 Hz) shows and runs as the display's own.
			int effective = ReSekaiClock.EffectiveRate(q.frameRate);
			int selected = choices.IndexOf(effective);
			int shown = selected >= 0 ? effective : 0;
			bool warn = f.RateWarning;
			f.Label("帧率");
			int pick = f.Choice(rateLabels, selected >= 0 ? selected : choices.IndexOf(0));
			if (pick >= 0) q.frameRate = choices[pick];
			string display = $"{ReSekaiClock.DisplayHz:0.#} Hz";
			string even = EvenRatesText();
			if (shown == 0)
			{
				if (ReSekaiClock.SyncDivisor(ReSekaiClock.SimulationFps) > 0) f.Explain("游戏原本的帧率，与显示器刷新同步出帧。", $"显示器刷新率为 {display}。");
				else f.Explain($"游戏原本的帧率。显示器刷新率为 {display}，不是 60 的整数倍，画面间隔不均匀{even}。", "头发和衣摆仍按每帧 1/60 秒模拟。");
			}
			else if (ReSekaiClock.SyncDivisor(shown) > 0) f.Explain("与显示器刷新同步出帧，画面间隔均匀。", $"显示器刷新率为 {display}。头发和衣摆按实际帧间隔模拟。");
			else f.Explain($"显示器刷新率为 {display}，不是 {shown} 的整数倍，画面间隔不均匀{even}。", "头发和衣摆按实际帧间隔模拟。");
			if (warn)
			{
				f.Note(shown > 0
					? $"当前画质下只有约 {f.MeasuredRate:0} 帧，达不到 {ReSekaiClock.LiveRate:0.#}，画面会时快时慢；建议改选低一档，或降低画质。"
					: $"当前画质下只有约 {f.MeasuredRate:0} 帧，达不到 60，画面会卡顿，声音与画面会错开；建议降低画质（超采样影响最大），或把窗口缩小一些。", G.WarnColor);
			}
			if (JsonUtility.ToJson(q) != before) QualityChanged(f, false);
		}

		/// <summary>The display in HDR mode while watching, where the display and the build can do it.</summary>
		private static void DrawHdrDisplay(Form f)
		{
			if (!ReSekaiHdrDisplay.Available) return;
			ReSekaiQualityProfile q = ReSekaiRenderQuality.Preview;
			string before = JsonUtility.ToJson(q);
			bool on = q.hdrDisplay;
			q.hdrDisplay = f.Switch("HDR 显示（实验）", q.hdrDisplay, "显示器切到 HDR 输出，画面晚一帧");
			if (on)
			{
				f.Label("高光峰值（相当于 HDR 视频的尼特值）");
				int pick = f.Choice(HdrPeakLabels, Array.IndexOf(ReSekaiRenderQuality.HdrPeakValues, ReSekaiRenderQuality.HdrPeakOf(q)));
				if (pick >= 0) q.hdrPeak = ReSekaiRenderQuality.HdrPeakValues[pick];
				DrawHdrBloom(f, q);
				f.Note("实际能亮到多少取决于显示器与系统亮度设置。");
			}
			if (JsonUtility.ToJson(q) != before) QualityChanged(f, false);
		}

		private static string[] displayLabels;
		private static int[] displayHeights;

		/// <summary>The drawer only: the size the picture is rendered at while watching, the audience, the stage fade.</summary>
		private static void DrawView(Form f)
		{
			IReSekaiPlayer p = f.Player;
			if (displayLabels == null)
			{
				var labels = new List<string> { "跟随窗口" };
				var heights = new List<int> { 0 };
				if (Application.isMobilePlatform) { labels.Add("540p"); heights.Add(540); }
				labels.Add("720p"); heights.Add(720);
				labels.Add("1080p"); heights.Add(1080);
				if (!Application.isMobilePlatform) { labels.Add("1440p"); heights.Add(1440); }
				displayLabels = labels.ToArray();
				displayHeights = heights.ToArray();
			}
			Vector2Int size = p.CurrentOutputSize;
			Vector2Int render = p.RenderSize;
			bool scaled = render != size;
			bool? audience = p.AudienceVisible;
			f.Label("观看分辨率", $"{size.x}×{size.y}");
			int pick = f.Choice(displayLabels, Array.IndexOf(displayHeights, p.DisplayHeight));
			if (pick >= 0) p.DisplayHeight = displayHeights[pick];
			if (scaled) f.Note($"按 {render.x}×{render.y} 渲染（超采样）。");
			if (audience.HasValue)
			{
				bool wanted = f.Switch("显示观众席", audience.Value);
				if (wanted != audience.Value) p.AudienceVisible = wanted;
			}
			bool stageFade = ReSekaiPlayerApp.HasStageFade;
			if (stageFade)
			{
				p.FrontView.FadeEnabled = f.Switch("转场淡入淡出", p.FrontView.FadeEnabled);
			}
		}

		/// <summary>Said wherever a recording's settings are shown when its MSAA has to come down (MSAA cannot be split into passes).</summary>
		internal static string MsaaCut(ReSekaiQualityProfile q, int width, int height)
		{
			string why = MsaaLowered(q, width, height, "录制降到");
			return why != null ? why + "。" : string.Empty;
		}

		/// <summary>
		/// Why MSAA comes down at this size, ending in "<paramref name="lowered"/> n×", or null when it does not. Above the
		/// card's own limit (Apple's chips stop at 4×: 8× is drawn as 4×) it is the card, not its memory; only a cut below
		/// that limit is the memory.
		/// </summary>
		internal static string MsaaLowered(ReSekaiQualityProfile q, int width, int height, string lowered)
		{
			// MSAA is gone (ReSekaiQualityProfile.msaa): nothing is ever lowered, whatever an old profile still holds.
			int wanted = 1;
			int msaa = ReSekaiRenderQuality.EffectiveMsaa(q, width, height);
			if (msaa >= wanted) return null;
			string to = msaa > 1 ? msaa + "×" : "关";
			int card = Mathf.Min(wanted, ReSekaiRenderQuality.MaxMsaa);
			if (msaa >= card) return $"这块显卡最高支持 MSAA {card}×，{lowered} {to}";
			if (card < wanted) return $"这块显卡最高支持 MSAA {card}×，显卡内存也不够 {card}×，{lowered} {to}";
			return $"显卡内存不够 MSAA {wanted}×，{lowered} {to}";
		}

		// ------------------------------------------------------------------ 声音

		private static int headStatusFrame = -1;
		private static string headStatus;
		private static bool headRefused;

		private static void DrawSoundCard(Form f, string section)
		{
			f.BeginCard("rs-player-sound", "声音", section);
			float volume = ReSekaiAudio.Volume;
			float picked = f.Slider("音量", $"{volume * 100f:F0}%", volume, 0f, 1f);
			if (!Mathf.Approximately(picked, volume)) ReSekaiAudio.Volume = picked;
			if (ReSekaiSpatialAudio.Supported) DrawSpatialAudio(f);
			f.EndCard();
		}

		/// <summary>
		/// Headphone spatial audio: the live's two channels as two speakers in front, or on the stage as heard from the
		/// camera. SekaiVL: the speakers carry the whole mix (songs, MC voices, the audience), not one song as in SekaiMV,
		/// and a live has no camera of its own to fall back to.
		/// </summary>
		private static void DrawSpatialAudio(Form f)
		{
			ReSekaiSpatialAudio.Mode mode = ReSekaiSpatialAudio.Current;
			// The system's answer comes in on its own: read once a frame, so the layout pass and the event agree.
			if (headStatusFrame != Time.frameCount)
			{
				headStatusFrame = Time.frameCount;
				headStatus = ReSekaiSpatialAudio.HeadTrackingStatus(out headRefused);
			}
			string status = headStatus;
			f.Label("空间音频（耳机）");
			int pick = f.Choice(ReSekaiSpatialAudio.Labels, (int)mode);
			if (pick >= 0 && pick != (int)mode) ReSekaiSpatialAudio.Set((ReSekaiSpatialAudio.Mode)pick, ReSekaiSpatialAudio.HeadTracking);
			if (mode == ReSekaiSpatialAudio.Mode.Off) return;
			f.Explain(mode == ReSekaiSpatialAudio.Mode.Camera ? "虚拟音箱随镜头移动；只影响收听，不影响录制。" : "两只虚拟音箱固定在前方；只影响收听，不影响录制。",
				(mode == ReSekaiSpatialAudio.Mode.Camera
					? "现场声音（歌曲、MC 与观众声为同一混音）的左右声道作为舞台上的两只虚拟音箱，随镜头的位置与朝向变化。"
					: "现场声音（歌曲、MC 与观众声为同一混音）的左右声道作为前方左右两侧的两只虚拟音箱。")
				+ "录制与导出仍为原立体声。请使用耳机收听；若已在控制中心为耳机开启「空间化立体声」，请将其关闭，以免重复处理。");
			bool head = f.Switch("头部追踪（AirPods，实验）", ReSekaiSpatialAudio.HeadTracking, "转头时声音留在原处；每次启动后需重新打开");
			if (head != ReSekaiSpatialAudio.HeadTracking) ReSekaiSpatialAudio.Set(mode, head);
			if (status != null) f.Note(status, headRefused ? G.WarnColor : (Color?)null);
		}

		// ------------------------------------------------------------------ 手柄与键盘

		/// <summary>What each role does: its base action, and with the function role held. North follows ReSekaiPlayerHud.HandleGamepadBase.</summary>
		internal static readonly string[] RoleBase =
		{
			"播放 / 暂停", "返回", "添加关键帧", ReSekaiPlayerApp.HasOriginalCamera ? "原镜头 / 自由镜头" : ReSekaiPlayerApp.HasChapters ? "下一章" : "（无）",
			"看向下一个角色", "看向上一个角色", "上一个机位", "下一个机位",
			"用手柄操作界面", "镜头路径开关", "快速移动开关", "侧倾归零",
			"按住：第二层（关键帧与时间）", "按住：右摇杆改为缩放与侧倾", "下降", "上升",
		};

		internal static readonly string[] RoleLayer =
		{
			"用当前机位覆盖选中关键帧", "重做", "删除选中关键帧", "撤销",
			"前进 5 秒", "后退 5 秒", "上一个关键帧", "下一个关键帧",
			null, "切换过渡方式", null, null, "右摇杆左右逐帧", null, null, null,
		};

		private static void DrawControlsCard(Form f, string section)
		{
			f.BeginCard("rs-player-controls", "手柄与键盘", section);
			if (ReSekaiGamepad.Connected) DrawGamepad(f);
			else f.Note("未连接手柄。连接后可在此更改按键。", G.TextDim);
			if (f.Expander("keys", "键盘快捷键一览")) DrawKeyList(f);
			f.EndCard();
		}

		/// <summary>
		/// One row per role with the control it sits on: pick a row, then press a control; a control already in use swaps.
		/// View settings and the way back to the default.
		/// </summary>
		private static void DrawGamepad(Form f)
		{
			padRowsFrame = Time.frameCount;
			int capturing = captureRole;
			bool defaultMap = ReSekaiGamepad.IsDefaultMap;
			string fn = ReSekaiGamepad.Name(ReSekaiGamepad.Button.Function);
			f.Label("手柄按键：点选一项，再按下要用的按键");
			f.Explain($"界面操作固定：十字键移动，{ReSekaiGamepad.ControlName(PadControl.South)} 确认，{ReSekaiGamepad.ControlName(PadControl.East)} 返回。",
				$"左摇杆移动镜头，右摇杆转视角。界面操作不随下面的设置改变：十字键或左摇杆移动选中框，{ReSekaiGamepad.ControlName(PadControl.South)} 确认，{ReSekaiGamepad.ControlName(PadControl.East)} 返回，{ReSekaiGamepad.ControlName(PadControl.Start)} 退出界面操作。选中一项后按下要用的按键，已被占用的按键会与之互换；按 Esc 或 6 秒内不按则取消。");
			for (int i = 0; i < ReSekaiGamepad.Count; i++)
			{
				bool layered = RoleLayer[i] != null;
				Rect row = f.Take(layered ? 52f : 44f, 4f);
				bool picked = capturing == i;
				if (G.ListRow(row, picked, 0x6A00 + i, -1f, 10f) && captureRole < 0) StartCapture(i);
				if (Event.current.type != EventType.Repaint) continue;
				string key = picked ? "请按下按键…" : ReSekaiGamepad.Name((ReSekaiGamepad.Button)i);
				float tagWidth = G.TagWidth(key, 13) + 4f;
				Rect text = new Rect(row.x + 12f, row.y, row.width - tagWidth - 30f, row.height);
				if (layered)
				{
					G.Line(new Rect(text.x, row.y + 5f, text.width, 22f), RoleBase[i], 14, G.TextColor);
					G.Line(new Rect(text.x, row.y + 27f, text.width, 20f), $"按住 {fn}：{RoleLayer[i]}", 12, G.TextDim);
				}
				else
				{
					G.Line(text, RoleBase[i], 14, G.TextColor);
				}
				Rect tag = new Rect(row.xMax - 10f - tagWidth, row.center.y - 13f, tagWidth, 26f);
				G.Tag(tag, key, picked ? G.OnAccent : G.TextColor, picked ? G.AccentFill : G.Alpha(G.TextColor, 0.08f), 13);
			}
			f.Take(0f, 6f);
			bool invert = f.Switch("视角上下反转", ReSekaiGamepad.InvertLookY, "右摇杆向上推时镜头朝下看");
			if (invert != ReSekaiGamepad.InvertLookY) ReSekaiGamepad.InvertLookY = invert;
			float speed = f.Slider("右摇杆转动速度", $"{ReSekaiGamepad.LookSpeed:0.00}×", ReSekaiGamepad.LookSpeed, 0.5f, 2f);
			if (!Mathf.Approximately(speed, ReSekaiGamepad.LookSpeed)) ReSekaiGamepad.LookSpeed = speed;
			if (!defaultMap && f.Button("恢复默认按键", ReSekaiIcon.Refresh, Look.Line))
			{
				CancelCapture();
				ReSekaiGamepad.ResetMap();
				Say("已恢复默认按键", ReSekaiToastKind.Success);
			}
		}

		private struct KeyLine
		{
			public string Keys, Action;
			public KeyLine(string keys, string action) { Keys = keys; Action = action; }
		}

		private static KeyLine[] keyLines;

		/// <summary>The player's keyboard shortcuts (they work while an MV plays and no text field has the keyboard).</summary>
		private static KeyLine[] KeyLines()
		{
			if (keyLines != null) return keyLines;
			var lines = new List<KeyLine>
			{
				new KeyLine("空格", "播放 / 暂停"),
				new KeyLine("← →", "上一帧 / 下一帧"),
				new KeyLine("Shift + ← →", "后退 / 前进 5 秒"),
			};
			bool chapters = ReSekaiPlayerApp.HasChapters;
			if (chapters) lines.Add(new KeyLine("PageUp PageDown", "上一章 / 下一章"));
			lines.Add(new KeyLine("↑ ↓", "音量"));
			lines.Add(new KeyLine("K", "在当前时间记录关键帧"));
			if (ReSekaiPlayerApp.HasOriginalCamera) lines.Add(new KeyLine("C", ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "原镜头 / 自由镜头")));
			lines.Add(new KeyLine("W A S D", "移动镜头"));
			lines.Add(new KeyLine("Q E", "下降 / 上升"));
			lines.Add(new KeyLine("按住 Shift / Ctrl", "移动加快 / 放慢"));
			lines.Add(new KeyLine("F12", "截屏（不含界面）"));
			lines.Add(new KeyLine("H", "隐藏 / 显示界面"));
			lines.Add(new KeyLine("M", "镜像画面"));
			lines.Add(new KeyLine("[ ]", "循环起点 / 终点（镜头编辑中：上 / 下一个关键帧）"));
			lines.Add(new KeyLine("L", "循环开关"));
			lines.Add(new KeyLine("B", "在当前时间加书签"));
			lines.Add(new KeyLine("P", "走位图"));
			lines.Add(new KeyLine("Ctrl + Z / Y", "撤销 / 重做"));
			lines.Add(new KeyLine("Delete", "删除选中关键帧（镜头编辑）"));
			lines.Add(new KeyLine("Ctrl + C / V", "复制 / 粘贴机位（镜头编辑）"));
			lines.Add(new KeyLine("1 2 3 4", "关键帧进入方式（镜头编辑）"));
			lines.Add(new KeyLine("Return", "对话框：确定"));
			lines.Add(new KeyLine("Esc", "关闭面板，再按一次返回列表"));
			keyLines = lines.ToArray();
			return keyLines;
		}

		private static float keyWidth;

		private static void DrawKeyList(Form f)
		{
			if (keyWidth <= 0f)
			{
				foreach (KeyLine line in KeyLines()) keyWidth = Mathf.Max(keyWidth, G.TagWidth(line.Keys, 12, ReSekaiFont.Mono));
			}
			float column = Mathf.Min(keyWidth, f.Width * 0.45f);
			foreach (KeyLine line in KeyLines())
			{
				Rect r = f.Take(28f, 2f);
				if (Event.current.type != EventType.Repaint) continue;
				float tw = Mathf.Min(column, G.TagWidth(line.Keys, 12, ReSekaiFont.Mono));
				G.Tag(new Rect(r.x, r.y + 2f, tw, 24f), G.Fit(line.Keys, tw - 18f, 12, false, ReSekaiFont.Mono), G.TextColor, G.Alpha(G.TextColor, 0.08f), 12, ReSekaiFont.Mono);
				G.Line(new Rect(r.x + column + 10f, r.y, r.width - column - 10f, r.height), line.Action, 13, G.TextDim);
			}
			f.Take(0f, 6f);
		}
	}
}
