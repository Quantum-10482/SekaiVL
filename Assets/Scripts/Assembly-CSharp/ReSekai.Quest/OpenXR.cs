using System;
using System.Runtime.InteropServices;

namespace ReSekai
{
	/// <summary>
	/// The part of OpenXR (and of EGL and OpenGL ES) the Quest needs, called straight from the Khronos loader that ships
	/// with the app (Plugins/Android/libs/arm64-v8a/libopenxr_loader.so). Names, values and layouts are those of openxr.h
	/// and openxr_platform.h. Nothing here runs on other devices, so the loader is never opened there.
	/// </summary>
	internal static unsafe class OpenXR
	{
		private const string Loader = "openxr_loader";

		public const int XR_SUCCESS = 0;
		public const int XR_EVENT_UNAVAILABLE = 4;

		public const int XR_TYPE_INSTANCE_CREATE_INFO = 3;
		public const int XR_TYPE_SYSTEM_GET_INFO = 4;
		public const int XR_TYPE_VIEW_LOCATE_INFO = 6;
		public const int XR_TYPE_VIEW = 7;
		public const int XR_TYPE_SESSION_CREATE_INFO = 8;
		public const int XR_TYPE_SWAPCHAIN_CREATE_INFO = 9;
		public const int XR_TYPE_SESSION_BEGIN_INFO = 10;
		public const int XR_TYPE_VIEW_STATE = 11;
		public const int XR_TYPE_FRAME_END_INFO = 12;
		public const int XR_TYPE_EVENT_DATA_BUFFER = 16;
		public const int XR_TYPE_EVENT_DATA_INSTANCE_LOSS_PENDING = 17;
		public const int XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED = 18;
		public const int XR_TYPE_ACTION_STATE_BOOLEAN = 23;
		public const int XR_TYPE_ACTION_STATE_FLOAT = 24;
		public const int XR_TYPE_ACTION_STATE_VECTOR2F = 25;
		public const int XR_TYPE_ACTION_SET_CREATE_INFO = 28;
		public const int XR_TYPE_ACTION_CREATE_INFO = 29;
		public const int XR_TYPE_FRAME_WAIT_INFO = 33;
		public const int XR_TYPE_COMPOSITION_LAYER_PROJECTION = 35;
		public const int XR_TYPE_COMPOSITION_LAYER_QUAD = 36;
		public const int XR_TYPE_REFERENCE_SPACE_CREATE_INFO = 37;
		public const int XR_TYPE_ACTION_SPACE_CREATE_INFO = 38;
		public const int XR_TYPE_VIEW_CONFIGURATION_VIEW = 41;
		public const int XR_TYPE_SPACE_LOCATION = 42;
		public const int XR_TYPE_FRAME_STATE = 44;
		public const int XR_TYPE_FRAME_BEGIN_INFO = 46;
		public const int XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW = 48;
		public const int XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING = 51;
		public const int XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO = 55;
		public const int XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO = 56;
		public const int XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO = 57;
		public const int XR_TYPE_ACTION_STATE_GET_INFO = 58;
		public const int XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO = 60;
		public const int XR_TYPE_ACTIONS_SYNC_INFO = 61;
		public const int XR_TYPE_INSTANCE_CREATE_INFO_ANDROID_KHR = 1000008000;
		public const int XR_TYPE_GRAPHICS_BINDING_OPENGL_ES_ANDROID_KHR = 1000024001;
		public const int XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_ES_KHR = 1000024002;
		public const int XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_ES_KHR = 1000024003;
		public const int XR_TYPE_LOADER_INIT_INFO_ANDROID_KHR = 1000089000;

		public const int XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY = 1;
		public const int XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO = 2;
		public const int XR_REFERENCE_SPACE_TYPE_LOCAL = 2;
		public const int XR_REFERENCE_SPACE_TYPE_STAGE = 3;
		public const int XR_ENVIRONMENT_BLEND_MODE_OPAQUE = 1;
		public const int XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND = 3;
		public const int XR_EYE_VISIBILITY_BOTH = 0;

