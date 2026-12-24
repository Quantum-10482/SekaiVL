using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using Valve.VR;
using static ReSekai.OpenXR;

namespace ReSekai
{
	/// <summary>
	/// SekaiVL on a Quest. The app talks to OpenXR itself: Unity's own XR would need multiview versions of the game's
	/// shaders, which do not exist. The live is what <see cref="ReSekaiVRBase"/> draws for each eye; the app's flat screen
	/// (list, downloads, player controls) hangs in the room as a panel, see <see cref="ReSekaiQuestPanel"/>.
	///
	/// A frame: the main thread waits for the headset (xrWaitFrame) and reads the controllers first thing in Update; the
	/// poses are asked for when the player places the camera, for the moment this frame will be shown; the eyes are drawn at
	/// the end of the frame; the render thread, which holds the OpenGL context, copies them into the headset's images and
	/// hands them over with exactly the poses they were drawn from. Every frame waited for is begun and ended.
	///
	/// On phones none of this is created and the OpenXR loader is never opened.
	/// </summary>
	[DefaultExecutionOrder(-32000)]
	public sealed unsafe class ReSekaiQuest : MonoBehaviour, IReSekaiHeadset
	{
		private const int EventCreate = 0x515E00;
		private const int EventBeginFrame = 0x515E01;
		private const int EventEndSession = 0x515E02;
		private const int EventEndFrame = 0x515E10; // + frame slot

		private sealed class Frame
		{
			public long DisplayTime;
			public bool Eyes;
			public bool SeeThrough;
			public Vector2Int EyeSize;
			public readonly uint[] EyeTexture = new uint[2];
			public readonly XrPosef[] EyePose = new XrPosef[2];
			public readonly XrFovf[] EyeFov = new XrFovf[2];
			public bool Panel;
			public uint PanelTexture;
			public XrPosef PanelPose;
			public XrExtent2Df PanelSize;
		}

		private sealed class Swapchain
		{
			public ulong Handle;
			public uint[] Images;
			public int Width;
			public int Height;
		}

		private static ReSekaiQuest self;
		private delegate void RenderEvent(int id);
		private static readonly RenderEvent renderEvent = OnRenderEvent;
		private static readonly IntPtr renderEventPointer = Marshal.GetFunctionPointerForDelegate(renderEvent);

		private AndroidJavaObject activity;
		private ulong instance;
		private ulong systemId;
		private ulong session;
		private ulong space;
		private Vector2Int eyeSize;
		private bool canSeeThrough;
		private readonly Swapchain[] eyeChains = new Swapchain[2];
		private Swapchain panelChain;
		private volatile bool created;
		private volatile string problem; // set on either thread
		private bool gaveUp;

		private bool mayBegin; // the headset is ready for the session
		private bool sessionRunning;
		private bool framePending; // waited for, not yet ended
		private long displayTime;
		private bool shouldRender;
		private bool located;
		private bool tracked; // the head has been seen since the session began
		private readonly XrPosef[] viewPose = new XrPosef[2];
		private readonly XrFovf[] viewFov = new XrFovf[2];
		private Vector3 headPosition = new Vector3(0f, 1.6f, 0f);
		private float halfEyes = 0.032f; // half the distance between them
		private Quaternion headTurn = Quaternion.identity;

		private readonly Frame[] frames = { new Frame(), new Frame(), new Frame(), new Frame() };
		private int slot;
		private Action drawEyes;
		private ReSekaiQuestPanel panel;
		private bool menuWasDown;
		private readonly bool[] stickTaken = new bool[2]; // by the panel, to scroll

		private ulong actionSet;
		private readonly ulong[] handPaths = new ulong[2];
		private ulong stickAction, stickClickAction, primaryAction, secondaryAction, menuAction, triggerAction, gripAction, aimAction;
		private readonly ulong[] aimSpaces = new ulong[2];

		public bool Ready => sessionRunning && tracked;

		public bool CanSeeThrough => canSeeThrough;

		public bool ScreenShown => panel != null && panel.Shown;

		public Vector2Int EyeSize => eyeSize;

		public float RefreshHz { get; private set; } = 72f;

