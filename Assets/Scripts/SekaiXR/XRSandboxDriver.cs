// XRSandbox manual per-eye stereo proof. Main thread resolves poses (xrWaitFrame/xrLocateViews); the
// render thread (hidden trigger camera OnPostRender) owns every GL-touching OpenXR call (session create,
// Begin/EndFrame, swapchain acquire + glBlitFramebuffer submit). Pure C# P/Invoke, zero native Unity plugin.
using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using AOT;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace XRSandbox
{
    // Run LATE (after the live system's Update/LateUpdate) so our per-frame camera disable lands AFTER the app
    // re-enables its Sekai cameras and BEFORE the render phase -> otherwise the live cams keep rendering via
    // SekaiRenderer MRT every frame (the C2d GL spam source was suspected to be exactly this ordering). C2e.
    [DefaultExecutionOrder(30000)]
    public sealed class XRSandboxDriver : MonoBehaviour
    {
        private const string GLES_EXT = "XR_KHR_opengl_es_enable";

        // ---- OpenXR session state ----
        private ulong _instance, _systemId, _session, _viewSpace, _locSpace;
        private IntPtr _loaderAndroidPtr;
        private AndroidJavaClass _upClass;
        private AndroidJavaObject _activityObj;
        private OpenXR.XrSwapchainImageOpenGLESKHR[][] _swapImages = new OpenXR.XrSwapchainImageOpenGLESKHR[2][];
        private ulong[] _swapchain = new ulong[2];
        private long _predictedTime;
        private bool _instanceReady, _sessionReady, _running;
        private bool _initTried;
        private volatile bool _begun;
        private bool _endSessionCalled; // C3k: guard so xrEndSession is called once per STOPPING (avoids stuck-STOPPING black)
        private IntPtr _evtBuf;
        private const int EVT_SIZE = 4016;   // XrEventDataBuffer: 4 + pad + 8 + 4000, aligned
        private int _sessionState = 1;       // IDLE

        // ---- scene ----
        private Camera _eyeCamL, _eyeCamR, _triggerCam;
        private RenderTexture _rtL, _rtR;
        private uint _texL, _texR;
        private int _eyeW, _eyeH;
        private int _stockRendererIndex = -1;
        private GameObject _marker; // C1f: guaranteed dead-center parallax marker to separate "no geometry" from "frustum miss"

        // ---- C2 (live) ----
        private int _enterAttempts;         // auto-enter attempt counter (cap 3)
        private float _nextEnterTime;       // backoff timestamp between attempts
        private bool _liveActive;           // eye cams switched to SekaiRendererLive + live culling mask
        private Camera _liveCam;            // C2k: live viewpoint base (eye cams mirror it + XR IPD offset)
        // C2p: FREEZE the base pose at live entry (do NOT follow liveCam every frame -> director cam would drag
        // the whole world and cause motion sickness). Stage stays world-fixed; user walks freely.
        private Vector3 _basePos;
        private Quaternion _baseRot = Quaternion.identity;
        private Vector3 _startPos; private Quaternion _startRot = Quaternion.identity; // C3m: entry liveCam pose = "开始" spot
        private ReSekai.ReSekaiVRLayers _vrLayers; private global::ReSekai.ReSekaiFlatEffectsOff _flatOff; private bool _flatBeginLogged; private VRWorldMenu _vrMenu; private bool _prevMenu; // C3q menu
        // C8a boot home stage
        private Camera _bootCam; private BootMenuV1 _bootMenu; private bool _bootDrag; private Vector3 _bootDragOff; private ulong _actSqzL, _actSqzR;
        private float _exitAtUnscaled; private bool _bootRayLogged; // C10r // C3q layer-hiding menu
        private GameObject _handProxy; // C3x controller model proxy, shown only while the menu is open
        private bool _baseCaptured;
        private System.Collections.Generic.List<GameObject> _synthetic; // C2k: hide on live
        private float _autoEnterDelay = 6f;

        // ---- per-frame located raw views (native coords, for the layer) ----
        private OpenXR.XrView[] _views = new OpenXR.XrView[2];
        private bool _hasPose;
        private bool _shouldRender;
        private int _blitErrors;
        private int _frameIdCounter;

        // render-thread bridge (OnPostRender is MAIN thread on Android; the IssuePluginEvent callback runs on the
        // render thread where the EGL/GLES context is current).
        private static XRSandboxDriver _active;
        private RenderEventDelegate _renderEvent;
        private IntPtr _renderEventPtr;
        private const int FRAME_EVT = 777;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void RenderEventDelegate(int eventId);

        // ---- dump / log ----
        private string _pngDir;
        private int _frame, _dumpSamples;
        private float _lastLog, _lastDump;
        private int _errCount;
        private const int MAX_SAMPLES = 8;

        private void Start()
        {
            _active = this;
            Log("[BOOT] colorSpace=" + QualitySettings.activeColorSpace + " format=ARGB32 flatEffects=" + (_flatOff != null));
            _renderEvent = new RenderEventDelegate(OnRenderEvent);
            _renderEventPtr = Marshal.GetFunctionPointerForDelegate(_renderEvent);
            Log("render-event ptr=0x" + _renderEventPtr.ToInt64().ToString("X"));
            try { MainInit(); }
            catch (Exception e) { Err("MainInit threw: " + e); }
            StartCoroutine(EndOfFrameLoop()); // C3b: render+submit at WaitForEndOfFrame (ReSekaiVR timing), not LateUpdate
        }

        // C3b (ReSekaiVR RenderLoop replica): render the eyes at END OF FRAME (after Unity's camera pass), then
        // issue the render-thread submit LAST so it reads the RTs filled this frame. Eval: LateUpdate timing was a
        // real difference vs the working desktop recipe.
        private IEnumerator EndOfFrameLoop()
        {
            var eof = new WaitForEndOfFrame();
            while (true)
            {
                yield return eof;
                if (_probe1Frames > 0)
                {
                    int idx = 3 - _probe1Frames; _probe1Frames--;
                    SaveRtPng(_rtL, "probe1_appcam_" + idx + ".png"); // app camera rendered into _rtL this frame
                    Log("C3c probe1 saved " + idx + " (app cam OWN render into eye RT)");
                    if (_probe1Frames == 0 && _liveCam != null)
                    {
                        _liveCam.enabled = false;
                        _liveCam.targetTexture = null;
                        Log("C3c probe1 END -> back to manual per-eye");
                    }
                }
                else if (_hasPose)
                {
#if SEKAI_INPUT
                    ApplyLocomotion(); // C3h: left stick translate + right stick snap turn on the frozen base
#endif
                    // C3k: real light rig (EnsureLightRig) provides _Sekai* light values; EnsureCharacterAmbient is a
                    // per-frame BACKUP that only fills the toon ambient arrays if they are empty (never overwrites).
                    EnsureCharacterAmbient();
                    ApplyEyeCameras();
                    // C3c: at END OF FRAME (reliable ReadPixels) sample the actual eye images + the rp_* global light
                    // values, so we can self-verify character textures without the headset.
                    if (_liveActive && _liveT0 >= 0f && _eofSampleStage < EofMarks.Length)
                    {
                        float el = Time.unscaledTime - _liveT0;
                        if (el >= EofMarks[_eofSampleStage])
                        {
                            int sec = (int)EofMarks[_eofSampleStage];
                            _eofSampleStage++;
                            SaveRtPng(_rtL, "eyeL_eof_" + sec + "s.png");
                            SaveRtPng(_rtR, "eyeR_eof_" + sec + "s.png");
                            LogRpGlobals("+" + sec + "s");
                            TextureHealthCheck("+" + sec + "s");
                            Log("C3c EOF sample +" + sec + "s: eyeL/eyeR saved");
                        }
                    }
                }
                if (_instanceReady && _renderEventPtr != IntPtr.Zero) GL.IssuePluginEvent(_renderEventPtr, FRAME_EVT);
            }
        }

        // =================================================================== main-thread init
        private void MainInit()
        {
            Log("Start. gles ext target=" + GLES_EXT);

            if (!ResolveGlobalApi()) { Err("GIPA global resolve failed"); return; }

            // MANDATORY on Android with the Khronos loader: xrInitializeLoaderKHR BEFORE xrCreateInstance,
            // with the JavaVM + Activity GlobalRef. Missing this => XR_ERROR_INITIALIZATION_FAILED(-6).
            if (!InitLoaderAndroid()) { Err("xrInitializeLoaderKHR failed"); return; }

            // enumerate extensions FIRST, pick the GLES extension name the runtime actually advertises
            string glesExt = DetectGlesExtension();

            // instance
            if (!CreateInstance(glesExt)) { Err("xrCreateInstance failed"); return; }

            // resolve instance-scoped api
            if (!ResolveInstanceApi()) { Err("GIPA instance resolve failed"); return; }

            // system
            var sgi = new OpenXR.XrSystemGetInfo { type = XR_SYSTEM_GET_INFO_TYPE, next = IntPtr.Zero, formFactor = OpenXR.XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY };
            int r = OpenXR.GetSystemFn(_instance, ref sgi, out _systemId);
            Log("xrGetSystem=" + OpenXR.ResultName(r) + " systemId=" + _systemId);
            if (r != OpenXR.XR_SUCCESS) { Err("xrGetSystem failed"); return; }

            // system properties (tracking support)
            var sp = new OpenXR.XrSystemProperties { type = XR_SYSTEM_PROPERTIES_TYPE };
            r = OpenXR.GetSystemPropertiesFn(_instance, _systemId, out sp);
            Log("xrGetSystemProperties=" + OpenXR.ResultName(r) + " name='" + sp.systemName + "' orientTrack=" + sp.trackingProperties.orientationTracking + " posTrack=" + sp.trackingProperties.positionTracking);

            // MANDATORY before xrCreateSession: query the GLES graphics requirements (else XR_ERROR_GRAPHICS_REQUIREMENTS_CALL_MISSING -50).
            if (OpenXR.GetGraphicsRequirementsOpenGLESFn != null)
            {
                var req = new OpenXR.XrGraphicsRequirementsOpenGLESKHR { type = OpenXR.XR_TYPE_GRAPHICS_REQUIREMENTS_OPENGL_ES_KHR };
                int rg = OpenXR.GetGraphicsRequirementsOpenGLESFn(_instance, _systemId, out req);
                Log("xrGetGraphicsRequirementsOpenGLES=" + OpenXR.ResultName(rg) + " min=" + req.minApiVersionSupported + " max=" + req.maxApiVersionSupported);
            }
            else Err("GetGraphicsRequirementsOpenGLESFn null");

            // eye view sizes (no GL needed)
            var (ok, w, h) = EnumerateEyeViews();
            if (!ok) { Err("xrEnumerateViewConfigurationViews failed"); return; }
            _eyeW = w; _eyeH = h;
            Log("eye size recommended=" + _eyeW + "x" + _eyeH);

            // Unity scene
            BuildScene();

            // Fork integration: suppress the app's own cameras (dashboard Main Camera, UI/live cameras) so only
            // our eye cameras + trigger render. Prevents multi-camera SekaiRenderer interference + keeps Unity
            // from rendering anything to the Screen (we present via swapchain only).
            DisableForeignCameras();

            _instanceReady = true;
            Log("MainInit DONE (instance + scene ready). session deferred to render thread.");
        }

        // =================================================================== render-thread session init
        private void InitSession()
        {
            if (_sessionReady) return;

            IntPtr display = GLES.eglGetCurrentDisplay();
            IntPtr context = GLES.eglGetCurrentContext();
            Log("egl display=0x" + display.ToInt64().ToString("X") + " context=0x" + context.ToInt64().ToString("X"));
            if (display == IntPtr.Zero || context == IntPtr.Zero) { Err("no current EGL context on render thread"); return; }

            var binding = new OpenXR.XrGraphicsBindingOpenGLESAndroidKHR
            {
                type = OpenXR.XR_TYPE_GRAPHICS_BINDING_OPENGL_ES_ANDROID_KHR,
                next = IntPtr.Zero,
                display = display,
                config = IntPtr.Zero,   // EGLConfig may be NULL for OpenGLES per ext notes
                context = context
            };
            IntPtr bindingPtr = Marshal.AllocHGlobal(Marshal.SizeOf<OpenXR.XrGraphicsBindingOpenGLESAndroidKHR>());
            Marshal.StructureToPtr(binding, bindingPtr, false);

            var sci = new OpenXR.XrSessionCreateInfo
            {
                type = OpenXR.XR_TYPE_SESSION_CREATE_INFO,
                next = bindingPtr,
                createFlags = 0,
                systemId = _systemId
            };
            int r = OpenXR.CreateSessionFn(_instance, ref sci, out _session);
            Marshal.FreeHGlobal(bindingPtr);
            Log("xrCreateSession=" + OpenXR.ResultName(r) + " session=" + _session);
            if (r != OpenXR.XR_SUCCESS) { Err("xrCreateSession failed"); return; }
            ProbeEnvironmentBlendModes();

            // reference space: LOCAL (fallback VIEW)
            _locSpace = MakeReferenceSpace(OpenXR.XR_REFERENCE_SPACE_TYPE_LOCAL);
            if (_locSpace == OpenXR.XR_NULL_HANDLE)
            {
                Log("LOCAL refspace unavailable -> VIEW");
                _locSpace = MakeReferenceSpace(OpenXR.XR_REFERENCE_SPACE_TYPE_VIEW);
            }
            if (_locSpace == OpenXR.XR_NULL_HANDLE) { Err("no reference space"); return; }
            _viewSpace = _locSpace;

            // swapchain formats
            long chosen = PickSwapchainFormat();
            if (chosen == 0) { Err("no usable swapchain format"); return; }
            Log("swapchain format=0x" + chosen.ToString("X"));

            // two swapchains (one per eye)
            for (int eye = 0; eye < 2; eye++)
            {
                var swci = new OpenXR.XrSwapchainCreateInfo
                {
                    type = OpenXR.XR_TYPE_SWAPCHAIN_CREATE_INFO,
                    next = IntPtr.Zero,
                    createFlags = 0,
                    usageFlags = OpenXR.XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT | OpenXR.XR_SWAPCHAIN_USAGE_SAMPLED_BIT | OpenXR.XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT,
                    format = chosen,
                    sampleCount = 1,
                    width = (uint)_eyeW,
                    height = (uint)_eyeH,
                    faceCount = 1,
                    arraySize = 1,
                    mipCount = 1
                };
                r = OpenXR.CreateSwapchainFn(_session, ref swci, out _swapchain[eye]);
                Log("xrCreateSwapchain[" + eye + "]=" + OpenXR.ResultName(r) + " h=" + _swapchain[eye]);
                if (r != OpenXR.XR_SUCCESS) { Err("swapchain create failed"); return; }

                // enumerate images
                uint cnt = 0;
                r = OpenXR.EnumerateSwapchainImagesFn(_swapchain[eye], 0, out cnt, IntPtr.Zero);
                if (r != OpenXR.XR_SUCCESS || cnt == 0) { Err("swapchain image count failed " + OpenXR.ResultName(r)); return; }
                int stride = Marshal.SizeOf<OpenXR.XrSwapchainImageOpenGLESKHR>();
                IntPtr buf = Marshal.AllocHGlobal((int)cnt * stride);
                // Each image struct's .type must be pre-set to XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_ES_KHR or the
                // runtime rejects the fill with XR_ERROR_VALIDATION_FAILURE(-1).
                for (int i = 0; i < cnt; i++)
                {
                    var z = new OpenXR.XrSwapchainImageOpenGLESKHR { type = OpenXR.XR_TYPE_SWAPCHAIN_IMAGE_OPENGL_ES_KHR };
                    Marshal.StructureToPtr(z, IntPtr.Add(buf, i * stride), false);
                }
                r = OpenXR.EnumerateSwapchainImagesFn(_swapchain[eye], cnt, out cnt, buf);
                if (r != OpenXR.XR_SUCCESS) { Marshal.FreeHGlobal(buf); Err("swapchain images failed " + OpenXR.ResultName(r)); return; }
                _swapImages[eye] = new OpenXR.XrSwapchainImageOpenGLESKHR[cnt];
                for (int i = 0; i < cnt; i++)
                {
                    var img = Marshal.PtrToStructure<OpenXR.XrSwapchainImageOpenGLESKHR>(IntPtr.Add(buf, i * stride));
                    _swapImages[eye][i] = img;
                }
                Marshal.FreeHGlobal(buf);
                Log("swapchain[" + eye + "] images=" + cnt + " tex0=" + _swapImages[eye][0].image);
            }

            // Resources (session + refspace + swapchains + images) created. BeginSession is retried per-frame
            // in RunFrame until the session reaches READY (needs the app focused/resumed = headset worn).
            GLES.InitFbo();
            _sessionReady = true;
#if SEKAI_INPUT
            SetupInputActions(); // C3h: create action set + thumbstick/menu bindings, attach to session
#endif
            _running = true;
            Log("SESSION RESOURCES READY (beginSession deferred to focus)");
        }

        // =================================================================== per-frame
        // MAIN THREAD: pump OpenXR events (Meta rejects xrPollEvent from the render thread) + drive the
        // session lifecycle IDLE->READY->...->FOCUSED, and call xrBeginSession once the session is begin-able.
        private void Update()
        {
            // C2 (independent of the XR session): after boot, auto-enter the configured live, and when a live
            // is detected, retarget the eye cameras to SekaiRendererLive + the live camera's culling mask.
            if (Time.unscaledTime > _autoEnterDelay) TryAutoEnter();
            MaybeSwitchToLive();
            BootStageTick();
            CensusLive();   // C2i: distinguish live-not-spawned vs spawned-but-not-in-cullingMask vs no-audio

            if (!_sessionReady) return;
            PumpEvents();
            P2DiagTick();

            if (!_begun && (_sessionState == OpenXR.XR_SESSION_STATE_IDLE || _sessionState == OpenXR.XR_SESSION_STATE_READY))
            {
                var sbi = new OpenXR.XrSessionBeginInfo { type = OpenXR.XR_TYPE_SESSION_BEGIN_INFO, next = IntPtr.Zero, primaryViewConfigurationType = OpenXR.XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO };
                int rb2 = OpenXR.BeginSessionFn(_session, ref sbi);
                if (rb2 == OpenXR.XR_SUCCESS) { _begun = true; _endSessionCalled = false; Log("xrBeginSession SUCCESS (recovery)"); }
                else LogThrottled("xrBeginSession=" + OpenXR.ResultName(rb2) + " state=" + OpenXR.SessionStateName(_sessionState));
            }
            if (_sessionState == OpenXR.XR_SESSION_STATE_STOPPING)
            {
                // C3k: call xrEndSession ONCE (calling it every frame while STOPPING prevented the runtime from
                // transitioning to IDLE -> the session got stuck STOPPING -> compositor black forever after a focus
                // change). With the guard the runtime settles to IDLE and the re-begin above recovers on re-focus.
                if (!_endSessionCalled)
                {
                    _endSessionCalled = true;
                    _begun = false;
                    Log("session STOPPING -> xrEndSession (once)");
                    try { OpenXR.EndSessionFn(_session); } catch { }
                }
            }
        }

        // P2c diag (one-shot): at live+20s hide ALL VR layers for 3s and force a SolidColor clear so the eye RT
        // background is pure clear color; the alpha sampler then tells us whether the clear alpha survives the
        // Sekai post chain (expected 0) or gets stamped back to 1. Restores layer visibility afterwards.
        private float _p2TestAt, _p2RestoreAt, _p2DumpAt; private bool _p2TestDone; private bool[] _p2Saved; private ReSekai.ReSekaiVRLayer[] _p2SavedLayers;
        private void P2DiagTick()
        {
            if (_p2DumpAt > 0f && Time.unscaledTime >= _p2DumpAt)
            {
                _p2DumpAt = 0f;
                try
                {
                    if (_rtL != null) SaveRtPng(_rtL, "C5a_finalL.png");
                    if (_rtMaskL != null) SaveRtPng(_rtMaskL, "C5a_maskL.png");
                    Log("C5a diag dumped PNGs (finalL/maskL)");
                }
                catch (Exception ex) { Log("C5a dump threw: " + ex.Message); }
            }
            if (!_liveActive || _liveCam == null || _p2TestDone) return;
            if (_p2TestAt <= 0f) { _p2TestAt = Time.unscaledTime + 20f; Log("P2c diag scheduled +20s (hide all layers 3s, sample pure-clear alpha)"); return; }
            if (_p2RestoreAt > 0f)
            {
                if (Time.unscaledTime < _p2RestoreAt) return;
                if (_vrLayers != null && _p2Saved != null && _p2SavedLayers != null)
                    for (int i = 0; i < _p2SavedLayers.Length; i++) if (_p2Saved[i]) _vrLayers.SetShown(_p2SavedLayers[i], true);
                Log("C5a diag restored bg layers");
                _p2RestoreAt = 0f; _p2TestDone = true;
                return;
            }
            if (Time.unscaledTime < _p2TestAt) return;
            var cam = _liveCam;
            Log("P2c diag cam.clearFlags=" + cam.clearFlags + " bg=" + cam.backgroundColor + " eyeRt=" + (_rtL != null ? _rtL.format.ToString() : "-"));
            if (cam.clearFlags != CameraClearFlags.SolidColor) { cam.clearFlags = CameraClearFlags.SolidColor; Log("P2c diag forced clearFlags=SolidColor (alpha kept 0)"); }
            if (_vrLayers != null)
            {
                _p2SavedLayers = new[] { ReSekai.ReSekaiVRLayer.Stage, ReSekai.ReSekaiVRLayer.Audience, ReSekai.ReSekaiVRLayer.Screens };
                _p2Saved = new bool[_p2SavedLayers.Length];
                for (int i = 0; i < _p2SavedLayers.Length; i++) { _p2Saved[i] = _vrLayers.IsShown(_p2SavedLayers[i]); _vrLayers.SetShown(_p2SavedLayers[i], false); }
                Log("C5a diag hid bg layers 3s (chars/effects kept); saved=" + string.Join(",", _p2Saved));
            }
            _p2RestoreAt = Time.unscaledTime + 3f; _p2DumpAt = Time.unscaledTime + 1.6f;
        }

        // MAIN THREAD: apply the previous render-thread frame's poses to the eye cameras (they render in the
        // render phase after this), and do the offline dumps (RenderTexture/Texture2D APIs are main-thread).
        private void LateUpdate()
        {
            // Disable app cameras, then MANUALLY render each eye camera (ApplyEyeCameras now calls cam.Render()),
            // then queue the render-thread blit+submit LAST so it reads the RTs we just filled THIS frame. The eye
            // cameras are enabled=false (Unity does NOT auto-render them in this fork), so manual Render() is the
            // only thing that fills _rtL/_rtR -> fixes the MAD=0 "eye RTs were static background" symptom.
            DisableForeignCameras();
            // C3b: eye render + render-thread submit moved to EndOfFrameLoop (WaitForEndOfFrame), matching ReSekaiVR.
            // C3b probe1: at ~15s, re-enable the app camera to auto-render to its OWN target for 3 frames.
            if (_liveActive && !_probe1Done && _liveT0 >= 0f && Time.unscaledTime - _liveT0 > 15f)
            {
                _probe1Frames = 3; _probe1Done = true;
                Log("C3b probe1 START: app cam auto-render 3 frames, target=" + (_liveCamOrigTarget != null ? _liveCamOrigTarget.name : "null"));
            }
            if (_probe1Frames > 0 && _liveCam != null)
            {
                _liveCam.enabled = true;
                _liveCam.targetTexture = _rtL; // app cam's own target is null (renders to screen); force it into our eye RT so we can read the app's OWN render back
            }
            MaybeDump();
            LiveDump();   // C2l: capture eye images during live too
            LiveForensics(); // C2cc: time-based _ColorBuffer dump + material/texture census (6s/12s/20s after live)
            CameraCensus();  // C3c: per-5s camera+renderer census (which camera/renderer the cm phase uses)
            MaterialCensus(); // C3t: live+30s full material census manifest + HEALTH DIFF vs previous build
            PostDiag();       // C3u: live+40s URP post/ambient/shadow state (is post reaching our per-eye render?)
            EnsureLightRig(); // C3i: if StageManager's light rig (character ambient/directional/rim) is missing, create it
            FixFraming();     // C3i: once characters appear, move the frozen base to a close stage-side viewpoint
#if SEKAI_INPUT
            InputDiag();      // C3i: 1s log of sync return + raw stick reads + basePos (bisect binding vs app layer)
            InputButtons();   // C3m: A=next spot, B=prev spot, L3=recenter (desktop ReSekaiVR parity)
#endif
            StateSnapshot();   // C3j: 5s phase/state snapshot (rig counts, ambient len, framing, skinned, elapsed)

            // C1e unconditional status probe (runs even if _hasPose false, so we can tell whether ApplyEyeCameras
            // was ever reached). Throttled.
            if (Time.unscaledTime - _lastStatus > 2f)
            {
                _lastStatus = Time.unscaledTime;
                Log("status frame=" + _frame + " hasPose=" + _hasPose + " eyeRenderCalls=" + _eyeRenderCalls + " foreignDisabled=" + _foreignDisabledLast +
                    " view0pos=(" + _views[0].pose.position.x.ToString("F2") + "," + _views[0].pose.position.y.ToString("F2") + "," + _views[0].pose.position.z.ToString("F2") + ")" +
                    " view0ori=(" + _views[0].pose.orientation.x.ToString("F2") + "," + _views[0].pose.orientation.y.ToString("F2") + "," + _views[0].pose.orientation.z.ToString("F2") + "," + _views[0].pose.orientation.w.ToString("F2") + ")" +
                    " camFwd=(" + (_eyeCamL != null ? _eyeCamL.transform.forward.x.ToString("F2") : "?") + "," + (_eyeCamL != null ? _eyeCamL.transform.forward.y.ToString("F2") : "?") + "," + (_eyeCamL != null ? _eyeCamL.transform.forward.z.ToString("F2") : "?") + ")");
                ProbeRt(_rtL, "L"); ProbeRt(_rtR, "R");
            }

            // heartbeat (proves the player loop advances even pre-session)
            if (Time.unscaledTime - _lastLog > 1.5f)
            {
                _lastLog = Time.unscaledTime;
                Log("hb(main) frame=" + _frame + " instanceReady=" + _instanceReady + " sessionReady=" + _sessionReady +
                    " initTried=" + _initTried + " begun=" + _begun + " hasPose=" + _hasPose + " state=" + OpenXR.SessionStateName(_sessionState));
            }

            // C3b: the render-thread entry (FRAME_EVT) is now issued from EndOfFrameLoop AFTER the eye render.

            if (Time.unscaledTime - _lastDumpLog > 1.5f)
            {
                _lastDumpLog = Time.unscaledTime;
                Log("frame(main)=" + _frame + " sessionReady=" + _sessionReady + " hasPose=" + _hasPose +
                    " shouldRender=" + _shouldRender + " blitErr=" + _blitErrors);
            }
        }

        private float _lastDumpLog;

        // MAIN THREAD (legacy trigger-camera path): intentionally NOT the driver anymore; kept as a redundant
        // safety issue only when the session is NOT ready yet, so we never double-drive the render loop per frame.
        private void OnPostRender()
        {
            // no-op: the render-thread entry is issued from LateUpdate now. (Kept so the trigger camera is still a
            // plain camera; removing the event here prevents RunFrame being called twice per frame.)
        }

        // RENDER THREAD entry (via GL.IssuePluginEvent). This is the ONLY place touching the GL context.
        [MonoPInvokeCallback(typeof(RenderEventDelegate))]
        private static void OnRenderEvent(int evtId)
        {
            var d = _active;
            if (d == null || evtId != FRAME_EVT) return;
            try { d.RunFrame(); }
            catch (Exception e) { d.Err("RunFrame threw: " + e); }
        }

        private void RunFrame()
        {
            if (!_sessionReady)
            {
                if (!_initTried) { _initTried = true; InitSession(); }
                return;
            }

            // Frame loop runs only after the session is begun (main-thread Update pumps events + begins it).
            if (!_begun) return;

            var fwi = new OpenXR.XrFrameWaitInfo { type = OpenXR.XR_TYPE_FRAME_WAIT_INFO, next = IntPtr.Zero };
            var fs = new OpenXR.XrFrameState { type = OpenXR.XR_TYPE_FRAME_STATE };
#if SEKAI_INPUT
            if (_inputReady && _syncInfoPtr != IntPtr.Zero) { try { _syncRet = OpenXR.SyncActionsFn(_session, _syncInfoPtr); } catch (Exception e) { _syncRet = -999; } } // C3h/C3i: sync every frame before reading action state
#endif
            int rw = OpenXR.WaitFrameFn(_session, ref fwi, out fs);
            if (rw != OpenXR.XR_SUCCESS) { LogThrottled("xrWaitFrame=" + OpenXR.ResultName(rw)); return; }
            _predictedTime = fs.predictedDisplayTime;
            _shouldRender = fs.shouldRender != 0;

            long frameId;
            var fbi = new OpenXR.XrFrameBeginInfo { type = OpenXR.XR_TYPE_FRAME_BEGIN_INFO, next = IntPtr.Zero };
            int rb = OpenXR.BeginFrameFn(_session, ref fbi, out frameId);

            IntPtr layersPtr = IntPtr.Zero;
            uint layerCount = 0;
            if (_shouldRender && rb >= 0)
            {
                if (Locate()) layerCount = RenderAndBuildLayer(out layersPtr);
            }

            var fei = new OpenXR.XrFrameEndInfo
            {
                type = OpenXR.XR_TYPE_FRAME_END_INFO,
                next = IntPtr.Zero,
                displayTime = _predictedTime,
                environmentBlendMode = _maskActive ? OpenXR.XR_ENVIRONMENT_BLEND_MODE_ALPHA_BLEND : OpenXR.XR_ENVIRONMENT_BLEND_MODE_OPAQUE, // C6g: original OPAQUE look unless passthrough
                layerCount = layerCount,
                layers = layersPtr
            };
            int re = OpenXR.EndFrameFn(_session, ref fei);
            if (layersPtr != IntPtr.Zero) FreeLayer(layersPtr);
            if (re != OpenXR.XR_SUCCESS) LogThrottled("xrEndFrame=" + OpenXR.ResultName(re) + " begin=" + OpenXR.ResultName(rb) + " @f=" + _frame);

            _frame++;
        }

        private void PumpEvents()
        {
            if (OpenXR.PollEventFn == null) return;
            if (_evtBuf == IntPtr.Zero)
            {
                _evtBuf = Marshal.AllocHGlobal(EVT_SIZE);
                // zero-fill: xrPollEvent validates that .next == NULL (AllocHGlobal leaves garbage -> -1)
                for (int i = 0; i < EVT_SIZE; i += 4) Marshal.WriteInt32(_evtBuf, i, 0);
            }
            for (int guard = 0; guard < 32; guard++)
            {
                Marshal.WriteInt32(_evtBuf, 0, OpenXR.XR_TYPE_EVENT_DATA_BUFFER);
                int r = OpenXR.PollEventFn(_instance, _evtBuf);
                if (r != OpenXR.XR_SUCCESS)
                {
                    if (r != OpenXR.XR_EVENT_UNAVAILABLE) LogThrottled("xrPollEvent=" + OpenXR.ResultName(r));
                    break;
                }
                int type = Marshal.ReadInt32(_evtBuf, 0);
                if (type == OpenXR.XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED)
                {
                    int state = Marshal.ReadInt32(_evtBuf, 24);   // type@0,next@8,session@16,state@24
                    if (state != _sessionState || state == OpenXR.XR_SESSION_STATE_FOCUSED)
                        Log("SESSION_STATE -> " + OpenXR.SessionStateName(state));
                    _sessionState = state;
                }
                else Log("xrEvent type=" + type);
            }
        }

        // P1: read-only passthrough capability probe. Logs supported environment blend modes
        // (ALPHA_BLEND would enable plain transparent-background passthrough) and our current
        // submission params. Does NOT request or change any blend mode.
        private void ProbeEnvironmentBlendModes()
        {
            try
            {
                if (OpenXR.EnumerateEnvironmentBlendModesFn == null) Log("P1 xrEnumerateEnvironmentBlendModes fn=null");
                else
                {
                    uint count = 0;
                    int r = OpenXR.EnumerateEnvironmentBlendModesFn(_instance, _systemId, OpenXR.XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 0, out count, IntPtr.Zero);
                    string list = "?";
                    if (count > 0)
                    {
                        IntPtr buf = Marshal.AllocHGlobal((int)count * 4);
                        int r2 = OpenXR.EnumerateEnvironmentBlendModesFn(_instance, _systemId, OpenXR.XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, count, out count, buf);
                        var sb = new System.Text.StringBuilder();
                        for (int i = 0; i < count; i++) { int m = Marshal.ReadInt32(buf, i * 4); if (i > 0) sb.Append(','); sb.Append(BlendName(m)); }
                        Marshal.FreeHGlobal(buf);
                        list = sb.ToString() + " (ret=" + OpenXR.ResultName(r2) + ")";
                    }
                    Log("P1 xrEnumerateEnvironmentBlendModes(PRIMARY_STEREO) sys=" + _systemId + " => " + OpenXR.ResultName(r) + " count=" + count + " list=" + list);
                }
                Log("P1 note: core has no Get/Request blend fn; submission envBlend is chosen per-frame at xrEndFrame.");
                Log("P2 submit envBlend=ALPHA_BLEND(3) layerFlags=2 (passthrough on; capability list included ALPHA_BLEND)");
            }
            catch (Exception e) { Log("P1 probe threw: " + e.Message); }
        }
        private static string BlendName(int m) { return m == 1 ? "OPAQUE" : m == 2 ? "ADDITIVE" : m == 3 ? "ALPHA_BLEND" : ("M" + m); }

        private bool Locate()
        {
            var vli = new OpenXR.XrViewLocateInfo { type = OpenXR.XR_TYPE_VIEW_LOCATE_INFO, next = IntPtr.Zero, viewConfigurationType = OpenXR.XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, displayTime = _predictedTime, space = _locSpace };
            var vs = new OpenXR.XrViewState { type = OpenXR.XR_TYPE_VIEW_STATE };
            int count = 2;
            uint outCount = 0;
            int stride = Marshal.SizeOf<OpenXR.XrView>();
            IntPtr buf = Marshal.AllocHGlobal(stride * count);
            for (int i = 0; i < count; i++) { Marshal.StructureToPtr(new OpenXR.XrView { type = OpenXR.XR_TYPE_VIEW }, IntPtr.Add(buf, i * stride), false); }
            int r = OpenXR.LocateViewsFn(_session, ref vli, ref vs, (uint)count, out outCount, buf);
            if (r != OpenXR.XR_SUCCESS || outCount != 2)
            {
                Marshal.FreeHGlobal(buf);
                LogThrottled("xrLocateViews=" + OpenXR.ResultName(r) + " count=" + outCount);
                return false;
            }
            if ((vs.viewStateFlags & (OpenXR.XR_VIEW_STATE_ORIENTATION_VALID_BIT | OpenXR.XR_VIEW_STATE_POSITION_VALID_BIT)) != (OpenXR.XR_VIEW_STATE_ORIENTATION_VALID_BIT | OpenXR.XR_VIEW_STATE_POSITION_VALID_BIT))
            {
                LogThrottled("views not fully valid flags=0x" + vs.viewStateFlags.ToString("X"));
            }
            for (int i = 0; i < 2; i++) _views[i] = Marshal.PtrToStructure<OpenXR.XrView>(IntPtr.Add(buf, i * stride));
            Marshal.FreeHGlobal(buf);
            _hasPose = true;
            return true;
        }

        // render-thread: blit each eye RT into its swapchain image, build + return a pointer to a single
        // projection layer. Returns layerCount (0/1); sets outPtr to the layers array pointer.
        private uint RenderAndBuildLayer(out IntPtr outLayersPtr)
        {
            outLayersPtr = IntPtr.Zero;
            int[] acquireIdx = new int[2];
            uint[] dstTex = new uint[2];
            for (int eye = 0; eye < 2; eye++)
            {
                var acq = new OpenXR.XrSwapchainImageAcquireInfo { type = OpenXR.XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO, next = IntPtr.Zero };
                int r = OpenXR.AcquireSwapchainImageFn(_swapchain[eye], ref acq, out uint idx);
                if (r != OpenXR.XR_SUCCESS) { LogThrottled("acquire[" + eye + "]=" + OpenXR.ResultName(r)); return 0; }
                var wait = new OpenXR.XrSwapchainImageWaitInfo { type = OpenXR.XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO, next = IntPtr.Zero, timeout = TimeoutInfinite() };
                r = OpenXR.WaitSwapchainImageFn(_swapchain[eye], ref wait);
                if (r != OpenXR.XR_SUCCESS) { LogThrottled("waitSw[" + eye + "]=" + OpenXR.ResultName(r)); return 0; }
                acquireIdx[eye] = (int)idx;
                dstTex[eye] = _swapImages[eye][idx].image;
            }

            // blit
            uint srcL = _texL, srcR = _texR;
            string e1, e2;
            bool okL = GLES.BlitRgba(srcL, dstTex[0], _eyeW, _eyeH, out e1);
            bool okR = GLES.BlitRgba(srcR, dstTex[1], _eyeW, _eyeH, out e2);
            if (!okL || !okR) { _blitErrors++; LogThrottled("blit L=" + okL + "(" + e1 + ") R=" + okR + "(" + e2 + ")"); }

            // release
            for (int eye = 0; eye < 2; eye++)
            {
                var rel = new OpenXR.XrSwapchainImageReleaseInfo { type = OpenXR.XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO, next = IntPtr.Zero };
                OpenXR.ReleaseSwapchainImageFn(_swapchain[eye], ref rel);
            }

            // build 2 contiguous projection views + 1 projection layer, then a layers[] array of 1 pointer.
            int viewStride = Marshal.SizeOf<OpenXR.XrCompositionLayerProjectionView>();
            IntPtr viewsBuf = Marshal.AllocHGlobal(viewStride * 2);
            for (int eye = 0; eye < 2; eye++)
            {
                var pv = new OpenXR.XrCompositionLayerProjectionView
                {
                    type = OpenXR.XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW,
                    next = IntPtr.Zero,
                    pose = _views[eye].pose,
                    fov = _views[eye].fov,
                    subImage = new OpenXR.XrSwapchainSubImage
                    {
                        swapchain = _swapchain[eye],
                        imageRect = new OpenXR.XrRect2Di { offset = new OpenXR.XrOffset2Di { x = 0, y = 0 }, extent = new OpenXR.XrExtent2Di { width = _eyeW, height = _eyeH } },
                        imageArrayIndex = 0
                    }
                };
                Marshal.StructureToPtr(pv, IntPtr.Add(viewsBuf, eye * viewStride), false);
            }

            var proj = new OpenXR.XrCompositionLayerProjection
            {
                type = OpenXR.XR_TYPE_COMPOSITION_LAYER_PROJECTION,
                next = IntPtr.Zero,
                layerFlags = _maskActive ? OpenXR.XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT : 0UL, // C6g: flag only while passthrough
                space = _locSpace,
                viewCount = 2,
                views = viewsBuf
            };
            IntPtr projPtr = Marshal.AllocHGlobal(Marshal.SizeOf<OpenXR.XrCompositionLayerProjection>());
            Marshal.StructureToPtr(proj, projPtr, false);

            IntPtr layersArr = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(layersArr, projPtr);

            // stash for cleanup: we free projPtr + viewsBuf in FreeLayer(layersArr)
            _lastProjPtr = projPtr;
            _lastViewsBuf = viewsBuf;
            outLayersPtr = layersArr;
            return 1;
        }

        private IntPtr _lastProjPtr, _lastViewsBuf;
        private void FreeLayer(IntPtr layersArr)
        {
            if (_lastViewsBuf != IntPtr.Zero) { Marshal.FreeHGlobal(_lastViewsBuf); _lastViewsBuf = IntPtr.Zero; }
            if (_lastProjPtr != IntPtr.Zero) { Marshal.FreeHGlobal(_lastProjPtr); _lastProjPtr = IntPtr.Zero; }
            Marshal.FreeHGlobal(layersArr);
        }

        // =================================================================== pose -> Unity camera
        // Keep ONLY our eye cameras + trigger camera enabled; disable every other camera in the app (dashboard
        // Main Camera, live/UI cameras) each frame so nothing else renders to Screen or fights our swapchain path.
        private void DisableForeignCameras()
        {
            // C2f: HARD-disable every scene camera that isn't ours. enabled=false alone loses to the live system
            // re-enabling its SekaiRenderer camera each frame (C2d still spammed 72/s with blank+enabled=false).
            // FindObjectsOfTypeAll sees inactive cameras too; also SetActive(false) the GO (stickier). Dump once.
            Camera[] cams = Resources.FindObjectsOfTypeAll<Camera>();
            int disabled = 0;
            for (int i = 0; i < cams.Length; i++)
            {
                Camera c = cams[i];
                if (c == null || !c.gameObject.scene.IsValid()) continue;
                // (b) log EVERY newly-appearing scene camera (live cams spawn async after Core load)
                int id = c.gameObject.GetInstanceID();
                if (_seenCamIds.Add(id))
                    Log("NEW camera spawn: " + c.name + " (en=" + (c.enabled ? 1 : 0) + ",go=" + (c.gameObject.activeSelf ? 1 : 0) + ")");
                if (c == _eyeCamL || c == _eyeCamR || c == _triggerCam || c == _bootCam) continue;
                if (c == _liveCam) { c.enabled = false; continue; } // C2q: keep liveCam GO active (we Render it manually), just stop auto-render
                if (c.enabled || c.gameObject.activeSelf)
                {
                    if (PlayerPrefs.GetInt("SEKAI_SOFTDISABLE", 0) == 1)
                    {
                        // C2z ③ control (residual theory): keep the GO ACTIVE but stop it rendering live content
                        // into _ColorBuffer via culling=0 + target=null instead of SetActive(false). If under soft-disable
                        // the FIRST live frame ALSO goes black -> the earlier "frame1 colored" was the app cam's residual,
                        // NOT our manual eye render.
                        c.enabled = false;
                        c.cullingMask = 0;
                        c.targetTexture = null;
                        disabled++;
                        if (disabled <= 12) LogThrottled("soft-off cam " + c.name);
                    }
                    else
                    {
                        // C3b (eval #1 suspect): DO NOT deactivate the GameObject. SetActive(false) stops the
                        // MonoBehaviours on these app objects that write the per-frame global light quantity
                        // (SekaiGlobalSettings / SekaiCharacterAmbientLight) -> character toon multiplies by 0 ->
                        // black silhouettes. Only turn off the camera component; DisableForeignCameras re-asserts
                        // this every LateUpdate (which runs before Unity's camera render phase) so it won't auto-render.
                        c.enabled = false;
                        disabled++;
                        if (disabled <= 12) LogThrottled("off(enabled-only) cam " + c.name);
                    }
                }
            }
            // (c) C2G decisive: ALSO kill our own eye cams -> if GL still 72/s the source is Core background GL
            // (live system SekaiBuffer/MRT via CommandBuffer/Blit, not any camera); if GL->0 it's our eye render chain.
#if SEKAI_C2G
            if (_liveActive)
            {
                if (_eyeCamL != null && _eyeCamL.enabled) _eyeCamL.enabled = false;
                if (_eyeCamR != null && _eyeCamR.enabled) _eyeCamR.enabled = false;
            }
#endif
            _foreignDisabledLast = disabled;
            if (!_camDumpDone && _liveActive)
            {
                _camDumpDone = true;
                var sb = new StringBuilder("[XRsb] CORE cameras: ");
                for (int i = 0; i < cams.Length; i++)
                {
                    var c = cams[i];
                    if (c == null || !c.gameObject.scene.IsValid()) continue;
                    sb.Append(c.name).Append("(en=").Append(c.enabled ? 1 : 0)
                      .Append(",go=").Append(c.gameObject.activeSelf ? 1 : 0).Append(") ");
                }
                Log(sb.ToString());
            }
        }
        private int _foreignDisabledLast;
        private bool _camDumpDone;
        private readonly System.Collections.Generic.HashSet<int> _seenCamIds = new System.Collections.Generic.HashSet<int>();

        // C2: auto-enter via the app's own boot path (gated by pref/define). BACKOFF: at most 3 attempts, >=8s apart,
        // never every-frame (per-frame Setup retry was the suspected cause of the synthetic-stage GL_INVALID spike).
        private void TryAutoEnter()
        {
            if (_liveActive || _enterAttempts >= 5 || Time.unscaledTime < _nextEnterTime) return;
#if !SEKAI_AUTOENTER
            // C8b: the VR boot home is the default entry now; auto-direct entry is debug-only
            // (compile define SEKAI_AUTOENTER, or Pref SEKAI_AUTOENTER=1 for a quick device test).
            if (PlayerPrefs.GetInt("SEKAI_AUTOENTER", 0) != 1) return;
#endif
            int defId = 0;
#if SEKAI_C2
            defId = 498;   // C2 build default: auto-enter vl 498 (6th Anniversary スペシャルソロライブ 雫, musicId 429; user verified-played)
#endif
            int id = PlayerPrefs.GetInt("SEKAI_AUTOVL_ID", defId);
            if (id <= 0) return;
            _enterAttempts++;
            _nextEnterTime = Time.unscaledTime + 8f;
            Log("auto-enter attempt " + _enterAttempts + " vl=" + id);
            EnterLiveAsync(id);   // async UniTaskVoid -> fire-and-forget
        }

        private async UniTaskVoid EnterLiveAsync(int id)
        {
            try
            {
                var ct = System.Threading.CancellationToken.None;
                var bootData = new global::Sekai.VirtualLiveBootData { IncludeAudienceAvatars = false };
                if (!bootData.PrepareSetlists(id)) { Err("PrepareSetlists(" + id + ") false (id not in master)"); return; }

                // C2j: replicate the dashboard's FULL pipeline (my earlier Setup() only did pre-download, so the
                // live CONTENT bundle list incl live_pv/model/stage/0015 was never fetched -> scene instantiate died).
                await EnsureDownloadedAsync(bootData.GetPreDownloadAssetBundleNameList(), ct, "pre");
                bootData.FinalizeAfterPreDownload();
                var full = bootData.GetDownloadAssetBundleNameList();
                await EnsureDownloadedAsync(full, ct, "full");
                await global::ReSekai.ReSekaiBundlePatcher.PrepareAsync(
                    global::Sekai.VLPlayer.VLCdnClient.GetStoragePaths(full), (d, t) => { }, ct);

                global::Sekai.VirtualLiveBootData.ActiveBootData = bootData;
                global::Sekai.Core.EntryPoint.PlayMode = global::Sekai.Core.PlayMode.SuperVirtualLive;
                CP.SingletonMonoBehaviour<global::Sekai.SceneManager>.Instance.RequestScene(global::Sekai.SceneManager.Scene.Core);
                Log("C2j auto-enter vl=" + id + " full bundles=" + (full != null ? full.Count : -1) + " -> RequestScene(Core)");
            }
            catch (Exception e) { Err("auto-enter threw: " + e); }
        }

        private async UniTask EnsureDownloadedAsync(System.Collections.Generic.List<string> bundles, System.Threading.CancellationToken ct, string tag)
        {
            if (bundles == null || bundles.Count == 0) { Log("download[" + tag + "] empty list"); return; }
            var missing = global::Sekai.VLPlayer.VLCdnClient.GetMissingBundles(bundles);
            Log("download[" + tag + "] total=" + bundles.Count + " missing=" + missing.Count);
            if (missing.Count > 0 && !global::Sekai.VLPlayer.VLCdnClient.IsCdnReady)
            {
                bool ok = await global::Sekai.VLPlayer.VLCdnClient.SyncAllAsync(false, null, ct);
                Log("download[" + tag + "] SyncAllAsync=" + ok);
                missing = global::Sekai.VLPlayer.VLCdnClient.GetMissingBundles(bundles);
            }
            int seen = missing.Count;
            await global::Sekai.VLPlayer.VLCdnClient.DownloadBundlesAsync(missing, (text, p) =>
            {
                if ((int)(p * 4) != lastDlTick) { lastDlTick = (int)(p * 4); Log("download[" + tag + "] " + (p * 100f).ToString("F0") + "% " + text); }
            }, ct);
            Log("download[" + tag + "] done (was missing " + seen + ")");
        }
        private int _lastDlTick;

        private int lastDlTick;

        // B' (C2n): forward renderer can't run Sekai/Live/* toon shaders -> characters render black. Swap them to
        // URP Unlit (light-independent, shows albedo) preserving the main texture; hide cross-shadow cards.
        private readonly System.Collections.Generic.HashSet<int> _fallbackDone = new System.Collections.Generic.HashSet<int>();
        private int _fallbackSwapped, _fallbackHidden;
        private float _lastBlitSrcLog;
        private int _liveCalls;                 // C2x: count eye renders AFTER live (verify on first 3)
        private int _prevLiveInstId;            // C2y: prev SekaiRenderer Setup instance id
        private uint _prevSrcNative;            // C2y: prev resolved _ColorBuffer native ptr
        private uint _prevColorBufNative;       // C2x: delay-one-frame blit source (last frame's _ColorBuffer)
        private bool _enumeratedColorBufs;
        private void ApplySekaiShaderFallback()
        {
            if (PlayerPrefs.GetInt("SEKAI_SHADERFB", 0) != 1) return; // C2o A-route: use real Sekai shaders; B' fallback opt-in only
            if (fbShader == null)
                fbShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture")
                           ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            if (fbShader == null) { LogThrottled("no fallback shader found"); return; }
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (r == null || !r.gameObject.scene.IsValid()) continue;
                int id = r.GetInstanceID();
                if (_fallbackDone.Contains(id)) continue;
                var shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0) continue;
                bool touched = false;
                var inst = r.materials; // per-instance copies to mutate
                for (int i = 0; i < inst.Length && i < shared.Length; i++)
                {
                    var m = shared[i];
                    if (m == null || m.shader == null || m.shader.name == null) continue;
                    if (!m.shader.name.StartsWith("Sekai/")) continue;
                    if (m.shader.name.Contains("Shadow"))
                    {
                        r.gameObject.SetActive(false); _fallbackHidden++; touched = true; break;
                    }
                    var nm = new Material(fbShader);
                    var main = m.mainTexture;
                    if (main != null) { nm.mainTexture = main; nm.SetTexture("_BaseMap", main); nm.SetTexture("_MainTex", main); }
                    else nm.color = new Color(0.8f, 0.8f, 0.85f, 1f);
                    nm.SetColor("_BaseColor", Color.white);
                    if (nm.HasProperty("_Color")) nm.SetColor("_Color", Color.white);
                    inst[i] = nm; _fallbackSwapped++; touched = true;
                }
                if (touched) { r.materials = inst; _fallbackDone.Add(id); }
            }
            if (_fallbackSwapped + _fallbackHidden > 0)
                Log("SekaiFallback swapped=" + _fallbackSwapped + " hiddenShadow=" + _fallbackHidden + " fb=" + fbShader.name);
        }
        private Shader fbShader;

        // When a live is up: retarget eye cams to SekaiRendererLive (single-view per-eye) + the live camera's
        // C2c: live uses the CLEAN ForwardRenderer by default (SekaiRendererLive spams GL_INVALID ~3133 even
        // single-view on Quest GLES -> author's "Unity/Sekai XR incompatible" holds even without multiview).
        // Set pref SEKAI_LIVESEKAI=1 to retry SekaiRendererLive (fidelity experiment, not the default).
        // C8b: exit the live through the app's own return path (VLPlayerController.ReturnToDashboard ->
        // PreExit/Release -> RequestScene(VLBoot)); then re-arm our boot home instead of the 2D dashboard.
        private void ExitLiveToBoot()
        {
            try
            {
                var vlc = FindObjectOfType<global::Sekai.VLPlayer.VLPlayerController>();
                if (vlc != null) { vlc.ReturnToDashboard(); Log("C8b ReturnToDashboard issued"); }
                else Log("C8b exit: no VLPlayerController");
                // C10r: drop the boot flags the app uses to (re)enter a live, otherwise MaybeSwitchToLive flips
                // _liveActive back on while the live scene objects are still unloading.
                try { global::Sekai.VirtualLiveBootData.ActiveBootData = null; } catch (Exception be) { Log("C10r clear bootdata threw: " + be.Message); }
                _exitAtUnscaled = Time.unscaledTime;
            }
            catch (Exception e) { Log("C8b exit threw: " + e.Message); }

            _liveActive = false;
            _baseCaptured = false;
            _basePos = Vector3.zero; _baseRot = Quaternion.identity;
            _liveCam = null; _liveCamOrigTarget = null;
            _spotsReady = false;
            _enterAttempts = 0; _nextEnterTime = Time.unscaledTime + 3f;
            if (_flatOff != null) { try { _flatOff.Dispose(); } catch { } _flatOff = null; _flatBeginLogged = false; }
            _vrLayers = null;
            if (_vrMenu != null) { try { Destroy(_vrMenu.gameObject); } catch { } _vrMenu = null; }
            // C10: always rebuild a fresh boot home (the old one may be stale after the live scene unload)
            if (_bootMenu != null) { try { Destroy(_bootMenu.gameObject); } catch { } _bootMenu = null; }
            try
            {
                _bootMenu = BootMenuV1.Create(null);
                _bootMenu.gameObject.SetActive(true);
                HeadWorld(out Vector3 hp, out Vector3 hf);
                _bootMenu.Recenter(hp, hf);
                Log("C10 boot home shown again (after exit) pos=" + F3(_bootMenu.Root != null ? _bootMenu.Root.position : Vector3.zero));
            }
            catch (Exception e) { Log("C10 boot recreate threw " + e.GetType().Name + ": " + e.Message); }
            _bootAnchored = true;
        }

        private float _bootNextLog; private bool _bootAnchored;
        private void BootLog(string msg)
        {
            if (Time.unscaledTime < _bootNextLog) return;
            _bootNextLog = Time.unscaledTime + 5f;
            Log("[BOOTSTATE] " + msg);
        }
        private void BootStageTick()
        {
            if (_liveCam != null) { _bootAnchored = false; return; }
            if (!_sessionReady || !_hasPose)
            {
                BootLog("wait sessionReady=" + _sessionReady + " hasPose=" + _hasPose + " state=" + OpenXR.SessionStateName(_sessionState));
                return;
            }
            if (_bootMenu == null)
            {
                try
                {
                    bool master = false;
                    try { master = Sekai.VLPlayer.VLBootDashboard.IsMasterLoaded; } catch (Exception me) { Log("[BOOTSTATE] master check threw " + me.GetType().Name + ": " + me.Message); }
                    Log("[BOOTSTATE] creating boot menu (masterLoaded=" + master + " state=" + OpenXR.SessionStateName(_sessionState) + ")");
                    _bootMenu = BootMenuV1.Create(null);
                    _bootMenu.gameObject.SetActive(true);
                    int pm = 1 << BootMenuV1.UiLayer;
                    Log("[BOOTSTATE] created ok; panelLayer=" + BootMenuV1.UiLayer + " bootCamMask=" + (_bootCam != null ? _bootCam.cullingMask : -1) + " expect=" + pm);
                    HeadWorld(out Vector3 hp0, out Vector3 hf0);
                    _bootMenu.Recenter(hp0, hf0);
                    _bootAnchored = true;
                    Log("C8e boot home shown+anchored (state=" + OpenXR.SessionStateName(_sessionState) + ")");
                }
                catch (Exception e) { Log("[BOOTSTATE] create threw " + e.GetType().Name + ": " + e.Message + " | " + e.StackTrace); }
                return;
            }
            // Menu exists: re-anchor once when we first get a focused session (it may have been created from a
            // pre-focus/partial pose, placing it where the user cannot see it).
            if (!_bootAnchored && _sessionState == OpenXR.XR_SESSION_STATE_FOCUSED)
            {
                HeadWorld(out Vector3 hp, out Vector3 hf);
                _bootMenu.Recenter(hp, hf);
                _bootAnchored = true;
                Log("C8e boot home re-anchored on FOCUSED");
            }
            // C10p watchdog: the boot home must always be visible without a live.
            try
            {
                bool active = _bootMenu.gameObject.activeSelf;
                Vector3 pnl = _bootMenu.Root != null ? _bootMenu.Root.position : Vector3.zero;
                HeadWorld(out Vector3 hw, out Vector3 _hf);
                float dh = Vector2.Distance(new Vector2(pnl.x, pnl.z), new Vector2(hw.x, hw.z));
                float dy = Mathf.Abs(pnl.y - hw.y);
                if (!active || dh > 0.9f || dy > 0.6f)
                {
                    if (!active) _bootMenu.gameObject.SetActive(true);
                    if (dh > 0.9f || dy > 0.6f || !_bootAnchored) _bootMenu.Recenter(hw, _hf);
                    _bootAnchored = true;
                    Log("C10p boot home re-shown (watchdog) active=" + active + " dh=" + dh.ToString("F2") + " dy=" + dy.ToString("F2"));
                }
            }
            catch (Exception e) { LogThrottled("C10p boot watchdog threw: " + e.Message); }
            if (_liveActive) return; // C10r: live owns the pipeline; no fake boot ticks
            BootLog("tick menu=1 state=" + OpenXR.SessionStateName(_sessionState) + " anchored=" + _bootAnchored +
                " pos=" + F3(_bootMenu.Root != null ? _bootMenu.Root.position : Vector3.zero) +
                " head=" + F3(HeadPosVec()));
        }
        private Vector3 HeadPosVec() { HeadWorld(out Vector3 p, out Vector3 _); return p; }

        private void MaybeSwitchToLive()
        {
            if (_liveActive) return;
            // C10r: after an exit, refuse auto re-entry for 8s and require an explicit boot request.
            if (_exitAtUnscaled > 0f && Time.unscaledTime - _exitAtUnscaled < 8f)
            {
                if (Time.unscaledTime - _exitAtUnscaled < 1f) Log("C10r live re-enter blocked (cooldown)");
                return;
            }
            if (global::Sekai.VirtualLiveBootData.ActiveBootData == null) return;
            var ctrl = FindObjectOfType<global::Sekai.Core.VirtualLive.VirtualLiveController>();
            if (ctrl == null || ctrl.VirtualLiveCameraManager == null) return;
            Camera liveCam = ctrl.VirtualLiveCameraManager.Camera;
            if (liveCam == null) return;

            bool blank = PlayerPrefs.GetInt("SEKAI_LIVEBLANK", 0) == 1;
#if SEKAI_C2D
            blank = true;   // C2d diagnostic: eye cams render NOTHING after live -> isolates my-eye-vs-app-cameras
#endif
            if (blank)
            {
                // Keep the app's own Sekai cameras hard-disabled (DisableForeignCameras runs each LateUpdate);
                // eye cams cullingMask=0 => they render only clear, no live scene content. If GL spam STOPS -> the
                // spam was my eye cams rendering live Sekai content/materials (shader wall). If it PERSISTS -> it is
                // the app's own live cameras/pipeline features still running (disable/feature hunt is the fix).
                if (_eyeCamL != null) _eyeCamL.cullingMask = 0;
                if (_eyeCamR != null) _eyeCamR.cullingMask = 0;
                if (_marker != null) _marker.SetActive(false);
                _liveActive = true;
                Log("LIVE detected but BLANK (C2d): eye culling=0, app cams disabled -> watch GL rate");
                return;
            }

            // C2o (A route): default = SekaiRendererLive (idx5, all 13 features) on OUR eye cams with app anchors
            // hard-disabled — the combo never tested. Pref SEKAI_LIVEFORWARD=1 falls back to clean ForwardRenderer.
            int idx = FindRendererIndexByName("SekaiRendererLive");
            if (idx < 0) idx = _stockRendererIndex;
            if (PlayerPrefs.GetInt("SEKAI_LIVEFORWARD", 0) == 1) idx = _stockRendererIndex;
            if (_eyeCamL != null) { if (idx >= 0) SetEyeRenderer(_eyeCamL, idx); _eyeCamL.cullingMask = liveCam.cullingMask; _eyeCamL.enabled = false; }
            if (_eyeCamR != null) { if (idx >= 0) SetEyeRenderer(_eyeCamR, idx); _eyeCamR.cullingMask = liveCam.cullingMask; _eyeCamR.enabled = false; }
#if SEKAI_CLONECAM
            // C2dd (single variable): replace the bare eye cams with CLONES of the app's liveCam GameObject so they
            // inherit the FULL component set (UniversalAdditionalCameraData, post/volume, Sekai camera scripts, ...).
            // Hypothesis: stage shaders need no per-camera state (they render) but character Toon-v3 lighting does
            // (it renders black on bare cams). Author ReSekaiVR renders per-eye with the app MainCamera.
            try
            {
                Camera cl = CloneCamFrom(liveCam, "EyeCamL_clone", _rtL, idx);
                Camera cr = CloneCamFrom(liveCam, "EyeCamR_clone", _rtR, idx);
                if (cl != null && cr != null) { _eyeCamL = cl; _eyeCamR = cr; Log("C2dd cloned eye cams from liveCam (full component set)"); }
                else Log("C2dd clone FAILED cl=" + (cl != null) + " cr=" + (cr != null));
            }
            catch (Exception e) { Log("C2dd clone threw: " + e.Message); }
#endif
            if (_marker != null) _marker.SetActive(false);
            // C2k: live viewpoint = the live camera's transform (stage/characters are authored around it, NOT the
            // XR world origin my eye cams sat at). Hide synthetic cubes so they don't contaminate the eye image.
            _liveCam = liveCam;
            if (_bootMenu != null) { try { _bootMenu.gameObject.SetActive(false); } catch { } Log("C8a boot home hidden (live started)"); }
            _liveCamOrigTarget = liveCam.targetTexture; // C3b probe1: remember the app camera's own render target
            // C6a: parity with upstream desktop VR (ReSekaiVR.OnRenderingStarted): while the eyes render, a
            // top-priority global volume turns flat-only screen effects off and flares/particles are re-aligned.
            if (_flatOff == null)
            {
                try { _flatOff = new ReSekai.ReSekaiFlatEffectsOff(liveCam.gameObject.layer); Log("C6a FlatEffectsOff created"); }
                catch (Exception e) { Log("C6a FlatEffectsOff threw: " + e.Message); }
            }
            // C3q: world-space layer menu + ReSekaiVRLayers (layer hiding). Root = the live player (stage/performers under it).
            if (_vrLayers == null)
            {
                try
                {
                    var vlc = FindObjectOfType<global::Sekai.VLPlayer.VLPlayerController>();
                    Transform root = vlc != null ? vlc.transform : null;
                    _vrLayers = new ReSekai.ReSekaiVRLayers(root);
                    _vrMenu = VRWorldMenu.Create(liveCam, _vrLayers);
                    _vrMenu.OnPrevSpot = () => { if (_spotsReady) PlaceAt((_spotIdx - 1 + _spotPos.Length) % _spotPos.Length); };
                    _vrMenu.OnNextSpot = () => { if (_spotsReady) PlaceAt((_spotIdx + 1) % _spotPos.Length); };
                    _vrMenu.OnRecenter = () => { if (_spotsReady) PlaceAt(_spotIdx); };
                    _vrMenu.OnExitLive = ExitLiveToBoot; // C8b: temporary exit row (menu redesign later)
                    // C3x: controller model proxy (shown only while the menu is open).
                    if (_handProxy == null)
                    {
                        _handProxy = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        _handProxy.name = "SekaiXR HandProxy";
                        var col = _handProxy.GetComponent<Collider>(); if (col != null) UnityEngine.Object.Destroy(col);
                        _handProxy.transform.localScale = new Vector3(0.05f, 0.05f, 0.14f);
                        _handProxy.SetActive(false);
                    }
                    Log("C3q VR layers + world menu created (root=" + (root != null ? root.name : "null") + ")");
                }
                catch (Exception e) { Log("C3q menu create threw: " + e.Message); }
            }
            _liveCalls = 0; _enumeratedColorBufs = false;   // C2x: fresh verify window at live entry
            global::Sekai.Rendering.SekaiRenderer.ManualNoRelease = true; // C2y: keep _ColorBuffer alive across renderer Dispose
            _prevLiveInstId = 0; _prevSrcNative = 0;
            // C2p: freeze base = liveCam pose at entry (one-shot). After this, eye cams compose XR head on THIS
            // fixed base, so the stage is world-locked and the user can walk/turn/lean freely.
            if (!_baseCaptured) { _basePos = liveCam.transform.position; _baseRot = liveCam.transform.rotation; _baseCaptured = true; _startPos = _basePos; _startRot = _baseRot; }
            if (_synthetic != null) foreach (var g in _synthetic) if (g != null) g.SetActive(false);
            Vector3 sp = liveCam.transform.position;
            string firstChar = "none"; float dist = -1f;
            foreach (var s in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (s == null || !s.gameObject.scene.IsValid() || !s.enabled || !s.gameObject.activeInHierarchy) continue;
                Bounds b = s.bounds; firstChar = s.gameObject.name; dist = Vector3.Distance(sp, b.center);
                break;
            }
            _liveActive = true;
            _liveT0 = Time.unscaledTime; _forensicStage = 0; // C2cc: time-based forensics anchor
            Log("LIVE detected -> eye cams idx=" + idx + " culling=0x" + liveCam.cullingMask.ToString("X") +
                " base=liveCam pos=(" + sp.x.ToString("F2") + "," + sp.y.ToString("F2") + "," + sp.z.ToString("F2") + ")" +
                " firstChar=" + firstChar + " dist=" + dist.ToString("F2") + " synthHidden=" + (_synthetic != null ? _synthetic.Count : 0));
        }

        // C2i census: after live, every 5s (<=10 samples) log active SkinnedMeshRenderers (characters), how many
        // are within the eye cam cullingMask (+ a name/layer sample), total renderers, and playing AudioSources.
        private float _nextCensus;
        private int _censusCount;
        private void CensusLive()
        {
            if (!_liveActive || _censusCount >= 10 || Time.unscaledTime < _nextCensus) return;
            _nextCensus = Time.unscaledTime + 5f; _censusCount++;
            ApplySekaiShaderFallback();   // B' (C2n): swap Sekai shaders -> URP Unlit so characters aren't black
            int eyeMask = _eyeCamL != null ? _eyeCamL.cullingMask : 0;
            int skinnedActive = 0, skinnedInMask = 0;
            var sb = new StringBuilder();
            foreach (var s in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (s == null || !s.gameObject.scene.IsValid() || !s.enabled || !s.gameObject.activeInHierarchy) continue;
                skinnedActive++;
                int layer = s.gameObject.layer;
                bool inMask = (eyeMask & (1 << layer)) != 0;
                if (inMask) skinnedInMask++;
                if (skinnedActive <= 6 && sb.Length < 320)
                {
                    Vector3 c = s.bounds.center; Vector3 e = s.bounds.size;
                    sb.Append(s.gameObject.name).Append("(L").Append(layer).Append(inMask ? "/in" : "/OUT")
                      .Append(" c=").Append(c.x.ToString("F1")).Append(",").Append(c.y.ToString("F1")).Append(",").Append(c.z.ToString("F1"))
                      .Append(" sz=").Append(e.x.ToString("F1")).Append(",").Append(e.y.ToString("F1")).Append(",").Append(e.z.ToString("F1")).Append(") ");
                }
            }
            int renderers = 0;
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
                if (r != null && r.gameObject.scene.IsValid() && r.enabled && r.gameObject.activeInHierarchy) renderers++;
            int audioPlaying = 0;
            foreach (var a in Resources.FindObjectsOfTypeAll<AudioSource>())
                if (a != null && a.isActiveAndEnabled && a.isPlaying) audioPlaying++;
            if (_censusCount == 2 || _censusCount == 6) DumpCandidateRTs();
            Log("CENSUS#" + _censusCount + " skinnedActive=" + skinnedActive + " skinnedInEyeMask=" + skinnedInMask +
                " renderersActive=" + renderers + " audioPlaying=" + audioPlaying +
                " eyeCulling=0x" + eyeMask.ToString("X") + " sample[" + sb + "]");

            // C2m shader probe: list material shader names for a few skinned (characters) + a few non-skinned
            // (stage/decor = the black plane). Confirms "Sekai shader present but renders black under forward".
            var sh = new StringBuilder();
            int cnt = 0;
            foreach (var s in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (s == null || !s.gameObject.scene.IsValid() || !s.enabled || !s.gameObject.activeInHierarchy) continue;
                var m = s.sharedMaterial;
                sh.Append(s.gameObject.name).Append(":").Append(m != null && m.shader != null ? m.shader.name : "NULL").Append("  ");
                if (++cnt >= 6) break;
            }
            Log("SHADERS skinned[" + sh + "]");
            var st = new StringBuilder(); int cnt2 = 0;
            Vector3 camPos = _liveCam != null ? _liveCam.transform.position : Vector3.zero;
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (r == null || r is SkinnedMeshRenderer || !r.gameObject.scene.IsValid()) continue;
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                var m = r.sharedMaterial;
                Vector3 c = r.bounds.center;
                if (Vector3.Distance(c, camPos) > 40f) continue; // near the live viewpoint (stage/black plane area)
                st.Append(r.gameObject.name).Append(":").Append(m != null && m.shader != null ? m.shader.name : "NULL")
                  .Append("@").Append(c.x.ToString("F0")).Append(",").Append(c.y.ToString("F0")).Append(",").Append(c.z.ToString("F0")).Append("  ");
                if (++cnt2 >= 10) break;
            }
            Log("SHADERS stage[" + st + "]");
        }

        private int FindRendererIndexByName(string name)
        {
            var asset = UnityEngine.Rendering.GraphicsSettings.renderPipelineAsset as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset
                ?? UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (asset == null) return -1;
            var f = typeof(UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset).GetField("m_RendererDataList",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            System.Collections.IList list = f != null ? f.GetValue(asset) as System.Collections.IList : null;
            if (list == null) return -1;
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i] as UnityEngine.Object;
                if (d != null && d.name == name) return i;
            }
            return -1;
        }

        private void SetEyeRenderer(Camera cam, int idx)
        {
            var acad = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (acad == null) acad = cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            acad.SetRenderer(idx);
        }

        // C2dd: clone the app camera's GameObject (full component set) into a per-eye camera.
        private Camera CloneCamFrom(Camera src, string name, RenderTexture rt, int rendererIdx)
        {
            if (src == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(src.gameObject);
            go.name = name;
            var cam = go.GetComponent<Camera>();
            if (cam == null) { UnityEngine.Object.Destroy(go); return null; }
            foreach (var al in go.GetComponents<AudioListener>()) UnityEngine.Object.Destroy(al); // avoid duplicate listener
            cam.targetTexture = rt;
            cam.enabled = false;
            cam.forceIntoRenderTexture = true;
            if (rendererIdx >= 0) SetEyeRenderer(cam, rendererIdx);
            return cam;
        }

        // Pick the clean STOCK forward renderer. Heuristic "first UniversalRendererData" previously matched the
        // OverdrawRenderer (index 3) -> a debug renderer that draws nothing normal -> eye RTs stayed black. The
        // real plain forward is the one named "ForwardRenderer" (zero custom features). Log all renderers once.
        private int FindStockRendererIndex()
        {
            var asset = UnityEngine.Rendering.GraphicsSettings.renderPipelineAsset
                as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset
                ?? UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline
                as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (asset == null) return -1;
            var f = typeof(UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset).GetField("m_RendererDataList",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            System.Collections.IList list = f != null ? f.GetValue(asset) as System.Collections.IList : null;
            if (list == null) return -1;
            int fallback = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (d == null) { Log("renderer[" + i + "] = <null>"); continue; }
                string nm = (d as UnityEngine.Object) != null ? (d as UnityEngine.Object).name : "?";
                string tn = d.GetType().Name;
                int featCount = 0;
                var rp = d.GetType().GetProperty("rendererFeatures",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                var feats = rp != null ? rp.GetValue(d) as System.Collections.IList : null;
                if (feats != null) featCount = feats.Count;
                Log("renderer[" + i + "] name=" + nm + " type=" + tn + " features=" + featCount);
                if (nm != null && nm.StartsWith("ForwardRenderer")) return i;   // clean stock forward
                if (fallback < 0 && tn == "UniversalRendererData" && featCount == 0) fallback = i;
            }
            return fallback;
        }

        private void ApplyEyeCameras()
        {
            // C2t (A route, consolidated): use OUR eye cams (idx5 SekaiRendererLive) only. SekaiRenderer writes its
            // composed image to its own back buffer (LastColorAttachmentStatic), NOT to camera.targetTexture. So per
            // eye: manual Render() the eye cam, then immediately blit that back buffer into the eye RT (sequential
            // L->blit->R->blit avoids the shared back buffer being overwritten). liveCam only supplies base pose.
            if (!(_liveActive && _baseCaptured) && _bootMenu != null && _bootCam != null)
            {
                RenderAppCamEyes(); // C8a: boot home per-eye render (display + coverage mask + passthrough)
                _eyeRenderCalls++;
                ProbeEyeAlpha();
                return;
            }
            if (_liveActive && _baseCaptured)
            {
#if SEKAI_APPCAM
                // C3 (authoritative ReSekaiVR.RenderEyes replica): drive the APP's own main camera (liveCam) per eye
                // instead of bare eye cams. The app camera carries the per-camera Sekai state (light rig/volume/
                // components) that character Toon-v3 needs -> bare cams rendered chars as black silhouettes.
                RenderAppCamEyes();
#else
                RenderEyeCam(_eyeCamL, _rtL, _views[0]);
                RenderEyeCam(_eyeCamR, _rtR, _views[1]);
#endif
                _eyeRenderCalls++;
                ProbeEyeAlpha();
            if (_eyeRenderCalls <= 3 || Time.unscaledTime - _lastRtProbe > 2f)
                {
                    _lastRtProbe = Time.unscaledTime;
                    ProbeRt(_rtL, "L"); ProbeRt(_rtR, "R");
                    Log("C2t eyeCamRender calls=" + _eyeRenderCalls + " setupCount=" + global::Sekai.Rendering.SekaiRenderer.SetupCount);
                }
                return;
            }

            // C1f: position both eye cams, place ONE shared bright marker dead-center on their average view ray
            // (shared world point => L/R parallax; on-axis => guaranteed in frustum), THEN render each.
            PoseOne(_eyeCamL, _rtL, _views[0]);
            PoseOne(_eyeCamR, _rtR, _views[1]);
            if (_marker != null && _eyeCamL != null && _eyeCamR != null)
            {
                Vector3 mid = (_eyeCamL.transform.position + _eyeCamR.transform.position) * 0.5f;
                Vector3 avgF = (_eyeCamL.transform.forward + _eyeCamR.transform.forward);
                if (avgF.sqrMagnitude < 1e-6f) avgF = Vector3.forward; else avgF.Normalize();
                _marker.transform.position = mid + avgF * 2.5f;
                _marker.SetActive(true);
            }
            // C1g: NO manual cam.Render(). Eye cams are enabled=true => URP auto-renders them into their
            // targetTexture each frame (manual Camera.Render() only cleared without drawing geometry on GLES).
            // Pose/target for THIS frame was just set; rendering happens in the render phase (after LateUpdate).

            _eyeRenderCalls++;
            ProbeEyeAlpha();
            if (_eyeRenderCalls <= 3 || Time.unscaledTime - _lastRtProbe > 2f)
            {
                _lastRtProbe = Time.unscaledTime;
                ProbeRt(_rtL, "L"); ProbeRt(_rtR, "R");
                Vector3 p = _eyeCamL != null ? _eyeCamL.transform.position : Vector3.zero;
                Vector3 fw = _eyeCamL != null ? _eyeCamL.transform.forward : Vector3.zero;
                Vector3 mp = _marker != null ? _marker.transform.position : Vector3.zero;
                Log("eyeProbe calls=" + _eyeRenderCalls + " hasPose=" + _hasPose +
                    " camL pos=(" + p.x.ToString("F2") + "," + p.y.ToString("F2") + "," + p.z.ToString("F2") + ")" +
                    " fwd=(" + fw.x.ToString("F2") + "," + fw.y.ToString("F2") + "," + fw.z.ToString("F2") + ")" +
                    " marker=(" + mp.x.ToString("F2") + "," + mp.y.ToString("F2") + "," + mp.z.ToString("F2") + ")");
            }
        }

        private int _eyeRenderCalls;
        private float _lastRtProbe;
        private float _lastStatus;

        // Sample the center 8x8 of an eye RT on the main thread (after manual Render). nonBgPx>0 => camera drew
        // real content; avgRGB ~ (0,0,0,0) => RT never written; ~ (8,8,15) => cleared but culled nothing.
        private void ProbeRt(RenderTexture rt, string tag)
        {
            if (rt == null || !rt.IsCreated()) { LogThrottled("ProbeRt " + tag + " null/notcreated"); return; }
            RenderTexture prev = RenderTexture.active;
            Texture2D t = null;
            try
            {
                RenderTexture.active = rt;
                t = new Texture2D(8, 8, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(rt.width / 2 - 4, rt.height / 2 - 4, 8, 8), 0, 0, false);
                t.Apply();
                Color32[] px = t.GetPixels32();
                int nonbg = 0; long rs = 0, gs = 0, bs = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    var c = px[i]; rs += c.r; gs += c.g; bs += c.b;
                    if (c.r > 20 || c.g > 20 || c.b > 25 || c.a > 1) nonbg++;
                }
                Log("ProbeRt " + tag + " nonBgPx=" + nonbg + "/" + px.Length +
                    " avgRGB=" + (rs / px.Length) + "," + (gs / px.Length) + "," + (bs / px.Length) +
                    " a=" + (px.Length > 0 ? (int)px[0].a : -1) + " a0");
            }
            catch (Exception e) { LogThrottled("ProbeRt " + tag + " threw: " + e.Message); }
            finally { RenderTexture.active = prev; if (t != null) Destroy(t); }
        }

        // C2q: render the LIVE camera itself into an eye RT at (frozenBase ∘ XR head pose) — desktop ReSekaiVR pattern.
        // C2s evidence: list big RenderTextures (likely SekaiBuffer/color buffers) so we can pick the right source.
        private void DumpCandidateRTs()
        {
            var sb = new StringBuilder("[XRsb] bigRTs[");
            int n = 0;
            foreach (var rt in Resources.FindObjectsOfTypeAll<RenderTexture>())
            {
                if (rt == null || rt.width < 512 || rt.height < 512) continue;
                sb.Append(rt.name).Append("(").Append(rt.width).Append("x").Append(rt.height).Append(") ");
                if (++n >= 14) break;
            }
            sb.Append("] setupCount=").Append(global::Sekai.Rendering.SekaiRenderer.SetupCount);
            Log(sb.ToString());
        }

        // C2t: manually render one eye cam (idx5 SekaiRendererLive) then blit Sekai's composed back buffer into it.
        private static string F3(Vector3 v) { return "(" + v.x.ToString("F2") + "," + v.y.ToString("F2") + "," + v.z.ToString("F2") + ")"; }
        // C3: replica of ReSekaiVR.RenderEyes() but driving the APP's own main camera (_liveCam). Per eye:
        // targetTexture=eyeRT, projection=Frustum(eye fov), pose=frozenBase∘XR eye pose, Render(). Restore after.
        private void RenderAppCamEyes()
        {
            Camera cam = _liveCam != null ? _liveCam : _bootCam; // C8a: boot stage reuses the same recipe on our UI cam
            if (cam == null || _views == null || _views.Length < 2) return;
            cam.enabled = false;                 // stop auto-render; we Render manually (ReSekaiVR L173)
            cam.forceIntoRenderTexture = true;
            RenderTexture savedTarget = cam.targetTexture;
            try
            {
                // C5a: coverage-mask compositing is enabled while the background layers are NOT all visible.
                bool ak = _liveCam == null ? true : (_vrLayers != null && !(_vrLayers.IsShown(ReSekai.ReSekaiVRLayer.Stage) && _vrLayers.IsShown(ReSekai.ReSekaiVRLayer.Audience) && _vrLayers.IsShown(ReSekai.ReSekaiVRLayer.Screens)));
                _maskActive = ak;
                if (ak != _maskLogged) { _maskLogged = ak; Log("C5a mask active=" + ak); }
                // P2: keep RGB, force cleared alpha to 0 so the compositor shows passthrough where nothing opaque is drawn.
                var bgc = cam.backgroundColor;
                cam.backgroundColor = new Color(bgc.r, bgc.g, bgc.b, 0f);
                if (_flatOff != null) { try { _flatOff.Begin(); if (!_flatBeginLogged) { _flatBeginLogged = true; Log("C6a flat.Begin first OK (eye render wrapped)"); } } catch (Exception e) { LogThrottled("C6a flat.Begin threw: " + e.Message); } } // C6a desktop-VR parity: eyes see no flat-only effects
                if (_vrLayers != null) { try { _vrLayers.Begin(cam.cullingMask); } catch { } } // C3q: hide toggled-off layers for the eyes
                for (int eye = 0; eye < 2; eye++)
                {
                    RenderTexture rt = eye == 0 ? _rtL : _rtR;
                    var v = _views[eye];
                    Vector3 xrPos = new Vector3(v.pose.position.x, v.pose.position.y, -v.pose.position.z);
                    Quaternion xrRot = new Quaternion(-v.pose.orientation.x, -v.pose.orientation.y, v.pose.orientation.z, v.pose.orientation.w);
                    cam.targetTexture = rt;
                    cam.projectionMatrix = FovToProjection(v.fov, cam.nearClipPlane, cam.farClipPlane);
                    cam.transform.SetPositionAndRotation(_basePos + _baseRot * xrPos, _baseRot * xrRot);
                    cam.Render();
                    if (_maskActive) RenderMaskEye(eye, cam);
                }
                // C6h: end-stage gamma->linear decode BEFORE the premultiply (premult must happen in linear space).
                LinearizeEye(_rtL);
                LinearizeEye(_rtR);
                if (_maskActive) { CompositeMaskEye(_rtL, _rtMaskL); CompositeMaskEye(_rtR, _rtMaskR); }
            }
            finally
            {
                if (_vrLayers != null) { try { _vrLayers.End(); } catch { } } // C3q: restore what Begin hid
                if (_flatOff != null) { try { _flatOff.End(); } catch { } } // C6a
                cam.ResetProjectionMatrix();
                cam.targetTexture = savedTarget;
                // between frames keep the camera at the head pose so look-at/lock-on read the head (ReSekaiVR L259/296)
                var h = _views[0];
                Vector3 hp = new Vector3(h.pose.position.x, h.pose.position.y, -h.pose.position.z);
                Quaternion hr = new Quaternion(-h.pose.orientation.x, -h.pose.orientation.y, h.pose.orientation.z, h.pose.orientation.w);
                cam.transform.SetPositionAndRotation(_basePos + _baseRot * hp, _baseRot * hr);
            }
            ProbeEyeAlpha();
            if (_eyeRenderCalls <= 3 || Time.unscaledTime - _lastRtProbe > 2f)
            {
                _lastRtProbe = Time.unscaledTime;
                string rn = "?";
                try { var d = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(); if (d != null && d.scriptableRenderer != null) rn = d.scriptableRenderer.GetType().Name; } catch { }
                Log("C3 appCam eye render calls=" + _eyeRenderCalls + " cam=" + cam.name + " renderer=" + rn);
            }
        }

        // C5a: coverage-mask double pass. A dedicated mask camera (same pose/projection, stock URP renderer,
        // post OFF, clear alpha 0) re-renders the scene; its colortarget alpha = geometric coverage (opaque=1,
        // transparent materials keep their own alpha). Composite premultiplies Sekai-post color by that alpha.
        private Material _linMat; private RenderTexture _rtLin; private bool _linLogged;
        // C6h: exact sRGB->Linear decode on the final eye image (alpha untouched). Quest's compositor applies its
        // own sRGB encode; decoding once here cancels the double encode (C6e overexposure).
        private void LinearizeEye(RenderTexture rt)
        {
            if (rt == null) return;
            try
            {
                if (_linMat == null)
                {
                    var sh = Shader.Find("Hidden/XRSandbox/LinearizeEye");
                    if (sh == null) { LogThrottled("C6h linearize shader missing"); return; }
                    _linMat = new Material(sh) { hideFlags = HideFlags.DontSave };
                }
                if (_rtLin == null || _rtLin.width != rt.width || _rtLin.height != rt.height)
                {
                    if (_rtLin != null) { _rtLin.Release(); Destroy(_rtLin); }
                    _rtLin = new RenderTexture(rt.width, rt.height, 0, RenderTextureFormat.ARGB32) { name = "SbLinTmp" };
                    _rtLin.Create();
                }
                Graphics.Blit(rt, _rtLin, _linMat);
                Graphics.Blit(_rtLin, rt);
                if (!_linLogged) { _linLogged = true; Log("C6h linearize first OK (sRGB->Linear on submit path)"); }
            }
            catch (Exception e) { LogThrottled("C6h linearize threw: " + e.Message); }
        }

        private bool _maskActive, _maskLogged;
        private RenderTexture _rtMaskL, _rtMaskR, _rtTmp; private Material _maskMat;
        private Camera _maskCamL, _maskCamR;
        private Camera MakeMaskCam(string name, RenderTexture rt)
        {
            var go = new GameObject(name);
            UnityEngine.Object.DontDestroyOnLoad(go);
            var c = go.AddComponent<Camera>();
            c.enabled = false;
            c.targetTexture = rt;
            c.clearFlags = CameraClearFlags.SolidColor;
            c.backgroundColor = new Color(0f, 0f, 0f, 0f);
            c.nearClipPlane = 0.05f; c.farClipPlane = 100f;
            c.allowHDR = false; c.allowMSAA = false; c.forceIntoRenderTexture = true;
            try
            {
                var acad = c.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (acad == null) acad = go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (_stockRendererIndex >= 0) acad.SetRenderer(_stockRendererIndex);
                acad.renderPostProcessing = false;
                acad.renderShadows = false;
                acad.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.None;
            }
            catch (Exception e) { Log("C5a mask cam cfg threw: " + e.Message); }
            return c;
        }
        private void RenderMaskEye(int eye, Camera srcCam)
        {
            try
            {
                if (_rtMaskL == null)
                {
                    _rtMaskL = new RenderTexture(_rtL.width, _rtL.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SbMaskL" };
                    _rtMaskR = new RenderTexture(_rtL.width, _rtL.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SbMaskR" };
                    _rtMaskL.Create(); _rtMaskR.Create();
                }
                if (_maskCamL == null) _maskCamL = MakeMaskCam("SbMaskCamL", _rtMaskL);
                if (_maskCamR == null) _maskCamR = MakeMaskCam("SbMaskCamR", _rtMaskR);
                Camera mc = eye == 0 ? _maskCamL : _maskCamR;
                RenderTexture mrt = eye == 0 ? _rtMaskL : _rtMaskR;
                var v = _views[eye];
                Vector3 xrPos = new Vector3(v.pose.position.x, v.pose.position.y, -v.pose.position.z);
                Quaternion xrRot = new Quaternion(-v.pose.orientation.x, -v.pose.orientation.y, v.pose.orientation.z, v.pose.orientation.w);
                float np = srcCam != null ? srcCam.nearClipPlane : 0.05f, fp = srcCam != null ? srcCam.farClipPlane : 100f;
                mc.targetTexture = mrt;
                mc.projectionMatrix = FovToProjection(v.fov, np, fp);
                mc.transform.SetPositionAndRotation(_basePos + _baseRot * xrPos, _baseRot * xrRot);
                if (srcCam != null) mc.cullingMask = srcCam.cullingMask;
                mc.Render();
            }
            catch (Exception e) { LogThrottled("C5a mask render threw: " + e.Message); }
        }
        private void CompositeMaskEye(RenderTexture colorRt, RenderTexture maskRt)
        {
            if (colorRt == null || maskRt == null) return;
            try
            {
                if (_maskMat == null)
                {
                    var sh = Shader.Find("Hidden/XRSandbox/MaskComposite");
                    if (sh == null) { LogThrottled("C5a composite shader missing"); return; }
                    _maskMat = new Material(sh) { hideFlags = HideFlags.DontSave };
                }
                if (_rtTmp == null || _rtTmp.width != colorRt.width || _rtTmp.height != colorRt.height)
                {
                    if (_rtTmp != null) { _rtTmp.Release(); Destroy(_rtTmp); }
                    _rtTmp = new RenderTexture(colorRt.width, colorRt.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SbCompTmp" };
                    _rtTmp.Create();
                }
                _maskMat.SetTexture("_MaskTex", maskRt);
                Graphics.Blit(colorRt, _rtTmp, _maskMat);
                Graphics.Blit(_rtTmp, colorRt); // C6f: plain copy instead of CopyTexture (no GLES3 copy-image -> GL_INVALID_OPERATION)
            }
            catch (Exception e) { LogThrottled("C5a composite threw: " + e.Message); }
        }

        private float _lastAlphaProbe;
        // P2 diag: sample eye-RT alpha at two corners + center (top-left is usually background when stage layers are off).
        private void ProbeEyeAlpha()
        {
            if (_rtL == null || Time.unscaledTime - _lastAlphaProbe < 2f) return;
            _lastAlphaProbe = Time.unscaledTime;
            try
            {
                var prev = RenderTexture.active;
                RenderTexture.active = _rtL;
                var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                float A(int x, int y) { tex.ReadPixels(new Rect(x, y, 1, 1), 0, 0); tex.Apply(); return tex.GetPixel(0, 0).a; }
                int w = _rtL.width, h = _rtL.height;
                float aTL = A(4, h - 5), aTC = A(w / 2, h - 5), aC = A(w / 2, h / 2);
                float mA_TL = -1f, mA_C = -1f;
                if (_rtMaskL != null)
                {
                    RenderTexture.active = _rtMaskL;
                    mA_TL = A(4, h - 5); mA_C = A(w / 2, h / 2);
                }
                RenderTexture.active = prev;
                Destroy(tex);
                Log("C5a eyeL finalA TL=" + aTL.ToString("F2") + " C=" + aC.ToString("F2") +
                    " maskA TL=" + (mA_TL < 0f ? "na" : mA_TL.ToString("F2")) + " C=" + (mA_C < 0f ? "na" : mA_C.ToString("F2")) + " active=" + _maskActive);
            }
            catch (Exception e) { Log("P2 alpha probe threw: " + e.Message); }
        }

        private void RenderEyeCam(Camera cam, RenderTexture rt, OpenXR.XrView v)
        {
            if (cam == null) return;
            cam.enabled = false;
            cam.forceIntoRenderTexture = true;
            Vector3 xrPos = new Vector3(v.pose.position.x, v.pose.position.y, -v.pose.position.z);
            Quaternion xrRot = new Quaternion(-v.pose.orientation.x, -v.pose.orientation.y, v.pose.orientation.z, v.pose.orientation.w);
            cam.transform.SetPositionAndRotation(_basePos + _baseRot * xrPos, _baseRot * xrRot);
            cam.projectionMatrix = FovToProjection(v.fov, cam.nearClipPlane, cam.farClipPlane);
            cam.targetTexture = rt;
            cam.Render();
            _liveCalls++;
            // C2x: enumerate ALL _ColorBuffer* RTs once (front/back pages).
            if (!_enumeratedColorBufs && _liveCalls <= 2)
            {
                _enumeratedColorBufs = true;
                var eb = new StringBuilder("[XRsb] colorBufs[");
                foreach (var r in Resources.FindObjectsOfTypeAll<RenderTexture>())
                    if (r != null && r.name != null && r.name.Contains("ColorBuffer"))
                        eb.Append(r.name).Append("(id=").Append(r.GetInstanceID()).Append(",").Append(r.width).Append("x").Append(r.height).Append(") ");
                Log(eb.Append("]").ToString());
            }
            RenderTexture srcTex = ResolveSekaiColorRT(rt.width, rt.height);
            bool fromStatic = false;
            if (srcTex == null)
            {
                var sh = global::Sekai.Rendering.SekaiRenderer.LastColorAttachmentStatic;
                srcTex = sh != null ? sh.rt : null; fromStatic = srcTex != null;
            }
            uint sN0 = srcTex != null ? (uint)(srcTex.GetNativeTexturePtr().ToInt64() & 0xFFFFFFFFL) : 0u;
            bool srcCreated = srcTex != null && srcTex.IsCreated();
            Log("C2y liveCall=" + _liveCalls + " srcTexNull=" + (srcTex == null) + " fromStatic=" + fromStatic +
                " srcName=" + (srcTex != null ? srcTex.name : "-") + " srcCreated=" + srcCreated +
                " sN=" + sN0 + " prevSN=" + _prevSrcNative + " setupCnt=" + global::Sekai.Rendering.SekaiRenderer.SetupCount +
                " rendInst=" + global::Sekai.Rendering.SekaiRenderer.LiveInstanceID + " prevInst=" + _prevLiveInstId);
            _prevSrcNative = sN0; _prevLiveInstId = global::Sekai.Rendering.SekaiRenderer.LiveInstanceID;
            // C2z: why does the source go black after frame1? Log draw-pass activity + eye-cam cull context for first 8 live calls.
            if (_liveCalls <= 8)
            {
                int skActive = 0; int skInMask = 0; float near = 1e9f; string nearL = "-";
                foreach (var s in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
                {
                    if (s == null || !s.enabled || !s.gameObject.activeInHierarchy) continue;
                    skActive++;
                    int layer = 1 << s.gameObject.layer;
                    if ((cam.cullingMask & layer) != 0) skInMask++;
                    if (s.bounds.center != Vector3.zero) { float d = Vector3.Distance(cam.transform.position, s.bounds.center); if (d < near) { near = d; nearL = s.name + "@L" + s.gameObject.layer; } }
                }
                Vector3 cp = cam.transform.position; Vector3 cf = cam.transform.forward;
                string pass = "exec=" + global::Sekai.Rendering.SekaiDrawObjectsPass.ExecCount +
                    " cam=" + global::Sekai.Rendering.SekaiDrawObjectsPass.LastCamName +
                    " lmask=" + global::Sekai.Rendering.SekaiDrawObjectsPass.LastLayerMask +
                    " atTrans=" + global::Sekai.Rendering.SekaiAfterTransparentRenderPass.ExecCount;
                Log("C2z liveCall=" + _liveCalls + " eyePos=" + F3(cp) + " eyeFwd=" + F3(cf) +
                    " eyeMask=" + cam.cullingMask + " skActive=" + skActive + " skInMask=" + skInMask +
                    " near=" + (near > 1e8f ? "-1" : near.ToString("F1")) + " nearName=" + nearL + " | drawPass[" + pass + "]");
            }
            uint sN = srcTex != null ? (uint)(srcTex.GetNativeTexturePtr().ToInt64() & 0xFFFFFFFFL) : 0u;
            uint dN = (uint)(rt.GetNativeTexturePtr().ToInt64() & 0xFFFFFFFFL);
            // verify (first 14 live calls): read SOURCE before blit, then DST after blit.
            if (_liveCalls <= 14 && _pngDir != null && srcTex != null) SaveRtPng(srcTex, "verify_src_" + _liveCalls.ToString("D2") + ".png");
            // C2aa: at char-active frames (9-12) dump the OTHER candidate RTs to find where the colored composite lives.
            if (_liveCalls >= 9 && _liveCalls <= 12 && _pngDir != null)
            {
                RenderTexture bright = ResolveRtByName("_BrightnessBuffer", rt.width, rt.height);
                if (bright != null) SaveRtPng(bright, "verify_bright_" + _liveCalls.ToString("D2") + ".png");
                var sh = global::Sekai.Rendering.SekaiRenderer.LastColorAttachmentStatic;
                RenderTexture camCol = sh != null ? sh.rt : null;
                if (camCol != null) SaveRtPng(camCol, "verify_camcol_" + _liveCalls.ToString("D2") + ".png");
                Log("C2aa liveCall=" + _liveCalls + " bright=" + (bright != null ? bright.name + "/" + bright.width + "x" + bright.height : "null") +
                    " camCol=" + (camCol != null ? camCol.name : "null"));
            }
            // C2bb: FULL RenderTexture census at ONE char-active frame (call 11) — dump EVERY created RT with an
            // index so we see exactly which RT (camera color A/B, ReSekaiDisplay, player.RenderTexture, ...) holds
            // the full Sekai picture, if any. Decisive for "all 3 MRTs black".
            if (_liveCalls == 11 && _pngDir != null)
            {
                int k = 0;
                var sb2 = new StringBuilder("[XRsb] C2bb RTcensus:");
                foreach (var r in Resources.FindObjectsOfTypeAll<RenderTexture>())
                {
                    if (r == null || !r.IsCreated()) continue;
                    if (r.width < 64 || r.height < 64) continue;
                    string safe = (r.name ?? "noname").Replace("/", "_").Replace(" ", "_");
                    try { SaveRtPng(r, "rt_" + k.ToString("D2") + "_" + safe + ".png"); } catch { }
                    sb2.Append(" [").Append(k).Append("]").Append(safe).Append("(").Append(r.width).Append("x").Append(r.height).Append(")");
                    k++;
                }
                Log(sb2.Append(" total=").Append(k).ToString());
            }
            if (sN != 0)
            {
                string e;
                bool okb = GLES.BlitRgba(sN, dN, rt.width, rt.height, out e);
                if (!okb) LogThrottled("C2x blit failed: " + e);
            }
            if (_liveCalls <= 14 && _pngDir != null) SaveRtPng(rt, "verify_dst_" + _liveCalls.ToString("D2") + ".png");
            _prevColorBufNative = sN;   // for delay-one-frame experiment
        }

        // C2aa: generic RT lookup by name prefix + eye size.
        private RenderTexture ResolveRtByName(string prefix, int w, int h)
        {
            foreach (var r in Resources.FindObjectsOfTypeAll<RenderTexture>())
            {
                if (r == null || r.name == null) continue;
                if (!r.name.StartsWith(prefix)) continue;
                if (Mathf.Abs(r.width - w) > 8 || Mathf.Abs(r.height - h) > 8) continue;
                return r;
            }
            return null;
        }

        // Find the live composed color RT by name (RTHandles suffix names like "_ColorBuffer"). Match eye size.
        private RenderTexture ResolveSekaiColorRT(int w, int h)
        {
            RenderTexture best = null;
            foreach (var r in Resources.FindObjectsOfTypeAll<RenderTexture>())
            {
                if (r == null) continue;
                if (Mathf.Abs(r.width - w) > 8 || Mathf.Abs(r.height - h) > 8) continue;
                string n = r.name;
                if (n != null && (n.StartsWith("_ColorBuffer") || n.Contains("ColorBuffer")))
                {
                    if (best == null || n.StartsWith("_ColorBuffer")) best = r;
                }
            }
            return best;
        }

        // ReadPixels a RenderTexture to a PNG in _pngDir (main thread).
        private void SaveRtPng(RenderTexture rt, string fname)
        {
            try
            {
                RenderTexture prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false); t.Apply();
                byte[] png = t.EncodeToPNG();
                File.WriteAllBytes(Path.Combine(_pngDir, fname), png);
                RenderTexture.active = prev; Destroy(t);
                Log("saved " + fname + " (" + (png != null ? png.Length : 0) + "B)");
            }
            catch (Exception ex) { LogThrottled("SaveRtPng " + fname + " threw: " + ex.Message); }
        }

        private void RenderLiveEye(RenderTexture rt, OpenXR.XrView v)
        {
            if (_liveCam == null) return;
            _liveCam.enabled = false;
            _liveCam.forceIntoRenderTexture = true;
            Vector3 xrPos = new Vector3(v.pose.position.x, v.pose.position.y, -v.pose.position.z);
            Quaternion xrRot = new Quaternion(-v.pose.orientation.x, -v.pose.orientation.y, v.pose.orientation.z, v.pose.orientation.w);
            _liveCam.transform.SetPositionAndRotation(_basePos + _baseRot * xrPos, _baseRot * xrRot);
            _liveCam.projectionMatrix = FovToProjection(v.fov, _liveCam.nearClipPlane, _liveCam.farClipPlane);
            _liveCam.targetTexture = rt;
            _liveCam.Render();
            // C2r: SekaiRenderer wrote its composed image to LastColorAttachmentStatic (NOT to rt). Blit it into the eye RT.
            var src = global::Sekai.Rendering.SekaiRenderer.LastColorAttachmentStatic;
            var srcTex = src != null ? src.rt : null;
            if (_eyeRenderCalls <= 6 || Time.unscaledTime - _lastBlitSrcLog > 2f)
            {
                _lastBlitSrcLog = Time.unscaledTime;
                Log("blitSrc calls=" + _eyeRenderCalls + " setupCount=" + global::Sekai.Rendering.SekaiRenderer.SetupCount +
                    " handleNull=" + (src == null) + " rtNull=" + (srcTex == null) +
                    " size=" + (srcTex != null ? srcTex.width + "x" + srcTex.height : "-") + " eyeRt=" + rt.width + "x" + rt.height);
            }
            if (srcTex != null)
            {
                uint srcNative = (uint)(srcTex.GetNativeTexturePtr().ToInt64() & 0xFFFFFFFFL);
                uint dstNative = (uint)(rt.GetNativeTexturePtr().ToInt64() & 0xFFFFFFFFL);
                string e;
                bool okb = GLES.BlitRgba(srcNative, dstNative, rt.width, rt.height, out e);
                if (!okb) LogThrottled("C2r blit failed: " + e + " src=" + srcTex.width + "x" + srcTex.height + " dst=" + rt.width + "x" + rt.height);
            }
            else LogThrottled("C2r LastColorAttachment null");
        }

        private void PoseOne(Camera cam, RenderTexture rt, OpenXR.XrView v)
        {
            if (cam == null) return;
            if (_liveActive && _baseCaptured)
            {
                // C2p: world = frozen base (captured at live entry) ∘ XR head pose. Stage world-locked, user free.
                Vector3 xrPos = new Vector3(v.pose.position.x, v.pose.position.y, -v.pose.position.z);
                Quaternion xrRot = new Quaternion(-v.pose.orientation.x, -v.pose.orientation.y, v.pose.orientation.z, v.pose.orientation.w);
                cam.transform.SetPositionAndRotation(_basePos + _baseRot * xrPos, _baseRot * xrRot);
            }
            else
            {
                Vector3 pos = new Vector3(v.pose.position.x, v.pose.position.y, -v.pose.position.z);
                Quaternion rot = new Quaternion(-v.pose.orientation.x, -v.pose.orientation.y, v.pose.orientation.z, v.pose.orientation.w);
                cam.transform.SetPositionAndRotation(pos, rot);
            }
            cam.projectionMatrix = FovToProjection(v.fov, cam.nearClipPlane, cam.farClipPlane);
            cam.targetTexture = rt;
        }

        private static Matrix4x4 FovToProjection(OpenXR.XrFovf fov, float near, float far)
        {
            float l = (float)Math.Tan(fov.angleLeft) * near;   // negative
            float r = (float)Math.Tan(fov.angleRight) * near;  // positive
            float b = (float)Math.Tan(fov.angleDown) * near;   // negative
            float t = (float)Math.Tan(fov.angleUp) * near;     // positive
            return Matrix4x4.Frustum(l, r, b, t, near, far);
        }

        // =================================================================== api resolution
        private bool ResolveGlobalApi()
        {
            OpenXR.CreateInstanceFn = OpenXR.Resolve<OpenXR.XrCreateInstance>(0, "xrCreateInstance");
            OpenXR.DestroyInstanceFn = OpenXR.Resolve<OpenXR.XrDestroyInstanceFn>(0, "xrDestroyInstance");
            OpenXR.EnumerateInstanceExtensionPropertiesFn = OpenXR.Resolve<OpenXR.XrEnumerateInstanceExtensionPropertiesFn>(0, "xrEnumerateInstanceExtensionProperties");
            Log("global api: CreateInstance=" + (OpenXR.CreateInstanceFn != null) + " EnumExt=" + (OpenXR.EnumerateInstanceExtensionPropertiesFn != null));
            return OpenXR.CreateInstanceFn != null;
        }

        private bool ResolveInstanceApi()
        {
            ulong i = _instance;
            OpenXR.GetSystemFn = OpenXR.Resolve<OpenXR.XrGetSystemFn>(i, "xrGetSystem");
            OpenXR.GetSystemPropertiesFn = OpenXR.Resolve<OpenXR.XrGetSystemPropertiesFn>(i, "xrGetSystemProperties");
            OpenXR.GetGraphicsRequirementsOpenGLESFn = OpenXR.Resolve<OpenXR.XrGetGraphicsRequirementsOpenGLESFn>(i, "xrGetOpenGLESGraphicsRequirementsKHR");
            OpenXR.GetInstancePropertiesFn = OpenXR.Resolve<OpenXR.XrGetInstancePropertiesFn>(i, "xrGetInstanceProperties");
            OpenXR.EnumerateViewConfigurationViewsFn = OpenXR.Resolve<OpenXR.XrEnumerateViewConfigurationViewsFn>(i, "xrEnumerateViewConfigurationViews");
            OpenXR.CreateSessionFn = OpenXR.Resolve<OpenXR.XrCreateSessionFn>(i, "xrCreateSession");
            OpenXR.CreateReferenceSpaceFn = OpenXR.Resolve<OpenXR.XrCreateReferenceSpaceFn>(i, "xrCreateReferenceSpace");
            OpenXR.CreateSwapchainFn = OpenXR.Resolve<OpenXR.XrCreateSwapchainFn>(i, "xrCreateSwapchain");
            OpenXR.EnumerateSwapchainFormatsFn = OpenXR.Resolve<OpenXR.XrEnumerateSwapchainFormatsFn>(i, "xrEnumerateSwapchainFormats");
            OpenXR.EnumerateSwapchainImagesFn = OpenXR.Resolve<OpenXR.XrEnumerateSwapchainImagesFn>(i, "xrEnumerateSwapchainImages");
            OpenXR.BeginSessionFn = OpenXR.Resolve<OpenXR.XrBeginSessionFn>(i, "xrBeginSession");
            OpenXR.PollEventFn = OpenXR.Resolve<OpenXR.XrPollEventFn>(i, "xrPollEvent");
            OpenXR.SyncActionsFn = OpenXR.Resolve<OpenXR.XrSyncActionsFn>(i, "xrSyncActions");
            OpenXR.WaitFrameFn = OpenXR.Resolve<OpenXR.XrWaitFrameFn>(i, "xrWaitFrame");
            OpenXR.BeginFrameFn = OpenXR.Resolve<OpenXR.XrBeginFrameFn>(i, "xrBeginFrame");
            OpenXR.EndFrameFn = OpenXR.Resolve<OpenXR.XrEndFrameFn>(i, "xrEndFrame");
            OpenXR.LocateViewsFn = OpenXR.Resolve<OpenXR.XrLocateViewsFn>(i, "xrLocateViews");
            OpenXR.AcquireSwapchainImageFn = OpenXR.Resolve<OpenXR.XrAcquireSwapchainImageFn>(i, "xrAcquireSwapchainImage");
            OpenXR.WaitSwapchainImageFn = OpenXR.Resolve<OpenXR.XrWaitSwapchainImageFn>(i, "xrWaitSwapchainImage");
            OpenXR.ReleaseSwapchainImageFn = OpenXR.Resolve<OpenXR.XrReleaseSwapchainImageFn>(i, "xrReleaseSwapchainImage");
            // C3h input actions
            OpenXR.CreateActionSetFn = OpenXR.Resolve<OpenXR.XrCreateActionSetFn>(i, "xrCreateActionSet");
            OpenXR.CreateActionFn = OpenXR.Resolve<OpenXR.XrCreateActionFn>(i, "xrCreateAction");
            OpenXR.StringToPathFn = OpenXR.Resolve<OpenXR.XrStringToPathFn>(i, "xrStringToPath");
            OpenXR.SuggestBindingsFn = OpenXR.Resolve<OpenXR.XrSuggestInteractionProfileBindingsFn>(i, "xrSuggestInteractionProfileBindings");
            OpenXR.AttachSessionActionSetsFn = OpenXR.Resolve<OpenXR.XrAttachSessionActionSetsFn>(i, "xrAttachSessionActionSets");
            OpenXR.GetActionStateVector2fFn = OpenXR.Resolve<OpenXR.XrGetActionStateVector2fFn>(i, "xrGetActionStateVector2f");
            OpenXR.GetActionStateBooleanFn = OpenXR.Resolve<OpenXR.XrGetActionStateBooleanFn>(i, "xrGetActionStateBoolean");
            OpenXR.GetCurrentInteractionProfileFn = OpenXR.Resolve<OpenXR.XrGetCurrentInteractionProfileFn>(i, "xrGetCurrentInteractionProfile");
            OpenXR.PathToStringFn = OpenXR.Resolve<OpenXR.XrPathToStringFn>(i, "xrPathToString");
            OpenXR.CreateActionSpaceFn = OpenXR.Resolve<OpenXR.XrCreateActionSpaceFn>(i, "xrCreateActionSpace");
            OpenXR.LocateSpaceFn = OpenXR.Resolve<OpenXR.XrLocateSpaceFn>(i, "xrLocateSpace");
            // P1: passthrough capability probe (resolve only; probe logs support, does not change submission).
            OpenXR.EnumerateEnvironmentBlendModesFn = OpenXR.Resolve<OpenXR.XrEnumerateEnvironmentBlendModesFn>(i, "xrEnumerateEnvironmentBlendModes");
            OpenXR.GetActionStateFloatFn = OpenXR.Resolve<OpenXR.XrGetActionStateFloatFn>(i, "xrGetActionStateFloat");
            bool ok = OpenXR.GetSystemFn != null && OpenXR.CreateSessionFn != null && OpenXR.WaitFrameFn != null && OpenXR.LocateViewsFn != null && OpenXR.EndFrameFn != null;
            Log("instance api resolved ok=" + ok);
            return ok;
        }

        private bool InitLoaderAndroid()
        {
            OpenXR.InitializeLoaderFn = OpenXR.Resolve<OpenXR.XrInitializeLoaderKHRFn>(0, "xrInitializeLoaderKHR");
            Log("xrInitializeLoaderKHR fn resolved=" + (OpenXR.InitializeLoaderFn != null));
            if (OpenXR.InitializeLoaderFn == null) { Err("no xrInitializeLoaderKHR export"); return false; }

            IntPtr vm = AndroidJNI.GetJavaVM();

            // Keep the AndroidJavaObject alive (its m_jobject is the global ref we hand to the loader;
            // disposing it would invalidate the pointer). The loader NewGlobalRef's it internally but the
            // pointer must remain valid at least across xrInitializeLoaderKHR.
            _upClass = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            _activityObj = _upClass.GetStatic<AndroidJavaObject>("currentActivity");
            IntPtr activityGlobal = _activityObj != null ? _activityObj.GetRawObject() : IntPtr.Zero;
            Log("android vm=0x" + vm.ToInt64().ToString("X") + " activityGlobal=0x" + activityGlobal.ToInt64().ToString("X"));
            if (vm == IntPtr.Zero || activityGlobal == IntPtr.Zero) { Err("bad JavaVM/Activity ref"); return false; }

            // instance-create pNext struct (XR_TYPE_INSTANCE_CREATE_INFO_ANDROID_KHR, activity field)
            var inst = new OpenXR.XrInstanceCreateInfoAndroidKHR
            {
                type = OpenXR.XR_TYPE_INSTANCE_CREATE_INFO_ANDROID_KHR,
                next = IntPtr.Zero,
                applicationVM = vm,
                applicationActivity = activityGlobal
            };
            _loaderAndroidPtr = Marshal.AllocHGlobal(Marshal.SizeOf<OpenXR.XrInstanceCreateInfoAndroidKHR>());
            Marshal.StructureToPtr(inst, _loaderAndroidPtr, false);

            // loader-init struct (XR_TYPE_LOADER_INIT_INFO_ANDROID_KHR, context field) -> xrInitializeLoaderKHR
            var linit = new OpenXR.XrLoaderInitInfoAndroidKHR
            {
                type = OpenXR.XR_TYPE_LOADER_INIT_INFO_ANDROID_KHR,
                next = IntPtr.Zero,
                applicationVM = vm,
                applicationActivity = activityGlobal   // Activity is-a Context, valid as applicationContext
            };
            int lsize = Marshal.SizeOf<OpenXR.XrLoaderInitInfoAndroidKHR>();
            IntPtr initPtr = Marshal.AllocHGlobal(lsize);
            Marshal.StructureToPtr(linit, initPtr, false);

            int r = OpenXR.InitializeLoaderFn(initPtr);
            Log("xrInitializeLoaderKHR(type=1000089000)=" + OpenXR.ResultName(r));
            Marshal.FreeHGlobal(initPtr);
            return r == OpenXR.XR_SUCCESS;
        }

        private bool CreateInstance(string glesExt)
        {
            string[] exts = _loaderAndroidPtr != IntPtr.Zero
                ? new[] { OpenXR.ANDROID_CREATE_INSTANCE_EXT, glesExt }
                : new[] { glesExt };
            IntPtr[] namePtrs = new IntPtr[exts.Length];
            for (int i = 0; i < exts.Length; i++)
            {
                byte[] b = Encoding.ASCII.GetBytes(exts[i] + "\0");
                namePtrs[i] = Marshal.AllocHGlobal(b.Length);
                Marshal.Copy(b, 0, namePtrs[i], b.Length);
            }
            IntPtr extArr = Marshal.AllocHGlobal(IntPtr.Size * exts.Length);
            for (int i = 0; i < namePtrs.Length; i++) Marshal.WriteIntPtr(extArr, i * IntPtr.Size, namePtrs[i]);

            var ici = new OpenXR.XrInstanceCreateInfo
            {
                type = OpenXR.XR_TYPE_INSTANCE_CREATE_INFO,
                next = _loaderAndroidPtr,
                createFlags = 0,
                applicationInfo = new OpenXR.XrApplicationInfo
                {
                    applicationName = "XRSandbox",
                    applicationVersion = 1,
                    engineName = "Unity",
                    engineVersion = 2022,
                    apiVersion = MakeXrVersion(1, 0, 0)
                },
                enabledApiLayerCount = 0,
                enabledApiLayerNames = IntPtr.Zero,
                enabledExtensionCount = (uint)exts.Length,
                enabledExtensionNames = extArr
            };
            int r = OpenXR.CreateInstanceFn(ref ici, out _instance);
            Log("xrCreateInstance=" + OpenXR.ResultName(r) + " instance=" + _instance);
            Marshal.FreeHGlobal(extArr);
            foreach (var p in namePtrs) Marshal.FreeHGlobal(p);
            return r == OpenXR.XR_SUCCESS;
        }

        private string DetectGlesExtension()
        {
            const string NEW_EXT = "XR_KHR_graphics_opengles";
            if (OpenXR.EnumerateInstanceExtensionPropertiesFn == null) { Log("no enumExt fn"); return GLES_EXT; }
            uint cnt = 0;
            int r = OpenXR.EnumerateInstanceExtensionPropertiesFn(IntPtr.Zero, 0, out cnt, IntPtr.Zero);
            if (r != OpenXR.XR_SUCCESS || cnt == 0) { Log("enumExt count=" + cnt + " r=" + OpenXR.ResultName(r)); return GLES_EXT; }
            int stride = Marshal.SizeOf<OpenXR.XrExtensionProperties>();
            IntPtr buf = Marshal.AllocHGlobal((int)cnt * stride);
            r = OpenXR.EnumerateInstanceExtensionPropertiesFn(IntPtr.Zero, cnt, out cnt, buf);
            bool hasOld = false, hasNew = false;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < cnt && i < 80; i++)
            {
                var ep = Marshal.PtrToStructure<OpenXR.XrExtensionProperties>(IntPtr.Add(buf, i * stride));
                if (ep.extensionName == GLES_EXT) hasOld = true;
                if (ep.extensionName == NEW_EXT) hasNew = true;
                if (i < 40) sb.Append(ep.extensionName).Append(' ');
            }
            Marshal.FreeHGlobal(buf);
            Log("extensions(" + cnt + "): " + sb);
            Log("GLES old=" + hasOld + " new=" + hasNew);
            if (hasOld) return GLES_EXT;
            if (hasNew) return NEW_EXT;
            LogThrottled("WARN no GLES ext found; instance create likely fails");
            return GLES_EXT;
        }

        private (bool, int, int) EnumerateEyeViews()
        {
            uint cnt = 0;
            int r = OpenXR.EnumerateViewConfigurationViewsFn(_instance, _systemId, OpenXR.XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, 0, out cnt, IntPtr.Zero);
            if (r != OpenXR.XR_SUCCESS || cnt == 0) { Log("enumViews r=" + OpenXR.ResultName(r) + " cnt=" + cnt); return (false, 0, 0); }
            int stride = Marshal.SizeOf<OpenXR.XrViewConfigurationView>();
            IntPtr buf = Marshal.AllocHGlobal((int)cnt * stride);
            for (int i = 0; i < cnt; i++) Marshal.StructureToPtr(new OpenXR.XrViewConfigurationView { type = OpenXR.XR_TYPE_VIEW_CONFIGURATION_VIEW }, IntPtr.Add(buf, i * stride), false);
            r = OpenXR.EnumerateViewConfigurationViewsFn(_instance, _systemId, OpenXR.XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO, cnt, out cnt, buf);
            if (r != OpenXR.XR_SUCCESS || cnt == 0) { Marshal.FreeHGlobal(buf); return (false, 0, 0); }
            var v = Marshal.PtrToStructure<OpenXR.XrViewConfigurationView>(buf);
            Marshal.FreeHGlobal(buf);
            return (true, (int)v.recommendedImageRectWidth, (int)v.recommendedImageRectHeight);
        }

        private long PickSwapchainFormat()
        {
            uint cnt = 0;
            int r = OpenXR.EnumerateSwapchainFormatsFn(_session, 0, out cnt, IntPtr.Zero);
            if (r != OpenXR.XR_SUCCESS || cnt == 0) { Log("enumFormats r=" + OpenXR.ResultName(r) + " cnt=" + cnt); return 0; }
            long[] formats = new long[cnt];
            IntPtr buf = Marshal.AllocHGlobal((int)cnt * 8);
            r = OpenXR.EnumerateSwapchainFormatsFn(_session, cnt, out cnt, buf);
            for (int i = 0; i < cnt; i++) formats[i] = Marshal.ReadInt64(buf, i * 8);
            Marshal.FreeHGlobal(buf);
            Log("formats: " + string.Join(",", Array.ConvertAll(formats, f => "0x" + f.ToString("X"))));
            long srgb = 0x8C49; // GL_SRGB8_ALPHA8
            long rgba = 0x8058; // GL_RGBA8
            // C6g: Quest's compositor outputs through an sRGB display path; hand it sRGB-typed textures like the
            // Unity OpenXR path does, else gamma-encoded bytes get encoded a second time (C6e overexposure).
            foreach (var f in formats) if (f == srgb) return srgb;
            foreach (var f in formats) if (f == rgba) return rgba;
            return formats.Length > 0 ? formats[0] : 0;
        }

        private ulong MakeReferenceSpace(int type)
        {
            var rsci = new OpenXR.XrReferenceSpaceCreateInfo
            {
                type = OpenXR.XR_TYPE_REFERENCE_SPACE_CREATE_INFO,
                next = IntPtr.Zero,
                referenceSpaceType = type,
                poseInReferenceSpace = new OpenXR.XrPosef { orientation = new OpenXR.XrQuaternionf { x = 0, y = 0, z = 0, w = 1 }, position = new OpenXR.XrVector3f { x = 0, y = 0, z = 0 } }
            };
            int r = OpenXR.CreateReferenceSpaceFn(_session, ref rsci, out ulong space);
            Log("xrCreateReferenceSpace type=" + type + " " + OpenXR.ResultName(r) + " space=" + space);
            return r == OpenXR.XR_SUCCESS ? space : OpenXR.XR_NULL_HANDLE;
        }

        // =================================================================== scene build
        private void BuildScene()
        {
            // C6g: sRGB-typed eye RTs so the same-format GL blit into the sRGB swapchain needs no conversion and the
            // compositor decodes exactly once (Gamma project does not enable FRAMEBUFFER_SRGB, bytes stay as written).
            _rtL = new RenderTexture(_eyeW, _eyeH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SbEyeL", antiAliasing = 1 };
            _rtR = new RenderTexture(_eyeW, _eyeH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SbEyeR", antiAliasing = 1 };
            _rtL.Create(); _rtR.Create();
            Log("C6g eyeRT fmt L=" + _rtL.graphicsFormat + " R=" + _rtR.graphicsFormat);
            _texL = (uint)(_rtL.GetNativeTexturePtr().ToInt64() & 0xFFFFFFFFL);
            _texR = (uint)(_rtR.GetNativeTexturePtr().ToInt64() & 0xFFFFFFFFL);
            Log("eyeRT native tex L=" + _texL + " R=" + _texR);

            // eye cameras. The fork's default URP renderer is SceneSekaiRenderer, whose custom draw passes do NOT
            // render our plain GameObject.CreatePrimitive cubes -> eye RTs would be just the clear background
            // (identical L==R and identical across frames => MAD 0). Point the eye cameras at the STOCK
            // UniversalRendererData (no Sekai passes) so the synthetic parallax scene actually draws. SekaiRenderer
            // per-eye for REAL live content is C2 (wired to the live camera, which SekaiRenderer already drives).
            _stockRendererIndex = FindStockRendererIndex();
            Log("eye stock URP renderer index=" + _stockRendererIndex + " (fallback default if <0)");
            _eyeCamL = MakeEyeCam("EyeCamL", _rtL, 0);
            _eyeCamR = MakeEyeCam("EyeCamR", _rtR, 1);
            _bootCam = MakeBootCam(); // C8a: renders the boot home UI layer pre-live

            // trigger camera lives on THIS driver GameObject; its OnPostRender = the render-thread XR entry
            _triggerCam = gameObject.AddComponent<Camera>();
            _triggerCam.enabled = true;
            _triggerCam.cullingMask = 0;
            _triggerCam.clearFlags = CameraClearFlags.SolidColor;
            _triggerCam.backgroundColor = Color.black;
            _triggerCam.depth = 2;
            _triggerCam.allowHDR = false;
            _triggerCam.allowMSAA = false;
            _triggerCam.targetTexture = null;

            // light
            var lightGo = new GameObject("DirLight");
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Directional;
            lt.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // parallax cubes + refs (reuse handoff scene layout)
            MakeCube("Near_GREEN", new Color(0.1f, 0.9f, 0.2f), new Vector3(0.0f, 1.4f, 1.2f), 0.45f);
            MakeCube("Mid_RED", new Color(0.9f, 0.15f, 0.15f), new Vector3(0.55f, 1.4f, 2.6f), 0.4f);
            MakeCube("Far_BLUE", new Color(0.2f, 0.3f, 0.95f), new Vector3(-0.55f, 1.4f, 5.0f), 0.4f);
            MakeCube("Ref_WHITE", Color.white, new Vector3(0.0f, 1.4f, 8.5f), 0.06f, 3.0f, 0.06f);
            MakeCube("Axis_MAGENTA", new Color(0.9f, 0.1f, 0.9f), new Vector3(0.0f, 1.4f, 0.8f), 0.18f);

            // C1f: bright marker, repositioned each frame dead-center on the eye average ray (see ApplyEyeCameras).
            MakeCube("Marker_YELLOW", new Color(1f, 0.9f, 0.0f), new Vector3(0f, 0f, 2.5f), 0.6f);
            _marker = GameObject.Find("Marker_YELLOW");

            _pngDir = Application.persistentDataPath + "/xr_sandbox";
            try { Directory.CreateDirectory(_pngDir); Log("PNG dir: " + _pngDir); } catch { _pngDir = null; }
        }

        private Camera MakeBootCam()
        {
            var go = new GameObject("SbBootCam");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var c = go.AddComponent<Camera>();
            c.enabled = false;
            c.clearFlags = CameraClearFlags.SolidColor;
            c.backgroundColor = new Color(0f, 0f, 0f, 0f);
            c.cullingMask = 1 << BootMenuV1.UiLayer;
            c.nearClipPlane = 0.05f; c.farClipPlane = 20f;
            c.allowHDR = false; c.allowMSAA = false; c.forceIntoRenderTexture = true;
            try
            {
                var acad = c.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (acad == null) acad = go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (_stockRendererIndex >= 0) acad.SetRenderer(_stockRendererIndex);
                acad.renderPostProcessing = false; acad.renderShadows = false;
                acad.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.None;
            }
            catch (Exception e) { Log("C8a boot cam cfg threw: " + e.Message); }
            Log("C8a boot cam created (layer=" + BootMenuV1.UiLayer + ")");
            return c;
        }

        private Camera MakeEyeCam(string name, RenderTexture rt, int depth)
        {
            var go = new GameObject(name);
            UnityEngine.Object.DontDestroyOnLoad(go);   // survive RequestScene Core; else eye cam destroyed on scene load -> _eyeCamL null -> pose can't apply ("画面钉脸")
            var cam = go.AddComponent<Camera>();
            cam.enabled = true;            // C1g: URP auto-render into targetTexture (manual Render cleared-only on GLES)
            cam.targetTexture = rt;
            cam.depth = depth;
            if (_stockRendererIndex >= 0)
            {
                try
                {
                    var acad = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (acad == null) acad = cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    acad.SetRenderer(_stockRendererIndex);
                }
                catch (Exception e) { LogThrottled("SetRenderer(" + _stockRendererIndex + ") threw: " + e.Message); }
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 1f); // C1f: pure black clear so ProbeRt avgRGB distinguishes "bg only" vs "geometry drawn"
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 100f;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.forceIntoRenderTexture = true;
            return cam;
        }

        private void MakeCube(string name, Color c, Vector3 pos, float size) { MakeCube(name, c, pos, size, size, size); }
        private void MakeCube(string name, Color c, Vector3 pos, float sx, float sy, float sz)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            if (_synthetic == null) _synthetic = new System.Collections.Generic.List<GameObject>();
            _synthetic.Add(go);   // C2k: hide all synthetic cubes once live renders (they sat at world origin, not the live stage)
            go.transform.position = pos;
            go.transform.localScale = new Vector3(sx, sy, sz);
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                if (sh != null) { var m = new Material(sh); m.color = c; if (m.HasProperty("_Color")) m.SetColor("_Color", c); if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); r.sharedMaterial = m; }
                else LogThrottled("no usable shader for " + name);
            }
        }

        // =================================================================== dump
        private void MaybeDump()
        {
            if (_pngDir == null || _dumpSamples >= MAX_SAMPLES) return;
            if (_frame < 5) return;
            if (Time.unscaledTime - _lastDump < 1.0f) return;
            _lastDump = Time.unscaledTime;
            _dumpSamples++;
            DumpPair("sb_", _dumpSamples);
        }

        private int _liveDumpCount;
        private float _nextLiveDump;
        private const int MAX_LIVE_DUMPS = 6;
        // C2l: sample eye images DURING live (the C1-phase 8 dumps all fired before LIVE detected).
        private void LiveDump()
        {
            if (!_liveActive || _pngDir == null || _liveDumpCount >= MAX_LIVE_DUMPS) return;
            if (Time.unscaledTime < _nextLiveDump) return;
            _nextLiveDump = Time.unscaledTime + 10f;
            _liveDumpCount++;
            DumpPair("sb_live_", _liveDumpCount);
        }

        // C2cc: the eye-RT PNG dumps can be black (main-thread GLES blit no-ops with egl=0), and early live frames
        // are intro-black. Sample the TRUE source _ColorBuffer + a material/texture census at fixed times after
        // live entry (6/12/20s) to catch the "background + triangle effects but no textured characters" state.
        private float _liveT0 = -1f;
        // C3b probe1 (reference frame): at ~15s after live, let the APP camera auto-render to its OWN target for
        // 3 frames and read it back at end-of-frame (reliable here). If the app's own render is COLORED -> per-frame
        // global state is fine and the fault is in our eye path/timing; if BLACK -> state is broken (GO deactivation).
        private RenderTexture _liveCamOrigTarget;
        private int _probe1Frames;
        private bool _probe1Done;
        // C3c: end-of-frame (reliable) eye samples + rp_* global light values, to self-verify char textures.
        private static readonly float[] EofMarks = { 12f, 30f, 50f, 75f };
        private int _eofSampleStage;

        private float _nextCamCensus;
        // C3c: every 5s log every scene camera with its renderer type, so we can see which camera/renderer the
        // MC ("cm") phase uses vs the music phase, and whether we are wrongly disabling it.
        private void CameraCensus()
        {
            if (Time.unscaledTime < _nextCamCensus) return;
            _nextCamCensus = Time.unscaledTime + 5f;
            var sb = new StringBuilder("[XRsb] camCensus:");
            foreach (var c in Resources.FindObjectsOfTypeAll<Camera>())
            {
                if (c == null || !c.gameObject.scene.IsValid()) continue;
                string rn = "?";
                try { var d = c.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(); if (d != null && d.scriptableRenderer != null) rn = d.scriptableRenderer.GetType().Name; } catch { }
                sb.Append(" [").Append(c.name).Append(" en=").Append(c.enabled ? 1 : 0).Append(" go=").Append(c.gameObject.activeInHierarchy ? 1 : 0)
                  .Append(" r=").Append(rn).Append(" tgt=").Append(c.targetTexture != null ? c.targetTexture.name : "null").Append("]");
            }
            Log(sb.ToString());
        }

        // C3e (user correction: NO texture has EVER appeared, stage included — "C2n stage textured" was a
        // solid-color misjudgment). Decide "texture never reached the GPU" vs "shader doesn't sample it":
        // per material log shader.isSupported + keyword count + every texture slot (name/wxh/isReadyToDraw).
        // isReadyToDraw=False => texture not uploaded (streaming/async/bundle); True but no image => shader/UV/keyword.
        // C3g ROOT-CAUSE FIX: the character toon samples _SekaiCharacterAmbientLightColor/IntensityArray (per
        // formation). In our VR path these arrays are NEVER populated (len=0; the writer SekaiCharacterAmbientLight
        // .Update() does not run) -> ambient term = 0 -> characters render as black silhouettes even though their
        // textures ARE on the GPU (gpuAvg~200) and _SekaiAllLightIntensity=1.0. Populate sane defaults each frame.
        private static Vector4[] _ambColor, _ambSpec, _ambOutline;
        private static float[] _ambInt, _ambBlend;
        private bool _ambCensusLogged;
        private void EnsureCharacterAmbient()
        {
            // C3k backup: only fill if the toon's ambient array is currently EMPTY. If the real light rig
            // (EnsureLightRig) / timeline has populated it, do NOT overwrite those (better) values.
            var cur = Shader.GetGlobalVectorArray(Shader.PropertyToID("_SekaiCharacterAmbientLightColorArray"));
            if (cur != null && cur.Length > 0) return;
            if (_ambColor == null)
            {
                _ambColor = new Vector4[12]; _ambSpec = new Vector4[12]; _ambOutline = new Vector4[12];
                _ambInt = new float[12]; _ambBlend = new float[12];
                for (int i = 0; i < 12; i++)
                {
                    _ambColor[i] = new Vector4(0.5f, 0.5f, 0.5f, 1f);
                    _ambSpec[i] = new Vector4(1f, 1f, 1f, 1f);
                    _ambOutline[i] = new Vector4(0f, 0f, 0f, 1f);
                    _ambInt[i] = 1f; _ambBlend[i] = 0.5f;
                }
            }
            Shader.SetGlobalVectorArray("_SekaiCharacterAmbientLightColorArray", _ambColor);
            Shader.SetGlobalFloatArray("_SekaiCharacterAmbientLightIntensityArray", _ambInt);
            Shader.SetGlobalVectorArray("_SekaiCharacterSpecularColorArray", _ambSpec);
            Shader.SetGlobalVectorArray("_SekaiCharacterOutlineColorArray", _ambOutline);
            Shader.SetGlobalFloatArray("_SekaiCharacterOutlineBlendingArray", _ambBlend);
            if (!_ambCensusLogged)
            {
                _ambCensusLogged = true;
                try
                {
                    int total = 0, active = 0;
                    foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.Core.SekaiCharacterAmbientLight>())
                    {
                        if (c == null) continue; total++;
                        if (c.isActiveAndEnabled && c.gameObject.activeInHierarchy) active++;
                    }
                    Log("C3g ambient census: SekaiCharacterAmbientLight total=" + total + " activeAndEnabled=" + active + " -> manual-populated arrays (color0.5/int1)");
                }
                catch (Exception e) { Log("C3g ambient census threw: " + e.Message); }
            }
        }

        // =================================================================== C3h thumbstick locomotion
#if SEKAI_INPUT
        private ulong _actionSet, _actMove, _actTurn, _actMenu, _actA, _actB, _actX, _actY, _actL3;
        private bool _prevA, _prevB, _prevX, _prevY, _prevL3;
        private ulong _actAimR, _actTrigR, _actGripL, _aimSpace; private bool _prevGripL; // C3r controller ray
        private ulong _actGripPoseL, _leftSpace; private Vector3 _leftPos; private Quaternion _leftRot = Quaternion.identity; private bool _leftValid; // C3z left-hand tablet
        private ulong pAimPathR, pHandPathR, pGripPathL, pHandPathL; private float _nextSpaceRetry; // C4a space creation retry
        private int _aimLocRs = -999, _leftLocRs = -999; private ulong _aimLocFlags, _leftLocFlags; // C4b locate diagnostics
        private Vector3 _rightPos; private Quaternion _rightRot = Quaternion.identity; private float _trigValue; private bool _rightValid;
        private bool _inputReady;
        private IntPtr _syncInfoPtr;
        private float _snapCooldown;
        private bool _turnArmed; // C3m: desktop-style snap-turn arm (fire only after |x|<0.3 then |x|>0.7)
        private bool _menuLogged;
        // Left stick = smooth translate along frozenBase forward/right; right stick X = 30-degree snap turn.
        // Both act on the BASE (_basePos/_baseRot); the eye camera is always frozenBase∘XR head pose, so the stage
        // stays world-locked and the user walks/turns freely (matches desktop ReSekaiVR Move/Turn + the C2p model).
        private void SetupInputActions()
        {
            try
            {
                var asci = new OpenXR.XrActionSetCreateInfo { type = OpenXR.XR_TYPE_ACTION_SET_CREATE_INFO, actionSetName = "sekai_input", localizedActionSetName = "Sekai Input", priority = 0 };
                int r = OpenXR.CreateActionSetFn(_instance, ref asci, out _actionSet);
                Log("C3h xrCreateActionSet=" + OpenXR.ResultName(r));
                if (r != 0) return;
                var aMove = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "move", actionType = OpenXR.XR_ACTION_TYPE_VECTOR2F_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "Move" };
                OpenXR.CreateActionFn(_actionSet, ref aMove, out _actMove);
                var aTurn = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "turn", actionType = OpenXR.XR_ACTION_TYPE_VECTOR2F_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "Turn" };
                OpenXR.CreateActionFn(_actionSet, ref aTurn, out _actTurn);
                var aMenu = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "menu", actionType = OpenXR.XR_ACTION_TYPE_BOOLEAN_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "Menu" };
                OpenXR.CreateActionFn(_actionSet, ref aMenu, out _actMenu);
                var aA = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "pause", actionType = OpenXR.XR_ACTION_TYPE_BOOLEAN_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "Pause" };
                OpenXR.CreateActionFn(_actionSet, ref aA, out _actA);
                var aB = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "nextspot", actionType = OpenXR.XR_ACTION_TYPE_BOOLEAN_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "NextSpot" };
                OpenXR.CreateActionFn(_actionSet, ref aB, out _actB);
                var aX = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "seekback", actionType = OpenXR.XR_ACTION_TYPE_BOOLEAN_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "SeekBack" };
                OpenXR.CreateActionFn(_actionSet, ref aX, out _actX);
                var aY = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "seekfwd", actionType = OpenXR.XR_ACTION_TYPE_BOOLEAN_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "SeekFwd" };
                OpenXR.CreateActionFn(_actionSet, ref aY, out _actY);
                var aL3 = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "recenter", actionType = OpenXR.XR_ACTION_TYPE_BOOLEAN_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "Recenter" };
                OpenXR.CreateActionFn(_actionSet, ref aL3, out _actL3);
                // C4a: pose actions MUST declare their subactionPath, else xrCreateActionSpace with that path
                // is rejected (observed err-22). Compute the hand paths up front and declare them here.
                OpenXR.StringToPathFn(_instance, "/user/hand/right/input/aim/pose", out pAimPathR);
                OpenXR.StringToPathFn(_instance, "/user/hand/right", out pHandPathR);
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/grip/pose", out pGripPathL);
                OpenXR.StringToPathFn(_instance, "/user/hand/left", out pHandPathL);
                IntPtr spR = Marshal.AllocHGlobal(8); Marshal.WriteInt64(spR, (long)pHandPathR);
                IntPtr spL = Marshal.AllocHGlobal(8); Marshal.WriteInt64(spL, (long)pHandPathL);
                var aAimR = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "aimright", actionType = OpenXR.XR_ACTION_TYPE_POSE_INPUT, countSubactionPaths = 1, subactionPaths = spR, localizedActionName = "AimRight" };
                OpenXR.CreateActionFn(_actionSet, ref aAimR, out _actAimR);
                var aTrigR = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "triggerright", actionType = OpenXR.XR_ACTION_TYPE_FLOAT_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "TriggerRight" };
                OpenXR.CreateActionFn(_actionSet, ref aTrigR, out _actTrigR);
                // C8a: squeeze/value (valid paths; squeeze/click is illegal on Oculus touch) for boot-panel grabbing.
                var aSqzL = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "squeezeleft", actionType = OpenXR.XR_ACTION_TYPE_FLOAT_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "SqueezeLeft" };
                OpenXR.CreateActionFn(_actionSet, ref aSqzL, out _actSqzL);
                var aSqzR = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "squeezeright", actionType = OpenXR.XR_ACTION_TYPE_FLOAT_INPUT, countSubactionPaths = 0, subactionPaths = IntPtr.Zero, localizedActionName = "SqueezeRight" };
                OpenXR.CreateActionFn(_actionSet, ref aSqzR, out _actSqzR);
                var aGripPoseL = new OpenXR.XrActionCreateInfo { type = OpenXR.XR_TYPE_ACTION_CREATE_INFO, actionName = "gripleftpose", actionType = OpenXR.XR_ACTION_TYPE_POSE_INPUT, countSubactionPaths = 1, subactionPaths = spL, localizedActionName = "GripLeftPose" };
                OpenXR.CreateActionFn(_actionSet, ref aGripPoseL, out _actGripPoseL);
                Marshal.FreeHGlobal(spR); Marshal.FreeHGlobal(spL);
                ulong pMove, pTurn, pMenu, pA, pB, pX, pY, pL3, pAimR, pTrigR, pRight, pProfile;
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/thumbstick", out pMove);
                OpenXR.StringToPathFn(_instance, "/user/hand/right/input/thumbstick", out pTurn);
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/menu/click", out pMenu);
                OpenXR.StringToPathFn(_instance, "/user/hand/right/input/a/click", out pA);
                OpenXR.StringToPathFn(_instance, "/user/hand/right/input/b/click", out pB);
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/x/click", out pX);
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/y/click", out pY);
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/thumbstick/click", out pL3);
                OpenXR.StringToPathFn(_instance, "/user/hand/right/input/aim/pose", out pAimR);
                OpenXR.StringToPathFn(_instance, "/user/hand/right/input/trigger/value", out pTrigR);
                OpenXR.StringToPathFn(_instance, "/user/hand/right", out pRight);
                ulong pSqzL, pSqzR;
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/squeeze/value", out pSqzL);
                OpenXR.StringToPathFn(_instance, "/user/hand/right/input/squeeze/value", out pSqzR);
                ulong pGripPoseL, pLeft;
                OpenXR.StringToPathFn(_instance, "/user/hand/left/input/grip/pose", out pGripPoseL);
                OpenXR.StringToPathFn(_instance, "/user/hand/left", out pLeft);
                OpenXR.StringToPathFn(_instance, "/interaction_profiles/oculus/touch_controller", out pProfile);
                var binds = new[]
                {
                    new OpenXR.XrActionSuggestedBinding { action = _actMove, binding = pMove },
                    new OpenXR.XrActionSuggestedBinding { action = _actTurn, binding = pTurn },
                    new OpenXR.XrActionSuggestedBinding { action = _actMenu, binding = pMenu },
                    new OpenXR.XrActionSuggestedBinding { action = _actA, binding = pA },
                    new OpenXR.XrActionSuggestedBinding { action = _actB, binding = pB },
                    new OpenXR.XrActionSuggestedBinding { action = _actX, binding = pX },
                    new OpenXR.XrActionSuggestedBinding { action = _actY, binding = pY },
                    new OpenXR.XrActionSuggestedBinding { action = _actL3, binding = pL3 },
                    new OpenXR.XrActionSuggestedBinding { action = _actAimR, binding = pAimR },
                    new OpenXR.XrActionSuggestedBinding { action = _actTrigR, binding = pTrigR },
                    new OpenXR.XrActionSuggestedBinding { action = _actGripPoseL, binding = pGripPoseL },
                    new OpenXR.XrActionSuggestedBinding { action = _actSqzL, binding = pSqzL },
                    new OpenXR.XrActionSuggestedBinding { action = _actSqzR, binding = pSqzR },
                };
                int sz = Marshal.SizeOf(typeof(OpenXR.XrActionSuggestedBinding));
                IntPtr pb = Marshal.AllocHGlobal(sz * binds.Length);
                for (int i = 0; i < binds.Length; i++) Marshal.StructureToPtr(binds[i], pb + i * sz, false);
                var sb = new OpenXR.XrInteractionProfileSuggestedBinding { type = OpenXR.XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING, interactionProfile = pProfile, countSuggestedBindings = (uint)binds.Length, suggestedBindings = pb };
                r = OpenXR.SuggestBindingsFn(_instance, ref sb);
                Log("C3h xrSuggestInteractionProfileBindings=" + OpenXR.ResultName(r) + " profile=oculus/touch_controller");
                Marshal.FreeHGlobal(pb);
                IntPtr pa = Marshal.AllocHGlobal(8); Marshal.WriteInt64(pa, (long)_actionSet);
                var attach = new OpenXR.XrSessionActionSetsAttachInfo { type = OpenXR.XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO, countActionSets = 1, actionSets = pa };
                r = OpenXR.AttachSessionActionSetsFn(_session, ref attach);
                Log("C3h xrAttachSessionActionSets=" + OpenXR.ResultName(r));
                Marshal.FreeHGlobal(pa);
                _syncInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(OpenXR.XrActionsSyncInfo)));
                Marshal.StructureToPtr(new OpenXR.XrActionsSyncInfo { type = OpenXR.XR_TYPE_ACTIONS_SYNC_INFO }, _syncInfoPtr, false);
                _inputReady = (r == 0);
                // C3r: create the right-hand aim action space (controller ray origin/pose).
                if (r == 0)
                {
                    try { TryCreateHandSpaces(); }
                    catch (Exception e) { Log("C4a hand space threw: " + e.Message); }
                }
                // Confirm the runtime actually bound the Oculus touch profile (isActive=0 => bindings not applied).
                try
                {
                    ulong pUser;
                    OpenXR.StringToPathFn(_instance, "/user", out pUser);
                    var ips = new OpenXR.XrInteractionProfileState { type = OpenXR.XR_TYPE_INTERACTION_PROFILE_STATE };
                    int rp = OpenXR.GetCurrentInteractionProfileFn(_session, pUser, ref ips);
                    Log("C3j xrGetCurrentInteractionProfile=" + OpenXR.ResultName(rp) + " actual=" + PathToStr(ips.interactionProfile) +
                        " matchesOculusTouch=" + (ips.interactionProfile == pProfile));
                }
                catch (Exception e) { Log("C3j profile query threw: " + e.Message); }
                // Explicitly list the action set as ACTIVE in sync (some runtimes ignore count=0 "sync all").
                try
                {
                    IntPtr pActive = Marshal.AllocHGlobal(16);
                    Marshal.WriteInt64(pActive, (long)_actionSet);       // XrActiveActionSet.actionSet
                    Marshal.WriteInt64(pActive, 8, 0L);                   // XrActiveActionSet.subactionPath = XR_NULL_PATH
                    var si = new OpenXR.XrActionsSyncInfo { type = OpenXR.XR_TYPE_ACTIONS_SYNC_INFO, countActiveActionSets = 1, activeActionSets = pActive };
                    if (_syncInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(_syncInfoPtr);
                    _syncInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(OpenXR.XrActionsSyncInfo)));
                    Marshal.StructureToPtr(si, _syncInfoPtr, false);
                    Log("C3j sync: explicit active action set (count=1)");
                }
                catch (Exception e) { Log("C3j active-set setup threw: " + e.Message); }
            }
            catch (Exception e) { Log("C3h SetupInputActions threw: " + e.Message); }
        }
        private float ReadFloat(ulong action)
        {
            try
            {
                var gi = new OpenXR.XrActionStateGetInfo { type = OpenXR.XR_TYPE_ACTION_STATE_GET_INFO, action = action, subactionPath = 0 };
                var st = new OpenXR.XrActionStateFloat { type = OpenXR.XR_TYPE_ACTION_STATE_FLOAT };
                if (OpenXR.GetActionStateFloatFn(_session, ref gi, ref st) == 0 && st.isActive != 0) return st.currentState;
            }
            catch { }
            return 0f;
        }

        private Vector2 ReadStick(ulong action)
        {
            var gi = new OpenXR.XrActionStateGetInfo { type = OpenXR.XR_TYPE_ACTION_STATE_GET_INFO, action = action, subactionPath = 0 };
            var st = new OpenXR.XrActionStateVector2f { type = OpenXR.XR_TYPE_ACTION_STATE_VECTOR2F };
            int r = OpenXR.GetActionStateVector2fFn(_session, ref gi, ref st);
            if (r != 0 || st.isActive == 0) return Vector2.zero;
            return new Vector2(st.currentState.x, st.currentState.y);
        }
        private string PathToStr(ulong path)
        {
            try { var sb = new System.Text.StringBuilder(256); uint n; int r = OpenXR.PathToStringFn(_instance, path, 256, out n, sb); return r == 0 ? sb.ToString() : ("pathErr" + r); }
            catch (Exception e) { return "pathEx:" + e.Message; }
        }
        // C3i diagnostic: 1s log of xrSyncActions return + raw stick/menu reads (+ basePos) to bisect
        // "reads always 0/inactive (binding/profile)" vs "reads fine but not driving (app layer / base overwrite)".
        private int _syncRet = -999;
        private float _nextInputDiag;
        private void InputDiag()
        {
            if (!_inputReady || !_liveActive) return;
            if (Time.unscaledTime < _nextInputDiag) return;
            _nextInputDiag = Time.unscaledTime + 1f;
            var gl = new OpenXR.XrActionStateGetInfo { type = OpenXR.XR_TYPE_ACTION_STATE_GET_INFO, action = _actMove, subactionPath = 0 };
            var sl = new OpenXR.XrActionStateVector2f { type = OpenXR.XR_TYPE_ACTION_STATE_VECTOR2F };
            int rl = OpenXR.GetActionStateVector2fFn(_session, ref gl, ref sl);
            var gr = new OpenXR.XrActionStateGetInfo { type = OpenXR.XR_TYPE_ACTION_STATE_GET_INFO, action = _actTurn, subactionPath = 0 };
            var sr = new OpenXR.XrActionStateVector2f { type = OpenXR.XR_TYPE_ACTION_STATE_VECTOR2F };
            int rr = OpenXR.GetActionStateVector2fFn(_session, ref gr, ref sr);
            var gm = new OpenXR.XrActionStateGetInfo { type = OpenXR.XR_TYPE_ACTION_STATE_GET_INFO, action = _actMenu, subactionPath = 0 };
            var sm = new OpenXR.XrActionStateBoolean { type = OpenXR.XR_TYPE_ACTION_STATE_BOOLEAN };
            int rm = OpenXR.GetActionStateBooleanFn(_session, ref gm, ref sm);
            Log("C3i inputDiag syncRet=" + _syncRet +
                " L(x=" + sl.currentState.x.ToString("F2") + ",y=" + sl.currentState.y.ToString("F2") + " active=" + sl.isActive + " chg=" + sl.changedSinceLastSync + " t=" + sl.lastChangeTime + " ret=" + rl + ")" +
                " R(x=" + sr.currentState.x.ToString("F2") + ",y=" + sr.currentState.y.ToString("F2") + " active=" + sr.isActive + " chg=" + sr.changedSinceLastSync + " t=" + sr.lastChangeTime + " ret=" + rr + ")" +
                " menu(state=" + sm.currentState + " active=" + sm.isActive + " ret=" + rm + ") basePos=" + F3(_basePos) +
                " | aimValid=" + _rightValid + " rightPos=" + F3(_rightPos) + " rightFwd=" + F3(_rightRot * Vector3.forward) +
                " locR(rs=" + _aimLocRs + " flags=" + _aimLocFlags + ") locL(rs=" + _leftLocRs + " flags=" + _leftLocFlags + " valid=" + _leftValid + ")");
        }
        private void ApplyLocomotion()
        {
            if (!_inputReady || !_liveActive) return;
            Vector2 mv = ReadStick(_actMove);
            Vector2 tu = ReadStick(_actTurn);
            Vector3 fwd = _baseRot * Vector3.forward; fwd.y = 0f; if (fwd.sqrMagnitude > 1e-6f) fwd.Normalize();
            Vector3 right = _baseRot * Vector3.right; right.y = 0f; if (right.sqrMagnitude > 1e-6f) right.Normalize();
            _basePos += (fwd * mv.y + right * mv.x) * 1.6f * Time.unscaledDeltaTime;
            // C3l: right stick Y = vertical ascend/descend (only when Y dominates X, matching desktop rise).
            if (Mathf.Abs(tu.y) > 0.15f && Mathf.Abs(tu.y) > Mathf.Abs(tu.x))
            {
                _basePos.y += tu.y * 1.5f * Time.unscaledDeltaTime;
                _basePos.y = Mathf.Clamp(_basePos.y, 0.3f, 8f);
            }
            // C3p: right stick X = LINEAR continuous turn (rate-based, no snap, no arm/threshold).
            // Sign: push-right (x>0) -> +yaw -> turn right; push-left -> turn left (natural; matches desktop
            // ReSekaiVR Turn(sign(x)*deg) where +yaw is right in Unity's left-handed space). The old code used
            // -sign(x) which turned the wrong way.
            if (Mathf.Abs(tu.x) > 0.05f)
                _baseRot = Quaternion.AngleAxis(tu.x * 120f * Time.unscaledDeltaTime, Vector3.up) * _baseRot;
            if ((mv.sqrMagnitude > 0.04f || Mathf.Abs(tu.y) > 0.15f) && Time.unscaledTime - _lastStatus > 1f) { _lastStatus = Time.unscaledTime; Log("C3h move L=" + mv.ToString("F2") + " RY=" + tu.y.ToString("F2") + " basePos=" + F3(_basePos)); }
        }

        // ---- C3m spots + recenter (desktop ReSekaiVR parity) ----
        // Desktop: WASD move, Q/E vertical, Tab=NextSpot (Shift+Tab=prev), R=Recenter; SteamVR right-menu=NextSpot,
        // left-touchpad=Recenter. Quest mapping: A=next spot, B=prev spot, left-stick-press(L3)=recenter.
        // Spots: 开始(entry liveCam) / 正面(5m) / 近景(2.5m) / 台上(char pos). Switching resets the base to the spot.
        private Vector3[] _spotPos; private Quaternion[] _spotRot; private string[] _spotLabel; private int _spotIdx; private bool _spotsReady;
        private bool ReadBoolEdge(ulong action, ref bool prev)
        {
            var gi = new OpenXR.XrActionStateGetInfo { type = OpenXR.XR_TYPE_ACTION_STATE_GET_INFO, action = action, subactionPath = 0 };
            var st = new OpenXR.XrActionStateBoolean { type = OpenXR.XR_TYPE_ACTION_STATE_BOOLEAN };
            int r = OpenXR.GetActionStateBooleanFn(_session, ref gi, ref st);
            bool cur = (r == 0 && st.isActive != 0 && st.currentState != 0);
            bool edge = cur && !prev; prev = cur; return edge;
        }
        private void BuildQuestSpots()
        {
            if (_spotsReady || !_liveActive) return;
            // Desktop ReSekaiVR.BuildSpots = 7 spots: 开始 + front/close/stage/left/right/high. The presets are
            // ABSOLUTE in a stage-at-origin space seen from -z, which is exactly our live space (entry liveCam was
            // at (0,3,-10.5) = the "front" preset). Stage spot = StageSpot(): char avg, floor+1.6m, 2.5m in front.
            Vector3 sum = Vector3.zero; float floor = float.MaxValue; int cnt = 0;
            foreach (var s in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (s == null || !s.enabled || !s.gameObject.activeInHierarchy) continue;
                string sn = s.gameObject.name;
                if (sn.Contains("stage") || sn.Contains("Stage")) continue;
                sum += s.transform.position; floor = Mathf.Min(floor, s.transform.position.y); cnt++;
            }
            if (cnt == 0) return;
            Vector3 charAvg = sum / cnt;
            Vector3 T2 = new Vector3(0f, 2.2f, 0f), T0 = new Vector3(0f, 2f, 0f);
            Quaternion YawTo(Vector3 eye, Vector3 tgt) { Vector3 d = tgt - eye; d.y = 0f; if (d.sqrMagnitude < 1e-4f) d = Vector3.forward; return Quaternion.LookRotation(d.normalized, Vector3.up); }
            _spotPos = new Vector3[7]; _spotRot = new Quaternion[7]; _spotLabel = new string[7];
            _spotPos[0] = _startPos; _spotRot[0] = _startRot; _spotLabel[0] = "开始";
            _spotPos[1] = new Vector3(0f, 3.0f, -10.5f); _spotRot[1] = YawTo(_spotPos[1], T2); _spotLabel[1] = "正面";
            _spotPos[2] = new Vector3(0f, 2.2f, -5.5f); _spotRot[2] = YawTo(_spotPos[2], new Vector3(0f, 1.8f, 0f)); _spotLabel[2] = "近景";
            Vector3 st = new Vector3(charAvg.x, floor + 1.6f, charAvg.z) + new Vector3(0f, 0f, -2.5f);
            _spotPos[3] = st; _spotRot[3] = YawTo(st, new Vector3(charAvg.x, floor + 1.2f, charAvg.z)); _spotLabel[3] = "台上";
            _spotPos[4] = new Vector3(-8.5f, 3f, -7.5f); _spotRot[4] = YawTo(_spotPos[4], T0); _spotLabel[4] = "左侧";
            _spotPos[5] = new Vector3(8.5f, 3f, -7.5f); _spotRot[5] = YawTo(_spotPos[5], T0); _spotLabel[5] = "右侧";
            _spotPos[6] = new Vector3(0f, 6.5f, -16f); _spotRot[6] = YawTo(_spotPos[6], T0); _spotLabel[6] = "高远";
            _spotIdx = 3; _spotsReady = true; // C3y: default entering baseline = 台上 (stage spot); cyan light unaffected
            PlaceAt(_spotIdx);
            Log("C3y spots built 7 (开始/正面/近景/台上/左侧/右侧/高远); default = 台上 idx=" + _spotIdx);
        }
        private void PlaceAt(int idx)
        {
            if (!_spotsReady || _spotPos == null || idx < 0 || idx >= _spotPos.Length) return;
            _spotIdx = idx; _basePos = _spotPos[idx]; _baseRot = _spotRot[idx];
            Log("C3m spot -> " + idx + " " + _spotLabel[idx] + " basePos=" + F3(_basePos));
        }
        // C4a: create pose spaces; fall back to XR_NULL_PATH if the explicit subaction path is rejected,
        // and allow a lazy retry from Locate* in case creation is time-sensitive on the runtime.
        private void TryCreateHandSpaces()
        {
            if (OpenXR.CreateActionSpaceFn == null || _session == 0UL) return;
            if (_aimSpace == 0UL)
            {
                try
                {
                    var aimAsci = new OpenXR.XrActionSpaceCreateInfo { type = OpenXR.XR_TYPE_ACTION_SPACE_CREATE_INFO, action = _actAimR, subactionPath = pHandPathR, poseInActionSpace = new OpenXR.XrPosef { orientation = new OpenXR.XrQuaternionf { w = 1f } } };
                    int rs = OpenXR.CreateActionSpaceFn(_session, ref aimAsci, out _aimSpace);
                    if (rs != 0)
                    {
                        aimAsci.subactionPath = 0UL; _aimSpace = 0UL;
                        rs = OpenXR.CreateActionSpaceFn(_session, ref aimAsci, out _aimSpace);
                        Log("C4a aim space nullpath retry=" + OpenXR.ResultName(rs) + " space=" + _aimSpace);
                    }
                    else Log("C4a aim space(handpath)=ok space=" + _aimSpace);
                }
                catch (Exception e) { Log("C4a aim space threw: " + e.Message); }
            }
            if (_leftSpace == 0UL)
            {
                try
                {
                    var leftAsci = new OpenXR.XrActionSpaceCreateInfo { type = OpenXR.XR_TYPE_ACTION_SPACE_CREATE_INFO, action = _actGripPoseL, subactionPath = pHandPathL, poseInActionSpace = new OpenXR.XrPosef { orientation = new OpenXR.XrQuaternionf { w = 1f } } };
                    int rl = OpenXR.CreateActionSpaceFn(_session, ref leftAsci, out _leftSpace);
                    if (rl != 0)
                    {
                        leftAsci.subactionPath = 0UL; _leftSpace = 0UL;
                        rl = OpenXR.CreateActionSpaceFn(_session, ref leftAsci, out _leftSpace);
                        Log("C4a grip space nullpath retry=" + OpenXR.ResultName(rl) + " space=" + _leftSpace);
                    }
                    else Log("C4a grip space(handpath)=ok space=" + _leftSpace);
                }
                catch (Exception e) { Log("C4a grip space threw: " + e.Message); }
            }
        }

        // C8a boot home: ray pointer, dual-stick smooth scroll, squeeze grab-drag, left Menu = recenter.
        private void BootDrive(bool menuPressed)
        {
            if (_bootMenu == null) return;
            HeadWorld(out Vector3 hp, out Vector3 hf);
            if (menuPressed) { _bootMenu.Recenter(hp, hf); return; }
            _bootMenu.SetPointer(_rightPos, _rightRot, _trigValue);
            if (!_bootRayLogged && _rightValid) { _bootRayLogged = true; Log("C10r boot ray first pointer rightPos=" + F3(_rightPos) + " aimValid=" + _rightValid); }
            Vector2 sl = ReadStick(_actMove), sr = ReadStick(_actTurn);
            float dy = Mathf.Abs(sl.y) >= Mathf.Abs(sr.y) ? sl.y : sr.y;
            _bootMenu.Scroll(dy);
            float sqL = ReadFloat(_actSqzL), sqR = ReadFloat(_actSqzR);
            bool grabL = sqL > 0.7f, grabR = sqR > 0.7f, grab = grabL || grabR;
            Transform root = _bootMenu.Root;
            if (grab && !_bootDrag)
            {
                _bootDrag = true;
                Vector3 hand = grabL ? _leftPos : _rightPos;
                _bootDragOff = root.position - hand;
                Log("C8a grab boot panel (" + (grabL ? "L" : "R") + ")");
            }
            else if (!grab && sqL < 0.3f && sqR < 0.3f && _bootDrag)
            {
                _bootDrag = false;
                Log("C8a release boot panel at " + F3(root.position));
            }
            if (_bootDrag)
            {
                Vector3 hand = (grabL || sqL >= sqR) ? _leftPos : _rightPos;
                root.position = hand + _bootDragOff;
                PanelSpawner.FaceUserUpright(root, hp); // C9a: panels stay upright; grab translates only
            }
        }

        private void LocateRightHand()
        {
            if (_aimSpace == 0UL && _begun && Time.unscaledTime >= _nextSpaceRetry) { _nextSpaceRetry = Time.unscaledTime + 2f; TryCreateHandSpaces(); }
            if (_aimSpace != 0UL && OpenXR.LocateSpaceFn != null)
            {
                try
                {
                    var loc = new OpenXR.XrSpaceLocation { type = OpenXR.XR_TYPE_SPACE_LOCATION };
                    int rs = OpenXR.LocateSpaceFn(_aimSpace, _locSpace, _predictedTime, ref loc);
                    _aimLocRs = rs; _aimLocFlags = loc.locationFlags;
                    if (rs == 0 && (loc.locationFlags & 1UL) != 0UL)
                    {
                        _rightValid = true;
                        var p = loc.pose.position; var q = loc.pose.orientation;
                        _rightPos = _basePos + _baseRot * new Vector3(p.x, p.y, -p.z);
                        _rightRot = _baseRot * new Quaternion(-q.x, -q.y, q.z, q.w);
                    }
                    else _rightValid = false;
                }
                catch { }
            }
            _trigValue = 0f;
            try
            {
                var gi = new OpenXR.XrActionStateGetInfo { type = OpenXR.XR_TYPE_ACTION_STATE_GET_INFO, action = _actTrigR, subactionPath = 0 };
                var st = new OpenXR.XrActionStateFloat { type = OpenXR.XR_TYPE_ACTION_STATE_FLOAT };
                if (OpenXR.GetActionStateFloatFn(_session, ref gi, ref st) == 0 && st.isActive != 0) _trigValue = st.currentState;
            }
            catch { }
        }
        private void HeadWorld(out Vector3 pos, out Vector3 fwd)
        {
            var v = _views[0];
            Vector3 xp = new Vector3(v.pose.position.x, v.pose.position.y, -v.pose.position.z);
            Quaternion xr = new Quaternion(-v.pose.orientation.x, -v.pose.orientation.y, v.pose.orientation.z, v.pose.orientation.w);
            pos = _basePos + _baseRot * xp;
            fwd = _baseRot * xr * Vector3.forward;
        }
        private void LocateLeftHand()
        {
            _leftValid = false;
            if (_leftSpace == 0UL && _begun && Time.unscaledTime >= _nextSpaceRetry) { _nextSpaceRetry = Time.unscaledTime + 2f; TryCreateHandSpaces(); }
            if (_leftSpace == 0UL || OpenXR.LocateSpaceFn == null) return;
            try
            {
                var loc = new OpenXR.XrSpaceLocation { type = OpenXR.XR_TYPE_SPACE_LOCATION };
                int rs = OpenXR.LocateSpaceFn(_leftSpace, _locSpace, _predictedTime, ref loc);
                _leftLocRs = rs; _leftLocFlags = loc.locationFlags;
                if (rs == 0 && (loc.locationFlags & 1UL) != 0UL)
                {
                    _leftValid = true;
                    var p = loc.pose.position; var q = loc.pose.orientation;
                    _leftPos = _basePos + _baseRot * new Vector3(p.x, p.y, -p.z);
                    _leftRot = _baseRot * new Quaternion(-q.x, -q.y, q.z, q.w);
                }
            }
            catch { }
        }
        private void InputButtons()
        {
            if (!_inputReady) return;
            if (!_liveActive && _bootMenu == null) return; // C8a: pointer+sticks also run for the boot home
            LocateRightHand();
            LocateLeftHand();
            bool menuPressed = ReadBoolEdge(_actMenu, ref _prevMenu);
            if (menuPressed) Log("C3r menu key(event) pressed");
            if (!_liveActive)
            {
                BootDrive(menuPressed);
                return;
            }
            // Menu toggle: left Menu button (/user/hand/left/input/menu/click). C3q proved this event fires.
            if (menuPressed) { _vrMenu?.Toggle(); Log("C3y menu toggle -> " + (_vrMenu != null ? _vrMenu.Shown : false) + " leftValid=" + _leftValid + " leftPos=" + F3(_leftPos)); }
            if (_vrMenu != null) _vrMenu.SetPointer(_rightPos, _rightRot, _trigValue);
            if (_vrMenu != null && _vrMenu.Shown && _leftValid) { HeadWorld(out var hp, out var hf); _vrMenu.FollowLeftHand(_leftPos, _leftRot, hp, hf); }
            if (_handProxy != null)
            {
                bool show = _vrMenu != null && _vrMenu.Shown;
                if (_handProxy.activeSelf != show) _handProxy.SetActive(show);
                if (show) _handProxy.transform.SetPositionAndRotation(_rightPos, _rightRot);
            }
            BuildQuestSpots();
            // Desktop VR parity (ReSekaiVR.HandleControllers): right B (SteamVR AppMenu)=NextSpot, left L3
            // (SteamVR touchpad)=Recenter, right A=Pause, left X (SteamVR left A)=Seek-, left Y (=AppMenu)=Seek+.
            if (ReadBoolEdge(_actB, ref _prevB)) { if (_spotsReady) PlaceAt((_spotIdx + 1) % _spotPos.Length); }
            if (ReadBoolEdge(_actL3, ref _prevL3)) { if (_spotsReady) PlaceAt(_spotIdx); }
            if (ReadBoolEdge(_actA, ref _prevA)) { DoPause(); }
            if (ReadBoolEdge(_actX, ref _prevX)) { DoSeek(-10000); }
            if (ReadBoolEdge(_actY, ref _prevY)) { DoSeek(+10000); }
        }
        // C3r: use the app's AUTHORITATIVE controls (VLPlayerController is external-clock-driven; the Clock must be
        // seeked, not just LiveState, or every frame re-syncs back). TogglePause()/Seek() move clock+audio+timeline.
        private global::Sekai.VLPlayer.VLPlayerController Player2() { try { return FindObjectOfType<global::Sekai.VLPlayer.VLPlayerController>(); } catch { return null; } }
        private void DoPause()
        {
            try { var vlc = Player2(); if (vlc == null) { Log("C3r Pause: no VLPlayerController"); return; } vlc.TogglePause(); Log("C3r A=TogglePause -> paused=" + (vlc.Clock != null ? vlc.Clock.IsPaused : false)); }
            catch (Exception e) { Log("C3r Pause threw: " + e.Message); }
        }
        private void DoSeek(int deltaMs)
        {
            try
            {
                var vlc = Player2(); if (vlc == null) { Log("C3r Seek: no VLPlayerController"); return; }
                long cur = vlc.CurrentLiveElapsedTime; long target = System.Math.Max(0L, cur + deltaMs);
                vlc.Seek(target);
                Log("C3r " + (deltaMs > 0 ? "Y=Seek+10s" : "X=Seek-10s") + " " + cur + " -> " + target);
            }
            catch (Exception e) { Log("C3r Seek threw: " + e.Message); }
        }
