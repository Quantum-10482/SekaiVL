using System.Collections.Generic;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// Moving through the interface without a pointer (a gamepad's D-pad and stick, the keyboard's arrows and Return). Every
	/// control of this kit that can be pressed takes part (all go through Press: buttons, switches, segmented choices, chips,
	/// list rows), and sliders; text fields do not (typing would hold the pad). Feeders call <see cref="NavFeed"/> once a
	/// frame (the app's pad in Update; the start frame feeds the keyboard itself through ReSekaiInput.FeedNav; a second feeder
	/// in the same frame is merged); fed nothing, this does nothing and shows nothing. No Input System here.
	///
	/// A control is known by its hint and how many controls with that hint came before it in its OnGUI (Begin resets the
	/// count): the same control from frame to frame even when others appear above it, and a list row keeps its song while
	/// the list scrolls. Each repaint records where the controls are, in screen pixels (through scale, groups and scroll
	/// views); a move goes to the nearest control in that direction, confirm presses the focused control in the next layout
	/// pass, a focused slider takes left and right. The ring shows until the mouse moves. Inside a kit scroll view the view
	/// follows the focus, and a move past the last drawn row scrolls one row and then takes it (lists that draw only their
	/// visible rows); a GUILayout scroll view follows with <see cref="NavGroupBegin"/> and <see cref="NavKeepVisible"/>.
	///
	/// Confirm runs the control's action in the layout pass: an action that changes what is laid out above the control in
	/// the same GUILayout area makes that frame's repaint ask for different rects (an error in the log, one frame off).
	/// </summary>
	public static partial class ReSekaiGui
	{
		private struct NavItem
		{
			public int Key;
			public Rect Screen;
			public int Scroll;   // kit scroll view id, -1 outside one
			public int Group;    // NavGroupBegin id, 0 outside one
			public bool Slider;
			public bool Preferred;   // NavPrefer: where the ring goes when it has nowhere else (a dialog's cancel, the chosen row)
		}

		private static readonly List<NavItem> navNow = new List<NavItem>();
		private static readonly List<NavItem> navLast = new List<NavItem>();
		private static readonly Dictionary<int, int> navOccurrence = new Dictionary<int, int>();
		private static int navFedFrame = -100;
		private static int navInputFrame = -100;
		private static int navRolledFrame = -1;
		private static bool navHasFocus;
		private static int navFocus;
		private static Rect navFocusRect;
		private static int navConfirmKey;
		private static int navConfirmFrame = -1;
		private static int navSliderStep;
		private static int navSliderFrame = -1;
		private static int navSliderKey;
		private static float navSliderReturned = float.NaN;
		private static bool navSliderClamped;
		private static float navSliderBoost = 1f;
		private static Vector2Int navPendingMove;
		private static bool navPendingScrolled;
		private static int navRetryFrame;
		private static Vector3 navMouse;
		private static bool navWantShow;
		private static Vector2 navStartNear = new Vector2(float.NaN, float.NaN);
		private static bool navIgnoreMouse;   // tests (a pointer moving over the test window would hide the ring)
		private static int navGroup;
		private static Vector2 navGroupScroll;
		private static readonly Dictionary<int, Rect> navGroupViews = new Dictionary<int, Rect>();
		private static readonly Dictionary<int, float> navGroupUnits = new Dictionary<int, float>();
		private static readonly Dictionary<int, float> navScrollWant = new Dictionary<int, float>();
		private static readonly Dictionary<int, Rect> navScrollViews = new Dictionary<int, Rect>();
		private static readonly Dictionary<int, float> navScrollUnits = new Dictionary<int, float>();   // pixels per GUI unit
		private static int kitScrollId = -1;

		/// <summary>The app is feeding moves (this or the last frame).</summary>
		private static bool NavActive => Time.frameCount - navFedFrame <= 2;

		/// <summary>The ring is showing: moves came in, and the mouse has not moved since.</summary>
		public static bool NavShown { get; private set; }

		/// <summary>For tests: every control the last frame offered (screen pixels), or null while the ring is hidden.</summary>
		public static string NavDump
		{
			get
			{
				if (!NavShown) return null;
				var b = new System.Text.StringBuilder();
				foreach (NavItem i in navLast) b.Append($"{i.Screen.x:0},{i.Screen.y:0},{i.Screen.width:0}x{i.Screen.height:0}{(i.Key == navFocus ? "*" : "")} ");
				return b.ToString().TrimEnd();
			}
		}

		/// <summary>For tests and the remote status: where the focused control is (screen pixels), or null.</summary>
		public static string NavFocusInfo => NavShown && navHasFocus
			? $"{navFocusRect.x:0},{navFocusRect.y:0} {navFocusRect.width:0}x{navFocusRect.height:0} of {navLast.Count}"
			: null;

		/// <summary>
		/// Once a frame, in Update, from whatever moves through the interface: dx, dy one step (-1, 0, 1; y down), confirm
		/// presses the focused control. A frame without a call leaves the interface to the mouse.
		/// </summary>
		public static void NavFeed(int dx, int dy, bool confirm)
		{
			// Several feeders may call in one frame (the app's pad and the kit's keyboard, ReSekaiInput.FeedNav): the first
			// one with a move or confirm counts, the others only keep the ring alive.
			bool input = dx != 0 || dy != 0 || confirm;
			if (navFedFrame == Time.frameCount && (!input || navInputFrame == Time.frameCount)) return;
			if (input) navInputFrame = Time.frameCount;
			RollNav();
			navFedFrame = Time.frameCount;
			Vector3 mouse = Input.mousePosition;
			if (!navIgnoreMouse && (mouse - navMouse).sqrMagnitude > 4f) NavShown = false;
			navMouse = mouse;
			if (navWantShow)
			{
				// Asked to show (NavStart): as soon as there is something to focus, the first control drawn.
				if (ResolveFocus())
				{
					navWantShow = false;
					NavShown = true;
				}
				return;
			}
			if (!NavShown)
			{
				// The first push only shows where the focus is; nothing drawn yet (the very first frames of a pad), as soon
				// as there is.
				if (dx != 0 || dy != 0 || confirm)
				{
					if (ResolveFocus()) NavShown = true;
					else navWantShow = true;
				}
				return;
			}
			if (!ResolveFocus()) return;
			if (dx != 0 || dy != 0)
			{
				NavItem f = Current();
				if (f.Slider && dx != 0 && dy == 0)
				{
					navSliderStep = dx;
					navSliderFrame = Time.frameCount;
					navSliderKey = navFocus;
				}
				else
				{
					navSliderReturned = float.NaN;   // a new slider starts its steps afresh
					navPendingMove = new Vector2Int(dx, dy);
					navPendingScrolled = false;
					navRetryFrame = 0;
				}
			}
			if (navPendingMove != Vector2Int.zero && Time.frameCount >= navRetryFrame) StepFocus();
			if (confirm && !Current().Slider)
			{
				navConfirmKey = navFocus;
				navConfirmFrame = Time.frameCount;
			}
		}

		/// <summary>
		/// Shows the ring from the next frame on (entering the interface with a pad), on the control nearest to
		/// <paramref name="near"/> (screen fractions, 0,0 top left), or the first one drawn.
		/// </summary>
		public static void NavStart(Vector2? near = null)
		{
			navHasFocus = false;
			navWantShow = true;
			navPendingMove = Vector2Int.zero;
			navStartNear = near ?? new Vector2(float.NaN, float.NaN);
		}

		/// <summary>Leaves the interface to the mouse: no ring, no focus.</summary>
		public static void NavClear()
		{
			NavShown = false;
			navHasFocus = false;
			navWantShow = false;
			navPendingMove = Vector2Int.zero;
		}

		/// <summary>
		/// Controls drawn from here to <see cref="NavGroupEnd"/> belong to the GUILayout scroll view of that id (any but 0),
		/// scrolled by <paramref name="scroll"/>: call right after its BeginScrollView. Its view must have been given to
		/// <see cref="NavKeepVisible"/> before it this frame.
		/// </summary>
		public static void NavGroupBegin(int id, Vector2 scroll)
		{
			navGroup = id;
			navGroupScroll = scroll;
		}

		public static void NavGroupEnd() => navGroup = 0;

		/// <summary>
		/// For a GUILayout scroll view (call just before it, with its view in this OnGUI's GUI coordinates and the id its
		/// content is drawn under): scrolls so a focused control of that view shows.
		/// </summary>
		public static void NavKeepVisible(ref Vector2 scroll, Rect view, int group)
		{
			if (!NavActive) return;
			Vector2 a = GUIUtility.GUIToScreenPoint(view.min), b = GUIUtility.GUIToScreenPoint(view.max);
			Rect screen = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
			float unit = screen.height / Mathf.Max(1f, view.height);   // pixels per GUI unit
			navGroupViews[group] = screen;
			navGroupUnits[group] = unit;
			if (!NavShown || !navHasFocus || Event.current.type != EventType.Layout || Current().Group != group) return;
			Rect f = navFocusRect;
			float margin = 16f * unit;
			if (f.yMin < screen.yMin + margin) scroll.y -= (screen.yMin + margin - f.yMin) / unit;
			else if (f.yMax > screen.yMax - margin) scroll.y += (f.yMax - (screen.yMax - margin)) / unit;
			if (scroll.y < 0f) scroll.y = 0f;
		}

		/// <summary>
		/// After drawing a control: where the ring goes when it has no place (first shown, or its control is gone), such as
		/// a dialog's cancel button or the row that is selected. Repaint only, like registering.
		/// </summary>
		public static void NavPrefer()
		{
			if (!NavActive || Event.current.type != EventType.Repaint || navNow.Count == 0) return;
			NavItem last = navNow[navNow.Count - 1];
			last.Preferred = true;
			navNow[navNow.Count - 1] = last;
		}

		/// <summary>
		/// A panel drawn over what came before it (call when drawing the panel, with its rect at the top level of OnGUI):
		/// controls already drawn underneath cannot take the ring.
		/// </summary>
		public static void NavCover(Rect panel)
		{
			if (!NavActive || Event.current.type != EventType.Repaint) return;
			Vector2 a = GUIUtility.GUIToScreenPoint(panel.min), b = GUIUtility.GUIToScreenPoint(panel.max);
			Rect cover = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
			navNow.RemoveAll(i => cover.Contains(i.Screen.center));
		}

		/// <summary>From Begin: the counts that tell controls with the same hint apart start again for each OnGUI.</summary>
		private static void NavBeginPass() => navOccurrence.Clear();

		/// <summary>The control's key: its hint and how many controls with that hint came before it in this OnGUI.</summary>
		private static int NavKey(int hint)
		{
			navOccurrence.TryGetValue(hint, out int n);
			navOccurrence[hint] = n + 1;
			return unchecked(hint * 397 + n * 7919 + 1);
		}

		/// <summary>From Press, every pass: registers in repaint; true once for the confirmed control, in layout.</summary>
		private static bool NavControl(int hint, Rect r) => NavControl(hint, r, false, out _);

		private static bool NavControl(int hint, Rect r, bool slider, out int key)
		{
			key = 0;
			LastControlFocused = false;
			LastControlConfirmed = false;
			if (!NavActive) return false;
			key = NavKey(hint);
			EventType type = Event.current.type;
			if (type == EventType.Repaint)
			{
				RollNav();
				if (!GUI.enabled) return false;
				if (kitScrollId >= 0 && scrollDepth > 0 && !scrollVisible.Overlaps(r)) return false;   // rows scrolled out of a kit view
				var item = new NavItem { Key = key, Screen = ToScreen(r), Scroll = scrollDepth > 0 ? kitScrollId : -1, Group = navGroup, Slider = slider };
				navNow.Add(item);
				if (navHasFocus && key == navFocus)
				{
					navFocusRect = item.Screen;
					LastControlFocused = NavShown;
				}
				return false;
			}
			if (type == EventType.Layout && key == navConfirmKey && navConfirmFrame == Time.frameCount && GUI.enabled)
			{
				navConfirmKey = 0;
				LastControlConfirmed = true;
				return true;
			}
			return false;
		}

		/// <summary>
		/// The control drawn last holds the ring that shows (valid in the repaint pass, right after drawing it): for a tip
		/// shown without a pointer, or a list whose selection follows the ring.
		/// </summary>
		public static bool LastControlFocused { get; private set; }

		/// <summary>The control drawn last was pressed by the ring's confirm (Return, a pad's A) rather than by a pointer.</summary>
		public static bool LastControlConfirmed { get; private set; }

		/// <summary>Something feeds moves to the ring this frame or the last (a pad, the keyboard).</summary>
		public static bool NavFeeding => NavActive;

		/// <summary>
		/// A control's place on screen. Inside a scroll view from its view and offset (GUIToScreenPoint leaves the scroll
		/// offset out: a list scrolled far down put its rows thousands of pixels below the screen); elsewhere through the
		/// GUI's own groups and scale.
		/// </summary>
		private static Rect ToScreen(Rect r)
		{
			if (scrollDepth > 0 && kitScrollId >= 0 && navScrollViews.TryGetValue(kitScrollId, out Rect kv) && navScrollUnits.TryGetValue(kitScrollId, out float ku))
			{
				return new Rect(kv.x + (r.x - scrollVisible.x) * ku, kv.y + (r.y - scrollVisible.y) * ku, r.width * ku, r.height * ku);
			}
			if (navGroup != 0 && navGroupViews.TryGetValue(navGroup, out Rect gv) && navGroupUnits.TryGetValue(navGroup, out float gu))
			{
				return new Rect(gv.x + (r.x - navGroupScroll.x) * gu, gv.y + (r.y - navGroupScroll.y) * gu, r.width * gu, r.height * gu);
			}
			Vector2 a = GUIUtility.GUIToScreenPoint(r.min), b = GUIUtility.GUIToScreenPoint(r.max);
			return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
		}

		/// <summary>
		/// The focused slider's value after this frame's step (taken once, in the first pass). A step the caller snapped
		/// back (a slider rounded coarser than a twentieth: the value came back other than what was returned) doubles the
		/// next one, so a slider never sticks; a step stopped by the slider's end does not count as snapped back.
		/// </summary>
		private static float NavSlider(int key, float value, float min, float max)
		{
			if (!NavActive || navSliderFrame != Time.frameCount || !navHasFocus || key != navFocus || key != navSliderKey) return value;
			navSliderFrame = -1;
			bool snappedBack = !float.IsNaN(navSliderReturned) && !navSliderClamped && !Mathf.Approximately(value, navSliderReturned);
			navSliderBoost = snappedBack ? Mathf.Min(navSliderBoost * 2f, 10f) : 1f;
			float target = value + navSliderStep * navSliderBoost * (max - min) / 20f;
			navSliderClamped = target < min || target > max;
			navSliderReturned = Mathf.Clamp(target, min, max);
			return navSliderReturned;
		}

		/// <summary>Draws the ring; call at the top level of OnGUI after everything (DrawTooltip does).</summary>
		private static void DrawNavRing()
		{
			// Only while something feeds moves: a ring left showing when the feeding stopped (the list unloaded, a recording
			// started from the player's interface mode, the pad unplugged) must not stay frozen over what comes next.
			if (!NavActive || !NavShown || !navHasFocus || Event.current.type != EventType.Repaint) return;
			bool drawn = false;
			foreach (NavItem i in navNow) drawn |= i.Key == navFocus;
			if (!drawn) return;   // drawn by another OnGUI, or gone this frame
			Vector2 a = GUIUtility.ScreenToGUIPoint(navFocusRect.min), b = GUIUtility.ScreenToGUIPoint(navFocusRect.max);
			Rect r = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
			if (r.width < 2f || r.height < 2f) return;
			r = new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f);
			// Controls are pills: the ring follows them (a tall row keeps a moderate corner).
			float radius = Mathf.Min(26f, r.height * 0.5f);
			RoundOutline(r, radius, 2.5f, AccentFill);
			RoundOutline(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, r.height + 6f), radius + 3f, 3f, Accent(0.3f));
		}

		/// <summary>Once a frame: last frame's places become what moves are judged on.</summary>
		private static void RollNav()
		{
			if (navRolledFrame == Time.frameCount) return;
			navRolledFrame = Time.frameCount;
			navLast.Clear();
			navLast.AddRange(navNow);
			navNow.Clear();
		}

		private static NavItem Current()
		{
			foreach (NavItem i in navLast) if (i.Key == navFocus) return i;
			return new NavItem { Scroll = -1 };
		}

		/// <summary>Keeps a focus that is still drawn, else the control nearest to where it was, else the first one drawn.</summary>
		private static bool ResolveFocus()
		{
			if (navLast.Count == 0) return false;
			if (navHasFocus)
			{
				foreach (NavItem i in navLast)
				{
					if (i.Key == navFocus)
					{
						navFocusRect = i.Screen;
						return true;
					}
				}
				if (Preferred(out NavItem preferred))
				{
					navFocus = preferred.Key;
					navFocusRect = preferred.Screen;
					return true;
				}
				float best = float.MaxValue;
				NavItem pick = navLast[0];
				foreach (NavItem i in navLast)
				{
					float d = (i.Screen.center - navFocusRect.center).sqrMagnitude;
					if (d < best) { best = d; pick = i; }
				}
				navFocus = pick.Key;
				navFocusRect = pick.Screen;
				return true;
			}
			navHasFocus = true;
			NavItem first = navLast[0];
			if (float.IsNaN(navStartNear.x) && Preferred(out NavItem chosen)) first = chosen;
			if (!float.IsNaN(navStartNear.x))
			{
				Vector2 at = new Vector2(navStartNear.x * Screen.width, navStartNear.y * Screen.height);
				float best = float.MaxValue;
				foreach (NavItem i in navLast)
				{
					float d = (i.Screen.center - at).sqrMagnitude;
					if (d < best) { best = d; first = i; }
				}
				navStartNear = new Vector2(float.NaN, float.NaN);
			}
			navFocus = first.Key;
			navFocusRect = first.Screen;
			return true;
		}

		/// <summary>The last control marked with NavPrefer (the one drawn last: a dialog over the page).</summary>
		private static bool Preferred(out NavItem item)
		{
			for (int k = navLast.Count - 1; k >= 0; k--)
			{
				if (navLast[k].Preferred)
				{
					item = navLast[k];
					return true;
				}
			}
			item = default;
			return false;
		}

		/// <summary>
		/// Nearest control in the pending direction. None there inside a kit scroll view: the view scrolls one row and the
		/// move is tried once more two frames later, when the new row has been drawn, so one push moves one row.
		/// </summary>
		private static void StepFocus()
		{
			Vector2Int m = navPendingMove;
			Rect f = navFocusRect;
			float best = float.MaxValue;
			int found = -1;
			for (int k = 0; k < navLast.Count; k++)
			{
				NavItem i = navLast[k];
				if (i.Key == navFocus) continue;
				Rect c = i.Screen;
				float along, across;
				if (m.x != 0)
				{
					if (m.x > 0 ? c.center.x <= f.center.x + 1f : c.center.x >= f.center.x - 1f) continue;
					along = m.x > 0 ? c.xMin - f.xMax : f.xMin - c.xMax;
					across = Gap(f.yMin, f.yMax, c.yMin, c.yMax);
				}
				else
				{
					if (m.y > 0 ? c.center.y <= f.center.y + 1f : c.center.y >= f.center.y - 1f) continue;
					along = m.y > 0 ? c.yMin - f.yMax : f.yMin - c.yMax;
					across = Gap(f.xMin, f.xMax, c.xMin, c.xMax);
				}
				float score = Mathf.Max(0f, along) + across * 2.5f;
				if (score < best) { best = score; found = k; }
			}
			if (found >= 0)
			{
				navFocus = navLast[found].Key;
				navFocusRect = navLast[found].Screen;
				navPendingMove = Vector2Int.zero;
				ScrollFocusIntoView();
				return;
			}
			NavItem cur = Current();
			if (m.y != 0 && cur.Scroll >= 0 && !navPendingScrolled)
			{
				float unit = navScrollUnits.TryGetValue(cur.Scroll, out float u) ? u : 1f;
				navScrollWant[cur.Scroll] = (navScrollWant.TryGetValue(cur.Scroll, out float w) ? w : 0f) + m.y * Mathf.Max(24f, f.height / unit);
				navPendingScrolled = true;
				navRetryFrame = Time.frameCount + 2;
				return;
			}
			navPendingMove = Vector2Int.zero;
		}

		private static float Gap(float a0, float a1, float b0, float b1) => b1 < a0 ? a0 - b1 : b0 > a1 ? b0 - a1 : 0f;

		/// <summary>A focus in a kit scroll view, partly hidden: the view moves by what is missing (applied at its next BeginScroll).</summary>
		private static void ScrollFocusIntoView()
		{
			NavItem cur = Current();
			if (cur.Scroll < 0 || !navScrollViews.TryGetValue(cur.Scroll, out Rect view)) return;
			float unit = navScrollUnits.TryGetValue(cur.Scroll, out float u) ? u : 1f;
			float margin = 12f * unit;
			float delta = 0f;
			if (navFocusRect.yMin < view.yMin + margin) delta = navFocusRect.yMin - (view.yMin + margin);
			else if (navFocusRect.yMax > view.yMax - margin) delta = navFocusRect.yMax - (view.yMax - margin);
			if (delta != 0f) navScrollWant[cur.Scroll] = (navScrollWant.TryGetValue(cur.Scroll, out float w) ? w : 0f) + delta / unit;
		}

		/// <summary>From BeginScroll: applies what the focus asked for, and keeps the view's place for the next moves.</summary>
		private static void NavScrollBegin(int id, Rect view, ref Vector2 scroll)
		{
			kitScrollId = id;
			if (!NavActive) return;
			Vector2 a = GUIUtility.GUIToScreenPoint(view.min), b = GUIUtility.GUIToScreenPoint(view.max);
			navScrollViews[id] = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
			navScrollUnits[id] = Mathf.Max(0.01f, (b.y - a.y) / Mathf.Max(1f, view.height));
			if (Event.current.type == EventType.Layout && navScrollWant.TryGetValue(id, out float want) && want != 0f)
			{
				scroll.y += want;
				navScrollWant[id] = 0f;
			}
		}

		/// <summary>From EndScroll.</summary>
		private static void NavScrollEnd() => kitScrollId = -1;
	}
}
