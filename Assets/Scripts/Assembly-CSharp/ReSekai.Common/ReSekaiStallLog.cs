using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using Debug = UnityEngine.Debug;

namespace ReSekai
{
	/// <summary>
	/// A record for freezes that leave nothing in the log (reported on macOS: the costume screen stood still until the
	/// window lost and regained the focus). Two things are written to the player log, in every desktop player:
	/// - when no frame has finished for <see cref="StallSeconds"/> (noticed by a watching thread while it lasts, and by the
	///   next frame with the full length), so a stall of the main thread is told from a screen that still draws;
	/// - at every change of focus, what the parts that can hold a screen up are doing: the 3D preview's state, the asset
	///   download in flight, who holds the touch control, the mouse buttons. The game's classes are read by name, so the
	///   file is the same in every ReSekai app, whichever of them it has.
	/// On macOS it also wakes the frame loop: the freeze reported there (2026-12-13) was Unity's frame timer no longer
	/// firing while the main thread sat idle in the run loop, taking events, until the app was switched away from and
	/// back. When the watching thread sees no frame in the focused app, it has the main thread post the "became active"
	/// notice Unity's player listens to (seen to restart the loop at once) — only while the user can see the app
	/// (ReSekaiMac.Showing), at most three times in one stall, and never by touching the focus.
	/// </summary>
	public sealed class ReSekaiStallLog : MonoBehaviour
	{
		private const double StallSeconds = 2.0;

		private static long lastFrameTicks;
		private static int frames;
		private static volatile bool focused = true, alive;
		private static int reported;

		/// <summary>Wakes asked for in the stall that is running (0 = none), and how many of them the main thread has seen.</summary>
		private static int wakeAsked, wakeSeen;

		/// <summary>When the watching thread last asked the main thread (Stopwatch ticks): tells an idle main thread from a busy one.</summary>
		private static long wakeAskedTicks;

		/// <summary>The stall that is running was already written down as "not showing".</summary>
		private static bool hiddenNoted;

		/// <summary>RESEKAI_WAKE_TEST=1 (tests only): the wake is done once, 8 s after the start, with frames running.</summary>
		private static bool wakeTest;
		private float wakeTestAt = -1f;

		/// <summary>When the last frames ended (seconds since start-up), newest last: the pace just before a change of focus.</summary>
		private readonly float[] ends = new float[1024];
		private int endCount;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Boot()
		{
			if (Application.isEditor || Application.isMobilePlatform) return;
			var holder = new GameObject("ReSekaiStallLog");
			DontDestroyOnLoad(holder);
			holder.AddComponent<ReSekaiStallLog>();
		}

		private void Awake()
		{
			Interlocked.Exchange(ref lastFrameTicks, Stopwatch.GetTimestamp());
			alive = true;
			ReSekaiMac.PrepareWake();
			ReSekaiMac.Wake = WakeOnMainThread;
			ReSekaiMac.Notice = OnNotice;
			var watch = new Thread(Watch) { IsBackground = true, Name = "ReSekaiStallLog" };
			watch.Start();
		}

		private void OnDestroy() => alive = false;

		private static double Since(long ticks) => (Stopwatch.GetTimestamp() - ticks) / (double)Stopwatch.Frequency;

		private void Update()
		{
			double gap = Since(Interlocked.Read(ref lastFrameTicks));
			Interlocked.Exchange(ref lastFrameTicks, Stopwatch.GetTimestamp());
			frames++;
			ends[endCount++ % ends.Length] = Time.realtimeSinceStartup;
			if (wakeTestAt < 0f)
			{
				wakeTestAt = Environment.GetEnvironmentVariable("RESEKAI_WAKE_TEST") == "1" ? Time.realtimeSinceStartup + 8f : float.MaxValue;
			}
			else if (Time.realtimeSinceStartup >= wakeTestAt)
			{
				wakeTestAt = float.MaxValue;
				wakeTest = true;
				ReSekaiMac.OnMainThread();
			}
			Interlocked.Exchange(ref wakeAsked, 0);
			wakeSeen = 0;
			hiddenNoted = false;
			if (gap >= StallSeconds)
			{
				Interlocked.Exchange(ref reported, 0);
				Debug.Log($"[ReSekaiStall] frames again after {gap:0.0} s without one (frame {frames}). {State()}");
			}
		}

