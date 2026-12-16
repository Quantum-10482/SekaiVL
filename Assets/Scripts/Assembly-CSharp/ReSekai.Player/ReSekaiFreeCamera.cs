using System;
using Sekai.Core;
using UnityEngine;
using Sekai;

namespace ReSekai
{
	/// <summary>
	/// Free 3D camera. Mouse + WASD/QE on desktop; on touch screens every finger gets one role when it lands
	/// (left half = move stick, right half = look, second look finger = zoom), so moving and looking work together.
	/// A gamepad (ReSekaiGamepad): left stick moves, right stick looks, triggers rise and sink, RB + right stick zooms
	/// and rolls; its moves are eased in and out so they start and stop like a camera operator's.
	/// </summary>
	// SekaiMV runs it after everything else that places the MV camera in LateUpdate (the MV timeline has animated it then).
	[DefaultExecutionOrder(ReSekaiPlayerApp.FreeCameraOrder)]
	public class ReSekaiFreeCamera : MonoBehaviour
	{
		private const float LookDegreesPerScreenHeight = 160f;
		private const float StickRadiusInches = 0.45f;

		private IReSekaiPlayer controller;
		private Camera targetCamera;
		private Transform anchorTransform;

		public Vector3 Position = new Vector3(0f, 3.0f, -10.5f);
		public float Yaw;
		public float Pitch = 4f;
		public float Roll;
		public float FieldOfView = 50f;
		public float MoveSpeed = 6f;

		/// <summary>-1 = free look, 0..N = aim at that performer.</summary>
		public int LockOnCharacterIndex = -1;

		/// <summary>Where a tracking camera stands, seen from the audience (the stage faces -z).</summary>
		public enum TrackView { Front, Back, Left, Right, Top }

		public static readonly string[] TrackViewKeys = { "front", "back", "left", "right", "top" };
		public static readonly string[] TrackViewLabels = { "正面", "背面", "左侧", "右侧", "俯视" };
		private static readonly float[] TrackViewYaw = { 0f, 180f, 90f, -90f, 0f };
		private static readonly float[] TrackViewPitch = { 6f, 6f, 6f, 6f, 78f };
		public const float MinTrackDistance = 1.5f;
		public const float MaxTrackDistance = 20f;

		/// <summary>
		/// -1 = off; 0..N = the camera follows that performer around the stage, from a side of the stage (not of the
		/// performer, so turns in the dance stay visible). Dragging circles around them, the wheel or a pinch changes the distance.
		/// </summary>
		public int TrackCharacterIndex { get; private set; } = -1;
		public TrackView TrackViewMode { get; private set; } = TrackView.Front;
		public float TrackDistance = 5f;
		private float trackOrbitYaw;
		private float trackOrbitPitch;
		private Vector3 trackTarget;
		private bool trackSnap = true;

		/// <summary>The picture is shown mirrored: dragging and sideways moves are swapped back so they follow the hand.</summary>
		public bool Mirrored { get; set; }

		/// <summary>Gamepad moves at 2.5 times the speed (the left stick's click switches it).</summary>
		public bool GamepadFast { get; set; }

		private const float PadEaseSeconds = 0.09f;
		private const float PadYawDegreesPerSecond = 120f;
		private const float PadPitchDegreesPerSecond = 85f;
		private Vector2 padMove, padLook;
		private float padVertical;

		/// <summary>The camera path drives the pose.</summary>
		public bool DrivenByReplayPath { get; set; }

		/// <summary>No user input at all (video rendering, dialogs, loading).</summary>
		public bool InputLocked { get; set; }

		/// <summary>True when a screen point (bottom-left origin) belongs to the HUD.</summary>
		public Func<Vector2, bool> IsOverUi { get; set; }

		/// <summary>Vertical input from HUD hold buttons, -1..1.</summary>
		public float HoldVertical { get; set; }

		public bool StickActive => stickFinger >= 0;
		public Vector2 StickOrigin { get; private set; }
		public Vector2 StickPosition { get; private set; }

