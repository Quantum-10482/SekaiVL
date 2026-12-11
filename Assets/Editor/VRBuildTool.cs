using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;

// Editor-only build helper. Uses only always-available PlayerSettings/BuildPipeline APIs so it
// compiles even before the XR packages finish importing. The OpenXR provider checkbox and the
// OVRCameraRig / OVRPassthroughLayer / hand-tracking scene wiring are intentionally left to the
// editor (see BUILD.md) because they depend on packages resolved at import time.
public static class VRBuildTool
{
	private const string BootScene = "Assets/Sekai/Scenes/VLBoot.unity";
	private const string CoreScene = "Assets/Sekai/Scenes/Core.unity";

	private const string OutDir = @"D:\QuestBuild\out";
	// B2 = manual per-eye (author ReSekaiVR model, Quest port). B1/B1b proved SekaiRenderer is fundamentally
	// incompatible with Unity XR auto-stereo (features off -> GL still ~1094/20s). So we turn the Unity XR
	// loader OFF entirely (kills auto-render + its GL spam) and let Meta OVRPlugin own the session; the app
	// still launches immersive via the explicit VR manifest category. StereoSubmitProbe renders each eye via
	// a plain single-view camera.Render() (known-safe) and submits with OVRPlugin.EnqueueSubmitLayer.
	private const bool USE_UNITY_XR_LOADER = false;
	private const bool AUTO_START_XR = false;
	private const bool XR_MULTI_PASS = true;
	private const string OutApk = OutDir + @"\SekaiVL-Quest.apk";
	// Chart-free stereo SUBMIT probe build (Task 1 / Plan B isolation). Separate path so the real build is
	// never overwritten and the probe package is unambiguous for adb install.
	private const string OutApkProbe = OutDir + @"\SekaiVL-Quest-probe.apk";
	// B1 (feature-disable) probe: tests whether the Sekai RendererFeatures are the XR GL_INVALID_OPERATION
	// source. Sekai custom passes short-circuit on PlatformAutoDetect.isXRMobile; StereoSubmitProbe is off.
	// Dashboard boots through SekaiRenderer under Unity XR auto-stereo -> logcat GL count + visibility = verdict.
	private const string OutApkB1 = OutDir + @"\SekaiVL-Quest-B1.apk";
	// B1b = B1 + per-pass execution logging in ScriptableRenderer.ExecuteBlock (XR-gated) to attribute the
	// residual GL_INVALID_OPERATION to the exact pass class that runs right before the first error.
	private const string OutApkB1b = OutDir + @"\SekaiVL-Quest-B1b.apk";
	// B2 = manual per-eye via Meta OVRPlugin (libOVRPlugin.so packaged by hand; Unity XR loader OFF so
	// OVRManager/OVRPlugin owns the session). StereoSubmitProbe renders each eye single-view + EnqueueSubmitLayer.
	private const string OutApkB2 = OutDir + @"\SekaiVL-Quest-B2.apk";
	// C1 = raw-OpenXR manual per-eye driver (ported from D:\XRSandbox) validated INSIDE the full fork.
	// Synthetic parallax content first (loop-in-fork proof); live-camera wiring is C2 (needs a cached chart).
	private const string OutApkC1 = OutDir + @"\SekaiVL-Quest-C1.apk";
	// C1b = C1 + the LateUpdate-driven render-thread entry (OnPostRender was unreliable in the full URP fork,
	// so InitSession never ran => silent stall). Distinct name so the watchdog can tell the fixed fork build
	// apart from the sandbox app and the earlier C1.
	private const string OutApkC1b = OutDir + @"\SekaiVL-Quest-C1b.apk";
	// C1c = C1b + eye cameras pointed at the STOCK UniversalRenderer (fork default = SceneSekaiRenderer, whose
	// custom passes don't draw the synthetic cubes => eye RT was constant bg => MAD 0). Isolates the loop; live
	// rendering via SekaiRenderer is C2.
	private const string OutApkC1c = OutDir + @"\SekaiVL-Quest-C1c.apk";
	// C1d = C1c + MANUAL per-eye camera.Render() (eye cams enabled=false + forceIntoRenderTexture=true; the fork's
	// URP does not auto-render runtime-added cameras, so C1c's eye RTs stayed static bg => MAD 0).
	private const string OutApkC1d = OutDir + @"\SekaiVL-Quest-C1d.apk";
	// C1e = C1d + RT-pixel probes (hasPose/eyeRenderCalls/view poses/eye-RT nonBgPx+avgRGB, unconditional + post-render).
	// Logging only - separates "manual Render never ran" from "ran but RT not written" from "written but culled empty".
	private const string OutApkC1e = OutDir + @"\SekaiVL-Quest-C1e.apk";
	// C1f = C1e + guaranteed dead-center bright marker (shared world point on the eye avg ray, repositioned per
	// frame) + pure-black eye clear. Separates "frustum/pose miss" (marker appears, MAD>0) from "manual Render draws
	// no geometry at all" (still black) -> latter means switch to camera Stack / RenderSingleCamera in C1g.
	private const string OutApkC1f = OutDir + @"\SekaiVL-Quest-C1f.apk";
	// C1g = C1f but eye cams enabled=true (URP auto-render) instead of manual camera.Render(). C1f proved manual
	// Render only clears (no geometry) on GLES; C1c's auto-render "failure" was untested with a centered marker
	// (likely just frustum-miss due to the ~30deg head pitch). This isolates auto vs manual rendering.
	private const string OutApkC1g = OutDir + @"\SekaiVL-Quest-C1g.apk";
	// C1h = C1g but eye cams target the CLEAN "ForwardRenderer" (zero features). C1g used "first UniversalRendererData"
	// which matched the OverdrawRenderer (index 3) -> drew nothing -> black RT. Also logs every renderer (name/type/
	// feature count) once. Key new fact: sandbox was Built-in RP, fork is URP, so the offscreen-camera path differs.
	private const string OutApkC1h = OutDir + @"\SekaiVL-Quest-C1h.apk";
	// Temporary 2D download build: no VR category (plain LAUNCHER 2D window where the OnGUI dashboard is
	// clickable + can fetch), driver disabled via SEKAI_2D define. Same package+debug-signature so `install -r`
	// keeps the existing bundle cache; user enters the live once to pull missing entrance bundles, then we
	// rebuild the VR (C2) package. Restores the VR AndroidManifest afterwards so the repo/VR builds stay intact.
	private const string OutApk2D = OutDir + @"\SekaiVL-Quest-2DDownload.apk";
	// C2 = VR build that auto-enters vl 531 (SEKAI_C2 define -> default id 531) and renders the live scene
	// per-eye via SekaiRendererLive. The key variable this validates: SekaiRendererLive single-view per-eye
	// must NOT GL-spam (it did under Unity XR multiview; raw OpenXR is single-view). Runtime also surfaces any
	// still-missing bundle by name.
	private const string OutApkC2 = OutDir + @"\SekaiVL-Quest-C2.apk";
	// C2b = C2 but auto-enter vl 498 (the actually-played one; 531 doesn't exist in master) + auto-enter BACKOFF
	// (3 attempts / 8s apart) to stop the per-frame Setup retry that spiked GL_INVALID in the synthetic stage.
	private const string OutApkC2b = OutDir + @"\SekaiVL-Quest-C2b.apk";
	// C2c = C2b but live eye-cams render with the CLEAN ForwardRenderer (SekaiRendererLive spammed GL_INVALID 3133
	// single-view on GLES). Forward => live renders (characters/stage/anim/audio/stereo/headtrack) minus Sekai fx.
	// Pref SEKAI_LIVESEKAI=1 can retry SekaiRendererLive for a later fidelity bisection.
	private const string OutApkC2c = OutDir + @"\SekaiVL-Quest-C2c.apk";
	// C2d = C2c + live-detect makes eye cams render BLANK (cullingMask 0). GL spam in C2c starts at RequestScene(Core),
	// BEFORE the idx switch -> suspect the live CONTENT's Sekai materials (or app's own Sekai cameras). C2d isolates:
	// if GL stops when my eye cams render nothing -> live Sekai shaders are the GLES wall; if it persists -> app cameras.
	private const string OutApkC2d = OutDir + @"\SekaiVL-Quest-C2d.apk";
	// C2e = execution-order fix (driver LateUpdate runs LAST, 30000, so our per-frame camera disable lands after the
	// app re-enables its Sekai cams) + normal live render via ForwardRenderer. Tests whether the C2d GL spam was
	// the app re-enabling its live SekaiRenderer camera after we disabled it (ordering) -> should drop GL to ~0.
	private const string OutApkC2e = OutDir + @"\SekaiVL-Quest-C2e.apk";
	// C2f = C2e order fix + HARD disable (enabled=false AND gameObject.SetActive(false)) of every non-eye scene
	// camera + one-time CORE camera dump. Still BLANK (SEKAI_C2D). Target: GL rate -> 0 after RequestScene(Core),
	// proving we found+suppressed the offending app render chain.
	private const string OutApkC2f = OutDir + @"\SekaiVL-Quest-C2f.apk";
	// C2g = C2f + (b) log every newly-spawned scene camera + (c) SEKAI_C2G also disables our own eye cams after live.
	// Decisive: if GL stays ~72/s even with ALL cameras (incl eye) off -> source is Core background GL (live system
	// SekaiBuffer/MRT via CommandBuffer/Blit, not a camera). If GL->0 -> it was our eye render chain.
	private const string OutApkC2g = OutDir + @"\SekaiVL-Quest-C2g.apk";
	// C2h = the make-or-break render build: eye cams UNBLANK -> render real live content via ForwardRenderer(idx6),
	// PLUS the C2e/C2f/C2g fixes (execution order 30000 + hard SetActive(false) of every non-eye scene camera incl
	// the app's CenterEyeAnchor/SekaiRendererLive, + DontDestroyOnLoad eye cams), + auto-enter 498. If GL=0 and the
	// live scene shows (minus Sekai fx) -> forward path works & app's own SekaiLive camera was the spammer.
	private const string OutApkC2h = OutDir + @"\SekaiVL-Quest-C2h.apk";
	// C2i = C2h (forward live render + hard-disable anchors + DontDestroy + auto-enter 498) + live census logging
	// (active SkinnedMeshRenderers / in-eye-cullingMask / renderers / audioPlaying). Diagnoses "scene empty due to
	// stage/0015" vs "characters not in cullingMask" vs "no audio" WITHOUT needing the user's eyes.
	private const string OutApkC2i = OutDir + @"\SekaiVL-Quest-C2i.apk";
	// C2j = C2i + auto-enter now runs the FULL dashboard pipeline (pre-download -> FinalizeAfterPreDownload ->
	// download GetDownloadAssetBundleNameList() incl live_pv/model/stage/0015 -> ReSekaiBundlePatcher.PrepareAsync)
	// before RequestScene(Core). Fixes the "live scene never builds / renderersActive=0" (only pre-download ran).
	private const string OutApkC2j = OutDir + @"\SekaiVL-Quest-C2j.apk";
	// C2k = C2j + eye cams use the LIVE CAMERA transform as the viewpoint base (+XR IPD) instead of XR world origin
	// (live stage/characters are authored around the live cam, so origin-based eye cams saw only synthetic cubes),
	// + hide all synthetic cubes on live + log first-character bounds vs eye pos. Decides ①/③(viewpoint) vs ②(shader).
	private const string OutApkC2k = OutDir + @"\SekaiVL-Quest-C2k.apk";
	// C2l = C2k + live-phase eye dumps (sb_live_*.png every 10s post-LIVE) + CENSUS prints each skinned renderer's
	// name+bounds.center+size (fixes the firstChar=none vs skinnedActive=7 mismatch). Answers "what does live look
	// like" with images + character world positions.
	private const string OutApkC2l = OutDir + @"\SekaiVL-Quest-C2l.apk";
	// C2n = C2l + B' shader fallback: swap Sekai/Live/* materials to URP Unlit (light-independent, keeps albedo
	// texture) and hide Sekai Shadow cards, so characters/stage show in colour instead of black under ForwardRenderer.
	private const string OutApkC2n = OutDir + @"\SekaiVL-Quest-C2n.apk";
	// C2o (A route) = fix C2k head-lock (compose liveCam anchor * XR head pose, don't drop head rotation) +
	// eye cams use SekaiRendererLive (idx5, all features) with app anchors hard-disabled (never-tested combo; the
	// old 72/s was likely the app's own anchor cameras) + B' shader fallback OFF (real Sekai shaders). Target:
	// characters with outline/color AND GL=0 AND free 6DoF.
	private const string OutApkC2o = OutDir + @"\SekaiVL-Quest-C2o.apk";
	// C2p = C2o (SekaiRendererLive idx5 + app anchors hard-off) + FREEZE the base pose at live entry (was following
	// liveCam every frame -> director cam drags the world -> motion sickness). Now world = frozenBase ∘ XR head:
	// stage world-locked, user walks/turns/leans freely. Supersedes C2o for testing (same idx5 GL question + correct base).
	private const string OutApkC2p = OutDir + @"\SekaiVL-Quest-C2p.apk";
	// C2q (A route real fix): drive the LIVE camera itself per-eye (enabled=false + targetTexture=eyeRT +
	// frozenBase∘XR pose + Render()) — desktop ReSekaiVR pattern — because SekaiRenderer ignores a foreign camera's
	// targetTexture (C2o/C2p separate eye cams rendered black). liveCam already uses SekaiRendererLive + has all
	// live bindings, so it should render full-fidelity into the eye RTs. liveCam GO kept active (only .enabled off).
	private const string OutApkC2q = OutDir + @"\SekaiVL-Quest-C2q.apk";
	// C2r (A route): SekaiRenderer never writes camera.targetTexture under GLES manual per-eye render (C2q black).
	// So expose its composed final color RT (SekaiRenderer.LastColorAttachmentStatic) and, after liveCam.Render(),
	// GLES-blit that RT into each eye RT. Full Sekai fidelity into stereo without multiview. + frozen base.
	private const string OutApkC2r = OutDir + @"\SekaiVL-Quest-C2r.apk";
	// C2s = C2r fix: C2r blit worked frame1 (real live image, MAD 40.95) then black — the exposed attachment was the
	// PRE-swap handle. Now SekaiRenderer.SwapColorBuffer also sets LastColorAttachmentStatic to the POST-swap back
	// buffer every frame (the actual composed image) + per-frame blitSrc nameID/size/null log to confirm freshness.
	private const string OutApkC2s = OutDir + @"\SekaiVL-Quest-C2s.apk";
	// C2t (A route, consolidated): C2s showed TWO render paths racing (my eye cams idx5 auto-render + liveCam manual)
	// sharing one SekaiRenderer back buffer -> blit got overwritten/black. C2t uses ONLY our eye cams (idx5):
	// enabled=false, manual Render() per eye, then immediately blit SekaiRenderer.LastColorAttachmentStatic -> that
	// eye RT (sequential L->blit->R->blit), + ReadPixels the eye RT once to verify the copy landed (verify_eyeRT.png).
	private const string OutApkC2t = OutDir + @"\SekaiVL-Quest-C2t.apk";
	// C2u (evidence only): C2t showed "first-frame定律" (frame1 content, frame2+ black) + verify_eyeRT never saved
	// (= srcTex null from frame 2). C2u logs LastColor handleNull/srcId/srcSize per frame (first 10) + dual readback
	// verify_src.png (source before blit) & verify_dst.png (eye RT after blit) to pin: source-empty vs blit-noop.
	private const string OutApkC2u = OutDir + @"\SekaiVL-Quest-C2u.apk";
	// C2v (A route real fix): C2u found "temporary render texture _ColorBuffer not found while executing" from frame 2
	// = SekaiBuffer.Setup clears the RTs BEFORE SekaiDrawObjectsPass.Execute allocates them, and ReleaseMRT frees them
	// each frame -> manual path loses them after frame1. Fix: call SekaiBuffer.AllocSekaiBufferHandles() at the top of
	// SekaiRenderer.Setup (before the clear) so the physical RTs always exist. If this works -> full Sekai live renders.
	private const string OutApkC2v = OutDir + @"\SekaiVL-Quest-C2v.apk";
	// C2w = C2v + resolve the composed color RT BY NAME each frame (_ColorBuffer, now allocated every frame post-C2v)
	// instead of relying on the static (which goes stale on manual frames) + unconditional C2w call= log. Fixes the
	// "frame1 color, frame2+ null src -> black" so every eye frame blits the live composed image.
	private const string OutApkC2w = OutDir + @"\SekaiVL-Quest-C2w.apk";
	// C2x = C2w + fix the verify gating (was call==0 which never hits in live): verify on the FIRST 3 LIVE calls
	// (_liveCalls) -> verify_src_NN.png (source before blit) + verify_dst_NN.png (eye RT after blit); enumerate ALL
	// _ColorBuffer* RTs (front/back pages) once. Pins whether the source is empty at blit time vs blit not writing.
	private const string OutApkC2x = OutDir + @"\SekaiVL-Quest-C2x.apk";
	// C2y = C2x + (a) skip SekaiBuffer.ReleaseMRT while the raw-OpenXR manual driver is in live (ManualNoRelease),
	// (b) per-frame srcTex.IsCreated() + native-id + SekaiRenderer.SetupCount + live-instance-id log, verify_src
	// widened to first 6 live calls. Pins whether the _ColorBuffer is freed/recreated between frames (the "frame-3
	// empty" symptom) vs Sekai genuinely not drawing.
	private const string OutApkC2y = OutDir + @"\SekaiVL-Quest-C2y.apk";
	// C2z = C2y (ManualNoRelease kept) + per-frame draw-pass/culling forensic for first 8 live calls:
	// eye cam pose+cullingMask, SkinnedMeshRenderer active/in-mask census + nearest char, SekaiDrawObjectsPass
	// ExecCount/LastCamName/LastLayerMask. Pins the "frame1 colored, frame2+ black" cause (pass stopped vs culled vs gone).
	private const string OutApkC2z = OutDir + @"\SekaiVL-Quest-C2z.apk";
	// C2aa = C2z + verify window -> 14 live calls, and at char-active frames (9-12) ALSO dump _BrightnessBuffer
	// (verify_bright_NN) + camera activeColorAttachment (verify_camcol_NN) to find which RT holds the colored
	// composite (C2z proved: draw pass executes for eye cams + chars active from call7 + masks include L24, yet
	// _ColorBuffer blit is black -> composite lives elsewhere or is cleared).
	private const string OutApkC2aa = OutDir + @"\SekaiVL-Quest-C2aa.apk";
	// C2bb = C2aa + at liveCall==11 dump EVERY created RenderTexture (index+name) — decisive census of which RT
	// (camera color A/B, ReSekaiDisplay, player.RenderTexture, ...) holds the full Sekai picture, since C2aa showed
	// _ColorBuffer/_BrightnessBuffer/_CameraColorAttachmentA ALL black at char-active frames.
	private const string OutApkC2bb = OutDir + @"\SekaiVL-Quest-C2bb.apk";
	// C2cc = C2bb + time-based forensics: at +6s/+12s/+20s after live entry dump the TRUE source _ColorBuffer
	// (cb_<sec>s.png; eye-RT dumps can be black due to main-thread blit) + a material/texture census of active
	// Sekai renderers (shader name, _MainTex bound?, texture size). Tests "bg+triangle effects but no textured
	// characters" (user saw bg+effects on device) = texture sampling / material binding in Sekai shaders.
	private const string OutApkC2cc = OutDir + @"\SekaiVL-Quest-C2cc.apk";
	// C2dd = C2cc + SEKAI_CLONECAM: eye cams become CLONES of the app liveCam GameObject (full component set:
	// UniversalAdditionalCameraData/post/volume/Sekai camera scripts). Tests whether character Toon-v3 renders black
	// on bare eye cams because it needs the app camera's per-camera Sekai state (stage shaders don't need it).
	private const string OutApkC2dd = OutDir + @"\SekaiVL-Quest-C2dd.apk";
	// C3a = AUTHORITATIVE ReSekaiVR.RenderEyes replica: drive the APP's own main camera (liveCam) per eye
	// (targetTexture + Frustum(eye fov) + frozenBase∘eye pose + Render()), NOT bare eye cams. The app camera carries
	// the per-camera Sekai state character Toon-v3 needs (bare cams rendered chars as black silhouettes).
	// Submit layer unchanged (raw OpenXR swapchain blit from _rtL/_rtR).
	private const string OutApkC3a = OutDir + @"\SekaiVL-Quest-C3a.apk";
	// C3b = C3a + eval fixes: (1) hard-disable now only turns off camera.enabled (NO GameObject.SetActive(false) —
	// deactivating app GOs stops the MonoBehaviours that write the per-frame global light quantity -> black toon);
	// (2) eye render + submit moved to WaitForEndOfFrame (ReSekaiVR timing); (3) probe1 reference frame (app camera
	// auto-render 3 frames at +15s, end-of-frame readback -> probe1_appcam_N.png) to tell state-broken vs eye-path.
	private const string OutApkC3b = OutDir + @"\SekaiVL-Quest-C3b.apk";
	// C3c = C3b + (1) probe1 fixed: app camera target is null (renders to screen) -> force it into _rtL for 3 frames
	// and read the app's OWN render back at end-of-frame; (2) end-of-frame (reliable) eye RT samples at +12/+20s
	// (eyeL/R_eof_Ns.png) so character textures can be self-verified WITHOUT the headset; (3) rp_* global light
	// values logged (rp_GlobalIntensity / CharacterAmbient* / DirectionalLightVector / Rim*) — "ambient light but no
	// character texture" looks like the global light quantity is partially set; (4) per-5s camera+renderer census to
	// find which camera/renderer the MC ("cm") phase uses (user: cm phase is all black, a separate chain).
	private const string OutApkC3c = OutDir + @"\SekaiVL-Quest-C3c.apk";
	// C3d = C3c with EOF samples at +12/30/50/75s (to catch a SONG phase, since +12/+20s was likely the lights-off
	// MC/intro) + logging the rp_CharacterAmbientLight* arrays the character toon actually samples.
	private const string OutApkC3d = OutDir + @"\SekaiVL-Quest-C3d.apk";
	// C3e = C3d + TextureHealthCheck: per Sekai material log shader.isSupported + keyword count + every texture slot
	// (name/wxh/format/isReadyToDraw) at +12/30/50/75s. User correction: NO texture has EVER appeared (stage included;
	// "C2n stage textured" was a solid-color misjudgment) -> decide "texture never reached GPU (isReadyToDraw=False)"
	// vs "shader doesn't sample it (True but no image)".
	private const string OutApkC3e = OutDir + @"\SekaiVL-Quest-C3e.apk";
	// C3h = C3g (manual character-ambient arrays; SekaiCharacterAmbientLight components total=0 so the arrays were
	// never populated) + SEKAI_INPUT thumbstick locomotion: OpenXR action set (Oculus touch profile), left stick =
	// smooth translate on the frozen base, right stick X = 30-deg snap turn, left Menu registered (unused). Separate
	// define so input on/off is distinguishable in logs.
	private const string OutApkC3h = OutDir + @"\SekaiVL-Quest-C3h.apk";
	// C3i = C3h (thumbstick, SEKAI_INPUT) + EnsureLightRig (recreate StageManager's missing light rig: directional +
	// ambient + 6 character-ambient + 6 rim + spot, so the toon's _Sekai* light globals get populated -> characters
	// lit) + FixFraming (move frozen base to 3m in front of the first character, eye height). Wear-test 3 things:
	// thumbstick feel / character brightness / framing.
	private const string OutApkC3i = OutDir + @"\SekaiVL-Quest-C3i.apk";
	// C3j = C3i binding fix: C3i wear-test showed xrSyncActions/xrGetActionState both return 0 but sticks isActive=0
	// (reads stay 0) -> bindings not applied. Fix: (1) re-add xrGetCurrentInteractionProfile to log the ACTUAL profile;
	// (2) sync with an EXPLICIT active action set (count=1) instead of count=0 "sync all"; (3) FixFraming skips stage
	// models and picks a CHARACTER (C3i picked stage_model_N_01).
	private const string OutApkC3j = OutDir + @"\SekaiVL-Quest-C3j.apk";
	// C3l = C3j + right-stick Y = vertical ascend/descend (world up, clamp 0.3-6m, independent of X snap turn) +
	// FixFraming prefers Body/Face and skips accessories (C3j picked "Acc" at 8.8m). C3k session recovery kept.
	private const string OutApkC3l = OutDir + @"\SekaiVL-Quest-C3l.apk";
	private const string OutPcExe = OutDir + @"\SekaiVL-PC\SekaiVL.exe";

