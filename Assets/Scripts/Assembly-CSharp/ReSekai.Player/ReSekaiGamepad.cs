using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif

namespace ReSekai
{
	/// <summary>
	/// The gamepad, read once a frame for the player: free camera, playback, camera keyframes. Through Unity's Input
	/// System, so Xbox, PlayStation, Switch Pro and other pads work the same on Windows, macOS, Linux, Android, iOS and
	/// in browsers; buttons are named by position (south = A / Cross / B on a Switch pad).
	///
	/// Shaping, so a camera can be steered as smoothly as with a mouse: the Input System already applies a radial dead
	/// zone (0.125-0.925 in the game's settings, Assets/Objects/InputSystem.asset) and rescales, so here only a hair of
	/// extra dead zone and a curve (fine near the centre, full speed at the edge). LB held is a second layer of the face buttons and
	/// the D-pad (timeline and keyframes) and turns the right stick into frame-by-frame scrubbing; RB held turns the
	/// right stick into zoom and roll.
	///
	/// The user's mapping: each <see cref="Button"/> (a role: its base action and its action with the function layer) sits on
	/// one physical <see cref="Control"/>; choosing another control for a role swaps the two, so every role keeps a control.
	/// Saved as GAMEPAD_MAP. Moving through the interface (D-pad, left stick, south to confirm, east to go back) reads the
	/// physical controls (<see cref="RawPressed"/>): a mapping can never lock the menus.
	/// </summary>
	public static class ReSekaiGamepad
	{
		public enum Style { Xbox, PlayStation, Nintendo }

		/// <summary>Roles. The first twelve carry the actions of the face buttons, D-pad, Menu, View and stick clicks; then the function layer (LB), zoom and roll (RB), down (LT), up (RT).</summary>
		public enum Button { South, East, West, North, Up, Down, Left, Right, Start, Select, LeftStick, RightStick, Function, Zoom, Descend, Rise }

		/// <summary>The physical controls, in the same order as the roles they carry by default.</summary>
		public enum Control { South, East, West, North, Up, Down, Left, Right, Start, Select, LeftStick, RightStick, LeftShoulder, RightShoulder, LeftTrigger, RightTrigger }

		public const int Count = 16;
		private const string PrefMap = "GAMEPAD_MAP";
		private const string PrefInvert = "GAMEPAD_INVERT_Y";
		private const string PrefLookSpeed = "GAMEPAD_LOOK_SPEED";

		private const float DeadZone = 0.02f;
		private const float MoveCurve = 1.5f;
		private const float LookCurve = 2.0f;

		private static int frame = -1;
		private static bool connected;
		private static Style style;
		private static Vector2 move, look, zoomRoll, rawStick;
		private static float scrub;
		private static float vertical;
		private static bool functionHeld, zoomHeld;
		private static readonly bool[] pressed = new bool[Count];
		private static readonly bool[] rawPressed = new bool[Count];
		private static readonly bool[] rawHeld = new bool[Count];
		private static float pulseUntil = -1f;
		private static int loggedDevice = -1;
		private static int[] map;
		private static bool? invertY;
		private static float lookSpeed = -1f;

		/// <summary>A gamepad is connected and was used since the app started.</summary>
		public static bool Connected { get { Update(); return connected; } }

		/// <summary>Which names its buttons carry.</summary>
		public static Style CurrentStyle { get { Update(); return style; } }

		/// <summary>
		/// The pad drives the interface (a panel is open, or the menus): the camera roles read nothing (no steering, no
		/// role presses) until it is set back. Set by whoever runs the interface, every frame.
		/// </summary>
		public static bool InterfaceMode { get; set; }

		private static bool capturing, releaseWait;

		/// <summary>
		/// A control is being chosen for a role (ReSekaiPlayerSettings, on the settings page or in the player): the pad's
		/// presses go to <see cref="TryCapture"/> only. <see cref="RawPressed"/>, <see cref="RawHeld"/>, <see cref="RawStick"/>
		/// and <see cref="Pressed"/> read nothing meanwhile, and after it until every button is let go, so the press that
		/// picks a control never also confirms, goes back or moves the focus ring.
		/// </summary>
		public static bool Capturing
		{
			get => capturing;
			set
			{
				if (capturing && !value) releaseWait = true;
				capturing = value;
			}
		}

		private static bool Silenced => capturing || releaseWait;

		/// <summary>Left stick, shaped: x right, y forward.</summary>
		public static Vector2 Move { get { Update(); return InterfaceMode ? Vector2.zero : move; } }