		private bool isDraggingMouse;
		private Vector3 lastMousePos;
		private int stickFinger = -1;
		private int lookFinger = -1;
		private int zoomFinger = -1;
		private Vector2 lastLookPos;
		private float lastZoomDistance;

		public Transform AnchorTransform => anchorTransform != null ? anchorTransform : transform;

		public Quaternion CurrentRotation => Quaternion.Euler(Pitch, Yaw, Roll);

		public static float StickRadiusPixels => Mathf.Max(60f, (Screen.dpi > 1f ? Screen.dpi : 160f) * StickRadiusInches);

		public void Setup(IReSekaiPlayer ctrl, Transform parent, Camera cam)
		{
			controller = ctrl;
			targetCamera = cam;
			var anchorGo = new GameObject("ReSekaiCameraRoot");
			anchorGo.transform.SetParent(parent, false);
			anchorTransform = anchorGo.transform;
			ApplyPreset(Presets[0]);
			// With a camera of its own (SekaiMV) the content keeps it until the free camera is switched on.
			if (!ReSekaiPlayerApp.HasOriginalCamera)
			{
				ApplyToCamera();
			}
		}

		public struct Preset
		{
			public string Key;
			public string Label;
			public Vector3 Position;
			public Vector3 LookAt;
			public float Fov;
		}

		public static readonly Preset[] Presets =
		{
			new Preset { Key = "front", Label = "正面", Position = new Vector3(0f, 3.0f, -10.5f), LookAt = new Vector3(0f, 2.2f, 0f), Fov = 50f },
			new Preset { Key = "close", Label = "近景", Position = new Vector3(0f, 2.2f, -5.5f), LookAt = new Vector3(0f, 1.8f, 0f), Fov = 42f },
			new Preset { Key = "high", Label = "高远", Position = new Vector3(0f, 6.5f, -16f), LookAt = new Vector3(0f, 2f, 0f), Fov = 55f },
			new Preset { Key = "left", Label = "左侧", Position = new Vector3(-8.5f, 3f, -7.5f), LookAt = new Vector3(0f, 2f, 0f), Fov = 48f },
			new Preset { Key = "right", Label = "右侧", Position = new Vector3(8.5f, 3f, -7.5f), LookAt = new Vector3(0f, 2f, 0f), Fov = 48f },
		};

		/// <summary>The field of view a fresh free camera has, and what the 视野 slider's reset returns to (the 正面 preset's).</summary>
		public const float DefaultFieldOfView = 50f;

		private const string RememberedFovPref = "FREECAM_FOV";
		/// <summary>NaN until first read: dev builds throw on PlayerPrefs in static initializers.</summary>
		private static float rememberedFov = float.NaN;

		/// <summary>
		/// The field of view the user last chose with the 视野 slider, kept across runs; 0 when none was chosen (or it was
		/// reset), and the presets keep their own. Only the slider and its reset set it. Presets use it; taking over from
		/// the content's own camera keeps that camera's, keyframes keep theirs, and zooming (wheel, pinch, RB + stick)
		/// changes the current field of view only. Set while a slider is dragged: kept in memory and in PlayerPrefs, written
		/// to disk by the caller once the drag is over (no PlayerPrefs.Save per frame).
		/// </summary>
		public static float RememberedFieldOfView
		{
			get
			{
				if (float.IsNaN(rememberedFov))
				{
					float saved = PlayerPrefs.GetFloat(RememberedFovPref, 0f);
					rememberedFov = saved > 0f ? Mathf.Clamp(saved, 10f, 110f) : 0f;
				}
				return rememberedFov;
			}
			set
			{
				rememberedFov = value > 0f ? Mathf.Clamp(value, 10f, 110f) : 0f;
				if (rememberedFov > 0f) PlayerPrefs.SetFloat(RememberedFovPref, rememberedFov);
				else PlayerPrefs.DeleteKey(RememberedFovPref);
			}
		}

