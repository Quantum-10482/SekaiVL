// Minimal hand-written OpenXR bindings for the XRSandbox stereo proof.
// Struct layouts / enum values transcribed from the authoritative local headers:
//   D:\EPIC\UE_5.3\Engine\Source\ThirdParty\OpenXR\include\openxr\openxr.h
//   D:\EPIC\UE_5.3\Engine\Source\ThirdParty\OpenXR\include\openxr\openxr_platform.h
// Only xrGetInstanceProcAddr is a direct DllImport; every other entry point is resolved via GIPA
// (the canonical OpenXR linking model). Graphics binding = legacy XR_KHR_opengl_es_enable.
using System;
using System.Runtime.InteropServices;

namespace XRSandbox
{
    public static class OpenXR
    {
        // ---- sizes ----
        public const int XR_MAX_APPLICATION_NAME_SIZE = 128;
        public const int XR_MAX_ENGINE_NAME_SIZE = 128;
        public const int XR_MAX_RUNTIME_NAME_SIZE = 128;
        public const int XR_MAX_SYSTEM_NAME_SIZE = 256;
        public const int XR_MAX_EXTENSION_NAME_SIZE = 128;

        // ---- structure types (XrStructureType) ----
        public const int XR_TYPE_INSTANCE_CREATE_INFO = 3;
        public const int XR_TYPE_SYSTEM_GET_INFO = 4;
        public const int XR_TYPE_VIEW_LOCATE_INFO = 6;
        public const int XR_TYPE_VIEW = 7;
        public const int XR_TYPE_SESSION_CREATE_INFO = 8;
        public const int XR_TYPE_SWAPCHAIN_CREATE_INFO = 9;
        public const int XR_TYPE_SESSION_BEGIN_INFO = 10;
        public const int XR_TYPE_VIEW_STATE = 11;
        public const int XR_TYPE_FRAME_END_INFO = 12;
        public const int XR_TYPE_FRAME_WAIT_INFO = 33;
        public const int XR_TYPE_COMPOSITION_LAYER_PROJECTION = 35;
        public const int XR_TYPE_REFERENCE_SPACE_CREATE_INFO = 37;
        public const int XR_TYPE_VIEW_CONFIGURATION_VIEW = 41;
        public const int XR_TYPE_FRAME_STATE = 44;
        public const int XR_TYPE_FRAME_BEGIN_INFO = 46;
        public const int XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW = 48;
        public const int XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO = 55;
        public const int XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO = 56;
        public const int XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO = 57;
        public const int XR_TYPE_GRAPHICS_BINDING_OPENGL_ES_ANDROID_KHR = 1000024001;
        public const int XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_ES_KHR = 1000024002;
        public const int XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_ES_KHR = 1000024003;
        public const int XR_TYPE_INSTANCE_CREATE_INFO_ANDROID_KHR = 1000008000;
        public const int XR_TYPE_LOADER_INIT_INFO_ANDROID_KHR = 1000089000;
        public const string LOADER_INIT_ANDROID_EXT = "XR_KHR_loader_init_android";
        public const string ANDROID_CREATE_INSTANCE_EXT = "XR_KHR_android_create_instance";
        public const int XR_TYPE_EVENT_DATA_BUFFER = 16;
        public const int XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED = 18;

        // XrSessionState
        public const int XR_SESSION_STATE_UNKNOWN = 0;
        public const int XR_SESSION_STATE_IDLE = 1;
        public const int XR_SESSION_STATE_READY = 2;
        public const int XR_SESSION_STATE_SYNCHRONIZED = 3;
        public const int XR_SESSION_STATE_VISIBLE = 4;
        public const int XR_SESSION_STATE_FOCUSED = 5;
        public const int XR_SESSION_STATE_STOPPING = 6;
        public const int XR_SESSION_STATE_LOSS_PENDING = 7;
        public const int XR_SESSION_STATE_EXITING = 8;

        // results of interest for polling
        public const int XR_EVENT_UNAVAILABLE = 4;

