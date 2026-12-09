using System;
using System.Collections.Generic;
using System.Linq;
using CP;
using DG.Tweening;
using ReSekai.Decompiler;
using Sekai.Core.Graphics;
using Sekai.Core.Setup3DUtility;
using Sekai.Live;
using Sekai.LivePerformance;
using Sekai.Rendering.Utility.System;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Sekai.Core.VirtualLive
{
	[global::System.SerializableAttribute]
	public class StageManager : IStageManager
	{
		private const int MaxAnimationLayer = 16;

		private VirtualLiveController controller;

		private StageObject stageObject;

		private global::Sekai.Core.CharacterModel[] characterModels = new global::Sekai.Core.CharacterModel[6];

		private global::System.Collections.Generic.List<global::UnityEngine.GameObject> stageObjectModels = new global::System.Collections.Generic.List<global::UnityEngine.GameObject>();

		private global::System.Collections.Generic.List<global::Sekai.Core.VirtualLive.EffectController> effects = new global::System.Collections.Generic.List<global::Sekai.Core.VirtualLive.EffectController>();

		private global::System.Collections.Generic.Dictionary<global::Sekai.Core.VirtualLive.StageAnimationTarget, global::CP.PlayableAnimator> playableAnimatorDict = new global::System.Collections.Generic.Dictionary<global::Sekai.Core.VirtualLive.StageAnimationTarget, global::CP.PlayableAnimator>();

		private global::System.Collections.Generic.Dictionary<global::Sekai.Core.VirtualLive.StageAnimationTarget, string[]> layerKeysDict = new global::System.Collections.Generic.Dictionary<global::Sekai.Core.VirtualLive.StageAnimationTarget, string[]>();

		private global::System.Collections.Generic.Dictionary<global::Sekai.Core.VirtualLive.StageAnimationTarget, global::Sekai.Core.VirtualLive.IRhythmEvent[]> playingAnimationDict = new global::System.Collections.Generic.Dictionary<global::Sekai.Core.VirtualLive.StageAnimationTarget, global::Sekai.Core.VirtualLive.IRhythmEvent[]>();

		private global::DG.Tweening.Tweener globalIntensityTween;

		private DG.Tweening.Tween stageAmbientTween;

		private global::DG.Tweening.Tweener brightnessIntensityTween;

		private global::DG.Tweening.Tweener globalSpotLightTween;

		private DG.Tweening.Tween[] characterAmbientTween = new DG.Tweening.Tween[6];

		private DG.Tweening.Tween[] characterRimTween = new DG.Tweening.Tween[6];

		private global::DG.Tweening.Tweener fogTween;

		private global::Sekai.Core.SekaiGlobalSettings globalSettings;

		private PerformanceEvent[] performanceEventArray;

		private global::Sekai.LiveData _liveData;

		private bool _isStageTakeOver;

		public global::UnityEngine.Transform Root { get; private set; }

		public global::Sekai.SekaiDirectionalLight DirectionalLight { get; private set; }

		public global::Sekai.SekaiAmbientLight AmbientLight { get; private set; }

		public global::Sekai.SekaiGlobalSpotLight GlobalSpotLight { get; private set; }

		public global::Sekai.Core.SekaiFlareLight FlareLight { get; private set; }

		public global::Sekai.Core.SekaiGlobalCharacterShadowLight CharacterShadowLight { get; private set; }

		public global::System.Collections.Generic.Dictionary<string, global::Sekai.Core.SekaiCharacterAmbientLight> CharacterAmbientLights { get; private set; } = new global::System.Collections.Generic.Dictionary<string, global::Sekai.Core.SekaiCharacterAmbientLight>();

		public global::System.Collections.Generic.Dictionary<string, global::Sekai.Core.SekaiCharacterRimLight> CharacterRimLights { get; private set; } = new global::System.Collections.Generic.Dictionary<string, global::Sekai.Core.SekaiCharacterRimLight>();

		private global::System.Collections.Generic.List<global::UnityEngine.Playables.PlayableDirector> _playableDirectors = new global::System.Collections.Generic.List<global::UnityEngine.Playables.PlayableDirector>();

		public global::Sekai.Core.MainCamera MainCamera { get; private set; }

		public global::Sekai.Core.SubCamera SubCamera { get; private set; }

		public global::UnityEngine.GameObject SubCameraRootObject { get; private set; }

		public StageModelData CurrentStageModel { get; private set; }

		public void Setup(VirtualLiveController controller, global::UnityEngine.Transform parent)
		{
			this.controller = controller;
			Root = new global::UnityEngine.GameObject("StageRoot").transform;
			global::UnityEngine.Transform transform = Root;
			float y = global::UnityEngine.Vector3.up.y;
			float z = global::UnityEngine.Vector3.up.z;
			float x = global::UnityEngine.Vector3.up.x;
			transform.localEulerAngles = new global::UnityEngine.Vector3
			{
				x = x * 180f,
				y = y * 180f,
				z = z * 180f
			};
			Root.SetParent(parent, worldPositionStays: false);
		}

		public void Load()
		{
			globalSettings = global::Sekai.Core.GraphicsUtility.CreateGlobalSettings(Root);
			globalSettings.FogColor = default;
			globalSettings.Quality = global::Sekai.Core.SekaiGlobalSettings.GraphicsQuality.High;
			global::UnityEngine.Transform transform = Root;
			playableAnimatorDict[StageAnimationTarget.StageModel] = transform.gameObject.AddComponent<global::CP.PlayableAnimator>();
			playableAnimatorDict[StageAnimationTarget.StageModel].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
			global::UnityEngine.Transform transform2 = Root;
			playableAnimatorDict[StageAnimationTarget.StageDecorationModel1] = transform2.gameObject.AddComponent<global::CP.PlayableAnimator>();
			playableAnimatorDict[StageAnimationTarget.StageDecorationModel1].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
			global::UnityEngine.Transform transform3 = Root;
			playableAnimatorDict[StageAnimationTarget.StageDecorationModel2] = transform3.gameObject.AddComponent<global::CP.PlayableAnimator>();
			playableAnimatorDict[StageAnimationTarget.StageDecorationModel2].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
			global::UnityEngine.Transform transform4 = Root;
			playableAnimatorDict[StageAnimationTarget.StageDecorationModel3] = transform4.gameObject.AddComponent<global::CP.PlayableAnimator>();
			playableAnimatorDict[StageAnimationTarget.StageDecorationModel3].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
			global::UnityEngine.Transform transform5 = Root;
			playableAnimatorDict[StageAnimationTarget.ExtensionModel] = transform5.gameObject.AddComponent<global::CP.PlayableAnimator>();
			playableAnimatorDict[StageAnimationTarget.ExtensionModel].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
			SetupLightObject();
			SetupStageObject();
			SetupCameraObject();
			global::CP.GameObjectUtility.ChangeLayer(Root.gameObject, global::Sekai.LayerID.LiveMV, includeChildren: true);
		}

		private void SetupStageObject()
		{
			global::System.Collections.Generic.List<global::Sekai.Core.VirtualLive.StageModelData> stageModelDataList = controller.BootData.StageModelDataList;
			if (stageModelDataList.Count >= 1)
			{
				StageObject stageObject = SpawnStage(stageModelDataList[0], null, null, useMcExtension: false);
			}
		}

		private void SetupLightObject()
		{
			DirectionalLight = global::Sekai.Core.GraphicsUtility.CreateDirectionalLight(Root).GetComponent<global::Sekai.SekaiDirectionalLight>();
			AmbientLight = global::Sekai.Core.GraphicsUtility.CreateAmbientLight(Root);
			GlobalSpotLight = global::Sekai.Core.GraphicsUtility.CreateGlobalSpotLight(Root);
			GlobalSpotLight.SetEnabled(isEnable: true);
			int num = 0;
			while (true)
			{
				string key = "Character" + num + "AmbientLight";
				global::Sekai.Core.SekaiCharacterAmbientLight component = global::Sekai.Core.GraphicsUtility.CreateCharacterAmbientLight(parent: Root, id: num).GetComponent<global::Sekai.Core.SekaiCharacterAmbientLight>();
				CharacterAmbientLights.Add(key, component);
				string key2 = "Character" + num + "RimLight";
				global::Sekai.Core.SekaiCharacterRimLight component2 = global::Sekai.Core.GraphicsUtility.CreateCharacterRimLight(Root).GetComponent<global::Sekai.Core.SekaiCharacterRimLight>();
				component2.Setup(num, null, 1f);
				CharacterRimLights.Add(key2, component2);
				if (num + 1 >= 6)
				{
					break;
				}
				num++;
			}
			FlareLight = global::Sekai.Core.GraphicsUtility.CreateFlareLight(Root);
			CharacterShadowLight = global::Sekai.Core.GraphicsUtility.CreateGlobalCharacterShadowLight(Root);
		}

		public void Unload()
		{
			Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.OnChangedMonitorStatus = null;
			global::Sekai.Core.Setup3DUtility.SetupCameraUtility.ReleaseCameraRenderTextures();
		}

		public void SetMonitorResolution(int width, int height)
		{
			if (SubCamera == null || SubCamera.CurrentCamera == null) return;
			width = global::UnityEngine.Mathf.Clamp(width, 256, 4096);
			height = global::UnityEngine.Mathf.Clamp(height, 128, 2160);
			// Resize both monitor feeds; releasing the main one without recreating it blanks the stage screens.
			global::UnityEngine.Camera mainMonitorCamera = MainCamera != null ? MainCamera.GetComponentInChildren<global::UnityEngine.Camera>(includeInactive: true) : null;
			if (mainMonitorCamera != null)
			{
				global::Sekai.Core.Setup3DUtility.SetupCameraUtility.SetupMainCameraRenderTexture(mainMonitorCamera, width, height, 24);
			}
			global::Sekai.Core.Setup3DUtility.SetupCameraUtility.CreateSubCameraRenderTexture(global::Sekai.Core.SubCameraResolution.Custom, width, height);
			global::Sekai.Core.Setup3DUtility.SetupCameraUtility.SetSubCameraRenderTarget(SubCamera.CurrentCamera);
		}

		private void SetupCameraObject()
		{
			MainCamera = global::Sekai.Core.CameraUtility.CreateVLMainCamera(Root).GetComponent<global::Sekai.Core.MainCamera>();
			MainCamera.Setup(5, global::Sekai.Core.Graphics.RenderingQuality.High);
			SubCameraRootObject = global::Sekai.Core.CameraUtility.CreateSubCamera(Root);
			SubCameraRootObject.transform.Rotate(0f, 180f, 0f);
			SubCamera = SubCameraRootObject.GetComponentInChildren<global::Sekai.Core.SubCamera>();
			SubCamera.Setup(10);
			SubCamera.Quality = global::Sekai.Core.Graphics.RenderingQuality.High;
			global::Sekai.Core.Setup3DUtility.SetupCameraUtility.CreateSubCameraRenderTexture(global::Sekai.Core.SubCameraResolution.Custom, 1024, 512);
			global::Sekai.Core.Setup3DUtility.SetupCameraUtility.SetSubCameraRenderTarget(SubCamera.CurrentCamera);
			MainCamera.gameObject.SetActive(Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.IsMonitorExist(global::Sekai.Core.LiveMonitor.ImageType.MainCamera));
			SubCamera.gameObject.SetActive(Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.IsMonitorExist(global::Sekai.Core.LiveMonitor.ImageType.SubCamera));
			Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.OnChangedMonitorStatus = () =>
			{
				MainCamera.gameObject.SetActive(Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.IsMonitorExist(global::Sekai.Core.LiveMonitor.ImageType.MainCamera));
				SubCamera.gameObject.SetActive(Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.IsMonitorExist(global::Sekai.Core.LiveMonitor.ImageType.SubCamera));
			};
		}

		public StageObject SpawnStage(StageModelData stageModelData, LivePerformanceManager livePerformanceManager, global::Sekai.LivePerformance.VirtualLiveAddonSettings addonSettings, bool useMcExtension)
		{
			UnspawnStage();
			global::System.Collections.Generic.Dictionary<int, global::Sekai.LiveCharacterModelData> characterModelDataDict = controller.BootData.CharacterModelDataDict;
			global::Sekai.Core.CharacterAdjuster.CharacterAdjustData[] array = new global::Sekai.Core.CharacterAdjuster.CharacterAdjustData[characterModelDataDict.Count];
			using (global::System.Collections.Generic.IEnumerator<global::System.Collections.Generic.KeyValuePair<int, global::Sekai.LiveCharacterModelData>> enumerator = characterModelDataDict.OrderBy((global::System.Collections.Generic.KeyValuePair<int, global::Sekai.LiveCharacterModelData> x) => x.Key).GetEnumerator())
			{
				long num = 0L;
				int num2 = 0;
				while (enumerator.MoveNext())
				{
					global::Sekai.MasterGameCharacter character = enumerator.Current.Value.Character;
					global::Sekai.Core.CharacterAdjuster.CharacterAdjustData characterAdjustData = new global::Sekai.Core.CharacterAdjuster.CharacterAdjustData(character.id, character.height);
					if (array == null)
					{
						throw new global::System.NullReferenceException();
					}
					if (characterAdjustData != null && !(characterAdjustData is global::Sekai.Core.CharacterAdjuster.CharacterAdjustData))
					{
						throw new global::System.ArrayTypeMismatchException();
					}
					array[(nint)num] = characterAdjustData;
					num = (uint)(num2 + 1);
					num2++;
				}
			}
			global::UnityEngine.GameObject stage = controller.VlResource.GetStage(stageModelData);
			stageObject.stage = stage;
			stageObject.stage.transform.SetParent(Root, worldPositionStays: false);
			stageObject.stage.SetActive(value: true);
			global::Sekai.Core.CharacterAdjuster.AdjustGameObjects(stageObject.stage, array);
			stageObject.hasMcExtension = false;
			if (useMcExtension && controller.VlResource.TryGetMcExtension(stageModelData.StageInfo.Id, out var extension))
			{
				extension.transform.SetParent(Root, worldPositionStays: false);
				extension.SetActive(value: true);
				stageObject.mcExtension = extension;
				stageObject.hasMcExtension = true;
			}
			stageObject.hasMusicExtensionModel = false;
			if (addonSettings != null && addonSettings.MusicExtensionModelName != string.Empty)
			{
				global::UnityEngine.GameObject gameObject = global::Sekai.Core.StageFactory.CreateVirtualLiveMusicExtensionModel(addonSettings, controller.transform);
				gameObject.transform.SetParent(Root, worldPositionStays: false);
				gameObject.SetActive(value: true);
				stageObject.musicExtensionModel = gameObject;
				stageObject.hasMusicExtensionModel = true;
			}
			playableAnimatorDict[StageAnimationTarget.StageModel].OnDestroy();
			playableAnimatorDict[StageAnimationTarget.StageModel].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
			global::UnityEngine.Animator componentInChildren = stageObject.stage.GetComponentInChildren<global::UnityEngine.Animator>();
			playableAnimatorDict[StageAnimationTarget.StageModel].FinalizeSetup(componentInChildren);
			if (stageModelData.MusicId.HasValue)
			{
				global::UnityEngine.GameObject[] stageDecorations = controller.VlResource.GetStageDecorations(stageModelData.MusicId.Value);
				stageObject.decorations = stageDecorations;
				global::UnityEngine.GameObject[] decorations = stageObject.decorations;
				int num3 = 4;
				long num4 = 4L;
				while (true)
				{
					int num5 = decorations.Length;
					if (num3 + -4 >= num5)
					{
						break;
					}
					if ((uint)(num3 + -4) >= (uint)num5)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					decorations[(nint)(num4 + -4L)].transform.SetParent(Root, worldPositionStays: false);
					global::UnityEngine.GameObject[] decorations2 = stageObject.decorations;
					if ((uint)(num3 + -4) >= (uint)decorations2.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					decorations2[(nint)(num4 + -4L)].SetActive(value: true);
					global::UnityEngine.GameObject[] decorations3 = stageObject.decorations;
					if ((uint)(num3 + -4) >= (uint)decorations3.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					global::Sekai.Core.CharacterAdjuster.AdjustGameObjects(decorations3[(nint)(num4 + -4L)], array);
					playableAnimatorDict[num3 switch
					{
						5 => StageAnimationTarget.StageDecorationModel2, 
						4 => StageAnimationTarget.StageDecorationModel1, 
						_ => StageAnimationTarget.StageDecorationModel3, 
					}].OnDestroy();
					playableAnimatorDict[num3 switch
					{
						5 => StageAnimationTarget.StageDecorationModel2, 
						4 => StageAnimationTarget.StageDecorationModel1, 
						_ => StageAnimationTarget.StageDecorationModel3, 
					}].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
					global::UnityEngine.GameObject[] decorations4 = stageObject.decorations;
					if ((uint)(num3 + -4) >= (uint)decorations4.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					global::UnityEngine.Animator componentInChildren2 = decorations4[(nint)(num4 + -4L)].GetComponentInChildren<global::UnityEngine.Animator>();
					playableAnimatorDict[num3 switch
					{
						5 => StageAnimationTarget.StageDecorationModel2, 
						4 => StageAnimationTarget.StageDecorationModel1, 
						_ => StageAnimationTarget.StageDecorationModel3, 
					}].FinalizeSetup(componentInChildren2);
					decorations = stageObject.decorations;
					num3++;
					num4++;
				}
				SetupMCStage(livePerformanceManager, stageModelData.MusicId.Value, stageObject);
			}
			else
			{
				stageObject.decorations = null;
			}
			if (addonSettings == null || addonSettings.UseStagePerformance)
			{
				global::UnityEngine.GameObject extentionModel = controller.VlResource.GetExtentionModel(stageModelData.StageInfo.Id);
				stageObject.extentionModel = extentionModel;
				if (stageObject.extentionModel != null)
				{
					stageObject.extentionModel.transform.SetParent(Root, worldPositionStays: false);
					stageObject.extentionModel.SetActive(value: true);
					playableAnimatorDict[StageAnimationTarget.ExtensionModel].OnDestroy();
					playableAnimatorDict[StageAnimationTarget.ExtensionModel].Initialize("AvatarGraph", 16, global::CP.PlayableAnimator.InputPlayableUseType.Recycle, 8);
					global::UnityEngine.Animator componentInChildren3 = stageObject.extentionModel.GetComponentInChildren<global::UnityEngine.Animator>();
					playableAnimatorDict[StageAnimationTarget.ExtensionModel].FinalizeSetup(componentInChildren3);
				}
			}
			VirtualLiveStageSettings stageSettings = controller.VlResource.GetStageSettings(stageModelData.StageInfo.Id);
			if (stageSettings != null)
			{
				UpdateGlobalSpotLight(stageSettings.SpotLightOuterColor, stageSettings.SpotLightPosition, stageSettings.SpotLightRadiusNear, stageSettings.SpotLightRadiusFar);
			}
			CurrentStageModel = stageModelData;
			Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.Begin();
			return stageObject;
		}

		public void UnspawnStage()
		{
			controller.VlResource.RecycleStage(stageObject.stage);
			controller.VlResource.RecycleObjects(stageObject.decorations);
			controller.VlResource.RecycleObject(stageObject.extentionModel);
			if (stageObject.hasMcExtension)
			{
				controller.VlResource.RecycleObject(stageObject.mcExtension);
			}
			if (stageObject.hasMusicExtensionModel)
			{
				UnityEngine.Object.Destroy(stageObject.musicExtensionModel);
			}
			Sekai.Rendering.Utility.System.SingletonMonoBehaviour<global::Sekai.Core.LiveMonitorManager>.Instance.End();
		}

		private void SetupMCStage(LivePerformanceManager livePerformanceManager, int musicId, StageObject stageObject)
		{
			if (livePerformanceManager == null)
			{
				return;
			}
			_liveData = livePerformanceManager.GetLiveData(musicId);
			global::Sekai.LiveData liveData = _liveData;
			if (liveData == null)
			{
				return;
			}
			_isStageTakeOver = true;
			if (!liveData.IsExistsLivePerformanceTimeline)
			{
				performanceEventArray = liveData.LivePerformanceData.GetPerformanceArray();
				liveData = _liveData;
			}
			int num = 0;
			long num2 = 0L;
			while (true)
			{
				string[] timelineBundleNames = liveData.TimelineBundleNames;
				if (num >= timelineBundleNames.Length)
				{
					break;
				}
				string text = timelineBundleNames[(nint)num2];
				if (!text.Contains("character") && !text.Contains("camera"))
				{
					global::UnityEngine.Timeline.TimelineAsset playableAsset = global::Sekai.AssetBundleUtility.LoadAsset<global::UnityEngine.Timeline.TimelineAsset>(text, "timeline");
					global::UnityEngine.Playables.PlayableDirector playableDirector = new global::UnityEngine.GameObject("Timeline").AddComponent<global::UnityEngine.Playables.PlayableDirector>();
					playableDirector.transform.SetParent(controller.transform);
					playableDirector.playableAsset = playableAsset;
					_playableDirectors.Add(playableDirector);
				}
				liveData = _liveData;
				num++;
				num2++;
			}
			livePerformanceManager.MusicVideo.MCBindObjects(_playableDirectors, stageObject);
			if (!_liveData.IsExistsLivePerformanceTimeline)
			{
				controller.Stage.SetAnimationLayer(StageAnimationTarget.StageModel, (from x in performanceEventArray.OfType<StageEvent>()
					where x.StageIndex == -1
					select x.AssetbundleName).ToArray());
				controller.Stage.SetAnimationLayer(StageAnimationTarget.StageDecorationModel1, (from x in performanceEventArray.OfType<StageEvent>()
					where x.StageIndex == 0
					select x.AssetbundleName).ToArray());
				controller.Stage.SetAnimationLayer(StageAnimationTarget.StageDecorationModel2, (from x in performanceEventArray.OfType<StageEvent>()
					where x.StageIndex == 1
					select x.AssetbundleName).ToArray());
				controller.Stage.SetAnimationLayer(StageAnimationTarget.StageDecorationModel3, (from x in performanceEventArray.OfType<StageEvent>()
					where x.StageIndex < 3
					select x.AssetbundleName).ToArray());
				controller.Stage.SetAnimationLayer(StageAnimationTarget.ExtensionModel, (from x in performanceEventArray.OfType<ExtensionModelAnimationEvent>()
					select x.AssetbundleName).ToArray());
			}
			foreach (global::UnityEngine.Playables.PlayableDirector playableDirector2 in _playableDirectors)
			{
				playableDirector2.time = 0.0;
				playableDirector2.Play();
			}
			livePerformanceManager.MusicVideo.MCMeshTrackCharacterMute(_playableDirectors);
			// StageManager.pseudo.c SetupMCStage: after Play the directors are rebuilt and moved to the end of their longest clip,
			// so the MC part keeps the stage in the state the song left it in.
			foreach (global::UnityEngine.Playables.PlayableDirector playableDirector3 in _playableDirectors)
			{
				global::UnityEngine.Timeline.TimelineAsset timelineAsset = playableDirector3.playableAsset as global::UnityEngine.Timeline.TimelineAsset;
				global::UnityEngine.Timeline.TimelineClip lastClip = null;
				foreach (global::UnityEngine.Timeline.TrackAsset track in timelineAsset.GetOutputTracks())
				{
					foreach (global::UnityEngine.Timeline.TimelineClip clip in track.GetClips())
					{
						if (lastClip == null || clip.end > lastClip.end)
						{
							lastClip = clip;
						}
					}
				}
				if (lastClip != null)
				{
					playableDirector3.RebuildGraph();
					playableDirector3.time = lastClip.end;
					playableDirector3.Evaluate();
				}
				foreach (global::UnityEngine.Timeline.TrackAsset outputTrack in timelineAsset.GetOutputTracks())
				{
					if (!(outputTrack is global::Sekai.LivePerformance.FarAvatarPenlightTrack))
					{
						continue;
					}
					global::UnityEngine.Timeline.TimelineClip lastPenlightClip = null;
					foreach (global::UnityEngine.Timeline.TimelineClip clip in outputTrack.GetClips())
					{
						if (lastPenlightClip == null || clip.end > lastPenlightClip.end)
						{
							lastPenlightClip = clip;
						}
					}
					if (lastPenlightClip != null && lastPenlightClip.asset is global::Sekai.LivePerformance.FarAvatarPenlightClip penlightClip)
					{
						controller.Avatar?.FarAvatarGroup?.SetPenlightVisible(penlightClip.template.eventData.isVisible);
					}
				}
			}
		}

		public global::Sekai.Core.CharacterModel SpawnCharacter(int i, int character3dId)
		{
			UnspawnCharacter(i);
			VirtualLiveController virtualLiveController = controller;
			global::Sekai.Core.CharacterModel[] array = characterModels;
			global::Sekai.Core.CharacterModel character = virtualLiveController.VlResource.GetCharacter(character3dId);
			if (array == null)
			{
				throw new global::System.NullReferenceException();
			}
			if (character is not null)
			{
				object obj = character;
				if (((!array.GetType().GetElementType().IsInstanceOfType(obj)) ? null : obj) == null)
				{
					throw new global::System.ArrayTypeMismatchException();
				}
			}
			array[i] = character;
			characterModels[i].SetupFormation(i);
			characterModels[i].gameObject.transform.SetParent(Root, worldPositionStays: false);
			characterModels[i].gameObject.SetActive(value: true);
			characterModels[i].transform.localPosition = global::UnityEngine.Vector3.zero;
			characterModels[i].transform.localRotation = global::UnityEngine.Quaternion.identity;
			characterModels[i].PositionNote.localPosition = global::UnityEngine.Vector3.zero;
			characterModels[i].PositionNote.localRotation = global::UnityEngine.Quaternion.identity;
			characterModels[i].SetupHeelOffset();
			return characterModels[i];
		}

		public void UnspawnCharacter(int i)
		{
			if (characterModels[i] != null)
			{
				VirtualLiveController virtualLiveController = controller;
				if (virtualLiveController is null)
				{
					throw new global::System.NullReferenceException();
				}
				global::Sekai.Core.CharacterModel[] array = characterModels;
				if ((uint)i >= (uint)array.Length)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				LockOnModule lockOnModule = virtualLiveController.LockOnModule;
				if (lockOnModule == null)
				{
					throw new global::System.NullReferenceException();
				}
				bool flag = lockOnModule.TryClearTarget(array[i], LockOnModule.ClearTargetType.ModelLost);
				controller.VlResource.RecycleObject(characterModels[i].gameObject);
				characterModels[i] = null;
			}
		}

		public void UnspawnCharacters()
		{
			global::Sekai.Core.CharacterModel[] array = characterModels;
			for (int num = 0; num < array.Length; num++)
			{
				UnspawnCharacter(num);
				array = characterModels;
			}
		}

		public global::UnityEngine.GameObject SpawnStageObject(string stageObjectKey)
		{
			global::UnityEngine.GameObject gameObject = controller.VlResource.GetStageObject(stageObjectKey);
			gameObject.transform.SetParent(Root, worldPositionStays: false);
			gameObject.SetActive(value: true);
			stageObjectModels.Add(gameObject);
			return gameObject;
		}

		public void UnspawnStageObjects()
		{
			global::System.Collections.Generic.List<global::UnityEngine.GameObject> list = stageObjectModels;
			for (int num = 0; num < list.Count; num++)
			{
				if (list[num] != null)
				{
					controller.VlResource.RecycleObject(stageObjectModels[num].gameObject);
				}
				list = stageObjectModels;
			}
			list.Clear();
		}

		public global::Sekai.Core.SekaiCharacterAmbientLight GetCharacterAmbientLight(int characterIndex)
		{
			string key = $"Character{characterIndex}AmbientLight";
			if (CharacterAmbientLights.ContainsKey(key))
			{
				return CharacterAmbientLights[key];
			}
			return null;
		}

		public global::Sekai.Core.SekaiCharacterRimLight GetCharacterRimLight(int characterIndex)
		{
			string key = $"Character{characterIndex}RimLight";
			if (CharacterRimLights.ContainsKey(key))
			{
				return CharacterRimLights[key];
			}
			return null;
		}

		public void Reset()
		{
			globalIntensityTween?.Kill(complete: true);
			stageAmbientTween?.Kill(complete: true);
			brightnessIntensityTween?.Kill(complete: true);
			globalSpotLightTween?.Kill(complete: true);
			fogTween?.Kill(complete: true);
			DG.Tweening.Tween[] array = characterAmbientTween;
			for (long num = 0L; num < array.Length; num++)
			{
				DG.Tweening.Tween tween = array[(nint)num];
				if (tween != null)
				{
					tween.Kill(complete: true);
					array = characterAmbientTween;
				}
			}
			DG.Tweening.Tween[] array2 = characterRimTween;
			for (long num2 = 0L; num2 < array2.Length; num2++)
			{
				DG.Tweening.Tween tween2 = array2[(nint)num2];
				if (tween2 != null)
				{
					tween2.Kill(complete: true);
					array2 = characterRimTween;
				}
			}
			globalSettings.ResetFog();
			DirectionalLight.Reset();
			AmbientLight.Reset();
			GlobalSpotLight.Reset();
			FlareLight.Reset();
			foreach (global::Sekai.Core.SekaiCharacterAmbientLight value in CharacterAmbientLights.Values)
			{
				value.Reset();
			}
			foreach (global::Sekai.Core.SekaiCharacterRimLight value2 in CharacterRimLights.Values)
			{
				value2.Reset();
			}
			MainCamera.transform.GetChild(0).localPosition = new global::UnityEngine.Vector3
			{
				y = 2f,
				z = 7f
			};
			SubCamera.transform.localPosition = new global::UnityEngine.Vector3
			{
				y = 2f,
				z = 7f
			};
			MainCamera.transform.GetChild(0).forward = global::UnityEngine.Vector3.forward;
			SubCamera.transform.forward = global::UnityEngine.Vector3.forward;
			MainCamera.Reset();
			UnloadTimelineStageTakeOverOnly();
		}

		public void UpdateStageLight(global::UnityEngine.Color color, float intensity)
		{
			AmbientLight.AmbientColor = color;
			global::Sekai.SekaiAmbientLight sekaiAmbientLight = AmbientLight;
			sekaiAmbientLight.Intensity = intensity;
			sekaiAmbientLight.GlowIntensity = intensity;
		}

		public void UpdateCharacterAmbientLight(int index, global::UnityEngine.Color ambientColor, float intensity)
		{
			global::Sekai.Core.SekaiCharacterAmbientLight characterAmbientLight = GetCharacterAmbientLight(index);
			characterAmbientLight.Color = ambientColor;
			characterAmbientLight.Intensity = intensity;
		}

		public void UpdateCharacterRimLight(int index, global::UnityEngine.Color rimColor)
		{
			GetCharacterRimLight(index).Color = rimColor;
		}

		public void UpdateGlobalIntensity(float intensity, float duration = 0f)
		{
			globalIntensityTween?.Kill(complete: true);
			globalIntensityTween = global::DG.Tweening.DOVirtual.Float(globalSettings.Intensity, intensity, duration, (float value) =>
			{
				globalSettings.Intensity = value;
			});
		}

		public void UpdateGlobalSpotLight(global::UnityEngine.Color outerColor, global::UnityEngine.Vector3 position, float radiusNear, float radiusFar, float duration = 0f, float offset = 0f)
		{
			globalSpotLightTween?.Kill(complete: true);
			global::UnityEngine.Color startColor = GlobalSpotLight.OuterColor;
			global::UnityEngine.Vector3 startPos = GlobalSpotLight.transform.localPosition;
			global::Sekai.SekaiGlobalSpotLight sekaiGlobalSpotLight = GlobalSpotLight;
			float startNear = sekaiGlobalSpotLight.RadiusNear;
			float startFar = sekaiGlobalSpotLight.RadiusFar;
			globalSpotLightTween = global::DG.Tweening.DOVirtual.Float(0f, 1f, duration, (float progress) =>
			{
				global::Sekai.SekaiGlobalSpotLight sekaiGlobalSpotLight2 = GlobalSpotLight;
				global::UnityEngine.Color color = startColor;
				global::UnityEngine.Color color2 = outerColor;
				global::UnityEngine.Color outerColor2 = default;
				float r = color.r;
				float num = color2.r - color.r;
				float num5;
				if (!(progress < 0f))
				{
					float num2 = 1f;
					uint num3 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
					num5 = ((progress == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | num4)) : (((num3 & 0x7FFFFFFF) > 2139095040 && (num3 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num3 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : ((!(progress < num2)) ? num2 : progress))))));
				}
				else
				{
					num5 = 0f;
				}
				outerColor2.r = r + num * num5;
				float g = color.g;
				float num6 = color2.g - color.g;
				float num10;
				if (!(progress < 0f))
				{
					float num7 = 1f;
					uint num8 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
					num10 = ((progress == num7) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | num9)) : (((num8 & 0x7FFFFFFF) > 2139095040 && (num8 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num8 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : ((!(progress < num7)) ? num7 : progress))))));
				}
				else
				{
					num10 = 0f;
				}
				outerColor2.g = g + num6 * num10;
				float b = color.b;
				float num11 = color2.b - color.b;
				float num15;
				if (!(progress < 0f))
				{
					float num12 = 1f;
					uint num13 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num14 = (uint)global::System.BitConverter.SingleToInt32Bits(num12);
					num15 = ((progress == num12) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | num14)) : (((num13 & 0x7FFFFFFF) > 2139095040 && (num13 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040 && (num14 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : (((num13 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : ((!(progress < num12)) ? num12 : progress))))));
				}
				else
				{
					num15 = 0f;
				}
				outerColor2.b = b + num11 * num15;
				float a = color.a;
				float num16 = color2.a - color.a;
				float num20;
				if (!(progress < 0f))
				{
					float num17 = 1f;
					uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num19 = (uint)global::System.BitConverter.SingleToInt32Bits(num17);
					num20 = ((progress == num17) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | num19)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040 && (num19 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : ((!(progress < num17)) ? num17 : progress))))));
				}
				else
				{
					num20 = 0f;
				}
				outerColor2.a = a + num16 * num20;
				sekaiGlobalSpotLight2.OuterColor = outerColor2;
				global::UnityEngine.Transform transform = GlobalSpotLight.transform;
				if (transform is null)
				{
					throw new global::System.NullReferenceException();
				}
				float x = startPos.x;
				float y = startPos.y;
				float x2 = position.x;
				float y2 = position.y;
				float z = startPos.z;
				float z2 = position.z;
				global::UnityEngine.Vector3 localPosition = default;
				float num21 = x2 - x;
				float num25;
				if (!(progress < 0f))
				{
					float num22 = 1f;
					uint num23 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num24 = (uint)global::System.BitConverter.SingleToInt32Bits(num22);
					num25 = ((progress == num22) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | num24)) : (((num23 & 0x7FFFFFFF) > 2139095040 && (num23 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : (((num24 & 0x7FFFFFFF) > 2139095040 && (num24 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num23 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : (((num24 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : ((!(progress < num22)) ? num22 : progress))))));
				}
				else
				{
					num25 = 0f;
				}
				localPosition.x = x + num21 * num25;
				float num26 = y2 - y;
				float num30;
				if (!(progress < 0f))
				{
					float num27 = 1f;
					uint num28 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num29 = (uint)global::System.BitConverter.SingleToInt32Bits(num27);
					num30 = ((progress == num27) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | num29)) : (((num28 & 0x7FFFFFFF) > 2139095040 && (num28 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : (((num29 & 0x7FFFFFFF) > 2139095040 && (num29 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num29 | 0x400000)) : (((num28 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : (((num29 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num29 | 0x400000)) : ((!(progress < num27)) ? num27 : progress))))));
				}
				else
				{
					num30 = 0f;
				}
				localPosition.y = y + num26 * num30;
				float num34;
				if (!(progress < 0f))
				{
					float num31 = 1f;
					uint num32 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num33 = (uint)global::System.BitConverter.SingleToInt32Bits(num31);
					num34 = ((progress == num31) ? global::System.BitConverter.Int32BitsToSingle((int)(num32 | num33)) : (((num32 & 0x7FFFFFFF) > 2139095040 && (num32 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num32 | 0x400000)) : (((num33 & 0x7FFFFFFF) > 2139095040 && (num33 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num33 | 0x400000)) : (((num32 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num32 | 0x400000)) : (((num33 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num33 | 0x400000)) : ((!(progress < num31)) ? num31 : progress))))));
				}
				else
				{
					num34 = 0f;
				}
				localPosition.z = z + num34 * (z2 - z);
				transform.localPosition = localPosition;
				global::Sekai.SekaiGlobalSpotLight sekaiGlobalSpotLight3 = GlobalSpotLight;
				float num35 = startNear;
				float num36 = radiusNear;
				float num40;
				if (!(progress < 0f))
				{
					float num37 = 1f;
					uint num38 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num39 = (uint)global::System.BitConverter.SingleToInt32Bits(num37);
					num40 = ((progress == num37) ? global::System.BitConverter.Int32BitsToSingle((int)(num38 | num39)) : (((num38 & 0x7FFFFFFF) > 2139095040 && (num38 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num38 | 0x400000)) : (((num39 & 0x7FFFFFFF) > 2139095040 && (num39 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num39 | 0x400000)) : (((num38 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num38 | 0x400000)) : (((num39 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num39 | 0x400000)) : ((!(progress < num37)) ? num37 : progress))))));
				}
				else
				{
					num40 = 0f;
				}
				sekaiGlobalSpotLight3.RadiusNear = num35 + num40 * (num36 - num35);
				float num41 = startFar;
				float num42 = radiusFar;
				float num46;
				if (!(progress < 0f))
				{
					float num43 = 1f;
					uint num44 = (uint)global::System.BitConverter.SingleToInt32Bits(progress);
					uint num45 = (uint)global::System.BitConverter.SingleToInt32Bits(num43);
					num46 = ((progress == num43) ? global::System.BitConverter.Int32BitsToSingle((int)(num44 | num45)) : (((num44 & 0x7FFFFFFF) > 2139095040 && (num44 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num44 | 0x400000)) : (((num45 & 0x7FFFFFFF) > 2139095040 && (num45 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num45 | 0x400000)) : (((num44 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num44 | 0x400000)) : (((num45 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num45 | 0x400000)) : ((!(progress < num43)) ? num43 : progress))))));
				}
				else
				{
					num46 = 0f;
				}
				sekaiGlobalSpotLight3.RadiusFar = num41 + num46 * (num42 - num41);
			});
			globalSpotLightTween.Goto(offset, andPlay: true);
		}

		public void UpdateFog(global::UnityEngine.Color color, float near, float far, float duration = 0f)
		{
			fogTween?.Kill(complete: true);
			global::UnityEngine.Color startColor = globalSettings.FogColor;
			global::Sekai.Core.SekaiGlobalSettings sekaiGlobalSettings = globalSettings;
			float startNear = sekaiGlobalSettings.FogStart;
			float startFar = sekaiGlobalSettings.FogEnd;
			fogTween = global::DG.Tweening.DOVirtual.Float(0f, 1f, duration, (float value) =>
			{
				global::Sekai.Core.SekaiGlobalSettings sekaiGlobalSettings2 = globalSettings;
				global::UnityEngine.Color color2 = startColor;
				global::UnityEngine.Color color3 = color;
				global::UnityEngine.Color fogColor = default;
				float r = color2.r;
				float num = color3.r - color2.r;
				float num5;
				if (!(value < 0f))
				{
					float num2 = 1f;
					uint num3 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
					num5 = ((value == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | num4)) : (((num3 & 0x7FFFFFFF) > 2139095040 && (num3 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num3 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : ((!(value < num2)) ? num2 : value))))));
				}
				else
				{
					num5 = 0f;
				}
				fogColor.r = r + num * num5;
				float g = color2.g;
				float num6 = color3.g - color2.g;
				float num10;
				if (!(value < 0f))
				{
					float num7 = 1f;
					uint num8 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
					num10 = ((value == num7) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | num9)) : (((num8 & 0x7FFFFFFF) > 2139095040 && (num8 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num8 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : ((!(value < num7)) ? num7 : value))))));
				}
				else
				{
					num10 = 0f;
				}
				fogColor.g = g + num6 * num10;
				float b = color2.b;
				float num11 = color3.b - color2.b;
				float num15;
				if (!(value < 0f))
				{
					float num12 = 1f;
					uint num13 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num14 = (uint)global::System.BitConverter.SingleToInt32Bits(num12);
					num15 = ((value == num12) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | num14)) : (((num13 & 0x7FFFFFFF) > 2139095040 && (num13 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040 && (num14 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : (((num13 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : ((!(value < num12)) ? num12 : value))))));
				}
				else
				{
					num15 = 0f;
				}
				fogColor.b = b + num11 * num15;
				float a = color2.a;
				float num16 = color3.a - color2.a;
				float num20;
				if (!(value < 0f))
				{
					float num17 = 1f;
					uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num19 = (uint)global::System.BitConverter.SingleToInt32Bits(num17);
					num20 = ((value == num17) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | num19)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040 && (num19 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : ((!(value < num17)) ? num17 : value))))));
				}
				else
				{
					num20 = 0f;
				}
				fogColor.a = a + num16 * num20;
				sekaiGlobalSettings2.FogColor = fogColor;
				global::Sekai.Core.SekaiGlobalSettings sekaiGlobalSettings3 = globalSettings;
				float num21 = startNear;
				float num22 = near;
				float num26;
				if (!(value < 0f))
				{
					float num23 = 1f;
					uint num24 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num25 = (uint)global::System.BitConverter.SingleToInt32Bits(num23);
					num26 = ((value == num23) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | num25)) : (((num24 & 0x7FFFFFFF) > 2139095040 && (num24 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num25 & 0x7FFFFFFF) > 2139095040 && (num25 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num25 | 0x400000)) : (((num24 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num25 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num25 | 0x400000)) : ((!(value < num23)) ? num23 : value))))));
				}
				else
				{
					num26 = 0f;
				}
				sekaiGlobalSettings3.FogStart = num21 + num26 * (num22 - num21);
				float num27 = startFar;
				float num28 = far;
				float num32;
				if (!(value < 0f))
				{
					float num29 = 1f;
					uint num30 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num31 = (uint)global::System.BitConverter.SingleToInt32Bits(num29);
					num32 = ((value == num29) ? global::System.BitConverter.Int32BitsToSingle((int)(num30 | num31)) : (((num30 & 0x7FFFFFFF) > 2139095040 && (num30 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num30 | 0x400000)) : (((num31 & 0x7FFFFFFF) > 2139095040 && (num31 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num31 | 0x400000)) : (((num30 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num30 | 0x400000)) : (((num31 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num31 | 0x400000)) : ((!(value < num29)) ? num29 : value))))));
				}
				else
				{
					num32 = 0f;
				}
				sekaiGlobalSettings3.FogEnd = num27 + num32 * (num28 - num27);
			});
		}

		public void UpdateStageAmbientLight(global::UnityEngine.Color color, float intensity, float duration, float startTime = 0f)
		{
			stageAmbientTween?.Kill(complete: true);
			global::UnityEngine.Color startColor = AmbientLight.AmbientColor;
			float startIntensity = AmbientLight.Intensity;
			stageAmbientTween = global::DG.Tweening.DOVirtual.Float(0f, 1f, duration, (float value) =>
			{
				global::Sekai.SekaiAmbientLight sekaiAmbientLight = AmbientLight;
				global::UnityEngine.Color color2 = startColor;
				global::UnityEngine.Color color3 = color;
				global::UnityEngine.Color ambientColor = default;
				float r = color2.r;
				float num = color3.r - color2.r;
				float num5;
				if (!(value < 0f))
				{
					float num2 = 1f;
					uint num3 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
					num5 = ((value == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | num4)) : (((num3 & 0x7FFFFFFF) > 2139095040 && (num3 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num3 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : ((!(value < num2)) ? num2 : value))))));
				}
				else
				{
					num5 = 0f;
				}
				ambientColor.r = r + num * num5;
				float g = color2.g;
				float num6 = color3.g - color2.g;
				float num10;
				if (!(value < 0f))
				{
					float num7 = 1f;
					uint num8 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
					num10 = ((value == num7) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | num9)) : (((num8 & 0x7FFFFFFF) > 2139095040 && (num8 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num8 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : ((!(value < num7)) ? num7 : value))))));
				}
				else
				{
					num10 = 0f;
				}
				ambientColor.g = g + num6 * num10;
				float b = color2.b;
				float num11 = color3.b - color2.b;
				float num15;
				if (!(value < 0f))
				{
					float num12 = 1f;
					uint num13 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num14 = (uint)global::System.BitConverter.SingleToInt32Bits(num12);
					num15 = ((value == num12) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | num14)) : (((num13 & 0x7FFFFFFF) > 2139095040 && (num13 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040 && (num14 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : (((num13 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : ((!(value < num12)) ? num12 : value))))));
				}
				else
				{
					num15 = 0f;
				}
				ambientColor.b = b + num11 * num15;
				float a = color2.a;
				float num16 = color3.a - color2.a;
				float num20;
				if (!(value < 0f))
				{
					float num17 = 1f;
					uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num19 = (uint)global::System.BitConverter.SingleToInt32Bits(num17);
					num20 = ((value == num17) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | num19)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040 && (num19 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : ((!(value < num17)) ? num17 : value))))));
				}
				else
				{
					num20 = 0f;
				}
				ambientColor.a = a + num16 * num20;
				sekaiAmbientLight.AmbientColor = ambientColor;
				global::Sekai.SekaiAmbientLight sekaiAmbientLight2 = AmbientLight;
				float num21 = startIntensity;
				float num22 = intensity;
				float num26;
				if (!(value < 0f))
				{
					float num23 = 1f;
					uint num24 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num25 = (uint)global::System.BitConverter.SingleToInt32Bits(num23);
					num26 = ((value == num23) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | num25)) : (((num24 & 0x7FFFFFFF) > 2139095040 && (num24 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num25 & 0x7FFFFFFF) > 2139095040 && (num25 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num25 | 0x400000)) : (((num24 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num25 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num25 | 0x400000)) : ((!(value < num23)) ? num23 : value))))));
				}
				else
				{
					num26 = 0f;
				}
				sekaiAmbientLight2.Intensity = num21 + num26 * (num22 - num21);
			});
			stageAmbientTween.Goto(startTime, andPlay: true);
		}

		public void UpdateStageGrowLight(float intensity, float duration, float startTime = 0f)
		{
			brightnessIntensityTween?.Kill(complete: true);
			float startIntensity = AmbientLight.GlowIntensity;
			brightnessIntensityTween = global::DG.Tweening.DOVirtual.Float(0f, 1f, duration, (float value) =>
			{
				global::Sekai.SekaiAmbientLight sekaiAmbientLight = AmbientLight;
				float num = startIntensity;
				float num2 = intensity;
				float num6;
				if (!(value < 0f))
				{
					float num3 = 1f;
					uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
					num6 = ((value == num3) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | num5)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : ((!(value < num3)) ? num3 : value))))));
				}
				else
				{
					num6 = 0f;
				}
				sekaiAmbientLight.GlowIntensity = num + num6 * (num2 - num);
			});
			brightnessIntensityTween.Goto(startTime, andPlay: true);
		}

		public void UpdateCharacterAmbientLight(global::UnityEngine.Color color, float intensity, int characterIndex, float duration, float startTime = 0f)
		{
			characterAmbientTween[characterIndex]?.Kill(complete: true);
			global::Sekai.Core.SekaiCharacterAmbientLight characterAmbientLight = GetCharacterAmbientLight(characterIndex);
			global::Sekai.Core.SekaiCharacterAmbientLight sekaiCharacterAmbientLight = characterAmbientLight;
			global::UnityEngine.Color startColor = sekaiCharacterAmbientLight.Color;
			float startIntensity = sekaiCharacterAmbientLight.Intensity;
			DG.Tweening.Tween[] array = characterAmbientTween;
			global::DG.Tweening.Tweener tweener = global::DG.Tweening.DOVirtual.Float(0f, 1f, duration, (float value) =>
			{
				global::Sekai.Core.SekaiCharacterAmbientLight sekaiCharacterAmbientLight2 = characterAmbientLight;
				global::UnityEngine.Color color2 = startColor;
				global::UnityEngine.Color color3 = color;
				global::UnityEngine.Color color4 = default;
				float r = color2.r;
				float num = color3.r - color2.r;
				float num5;
				if (!(value < 0f))
				{
					float num2 = 1f;
					uint num3 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
					num5 = ((value == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | num4)) : (((num3 & 0x7FFFFFFF) > 2139095040 && (num3 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num3 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : ((!(value < num2)) ? num2 : value))))));
				}
				else
				{
					num5 = 0f;
				}
				color4.r = r + num * num5;
				float g = color2.g;
				float num6 = color3.g - color2.g;
				float num10;
				if (!(value < 0f))
				{
					float num7 = 1f;
					uint num8 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
					num10 = ((value == num7) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | num9)) : (((num8 & 0x7FFFFFFF) > 2139095040 && (num8 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num8 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : ((!(value < num7)) ? num7 : value))))));
				}
				else
				{
					num10 = 0f;
				}
				color4.g = g + num6 * num10;
				float b = color2.b;
				float num11 = color3.b - color2.b;
				float num15;
				if (!(value < 0f))
				{
					float num12 = 1f;
					uint num13 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num14 = (uint)global::System.BitConverter.SingleToInt32Bits(num12);
					num15 = ((value == num12) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | num14)) : (((num13 & 0x7FFFFFFF) > 2139095040 && (num13 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040 && (num14 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : (((num13 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : ((!(value < num12)) ? num12 : value))))));
				}
				else
				{
					num15 = 0f;
				}
				color4.b = b + num11 * num15;
				float a = color2.a;
				float num16 = color3.a - color2.a;
				float num20;
				if (!(value < 0f))
				{
					float num17 = 1f;
					uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num19 = (uint)global::System.BitConverter.SingleToInt32Bits(num17);
					num20 = ((value == num17) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | num19)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040 && (num19 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : ((!(value < num17)) ? num17 : value))))));
				}
				else
				{
					num20 = 0f;
				}
				color4.a = a + num16 * num20;
				sekaiCharacterAmbientLight2.Color = color4;
				global::Sekai.Core.SekaiCharacterAmbientLight sekaiCharacterAmbientLight3 = characterAmbientLight;
				float num21 = startIntensity;
				float num22 = intensity;
				float num26;
				if (!(value < 0f))
				{
					float num23 = 1f;
					uint num24 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num25 = (uint)global::System.BitConverter.SingleToInt32Bits(num23);
					num26 = ((value == num23) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | num25)) : (((num24 & 0x7FFFFFFF) > 2139095040 && (num24 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num25 & 0x7FFFFFFF) > 2139095040 && (num25 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num25 | 0x400000)) : (((num24 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num25 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num25 | 0x400000)) : ((!(value < num23)) ? num23 : value))))));
				}
				else
				{
					num26 = 0f;
				}
				sekaiCharacterAmbientLight3.Intensity = num21 + num26 * (num22 - num21);
			});
			if (array == null)
			{
				throw new global::System.NullReferenceException();
			}
			if (tweener != null)
			{
				object obj = tweener;
				if (((!array.GetType().GetElementType().IsInstanceOfType(obj)) ? null : obj) == null)
				{
					throw new global::System.ArrayTypeMismatchException();
				}
			}
			array[characterIndex] = tweener;
			characterAmbientTween[characterIndex].Goto(startTime, andPlay: true);
		}

		public void UpdateCharacterRimLight(global::UnityEngine.Color color, int characterIndex, float duration, float startTime = 0f)
		{
			characterRimTween[characterIndex]?.Kill(complete: true);
			global::Sekai.Core.SekaiCharacterRimLight characterRimLight = GetCharacterRimLight(characterIndex);
			global::UnityEngine.Color startColor = characterRimLight.Color;
			DG.Tweening.Tween[] array = characterRimTween;
			global::DG.Tweening.Tweener tweener = global::DG.Tweening.DOVirtual.Float(0f, 1f, duration, (float value) =>
			{
				global::Sekai.Core.SekaiCharacterRimLight sekaiCharacterRimLight = characterRimLight;
				global::UnityEngine.Color color2 = startColor;
				global::UnityEngine.Color color3 = color;
				global::UnityEngine.Color color4 = default;
				float r = color2.r;
				float num = color3.r - color2.r;
				float num5;
				if (!(value < 0f))
				{
					float num2 = 1f;
					uint num3 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num4 = (uint)global::System.BitConverter.SingleToInt32Bits(num2);
					num5 = ((value == num2) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | num4)) : (((num3 & 0x7FFFFFFF) > 2139095040 && (num3 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040 && (num4 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : (((num3 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num3 | 0x400000)) : (((num4 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num4 | 0x400000)) : ((!(value < num2)) ? num2 : value))))));
				}
				else
				{
					num5 = 0f;
				}
				color4.r = r + num * num5;
				float g = color2.g;
				float num6 = color3.g - color2.g;
				float num10;
				if (!(value < 0f))
				{
					float num7 = 1f;
					uint num8 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num9 = (uint)global::System.BitConverter.SingleToInt32Bits(num7);
					num10 = ((value == num7) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | num9)) : (((num8 & 0x7FFFFFFF) > 2139095040 && (num8 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040 && (num9 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : (((num8 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num8 | 0x400000)) : (((num9 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num9 | 0x400000)) : ((!(value < num7)) ? num7 : value))))));
				}
				else
				{
					num10 = 0f;
				}
				color4.g = g + num6 * num10;
				float b = color2.b;
				float num11 = color3.b - color2.b;
				float num15;
				if (!(value < 0f))
				{
					float num12 = 1f;
					uint num13 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num14 = (uint)global::System.BitConverter.SingleToInt32Bits(num12);
					num15 = ((value == num12) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | num14)) : (((num13 & 0x7FFFFFFF) > 2139095040 && (num13 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040 && (num14 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : (((num13 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num13 | 0x400000)) : (((num14 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num14 | 0x400000)) : ((!(value < num12)) ? num12 : value))))));
				}
				else
				{
					num15 = 0f;
				}
				color4.b = b + num11 * num15;
				float a = color2.a;
				float num16 = color3.a - color2.a;
				float num20;
				if (!(value < 0f))
				{
					float num17 = 1f;
					uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(value);
					uint num19 = (uint)global::System.BitConverter.SingleToInt32Bits(num17);
					num20 = ((value == num17) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | num19)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040 && (num19 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num19 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num19 | 0x400000)) : ((!(value < num17)) ? num17 : value))))));
				}
				else
				{
					num20 = 0f;
				}
				color4.a = a + num16 * num20;
				sekaiCharacterRimLight.Color = color4;
			});
			if (array == null)
			{
				throw new global::System.NullReferenceException();
			}
			if (tweener != null)
			{
				object obj = tweener;
				if (((!array.GetType().GetElementType().IsInstanceOfType(obj)) ? null : obj) == null)
				{
					throw new global::System.ArrayTypeMismatchException();
				}
			}
			array[characterIndex] = tweener;
			characterRimTween[characterIndex].Goto(startTime, andPlay: true);
		}

		private EffectController GetEffect(string bundleName)
		{
			EffectController effectController = controller.VlResource.GetEffect(bundleName);
			if (effectController == null)
			{
				effectController = null;
			}
			else
			{
				effects.Add(effectController);
				effectController.transform.SetParent(Root, worldPositionStays: false);
				effectController.transform.localPosition = global::UnityEngine.Vector3.zero;
				effectController.transform.localRotation = global::UnityEngine.Quaternion.identity;
			}
			return effectController;
		}

		public void SpawnStageEffect(string bundleName, float duration, float offset)
		{
			EffectController effect = GetEffect(bundleName);
			if (!(effect == null))
			{
				effect.Play(global::UnityEngine.Vector3.zero, duration, offset);
			}
		}

		public void SpawnCharacterEffect(string bundleName, int characterIndex, float duration, float offset)
		{
			global::Sekai.Core.CharacterModel characterModel = characterModels[characterIndex];
			if (characterModel == null)
			{
				global::CP.LogUtility.LogError("対象のキャラクターが存在しません:" + (int)characterIndex + " " + bundleName);
				return;
			}
			EffectController effect = GetEffect(bundleName);
			if (!(effect == null))
			{
				effect.Play(characterModel.PositionNote, duration, offset);
			}
		}

		public void SpawnEffect(string bundleName, global::UnityEngine.Vector3 position, float offset)
		{
			EffectController effect = GetEffect(bundleName);
			if (!(effect == null))
			{
				effect.Play(position, offset);
			}
		}

		public void UnspawnEffects()
		{
			global::System.Collections.Generic.List<global::Sekai.Core.VirtualLive.EffectController> list = effects;
			for (int num = 0; num < list.Count; num++)
			{
				list[num].Stop();
				controller.VlResource.RecycleObject(effects[num].gameObject);
				list = effects;
			}
			list.Clear();
		}

		public void SetAnimationLayer(StageAnimationTarget target, string[] bundleNames)
		{
			global::System.Collections.Generic.HashSet<string> hashSet = new global::System.Collections.Generic.HashSet<string>();
			if (bundleNames.Length >= 1)
			{
				long num = 0L;
				int num2 = 0;
				while (true)
				{
					string[] array = bundleNames[(nint)num].Split('_');
					if (array.Length >= 2)
					{
						bool flag = hashSet.Add(array[0] + "_" + array[1] + "_");
					}
					if (num2 + 1 >= bundleNames.Length)
					{
						break;
					}
					num = (uint)(num2 + 1);
					num2++;
				}
			}
			layerKeysDict[target] = hashSet.ToArray();
			global::System.Collections.Generic.Dictionary<global::Sekai.Core.VirtualLive.StageAnimationTarget, string[]> dictionary = layerKeysDict;
			playingAnimationDict[target] = new IRhythmEvent[dictionary[target].Length];
			if (layerKeysDict[target].Length >= 17)
			{
				global::CP.LogUtility.LogError("AnimationLayerが最大値を超えています.");
			}
		}

		public void PlayAnimation(StageAnimationTarget target, IRhythmEvent rhythmEvent)
		{
			int animationLayer = GetAnimationLayer(rhythmEvent.AssetbundleName, layerKeysDict[target]);
			string assetbundleName = rhythmEvent.AssetbundleName;
			if (animationLayer != -1)
			{
				global::UnityEngine.AnimationClip animationClip = global::Sekai.AssetBundleUtility.LoadAsset<global::UnityEngine.AnimationClip>(GetAnimationBundleName(target, assetbundleName), rhythmEvent.AssetbundleName);
				playableAnimatorDict[target].RegisterAnimationClip(animationLayer, animationClip, animationClip.name);
				global::CP.PlayableAnimator.PlayableBlender playableBlender = playableAnimatorDict[target].ChangeAnimation(animationLayer, rhythmEvent.AssetbundleName, rhythmEvent.Fade);
				IRhythmEvent[] array = playingAnimationDict[target];
				if (((!array.GetType().GetElementType().IsInstanceOfType(rhythmEvent)) ? null : rhythmEvent) == null)
				{
					throw new global::System.ArrayTypeMismatchException();
				}
				array[animationLayer] = rhythmEvent;
			}
			else
			{
				global::CP.LogUtility.LogError("レイヤー番号が見つかりませんでした:" + assetbundleName);
			}
		}

		public StageAnimationTarget GetStageDecorationAnimationTarget(int index)
		{
			return index switch
			{
				1 => StageAnimationTarget.StageDecorationModel2, 
				0 => StageAnimationTarget.StageDecorationModel1, 
				_ => StageAnimationTarget.StageDecorationModel3, 
			};
		}

		public string GetAnimationBundleName(StageAnimationTarget target, string bundleName)
		{
			if (target == StageAnimationTarget.ExtensionModel)
			{
				return global::Sekai.AssetBundleNames.GetVirtualLiveExtensionModelAnimationBundleName(bundleName);
			}
			return global::Sekai.AssetBundleNames.GetVirtualLiveStageAnimationBundleName(bundleName);
		}

		public void UpdateRhythm(global::Sekai.Live.MusicScoreInfo info)
		{
			if (!(info.time > 0f))
			{
				return;
			}
			foreach (StageAnimationTarget key in playingAnimationDict.Keys)
			{
				IRhythmEvent[] array = playingAnimationDict[key];
				global::CP.PlayableAnimator playableAnimator = playableAnimatorDict[key];
				if (array.Length < 1)
				{
					continue;
				}
				long num = 0L;
				int num2 = 0;
				while (true)
				{
					IRhythmEvent rhythmEvent = array[(nint)num];
					if (rhythmEvent != null && rhythmEvent.LoopBars > 0f)
					{
						int bar = rhythmEvent.Bar;
						float barProgress = rhythmEvent.BarProgress;
						float loopBars = rhythmEvent.LoopBars;
						if (playableAnimator is null)
						{
							throw new global::System.NullReferenceException();
						}
						playableAnimator.SetAnimationNormalizeTime(num2, global::ReSekai.Decompiler.NativeImports.fmodf((info.barProgress + (float)info.bar - (barProgress + (float)bar)) / loopBars, 1f));
					}
					if (num + 1L >= array.Length)
					{
						break;
					}
					num++;
					num2++;
				}
			}
		}

		private int GetAnimationLayer(string bundleName, string[] animationLayerKeyArray)
		{
			int num = animationLayerKeyArray.Length;
			int num4;
			if (num >= 1)
			{
				long num2 = 0L;
				uint num3 = (uint)num;
				num4 = 0;
				while (true)
				{
					if ((uint)num2 >= num3)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					if (bundleName == null)
					{
						throw new global::System.NullReferenceException();
					}
					if (bundleName.StartsWith(animationLayerKeyArray[(nint)num2]))
					{
						break;
					}
					int num5 = animationLayerKeyArray.Length;
					if (num2 + 1L < num5)
					{
						num2++;
						num3 = (uint)num5;
						num4++;
						continue;
					}
					num4 = -1;
					break;
				}
			}
			else
			{
				num4 = -1;
			}
			return num4;
		}

		private void UnloadTimelineStageTakeOverOnly()
		{
			if (!_isStageTakeOver)
			{
				return;
			}
			global::System.Collections.Generic.List<global::UnityEngine.Playables.PlayableDirector> playableDirectors = _playableDirectors;
			if (playableDirectors != null)
			{
				foreach (global::UnityEngine.Playables.PlayableDirector item in playableDirectors)
				{
					item.Stop();
					UnityEngine.Object.Destroy(item.gameObject);
				}
				global::System.Collections.Generic.List<global::UnityEngine.Playables.PlayableDirector> playableDirectors2 = _playableDirectors;
				int count = playableDirectors2.Count;
				playableDirectors2.Clear();
			}
			global::Sekai.LiveData liveData = _liveData;
			if (liveData != null)
			{
				long num = 0L;
				while (true)
				{
					if (num >= liveData.TimelineBundleNames.Length)
					{
						_isStageTakeOver = false;
						return;
					}
					global::Sekai.AssetManager instance = CP.SingletonMonoBehaviour<global::Sekai.AssetManager>.Instance;
					string[] timelineBundleNames = _liveData.TimelineBundleNames;
					if ((uint)num >= (uint)timelineBundleNames.Length)
					{
						throw new global::System.IndexOutOfRangeException();
					}
					if (instance is null)
					{
						break;
					}
					instance.Dispose(timelineBundleNames[(nint)num]);
					liveData = _liveData;
					num++;
				}
				throw new global::System.NullReferenceException();
			}
			_isStageTakeOver = false;
		}

		// ================= SekaiVR layer-visibility API (additive) =================
		// These drive the per-category GameObjects the panel toggles. They only SetActive on
		// objects this manager already owns; the timeline can re-activate stage/decoration
		// objects, so LayerPanel re-applies the desired state every LateUpdate.

		private static void SetActiveSafe(global::UnityEngine.GameObject go, bool active)
		{
			if (go != null && go.activeSelf != active)
			{
				go.SetActive(active);
			}
		}

		public void SetStageVisible(bool visible)
		{
			SetActiveSafe(stageObject.stage, visible);
			SetActiveSafe(stageObject.mcExtension, visible);
			SetActiveSafe(stageObject.extentionModel, visible);
			SetActiveSafe(stageObject.musicExtensionModel, visible);
			global::UnityEngine.GameObject[] decorations = stageObject.decorations;
			if (decorations != null)
			{
				for (int i = 0; i < decorations.Length; i++)
				{
					SetActiveSafe(decorations[i], visible);
				}
			}
			for (int i = 0; i < stageObjectModels.Count; i++)
			{
				SetActiveSafe(stageObjectModels[i], visible);
			}
		}

		public void SetCharactersVisible(bool visible)
		{
			global::Sekai.Core.CharacterModel[] array = characterModels;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != null)
				{
					SetActiveSafe(array[i].gameObject, visible);
				}
			}
		}

		public void SetEffectsVisible(bool visible)
		{
			global::System.Collections.Generic.List<global::Sekai.Core.VirtualLive.EffectController> list = effects;
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i] != null)
				{
					SetActiveSafe(list[i].gameObject, visible);
				}
			}
		}

		public void SetLightsVisible(bool visible)
		{
			if (DirectionalLight != null) SetActiveSafe(DirectionalLight.gameObject, visible);
			if (AmbientLight != null) SetActiveSafe(AmbientLight.gameObject, visible);
			if (GlobalSpotLight != null) SetActiveSafe(GlobalSpotLight.gameObject, visible);
			if (FlareLight != null) SetActiveSafe(FlareLight.gameObject, visible);
			if (CharacterShadowLight != null) SetActiveSafe(CharacterShadowLight.gameObject, visible);
			foreach (global::System.Collections.Generic.KeyValuePair<string, global::Sekai.Core.SekaiCharacterAmbientLight> kv in CharacterAmbientLights)
			{
				if (kv.Value != null) SetActiveSafe(kv.Value.gameObject, visible);
			}
			foreach (global::System.Collections.Generic.KeyValuePair<string, global::Sekai.Core.SekaiCharacterRimLight> kv in CharacterRimLights)
			{
				if (kv.Value != null) SetActiveSafe(kv.Value.gameObject, visible);
			}
		}

		// Hide the environment meshes (name matched) parented under the stage root and clear any
		// skybox contribution; combined with the camera clear colour this yields the background.
		public void SetBackgroundVisible(bool visible)
		{
			if (Root == null) return;
			global::UnityEngine.Renderer[] renderers = Root.GetComponentsInChildren<global::UnityEngine.Renderer>(true);
			for (int i = 0; i < renderers.Length; i++)
			{
				string n = renderers[i].name.ToLowerInvariant();
				if (n.Contains("bg") || n.Contains("env") || n.Contains("sky") || n.Contains("backdrop") || n.Contains("floor") || n.Contains("background"))
				{
					SetActiveSafe(renderers[i].gameObject, visible);
				}
			}
			if (!visible)
			{
				global::UnityEngine.RenderSettings.skybox = null;
			}
		}

		// Stage video screens = the SubCamera / monitor feed. Official has no show/hide toggle for this
		// (only 大屏清晰度 = ReSekaiRenderQuality.monitor resolution), so we toggle the sub-camera root.
		public void SetStageScreenVisible(bool visible)
		{
			SetActiveSafe(SubCameraRootObject, visible);
			if (SubCamera != null)
			{
				SetActiveSafe(SubCamera.gameObject, visible);
			}
		}

		// Apply the configured clear colour / passthrough alpha to every camera under the stage.
		public void ApplyBackgroundToCameras()
		{
			global::UnityEngine.Camera[] cams = (Root != null)
				? Root.GetComponentsInChildren<global::UnityEngine.Camera>(true)
				: new global::UnityEngine.Camera[0];
			global::UnityEngine.Color clear = global::Sekai.VR.VRConfig.EffectiveClearColor;
			for (int i = 0; i < cams.Length; i++)
			{
				global::UnityEngine.Camera c = cams[i];
				c.clearFlags = global::UnityEngine.CameraClearFlags.SolidColor;
				c.backgroundColor = clear;
			}
			if (global::Sekai.VR.VRConfig.Passthrough)
			{
				global::UnityEngine.RenderSettings.skybox = null;
			}
		}

		// ================= SekaiVR ground alignment (additive) =================
		// ⏸ CANCELLED 2026-12-09 by user: official build already has reset/spots. Self-built
		// "stage floor -> XR ground" dropped. Kept for reference only; never called (LayerPanel
		// auto-install is off). Revisit only if characters float under passthrough later.
		private bool baseRootCaptured;
		private float baseRootY;

		// Estimate the stage floor world Y. Preferred: the lowest character root (performers stand on
		// the floor, so their feet Y == stage floor) — this is how upstream ReSekaiVR.StageSpot finds the
		// stage level and it survives the stage mesh being hidden. Fallback: stage renderer bounds
		// bottom (ignoring env-dome-sized bounds). Returned relative to Root so it survives reposition.
		public float MeasureStageFloorLocalY()
		{
			if (Root == null)
			{
				return global::Sekai.VR.VRConfig.AutoGroundOffset;
			}
			// 1) character feet (most direct, matches upstream StageSpot).
			float floorY = float.PositiveInfinity;
			global::Sekai.Core.CharacterModel[] cm = characterModels;
			for (int i = 0; i < cm.Length; i++)
			{
				if (cm[i] == null) continue;
				float y = cm[i].transform.position.y;
				if (y < floorY) floorY = y;
			}
			// 2) fallback: stage mesh bounds bottom.
			if (float.IsPositiveInfinity(floorY) && stageObject.stage != null)
			{
				global::UnityEngine.Renderer[] rs = stageObject.stage.GetComponentsInChildren<global::UnityEngine.Renderer>(true);
				for (int i = 0; i < rs.Length; i++)
				{
					if (rs[i] == null) continue;
					global::UnityEngine.Bounds b = rs[i].bounds;
					if (b.size.x > 200f || b.size.y > 200f || b.size.z > 200f) continue; // skip env dome
					if (b.min.y < floorY) floorY = b.min.y;
				}
			}
			if (float.IsPositiveInfinity(floorY))
			{
				return global::Sekai.VR.VRConfig.AutoGroundOffset;
			}
			return floorY - Root.position.y;
		}

		// Shift the live-content Root so the measured stage floor sits at world Y=0 (the XR floor).
		// Called every frame from LayerPanel so timeline/respawn cannot re-float the content.
		public void ApplyGroundAlign()
		{
			if (Root == null)
			{
				return;
			}
			if (!baseRootCaptured)
			{
				baseRootY = Root.position.y;
				baseRootCaptured = true;
			}
			global::UnityEngine.Vector3 p = Root.position;
			p.y = baseRootY - (global::Sekai.VR.VRConfig.AutoGroundOffset + global::Sekai.VR.VRConfig.GroundTune);
			Root.position = p;
		}

		// Reset the captured base (e.g. after a fresh scene load) so the next apply re-anchors.
		public void ResetGroundBase()
		{
			baseRootCaptured = false;
		}
	}
}
