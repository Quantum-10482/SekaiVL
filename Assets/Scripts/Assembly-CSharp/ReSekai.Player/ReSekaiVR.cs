using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using Valve.VR;

namespace ReSekai
{
	public enum ReSekaiVRMode { Off, Preview, SteamVR }

	/// <summary>
	/// Watching in VR (Windows): the live at real size from a viewing spot, the head turning the view and the controllers
	/// (or the keyboard) walking, turning and switching spots. SteamVR shows it in a headset; the preview shows both eyes
	/// side by side in the window, the mouse turning the head, to try it without one.
	///
	/// Unity's own XR cannot be used: on Windows it renders only with Direct3D and Vulkan, and the game's shaders run only
	/// on OpenGL here. So the player's camera renders each eye itself at the end of the frame (its own render is switched
	/// off meanwhile, nobody would see it), and the eye textures go to the SteamVR compositor from Unity's render thread,
	/// which holds the OpenGL context (GL.IssuePluginEvent with a managed callback). Each frame is sent with the head pose
	/// it was rendered from, so SteamVR's reprojection stays right however late the frame arrives.
	/// </summary>
	[DefaultExecutionOrder(1000)]
	public sealed class ReSekaiVR : MonoBehaviour
	{
		public static readonly string[] ModeLabels = { "关", "预览", "SteamVR" };
		public static readonly string[] ScaleLabels = { "低", "中", "高" };
		private static readonly float[] Scales = { 0.5f, 0.75f, 1f };

		public const string PreviewHelp = "拖动画面转头；WASD 走动，E/Q 升降，Tab 换位置，R 回到起点";
		public const string HeadsetHelp = "左摇杆走动；右摇杆左右扳转 30°、上下扳升降；A 播放/暂停，B 换位置，X/Y 后退/前进 10 秒，按下左摇杆回到起点。键盘同预览（拖动画面转身）";

		public static bool Supported => Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;

		private const float PreviewIpd = 0.064f;
		private const float PreviewTanY = 1.19f; // 50° up and down
		private const int PreviewMaxHeight = 1440;
		private const float MoveSpeed = 2f; // metres per second
		private const float RiseSpeed = 1.5f;
		private const float SnapTurnDegrees = 30f;
		private const float StickDeadZone = 0.2f;
		private const float MouseDegreesPerScreenHeight = 150f;
		private const long SeekStepMs = 10000L;

		private struct Spot
		{
			public string Label;
			public Vector3 Position; // the eyes
			public float Yaw;
			public bool OnStage; // worked out from the performers when picked
		}

		private IReSekaiPlayer player;
		private ReSekaiVRMode mode;
		private string problem;
		private bool startWanted;
		private Task<string> starting;
		private bool rendering;
		private bool cameraWasEnabled;
		private ReSekaiFlatEffectsOff flat;
		private Coroutine renderLoop;

		private readonly RenderTexture[] eyeRender = new RenderTexture[2];
		private readonly RenderTexture[] eyeOut = new RenderTexture[2];
		private readonly IntPtr[] eyeHandle = new IntPtr[2];
		private RenderTexture mirror;
		private Vector2Int eyeSize;
		private int eyeMsaa;
		// Tangents of each eye's view: left, right, down, up (left and down negative).
		private readonly Vector4[] eyeTan = new Vector4[2];
		private readonly Vector3[] eyeOffset = new Vector3[2];
		private readonly Quaternion[] eyeTurn = { Quaternion.identity, Quaternion.identity };

		private CVRSystem system;
		private Vector2Int headsetSize;
		private float refreshHz;
		private float vsyncToPhotons;
		private readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[1];
		private HmdMatrix34_t renderPose;
		private bool hmdValid;
		private Vector3 hmdPosition;
		private Quaternion hmdRotation = Quaternion.identity;

		private Vector3 rigPosition;
		private float rigYaw;
		private float previewPitch;
		private bool placePending;
		private readonly List<Spot> spots = new List<Spot>();
		private int spotIndex;

		private readonly ulong[] lastButtons = new ulong[2];
		private readonly bool[] handConnected = new bool[2];
		private bool turnArmed = true;
		private bool dragging;
		private Vector3 lastMouse;
		private float smoothedFrameSec = 1f / 60f;

		public ReSekaiVRMode Mode => mode;

		/// <summary>Eyes are being drawn (SteamVR: once it has started).</summary>
		public bool IsRendering => rendering;

		/// <summary>Both eyes side by side, as the window shows them; null when off.</summary>
		public Texture Mirror => rendering ? mirror : null;

		public bool IsActive => mode != ReSekaiVRMode.Off;

