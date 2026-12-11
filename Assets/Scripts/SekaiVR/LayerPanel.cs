using Sekai.Core.VirtualLive;
using UnityEngine;
using G = global::ReSekai.ReSekaiGui;
using Look = global::ReSekai.ReSekaiGui.Look;
using ReSekai;

namespace Sekai.VR
{
	// Runtime layer panel for the Quest/PC fork. Self-installs (no scene wiring). Drawn with the
	// project's own immediate-mode toolkit (ReSekaiGui) so it matches the native HUD style
	// (rounded floating card, line icons, auto-fade) instead of a raw debug panel.
	//
	// ⏸ PAUSED 2026-12-09: the official mobile build is expected to ship its own VR viewing +
	// layer toggles (character/effect/audience/stage/stage-screen), so most of this panel will be
	// redundant. Kept (not deleted) as reference; do NOT extend. Possible surviving increment =
	// AR passthrough only (unconfirmed). Ground-align + background-transparency hooks may still be
	// ours if official doesn't cover them.
	//
	// NOTE: this is the OnGUI (flat / PC / touch) panel. In a stereo VR build a hand/controller
	// ray cannot hit OnGUI; the world-space uGUI variant (VRWorldPanel) is the XR-pokeable target.
	[DisallowMultipleComponent]
	public class LayerPanel : MonoBehaviour
	{
		private const float RefreshInterval = 0.5f;
		private const float IdleFadeSeconds = 3.5f;

		private VirtualLiveController controller;
		private StageManager stage;
		private bool panelVisible = true;
		private float lastScan;
		private bool dirty = true;
		private bool groundMeasured;

		private float fade = 1f;
		private float idle;