		public const int XR_SESSION_STATE_READY = 2;
		public const int XR_SESSION_STATE_FOCUSED = 5;
		public const int XR_SESSION_STATE_STOPPING = 6;
		public const int XR_SESSION_STATE_LOSS_PENDING = 7;
		public const int XR_SESSION_STATE_EXITING = 8;

		public const int XR_ACTION_TYPE_BOOLEAN_INPUT = 1;
		public const int XR_ACTION_TYPE_FLOAT_INPUT = 2;
		public const int XR_ACTION_TYPE_VECTOR2F_INPUT = 3;
		public const int XR_ACTION_TYPE_POSE_INPUT = 4;

		public const ulong XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT = 0x2;
		public const ulong XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT = 0x1;
		public const ulong XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT = 0x10;
		public const ulong XR_SWAPCHAIN_USAGE_SAMPLED_BIT = 0x20;
		public const ulong XR_VIEW_STATE_ORIENTATION_VALID_BIT = 0x1;
		public const ulong XR_VIEW_STATE_POSITION_VALID_BIT = 0x2;
		public const ulong XR_SPACE_LOCATION_ORIENTATION_VALID_BIT = 0x1;
		public const ulong XR_SPACE_LOCATION_POSITION_VALID_BIT = 0x2;

		public const long XR_INFINITE_DURATION = 0x7fffffffffffffffL;
		/// <summary>OpenXR 1.0.0, all a Quest needs to offer.</summary>
		public const ulong ApiVersion = 1UL << 48;

		[StructLayout(LayoutKind.Sequential)] public struct XrVector2f { public float x, y; }
		[StructLayout(LayoutKind.Sequential)] public struct XrVector3f { public float x, y, z; }
		[StructLayout(LayoutKind.Sequential)] public struct XrQuaternionf { public float x, y, z, w; }
		[StructLayout(LayoutKind.Sequential)] public struct XrPosef { public XrQuaternionf orientation; public XrVector3f position; }
		[StructLayout(LayoutKind.Sequential)] public struct XrFovf { public float angleLeft, angleRight, angleUp, angleDown; }
		[StructLayout(LayoutKind.Sequential)] public struct XrExtent2Df { public float width, height; }
		[StructLayout(LayoutKind.Sequential)] public struct XrRect2Di { public int offsetX, offsetY, width, height; }

