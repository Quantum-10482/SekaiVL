using System;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// Headphone spatial audio. The song is one stereo mix (no separate voices), so its left and right channels become two
	/// virtual speakers, rendered binaurally by the system (macOS: AUSpatialMixer in ReSekai's own sound library, rs_spatial.c).
	/// "Front": the speakers stand 30° left and right ahead of the listener. "Camera": with the free camera they stand at the
	/// stage and are heard from where the camera is, so turning or moving the camera moves the sound; with the MV's own camera
	/// (cuts every few seconds) they stay in front. Only what is heard changes: recordings and exports keep the plain stereo.
	/// Windows and Android play through CRI's own library, which this does not reach: the option is not offered there.
	/// Head tracking (AirPods, the mixer's own, kAudioUnitProperty_SpatialMixerEnableHeadTracking) is an experiment: never
	/// saved, so it is off after every start (should switching it on ever stop the app, the next start is unaffected), and
	/// never switched on in test runs (the sound library refuses it there).
	/// </summary>
	public static class ReSekaiSpatialAudio
	{
		public enum Mode { Off = 0, Front = 1, Camera = 2 }

		public static readonly string[] Labels = { "关", "固定在前方", "跟随镜头" };
		public static readonly string[] Keys = { "off", "front", "camera" };

		private const string PrefMode = "SPATIAL_AUDIO";

		/// <summary>The speakers in front: 30° to each side, as stereo speakers are set up.</summary>
		public const float FrontAzimuth = 30f;

		/// <summary>
		/// From far away the stage is narrow: the speakers move apart with the camera's distance so that, seen from the front,
		/// each stays at least this far from the stage's middle and stereo stays stereo. Seen from the side they still line
		/// up, so flying past the side the sound passes through the middle instead of jumping.
		/// </summary>
		public const float MinHalfWidth = 20f;

		/// <summary>The speakers in the stage's own frame (seen from -z): this far left and right of the middle, at this height.</summary>
		private const float SpeakerHalfSpacing = 2.5f;
		private static readonly Vector3 StageMiddle = new Vector3(0f, 1.5f, 0f);

		private static bool loaded;
		private static Mode mode;
		private static bool headTracking;
		private static bool? supported;
		private static bool applied;
		private static int enableResult;
		private static Vector4 placed = new Vector4(float.NaN, 0f, 0f, 0f);

		/// <summary>Only ReSekai's own sound library (macOS) has the spatial stage.</summary>
		public static bool Supported
		{
			get
			{
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
				if (supported == null)
				{
					try
					{
						resekai_spatial_info(null, 0);
						supported = true;
					}
					catch (Exception e) when (e is EntryPointNotFoundException || e is DllNotFoundException)
					{
						supported = false;
					}
				}
				return supported.Value;
#else
				return false;
#endif
			}
		}

		public static Mode Current
		{
			get
			{
				Load();
				return mode;
			}
		}

		public static bool HeadTracking
		{
			get
			{
				Load();
				return headTracking;
			}
		}

		/// <summary>Changes the mode (saved unless save is false: the remote control) and head tracking (never saved).</summary>
		public static void Set(Mode value, bool head, bool save = true)
		{
			Load();
			if (save)
			{
				PlayerPrefs.SetInt(PrefMode, (int)value);
				PlayerPrefs.Save();
			}
			if (applied && value == mode && head == headTracking) return;
			mode = value;
			headTracking = head;
			Apply();
		}

		private static void Load()
		{
			if (loaded) return;
			loaded = true;
			mode = (Mode)Mathf.Clamp(PlayerPrefs.GetInt(PrefMode, 0), 0, 2);
		}

		/// <summary>The saved choice from the start, so the sound before the first MV is the same as during it.</summary>
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void ApplyAtStart()
		{
			if (!Supported) return;
			Load();
			if (mode != Mode.Off && !applied) Apply();
		}

		private static void Apply()
		{
			applied = true;
			if (!Supported) return;
			bool on = mode != Mode.Off;
			enableResult = resekai_spatial_enable(on ? 1 : 0, on && headTracking ? 1 : 0);
			if (on && enableResult < 0) Debug.LogWarning("[ReSekaiSpatialAudio] the system's spatial mixer is not available: the sound stays plain stereo");
			Debug.Log($"[ReSekaiSpatialAudio] {Keys[(int)mode]}, head tracking {(on && headTracking ? $"asked (status {HeadStatus()})" : "off")}");
			placed.x = float.NaN;
		}

		/// <summary>
		/// Every frame from the player, after the camera moved. freeCamera false: the MV's own camera (the speakers stay in front).
		/// mirrored: the picture is shown mirrored, and the sound follows it.
		/// </summary>
		public static void Follow(Camera camera, bool freeCamera, bool mirrored)
		{
			if (!Supported) return;
			Load();
			if (!applied) Apply();
			if (mode == Mode.Off) return;
			if (mode == Mode.Front || !freeCamera || camera == null)
			{
				Place(-FrontAzimuth, 0f, FrontAzimuth, 0f, mirrored);
				return;
			}
			Quaternion front = Quaternion.Euler(0f, ReSekaiPlayerApp.FrontYaw, 0f);
			Transform view = camera.transform;
			Vector3 middle = front * StageMiddle;
			Vector3 across = front * Vector3.right;   // the stage from left to right as the audience sees it
			Vector3 flat = view.position - middle;
			flat.y = 0f;
			float half = Mathf.Max(SpeakerHalfSpacing, flat.magnitude * Mathf.Tan(MinHalfWidth * Mathf.Deg2Rad));
			Direction(view, middle - across * half, out float azLeft, out float elLeft);
			Direction(view, middle + across * half, out float azRight, out float elRight);
			Place(azLeft, elLeft, azRight, elRight, mirrored);
		}

		/// <summary>What the system answered to head tracking: 0 accepted, 1 never asked, 2 refused by the sound library in a test run, else an OSStatus.</summary>
		private static int HeadStatus()
		{
			var info = new double[5];
			return resekai_spatial_info(info, info.Length) >= 5 ? (int)info[4] : 1;
		}

		/// <summary>Under the switch: what became of head tracking, in plain words; null while it is off. error: shown as a warning.</summary>
		public static string HeadTrackingStatus(out bool error)
		{
			error = false;
			if (!Supported || !headTracking || mode == Mode.Off) return null;
			int status = HeadStatus();
			switch (status)
			{
				case 0: return "系统已接受。戴上 AirPods 转头时，声音应留在原来的方向；若毫无变化，说明系统未在本程序中启用追踪";
				case 1: return null;
				case 2: return "测试运行中不开启";
				default:
					error = true;
					return $"系统拒绝（错误码 {status}）";
			}
		}

		/// <summary>Between contents: the speakers back in front.</summary>
		public static void Rest()
		{
			if (!Supported || !applied || mode == Mode.Off) return;
			Place(-FrontAzimuth, 0f, FrontAzimuth, 0f, false);
		}

		/// <summary>Azimuth (+ right) and elevation (+ up) of a point as seen from the camera, in degrees.</summary>
		private static void Direction(Transform view, Vector3 point, out float azimuth, out float elevation)
		{
			Vector3 local = Quaternion.Inverse(view.rotation) * (point - view.position);
			azimuth = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
			elevation = Mathf.Atan2(local.y, Mathf.Sqrt(local.x * local.x + local.z * local.z)) * Mathf.Rad2Deg;
		}

		private static void Place(float azLeft, float elLeft, float azRight, float elRight, bool mirrored)
		{
			if (mirrored)
			{
				azLeft = -azLeft;
				azRight = -azRight;
			}
			var next = new Vector4(azLeft, elLeft, azRight, elRight);
			if (!float.IsNaN(placed.x) && (next - placed).sqrMagnitude < 0.0025f) return;
			placed = next;
			resekai_spatial_place(azLeft, elLeft, azRight, elRight);
		}

		/// <summary>For the remote control's status.</summary>
		public static JObject Describe()
		{
			Load();
			var o = new JObject { ["supported"] = Supported, ["mode"] = Keys[(int)mode], ["head_tracking"] = headTracking };
			if (!Supported) return o;
			var info = new double[14];
			resekai_spatial_info(info, info.Length);
			o["active"] = info[1] > 0.5;
			o["rate"] = info[2];
			o["head_tracking_status"] = info[3] > 0.5 ? (JToken)(int)info[4] : "off";
			o["frames"] = info[5];
			o["rounded_off_samples"] = info[6];
			o["render_errors"] = info[7];
			o["longest_us"] = Math.Round(info[9], 1);
			o["left"] = new JArray(Math.Round(info[10], 1), Math.Round(info[11], 1));
			o["right"] = new JArray(Math.Round(info[12], 1), Math.Round(info[13], 1));
			if (mode != Mode.Off && enableResult < 0) o["error"] = "系统没有空间混音组件";
			return o;
		}

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
		[DllImport("cri_ware_unity")] private static extern int resekai_spatial_enable(int on, int headTracking);
		[DllImport("cri_ware_unity")] private static extern void resekai_spatial_place(float azLeft, float elLeft, float azRight, float elRight);
		[DllImport("cri_ware_unity")] private static extern int resekai_spatial_info(double[] output, int count);
#else
		private static int resekai_spatial_enable(int on, int headTracking) => -1;
		private static void resekai_spatial_place(float azLeft, float elLeft, float azRight, float elRight) { }
		private static int resekai_spatial_info(double[] output, int count) => 0;
#endif
	}
}