		// UNFROZEN 2026-12-09: user wants our own layer panel now (not waiting for official mobile).
		// This OnGUI panel runs the toggle-apply logic on every platform; on Android it draws no UI
		// (the world-space VRWorldPanel is the Quest UI) — see OnGUI's platform gate.
		public static readonly bool AutoInstallEnabled = false; // C3r: replaced by VRWorldMenu; disable old in-scene panel

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Bootstrap()
		{
			if (!AutoInstallEnabled)
			{
				return;
			}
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
			if (Input.GetKeyDown(KeyCode.F1))
			{
				panelVisible = !panelVisible;
			}

			if (Time.unscaledTime - lastScan > RefreshInterval)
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

			// Re-apply every frame: timelines and MV bindings can re-activate / re-float objects.
			stage.SetStageVisible(VRConfig.ShowStage);
			stage.SetCharactersVisible(VRConfig.ShowCharacters);
			stage.SetEffectsVisible(VRConfig.ShowEffects);
			stage.SetLightsVisible(VRConfig.ShowLights);
			stage.SetStageScreenVisible(VRConfig.ShowStageScreen);
			if (controller.Avatar != null)
			{
				controller.Avatar.AudienceVisible = VRConfig.ShowAudience;
			}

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

		private void SetBg(Color c)
		{
			VRConfig.BackgroundColor = c;
			VRConfig.BackgroundAlpha = c.a;
			VRConfig.Passthrough = false;
			MarkDirty();
		}

		private void OnGUI()
		{
			G.Begin();

			// On Quest the world-space VRWorldPanel is the UI; skip the flat OnGUI there.
			if (Application.platform == RuntimePlatform.Android)
			{
				G.End();
				return;
			}

			// Background UI is platform-split (user correction): Quest/Android = transparency only
			// (no colour presets); PC/Windows = colour change (delivery #1). Layers + ground always.
			bool isQuest = Application.platform == RuntimePlatform.Android;

			Rect area = G.Area;
			float w = 320f;

			if (!panelVisible)
			{
				Rect hint = new Rect(area.x + 16f, area.yMax - 44f, 260f, 28f);
				G.Line(hint, "图层面板  F1", 13, G.Alpha(G.TextFaint, 0.8f));
				G.End();
				return;
			}

			float h = 560f;
			Rect box = new Rect(area.xMax - w - 16f, area.y + 16f, w, h);

			// Auto-fade: bright on interaction / hover, dim when idle.
			Vector2 gp = G.ScreenToGui(Input.mousePosition);
			bool hover = box.Contains(gp);
			bool interacting = hover || Input.GetMouseButtonDown(0) || Input.GetMouseButton(0) || Input.touchCount > 0;
			if (interacting)
			{
				idle = 0f;
			}
			else
			{
				idle += Time.unscaledDeltaTime;
			}
			float target = (idle > IdleFadeSeconds) ? 0.4f : 1f;
			fade = Mathf.Lerp(fade, target, Time.unscaledDeltaTime * 4f);

			Color saved = GUI.color;
			GUI.color = new Color(1f, 1f, 1f, fade);

			// Card.
			G.Glow(new Rect(box.center.x - 200f, box.y, 400f, h), G.Accent(0.05f * fade));
			G.Round(box, 18f, G.PanelFill);
			G.Round(new Rect(box.x, box.y, box.width, 46f), 18f, G.Alpha(G.Raised, 0.6f));

			float x = box.x + 16f;
			float row = box.y + 12f;
			const float rowH = 30f;
			const float gap = 4f;

			ReSekaiIcons.Draw(new Rect(x, row + 6f, 22f, 22f), ReSekaiIcon.List, G.AccentColor, 22f);
			G.Line(new Rect(x + 30f, row, box.width - 46f, rowH + 4f), "图层 / Layers", 17, G.TextColor, true);
			row += 46f;

			// Passthrough + layer switches.
			VRConfig.Passthrough = Switch(new Rect(x, row, box.width - 32f, rowH), "透视透明  Passthrough", VRConfig.Passthrough, 1); row += rowH + gap;
			VRConfig.ShowStage = Switch(new Rect(x, row, box.width - 32f, rowH), "舞台  Stage", VRConfig.ShowStage, 2); row += rowH + gap;
			VRConfig.ShowCharacters = Switch(new Rect(x, row, box.width - 32f, rowH), "角色  Characters", VRConfig.ShowCharacters, 3); row += rowH + gap;
			VRConfig.ShowEffects = Switch(new Rect(x, row, box.width - 32f, rowH), "特效  Effects", VRConfig.ShowEffects, 4); row += rowH + gap;
			VRConfig.ShowLights = Switch(new Rect(x, row, box.width - 32f, rowH), "灯光  Lights", VRConfig.ShowLights, 5); row += rowH + gap;
			VRConfig.ShowBackground = Switch(new Rect(x, row, box.width - 32f, rowH), "背景网格  Background", VRConfig.ShowBackground, 6); row += rowH + gap;
			VRConfig.ShowAudience = Switch(new Rect(x, row, box.width - 32f, rowH), "观众席  Audience", VRConfig.ShowAudience, 8); row += rowH + gap;
			VRConfig.ShowStageScreen = Switch(new Rect(x, row, box.width - 32f, rowH), "舞台屏幕  Stage screen", VRConfig.ShowStageScreen, 9); row += rowH + gap;

			if (!isQuest)
			{
				row += 6f;
				G.Line(new Rect(x, row, box.width, 20f), "背景色  Background", 13, G.TextDim); row += 24f;
				float bw = (box.width - 32f - 16f) / 3f;
				if (G.Button(new Rect(x, row, bw, 34f), "黑", ReSekaiIcon.None, Look.Panel)) SetBg(VRConfig.Black);
				if (G.Button(new Rect(x + bw + 8f, row, bw, 34f), "绿幕", ReSekaiIcon.None, Look.Panel)) SetBg(VRConfig.GreenScreen);
				if (G.Button(new Rect(x + 2 * (bw + 8f), row, bw, 34f), "白", ReSekaiIcon.None, Look.Panel)) SetBg(VRConfig.White);
				row += 40f;
				VRConfig.BackgroundAlpha = Step(new Rect(x, row, box.width - 32f, 24f), "背景 alpha", VRConfig.BackgroundAlpha, 0f, 1f, 0.1f); row += 28f;
			}

			row += 4f;
			G.Line(new Rect(x, row, box.width, 20f), "地面  Ground (贴地)", 13, G.TextDim); row += 24f;
			VRConfig.GroundAlignEnabled = Switch(new Rect(x, row, box.width - 32f, rowH), "贴地对齐  Align", VRConfig.GroundAlignEnabled, 7); row += rowH + gap;
			if (G.Button(new Rect(x, row, (box.width - 40f) / 2f, 34f), "测地面", ReSekaiIcon.Refresh, Look.Panel))
			{
				ResolveController();
				if (stage != null) { VRConfig.AutoGroundOffset = stage.MeasureStageFloorLocalY(); VRConfig.GroundTune = 0f; groundMeasured = true; VRConfig.Save(); }
			}
			if (G.Button(new Rect(x + (box.width - 40f) / 2f + 8f, row, (box.width - 40f) / 2f, 34f), "重锚", ReSekaiIcon.Undo, Look.Panel))
			{
				if (stage != null) stage.ResetGroundBase();
			}
			row += 40f;
			VRConfig.GroundTune = Step(new Rect(x, row, box.width - 32f, 24f), "高度微调 (m)", VRConfig.GroundTune, -3f, 3f, 0.1f); row += 28f;

			string status = controller == null ? "未进入演出" : ("地板高度 " + VRConfig.AutoGroundOffset.ToString("F2") + " m");
			G.Line(new Rect(x, row, box.width - 32f, 20f), status, 12, G.TextFaint);

			GUI.color = saved;
			G.End();
		}

		// A labelled switch row using the native toolkit; returns the new state and persists on change.
		private bool Switch(Rect r, string label, bool value, int hint)
		{
			bool next = G.SwitchButton(r, label, value, Look.Panel, 15, null);
			if (next != value)
			{
				MarkDirty();
			}
			return next;
		}

		// A value with minus / plus step buttons (the toolkit exposes no public slider). Persists on change.
		private float Step(Rect r, string label, float value, float min, float max, float step)
		{
			float wv = Mathf.Max(60f, r.width - 120f);
			G.Line(new Rect(r.x, r.y, wv, r.height), label, 13, G.TextDim);
			Rect minus = new Rect(r.x + wv, r.y, 36f, r.height);
			Rect plus = new Rect(r.xMax - 36f, r.y, 36f, r.height);
			Rect val = new Rect(minus.xMax + 6f, r.y, Mathf.Max(0f, plus.x - (minus.xMax + 6f)), r.height);
			if (G.Button(minus, "−", ReSekaiIcon.None, Look.Ghost)) { value = Mathf.Clamp(value - step, min, max); MarkDirty(); }
			if (G.Button(plus, "+", ReSekaiIcon.None, Look.Ghost)) { value = Mathf.Clamp(value + step, min, max); MarkDirty(); }
			G.Text(val, value.ToString("F2"), 13, G.TextColor, false, TextAnchor.MiddleCenter);
			return value;
		}
	}
}