		/// <summary>Right stick, shaped, while the zoom role is not held: x right, y up.</summary>
		public static Vector2 Look { get { Update(); return InterfaceMode ? Vector2.zero : look; } }

		/// <summary>Right stick while the zoom role is held: y zoom in, x roll right.</summary>
		public static Vector2 ZoomRoll { get { Update(); return InterfaceMode ? Vector2.zero : zoomRoll; } }

		/// <summary>Right stick sideways while the function role is held: scrubbing through the frames (-1..1).</summary>
		public static float Scrub { get { Update(); return InterfaceMode ? 0f : scrub; } }

		/// <summary>Up role minus down role, shaped (-1..1).</summary>
		public static float Vertical { get { Update(); return InterfaceMode ? 0f : vertical; } }

		/// <summary>The function role held: the second layer of the face buttons and the D-pad.</summary>
		public static bool FunctionHeld { get { Update(); return functionHeld; } }

		/// <summary>The left stick, unshaped (for moving through the interface).</summary>
		public static Vector2 RawStick { get { Update(); return Silenced ? Vector2.zero : rawStick; } }

		/// <summary>Time (unscaled) of the last stick, trigger or button use.</summary>
		public static float LastUsed { get; private set; } = -100f;

		/// <summary>Whether the sticks or triggers steer the camera this frame.</summary>
		public static bool Steering { get { Update(); return !InterfaceMode && (move != Vector2.zero || look != Vector2.zero || zoomRoll != Vector2.zero || vertical != 0f); } }

		/// <summary>The role's control pressed this frame (whatever the layer: check <see cref="FunctionHeld"/>); never in interface mode.</summary>
		public static bool Pressed(Button button)
		{
			Update();
			return !InterfaceMode && !Silenced && pressed[(int)button];
		}

		/// <summary>The physical control pressed this frame, whatever the mapping and the mode (nothing while <see cref="Capturing"/>).</summary>
		public static bool RawPressed(Control control)
		{
			Update();
			return !Silenced && rawPressed[(int)control];
		}

		/// <summary>The physical control held now (nothing while <see cref="Capturing"/>).</summary>
		public static bool RawHeld(Control control)
		{
			Update();
			return !Silenced && rawHeld[(int)control];
		}

		/// <summary>The first physical control pressed this frame (for choosing a control for a role).</summary>
		public static bool TryCapture(out Control control)
		{
			Update();
			for (int i = 0; i < Count; i++)
			{
				if (rawPressed[i])
				{
					control = (Control)i;
					return true;
				}
			}
			control = Control.South;
			return false;
		}

		// ---- mapping

		private static int[] Map
		{
			get
			{
				if (map == null) map = LoadMap();
				return map;
			}
		}

		/// <summary>Which control carries the role.</summary>
		public static Control Mapped(Button role) => (Control)Map[(int)role];

		/// <summary>For the remote status: "default", or the control of each role in role order.</summary>
		public static string MapText => IsDefaultMap ? "default" : string.Join(",", Map);

		/// <summary>Whether the mapping is the default one.</summary>
		public static bool IsDefaultMap
		{
			get
			{
				for (int i = 0; i < Count; i++) if (Map[i] != i) return false;
				return true;
			}
		}

		/// <summary>Puts the role on the control; the role that had it takes the role's old control. Returns that other role, or -1.</summary>
		public static int Assign(Button role, Control control)
		{
			int[] m = Map;
			int other = -1;
			for (int i = 0; i < Count; i++) if (m[i] == (int)control) other = i;
			if (other == (int)role) return -1;
			if (other >= 0) m[other] = m[(int)role];
			m[(int)role] = (int)control;
			SaveMap();
			return other;
		}

		public static void ResetMap()
		{
			for (int i = 0; i < Count; i++) Map[i] = i;
			SaveMap();
		}

		/// <summary>The saved mapping, or the default one when it is missing or not a full permutation (an old or broken pref).</summary>
		private static int[] LoadMap()
		{
			var m = new int[Count];
			for (int i = 0; i < Count; i++) m[i] = i;
			string saved = PlayerPrefs.GetString(PrefMap, string.Empty);
			string[] parts = saved.Split(',');
			if (parts.Length != Count) return m;
			var seen = new bool[Count];
			var read = new int[Count];
			for (int i = 0; i < Count; i++)
			{
				if (!int.TryParse(parts[i], out int v) || v < 0 || v >= Count || seen[v]) return m;
				seen[v] = true;
				read[i] = v;
			}
			return read;
		}

