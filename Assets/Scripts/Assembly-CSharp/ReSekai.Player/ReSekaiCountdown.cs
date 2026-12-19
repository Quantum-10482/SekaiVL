using CP;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ReSekai
{
	/// <summary>
	/// The live's own resume count-down (Sekai.CountdownView in live/view/frontuiview: fx_live_countdown_3, 2, 1, one a
	/// second, each with SE_LIVE_COUNT_DOWN, heard while the player is paused: ReSekaiAudio.HoldAllBut), copied with its effect assets into Resources/resekai/countdown. The live draws
	/// it with an orthographic front camera (size 5) over the picture. Here a camera like that renders it, far below the
	/// stage where no stage camera looks, into a texture of its own, which the HUD lays over the screen: the stage's
	/// cameras, post effects and the practice mirror leave it alone. The live lets each number's animator and particles
	/// run on the engine clock, which stands still while the player is paused: here the count-down's own time poses them.
	/// </summary>
	public sealed class ReSekaiCountdown : MonoBehaviour
	{
		private const string PrefabPath = "resekai/countdown/live_countdown";
		private const string ShaderPath = "resekai/countdown/premultiplied";
		private const string Cue = "SE_LIVE_COUNT_DOWN";
		// The live's front UI layer; the camera sees nothing else.
		private const int Layer = 20;
		private static readonly Vector3 Place = new Vector3(0f, -20000f, 0f);

		private sealed class Digit
		{
			public GameObject Object;
			/// <summary>What the clip animates ("text" and "circle" below it); its Animator is switched off.</summary>
			public GameObject Root;
			public ParticleSystem[] Particles;
		}

		private Transform holder;
		private Digit[] digits;
		private AnimationClip clip;
		private float poseTime;
		private Camera viewCamera;
		private RenderTexture target;
		private Material blend;
		private bool failed;
		private int shown;

		/// <summary>The count-down's picture while a number is up, the size of the screen (the live's front camera sees all of it).</summary>
		public RenderTexture Texture => shown > 0 ? target : null;

		public Material BlendMaterial => blend;

		/// <summary>
		/// Shows <paramref name="digit"/> (1–3; 0 hides) as it looks <paramref name="elapsed"/> seconds after it came up,
		/// with the sound when the number changes. False when the number cannot be shown this way (not 1–3, or the effect
		/// did not load): the caller draws its own.
		/// </summary>
		public bool Show(int digit, float elapsed)
		{
			if (digit < 1 || digit > 3 || !Load())
			{
				Hide();
				return false;
			}
			Digit d = digits[digit - 1];
			if (digit != shown)
			{
				if (shown > 0) digits[shown - 1].Object.SetActive(false);
				shown = digit;
				d.Object.SetActive(true);
				viewCamera.enabled = true;
				PlaySound();
			}
			EnsureTarget();
			poseTime = Mathf.Clamp(elapsed, 0f, clip.length);
			// The clip turns the number and its ring on, scales the number up and fades it out; the particles are run
			// from their start to now (cheap: one second of a few particles).
			clip.SampleAnimation(d.Root, poseTime);
			foreach (ParticleSystem particles in d.Particles)
			{
				if (particles.gameObject.activeInHierarchy) particles.Simulate(poseTime, false, true, true);
			}
			return true;
		}

		/// <summary>What is up right now, for the remote control's status.</summary>
		public string Describe()
		{
			if (failed) return "failed";
			if (shown == 0) return "hidden, audio " + ReSekaiAudio.DescribeHold();
			Digit d = digits[shown - 1];
			Transform text = d.Root.transform.Find("text");
			var sprite = text != null ? text.GetComponent<SpriteRenderer>() : null;
			int count = 0;
			foreach (ParticleSystem particles in d.Particles) count += particles.particleCount;
			return $"audio {ReSekaiAudio.DescribeHold()} digit {shown} t {poseTime:F2} text {(text != null && text.gameObject.activeInHierarchy ? "on" : "off")}"
				+ $" alpha {(sprite != null ? sprite.color.a : -1f):F2} particles {count} camera {(viewCamera != null && viewCamera.enabled ? "on" : "off")} {(target != null ? target.width : 0)}";
		}

		/// <summary>Part of the count-down (kept out of the practice's effect hiding).</summary>
		public bool Owns(Component c) => holder != null && c != null && c.transform.IsChildOf(holder);

		public void Hide()
		{
			ReSekaiAudio.ReleaseHold();
			if (shown == 0) return;
			if (digits != null) digits[shown - 1].Object.SetActive(false);
			shown = 0;
			if (viewCamera != null) viewCamera.enabled = false;
		}

		private bool Load()
		{
			if (holder != null) return true;
			if (failed) return false;
			GameObject prefab = Resources.Load<GameObject>(PrefabPath);
			Shader shader = Resources.Load<Shader>(ShaderPath);
			// The numbers are made for the normal pipeline: nothing of them shows in the one SekaiCL's shows are drawn with.
			bool drawn = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;
			if (prefab == null || shader == null || !shader.isSupported || !drawn)
			{
				failed = true;
				Debug.LogWarning("[ReSekai] count-down effect not found, drawing plain numbers");
				return false;
			}
			holder = new GameObject("ReSekaiCountdown").transform;
			holder.SetParent(transform, false);
			holder.position = Place;
			Transform view = Instantiate(prefab, holder, false).transform;
			foreach (Transform t in view.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
			digits = new Digit[3];
			for (int i = 0; i < digits.Length; i++)
			{
				Transform digit = view.Find("fx_live_countdown_" + (i + 1));
				Animator animator = digit != null ? digit.GetComponentInChildren<Animator>(true) : null;
				AnimationClip[] clips = animator != null && animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.animationClips : null;
				if (clips == null || clips.Length == 0)
				{
					failed = true;
					Debug.LogWarning("[ReSekai] count-down effect incomplete, drawing plain numbers");
					Destroy(holder.gameObject);
					holder = null;
					return false;
				}
				clip = clips[0];
				animator.enabled = false;
				var particles = digit.GetComponentsInChildren<ParticleSystem>(true);
				foreach (ParticleSystem p in particles)
				{
					p.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
					ParticleSystem.MainModule main = p.main;
					main.playOnAwake = false;
					// The same particles every time a number is posed again.
					p.useAutoRandomSeed = false;
					p.randomSeed = 20251205u;
				}
				digits[i] = new Digit { Object = digit.gameObject, Root = animator.gameObject, Particles = particles };
				digit.gameObject.SetActive(false);
			}

			var cameraObject = new GameObject("ReSekaiCountdownCamera");
			cameraObject.transform.SetParent(holder, false);
			viewCamera = cameraObject.AddComponent<Camera>();
			viewCamera.orthographic = true;
			viewCamera.orthographicSize = 5f;
			viewCamera.nearClipPlane = -10f;
			viewCamera.farClipPlane = 10f;
			viewCamera.clearFlags = CameraClearFlags.SolidColor;
			viewCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
			viewCamera.cullingMask = 1 << Layer;
			viewCamera.allowHDR = false;
			viewCamera.allowMSAA = false;
			viewCamera.useOcclusionCulling = false;
			viewCamera.enabled = false;
			UniversalAdditionalCameraData data = viewCamera.GetUniversalAdditionalCameraData();
			data.renderPostProcessing = false;
			data.renderShadows = false;
			data.requiresColorOption = CameraOverrideOption.Off;
			data.requiresDepthOption = CameraOverrideOption.Off;
			data.antialiasing = AntialiasingMode.None;
			blend = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
			return true;
		}

		private void EnsureTarget()
		{
			// The screen's shape; no taller than 1440 (the numbers are soft art anyway).
			float shrink = Mathf.Min(1f, 1440f / Mathf.Max(1, Screen.height));
			int width = Mathf.Max(16, Mathf.RoundToInt(Screen.width * shrink));
			int height = Mathf.Max(16, Mathf.RoundToInt(Screen.height * shrink));
			if (target != null && target.width == width && target.height == height) return;
			if (target != null)
			{
				viewCamera.targetTexture = null;
				target.Release();
				Destroy(target);
			}
			target = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32) { name = "ReSekaiCountdown" };
			viewCamera.targetTexture = target;
			viewCamera.aspect = (float)width / height;
		}

		private static void PlaySound()
		{
			if (!SingletonMonoBehaviour<Sekai.SoundManager>.ExistsInstance) return;
			Sekai.SoundManager sound = SingletonMonoBehaviour<Sekai.SoundManager>.Instance;
			if (!sound.ExistsCueName(Cue)) return;
			// The player is paused: without the hold the beep would wait for the song (see ReSekaiAudio.HoldAllBut).
			ReSekaiAudio.HoldAllBut(Cue);
			sound.PlaySEOneShot(Cue);
		}

		private void OnDestroy()
		{
			ReSekaiAudio.ReleaseHold();
			if (target != null)
			{
				target.Release();
				Destroy(target);
			}
			if (blend != null) Destroy(blend);
		}
	}
}
