// Quest world-space layer menu (v2). Toggled by LEFT menu (or left grip fallback). Rows: 5 layer switches
// (角色/特效/观众/舞台/舞台屏幕) + 3 spot buttons. Interaction = RIGHT-controller aim RAY + visible laser + TRIGGER
// click (driver supplies the aim pose + trigger each frame via SetPointer). Repositions in front of the head when
// shown so it is always visible. Wired to ReSekai.ReSekaiVRLayers.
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
        public Action OnPrevSpot, OnNextSpot, OnRecenter, OnExitLive;

        private Canvas _canvas;
        private GameObject _panel;
        private bool _shown;
        private readonly List<Row> _rows = new List<Row>();
        private LineRenderer _line;
        private Vector3 _ptrPos; private Quaternion _ptrRot = Quaternion.identity; private float _trig; private bool _prevTrig;

        private class Row
        {
            public Image Bg; public Text Label; public Action Act; public bool IsToggle; public ReSekai.ReSekaiVRLayer Layer;
            public bool Hover; public float Flash;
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
        public void Toggle() { SetShown(!_shown); }
        public void SetShown(bool s) { _shown = s; if (_panel != null) _panel.SetActive(s); if (s) RepositionAtHead(); if (_line != null) _line.enabled = s; }

        public void SetPointer(Vector3 pos, Quaternion rot, float trigger) { _ptrPos = pos; _ptrRot = rot; _trig = trigger; }

        // C3z: hold the panel in the LEFT hand like a tablet (offset from the grip), angled to face the head so it's readable.
        // C4c: uGUI world canvases are readable from their -forward side, so forward must point AWAY from the viewer
        // (panel→head was showing the mirrored back in C4b).
        public void FollowLeftHand(Vector3 leftPos, Quaternion leftRot, Vector3 headPos, Vector3 headFwd)
        {
            if (_canvas == null) return;
            // Origin = left grip (tablet feel). Deltas are in the HEAD frame so the signs are unambiguous:
            // +10cm head-right, +5cm head-forward (away from the face), -5cm world-down.
            Vector3 pos = leftPos + leftRot * new Vector3(0f, 0.05f, 0.10f);
            Vector3 f = headFwd; f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) { f = leftRot * Vector3.forward; f.y = 0f; }
            f.Normalize();
            Vector3 r = Vector3.Cross(Vector3.up, f);
            pos += r * 0.10f + f * 0.05f + Vector3.down * 0.05f;
            _canvas.transform.position = pos;
            PanelSpawner.FaceUser(_canvas.transform, headPos); // C7b: single orientation authority
        }
        // C3y: place the panel in front of an explicit head pose (driver supplies frozenBase∘XR head), not cam.transform.
        public void PlaceInFront(Vector3 headPos, Vector3 headFwd)
        {
            if (_canvas == null) return;
            if (headFwd.sqrMagnitude < 1e-6f) headFwd = Vector3.forward;
            headFwd.Normalize();
            _canvas.transform.position = headPos + headFwd * 0.6f - Vector3.up * 0.25f;
            PanelSpawner.FaceUser(_canvas.transform, headPos); // C7b
        }

        private Font _font;
        private Sprite _rounded;
        private Sprite RoundedSprite()
        {
            if (_rounded != null) return _rounded;
            int n = 48, r = 15;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = 0f, dy = 0f;
                    if (x < r) dx = r - x; else if (x >= n - r) dx = x - (n - r - 1);
                    if (y < r) dy = r - y; else if (y >= n - r) dy = y - (n - r - 1);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(r - dist + 0.5f)));
                }
            tex.Apply();
            _rounded = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
            return _rounded;
        }
        private void Build()
        {
            _font = Resources.Load<Font>("font/fot-rodinntlgpro-db");
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); // UI-SPEC: Rodin first
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            // C4d: panel width fixed at 20cm (500px @ 0.0004), height derived from row count, same scale.
            const float rowH = 74f, rowGap = 6f, pad = 10f;
            int rowCount = ReSekai.ReSekaiVRLayers.Order.Length + 1; // + exit-live row (C8b)
            float panelH = pad + rowCount * rowH + (rowCount - 1) * rowGap + pad;
            canvasGo.GetComponent<RectTransform>().sizeDelta = new Vector2(500, panelH);
            canvasGo.transform.localScale = Vector3.one * 0.0004f;

            _panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            _panel.transform.SetParent(canvasGo.transform, false);
            var prt = _panel.GetComponent<RectTransform>(); prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one; prt.offsetMin = Vector2.zero; prt.offsetMax = Vector2.zero;
            _panel.GetComponent<Image>().color = new Color(0.06f, 0.08f, 0.10f, 0.92f);
            _panel.GetComponent<Image>().sprite = RoundedSprite();
            _panel.GetComponent<Image>().type = Image.Type.Sliced;
            _panel.GetComponent<Image>().pixelsPerUnitMultiplier = 1f;

            float y = -pad;
            for (int i = 0; i < ReSekai.ReSekaiVRLayers.Order.Length; i++)
            {
                AddRow(ReSekai.ReSekaiVRLayers.Labels[i], y, rowH, true, ReSekai.ReSekaiVRLayers.Order[i]);
                y -= rowH + rowGap;
            }
            AddRow("退出演出", y, rowH, false, ReSekai.ReSekaiVRLayer.None);
            _rows[_rows.Count - 1].Act = () => OnExitLive?.Invoke();
            Debug.Log("[XRsb] P2c menu built rows=" + rowCount + " panelH=" + panelH + " scale=0.0004 widthCm=" + (500f * 0.0004f * 100f) + " cornerPx=" + 15f + " offset=headR10+fwd5+down5");

            // visible laser
            var lineGo = new GameObject("Ray");
            lineGo.transform.SetParent(transform, false);
            _line = lineGo.AddComponent<LineRenderer>();
            _line.positionCount = 2; _line.useWorldSpace = true;
            _line.startWidth = 0.006f; _line.endWidth = 0.002f;
            Shader lsh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (lsh != null) { _line.material = new Material(lsh); _line.startColor = new Color(0.4f, 0.9f, 1f, 0.9f); _line.endColor = new Color(0.4f, 0.9f, 1f, 0.2f); }
            _line.enabled = false;

            _panel.SetActive(_shown);
            RepositionAtHead();
            Refresh();
        }

        private void RepositionAtHead()
        {
            if (cam == null || _canvas == null) return;
            Vector3 fwd = cam.transform.forward;
            _canvas.transform.position = cam.transform.position + fwd * 0.7f - Vector3.up * 0.30f;
            PanelSpawner.FaceUser(_canvas.transform, cam.transform.position); // C7b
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
            bg.sprite = RoundedSprite(); bg.type = Image.Type.Sliced; bg.pixelsPerUnitMultiplier = 1f;
            var col = rowGo.GetComponent<BoxCollider>();
            col.size = new Vector3(470, h, 6); col.center = Vector3.zero;

            var labGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labGo.transform.SetParent(rowGo.transform, false);
            var lrt = labGo.GetComponent<RectTransform>(); lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = new Vector2(14, 0); lrt.offsetMax = new Vector2(-14, 0);
            var t = labGo.GetComponent<Text>(); t.font = _font; t.fontSize = 36; t.alignment = TextAnchor.MiddleLeft; t.color = Color.white; t.text = text; // C10: non-toggle rows (exit) need their label
            var ol = labGo.AddComponent<UnityEngine.UI.Outline>(); ol.effectColor = new Color(0f, 0f, 0f, 0.9f); ol.effectDistance = new Vector2(2f, -2f);
            var row = new Row { Bg = bg, Label = t, IsToggle = isToggle, Layer = layer };
            if (isToggle) row.Act = () => { if (layers != null) layers.SetShown(layer, !layers.IsShown(layer)); Refresh(); };
            _rows.Add(row);
        }

        // C4e: repo's original accent teal (VRWorldPanel.cs) for every option box; on/off = alpha.
        private static readonly Color TealOn = new Color(0.224f, 0.772f, 0.733f, 0.95f);
        private static readonly Color TealOff = new Color(0.224f, 0.772f, 0.733f, 0.35f);

        private void Refresh()
        {
            foreach (var r in _rows)
            {
                if (r.IsToggle && layers != null)
                {
                    bool shownLayer = layers.IsShown(r.Layer);
                    r.Label.text = ReSekai.ReSekaiVRLayers.Labels[Array.IndexOf(ReSekai.ReSekaiVRLayers.Order, r.Layer)] + (shownLayer ? "  ✓显示" : "  ✗隐藏");
                    r.Bg.color = shownLayer ? TealOn : TealOff;
                }
                else r.Bg.color = r.Act != null ? new Color(0.20f, 0.22f, 0.28f, 0.95f) : TealOn;
            }
        }

        private Row _hovered;
        private void Update()
        {
            if (!_shown || _canvas == null) { _hovered = null; return; }
            Vector3 origin = _ptrPos; Vector3 dir = _ptrRot * Vector3.forward;
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            Ray ray = new Ray(origin, dir);
            Row now = null; Vector3 end = origin + dir * 3f;
            if (Physics.Raycast(ray, out RaycastHit hit, 4f)) { end = hit.point; if (hit.collider != null) now = _rows.Find(r => r.Bg != null && r.Bg.gameObject == hit.collider.gameObject); }
            if (_line != null && _line.enabled) { _line.SetPosition(0, origin); _line.SetPosition(1, end); }
            _hovered = now;
            bool trigNow = _trig > 0.5f; bool trigEdge = trigNow && !_prevTrig; _prevTrig = trigNow;

            foreach (var r in _rows)
            {
                Color baseCol;
                if (r.IsToggle && layers != null)
                {
                    bool sl = layers.IsShown(r.Layer);
                    baseCol = sl ? TealOn : TealOff;
                }
                else baseCol = r.Act != null ? new Color(0.20f, 0.22f, 0.28f, 0.95f) : TealOn;
                if (r.Flash > 0f) r.Flash -= Time.unscaledDeltaTime;
                if (r == now) r.Bg.color = Color.Lerp(baseCol, Color.cyan, 0.6f);
                else if (r.Flash > 0f) r.Bg.color = Color.Lerp(baseCol, Color.white, 0.6f);
                else r.Bg.color = baseCol;
            }
            if (now != null && trigEdge) { now.Act?.Invoke(); now.Flash = 0.25f; Debug.Log("[XRsb] VRMenu click " + now.Label.text); }
        }
    }
}
