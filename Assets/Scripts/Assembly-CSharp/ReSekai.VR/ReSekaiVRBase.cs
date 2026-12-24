using System;
using System.Collections;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Valve.VR;

namespace ReSekai
{
	/// <summary>Headset: the app runs on the headset itself (<see cref="ReSekaiVRBase.Headset"/>).</summary>
	public enum ReSekaiVRMode { Off, Preview, SteamVR, Headset }

	/// <summary>A headset the app runs on. All poses are in metres, Unity's axes, y the height above the real floor.</summary>
	public interface IReSekaiHeadset
	{
		/// <summary>It shows this app's frames and knows where the head is.</summary>
		bool Ready { get; }

		/// <summary>It can show the room behind the picture (<see cref="ReSekaiVRBase.SeeThrough"/>).</summary>
		bool CanSeeThrough { get; }

		/// <summary>The app's flat screen is in view, and with it the mirror.</summary>
		bool ScreenShown { get; }

		Vector2Int EyeSize { get; }

		float RefreshHz { get; }

		/// <summary>Draws the eyes at the end of each frame the headset will show, then calls <see cref="Submit"/>; null: no eyes.</summary>
		Action DrawEyes { set; }

		/// <summary>The head and the eyes when this frame is shown. False when the head is not tracked.</summary>
		bool ReadEyes(Vector4[] tangents, Vector3[] offsets, Quaternion[] turns, out Vector3 head, out Quaternion turn);

		/// <summary>A controller (0 left, 1 right): its stick and its buttons as SteamVR numbers them. False when it is off.</summary>
		bool ReadHand(int hand, out Vector2 stick, out ulong buttons);

		/// <summary>This frame's eye pictures (OpenGL textures), rendered from the last <see cref="ReadEyes"/>.</summary>
		void Submit(IntPtr left, IntPtr right, Vector2Int size, bool seeThrough);
	}

	/// <summary>
	/// The VR the ReSekai apps share: on Windows SteamVR shows it in a headset, and the preview shows both eyes side by side
	/// in the window, the mouse turning the head, to try it without one; on a headset that runs the app itself, that headset
	/// shows it. The head turns the view; the controllers (or the keyboard) walk, turn and switch places.
	///
	/// Unity's own XR cannot be used: on Windows it renders only with Direct3D and Vulkan, and the game's shaders run only
	/// on OpenGL here. So the app's camera renders each eye itself at the end of the frame (its own render is switched off
	/// meanwhile, nobody would see it), and the eye textures go to the SteamVR compositor from Unity's render thread, which
	/// holds the OpenGL context (GL.IssuePluginEvent with a managed callback). Each frame is sent with the head pose it was
	/// rendered from, so SteamVR's reprojection stays right however late the frame arrives.
	///
	/// The body: a rig standing on the floor (a position and a turn about the vertical) carries the headset's pose in its
	/// tracking space, times <see cref="WorldScale"/> (world units per real metre; the eyes' distance scales with it).
	///
	/// An app derives from this: which camera (<see cref="EyeCamera"/>), when VR may run, what to do around the eye renders
	/// (effects that only work on a flat picture, parts left out), where the head starts and the places it can switch to
	/// (<see cref="PlaceAtStart"/>, <see cref="NextSpot"/>), where the window shows the eyes, and what the app's own buttons do.
	/// </summary>
	public abstract class ReSekaiVRBase : MonoBehaviour
	{
		public static readonly string[] ModeLabels = { "关", "预览", "SteamVR" };
		public static readonly string[] ScaleLabels = { "低", "中", "高", "超高" };
		public static readonly string[] TurnLabels = { "每次 30°", "连续" };

		/// <summary>The largest eye pictures, in the size the headset asks for: on a Quest about as many pixels as its screens have.</summary>
		public const float MaxScale = 1.3f;
		private static readonly float[] Scales = { 0.5f, 0.75f, 1f, MaxScale };

		/// <summary>The headset this app runs on, set by the app before a player starts; null everywhere else.</summary>
		public static IReSekaiHeadset Headset { get; set; }

		public static bool Supported => Headset != null || Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;

