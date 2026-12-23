using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif

namespace ReSekai
{
	/// <summary>What a key or a pad button does in the interface, whatever it was pressed on.</summary>
	public enum ReSekaiAction
	{
		/// <summary>↑, D-pad or left stick up.</summary>
		Up,
		/// <summary>↓, D-pad or left stick down.</summary>
		Down,
		/// <summary>←, D-pad or left stick left.</summary>
		Left,
		/// <summary>→, D-pad or left stick right.</summary>
		Right,
		/// <summary>Return / keypad Enter, a pad's south button (A, 叉键).</summary>
		Confirm,
		/// <summary>Esc, the mouse's back button, a pad's east button (B, 圈键).</summary>
		Back
	}

	/// <summary>
	/// One input path for the interface's keys and pad actions: the real keyboard (Unity's Input), the real pad (the
	/// physical controls of the Input System's current gamepad, whatever the user mapped them to in a player) and a test
	/// queue (<see cref="Inject"/>, <see cref="InjectKey"/>) that a probe fills through the remote control. A hidden test
	/// copy never has the keyboard focus, so real keys never arrive there; injected ones do. Read anywhere (Update or
	/// OnGUI): everything is taken once a frame, so all readers of a frame agree, and a press counts in that frame only.
	/// The kit's focus ring (ReSekaiGui.NavFeed), the start frame (ReSekaiLauncher), the native screens' navigator
	/// (ReSekaiUguiNav) and the players' shortcuts read it.
	/// </summary>
	public static class ReSekaiInput
	{
		private const int ActionCount = 6;
		private const float StickPush = 0.55f;
		/// <summary>A held direction repeats after this, then every <see cref="RepeatEvery"/> (as the pad's ring did).</summary>
		public const float RepeatDelay = 0.38f;
		public const float RepeatEvery = 0.09f;

		private static readonly bool[] keyPressed = new bool[ActionCount], keyHeld = new bool[ActionCount];
		private static readonly bool[] padPressed = new bool[ActionCount], padHeld = new bool[ActionCount];
		private static readonly bool[] injected = new bool[ActionCount];
		private static readonly bool[] repeated = new bool[ActionCount];
		private static readonly bool[] wasHeld = new bool[ActionCount];
		private static readonly float[] repeatAt = new float[ActionCount];
		private static readonly HashSet<KeyCode> injectedKeys = new HashSet<KeyCode>();

		private static readonly object queueLock = new object();
		private static readonly List<ReSekaiAction> actionQueue = new List<ReSekaiAction>();
		private static readonly List<KeyCode> keyQueue = new List<KeyCode>();

		private static int frame = -1;
		private static int typingFrame = -100;
		private static int stickX, stickY;
		private static Vector3 lastMouse;

		/// <summary>When a key or a pad button was last used (unscaled seconds), and when the pointer was.</summary>
		public static float KeysUsedAt { get; private set; } = -100f;
		public static float PadUsedAt { get; private set; } = -100f;
		public static float PointerUsedAt { get; private set; } = -100f;

		/// <summary>A pad is plugged in (the Input System's current gamepad).</summary>
		public static bool PadPresent
		{
			get
			{
#if ENABLE_INPUT_SYSTEM
				return Gamepad.current != null;
#else
				return false;
#endif
			}
		}

		// ------------------------------------------------------------------ reading

		/// <summary>Pressed this frame, on the keyboard, the pad or by the test queue.</summary>
		public static bool Pressed(ReSekaiAction action)
		{
			Roll();
			int a = (int)action;
			return keyPressed[a] || padPressed[a] || injected[a];
		}

		/// <summary>Held down this frame (a test press counts as held for its frame).</summary>
		public static bool Held(ReSekaiAction action)
		{
			Roll();
			int a = (int)action;
			return keyHeld[a] || padHeld[a] || injected[a];
		}

		/// <summary>Pressed this frame, or held long enough to repeat (<see cref="RepeatDelay"/>, then every <see cref="RepeatEvery"/>): for moving through lists.</summary>
		public static bool Repeated(ReSekaiAction action)
		{
			Roll();
			return repeated[(int)action];
		}

		/// <summary>Pressed this frame on the keyboard (or the mouse's back button, or by the test queue) only.</summary>
		public static bool PressedOnKeyboard(ReSekaiAction action)
		{
			Roll();
			return keyPressed[(int)action] || injected[(int)action];
		}

		/// <summary>Pressed this frame on the pad only.</summary>
		public static bool PressedOnPad(ReSekaiAction action)
		{
			Roll();
			return padPressed[(int)action];
		}

		/// <summary>Pressed this frame by the test queue only (<see cref="Inject"/>).</summary>
		public static bool PressedByTest(ReSekaiAction action)
		{
			Roll();
			return injected[(int)action];
		}

		/// <summary>The direction to step this frame from the arrows (<paramref name="keyboard"/>) and/or the D-pad and left stick (<paramref name="pad"/>), with repeat; zero for none. y is down.</summary>
		public static Vector2Int Step(bool keyboard, bool pad)
		{
			Roll();
			int dx = Fires(ReSekaiAction.Right, keyboard, pad) ? 1 : Fires(ReSekaiAction.Left, keyboard, pad) ? -1 : 0;
			int dy = dx != 0 ? 0 : Fires(ReSekaiAction.Down, keyboard, pad) ? 1 : Fires(ReSekaiAction.Up, keyboard, pad) ? -1 : 0;
			return new Vector2Int(dx, dy);
		}

