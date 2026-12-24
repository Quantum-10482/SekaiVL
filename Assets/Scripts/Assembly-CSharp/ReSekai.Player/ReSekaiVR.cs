using System;
using System.Collections.Generic;
using UnityEngine;
using Valve.VR;

namespace ReSekai
{
	/// <summary>
	/// Watching the live in VR (Windows, Quest): at real size from a viewing spot, the head turning the view and the
	/// controllers (or the keyboard) walking, turning and switching spots; A plays and pauses, X and Y step back and
	/// forward. The headset, the preview and the rendering are the shared <see cref="ReSekaiVRBase"/>; this is the live's
	/// part: the player's camera, the spots, the effects that only work on a flat picture and the parts left out. On a
	/// Quest it is on whenever a live is, starts on the stage, and without the stage the room shows (<see cref="SeeThrough"/>).
	/// </summary>
	[DefaultExecutionOrder(1000)]
	public sealed class ReSekaiVR : ReSekaiVRBase
	{
		public const string PreviewHelp = "拖动画面转头；WASD 走动，E/Q 升降，Tab 换位置，R 回到起点";
		public const string HeadsetHelp = "左摇杆走动，推得越多走得越快；右摇杆左右转身、上下升降；A 播放/暂停，B 换位置，X/Y 后退/前进 10 秒，按下左摇杆回到起点。键盘同预览（拖动画面转身）";

		public const string QuestHelp = "左摇杆走动，推得越多走得越快；右摇杆左右转身、上下升降；A 播放/暂停，B 换位置，X/Y 后退/前进 10 秒，按下左摇杆回到起点。左手菜单键打开或收起这块面板，手柄指着它时，扳机点按，摇杆滚动，握住侧键可以搬动它";

		private const long SeekStepMs = 10000L;
		private const float StandingEyes = 1.6f;

		private struct Spot
		{
			public string Label;
			public Vector3 Position; // the eyes
			public float Yaw;
			public bool OnStage; // worked out from the performers when picked
		}

		private IReSekaiPlayer player;
		private ReSekaiFlatEffectsOff flat;
		private ReSekaiVRLayers layers;
		private readonly List<Spot> spots = new List<Spot>();
		private int spotIndex;
		private bool toStage; // on a Quest: onto the stage as soon as there are performers
		private ReSekaiSeeThrough seeThrough;

		/// <summary>The parts of the live the eyes leave out.</summary>
		public ReSekaiVRLayers Layers => layers ??= new ReSekaiVRLayers(transform);

		public override string SpotLabel => spots.Count > 0 ? spots[spotIndex].Label : null;

		public void Setup(IReSekaiPlayer owner)
		{
			player = owner;
		}

		// ------------------------------------------------------------------ the live's part of the VR

		protected override Camera EyeCamera => player?.MainCamera;

		protected override string CannotStart()
		{
			if (player == null || player.Phase != ReSekaiPlayerPhase.Ready) return "演出加载完再开 VR";
			if (player.IsRecorderBusy) return "录制中不能开 VR";
			return null;
		}

		protected override bool KeepRunning(out string reason)
		{
			reason = null;
			if (player == null || player.Phase != ReSekaiPlayerPhase.Ready) return false;
			if (player.IsRecorderBusy)
			{
				reason = "开始录制时关掉了 VR";
				return false;
			}
			return true;
		}

		protected override void OnRenderingStarted(Camera camera)
		{
			ReSekaiFreeCamera free = player.FreeCamera;
			flat = new ReSekaiFlatEffectsOff(camera.gameObject.layer);
			free.enabled = false;
			BuildSpots(free.Position, free.Yaw);
			spotIndex = 0;
			toStage = Mode == ReSekaiVRMode.Headset;
		}

		protected override void OnRenderingStopped(Vector3 head, float yaw)
		{
			flat?.Dispose();
			flat = null;
			seeThrough?.Dispose();
			seeThrough = null;
			ReSekaiFreeCamera free = player?.FreeCamera;
			if (free != null)
			{
				free.enabled = true;
				// Carry on from where the head was, looking level.
				free.SetPoseImmediate(head, Quaternion.Euler(0f, yaw, 0f), free.FieldOfView, 0f);
			}
		}

		protected override void ShowMirror(Texture eyes)
		{
			if (player != null && player.FrontView != null) player.FrontView.OverrideTexture = eyes;
		}

		protected override int EyeMsaa
		{
			get
			{
				RenderTexture source = player.RenderTexture;
				return source != null ? Mathf.Max(1, source.antiAliasing) : 1;
			}
		}

		/// <summary>On a Quest, with the stage left out: the performers stand in the room.</summary>
		public override bool SeeThrough => Mode == ReSekaiVRMode.Headset && Headset.CanSeeThrough && !Layers.IsShown(ReSekaiVRLayer.Stage);

		/// <summary>The practice mirror.</summary>
		protected override bool SwapSides => player?.FrontView != null && player.FrontView.Mirrored;

		protected override void CopyEye(RenderTexture render, RenderTexture picture, bool flip)
		{
			if (SeeThrough) seeThrough.Copy(render, picture, flip);
			else base.CopyEye(render, picture, flip);
		}