		/// <summary>Eye pictures sharpness: an index into <see cref="ScaleLabels"/>.</summary>
		public int ScaleIndex
		{
			get => Mathf.Clamp(PlayerPrefs.GetInt("VR_SCALE", 1), 0, Scales.Length - 1);
			set => PlayerPrefs.SetInt("VR_SCALE", Mathf.Clamp(value, 0, Scales.Length - 1));
		}

		/// <summary>What the VR row shows under the mode buttons: starting, the error, or the headset and spot.</summary>
		public string StatusText
		{
			get
			{
				if (problem != null) return problem;
				if (mode == ReSekaiVRMode.Off) return null;
				if (!rendering) return "正在启动 SteamVR…（第一次要十几秒）";
				string where = spots.Count > 0 ? spots[spotIndex].Label : "";
				string eyes = $"每只眼 {eyeSize.x}×{eyeSize.y}，{1f / Mathf.Max(1e-3f, smoothedFrameSec):F0} 帧/秒";
				if (mode == ReSekaiVRMode.Preview) return $"位置：{where}；{eyes}";
				string headset = hmdValid ? $"头显 {refreshHz:F0} Hz" : "头显没有位置（看看 SteamVR 窗口）";
				return $"位置：{where}；{headset}；{eyes}";
			}
		}

		public string SpotLabel => spots.Count > 0 ? spots[spotIndex].Label : null;

		public Vector3 HeadPosition => rigPosition + Quaternion.Euler(0f, rigYaw, 0f) * hmdPosition;

		public Quaternion HeadRotation => Quaternion.Euler(0f, rigYaw, 0f) * hmdRotation;

		public void Setup(IReSekaiPlayer owner)
		{
			player = owner;
		}

		// ------------------------------------------------------------------ switching

		public void SetMode(ReSekaiVRMode wanted)
		{
			if (wanted == mode) return;
			problem = null;
			if (wanted != ReSekaiVRMode.Off)
			{
				if (!Supported) { problem = "只有 Windows 版能用 VR"; return; }
				if (player == null || player.Phase != ReSekaiPlayerPhase.Ready) { problem = "演出加载完再开 VR"; return; }
				if (player.IsRecorderBusy) { problem = "录制中不能开 VR"; return; }
			}
			StopRendering();
			if (mode == ReSekaiVRMode.SteamVR) StopSteamVR();
			mode = wanted;
			if (mode == ReSekaiVRMode.Preview) StartRendering();
			else if (mode == ReSekaiVRMode.SteamVR) startWanted = true;
		}

		private void Off(string reason)
		{
			SetMode(ReSekaiVRMode.Off);
			problem = reason;
		}

		private void StartRendering()
		{
			Camera camera = player.MainCamera;
			ReSekaiFreeCamera free = player.FreeCamera;
			cameraWasEnabled = camera.enabled;
			camera.enabled = false;
			flat = new ReSekaiFlatEffectsOff(camera.gameObject.layer);
			free.enabled = false;
			BuildSpots(free.Position, free.Yaw);
			spotIndex = 0;
			previewPitch = 0f;
			placePending = true;
			dragging = false;
			turnArmed = true;
			Array.Clear(lastButtons, 0, 2);
			rendering = true;
			EnsureTargets();
			player.FrontView.OverrideTexture = mirror;
			renderLoop = StartCoroutine(RenderLoop());
		}

		private void StopRendering()
		{
			if (!rendering) return;
			rendering = false;
			if (renderLoop != null) StopCoroutine(renderLoop);
			renderLoop = null;
			Vector3 head = HeadPosition;
			float yaw = HeadRotation.eulerAngles.y;
			flat?.Dispose();
			flat = null;
			if (player != null && player.FrontView != null) player.FrontView.OverrideTexture = null;
			Camera camera = player?.MainCamera;
			if (camera != null)
			{
				camera.ResetProjectionMatrix();
				camera.enabled = cameraWasEnabled;
			}
			ReSekaiFreeCamera free = player?.FreeCamera;
			if (free != null)
			{
				free.enabled = true;
				// Carry on from where the head was, looking level.
				free.SetPoseImmediate(head, Quaternion.Euler(0f, yaw, 0f), free.FieldOfView, 0f);
			}
			ReleaseTargets();
		}

		// ------------------------------------------------------------------ frame