		/// <summary>The key went down this frame (Input.GetKeyDown), or the test queue pressed it.</summary>
		public static bool KeyDown(KeyCode key)
		{
			Roll();
			return Input.GetKeyDown(key) || injectedKeys.Contains(key);
		}

		/// <summary>The key is held (Input.GetKey); a key from the test queue is held for its frame.</summary>
		public static bool Key(KeyCode key)
		{
			Roll();
			return Input.GetKey(key) || injectedKeys.Contains(key);
		}

		/// <summary>Shift, Control or Command held (either side).</summary>
		public static bool Shift => Key(KeyCode.LeftShift) || Key(KeyCode.RightShift);
		public static bool Control => Key(KeyCode.LeftControl) || Key(KeyCode.RightControl) || Key(KeyCode.LeftCommand) || Key(KeyCode.RightCommand);

		// ------------------------------------------------------------------ text entry

		/// <summary>
		/// Text is being typed: a kit text field has the keyboard (drawn so this or the last frame), an IMGUI control holds
		/// keyboard focus, a uGUI input field is focused, or an input method is composing. Esc and Return then belong to
		/// the field: callers leave the field (<see cref="LeaveField"/>) instead of going back or confirming.
		/// </summary>
		public static bool Typing
		{
			get
			{
				if (Time.frameCount - typingFrame <= 1) return true;
				// Any IMGUI control with the keyboard on the start frame (the only place with such fields besides the kit's);
				// elsewhere a value left over from it must not hold the keys.
				if (GUIUtility.keyboardControl != 0 && ReSekaiLauncher.ShownFrame >= Time.frameCount - 2) return true;
				if (!string.IsNullOrEmpty(Input.compositionString)) return true;
				return UguiFieldFocused();
			}
		}

		/// <summary>From the kit's text field while it has the keyboard (any pass).</summary>
		public static void NoteTyping() => typingFrame = Time.frameCount;

		/// <summary>Takes the keyboard away from an IMGUI text field (the uGUI ones keep theirs). True if a field had it.</summary>
		public static bool LeaveField()
		{
			bool had = GUIUtility.keyboardControl != 0 || Time.frameCount - typingFrame <= 1;
			GUIUtility.keyboardControl = 0;
			typingFrame = -100;
			return had;
		}

		private static bool UguiFieldFocused()
		{
			EventSystem system = EventSystem.current;
			GameObject selected = system != null ? system.currentSelectedGameObject : null;
			if (selected == null) return false;
			var legacy = selected.GetComponent<UnityEngine.UI.InputField>();
			if (legacy != null && legacy.isFocused) return true;
			var tmp = selected.GetComponent<TMPro.TMP_InputField>();
			return tmp != null && tmp.isFocused;
		}

		// ------------------------------------------------------------------ tests

		/// <summary>For tests (the remote control's probe): the action counts as pressed in the next frame. Any thread.</summary>
		public static void Inject(ReSekaiAction action)
		{
			lock (queueLock) actionQueue.Add(action);
		}

		/// <summary>For tests: the key counts as pressed (and held) in the next frame, for KeyDown/Key. Any thread.</summary>
		public static void InjectKey(KeyCode key)
		{
			lock (queueLock) keyQueue.Add(key);
		}

		// ------------------------------------------------------------------ the kit's focus ring

		/// <summary>
		/// Feeds the kit's focus ring (ReSekaiGui.NavFeed) from the arrows and Return (<paramref name="keyboard"/>) and/or
		/// the D-pad, left stick and south button (<paramref name="pad"/>), with repeat when held, and the test queue. Call
		/// once a frame while that interface is up (Update, or the first layout pass of OnGUI); a second feeder in the same
		/// frame is merged (NavFeed). Arrows and Return are left to a text field that has the keyboard.
		/// <paramref name="confirm"/> false keeps Return/A away from the ring (a dialog that takes Return itself).
		/// True when it fed a move or a confirm.
		/// </summary>
		public static bool FeedNav(bool keyboard = true, bool pad = false, bool confirm = true)
		{
			Roll();
			bool keys = keyboard && !Typing;
			int dx = 0, dy = 0;
			if (Fires(ReSekaiAction.Right, keys, pad)) dx = 1;
			else if (Fires(ReSekaiAction.Left, keys, pad)) dx = -1;
			if (Fires(ReSekaiAction.Down, keys, pad)) dy = 1;
			else if (Fires(ReSekaiAction.Up, keys, pad)) dy = -1;
			if (dx != 0 && dy != 0) dy = 0;   // one direction a step
			int c = (int)ReSekaiAction.Confirm;
			bool ok = confirm && ((keys && (keyPressed[c] || injected[c])) || (pad && padPressed[c]));
			ReSekaiGui.NavFeed(dx, dy, ok);
			return dx != 0 || dy != 0 || ok;
		}