		private const float PreviewIpd = 0.064f;
		private const float PreviewTanY = 1.19f; // 50° up and down
		private const int PreviewMaxHeight = 1440;
		protected const float MoveSpeed = 2f; // metres per second
		protected const float RiseSpeed = 1.5f;
		protected const float StickSpeed = 5f; // with the stick pushed all the way; a light push walks slowly
		protected const float SnapTurnDegrees = 30f;
		private const float SmoothTurnDegrees = 120f; // per second, with the stick pushed all the way
		private const float StickDeadZone = 0.2f;
		private const float MouseDegreesPerScreenHeight = 150f;

		private ReSekaiVRMode mode;
		private string problem;
		private bool startWanted;
		private Task<string> starting;
		private bool rendering;
		private Camera renderCamera;
		private bool cameraWasEnabled;
		private Coroutine renderLoop;

		private readonly RenderTexture[] eyeRender = new RenderTexture[2];
		private readonly RenderTexture[] eyeOut = new RenderTexture[2];
		private readonly IntPtr[] eyeHandle = new IntPtr[2];
		private RenderTexture mirror;
		private Vector2Int eyeSize;
		private int eyeMsaa;
		private bool eyeSeeThrough;
		private bool eyeCopied; // what is handed over is a copy of the render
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
		private bool swapped; // SwapSides, as this frame is drawn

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
			get => Mathf.Clamp(PlayerPrefs.GetInt("VR_SCALE", Headset != null ? 2 : 1), 0, Scales.Length - 1);
			set => PlayerPrefs.SetInt("VR_SCALE", Mathf.Clamp(value, 0, Scales.Length - 1));
		}

		/// <summary>The right stick turns for as long as it is pushed; off: by <see cref="SnapTurnDegrees"/> a flick, which makes fewer people dizzy.</summary>
		public bool SmoothTurn
		{
			get => PlayerPrefs.GetInt("VR_SMOOTH_TURN", 0) != 0;
			set => PlayerPrefs.SetInt("VR_SMOOTH_TURN", value ? 1 : 0);
		}

		/// <summary>World units per real metre: head movements and the eyes' distance are scaled by it (1 = real size).</summary>
		public float WorldScale { get; protected set; } = 1f;

		/// <summary>The name of where the body is (the app's spot), for the status line; null when there is none.</summary>
		public virtual string SpotLabel => null;

		/// <summary>What the VR row shows under the mode buttons: starting, the error, or the headset and spot.</summary>
		public string StatusText
		{
			get
			{
				if (problem != null) return problem;
				if (mode == ReSekaiVRMode.Off) return null;
				if (!rendering) return mode == ReSekaiVRMode.Headset ? "正在等头显…" : "正在启动 SteamVR…（第一次要十几秒）";
				string where = SpotLabel ?? "";
				string eyes = $"每只眼 {eyeSize.x}×{eyeSize.y}，{1f / Mathf.Max(1e-3f, smoothedFrameSec):F0} 帧/秒";
				if (mode == ReSekaiVRMode.Preview) return $"位置：{where}；{eyes}";
				string headset = hmdValid ? $"头显 {refreshHz:F0} Hz" : mode == ReSekaiVRMode.Headset ? "头显没有位置" : "头显没有位置（看看 SteamVR 窗口）";
				return $"位置：{where}；{headset}；{eyes}";
			}
		}

		/// <summary>The head among the things as they are seen; with <see cref="SwapSides"/> the scene has it on the other side (<see cref="ToScene(Vector3)"/>).</summary>
		public Vector3 HeadPosition => rigPosition + Quaternion.Euler(0f, rigYaw, 0f) * (hmdPosition * WorldScale);

		public Quaternion HeadRotation => Quaternion.Euler(0f, rigYaw, 0f) * hmdRotation;

		/// <summary>The headset in its tracking space (metres; y is the height above the floor). Zero in the preview.</summary>
		protected Vector3 HmdLocalPosition => hmdPosition;

		/// <summary>The camera the eyes are rendered with, while rendering.</summary>
		protected Camera RenderCamera => renderCamera;

		// ------------------------------------------------------------------ the app's part

		/// <summary>The app's camera: its settings, effects and culling are what the eyes see.</summary>
		protected abstract Camera EyeCamera { get; }

		/// <summary>Why VR cannot start now (shown under the mode buttons), or null.</summary>
		protected virtual string CannotStart() => null;