		/// <summary>The structs that are only a type and a next pointer (frame begin, frame wait, image acquire, image release).</summary>
		[StructLayout(LayoutKind.Sequential)] public struct XrEmptyInfo { public int type; public void* next; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrLoaderInitInfoAndroidKHR { public int type; public void* next; public IntPtr applicationVM; public IntPtr applicationContext; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrInstanceCreateInfoAndroidKHR { public int type; public void* next; public IntPtr applicationVM; public IntPtr applicationActivity; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrInstanceCreateInfo
		{
			public int type;
			public void* next;
			public ulong createFlags;
			public fixed byte applicationName[128];
			public uint applicationVersion;
			public fixed byte engineName[128];
			public uint engineVersion;
			public ulong apiVersion;
			public uint enabledApiLayerCount;
			public byte** enabledApiLayerNames;
			public uint enabledExtensionCount;
			public byte** enabledExtensionNames;
		}

		[StructLayout(LayoutKind.Sequential)] public struct XrSystemGetInfo { public int type; public void* next; public int formFactor; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrGraphicsRequirementsOpenGLESKHR { public int type; public void* next; public ulong minApiVersionSupported; public ulong maxApiVersionSupported; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrGraphicsBindingOpenGLESAndroidKHR { public int type; public void* next; public IntPtr display; public IntPtr config; public IntPtr context; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrSessionCreateInfo { public int type; public void* next; public ulong createFlags; public ulong systemId; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrSessionBeginInfo { public int type; public void* next; public int primaryViewConfigurationType; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrReferenceSpaceCreateInfo { public int type; public void* next; public int referenceSpaceType; public XrPosef poseInReferenceSpace; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrViewConfigurationView
		{
			public int type;
			public void* next;
			public uint recommendedImageRectWidth, maxImageRectWidth, recommendedImageRectHeight, maxImageRectHeight;
			public uint recommendedSwapchainSampleCount, maxSwapchainSampleCount;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct XrSwapchainCreateInfo
		{
			public int type;
			public void* next;
			public ulong createFlags;
			public ulong usageFlags;
			public long format;
			public uint sampleCount, width, height, faceCount, arraySize, mipCount;
		}

		[StructLayout(LayoutKind.Sequential)] public struct XrSwapchainImageOpenGLESKHR { public int type; public void* next; public uint image; }

		[StructLayout(LayoutKind.Sequential)] public struct XrSwapchainImageWaitInfo { public int type; public void* next; public long timeout; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrFrameState { public int type; public void* next; public long predictedDisplayTime; public long predictedDisplayPeriod; public uint shouldRender; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrViewLocateInfo { public int type; public void* next; public int viewConfigurationType; public long displayTime; public ulong space; }

		[StructLayout(LayoutKind.Sequential)] public struct XrViewState { public int type; public void* next; public ulong viewStateFlags; }

		[StructLayout(LayoutKind.Sequential)] public struct XrView { public int type; public void* next; public XrPosef pose; public XrFovf fov; }

		[StructLayout(LayoutKind.Sequential)] public struct XrSwapchainSubImage { public ulong swapchain; public XrRect2Di imageRect; public uint imageArrayIndex; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrCompositionLayerProjectionView { public int type; public void* next; public XrPosef pose; public XrFovf fov; public XrSwapchainSubImage subImage; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrCompositionLayerProjection
		{
			public int type;
			public void* next;
			public ulong layerFlags;
			public ulong space;
			public uint viewCount;
			public XrCompositionLayerProjectionView* views;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct XrCompositionLayerQuad
		{
			public int type;
			public void* next;
			public ulong layerFlags;
			public ulong space;
			public int eyeVisibility;
			public XrSwapchainSubImage subImage;
			public XrPosef pose;
			public XrExtent2Df size;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct XrFrameEndInfo { public int type; public void* next; public long displayTime; public int environmentBlendMode; public uint layerCount; public void** layers; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrEventDataBuffer { public int type; public void* next; public fixed byte varying[4000]; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrEventDataSessionStateChanged { public int type; public void* next; public ulong session; public int state; public long time; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrActionSetCreateInfo { public int type; public void* next; public fixed byte actionSetName[64]; public fixed byte localizedActionSetName[128]; public uint priority; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrActionCreateInfo
		{
			public int type;
			public void* next;
			public fixed byte actionName[64];
			public int actionType;
			public uint countSubactionPaths;
			public ulong* subactionPaths;
			public fixed byte localizedActionName[128];
		}

		[StructLayout(LayoutKind.Sequential)] public struct XrActionSuggestedBinding { public ulong action; public ulong binding; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrInteractionProfileSuggestedBinding
		{
			public int type;
			public void* next;
			public ulong interactionProfile;
			public uint countSuggestedBindings;
			public XrActionSuggestedBinding* suggestedBindings;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct XrSessionActionSetsAttachInfo { public int type; public void* next; public uint countActionSets; public ulong* actionSets; }

		[StructLayout(LayoutKind.Sequential)] public struct XrActiveActionSet { public ulong actionSet; public ulong subactionPath; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrActionsSyncInfo { public int type; public void* next; public uint countActiveActionSets; public XrActiveActionSet* activeActionSets; }

		[StructLayout(LayoutKind.Sequential)] public struct XrActionStateGetInfo { public int type; public void* next; public ulong action; public ulong subactionPath; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrActionStateBoolean { public int type; public void* next; public uint currentState; public uint changedSinceLastSync; public long lastChangeTime; public uint isActive; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrActionStateFloat { public int type; public void* next; public float currentState; public uint changedSinceLastSync; public long lastChangeTime; public uint isActive; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrActionStateVector2f { public int type; public void* next; public XrVector2f currentState; public uint changedSinceLastSync; public long lastChangeTime; public uint isActive; }

		[StructLayout(LayoutKind.Sequential)]
		public struct XrActionSpaceCreateInfo { public int type; public void* next; public ulong action; public ulong subactionPath; public XrPosef poseInActionSpace; }

		[StructLayout(LayoutKind.Sequential)] public struct XrSpaceLocation { public int type; public void* next; public ulong locationFlags; public XrPosef pose; }

		// Extension functions are not exported: they are asked for by name (Resolve).
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrInitializeLoaderKHR(XrLoaderInitInfoAndroidKHR* info);
		[UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetOpenGLESGraphicsRequirementsKHR(ulong instance, ulong systemId, XrGraphicsRequirementsOpenGLESKHR* requirements);

		[DllImport(Loader)] public static extern int xrGetInstanceProcAddr(ulong instance, [MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr function);
		[DllImport(Loader)] public static extern int xrCreateInstance(XrInstanceCreateInfo* info, out ulong instance);
		[DllImport(Loader)] public static extern int xrPollEvent(ulong instance, XrEventDataBuffer* data);
		[DllImport(Loader)] public static extern int xrGetSystem(ulong instance, XrSystemGetInfo* info, out ulong systemId);
		[DllImport(Loader)] public static extern int xrEnumerateViewConfigurationViews(ulong instance, ulong systemId, int viewConfigurationType, uint capacity, out uint count, XrViewConfigurationView* views);
		[DllImport(Loader)] public static extern int xrEnumerateEnvironmentBlendModes(ulong instance, ulong systemId, int viewConfigurationType, uint capacity, out uint count, int* modes);
		[DllImport(Loader)] public static extern int xrCreateSession(ulong instance, XrSessionCreateInfo* info, out ulong session);
		[DllImport(Loader)] public static extern int xrBeginSession(ulong session, XrSessionBeginInfo* info);
		[DllImport(Loader)] public static extern int xrEndSession(ulong session);
		[DllImport(Loader)] public static extern int xrCreateReferenceSpace(ulong session, XrReferenceSpaceCreateInfo* info, out ulong space);
		[DllImport(Loader)] public static extern int xrCreateActionSpace(ulong session, XrActionSpaceCreateInfo* info, out ulong space);
		[DllImport(Loader)] public static extern int xrLocateSpace(ulong space, ulong baseSpace, long time, XrSpaceLocation* location);
		[DllImport(Loader)] public static extern int xrEnumerateSwapchainFormats(ulong session, uint capacity, out uint count, long* formats);
		[DllImport(Loader)] public static extern int xrCreateSwapchain(ulong session, XrSwapchainCreateInfo* info, out ulong swapchain);
		[DllImport(Loader)] public static extern int xrEnumerateSwapchainImages(ulong swapchain, uint capacity, out uint count, XrSwapchainImageOpenGLESKHR* images);
		[DllImport(Loader)] public static extern int xrAcquireSwapchainImage(ulong swapchain, XrEmptyInfo* info, out uint index);
		[DllImport(Loader)] public static extern int xrWaitSwapchainImage(ulong swapchain, XrSwapchainImageWaitInfo* info);
		[DllImport(Loader)] public static extern int xrReleaseSwapchainImage(ulong swapchain, XrEmptyInfo* info);
		[DllImport(Loader)] public static extern int xrWaitFrame(ulong session, XrEmptyInfo* info, XrFrameState* state);
		[DllImport(Loader)] public static extern int xrBeginFrame(ulong session, XrEmptyInfo* info);
		[DllImport(Loader)] public static extern int xrEndFrame(ulong session, XrFrameEndInfo* info);
		[DllImport(Loader)] public static extern int xrLocateViews(ulong session, XrViewLocateInfo* info, XrViewState* state, uint capacity, out uint count, XrView* views);
		[DllImport(Loader)] public static extern int xrStringToPath(ulong instance, [MarshalAs(UnmanagedType.LPStr)] string text, out ulong path);
		[DllImport(Loader)] public static extern int xrCreateActionSet(ulong instance, XrActionSetCreateInfo* info, out ulong actionSet);
		[DllImport(Loader)] public static extern int xrCreateAction(ulong actionSet, XrActionCreateInfo* info, out ulong action);
		[DllImport(Loader)] public static extern int xrSuggestInteractionProfileBindings(ulong instance, XrInteractionProfileSuggestedBinding* bindings);
		[DllImport(Loader)] public static extern int xrAttachSessionActionSets(ulong session, XrSessionActionSetsAttachInfo* info);
		[DllImport(Loader)] public static extern int xrSyncActions(ulong session, XrActionsSyncInfo* info);
		[DllImport(Loader)] public static extern int xrGetActionStateBoolean(ulong session, XrActionStateGetInfo* info, XrActionStateBoolean* state);
		[DllImport(Loader)] public static extern int xrGetActionStateFloat(ulong session, XrActionStateGetInfo* info, XrActionStateFloat* state);
		[DllImport(Loader)] public static extern int xrGetActionStateVector2f(ulong session, XrActionStateGetInfo* info, XrActionStateVector2f* state);

		public static T Resolve<T>(ulong instance, string name) where T : Delegate
		{
			return xrGetInstanceProcAddr(instance, name, out IntPtr function) == XR_SUCCESS && function != IntPtr.Zero
				? Marshal.GetDelegateForFunctionPointer<T>(function) : null;
		}

		/// <summary>Writes <paramref name="text"/> (plain ASCII) into a fixed name field, zero-terminated.</summary>
		public static void SetName(byte* field, int size, string text)
		{
			int n = Math.Min(text.Length, size - 1);
			for (int i = 0; i < n; i++) field[i] = (byte)text[i];
			field[n] = 0;
		}

		// ------------------------------------------------------------------ EGL and OpenGL ES (render thread only)

		public const int GL_TEXTURE_2D = 0x0DE1;
		public const int GL_COLOR_BUFFER_BIT = 0x4000;
		public const int GL_NEAREST = 0x2600;
		public const int GL_RGBA8 = 0x8058;
		public const int GL_SRGB8_ALPHA8 = 0x8C43;
		public const int GL_DRAW_FRAMEBUFFER_BINDING = 0x8CA6;
		public const int GL_READ_FRAMEBUFFER = 0x8CA8;
		public const int GL_DRAW_FRAMEBUFFER = 0x8CA9;
		public const int GL_READ_FRAMEBUFFER_BINDING = 0x8CAA;
		public const int GL_COLOR_ATTACHMENT0 = 0x8CE0;
		public const int GL_FRAMEBUFFER_SRGB_EXT = 0x8DB9;
		public const int GL_SCISSOR_TEST = 0x0C11;

		[DllImport("EGL")] public static extern IntPtr eglGetCurrentDisplay();
		[DllImport("EGL")] public static extern IntPtr eglGetCurrentContext();
		[DllImport("GLESv3")] public static extern int glGetError();
		[DllImport("GLESv3")] public static extern void glCopyImageSubData(uint source, int sourceTarget, int sourceLevel, int sourceX, int sourceY, int sourceZ,
			uint target, int targetTarget, int targetLevel, int targetX, int targetY, int targetZ, int width, int height, int depth);
		[DllImport("GLESv3")] public static extern void glGenFramebuffers(int count, uint* names);
		[DllImport("GLESv3")] public static extern void glBindFramebuffer(int target, uint framebuffer);
		[DllImport("GLESv3")] public static extern void glFramebufferTexture2D(int target, int attachment, int textureTarget, uint texture, int level);
		[DllImport("GLESv3")] public static extern void glBlitFramebuffer(int sx0, int sy0, int sx1, int sy1, int dx0, int dy0, int dx1, int dy1, int mask, int filter);
		[DllImport("GLESv3")] public static extern void glGetIntegerv(int name, int* values);
		[DllImport("GLESv3")] public static extern void glEnable(int capability);
		[DllImport("GLESv3")] public static extern void glDisable(int capability);
		[DllImport("GLESv3")] public static extern byte glIsEnabled(int capability);
	}
}