		private static void SaveMap()
		{
			if (IsDefaultMap) PlayerPrefs.DeleteKey(PrefMap);
			else PlayerPrefs.SetString(PrefMap, string.Join(",", Map));
			PlayerPrefs.Save();
		}

		/// <summary>The right stick's up and down turned round (pushing up looks down).</summary>
		public static bool InvertLookY
		{
			get
			{
				if (invertY == null) invertY = PlayerPrefs.GetInt(PrefInvert, 0) != 0;
				return invertY.Value;
			}
			set
			{
				invertY = value;
				if (value) PlayerPrefs.SetInt(PrefInvert, 1);
				else PlayerPrefs.DeleteKey(PrefInvert);
				PlayerPrefs.Save();
			}
		}

		/// <summary>How fast the right stick turns the view (0.5-2, 1 as before).</summary>
		public static float LookSpeed
		{
			get
			{
				if (lookSpeed < 0f) lookSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(PrefLookSpeed, 1f), 0.5f, 2f);
				return lookSpeed;
			}
			set
			{
				lookSpeed = Mathf.Clamp(Mathf.Round(value * 20f) / 20f, 0.5f, 2f);
				// Set while a slider is dragged: kept in memory, written to disk with the other prefs (no Save per frame).
				if (Mathf.Approximately(lookSpeed, 1f)) PlayerPrefs.DeleteKey(PrefLookSpeed);
				else PlayerPrefs.SetFloat(PrefLookSpeed, lookSpeed);
			}
		}

		// ---- names

		/// <summary>The name printed on the control that carries the role, on the current pad.</summary>
		public static string Name(Button role) => ControlName(Mapped(role));

		/// <summary>The name printed on a physical control of the current pad.</summary>
		public static string ControlName(Control control)
		{
			Style s = CurrentStyle;
			bool ps = s == Style.PlayStation, ns = s == Style.Nintendo;
			switch (control)
			{
				case Control.South: return ps ? "叉键" : ns ? "B" : "A";
				case Control.East: return ps ? "圈键" : ns ? "A" : "B";
				case Control.West: return ps ? "方块键" : ns ? "Y" : "X";
				case Control.North: return ps ? "三角键" : ns ? "X" : "Y";
				case Control.Up: return "十字键上";
				case Control.Down: return "十字键下";
				case Control.Left: return "十字键左";
				case Control.Right: return "十字键右";
				case Control.Start: return ps ? "Options" : ns ? "+" : "菜单键";
				case Control.Select: return ps ? "Create" : ns ? "−" : "视图键";
				case Control.LeftStick: return ps ? "L3" : "左摇杆按下";
				case Control.RightStick: return ps ? "R3" : "右摇杆按下";
				case Control.LeftShoulder: return ps ? "L1" : ns ? "L" : "LB";
				case Control.RightShoulder: return ps ? "R1" : ns ? "R" : "RB";
				case Control.LeftTrigger: return ps ? "L2" : ns ? "ZL" : "LT";
				case Control.RightTrigger: return ps ? "R2" : ns ? "ZR" : "RT";
			}
			return control.ToString();
		}

		public static string LeftShoulder => Name(Button.Function);
		public static string RightShoulder => Name(Button.Zoom);
		public static string LeftTrigger => Name(Button.Descend);
		public static string RightTrigger => Name(Button.Rise);

		/// <summary>A short rumble, where the pad and the system support it (no effect elsewhere).</summary>
		public static void Pulse(float low = 0.25f, float high = 0.35f, float seconds = 0.08f)
		{
#if ENABLE_INPUT_SYSTEM
			Gamepad pad = Gamepad.current;
			if (pad == null) return;
			pad.SetMotorSpeeds(low, high);
			pulseUntil = Time.unscaledTime + seconds;
#endif
		}

#if ENABLE_INPUT_SYSTEM
		private static ButtonControl Physical(Gamepad pad, Control c)
		{
			switch (c)
			{
				case Control.South: return pad.buttonSouth;
				case Control.East: return pad.buttonEast;
				case Control.West: return pad.buttonWest;
				case Control.North: return pad.buttonNorth;
				case Control.Up: return pad.dpad.up;
				case Control.Down: return pad.dpad.down;
				case Control.Left: return pad.dpad.left;
				case Control.Right: return pad.dpad.right;
				case Control.Start: return pad.startButton;
				case Control.Select: return pad.selectButton;
				case Control.LeftStick: return pad.leftStickButton;
				case Control.RightStick: return pad.rightStickButton;
				case Control.LeftShoulder: return pad.leftShoulder;
				case Control.RightShoulder: return pad.rightShoulder;
				case Control.LeftTrigger: return pad.leftTrigger;
				default: return pad.rightTrigger;
			}
		}