		/// <summary>Checked every frame while on: false switches VR off, with <paramref name="reason"/> shown (null: nothing).</summary>
		protected virtual bool KeepRunning(out string reason)
		{
			reason = null;
			return true;
		}

		/// <summary>The eyes start: the camera's own render is already off.</summary>
		protected virtual void OnRenderingStarted(Camera camera)
		{
		}

		/// <summary>The eyes stopped where the head was (looking level at <paramref name="yaw"/>); the camera renders again.</summary>
		protected virtual void OnRenderingStopped(Vector3 head, float yaw)
		{
		}

		/// <summary>The first headset pose is in (and on <see cref="Recenter"/>): put the head somewhere with <see cref="PlaceHead"/>.</summary>
		protected abstract void PlaceAtStart();

		/// <summary>Shows the eyes in the window (null: the app's own picture again).</summary>
		protected virtual void ShowMirror(Texture eyes)
		{
		}

		/// <summary>Anti-aliasing samples for the eye pictures.</summary>
		protected virtual int EyeMsaa => 1;

		/// <summary>The room shows wherever the eye pictures are transparent (<see cref="CopyEye"/> writes how much).</summary>
		public virtual bool SeeThrough => false;

		/// <summary>
		/// Left and right of the whole scene swapped, as in a dance mirror. Flipping the eye pictures alone would turn the view
		/// against the head and swap near and far. Here the eyes are drawn from their mirror image on the other side of the
		/// scene's middle (x = 0), and those pictures flipped: a mirrored scene, seen from where the head really is.
		/// </summary>
		protected virtual bool SwapSides => false;

		/// <summary>An eye's render into the picture that is handed over: resolved, left and right swapped (<paramref name="flip"/>), and with <see cref="SeeThrough"/> its transparency.</summary>
		protected virtual void CopyEye(RenderTexture render, RenderTexture picture, bool flip)
		{
			if (flip) Graphics.Blit(render, picture, new Vector2(-1f, 1f), new Vector2(1f, 0f));
			else Graphics.Blit(render, picture);
		}

		/// <summary>Right before both eyes render (after the frame's own renders).</summary>
		protected virtual void BeginEyes(Camera camera)
		{
		}

		/// <summary>Right after both eyes rendered.</summary>
		protected virtual void EndEyes(Camera camera)
		{
		}

		/// <summary>After this frame's keys and controllers, before the camera is put at the head.</summary>
		protected virtual void AfterInput(float dt)
		{
		}

		/// <summary>Between the frames the camera stays at the head: whatever reads it (looks at it, follows it) sees the head.</summary>
		protected virtual void PlaceCamera(Vector3 head, Quaternion turn)
		{
			if (renderCamera != null) renderCamera.transform.SetPositionAndRotation(head, turn);
		}

		/// <summary>The keys must be left alone (a field is typed in, a dialog is open).</summary>
		protected virtual bool InputLocked => false;

		/// <summary>The pointer is over the app's own panel: a drag starting there does not turn the head.</summary>
		protected virtual bool PointerOverUi(Vector2 screenPosition) => false;

		/// <summary>WASD and E/Q move the rig (false: the app reads them itself, e.g. to walk a character).</summary>
		protected virtual bool KeysMoveBody => true;

		/// <summary>The sticks, every frame the controllers are read: <paramref name="walk"/> from the left (x right, y ahead), <paramref name="rise"/> from the right.</summary>
		protected virtual void StickMove(Vector2 walk, float rise, float dt)
		{
			if (walk != Vector2.zero || rise != 0f)
			{
				float speed = StickSpeed * walk.magnitude;
				Move(new Vector3(walk.x * speed, rise * RiseSpeed, walk.y * speed) * (dt * WorldScale));
			}
		}

		/// <summary>Buttons that went down this frame on a hand (0 left, 1 right), besides the shared ones (B: next spot, left stick: back to the start).</summary>
		protected virtual void OnButtonsPressed(int hand, ulong pressed)
		{
		}

		/// <summary>Goes to the next place (or the previous one with -1).</summary>
		public virtual void NextSpot(int step = 1)
		{
		}

		/// <summary>Back to where the current place starts.</summary>
		public virtual void Recenter()
		{
			if (rendering) PlaceAtStart();
		}

