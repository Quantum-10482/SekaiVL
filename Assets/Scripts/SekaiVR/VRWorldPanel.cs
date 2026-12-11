using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Sekai.VR
{
	// ⏸ PAUSED 2026-12-09: kept for reference only. Official mobile is expected to ship VR viewing
	// + layer toggles, so a self-built XR panel is likely redundant. Do NOT extend; revisit only if
	// we build a Quest passthrough layer that still needs a pokeable control surface.
	//
	// World-space uGUI panel — the pokeable target for VR hand-tracking / controllers (requirement
	// #4). Built at runtime with only UnityEngine.UI (compiles without the XR packages). It carries a
	// GraphicRaycaster, so once the editor adds an XRUIInput + a TrackedDeviceGraphicRaycaster and a
	// Ray Interactor (hand poke / controller select), a bare hand or controller can drive it.
	//
	// This is intentionally a minimal, functional scaffold: dark rounded-ish panel, accent-lit rows.
	// Final polish (real rounded sprite, icons, fonts) is editor-side.
	[DisallowMultipleComponent]
	public class VRWorldPanel : MonoBehaviour
	{
		// Assign in the editor to mount on an XR tracked anchor (e.g. a wrist / camera socket).
		// When null the panel floats in front of Camera.main and faces the viewer.
		public Transform attachTo;
		public float distance = 1.2f;
		public float scale = 0.0015f; // world units per GUI unit

		private readonly List<(Button btn, Text label, Func<bool> get, Action<bool> set)> toggles =
			new List<(Button, Text, Func<bool>, Action<bool>)>();
		private Font font;

		private void Start()
		{
			font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
			Build();
		}

		private void LateUpdate()
		{
			if (attachTo != null)
			{
				transform.position = attachTo.position;
				transform.rotation = attachTo.rotation;
				transform.localScale = Vector3.one * scale;
			}
			else if (Camera.main != null)
			{
				transform.position = Camera.main.transform.position + Camera.main.transform.forward * distance;
				transform.rotation = Quaternion.LookRotation(transform.position - Camera.main.transform.position);
				transform.localScale = Vector3.one * scale;
			}

			for (int i = 0; i < toggles.Count; i++)
			{
				var t = toggles[i];
				bool on = t.get();
				t.label.color = on ? new Color(0.224f, 0.772f, 0.733f) : new Color(0.65f, 0.69f, 0.75f); // accent vs dim
				var img = t.btn.GetComponent<Image>();
				if (img != null) img.color = new Color(0.13f, 0.15f, 0.2f, on ? 0.95f : 0.6f);
			}
		}

		private void Build()
		{
			Canvas canvas = gameObject.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.WorldSpace;
			canvas.sortingOrder = 100;
			gameObject.AddComponent<GraphicRaycaster>();

			RectTransform rt = (RectTransform)transform;
			rt.sizeDelta = new Vector2(560f, 720f);

			// Panel background.
			Image bg = NewImage("bg", new Vector2(0f, 0f), new Vector2(1f, 1f),
				new Vector2(280f, 360f), new Vector2(280f, 360f));
			bg.color = new Color(0.067f, 0.078f, 0.106f, 0.94f);

			AddTitle();

			// Rows (top -> bottom).
			float y = 260f;
			AddToggle("Passthrough", ref y, () => VRConfig.Passthrough, v => { VRConfig.Passthrough = v; VRConfig.Save(); });
			AddToggle("Stage", ref y, () => VRConfig.ShowStage, v => { VRConfig.ShowStage = v; VRConfig.Save(); });
			AddToggle("Characters", ref y, () => VRConfig.ShowCharacters, v => { VRConfig.ShowCharacters = v; VRConfig.Save(); });
			AddToggle("Effects", ref y, () => VRConfig.ShowEffects, v => { VRConfig.ShowEffects = v; VRConfig.Save(); });
			AddToggle("Lights", ref y, () => VRConfig.ShowLights, v => { VRConfig.ShowLights = v; VRConfig.Save(); });
			AddToggle("Background", ref y, () => VRConfig.ShowBackground, v => { VRConfig.ShowBackground = v; VRConfig.Save(); });
			AddToggle("Audience", ref y, () => VRConfig.ShowAudience, v => { VRConfig.ShowAudience = v; VRConfig.Save(); });
			AddToggle("Stage Screen", ref y, () => VRConfig.ShowStageScreen, v => { VRConfig.ShowStageScreen = v; VRConfig.Save(); });
			AddToggle("Ground Align", ref y, () => VRConfig.GroundAlignEnabled, v => { VRConfig.GroundAlignEnabled = v; VRConfig.Save(); });
			// Quest layer panel: transparency toggle (passthrough). No bg-colour buttons (Quest =
			// transparency only; colour change lives on the PC panel).
		}

		// Auto-spawn this world panel on Android (Quest) only; PC uses the OnGUI LayerPanel.
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Bootstrap()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return;
			}
			// C3r: disabled — the old world-space panel (placed in front of Camera.main, lands on the floor) is replaced
			// by the new SekaiXR VRWorldMenu (left-menu + controller ray). Do not auto-create it.
			return;
		}

		private void AddTitle()
		{
			Text t = NewText("title", new Vector2(280f, 330f), 26f, new Color(0.91f, 0.93f, 0.95f), true);
			t.text = "Layers  图层";
			t.alignment = TextAnchor.MiddleCenter;
		}

		private void AddToggle(string label, ref float y, Func<bool> get, Action<bool> set)
		{
			Button b = NewButton(label, y);
			Text lbl = b.GetComponentInChildren<Text>();
			Action fire = () => set(!get());
			b.onClick.AddListener(new UnityAction(fire));
			toggles.Add((b, lbl, get, set));
			y -= 70f;
		}

		private Button NewButton(string label, float y)
		{
			GameObject go = new GameObject("btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
			go.transform.SetParent(transform, false);
			RectTransform r = (RectTransform)go.transform;
			r.anchorMin = new Vector2(0.5f, 0.5f);
			r.anchorMax = new Vector2(0.5f, 0.5f);
			r.pivot = new Vector2(0.5f, 0.5f);
			r.anchoredPosition = new Vector2(0f, y);
			r.sizeDelta = new Vector2(460f, 60f);
			go.GetComponent<Image>().color = new Color(0.13f, 0.15f, 0.2f, 0.9f);

			Text t = NewText("lbl", new Vector2(0f, y), 20f, new Color(0.65f, 0.69f, 0.75f), false, go.transform);
			t.text = label;
			t.rectTransform.anchorMin = new Vector2(0f, 0f);
			t.rectTransform.anchorMax = new Vector2(1f, 1f);
			t.rectTransform.sizeDelta = Vector2.zero;
			t.alignment = TextAnchor.MiddleCenter;
			return go.GetComponent<Button>();
		}

		private Image NewImage(string name, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
		{
			GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
			go.transform.SetParent(transform, false);
			RectTransform r = (RectTransform)go.transform;
			r.anchorMin = aMin;
			r.anchorMax = aMax;
			r.anchoredPosition = pos - new Vector2(280f, 360f); // relative to centre when full stretch
			r.sizeDelta = size;
			if (aMin != aMax) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.zero; r.offsetMax = Vector2.zero; }
			return go.GetComponent<Image>();
		}

		private Text NewText(string name, Vector2 center, float size, Color color, bool bold, Transform parent = null)
		{
			GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
			go.transform.SetParent(parent != null ? parent : transform, false);
			Text t = go.GetComponent<Text>();
			t.font = font;
			t.fontSize = (int)size;
			t.color = color;
			t.alignment = TextAnchor.MiddleLeft;
			if (bold) t.fontStyle = FontStyle.Bold;
			RectTransform r = (RectTransform)go.transform;
			r.anchorMin = new Vector2(0.5f, 0.5f);
			r.anchorMax = new Vector2(0.5f, 0.5f);
			r.anchoredPosition = new Vector2(0f, center.y - 360f);
			r.sizeDelta = new Vector2(520f, size + 12f);
			return t;
		}
	}
}