		/// <summary>
		/// The presets are laid out for a stage seen from -z; they turn to the content's front (<see cref="ReSekaiPlayerApp.FrontYaw"/>).
		/// A field of view the user chose with the slider (<see cref="RememberedFieldOfView"/>) replaces the preset's own.
		/// </summary>
		public void ApplyPreset(Preset preset)
		{
			Quaternion front = Quaternion.Euler(0f, ReSekaiPlayerApp.FrontYaw, 0f);
			float remembered = RememberedFieldOfView;
			ApplyPreset(front * preset.Position, front * preset.LookAt, remembered > 0f ? remembered : preset.Fov);
		}

		public void ApplyPreset(Vector3 position, Vector3 lookAt, float fov)
		{
			LockOnCharacterIndex = -1;
			TrackCharacterIndex = -1;
			Position = position;
			Roll = 0f;
			LookAtPoint(lookAt);
			FieldOfView = fov;
		}

		public void LookAtPoint(Vector3 worldTarget)
		{
			Vector3 dir = worldTarget - Position;
			if (dir.sqrMagnitude < 1e-6f) return;
			Vector3 euler = Quaternion.LookRotation(dir.normalized, Vector3.up).eulerAngles;
			Pitch = NormalizeAngle(euler.x);
			Yaw = euler.y;
		}

		public void SetPoseImmediate(Vector3 pos, Quaternion rot, float fov, float roll, int lockOnIdx = -1)
		{
			Position = pos;
			Vector3 euler = rot.eulerAngles;
			Pitch = NormalizeAngle(euler.x);
			Yaw = euler.y;
			Roll = roll;
			FieldOfView = Mathf.Clamp(fov, 10f, 110f);
			LockOnCharacterIndex = lockOnIdx;
			TrackCharacterIndex = -1;
			ApplyToCamera();
		}

		/// <summary>Follows performer <paramref name="index"/> (-1 stops, leaving the camera where it is). A new view starts at its own angle.</summary>
		public void StartTracking(int index, TrackView view)
		{
			if (index < 0)
			{
				TrackCharacterIndex = -1;
				return;
			}
			if (TrackCharacterIndex < 0)
			{
				// From a wide preset a whole body fills about half the picture at the default distance.
				FieldOfView = 40f;
				trackSnap = true;
			}
			if (TrackCharacterIndex < 0 || view != TrackViewMode)
			{
				trackOrbitYaw = trackOrbitPitch = 0f;
			}
			if (index != TrackCharacterIndex) trackSnap = true;
			TrackCharacterIndex = index;
			TrackViewMode = view;
			LockOnCharacterIndex = -1;
			Roll = 0f;
		}

		public void StopTracking() => TrackCharacterIndex = -1;

		/// <summary>Back to the view's own angle after going round by hand (picking the view again).</summary>
		public void ResetTrackAngle()
		{
			trackOrbitYaw = trackOrbitPitch = 0f;
		}

		/// <summary>Switched off for the content's own camera (SekaiMV): tracking ends with it.</summary>
		private void OnDisable()
		{
			TrackCharacterIndex = -1;
		}

		private static float NormalizeAngle(float deg)
		{
			return Mathf.Repeat(deg + 180f, 360f) - 180f;
		}

