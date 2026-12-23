using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Sekai.LivePerformance
{
	[global::UnityEngine.Timeline.TrackColorAttribute(0.855f, 0.8623f, 0.87f)]
	[global::UnityEngine.Timeline.TrackClipTypeAttribute(typeof(EffectClip))]
	public class EffectTrack : global::UnityEngine.Timeline.TrackAsset
	{
		private global::System.Collections.Generic.Dictionary<int, global::UnityEngine.GameObject> effectInstances = new global::System.Collections.Generic.Dictionary<int, global::UnityEngine.GameObject>();

		public override global::UnityEngine.Playables.Playable CreateTrackMixer(global::UnityEngine.Playables.PlayableGraph graph, global::UnityEngine.GameObject go, int inputCount)
		{
			DestroyEffects();
			foreach (global::UnityEngine.Timeline.TimelineClip clip in GetClips())
			{
				RenameClipDisplayName(clip);
				global::UnityEngine.Object asset = clip.asset;
				CreateEffectObject((asset is null || !(asset is EffectClip)) ? null : (asset as EffectClip));
			}
			return global::UnityEngine.Playables.ScriptPlayable<global::Sekai.LivePerformance.EffectMixerBehaviour>.Create(graph, inputCount);
		}

		private void CreateEffectObject(EffectClip clip)
		{
			global::UnityEngine.GameObject prefab = clip.template.prefab;
			if (!(prefab == null))
			{
				int instanceID = prefab.GetInstanceID();
				global::UnityEngine.GameObject gameObject;
				if (effectInstances.TryGetValue(instanceID, out var value))
				{
					gameObject = value;
				}
				else
				{
					prefab.SetActive(value: false);
					gameObject = global::UnityEngine.Object.Instantiate(prefab, (UnityEngine.Transform)null);
					gameObject.hideFlags = global::UnityEngine.HideFlags.DontSave;
					// Left at the scene root until it plays: marked so the VR layers find it among the effects.
					gameObject.AddComponent<global::ReSekai.ReSekaiEffectMark>();
					effectInstances[instanceID] = gameObject;
				}
				clip.EffectObject = gameObject;
			}
		}

		public void DestroyEffects()
		{
			foreach (global::System.Collections.Generic.KeyValuePair<int, global::UnityEngine.GameObject> effectInstance in effectInstances)
			{
				global::UnityEngine.Object.Destroy(effectInstance.Value);
			}
			effectInstances.Clear();
		}

		private void RenameClipDisplayName(global::UnityEngine.Timeline.TimelineClip clip)
		{
			EffectBehaviour behaviour = (clip.asset as EffectClip).Behaviour;
			if (behaviour != null)
			{
				if (!(behaviour.prefab != null))
				{
					clip.displayName = "no effect";
					return;
				}
				int characterID = behaviour.characterID;
				if ((uint)characterID >> 31 << 31 == 0)
				{
					clip.displayName = $"[{characterID}] {behaviour.prefab.name}";
				}
				else
				{
					clip.displayName = behaviour.prefab.name;
				}
			}
			else
			{
				clip.displayName = "no effect";
			}
		}
	}
}