		private void LateUpdate()
		{
			if (mode == ReSekaiVRMode.Off) return;
			if (player == null || player.Phase != ReSekaiPlayerPhase.Ready)
			{
				Off(null);
				return;
			}
			if (player.IsRecorderBusy)
			{
				Off("开始录制时关掉了 VR");
				return;
			}
			if (mode == ReSekaiVRMode.SteamVR && !rendering)
			{
				ContinueStarting();
				if (!rendering) return;
			}
			float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
			smoothedFrameSec = Mathf.Lerp(smoothedFrameSec, Time.unscaledDeltaTime, 0.05f);
			if (mode == ReSekaiVRMode.SteamVR)
			{
				if (!PollEvents()) return;
				ReadHeadset();
			}
			else
			{
				hmdPosition = Vector3.zero;
				hmdRotation = Quaternion.Euler(previewPitch, 0f, 0f);
				hmdValid = true;
			}
			if (placePending && hmdValid)
			{
				PlaceAt(spotIndex);
				placePending = false;
			}
			HandleKeyboardAndMouse(dt);
			if (mode == ReSekaiVRMode.SteamVR) HandleControllers(dt);
			// Between the frames the camera stays at the head: the performers look at it, the lock-on reads it.
			Vector3 head = HeadPosition;
			Quaternion turn = HeadRotation;
			player.MainCamera.transform.SetPositionAndRotation(head, turn);
			player.FreeCamera.AnchorTransform.SetPositionAndRotation(head, turn);
		}

		private IEnumerator RenderLoop()
		{
			var endOfFrame = new WaitForEndOfFrame();
			while (true)
			{
				yield return endOfFrame;
				if (rendering) RenderEyes();
			}
		}

		private void RenderEyes()
		{
			Camera camera = player.MainCamera;
			if (camera == null || !hmdValid) return;
			EnsureTargets();
			Transform t = camera.transform;
			RenderTexture savedTarget = camera.targetTexture;
			Vector3 head = HeadPosition;
			Quaternion turn = HeadRotation;
			flat.Begin();
			try
			{
				for (int eye = 0; eye < 2; eye++)
				{
					camera.targetTexture = eyeRender[eye];
					camera.projectionMatrix = Projection(eyeTan[eye], camera.nearClipPlane, camera.farClipPlane);
					t.SetPositionAndRotation(head + turn * eyeOffset[eye], turn * eyeTurn[eye]);
					camera.Render();
					if (eyeOut[eye] != eyeRender[eye]) Graphics.Blit(eyeRender[eye], eyeOut[eye]);
				}
			}
			finally
			{
				t.SetPositionAndRotation(head, turn);
				camera.ResetProjectionMatrix();
				camera.targetTexture = savedTarget;
				flat.End();
			}
			DrawMirror();
			if (mode == ReSekaiVRMode.SteamVR && submit != null)
			{
				int slot = nextSlot;
				nextSlot = (nextSlot + 1) % frames.Length;
				frames[slot].Left = eyeHandle[0];
				frames[slot].Right = eyeHandle[1];
				frames[slot].Pose = renderPose;
				GL.IssuePluginEvent(renderEventPointer, EventSubmit + slot);
			}
		}

		/// <summary>Both eyes side by side: what the window shows.</summary>
		private void DrawMirror()
		{
			RenderTexture previous = RenderTexture.active;
			RenderTexture.active = mirror;
			GL.PushMatrix();
			GL.LoadPixelMatrix(0f, mirror.width, mirror.height, 0f);
			float half = mirror.width * 0.5f;
			Graphics.DrawTexture(new Rect(0f, 0f, half, mirror.height), eyeOut[0]);
			Graphics.DrawTexture(new Rect(half, 0f, half, mirror.height), eyeOut[1]);
			GL.PopMatrix();
			RenderTexture.active = previous;
		}

		/// <summary>A projection from the view's tangents (OpenGL style, as Unity wants it).</summary>
		private static Matrix4x4 Projection(Vector4 tan, float near, float far)
		{
			return Matrix4x4.Frustum(tan.x * near, tan.y * near, tan.z * near, tan.w * near, near, far);
		}

		// ------------------------------------------------------------------ eye pictures

