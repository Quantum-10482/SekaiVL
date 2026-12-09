using System;
using System.Collections.Generic;
using UnityEngine;

namespace ReSekai
{
	public enum ReSekaiPanoramaKind { None, Mono360, Mono180, Stereo180, Stereo360 }

	/// <summary>
	/// Panorama recording: every frame the camera renders several perspective views from its position (cube faces, or for
	/// 360° 3D narrow strips around the circle with the eyes turned along), and each view is copied into its part of an
	/// equirectangular frame (Resources/resekai/panorama). The picture is level and faces the camera's heading.
	/// Effects drawn in screen space (vignette, flares, distortion, radial blur) would repeat in every view, so they are
	/// off for the recording; billboard particles turn to the camera position instead of the view plane so they meet at
	/// the seams. The game's bloom works on a 256-pixel-high copy of each view, so a narrow 360° 3D strip would smear it
	/// across its whole width (visible bands): the strips render without bloom and get the glow of one-eyed cube faces
	/// (rendered with and without bloom, the difference added).
	/// </summary>
	public sealed class ReSekaiPanorama : IDisposable
	{
		public static readonly ReSekaiPanoramaKind[] Kinds =
			{ ReSekaiPanoramaKind.None, ReSekaiPanoramaKind.Mono360, ReSekaiPanoramaKind.Mono180, ReSekaiPanoramaKind.Stereo180, ReSekaiPanoramaKind.Stereo360 };
		public static readonly string[] KindLabels = { "普通", "360°", "180°", "VR180 3D", "360° 3D" };
		/// <summary>Remote control names, in the order of <see cref="Kinds"/>.</summary>
		public static readonly string[] Keys = { "none", "360", "180", "vr180", "360_3d" };

		/// <summary>Distance between the eyes in metres (scene units).</summary>
		public const float DefaultIpd = 0.064f;

		// Views reach this far past their own part, so bloom and SMAA see the same neighbourhood on both sides of a seam.
		private const float FaceHalfFov = 55f;
		private const float CapHalfFov = 45f;
		private const int Strips = 24;
		// Strips render without bloom, so only SMAA needs a little context past their edges.
		private const float StripMargin = 3f;
		// The glow is soft: its faces render at half the resolution.
		private const float GlowScale = 0.5f;
		// 360° 3D: strips hold the eyes apart up to here and hand over to the (single-eye) caps towards the poles.
		private const float StripFadeStart = 55f;
		private const float StripFadeEnd = 65f;

		private static readonly Vector2Int[] Sizes360 = { new Vector2Int(3840, 1920), new Vector2Int(5760, 2880), new Vector2Int(7680, 3840) };
		private static readonly Vector2Int[] Sizes180 = { new Vector2Int(1920, 1920), new Vector2Int(2880, 2880), new Vector2Int(3840, 3840) };
		private static readonly Vector2Int[] SizesStereo360 = { new Vector2Int(3840, 3840), new Vector2Int(5760, 5760) };
		private static readonly string[] Labels360 = { "4K", "6K", "8K" };
		private static readonly string[] Labels180 = { "2K", "3K", "4K" };
		private static readonly string[] LabelsStereo360 = { "4K", "6K" };

		public static Vector2Int[] Sizes(ReSekaiPanoramaKind kind)
		{
			switch (kind)
			{
				case ReSekaiPanoramaKind.Mono180: return Sizes180;
				case ReSekaiPanoramaKind.Stereo360: return SizesStereo360;
				default: return Sizes360;
			}
		}

		public static string[] SizeLabels(ReSekaiPanoramaKind kind)
		{
			switch (kind)
			{
				case ReSekaiPanoramaKind.Mono180: return Labels180;
				case ReSekaiPanoramaKind.Stereo360: return LabelsStereo360;
				default: return Labels360;
			}
		}

		public static string Key(ReSekaiPanoramaKind kind) => Keys[Array.IndexOf(Kinds, kind)];

