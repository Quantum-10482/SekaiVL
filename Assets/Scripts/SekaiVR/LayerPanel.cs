using Sekai.Core.VirtualLive;
using UnityEngine;

namespace Sekai.VR
{
	// Runtime layer panel for the Quest fork. Self-installs (no scene wiring) and offers a
	// screen/OnGUI panel with per-category visibility (stage / characters / effects / lights /
	// background), background colour presets, and a passthrough toggle. The controller reference
	// is refreshed continuously because the live performance is loaded on demand.
	[DisallowMultipleComponent]
	public class LayerPanel : MonoBehaviour
	{
		private const float RefreshInterval = 0.5f;

		private VirtualLiveController controller;
		private StageManager stage;
		private bool panelVisible = true;
		private float lastScan;
		private bool dirty = true;
		private bool groundMeasured;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Bootstrap()
		{
			if (FindObjectOfType<LayerPanel>() != null)
			{
				return;
			}
			VRConfig.Load();
			GameObject go = new GameObject("SekaiVR LayerPanel");
			Object.DontDestroyOnLoad(go);
			go.AddComponent<LayerPanel>();
		}

		private void Update()
		{
			// Keyboard toggle (works in editor/flat test). VR controller toggling is wired in the
			// scene rig; see BUILD.md.
			if (Input.GetKeyDown(KeyCode.F1))
			{
				panelVisible = !panelVisible;
			}

			if (Time.unscaledTime - lastScan > 0.5f)
			{
				lastScan = Time.unscaledTime;
				ResolveController();
				dirty = true;
			}
		}

		private void LateUpdate()
		{
			if (stage == null)
			{
				ResolveController();
			}
			if (stage == null)
			{
				return;
			}

			// Re-apply every frame: timelines and MV bindings can re-activate objects mid-show.
			stage.SetStageVisible(VRConfig.ShowStage);
			stage.SetCharactersVisible(VRConfig.ShowCharacters);
			stage.SetEffectsVisible(VRConfig.ShowEffects);
			stage.SetLightsVisible(VRConfig.ShowLights);

			if (VRConfig.GroundAlignEnabled)
			{
				stage.ApplyGroundAlign();
			}

			if (dirty)
			{
				dirty = false;
				stage.SetBackgroundVisible(VRConfig.ShowBackground);
				stage.ApplyBackgroundToCameras();
			}
		}

		private void ResolveController()
		{
			controller = FindObjectOfType<VirtualLiveController>();
			stage = controller != null ? controller.Stage as StageManager : null;
			if (stage != null && !groundMeasured && VRConfig.GroundAlignEnabled)
			{
				// Measure once when the live stage first becomes available.
				VRConfig.AutoGroundOffset = stage.MeasureStageFloorLocalY();
				groundMeasured = true;
				VRConfig.Save();
			}
		}

		private void MarkDirty()
		{
			dirty = true;
			VRConfig.Save();
		}

		private void OnGUI()
		{
			if (!panelVisible)
			{
				GUI.Label(new Rect(10, Screen.height - 30, 320, 24), "Layer panel: F1 to show");
				return;
			}

			float w = 320f, h = 480f;
			Rect r = new Rect(10, 10, w, h);
			GUI.Box(r, "SekaiVR Layers  (F1 hide)");
			float x = r.x + 10f;
			float y = r.y + 26f;
			const float rowH = 24f;

			VRConfig.Passthrough = GUI.Toggle(new Rect(x, y, w - 20, rowH), VRConfig.Passthrough, "Passthrough (transparent bg)"); y += rowH + 2;
			VRConfig.ShowStage = GUI.Toggle(new Rect(x, y, w - 20, rowH), VRConfig.ShowStage, "Stage / 舞台"); y += rowH;
			VRConfig.ShowCharacters = GUI.Toggle(new Rect(x, y, w - 20, rowH), VRConfig.ShowCharacters, "Characters / 角色"); y += rowH;
			VRConfig.ShowEffects = GUI.Toggle(new Rect(x, y, w - 20, rowH), VRConfig.ShowEffects, "Effects / 特效"); y += rowH;
			VRConfig.ShowLights = GUI.Toggle(new Rect(x, y, w - 20, rowH), VRConfig.ShowLights, "Lights / 灯光"); y += rowH;
			VRConfig.ShowBackground = GUI.Toggle(new Rect(x, y, w - 20, rowH), VRConfig.ShowBackground, "Background meshes / 背景网格"); y += rowH + 6;

			if (GUI.Button(new Rect(x, y, 84, 26), "Black")) { SetBg(VRConfig.Black); }
			if (GUI.Button(new Rect(x + 90, y, 84, 26), "Green")) { SetBg(VRConfig.GreenScreen); }
			if (GUI.Button(new Rect(x + 180, y, 84, 26), "White")) { SetBg(VRConfig.White); }
			y += 30;

			float a = GUI.HorizontalSlider(new Rect(x, y + 6, w - 90, 18), VRConfig.BackgroundAlpha, 0f, 1f);
			if (!Mathf.Approximately(a, VRConfig.BackgroundAlpha)) { VRConfig.BackgroundAlpha = a; MarkDirty(); }
			GUI.Label(new Rect(x + w - 80, y, 80, 22), "alpha " + VRConfig.BackgroundAlpha.ToString("F2"));
			y += 30;

			// Ground alignment (VR "stand on the floor")
			GUI.Label(new Rect(x, y, w, 20), "-- Ground / 地面 --"); y += 20;
			VRConfig.GroundAlignEnabled = GUI.Toggle(new Rect(x, y, w - 20, rowH), VRConfig.GroundAlignEnabled, "Ground align / 贴地");
			if (GUI.changed) { VRConfig.Save(); }
			y += rowH;
			if (GUI.Button(new Rect(x, y, 130, 24), "Auto measure / 测地面"))
			{
				ResolveController();
				if (stage != null) { VRConfig.AutoGroundOffset = stage.MeasureStageFloorLocalY(); VRConfig.GroundTune = 0f; groundMeasured = true; VRConfig.Save(); }
			}
			if (GUI.Button(new Rect(x + 138, y, 120, 24), "Re-anchor / 重锚"))
			{
				if (stage != null) stage.ResetGroundBase();
			}
			y += 28;
			float g = GUI.HorizontalSlider(new Rect(x, y + 6, w - 130, 18), VRConfig.GroundTune, -3f, 3f);
			if (!Mathf.Approximately(g, VRConfig.GroundTune)) { VRConfig.GroundTune = g; VRConfig.Save(); }
			GUI.Label(new Rect(x + w - 120, y, 120, 22), "tune " + VRConfig.GroundTune.ToString("F2") + "m");
			y += 26;

			Color prev = GUI.contentColor;
			GUI.Label(new Rect(x, y, w - 20, 22), controller == null ? "(no live performance loaded)" : ("floorY " + VRConfig.AutoGroundOffset.ToString("F2") + "m"));
			GUI.contentColor = prev;
		}

		private void SetBg(Color c)
		{
			VRConfig.BackgroundColor = c;
			VRConfig.BackgroundAlpha = c.a;
			VRConfig.Passthrough = false;
			MarkDirty();
		}
	}
}
