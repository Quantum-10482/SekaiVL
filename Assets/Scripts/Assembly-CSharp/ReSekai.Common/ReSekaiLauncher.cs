using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using G = ReSekai.ReSekaiGui;

namespace ReSekai
{
	/// <summary>
	/// The start screen the apps share: the header with the app's mark and its two pages (the app's own and settings),
	/// the sync state, one job at a time with its progress, messages, questions, and the settings page.
	/// The app draws its own page between <see cref="Begin"/> and <see cref="End"/>.
	/// </summary>
	public sealed class ReSekaiLauncher
	{
		public enum NetState
		{
			/// <summary>Not synced yet.</summary>
			Unknown,
			Online,
			/// <summary>Working from what the last sync left on disk.</summary>
			Offline,
			Failed
		}

		/// <summary>What the frame and the settings page need from the app.</summary>
		public sealed class Host
		{
			/// <summary>Name of the app's own page in the header, e.g. 演出.</summary>
			public string Page;
			public Func<string> MasterUrl;
			public Action<string> SetMasterUrl;
			public string[] SourceNames;
			public string[] SourceUrls;
			/// <summary>Sync again; true also fetches a new download signature.</summary>
			public Action<bool> Sync;
			/// <summary>The download cache was emptied: forget what was loaded from it.</summary>
			public Action CacheCleaned;
			/// <summary>What the remote control can do in this app, as a list in a sentence.</summary>
			public string RemoteCan;
			/// <summary>One more line under the cache card's description.</summary>
			public string CacheNote;
			/// <summary>The app's own settings cards, after the shared ones of each column.</summary>
			public Action<Sheet> LeftCards;
			public Action<Sheet> RightCards;
		}

		private const float ToastSeconds = 3.6f;

		private readonly Host host;
		private readonly Dictionary<string, float> cardHeights = new Dictionary<string, float>();

		private string status = string.Empty;
		private string loggedStatus;
		private bool busy;
		private bool busyIsSync;
		private string busyTitle = string.Empty;
		private CancellationTokenSource cts;

		private string toast;
		private float toastSince;
		private float toastUntil;
		private Color toastColor;

		private string askTitle;
		private string askBody;
		private string askYes;
		private bool askDanger;
		private Action askAction;

		private Vector2 settingsScroll;
		private float settingsHeight;
		private string urlInput;
		private Task<long> cacheSize;
		private string cacheRootInput;
		private string cacheMessage;
		private bool compact;

		/// <summary>0 = the app's own page, 1 = settings.</summary>
		public int Page;

		public NetState Net;

		/// <summary>0..1 of the running job; 0 shows a moving bar.</summary>
		public float Progress;

		/// <summary>Names of the running job's stages and the one it is in; null when it has none.</summary>
		public string[] Steps;
		public int Step;

		public bool Busy => busy;

		/// <summary>True while the header and the page are small (a phone, a narrow window).</summary>
		public bool Compact => compact;

		public ReSekaiLauncher(Host host)
		{
			this.host = host;
			ReSekaiUpdate.CheckIfDue();
		}

		/// <summary>
		/// What the app last said. While a job runs it is the job's progress line; otherwise setting it shows the text
		/// as a message at the bottom of the screen.
		/// </summary>
		public string Status
		{
			get => status;
			set
			{
				status = value ?? string.Empty;
				if (!busy) Say(status);
			}
		}

		// ------------------------------------------------------------------ jobs

		/// <summary>One job at a time; its error or its last line ends up as a message and the busy flag always comes back.</summary>
		public async UniTask Run(string title, bool isSync, Func<CancellationToken, UniTask> job, string[] steps = null)
		{
			if (busy) return;
			busy = true;
			busyIsSync = isSync;
			busyTitle = title;
			Progress = 0f;
			Steps = steps;
			Step = 0;
			cts?.Dispose();
			cts = new CancellationTokenSource();
			try
			{
				await job(cts.Token);
			}
			catch (OperationCanceledException)
			{
				status = "已取消";
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				status = "出错：" + ex.Message;
				if (isSync) Net = NetState.Failed;
			}
			finally
			{
				busy = false;
				Progress = 0f;
				Steps = null;
				Say(status);
			}
		}

		public void Cancel()
		{
			cts?.Cancel();
		}

		/// <summary>Call from the dashboard's OnDestroy.</summary>
		public void Dispose()
		{
			cts?.Cancel();
			cts?.Dispose();
			cts = null;
		}

		/// <summary>A message at the bottom of the screen for a few seconds; errors stay longer.</summary>
		public void Say(string text)
		{
			if (string.IsNullOrEmpty(text)) return;
			bool danger = text.StartsWith("出错") || text.Contains("失败") || text.StartsWith("读不了");
			bool warn = text.StartsWith("离线") || text.StartsWith("有空位");
			toast = text;
			toastColor = danger ? G.CutColor : warn ? G.WarnColor : G.AccentColor;
			toastSince = Time.unscaledTime;
			toastUntil = toastSince + (danger || warn ? ToastSeconds * 2f : ToastSeconds);
		}

		public void Ask(string title, string body, string yes, bool danger, Action action)
		{
			askTitle = title;
			askBody = body;
			askYes = yes;
			askDanger = danger;
			askAction = action;
			GUIUtility.keyboardControl = 0;
		}

		public bool Asking => askAction != null;