		private void EnsureTargets()
		{
			Vector2Int size;
			float scale = Scales[ScaleIndex];
			if (mode == ReSekaiVRMode.SteamVR)
			{
				size = new Vector2Int(Even(headsetSize.x * scale), Even(headsetSize.y * scale));
			}
			else
			{
				// Each eye takes half the window.
				int height = Even(Mathf.Min(Screen.height, PreviewMaxHeight) * scale);
				float aspect = Screen.width * 0.5f / Mathf.Max(1, Screen.height);
				size = new Vector2Int(Even(height * aspect), height);
				float tanX = PreviewTanY * aspect;
				for (int eye = 0; eye < 2; eye++)
				{
					eyeTan[eye] = new Vector4(-tanX, tanX, -PreviewTanY, PreviewTanY);
					eyeOffset[eye] = new Vector3(eye == 0 ? -PreviewIpd * 0.5f : PreviewIpd * 0.5f, 0f, 0f);
					eyeTurn[eye] = Quaternion.identity;
				}
			}
			RenderTexture source = player.RenderTexture;
			int msaa = source != null ? Mathf.Max(1, source.antiAliasing) : 1;
			if (eyeOut[0] != null && size == eyeSize && msaa == eyeMsaa) return;
			ReleaseTargets();
			eyeSize = size;
			eyeMsaa = msaa;
			for (int eye = 0; eye < 2; eye++)
			{
				eyeRender[eye] = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32) { name = "ReSekaiVREye", antiAliasing = msaa };
				eyeRender[eye].Create();
				if (msaa > 1)
				{
					// The compositor gets a plain texture: which one an MSAA target hands out is not certain on OpenGL.
					eyeOut[eye] = new RenderTexture(size.x, size.y, 0, RenderTextureFormat.ARGB32) { name = "ReSekaiVREyeOut" };
					eyeOut[eye].Create();
				}
				else
				{
					eyeOut[eye] = eyeRender[eye];
				}
				eyeHandle[eye] = eyeOut[eye].GetNativeTexturePtr();
			}
			// The window copy: at most 1080 high.
			float shrink = Mathf.Min(1f, 1080f / size.y);
			mirror = new RenderTexture(Even(size.x * 2 * shrink), Even(size.y * shrink), 0, RenderTextureFormat.ARGB32) { name = "ReSekaiVRMirror" };
			mirror.Create();
			if (rendering) player.FrontView.OverrideTexture = mirror;
		}

		private void ReleaseTargets()
		{
			for (int eye = 0; eye < 2; eye++)
			{
				if (eyeOut[eye] != null && eyeOut[eye] != eyeRender[eye]) Release(eyeOut[eye]);
				if (eyeRender[eye] != null) Release(eyeRender[eye]);
				eyeOut[eye] = eyeRender[eye] = null;
				eyeHandle[eye] = IntPtr.Zero;
			}
			if (mirror != null) Release(mirror);
			mirror = null;
			eyeSize = Vector2Int.zero;
		}

		private static void Release(RenderTexture texture)
		{
			texture.Release();
			Destroy(texture);
		}

		private static int Even(float pixels) => Mathf.Max(2, Mathf.RoundToInt(pixels / 2f) * 2);

		// ------------------------------------------------------------------ spots and moving

		private void BuildSpots(Vector3 position, float yaw)
		{
			spots.Clear();
			spots.Add(new Spot { Label = "开始的位置", Position = position, Yaw = yaw });
			Quaternion front = Quaternion.Euler(0f, ReSekaiPlayerApp.FrontYaw, 0f);
			foreach (string key in new[] { "front", "close", "stage", "left", "right", "high" })
			{
				if (key == "stage")
				{
					spots.Add(new Spot { Label = "台上", OnStage = true, Yaw = ReSekaiPlayerApp.FrontYaw });
					continue;
				}
				ReSekaiFreeCamera.Preset preset = Array.Find(ReSekaiFreeCamera.Presets, p => p.Key == key);
				Vector3 eyes = front * preset.Position;
				Vector3 look = front * preset.LookAt - eyes;
				spots.Add(new Spot { Label = preset.Label, Position = eyes, Yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg });
			}
		}

		/// <summary>On the stage 2.5 m in front of the performers, at standing eye height, facing them.</summary>
		private bool StageSpot(out Vector3 position)
		{
			position = Vector3.zero;
			int count = 0;
			float floor = float.MaxValue;
			for (int i = 0; i < player.CharacterCount; i++)
			{
				Sekai.Core.CharacterModel model = player.GetCharacterAtIndex(i);
				if (model == null || !model.gameObject.activeInHierarchy) continue;
				Vector3 p = model.transform.position;
				position += p;
				floor = Mathf.Min(floor, p.y);
				count++;
			}
			if (count == 0) return false;
			position /= count;
			Quaternion front = Quaternion.Euler(0f, ReSekaiPlayerApp.FrontYaw, 0f);
			position = new Vector3(position.x, floor + 1.6f, position.z) + front * new Vector3(0f, 0f, -2.5f);
			return true;
		}

		public void NextSpot(int step = 1)
		{
			if (!rendering || spots.Count == 0) return;
			for (int tries = 0; tries < spots.Count; tries++)
			{
				spotIndex = (spotIndex + step + spots.Count) % spots.Count;
				if (!spots[spotIndex].OnStage || StageSpot(out _)) break;
			}
			PlaceAt(spotIndex);
		}