		// ------------------------------------------------------------------ switching

		public void SetMode(ReSekaiVRMode wanted)
		{
			if (wanted == mode) return;
			problem = null;
			if (wanted != ReSekaiVRMode.Off)
			{
				problem = !Supported ? "只有 Windows 版能用 VR"
					: (Headset != null) != (wanted == ReSekaiVRMode.Headset) ? "这台设备不能用这种方式" : CannotStart();
				if (problem != null) return;
			}
			StopRendering();
			if (mode == ReSekaiVRMode.SteamVR) StopSteamVR();
			mode = wanted;
			if (mode == ReSekaiVRMode.Preview) StartRendering();
			else if (mode == ReSekaiVRMode.SteamVR) startWanted = true;
		}

		protected void Off(string reason)
		{
			SetMode(ReSekaiVRMode.Off);
			problem = reason;
		}

		private void StartRendering()
		{
			Camera camera = EyeCamera;
			if (camera == null)
			{
				Off("没有可以渲染的镜头");
				return;
			}
			renderCamera = camera;
			cameraWasEnabled = camera.enabled;
			camera.enabled = false;
			previewPitch = 0f;
			placePending = true;
			swapped = SwapSides;
			dragging = false;
			turnArmed = true;
			Array.Clear(lastButtons, 0, 2);
			OnRenderingStarted(camera);
			rendering = true;
			EnsureTargets();
			ShowMirror(mirror);
			if (mode == ReSekaiVRMode.Headset) Headset.DrawEyes = RenderEyes;
			else renderLoop = StartCoroutine(RenderLoop());
		}

		private void StopRendering()
		{
			if (!rendering) return;
			rendering = false;
			if (renderLoop != null) StopCoroutine(renderLoop);
			renderLoop = null;
			if (Headset != null) Headset.DrawEyes = null;
			Vector3 head = ToScene(HeadPosition);
			float yaw = ToScene(HeadRotation).eulerAngles.y;
			ShowMirror(null);
			if (renderCamera != null)
			{
				renderCamera.ResetProjectionMatrix();
				renderCamera.enabled = cameraWasEnabled;
			}
			OnRenderingStopped(head, yaw);
			renderCamera = null;
			ReleaseTargets();
		}

		// ------------------------------------------------------------------ frame