		public static bool IsStereo(ReSekaiPanoramaKind kind) => kind == ReSekaiPanoramaKind.Stereo180 || kind == ReSekaiPanoramaKind.Stereo360;

		public static bool IsHalf(ReSekaiPanoramaKind kind) => kind == ReSekaiPanoramaKind.Mono180 || kind == ReSekaiPanoramaKind.Stereo180;

		/// <summary>The tag VR players (Skybox, DeoVR, Quest TV) read from the file name.</summary>
		public static string FileTag(ReSekaiPanoramaKind kind)
		{
			switch (kind)
			{
				case ReSekaiPanoramaKind.Mono360: return "_360";
				case ReSekaiPanoramaKind.Mono180: return "_180";
				case ReSekaiPanoramaKind.Stereo180: return "_LR_180";
				case ReSekaiPanoramaKind.Stereo360: return "_TB_360";
				default: return string.Empty;
			}
		}

		/// <summary>What the layout is, for the confirmation dialog.</summary>
		public static string Describe(ReSekaiPanoramaKind kind)
		{
			switch (kind)
			{
				case ReSekaiPanoramaKind.Mono360: return "360° 全景（单眼，2:1）";
				case ReSekaiPanoramaKind.Mono180: return "180° 半景（单眼，1:1）";
				case ReSekaiPanoramaKind.Stereo180: return "VR180 3D（左右眼并排，各 180°）";
				case ReSekaiPanoramaKind.Stereo360: return "360° 3D（左眼在上、右眼在下）";
				default: return "普通画面";
			}
		}

		private struct View
		{
			public Quaternion Rotation;
			public Vector3 Eye;
			public float TanX;
			public float TanY;
			public Vector2Int Size;
			public int Mode;
			public Vector4 Region;
			public Vector4 OutRect;
			public Vector4 Sphere;
			/// <summary>Rendered with the game's bloom (only 360° 3D turns it off).</summary>
			public bool Bloom;
			/// <summary>0 the output, 1 the glow layer with bloom, 2 the glow layer without.</summary>
			public int Layer;
		}

		private readonly ReSekaiPanoramaKind kind;
		private readonly int width;
		private readonly int height;
		private readonly int msaa;
		private readonly int samples;
		private readonly List<View> views = new List<View>();
		private readonly Dictionary<Vector2Int, RenderTexture> targets = new Dictionary<Vector2Int, RenderTexture>();
		private RenderTexture output;
		private RenderTexture glowWith;
		private RenderTexture glowWithout;
		private ReSekaiFlatEffectsOff flat;
		private Material material;

		/// <summary>Camera renders per output frame (the player's own render not counted).</summary>
		public int RendersPerFrame { get; private set; }

		/// <summary>The largest view, already scaled.</summary>
		public Vector2Int LargestView { get; private set; }

		/// <param name="renderScale">Supersampling of every view (1 = the output's own sharpness at the view centres).</param>
		public ReSekaiPanorama(ReSekaiPanoramaKind kind, int width, int height, float renderScale, int msaa, float ipd)
		{
			if (kind == ReSekaiPanoramaKind.None) throw new ArgumentException("not a panorama", nameof(kind));
			this.kind = kind;
			this.width = width;
			this.height = height;
			this.msaa = msaa;
			samples = Mathf.Clamp(Mathf.CeilToInt(renderScale - 0.01f), 1, 3);
			BuildViews(Mathf.Max(1f, renderScale), Mathf.Max(0f, ipd));
		}

		/// <summary>The largest view at render scale 1, for fitting the quality to the GPU before the recording starts.</summary>
		public static Vector2Int BaseViewSize(ReSekaiPanoramaKind kind, int width, int height)
		{
			return new ReSekaiPanorama(kind, width, height, 1f, 1, 0f).LargestView;
		}

		public static int RenderCount(ReSekaiPanoramaKind kind, int width, int height)
		{
			return kind == ReSekaiPanoramaKind.None ? 1 : new ReSekaiPanorama(kind, width, height, 1f, 1, DefaultIpd).RendersPerFrame;
		}

