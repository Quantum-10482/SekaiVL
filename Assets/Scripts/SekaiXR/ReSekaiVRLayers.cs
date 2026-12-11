// Ported from upstream v2.4.3 ReSekaiVRLayers.cs (engine-agnostic layer hiding). ReSekaiEffectMark (v2.4.3 only)
// dropped — not in this 2.4.1 fork; particle/EffectController cover effects. Used by the Quest world menu.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReSekai
{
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

	public sealed class ReSekaiVRLayers
	{
		public const string Pref = "VR_HIDDEN_LAYERS";
		public static readonly ReSekaiVRLayer[] Order = { ReSekaiVRLayer.Characters, ReSekaiVRLayer.Effects, ReSekaiVRLayer.Audience, ReSekaiVRLayer.Stage, ReSekaiVRLayer.Screens };
		public static readonly string[] Labels = { "角色", "特效", "观众", "舞台", "舞台屏幕" };
		public static readonly string[] Notes = { "角色和手里的道具", "粒子、光斑和演出特效", "远处的观众和应援棒", "舞台模型、灯光和背景", "舞台上播放画面的屏幕" };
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

		public ReSekaiVRLayers(Transform root)
		{
			this.root = root;
			hidden = (ReSekaiVRLayer)PlayerPrefs.GetInt(Pref, 0) & All;
		}

		public static ReSekaiVRLayer All => ReSekaiVRLayer.Characters | ReSekaiVRLayer.Effects | ReSekaiVRLayer.Audience | ReSekaiVRLayer.Stage | ReSekaiVRLayer.Screens;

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
		public int CountOf(ReSekaiVRLayer layer) => counts[Array.IndexOf(Order, layer)];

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

		private void Scan(int cullingMask)
		{
			toHide.Clear();
			claimed.Clear();
			Array.Clear(counts, 0, counts.Length);
			foreach (var monitor in UnityEngine.Object.FindObjectsOfType<Sekai.Core.LiveMonitor>(true))
			{
				if (monitor.TryGetComponent(out Renderer r)) Claim(r, 4);
			}
			foreach (var p in UnityEngine.Object.FindObjectsOfType<ParticleSystemRenderer>(true)) Claim(p, 1);
			foreach (var e in UnityEngine.Object.FindObjectsOfType<Sekai.Core.VirtualLive.EffectController>(true)) ClaimUnder(e.gameObject, 1);
			foreach (var f in UnityEngine.Object.FindObjectsOfType<Sekai.Core.MeshFlareParaController>(true)) ClaimUnder(f.gameObject, 1);
			foreach (var m in UnityEngine.Object.FindObjectsOfType<Sekai.Core.VirtualLive.PerformerModel>(true)) ClaimUnder(m.gameObject, 0);
			foreach (var m in UnityEngine.Object.FindObjectsOfType<Sekai.Core.CharacterModel>(true)) ClaimUnder(m.gameObject, 0);
			foreach (var m in UnityEngine.Object.FindObjectsOfType<Sekai.Core.MusicItemModel>(true)) ClaimUnder(m.gameObject, 0);
			foreach (var a in UnityEngine.Object.FindObjectsOfType<Sekai.Core.VirtualLive.FarAvatarGroup>(true)) ClaimUnder(a.gameObject, 2);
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