        public static string SessionStateName(int s)
        {
            switch (s)
            {
                case XR_SESSION_STATE_IDLE: return "IDLE";
                case XR_SESSION_STATE_READY: return "READY";
                case XR_SESSION_STATE_SYNCHRONIZED: return "SYNCED";
                case XR_SESSION_STATE_VISIBLE: return "VISIBLE";
                case XR_SESSION_STATE_FOCUSED: return "FOCUSED";
                case XR_SESSION_STATE_STOPPING: return "STOPPING";
                case XR_SESSION_STATE_LOSS_PENDING: return "LOSS_PENDING";
                case XR_SESSION_STATE_EXITING: return "EXITING";
                default: return "state" + s;
            }
        }

        // ---- enums ----
        public const int XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY = 1;
        public const int XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO = 2;
        public const int XR_REFERENCE_SPACE_TYPE_VIEW = 1;
        public const int XR_REFERENCE_SPACE_TYPE_LOCAL = 2;
        public const int XR_REFERENCE_SPACE_TYPE_STAGE = 3;
        public const int XR_ENVIRONMENT_BLEND_MODE_OPAQUE = 1;
        public const int XR_ENVIRONMENT_BLEND_MODE_ADDITIVE = 2;
        public const int XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND = 3;

        // ---- flags ----
        public const ulong XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT = 0x00000002UL;
        public const ulong XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT = 0x00000001;
        public const ulong XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT = 0x00000010;
        public const ulong XR_SWAPCHAIN_USAGE_SAMPLED_BIT = 0x00000020;
        public const ulong XR_VIEW_STATE_ORIENTATION_VALID_BIT = 0x00000001;
        public const ulong XR_VIEW_STATE_POSITION_VALID_BIT = 0x00000002;

        // ---- result codes ----
        public const int XR_SUCCESS = 0;
        public const int XR_ERROR_RUNTIME_FAILURE = -2;
        public const int XR_ERROR_EXTENSION_NOT_PRESENT = -9;
        public const int XR_ERROR_SESSION_NOT_RUNNING = -16;
        public const int XR_ERROR_FORM_FACTOR_UNAVAILABLE = -35;

        public const ulong XR_NULL_HANDLE = 0;

        public static string ResultName(int r)
        {
            switch (r)
            {
                case XR_SUCCESS: return "SUCCESS";
                case XR_ERROR_RUNTIME_FAILURE: return "RUNTIME_FAILURE";
                case XR_ERROR_EXTENSION_NOT_PRESENT: return "EXTENSION_NOT_PRESENT";
                case XR_ERROR_SESSION_NOT_RUNNING: return "SESSION_NOT_RUNNING";
                case XR_ERROR_FORM_FACTOR_UNAVAILABLE: return "FORM_FACTOR_UNAVAILABLE";
                default: return "err" + r;
            }
        }

        // ============================ structs ============================