		public Action DrawEyes { set => drawEyes = value; }

#if UNITY_ANDROID && !UNITY_EDITOR
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Boot()
		{
			using (var build = new AndroidJavaClass("android.os.Build"))
			{
				string maker = build.GetStatic<string>("MANUFACTURER");
				if (maker != "Oculus" && maker != "Meta") return;
			}
			var host = new GameObject("ReSekaiQuest");
			DontDestroyOnLoad(host);
			host.AddComponent<ReSekaiQuest>();
		}
#endif

		private void Awake()
		{
			self = this;
			try
			{
				CreateInstance();
				CreateActions();
			}
			catch (Exception e)
			{
				GiveUp(e.Message);
				return;
			}
			// The flat screen has the panel's shape, so nothing is stretched and a touch lands where the ray points.
			Screen.SetResolution(ReSekaiQuestPanel.Width, ReSekaiQuestPanel.Height, true);
			panel = new ReSekaiQuestPanel(activity);
			GL.IssuePluginEvent(renderEventPointer, EventCreate);
			StartCoroutine(EndFrames());
		}

		/// <summary>The headset shows an app like this in VR or not at all: it closes instead of loading for ever, and leaves the reason in its folder.</summary>
		private void GiveUp(string why)
		{
			gaveUp = true;
			enabled = false;
			if (ReferenceEquals(ReSekaiVRBase.Headset, this)) ReSekaiVRBase.Headset = null;
			Debug.LogError("[Quest] VR 无法运行：" + why);
			try
			{
				File.WriteAllText(System.IO.Path.Combine(Application.persistentDataPath, "quest-error.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {Application.version} {SystemInfo.deviceModel}\n{why}\n");
			}
			catch (Exception e)
			{
				Debug.LogException(e);
			}
			Application.Quit();
		}

		private static readonly HashSet<string> noted = new HashSet<string>();

		/// <summary>For the calls of every frame: the first failure of each goes to the log. True when it worked.</summary>
		private static bool Worked(int result, string what)
		{
			if (result >= 0) return true;
			lock (noted)
			{
				if (noted.Add(what)) Debug.LogWarning($"[Quest] {what}：OpenXR 错误 {result}");
			}
			return false;
		}

		private static void Check(int result, string what)
		{
			if (result < 0) throw new InvalidOperationException($"{what}：OpenXR 错误 {result}");
		}

		// ------------------------------------------------------------------ start (main thread)

		private void CreateInstance()
		{
			using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer")) activity = player.GetStatic<AndroidJavaObject>("currentActivity");
			IntPtr vm = AndroidJNI.GetJavaVM();
			// The loader finds the headset's OpenXR through the app's context.
			var initialize = Resolve<XrInitializeLoaderKHR>(0, "xrInitializeLoaderKHR");
			if (initialize == null) throw new InvalidOperationException("OpenXR 加载库不完整");
			var loader = new XrLoaderInitInfoAndroidKHR { type = XR_TYPE_LOADER_INIT_INFO_ANDROID_KHR, applicationVM = vm, applicationContext = activity.GetRawObject() };
			Check(initialize(&loader), "初始化");

			var android = new XrInstanceCreateInfoAndroidKHR { type = XR_TYPE_INSTANCE_CREATE_INFO_ANDROID_KHR, applicationVM = vm, applicationActivity = activity.GetRawObject() };
			var info = new XrInstanceCreateInfo { type = XR_TYPE_INSTANCE_CREATE_INFO, next = &android, apiVersion = OpenXR.ApiVersion, applicationVersion = 1, enabledExtensionCount = 2 };
			SetName(info.applicationName, 128, Application.productName);
			SetName(info.engineName, 128, "Unity");
			byte* gles = stackalloc byte[64], create = stackalloc byte[64];
			SetName(gles, 64, "XR_KHR_opengl_es_enable");
			SetName(create, 64, "XR_KHR_android_create_instance");
			byte** extensions = stackalloc byte*[2];
			extensions[0] = gles;
			extensions[1] = create;
			info.enabledExtensionNames = extensions;
			Check(xrCreateInstance(&info, out instance), "创建实例");

			var system = new XrSystemGetInfo { type = XR_TYPE_SYSTEM_GET_INFO, formFactor = XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY };
			Check(xrGetSystem(instance, &system, out systemId), "查找头显");

			XrViewConfigurationView* views = stackalloc XrViewConfigurationView[2];
			views[0] = views[1] = new XrViewConfigurationView { type = XR_TYPE_VIEW_CONFIGURATION_VIEW };
			Check(xrEnumerateViewConfigurationViews(instance, systemId, XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 2, out _, views), "读取画面尺寸");
			eyeSize = new Vector2Int(EyeLength(views[0].recommendedImageRectWidth, views[0].maxImageRectWidth), EyeLength(views[0].recommendedImageRectHeight, views[0].maxImageRectHeight));

			int* modes = stackalloc int[8];
			if (xrEnumerateEnvironmentBlendModes(instance, systemId, XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 8, out uint count, modes) >= 0)
			{
				for (int i = 0; i < count; i++) canSeeThrough |= modes[i] == XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND;
			}
		}

		/// <summary>What the headset asks for, but the sharpest setting has to fit into its largest image.</summary>
		private static int EyeLength(uint wanted, uint largest) => Mathf.Min((int)wanted, (int)((largest - 2) / ReSekaiVRBase.MaxScale));

		private ulong Path(string text)
		{
			Check(xrStringToPath(instance, text, out ulong path), text);
			return path;
		}

		/// <summary>An action both hands have, told apart by the hand's path.</summary>
		private ulong MakeAction(string name, int type)
		{
			var info = new XrActionCreateInfo { type = XR_TYPE_ACTION_CREATE_INFO, actionType = type, countSubactionPaths = 2 };
			SetName(info.actionName, 64, name);
			SetName(info.localizedActionName, 128, name);
			fixed (ulong* hands = handPaths)
			{
				info.subactionPaths = hands;
				Check(xrCreateAction(actionSet, &info, out ulong action), name);
				return action;
			}
		}

		private void CreateActions()
		{
			handPaths[0] = Path("/user/hand/left");
			handPaths[1] = Path("/user/hand/right");
			var set = new XrActionSetCreateInfo { type = XR_TYPE_ACTION_SET_CREATE_INFO };
			SetName(set.actionSetName, 64, "player");
			SetName(set.localizedActionSetName, 128, "Player");
			Check(xrCreateActionSet(instance, &set, out actionSet), "手柄");
			stickAction = MakeAction("stick", XR_ACTION_TYPE_VECTOR2F_INPUT);
			stickClickAction = MakeAction("stick_click", XR_ACTION_TYPE_BOOLEAN_INPUT);
			primaryAction = MakeAction("primary", XR_ACTION_TYPE_BOOLEAN_INPUT);
			secondaryAction = MakeAction("secondary", XR_ACTION_TYPE_BOOLEAN_INPUT);
			menuAction = MakeAction("menu", XR_ACTION_TYPE_BOOLEAN_INPUT);
			triggerAction = MakeAction("trigger", XR_ACTION_TYPE_FLOAT_INPUT);
			gripAction = MakeAction("grip", XR_ACTION_TYPE_FLOAT_INPUT);
			aimAction = MakeAction("aim", XR_ACTION_TYPE_POSE_INPUT);

			const string left = "/user/hand/left/input/", right = "/user/hand/right/input/";
			(ulong, string)[] wanted =
			{
				(stickAction, left + "thumbstick"), (stickAction, right + "thumbstick"),
				(stickClickAction, left + "thumbstick/click"), (stickClickAction, right + "thumbstick/click"),
				(primaryAction, left + "x/click"), (primaryAction, right + "a/click"),
				(secondaryAction, left + "y/click"), (secondaryAction, right + "b/click"),
				(menuAction, left + "menu/click"),
				(triggerAction, left + "trigger/value"), (triggerAction, right + "trigger/value"),
				(gripAction, left + "squeeze/value"), (gripAction, right + "squeeze/value"),
				(aimAction, left + "aim/pose"), (aimAction, right + "aim/pose"),
			};
			XrActionSuggestedBinding* bindings = stackalloc XrActionSuggestedBinding[wanted.Length];
			for (int i = 0; i < wanted.Length; i++) bindings[i] = new XrActionSuggestedBinding { action = wanted[i].Item1, binding = Path(wanted[i].Item2) };
			var suggested = new XrInteractionProfileSuggestedBinding
			{
				type = XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING, interactionProfile = Path("/interaction_profiles/oculus/touch_controller"),
				countSuggestedBindings = (uint)wanted.Length, suggestedBindings = bindings
			};
			Check(xrSuggestInteractionProfileBindings(instance, &suggested), "手柄按键");
		}

		// ------------------------------------------------------------------ frame (main thread)

		private void Update()
		{
			if (problem != null)
			{
				if (!gaveUp) GiveUp(problem);
				return;
			}
			if (!created) return;
			if (!ReferenceEquals(ReSekaiVRBase.Headset, this)) ReSekaiVRBase.Headset = this;
			PollEvents();
			if (mayBegin && !sessionRunning)
			{
				var begin = new XrSessionBeginInfo { type = XR_TYPE_SESSION_BEGIN_INFO, primaryViewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO };
				sessionRunning = Worked(xrBeginSession(session, &begin), "xrBeginSession");
				tracked = false;
			}
			if (!sessionRunning) return;
			// The headset sets the pace. The player's own rate would only drop frames, and the hair and skirts step with it.
			if (Time.captureDeltaTime == 0f)
			{
				QualitySettings.vSyncCount = 0;
				Application.targetFrameRate = 200;
				UTJ.SpringManager.FollowFrameTime = true;
			}
			// A frame that did not reach its end (a pause in between) still has to be ended.
			if (framePending) EndFrame(false);
			var wait = new XrEmptyInfo { type = XR_TYPE_FRAME_WAIT_INFO };
			var state = new XrFrameState { type = XR_TYPE_FRAME_STATE };
			if (!Worked(xrWaitFrame(session, &wait, &state), "xrWaitFrame")) return;
			framePending = true;
			located = false;
			displayTime = state.predictedDisplayTime;
			shouldRender = state.shouldRender != 0;
			if (state.predictedDisplayPeriod > 0) RefreshHz = 1e9f / state.predictedDisplayPeriod;
			GL.IssuePluginEvent(renderEventPointer, EventBeginFrame);
			SyncActions();
			DrivePanel();
		}

		private void PollEvents()
		{
			var data = new XrEventDataBuffer();
			while (true)
			{
				data.type = XR_TYPE_EVENT_DATA_BUFFER;
				data.next = null;
				if (xrPollEvent(instance, &data) != XR_SUCCESS) return;
				if (data.type == XR_TYPE_EVENT_DATA_INSTANCE_LOSS_PENDING)
				{
					Application.Quit();
					return;
				}
				if (data.type != XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED) continue;
				int state = ((XrEventDataSessionStateChanged*)&data)->state;
				Debug.Log("[Quest] 会话状态 " + state);
				switch (state)
				{
					case XR_SESSION_STATE_READY:
						mayBegin = true;
						break;
					case XR_SESSION_STATE_STOPPING:
						mayBegin = false;
						if (!sessionRunning) break;
						if (framePending) EndFrame(false);
						sessionRunning = false;
						// After the frames already queued for the render thread.
						GL.IssuePluginEvent(renderEventPointer, EventEndSession);
						break;
					case XR_SESSION_STATE_LOSS_PENDING:
					case XR_SESSION_STATE_EXITING:
						Application.Quit();
						break;
				}
			}
		}

		/// <summary>
		/// Where the eyes will be when this frame is shown; asked once a frame. While the headset only knows how it is turned
		/// (too dark to see where it is), the head turns on the spot.
		/// </summary>
		private void Locate()
		{
			if (located || !framePending) return;
			located = true;
			var info = new XrViewLocateInfo { type = XR_TYPE_VIEW_LOCATE_INFO, viewConfigurationType = XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, displayTime = displayTime, space = space };
			var state = new XrViewState { type = XR_TYPE_VIEW_STATE };
			XrView* views = stackalloc XrView[2];
			views[0] = views[1] = new XrView { type = XR_TYPE_VIEW };
			if (!Worked(xrLocateViews(session, &info, &state, 2, out uint count, views), "xrLocateViews") || count != 2 || (state.viewStateFlags & XR_VIEW_STATE_ORIENTATION_VALID_BIT) == 0) return;
			headTurn = Quaternion.Slerp(ToUnity(views[0].pose.orientation), ToUnity(views[1].pose.orientation), 0.5f);
			if ((state.viewStateFlags & XR_VIEW_STATE_POSITION_VALID_BIT) != 0)
			{
				Vector3 left = ToUnity(views[0].pose.position), right = ToUnity(views[1].pose.position);
				headPosition = (left + right) * 0.5f;
				halfEyes = Vector3.Distance(left, right) * 0.5f;
			}
			else
			{
				views[0].pose.position = ToXr(headPosition + headTurn * new Vector3(-halfEyes, 0f, 0f));
				views[1].pose.position = ToXr(headPosition + headTurn * new Vector3(halfEyes, 0f, 0f));
			}
			for (int eye = 0; eye < 2; eye++)
			{
				viewPose[eye] = views[eye].pose;
				viewFov[eye] = views[eye].fov;
			}
			tracked = true;
		}

		public bool ReadEyes(Vector4[] tangents, Vector3[] offsets, Quaternion[] turns, out Vector3 head, out Quaternion turn)
		{
			Locate();
			head = headPosition;
			turn = headTurn;
			if (!tracked) return false;
			Quaternion back = Quaternion.Inverse(headTurn);
			for (int eye = 0; eye < 2; eye++)
			{
				XrFovf fov = viewFov[eye];
				tangents[eye] = new Vector4(Mathf.Tan(fov.angleLeft), Mathf.Tan(fov.angleRight), Mathf.Tan(fov.angleDown), Mathf.Tan(fov.angleUp));
				offsets[eye] = back * (ToUnity(viewPose[eye].position) - headPosition);
				turns[eye] = back * ToUnity(viewPose[eye].orientation);
			}
			return true;
		}

		public void Submit(IntPtr left, IntPtr right, Vector2Int size, bool seeThrough)
		{
			Frame frame = frames[slot];
			frame.Eyes = true;
			frame.SeeThrough = seeThrough;
			frame.EyeSize = size;
			frame.EyeTexture[0] = (uint)left;
			frame.EyeTexture[1] = (uint)right;
			for (int eye = 0; eye < 2; eye++)
			{
				frame.EyePose[eye] = viewPose[eye];
				frame.EyeFov[eye] = viewFov[eye];
			}
		}

		private IEnumerator EndFrames()
		{
			var endOfFrame = new WaitForEndOfFrame();
			while (true)
			{
				yield return endOfFrame;
				if (framePending) EndFrame(shouldRender);
			}
		}

		/// <summary>Draws what the headset will show and queues the hand-over (nothing to show: an empty frame).</summary>
		private void EndFrame(bool draw)
		{
			Frame frame = frames[slot];
			frame.DisplayTime = displayTime;
			frame.Eyes = frame.Panel = false;
			if (draw)
			{
				try
				{
					Locate();
					bool screen = panel.Shown;
					if (screen) panel.Capture();
					if (tracked) drawEyes?.Invoke();
					if (screen)
					{
						frame.PanelTexture = panel.Draw();
						frame.PanelPose = new XrPosef { position = ToXr(panel.Position), orientation = ToXr(panel.Turn) };
						frame.PanelSize = new XrExtent2Df { width = panel.Size.x, height = panel.Size.y };
						frame.Panel = true;
					}
				}
				catch (Exception e)
				{
					Debug.LogException(e);
				}
			}
			framePending = false;
			GL.IssuePluginEvent(renderEventPointer, EventEndFrame + slot);
			slot = (slot + 1) % frames.Length;
		}

		// ------------------------------------------------------------------ controllers (main thread)

		private void SyncActions()
		{
			var active = new XrActiveActionSet { actionSet = actionSet };
			var info = new XrActionsSyncInfo { type = XR_TYPE_ACTIONS_SYNC_INFO, countActiveActionSets = 1, activeActionSets = &active };
			Worked(xrSyncActions(session, &info), "xrSyncActions");
		}

		private bool Down(ulong action, int hand)
		{
			var info = new XrActionStateGetInfo { type = XR_TYPE_ACTION_STATE_GET_INFO, action = action, subactionPath = handPaths[hand] };
			var state = new XrActionStateBoolean { type = XR_TYPE_ACTION_STATE_BOOLEAN };
			return xrGetActionStateBoolean(session, &info, &state) >= 0 && state.isActive != 0 && state.currentState != 0;
		}

		private float Pull(ulong action, int hand)
		{
			var info = new XrActionStateGetInfo { type = XR_TYPE_ACTION_STATE_GET_INFO, action = action, subactionPath = handPaths[hand] };
			var state = new XrActionStateFloat { type = XR_TYPE_ACTION_STATE_FLOAT };
			return xrGetActionStateFloat(session, &info, &state) >= 0 && state.isActive != 0 ? state.currentState : 0f;
		}

		/// <summary>False when the controller is off.</summary>
		private bool ReadStick(int hand, out Vector2 stick)
		{
			stick = Vector2.zero;
			var info = new XrActionStateGetInfo { type = XR_TYPE_ACTION_STATE_GET_INFO, action = stickAction, subactionPath = handPaths[hand] };
			var state = new XrActionStateVector2f { type = XR_TYPE_ACTION_STATE_VECTOR2F };
			if (xrGetActionStateVector2f(session, &info, &state) < 0 || state.isActive == 0) return false;
			stick = new Vector2(state.currentState.x, state.currentState.y);
			return true;
		}

		public bool ReadHand(int hand, out Vector2 stick, out ulong buttons)
		{
			stick = Vector2.zero;
			buttons = 0;
			if (!sessionRunning || !ReadStick(hand, out stick)) return false;
			if (stickTaken[hand]) stick = Vector2.zero;
			if (Down(primaryAction, hand)) buttons |= 1UL << (int)EVRButtonId.k_EButton_A;
			if (Down(secondaryAction, hand)) buttons |= 1UL << (int)EVRButtonId.k_EButton_ApplicationMenu;
			if (Down(stickClickAction, hand)) buttons |= 1UL << (int)EVRButtonId.k_EButton_SteamVR_Touchpad;
			return true;
		}

		/// <summary>Where a controller points from, in the room. False when it is not tracked.</summary>
		private bool Aim(int hand, out Vector3 position, out Quaternion turn)
		{
			position = Vector3.zero;
			turn = Quaternion.identity;
			var location = new XrSpaceLocation { type = XR_TYPE_SPACE_LOCATION };
			const ulong valid = XR_SPACE_LOCATION_ORIENTATION_VALID_BIT | XR_SPACE_LOCATION_POSITION_VALID_BIT;
			if (xrLocateSpace(aimSpaces[hand], space, displayTime, &location) < 0 || (location.locationFlags & valid) != valid) return false;
			position = ToUnity(location.pose.position);
			turn = ToUnity(location.pose.orientation);
			return true;
		}

		/// <summary>The panel is always there without a live; during one the menu button opens and closes it.</summary>
		private void DrivePanel()
		{
			Locate();
			if (!tracked) return;
			bool menu = Down(menuAction, 0);
			panel.Follow(drawEyes != null, menu && !menuWasDown, headPosition, headTurn);
			menuWasDown = menu;
			for (int hand = 0; hand < 2; hand++)
			{
				bool aimed = Aim(hand, out Vector3 position, out Quaternion turn);
				panel.Point(hand, aimed, position, turn, Pull(triggerAction, hand), Pull(gripAction, hand), headPosition);
			}
			panel.Touch();
			for (int hand = 0; hand < 2; hand++)
			{
				ReadStick(hand, out Vector2 stick);
				stickTaken[hand] = panel.Scroll(hand, stick, Time.unscaledDeltaTime);
			}
		}

		private void OnApplicationPause(bool paused)
		{
			if (paused) panel?.LetGo();
		}

		// ------------------------------------------------------------------ render thread

		[AOT.MonoPInvokeCallback(typeof(RenderEvent))]
		private static void OnRenderEvent(int id)
		{
			try
			{
				OnRenderThread(id);
			}
			catch (Exception e)
			{
				if (self != null) self.problem = e.Message;
			}
		}

		private static void OnRenderThread(int id)
		{
			ReSekaiQuest q = self;
			if (q == null || q.problem != null) return;
			if (id == EventCreate)
			{
				q.CreateSession();
				q.created = true;
			}
			else if (id == EventBeginFrame)
			{
				var begin = new XrEmptyInfo { type = XR_TYPE_FRAME_BEGIN_INFO };
				Worked(xrBeginFrame(q.session, &begin), "xrBeginFrame");
			}
			else if (id == EventEndSession)
			{
				Worked(xrEndSession(q.session), "xrEndSession");
			}
			else if (id >= EventEndFrame && id < EventEndFrame + q.frames.Length)
			{
				q.HandOver(q.frames[id - EventEndFrame]);
			}
		}

		private void CreateSession()
		{
			// Must be asked before a session is made; every Quest runs the OpenGL ES 3 it wants.
			var ask = Resolve<XrGetOpenGLESGraphicsRequirementsKHR>(instance, "xrGetOpenGLESGraphicsRequirementsKHR");
			if (ask == null) throw new InvalidOperationException("头显不支持 OpenGL ES");
			var needs = new XrGraphicsRequirementsOpenGLESKHR { type = XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_ES_KHR };
			Check(ask(instance, systemId, &needs), "图形要求");

			// The Quest's OpenXR takes the context alone, without the EGL config.
			var graphics = new XrGraphicsBindingOpenGLESAndroidKHR { type = XR_TYPE_GRAPHICS_BINDING_OPENGL_ES_ANDROID_KHR, display = eglGetCurrentDisplay(), context = eglGetCurrentContext() };
			var info = new XrSessionCreateInfo { type = XR_TYPE_SESSION_CREATE_INFO, next = &graphics, systemId = systemId };
			Check(xrCreateSession(instance, &info, out session), "创建会话");

			// The floor at 0. Without a floor the start's head height stands in for it.
			var origin = new XrReferenceSpaceCreateInfo { type = XR_TYPE_REFERENCE_SPACE_CREATE_INFO, referenceSpaceType = XR_REFERENCE_SPACE_TYPE_STAGE };
			origin.poseInReferenceSpace.orientation.w = 1f;
			if (xrCreateReferenceSpace(session, &origin, out space) < 0)
			{
				origin.referenceSpaceType = XR_REFERENCE_SPACE_TYPE_LOCAL;
				origin.poseInReferenceSpace.position.y = -1.6f;
				Check(xrCreateReferenceSpace(session, &origin, out space), "定位空间");
			}

			fixed (ulong* set = &actionSet)
			{
				var attach = new XrSessionActionSetsAttachInfo { type = XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO, countActionSets = 1, actionSets = set };
				Check(xrAttachSessionActionSets(session, &attach), "启用手柄");
			}
			for (int hand = 0; hand < 2; hand++)
			{
				var aim = new XrActionSpaceCreateInfo { type = XR_TYPE_ACTION_SPACE_CREATE_INFO, action = aimAction, subactionPath = handPaths[hand] };
				aim.poseInActionSpace.orientation.w = 1f;
				Check(xrCreateActionSpace(session, &aim, out aimSpaces[hand]), "手柄位置");
			}

			Check(xrEnumerateSwapchainFormats(session, 0, out uint count, null), "画面格式");
			long* formats = stackalloc long[(int)count];
			Check(xrEnumerateSwapchainFormats(session, count, out count, formats), "画面格式");
			// The pictures hold sRGB values (the project works in gamma space), so the images must be declared sRGB.
			long format = GL_RGBA8;
			for (int i = 0; i < count; i++)
			{
				if (formats[i] == GL_SRGB8_ALPHA8) format = GL_SRGB8_ALPHA8;
			}
			// Large enough for the sharpest setting, whose sides are rounded to even numbers; a lower one uses a part of it.
			for (int eye = 0; eye < 2; eye++) eyeChains[eye] = MakeSwapchain(format, (int)(eyeSize.x * ReSekaiVRBase.MaxScale) + 2, (int)(eyeSize.y * ReSekaiVRBase.MaxScale) + 2);
			panelChain = MakeSwapchain(format, ReSekaiQuestPanel.Width, ReSekaiQuestPanel.Height);
		}

		private Swapchain MakeSwapchain(long format, int width, int height)
		{
			var info = new XrSwapchainCreateInfo
			{
				type = XR_TYPE_SWAPCHAIN_CREATE_INFO, format = format, sampleCount = 1, width = (uint)width, height = (uint)height, faceCount = 1, arraySize = 1, mipCount = 1,
				usageFlags = XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT | XR_SWAPCHAIN_USAGE_SAMPLED_BIT | XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT
			};
			Check(xrCreateSwapchain(session, &info, out ulong handle), "创建画面");
			Check(xrEnumerateSwapchainImages(handle, 0, out uint count, null), "读取画面");
			XrSwapchainImageOpenGLESKHR* images = stackalloc XrSwapchainImageOpenGLESKHR[(int)count];
			for (int i = 0; i < count; i++) images[i] = new XrSwapchainImageOpenGLESKHR { type = XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_ES_KHR };
			Check(xrEnumerateSwapchainImages(handle, count, out count, images), "读取画面");
			var chain = new Swapchain { Handle = handle, Width = width, Height = height, Images = new uint[count] };
			for (int i = 0; i < count; i++) chain.Images[i] = images[i].image;
			return chain;
		}

		private void HandOver(Frame frame)
		{
			XrCompositionLayerProjectionView* views = stackalloc XrCompositionLayerProjectionView[2];
			var eyes = new XrCompositionLayerProjection { type = XR_TYPE_COMPOSITION_LAYER_PROJECTION, space = space, viewCount = 2, views = views };
			var screen = new XrCompositionLayerQuad { type = XR_TYPE_COMPOSITION_LAYER_QUAD, space = space, eyeVisibility = XR_EYE_VISIBILITY_BOTH };
			void** layers = stackalloc void*[2];
			uint count = 0;
			if (frame.Eyes)
			{
				bool copied = true;
				for (int eye = 0; eye < 2; eye++)
				{
					copied &= Fill(eyeChains[eye], frame.EyeTexture[eye], frame.EyeSize.x, frame.EyeSize.y, out XrSwapchainSubImage image);
					views[eye] = new XrCompositionLayerProjectionView { type = XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW, pose = frame.EyePose[eye], fov = frame.EyeFov[eye], subImage = image };
				}
				if (frame.SeeThrough) eyes.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT;
				if (copied) layers[count++] = &eyes;
			}
			if (frame.Panel && Fill(panelChain, frame.PanelTexture, panelChain.Width, panelChain.Height, out screen.subImage))
			{
				screen.pose = frame.PanelPose;
				screen.size = frame.PanelSize;
				layers[count++] = &screen;
			}
			// Without a live the room is what surrounds the panel.
			bool room = canSeeThrough && (frame.SeeThrough || !frame.Eyes);
			var end = new XrFrameEndInfo
			{
				type = XR_TYPE_FRAME_END_INFO, displayTime = frame.DisplayTime, layerCount = count, layers = layers,
				environmentBlendMode = room ? XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND : XR_ENVIRONMENT_BLEND_MODE_OPAQUE
			};
			Worked(xrEndFrame(session, &end), "xrEndFrame");
		}

		/// <summary>Copies a picture into the swapchain's next image (its lower left part when the picture is smaller).</summary>
		private bool Fill(Swapchain chain, uint texture, int width, int height, out XrSwapchainSubImage image)
		{
			width = Math.Min(width, chain.Width);
			height = Math.Min(height, chain.Height);
			image = new XrSwapchainSubImage { swapchain = chain.Handle, imageRect = new XrRect2Di { width = width, height = height } };
			var acquire = new XrEmptyInfo { type = XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO };
			if (!Worked(xrAcquireSwapchainImage(chain.Handle, &acquire, out uint index), "xrAcquireSwapchainImage")) return false;
			var wait = new XrSwapchainImageWaitInfo { type = XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO, timeout = XR_INFINITE_DURATION };
			bool ready = Worked(xrWaitSwapchainImage(chain.Handle, &wait), "xrWaitSwapchainImage");
			if (ready) ReSekaiRawCopy.Copy(texture, chain.Images[index], width, height);
			var release = new XrEmptyInfo { type = XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO };
			return Worked(xrReleaseSwapchainImage(chain.Handle, &release), "xrReleaseSwapchainImage") && ready;
		}

		// ------------------------------------------------------------------ OpenXR's right-handed axes, z flipped

		private static Vector3 ToUnity(XrVector3f v) => new Vector3(v.x, v.y, -v.z);

		private static Quaternion ToUnity(XrQuaternionf q) => new Quaternion(-q.x, -q.y, q.z, q.w);

		private static XrVector3f ToXr(Vector3 v) => new XrVector3f { x = v.x, y = v.y, z = -v.z };

		private static XrQuaternionf ToXr(Quaternion q) => new XrQuaternionf { x = -q.x, y = -q.y, z = q.z, w = q.w };
	}
}