		private void Update()
		{
			if (InputLocked || DrivenByReplayPath)
			{
				isDraggingMouse = false;
				stickFinger = lookFinger = zoomFinger = -1;
				padMove = padLook = Vector2.zero;
				padVertical = 0f;
				return;
			}
			// Viewing is independent of playback: pausing or slow motion must not freeze the camera.
			float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
			Vector3 move = new Vector3(0f, HoldVertical, 0f);
			HandleKeyboardAndMouse(ref move);
			HandleTouch(ref move);
			HandleGamepad(ref move, dt);
			if (Mirrored) move.x = -move.x;
			// Tracking places the camera itself: sideways goes round the performer, forward comes closer, up and down rise and sink.
			if (TrackCharacterIndex >= 0)
			{
				if (move.sqrMagnitude > 0f) OrbitTracking(move, dt);
				move = Vector3.zero;
			}
			if (move.sqrMagnitude > 0f)
			{
				float speed = MoveSpeed;
				if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) speed *= 2.5f;
				if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) speed *= 0.35f;
				if (GamepadFast) speed *= 2.5f;
				Quaternion rot = Quaternion.Euler(Pitch, Yaw, 0f);
				Position += (rot * new Vector3(move.x, 0f, move.z) + Vector3.up * move.y) * (speed * dt);
			}
		}

		private void LateUpdate()
		{
			if (!DrivenByReplayPath && TrackCharacterIndex >= 0)
			{
				UpdateTracking();
			}
			else if (!DrivenByReplayPath && LockOnCharacterIndex >= 0)
			{
				UpdateLockOnAim();
			}
			ApplyToCamera();
		}

		/// <summary>
		/// Around the performer's hips, smoothed on engine time (so it pauses, slows down and renders with the show); paused,
		/// or after a jump, it is placed at once.
		/// </summary>
		private void UpdateTracking()
		{
			if (controller == null || TrackCharacterIndex >= controller.CharacterCount) return;
			Sekai.Core.CharacterModel ch = controller.GetCharacterAtIndex(TrackCharacterIndex);
			if (ch == null || !ch.gameObject.activeInHierarchy) return;
			Vector3 hip = ch.Hip != null ? ch.Hip.transform.position : ch.transform.position + Vector3.up;
			float dt = Time.deltaTime;
			if (trackSnap || dt <= 0f || (hip - trackTarget).sqrMagnitude > 4f)
			{
				trackTarget = hip;
			}
			else
			{
				// Steps follow quickly; bounces and squats move the frame only a little.
				float side = 1f - Mathf.Exp(-6f * dt), up = 1f - Mathf.Exp(-2f * dt);
				trackTarget = new Vector3(Mathf.Lerp(trackTarget.x, hip.x, side), Mathf.Lerp(trackTarget.y, hip.y, up), Mathf.Lerp(trackTarget.z, hip.z, side));
			}
			trackSnap = false;
			int view = (int)TrackViewMode;
			float pitch = Mathf.Clamp(TrackViewPitch[view] + trackOrbitPitch, -30f, 85f);
			float yaw = ReSekaiPlayerApp.FrontYaw + TrackViewYaw[view] + trackOrbitYaw;
			Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
			TrackDistance = Mathf.Clamp(TrackDistance, MinTrackDistance, MaxTrackDistance);
			Position = trackTarget - rot * Vector3.forward * TrackDistance;
			Pitch = pitch;
			Yaw = yaw;
		}

		/// <summary>The move keys and stick while tracking (the free camera's move speed scales them).</summary>
		private void OrbitTracking(Vector3 move, float dt)
		{
			float rate = Mathf.Clamp(MoveSpeed / 5f, 0.3f, 3f);
			if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) rate *= 2f;
			if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) rate *= 0.35f;
			if (GamepadFast) rate *= 2f;
			float basePitch = TrackViewPitch[(int)TrackViewMode];
			trackOrbitYaw = NormalizeAngle(trackOrbitYaw - move.x * 70f * rate * dt);
			trackOrbitPitch = Mathf.Clamp(trackOrbitPitch + move.y * 40f * rate * dt, -30f - basePitch, 85f - basePitch);
			TrackDistance = Mathf.Clamp(TrackDistance * Mathf.Exp(-move.z * 0.9f * rate * dt), MinTrackDistance, MaxTrackDistance);
		}

		public void UpdateLockOnAim()
		{
			if (LockOnCharacterIndex < 0 || controller == null) return;
			if (LockOnCharacterIndex >= controller.CharacterCount) return;
			Sekai.Core.CharacterModel ch = controller.GetCharacterAtIndex(LockOnCharacterIndex);
			if (ch == null || !ch.gameObject.activeInHierarchy) return;
			Vector3 aim = ch.HeadJoint != null ? ch.HeadJoint.transform.position : ch.transform.position + Vector3.up * 1.4f;
			LookAtPoint(aim);
			Pitch = Mathf.Clamp(Pitch, -85f, 85f);
		}

		private bool OverUi(Vector2 screenPos) => IsOverUi != null && IsOverUi(screenPos);

		private void Look(Vector2 deltaPixels)
		{
			if (Mirrored) deltaPixels.x = -deltaPixels.x;
			if (TrackCharacterIndex >= 0)
			{
				// Circling the performer.
				float orbit = 180f / Mathf.Max(1, Screen.height);
				trackOrbitYaw += deltaPixels.x * orbit;
				trackOrbitPitch = Mathf.Clamp(trackOrbitPitch - deltaPixels.y * orbit, -30f - TrackViewPitch[(int)TrackViewMode], 85f - TrackViewPitch[(int)TrackViewMode]);
				return;
			}
			if (LockOnCharacterIndex >= 0) return;
			// Same feel on every resolution, finer when zoomed in.
			float degrees = LookDegreesPerScreenHeight * Mathf.Clamp(FieldOfView / 50f, 0.3f, 1.5f) / Mathf.Max(1, Screen.height);
			Yaw += deltaPixels.x * degrees;
			Pitch = Mathf.Clamp(Pitch - deltaPixels.y * degrees, -85f, 85f);
		}

		/// <summary>
		/// The sticks and triggers, eased over about a tenth of a second (a recorded keyframe path then starts and stops
		/// smoothly too). Looking turns by degrees per second, finer when zoomed in, like the mouse.
		/// </summary>
		private void HandleGamepad(ref Vector3 move, float dt)
		{
			float k = 1f - Mathf.Exp(-dt / PadEaseSeconds);
			padMove = Settle(Vector2.Lerp(padMove, ReSekaiGamepad.Move, k));
			padLook = Settle(Vector2.Lerp(padLook, ReSekaiGamepad.Look, k));
			padVertical = Mathf.Lerp(padVertical, ReSekaiGamepad.Vertical, k);
			if (Mathf.Abs(padVertical) < 0.002f) padVertical = 0f;
			move.x += padMove.x;
			move.z += padMove.y;
			move.y += padVertical;
			if (padLook != Vector2.zero)
			{
				float fine = Mathf.Clamp(FieldOfView / 50f, 0.3f, 1.5f);
				LookDegrees(new Vector2(padLook.x * PadYawDegreesPerSecond, padLook.y * PadPitchDegreesPerSecond) * (fine * dt));
			}
			Vector2 zoomRoll = ReSekaiGamepad.ZoomRoll;
			if (zoomRoll != Vector2.zero)
			{
				if (TrackCharacterIndex >= 0) TrackDistance = Mathf.Clamp(TrackDistance * Mathf.Exp(-zoomRoll.y * 1.2f * dt), MinTrackDistance, MaxTrackDistance);
				else FieldOfView = Mathf.Clamp(FieldOfView - zoomRoll.y * 35f * dt, 10f, 110f);
				Roll = NormalizeAngle(Roll + (Mirrored ? -zoomRoll.x : zoomRoll.x) * 40f * dt);
			}
		}

		private static Vector2 Settle(Vector2 v) => v.sqrMagnitude < 4e-6f ? Vector2.zero : v;

		/// <summary>Like <see cref="Look"/>, in degrees: x turns right, y turns up.</summary>
		private void LookDegrees(Vector2 degrees)
		{
			if (Mirrored) degrees.x = -degrees.x;
			if (TrackCharacterIndex >= 0)
			{
				float basePitch = TrackViewPitch[(int)TrackViewMode];
				trackOrbitYaw = NormalizeAngle(trackOrbitYaw + degrees.x);
				trackOrbitPitch = Mathf.Clamp(trackOrbitPitch - degrees.y, -30f - basePitch, 85f - basePitch);
				return;
			}
			if (LockOnCharacterIndex >= 0) return;
			Yaw = NormalizeAngle(Yaw + degrees.x);
			Pitch = Mathf.Clamp(Pitch - degrees.y, -85f, 85f);
		}

		private void HandleKeyboardAndMouse(ref Vector3 move)
		{
			if (Input.GetKey(KeyCode.W)) move.z += 1f;
			if (Input.GetKey(KeyCode.S)) move.z -= 1f;
			if (Input.GetKey(KeyCode.D)) move.x += 1f;
			if (Input.GetKey(KeyCode.A)) move.x -= 1f;
			if (Input.GetKey(KeyCode.E)) move.y += 1f;
			if (Input.GetKey(KeyCode.Q)) move.y -= 1f;

			if (Input.touchCount > 0)
			{
				isDraggingMouse = false;
				return;
			}
			bool over = OverUi(Input.mousePosition);
			float scroll = Input.mouseScrollDelta.y;
			if (!over && Mathf.Abs(scroll) > 0.01f)
			{
				if (TrackCharacterIndex >= 0) TrackDistance = Mathf.Clamp(TrackDistance * (1f - scroll * 0.08f), MinTrackDistance, MaxTrackDistance);
				else FieldOfView = Mathf.Clamp(FieldOfView - scroll * 2.5f, 10f, 110f);
			}
			if (!over && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)))
			{
				isDraggingMouse = true;
				lastMousePos = Input.mousePosition;
			}
			if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1))
			{
				isDraggingMouse = false;
			}
			if (isDraggingMouse)
			{
				Vector3 delta = Input.mousePosition - lastMousePos;
				lastMousePos = Input.mousePosition;
				Look(delta);
			}
		}

		private void HandleTouch(ref Vector3 move)
		{
			if (Input.touchCount == 0)
			{
				stickFinger = lookFinger = zoomFinger = -1;
				return;
			}
			Vector2 lookPos = lastLookPos;
			Vector2 zoomPos = Vector2.zero;
			for (int i = 0; i < Input.touchCount; i++)
			{
				Touch t = Input.GetTouch(i);
				bool ended = t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled;
				if (t.phase == TouchPhase.Began && !OverUi(t.position))
				{
					if (stickFinger < 0 && t.position.x < Screen.width * 0.4f)
					{
						stickFinger = t.fingerId;
						StickOrigin = StickPosition = t.position;
					}
					else if (lookFinger < 0)
					{
						lookFinger = t.fingerId;
						lastLookPos = lookPos = t.position;
					}
					else if (zoomFinger < 0)
					{
						zoomFinger = t.fingerId;
						lastZoomDistance = Vector2.Distance(t.position, lastLookPos);
					}
				}
				if (t.fingerId == stickFinger)
				{
					StickPosition = t.position;
					if (ended) stickFinger = -1;
				}
				else if (t.fingerId == lookFinger)
				{
					lookPos = t.position;
					if (ended) lookFinger = zoomFinger = -1;
				}
				else if (t.fingerId == zoomFinger)
				{
					zoomPos = t.position;
					if (ended) zoomFinger = -1;
				}
			}
			if (stickFinger >= 0)
			{
				Vector2 stick = Vector2.ClampMagnitude((StickPosition - StickOrigin) / StickRadiusPixels, 1f);
				move.x += stick.x;
				move.z += stick.y;
			}
			if (zoomFinger >= 0)
			{
				float distance = Vector2.Distance(zoomPos, lookPos);
				float pinch = (distance - lastZoomDistance) / Mathf.Max(1, Screen.height);
				if (TrackCharacterIndex >= 0) TrackDistance = Mathf.Clamp(TrackDistance * (1f - pinch * 1.5f), MinTrackDistance, MaxTrackDistance);
				else FieldOfView = Mathf.Clamp(FieldOfView - pinch * 80f, 10f, 110f);
				lastZoomDistance = distance;
			}
			else if (lookFinger >= 0)
			{
				Look(lookPos - lastLookPos);
			}
			lastLookPos = lookPos;
		}

		public void ApplyToCamera()
		{
			Quaternion rot = CurrentRotation;
			if (anchorTransform != null)
			{
				anchorTransform.SetPositionAndRotation(Position, rot);
			}
			if (targetCamera != null)
			{
				targetCamera.transform.SetPositionAndRotation(Position, rot);
				targetCamera.fieldOfView = FieldOfView;
			}
		}
	}
}
