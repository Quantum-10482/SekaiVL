// Quest world-space layer menu (v1). Toggled by LEFT menu button. A WorldSpace uGUI panel floating in front;
// rows: 5 layer switches (角色/特效/观众/舞台/舞台屏幕) + 3 spot buttons (上一/下一/回起点). Interaction v1 =
// HEAD-GAZE ray + dwell (no extra controller pose/trigger needed). Wired to ReSekai.ReSekaiVRLayers.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace XRSandbox
{
    public class VRWorldMenu : MonoBehaviour
    {
        public Camera cam;
        public ReSekai.ReSekaiVRLayers layers;
        public Action OnPrevSpot, OnNextSpot, OnRecenter;

        private Canvas _canvas;
        private GameObject _panel;
        private bool _shown;
        private readonly List<Row> _rows = new List<Row>();

        private class Row
        {
            public Image Bg; public Text Label; public Action Act; public bool IsToggle; public ReSekai.ReSekaiVRLayer Layer;
            public bool Hover; public float Dwell;
        }

        public static VRWorldMenu Create(Camera cam, ReSekai.ReSekaiVRLayers layers)
        {
            var go = new GameObject("SekaiXR World Menu");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var m = go.AddComponent<VRWorldMenu>();
            m.cam = cam; m.layers = layers;
            m.Build();
            return m;
        }

        public bool Shown => _shown;
        public void Toggle() { _shown = !_shown; if (_panel != null) _panel.SetActive(_shown); }
        public void SetShown(bool s) { _shown = s; if (_panel != null) _panel.SetActive(s); }

        private Font _font;
        private void Build()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            var rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(520, 640);
            // place ~0.6m in front, 0.35m below eye, facing the eye (fixed at creation; v2 will follow the left hand)
            Vector3 eye = cam != null ? cam.transform.position : new Vector3(0, 1.6f, -5f);
            Vector3 fwd = cam != null ? cam.transform.forward : Vector3.forward;
            Vector3 up = Vector3.up;
            canvasGo.transform.position = eye + fwd * 0.6f - up * 0.35f;
            canvasGo.transform.rotation = Quaternion.LookRotation(fwd, up);
            canvasGo.transform.localScale = Vector3.one * 0.0012f;

            _panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            _panel.transform.SetParent(canvasGo.transform, false);
            var prt = _panel.GetComponent<RectTransform>(); prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one; prt.offsetMin = Vector2.zero; prt.offsetMax = Vector2.zero;
            _panel.GetComponent<Image>().color = new Color(0.06f, 0.08f, 0.10f, 0.92f);

            float y = -10f; const float rowH = 74f;
            for (int i = 0; i < ReSekai.ReSekaiVRLayers.Order.Length; i++)
            {
                var layer = ReSekai.ReSekaiVRLayers.Order[i];
                AddRow(ReSekai.ReSekaiVRLayers.Labels[i], y, rowH, true, layer);
                y -= rowH + 6f;
            }
            y -= 10f;
            AddRow("上一机位", y, rowH, false, ReSekai.ReSekaiVRLayer.None); _rows[_rows.Count - 1].Act = () => OnPrevSpot?.Invoke(); y -= rowH + 6f;
            AddRow("下一机位", y, rowH, false, ReSekai.ReSekaiVRLayer.None); _rows[_rows.Count - 1].Act = () => OnNextSpot?.Invoke(); y -= rowH + 6f;
            AddRow("回起点", y, rowH, false, ReSekai.ReSekaiVRLayer.None); _rows[_rows.Count - 1].Act = () => OnRecenter?.Invoke();
            _panel.SetActive(_shown);
        }

        private void AddRow(string text, float y, float h, bool isToggle, ReSekai.ReSekaiVRLayer layer)
        {
            var rowGo = new GameObject("Row_" + text, typeof(RectTransform), typeof(Image), typeof(BoxCollider));
            rowGo.transform.SetParent(_panel.transform, false);
            var rt = rowGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1);
            rt.offsetMin = new Vector2(12, 0); rt.offsetMax = new Vector2(-12, 0);
            rt.anchoredPosition = new Vector2(0, y); rt.sizeDelta = new Vector2(-24, h);
            var bg = rowGo.GetComponent<Image>();
            var col = rowGo.GetComponent<BoxCollider>();
            col.size = new Vector3(490, h, 6); col.center = new Vector3(0, 0, 0);

            var labGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labGo.transform.SetParent(rowGo.transform, false);
            var lrt = labGo.GetComponent<RectTransform>(); lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = new Vector2(14, 0); lrt.offsetMax = new Vector2(-14, 0);
            var t = labGo.GetComponent<Text>(); t.font = _font; t.fontSize = 30; t.alignment = TextAnchor.MiddleLeft; t.color = Color.white;
            var row = new Row { Bg = bg, Label = t, IsToggle = isToggle, Layer = layer };
            if (isToggle)
            {
                row.Act = () => { if (layers != null) layers.SetShown(layer, !layers.IsShown(layer)); Refresh(); };
            }
            _rows.Add(row);
            Refresh();
        }

        private void Refresh()
        {
            foreach (var r in _rows)
            {
                if (r.IsToggle && layers != null)
                {
                    bool shown = layers.IsShown(r.Layer);
                    r.Label.text = ReSekai.ReSekaiVRLayers.Labels[Array.IndexOf(ReSekai.ReSekaiVRLayers.Order, r.Layer)] + (shown ? "  ✓显示" : "  ✗隐藏");
                    r.Bg.color = shown ? new Color(0.16f, 0.34f, 0.20f, 0.95f) : new Color(0.34f, 0.14f, 0.14f, 0.95f);
                }
                else r.Bg.color = new Color(0.16f, 0.18f, 0.24f, 0.95f);
            }
        }

        private Row _hovered;
        private void Update()
        {
            if (!_shown || cam == null) { _hovered = null; return; }
            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            Physics.Raycast(ray, out RaycastHit hit, 3f);
            Row now = null;
            if (hit.collider != null) now = _rows.Find(r => r.Bg != null && r.Bg.gameObject == hit.collider.gameObject);
            if (now != _hovered) { if (_hovered != null) _hovered.Dwell = 0f; _hovered = now; }
            if (now != null)
            {
                now.Dwell += Time.unscaledDeltaTime;
                now.Bg.color = Color.Lerp(now.Bg.color, Color.white, 0.35f); // hover highlight
                if (now.Dwell >= 1.0f) { now.Dwell = 0f; now.Act?.Invoke(); Debug.Log("[XRsb] VRMenu click " + now.Label.text); }
            }
        }
    }
}
