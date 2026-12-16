using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using G = ReSekai.ReSekaiGui;
using Object = UnityEngine.Object;

namespace ReSekai
{
	/// <summary>
	/// The keyboard and a gamepad on the game's own uGUI screens (MV's 原版界面, MS's game UI, the SL/CP/ST screens), which
	/// were made for touch. Off until the app turns it on, with one call:
	/// <code>ReSekaiUguiNav.Enable(when: () => /* the game's screens are what shows */ true);</code>
	/// Then the arrows, the D-pad or the left stick move a visible focus frame between the buttons, toggles, sliders and
	/// fields of the top-most screen or dialog (only what is interactable, on screen and the first thing a tap there would
	/// hit; spatially, the nearest in the pressed direction, as the kit's ring does); Return or A taps the focused one
	/// (pointer down, up and click, as a finger does, so the game's own checks and sounds run); ← → move a focused slider;
	/// B (or the mouse's back button) is the game's own back: the path Android's back key takes (BackKeyChecker, through
	/// the game's 0.2 s input interval, so one press never goes back twice), or the app's own (<c>back</c>). Esc stays
	/// with the game's BackKeyChecker, which reads it itself, unless <c>ownsEscape</c> (for an app that removed its own
	/// Escape handlers). The focused item is scrolled into view, and a move past the last one shown scrolls its list. The
	/// first press only shows the frame; moving the mouse or touching hides it until a key or the pad is used again.
	/// Inert while <c>when</c> is false, while the start frame (ReSekaiLauncher) is drawn, while the kit's ring shows, and
	/// for the keyboard while text is typed (ReSekaiInput.Typing). While on, it is the one owner of the EventSystem's
	/// navigation events and keeps them off (Space/Return no longer re-press the last clicked button; arrows no longer
	/// move an invisible selection); <see cref="Disable"/> gives them back. The game's classes are reached by name
	/// (reflection), so this file is the same in every ReSekai app. Never touches windows or the focus.
	/// </summary>
	public sealed class ReSekaiUguiNav : MonoBehaviour
	{
		private static ReSekaiUguiNav instance;
		private static Func<bool> when;
		private static Action backAction;
		private static readonly Dictionary<EventSystem, bool> savedNavigation = new Dictionary<EventSystem, bool>();

		/// <summary>Esc also goes back through this (the app removed the game's own Escape handling).</summary>
		public static bool OwnsEscape { get; set; }

		public static bool Enabled => instance != null;

		/// <summary>The frame is showing.</summary>
		public static bool Shown => instance != null && instance.shown && instance.focus != null;

		/// <summary>For tests and the remote status: the focused item's name and where it is (screen pixels), or null.</summary>
		public static string FocusInfo
		{
			get
			{
				if (!Shown) return null;
				Rect r = instance.focusRect;
				return $"{instance.focus.name} {r.x:0},{r.y:0} {r.width:0}x{r.height:0}";
			}
		}

		/// <summary>
		/// Turns the navigator on (again: replaces the settings). <paramref name="active"/>: when the game's screens are what
		/// shows (null: always; the start frame and the kit's ring stop it anyway). <paramref name="back"/>: the app's own
		/// back for B (null: the game's back key path). <paramref name="ownsEscape"/>: Esc goes back through it too.
		/// </summary>
		public static void Enable(Func<bool> active = null, Action back = null, bool ownsEscape = false)
		{
			when = active;
			backAction = back;
			OwnsEscape = ownsEscape;
			if (instance != null) return;
			var holder = new GameObject("ReSekaiUguiNav");
			DontDestroyOnLoad(holder);
			instance = holder.AddComponent<ReSekaiUguiNav>();
		}

		/// <summary>Turns it off and gives the EventSystems their navigation events back.</summary>
		public static void Disable()
		{
			foreach (KeyValuePair<EventSystem, bool> saved in savedNavigation)
			{
				if (saved.Key != null) saved.Key.sendNavigationEvents = saved.Value;
			}
			savedNavigation.Clear();
			if (instance != null) Destroy(instance.gameObject);
			instance = null;
		}

		private const float FramePad = 5f;