#endif

        // C3j: 5s state snapshot so a future "good frame" can be matched to its event sequence (when the rig was
        // (re)built, ambient array length, framing target, skinned count, live elapsed).
        private float _nextSnapshot;
        private string _framingTarget = "none";
        private float _framingDist = -1f;
        private void StateSnapshot()
        {
            if (!_liveActive) return;
            if (Time.unscaledTime < _nextSnapshot) return;
            _nextSnapshot = Time.unscaledTime + 5f;
            try
            {
                int amb = 0, dir = 0, rim = 0, spot = 0, sk = 0;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.Core.SekaiCharacterAmbientLight>()) if (c != null) amb++;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.SekaiDirectionalLight>()) if (c != null) dir++;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.Core.SekaiCharacterRimLight>()) if (c != null) rim++;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.SekaiGlobalSpotLight>()) if (c != null) spot++;
                foreach (var s in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>()) if (s != null && s.enabled && s.gameObject.activeInHierarchy) sk++;
                var arr = Shader.GetGlobalVectorArray(Shader.PropertyToID("_SekaiCharacterAmbientLightColorArray"));
                float el = _liveT0 >= 0f ? Time.unscaledTime - _liveT0 : -1f;
                Log("C3j SNAP t+" + el.ToString("F0") + "s skinned=" + sk + " charAmb=" + amb + " dir=" + dir + " rim=" + rim + " spot=" + spot +
                    " ambLen=" + (arr != null ? arr.Length : 0) + " target=" + _framingTarget + " dist=" + _framingDist.ToString("F1") + " basePos=" + F3(_basePos));
            }
            catch (Exception e) { Log("C3j SNAP threw: " + e.Message); }
        }

        // C3i: StageManager.SetupLightObject() creates the light rig (directional + ambient + 6 character-ambient +
        // 6 rim + global spot). In our run SekaiCharacterAmbientLight total=0 -> the toon's per-character ambient
        // arrays stay empty -> black silhouettes. If the rig is missing ~2s after live, recreate it (same calls as
        // StageManager.SetupLightObject) under a DontDestroyOnLoad parent so its Update()s populate the arrays.
        private bool _lightRigDone;
        private GameObject _bridgeGo; // C3s: our bridge light-rig root (destroyed once the native rig appears)
        private float _nextRigCheck;
        private void EnsureLightRig()
        {
            if (!_liveActive || _liveT0 < 0f) return;
            if (Time.unscaledTime - _liveT0 < 1f) return; // brief grace so the app's own StageManager setup can try first
            // Before the rig exists: retry EVERY FRAME (don't rely on timing luck). After it exists: re-check 1s.
            if (_lightRigDone)
            {
                if (Time.unscaledTime < _nextRigCheck) return;
                _nextRigCheck = Time.unscaledTime + 1f;
            }
            try
            {
                int amb = 0, dir = 0, rim = 0, spot = 0;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.Core.SekaiCharacterAmbientLight>()) if (c != null) amb++;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.SekaiDirectionalLight>()) if (c != null) dir++;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.Core.SekaiCharacterRimLight>()) if (c != null) rim++;
                foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.SekaiGlobalSpotLight>()) if (c != null) spot++;
                if (!_lightRigDone) Log("C3i lightRig BEFORE: charAmb=" + amb + " dir=" + dir + " rim=" + rim + " spot=" + spot);
                // C3s dedupe: our bridge makes exactly 6 character-ambient lights. If the count exceeds 6 the app's
                // own native rig has also appeared -> TWO rigs stacking (charAmb=12/dir=2/... = wrong colors). Keep the
                // native (per-song) rig; destroy ours.
                if (_bridgeGo != null && amb > 6)
                {
                    UnityEngine.Object.Destroy(_bridgeGo); _bridgeGo = null;
                    Log("C3s dedupe: native rig present (charAmb=" + amb + ">6), destroyed bridge -> single native rig");
                    amb = 6;
                }
                if (amb == 0)
                {
                    var parentGo = new GameObject("SekaiXR LightRig");
                    UnityEngine.Object.DontDestroyOnLoad(parentGo);
                    _bridgeGo = parentGo;
                    var parent = parentGo.transform;
                    try { global::Sekai.Core.GraphicsUtility.CreateDirectionalLight(parent); } catch (Exception e) { Log("C3i dir threw: " + e.Message); }
                    try { global::Sekai.Core.GraphicsUtility.CreateAmbientLight(parent); } catch (Exception e) { Log("C3i amb threw: " + e.Message); }
                    try { var gs = global::Sekai.Core.GraphicsUtility.CreateGlobalSpotLight(parent); gs.SetEnabled(true); } catch (Exception e) { Log("C3i spot threw: " + e.Message); }
                    for (int i = 0; i < 6; i++)
                    {
                        try { global::Sekai.Core.GraphicsUtility.CreateCharacterAmbientLight(i, parent); } catch (Exception e) { Log("C3i camb" + i + " threw: " + e.Message); }
                        try { var rl = global::Sekai.Core.GraphicsUtility.CreateCharacterRimLight(parent); rl.Setup(i, null, 1f); } catch (Exception e) { Log("C3i rim" + i + " threw: " + e.Message); }
                    }
                    Log("C3k lightRig (RE)CREATED under DontDestroyOnLoad parent (charAmb was 0)");
                }
                int amb2 = 0; foreach (var c in Resources.FindObjectsOfTypeAll<global::Sekai.Core.SekaiCharacterAmbientLight>()) if (c != null) amb2++;
                if (!_lightRigDone) { _lightRigDone = true; Log("C3i lightRig AFTER: charAmb=" + amb2); }
            }
            catch (Exception e) { Log("C3i EnsureLightRig threw: " + e.Message); }
        }

        // C3i framing: the frozen base was captured at the liveCam pose (0,3,-10.5) which is ~10m from the stage,
        // making characters tiny. Once characters appear, move the base to a close stage-side viewpoint: 3m in
        // front of the first active character, eye height, looking at it (desktop default spot is "on stage").
        private bool _framingDone;
        private void FixFraming()
        {
            if (_framingDone || !_liveActive) return;
            SkinnedMeshRenderer best = null; float bestDist = float.MaxValue; int bestScore = -1;
            foreach (var s in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (s == null || !s.enabled || !s.gameObject.activeInHierarchy) continue;
                if (s.bounds.size == Vector3.zero) continue;
                string sn = s.gameObject != null ? s.gameObject.name : "";
                if (sn.Contains("stage") || sn.Contains("Stage") || sn.Contains("Acc")) continue; // skip stage models & accessories
                int score = sn.Contains("Body") ? 3 : (sn.Contains("Face") ? 2 : (sn.Contains("Hair") ? 1 : 0));
                float d = Vector3.Distance(_basePos, s.bounds.center);
                if (score > bestScore || (score == bestScore && d < bestDist)) { bestScore = score; bestDist = d; best = s; }
            }
            if (best == null) return;
            Vector3 cp = best.bounds.center;
            Vector3 eyePos = cp + (_baseRot * Vector3.back * 3f);
            eyePos.y = cp.y + 0.4f;
            _basePos = eyePos;
            Vector3 look = (cp - eyePos).normalized; look.y = 0f; if (look.sqrMagnitude < 1e-6f) look = Vector3.forward;
            _baseRot = Quaternion.LookRotation(look, Vector3.up);
            _framingDone = true;
            _framingTarget = best.gameObject != null ? best.gameObject.name : best.name;
            _framingDist = bestDist;
            Log("C3i framing: base moved to " + F3(_basePos) + " looking at " + _framingTarget + " (dist " + bestDist.ToString("F1") + ")");
        }

        // C3u diag: is URP post-processing (bloom/tonemap/color grade via VirtualLivePostEffect volume) + ambient +
        // shadows actually reaching our per-eye render? Face(Eye-Highlight, emissive) is unaffected; Toon-v3/stage look
        // flat/dark -> suspect post/shadow/ambient missing. Log camera post flag + the post-effect hook fire count +
        // ambient + shadow renderers.
        private bool _postDiagDone;
        private void PostDiag()
        {
            if (_postDiagDone || !_liveActive || _liveT0 < 0f) return;
            if (Time.unscaledTime - _liveT0 < 40f) return;
            _postDiagDone = true;
            try
            {
                var cam = _liveCam; bool rpp = false; string aa = "-";
                if (cam != null) { var d = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(); if (d != null) { rpp = d.renderPostProcessing; } }
                var vols = Resources.FindObjectsOfTypeAll<UnityEngine.Rendering.Volume>();
                int volActive = 0; foreach (var v in vols) if (v != null && v.enabled && v.gameObject.activeInHierarchy) volActive++;
                int shadowR = 0; foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>()) if (r != null && r.enabled && r.gameObject.name.IndexOf("Shadow", StringComparison.OrdinalIgnoreCase) >= 0) shadowR++;
                int fire = 0; string lastCam = "-";
                try { fire = global::Sekai.VirtualLive.Graphics.VirtualLivePostEffect.FireCount; lastCam = global::Sekai.VirtualLive.Graphics.VirtualLivePostEffect.LastCam; } catch { }
                int atPost = 0; string atPostCam = "-"; int atTrans = 0; int drawExec = 0;
                try { atPost = global::Sekai.Rendering.SekaiAfterPostProcessRenderPass.ExecCount; atPostCam = global::Sekai.Rendering.SekaiAfterPostProcessRenderPass.LastCam; } catch { }
                try { atTrans = global::Sekai.Rendering.SekaiAfterTransparentRenderPass.ExecCount; } catch { }
                try { drawExec = global::Sekai.Rendering.SekaiDrawObjectsPass.ExecCount; } catch { }
                int fbExec = 0; string fbCam = "-", fbDst = "-", fbSrc = "-";
                try { fbExec = global::UnityEngine.Rendering.Universal.Internal.FinalBlitPass.ExecCount; fbCam = global::UnityEngine.Rendering.Universal.Internal.FinalBlitPass.LastCam; fbDst = global::UnityEngine.Rendering.Universal.Internal.FinalBlitPass.LastDst; fbSrc = global::UnityEngine.Rendering.Universal.Internal.FinalBlitPass.LastSrc; } catch { }
                Log("C3u POSTDIAG cam=" + (cam != null ? cam.name : "-") + " renderPostProcessing=" + rpp + " volumesActive=" + volActive + "/" + vols.Length +
                    " postFireCount=" + fire + " lastPostCam=" + lastCam + " ambientMode=" + UnityEngine.RenderSettings.ambientMode +
                    " ambientIntensity=" + UnityEngine.RenderSettings.ambientIntensity.ToString("F2") + " shadowRenderers=" + shadowR +
                    " | sekaiPostExec=" + atPost + "(" + atPostCam + ") atTrans=" + atTrans + " drawExec=" + drawExec +
                    " | finalBlitExec=" + fbExec + " fbCam=" + fbCam + " fbSrc=" + fbSrc + " fbDst=" + fbDst);
            }
            catch (Exception e) { Log("C3u POSTDIAG threw: " + e.Message); }
        }

        // C3t discipline: FULL material census at live+30s -> manifest + auto-diff vs previous build. Catches ANY
        // material regression (body/hair/stage/effects) as "HEALTH DIFF: N", not guessing which part is sensitive.
        private bool _censusDone;
        private void MaterialCensus()
        {
            if (_censusDone || !_liveActive || _liveT0 < 0f) return;
            if (Time.unscaledTime - _liveT0 < 30f) return;
            _censusDone = true;
            try
            {
                var lines = new System.Collections.Generic.List<string>();
                foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    string n = r.gameObject.name; string grp;
                    if (n.Contains("stage") || n.Contains("Stage")) grp = "舞台";
                    else if (r.GetType().Name.Contains("Particle")) grp = "特效";
                    else if (n.Contains("Body") || n.Contains("Hair") || n.Contains("Face") || n.Contains("Acc") || n.Contains("chr")) grp = "角色";
                    else grp = "其他";
                    int L = r.gameObject.layer;
                    var mats = r.sharedMaterials; if (mats == null) continue;
                    foreach (var m in mats)
                    {
                        if (m == null || m.shader == null) continue;
                        Texture t = null; if (m.HasProperty("_MainTex")) t = m.GetTexture("_MainTex"); if (t == null && m.HasProperty("_BaseMap")) t = m.GetTexture("_BaseMap");
                        string tex = t != null ? t.name : "null"; int tw = t != null ? t.width : 0, th = t != null ? t.height : 0; float gpu = t != null ? TextureGpuMean(t) : -9f;
                        string kw = "";
                        if (m.enabledKeywords != null && m.enabledKeywords.Length > 0) { var sb2 = new StringBuilder(); foreach (var k in m.enabledKeywords) sb2.Append(k.name).Append(','); kw = sb2.ToString().TrimEnd(','); }
                        lines.Add(grp + "|" + n + "|L" + L + "|" + m.shader.name + "|" + tex + "|" + tw + "x" + th + "|" + gpu.ToString("F1") + "|" + kw);
                    }
                }
                lines.Sort();
                string dir = !string.IsNullOrEmpty(_pngDir) ? _pngDir : Application.persistentDataPath;
                string cur = dir + "/material-census-current.txt", prev = dir + "/material-census-prev.txt";
                System.IO.File.WriteAllLines(cur, lines.ToArray());
                if (System.IO.File.Exists(prev))
                {
                    var prevSet = new System.Collections.Generic.HashSet<string>(System.IO.File.ReadAllLines(prev));
                    var curSet = new System.Collections.Generic.HashSet<string>(lines);
                    int added = 0, removed = 0, k = 0; var detail = new StringBuilder();
                    foreach (var l in lines) if (!prevSet.Contains(l)) { added++; if (k++ < 8) detail.Append("\n  + ").Append(l); }
                    foreach (var l in prevSet) if (!curSet.Contains(l)) { removed++; if (k++ < 8) detail.Append("\n  - ").Append(l); }
                    int diffs = added + removed;
                    if (diffs > 0) Log("HEALTH DIFF: " + diffs + " entries (" + added + " added, " + removed + " removed)" + detail);
                    else Log("HEALTH CENSUS: no diff vs previous (" + lines.Count + " entries)");
                }
                else Log("HEALTH CENSUS: baseline written (" + lines.Count + " entries)");
                try { System.IO.File.Copy(cur, prev, true); } catch { }
            }
            catch (Exception e) { Log("Census threw: " + e.Message); }
        }

        // Decisive "is the texture content actually on the GPU" probe (this Unity has no Texture.isReadyToDraw):
        // mean>0 => texture has GPU content (so a black result in the eye image is a shader/UV/keyword problem);
        // mean==0 => texture is empty/not uploaded (streaming/async/bundle). -1/-2 = error.
        private RenderTexture _texProbeRt;
        private float TextureGpuMean(Texture t)
        {
            try
            {
                if (t == null) return -1f;
                if (_texProbeRt == null) { _texProbeRt = new RenderTexture(32, 32, 0, RenderTextureFormat.ARGB32); _texProbeRt.Create(); }
                RenderTexture prev = RenderTexture.active;
                Graphics.Blit(t, _texProbeRt);
                RenderTexture.active = _texProbeRt;
                var tmp = new Texture2D(32, 32, TextureFormat.RGBA32, false);
                tmp.ReadPixels(new Rect(0, 0, 32, 32), 0, 0); tmp.Apply();
                var px = tmp.GetPixels32();
                double sum = 0; foreach (var p in px) sum += (p.r + p.g + p.b) / 3.0;
                float mean = (float)(sum / px.Length);
                UnityEngine.Object.Destroy(tmp);
                RenderTexture.active = prev;
                return mean;
            }
            catch (Exception) { return -2f; }
        }

        private void TextureHealthCheck(string tag)
        {
            try
            {
                int n = 0;
                var sb = new StringBuilder("[XRsb] texHealth " + tag + ":");
                foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var mats = r.sharedMaterials;
                    if (mats == null) continue;
                    foreach (var m in mats)
                    {
                        if (m == null || m.shader == null) continue;
                        if (!m.shader.name.Contains("Sekai")) continue;
                        if (n >= 8) break;
                        sb.Append("\n  [").Append(r.GetType().Name).Append(' ').Append(r.name).Append(" mat=").Append(m.name)
                          .Append(" sh=").Append(m.shader.name).Append(" supported=").Append(m.shader.isSupported)
                          .Append(" kw=").Append(m.enabledKeywords != null ? m.enabledKeywords.Length : 0).Append(']');
                        foreach (var pn in m.GetTexturePropertyNames())
                        {
                            var t = m.GetTexture(pn);
                            if (t == null) { sb.Append("\n    ").Append(pn).Append("=NULL"); continue; }
                            sb.Append("\n    ").Append(pn).Append('=').Append(t.name).Append(' ').Append(t.width).Append('x').Append(t.height)
                              .Append(" type=").Append(t.GetType().Name).Append(" gpuAvg=").Append(TextureGpuMean(t).ToString("F1"));
                        }
                        n++;
                    }
                    if (n >= 8) break;
                }
                Log(sb.ToString());
            }
            catch (Exception e) { Log("TextureHealthCheck threw: " + e.Message); }
        }

        private void LogRpGlobals(string tag)
        {            try
            {
                var sb = new StringBuilder("[XRsb] rpGlobals " + tag + ":");
                string[] fl = { "rp_GlobalIntensity", "rp_CharacterRimBrightness", "rp_CharacterRimIntensity", "rp_CharacterSaturation", "rp_CharacterContrast", "rp_CharacterValue", "rp_UseCharacterHsvc", "rp_UseStageHsvc", "rp_GlobalScreenFade" };
                foreach (var f in fl) sb.Append(' ').Append(f).Append('=').Append(Shader.GetGlobalFloat(Shader.PropertyToID(f)).ToString("F3"));
                sb.Append(" rp_DirectionalLightVector=").Append(Shader.GetGlobalVector(Shader.PropertyToID("rp_DirectionalLightVector")).ToString());
                sb.Append(" rp_CharacterRimColor=").Append(Shader.GetGlobalColor(Shader.PropertyToID("rp_CharacterRimColor")).ToString());
                // the arrays the character toon actually samples for ambient light
                string[] arrs = { "rp_CharacterAmbientLightColorArray", "rp_CharacterAmbientLightIntensityArray", "rp_CharacterAmbientLightBrightnessArray" };
                foreach (var a in arrs)
                {
                    var v = Shader.GetGlobalVectorArray(Shader.PropertyToID(a));
                    sb.Append(' ').Append(a).Append("[len=").Append(v != null ? v.Length : 0).Append(v != null && v.Length > 0 ? " [0]=" + v[0].ToString() : "").Append(']');
                }
                // C3f: the toon shader (hidden-character-toon.shader:272-274) actually samples the _Sekai* family,
                // NOT rp_*. Log the REAL ones.
                sb.Append(" | _SekaiAllLightIntensity=").Append(Shader.GetGlobalFloat(Shader.PropertyToID("_SekaiAllLightIntensity")).ToString("F3"));
                var ac = Shader.GetGlobalVectorArray(Shader.PropertyToID("_SekaiCharacterAmbientLightColorArray"));
                sb.Append(" _SekaiCharAmbColor[len=").Append(ac != null ? ac.Length : 0).Append(ac != null && ac.Length > 0 ? " [0]=" + ac[0].ToString() : "").Append(']');
                var ai = Shader.GetGlobalFloatArray(Shader.PropertyToID("_SekaiCharacterAmbientLightIntensityArray"));
                sb.Append(" _SekaiCharAmbInt[len=").Append(ai != null ? ai.Length : 0).Append(ai != null && ai.Length > 0 ? " [0]=" + ai[0].ToString("F3") : "").Append(']');
                Log(sb.ToString());
            }
            catch (Exception e) { Log("LogRpGlobals threw: " + e.Message); }
        }
        private int _forensicStage;
        private void LiveForensics()
        {
            if (!_liveActive || _pngDir == null || _liveT0 < 0f) return;
            float[] marks = { 6f, 12f, 20f };
            if (_forensicStage >= marks.Length) return;
            float el = Time.unscaledTime - _liveT0;
            if (el < marks[_forensicStage]) return;
            int sec = (int)marks[_forensicStage];
            _forensicStage++;
            RenderTexture cb = ResolveSekaiColorRT(_eyeW, _eyeH);
            if (cb != null) { SaveRtPng(cb, "cb_" + sec + "s.png"); Log("C2cc +" + sec + "s _ColorBuffer dumped " + cb.width + "x" + cb.height); }
            else Log("C2cc +" + sec + "s _ColorBuffer NULL");
            int n = 0;
            var sb = new StringBuilder("[XRsb] C2cc +" + sec + "s materials: ");
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                var mats = r.sharedMaterials;
                if (mats == null) continue;
                foreach (var m in mats)
                {
                    if (m == null || m.shader == null) continue;
                    string shn = m.shader.name;
                    if (!shn.Contains("Sekai")) continue;
                    if (n >= 24) break;
                    bool hasMain = m.HasProperty("_MainTex");
                    var tex = hasMain ? m.GetTexture("_MainTex") : null;
                    if (tex == null && m.HasProperty("_BaseMap")) { hasMain = true; tex = m.GetTexture("_BaseMap"); }
                    if (tex == null && m.HasProperty("_BaseColorMap")) { hasMain = true; tex = m.GetTexture("_BaseColorMap"); }
                    sb.Append("[").Append(r.GetType().Name).Append(" ").Append(r.name).Append(" mat=").Append(m.name)
                      .Append(" sh=").Append(shn).Append(" mainTex=").Append(hasMain ? (tex != null ? tex.name : "NULL") : "noProp")
                      .Append(tex != null ? " " + tex.width + "x" + tex.height : "").Append("] ");
                    n++;
                }
                if (n >= 24) break;
            }
            Log(sb.Append("total=").Append(n).ToString());
        }

        private void DumpPair(string prefix, int id)
        {
            try
            {
                Texture2D L = ReadTex(_rtL), R = ReadTex(_rtR);
                if (L == null || R == null) { LogThrottled("dump null L=" + (L != null) + " R=" + (R != null)); return; }
                File.WriteAllBytes(Path.Combine(_pngDir, prefix + "eyeL_" + id.ToString("D3") + ".png"), L.EncodeToPNG());
                File.WriteAllBytes(Path.Combine(_pngDir, prefix + "eyeR_" + id.ToString("D3") + ".png"), R.EncodeToPNG());
                var lp = L.GetPixels32(); var rp = R.GetPixels32();
                float mad = MeanAbsDiff(lp, rp);
                var sbs = new Texture2D(L.width * 2, L.height, TextureFormat.RGBA32, false);
                sbs.SetPixels32(0, 0, L.width, L.height, lp);
                sbs.SetPixels32(L.width, 0, R.width, R.height, rp);
                sbs.Apply(false);
                File.WriteAllBytes(Path.Combine(_pngDir, prefix + "sbs_" + id.ToString("D3") + ".png"), sbs.EncodeToPNG());
                float lavg = 0, ravg = 0;
                for (int i = 0; i < lp.Length; i += 53) { lavg += lp[i].r + lp[i].g + lp[i].b; ravg += rp[i].r + rp[i].g + rp[i].b; }
                int ns = lp.Length / 53 + 1;
                Log("DUMPED " + prefix + "#" + id + " LR_meanAbsDiff=" + mad.ToString("F2") +
                    " Lbright=" + (lavg / ns).ToString("F1") + " Rbright=" + (ravg / ns).ToString("F1"));
                Destroy(L); Destroy(R); Destroy(sbs);
            }
            catch (Exception e) { Err("dump threw: " + e); }
        }

        private Texture2D ReadTex(RenderTexture rt)
        {
            if (rt == null || !rt.IsCreated()) return null;
            RenderTexture prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                tex.Apply(false, false);
                return tex;
            }
            catch (Exception e) { LogThrottled("ReadTex threw: " + e.Message); return null; }
            finally { RenderTexture.active = prev; }
        }

        private static float MeanAbsDiff(Color32[] a, Color32[] b)
        {
            int n = Mathf.Min(a.Length, b.Length); long sum = 0; int cnt = 0;
            for (int i = 0; i < n; i += 37)
            {
                var x = a[i]; var y = b[i];
                sum += Mathf.Abs(x.r - y.r) + Mathf.Abs(x.g - y.g) + Mathf.Abs(x.b - y.b); cnt++;
            }
            return cnt > 0 ? (float)sum / cnt : 0f;
        }

        // =================================================================== misc
        private static ulong MakeXrVersion(int major, int minor, int patch)
            => ((ulong)major << 48) | ((ulong)minor << 40) | (ulong)patch;

        private static long TimeoutInfinite()
            => unchecked((long)0xFFFFFFFFFFFFFFFF); // XR_INFINITE_DURATION (-1)

        // structureType constants not in OpenXR.cs (core enums)
        private const int XR_SYSTEM_GET_INFO_TYPE = 4;
        private const int XR_SYSTEM_PROPERTIES_TYPE = 5;
        private const int XR_FRAME_DISCARDED = 1; // XR_FRAME_DISCARDED? (success-range)

        private void Log(string s) { Debug.Log("[XRsb] " + s); }
        private void LogThrottled(string s) { if (Time.unscaledTime - _lastLog > 0.8f) { _lastLog = Time.unscaledTime; Debug.Log("[XRsb] " + s); } }
        private void Err(string s) { _errCount++; Debug.LogError("[XRsb][ERR#" + _errCount + "] " + s); }

        private void OnDestroy()
        {
            try
            {
                if (_rtL != null) { _rtL.Release(); Destroy(_rtL); }
                if (_rtR != null) { _rtR.Release(); Destroy(_rtR); }
                if (_session != 0 && OpenXR.EndSessionFn != null) OpenXR.EndSessionFn(_session);
            }
            catch (Exception e) { Log("OnDestroy: " + e.Message); }
        }
    }
}
