using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sekai.VR
{
	// CHART-FREE stereo SUBMIT probe (Task 1 / Plan B isolation).
	// The ONLY question it answers: can OVRPlugin.EnqueueSubmitLayer put two DISTINCT eye images on the
	// Quest compositor, with visible horizontal parallax (depth)? Nothing about live/dashboard/bootData.
	//
	// To isolate the submit gate from every other failure mode it deliberately:
	//   1. Disables ALL other cameras at boot so Unity's XR auto-stereo never renders anything through
	//      SekaiRenderer under multiview (the confirmed GL_INVALID_OPERATION source). Unity XR still owns
	//      the session (loader assigned + immersive manifest), which EnqueueSubmitLayer needs.
	//   2. Renders a trivial parallax scene (colored cubes at different depths + a far center pillar) with
	//      a STOCK URP UniversalRenderer (zero Sekai passes) via manual per-eye camera.Render() -> ARGB32.
	//   3. Submits the pair via OVRPlugin.EnqueueSubmitLayer (reflection; Meta Core SDK) with noDepth so the
	//      overlay is not occluded by Unity's own (black) main layer.
	//
	// Heavy [SekaiVR][probe] logging so logcat distinguishes "submit failed" (bool=false / no OVRPlugin /
	// session uninitialized) from "submitted ok but compositor shows black" (bool=true, non-zero handles).
	// Android-only; inert elsewhere. Static IPD is intentional (head-tracking not required for this test);
	// eye poses are logged best-effort for the NEXT iteration.
	public static class StereoSubmitProbeBoot
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Init()
		{
			if (Application.platform != RuntimePlatform.Android) return;
			// OFF by default from C1 on: the OVRPlugin manual-submit path is dead (v74 has no managed session APIs)
			// and this probe disables allCameras, which would fight the raw-OpenXR driver. Use XRSandboxDriver now.
			if (PlayerPrefs.GetInt("SEKAI_PROBE_STEREO", 0) != 1) { Debug.Log("[SekaiVR][probe] disabled by flag"); return; }
			GameObject go = new GameObject("SekaiVR StereoSubmitProbe");
			UnityEngine.Object.DontDestroyOnLoad(go);
			go.AddComponent<StereoSubmitProbe>();
		}
	}

	internal sealed class StereoSubmitProbe : MonoBehaviour
	{
		private const float IPD = 0.064f;
		private const int FALLBACK_EYE = 1600;

		// probe render
		private Camera probeCam;
		private RenderTexture left, right;
		private IntPtr leftPtr, rightPtr;

		// OVRPlugin reflection
		private Type ovrPluginType, poseType, vec3Type, quatType, eyeEnum, nodeEnum, stepEnum;
		private MethodInfo submitLayer, getEyeSize, getNodePose, getInitialized;
		private bool ready;
		private int frame;
		private int stockRendererIndex = -1;

		private float lastLog;
		private bool submitEverSucceeded;
		private bool submitFailLogged;
		private bool submitThrewLogged;
		private bool firstFrameErrLogged;

		// offline eye-image dump (so stereo can be judged WITHOUT wearing the headset)
		private string pngDir;
		private int dumpSamples;
		private float lastDump;
		private const int MAX_SAMPLES = 6;
		private const float DUMP_EVERY = 1.2f;

		private void Start()
		{
			try { Build(); }
			catch (Exception e) { Debug.LogError("[SekaiVR][probe] Build threw: " + e); }
		}

		// ---------------------------------------------------------------- build
		private void Build()
		{
			DisableForeignCameras();

			SetupOvrPlugin();
			Debug.Log("[SekaiVR][probe] OVRPlugin=" + (ovrPluginType != null) +
			          " EnqueueSubmitLayer=" + (submitLayer != null) +
			          " GetEyeTextureSize=" + (getEyeSize != null) +
			          " GetNodePose=" + (getNodePose != null) +
			          " GetInitialized=" + (getInitialized != null));
			if (submitLayer == null)
			{
				Debug.LogError("[SekaiVR][probe] ABORT: no OVRPlugin.EnqueueSubmitLayer (Meta SDK missing/reflected wrong) -> cannot test submit path");
				return;
			}

			// B2: with the Unity XR loader OFF, nothing opens an OVRPlugin/OpenXR session unless we bootstrap it.
			// Meta's OVRManager drives OVRPlugin init + session + frame events -> required for EnqueueSubmitLayer.
			EnsureOVRSession();

			BuildTestScene();

			Vector2Int size = EyeSize();
			left = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32) { name = "ProbeEyeL" };
			right = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32) { name = "ProbeEyeR" };
			left.Create(); right.Create();
			leftPtr = left.GetNativeTexturePtr();
			rightPtr = right.GetNativeTexturePtr();

			ready = true;
			Debug.Log("[SekaiVR][probe] READY eye=" + size.x + "x" + size.y +
			          " stockRendererIdx=" + stockRendererIndex +
			          " leftPtr=0x" + leftPtr.ToInt64().ToString("X") +
			          " rightPtr=0x" + rightPtr.ToInt64().ToString("X"));
			if (leftPtr == IntPtr.Zero || rightPtr == IntPtr.Zero)
				Debug.LogError("[SekaiVR][probe] WARN: a native eye texture handle is ZERO -> submit will likely fail.");

			// Offline dump dir: app-private, permission-free on Android, pullable via adb without root.
			pngDir = Application.persistentDataPath + "/stereo_probe";
			try { Directory.CreateDirectory(pngDir); Debug.Log("[SekaiVR][probe] PNG dir: " + pngDir); }
			catch (Exception e) { Debug.LogWarning("[SekaiVR][probe] cannot create PNG dir: " + e.Message); pngDir = null; }
		}

		private void DisableForeignCameras()
		{
			Camera[] cams = FindObjectsOfType<Camera>();
			foreach (Camera c in cams)
			{
				if (c == null || c == probeCam) continue;
				if (c.enabled)
				{
					c.enabled = false;
					Debug.Log("[SekaiVR][probe] disabled foreign cam: " + SafePath(c) + " (XR must render nothing)");
				}
			}
		}

		private void BuildTestScene()
		{
			GameObject rig = new GameObject("ProbeRig");
			rig.transform.SetParent(transform, false);
			rig.transform.localPosition = new Vector3(0f, 1.4f, 0f); // eye height, world origin look +Z

			GameObject camGo = new GameObject("ProbeCam");
			camGo.transform.SetParent(rig.transform, false);
			probeCam = camGo.AddComponent<Camera>();
			probeCam.enabled = false;            // manual Render() only (never auto-rendered by XR)
			probeCam.clearFlags = CameraClearFlags.SolidColor;
			probeCam.backgroundColor = new Color(0.04f, 0.04f, 0.07f, 1f);
			probeCam.fieldOfView = 80f;
			probeCam.nearClipPlane = 0.05f;
			probeCam.farClipPlane = 100f;
			probeCam.allowHDR = false;
			probeCam.allowMSAA = false;

			stockRendererIndex = FindStockRendererIndex();
			if (stockRendererIndex >= 0)
			{
				try { probeCam.GetUniversalAdditionalCameraData().SetRenderer(stockRendererIndex); }
				catch (Exception e) { Debug.LogWarning("[SekaiVR][probe] SetRenderer failed: " + e.Message); }
			}
			else
				Debug.LogWarning("[SekaiVR][probe] no stock UniversalRendererData found -> test cam uses default renderer (may still hit Sekai)");

			// Colored cubes at DIFFERENT depths near the visual axis -> strong differential parallax L vs R.
			MakeCube("Near_GREEN", new Color(0.1f, 0.9f, 0.2f), new Vector3(0.0f, 1.4f, 1.2f), 0.45f); // big shift
			MakeCube("Mid_RED", new Color(0.9f, 0.15f, 0.15f), new Vector3(0.55f, 1.4f, 2.6f), 0.4f);
			MakeCube("Far_BLUE", new Color(0.2f, 0.3f, 0.95f), new Vector3(-0.55f, 1.4f, 5.0f), 0.4f);  // small shift
			// A thin far white center pillar = zero-parallax reference to judge the cubes shifting against.
			MakeCube("Ref_WHITE", Color.white, new Vector3(0.0f, 1.4f, 8.5f), 0.06f, 3.0f, 0.06f);
			// A magenta sphere exactly ON the axis near the camera = cross-eyed disparity demo (inverts L/R).
			MakeCube("Axis_MAGENTA", new Color(0.9f, 0.1f, 0.9f), new Vector3(0.0f, 1.4f, 0.8f), 0.18f);
		}

		private void MakeCube(string name, Color c, Vector3 worldPos, float size)
		{
			MakeCube(name, c, worldPos, size, size, size);
		}

		private void MakeCube(string name, Color c, Vector3 worldPos, float sx, float sy, float sz)
		{
			GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
			go.name = "Probe_" + name;
			go.transform.position = worldPos;
			go.transform.localScale = new Vector3(sx, sy, sz);
			Renderer r = go.GetComponent<Renderer>();
			if (r != null)
			{
				Shader sh = Shader.Find("Universal Render Pipeline/Lit");
				if (sh == null) sh = Shader.Find("Standard");
				if (sh != null)
				{
					Material m = new Material(sh);
					m.color = c;
					m.SetColor("_BaseColor", c);
					r.sharedMaterial = m;
				}
				else
					Debug.LogWarning("[SekaiVR][probe] no Lit/Standard shader for " + name);
				r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				r.receiveShadows = false;
			}
			var col = go.GetComponent<Collider>();
			if (col != null) UnityEngine.Object.Destroy(col);
		}

		// First renderer in the pipeline list whose data type is the base UniversalRendererData (stock, no
		// Sekai passes). Sekai renderers derive from a different type, so this cleanly finds the forward one.
		private int FindStockRendererIndex()
		{
			UniversalRenderPipelineAsset asset = GraphicsSettings.renderPipelineAsset as UniversalRenderPipelineAsset
				?? GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
			if (asset == null) return -1;
			FieldInfo f = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
				BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
			IList list = f != null ? f.GetValue(asset) as IList : null;
			if (list == null) return -1;
			for (int i = 0; i < list.Count; i++)
			{
				object d = list[i];
				if (d != null && d.GetType().Name == "UniversalRendererData") return i;
			}
			return -1;
		}

		// ---------------------------------------------------------------- frame loop
		private void LateUpdate()
		{
			if (!ready || probeCam == null || submitLayer == null) return;
			try { Frame(); }
			catch (Exception e) { LogErrThrottled(e); }
		}

		private void Frame()
		{
			// Keep Unity XR auto-render OFF every frame: the dashboard can (re)enable cameras after boot, and
			// any ENABLED camera is what XR would render through SekaiRenderer under multiview -> GL spam + black.
			// Camera.allCameras == exactly the enabled set, so disable every one of them except our probe cam.
			Camera[] enabled = Camera.allCameras;
			for (int i = 0; i < enabled.Length; i++)
			{
				Camera c = enabled[i];
				if (c != null && c != probeCam && c.enabled) { c.enabled = false; Debug.Log("[SekaiVR][probe] late-disabled cam " + SafePath(c)); }
			}

			Vector3 basePos = probeCam.transform.parent != null ? probeCam.transform.parent.position : Vector3.zero;
			Vector3 rightVec = Vector3.right;
			Vector3 look = probeCam.transform.forward;

			probeCam.transform.rotation = Quaternion.identity; // fixed forward (+Z); no head-tracking this pass

			probeCam.targetTexture = left;
			probeCam.transform.position = basePos - rightVec * (IPD * 0.5f);
			probeCam.Render();

			probeCam.targetTexture = right;
			probeCam.transform.position = basePos + rightVec * (IPD * 0.5f);
			probeCam.Render();

			probeCam.transform.position = basePos;
			probeCam.targetTexture = null;

			bool sessionReady = IsReady();
			bool ok = sessionReady && Submit();
			if (ok) submitEverSucceeded = true;
			else if (sessionReady && !submitFailLogged) { submitFailLogged = true; Debug.LogError("[SekaiVR][probe] EnqueueSubmitLayer returned FALSE (compositor rejected the layer) at frame=" + frame); }

			MaybeDump(ok);

			if (Time.unscaledTime - lastLog > 1.5f)
			{
				lastLog = Time.unscaledTime;
				string init = ProbeInitialized();
				string pose = ProbeEyePoses();
				Debug.Log("[SekaiVR][probe] frame=" + frame + " ready=" + sessionReady + " submit=" + ok +
				          " everOK=" + submitEverSucceeded + " init=" + init + " " + pose);
			}
			frame++;
		}

		private bool Submit()
		{
			ParameterInfo[] ps = submitLayer.GetParameters();
			object[] args = new object[ps.Length];
			for (int i = 0; i < ps.Length; i++) args[i] = Type.Missing;

			args[0] = true;             // onTop  -> guaranteed visible over Unity's main layer
			args[1] = false;            // headLocked -> world-space quad
			args[2] = true;             // noDepthBufferTesting -> not occluded by main-layer depth
			args[3] = leftPtr;
			args[4] = rightPtr;
			args[5] = 0;                // layerId
			args[6] = frame;            // frameIndex
			if (ps.Length > 7) args[7] = MakePosefIdentity();
			if (ps.Length > 8) args[8] = MakeVector3f(1f, 1f, 1f);

			object r;
			try { r = submitLayer.Invoke(null, args); }
			catch (Exception e)
			{
				if (!submitThrewLogged) { submitThrewLogged = true; Debug.LogError("[SekaiVR][probe] EnqueueSubmitLayer Invoke THREW (first) @" + frame + ": " + Describe(e)); }
				throw; // preserve control flow (this build = diagnosis only)
			}
			return r is bool && (bool)r;
		}

		// ---------------------------------------------------------------- offline eye dump
		private void MaybeDump(bool submitOk)
		{
			if (pngDir == null || dumpSamples >= MAX_SAMPLES) return;
			if (frame < 6) return;                                  // let the XR session settle first
			if (Time.unscaledTime - lastDump < DUMP_EVERY) return;  // throttle
			lastDump = Time.unscaledTime;
			dumpSamples++;
			int id = dumpSamples;
			Texture2D L = null, R = null, sbs = null;
			try
			{
				L = ReadTex(left);
				R = ReadTex(right);
				if (L == null || R == null || L.width != R.width || L.height != R.height)
				{
					Debug.LogError("[SekaiVR][probe] dump sample#" + id + " FAILED: eye ReadPixels returned null/mismatch (L=" + (L != null) + " R=" + (R != null) + ")");
					return;
				}
				File.WriteAllBytes(Path.Combine(pngDir, string.Format("probe_eyeL_{0:D3}.png", id)), L.EncodeToPNG());
				File.WriteAllBytes(Path.Combine(pngDir, string.Format("probe_eyeR_{0:D3}.png", id)), R.EncodeToPNG());

				// one stitched side-by-side file for quick eyeballing
				Color32[] lp = L.GetPixels32();
				Color32[] rp = R.GetPixels32();
				sbs = new Texture2D(L.width * 2, L.height, TextureFormat.RGBA32, false);
				sbs.SetPixels32(0, 0, L.width, L.height, lp);
				sbs.SetPixels32(L.width, 0, R.width, R.height, rp);
				sbs.Apply(false);
				File.WriteAllBytes(Path.Combine(pngDir, string.Format("probe_sbs_{0:D3}.png", id)), sbs.EncodeToPNG());

				// parallax verdict WITHOUT needing to pull/eyeball: how much do the two eye buffers differ?
				float mad = MeanAbsDiff(lp, rp);
				Debug.Log("[SekaiVR][probe] DUMPED #" + id + " submitOk=" + submitOk +
				          " LxR=" + L.width + "x" + L.height +
				          " LR_meanAbsDiff=" + mad.ToString("F2") + "  (>0 => eyes differ => parallax present)" +
				          " -> " + pngDir);
			}
			catch (Exception e) { Debug.LogError("[SekaiVR][probe] dump threw: " + e); }
			finally
			{
				if (L != null) UnityEngine.Object.Destroy(L);
				if (R != null) UnityEngine.Object.Destroy(R);
				if (sbs != null) UnityEngine.Object.Destroy(sbs);
			}
		}

		private Texture2D ReadTex(RenderTexture rt)
		{
			if (rt == null || !rt.IsCreated()) return null;
			RenderTexture prev = RenderTexture.active;
			Texture2D tex = null;
			try
			{
				RenderTexture.active = rt;
				tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
				tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
				tex.Apply(false, false);
				return tex;
			}
			catch (Exception e)
			{
				Debug.LogWarning("[SekaiVR][probe] ReadTex threw: " + e.Message);
				if (tex != null) UnityEngine.Object.Destroy(tex);
				return null;
			}
			finally { RenderTexture.active = prev; }
		}

		// Mean absolute RGB difference between two equal pixel buffers, on a strided sample (cheap).
		private static float MeanAbsDiff(Color32[] a, Color32[] b)
		{
			int n = Mathf.Min(a.Length, b.Length);
			long sum = 0; int cnt = 0;
			for (int i = 0; i < n; i += 37)
			{
				Color32 x = a[i], y = b[i];
				sum += Mathf.Abs(x.r - y.r) + Mathf.Abs(x.g - y.g) + Mathf.Abs(x.b - y.b);
				cnt++;
			}
			return cnt > 0 ? (float)sum / cnt : 0f;
		}

		// ---------------------------------------------------------------- ovr reflection
		private void SetupOvrPlugin()
		{
			foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				Type t = asm.GetType("OVRPlugin");
				if (t == null)
				{
					try { foreach (Type tt in asm.GetTypes()) if (tt.Name == "OVRPlugin") { t = tt; break; } }
					catch { }
				}
				if (t != null) { ovrPluginType = t; break; }
			}
			if (ovrPluginType == null) return;

			submitLayer = ovrPluginType.GetMethod("EnqueueSubmitLayer", BindingFlags.Public | BindingFlags.Static);
			getEyeSize = ovrPluginType.GetMethod("GetEyeTextureSize", BindingFlags.Public | BindingFlags.Static);
			getNodePose = ovrPluginType.GetMethod("GetNodePose", BindingFlags.Public | BindingFlags.Static);
			getInitialized = ovrPluginType.GetMethod("GetInitialized", BindingFlags.Public | BindingFlags.Static);

			poseType = FindType("Posef");
			vec3Type = FindType("Vector3f");
			quatType = FindType("Quatf");
			eyeEnum = FindType("Eye");
			nodeEnum = FindType("Node");
			stepEnum = FindType("Step");
		}

		private Type FindType(string simple)
		{
			if (ovrPluginType == null) return null;
			try { foreach (Type t in ovrPluginType.Assembly.GetTypes()) if (t.Name == simple) return t; }
			catch { }
			return null;
		}

		// Add Meta's OVRManager (global namespace) so OVRPlugin opens/owns an OpenXR session without Unity XR.
		private void EnsureOVRSession()
		{
			Type mgrType = FindType("OVRManager");
			if (mgrType == null) { Debug.LogError("[SekaiVR][probe] OVRManager type not found -> no OVRPlugin session (check Meta SDK asm)"); return; }
			if (FindObjectOfType(mgrType) != null) { Debug.Log("[SekaiVR][probe] OVRManager already present"); return; }
			Component c = gameObject.AddComponent(mgrType);
			Debug.Log("[SekaiVR][probe] added OVRManager=" + (c != null) + " (drives OVRPlugin/OpenXR session)");
		}

		private bool IsReady()
		{
			if (getInitialized == null) return true; // method absent -> don't block, let Submit log its own outcome
			try
			{
				object v = getInitialized.Invoke(null, null);
				if (v is bool) return (bool)v;
				if (v != null)
				{
					FieldInfo b = v.GetType().GetField("Value");
					if (b != null) { object bv = b.GetValue(v); return bv != null && Convert.ToInt64(bv) != 0; }
				}
			}
			catch { }
			return false;
		}

		private object MakePosefIdentity()
		{
			if (poseType == null) return null;
			object pose = Activator.CreateInstance(poseType);
			FieldInfo orientF = poseType.GetField("Orientation");
			if (orientF != null)
			{
				object orient = Activator.CreateInstance(orientF.FieldType);
				SetFloatField(orient, "x", 0f); SetFloatField(orient, "y", 0f); SetFloatField(orient, "z", 0f); SetFloatField(orient, "w", 1f);
				orientF.SetValue(pose, orient);
			}
			FieldInfo posF = poseType.GetField("Position");
			if (posF != null)
			{
				object pos = Activator.CreateInstance(posF.FieldType);
				SetFloatField(pos, "x", 0f); SetFloatField(pos, "y", 1.4f); SetFloatField(pos, "z", 0f);
				posF.SetValue(pose, pos);
			}
			return pose;
		}

		private object MakeVector3f(float x, float y, float z)
		{
			if (vec3Type == null) return null;
			object o = Activator.CreateInstance(vec3Type);
			SetFloatField(o, "x", x); SetFloatField(o, "y", y); SetFloatField(o, "z", z);
			return o;
		}

		private static void SetFloatField(object o, string name, float v)
		{
			if (o == null) return;
			FieldInfo f = o.GetType().GetField(name);
			if (f != null) f.SetValue(o, v);
		}

		private object EnumValue(Type enumType, string name)
		{
			if (enumType == null) return null;
			try { return Enum.Parse(enumType, name); } catch { return null; }
		}

		private Vector2Int EyeSize()
		{
			if (getEyeSize != null && eyeEnum != null)
			{
				try
				{
					object eyeLeft = EnumValue(eyeEnum, "Left");
					object sz = getEyeSize.Invoke(null, new[] { eyeLeft });
					FieldInfo w = sz != null ? sz.GetType().GetField("w") : null;
					FieldInfo h = sz != null ? sz.GetType().GetField("h") : null;
					if (w != null && h != null)
					{
						int iw = (int)w.GetValue(sz), ih = (int)h.GetValue(sz);
						if (iw > 0 && ih > 0) { Debug.Log("[SekaiVR][probe] GetEyeTextureSize=" + iw + "x" + ih); return new Vector2Int(iw, ih); }
					}
				}
				catch (Exception e) { Debug.LogWarning("[SekaiVR][probe] GetEyeTextureSize threw -> fallback: " + Describe(e)); }
			}
			Debug.Log("[SekaiVR][probe] using fallback eye size " + FALLBACK_EYE);
			return new Vector2Int(FALLBACK_EYE, FALLBACK_EYE);
		}

		private string ProbeInitialized()
		{
			if (getInitialized == null) return "n/a";
			try
			{
				object v = getInitialized.Invoke(null, null);
				if (v != null && v.GetType().Name == "Bool")
				{
					FieldInfo b = v.GetType().GetField("Value");
					if (b != null) return "Bool=" + b.GetValue(v);
				}
				return "raw=" + v;
			}
			catch (Exception e) { return "threw:" + e.Message; }
		}

		// Best-effort eye-pose logging for the NEXT (head-tracked) iteration. Static IPD is used for render.
		private string ProbeEyePoses()
		{
			if (getNodePose == null || nodeEnum == null || stepEnum == null || poseType == null) return "pose=n/a";
			try
			{
				object nodeL = EnumValue(nodeEnum, "EyeLeft");
				object stepRender = EnumValue(stepEnum, "Render");
				object pl = getNodePose.Invoke(null, new[] { nodeL, stepRender });
				FieldInfo posF = poseType.GetField("Position");
				object pos = posF != null && pl != null ? posF.GetValue(pl) : null;
				if (pos == null) return "pose=null";
				FieldInfo x = pos.GetType().GetField("x"), y = pos.GetType().GetField("y"), z = pos.GetType().GetField("z");
				return string.Format("Lpos=({0:F3},{1:F3},{2:F3})", x.GetValue(pos), y.GetValue(pos), z.GetValue(pos));
			}
			catch (Exception e) { return "pose threw:" + e.Message; }
		}

		private string SafePath(Camera c)
		{
			try
			{
				Transform t = c.transform; string s = c.name;
				while (t.parent != null) { t = t.parent; s = t.name + "/" + s; }
				return s;
			}
			catch { return c != null ? c.name : "null"; }
		}

		private void LogErrThrottled(Exception e)
		{
			// First frame error: log the FULL inner exception + stack un-throttled so logcat captures the
			// real cause (signature mismatch vs render-thread-only OVR API vs XR_ERROR). Then throttle.
			string d = Describe(e);
			if (!firstFrameErrLogged)
			{
				firstFrameErrLogged = true;
				lastLog = Time.unscaledTime;
				Debug.LogError("[SekaiVR][probe] FRAME ERROR (first) @" + frame + ": " + d);
				return;
			}
			if (Time.unscaledTime - lastLog > 3f) { lastLog = Time.unscaledTime; Debug.LogWarning("[SekaiVR][probe] frame err @" + frame + ": " + d); }
		}

		// Unwrap reflection noise: a MethodInfo.Invoke failure surfaces as TargetInvocationException whose
		// InnerException is the real error. Print type + message + stack of the innermost cause.
		private static string Describe(Exception e)
		{
			if (e == null) return "null";
			Exception inner = e;
			while (inner is TargetInvocationException tie && tie.InnerException != null) inner = tie.InnerException;
			string s = inner.GetType().FullName + ": " + inner.Message;
			if (!ReferenceEquals(inner, e)) s = "outer=" + e.GetType().Name + " -> INNER " + s;
			if (inner.StackTrace != null) s += "\nSTACK: " + inner.StackTrace;
			return s;
		}

		private void OnDestroy()
		{
			if (left != null) { left.Release(); UnityEngine.Object.Destroy(left); }
			if (right != null) { right.Release(); UnityEngine.Object.Destroy(right); }
		}
	}
}