        [StructLayout(LayoutKind.Sequential)]
        public struct XrApplicationInfo
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = XR_MAX_APPLICATION_NAME_SIZE)]
            public string applicationName;
            public uint applicationVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = XR_MAX_ENGINE_NAME_SIZE)]
            public string engineName;
            public uint engineVersion;
            public ulong apiVersion;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrInstanceCreateInfo
        {
            public int type;
            public IntPtr next;
            public ulong createFlags;
            public XrApplicationInfo applicationInfo;
            public uint enabledApiLayerCount;
            public IntPtr enabledApiLayerNames;   // const char* const*
            public uint enabledExtensionCount;
            public IntPtr enabledExtensionNames;  // const char* const*
        }

        // XrInstanceCreateInfoAndroidKHR chained into XrInstanceCreateInfo.next + passed to xrInitializeLoaderKHR.
        [StructLayout(LayoutKind.Sequential)]
        public struct XrInstanceCreateInfoAndroidKHR
        {
            public int type;
            public IntPtr next;
            public IntPtr applicationVM;        // JavaVM*
            public IntPtr applicationActivity;  // jobject GlobalRef of the Activity
        }

        // XrLoaderInitInfoAndroidKHR passed to xrInitializeLoaderKHR (type 1000089000, 4th field = Context).
        [StructLayout(LayoutKind.Sequential)]
        public struct XrLoaderInitInfoAndroidKHR
        {
            public int type;
            public IntPtr next;
            public IntPtr applicationVM;
            public IntPtr applicationActivity;  // jobject of a Context (the Activity works as a Context)
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrEventDataBuffer
        {
            public int type;
            public IntPtr next;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4000)]
            public byte[] varying;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSystemGetInfo
        {
            public int type;
            public IntPtr next;
            public int formFactor;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSystemGraphicsProperties
        {
            public uint maxSwapchainImageHeight;
            public uint maxSwapchainImageWidth;
            public uint maxLayerCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSystemTrackingProperties
        {
            public uint orientationTracking;
            public uint positionTracking;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSystemProperties
        {
            public int type;
            public IntPtr next;
            public ulong systemId;
            public uint vendorId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = XR_MAX_SYSTEM_NAME_SIZE)]
            public string systemName;
            public XrSystemGraphicsProperties graphicsProperties;
            public XrSystemTrackingProperties trackingProperties;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrInstanceProperties
        {
            public int type;
            public IntPtr next;
            public ulong runtimeVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = XR_MAX_RUNTIME_NAME_SIZE)]
            public string runtimeName;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrExtensionProperties
        {
            public int type;
            public IntPtr next;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = XR_MAX_EXTENSION_NAME_SIZE)]
            public string extensionName;
            public uint extensionVersion;
        }

        // XrSessionCreateInfo extends XrGraphicsBindingOpenGLESAndroidKHR via next.
        [StructLayout(LayoutKind.Sequential)]
        public struct XrSessionCreateInfo
        {
            public int type;
            public IntPtr next;        // -> XrGraphicsBindingOpenGLESAndroidKHR
            public ulong createFlags;
            public ulong systemId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrGraphicsBindingOpenGLESAndroidKHR
        {
            public int type;
            public IntPtr next;
            public IntPtr display;     // EGLDisplay
            public IntPtr config;      // EGLConfig
            public IntPtr context;     // EGLContext
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrGraphicsRequirementsOpenGLESKHR
        {
            public int type;
            public IntPtr next;
            public ulong minApiVersionSupported;
            public ulong maxApiVersionSupported;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrVector3f { public float x, y, z; }
        public struct XrVector2f { public float x, y; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrQuaternionf { public float x, y, z, w; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrPosef { public XrQuaternionf orientation; public XrVector3f position; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrFovf { public float angleLeft, angleRight, angleUp, angleDown; }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrReferenceSpaceCreateInfo
        {
            public int type;
            public IntPtr next;
            public int referenceSpaceType;
            public XrPosef poseInReferenceSpace;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrViewConfigurationProperties
        {
            public int type;
            public IntPtr next;
            public int viewConfigurationType;
            public uint fovMutable;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrViewConfigurationView
        {
            public int type;
            public IntPtr next;
            public uint recommendedImageRectWidth;
            public uint maxImageRectWidth;
            public uint recommendedImageRectHeight;
            public uint maxImageRectHeight;
            public uint recommendedSwapchainSampleCount;
            public uint maxSwapchainSampleCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSwapchainCreateInfo
        {
            public int type;
            public IntPtr next;
            public ulong createFlags;
            public ulong usageFlags;
            public long format;
            public uint sampleCount;
            public uint width;
            public uint height;
            public uint faceCount;
            public uint arraySize;
            public uint mipCount;
        }

        // XrSwapchainImageOpenGLESKHR { type, next, uint32 image (GLuint) }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrSwapchainImageOpenGLESKHR
        {
            public int type;
            public IntPtr next;
            public uint image;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSwapchainImageAcquireInfo { public int type; public IntPtr next; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrSwapchainImageWaitInfo { public int type; public IntPtr next; public long timeout; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrSwapchainImageReleaseInfo { public int type; public IntPtr next; }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSessionBeginInfo { public int type; public IntPtr next; public int primaryViewConfigurationType; }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrFrameWaitInfo { public int type; public IntPtr next; }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrFrameState
        {
            public int type;
            public IntPtr next;
            public long predictedDisplayTime;
            public long predictedDisplayPeriod;
            public uint shouldRender;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrFrameBeginInfo { public int type; public IntPtr next; }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrOffset2Di { public int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrExtent2Di { public int width, height; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XrRect2Di { public XrOffset2Di offset; public XrExtent2Di extent; }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrSwapchainSubImage
        {
            public ulong swapchain;
            public XrRect2Di imageRect;
            public uint imageArrayIndex;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrCompositionLayerProjectionView
        {
            public int type;
            public IntPtr next;
            public XrPosef pose;
            public XrFovf fov;
            public XrSwapchainSubImage subImage;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrCompositionLayerProjection
        {
            public int type;
            public IntPtr next;
            public ulong layerFlags;
            public ulong space;
            public uint viewCount;
            public IntPtr views;    // const XrCompositionLayerProjectionView*
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrFrameEndInfo
        {
            public int type;
            public IntPtr next;
            public long displayTime;
            public int environmentBlendMode;
            public uint layerCount;
            public IntPtr layers;   // const XrCompositionLayerBaseHeader* const*
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrViewLocateInfo
        {
            public int type;
            public IntPtr next;
            public int viewConfigurationType;
            public long displayTime;
            public ulong space;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrViewState { public int type; public IntPtr next; public ulong viewStateFlags; }

        [StructLayout(LayoutKind.Sequential)]
        public struct XrView { public int type; public IntPtr next; public XrPosef pose; public XrFovf fov; }

        // ============================ function pointers ============================

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrCreateInstance(ref XrInstanceCreateInfo info, out ulong instance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrInitializeLoaderKHRFn(IntPtr loaderInitInfo);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrPollEventFn(ulong instance, IntPtr eventDataBuffer);
        // NOTE: unlike most system-level calls this one takes the XrInstance as its first arg (see openxr.h).
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrEnumerateEnvironmentBlendModesFn(ulong instance, ulong systemId, int viewConfigType, uint capacity, out uint count, IntPtr blendModes);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrSyncActionsFn(ulong session, IntPtr syncActionsInfo);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrDestroyInstanceFn(ulong instance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetInstancePropertiesFn(ulong instance, out XrInstanceProperties props);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetSystemFn(ulong instance, ref XrSystemGetInfo info, out ulong systemId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetSystemPropertiesFn(ulong instance, ulong systemId, out XrSystemProperties props);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrEnumerateInstanceExtensionPropertiesFn(IntPtr layerName, uint capacity, out uint count, IntPtr props);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetGraphicsRequirementsOpenGLESFn(ulong instance, ulong systemId, out XrGraphicsRequirementsOpenGLESKHR req);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrEnumerateViewConfigurationViewsFn(ulong instance, ulong systemId, int viewConfigType, uint capacity, out uint count, IntPtr views);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrEnumerateSwapchainFormatsFn(ulong session, uint capacity, out uint count, IntPtr formats);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrCreateSessionFn(ulong instance, ref XrSessionCreateInfo info, out ulong session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrDestroySessionFn(ulong session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrCreateReferenceSpaceFn(ulong session, ref XrReferenceSpaceCreateInfo info, out ulong space);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrCreateSwapchainFn(ulong session, ref XrSwapchainCreateInfo info, out ulong swapchain);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrDestroySwapchainFn(ulong swapchain);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrEnumerateSwapchainImagesFn(ulong swapchain, uint capacity, out uint count, IntPtr images);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrBeginSessionFn(ulong session, ref XrSessionBeginInfo info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrEndSessionFn(ulong session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrWaitFrameFn(ulong session, ref XrFrameWaitInfo info, out XrFrameState state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrBeginFrameFn(ulong session, ref XrFrameBeginInfo info, out long frameId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrEndFrameFn(ulong session, ref XrFrameEndInfo info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrLocateViewsFn(ulong session, ref XrViewLocateInfo info, ref XrViewState state, uint capacity, out uint count, IntPtr views);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrAcquireSwapchainImageFn(ulong swapchain, ref XrSwapchainImageAcquireInfo info, out uint index);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrWaitSwapchainImageFn(ulong swapchain, ref XrSwapchainImageWaitInfo info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrReleaseSwapchainImageFn(ulong swapchain, ref XrSwapchainImageReleaseInfo info);

        // Direct exports from the bundled OpenXR loader. NOTE: file renamed to libsekaixr_loader.so because the
        // Unity OpenXR package (com.unity.xr.openxr) makes Unity strip a lib literally named libopenxr_loader.so
        // from the APK; a unique name packs fine and System.loadLibrary maps "sekaixr_loader" -> libsekaixr_loader.so.
        [DllImport("sekaixr_loader", CallingConvention = CallingConvention.Cdecl)]
        public static extern int xrGetInstanceProcAddr(ulong instance,
            [MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr function);

        // resolved entry points
        public static XrCreateInstance CreateInstanceFn;
        public static XrInitializeLoaderKHRFn InitializeLoaderFn;
        public static XrPollEventFn PollEventFn;
        public static XrEnumerateEnvironmentBlendModesFn EnumerateEnvironmentBlendModesFn;
        public static XrSyncActionsFn SyncActionsFn;
        public static XrDestroyInstanceFn DestroyInstanceFn;
        public static XrGetInstancePropertiesFn GetInstancePropertiesFn;
        public static XrGetSystemFn GetSystemFn;
        public static XrGetSystemPropertiesFn GetSystemPropertiesFn;
        public static XrEnumerateInstanceExtensionPropertiesFn EnumerateInstanceExtensionPropertiesFn;
        public static XrGetGraphicsRequirementsOpenGLESFn GetGraphicsRequirementsOpenGLESFn;
        public static XrEnumerateViewConfigurationViewsFn EnumerateViewConfigurationViewsFn;
        public static XrEnumerateSwapchainFormatsFn EnumerateSwapchainFormatsFn;
        public static XrCreateSessionFn CreateSessionFn;
        public static XrDestroySessionFn DestroySessionFn;
        public static XrCreateReferenceSpaceFn CreateReferenceSpaceFn;
        public static XrCreateSwapchainFn CreateSwapchainFn;
        public static XrDestroySwapchainFn DestroySwapchainFn;
        public static XrEnumerateSwapchainImagesFn EnumerateSwapchainImagesFn;
        public static XrBeginSessionFn BeginSessionFn;
        public static XrEndSessionFn EndSessionFn;
        public static XrWaitFrameFn WaitFrameFn;
        public static XrBeginFrameFn BeginFrameFn;
        public static XrEndFrameFn EndFrameFn;
        public static XrLocateViewsFn LocateViewsFn;
        public static XrAcquireSwapchainImageFn AcquireSwapchainImageFn;
        public static XrWaitSwapchainImageFn WaitSwapchainImageFn;
        public static XrReleaseSwapchainImageFn ReleaseSwapchainImageFn;

        public static bool Loaded;

        // Resolve a function pointer via GIPA and wrap into a typed delegate.
        // ---- C3h input (thumbstick) — values verified against UE_5.3 openxr.h ----
        public const int XR_TYPE_ACTION_STATE_BOOLEAN = 23;
        public const int XR_TYPE_ACTION_STATE_VECTOR2F = 25;
        public const int XR_TYPE_ACTION_SET_CREATE_INFO = 28;
        public const int XR_TYPE_ACTION_CREATE_INFO = 29;
        public const int XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING = 51;
        public const int XR_TYPE_ACTION_STATE_GET_INFO = 58;
        public const int XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO = 60;
        public const int XR_TYPE_ACTIONS_SYNC_INFO = 61;
        public const int XR_ACTION_TYPE_BOOLEAN_INPUT = 1;
        public const int XR_ACTION_TYPE_VECTOR2F_INPUT = 3;

        [StructLayout(LayoutKind.Sequential)] public struct XrActionSetCreateInfo
        {
            public int type; public IntPtr next;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string actionSetName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string localizedActionSetName;
            public uint priority;
        }
        [StructLayout(LayoutKind.Sequential)] public struct XrActionCreateInfo
        {
            public int type; public IntPtr next;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string actionName;
            public int actionType; public uint countSubactionPaths; public IntPtr subactionPaths;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string localizedActionName;
        }
        [StructLayout(LayoutKind.Sequential)] public struct XrActionSuggestedBinding { public ulong action; public ulong binding; }
        [StructLayout(LayoutKind.Sequential)] public struct XrInteractionProfileSuggestedBinding
        { public int type; public IntPtr next; public ulong interactionProfile; public uint countSuggestedBindings; public IntPtr suggestedBindings; }
        [StructLayout(LayoutKind.Sequential)] public struct XrSessionActionSetsAttachInfo
        { public int type; public IntPtr next; public uint countActionSets; public IntPtr actionSets; }
        [StructLayout(LayoutKind.Sequential)] public struct XrActionsSyncInfo
        { public int type; public IntPtr next; public uint countActiveActionSets; public IntPtr activeActionSets; }
        [StructLayout(LayoutKind.Sequential)] public struct XrActionStateGetInfo
        { public int type; public IntPtr next; public ulong action; public ulong subactionPath; }
        [StructLayout(LayoutKind.Sequential)] public struct XrActionStateVector2f
        { public int type; public IntPtr next; public XrVector2f currentState; public int changedSinceLastSync; public long lastChangeTime; public int isActive; }
        [StructLayout(LayoutKind.Sequential)] public struct XrActionStateBoolean
        { public int type; public IntPtr next; public int currentState; public int changedSinceLastSync; public long lastChangeTime; public int isActive; }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrCreateActionSetFn(ulong instance, ref XrActionSetCreateInfo info, out ulong actionSet);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrCreateActionFn(ulong actionSet, ref XrActionCreateInfo info, out ulong action);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrStringToPathFn(ulong instance, [MarshalAs(UnmanagedType.LPStr)] string pathString, out ulong path);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrSuggestInteractionProfileBindingsFn(ulong instance, ref XrInteractionProfileSuggestedBinding bindings);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrAttachSessionActionSetsFn(ulong session, ref XrSessionActionSetsAttachInfo attachInfo);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetActionStateVector2fFn(ulong session, ref XrActionStateGetInfo getInfo, ref XrActionStateVector2f state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetActionStateBooleanFn(ulong session, ref XrActionStateGetInfo getInfo, ref XrActionStateBoolean state);

        public static XrCreateActionSetFn CreateActionSetFn;
        public static XrCreateActionFn CreateActionFn;
        public static XrStringToPathFn StringToPathFn;
        public static XrSuggestInteractionProfileBindingsFn SuggestBindingsFn;
        public static XrAttachSessionActionSetsFn AttachSessionActionSetsFn;
        public static XrGetActionStateVector2fFn GetActionStateVector2fFn;
        public static XrGetActionStateBooleanFn GetActionStateBooleanFn;

        public const int XR_TYPE_INTERACTION_PROFILE_STATE = 53;
        [StructLayout(LayoutKind.Sequential)] public struct XrInteractionProfileState
        { public int type; public IntPtr next; public ulong interactionProfile; }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetCurrentInteractionProfileFn(ulong session, ulong topLevelUserPath, ref XrInteractionProfileState state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrPathToStringFn(ulong instance, ulong path, uint bufferCapacityInput, out uint bufferCountOutput, System.Text.StringBuilder buffer);
        public static XrGetCurrentInteractionProfileFn GetCurrentInteractionProfileFn;
        public static XrPathToStringFn PathToStringFn;

        // C3r: hand aim pose + trigger(float) for the controller ray UI.
        public const int XR_TYPE_ACTION_STATE_FLOAT = 24;
        public const int XR_TYPE_ACTION_SPACE_CREATE_INFO = 38;
        public const int XR_TYPE_SPACE_LOCATION = 42;
        public const int XR_ACTION_TYPE_FLOAT_INPUT = 2;
        public const int XR_ACTION_TYPE_POSE_INPUT = 4;
        [StructLayout(LayoutKind.Sequential)] public struct XrActionStateFloat
        { public int type; public IntPtr next; public float currentState; public int changedSinceLastSync; public long lastChangeTime; public int isActive; }
        [StructLayout(LayoutKind.Sequential)] public struct XrActionSpaceCreateInfo
        { public int type; public IntPtr next; public ulong action; public ulong subactionPath; public XrPosef poseInActionSpace; }
        [StructLayout(LayoutKind.Sequential)] public struct XrSpaceLocation
        { public int type; public IntPtr next; public ulong locationFlags; public XrPosef pose; }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrCreateActionSpaceFn(ulong session, ref XrActionSpaceCreateInfo info, out ulong space);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrLocateSpaceFn(ulong space, ulong baseSpace, long time, ref XrSpaceLocation location);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int XrGetActionStateFloatFn(ulong session, ref XrActionStateGetInfo getInfo, ref XrActionStateFloat state);
        public static XrCreateActionSpaceFn CreateActionSpaceFn;
        public static XrLocateSpaceFn LocateSpaceFn;
        public static XrGetActionStateFloatFn GetActionStateFloatFn;

        public static T Resolve<T>(ulong instance, string name) where T : Delegate
        {
            IntPtr addr;
            int r = xrGetInstanceProcAddr(instance, name, out addr);
            if (r != XR_SUCCESS || addr == IntPtr.Zero)
                return null;
            return Marshal.GetDelegateForFunctionPointer<T>(addr);
        }
    }
}