		/// <summary>Escape: close the question, leave settings, cancel the job, or offer to quit.</summary>
		public void Back()
		{
			if (askAction != null) askAction = null;
			else if (Page != 0) Page = 0;
			else if (busy) Cancel();
			else Ask("退出程序？", null, "退出", false, Application.Quit);
		}

		// ------------------------------------------------------------------ frame

		/// <summary>The last frame a start screen was drawn in: what floats over every scene (the remote badge) stays off it.</summary>
		public static int ShownFrame { get; private set; } = -10;

		/// <summary>
		/// Start of OnGUI: background and header. Returns where the page goes. <paramref name="appModal"/> says the app
		/// has a dialog of its own open (draw it after the page with <see cref="BeginModal"/>).
		/// </summary>
		public Rect Begin(bool appModal = false)
		{
			ShownFrame = Time.frameCount;
			G.Begin();
			Rect full = G.Full;
			Rect area = G.Area;
			G.Fill(full, G.Ground);
			G.Glow(new Rect(full.width * 0.16f - 560f, -360f, 1120f, 720f), G.Accent(0.17f));
			if (Event.current.type == EventType.Repaint && status != loggedStatus)
			{
				// The status also goes to Player.log, for checking a run from outside.
				loggedStatus = status;
				Debug.Log($"[{ReSekaiApp.Product}] {status}");
			}

			compact = area.height < 520f || area.width < 760f;
			GUI.enabled = askAction == null && !appModal;
			float headerHeight = compact ? 56f : 76f;
			DrawHeader(new Rect(area.x, area.y, area.width, headerHeight));
			float pad = compact ? 10f : area.width >= 1100f ? 28f : 16f;
			float top = area.y + headerHeight + (compact ? 8f : 20f);
			return new Rect(area.x + pad, top, area.width - pad * 2f, area.yMax - top - (compact ? 8f : pad));
		}

		/// <summary>Darkens the page and enables input again, for a dialog the app draws itself.</summary>
		public void BeginModal()
		{
			G.Fill(G.Full, new Color(0f, 0f, 0f, 0.62f));
			GUI.enabled = askAction == null;
		}

		/// <summary>End of OnGUI: the question, the message, the tooltip.</summary>
		public void End()
		{
			GUI.enabled = true;
			if (askAction != null) DrawAsk();
			DrawToast();
			G.DrawTooltip();
			// A click on nothing takes the keyboard away from the text field.
			if (Event.current.type == EventType.MouseDown) GUIUtility.keyboardControl = 0;
			G.End();
		}