		protected override void BeginEyes(Camera camera)
		{
			flat.Begin();
			Layers.Begin(camera.cullingMask);
			if (SeeThrough) (seeThrough ??= new ReSekaiSeeThrough()).Begin(camera, EyeSize, EyeMsaa);
		}

		protected override void EndEyes(Camera camera)
		{
			seeThrough?.End();
			Layers.End();
			flat.End();
		}

		// Between the frames the camera stays at the head: the performers look at it, the lock-on reads it.
		protected override void PlaceCamera(Vector3 head, Quaternion turn)
		{
			base.PlaceCamera(head, turn);
			player.FreeCamera.AnchorTransform.SetPositionAndRotation(head, turn);
		}

		protected override void LateUpdate()
		{
			// On a Quest there is no other way to watch: on with every live, and again after a recording.
			if (Headset != null && Mode == ReSekaiVRMode.Off && CannotStart() == null) SetMode(ReSekaiVRMode.Headset);
			base.LateUpdate();
		}

		protected override void AfterInput(float dt)
		{
			if (!toStage || !StageSpot(out _)) return;
			toStage = false;
			spotIndex = spots.FindIndex(s => s.OnStage);
			PlaceAt(spotIndex);
		}

		protected override void StickMove(Vector2 walk, float rise, float dt)
		{
			if (walk != Vector2.zero || rise != 0f) toStage = false;
			base.StickMove(walk, rise, dt);
		}

		// The HUD locks the camera keys while a field is typed in or a dialog is open.
		protected override bool InputLocked => player.FreeCamera.InputLocked;

		protected override bool PointerOverUi(Vector2 screenPosition)
		{
			ReSekaiFreeCamera free = player.FreeCamera;
			return free.IsOverUi != null && free.IsOverUi(screenPosition);
		}

		protected override void OnButtonsPressed(int hand, ulong pressed)
		{
			if (hand == 1 && Pressed(pressed, EVRButtonId.k_EButton_A)) player.TogglePause();
			if (hand == 0 && Pressed(pressed, EVRButtonId.k_EButton_A)) player.Seek(player.Clock.CurrentTimeMs - SeekStepMs);
			if (hand == 0 && Pressed(pressed, EVRButtonId.k_EButton_ApplicationMenu)) player.Seek(player.Clock.CurrentTimeMs + SeekStepMs);
		}

		// ------------------------------------------------------------------ spots

		private void BuildSpots(Vector3 position, float yaw)
		{
			spots.Clear();
			spots.Add(new Spot { Label = "开始的位置", Position = position, Yaw = yaw });
			Quaternion front = Quaternion.Euler(0f, ReSekaiPlayerApp.FrontYaw, 0f);
			foreach (string key in new[] { "front", "close", "stage", "left", "right", "high" })
			{
				if (key == "stage")
				{
					spots.Add(new Spot { Label = "台上", OnStage = true, Yaw = ReSekaiPlayerApp.FrontYaw });
					continue;
				}
				ReSekaiFreeCamera.Preset preset = Array.Find(ReSekaiFreeCamera.Presets, p => p.Key == key);
				Vector3 eyes = front * preset.Position;
				Vector3 look = front * preset.LookAt - eyes;
				spots.Add(new Spot { Label = preset.Label, Position = eyes, Yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg });
			}
		}

		/// <summary>On the stage 2.5 m in front of the performers, at standing eye height, facing them.</summary>
		private bool StageSpot(out Vector3 position)
		{
			position = Vector3.zero;
			int count = 0;
			float floor = float.MaxValue;
			for (int i = 0; i < player.CharacterCount; i++)
			{
				Sekai.Core.CharacterModel model = player.GetCharacterAtIndex(i);
				if (model == null || !model.gameObject.activeInHierarchy) continue;
				Vector3 p = model.transform.position;
				position += p;
				floor = Mathf.Min(floor, p.y);
				count++;
			}
			if (count == 0) return false;
			position /= count;
			Quaternion front = Quaternion.Euler(0f, ReSekaiPlayerApp.FrontYaw, 0f);
			position = new Vector3(position.x, floor + StandingEyes, position.z) + front * new Vector3(0f, 0f, -2.5f);
			return true;
		}

		public override void NextSpot(int step = 1)
		{
			if (!IsRendering || spots.Count == 0) return;
			toStage = false;
			for (int tries = 0; tries < spots.Count; tries++)
			{
				spotIndex = (spotIndex + step + spots.Count) % spots.Count;
				if (!spots[spotIndex].OnStage || StageSpot(out _)) break;
			}
			PlaceAt(spotIndex);
		}

		protected override void PlaceAtStart()
		{
			PlaceAt(spotIndex);
		}

		/// <summary>Puts the head at the spot, the view level and turned the spot's way.</summary>
		private void PlaceAt(int index)
		{
			Spot spot = spots[index];
			Vector3 eyes = spot.Position;
			if (spot.OnStage && !StageSpot(out eyes)) eyes = spots[0].Position;
			// A Quest knows its height above the real floor: the stage's floor lies on it, so the performers stand on it too.
			else if (spot.OnStage && Mode == ReSekaiVRMode.Headset) eyes.y += HmdLocalPosition.y * WorldScale - StandingEyes;
			PlaceHead(eyes, spot.Yaw);
		}
	}
}