		private Selectable focus;
		private Rect focusRect;   // screen pixels, y up
		private bool shown;
		private Vector2Int pendingMove;
		private int retryFrame;
		private bool retried;
		private Vector3 lastMouse;
		private readonly List<RaycastResult> hits = new List<RaycastResult>();
		private readonly List<Candidate> candidates = new List<Candidate>();
		private readonly Vector3[] corners = new Vector3[4];

		private struct Candidate
		{
			public Selectable Item;
			public Rect Screen;
		}

		private void OnDestroy()
		{
			if (instance == this) instance = null;
		}

		private static bool Active()
		{
			if (ReSekaiLauncher.ShownFrame >= Time.frameCount - 2) return false;
			if (G.NavFeeding && G.NavShown) return false;
			try
			{
				return when == null || when();
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiUguiNav] condition failed: " + ex.Message);
				return false;
			}
		}

		private void Update()
		{
			EventSystem system = EventSystem.current;
			if (system != null && system.sendNavigationEvents)
			{
				// The one owner of navigation events: off while this drives the screens.
				if (!savedNavigation.ContainsKey(system)) savedNavigation[system] = true;
				system.sendNavigationEvents = false;
			}

			Vector3 mouse = Input.mousePosition;
			bool pointer = (mouse - lastMouse).sqrMagnitude > 4f || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.touchCount > 0;
			lastMouse = mouse;
			if (!Active() || system == null)
			{
				shown = false;
				pendingMove = Vector2Int.zero;
				return;
			}
			if (pointer) shown = false;
			if (focus != null && (!focus.IsActive() || !focus.IsInteractable())) focus = null;
			if (focus != null) focusRect = ScreenRect(focus);

			bool keys = !ReSekaiInput.Typing;
			bool back = ReSekaiInput.PressedOnPad(ReSekaiAction.Back) || ReSekaiInput.PressedByTest(ReSekaiAction.Back) || Input.GetMouseButtonDown(3)
				|| (OwnsEscape && keys && ReSekaiInput.KeyDown(KeyCode.Escape));
			if (back)
			{
				GoBack();
				return;
			}

			Vector2Int step = ReSekaiInput.Step(keys, true);
			bool confirm = ReSekaiInput.PressedOnPad(ReSekaiAction.Confirm) || (keys && ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Confirm));
			if (step != Vector2Int.zero || confirm)
			{
				pendingMove = Vector2Int.zero;
				if (!shown || focus == null || !Reachable(focus, focusRect))
				{
					// The first press shows where the focus is (or lands it on the screen now on top).
					Resolve();
					shown = focus != null;
					return;
				}
				if (confirm)
				{
					Tap(focus, focusRect);
					return;
				}
				if (focus is Slider slider && SlideBy(slider, step)) return;
				pendingMove = step;
				retried = false;
				Move();
			}
			else if (pendingMove != Vector2Int.zero && Time.frameCount >= retryFrame)
			{
				Move();
			}
		}

		// ------------------------------------------------------------------ finding

		/// <summary>Where a selectable is on screen (pixels, y up), through its canvas's camera.</summary>
		private Rect ScreenRect(Selectable s)
		{
			var rt = s.transform as RectTransform;
			if (rt == null) return Rect.zero;
			Canvas canvas = s.GetComponentInParent<Canvas>();
			Camera cam = null;
			if (canvas != null)
			{
				Canvas root = canvas.rootCanvas;
				if (root.renderMode != RenderMode.ScreenSpaceOverlay) cam = root.worldCamera;
			}
			rt.GetWorldCorners(corners);
			Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
			for (int i = 0; i < 4; i++)
			{
				Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, corners[i]);
				min = Vector2.Min(min, p);
				max = Vector2.Max(max, p);
			}
			return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
		}

		/// <summary>A tap on the item would reach it: the first thing the raycast hits at its centre (or at one of four inner points) is it or a child.</summary>
		private bool Reachable(Selectable s, Rect r)
		{
			EventSystem system = EventSystem.current;
			if (system == null || s == null) return false;
			var ped = new PointerEventData(system);
			for (int k = 0; k < 5; k++)
			{
				Vector2 p = k == 0 ? r.center : new Vector2(r.x + r.width * (k % 2 == 1 ? 0.25f : 0.75f), r.y + r.height * (k < 3 ? 0.3f : 0.7f));
				ped.position = p;
				hits.Clear();
				system.RaycastAll(ped, hits);
				if (hits.Count > 0 && hits[0].gameObject != null && hits[0].gameObject.transform.IsChildOf(s.transform)) return true;
			}
			return false;
		}

		/// <summary>Every item that can take the focus now: on press only (raycasts), never per frame.</summary>
		private void Scan()
		{
			candidates.Clear();
			Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);
			foreach (Selectable s in Selectable.allSelectablesArray)
			{
				if (s == null || !s.IsActive() || !s.IsInteractable()) continue;
				Rect r = ScreenRect(s);
				if (r.width < 4f || r.height < 4f || !screen.Overlaps(r)) continue;
				if (!Reachable(s, r)) continue;
				candidates.Add(new Candidate { Item = s, Screen = r });
			}
		}

		/// <summary>A focus for the first press: the one kept if it can still be reached, the EventSystem's selection, else the one nearest the old place (or the screen's centre).</summary>
		private void Resolve()
		{
			Scan();
			if (candidates.Count == 0)
			{
				focus = null;
				return;
			}
			Vector2 near = focus != null ? focusRect.center : new Vector2(Screen.width / 2f, Screen.height / 2f);
			EventSystem system = EventSystem.current;
			GameObject selected = system != null ? system.currentSelectedGameObject : null;
			Candidate pick = candidates[0];
			float best = float.MaxValue;
			foreach (Candidate c in candidates)
			{
				if (c.Item == focus || (focus == null && selected != null && c.Item.gameObject == selected))
				{
					pick = c;
					break;
				}
				float d = (c.Screen.center - near).sqrMagnitude;
				if (d < best)
				{
					best = d;
					pick = c;
				}
			}
			focus = pick.Item;
			focusRect = pick.Screen;
			KeepInView();
		}

		/// <summary>The nearest item in the pending direction; none there inside a list: the list scrolls one item and the move is tried again two frames later.</summary>
		private void Move()
		{
			Vector2Int m = pendingMove;
			Scan();
			Rect f = focusRect;
			float best = float.MaxValue;
			int found = -1;
			for (int k = 0; k < candidates.Count; k++)
			{
				Candidate c = candidates[k];
				if (c.Item == focus) continue;
				Rect r = c.Screen;
				float along, across;
				if (m.x != 0)
				{
					if (m.x > 0 ? r.center.x <= f.center.x + 1f : r.center.x >= f.center.x - 1f) continue;
					along = m.x > 0 ? r.xMin - f.xMax : f.xMin - r.xMax;
					across = Gap(f.yMin, f.yMax, r.yMin, r.yMax);
				}
				else
				{
					// Screen y is up: down is toward smaller y.
					if (m.y > 0 ? r.center.y >= f.center.y - 1f : r.center.y <= f.center.y + 1f) continue;
					along = m.y > 0 ? f.yMin - r.yMax : r.yMin - f.yMax;
					across = Gap(f.xMin, f.xMax, r.xMin, r.xMax);
				}
				float score = Mathf.Max(0f, along) + across * 2.5f;
				if (score < best)
				{
					best = score;
					found = k;
				}
			}
			if (found >= 0)
			{
				focus = candidates[found].Item;
				focusRect = candidates[found].Screen;
				pendingMove = Vector2Int.zero;
				KeepInView();
				return;
			}
			if (!retried && ScrollList(focus, m, Mathf.Max(48f, m.x != 0 ? f.width : f.height)))
			{
				retried = true;
				retryFrame = Time.frameCount + 2;
				return;
			}
			pendingMove = Vector2Int.zero;
		}

		private static float Gap(float a0, float a1, float b0, float b1) => b1 < a0 ? a0 - b1 : b0 > a1 ? b0 - a1 : 0f;

		// ------------------------------------------------------------------ scrolling

		/// <summary>The focused item partly outside its list: the list moves by what is missing.</summary>
		private void KeepInView()
		{
			if (focus == null) return;
			GameObject list = ExecuteEvents.GetEventHandler<IScrollHandler>(focus.gameObject);
			if (list == null) return;
			Rect view = ViewRect(list);
			if (view.width <= 0f) return;
			const float margin = 12f;
			float down = 0f, right = 0f;
			if (focusRect.yMin < view.yMin + margin) down = view.yMin + margin - focusRect.yMin;
			else if (focusRect.yMax > view.yMax - margin) down = -(focusRect.yMax - (view.yMax - margin));
			if (focusRect.xMax > view.xMax - margin) right = focusRect.xMax - (view.xMax - margin);
			else if (focusRect.xMin < view.xMin + margin) right = -(view.xMin + margin - focusRect.xMin);
			if (down != 0f) ScrollBy(list, new Vector2(0f, down));
			if (right != 0f) ScrollBy(list, new Vector2(right, 0f));
			if (down != 0f || right != 0f) focusRect = ScreenRect(focus);
		}

		/// <summary>Scrolls the list the item is in one step in the direction (pixels); false when it is in none.</summary>
		private bool ScrollList(Selectable item, Vector2Int m, float pixels)
		{
			if (item == null) return false;
			GameObject list = ExecuteEvents.GetEventHandler<IScrollHandler>(item.gameObject);
			if (list == null) return false;
			// Down the screen (m.y > 0) the content moves up to show what is below.
			ScrollBy(list, new Vector2(m.x * pixels, m.y * pixels));
			return true;
		}

		/// <summary>
		/// Shows <paramref name="reveal"/> screen pixels more to the right (x) and further down (y) of a list, as a scroll
		/// wheel would (ScrollRect and the game's recycling lists take scroll events alike): the content's units come from
		/// the list's own size on screen, the step from its scroll sensitivity.
		/// </summary>
		private void ScrollBy(GameObject list, Vector2 reveal)
		{
			EventSystem system = EventSystem.current;
			if (system == null) return;
			var sr = list.GetComponent<ScrollRect>();
			RectTransform rt = sr != null && sr.viewport != null ? sr.viewport : list.transform as RectTransform;
			Rect view = ViewRect(list);
			float unitsPerPixel = rt != null && view.height > 1f ? rt.rect.height / view.height : 1f;
			float sensitivity = 1f;
			Component handler = list.GetComponent(typeof(IScrollHandler));
			PropertyInfo p = handler != null ? handler.GetType().GetProperty("scrollSensitivity", BindingFlags.Public | BindingFlags.Instance) : null;
			if (p != null && p.PropertyType == typeof(float))
			{
				float s = (float)p.GetValue(handler);
				if (Mathf.Abs(s) > 0.001f) sensitivity = s;
			}
			// A scroll event's y is up (a wheel turned away shows what is above), its x to the left (content moves right).
			Vector2 delta = new Vector2(-reveal.x, -reveal.y) * unitsPerPixel / sensitivity;
			var ped = new PointerEventData(system) { scrollDelta = delta, position = view.center };
			ExecuteEvents.Execute(list, ped, ExecuteEvents.scrollHandler);
		}

		/// <summary>The part of a list that shows (its viewport), in screen pixels.</summary>
		private Rect ViewRect(GameObject list)
		{
			var sr = list.GetComponent<ScrollRect>();
			RectTransform view = sr != null && sr.viewport != null ? sr.viewport : list.transform as RectTransform;
			if (view == null) return Rect.zero;
			Canvas canvas = view.GetComponentInParent<Canvas>();
			Camera cam = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
			view.GetWorldCorners(corners);
			Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
			for (int i = 0; i < 4; i++)
			{
				Vector2 q = RectTransformUtility.WorldToScreenPoint(cam, corners[i]);
				min = Vector2.Min(min, q);
				max = Vector2.Max(max, q);
			}
			return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
		}

		// ------------------------------------------------------------------ acting

		/// <summary>A slider takes the arrows along its own direction: a twentieth of its range (one step for whole numbers).</summary>
		private static bool SlideBy(Slider slider, Vector2Int step)
		{
			bool horizontal = slider.direction == Slider.Direction.LeftToRight || slider.direction == Slider.Direction.RightToLeft;
			int amount = horizontal ? step.x : -step.y;
			if (amount == 0) return false;
			if (slider.direction == Slider.Direction.RightToLeft || slider.direction == Slider.Direction.TopToBottom) amount = -amount;
			float unit = slider.wholeNumbers ? 1f : (slider.maxValue - slider.minValue) / 20f;
			slider.value = Mathf.Clamp(slider.value + amount * unit, slider.minValue, slider.maxValue);
			return true;
		}

		/// <summary>A tap on the item: pointer down, up and click at its centre, as a finger (so the game's interval and sounds apply).</summary>
		private void Tap(Selectable item, Rect r)
		{
			EventSystem system = EventSystem.current;
			if (system == null || item == null) return;
			GameObject target = item.gameObject;
			var ped = new PointerEventData(system)
			{
				button = PointerEventData.InputButton.Left,
				pointerId = -1,
				position = r.center,
				pressPosition = r.center,
				clickCount = 1,
				clickTime = Time.unscaledTime,
				eligibleForClick = true
			};
			hits.Clear();
			system.RaycastAll(ped, hits);
			if (hits.Count > 0)
			{
				ped.pointerCurrentRaycast = hits[0];
				ped.pointerPressRaycast = hits[0];
			}
			ped.rawPointerPress = target;
			GameObject pressed = ExecuteEvents.ExecuteHierarchy(target, ped, ExecuteEvents.pointerDownHandler);
			GameObject clicks = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
			if (pressed == null) pressed = clicks;
			ped.pointerPress = pressed;
			if (pressed != null) ExecuteEvents.Execute(pressed, ped, ExecuteEvents.pointerUpHandler);
			if (clicks != null && (clicks == pressed || pressed == null)) ExecuteEvents.Execute(clicks, ped, ExecuteEvents.pointerClickHandler);
			ped.eligibleForClick = false;
			ped.pointerPress = null;
		}

		private static Type screenManagerType, inputManagerType;
		private static bool typesLooked;
		private static Object screenManager, inputManager;

		/// <summary>B: the app's back, or the game's back key path (what Android's back runs), once per press.</summary>
		private static void GoBack()
		{
			if (backAction != null)
			{
				backAction();
				return;
			}
			if (!typesLooked)
			{
				typesLooked = true;
				Assembly game = typeof(ReSekaiUguiNav).Assembly;
				screenManagerType = game.GetType("Sekai.ScreenManager");
				inputManagerType = game.GetType("Sekai.InputManager");
			}
			if (screenManagerType == null) return;
			try
			{
				if (screenManager == null) screenManager = Object.FindObjectOfType(screenManagerType);
				if (screenManager == null) return;
				object checker = screenManagerType.GetProperty("BackKeyChecker", BindingFlags.Public | BindingFlags.Instance)?.GetValue(screenManager);
				if (checker == null) return;
				// The game's own guard against a second back within 0.2 s: Esc read by BackKeyChecker and this never both act.
				if (inputManagerType != null)
				{
					if (inputManager == null) inputManager = Object.FindObjectOfType(inputManagerType);
					MethodInfo interval = inputManagerType.GetMethod("CheckAndResetIntervalTime", BindingFlags.Public | BindingFlags.Instance);
					if (inputManager != null && interval != null)
					{
						Type kind = interval.GetParameters()[0].ParameterType;
						if ((bool)interval.Invoke(inputManager, new[] { Enum.Parse(kind, "Use") })) return;
					}
				}
				MethodInfo execute = checker.GetType().GetMethod("ExecuteBackKey", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
				execute?.Invoke(checker, null);
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiUguiNav] back: " + (ex.InnerException ?? ex).Message);
			}
		}

		// ------------------------------------------------------------------ the frame

		private void OnGUI()
		{
			if (!shown || focus == null || Event.current.type != EventType.Repaint || !Active()) return;
			GUI.depth = -1000;
			G.Begin();
			float s = G.Scale;
			Rect r = new Rect(focusRect.xMin / s, (Screen.height - focusRect.yMax) / s, focusRect.width / s, focusRect.height / s);
			r = new Rect(r.x - FramePad, r.y - FramePad, r.width + FramePad * 2f, r.height + FramePad * 2f);
			float radius = Mathf.Min(16f, r.height * 0.3f);
			G.RoundOutline(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, r.height + 6f), radius + 3f, 3f, new Color(0f, 0f, 0f, 0.45f));
			G.RoundOutline(r, radius, 3f, G.AccentColor);
			G.End();
		}
	}
}