		/// <summary>A role held as an amount: a trigger's travel, shaped; a button 0 or 1.</summary>
		private static float Amount(Gamepad pad, Control c)
		{
			if (c == Control.LeftTrigger) return ShapeAxis(pad.leftTrigger.ReadValue());
			if (c == Control.RightTrigger) return ShapeAxis(pad.rightTrigger.ReadValue());
			return Physical(pad, c).isPressed ? 1f : 0f;
		}
#endif

		/// <summary>Reads the pad once per frame; every getter calls it.</summary>
		public static void Update()
		{
			if (frame == Time.frameCount) return;
			frame = Time.frameCount;
			for (int i = 0; i < Count; i++) pressed[i] = rawPressed[i] = rawHeld[i] = false;
			move = look = zoomRoll = rawStick = Vector2.zero;
			vertical = scrub = 0f;
			functionHeld = zoomHeld = false;
#if ENABLE_INPUT_SYSTEM
			Gamepad pad = Gamepad.current;
			if (pad == null)
			{
				connected = false;
				releaseWait = false;
				return;
			}
			if (pulseUntil > 0f && Time.unscaledTime >= pulseUntil)
			{
				pad.SetMotorSpeeds(0f, 0f);
				pulseUntil = -1f;
			}
			// The app in the background gets no input (Input System default); a pad lying on the desk drifts a little,
			// which the dead zone absorbs.
			style = pad is UnityEngine.InputSystem.DualShock.DualShockGamepad || pad.layout.Contains("DualSense") || pad.layout.Contains("DualShock")
				? Style.PlayStation
				: pad.layout.Contains("Switch") ? Style.Nintendo : Style.Xbox;
			for (int c = 0; c < Count; c++)
			{
				ButtonControl b = Physical(pad, (Control)c);
				rawPressed[c] = b.wasPressedThisFrame;
				rawHeld[c] = b.isPressed;
			}
			if (releaseWait && !capturing)
			{
				bool stillHeld = false;
				for (int c = 0; c < Count; c++) stillHeld |= rawHeld[c];
				if (!stillHeld) releaseWait = false;
			}
			int[] m = Map;
			for (int r = 0; r < Count; r++) pressed[r] = rawPressed[m[r]];
			functionHeld = rawHeld[m[(int)Button.Function]];
			zoomHeld = rawHeld[m[(int)Button.Zoom]];
			rawStick = pad.leftStick.ReadValue();
			move = Shape(rawStick, MoveCurve);
			Vector2 right = Shape(pad.rightStick.ReadValue(), LookCurve);
			if (functionHeld) scrub = right.x;
			else if (zoomHeld) zoomRoll = right;
			else look = new Vector2(right.x, InvertLookY ? -right.y : right.y) * LookSpeed;
			vertical = Amount(pad, (Control)m[(int)Button.Rise]) - Amount(pad, (Control)m[(int)Button.Descend]);
			bool any = move != Vector2.zero || right != Vector2.zero || vertical != 0f;
			for (int i = 0; i < Count && !any; i++) any = rawHeld[i] || rawPressed[i];
			if (any)
			{
				LastUsed = Time.unscaledTime;
				connected = true;
				if (loggedDevice != pad.deviceId)
				{
					// One line per pad in Player.log, for reports of a pad that does nothing.
					loggedDevice = pad.deviceId;
					Debug.Log($"[ReSekaiGamepad] using {pad.displayName} (layout {pad.layout}, {style} buttons)" + (IsDefaultMap ? string.Empty : ", own mapping"));
				}
			}
#endif
		}

		/// <summary>Radial dead zone, rescaled so the stick starts at zero just past it, then the response curve.</summary>
		private static Vector2 Shape(Vector2 raw, float curve)
		{
			float m = raw.magnitude;
			if (m <= DeadZone) return Vector2.zero;
			float t = Mathf.Clamp01((m - DeadZone) / (1f - DeadZone));
			return raw / m * Mathf.Pow(t, curve);
		}

		private static float ShapeAxis(float raw)
		{
			if (raw <= 0.08f) return 0f;
			return Mathf.Pow(Mathf.Clamp01((raw - 0.08f) / 0.92f), 1.5f);
		}
	}
}
