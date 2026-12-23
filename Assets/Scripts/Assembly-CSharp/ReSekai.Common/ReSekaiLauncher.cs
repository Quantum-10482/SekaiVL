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

		private readonly Host host;
		private readonly Dictionary<string, float> cardHeights = new Dictionary<string, float>();

		private string status = string.Empty;
		private string loggedStatus;
		private bool busy;
		private bool busyIsSync;
		private string busyTitle = string.Empty;
		private CancellationTokenSource cts;

		/// <summary>The start frame's messages (top centre, below the header).</summary>
		public readonly ReSekaiToasts Toasts = new ReSekaiToasts();

		private string askTitle;
		private string askBody;
		private string askYes;
		private string askNo;
		private bool askDanger;
		private Action askAction;
		private string askCheckLabel;
		private bool askChecked;
		private Action<bool> askCheckAction;
		private int askFrame = -1;
		private int navFrame = -1;
		private float headerBottom;
		private bool tokenShown;
		private int settingsFrame = -10;

		private Vector2 settingsScroll;
		private float settingsHeight;
		private string urlInput;
		private Task<long> cacheSize;
		private string cacheRootInput;
		private string cacheMessage;
		private bool compact;
		private readonly ReSekaiAbout about = new ReSekaiAbout();
		private ReSekaiUpdate.Step updateStep;
		private static bool pageAsked;

		/// <summary>0 = the app's own page, 1 = settings, 2 = what the app is made of. Other than 0: <see cref="DrawPage"/>.</summary>
		public int Page;

		public NetState Net;

		/// <summary>0..1 of the running job; 0 shows a moving bar.</summary>
		public float Progress;

		/// <summary>Names of the running job's stages and the one it is in; null when it has none.</summary>
		public string[] Steps;
		public int Step;

		public bool Busy => busy;

		/// <summary>
		/// The arrows move the kit's focus ring over the start frame and Return presses (on by default). An app whose scene
		/// under the frame takes the arrows itself (a free camera) turns it off.
		/// </summary>
		public bool KeyboardNav = true;

		/// <summary>True while the header and the page are small (a phone, a narrow window).</summary>
		public bool Compact => compact;

		public ReSekaiLauncher(Host host)
		{
			this.host = host;
			ReSekaiUpdate.CheckIfDue();
			updateStep = ReSekaiUpdate.Phase;
			string failed = ReSekaiInstaller.TakeLastFailure();
			if (failed != null) Say("更新失败，还是原来的版本：" + failed);
			if (pageAsked) return;
			// -page <n>: the page to start on, for testing.
			pageAsked = true;
			string[] args = ReSekaiRemote.CommandLine();
			int at = Array.IndexOf(args, "-page");
			if (at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out int page)) Page = Mathf.Clamp(page, 0, 2);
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
				// The exception in full goes to the log; the user reads what it means.
				Debug.LogException(ex);
				status = "出错：" + ReSekaiErrors.Describe(ex);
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

		/// <summary>A message at the top of the page for a few seconds (ReSekaiToasts); its kind is read from the text, errors stay longer.</summary>
		public void Say(string text)
		{
			Toasts.Show(text);
		}

		/// <summary>A message of a given kind (info, success, warning, error).</summary>
		public void Say(string text, ReSekaiToastKind kind)
		{
			Toasts.Show(text, kind);
		}

		/// <summary>
		/// The status line without a message (it goes to the log as always): for a state the page already shows, such as
		/// 就绪 and the data version. Setting <see cref="Status"/> shows it as a message too.
		/// </summary>
		public void SetStatus(string text, bool message)
		{
			if (message)
			{
				Status = text;
				return;
			}
			status = text ?? string.Empty;
		}

		/// <summary>
		/// A message that stays up while it is repeated every frame (a running job's progress): changed text replaces the
		/// shown one in place instead of stacking.
		/// </summary>
		public void Hold(string text)
		{
			status = text ?? string.Empty;
			if (busy || status.Length == 0) return;
			Toasts.Hold(status, ReSekaiToasts.Guess(status));
		}

		public void Ask(string title, string body, string yes, bool danger, Action action)
		{
			Ask(title, body, yes, danger, action, null);
		}

		/// <summary>
		/// A question with two buttons: <paramref name="yes"/> runs <paramref name="action"/>, <paramref name="no"/> (取消
		/// when null) closes it. Return answers yes and Esc no, unless the focus ring is showing (then Return presses the
		/// button it is on; it starts on <paramref name="no"/>).
		/// </summary>
		public void Ask(string title, string body, string yes, bool danger, Action action, string no)
		{
			ClearAsk();
			askTitle = title;
			askBody = body;
			askYes = yes;
			askNo = no;
			askDanger = danger;
			askAction = action;
			askFrame = Time.frameCount;
			ReSekaiInput.LeaveField();
		}

		public void AskWithCheck(string title, string body, string checkLabel, string yes, bool danger, Action<bool> action, string no = null)
		{
			Ask(title, body, yes, danger, null, no);
			askCheckLabel = checkLabel;
			askCheckAction = action;
		}

		private void ClearAsk()
		{
			askTitle = askBody = askYes = askNo = askCheckLabel = null;
			askChecked = askDanger = false;
			askAction = null;
			askCheckAction = null;
			askFrame = -1;
		}

		public bool Asking => askAction != null || askCheckAction != null;

		/// <summary>
		/// Escape (and a pad's back): leave the text field that has the keyboard, close the question, leave settings, ask
		/// before stopping the running job, or offer to quit. One step per press.
		/// </summary>
		public void Back()
		{
			// A field with the keyboard (or an input method composing) takes the press: it only leaves the field.
			if (ReSekaiInput.Typing)
			{
				ReSekaiInput.LeaveField();
				return;
			}
			if (Asking) ClearAsk();
			else if (Page == 2 && about.Back()) { }
			else if (Page != 0) Page = 0;
			else if (busy) AskStop();
			else Ask("退出程序？", null, "退出", false, Application.Quit);
		}

		/// <summary>A running job is never stopped by Esc alone: this asks first.</summary>
		private void AskStop()
		{
			string what = string.IsNullOrEmpty(busyTitle) ? "当前任务" : "「" + busyTitle + "」";
			Ask("中止当前任务？", what + "还没有完成，中止后可以重新开始。", "中止", true, () => { if (busy) Cancel(); }, "继续");
		}

		/// <summary>An IMGUI text field of the start frame has the keyboard (Esc and Return belong to it); see ReSekaiInput.Typing.</summary>
		public bool Typing => ReSekaiInput.Typing;

		// ------------------------------------------------------------------ frame

		/// <summary>The last frame a start screen was drawn in: what floats over every scene (the remote badge) stays off it.</summary>
		public static int ShownFrame { get; private set; } = -10;

		/// <summary>The start screen drawn last (see <see cref="ShownFrame"/> for whether it still is).</summary>
		public static ReSekaiLauncher Shown { get; private set; }

		/// <summary>The menu bar's 前往: one of the pages (0 the app's own, 1 settings, 2 about), unless a question is open.</summary>
		public void Go(int page)
		{
			if (Asking) return;
			Page = Mathf.Clamp(page, 0, 2);
			GUIUtility.keyboardControl = 0;
		}

		/// <summary>The menu bar's 重新同步.</summary>
		public void Resync()
		{
			if (!busy && !Asking) host.Sync?.Invoke(false);
		}

		/// <summary>
		/// Start of OnGUI: background and header. Returns where the page goes. <paramref name="appModal"/> says the app
		/// has a dialog of its own open (draw it after the page with <see cref="BeginModal"/>).
		/// </summary>
		public Rect Begin(bool appModal = false)
		{
			ShownFrame = Time.frameCount;
			Shown = this;
			if (Event.current.type == EventType.Layout) TickUpdate();
			G.Begin();
			Rect full = G.Full;
			Rect area = G.Area;
			G.GroundFill(full);
			if (Event.current.type == EventType.Repaint && status != loggedStatus)
			{
				// The status also goes to Player.log, for checking a run from outside.
				loggedStatus = status;
				Debug.Log($"[{ReSekaiApp.Product}] {status}");
			}

			if (KeyboardNav && Event.current.type == EventType.Layout && navFrame != Time.frameCount)
			{
				// The keyboard moves the focus ring over the page (arrows; Return presses), once a frame. A question with no
				// ring showing takes Return itself (its main button), so Return is not fed then.
				navFrame = Time.frameCount;
				ReSekaiInput.FeedNav(true, false, !Asking || G.NavShown);
			}

			compact = area.height < 520f || area.width < 760f;
			GUI.enabled = !Asking && !appModal;
			float headerHeight = compact ? 56f : 76f;
			headerBottom = area.y + headerHeight;
			DrawHeader(new Rect(area.x, area.y, area.width, headerHeight));
			float pad = compact ? 10f : area.width >= 1100f ? 28f : 16f;
			float top = area.y + headerHeight + (compact ? 8f : 20f);
			return new Rect(area.x + pad, top, area.width - pad * 2f, area.yMax - top - (compact ? 8f : pad));
		}

		/// <summary>Darkens the page and enables input again, for a dialog the app draws itself.</summary>
		public void BeginModal()
		{
			G.Fill(G.Full, G.ModalScrim);
			GUI.enabled = !Asking;
		}

		/// <summary>End of OnGUI: the question, the message, the tooltip.</summary>
		public void End()
		{
			GUI.enabled = true;
			if (Asking) DrawAsk();
			// Messages at the top centre, just below the header: never over the page's bottom bar.
			Toasts.Draw(G.Area, headerBottom + (compact ? 6f : 12f), 640f);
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
			G.Drop(mark, 11f, 3f, new Color(0f, 0f, 0f, 0.12f));
			G.AccentSurface(mark, 11f);
			G.Text(mark, app.Code, 13, G.OnAccent, false, TextAnchor.MiddleCenter, false, ReSekaiFont.Display);
			float x = mark.xMax + 12f;
			float nameWidth = G.Measure(app.Product, 17, false, ReSekaiFont.Display);
			// The app's version after its name (as on the settings page); left out where the header has no room for it.
			string version = r.width >= 640f ? "v" + Application.version : null;
			float versionWidth = version != null ? G.Measure(version, 12) + 8f : 0f;
			if (r.width < 480f)
			{
				// No room for more than the mark.
			}
			else if (compact)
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

			// The pages.
			string[] pages = { host.Page, "设置", "关于" };
			float tabHeight = compact ? 34f : 40f, tabPad = r.width < 480f ? 22f : compact ? 28f : 36f;
			ReSekaiFont tabFont = G.GroupFont(pages);
			float[] widths = Array.ConvertAll(pages, p => G.Measure(p, 14, true, tabFont) + tabPad);
			// The pages: a white pill, the page that shows a slate pill in it.
			Rect tabs = new Rect(x, r.center.y - tabHeight / 2f - 5f, widths[0] + widths[1] + widths[2] + 10f, tabHeight + 10f);
			G.Drop(tabs, tabs.height / 2f, 3.5f);
			G.Round(tabs, tabs.height / 2f, G.PanelColor);
			float tx = tabs.x + 5f;
			for (int i = 0; i < pages.Length; i++)
			{
				Rect t = new Rect(tx, tabs.y + 5f, widths[i], tabHeight);
				tx += widths[i];
				if (G.Click(t, 0x7AB0 + i, out bool hover, out _) && Page != i)
				{
					Page = i;
					GUIUtility.keyboardControl = 0;
				}
				bool on = Page == i;
				if (on) G.Round(t, tabHeight / 2f, G.TabOnColor);
				else if (hover) G.Round(t, tabHeight / 2f, G.Colors.Hover);
				G.Text(t, pages[i], 14, on ? Color.white : G.TextColor, on, TextAnchor.MiddleCenter, false, tabFont);
			}

			var right = new G.Row(tabs.xMax + 12f, r.xMax - pad, r.y, r.height, 10f);
			DrawSyncChip(ref right);
			if (ReSekaiRemote.IsRunning) DrawRemoteChip(ref right);
			if (ReSekaiUpdate.Newer || ReSekaiUpdate.Busy) DrawUpdateChip(ref right);
		}

		private void DrawSyncChip(ref G.Row row)
		{
			float height = compact ? 36f : 44f;
			bool syncing = busy && busyIsSync;
			string text;
			Color ink = G.TextColor, edge = G.Colors.Edge, fill = G.PanelColor, dot = G.AccentColor;
			if (syncing)
			{
				text = Progress > 0.01f ? $"同步中 {Mathf.RoundToInt(Progress * 100f)}%" : "同步中";
				edge = G.AccentLight;
			}
			else if (Net == NetState.Failed)
			{
				text = compact ? "同步出错" : "同步出错 · 点这里重试";
				ink = G.DangerText;
				edge = G.Alpha(G.CutColor, 0.55f);
				fill = G.Colors.DangerFill;
				dot = G.CutColor;
			}
			else if (Net == NetState.Offline)
			{
				text = compact ? "离线" : "离线 · 只能用已下载的";
				ink = G.WarnColor;
				edge = G.Alpha(G.WarnColor, 0.5f);
				fill = G.Colors.WarnFill;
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
			float textWidth = G.Measure(text, 13, true);
			float width = Mathf.Ceil(16f + 8f + 8f + textWidth + (syncing ? 0f : 10f + 16f) + 16f);
			Rect r = row.FromRight(Mathf.Min(width, Mathf.Max(60f, row.Free)), height);
			bool was = GUI.enabled;
			GUI.enabled = was && !busy;
			bool clicked = G.Click(r, 0x51C0, out bool hover, out bool down);
			GUI.enabled = was;
			if (clicked) host.Sync?.Invoke(false);
			if (Event.current.type != EventType.Repaint) return;
			if (down) r.y += 2f;
			else G.Drop(r, height / 2f, 3f);
			G.Round(r, height / 2f, hover && !down ? Color.Lerp(fill, G.Raised, 0.6f) : fill);
			G.RoundOutline(r, height / 2f, 2f, edge);
			float x = r.x + 16f;
			if (syncing) G.Spinner(new Rect(x - 4f, r.y, 16f, r.height), G.AccentColor, 15f);
			else G.Dot(x + 4f, r.center.y, 3.5f, dot);
			x += 8f + 8f;
			G.Text(new Rect(x, r.y, r.xMax - x - 8f, r.height), text, 13, ink, true, TextAnchor.MiddleLeft, true);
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
			G.Drop(r, height / 2f, 3f);
			G.Round(r, height / 2f, hover ? Color.Lerp(G.PanelColor, G.AccentColor, 0.1f) : G.PanelColor);
			G.RoundOutline(r, height / 2f, 2f, G.AccentLight);
			if (iconOnly)
			{
			ReSekaiIcons.Draw(r, ReSekaiIcon.Remote, G.AccentInk, 18f);
			return;
			}
			ReSekaiIcons.Draw(new Rect(r.x + 16f, r.y, 18f, r.height), ReSekaiIcon.Remote, G.AccentInk, 18f);
			G.Text(new Rect(r.x + 42f, r.y, r.width - 50f, r.height), text, 13, G.AccentInk, true);
		}

		/// <summary>A newer release exists: one tap gets it, and shows how far it is.</summary>
		private void DrawUpdateChip(ref G.Row row)
		{
			bool loading = ReSekaiUpdate.Busy;
			string percent = Mathf.FloorToInt(ReSekaiUpdate.Progress * 100f) + "%";
			string text = ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Downloading ? "正在更新 " + percent
				: ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Installing ? "正在安装"
				: ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Ready ? InstallVerb + " " + ReSekaiUpdate.Latest
				: !InstallsHere ? "前往发布页（" + ReSekaiUpdate.Latest + "）"
				: "更新到 " + ReSekaiUpdate.Latest;
			float height = compact ? 36f : 44f;
			float full = Mathf.Ceil(16f + 18f + 8f + G.Measure(text, 13, true) + 18f);
			bool iconOnly = compact || row.Free < full + 20f;
			float small = loading ? 58f : height;
			if (iconOnly && row.Free < small) return;
			Rect r = row.FromRight(iconOnly ? small : full, height);
			if (G.Click(r, 0x51C2, out bool hover, out _))
			{
				if (loading) Page = 1;
				else if (ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Ready) OfferInstall();
				else if (!InstallsHere) OpenReleasePage();
				else ReSekaiUpdate.Start().Forget();
			}
			if (Event.current.type != EventType.Repaint) return;
			G.Drop(r, height / 2f, 3f, new Color(0f, 0f, 0f, 0.14f));
			G.AccentSurface(r, height / 2f, hover);
			if (iconOnly)
			{
			if (loading) G.Text(r, ReSekaiUpdate.Progress > 0f && ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Downloading ? percent : "…", 13, G.OnAccent, true, TextAnchor.MiddleCenter);
			else ReSekaiIcons.Draw(r, ReSekaiIcon.Download, G.OnAccent, 18f);
			return;
			}
			Rect iconRect = new Rect(r.x + 16f, r.y, 18f, r.height);
			if (loading) G.Spinner(iconRect, G.OnAccent, 16f);
			else ReSekaiIcons.Draw(iconRect, ReSekaiIcon.Download, G.OnAccent, 18f);
			G.Text(new Rect(r.x + 42f, r.y, r.width - 50f, r.height), text, 13, G.OnAccent, true);
		}

		private static string InstallVerb => ReSekaiInstaller.Restarts ? "重启更新" : "安装";

		/// <summary>This platform has an installer in the releases (Windows, Android). Elsewhere a newer version only links to
		/// its release page, so the buttons say so instead of offering an update that cannot run (LNCH-8).</summary>
		private static bool InstallsHere => ReSekaiInstaller.FileName("0") != null;

		private void OpenReleasePage()
		{
			Application.OpenURL(ReSekaiUpdate.Page);
			Say("已在浏览器中打开发布页", ReSekaiToastKind.Info);
		}

		/// <summary>The update goes on by itself; what it needs the user for is asked once nothing else runs.</summary>
		private void TickUpdate()
		{
			ReSekaiUpdate.Tick();
			ReSekaiUpdate.Step now = ReSekaiUpdate.Phase;
			if (now == updateStep) return;
			if (now == ReSekaiUpdate.Step.Ready && updateStep == ReSekaiUpdate.Step.Downloading)
			{
				if (busy || Asking) return;
				// Android asks by itself.
				if (ReSekaiInstaller.Restarts) OfferInstall();
				else ReSekaiUpdate.Install();
			}
			else if (ReSekaiUpdate.Error != null)
			{
				Say("更新失败：" + ReSekaiErrors.Describe(ReSekaiUpdate.Error), ReSekaiToastKind.Error);
			}
			updateStep = ReSekaiUpdate.Phase;
		}

		private void OfferInstall()
		{
			if (!ReSekaiInstaller.Restarts) ReSekaiUpdate.Install();
			else Ask("重启更新到 " + ReSekaiUpdate.Latest + "？", "程序会关闭，换好文件后自动重新打开，设置和数据保留。", "重启更新", false, ReSekaiUpdate.Install);
		}

		/// <summary>
		/// Where the page's main buttons are: while a job runs, its title, progress line, bar and a cancel button instead.
		/// True when it drew (the page then leaves its buttons out).
		/// </summary>
		public bool DrawBusy(Rect r)
		{
			if (!busy) return false;
			bool repaint = Event.current.type == EventType.Repaint;
			G.Round(r, 16f, Color.Lerp(G.PanelColor, G.AccentColor, 0.1f));
			G.RoundOutline(r, 16f, 2f, G.AccentLight);
			const float pad = 18f;
			bool narrow = r.width < 420f;
			Rect cancel = new Rect(r.xMax - pad - 72f, r.center.y - 22f, 72f, 44f);
			if (G.Button(cancel, "取消", ReSekaiIcon.None, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true)) Cancel();
			float right = cancel.x - 16f;
			if (Progress > 0.001f && !narrow)
			{
				string percent = Mathf.RoundToInt(Progress * 100f) + "%";
				float pw = G.Measure(percent, 22, false, ReSekaiFont.Display);
				G.Text(new Rect(right - pw, r.center.y - 15f, pw + 2f, 30f), percent, 22, G.AccentInk, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Display);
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
				G.Round(bar, 3f, G.TrackColor);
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

		private void DrawAsk()
		{
			G.Fill(G.Full, G.ModalScrim);
			Rect area = G.Area;
			float w = Mathf.Min(460f, area.width - 32f);
			float bodyHeight = string.IsNullOrEmpty(askBody) ? 0f : G.ParagraphHeight(askBody, 13, w - 52f) + 10f;
			float checkHeight = string.IsNullOrEmpty(askCheckLabel) ? 0f : 40f;
			float h = 26f + 28f + bodyHeight + checkHeight + 22f + 44f + 24f;
			Rect box = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
			G.FloatingPanel(box);
			G.Line(new Rect(box.x + 26f, box.y + 26f, w - 52f, 28f), askTitle, 17, G.TextColor, true);
			if (bodyHeight > 0f) G.Paragraph(new Rect(box.x + 26f, box.y + 62f, w - 52f, bodyHeight), askBody, 13, G.TextDim);
			if (checkHeight > 0f)
			{
				Rect row = new Rect(box.x + 26f, box.y + 62f + bodyHeight, w - 52f, checkHeight);
				askChecked = G.CheckRow(row, askCheckLabel, askChecked, 0x7D21);
			}
			string noText = askNo ?? "取消";
			float yesWidth = Mathf.Max(96f, G.ButtonWidth(askYes, ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, true, 22f));
			float noWidth = Mathf.Max(96f, G.ButtonWidth(noText, ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, true, 22f));
			Rect yes = new Rect(box.xMax - 24f - yesWidth, box.yMax - 24f - 44f, yesWidth, 44f);
			Rect no = new Rect(yes.x - 10f - noWidth, yes.y, noWidth, 44f);
			bool cancel = G.Button(no, noText, ReSekaiIcon.None, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true);
			G.NavPrefer();   // a gamepad's ring starts on cancel, never on the action
			if (cancel)
			{
				ClearAsk();
				return;
			}
			// Return answers yes while no ring shows (with the ring, Return presses the button it is on). Not in the frame
			// the question opened: the press that opened it must not answer it.
			bool enter = Event.current.type == EventType.Layout && askFrame != Time.frameCount && !G.NavShown && !ReSekaiInput.Typing
				&& ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Confirm);
			if (enter) askFrame = Time.frameCount;   // once, whatever passes follow in this frame
			if (G.Button(yes, askYes, ReSekaiIcon.None, askDanger ? G.Look.Destructive : G.Look.Accent, false, null, null, 14) || enter)
			{
				Action action = askAction;
				Action<bool> checkAction = askCheckAction;
				bool check = askChecked;
				ClearAsk();
				if (checkAction != null) checkAction(check);
				else action?.Invoke();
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
					G.Panel(card, 20f);
					if (lit) G.RoundOutline(card, 20f, 2f, G.AccentLight);
				}
				Y = top + Pad;
				float x = X;
				if (icon != ReSekaiIcon.None)
				{
					ReSekaiIcons.Draw(new Rect(x, Y, 20f, 26f), icon, G.AccentInk, 19f);
					x += 30f;
					}
					else
					{
					// The card's title carries the section stripe unless an icon stands there.
					G.Stripe(new Rect(x, Y + 1f, 12f, 24f));
					x += 18f;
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
				G.Line(Take(20f, 6f), text, 12, G.TextDim);
			}

			private static readonly HashSet<string> explained = new HashSet<string>();

			/// <summary>
			/// One short line, with a 说明 button at its right end that opens <paramref name="details"/> under it (and 收起
			/// closes them): long explanations stay out of the way until asked for. Inside an open card.
			/// </summary>
			public void Explain(string brief, string details, float gapAfter = 12f)
			{
				string id = key + "\u0001" + brief;
				bool open = explained.Contains(id);
				string label = open ? "收起" : "说明";
				float bw = G.ButtonWidth(label, ReSekaiIcon.None, 13, 36f, null, ReSekaiIcon.None, null, false, 12f);
				Rect row = Take(36f, open ? 6f : gapAfter);
				G.Line(new Rect(row.x, row.y, row.width - bw - 10f, row.height), brief, 12, G.TextDim);
				if (G.Button(new Rect(row.xMax - bw, row.y, bw, row.height), label, ReSekaiIcon.None, G.Look.Ghost, false, null, null, 13))
				{
					if (open) explained.Remove(id);
					else explained.Add(id);
				}
				if (open && !string.IsNullOrEmpty(details)) Note(details, G.TextFaint, gapAfter);
			}

			/// <summary>
			/// A heading over the cards that follow in this column (显示, 声音, 操作, 数据与下载, 高级), between cards. The
			/// shared column draws 显示 on the left, 数据与下载 and 高级 on the right; an app's cards add theirs.
			/// </summary>
			public void Section(string title)
			{
				Rect r = new Rect(ColumnX + 6f, ColumnY, ColumnWidth - 12f, 24f);
				G.Text(r, title, 13, G.TextDim, true);
				ColumnY += 24f + 10f;
			}

			public void End()
			{
				float height = Y - lastGap - top + Pad;
				heights[key] = height;
				ColumnY = top + height + 20f;
			}
		}

		/// <summary>The page of the header's other tabs (<see cref="Page"/> is not 0).</summary>
		public void DrawPage(Rect body)
		{
			if (Page == 2) about.Draw(body, compact);
			else DrawSettings(body);
		}

		/// <summary>
		/// The settings page, by section: 显示 (界面大小, then the app's left cards: its 画质, 声音, 操作 …) in the left column;
		/// 数据与下载 (数据来源, 下载与缓存), then the app's right cards, in the right one; 高级 (程序更新, 远程控制) under
		/// whichever column is shorter at that point. One column on a narrow screen, in the same order.
		/// </summary>
		public void DrawSettings(Rect body)
		{
			if (urlInput == null) urlInput = host.MasterUrl != null ? host.MasterUrl() : string.Empty;
			// The token shows masked again whenever the page is opened anew.
			if (Time.frameCount - settingsFrame > 2) tokenShown = false;
			settingsFrame = Time.frameCount;
			float width = G.BeginScroll(40, body, ref settingsScroll, settingsHeight);
			bool two = width >= 860f;
			float columnWidth = two ? (width - 20f) / 2f : width;
			var left = new Sheet(cardHeights, 0f, 0f, columnWidth);
			var right = two ? new Sheet(cardHeights, columnWidth + 20f, 0f, columnWidth) : left;

			left.Section("显示");
			DrawDisplayCard(left);
			host.LeftCards?.Invoke(left);

			bool data = host.MasterUrl != null || !ReSekaiWeb.Active;
			if (data)
			{
				right.Section("数据与下载");
				DrawDataCard(right);
			}
			// The page has no cache folder, no update to fetch and cannot listen for a remote control.
			if (!ReSekaiWeb.Active)
			{
				DrawCacheCard(right);
				// 高级 goes under the shorter column, so an app without left cards (SekaiMS, SL, CP, ST) does not leave the
				// left column nearly empty beside a long right one. Neither height depends on where 高级 goes: no flip-flop.
				Sheet advanced = two && left.ColumnY < right.ColumnY ? left : right;
				advanced.Section("高级");
				DrawUpdateCard(advanced);
				DrawRemoteCard(advanced);
			}
			host.RightCards?.Invoke(right);
			settingsHeight = Mathf.Max(left.ColumnY, right.ColumnY) - 20f + 4f;
			G.EndScroll();
		}

		private void DrawDisplayCard(Sheet s)
		{
			s.Begin("display", "界面大小");
			int picked = G.Segmented(s.Take(G.LargeControlHeight + 4f), G.SizeNames, G.SizeIndex, 14);
			if (picked >= 0 && picked != G.SizeIndex) G.SizeIndex = picked;
			s.Note("按钮和文字的大小，所有页面和播放界面立即生效。");
			s.End();

			s.Begin("theme", "界面颜色");
			int theme = G.Segmented(s.Take(G.LargeControlHeight + 4f), G.ThemeNames, G.ThemeIndex, 14);
			if (theme >= 0 && theme != G.ThemeIndex) G.ThemeIndex = theme;
			string themeNote = G.ThemeIndex == G.ThemeSystem ? "随系统的深色模式切换，立即生效。" : "立即生效。";
			if (!Application.isMobilePlatform && !ReSekaiWeb.Active) themeNote += "本机所有 ReSekai 程序共用这个设置。";
			s.Note(themeNote);
			s.End();
		}

		/// <summary>数据来源: where the master data (the tables) and the game's resources come from. Both apply at the next sync.</summary>
		private void DrawDataCard(Sheet s)
		{
			bool was = GUI.enabled;
			GUI.enabled = was && !busy;
			s.Begin("source", "数据来源");
			if (host.MasterUrl != null)
			{
				s.Label("主数据");
				string current = host.MasterUrl();
				int selected = Array.IndexOf(host.SourceUrls, current);
				int picked = G.Segmented(s.Take(G.LargeControlHeight + 4f, 10f), host.SourceNames, selected, 14);
				if (picked >= 0 && picked != selected)
				{
					host.SetMasterUrl(host.SourceUrls[picked]);
					ReSekaiShared.Follow(ReSekaiShared.MasterUrl, host.SourceUrls[picked]);
					urlInput = host.SourceUrls[picked];
					GUIUtility.keyboardControl = 0;
				}
				string typed = G.TextField(s.Take(G.LargeControlHeight, 8f), "rs-master-url", urlInput, 300, "主数据地址", ReSekaiIcon.None, ReSekaiFont.Mono, false, TextAnchor.MiddleLeft, 12);
				if (typed != urlInput)
				{
					urlInput = typed;
					if (typed.Trim().Length > 0)
					{
						host.SetMasterUrl(typed);
						ReSekaiShared.Follow(ReSekaiShared.MasterUrl, typed.Trim().EndsWith("/") ? typed.Trim() : typed.Trim() + "/");
					}
				}
				s.Explain("下次同步时生效，连不上时自动换用其他来源。", "连不上或太慢时自动换用其他几个来源；自己填写的地址不会被替换。", ReSekaiWeb.Active ? 12f : 18f);
			}
			if (!ReSekaiWeb.Active)
			{
				s.Label("游戏资源");
				int picked = G.Segmented(s.Take(G.LargeControlHeight + 4f, 8f), ReSekaiSource.Names, ReSekaiSource.Index, 14);
				if (picked >= 0 && picked != ReSekaiSource.Index) ReSekaiSource.Index = picked;
				if (ReSekaiSource.FellBack) s.Note("镜像这次连不上或尚未更新，已改用官方；下次同步会先试镜像。", G.WarnColor);
				else if (ReSekaiSource.Mirror) s.Explain("从 MoeSekai 镜像下载，不连接官方服务器。", "速度可能不稳定；连不上或尚未更新时自动改用官方。两边下载的文件通用，下次同步时生效。");
				else s.Explain("从官方服务器下载。", "两边下载的文件通用，下次同步时生效。");
			}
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
			s.Explain("本机所有 ReSekai 程序共用这份缓存。", "资源、主数据和转换后的文件都放在这里。" + (host.CacheNote ?? string.Empty), 14f);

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
			ReSekaiFont unitFont = cacheSize.IsCompleted && !cacheSize.IsFaulted ? ReSekaiFont.Mono : ReSekaiFont.Ui;
			float uw = G.Measure(unit, 12, false, unitFont);
			G.Text(new Rect(size.x + 18f + nw + 8f, size.y + 6f, uw + 4f, size.height), unit, 12, G.TextDim, false, TextAnchor.MiddleLeft, false, unitFont);
			float px = size.x + 18f + nw + 8f + uw + 18f;
			Rect rootRect = new Rect(px, size.y, size.xMax - px - 14f, size.height);
			string root = ReSekaiCache.Root;
			if (G.Measure(root, 12, false, ReSekaiFont.Mono) > rootRect.width && G.Hover(rootRect)) G.SetTip(root);
			G.Line(rootRect, root, 12, G.TextDim, false, TextAnchor.MiddleLeft, ReSekaiFont.Mono);

			s.Label("缓存位置");
			var row = new G.Row(s.Take(G.LargeControlHeight, 10f), 8f);
			Rect reset = row.FromRight(G.ButtonWidth("恢复默认", ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, false, 16f));
			Rect save = row.FromRight(G.ButtonWidth("保存位置", ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, true, 16f));
			cacheRootInput = G.TextField(row.Rest(), "rs-cache-root", cacheRootInput, 260, "留空为默认", ReSekaiIcon.None, ReSekaiFont.Mono, false, TextAnchor.MiddleLeft, 12);
			if (G.Button(save, "保存位置", ReSekaiIcon.None, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true)) ApplyCacheRoot(cacheRootInput);
			if (G.Button(reset, "恢复默认", ReSekaiIcon.None, G.Look.Line, false, null, null, 14))
			{
				cacheRootInput = string.Empty;
				ApplyCacheRoot(string.Empty);
			}
			s.Note("所有程序下次启动时生效，原来的文件不会搬过去。", null, string.IsNullOrEmpty(cacheMessage) ? 14f : 6f);
			if (!string.IsNullOrEmpty(cacheMessage))
			{
				s.Note(cacheMessage, cacheMessage.StartsWith("已") ? G.OutlineText : G.DangerText, 14f);
			}

			var actions = new G.Row(s.Take(G.LargeControlHeight), 10f);
			const string resync = "刷新签名并同步";
			float cleanWidth = G.ButtonWidth("清理缓存", ReSekaiIcon.Trash, 14, 44f, null, ReSekaiIcon.None, null, true, 16f);
			Rect clean = actions.FromRight(cleanWidth);
			float resyncWidth = Mathf.Min(G.ButtonWidth(resync, ReSekaiIcon.Refresh, 14, 44f, null, ReSekaiIcon.None, null, true, 16f), actions.Free);
			if (G.Button(actions.Left(resyncWidth), resync, ReSekaiIcon.Refresh, G.Look.Panel, false, "重新获取下载签名并同步：下载地址的签名过期、下载总是失败时使用", null, 14, ReSekaiIcon.None, null, true))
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
				Debug.LogWarning("[ReSekaiLauncher] cache folder not saved: " + ex);
				cacheMessage = "保存失败：" + ReSekaiErrors.Describe(ex);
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
				Debug.LogWarning("[ReSekaiLauncher] cache not cleaned: " + ex);
				Status = "清理失败：" + ReSekaiErrors.Describe(ex);
			}
			cacheSize = null;
			host.CacheCleaned?.Invoke();
		}

		private void DrawUpdateCard(Sheet s)
		{
			if (!ReSekaiApp.Current.Open)
			{
				s.Begin("update", "程序更新", null, false, ReSekaiIcon.None);
				s.Note($"当前版本 {Application.version}。这个程序不公开发布，新版本由给你程序的人提供。", null, 14f, 13);
				s.End();
				return;
			}
			s.Begin("update", "程序更新", null, ReSekaiUpdate.Newer, ReSekaiUpdate.Newer ? ReSekaiIcon.Download : ReSekaiIcon.None);
			Rect head = s.TitleRow;
			Rect toggle = new Rect(head.xMax - 44f, head.center.y - 12f, 44f, 24f);
			bool auto = ReSekaiUpdate.Auto;
			const string autoLabel = "启动时检查";
			float autoWidth = G.Measure(autoLabel, 12) + 4f;
			G.Text(new Rect(toggle.x - 10f - autoWidth, head.y, autoWidth, head.height), autoLabel, 12, auto ? G.OutlineText : G.TextFaint, false, TextAnchor.MiddleRight);
			if (G.Switch(toggle, auto, 0x4E30, "启动时检查有没有新版本（一天最多一次）") != auto) ReSekaiUpdate.Auto = !auto;
			s.Y -= 4f;
			s.Note($"当前版本 {Application.version}。{ReSekaiUpdate.Describe()}", ReSekaiUpdate.Newer ? G.TextColor : (Color?)null, 14f, 13);
			bool loading = ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Downloading;
			if (loading) G.ProgressBar(s.Take(6f, 14f), ReSekaiUpdate.Progress);
			var row = new G.Row(s.Take(G.LargeControlHeight, 14f), 10f);
			bool was = GUI.enabled;
			bool pageOnly = ReSekaiUpdate.Newer && !loading && !InstallsHere && ReSekaiUpdate.Phase != ReSekaiUpdate.Step.Ready;
			if (ReSekaiUpdate.Newer || loading)
			{
				string go = loading ? "取消" : ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Ready ? InstallVerb : pageOnly ? "前往发布页" : "立即更新";
				GUI.enabled = was && ReSekaiUpdate.Phase != ReSekaiUpdate.Step.Installing;
				if (G.Button(row.Left(G.ButtonWidth(go, ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, true, 20f)), go, ReSekaiIcon.None, loading ? G.Look.Panel : G.Look.Accent, false, null, null, 14, ReSekaiIcon.None, null, true))
				{
					if (loading) ReSekaiUpdate.Cancel();
					else if (ReSekaiUpdate.Phase == ReSekaiUpdate.Step.Ready) OfferInstall();
					else if (pageOnly) OpenReleasePage();
					else ReSekaiUpdate.Start().Forget();
				}
			}
			GUI.enabled = was && ReSekaiUpdate.Current != ReSekaiUpdate.State.Checking && !ReSekaiUpdate.Busy;
			if (G.Button(row.Left(G.ButtonWidth("检查更新", ReSekaiIcon.Refresh, 14, 44f, null, ReSekaiIcon.None, null, true, 16f)), "检查更新", ReSekaiIcon.Refresh, G.Look.Panel, false, null, null, 14, ReSekaiIcon.None, null, true))
			{
				ReSekaiUpdate.Check().Forget();
			}
			GUI.enabled = was;
			float pageWidth = G.ButtonWidth("发布页", ReSekaiIcon.None, 14, 44f, null, ReSekaiIcon.None, null, true, 16f);
			if (!pageOnly && row.Free >= pageWidth && G.Button(row.Left(pageWidth), "发布页", ReSekaiIcon.None, G.Look.Line, false, null, null, 14, ReSekaiIcon.None, null, true))
			{
				Application.OpenURL(ReSekaiUpdate.Page);
			}
			s.Explain("自动检查一天最多一次。", "只向 CNB 和 GitHub 查询和下载本程序的最新发布，不发送任何个人信息。");
			s.End();
		}

		/// <summary>What shows in place of the token while it is hidden.</summary>
		private const string TokenMask = "••••••••••••";

		/// <summary>The text with the remote token hidden, unless it is to show.</summary>
		private string MaskToken(string text)
		{
			string token = ReSekaiRemote.Token;
			return tokenShown || string.IsNullOrEmpty(token) || string.IsNullOrEmpty(text) ? text : text.Replace(token, TokenMask);
		}

		private void DrawRemoteCard(Sheet s)
		{
			bool running = ReSekaiRemote.IsRunning;
			s.Begin("remote", "远程控制", "AI 助手", running, ReSekaiIcon.Remote);
			Rect head = s.TitleRow;
			Rect toggle = new Rect(head.xMax - 44f, head.center.y - 12f, 44f, 24f);
			string state = running ? "已开启" : "未开启";
			float stateWidth = G.Measure(state, 12) + 4f;
			G.Text(new Rect(toggle.x - 10f - stateWidth, head.y, stateWidth, head.height), state, 12, running ? G.OutlineText : G.TextFaint, false, TextAnchor.MiddleRight);
			if (G.Switch(toggle, running, 0x4E01) != running)
			{
				if (running) ReSekaiRemote.Stop();
				else ReSekaiRemote.Start(ReSekaiRemote.DefaultPort, null, ReSekaiRemote.LanPreference);
				running = ReSekaiRemote.IsRunning;
			}
			s.Y -= 4f;
			s.Explain("让 AI 助手通过 HTTP 控制本程序，不用时请关闭。",
				$"开启后，拿到下面这句提示词的 AI 助手（任何能发 HTTP 请求的都行）可以控制本程序：{host.RemoteCan}。令牌只能操作本程序，不能执行命令。", 14f);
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
				CopyRow(group, ref y, "MCP", urls[urls.Count - 1] + "/mcp?token=…", mcp, 0x4E20, "已复制 MCP 地址");
				DrawTokenRow(group, ref y);
			}
			bool lan = ReSekaiRemote.LanPreference;
			Rect lanSwitch = new Rect(group.xMax - 14f - 44f, y + 12f, 44f, 24f);
			float lanWidth = G.Measure("允许局域网访问", 13, true);
			G.Text(new Rect(group.x + 14f, y, lanWidth + 4f, 48f), "允许局域网访问", 13, G.TextColor, true);
			G.Line(new Rect(group.x + 14f + lanWidth + 10f, y, lanSwitch.x - group.x - lanWidth - 34f, 48f), "手机不连 USB、用 Wi-Fi 时需要", 12, G.TextFaint);
			if (G.Switch(lanSwitch, lan, 0x4E02, "手机不连 USB、用 Wi-Fi 时需要") != lan)
			{
				ReSekaiRemote.LanPreference = !lan;
				if (ReSekaiRemote.IsRunning) ReSekaiRemote.Start(ReSekaiRemote.Port, null, !lan);
			}

			if (running)
			{
				string prompt = ReSekaiRemote.AgentPrompt();
				// The prompt carries the token: shown masked like the token row, copied in full.
				string shownPrompt = MaskToken(prompt);
				float promptHeight = G.ParagraphHeight(shownPrompt, 13, s.Width - 36f);
				Rect box = s.Take(16f + 20f + 8f + promptHeight + 12f + 44f + 16f, 14f);
				G.Round(box, 14f, G.Raised);
				G.RoundOutline(box, 14f, 1f, G.Hairline);
				G.Text(new Rect(box.x + 18f, box.y + 16f, box.width - 36f, 20f), "给 AI 的提示词", 12, G.TextDim);
				G.Paragraph(new Rect(box.x + 18f, box.y + 44f, box.width - 36f, promptHeight), shownPrompt, 13, G.TextColor);
				float copyWidth = G.ButtonWidth("复制提示词", ReSekaiIcon.Copy, 14, 44f, null, ReSekaiIcon.None, null, true, 18f);
				if (G.Button(new Rect(box.x + 18f, box.yMax - 16f - 44f, copyWidth, 44f), "复制提示词", ReSekaiIcon.Copy, G.Look.Accent, false, null, null, 14))
				{
					GUIUtility.systemCopyBuffer = prompt;
					Say("已复制提示词", ReSekaiToastKind.Success);
				}
				s.Explain("把提示词粘贴给 AI，后面接上你要它做的事。", $"手机用 USB 连接时，先在电脑上运行 adb forward tcp:{ReSekaiRemote.Port} tcp:{ReSekaiRemote.Port}。");
			}
			s.End();
		}

		/// <summary>The token: a secret, so masked until 显示; 复制 copies it either way; 换令牌 makes a new one.</summary>
		private void DrawTokenRow(Rect group, ref float y)
		{
			G.Text(new Rect(group.x + 14f, y, 52f, 48f), "令牌", 13, G.TextDim);
			var row = new G.Row(new Rect(group.x + 66f, y + 6f, group.width - 66f - 8f, 36f), 4f);
			float renewWidth = G.ButtonWidth("换令牌", ReSekaiIcon.None, 13, 36f, null, ReSekaiIcon.None, null, true, 14f);
			Rect renew = row.FromRight(renewWidth);
			Rect copy = row.FromRight(G.ButtonWidth("复制", ReSekaiIcon.Copy, 13, 36f, null, ReSekaiIcon.None, null, false, 12f));
			string showText = tokenShown ? "隐藏" : "显示";
			Rect show = row.FromRight(G.ButtonWidth("隐藏", ReSekaiIcon.Eye, 13, 36f, null, ReSekaiIcon.None, null, false, 12f));
			G.Line(new Rect(row.X, y, Mathf.Max(0f, row.Right - row.X - 8f), 48f), tokenShown ? ReSekaiRemote.Token : TokenMask, 13, G.TextColor, false, TextAnchor.MiddleLeft, ReSekaiFont.Mono);
			if (G.Button(show, showText, tokenShown ? ReSekaiIcon.EyeOff : ReSekaiIcon.Eye, G.Look.Ghost, false, null, null, 13)) tokenShown = !tokenShown;
			if (G.Button(copy, "复制", ReSekaiIcon.Copy, G.Look.Ghost, false, null, null, 13))
			{
				GUIUtility.systemCopyBuffer = ReSekaiRemote.Token;
				Say("已复制令牌", ReSekaiToastKind.Success);
			}
			if (G.Button(renew, "换令牌", ReSekaiIcon.None, G.Look.Panel, false, "旧令牌立刻失效", null, 13, ReSekaiIcon.None, null, true))
			{
				ReSekaiRemote.NewToken();
				Say("已换新令牌，旧令牌已失效", ReSekaiToastKind.Success);
			}
			y += 48f;
			G.Fill(new Rect(group.x, y - 0.5f, group.width, 1f), G.Hairline);
		}

		private void CopyRow(Rect group, ref float y, string label, string shown, string copied, int hint, string said = null)
		{
			G.Text(new Rect(group.x + 14f, y, 52f, 48f), label, 13, G.TextDim);
			Rect copy = new Rect(group.xMax - 8f - 36f, y + 6f, 36f, 36f);
			G.Line(new Rect(group.x + 66f, y, copy.x - group.x - 76f, 48f), shown, 13, G.TextColor, false, TextAnchor.MiddleLeft, ReSekaiFont.Mono);
			if (G.Button(copy, null, ReSekaiIcon.Copy, G.Look.Ghost, false, "复制"))
			{
				GUIUtility.systemCopyBuffer = copied;
				Say(said ?? "已复制 " + shown, ReSekaiToastKind.Success);
			}
			y += 48f;
			G.Fill(new Rect(group.x, y - 0.5f, group.width, 1f), G.Hairline);
		}
	}
}