	[MenuItem("SekaiVR/Configure Android Player")]
	public static void ConfigureAndroidPlayer()
	{
		EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);

		// Assign the OpenXR loader to the Android build target (XR Plug-in Management). Without this the
		// built APK has NO XR runtime native libs and hangs on the Meta VR-launch animation.
		EnableOpenXRAndroid();

		// C6d: align with upstream v2.4.3 (Gamma). The old "Linear required" note belonged to the Unity-XR era;
		// the raw OpenXR loader (renamed Khronos loader) does not need it, and upstream's shaders/post are authored
		// for Gamma. NOTE: this call silently rewrote ProjectSettings on every build, which is why earlier Gamma
		// edits never stuck — keep this the single source of truth.
		PlayerSettings.colorSpace = ColorSpace.Gamma;

		// Use Unity's BUNDLED Android toolchain on D (has build-tools 34 / platform 33-35 / NDK / OpenJDK),
		// NOT the external C:\Users\MrQua\AppData\Local\Android\Sdk — C: is nearly full and the external
		// SDK may lack the needed build-tools.
		const string apx = @"D:/UnityCN/2022.3.62f3c1/Editor/Data/PlaybackEngines/AndroidPlayer";
		AndroidExternalToolsSettings.sdkRootPath = apx + "/SDK";
		AndroidExternalToolsSettings.ndkRootPath = apx + "/NDK";
		AndroidExternalToolsSettings.jdkRootPath = apx + "/OpenJDK";

		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
		PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
		// Quest 3 runs Android 10+ (API 29).
		PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
		PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel33;
		// Legacy Input Manager (default handler) is all our code uses; not forcing new Input System here.
		// The custom Sekai shaders are GLES3-authored (renderloop.shader header; upstream ReSekaiVR notes
		// "shaders run only on OpenGL"). Force OpenGLES3 so the shaders compile on Quest, not Vulkan.
		PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new UnityEngine.Rendering.GraphicsDeviceType[]
		{
			UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3
		});

		PlayerSettings.companyName = "SekaiVL-VR";
		PlayerSettings.productName = "SekaiVL"; // MUST be a ReSekaiApp whitelist value (else ReSekaiApp.Current throws every OnGUI frame -> black dashboard)

		AssetDatabase.SaveAssets();
		Debug.Log("[SekaiVR] Android player configured: IL2CPP / arm64 / API29-33 / input=both.");
	}

	private static void EnableOpenXRAndroid()
	{
		try
		{
			var perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(
				"Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
			if (perTarget == null) { Debug.LogWarning("[SekaiVR] XRGeneralSettingsPerBuildTarget asset not found"); return; }
			if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
			{
				perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
			}
			var mgr = perTarget.ManagerSettingsForBuildTarget(BuildTargetGroup.Android);

			if (USE_UNITY_XR_LOADER)
			{
				bool assigned = XRPackageMetadataStore.AssignLoader(mgr, "Unity.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Android);
				Debug.Log("[SekaiVR] OpenXR loader assigned=" + assigned);
			}
			else
			{
				// B2 manual-per-eye path: NO Unity XR loader -> Unity never auto-renders/owns the XR session
				// (kills SekaiRenderer-under-XR GL spam). Immersive launch still happens because our explicit
				// Assets/Plugins/Android/AndroidManifest.xml declares com.oculus.intent.category.VR + vr_only.
				// Meta OVRPlugin (libOVRPlugin.so packaged manually) owns the session via OVRManager.
				// XRPackageMetadataStore has no UnassignLoader in XR Management 4.4.1 -> clear m_Loaders directly.
				var lf = typeof(UnityEngine.XR.Management.XRManagerSettings).GetField("m_Loaders",
					System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
				System.Collections.IList loaders = lf != null ? lf.GetValue(mgr) as System.Collections.IList : null;
				if (loaders != null) { loaders.Clear(); UnityEditor.EditorUtility.SetDirty(mgr); }
				mgr.TrySetLoaders(new System.Collections.Generic.List<UnityEngine.XR.Management.XRLoader>());
				Debug.Log("[SekaiVR] Unity XR loaders cleared (B2 manual-per-eye, OVRPlugin session); m_Loaders reflected=" + (loaders != null));
			}

			// Auto-start XR at boot (immersive) for the Multi Pass probe.
			var genSettings = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
			if (genSettings != null)
			{
				genSettings.InitManagerOnStart = AUTO_START_XR;
			}

			// Multi Pass render path (probe): two single-view eye renders, not multiview.
			if (XR_MULTI_PASS)
			{
				PlayerSettings.stereoRenderingPath = StereoRenderingPath.MultiPass;
			}
			else
			{
				PlayerSettings.stereoRenderingPath = StereoRenderingPath.SinglePass;
			}

			AssetDatabase.SaveAssets();
			Debug.Log("[SekaiVR] InitManagerOnStart=false (2D boot), USE_UNITY_XR_LOADER=" + USE_UNITY_XR_LOADER);

			if (USE_UNITY_XR_LOADER) EnableMetaXRFeatureSet();
		}
		catch (System.Exception e)
		{
			Debug.LogError("[SekaiVR] EnableOpenXRAndroid failed: " + e.Message);
		}
	}

	// Enable Meta's OpenXR feature set so OVRGradleGeneration packages Plugins/AndroidOpenXR/OVRPlugin.aar
	// (needed for OVRPassthroughLayer). MetaXRFeatureEnabler only does this on an editor update tick, which
	// batchmode may not fire -> we do it explicitly via reflection (decoupled from Meta editor asm).
	private static void EnableMetaXRFeatureSet()
	{
		try
		{
			System.Type mgrType = FindEditorType("OpenXRFeatureSetManager");
			System.Type metaSetType = FindEditorType("MetaXRFeatureSet");
			if (mgrType == null || metaSetType == null)
			{
				Debug.LogWarning("[SekaiVR] MetaXRFeatureSet / OpenXRFeatureSetManager type not found (Core SDK present?)");
				return;
			}
			string featureSetId = metaSetType.GetField("featureSetId", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) as string;
			if (string.IsNullOrEmpty(featureSetId)) { Debug.LogWarning("[SekaiVR] MetaXRFeatureSet.featureSetId empty"); return; }

			var getMethod = mgrType.GetMethod("GetFeatureSetWithId");
			var setMethod = mgrType.GetMethod("SetFeaturesFromEnabledFeatureSets");
			foreach (var group in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
			{
				object fs = getMethod.Invoke(null, new object[] { group, featureSetId });
				if (fs == null) continue;
				var enabledProp = fs.GetType().GetProperty("isEnabled");
				if (enabledProp != null && !(bool)enabledProp.GetValue(fs))
				{
					enabledProp.SetValue(fs, true);
					Debug.Log("[SekaiVR] MetaXRFeatureSet enabled for " + group);
				}
			}
			if (setMethod != null)
			{
				setMethod.Invoke(null, new object[] { BuildTargetGroup.Android });
				setMethod.Invoke(null, new object[] { BuildTargetGroup.Standalone });
			}
			AssetDatabase.SaveAssets();
		}
		catch (System.Exception e)
		{
			Debug.LogWarning("[SekaiVR] EnableMetaXRFeatureSet: " + e.Message);
		}
	}

	private static System.Type FindEditorType(string simpleName)
	{
		foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
		{
			System.Type[] types;
			try { types = asm.GetTypes(); } catch { continue; }
			foreach (var t in types)
			{
				if (t.Name == simpleName) return t;
			}
		}
		return null;
	}

	[MenuItem("SekaiVR/Configure Windows Player")]
	public static void ConfigureWindowsPlayer()
	{
		// Mono is fine for the PC build and compiles faster than IL2CPP.
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
		PlayerSettings.SetArchitecture(BuildTargetGroup.Standalone, 1); // x86_64
		PlayerSettings.companyName = "SekaiVL-VR";
		PlayerSettings.productName = "SekaiVL"; // whitelist value; display/package name can differ but productName must match ReSekaiApp
		AssetDatabase.SaveAssets();
		Debug.Log("[SekaiVR] Windows player configured: Mono / x86_64 / input=both.");
	}

	[MenuItem("SekaiVR/Register Build Scenes")]
	public static void RegisterScenes()
	{
		EditorBuildSettings.scenes = new[]
		{
			new EditorBuildSettingsScene(BootScene, true),
			new EditorBuildSettingsScene(CoreScene, true),
		};
		Debug.Log("[SekaiVR] Build scenes registered: VLBoot, Core.");
	}

	[MenuItem("SekaiVR/Build Quest APK (Android)")]
	public static void BuildAndroid()
	{
		BuildAndroidCore(OutApk);
	}

	[MenuItem("SekaiVR/Build Quest PROBE APK (chart-free stereo submit)")]
	public static void BuildAndroidProbe()
	{
		// Only the stereo-submit probe; the probe is on-by-default via PlayerPrefs SEKAI_PROBE_STEREO.
		PlayerPrefs.SetInt("SEKAI_PROBE_STEREO", 1);
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkProbe);
	}

	[MenuItem("SekaiVR/Build Quest B1 APK (Sekai features off under XR)")]
	public static void BuildAndroidB1()
	{
		// Probe must be OFF for B1 (we want Unity XR to render the dashboard via SekaiRenderer, features disabled).
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkB1);
	}

	[MenuItem("SekaiVR/Build Quest B1b APK (B1 + per-pass exec log)")]
	public static void BuildAndroidB1b()
	{
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkB1b);
	}

	[MenuItem("SekaiVR/Build Quest B2 APK (manual per-eye via OVRPlugin)")]
	public static void BuildAndroidB2()
	{
		// Probe must be ON for B2 (it is the manual per-eye renderer/submitter against the OVRPlugin session).
		PlayerPrefs.SetInt("SEKAI_PROBE_STEREO", 1);
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkB2);
	}

	[MenuItem("SekaiVR/Build Quest C2 APK (auto-enter live 531 + SekaiRendererLive per-eye)")]
	public static void BuildAndroidC2()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d);
			// driver on, OVRPlugin paths off, auto-enter default 531 (SEKAI_C2)
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2 build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2 build done; defines restored (manual git-checkout ProjectSettings to be safe).");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2b APK (auto-enter live 498 + backoff)")]
	public static void BuildAndroidC2b()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d);
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2b);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2b build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2b build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2c APK (live via ForwardRenderer)")]
	public static void BuildAndroidC2c()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d);
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2c);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2c build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2c build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2d APK (live-detect blank render diagnostic)")]
	public static void BuildAndroidC2d()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_C2D"
				: (originalDefines.Contains("SEKAI_C2D") ? originalDefines : originalDefines + ";SEKAI_C2;SEKAI_C2D");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d);
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2d);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2d build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2d build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2e APK (late execution order + live forward render)")]
	public static void BuildAndroidC2e()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d);
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2e);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2e build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2e build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2f APK (hard SetActive disable + cam dump)")]
	public static void BuildAndroidC2f()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_C2D"
				: (originalDefines.Contains("SEKAI_C2D") ? originalDefines : originalDefines + ";SEKAI_C2;SEKAI_C2D");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d);
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2f);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2f build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2f build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2g APK (kill eye cams too + per-spawn cam log)")]
	public static void BuildAndroidC2g()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_C2D;SEKAI_C2G"
				: (originalDefines.Contains("SEKAI_C2G") ? originalDefines : originalDefines + ";SEKAI_C2;SEKAI_C2D;SEKAI_C2G");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d);
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2g);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2g build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2g build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2h APK (unblank: render live via forward + hard-disable app cams)")]
	public static void BuildAndroidC2h()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			// SEKAI_C2 only: auto-enter 498, forward live render, NOT blank, do NOT kill eye cams.
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");   // forward, not SekaiRendererLive
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2h);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2h build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2h build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2x APK (live-first-3 dual readback + enumerate ColorBuffer pages)")]
	public static void BuildAndroidC2x()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2x);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2x build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2x build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2y APK (skip ReleaseMRT + IsCreated/native-id forensic)")]
	public static void BuildAndroidC2y()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2y);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2y build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2y build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2z APK (frame-black forensic: draw-pass ExecCount + eye cull census)")]
	public static void BuildAndroidC2z()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2z);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2z build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2z build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2aa APK (RT census: bright + camColor at char-active frames)")]
	public static void BuildAndroidC2aa()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2aa);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2aa build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2aa build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2bb APK (full RenderTexture census at one frame)")]
	public static void BuildAndroidC2bb()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2bb);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2bb build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2bb build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2cc APK (time-based ColorBuffer + material/texture census)")]
	public static void BuildAndroidC2cc()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2cc);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2cc build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2cc build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2dd APK (eye cams cloned from app liveCam)")]
	public static void BuildAndroidC2dd()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_CLONECAM"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_CLONECAM")) d += ";SEKAI_CLONECAM";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2dd);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2dd build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2dd build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3a APK (drive APP main camera per-eye, ReSekaiVR replica)")]
	public static void BuildAndroidC3a()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3a);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3a build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3a build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3b APK (appCam + end-of-frame + enabled-only disable + probe1)")]
	public static void BuildAndroidC3b()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3b);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3b build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3b build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3c APK (EOF eye samples + rp_ globals + cam census + probe1 fix)")]
	public static void BuildAndroidC3c()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3c);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3c build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3c build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3d APK (song-phase EOF samples + CharacterAmbient arrays)")]
	public static void BuildAndroidC3d()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3d);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3d build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3d build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3e APK (texture health: isReadyToDraw + shader supported + slots)")]
	public static void BuildAndroidC3e()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3e);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3e build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3e build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3h APK (thumbstick locomotion + manual char ambient)")]
	public static void BuildAndroidC3h()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM;SEKAI_INPUT"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			if (!d.Contains("SEKAI_INPUT")) d += ";SEKAI_INPUT";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3h);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3h build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3h build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3i APK (thumbstick + light rig + framing)")]
	public static void BuildAndroidC3i()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM;SEKAI_INPUT"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			if (!d.Contains("SEKAI_INPUT")) d += ";SEKAI_INPUT";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3i);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3i build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3i build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3j APK (binding fix: profile query + explicit active set + char framing)")]
	public static void BuildAndroidC3j()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM;SEKAI_INPUT"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			if (!d.Contains("SEKAI_INPUT")) d += ";SEKAI_INPUT";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3j);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3j build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3j build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C3l APK (right stick Y vertical + framing Body/Face)")]
	public static void BuildAndroidC3l()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2;SEKAI_APPCAM;SEKAI_INPUT"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			if (!d.Contains("SEKAI_APPCAM")) d += ";SEKAI_APPCAM";
			if (!d.Contains("SEKAI_INPUT")) d += ";SEKAI_INPUT";
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "")
			     .Replace("SEKAI_CLONECAM;", "").Replace(";SEKAI_CLONECAM", "").Replace("SEKAI_CLONECAM", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_LIVEBLANK");
			PlayerPrefs.DeleteKey("SEKAI_SOFTDISABLE");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC3l);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C3l build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C3l build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2w APK (resolve _ColorBuffer by name each frame)")]
	public static void BuildAndroidC2w()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2w);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2w build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2w build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2v APK (pre-allocate SekaiBuffer RTs in Setup)")]
	public static void BuildAndroidC2v()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2v);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2v build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2v build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2u APK (evidence: srcId/srcSize per-frame + dual readback)")]
	public static void BuildAndroidC2u()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2u);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2u build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2u build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2t APK (single-path eye cams idx5 manual + blit + verify)")]
	public static void BuildAndroidC2t()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2t);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2t build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2t build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2s APK (post-swap colorRT + blitSrc log)")]
	public static void BuildAndroidC2s()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2s);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2s build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2s build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2r APK (blit Sekai final colorRT -> eye RTs)")]
	public static void BuildAndroidC2r()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2r);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2r build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2r build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2q APK (drive liveCam per-eye, A route)")]
	public static void BuildAndroidC2q()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2q);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2q build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2q build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2p APK (freeze base + SekaiRendererLive)")]
	public static void BuildAndroidC2p()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2p);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2p build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2p build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2o APK (A route: SekaiRendererLive + head-lock fix)")]
	public static void BuildAndroidC2o()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVEFORWARD");   // default = SekaiRendererLive
			PlayerPrefs.DeleteKey("SEKAI_SHADERFB");       // fallback off -> real Sekai shaders
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2o);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2o build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2o build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2n APK (B-prime Sekai shader->URP Unlit fallback)")]
	public static void BuildAndroidC2n()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2n);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2n build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2n build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2l APK (live-phase eye dumps + skinned bounds census)")]
	public static void BuildAndroidC2l()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2l);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2l build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2l build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2k APK (eye cams anchored to liveCam + hide synth)")]
	public static void BuildAndroidC2k()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2k);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2k build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2k build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2j APK (full download pipeline in auto-enter)")]
	public static void BuildAndroidC2j()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2j);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2j build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2j build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C2i APK (C2h + live census log)")]
	public static void BuildAndroidC2i()
	{
		string originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
		try
		{
			string d = string.IsNullOrEmpty(originalDefines) ? "SEKAI_C2"
				: (originalDefines.Contains("SEKAI_C2") ? originalDefines : originalDefines + ";SEKAI_C2");
			d = d.Replace("SEKAI_C2D;", "").Replace(";SEKAI_C2D", "").Replace("SEKAI_C2D", "")
			     .Replace("SEKAI_C2G;", "").Replace(";SEKAI_C2G", "").Replace("SEKAI_C2G", "");
			PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, d.Trim(';'));
			PlayerPrefs.DeleteKey("SEKAI_OPENXR");
			PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
			PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
			PlayerPrefs.DeleteKey("SEKAI_LIVESEKAI");
			PlayerPrefs.Save();
			BuildAndroidCore(OutApkC2i);
		}
		catch (System.Exception e) { Debug.LogError("[SekaiVR] C2i build threw: " + e); }
		finally
		{
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			Debug.Log("[SekaiVR] C2i build done; defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build Quest C1 APK (raw OpenXR driver in fork)")]
	public static void BuildAndroidC1()
	{
		// Raw OpenXR driver ON; the dead OVRPlugin probe + ManualStereo OFF (they disable cameras and would fight).
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");        // driver default = on (1)
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");  // probe default = off (0)
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");    // manual OVRPlugin default = off (0)
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1);
	}

	[MenuItem("SekaiVR/Build Quest C1b APK (LateUpdate-driven render entry)")]
	public static void BuildAndroidC1b()
	{
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1b);
	}

	[MenuItem("SekaiVR/Build Quest C1c APK (eye cams use stock URP renderer)")]
	public static void BuildAndroidC1c()
	{
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1c);
	}

	[MenuItem("SekaiVR/Build Quest C1d APK (manual per-eye camera.Render)")]
	public static void BuildAndroidC1d()
	{
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1d);
	}

	[MenuItem("SekaiVR/Build Quest C1e APK (RT pixel probes)")]
	public static void BuildAndroidC1e()
	{
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1e);
	}

	[MenuItem("SekaiVR/Build Quest C1f APK (dead-center marker + black clear)")]
	public static void BuildAndroidC1f()
	{
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1f);
	}

	[MenuItem("SekaiVR/Build Quest C1g APK (eye cams enabled=true auto-render)")]
	public static void BuildAndroidC1g()
	{
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1g);
	}

	[MenuItem("SekaiVR/Build Quest C1h APK (eye cams -> clean ForwardRenderer)")]
	public static void BuildAndroidC1h()
	{
		PlayerPrefs.DeleteKey("SEKAI_OPENXR");
		PlayerPrefs.DeleteKey("SEKAI_PROBE_STEREO");
		PlayerPrefs.DeleteKey("SEKAI_MANUAL_OVR");
		PlayerPrefs.Save();
		BuildAndroidCore(OutApkC1h);
	}

	// One-off 2D build so the user can enter the live via the (clickable) OnGUI dashboard and pull missing
	// entrance bundles into the cache. Non-immersive manifest + driver off; VR manifest & defines restored after.
	[MenuItem("SekaiVR/Build Quest 2DDownload APK (fetch bundles)")]
	public static void BuildAndroid2DDownload()
	{
		string manifestPath = System.IO.Path.Combine(UnityEngine.Application.dataPath, "Plugins/Android/AndroidManifest.xml");
		string backup = manifestPath + ".vrbak";
		string originalManifest = null;
		string originalDefines = null;
		try
		{
			originalManifest = System.IO.File.Exists(manifestPath) ? System.IO.File.ReadAllText(manifestPath) : null;
			if (originalManifest != null) System.IO.File.WriteAllText(backup, originalManifest);
			// 2D manifest: strip the Oculus VR category/vr_only that the Meta SDK preprocessor + Unity OpenXR
			// INJECTS into the merged manifest (tools:node=removeAll on intent-filters + remove the VR metas),
			// then declare ONLY a plain MAIN+LAUNCHER -> Quest treats it as a normal 2D window (OnGUI clickable).
			const string twoD = @"<?xml version=""1.0"" encoding=""utf-8""?>
<manifest xmlns:android=""http://schemas.android.com/apk/res/android""
          xmlns:tools=""http://schemas.android.com/tools"">
  <uses-feature android:name=""android.hardware.vr.headtracking"" android:required=""false"" android:version=""1"" tools:node=""remove"" />
  <uses-permission android:name=""com.oculus.permission.USE_SCENE"" />
  <application>
    <meta-data android:name=""com.oculus.supportedDevices"" android:value=""quest2|quest3|quest3s|questpro"" />
    <meta-data android:name=""com.oculus.vr.focus.package"" tools:node=""remove"" />
    <meta-data android:name=""com.oculus.intent.category.VR"" tools:node=""remove"" />
    <activity
      android:name=""com.unity3d.player.UnityPlayerActivity""
      android:configChanges=""fontScale|keyboard|keyboardHidden|locale|mnc|mcc|navigation|orientation|screenLayout|screenSize|smallestScreenSize|uiMode|touchscreen""
      android:launchMode=""singleTask""
      android:screenOrientation=""landscape""
      tools:node=""merge"">
      <intent-filter tools:node=""removeAll"" />
      <intent-filter>
        <action android:name=""android.intent.action.MAIN"" />
        <category android:name=""android.intent.category.LAUNCHER"" />
      </intent-filter>
      <meta-data android:name=""unityplayer.ForwardNativeEventsToDalvik"" android:value=""true"" />
    </activity>
  </application>
</manifest>
";
			System.IO.File.WriteAllText(manifestPath, twoD);
			AssetDatabase.Refresh();

			originalDefines = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
			if (string.IsNullOrEmpty(originalDefines)) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, "SEKAI_2D");
			else if (!originalDefines.Contains("SEKAI_2D")) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines + ";SEKAI_2D");

			BuildAndroidCore(OutApk2D);
		}
		catch (System.Exception e)
		{
			Debug.LogError("[SekaiVR] 2D build threw: " + e);
		}
		finally
		{
			// restore VR manifest + defines so the repo / future VR builds are unaffected
			if (originalManifest != null && System.IO.File.Exists(manifestPath)) System.IO.File.WriteAllText(manifestPath, originalManifest);
			if (System.IO.File.Exists(backup)) System.IO.File.Delete(backup);
			if (originalDefines != null) PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, originalDefines);
			AssetDatabase.Refresh();
			Debug.Log("[SekaiVR] 2D build done; VR manifest + defines restored.");
		}
	}

	[MenuItem("SekaiVR/Build PC (Windows)")]
	public static void BuildWindows()
	{
		BuildWindowsCore();
	}

	[MenuItem("SekaiVR/Build BOTH (Quest + PC)")]
	public static void BuildBoth()
	{
		BuildAndroidCore(OutApk);
		BuildWindowsCore();
	}

	private static void BuildAndroidCore(string outApk)
	{
		ConfigureAndroidPlayer();
		RegisterScenes();
		EnsureDir(outApk);

		BuildPlayerOptions opts = new BuildPlayerOptions
		{
			scenes = new[] { BootScene, CoreScene },
			locationPathName = outApk,
			target = BuildTarget.Android,
			options = BuildOptions.None,
		};
		Report(BuildPipeline.BuildPlayer(opts), outApk);
	}

	private static void BuildWindowsCore()
	{
		EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
		ConfigureWindowsPlayer();
		RegisterScenes();
		EnsureDir(OutPcExe);

		BuildPlayerOptions opts = new BuildPlayerOptions
		{
			scenes = new[] { BootScene, CoreScene },
			locationPathName = OutPcExe,
			target = BuildTarget.StandaloneWindows64,
			options = BuildOptions.None,
		};
		Report(BuildPipeline.BuildPlayer(opts), OutPcExe);
	}

	private static void EnsureDir(string filePath)
	{
		string dir = Path.GetDirectoryName(filePath);
		if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
	}

	private static void Report(BuildReport report, string path)
	{
		BuildSummary s = report.summary;
		if (s.result == BuildResult.Succeeded)
		{
			Debug.Log("[SekaiVR] BUILD OK -> " + path + " (" + s.totalSize + " bytes, " + s.totalTime + "s)");
		}
		else
		{
			Debug.LogError("[SekaiVR] BUILD FAILED: " + s.result + " errors=" + s.totalErrors);
		}
	}
}