		/// <summary>Runs beside the main thread: says so once when the main thread has finished no frame for a while.</summary>
		private static void Watch()
		{
			while (alive)
			{
				Thread.Sleep(100);
				double gap = Since(Interlocked.Read(ref lastFrameTicks));
				if (gap >= StallSeconds && Interlocked.CompareExchange(ref reported, 1, 0) == 0)
				{
					Debug.Log($"[ReSekaiStall] no frame finished for {gap:0.0} s (after frame {frames}, window {(focused ? "focused" : "not focused")})");
				}
				// The focused app without frames: ask the main thread to wake the loop — after half a second, and again at
				// 2.5 s and 6 s if the stall is still there.
				int wanted = gap < WakeSeconds ? 0 : gap < 2.5 ? 1 : gap < 6.0 ? 2 : 3;
				if (focused && wanted > Volatile.Read(ref wakeAsked))
				{
					Volatile.Write(ref wakeAsked, wanted);
					Interlocked.Exchange(ref wakeAskedTicks, Stopwatch.GetTimestamp());
					ReSekaiMac.OnMainThread();
				}
			}
		}

		/// <summary>The stall is noticed this early for waking (frames of half a second happen while something loads; waking then is harmless).</summary>
		private const double WakeSeconds = 0.5;

		private static string lastNotice;
		private static int sameNotices;

		/// <summary>Main thread: an AppKit notice about visibility or activity, written down with the window's state.</summary>
		private static void OnNotice(string name)
		{
			// The same notice many times over (a window dragged between screens) is written once, then counted.
			if (name == lastNotice && ++sameNotices > 3) return;
			if (name != lastNotice) sameNotices = 0;
			lastNotice = name;
			Debug.Log($"[ReSekaiStall] {name.Replace("Notification", "")} at frame {frames}, {Since(Interlocked.Read(ref lastFrameTicks)):0.00} s after the last frame: {ReSekaiMac.WindowState()}");
		}

		/// <summary>On the main thread, asked for by the watching thread.</summary>
		private static void WakeOnMainThread()
		{
			double gap = Since(Interlocked.Read(ref lastFrameTicks));
			bool test = wakeTest;
			wakeTest = false;
			if (!test)
			{
				if (gap < WakeSeconds) return; // frames came back by themselves (the main thread had been busy, not idle)
				int asked = Volatile.Read(ref wakeAsked);
				if (asked <= wakeSeen) return; // several requests arrived together after a busy stretch: one is enough
				wakeSeen = asked;
				// The request comes through the run loop. An idle main thread (the freeze this is for) takes it at once; one
				// that was busy — a long frame, a blocked call — takes it late, and then there is no stopped loop to wake.
				double waited = Since(Interlocked.Read(ref wakeAskedTicks));
				if (waited > 0.3)
				{
					Debug.Log($"[ReSekaiStall] no frame for {gap:0.0} s with the main thread busy (it took the request after {waited:0.0} s) — left alone");
					return;
				}
				if (!ReSekaiMac.Showing())
				{
					// On another space, covered, hidden or not the active app: Unity does not draw then, and that is not the
					// freeze this is for. Written down once; nothing is done.
					if (!hiddenNoted) Debug.Log($"[ReSekaiStall] no frame for {gap:0.0} s, but the app is not showing — left alone: {ReSekaiMac.WindowState()}");
					hiddenNoted = true;
					return;
				}
			}
			Debug.Log($"[ReSekaiStall] waking the frame loop {gap:0.0} s after the last frame (attempt {wakeSeen}): {ReSekaiMac.WindowState()}");
			ReSekaiMac.PostBecameActive();
		}

		private void OnApplicationFocus(bool focus)
		{
			focused = focus;
			Debug.Log($"[ReSekaiStall] focus {(focus ? "gained" : "lost")} at frame {frames}, {Since(Interlocked.Read(ref lastFrameTicks)):0.00} s after the last frame; {Pace()}. {State()}");
		}

