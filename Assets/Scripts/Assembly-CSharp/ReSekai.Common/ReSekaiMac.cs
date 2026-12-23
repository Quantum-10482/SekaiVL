using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// macOS manners for every ReSekai app, through AppKit (the Objective-C runtime; no native plug-in):
	/// the first window is sized in points for the display it opens on, the interface never gets smaller than a Mac's
	/// usual text, and the menu bar has the app's commands with their shortcuts (显示: interface size and colour;
	/// 前往: the start screen's pages, syncing again).
	/// </summary>
	public static class ReSekaiMac
	{
		public static bool Active => Application.platform == RuntimePlatform.OSXPlayer;

		// ------------------------------------------------------------------ sizes

		private static float pixelsPerPoint = 1f;
		private static float pixelsPerPointAt = -10f;

		/// <summary>The window's backing scale (2 on a Retina display); asked again every few seconds, the window can move. 1 elsewhere.</summary>
		public static float PixelsPerPoint()
		{
			if (!Active) return 1f;
			if (Time.unscaledTime - pixelsPerPointAt < 3f) return pixelsPerPoint;
			pixelsPerPointAt = Time.unscaledTime;
			pixelsPerPoint = 1f;
			// RESEKAI_MAC_SCALE=2: takes the display for a Retina one (for checking the sizes on another display).
			if (float.TryParse(Environment.GetEnvironmentVariable("RESEKAI_MAC_SCALE"), System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out float forced) && forced >= 1f && forced <= 4f)
			{
				return pixelsPerPoint = forced;
			}
			try
			{
				IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
				IntPtr window = app != IntPtr.Zero ? Send(app, Sel("mainWindow")) : IntPtr.Zero;
				IntPtr target = window != IntPtr.Zero ? window : Send(objc_getClass("NSScreen"), Sel("mainScreen"));
				if (target != IntPtr.Zero)
				{
					double scale = SendDouble(target, Sel("backingScaleFactor"));
					if (scale >= 1.0 && scale <= 4.0) pixelsPerPoint = (float)scale;
				}
			}
			catch (Exception e)
			{
				Debug.LogWarning("[ReSekaiMac] backing scale: " + e.Message);
			}
			return pixelsPerPoint;
		}

		private static double refreshHz;
		private static float refreshAt = -10f;
		private static bool refreshLogged;

		/// <summary>
		/// The refresh rate of the display the window is on, in Hz; asked again every few seconds (the window can move, the
		/// mode can change). On a Mac it comes from the window's screen (NSScreen.maximumFramesPerSecond): Unity's
		/// Screen.currentResolution reported 165 Hz for a display running at 160 Hz (it offers both modes), so a rate "in
		/// step with the display" was picked against the wrong number (12-15, user: 「有点jitter我感觉」). Elsewhere
		/// Unity's own value; 60 when nothing is known.
		/// </summary>
		public static double RefreshRate()
		{
			double unity = Screen.currentResolution.refreshRateRatio.value;
			if (!(unity > 1.0)) unity = 60.0;
			if (!Active) return unity;
			if (refreshHz > 1.0 && Time.unscaledTime - refreshAt < 3f) return refreshHz;
			refreshAt = Time.unscaledTime;
			double hz = unity;
			try
			{
				IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
				IntPtr window = app != IntPtr.Zero ? Send(app, Sel("mainWindow")) : IntPtr.Zero;
				IntPtr screen = window != IntPtr.Zero ? Send(window, Sel("screen")) : IntPtr.Zero;
				if (screen == IntPtr.Zero) screen = Send(objc_getClass("NSScreen"), Sel("mainScreen"));
				if (screen != IntPtr.Zero)
				{
					long fps = SendLong(screen, Sel("maximumFramesPerSecond"));
					if (fps >= 24 && fps <= 1000) hz = fps;
				}
			}
			catch (Exception e)
			{
				Debug.LogWarning("[ReSekaiMac] refresh rate: " + e.Message);
			}
			if (!refreshLogged || Math.Abs(hz - refreshHz) > 0.5)
			{
				refreshLogged = true;
				Debug.Log($"[ReSekaiMac] display refresh {hz:0.##} Hz (Unity reports {unity:0.##})");
			}
			return refreshHz = hz;
		}

		/// <summary>
		/// The interface's smallest scale on a Mac: 0.8 pixels of the display's scale per unit, so the text of the start
		/// screen (13 to 15 units) stays near a Mac's 12 to 13 points however small the window is made. Windows count
		/// pixels, and a window of 900 pixels is 450 points on a Retina display: without this the text there was 7 points.
		/// </summary>
		public static float MinInterfaceScale => Active ? 0.8f * PixelsPerPoint() : 0f;

		private const string PrefWindow = "RESEKAI_MAC_WINDOW";
		/// <summary>The size every app's first window has (ProjectSettings: 1600 x 900), in pixels.</summary>
		private const int DefaultWidth = 1600, DefaultHeight = 900;

		/// <summary>
		/// The first window. Unity opens it at the project's size in pixels, a quarter of a Retina display's area. Once,
		/// while the window still has that size, it becomes four fifths of the display's height at 16:9; after that the
		/// size is the user's (Unity keeps it). Not when the command line asks for a size.
		/// </summary>
		private static void FirstWindow()
		{
			Resolution display = Screen.currentResolution;
			// In the log of every start: what the sizes here are counted in on this display.
			Debug.Log($"[ReSekaiMac] window {Screen.width}x{Screen.height} (full screen {Screen.fullScreen}), display {display.width}x{display.height}, scale {PixelsPerPoint()}");
			if (PlayerPrefs.GetInt(PrefWindow, 0) != 0) return;
			foreach (string arg in Environment.GetCommandLineArgs())
			{
				if (arg.StartsWith("-screen-", StringComparison.Ordinal)) return;
			}
			// Only an untouched window on a display with more pixels than points; on another display the question stays open.
			if (Screen.fullScreen || Screen.width != DefaultWidth || Screen.height != DefaultHeight) return;
			if (display.height <= DefaultHeight * 1.3f) return;
			int height = Mathf.RoundToInt(display.height * 0.8f);
			int width = Mathf.Min(Mathf.RoundToInt(height * 16f / 9f), Mathf.RoundToInt(display.width * 0.92f));
			height = Mathf.Min(height, Mathf.RoundToInt(width * 9f / 16f));
			Screen.SetResolution(width, height, FullScreenMode.Windowed);
			PlayerPrefs.SetInt(PrefWindow, 1);
			PlayerPrefs.Save();
			Debug.Log($"[ReSekaiMac] first window {width}x{height}");
		}

		// ------------------------------------------------------------------ menu bar

		/// <summary>One command of a menu; a null title is a separator.</summary>
		public sealed class Item
		{
			public string Title;
			/// <summary>Key with Command, e.g. "1" or ","; null for none.</summary>
			public string Key;
			/// <summary>Control too (as in ⌃⌘F).</summary>
			public bool Control;
			public Action Run;
			/// <summary>Whether it can be chosen now; null = always.</summary>
			public Func<bool> Enabled;
		}

		private delegate void ActionCallback(IntPtr self, IntPtr selector, IntPtr sender);
		private delegate byte ValidateCallback(IntPtr self, IntPtr selector, IntPtr item);

		// Kept alive: AppKit holds the function pointers.
		private static readonly ActionCallback onAction = OnAction;
		private static readonly ValidateCallback onValidate = OnValidate;
		private static readonly List<Item> items = new List<Item>();
		private static readonly Queue<Action> chosen = new Queue<Action>();
		private static IntPtr target;

		[AOT.MonoPInvokeCallback(typeof(ActionCallback))]
		private static void OnAction(IntPtr self, IntPtr selector, IntPtr sender)
		{
			try
			{
				long tag = SendLong(sender, Sel("tag"));
				if (tag >= 1 && tag <= items.Count && items[(int)tag - 1].Run != null)
				{
					// Run in Update, not inside AppKit's event handling.
					lock (chosen) chosen.Enqueue(items[(int)tag - 1].Run);
				}
			}
			catch (Exception)
			{
			}
		}

		[AOT.MonoPInvokeCallback(typeof(ValidateCallback))]
		private static byte OnValidate(IntPtr self, IntPtr selector, IntPtr item)
		{
			try
			{
				long tag = SendLong(item, Sel("tag"));
				if (tag >= 1 && tag <= items.Count)
				{
					Func<bool> enabled = items[(int)tag - 1].Enabled;
					return (byte)(enabled == null || enabled() ? 1 : 0);
				}
			}
			catch (Exception)
			{
			}
			return 1;
		}

		/// <summary>Runs what was chosen from the menus since the last frame.</summary>
		public static void RunChosen()
		{
			while (true)
			{
				Action run;
				lock (chosen)
				{
					if (chosen.Count == 0) return;
					run = chosen.Dequeue();
				}
				try
				{
					run();
				}
				catch (Exception e)
				{
					Debug.LogException(e);
				}
			}
		}

		// ---- waking the frame loop (see ReSekaiStallLog) ---------------------------------------------------------------

		private static readonly ActionCallback onWake = OnWake;

		/// <summary>What <see cref="OnMainThread"/> runs; set by ReSekaiStallLog.</summary>
		public static Action Wake;

		[AOT.MonoPInvokeCallback(typeof(ActionCallback))]
		private static void OnWake(IntPtr self, IntPtr selector, IntPtr sender)
		{
			try
			{
				Wake?.Invoke();
			}
			catch (Exception e)
			{
				Debug.LogException(e);
			}
		}

		private static IntPtr wakeTarget;

		private static readonly ActionCallback onNotice = OnNotice;

		/// <summary>Called on the main thread with the name of an AppKit notice about the app's or a window's visibility or activity.</summary>
		public static Action<string> Notice;

		[AOT.MonoPInvokeCallback(typeof(ActionCallback))]
		private static void OnNotice(IntPtr self, IntPtr selector, IntPtr notification)
		{
			try
			{
				IntPtr name = notification != IntPtr.Zero ? Send(notification, Sel("name")) : IntPtr.Zero;
				IntPtr utf8 = name != IntPtr.Zero ? Send(name, Sel("UTF8String")) : IntPtr.Zero;
				Notice?.Invoke(utf8 != IntPtr.Zero ? Marshal.PtrToStringAnsi(utf8) : "?");
			}
			catch (Exception e)
			{
				Debug.LogException(e);
			}
		}

		/// <summary>Call once on the main thread: makes <see cref="OnMainThread"/> usable from other threads.</summary>
		public static void PrepareWake()
		{
			if (!Active || wakeTarget != IntPtr.Zero) return;
			wakeTarget = Target();
			// What AppKit tells the app about being seen and being active; Unity's player listens to some of these too.
			IntPtr center = Send(objc_getClass("NSNotificationCenter"), Sel("defaultCenter"));
			foreach (string name in new[]
			{
				"NSWindowDidChangeOcclusionStateNotification", "NSApplicationDidChangeOcclusionStateNotification",
				"NSApplicationDidResignActiveNotification", "NSApplicationDidBecomeActiveNotification",
				"NSApplicationDidHideNotification", "NSApplicationDidUnhideNotification",
				"NSWindowDidResignKeyNotification", "NSWindowDidBecomeKeyNotification",
				"NSWindowDidMiniaturizeNotification", "NSWindowDidChangeScreenNotification",
				"NSApplicationDidChangeScreenParametersNotification",
			})
			{
				SendVoidPtr4(center, Sel("addObserver:selector:name:object:"), wakeTarget, Sel("resekaiNotice:"), Text(name), IntPtr.Zero);
			}
		}

		/// <summary>
		/// From any thread: runs <see cref="Wake"/> on the main thread through the run loop — it gets there also while
		/// Unity's own frame timer is not firing, as long as the main thread still takes events.
		/// </summary>
		public static void OnMainThread()
		{
			if (wakeTarget == IntPtr.Zero) return;
			SendPerform(wakeTarget, Sel("performSelectorOnMainThread:withObject:waitUntilDone:"), Sel("resekaiWake:"), IntPtr.Zero, 0);
		}

		/// <summary>Main thread: the app's and its window's state as AppKit sees it (for the log).</summary>
		public static string WindowState()
		{
			if (!Active) return "";
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			IntPtr window = Send(app, Sel("mainWindow"));
			if (window == IntPtr.Zero) window = Send(app, Sel("keyWindow"));
			if (window == IntPtr.Zero)
			{
				// Neither while the app is not active: take its first window.
				IntPtr windows = Send(app, Sel("windows"));
				if (windows != IntPtr.Zero && SendLong(windows, Sel("count")) > 0) window = Send(windows, Sel("firstObject"));
			}
			var s = new StringBuilder();
			s.Append("app active ").Append(SendLong(app, Sel("isActive")) & 1).Append(" hidden ").Append(SendLong(app, Sel("isHidden")) & 1);
			if (window == IntPtr.Zero) return s.Append(", no main window").ToString();
			return s.Append(", window visible ").Append(SendLong(window, Sel("isVisible")) & 1)
				.Append(" occlusion ").Append(SendLong(window, Sel("occlusionState")))
				.Append(" (2 = visible) key ").Append(SendLong(window, Sel("isKeyWindow")) & 1)
				.Append(" on active space ").Append(SendLong(window, Sel("isOnActiveSpace")) & 1)
				.Append(" miniaturized ").Append(SendLong(window, Sel("isMiniaturized")) & 1).ToString();
		}

		/// <summary>
		/// Main thread: whether the user can see the app right now — it is the active app, not hidden, and its window is
		/// visible to the window server, on the active space and not in the Dock.
		/// </summary>
		public static bool Showing()
		{
			if (!Active) return false;
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			if ((SendLong(app, Sel("isActive")) & 1) == 0 || (SendLong(app, Sel("isHidden")) & 1) != 0) return false;
			IntPtr window = Send(app, Sel("mainWindow"));
			if (window == IntPtr.Zero) window = Send(app, Sel("keyWindow"));
			if (window == IntPtr.Zero) return false;
			return (SendLong(window, Sel("occlusionState")) & 2) != 0 && (SendLong(window, Sel("isOnActiveSpace")) & 1) != 0
				&& (SendLong(window, Sel("isMiniaturized")) & 1) == 0;
		}

		/// <summary>
		/// Main thread: tells the app's observers (Unity's player among them) that the app became active, which is what they
		/// hear when the user switches back to it. A notice only: the focus is NOT touched. (A version of 2026-12-13 also
		/// gave the focus away and took it back when the notice did not help; it did that over and over while the window was
		/// on another space and made the whole desktop unusable. Never take or give the focus from code here.)
		/// </summary>
		public static void PostBecameActive()
		{
			if (!Active) return;
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			IntPtr center = Send(objc_getClass("NSNotificationCenter"), Sel("defaultCenter"));
			SendPtr2(center, Sel("postNotificationName:object:"), Text("NSApplicationDidBecomeActiveNotification"), app);
		}

		private static IntPtr Target()
		{
			if (target != IntPtr.Zero) return target;
			IntPtr cls = objc_allocateClassPair(objc_getClass("NSObject"), "ReSekaiMenuTarget", IntPtr.Zero);
			if (cls == IntPtr.Zero) throw new InvalidOperationException("ReSekaiMenuTarget exists");
			class_addMethod(cls, Sel("resekaiMenu:"), Marshal.GetFunctionPointerForDelegate(onAction), "v@:@");
			class_addMethod(cls, Sel("validateMenuItem:"), Marshal.GetFunctionPointerForDelegate(onValidate), "c@:@");
			class_addMethod(cls, Sel("resekaiWake:"), Marshal.GetFunctionPointerForDelegate(onWake), "v@:@");
			class_addMethod(cls, Sel("resekaiNotice:"), Marshal.GetFunctionPointerForDelegate(onNotice), "v@:@");
			objc_registerClassPair(cls);
			target = Send(Send(cls, Sel("alloc")), Sel("init"));
			return target;
		}

		private static IntPtr Text(string text)
		{
			byte[] utf8 = Encoding.UTF8.GetBytes(text + "\0");
			return SendBytes(objc_getClass("NSString"), Sel("stringWithUTF8String:"), utf8);
		}

		/// <summary>
		/// Adds a menu to the menu bar, before the Window menu (so after the app's own menu and menus added earlier).
		/// Returns the number of commands added; 0 where there is no menu bar.
		/// </summary>
		public static int AddMenu(string title, IList<Item> commands)
		{
			if (!Active) return 0;
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			IntPtr bar = app != IntPtr.Zero ? Send(app, Sel("mainMenu")) : IntPtr.Zero;
			if (bar == IntPtr.Zero) return 0;
			IntPtr menu = SendPtr(Send(objc_getClass("NSMenu"), Sel("alloc")), Sel("initWithTitle:"), Text(title));
			int added = 0;
			foreach (Item command in commands)
			{
				IntPtr item;
				if (command.Title == null)
				{
					item = Send(objc_getClass("NSMenuItem"), Sel("separatorItem"));
				}
				else
				{
					items.Add(command);
					item = SendPtr3(Send(objc_getClass("NSMenuItem"), Sel("alloc")), Sel("initWithTitle:action:keyEquivalent:"),
						Text(command.Title), Sel("resekaiMenu:"), Text(command.Key ?? string.Empty));
					SendVoidPtr(item, Sel("setTarget:"), Target());
					SendVoidLong(item, Sel("setTag:"), items.Count);
					// NSEventModifierFlagCommand = 1 << 20, Control = 1 << 18.
					if (command.Key != null) SendVoidLong(item, Sel("setKeyEquivalentModifierMask:"), (1L << 20) | (command.Control ? 1L << 18 : 0L));
					added++;
				}
				SendVoidPtr(menu, Sel("addItem:"), item);
			}
			IntPtr holder = SendPtr3(Send(objc_getClass("NSMenuItem"), Sel("alloc")), Sel("initWithTitle:action:keyEquivalent:"),
				Text(title), IntPtr.Zero, Text(string.Empty));
			SendVoidPtr(holder, Sel("setSubmenu:"), menu);
			long count = SendLong(bar, Sel("numberOfItems"));
			// Unity's bar is: the app's menu, Window. Ours go between them.
			SendVoidPtrLong(bar, Sel("insertItem:atIndex:"), holder, Math.Max(1L, count - 1L));
			return added;
		}

		/// <summary>The titles of the menu bar's menus with the number of entries in each (for checking).</summary>
		public static string DescribeMenus()
		{
			if (!Active) return "not macOS";
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			IntPtr bar = app != IntPtr.Zero ? Send(app, Sel("mainMenu")) : IntPtr.Zero;
			if (bar == IntPtr.Zero) return "no menu bar";
			var text = new StringBuilder();
			long count = SendLong(bar, Sel("numberOfItems"));
			for (long i = 0; i < count; i++)
			{
				IntPtr item = SendPtrFromLong(bar, Sel("itemAtIndex:"), i);
				IntPtr sub = Send(item, Sel("submenu"));
				IntPtr title = Send(sub != IntPtr.Zero ? sub : item, Sel("title"));
				text.Append(Marshal.PtrToStringUTF8(Send(title, Sel("UTF8String"))));
				if (sub == IntPtr.Zero)
				{
					text.Append(' ');
					continue;
				}
				long entries = SendLong(sub, Sel("numberOfItems"));
				text.Append('(').Append(entries).Append(':');
				for (long j = 0; j < entries; j++)
				{
					IntPtr entry = SendPtrFromLong(sub, Sel("itemAtIndex:"), j);
					string name = Marshal.PtrToStringUTF8(Send(Send(entry, Sel("title")), Sel("UTF8String")));
					string key = Marshal.PtrToStringUTF8(Send(Send(entry, Sel("keyEquivalent")), Sel("UTF8String")));
					text.Append(j > 0 ? "," : string.Empty).Append(string.IsNullOrEmpty(name) ? "-" : name);
					if (!string.IsNullOrEmpty(key)) text.Append('[').Append(key).Append(']');
				}
				text.Append(") ");
			}
			return text.ToString().Trim() + $" | commands {items.Count}";
		}

		/// <summary>Chooses a command of ours as the menu would (for checking): its number in the order added, from 1.</summary>
		public static string Choose(int number)
		{
			if (number < 1 || number > items.Count) return "no such command";
			Item item = items[number - 1];
			if (item.Enabled != null && !item.Enabled()) return item.Title + ": off";
			item.Run?.Invoke();
			return item.Title + ": done";
		}

		/// <summary>
		/// Chooses an entry the way a click does (for checking): menu and entry by position in the menu bar, from 0. The
		/// command runs in the next Update.
		/// </summary>
		public static string ChooseInBar(int menu, int entry)
		{
			if (!Active) return "not macOS";
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			IntPtr bar = app != IntPtr.Zero ? Send(app, Sel("mainMenu")) : IntPtr.Zero;
			if (bar == IntPtr.Zero || menu < 0 || menu >= SendLong(bar, Sel("numberOfItems"))) return "no such menu";
			IntPtr sub = Send(SendPtrFromLong(bar, Sel("itemAtIndex:"), menu), Sel("submenu"));
			if (sub == IntPtr.Zero || entry < 0 || entry >= SendLong(sub, Sel("numberOfItems"))) return "no such entry";
			IntPtr title = Send(SendPtrFromLong(sub, Sel("itemAtIndex:"), entry), Sel("title"));
			SendVoidLong(sub, Sel("performActionForItemAtIndex:"), entry);
			return Marshal.PtrToStringUTF8(Send(title, Sel("UTF8String"))) + ": sent";
		}

		private static bool menusBuilt;

		/// <summary>The menus every app has. Safe to call again.</summary>
		public static void BuildMenus()
		{
			if (menusBuilt || !Active) return;
			menusBuilt = true;
			try
			{
				bool Panel() => ReSekaiLauncher.Shown != null && Time.frameCount - ReSekaiLauncher.ShownFrame <= 2;
				Item Page(string title, string key, int page) => new Item
				{
					Title = title, Key = key, Run = () => ReSekaiLauncher.Shown.Go(page), Enabled = Panel,
				};
				AddMenu("显示", new[]
				{
					new Item { Title = "放大界面", Key = "=", Run = () => ReSekaiGui.SizeIndex += 1, Enabled = () => ReSekaiGui.SizeIndex < ReSekaiGui.SizeNames.Length - 1 },
					new Item { Title = "缩小界面", Key = "-", Run = () => ReSekaiGui.SizeIndex -= 1, Enabled = () => ReSekaiGui.SizeIndex > 0 },
					new Item { Title = "默认大小", Key = "0", Run = () => ReSekaiGui.SizeIndex = 2 },
					new Item(),
					new Item { Title = "浅色界面", Run = () => ReSekaiGui.ThemeIndex = ReSekaiGui.ThemeLight, Enabled = () => ReSekaiGui.ThemeIndex != ReSekaiGui.ThemeLight },
					new Item { Title = "深色界面", Run = () => ReSekaiGui.ThemeIndex = ReSekaiGui.ThemeDark, Enabled = () => ReSekaiGui.ThemeIndex != ReSekaiGui.ThemeDark },
					new Item { Title = "界面颜色跟随系统", Run = () => ReSekaiGui.ThemeIndex = ReSekaiGui.ThemeSystem, Enabled = () => ReSekaiGui.ThemeIndex != ReSekaiGui.ThemeSystem },
					// Full screen is Unity's own Window > Fullscreen (⌘F).
				});
				AddMenu("前往", new[]
				{
					Page("主页", "1", 0),
					Page("设置", ",", 1),
					Page("关于", "3", 2),
					new Item(),
					new Item { Title = "重新同步", Key = "r", Run = () => ReSekaiLauncher.Shown.Resync(), Enabled = () => Panel() && !ReSekaiLauncher.Shown.Busy },
				});
			}
			catch (Exception e)
			{
				Debug.LogWarning("[ReSekaiMac] menus: " + e.Message);
			}
		}

		// ------------------------------------------------------------------ start

		private sealed class Pump : MonoBehaviour
		{
			private void Update() => RunChosen();
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Boot()
		{
			if (!Active || Application.isBatchMode) return;
			FirstWindow();
			var holder = new GameObject("ReSekaiMac");
			UnityEngine.Object.DontDestroyOnLoad(holder);
			holder.AddComponent<Pump>();
			BuildMenus();
		}

		// ------------------------------------------------------------------ appearance

		/// <summary>
		/// The system's appearance is dark (System Settings → Appearance; with 自动 it follows the time of day): the name of
		/// the app's effective appearance, NSAppearanceNameDarkAqua or one of its high-contrast and vibrant kin.
		/// </summary>
		public static bool DarkAppearance()
		{
			if (!Active) return false;
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			if (app == IntPtr.Zero || (SendPtr(app, Sel("respondsToSelector:"), Sel("effectiveAppearance")).ToInt64() & 0xFF) == 0) return false;
			IntPtr appearance = Send(app, Sel("effectiveAppearance"));
			IntPtr name = appearance != IntPtr.Zero ? Send(appearance, Sel("name")) : IntPtr.Zero;
			IntPtr utf8 = name != IntPtr.Zero ? Send(name, Sel("UTF8String")) : IntPtr.Zero;
			string text = utf8 != IntPtr.Zero ? Marshal.PtrToStringAnsi(utf8) : null;
			return text != null && text.IndexOf("Dark", StringComparison.Ordinal) >= 0;
		}

		// ------------------------------------------------------------------ file panels

		/// <summary>
		/// The system's open panel: one file with one of these extensions (without the dot; none = any file). Null when
		/// cancelled. Modal, like the dialogs on Windows: call it on the main thread, the app waits until it closes. It opens
		/// where the user last was (macOS remembers that for every app).
		/// </summary>
		public static string OpenFile(string message, params string[] extensions) =>
			FilePanel("NSOpenPanel", "openPanel", message, "选择", extensions, null);

		/// <summary>The system's save panel: the path to write to (it asks before replacing a file), or null when cancelled.</summary>
		public static string SaveFile(string message, string fileName, string extension) =>
			FilePanel("NSSavePanel", "savePanel", message, "保存", new[] { extension }, fileName);

		private static string FilePanel(string cls, string create, string message, string button, string[] extensions, string fileName)
		{
			if (!Active) return null;
			IntPtr panel = Send(objc_getClass(cls), Sel(create));
			if (panel == IntPtr.Zero) return null;
			IntPtr app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
			IntPtr window = Send(app, Sel("keyWindow"));
			SendVoidPtr(panel, Sel("setMessage:"), Text(message)); // an open panel has no title bar to show a title in
			SendVoidPtr(panel, Sel("setPrompt:"), Text(button));
			if (extensions.Length > 0)
			{
				IntPtr types = Send(objc_getClass("NSMutableArray"), Sel("array"));
				foreach (string extension in extensions) SendVoidPtr(types, Sel("addObject:"), Text(extension));
				SendVoidPtr(panel, Sel("setAllowedFileTypes:"), types);
			}
			if (fileName != null) SendVoidPtr(panel, Sel("setNameFieldStringValue:"), Text(fileName));
			const long ok = 1; // NSModalResponseOK
			bool chosen = SendLong(panel, Sel("runModal")) == ok;
			IntPtr url = chosen ? Send(panel, Sel("URL")) : IntPtr.Zero;
			IntPtr path = url != IntPtr.Zero ? Send(url, Sel("path")) : IntPtr.Zero;
			string result = path != IntPtr.Zero ? Marshal.PtrToStringUTF8(Send(path, Sel("UTF8String"))) : null;
			// The keys go back to the window that had them.
			if (window != IntPtr.Zero) SendVoidPtr(window, Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
			return result;
		}

		// ------------------------------------------------------------------ Objective-C runtime

		private const string ObjC = "/usr/lib/libobjc.A.dylib";

		private static IntPtr Sel(string name) => sel_registerName(name);

		[DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
		[DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
		[DllImport(ObjC)] private static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, IntPtr extraBytes);
		[DllImport(ObjC)] private static extern void objc_registerClassPair(IntPtr cls);
		[DllImport(ObjC)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool class_addMethod(IntPtr cls, IntPtr name, IntPtr imp, string types);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern double SendDouble(IntPtr receiver, IntPtr selector);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern long SendLong(IntPtr receiver, IntPtr selector);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendPtr(IntPtr receiver, IntPtr selector, IntPtr a);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendPtr2(IntPtr receiver, IntPtr selector, IntPtr a, IntPtr b);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendVoidPtr4(IntPtr receiver, IntPtr selector, IntPtr a, IntPtr b, IntPtr c, IntPtr d);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendPerform(IntPtr receiver, IntPtr selector, IntPtr method, IntPtr argument, byte wait);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendPtrFromLong(IntPtr receiver, IntPtr selector, long a);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendBytes(IntPtr receiver, IntPtr selector, byte[] a);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendPtr3(IntPtr receiver, IntPtr selector, IntPtr a, IntPtr b, IntPtr c);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendVoidPtr(IntPtr receiver, IntPtr selector, IntPtr a);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendVoidLong(IntPtr receiver, IntPtr selector, long a);
		[DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SendVoidPtrLong(IntPtr receiver, IntPtr selector, IntPtr a, long b);
	}
}
