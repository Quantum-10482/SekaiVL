using UnityEngine;
using G = global::ReSekai.ReSekaiGui;

namespace ReSekai
{
	/// <summary>
	/// The VR drawer (Windows and Quest): how to watch (off, both eyes in the window, SteamVR; a Quest has no choice), the
	/// eye sharpness, the viewing spot, and which parts of the live the VR picture shows. The VR itself is <see cref="ReSekaiVR"/>.
	/// </summary>
	public partial class ReSekaiPlayerHud
	{
		private static readonly string[] SpotButtonLabels = { "上一个位置", "下一个位置", "回到起点" };

		private ReSekaiVR vr;

		/// <summary>The player's VR; null where there is none (it is added on Windows and on a Quest only).</summary>
		private ReSekaiVR VR
		{
			get
			{
				if (vr == null && player is Component owner) vr = owner.GetComponent<ReSekaiVR>();
				return vr;
			}
		}

		private void DrawVRTab()
		{
			ReSekaiVR v = VR;
			if (v == null) return;
			bool quest = ReSekaiVRBase.Headset != null;
			G.LHeading(quest ? "观看" : "观看方式");
			int pick;
			if (!quest)
			{
				pick = G.LSegmented(ReSekaiVR.ModeLabels, (int)v.Mode);
				if (pick >= 0 && pick != (int)v.Mode) v.SetMode((ReSekaiVRMode)pick);
			}
			if (v.StatusText != null) G.LCaption(v.StatusText);
			if (v.Mode != ReSekaiVRMode.Off)
			{
				G.LCaption(v.Mode == ReSekaiVRMode.Preview ? ReSekaiVR.PreviewHelp : quest ? ReSekaiVR.QuestHelp : ReSekaiVR.HeadsetHelp);
				GUILayout.Space(10f);
				G.LLabel("清晰度");
				pick = G.LSegmented(ReSekaiVR.ScaleLabels, v.ScaleIndex);
				if (pick >= 0) v.ScaleIndex = pick;
				if (v.ScaleIndex == ReSekaiVR.ScaleLabels.Length - 1) G.LCaption("画面一顿一顿时，请调低一档");
				if (v.Mode != ReSekaiVRMode.Preview)
				{
					GUILayout.Space(10f);
					G.LLabel("右摇杆转身");
					pick = G.LSegmented(ReSekaiVR.TurnLabels, v.SmoothTurn ? 1 : 0);
					if (pick >= 0) v.SmoothTurn = pick == 1;
					G.LCaption("容易晕的话，用「每次 30°」");
				}
				if (v.IsRendering)
				{
					GUILayout.Space(10f);
					G.LLabel("观看位置");
					int button = G.LButtonRow(SpotButtonLabels);
					if (button == 0) v.NextSpot(-1);
					else if (button == 1) v.NextSpot(1);
					else if (button == 2) v.Recenter();
				}
			}

			G.LSeparator();
			G.LHeading("VR 里显示");
			ReSekaiVRLayers layers = v.Layers;
			int last = ReSekaiVRLayers.Order.Length - 1;
			for (int i = 0; i <= last; i++)
			{
				ReSekaiVRLayer layer = ReSekaiVRLayers.Order[i];
				bool shown = layers.IsShown(layer);
				bool wanted = G.LSwitchRow(ReSekaiVRLayers.Labels[i], shown, ReSekaiVRLayers.Notes[i], i > 0, i < last);
				if (wanted != shown) layers.SetShown(layer, wanted);
			}
			if (player.AudienceVisible == false && layers.IsShown(ReSekaiVRLayer.Audience))
			{
				G.LCaption("观众席当前未显示：请在「设置」中打开");
			}
			if (quest && ReSekaiVRBase.Headset.CanSeeThrough) G.LCaption("关掉「舞台」，角色就站在你的房间里");
			G.LCaption(quest ? "只改变头显里的画面；舞台屏幕里播放的内容和录制不受影响" : "只改变头显和预览里的画面；舞台屏幕里播放的内容和录制不受影响");
		}
	}
}