		/// <summary>Frames in the last five seconds and the longest wait between two of them, with the frame rate asked for.</summary>
		private string Pace()
		{
			float now = Time.realtimeSinceStartup, longest = 0f, previous = now;
			int n = 0;
			for (int i = endCount - 1; i >= 0 && i > endCount - ends.Length; i--)
			{
				float t = ends[i % ends.Length];
				if (now - t > 5f) break;
				longest = Mathf.Max(longest, previous - t);
				previous = t;
				n++;
			}
			return $"last 5 s: {n} frames, longest wait {longest * 1000f:0} ms, target {Application.targetFrameRate} fps, vsync {QualitySettings.vSyncCount}, display {ReSekaiMac.RefreshRate():0.#} Hz";
		}

		private static Type Find(string name)
		{
			foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
			{
				Type t = a.GetType(name);
				if (t != null) return t;
			}
			return null;
		}

		private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

		private static object Read(object o, string member)
		{
			if (o == null) return null;
			for (Type t = o.GetType(); t != null; t = t.BaseType)
			{
				FieldInfo f = t.GetField(member, Any | BindingFlags.DeclaredOnly);
				if (f != null) return f.GetValue(o);
				PropertyInfo p = t.GetProperty(member, Any | BindingFlags.DeclaredOnly);
				if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o);
			}
			return null;
		}

		private static string State()
		{
			var s = new StringBuilder();
			try
			{
				s.Append("mouse ").Append(Input.GetMouseButton(0) ? "L" : "-").Append(Input.GetMouseButton(1) ? "R" : "-").Append(" touches ").Append(Input.touchCount);
				EventSystem es = EventSystem.current;
				if (es != null)
				{
					s.Append("; ui focused ").Append(es.isFocused).Append(" selected ").Append(es.currentSelectedGameObject != null ? es.currentSelectedGameObject.name : "none");
				}
			}
			catch (Exception e) { s.Append("; input: ").Append(e.GetType().Name); }
			try
			{
				Type viewer = Find("Sekai.UIParts3DCharacterViewer");
				if (viewer != null)
				{
					foreach (UnityEngine.Object v in FindObjectsOfType(viewer))
					{
						s.Append("; preview ").Append(Read(v, "status")).Append(" waiting ").Append((Read(v, "reserveModelBuildDatas") as ICollection)?.Count ?? 0);
					}
				}
			}
			catch (Exception e) { s.Append("; preview: ").Append(e.GetType().Name); }
			try
			{
				Type assets = Find("Sekai.AssetManager");
				UnityEngine.Object m = assets != null ? FindObjectOfType(assets) : null;
				if (m != null)
				{
					object now = Read(m, "currentDownloadElement");
					s.Append("; downloads ").Append((Read(m, "downloadQueue") as ICollection)?.Count ?? 0).Append(" queued, running ").Append(Read(m, "downloadCoroutune") != null)
						.Append(", current ").Append(now != null ? Read(now, "BundleName") + " " + Read(now, "LoadStatus") : "none")
						.Append(", indicator ").Append(Read(m, "indicator") as UnityEngine.Object != null);
				}
			}
			catch (Exception e) { s.Append("; downloads: ").Append(e.GetType().Name); }
			try
			{
				Type input = Find("Sekai.InputManager");
				UnityEngine.Object m = input != null ? FindObjectOfType(input) : null;
				if (m != null)
				{
					var held = Read(m, "ControlPointerIdDict") as IDictionary;
					s.Append("; touch control held by ").Append(held?.Count ?? 0);
					if (held != null)
					{
						foreach (object k in held.Keys) s.Append(' ').Append(k as UnityEngine.Object != null ? ((UnityEngine.Object)k).name : "(gone)");
					}
					var selectable = Read(m, "controlSelectable") as UnityEngine.Object;
					if (selectable != null) s.Append(", control selectable ").Append(selectable.name);
				}
			}
			catch (Exception e) { s.Append("; touch control: ").Append(e.GetType().Name); }
			return s.ToString();
		}
	}
}