		/// <summary>Renders every view of this frame and returns the equirectangular picture (valid until the next call).</summary>
		public RenderTexture Render(Camera camera)
		{
			EnsureResources(camera);
			Transform t = camera.transform;
			Vector3 savedPosition = t.position;
			Quaternion savedRotation = t.rotation;
			float savedFov = camera.fieldOfView;
			RenderTexture savedTarget = camera.targetTexture;
			Quaternion heading = Quaternion.Euler(0f, savedRotation.eulerAngles.y, 0f);

			RenderTexture active = RenderTexture.active;
			foreach (RenderTexture layer in new[] { output, glowWith, glowWithout })
			{
				if (layer == null) continue;
				RenderTexture.active = layer;
				GL.Clear(false, true, Color.black);
			}
			RenderTexture.active = active;

			flat.Begin();
			try
			{
				material.SetVector("_VLOutputSize", new Vector4(width, height, 1f / width, 1f / height));
				material.SetVector("_VLParams", new Vector4(samples, 0f, 0f, 0f));
				for (int i = 0; i < views.Count; i++)
				{
					View view = views[i];
					RenderTexture target = targets[view.Size];
					if (i == 0 || !SameRender(views[i - 1], view))
					{
						flat.BloomOff.intensity.overrideState = !view.Bloom;
						camera.targetTexture = target;
						camera.ResetProjectionMatrix();
						camera.aspect = view.TanX / view.TanY;
						camera.fieldOfView = 2f * Mathf.Atan(view.TanY) * Mathf.Rad2Deg;
						t.SetPositionAndRotation(savedPosition + heading * view.Eye, heading * view.Rotation);
						camera.Render();
					}

					material.SetMatrix("_VLToView", Matrix4x4.Rotate(Quaternion.Inverse(view.Rotation)));
					material.SetVector("_VLTan", new Vector4(view.TanX, view.TanY, 0f, 0f));
					material.SetVector("_VLOutRect", view.OutRect);
					material.SetVector("_VLSphere", view.Sphere);
					material.SetVector("_VLRegion", view.Region);
					Graphics.Blit(target, view.Layer == 1 ? glowWith : view.Layer == 2 ? glowWithout : output, material, 0);
				}
				if (glowWith != null)
				{
					material.SetTexture("_VLGlowBase", glowWithout);
					foreach (Vector4 rect in EyeRects())
					{
						material.SetVector("_VLOutRect", rect);
						Graphics.Blit(glowWith, output, material, 1);
					}
				}
			}
			finally
			{
				flat.BloomOff.intensity.overrideState = false;
				t.SetPositionAndRotation(savedPosition, savedRotation);
				camera.fieldOfView = savedFov;
				camera.ResetAspect();
				camera.ResetProjectionMatrix();
				camera.targetTexture = savedTarget;
				flat.End();
			}
			return output;
		}

		public void Dispose()
		{
			flat?.Dispose();
			flat = null;
			foreach (RenderTexture target in targets.Values)
			{
				target.Release();
				UnityEngine.Object.Destroy(target);
			}
			targets.Clear();
			foreach (RenderTexture layer in new[] { output, glowWith, glowWithout })
			{
				if (layer == null) continue;
				layer.Release();
				UnityEngine.Object.Destroy(layer);
			}
			output = glowWith = glowWithout = null;
			if (material != null) UnityEngine.Object.Destroy(material);
			material = null;
		}

		// ------------------------------------------------------------------ views

