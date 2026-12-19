using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReSekai
{
	/// <summary>
	/// Switches off what only works on a flat picture, for renders that are stitched together or seen in a headset
	/// (panorama recording, VR): a global volume above the live's own turns the screen-space effects off, stage lens
	/// flares are disabled, and particles that face the picture plane face the camera position instead, so they agree
	/// across seams and between the eyes.
	/// </summary>
	public sealed class ReSekaiFlatEffectsOff : IDisposable
	{
		private readonly List<ParticleSystemRenderer> turned = new List<ParticleSystemRenderer>();
		private readonly List<Behaviour> flaresOff = new List<Behaviour>();
		private GameObject overrideObject;
		private VolumeProfile overrideProfile;

		private static ReSekaiFlatEffectsOff rendering;

		/// <summary>Such a render is under way (for a pipeline that does not use volumes: SekaiCL's).</summary>
		public static bool Active => rendering != null;
		/// <summary>Such a render is under way, and it is one without bloom.</summary>
		public static bool WithoutBloom => rendering != null && rendering.BloomOff != null && rendering.BloomOff.intensity.overrideState;

		/// <summary>Bloom forced off while its intensity's override state is on (off unless switched on).</summary>
		public Sekai.Rendering.Components.LegacyBloom BloomOff { get; private set; }

		/// <param name="layer">The camera's layer, so its volume mask sees the override.</param>
		public ReSekaiFlatEffectsOff(int layer)
		{
			overrideProfile = ScriptableObject.CreateInstance<VolumeProfile>();
			overrideProfile.hideFlags = HideFlags.HideAndDontSave;
			overrideProfile.Add<Sekai.Rendering.Components.PostProcessV2.Vignette>().intensity.Override(0f);
			BloomOff = overrideProfile.Add<Sekai.Rendering.Components.LegacyBloom>();
			BloomOff.intensity.Override(0f);
			BloomOff.intensity.overrideState = false;
			overrideProfile.Add<Sekai.Rendering.Components.IncidentLight>().incidentLightUse.Override(false);
			overrideProfile.Add<Sekai.Rendering.Components.DirectionalBlur>().blurStrength.Override(0f);
			overrideProfile.Add<Sekai.Rendering.Components.ScreenDistortion>().IntensityAmount.Override(0f);
			var neutral = new Color(0.5f, 0.5f, 0.5f, 1f);
			var overlay = overrideProfile.Add<Sekai.Rendering.Components.LightOverlay>();
			overlay.brightColor.Override(neutral);
			overlay.darkColor.Override(neutral);
			var aberration = overrideProfile.Add<sekai_rendering.Runtime.Components.ChromaticAberration>();
			aberration.OffsetR.Override(Vector2.zero);
			aberration.OffsetG.Override(Vector2.zero);
			aberration.OffsetB.Override(Vector2.zero);
			aberration.ScaleR.Override(0f);
			aberration.ScaleG.Override(0f);
			aberration.ScaleB.Override(0f);
			overrideProfile.Add<UnityEngine.Rendering.Universal.Vignette>().intensity.Override(0f);
			overrideProfile.Add<UnityEngine.Rendering.Universal.ChromaticAberration>().intensity.Override(0f);
			overrideProfile.Add<UnityEngine.Rendering.Universal.LensDistortion>().intensity.Override(0f);
			overrideProfile.Add<UnityEngine.Rendering.Universal.MotionBlur>().intensity.Override(0f);
			overrideProfile.Add<UnityEngine.Rendering.Universal.PaniniProjection>().distance.Override(0f);
			overrideProfile.Add<UnityEngine.Rendering.Universal.DepthOfField>().mode.Override(UnityEngine.Rendering.Universal.DepthOfFieldMode.Off);

			overrideObject = new GameObject("ReSekaiFlatEffectsOff") { layer = layer, hideFlags = HideFlags.DontSave };
			var volume = overrideObject.AddComponent<Volume>();
			volume.isGlobal = true;
			volume.priority = 1000000f;
			volume.weight = 1f;
			volume.sharedProfile = overrideProfile;
		}

		/// <summary>Before the frame's renders. Flares are looked up every frame: the live turns stage lights on and off.</summary>
		public void Begin()
		{
			rendering = this;
			foreach (var flare in UnityEngine.Object.FindObjectsOfType<Sekai.Rendering.LensFlareSettings>())
			{
				if (!flare.enabled) continue;
				flare.enabled = false;
				flaresOff.Add(flare);
			}
			turned.Clear();
			foreach (var renderer in UnityEngine.Object.FindObjectsOfType<ParticleSystemRenderer>())
			{
				if (renderer.alignment != ParticleSystemRenderSpace.View || renderer.renderMode == ParticleSystemRenderMode.Stretch) continue;
				renderer.alignment = ParticleSystemRenderSpace.Facing;
				turned.Add(renderer);
			}
		}

		/// <summary>After the frame's renders: the particles face the picture plane again for the player's own render.</summary>
		public void End()
		{
			if (rendering == this) rendering = null;
			foreach (ParticleSystemRenderer renderer in turned)
			{
				if (renderer != null) renderer.alignment = ParticleSystemRenderSpace.View;
			}
			turned.Clear();
		}

		public void Dispose()
		{
			End();
			foreach (Behaviour flare in flaresOff)
			{
				if (flare != null) flare.enabled = true;
			}
			flaresOff.Clear();
			if (overrideObject != null) UnityEngine.Object.Destroy(overrideObject);
			overrideObject = null;
			if (overrideProfile != null)
			{
				foreach (VolumeComponent component in overrideProfile.components)
				{
					if (component != null) UnityEngine.Object.Destroy(component);
				}
				UnityEngine.Object.Destroy(overrideProfile);
			}
			overrideProfile = null;
			BloomOff = null;
		}
	}
}