		/// <summary>Back to where the current spot starts.</summary>
		public void Recenter()
		{
			if (rendering) PlaceAt(spotIndex);
		}

		/// <summary>Puts the head at the spot, the view level and turned the spot's way.</summary>
		private void PlaceAt(int index)
		{
			Spot spot = spots[index];
			Vector3 eyes = spot.Position;
			if (spot.OnStage && !StageSpot(out eyes)) eyes = spots[0].Position;
			Vector3 forward = Vector3.ProjectOnPlane(hmdRotation * Vector3.forward, Vector3.up);
			float hmdYaw = forward.sqrMagnitude > 1e-6f ? Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg : 0f;
			rigYaw = Mathf.Repeat(spot.Yaw - hmdYaw, 360f);
			rigPosition = eyes - Quaternion.Euler(0f, rigYaw, 0f) * hmdPosition;
			previewPitch = 0f;
			if (mode == ReSekaiVRMode.Preview) hmdRotation = Quaternion.identity;
		}

		/// <summary>Turns the body round the head.</summary>
		public void Turn(float degrees)
		{
			Vector3 head = HeadPosition;
			rigYaw = Mathf.Repeat(rigYaw + degrees, 360f);
			rigPosition = head - Quaternion.Euler(0f, rigYaw, 0f) * hmdPosition;
		}

		/// <summary>Moves along the view, level: x to the right, y up, z ahead (metres).</summary>
		public void Move(Vector3 local)
		{
			Vector3 forward = Vector3.ProjectOnPlane(HeadRotation * Vector3.forward, Vector3.up);
			float yaw = forward.sqrMagnitude > 1e-6f ? Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg : rigYaw;
			rigPosition += Quaternion.Euler(0f, yaw, 0f) * new Vector3(local.x, 0f, local.z) + Vector3.up * local.y;
		}

		/// <summary>The preview's head: yaw turns the body, pitch the head (degrees).</summary>
		public void Look(float yawDelta, float pitch)
		{
			if (yawDelta != 0f) Turn(yawDelta);
			if (mode == ReSekaiVRMode.Preview) previewPitch = Mathf.Clamp(pitch, -85f, 85f);
		}

		public float PreviewPitch => previewPitch;