		private void BuildViews(float scale, float ipd)
		{
			bool stereo = IsStereo(kind);
			int eyes = stereo ? 2 : 1;
			float lonHalf = IsHalf(kind) ? Mathf.PI / 2f : Mathf.PI;
			var sphere = new Vector4(-lonHalf, lonHalf, -Mathf.PI / 2f, Mathf.PI / 2f);
			if (kind == ReSekaiPanoramaKind.Stereo360)
			{
				// Top-bottom puts the left eye on top; output uv runs upwards.
				Vector4 left = new Vector4(0f, 0.5f, 1f, 0.5f), right = new Vector4(0f, 0f, 1f, 0.5f);
				float pixelsPerRadian = width / (2f * lonHalf) * scale;
				// The glow layers: one-eyed cube faces with and without bloom, over the whole sphere.
				float faceTan = Mathf.Tan(FaceHalfFov * Mathf.Deg2Rad);
				Vector2Int glowSize = Even(2f * faceTan * pixelsPerRadian * GlowScale);
				foreach (int layer in new[] { 1, 2 })
				{
					foreach (Quaternion face in Faces(false))
					{
						views.Add(new View
						{
							Rotation = face, Eye = Vector3.zero, TanX = faceTan, TanY = faceTan, Size = glowSize, Mode = 0,
							OutRect = new Vector4(0f, 0f, 1f, 1f), Sphere = sphere, Bloom = layer == 1, Layer = layer
						});
					}
				}
				// The caps are the same render for both eyes, and go in first: the strips are blended over them.
				AddCaps(left, right, sphere, pixelsPerRadian);
				AddStrips(left, sphere, pixelsPerRadian, -0.5f * ipd);
				AddStrips(right, sphere, pixelsPerRadian, 0.5f * ipd);
			}
			for (int eye = 0; eye < eyes && kind != ReSekaiPanoramaKind.Stereo360; eye++)
			{
				Vector4 rect = kind == ReSekaiPanoramaKind.Stereo180 ? new Vector4(eye * 0.5f, 0f, 0.5f, 1f) : new Vector4(0f, 0f, 1f, 1f);
				float pixelsPerRadian = width * rect.z / (2f * lonHalf);
				float side = stereo ? (eye == 0 ? -0.5f : 0.5f) * ipd : 0f;
				// A VR180 eye keeps its place for every face, like the two lenses of a VR180 camera.
				Vector3 eyeOffset = new Vector3(side, 0f, 0f);
				float tan = Mathf.Tan(FaceHalfFov * Mathf.Deg2Rad);
				Vector2Int size = Even(2f * tan * pixelsPerRadian * scale);
				foreach (Quaternion face in Faces(IsHalf(kind)))
				{
					views.Add(new View
					{
						Rotation = face, Eye = eyeOffset, TanX = tan, TanY = tan, Size = size,
						Mode = 0, Region = Vector4.zero, OutRect = rect, Sphere = sphere, Bloom = true
					});
				}
			}
			var largest = Vector2Int.zero;
			for (int i = 0; i < views.Count; i++)
			{
				View view = views[i];
				if ((long)view.Size.x * view.Size.y > (long)largest.x * largest.y) largest = view.Size;
				if (i == 0 || !SameRender(views[i - 1], view)) RendersPerFrame++;
			}
			LargestView = largest;
		}

		private static bool SameRender(View a, View b)
		{
			return a.Size == b.Size && a.Eye == b.Eye && a.Rotation == b.Rotation && a.TanX == b.TanX && a.TanY == b.TanY && a.Bloom == b.Bloom;
		}

		/// <summary>The rectangles of the eyes in the output (only used for 360° 3D's glow).</summary>
		private static IEnumerable<Vector4> EyeRects()
		{
			yield return new Vector4(0f, 0.5f, 1f, 0.5f);
			yield return new Vector4(0f, 0f, 1f, 0.5f);
		}

		private static IEnumerable<Quaternion> Faces(bool half)
		{
			yield return Quaternion.identity;
			yield return Quaternion.Euler(0f, 90f, 0f);
			yield return Quaternion.Euler(0f, -90f, 0f);
			yield return Quaternion.Euler(-90f, 0f, 0f);
			yield return Quaternion.Euler(90f, 0f, 0f);
			if (!half) yield return Quaternion.Euler(0f, 180f, 0f);
		}