		protected virtual void LateUpdate()
		{
			if (mode == ReSekaiVRMode.Off) return;
			if (!KeepRunning(out string reason))
			{
				Off(reason);
				return;
			}
			if (mode == ReSekaiVRMode.SteamVR && !rendering)
			{
				ContinueStarting();
				if (!rendering) return;
			}
			if (mode == ReSekaiVRMode.Headset && Headset == null)
			{
				Off("头显断开了");
				return;
			}
			if (mode == ReSekaiVRMode.Headset && !rendering)
			{
				if (!Headset.Ready) return;
				hmdValid = false;
				StartRendering();
				if (!rendering) return;
			}
			float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
			smoothedFrameSec = Mathf.Lerp(smoothedFrameSec, Time.unscaledDeltaTime, 0.05f);
			if (mode == ReSekaiVRMode.SteamVR)
			{
				if (!PollEvents()) return;
				ReadHeadset();
			}
			else if (mode == ReSekaiVRMode.Headset)
			{
				// Not tracked for a moment (or the headset is off): the last pose stays.
				refreshHz = Headset.RefreshHz;
				if (Headset.ReadEyes(eyeTan, eyeOffset, eyeTurn, out Vector3 position, out Quaternion turn))
				{
					hmdPosition = position;
					hmdRotation = turn;
					hmdValid = true;
				}
			}
			else
			{
				hmdPosition = Vector3.zero;
				hmdRotation = Quaternion.Euler(previewPitch, 0f, 0f);
				hmdValid = true;
			}
			if (SwapSides != swapped) ChangeSides();
			if (placePending && hmdValid)
			{
				PlaceAtStart();
				placePending = false;
			}
			// On the headset itself the pointer is a controller on the app's screen: it must not turn the body.
			if (mode != ReSekaiVRMode.Headset) HandleKeyboardAndMouse(dt);
			if (mode != ReSekaiVRMode.Preview) HandleControllers(dt);
			AfterInput(dt);
			PlaceCamera(ToScene(HeadPosition), ToScene(HeadRotation));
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
			Camera camera = renderCamera;
			if (camera == null || !hmdValid) return;
			EnsureTargets();
			Transform t = camera.transform;
			RenderTexture savedTarget = camera.targetTexture;
			Vector3 head = HeadPosition;
			Quaternion turn = HeadRotation;
			BeginEyes(camera);
			try
			{
				for (int eye = 0; eye < 2; eye++)
				{
					Vector4 tan = eyeTan[eye];
					if (swapped) tan = new Vector4(-tan.y, -tan.x, tan.z, tan.w);
					camera.targetTexture = eyeRender[eye];
					camera.projectionMatrix = Projection(tan, camera.nearClipPlane, camera.farClipPlane);
					t.SetPositionAndRotation(ToScene(head + turn * (eyeOffset[eye] * WorldScale)), ToScene(turn * eyeTurn[eye]));
					camera.Render();
					if (eyeCopied) CopyEye(eyeRender[eye], eyeOut[eye], swapped);
				}
			}
			finally
			{
				t.SetPositionAndRotation(ToScene(head), ToScene(turn));
				camera.ResetProjectionMatrix();
				camera.targetTexture = savedTarget;
				EndEyes(camera);
			}
			if (mode != ReSekaiVRMode.Headset || Headset.ScreenShown) DrawMirror();
			if (mode == ReSekaiVRMode.Headset) Headset.Submit(eyeHandle[0], eyeHandle[1], eyeSize, eyeSeeThrough);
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

		/// <summary>
		/// Both eyes side by side: what the window shows. On a headset's own screen the left one, as a flat picture. From the
		/// renders themselves: what is handed over can be transparent. With <see cref="SwapSides"/> the app flips the whole
		/// window picture, so the eyes change places here to end up on their own sides.
		/// </summary>
		private void DrawMirror()
		{
			RenderTexture previous = RenderTexture.active;
			RenderTexture.active = mirror;
			GL.PushMatrix();
			GL.LoadPixelMatrix(0f, mirror.width, mirror.height, 0f);
			float each = mirror.width / (float)MirrorEyes;
			for (int eye = 0; eye < MirrorEyes; eye++) Graphics.DrawTexture(new Rect(each * (swapped ? MirrorEyes - 1 - eye : eye), 0f, each, mirror.height), eyeRender[eye]);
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
			if (mode != ReSekaiVRMode.Preview)
			{
				Vector2Int full = mode == ReSekaiVRMode.Headset ? Headset.EyeSize : headsetSize;
				size = new Vector2Int(Even(full.x * scale), Even(full.y * scale));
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
			int msaa = Mathf.Max(1, EyeMsaa);
			bool seeThrough = SeeThrough;
			// The compositor gets a plain texture: which one an MSAA target hands out is not certain on OpenGL.
			bool copied = msaa > 1 || seeThrough || swapped;
			if (eyeOut[0] != null && size == eyeSize && msaa == eyeMsaa && seeThrough == eyeSeeThrough && copied == eyeCopied) return;
			ReleaseTargets();
			eyeSize = size;
			eyeMsaa = msaa;
			eyeSeeThrough = seeThrough;
			eyeCopied = copied;
			for (int eye = 0; eye < 2; eye++)
			{
				eyeRender[eye] = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32) { name = "ReSekaiVREye", antiAliasing = msaa };
				eyeRender[eye].Create();
				if (copied)
				{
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
			mirror = new RenderTexture(Even(size.x * MirrorEyes * shrink), Even(size.y * shrink), 0, RenderTextureFormat.ARGB32) { name = "ReSekaiVRMirror" };
			mirror.Create();
			if (rendering) ShowMirror(mirror);
		}

		private int MirrorEyes => mode == ReSekaiVRMode.Headset ? 1 : 2;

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

		// ------------------------------------------------------------------ the body

		/// <summary>Puts the head at <paramref name="eyes"/> in the scene, the view level and turned to <paramref name="yaw"/>.</summary>
		protected void PlaceHead(Vector3 eyes, float yaw)
		{
			PlaceBody(ToScene(eyes), swapped ? -yaw : yaw);
			previewPitch = 0f;
			if (mode == ReSekaiVRMode.Preview) hmdRotation = Quaternion.identity;
		}

		/// <summary>The body so that the head is at <paramref name="head"/> and faces <paramref name="yaw"/>, as things are seen.</summary>
		private void PlaceBody(Vector3 head, float yaw)
		{
			rigYaw = Mathf.Repeat(yaw - LevelYaw(hmdRotation, 0f), 360f);
			rigPosition = head - Quaternion.Euler(0f, rigYaw, 0f) * (hmdPosition * WorldScale);
		}

		/// <summary><see cref="SwapSides"/> changed: the head keeps its place in the scene, so what is ahead stays ahead and only turns round.</summary>
		private void ChangeSides()
		{
			swapped = !swapped;
			PlaceBody(Reflect(HeadPosition), -LevelYaw(HeadRotation, rigYaw));
		}

		/// <summary>Where something seen at <paramref name="p"/> is in the scene, and the other way round.</summary>
		private Vector3 ToScene(Vector3 p) => swapped ? Reflect(p) : p;

		private Quaternion ToScene(Quaternion q) => swapped ? new Quaternion(q.x, -q.y, -q.z, q.w) : q;

		private static Vector3 Reflect(Vector3 p) => new Vector3(-p.x, p.y, p.z);

		/// <summary>The way a turn looks along the floor, in degrees; <paramref name="straightUp"/> when it looks straight up or down.</summary>
		private static float LevelYaw(Quaternion turn, float straightUp)
		{
			Vector3 forward = Vector3.ProjectOnPlane(turn * Vector3.forward, Vector3.up);
			return forward.sqrMagnitude > 1e-6f ? Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg : straightUp;
		}

		/// <summary>Carries the whole body (and the head with it) by <paramref name="delta"/>, in world units.</summary>
		protected void ShiftBody(Vector3 delta)
		{
			rigPosition += delta;
		}

		/// <summary>Turns the body round the head.</summary>
		public void Turn(float degrees)
		{
			Vector3 head = HeadPosition;
			rigYaw = Mathf.Repeat(rigYaw + degrees, 360f);
			rigPosition = head - Quaternion.Euler(0f, rigYaw, 0f) * (hmdPosition * WorldScale);
		}

		/// <summary>Moves along the view, level: x to the right, y up, z ahead (world units).</summary>
		public void Move(Vector3 local)
		{
			rigPosition += Quaternion.Euler(0f, LevelYaw(HeadRotation, rigYaw), 0f) * new Vector3(local.x, 0f, local.z) + Vector3.up * local.y;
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
			// The app locks the keys while a field is typed in or a dialog is open.
			if (InputLocked)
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
			if (move != Vector3.zero && KeysMoveBody)
			{
				float rate = 1f;
				if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) rate *= 2.5f;
				if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) rate *= 0.35f;
				Move(new Vector3(move.x * MoveSpeed, move.y * RiseSpeed, move.z * MoveSpeed) * (rate * dt * WorldScale));
			}
			if (Input.GetKeyDown(KeyCode.Tab)) NextSpot(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? -1 : 1);
			if (Input.GetKeyDown(KeyCode.R)) Recenter();

			Vector3 mouse = Input.mousePosition;
			if (Input.GetMouseButtonDown(0) && !PointerOverUi(mouse))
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

		// ------------------------------------------------------------------ remote control

		/// <summary>The remote control's vr reply, the same fields in every app (an app adds its own after them).</summary>
		public JObject StatusJson()
		{
			Vector3 head = HeadPosition;
			Vector3 angles = HeadRotation.eulerAngles;
			return new JObject
			{
				["mode"] = mode.ToString().ToLowerInvariant(), ["rendering"] = rendering, ["status"] = StatusText,
				["eye_size"] = new JArray(eyeSize.x, eyeSize.y), ["fps"] = Math.Round(FramesPerSecond, 1),
				["refresh_hz"] = RefreshHz, ["headset_tracked"] = HeadsetTracked,
				["hands"] = new JArray(HandConnected(0), HandConnected(1)),
				["submitted"] = SubmittedFrames, ["submit_error"] = LastSubmitError, ["spot"] = SpotLabel,
				["head"] = new JArray(Math.Round(head.x, 3), Math.Round(head.y, 3), Math.Round(head.z, 3)),
				["head_yaw"] = Math.Round(angles.y, 1), ["head_pitch"] = Math.Round(Mathf.DeltaAngle(0f, angles.x), 1)
			};
		}

		/// <summary>Both eyes as the window shows them, as a JPG <paramref name="width"/> wide (call after the frame's end); null when off.</summary>
		public byte[] MirrorJpg(int width)
		{
			Texture source = Mirror;
			if (source == null) return null;
			width = Mathf.Clamp(width, 320, 2560);
			int height = Mathf.Max(2, Mathf.RoundToInt(width * (float)source.height / source.width));
			RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
			var picture = new Texture2D(width, height, TextureFormat.RGB24, false);
			try
			{
				Graphics.Blit(source, target);
				RenderTexture previous = RenderTexture.active;
				RenderTexture.active = target;
				picture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
				RenderTexture.active = previous;
				return picture.EncodeToJPG(85);
			}
			finally
			{
				RenderTexture.ReleaseTemporary(target);
				Destroy(picture);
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

		public float RefreshHz => mode >= ReSekaiVRMode.SteamVR ? refreshHz : 0f;

		public bool HeadsetTracked => mode >= ReSekaiVRMode.SteamVR && hmdValid;

		public bool HandConnected(int hand) => mode >= ReSekaiVRMode.SteamVR && handConnected[hand];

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
			if (mode == ReSekaiVRMode.SteamVR && !system.IsInputAvailable()) return;
			Vector2 leftStick = Vector2.zero, rightStick = Vector2.zero;
			for (int hand = 0; hand < 2; hand++)
			{
				handConnected[hand] = mode == ReSekaiVRMode.Headset ? Headset.ReadHand(hand, out Vector2 stick, out ulong down) : ReadSteamHand(hand, out stick, out down);
				if (!handConnected[hand])
				{
					lastButtons[hand] = 0;
					continue;
				}
				ulong pressed = down & ~lastButtons[hand];
				lastButtons[hand] = down;
				if (hand == 0) leftStick = stick;
				else rightStick = stick;
				// SteamVR's legacy bindings: A and X are button A, B and Y the application menu, the stick axis 0.
				if (hand == 1 && Pressed(pressed, EVRButtonId.k_EButton_ApplicationMenu)) NextSpot();
				if (hand == 0 && Pressed(pressed, EVRButtonId.k_EButton_SteamVR_Touchpad)) Recenter();
				if (pressed != 0) OnButtonsPressed(hand, pressed);
			}
			Vector2 right = DeadZone(rightStick);
			bool aside = Mathf.Abs(right.x) > Mathf.Abs(right.y);
			StickMove(DeadZone(leftStick), aside ? 0f : right.y, dt);
			if (SmoothTurn)
			{
				if (aside) Turn(right.x * Mathf.Abs(right.x) * SmoothTurnDegrees * dt);
				return;
			}
			// A flick to the side turns once; the stick has to come back before the next.
			if (Mathf.Abs(rightStick.x) < 0.3f) turnArmed = true;
			else if (turnArmed && Mathf.Abs(rightStick.x) > 0.7f && Mathf.Abs(rightStick.x) > Mathf.Abs(rightStick.y))
			{
				Turn(Mathf.Sign(rightStick.x) * SnapTurnDegrees);
				turnArmed = false;
			}
		}

		private bool ReadSteamHand(int hand, out Vector2 stick, out ulong buttons)
		{
			uint index = system.GetTrackedDeviceIndexForControllerRole(hand == 0 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
			var state = new VRControllerState_t();
			bool connected = index != OpenVR.k_unTrackedDeviceIndexInvalid
				&& system.GetControllerState(index, ref state, (uint)Marshal.SizeOf(typeof(VRControllerState_t)));
			stick = new Vector2(state.rAxis0.x, state.rAxis0.y);
			buttons = state.ulButtonPressed;
			return connected;
		}

		protected static bool Pressed(ulong buttons, EVRButtonId id) => (buttons & (1UL << (int)id)) != 0;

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

		protected virtual void OnDisable()
		{
			if (mode != ReSekaiVRMode.Off) SetMode(ReSekaiVRMode.Off);
		}
	}
}