		private void DrawHeader(Rect r)
		{
			ReSekaiApp.Info app = ReSekaiApp.Current;
			float pad = compact ? 12f : r.width >= 1100f ? 28f : 16f;
			Rect mark = new Rect(r.x + pad, r.center.y - 18f, 36f, 36f);
			G.Round(mark, 10f, G.AccentColor);
			G.Text(mark, app.Code, 13, G.OnAccent, false, TextAnchor.MiddleCenter, false, ReSekaiFont.Display);
			float x = mark.xMax + 12f;
			float nameWidth = G.Measure(app.Product, 17, false, ReSekaiFont.Display);
			// The app's version after its name (as on the settings page); left out where the header has no room for it.
			string version = r.width >= 600f ? "v" + Application.version : null;
			float versionWidth = version != null ? G.Measure(version, 12) + 8f : 0f;
			if (compact)
			{
				G.Text(new Rect(x, r.y, nameWidth + 4f, r.height), app.Product, 17, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Display);
				if (version != null) G.Text(new Rect(x + nameWidth + 8f, r.y + 2f, versionWidth, r.height), version, 12, G.TextDim);
				x += nameWidth + versionWidth + 16f;
			}
			else
			{
				G.Text(new Rect(x, r.center.y - 20f, nameWidth + 4f, 22f), app.Product, 17, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Display);
				if (version != null) G.Text(new Rect(x + nameWidth + 8f, r.center.y - 18f, versionWidth, 22f), version, 12, G.TextDim);
				G.Text(new Rect(x, r.center.y + 1f, 200f, 18f), app.Tagline, 12, G.TextDim);
				x += Mathf.Max(nameWidth + versionWidth, G.Measure(app.Tagline, 12)) + 26f;
			}

			// The two pages.
			string[] pages = { host.Page, "设置" };
			float tabHeight = compact ? 34f : 40f;
			float[] widths = { G.Measure(pages[0], 14, true) + 36f, G.Measure(pages[1], 14, true) + 36f };
			Rect tabs = new Rect(x, r.center.y - tabHeight / 2f - 5f, widths[0] + widths[1] + 10f, tabHeight + 10f);
			G.Round(tabs, 14f, G.PanelColor);
			G.RoundOutline(tabs, 14f, 1f, G.Hairline);
			float tx = tabs.x + 5f;
			for (int i = 0; i < 2; i++)
			{
				Rect t = new Rect(tx, tabs.y + 5f, widths[i], tabHeight);
				tx += widths[i];
				if (G.Click(t, 0x7AB0 + i, out bool hover, out _) && Page != i)
				{
					Page = i;
					GUIUtility.keyboardControl = 0;
				}
				bool on = Page == i;
				if (on) G.Round(t, 10f, G.ButtonColor);
				else if (hover) G.Round(t, 10f, new Color(1f, 1f, 1f, 0.05f));
				G.Text(t, pages[i], 14, on ? G.TextColor : G.TextDim, on, TextAnchor.MiddleCenter);
			}

			var right = new G.Row(tabs.xMax + 12f, r.xMax - pad, r.y, r.height, 10f);
			DrawSyncChip(ref right);
			if (ReSekaiRemote.IsRunning) DrawRemoteChip(ref right);
			if (ReSekaiUpdate.Newer) DrawUpdateChip(ref right);
			G.Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), G.Hairline);
		}

		private void DrawSyncChip(ref G.Row row)
		{
			float height = compact ? 36f : 44f;
			bool syncing = busy && busyIsSync;
			string text;
			Color ink = G.TextColor, edge = G.Hairline, fill = G.PanelColor, dot = G.AccentColor;
			if (syncing)
			{
				text = Progress > 0.01f ? $"同步中 {Mathf.RoundToInt(Progress * 100f)}%" : "同步中";
				edge = G.Accent(0.5f);
				fill = Color.Lerp(G.PanelColor, G.AccentColor, 0.08f);
			}
			else if (Net == NetState.Failed)
			{
				text = compact ? "同步出错" : "同步出错 · 点这里重试";
				ink = G.DangerText;
				edge = G.Alpha(G.CutColor, 0.45f);
				fill = Color.Lerp(G.PanelColor, G.CutColor, 0.1f);
				dot = G.CutColor;
			}
			else if (Net == NetState.Offline)
			{
				text = compact ? "离线" : "离线 · 只能用已下载的";
				ink = G.WarnColor;
				edge = G.Alpha(G.WarnColor, 0.4f);
				dot = G.WarnColor;
			}
			else if (Net == NetState.Online)
			{
				text = "已同步";
			}
			else
			{
				text = "未同步";
				ink = G.TextDim;
				dot = G.TextFaint;
			}
			float textWidth = G.Measure(text, 13);
			float width = Mathf.Ceil(16f + 8f + 8f + textWidth + (syncing ? 0f : 10f + 16f) + 16f);
			Rect r = row.FromRight(Mathf.Min(width, Mathf.Max(60f, row.Free)), height);
			bool was = GUI.enabled;
			GUI.enabled = was && !busy;
			bool clicked = G.Click(r, 0x51C0, out bool hover, out bool down);
			GUI.enabled = was;
			if (clicked) host.Sync?.Invoke(false);
			if (Event.current.type != EventType.Repaint) return;
			G.Round(r, height / 2f, hover && !down ? Color.Lerp(fill, Color.white, 0.04f) : fill);
			G.RoundOutline(r, height / 2f, 1f, edge);
			float x = r.x + 16f;
			if (syncing) G.Spinner(new Rect(x - 4f, r.y, 16f, r.height), G.AccentColor, 15f);
			else G.Dot(x + 4f, r.center.y, 3.5f, dot);
			x += 8f + 8f;
			G.Text(new Rect(x, r.y, r.xMax - x - 8f, r.height), text, 13, ink, false, TextAnchor.MiddleLeft, true);
			if (!syncing) ReSekaiIcons.Draw(new Rect(r.xMax - 16f - 16f, r.y, 16f, r.height), ReSekaiIcon.Refresh, hover ? G.TextColor : G.TextFaint, 15f);
		}

		private void DrawRemoteChip(ref G.Row row)
		{
			const string text = "远程控制已开启";
			float height = compact ? 36f : 44f;
			float full = Mathf.Ceil(16f + 18f + 8f + G.Measure(text, 13, true) + 18f);
			bool iconOnly = compact || row.Free < full + 20f;
			if (iconOnly && row.Free < height) return;
			Rect r = row.FromRight(iconOnly ? height : full, height);
			if (G.Click(r, 0x51C1, out bool hover, out _)) Page = 1;
			if (Event.current.type != EventType.Repaint) return;
			G.Round(r, height / 2f, Color.Lerp(G.PanelColor, G.AccentColor, hover ? 0.16f : 0.1f));
			G.RoundOutline(r, height / 2f, 1f, G.Accent(0.6f));
			if (iconOnly)
			{
				ReSekaiIcons.Draw(r, ReSekaiIcon.Remote, G.AccentColor, 18f);
				return;
			}
			ReSekaiIcons.Draw(new Rect(r.x + 16f, r.y, 18f, r.height), ReSekaiIcon.Remote, G.AccentColor, 18f);
			G.Text(new Rect(r.x + 42f, r.y, r.width - 50f, r.height), text, 13, G.TextColor, true);
		}

		/// <summary>A newer release exists: opens its page (where the downloads are).</summary>
		private void DrawUpdateChip(ref G.Row row)
		{
			string text = "有新版本 " + ReSekaiUpdate.Latest;
			float height = compact ? 36f : 44f;
			float full = Mathf.Ceil(16f + 18f + 8f + G.Measure(text, 13, true) + 18f);
			bool iconOnly = compact || row.Free < full + 20f;
			if (iconOnly && row.Free < height) return;
			Rect r = row.FromRight(iconOnly ? height : full, height);
			if (G.Click(r, 0x51C2, out bool hover, out _)) Application.OpenURL(ReSekaiUpdate.Page);
			if (Event.current.type != EventType.Repaint) return;
			G.Round(r, height / 2f, Color.Lerp(G.PanelColor, G.AccentColor, hover ? 0.22f : 0.14f));
			G.RoundOutline(r, height / 2f, 1f, G.AccentColor);
			if (iconOnly)
			{
				ReSekaiIcons.Draw(r, ReSekaiIcon.Download, G.AccentColor, 18f);
				return;
			}
			ReSekaiIcons.Draw(new Rect(r.x + 16f, r.y, 18f, r.height), ReSekaiIcon.Download, G.AccentColor, 18f);
			G.Text(new Rect(r.x + 42f, r.y, r.width - 50f, r.height), text, 13, G.TextColor, true);
		}

		/// <summary>
		/// Where the page's main buttons are: while a job runs, its title, progress line, bar and a cancel button instead.
		/// True when it drew (the page then leaves its buttons out).
		/// </summary>
		public bool DrawBusy(Rect r)
		{
			if (!busy) return false;
			bool repaint = Event.current.type == EventType.Repaint;
			G.Round(r, 14f, Color.Lerp(G.PanelColor, G.AccentColor, 0.07f));
			G.RoundOutline(r, 14f, 1f, G.Accent(0.45f));
			const float pad = 18f;
			bool narrow = r.width < 420f;
			Rect cancel = new Rect(r.xMax - pad - 72f, r.center.y - 22f, 72f, 44f);
			if (G.Button(cancel, "取消", ReSekaiIcon.None, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true)) Cancel();
			float right = cancel.x - 16f;
			if (Progress > 0.001f && !narrow)
			{
				string percent = Mathf.RoundToInt(Progress * 100f) + "%";
				float pw = G.Measure(percent, 22, false, ReSekaiFont.Display);
				G.Text(new Rect(right - pw, r.center.y - 15f, pw + 2f, 30f), percent, 22, G.AccentColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Display);
				right -= pw + 18f;
			}
			float x = r.x + pad;
			float w = right - x;
			bool steps = Steps != null && Steps.Length > 0 && r.height >= 82f && !narrow;
			float top = r.y + (r.height - (steps ? 66f : 40f)) / 2f;
			float titleWidth = Mathf.Min(G.Measure(busyTitle, 14, true), w * 0.6f);
			G.Line(new Rect(x, top, titleWidth + 2f, 22f), busyTitle, 14, G.TextColor, true);
			G.Line(new Rect(x + titleWidth + 14f, top, w - titleWidth - 14f, 22f), status, 13, G.TextDim);
			Rect bar = new Rect(x, top + 30f, w, 6f);
			if (Progress > 0.001f)
			{
				G.ProgressBar(bar, Progress);
			}
			else if (repaint)
			{
				// Nothing to measure yet: a piece of the bar travels.
				G.Round(bar, 3f, new Color(1f, 1f, 1f, 0.1f));
				float t = Time.unscaledTime * 0.7f % 1f;
				float from = Mathf.Clamp01(t * 1.3f - 0.3f), to = Mathf.Clamp01(t * 1.3f);
				if (to - from > 0.01f) G.Round(new Rect(bar.x + bar.width * from, bar.y, bar.width * (to - from), 6f), 3f, G.AccentColor);
			}
			if (steps && repaint)
			{
				float sx = x;
				for (int i = 0; i < Steps.Length; i++)
				{
					bool now = i == Step, done = i < Step;
					if (now || done) G.Dot(sx + 4f, top + 56f, 4f, G.Accent(now ? 1f : 0.5f));
					else G.RoundOutline(new Rect(sx, top + 52f, 8f, 8f), 4f, 1.2f, G.TextFaint);
					float lw = G.Measure(Steps[i], 12, now);
					G.Text(new Rect(sx + 14f, top + 46f, lw + 2f, 20f), Steps[i], 12, now ? G.TextColor : G.TextFaint, now);
					sx += 14f + lw + 22f;
				}
			}
			return true;
		}

		private void DrawToast()
		{
			if (toast == null) return;
			float now = Time.unscaledTime;
			if (now >= toastUntil)
			{
				toast = null;
				return;
			}
			Rect area = G.Area;
			float max = Mathf.Min(area.width - 40f, 760f);
			float textWidth = Mathf.Min(G.Measure(toast, 14), max - 58f);
			float width = textWidth + 58f;
			Rect r = new Rect(area.center.x - width / 2f, area.yMax - (compact ? 14f : 30f) - 46f, width, 46f);
			if (G.Click(r, 0x70A5, out _, out _))
			{
				toast = null;
				return;
			}
			if (Event.current.type != EventType.Repaint) return;
			float alpha = Mathf.Clamp01((now - toastSince) / 0.15f) * Mathf.Clamp01((toastUntil - now) / 0.35f);
			Color saved = GUI.color;
			GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * alpha);
			G.Shadow(r, 0.5f);
			G.Round(r, 23f, G.Raised);
			G.RoundOutline(r, 23f, 1f, toastColor == G.AccentColor ? G.HairlineStrong : G.Alpha(toastColor, 0.5f));
			G.Dot(r.x + 22f, r.center.y, 4f, toastColor);
			G.Line(new Rect(r.x + 38f, r.y, textWidth + 4f, r.height), toast, 14, G.TextColor);
			GUI.color = saved;
		}

		private void DrawAsk()
		{
			G.Fill(G.Full, new Color(0f, 0f, 0f, 0.62f));
			Rect area = G.Area;
			float w = Mathf.Min(440f, area.width - 32f);
			float bodyHeight = string.IsNullOrEmpty(askBody) ? 0f : G.ParagraphHeight(askBody, 13, w - 52f) + 10f;
			float h = 26f + 26f + bodyHeight + 22f + 44f + 24f;
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
			G.FloatingPanel(box);
			G.Line(new Rect(box.x + 26f, box.y + 26f, w - 52f, 26f), askTitle, 17, G.TextColor, true);
			if (bodyHeight > 0f) G.Paragraph(new Rect(box.x + 26f, box.y + 60f, w - 52f, bodyHeight), askBody, 13, G.TextDim);
			float yesWidth = Mathf.Max(88f, G.ButtonWidth(askYes, ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, true, 22f));
			Rect yes = new Rect(box.xMax - 24f - yesWidth, box.yMax - 24f - 44f, yesWidth, 44f);
			Rect no = new Rect(yes.x - 10f - 88f, yes.y, 88f, 44f);
			if (G.Button(no, "取消", ReSekaiIcon.None, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true))
			{
				askAction = null;
				return;
			}
			if (G.Button(yes, askYes, ReSekaiIcon.None, askDanger ? G.Look.Destructive : G.Look.Accent, false, null, null, 14))
			{
				Action action = askAction;
				askAction = null;
				action?.Invoke();
			}
		}

		// ------------------------------------------------------------------ settings page

		/// <summary>A column of cards inside the settings page; an app adds its own cards with it.</summary>
		public sealed class Sheet
		{
			private const float Pad = 22f;

			private readonly Dictionary<string, float> heights;
			private string key;
			private float top;
			private float lastGap;

			/// <summary>Left edge and width of what goes inside a card.</summary>
			public float X { get; private set; }
			public float Width { get; private set; }
			/// <summary>Where the next item of the open card starts.</summary>
			public float Y;

			internal float ColumnX, ColumnWidth, ColumnY;

			internal Sheet(Dictionary<string, float> heights, float x, float y, float width)
			{
				this.heights = heights;
				ColumnX = x;
				ColumnY = y;
				ColumnWidth = width;
			}

			/// <summary>Opens a card with its title; <paramref name="tag"/> is a small label next to it (e.g. 仅 SekaiCP), <paramref name="lit"/> an accent edge.</summary>
			public void Begin(string cardKey, string title, string tag = null, bool lit = false, ReSekaiIcon icon = ReSekaiIcon.None)
			{
				key = cardKey;
				top = ColumnY;
				X = ColumnX + Pad;
				Width = ColumnWidth - Pad * 2f;
				if (heights.TryGetValue(key, out float height))
				{
					Rect card = new Rect(ColumnX, top, ColumnWidth, height);
					G.Round(card, 18f, G.PanelColor);
					G.RoundOutline(card, 18f, 1f, lit ? G.Accent(0.55f) : G.Hairline);
				}
				Y = top + Pad;
				float x = X;
				if (icon != ReSekaiIcon.None)
				{
					ReSekaiIcons.Draw(new Rect(x, Y, 20f, 26f), icon, G.AccentColor, 19f);
					x += 30f;
				}
				float titleWidth = G.Measure(title, 17, true);
				G.Text(new Rect(x, Y, titleWidth + 4f, 26f), title, 17, G.TextColor, true);
				if (tag != null)
				{
					float tw = G.TagWidth(tag);
					G.Tag(new Rect(x + titleWidth + 12f, Y + 1f, tw, 24f), tag, G.OutlineText, G.Accent(0.16f));
				}
				Y += 26f + 14f;
				lastGap = 14f;
			}

			/// <summary>The title row of the open card, for something at its right end (a switch).</summary>
			public Rect TitleRow => new Rect(X, top + Pad, Width, 26f);

			public Rect Take(float height, float gapAfter = 12f)
			{
				Rect r = new Rect(X, Y, Width, height);
				Y += height + gapAfter;
				lastGap = gapAfter;
				return r;
			}

			/// <summary>Wrapped small text.</summary>
			public void Note(string text, Color? color = null, float gapAfter = 12f, int size = 12)
			{
				float h = G.ParagraphHeight(text, size, Width);
				G.Paragraph(Take(h, gapAfter), text, size, color ?? G.TextDim);
			}

			/// <summary>A small label above a field.</summary>
			public void Label(string text)
			{
				G.Text(Take(18f, 6f), text, 12, G.TextDim);
			}

			public void End()
			{
				float height = Y - lastGap - top + Pad;
				heights[key] = height;
				ColumnY = top + height + 20f;
			}
		}

		/// <summary>The settings page: where the data comes from, the download cache, the remote control, and the app's own cards.</summary>
		public void DrawSettings(Rect body)
		{
			if (urlInput == null) urlInput = host.MasterUrl != null ? host.MasterUrl() : string.Empty;
			float width = G.BeginScroll(40, body, ref settingsScroll, settingsHeight);
			bool two = width >= 860f;
			float columnWidth = two ? (width - 20f) / 2f : width;
			var left = new Sheet(cardHeights, 0f, 0f, columnWidth);
			var right = two ? new Sheet(cardHeights, columnWidth + 20f, 0f, columnWidth) : left;

			if (host.MasterUrl != null) DrawSourceCard(left);
			if (!ReSekaiWeb.Active && ReSekaiSource.MirrorEnabled) DrawAssetSourceCard(left);
			// The page has no cache folder, no update to fetch and cannot listen for a remote control.
			if (!ReSekaiWeb.Active)
			{
				DrawCacheCard(left);
				DrawUpdateCard(left);
			}
			host.LeftCards?.Invoke(left);
			DrawDisplayCard(right);
			if (!ReSekaiWeb.Active) DrawRemoteCard(right);
			host.RightCards?.Invoke(right);
			settingsHeight = Mathf.Max(left.ColumnY, right.ColumnY) - 20f + 4f;
			G.EndScroll();
		}

		private void DrawDisplayCard(Sheet s)
		{
			s.Begin("display", "界面大小");
			int picked = G.Segmented(s.Take(48f), G.SizeNames, G.SizeIndex, 14);
			if (picked >= 0 && picked != G.SizeIndex) G.SizeIndex = picked;
			s.Note("按钮和文字的大小，所有页面和播放界面都跟着变，立刻生效。");
			s.End();
		}

		private void DrawSourceCard(Sheet s)
		{
			bool was = GUI.enabled;
			GUI.enabled = was && !busy;
			s.Begin("source", "主数据来源");
			string current = host.MasterUrl();
			int selected = Array.IndexOf(host.SourceUrls, current);
			int picked = G.Segmented(s.Take(48f), host.SourceNames, selected, 14);
			if (picked >= 0 && picked != selected)
			{
				host.SetMasterUrl(host.SourceUrls[picked]);
				urlInput = host.SourceUrls[picked];
				GUIUtility.keyboardControl = 0;
			}
			string typed = G.TextField(s.Take(44f), "rs-master-url", urlInput, 300, "主数据地址", ReSekaiIcon.None, ReSekaiFont.Mono, false, TextAnchor.MiddleLeft, 12);
			if (typed != urlInput)
			{
				urlInput = typed;
				if (typed.Trim().Length > 0) host.SetMasterUrl(typed);
			}
			s.Note("连不上时会依次尝试另外两个；自己填写的地址不会被替换。下次同步时生效。");
			s.End();
			GUI.enabled = was;
		}

		private void DrawAssetSourceCard(Sheet s)
		{
			bool was = GUI.enabled;
			GUI.enabled = was && !busy;
			s.Begin("assets", "资源来源");
			int picked = G.Segmented(s.Take(48f), ReSekaiSource.Names, ReSekaiSource.Index, 14);
			if (picked >= 0 && picked != ReSekaiSource.Index) ReSekaiSource.Index = picked;
			s.Note(ReSekaiSource.FellBack
				? "镜像这次连不上，已改用官方；下次同步会先试镜像。"
				: ReSekaiSource.Mirror
				? "从 MoeSekai 镜像（storage-2.pjsk.moe）直接下载游戏资源，不用签名，也不连官方服务器；镜像连不上时自动改用官方。下次同步时生效。"
				: "向官方取下载签名，再从官方 CDN 下载游戏资源。两边下的文件通用。下次同步时生效。");
			s.End();
			GUI.enabled = was;
		}

		private void DrawCacheCard(Sheet s)
		{
			if (cacheSize == null) cacheSize = ReSekaiWeb.Task(() => ReSekaiCache.Size());
			if (cacheRootInput == null) cacheRootInput = ReSekaiCache.ConfiguredRoot;
			bool was = GUI.enabled;
			GUI.enabled = was && !busy;
			s.Begin("cache", "下载与缓存");
			s.Y -= 8f;
			s.Note("资源、主数据和转换后的文件，本机所有 ReSekai 程序共用一份。" + (host.CacheNote ?? string.Empty), null, 14f);

			Rect size = s.Take(64f, 16f);
			G.Round(size, 14f, G.Raised);
			string number, unit;
			if (!cacheSize.IsCompleted)
			{
				number = "…";
				unit = "正在统计";
			}
			else if (cacheSize.IsFaulted)
			{
				number = "?";
				unit = "大小未知";
			}
			else
			{
				double gb = cacheSize.Result / (1024.0 * 1024.0 * 1024.0);
				number = gb >= 1.0 ? gb.ToString("F2") : (cacheSize.Result / (1024.0 * 1024.0)).ToString("F0");
				unit = gb >= 1.0 ? "GB" : "MB";
			}
			float nw = G.Measure(number, 26, false, ReSekaiFont.Display);
			G.Text(new Rect(size.x + 18f, size.y, nw + 4f, size.height), number, 26, G.TextColor, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Display);
			float uw = G.Measure(unit, 12, false, ReSekaiFont.Mono);
			G.Text(new Rect(size.x + 18f + nw + 8f, size.y + 6f, uw + 4f, size.height), unit, 12, G.TextDim, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			float px = size.x + 18f + nw + 8f + uw + 18f;
			G.Line(new Rect(px, size.y, size.xMax - px - 14f, size.height), ReSekaiCache.Root, 12, G.TextDim, false, TextAnchor.MiddleLeft, ReSekaiFont.Mono);

			s.Label("缓存位置");
			var row = new G.Row(s.Take(44f, 10f), 8f);
			Rect reset = row.FromRight(G.ButtonWidth("恢复默认", ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, false, 16f));
			Rect save = row.FromRight(G.ButtonWidth("保存位置", ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, true, 16f));
			cacheRootInput = G.TextField(row.Rest(), "rs-cache-root", cacheRootInput, 260, "留空为默认", ReSekaiIcon.None, ReSekaiFont.Mono, false, TextAnchor.MiddleLeft, 12);
			if (G.Button(save, "保存位置", ReSekaiIcon.None, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true)) ApplyCacheRoot(cacheRootInput);
			if (G.Button(reset, "恢复默认", ReSekaiIcon.None, G.Look.Line, false, null, null, 14))
			{
				cacheRootInput = string.Empty;
				ApplyCacheRoot(string.Empty);
			}
			s.Note("所有程序下次启动时生效，原来的文件不会搬过去。" + (string.IsNullOrEmpty(cacheMessage) ? string.Empty : "  " + cacheMessage), null, 14f);

			var actions = new G.Row(s.Take(44f), 10f);
			const string resync = "重新获取下载签名并同步";
			float cleanWidth = G.ButtonWidth("清理缓存", ReSekaiIcon.Trash, 14, 44f, null, ReSekaiIcon.None, null, true, 16f);
			Rect clean = actions.FromRight(cleanWidth);
			float resyncWidth = Mathf.Min(G.ButtonWidth(resync, ReSekaiIcon.Refresh, 14, 44f, null, ReSekaiIcon.None, null, true, 16f), actions.Free);
			if (G.Button(actions.Left(resyncWidth), resync, ReSekaiIcon.Refresh, G.Look.Panel, false, "下载地址的签名过期、下载总是失败时用", null, 14, ReSekaiIcon.None, null, true))
			{
				host.Sync?.Invoke(true);
			}
			if (G.Button(clean, "清理缓存", ReSekaiIcon.Trash, G.Look.Danger, false, null, null, 14, ReSekaiIcon.None, null, true))
			{
				Ask("清理下载缓存？", "本机所有 ReSekai 程序共用这份缓存，用到时会重新下载。", "清理", true, CleanCache);
			}
			s.End();
			GUI.enabled = was;
		}

		private void ApplyCacheRoot(string folder)
		{
			try
			{
				ReSekaiCache.SetRoot(folder);
				cacheMessage = "已保存，重启后生效。";
			}
			catch (Exception ex)
			{
				cacheMessage = "保存失败：" + ex.Message;
			}
			GUIUtility.keyboardControl = 0;
		}

		private void CleanCache()
		{
			try
			{
				(long freed, int kept) = ReSekaiCache.Clean();
				Status = $"已清理 {freed / (1024.0 * 1024.0):F0} MB" + (kept > 0 ? $"，{kept} 个文件正被其他程序使用，已保留" : string.Empty);
			}
			catch (Exception ex)
			{
				Status = "清理失败：" + ex.Message;
			}
			cacheSize = null;
			host.CacheCleaned?.Invoke();
		}

		private void DrawUpdateCard(Sheet s)
		{
			s.Begin("update", "更新", null, ReSekaiUpdate.Newer, ReSekaiUpdate.Newer ? ReSekaiIcon.Download : ReSekaiIcon.None);
			Rect head = s.TitleRow;
			Rect toggle = new Rect(head.xMax - 44f, head.center.y - 12f, 44f, 24f);
			bool auto = ReSekaiUpdate.Auto;
			G.Text(new Rect(toggle.x - 110f, head.y, 100f, head.height), "启动时检查", 12, auto ? G.OutlineText : G.TextFaint, false, TextAnchor.MiddleRight);
			if (G.Switch(toggle, auto, 0x4E30) != auto) ReSekaiUpdate.Auto = !auto;
			s.Y -= 4f;
			s.Note($"当前版本 {Application.version}。{ReSekaiUpdate.Describe()}", ReSekaiUpdate.Newer ? G.TextColor : (Color?)null, 14f, 13);
			var row = new G.Row(s.Take(44f, 14f), 10f);
			bool was = GUI.enabled;
			GUI.enabled = was && ReSekaiUpdate.Current != ReSekaiUpdate.State.Checking;
			if (G.Button(row.Left(G.ButtonWidth("检查更新", ReSekaiIcon.Refresh, 14, 44f, null, ReSekaiIcon.None, null, true, 16f)), "检查更新", ReSekaiIcon.Refresh, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true))
			{
				ReSekaiUpdate.Check().Forget();
			}
			GUI.enabled = was;
			if (G.Button(row.Left(G.ButtonWidth("打开发布页", ReSekaiIcon.Download, 14, 44f, null, ReSekaiIcon.None, null, true, 16f)), "打开发布页", ReSekaiIcon.Download, ReSekaiUpdate.Newer ? G.Look.Accent : G.Look.Line, false, null, null, 14, ReSekaiIcon.None, null, true))
			{
				Application.OpenURL(ReSekaiUpdate.Page);
			}
			s.Note($"只向 GitHub 查询 StarMoe-org/{ReSekaiApp.Product} 的最新发布，不发送任何个人信息；自动检查一天最多一次。");
			s.End();
		}

		private void DrawRemoteCard(Sheet s)
		{
			bool running = ReSekaiRemote.IsRunning;
			s.Begin("remote", "远程控制（AI 助手）", null, running, ReSekaiIcon.Remote);
			Rect head = s.TitleRow;
			Rect toggle = new Rect(head.xMax - 44f, head.center.y - 12f, 44f, 24f);
			G.Text(new Rect(toggle.x - 70f, head.y, 60f, head.height), running ? "已开启" : "未开启", 12, running ? G.OutlineText : G.TextFaint, false, TextAnchor.MiddleRight);
			if (G.Switch(toggle, running, 0x4E01) != running)
			{
				if (running) ReSekaiRemote.Stop();
				else ReSekaiRemote.Start(ReSekaiRemote.DefaultPort, null, ReSekaiRemote.LanPreference);
				running = ReSekaiRemote.IsRunning;
			}
			s.Y -= 4f;
			s.Note($"开启后，拿到下面这句提示词的 AI 助手（任何能发 HTTP 请求的都行）可以控制本程序：{host.RemoteCan}。令牌只能操作本程序，不能执行命令。不用时请关闭。", null, 14f, 13);
			if (!string.IsNullOrEmpty(ReSekaiRemote.LastError)) s.Note(ReSekaiRemote.LastError, G.DangerText, 14f, 13);

			// Addresses, token and the network switch share one raised group.
			IReadOnlyList<string> urls = ReSekaiRemote.Urls;
			int rows = (running ? urls.Count + 2 : 0) + 1;
			Rect group = s.Take(rows * 48f, 14f);
			G.Round(group, 14f, G.Raised);
			float y = group.y;
			if (running)
			{
				for (int i = 0; i < urls.Count; i++) CopyRow(group, ref y, i == 0 ? "地址" : "局域网", urls[i] + "/help", urls[i] + "/help", 0x4E10 + i);
				string mcp = urls[urls.Count - 1] + "/mcp?token=" + ReSekaiRemote.Token;
				CopyRow(group, ref y, "MCP", urls[urls.Count - 1] + "/mcp?token=…", mcp, 0x4E20);
				Rect tokenRow = new Rect(group.x, y, group.width, 48f);
				G.Text(new Rect(tokenRow.x + 14f, y, 52f, 48f), "令牌", 13, G.TextDim);
				Rect renew = new Rect(tokenRow.xMax - 8f - 68f, y + 7f, 68f, 34f);
				G.Line(new Rect(tokenRow.x + 66f, y, renew.x - tokenRow.x - 76f, 48f), ReSekaiRemote.Token, 13, G.TextColor, false, TextAnchor.MiddleLeft, ReSekaiFont.Mono);
				if (G.Button(renew, "换令牌", ReSekaiIcon.None, G.Look.Panel, false, "旧令牌立刻失效", null, 13, ReSekaiIcon.None, null, true)) ReSekaiRemote.NewToken();
				y += 48f;
				G.Fill(new Rect(group.x, y - 0.5f, group.width, 1f), G.Hairline);
			}
			bool lan = ReSekaiRemote.LanPreference;
			Rect lanSwitch = new Rect(group.xMax - 14f - 44f, y + 12f, 44f, 24f);
			float lanWidth = G.Measure("允许局域网访问", 13, true);
			G.Text(new Rect(group.x + 14f, y, lanWidth + 4f, 48f), "允许局域网访问", 13, G.TextColor, true);
			G.Line(new Rect(group.x + 14f + lanWidth + 10f, y, lanSwitch.x - group.x - lanWidth - 34f, 48f), "手机不连 USB、用 Wi-Fi 时需要", 12, G.TextFaint);
			if (G.Switch(lanSwitch, lan, 0x4E02) != lan)
			{
				ReSekaiRemote.LanPreference = !lan;
				if (ReSekaiRemote.IsRunning) ReSekaiRemote.Start(ReSekaiRemote.Port, null, !lan);
			}

			if (running)
			{
				string prompt = ReSekaiRemote.AgentPrompt();
				float promptHeight = G.ParagraphHeight(prompt, 13, s.Width - 36f);
				Rect box = s.Take(16f + 18f + 8f + promptHeight + 12f + 44f + 16f, 14f);
				G.Round(box, 14f, G.Ground);
				G.RoundOutline(box, 14f, 1f, G.Hairline);
				G.Text(new Rect(box.x + 18f, box.y + 16f, box.width - 36f, 18f), "给 AI 的提示词", 12, G.TextDim);
				G.Paragraph(new Rect(box.x + 18f, box.y + 42f, box.width - 36f, promptHeight), prompt, 13, G.TextColor);
				float copyWidth = G.ButtonWidth("复制提示词", ReSekaiIcon.Copy, 14, 44f, null, ReSekaiIcon.None, null, true, 18f);
				if (G.Button(new Rect(box.x + 18f, box.yMax - 16f - 44f, copyWidth, 44f), "复制提示词", ReSekaiIcon.Copy, G.Look.Accent, false, null, null, 14))
				{
					GUIUtility.systemCopyBuffer = prompt;
					Say("已复制提示词");
				}
				s.Note($"把提示词粘贴给 AI，后面接上你要它做的事。手机用 USB 时先 adb forward tcp:{ReSekaiRemote.Port} tcp:{ReSekaiRemote.Port}。");
			}
			s.End();
		}

		private void CopyRow(Rect group, ref float y, string label, string shown, string copied, int hint)
		{
			G.Text(new Rect(group.x + 14f, y, 52f, 48f), label, 13, G.TextDim);
			Rect copy = new Rect(group.xMax - 8f - 36f, y + 6f, 36f, 36f);
			G.Line(new Rect(group.x + 66f, y, copy.x - group.x - 76f, 48f), shown, 13, G.TextColor, false, TextAnchor.MiddleLeft, ReSekaiFont.Mono);
			if (G.Button(copy, null, ReSekaiIcon.Copy, G.Look.Ghost, false, "复制"))
			{
				GUIUtility.systemCopyBuffer = copied;
				Say("已复制 " + shown);
			}
			y += 48f;
			G.Fill(new Rect(group.x, y - 0.5f, group.width, 1f), G.Hairline);
		}
	}
}