		/// <summary>
		/// Omni-directional stereo: each strip of longitude is seen by an eye standing beside the centre, perpendicular
		/// to that strip's direction, so the eyes stay apart wherever the viewer turns. Towards the poles there is no
		/// such direction; one-eyed caps take over there, as is usual for 3D 360° video.
		/// </summary>
		private void AddCaps(Vector4 left, Vector4 right, Vector4 sphere, float pixelsPerRadian)
		{
			float capTan = Mathf.Tan(CapHalfFov * Mathf.Deg2Rad);
			Vector2Int capSize = Even(2f * capTan * pixelsPerRadian);
			float fadeStart = StripFadeStart * Mathf.Deg2Rad, fadeEnd = StripFadeEnd * Mathf.Deg2Rad;
			foreach (bool top in new[] { true, false })
			{
				foreach (Vector4 rect in new[] { left, right })
				{
					views.Add(new View
					{
						Rotation = Quaternion.Euler(top ? -90f : 90f, 0f, 0f), Eye = Vector3.zero, TanX = capTan, TanY = capTan, Size = capSize,
						Mode = top ? 2 : 3, Region = new Vector4(top ? 2f : 3f, 0f, fadeStart, fadeEnd), OutRect = rect, Sphere = sphere
					});
				}
			}
		}

		private void AddStrips(Vector4 rect, Vector4 sphere, float pixelsPerRadian, float side)
		{
			float fadeStart = StripFadeStart * Mathf.Deg2Rad, fadeEnd = StripFadeEnd * Mathf.Deg2Rad;
			float stripHalf = Mathf.PI / Strips;
			float tanX = Mathf.Tan(stripHalf + StripMargin * Mathf.Deg2Rad);
			float tanY = Mathf.Tan((StripFadeEnd + 5f) * Mathf.Deg2Rad);
			Vector2Int size = new Vector2Int(Even(2f * tanX * pixelsPerRadian).x, Even(2f * tanY * pixelsPerRadian).x);
			for (int i = 0; i < Strips; i++)
			{
				float yaw = -180f + (i + 0.5f) * 360f / Strips;
				Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
				views.Add(new View
				{
					Rotation = rotation, Eye = rotation * new Vector3(side, 0f, 0f), TanX = tanX, TanY = tanY, Size = size,
					Mode = 1, Region = new Vector4(1f, stripHalf, fadeStart, fadeEnd), OutRect = rect, Sphere = sphere
				});
			}
		}

		private static Vector2Int Even(float pixels)
		{
			int max = Mathf.Max(4096, SystemInfo.maxTextureSize);
			int n = Mathf.Clamp(Mathf.CeilToInt(pixels / 2f) * 2, 64, max);
			return new Vector2Int(n, n);
		}

		// ------------------------------------------------------------------ resources and scene changes

		private void EnsureResources(Camera camera)
		{
			if (material == null)
			{
				var shader = Resources.Load<Shader>("resekai/panorama");
				if (shader == null || !shader.isSupported) throw new InvalidOperationException("全景拼接着色器不可用");
				material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
			}
			if (output == null)
			{
				output = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { name = "ReSekaiPanorama" };
				output.Create();
				if (kind == ReSekaiPanoramaKind.Stereo360)
				{
					// Half the eye's size is plenty for a glow.
					glowWith = new RenderTexture(width / 2, height / 4, 0, RenderTextureFormat.ARGB32) { name = "ReSekaiPanoramaGlow" };
					glowWithout = new RenderTexture(width / 2, height / 4, 0, RenderTextureFormat.ARGB32) { name = "ReSekaiPanoramaGlowBase" };
					glowWith.Create();
					glowWithout.Create();
				}
			}
			foreach (View view in views)
			{
				if (targets.ContainsKey(view.Size)) continue;
				var target = new RenderTexture(view.Size.x, view.Size.y, 24, RenderTextureFormat.ARGB32)
				{
					name = "ReSekaiPanoramaView", antiAliasing = msaa
				};
				target.Create();
				targets[view.Size] = target;
			}
			if (flat == null) flat = new ReSekaiFlatEffectsOff(camera.gameObject.layer);
		}
	}
}
