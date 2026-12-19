using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReSekai
{
	/// <summary>What the VR picture can leave out, one bit each.</summary>
	[Flags]
	public enum ReSekaiVRLayer
	{
		None = 0,
		Characters = 1,
		Effects = 2,
		Audience = 4,
		Stage = 8,
		Screens = 16,
	}

	/// <summary>
	/// The parts of the live the VR picture leaves out, as the player picked them: performers, effects, audience, stage,
	/// stage screens. Only the eye renders leave them out: <see cref="Begin"/> stops their renderers from drawing (and
	/// from casting shadows) right before the eyes, <see cref="End"/> puts back exactly what it changed, so the stage
	/// screens' own cameras, the practice mode's hiding and recording are untouched.
	///
	/// Each renderer belongs to the first of these it lies under: a stage screen (LiveMonitor); an effect (any
	/// particle renderer, the live's effect objects, the timeline's effect instances, camera flares); a performer
	/// (character model, the item it holds, the MC's performer); the far audience with its penlights; everything else
	/// the live put under the player is the stage (its model, decorations, stage objects, light beams and backdrop).
	/// </summary>
	public sealed class ReSekaiVRLayers
	{
		public const string Pref = "VR_HIDDEN_LAYERS";
		public static readonly ReSekaiVRLayer[] Order = { ReSekaiVRLayer.Characters, ReSekaiVRLayer.Effects, ReSekaiVRLayer.Audience, ReSekaiVRLayer.Stage, ReSekaiVRLayer.Screens };
		public static readonly string[] Labels = { "角色", "特效", "观众", "舞台", "舞台屏幕" };
		public static readonly string[] Notes = { "角色和手里的道具", "粒子、光斑和演出特效", "远处的观众和应援棒", "舞台模型、灯光和背景", "舞台上播放画面的屏幕" };
		/// <summary>The remote control's names, in <see cref="Order"/>.</summary>
		public static readonly string[] Keys = { "characters", "effects", "audience", "stage", "screens" };

		private const float ScanInterval = 0.5f;

		private readonly Transform root;
		private ReSekaiVRLayer hidden;
		private float nextScan;
		private readonly List<Renderer> toHide = new List<Renderer>();
		private readonly HashSet<Renderer> claimed = new HashSet<Renderer>();
		private readonly List<Renderer> scratch = new List<Renderer>();
		private readonly List<Renderer> turnedOff = new List<Renderer>();
		private readonly List<ShadowCastingMode> castModes = new List<ShadowCastingMode>();
		private readonly int[] counts = new int[Order.Length];

		/// <param name="root">The player: the live puts its stage, performers and audience under it.</param>
		public ReSekaiVRLayers(Transform root)
		{
			this.root = root;
			hidden = (ReSekaiVRLayer)PlayerPrefs.GetInt(Pref, 0) & All;
		}

		public static ReSekaiVRLayer All => ReSekaiVRLayer.Characters | ReSekaiVRLayer.Effects | ReSekaiVRLayer.Audience | ReSekaiVRLayer.Stage | ReSekaiVRLayer.Screens;

		/// <summary>The parts left out; kept for the next time.</summary>
		public ReSekaiVRLayer Hidden
		{
			get => hidden;
			set
			{
				value &= All;
				if (value == hidden) return;
				hidden = value;
				PlayerPrefs.SetInt(Pref, (int)value);
				nextScan = 0f;
			}
		}

		public bool IsShown(ReSekaiVRLayer layer) => (hidden & layer) == 0;

		public void SetShown(ReSekaiVRLayer layer, bool shown) => Hidden = shown ? hidden & ~layer : hidden | layer;

		/// <summary>Renderers found in each part at the last look (in <see cref="Order"/>), for the remote control.</summary>
		public int CountOf(ReSekaiVRLayer layer) => counts[Array.IndexOf(Order, layer)];

		/// <summary>Right before the eyes: what is left out stops drawing. Looks the parts up again twice a second.</summary>
		public void Begin(int cullingMask)
		{
			if (hidden == ReSekaiVRLayer.None) return;
			if (Time.unscaledTime >= nextScan)
			{
				nextScan = Time.unscaledTime + ScanInterval;
				Scan(cullingMask);
			}
			foreach (Renderer r in toHide)
			{
				if (r == null || r.forceRenderingOff) continue;
				r.forceRenderingOff = true;
				turnedOff.Add(r);
				castModes.Add(r.shadowCastingMode);
				r.shadowCastingMode = ShadowCastingMode.Off;
			}
		}

		/// <summary>Right after the eyes: everything <see cref="Begin"/> turned off draws again.</summary>
		public void End()
		{
			for (int i = 0; i < turnedOff.Count; i++)
			{
				Renderer r = turnedOff[i];
				if (r == null) continue;
				r.forceRenderingOff = false;
				r.shadowCastingMode = castModes[i];
			}
			turnedOff.Clear();
			castModes.Clear();
		}

		/// <summary>The app's own components that mark a layer (ReSekaiPlayerApp).</summary>
		private void ClaimTypes(Type[] types, int layer)
		{
			foreach (Type type in types)
			{
				foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(type, true)) ClaimUnder(((Component)o).gameObject, layer);
			}
		}

		private void Scan(int cullingMask)
		{
			toHide.Clear();
			claimed.Clear();
			Array.Clear(counts, 0, counts.Length);
			// Screens: the renderer the monitor component draws on.
			foreach (var monitor in UnityEngine.Object.FindObjectsOfType<Sekai.Core.LiveMonitor>(true))
			{
				if (monitor.TryGetComponent(out Renderer r)) Claim(r, 4);
			}
			// Screens without that component: the stage's renderers that draw with one of the app's film shaders.
			if (root != null && ReSekaiPlayerApp.ScreenShaders.Length > 0)
			{
				scratch.Clear();
				root.GetComponentsInChildren(true, scratch);
				foreach (Renderer r in scratch)
				{
					Material m = r.sharedMaterial;
					if (m == null || m.shader == null) continue;
					string name = m.shader.name;
					if (Array.Exists(ReSekaiPlayerApp.ScreenShaders, s => name.StartsWith(s, StringComparison.Ordinal))) Claim(r, 4);
				}
			}
			// Effects: timeline instances start at the scene root, so these are looked up over the whole scene.
			foreach (var p in UnityEngine.Object.FindObjectsOfType<ParticleSystemRenderer>(true)) Claim(p, 1);
			ClaimTypes(ReSekaiPlayerApp.EffectTypes, 1);
			foreach (var e in UnityEngine.Object.FindObjectsOfType<ReSekaiEffectMark>(true)) ClaimUnder(e.gameObject, 1);
			foreach (var f in UnityEngine.Object.FindObjectsOfType<Sekai.Core.MeshFlareParaController>(true)) ClaimUnder(f.gameObject, 1);
			// Performers, with what they hold; an effect on a performer stays an effect (claimed above).
			ClaimTypes(ReSekaiPlayerApp.PerformerTypes, 0);
			foreach (var m in UnityEngine.Object.FindObjectsOfType<Sekai.Core.CharacterModel>(true)) ClaimUnder(m.gameObject, 0);
			foreach (var m in UnityEngine.Object.FindObjectsOfType<Sekai.Core.MusicItemModel>(true)) ClaimUnder(m.gameObject, 0);
			ClaimTypes(ReSekaiPlayerApp.AudienceTypes, 2);
			// The stage: whatever else under the player the eyes would draw (not the HUD's own views).
			if (root != null)
			{
				scratch.Clear();
				root.GetComponentsInChildren(true, scratch);
				foreach (Renderer r in scratch)
				{
					if ((cullingMask & (1 << r.gameObject.layer)) != 0) Claim(r, 3);
				}
			}
			scratch.Clear();
		}

		private void ClaimUnder(GameObject owner, int index)
		{
			scratch.Clear();
			owner.GetComponentsInChildren(true, scratch);
			foreach (Renderer r in scratch) Claim(r, index);
		}

		private void Claim(Renderer r, int index)
		{
			if (r == null || !claimed.Add(r)) return;
			counts[index]++;
			if ((hidden & Order[index]) != 0) toHide.Add(r);
		}
	}
}