		/// <summary>The direction steps this frame from one of the allowed sources (pressed, or repeating while held there).</summary>
		private static bool Fires(ReSekaiAction action, bool keys, bool pad)
		{
			int a = (int)action;
			if (injected[a]) return true;
			if (!repeated[a]) return false;
			return (keys && (keyHeld[a] || keyPressed[a])) || (pad && (padHeld[a] || padPressed[a]));
		}

		// ------------------------------------------------------------------ once a frame

		private static void Roll()
		{
			if (frame == Time.frameCount) return;
			frame = Time.frameCount;
			for (int i = 0; i < ActionCount; i++) keyPressed[i] = keyHeld[i] = padPressed[i] = padHeld[i] = injected[i] = repeated[i] = false;
			injectedKeys.Clear();
			lock (queueLock)
			{
				foreach (ReSekaiAction a in actionQueue) injected[(int)a] = true;
				foreach (KeyCode k in keyQueue) injectedKeys.Add(k);
				actionQueue.Clear();
				keyQueue.Clear();
			}

			ReadKey(ReSekaiAction.Up, KeyCode.UpArrow);
			ReadKey(ReSekaiAction.Down, KeyCode.DownArrow);
			ReadKey(ReSekaiAction.Left, KeyCode.LeftArrow);
			ReadKey(ReSekaiAction.Right, KeyCode.RightArrow);
			ReadKey(ReSekaiAction.Confirm, KeyCode.Return);
			ReadKey(ReSekaiAction.Confirm, KeyCode.KeypadEnter);
			ReadKey(ReSekaiAction.Back, KeyCode.Escape);
			// The mouse's back button (where the platform reports it as the fourth button).
			if (Input.GetMouseButtonDown(3)) keyPressed[(int)ReSekaiAction.Back] = true;
			for (int i = 0; i < ActionCount; i++)
			{
				if (keyPressed[i] || keyHeld[i]) KeysUsedAt = Time.unscaledTime;
			}
			Vector3 mouse = Input.mousePosition;
			if ((mouse - lastMouse).sqrMagnitude > 4f || Input.GetMouseButtonDown(0) || Input.touchCount > 0) PointerUsedAt = Time.unscaledTime;
			lastMouse = mouse;

			ReadPad();

			float now = Time.unscaledTime;
			for (int i = 0; i < ActionCount; i++)
			{
				bool held = keyHeld[i] || padHeld[i];
				bool pressed = keyPressed[i] || padPressed[i] || injected[i];
				if (pressed)
				{
					repeated[i] = true;
					repeatAt[i] = now + RepeatDelay;
				}
				else if (held && wasHeld[i] && now >= repeatAt[i])
				{
					repeated[i] = true;
					repeatAt[i] = now + RepeatEvery;
				}
				wasHeld[i] = held || pressed;
			}
		}

		private static void ReadKey(ReSekaiAction action, KeyCode key)
		{
			int a = (int)action;
			if (Input.GetKeyDown(key)) keyPressed[a] = true;
			if (Input.GetKey(key)) keyHeld[a] = true;
		}

		private static void ReadPad()
		{
#if ENABLE_INPUT_SYSTEM
			Gamepad pad = Gamepad.current;
			if (pad == null)
			{
				stickX = stickY = 0;
				return;
			}
			ReadButton(ReSekaiAction.Up, pad.dpad.up);
			ReadButton(ReSekaiAction.Down, pad.dpad.down);
			ReadButton(ReSekaiAction.Left, pad.dpad.left);
			ReadButton(ReSekaiAction.Right, pad.dpad.right);
			ReadButton(ReSekaiAction.Confirm, pad.buttonSouth);
			ReadButton(ReSekaiAction.Back, pad.buttonEast);
			// The left stick as a D-pad: the larger axis, past a firm push; crossing the threshold is a press.
			Vector2 stick = pad.leftStick.ReadValue();
			int x = 0, y = 0;
			if (stick.magnitude >= StickPush)
			{
				if (Mathf.Abs(stick.x) >= Mathf.Abs(stick.y)) x = stick.x > 0f ? 1 : -1;
				else y = stick.y > 0f ? -1 : 1;
			}
			if (x != 0) Stick(x > 0 ? ReSekaiAction.Right : ReSekaiAction.Left, x != stickX);
			if (y != 0) Stick(y > 0 ? ReSekaiAction.Down : ReSekaiAction.Up, y != stickY);
			stickX = x;
			stickY = y;
#endif
		}

#if ENABLE_INPUT_SYSTEM
		private static void ReadButton(ReSekaiAction action, ButtonControl button)
		{
			int a = (int)action;
			if (button.wasPressedThisFrame) padPressed[a] = true;
			if (button.isPressed) padHeld[a] = true;
			if (padPressed[a] || padHeld[a]) PadUsedAt = Time.unscaledTime;
		}

		private static void Stick(ReSekaiAction action, bool justPushed)
		{
			int a = (int)action;
			padHeld[a] = true;
			if (justPushed) padPressed[a] = true;
			PadUsedAt = Time.unscaledTime;
		}
#endif
	}
}