		private void HandleKeyboardAndMouse(float dt)
		{
			ReSekaiFreeCamera free = player.FreeCamera;
			// The HUD locks the camera keys while a field is typed in or a dialog is open.
			if (free.InputLocked)
			{
				dragging = false;
				return;
			}
			Vector3 move = Vector3.zero;
			if (Input.GetKey(KeyCode.W)) move.z += 1f;
			if (Input.GetKey(KeyCode.S)) move.z -= 1f;
			if (Input.GetKey(KeyCode.D)) move.x += 1f;
			if (Input.GetKey(KeyCode.A)) move.x -= 1f;
			if (Input.GetKey(KeyCode.E)) move.y += 1f;
			if (Input.GetKey(KeyCode.Q)) move.y -= 1f;
			if (move != Vector3.zero)
			{
				float rate = 1f;
				if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) rate *= 2.5f;
				if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) rate *= 0.35f;
				Move(new Vector3(move.x * MoveSpeed, move.y * RiseSpeed, move.z * MoveSpeed) * (rate * dt));
			}
			if (Input.GetKeyDown(KeyCode.Tab)) NextSpot(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? -1 : 1);
			if (Input.GetKeyDown(KeyCode.R)) Recenter();

			Vector3 mouse = Input.mousePosition;
			if (Input.GetMouseButtonDown(0) && (free.IsOverUi == null || !free.IsOverUi(mouse)))
			{
				dragging = true;
				lastMouse = mouse;
			}
			if (!Input.GetMouseButton(0)) dragging = false;
			if (dragging)
			{
				Vector3 delta = mouse - lastMouse;
				lastMouse = mouse;
				// As the free camera: dragging right turns right, dragging up looks up.
				float degrees = MouseDegreesPerScreenHeight / Mathf.Max(1, Screen.height);
				Look(delta.x * degrees, previewPitch - delta.y * degrees);
			}
		}

		// ------------------------------------------------------------------ SteamVR

		private const int EventSubmit = 0x5E5600; // + frame slot
		private const int EventShutdown = 0x5E5610;

		private sealed class Frame
		{
			public IntPtr Left;
			public IntPtr Right;
			public HmdMatrix34_t Pose;
		}

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate EVRCompositorError SubmitWithPose(EVREye eye, ref VRTextureWithPose_t texture, ref VRTextureBounds_t bounds, EVRSubmitFlags flags);

		private delegate void RenderEvent(int eventId);

		[DllImport("opengl32.dll")]
		private static extern void glFlush();

		// Read on the render thread. The frames are a ring, as the render thread runs up to a frame or two behind.
		private static readonly Frame[] frames = { new Frame(), new Frame(), new Frame(), new Frame() };
		private static int nextSlot;
		private static SubmitWithPose submit;
		private static CVRCompositor compositor;
		private static readonly TrackedDevicePose_t[] waitPoses = new TrackedDevicePose_t[1];
		private static readonly TrackedDevicePose_t[] noPoses = new TrackedDevicePose_t[0];
		private static volatile int submitted;
		private static volatile int lastSubmitError;
		private static volatile bool shutdownPending;
		private static readonly RenderEvent renderEventDelegate = OnRenderEvent;
		private static readonly IntPtr renderEventPointer = Marshal.GetFunctionPointerForDelegate(renderEventDelegate);

		/// <summary>Frames the compositor took, and its last complaint (0 = none).</summary>
		public static int SubmittedFrames => submitted;

		public static int LastSubmitError => lastSubmitError;

		public Vector2Int EyeSize => eyeSize;

		public float RefreshHz => mode == ReSekaiVRMode.SteamVR ? refreshHz : 0f;

		public bool HeadsetTracked => mode == ReSekaiVRMode.SteamVR && hmdValid;

		public bool HandConnected(int hand) => mode == ReSekaiVRMode.SteamVR && handConnected[hand];

		public float FramesPerSecond => 1f / Mathf.Max(1e-3f, smoothedFrameSec);

		[AOT.MonoPInvokeCallback(typeof(RenderEvent))]
		private static void OnRenderEvent(int eventId)
		{
			try
			{
				if (eventId == EventShutdown)
				{
					if (compositor != null)
					{
						compositor = null;
						submit = null;
						OpenVR.Shutdown();
					}
					shutdownPending = false;
					return;
				}
				int slot = eventId - EventSubmit;
				if (slot < 0 || slot >= frames.Length || submit == null || compositor == null) return;
				Frame frame = frames[slot];
				var bounds = new VRTextureBounds_t { uMin = 0f, vMin = 0f, uMax = 1f, vMax = 1f };
				var texture = new VRTextureWithPose_t
				{
					handle = frame.Left, eType = ETextureType.OpenGL, eColorSpace = EColorSpace.Gamma,
					mDeviceToAbsoluteTracking = frame.Pose
				};
				EVRCompositorError left = submit(EVREye.Eye_Left, ref texture, ref bounds, EVRSubmitFlags.Submit_TextureWithPose);
				texture.handle = frame.Right;
				EVRCompositorError right = submit(EVREye.Eye_Right, ref texture, ref bounds, EVRSubmitFlags.Submit_TextureWithPose);
				lastSubmitError = (int)(left != EVRCompositorError.None ? left : right);
				submitted++;
				// The copies into SteamVR's textures must reach the GPU before this thread waits: unflushed, the compositor
				// waits for them, its watchdog kills it after 5 s, and this thread never wakes.
				glFlush();
				// Paces the frames to the headset; the poses it returns are not used (the main thread asks for its own).
				compositor.WaitGetPoses(waitPoses, noPoses);
			}
			catch (Exception)
			{
				lastSubmitError = -1;
			}
		}

		/// <summary>On a worker thread: starting SteamVR can take many seconds. Null when it is running.</summary>
		private static string InitSteamVR()
		{
			try
			{
				if (!OpenVR.IsRuntimeInstalled()) return "没有找到 SteamVR：先在 Steam 里装好 SteamVR";
				var error = EVRInitError.None;
				OpenVR.Init(ref error, EVRApplicationType.VRApplication_Scene);
				switch (error)
				{
					case EVRInitError.None: return null;
					case EVRInitError.Init_HmdNotFound:
					case EVRInitError.Init_HmdNotFoundPresenceFailed:
						return "SteamVR 没有找到头显：连好头显（或打开 SteamVR 的虚拟头显）再试";
					case EVRInitError.Init_InstallationNotFound:
					case EVRInitError.Init_InstallationCorrupt:
					case EVRInitError.Init_VRClientDLLNotFound:
					case EVRInitError.Init_PathRegistryNotFound:
						return "没有找到 SteamVR：先在 Steam 里装好 SteamVR";
					default:
						return "SteamVR 启动失败：" + OpenVR.GetStringForHmdError(error) + $"（{(int)error}）";
				}
			}
			catch (DllNotFoundException)
			{
				return "程序缺少 openvr_api.dll";
			}
			catch (Exception e)
			{
				return "SteamVR 启动失败：" + e.Message;
			}
		}

		private void ContinueStarting()
		{
			if (starting == null)
			{
				// The last session is still closing on the render thread.
				if (!startWanted || shutdownPending) return;
				startWanted = false;
				starting = Task.Run(() => InitSteamVR());
				return;
			}
			if (!starting.IsCompleted) return;
			string failure = starting.IsFaulted ? "SteamVR 启动失败" : starting.Result;
			starting = null;
			if (failure == null) failure = ConnectSteamVR();
			if (failure != null)
			{
				Off(failure);
				return;
			}
			StartRendering();
		}

		/// <summary>The headset's eyes and the compositor; null when ready.</summary>
		private string ConnectSteamVR()
		{
			system = OpenVR.System;
			CVRCompositor found = OpenVR.Compositor;
			if (system == null || found == null)
			{
				OpenVR.Shutdown();
				system = null;
				return "SteamVR 没有画面合成器（是不是只开了 SteamVR 的后台？）";
			}
			found.SetTrackingSpace(ETrackingUniverseOrigin.TrackingUniverseStanding);
			uint width = 0, height = 0;
			system.GetRecommendedRenderTargetSize(ref width, ref height);
			headsetSize = new Vector2Int((int)Math.Max(width, 64u), (int)Math.Max(height, 64u));
			var propertyError = ETrackedPropertyError.TrackedProp_Success;
			refreshHz = system.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd, ETrackedDeviceProperty.Prop_DisplayFrequency_Float, ref propertyError);
			if (propertyError != ETrackedPropertyError.TrackedProp_Success || refreshHz < 30f) refreshHz = 90f;
			vsyncToPhotons = system.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd, ETrackedDeviceProperty.Prop_SecondsFromVsyncToPhotons_Float, ref propertyError);
			if (propertyError != ETrackedPropertyError.TrackedProp_Success) vsyncToPhotons = 0f;
			for (int eye = 0; eye < 2; eye++)
			{
				EVREye which = eye == 0 ? EVREye.Eye_Left : EVREye.Eye_Right;
				float left = 0f, right = 0f, top = 0f, bottom = 0f;
				system.GetProjectionRaw(which, ref left, ref right, ref top, ref bottom);
				// OpenVR's "top" is the downward tangent (negative) and "bottom" the upward one.
				eyeTan[eye] = new Vector4(left, right, Mathf.Min(top, bottom), Mathf.Max(top, bottom));
				ToUnity(system.GetEyeToHeadTransform(which), out eyeOffset[eye], out eyeTurn[eye]);
			}
			// Submit with the pose the frame was rendered from: the binding has no overload for it, so the function is
			// read from the compositor's table and called with the larger texture struct.
			var initError = EVRInitError.None;
			IntPtr table = OpenVR.GetGenericInterface("FnTable:" + OpenVR.IVRCompositor_Version, ref initError);
			if (table == IntPtr.Zero)
			{
				OpenVR.Shutdown();
				system = null;
				return "SteamVR 版本太旧，接口对不上";
			}
			IntPtr function = Marshal.ReadIntPtr(table, (int)Marshal.OffsetOf(typeof(IVRCompositor), "Submit"));
			submit = Marshal.GetDelegateForFunctionPointer<SubmitWithPose>(function);
			compositor = found;
			hmdValid = false;
			submitted = 0;
			lastSubmitError = 0;
			Array.Clear(handConnected, 0, 2);
			return null;
		}

		private void StopSteamVR()
		{
			startWanted = false;
			system = null;
			hmdValid = false;
			if (compositor != null)
			{
				// Shut down after the frames already queued for the render thread.
				shutdownPending = true;
				GL.IssuePluginEvent(renderEventPointer, EventShutdown);
			}
			if (starting != null)
			{
				// Still starting: shut it down when it is done.
				Task<string> pending = starting;
				starting = null;
				pending.ContinueWith(task =>
				{
					if (!task.IsFaulted && task.Result == null) OpenVR.Shutdown();
				});
			}
		}

		/// <summary>False when SteamVR is quitting (the mode is off then).</summary>
		private bool PollEvents()
		{
			var vrEvent = new VREvent_t();
			uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
			while (system != null && system.PollNextEvent(ref vrEvent, size))
			{
				if (vrEvent.eventType == (uint)EVREventType.VREvent_Quit)
				{
					system.AcknowledgeQuit_Exiting();
					Off("SteamVR 关掉了");
					return false;
				}
			}
			return system != null;
		}

		private void ReadHeadset()
		{
			// Predicted for when this frame reaches the eyes: about two frames from now.
			float sinceVsync = 0f;
			ulong frameCounter = 0;
			system.GetTimeSinceLastVsync(ref sinceVsync, ref frameCounter);
			float frameSec = 1f / refreshHz;
			float ahead = Mathf.Max(0f, 2f * frameSec - sinceVsync + vsyncToPhotons);
			system.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, ahead, poses);
			if (!poses[0].bPoseIsValid) return;
			renderPose = poses[0].mDeviceToAbsoluteTracking;
			ToUnity(renderPose, out hmdPosition, out hmdRotation);
			hmdValid = true;
		}

		private void HandleControllers(float dt)
		{
			if (!system.IsInputAvailable()) return;
			Vector2 leftStick = Vector2.zero, rightStick = Vector2.zero;
			for (int hand = 0; hand < 2; hand++)
			{
				uint index = system.GetTrackedDeviceIndexForControllerRole(hand == 0 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
				var state = new VRControllerState_t();
				handConnected[hand] = index != OpenVR.k_unTrackedDeviceIndexInvalid
					&& system.GetControllerState(index, ref state, (uint)Marshal.SizeOf(typeof(VRControllerState_t)));
				if (!handConnected[hand])
				{
					lastButtons[hand] = 0;
					continue;
				}
				ulong pressed = state.ulButtonPressed & ~lastButtons[hand];
				lastButtons[hand] = state.ulButtonPressed;
				var stick = new Vector2(state.rAxis0.x, state.rAxis0.y);
				if (hand == 0) leftStick = stick;
				else rightStick = stick;
				// SteamVR's legacy bindings: A and X are button A, B and Y the application menu, the stick axis 0.
				if (hand == 1 && Pressed(pressed, EVRButtonId.k_EButton_A)) player.TogglePause();
				if (hand == 1 && Pressed(pressed, EVRButtonId.k_EButton_ApplicationMenu)) NextSpot();
				if (hand == 0 && Pressed(pressed, EVRButtonId.k_EButton_A)) player.Seek(player.Clock.CurrentTimeMs - SeekStepMs);
				if (hand == 0 && Pressed(pressed, EVRButtonId.k_EButton_ApplicationMenu)) player.Seek(player.Clock.CurrentTimeMs + SeekStepMs);
				if (hand == 0 && Pressed(pressed, EVRButtonId.k_EButton_SteamVR_Touchpad)) Recenter();
			}
			Vector2 walk = DeadZone(leftStick);
			float rise = Mathf.Abs(rightStick.y) > Mathf.Abs(rightStick.x) ? DeadZone(rightStick).y : 0f;
			if (walk != Vector2.zero || rise != 0f)
			{
				Move(new Vector3(walk.x * MoveSpeed, rise * RiseSpeed, walk.y * MoveSpeed) * dt);
			}
			// A flick to the side turns once; the stick has to come back before the next.
			if (Mathf.Abs(rightStick.x) < 0.3f) turnArmed = true;
			else if (turnArmed && Mathf.Abs(rightStick.x) > 0.7f && Mathf.Abs(rightStick.x) > Mathf.Abs(rightStick.y))
			{
				Turn(Mathf.Sign(rightStick.x) * SnapTurnDegrees);
				turnArmed = false;
			}
		}

		private static bool Pressed(ulong buttons, EVRButtonId id) => (buttons & (1UL << (int)id)) != 0;

		private static Vector2 DeadZone(Vector2 stick)
		{
			float length = stick.magnitude;
			if (length < StickDeadZone) return Vector2.zero;
			return stick / length * Mathf.Min(1f, (length - StickDeadZone) / (1f - StickDeadZone));
		}

		/// <summary>OpenVR's right-handed pose to Unity's left-handed one (z flipped).</summary>
		private static void ToUnity(HmdMatrix34_t pose, out Vector3 position, out Quaternion rotation)
		{
			var m = Matrix4x4.identity;
			m[0, 0] = pose.m0; m[0, 1] = pose.m1; m[0, 2] = -pose.m2; m[0, 3] = pose.m3;
			m[1, 0] = pose.m4; m[1, 1] = pose.m5; m[1, 2] = -pose.m6; m[1, 3] = pose.m7;
			m[2, 0] = -pose.m8; m[2, 1] = -pose.m9; m[2, 2] = pose.m10; m[2, 3] = -pose.m11;
			position = m.GetColumn(3);
			rotation = Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1));
		}

		private void OnDisable()
		{
			if (mode != ReSekaiVRMode.Off) SetMode(ReSekaiVRMode.Off);
		}
	}
}
