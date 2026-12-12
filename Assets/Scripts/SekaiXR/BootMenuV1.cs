// C10e: VR boot home v1 transcribed from the ORIGINAL dashboard screenshot at its native canvas.
// Content area 2560x1488 (Windows title bar removed) @0.35mm/px = 89.6x52.1cm, spawned 0.8m in front.
// Measured geometry (content coords): top divider y=144; left card x64 w983; right card x1094 w1408;
// cards y168..1417; card radius 24; header split inside the right card at y=720; list row pitch 115.
// Palette/typography per UI-SPEC (Rodin). Self-check renders this canvas to a 2560x1488 PNG at boot.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using ReSekai;
using Sekai;
using Sekai.VLPlayer;
using UnityEngine;
using UnityEngine.UI;

namespace XRSandbox
{
    public class BootMenuV1 : MonoBehaviour
    {
        public const int UiLayer = 26; // "VRUI"

        private static readonly Color TextMain = new Color(0xE9 / 255f, 0xED / 255f, 0xF4 / 255f);
        private static readonly Color TextDimC = new Color(0xA7 / 255f, 0xB0 / 255f, 0xBF / 255f);
        private static readonly Color TextFaintC = new Color(0x8A / 255f, 0x93 / 255f, 0xA3 / 255f);
        private static readonly Color BtnColor = new Color(0x21 / 255f, 0x26 / 255f, 0x33 / 255f, 0.95f);
        private static readonly Color RaisedC = new Color(0x18 / 255f, 0x1C / 255f, 0x25 / 255f, 0.98f);
        private static readonly Color GroundC = new Color(0x0B / 255f, 0x0D / 255f, 0x12 / 255f, 0.96f);
        private static readonly Color LineC = new Color(0x2A / 255f, 0x31 / 255f, 0x3F / 255f, 1f);
        private static readonly Color SelectedC = new Color(0x26 / 255f, 0x2C / 255f, 0x3A / 255f, 0.95f);
        private static readonly Color RowIdleC = new Color(0x26 / 255f, 0x2C / 255f, 0x3A / 255f, 0f); // flat row like original (no per-row box)
        private static readonly Color RowHoverC = new Color(0x26 / 255f, 0x2C / 255f, 0x3A / 255f, 0.5f);
        private static readonly Color AccentC = new Color(0x39 / 255f, 0xC5 / 255f, 0xBB / 255f, 0.95f);
        private static readonly Color WarnC = new Color(0xF5 / 255f, 0xC4 / 255f, 0x51 / 255f);
        private static readonly Color OnAccentC = new Color(0x07 / 255f, 0x1A / 255f, 0x1F / 255f);
        private const string CachedFilter = "__cached";

        public Transform Root => _canvas != null ? _canvas.transform : null;

        private Canvas _canvas;
        private GameObject _panel;
        private Font _font;
        private LineRenderer _line;
        private Vector3 _ptrPos; private Quaternion _ptrRot = Quaternion.identity; private float _trig; private bool _prevTrig;
        private bool _rayLogged; private bool _dumpDone;

        private class Row
        {
            public Image Bg; public Text Id; public Text Name; public Text Meta; public Text Badge;
            public MasterVirtualLive Vl; public float Flash; public int Cache = -1;
        }
        private class Btn { public Image Bg; public Text Label; public Action Act; public float Flash; public Color Base; public GameObject Go; }
        private class Chip { public Image Border; public Image Fill; public Text Label; public string Type; public string Name; public int Count; public float Flash; }
        private class SLine { public GameObject Go; public Text Num; public Text Name; public Text Kind; public Image Bg; }

        private readonly List<Row> _rows = new List<Row>();
        private readonly List<Btn> _btns = new List<Btn>();
        private readonly List<Chip> _chips = new List<Chip>();
        private readonly List<SLine> _srows = new List<SLine>();
        private readonly List<MasterVirtualLive> _lives = new List<MasterVirtualLive>();
        private readonly HashSet<int> _cachedIds = new HashSet<int>();
        private readonly Dictionary<int, string> _musicTitles = new Dictionary<int, string>();
        private RectTransform _content; private RectTransform _viewport; private RectTransform _setlistArea;
        private float _scrollPx; private float _scroll; private float _contentH;
        private int _selected = -1; private float _lastDataCheck; private int _scrollDirPending;
        private Text _status; private Text _count; private Text _syncText;
        private Text _dName; private Text _dMeta; private Text _dTitle; private Text _dState; private Text _watermark;
        private bool _audience; private bool _busy; private bool _oldestFirst;
        private Image _audTrack; private RectTransform _audKnob; private Text _audLabel; private GameObject _audRowGo;
        private bool _dragScroll; private float _dragLastY; private float _dragMoved;
        private BoxCollider _listArea; private string _filter;
        private readonly Dictionary<int, Sprite> _sprites = new Dictionary<int, Sprite>();
        private GameObject _busyRoot; private Text _busyTitle; private Text _busyStep; private Text _busyPct;
        private RectTransform _busyBarFill; private float _busyBarW; private CancellationTokenSource _cts;

        // measured content-area geometry
        private const float W = 2560f, H = 1488f, K = 0.00035f;
        private const float MarginL = 64f, MarginR = 58f, TopDivY = 144f;
        private const float LeftX = 64f, LeftW = 983f, RightX = 1094f, RightW = 1408f;
        private const float CardY = 168f, CardH = 1249f, Pad = 32f, CardR = 24f;
        private const float HeaderSplitY = 720f;   // inside the right card (content coords)
        private const float RowPitch = 115f, RowH = 110f;
        private const float ListTopY = 610f; // original leaves a gap under the chips; divider at 596

        public static BootMenuV1 Create(Transform parent)
        {
            Debug.Log("[BOOTUI] Create enter");
            var go = new GameObject("SekaiXR BootMenu");
            if (parent != null) go.transform.SetParent(parent, false); else UnityEngine.Object.DontDestroyOnLoad(go);
            var m = go.AddComponent<BootMenuV1>();
            m.Build();
            return m;
        }

        private Sprite RoundedSprite(int r)
        {
            if (_sprites.TryGetValue(r, out var cached)) return cached;
            int n = r * 2 + 4;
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
            var sp = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
            _sprites[r] = sp;
            return sp;
        }

        private void SetLayer(GameObject go)
        {
            go.layer = UiLayer;
            foreach (Transform t in go.transform) SetLayer(t.gameObject);
        }

        private RectTransform Place(GameObject go, Transform parent, float x, float yTop, float w, float h)
        {
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>();
            if (r == null) r = go.AddComponent<RectTransform>();
            r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(0f, 1f); r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, -yTop); r.sizeDelta = new Vector2(w, h);
            return r;
        }

        private Image Card(Transform parent, float x, float yTop, float w, float h)
        {
            var go = new GameObject("Card", typeof(RectTransform), typeof(Image));
            Place(go, parent, x, yTop, w, h);
            var img = go.GetComponent<Image>();
            img.sprite = RoundedSprite((int)CardR); img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 1f; img.color = RaisedC;
            return img;
        }

        private Image Line(Transform parent, float x, float y, float w, float h = 2f)
        {
            var go = new GameObject("Line", typeof(RectTransform), typeof(Image));
            Place(go, parent, x, y, w, h);
            var img = go.GetComponent<Image>(); img.color = LineC; return img;
        }

        private Text MakeText(Transform parent, string name, string text, float x, float yTop, float w, float h, int fontPx, TextAnchor align, Color color, bool bold = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            Place(go, parent, x, yTop, w, h);
            var t = go.GetComponent<Text>(); t.font = _font; t.fontSize = fontPx; t.alignment = align; t.color = color; t.text = text;
            if (bold) t.fontStyle = FontStyle.Bold;
            var ol = go.AddComponent<Outline>(); ol.effectColor = new Color(0, 0, 0, 0.9f); ol.effectDistance = new Vector2(2, -2);
            return t;
        }

        private void Build()
        {
            _font = Resources.Load<Font>("font/fot-rodinntlgpro-db");
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            canvasGo.GetComponent<RectTransform>().sizeDelta = new Vector2(W, H);
            canvasGo.transform.localScale = Vector3.one * K;

            _panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            Place(_panel, canvasGo.transform, 0, 0, W, H);
            var pimg = _panel.GetComponent<Image>();
            pimg.color = GroundC; pimg.sprite = RoundedSprite(36); pimg.type = Image.Type.Sliced; pimg.pixelsPerUnitMultiplier = 1f;

            // ---------------- top bar ----------------
            var logoGo = new GameObject("Logo", typeof(RectTransform), typeof(Image));
            Place(logoGo, _panel.transform, MarginL, 26, 92, 92); // centered in the 144px top bar
            var limg = logoGo.GetComponent<Image>(); limg.sprite = RoundedSprite(22); limg.type = Image.Type.Sliced; limg.pixelsPerUnitMultiplier = 1f; limg.color = AccentC;
            MakeText(logoGo.transform, "vl", "VL", 0, 0, 92, 92, 34, TextAnchor.MiddleCenter, OnAccentC, true);
            MakeText(_panel.transform, "brand", "SekaiVL", MarginL + 112, 18, 420, 58, 44, TextAnchor.MiddleLeft, TextMain, true);
            MakeText(_panel.transform, "brandsub", "虚拟演唱会  v2.4.3", MarginL + 112, 70, 400, 34, 24, TextAnchor.MiddleLeft, TextDimC);


            // sync pill + refresh circle (top-right)
            var syncGo = new GameObject("SyncPill", typeof(RectTransform), typeof(Image));
            Place(syncGo, _panel.transform, 2070, 32, 320, 80);
            var simg = syncGo.GetComponent<Image>(); simg.sprite = RoundedSprite(28); simg.type = Image.Type.Sliced; simg.pixelsPerUnitMultiplier = 1f; simg.color = RaisedC;
            _syncText = MakeText(syncGo.transform, "s", "● 已同步", 0, 0, 320, 80, 26, TextAnchor.MiddleCenter, TextDimC);
            AddButton(_panel.transform, 2412, 28, 88, 88, "↻", RaisedC, () => SyncNow().Forget());

            // top divider
            Line(_panel.transform, MarginL, TopDivY, W - MarginL - MarginR, 2f);

            // ---------------- LEFT CARD ----------------
            Card(_panel.transform, LeftX, CardY, LeftW, CardH);
            float lp = LeftX + Pad;
            MakeText(_panel.transform, "ltitle", "演出", lp, CardY + 36, 220, 60, 40, TextAnchor.MiddleLeft, TextMain, true);
            _count = MakeText(_panel.transform, "lcount", "", LeftX + LeftW - Pad - 320, CardY + 48, 320, 40, 26, TextAnchor.MiddleRight, TextFaintC);

            var searchGo = new GameObject("Search", typeof(RectTransform), typeof(Image));
            Place(searchGo, _panel.transform, lp, CardY + 96, 700, 80);
            var sgimg = searchGo.GetComponent<Image>(); sgimg.sprite = RoundedSprite(40); sgimg.type = Image.Type.Sliced; sgimg.pixelsPerUnitMultiplier = 1f; sgimg.color = BtnColor;
            MakeText(searchGo.transform, "ph", "搜索演出（暂不可用）", 30, 0, 640, 80, 26, TextAnchor.MiddleLeft, TextFaintC);
            // sort dropdown pill with visible outline + chevron (original look)
            var sortGo = new GameObject("SortPill", typeof(RectTransform), typeof(Image), typeof(BoxCollider));
            Place(sortGo, _panel.transform, LeftX + LeftW - Pad - 200, CardY + 96, 200, 80);
            var sortBorder = sortGo.GetComponent<Image>(); sortBorder.sprite = RoundedSprite(40); sortBorder.type = Image.Type.Sliced; sortBorder.pixelsPerUnitMultiplier = 1f; sortBorder.color = LineC;
            var sortFillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            Place(sortFillGo, sortGo.transform, 2, 2, 196, 76);
            var sortFill = sortFillGo.GetComponent<Image>(); sortFill.sprite = RoundedSprite(38); sortFill.type = Image.Type.Sliced; sortFill.pixelsPerUnitMultiplier = 1f; sortFill.color = RaisedC;
            var sortLbl = MakeText(sortGo.transform, "L", "∨ 最新在前", 0, 0, 200, 80, 26, TextAnchor.MiddleCenter, TextDimC);
            var sortCol = sortGo.GetComponent<BoxCollider>(); sortCol.size = new Vector3(200, 80, 6); sortCol.center = new Vector3(100, -40, 0);
            _btns.Add(new Btn { Bg = sortBorder, Label = sortLbl, Act = ToggleSort, Base = LineC, Go = sortGo });

            BuildChips();

            Line(_panel.transform, lp, ListTopY - 12f, LeftW - Pad * 2, 2f); // divider above the list (original)
            float vpX = lp, vpTop = ListTopY, vpW = LeftW - Pad * 2;
            float vpH = 6f * RowPitch; // exactly six rows on screen
            var vpGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(BoxCollider));
            _viewport = Place(vpGo, _panel.transform, vpX, vpTop, vpW, vpH);
            var vimg = vpGo.GetComponent<Image>(); vimg.color = new Color(0, 0, 0, 0.001f);
            _listArea = vpGo.GetComponent<BoxCollider>(); _listArea.size = new Vector3(vpW, vpH, 6); _listArea.center = new Vector3(vpW * 0.5f, -vpH * 0.5f, 0);
            var contentGo = new GameObject("Content", typeof(RectTransform));
            _content = Place(contentGo, vpGo.transform, 0, 0, vpW, vpH);

            _status = MakeText(_panel.transform, "status", "正在读取演出数据…", lp, CardY + CardH - Pad - 30, LeftW - Pad * 2, 30, 22, TextAnchor.MiddleLeft, TextDimC);

            // ---------------- RIGHT CARD ----------------
            Card(_panel.transform, RightX, CardY, RightW, CardH);
            float rp = RightX + Pad, innerW = RightW - Pad * 2;
            // No. capsule (teal outline) + date, then 50px two-line title, 26px summary (measured from the original)
            var noGo = new GameObject("NoPill", typeof(RectTransform), typeof(Image));
            Place(noGo, _panel.transform, rp, 232, 190, 44);
            var noBorder = noGo.GetComponent<Image>(); noBorder.sprite = RoundedSprite(22); noBorder.type = Image.Type.Sliced; noBorder.pixelsPerUnitMultiplier = 1f; noBorder.color = AccentC;
            var noFillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            Place(noFillGo, noGo.transform, 2, 2, 186, 40);
            var noFill = noFillGo.GetComponent<Image>(); noFill.sprite = RoundedSprite(20); noFill.type = Image.Type.Sliced; noFill.pixelsPerUnitMultiplier = 1f; noFill.color = GroundC;
            _dName = MakeText(noFillGo.transform, "dno", "No.---", 0, 0, 186, 40, 26, TextAnchor.MiddleCenter, AccentC);
            _dMeta = MakeText(_panel.transform, "ddate", "", rp + 214, 234, 700, 40, 26, TextAnchor.MiddleLeft, TextFaintC);
            _dTitle = MakeText(_panel.transform, "dtitle", "选择一场演出", rp, 332, 700, 130, 50, TextAnchor.UpperLeft, TextMain, true);
            _dState = MakeText(_panel.transform, "dsum", "", rp, 508, 900, 36, 26, TextAnchor.MiddleLeft, TextDimC);
            _watermark = MakeText(_panel.transform, "wm", "", RightX + RightW - 560, 214, 520, 330, 240, TextAnchor.MiddleRight, new Color(AccentC.r, AccentC.g, AccentC.b, 0.06f), true);

            Line(_panel.transform, RightX, HeaderSplitY, RightW, 2f);
            MakeText(_panel.transform, "sltitle", "节目单", rp, HeaderSplitY + 22, 300, 46, 33, TextAnchor.MiddleLeft, TextMain, true);
            MakeText(_panel.transform, "slhint", "按演出顺序，进入后可以按章节跳转", rp + 140, HeaderSplitY + 30, 700, 34, 22, TextAnchor.MiddleLeft, TextFaintC);

            float btnAreaTop = CardY + CardH - Pad - 120f;
            Line(_panel.transform, rp, btnAreaTop - 14f, innerW, 2f); // divider above the action row
            var slAreaGo = new GameObject("Setlist", typeof(RectTransform));
            Place(slAreaGo, _panel.transform, rp, HeaderSplitY + 92, innerW, 100);
            _setlistArea = slAreaGo.GetComponent<RectTransform>();
            _setlistArea.sizeDelta = new Vector2(innerW, Mathf.Max(RowH, btnAreaTop - 20f - (HeaderSplitY + 92)));

            BuildAudienceSwitch(rp, btnAreaTop + 24, 380, 72);
            AddButton(_panel.transform, RightX + RightW - Pad - 470, btnAreaTop + 24, 200, 72, "↓ 只下载", BtnColor, () => { var vl = Selected(); if (vl != null && !_busy) PrepareAndEnter(vl, false).Forget(); });
            AddButton(_panel.transform, RightX + RightW - Pad - 250, btnAreaTop + 24, 250, 72, "▶ 进入演出", AccentC, () => { var vl = Selected(); if (vl != null && !_busy) PrepareAndEnter(vl, true).Forget(); });

            // busy replacement panel (same slot)
            _busyRoot = new GameObject("Busy", typeof(RectTransform), typeof(Image));
            Place(_busyRoot, _panel.transform, rp, btnAreaTop - 30, innerW, 170);
            var bimg = _busyRoot.GetComponent<Image>(); bimg.sprite = RoundedSprite(16); bimg.type = Image.Type.Sliced; bimg.pixelsPerUnitMultiplier = 1f; bimg.color = new Color(0.09f, 0.10f, 0.14f, 0.98f);
            _busyTitle = MakeText(_busyRoot.transform, "btitle", "", 28, 14, innerW - 420, 44, 28, TextAnchor.MiddleLeft, TextMain);
            _busyStep = MakeText(_busyRoot.transform, "bstep", "", 28, 62, innerW - 420, 34, 20, TextAnchor.MiddleLeft, TextDimC);
            _busyPct = MakeText(_busyRoot.transform, "bpct", "", innerW - 420, 66, 180, 32, 24, TextAnchor.MiddleRight, AccentC);
            var barBgGo = new GameObject("barBg", typeof(RectTransform), typeof(Image));
            Place(barBgGo, _busyRoot.transform, 28, 122, innerW - 420, 22);
            var barBg = barBgGo.GetComponent<Image>(); barBg.sprite = RoundedSprite(11); barBg.type = Image.Type.Sliced; barBg.pixelsPerUnitMultiplier = 1f; barBg.color = new Color(0.13f, 0.15f, 0.20f, 1f);
            var fillGo = new GameObject("barFill", typeof(RectTransform), typeof(Image));
            var fillRt = Place(fillGo, barBgGo.transform, 0, 0, 2, 22);
            var fillImg = fillGo.GetComponent<Image>(); fillImg.sprite = RoundedSprite(11); fillImg.type = Image.Type.Sliced; fillImg.pixelsPerUnitMultiplier = 1f; fillImg.color = AccentC;
            _busyBarFill = fillRt; _busyBarW = innerW - 420;
            AddButton(_busyRoot.transform, innerW - 300, 40, 260, 70, "取消", BtnColor, CancelBusy);
            _busyRoot.SetActive(false);

            var lineGo = new GameObject("Ray");
            lineGo.transform.SetParent(transform, false);
            _line = lineGo.AddComponent<LineRenderer>();
            _line.positionCount = 2; _line.useWorldSpace = true;
            _line.startWidth = 0.006f; _line.endWidth = 0.002f;
            Shader lsh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
            if (lsh != null) { _line.material = new Material(lsh); _line.startColor = new Color(0.4f, 0.9f, 1f, 0.9f); _line.endColor = new Color(0.4f, 0.9f, 1f, 0.2f); }
            _line.enabled = true;

            SetLayer(gameObject);
            Debug.Log("[BOOTUI] created C10e (2560x1488 content @0.35mm/px, measured cards/dividers, layer " + UiLayer + ")");
        }

        private static readonly string[,] ChipDefs =
        {
            { "全部", null },
            { "普通", "normal" },
            { "嘉年华", "cheerful_carnival" },
            { "单人", "solo_virtual_live" },
            { "留言", "virtual_message" },
            { "新手", "beginner" },
            { "已下载", CachedFilter },
        };

        // measured from the original screenshot: row1 = 全部/普通/嘉年华/单人/留言, row2 = 新手(/已下载)
        private static readonly float[] ChipWidths = { 172f, 160f, 168f, 148f, 148f, 142f, 166f }; // C10q: keep 5+2 with 30px labels

        private void BuildChips()
        {
            float innerW = LeftW - Pad * 2, x = LeftX + Pad, y = CardY + 196f;
            for (int i = 0; i < ChipDefs.GetLength(0); i++)
            {
                float w = ChipWidths[Mathf.Min(i, ChipWidths.Length - 1)];
                if (x + w > LeftX + Pad + innerW) { x = LeftX + Pad; y += 96f; }
                AddChip(x, y, w, 80, ChipDefs[i, 0] + " …", ChipDefs[i, 1]);
                x += w + 16f;
            }
            RefreshChipColors();
        }

        private void AddChip(float x, float y, float w, float h, string label, string type)
        {
            var go = new GameObject("Chip", typeof(RectTransform), typeof(Image), typeof(BoxCollider));
            Place(go, _panel.transform, x, y, w, h);
            var border = go.GetComponent<Image>(); border.sprite = RoundedSprite(40); border.type = Image.Type.Sliced; border.pixelsPerUnitMultiplier = 1f; border.color = new Color(0x2E / 255f, 0x34 / 255f, 0x42 / 255f, 1f);
            var col = go.GetComponent<BoxCollider>(); col.size = new Vector3(w, h, 6); col.center = new Vector3(w * 0.5f, -h * 0.5f, 0);

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            Place(fillGo, go.transform, 2, 2, w - 4, h - 4);
            var fill = fillGo.GetComponent<Image>(); fill.sprite = RoundedSprite(38); fill.type = Image.Type.Sliced; fill.pixelsPerUnitMultiplier = 1f; fill.color = GroundC;

            var t = MakeText(fillGo.transform, "L", label, 0, 0, w - 4, h - 4, 30, TextAnchor.MiddleCenter, TextDimC);
            t.supportRichText = true;
            var lrt = t.rectTransform; lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero; lrt.pivot = new Vector2(0.5f, 0.5f);
            _chips.Add(new Chip { Border = border, Fill = fill, Label = t, Type = type, Name = label.Replace(" …", ""), Count = -1 });
        }

        private void RefreshChipColors()
        {
            foreach (var c in _chips)
            {
                bool on = string.Equals(c.Type, _filter);
                c.Border.color = on ? AccentC : new Color(0x2E / 255f, 0x34 / 255f, 0x42 / 255f, 1f);
                c.Fill.color = on ? SelectedC : GroundC;
                c.Label.color = on ? TextMain : TextDimC;
                RenderChipLabel(c, on);
            }
        }

        private void RenderChipLabel(Chip c, bool on)
        {
            string col = on ? "#39C5BB" : "#8A93A3"; // white name; count dim gray unless selected
            c.Label.color = TextMain;
            c.Label.text = c.Count < 0 ? "<color=#E9EDF4>" + c.Name + "</color>"
                : ("<color=#E9EDF4>" + c.Name + "</color>  <color=" + col + ">" + c.Count + "</color>");
        }

        private void UpdateChipCounts(List<MasterVirtualLive> all)
        {
            int total = all != null ? all.Count : 0;
            for (int i = 0; i < _chips.Count && i < ChipDefs.GetLength(0); i++)
            {
                var c = _chips[i];
                int n = c.Type == null ? total : c.Type == CachedFilter ? _cachedIds.Count :
                    (all != null ? all.Count(v => v != null && string.Equals(v.virtualLiveType, c.Type, StringComparison.OrdinalIgnoreCase)) : 0);
                c.Count = n;
                RenderChipLabel(c, string.Equals(c.Type, _filter));
            }
        }

        private void ToggleSort()
        {
            _oldestFirst = !_oldestFirst;
            foreach (var b in _btns) if (b.Label.text.Contains("在前")) { b.Label.text = _oldestFirst ? "∨ 最早在前" : "∨ 最新在前"; break; }
            _lives.Clear(); _lastDataCheck = 0f;
            Debug.Log("[BOOTUI] sort oldestFirst=" + _oldestFirst);
        }

        private void AddButton(Transform parent, float x, float yTop, float w, float h, string label, Color col, Action act, bool register = true)
        {
            var go = new GameObject("Btn_" + (label ?? "x"), typeof(RectTransform), typeof(Image), typeof(BoxCollider));
            Place(go, parent, x, yTop, w, h);
            var bg = go.GetComponent<Image>(); bg.sprite = RoundedSprite(14); bg.type = Image.Type.Sliced; bg.pixelsPerUnitMultiplier = 1f; bg.color = col;
            var col3 = go.GetComponent<BoxCollider>(); col3.size = new Vector3(w, h, 6); col3.center = new Vector3(w * 0.5f, -h * 0.5f, 0);
            var lbl = MakeText(go.transform, "L", label ?? "", 0, 0, w, h, 26, TextAnchor.MiddleCenter, Color.white);
            var lrt = lbl.rectTransform; lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero; lrt.pivot = new Vector2(0.5f, 0.5f);
            if (col == AccentC) lbl.color = OnAccentC;
            if (register) _btns.Add(new Btn { Bg = bg, Label = lbl, Act = act, Base = col, Go = go });
        }

        private void SetButtonsVisible(bool v)
        {
            foreach (var b in _btns) if (b.Go != null && b.Label.text != "↻" && b.Label.text != "取消" && !b.Label.text.Contains("在前")) b.Go.SetActive(v);
            if (_audRowGo != null) _audRowGo.SetActive(v);
        }

        private void ShowBusy(bool on, string title = null, string step = null)
        {
            _busy = on;
            if (_busyRoot != null) _busyRoot.SetActive(on);
            SetButtonsVisible(!on);
            if (on)
            {
                if (_busyTitle != null) _busyTitle.text = title ?? "";
                if (_busyStep != null) _busyStep.text = step ?? "";
                SetBusyProgress(0f, null);
            }
        }

        private void SetBusyProgress(float pct, string text)
        {
            if (_busyBarFill != null) _busyBarFill.sizeDelta = new Vector2(Mathf.Clamp01(pct) * _busyBarW, 22);
            if (_busyPct != null) _busyPct.text = (Mathf.Clamp01(pct) * 100f).ToString("F0") + "%";
        }

        private void CancelBusy()
        {
            try { _cts?.Cancel(); } catch { }
            Debug.Log("[BOOTUI] busy cancelled by user");
        }

        public void SetPointer(Vector3 pos, Quaternion rot, float trigger) { _ptrPos = pos; _ptrRot = rot; _trig = trigger; }
        public void Scroll(float dy) { _scrollDirPending = dy > 0.15f ? 1 : dy < -0.15f ? -1 : 0; }

        public void Recenter(Vector3 headPos, Vector3 headFwd)
        {
            Vector3 fwd = headFwd; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
            fwd.Normalize();
            _canvas.transform.position = headPos + fwd * 0.45f; // C10o: close range = ~2x perceived size
            PanelSpawner.FaceUserUpright(_canvas.transform, headPos);
            Debug.Log("[BOOTUI] recentered upright at head+80cm");
        }

        private MasterVirtualLive Selected()
        {
            if (_selected >= 0 && _selected < _lives.Count) return _lives[_selected];
            return _lives.Count > 0 ? _lives[0] : null;
        }

        private void BuildAudienceSwitch(float x, float y, float w, float h)
        {
            // bordered row: label + subtext on the left, real track/knob switch on the right; the whole row toggles
            // no border/background here — the original has only label + subtext + the track/knob switch
            var go = new GameObject("AudienceSwitch", typeof(RectTransform));
            Place(go, _panel.transform, x, y, w, h);
            _audRowGo = go;

            _audLabel = MakeText(go.transform, "lbl", "加载观众席", 20, 6, w - 150, 30, 26, TextAnchor.MiddleLeft, TextMain);
            MakeText(go.transform, "hint", "关掉可以少下载、更流畅", 20, 36, w - 150, 24, 18, TextAnchor.MiddleLeft, TextFaintC);

            // the switch itself (track + knob) is the only clickable part, like the original
            var trackGo = new GameObject("Track", typeof(RectTransform), typeof(Image), typeof(BoxCollider));
            Place(trackGo, go.transform, w - 118, 15, 92, 46);
            _audTrack = trackGo.GetComponent<Image>(); _audTrack.sprite = RoundedSprite(23); _audTrack.type = Image.Type.Sliced; _audTrack.pixelsPerUnitMultiplier = 1f;
            var tcol = trackGo.GetComponent<BoxCollider>(); tcol.size = new Vector3(92, 46, 6); tcol.center = new Vector3(46, -23, 0);
            var knobGo = new GameObject("Knob", typeof(RectTransform));
            _audKnob = Place(knobGo, trackGo.transform, 4, 4, 38, 38);
            var knobImg = knobGo.AddComponent<Image>(); knobImg.sprite = RoundedSprite(19); knobImg.type = Image.Type.Sliced; knobImg.pixelsPerUnitMultiplier = 1f; knobImg.color = new Color(0.75f, 0.78f, 0.83f, 1f);

            _btns.Add(new Btn { Bg = _audTrack, Label = _audLabel, Act = ToggleAudience, Base = _audTrack.color, Go = trackGo });
            UpdateSwitchVisual();
        }

        private void UpdateSwitchVisual()
        {
            if (_audTrack != null)
            {
                _audTrack.color = _audience ? AccentC : new Color(0x2B / 255f, 0x31 / 255f, 0x40 / 255f, 1f);
                foreach (var b in _btns) if (b.Bg == _audTrack) b.Base = _audTrack.color;
            }
            if (_audKnob != null) _audKnob.anchoredPosition = new Vector2(_audience ? 50f : 4f, 4f);
            if (_audLabel != null) _audLabel.text = "加载观众席：" + (_audience ? "开" : "关");
        }

        private void ToggleAudience()
        {
            _audience = !_audience;
            UpdateSwitchVisual();
            Debug.Log("[BOOTUI] audience=" + _audience);
        }

        private async UniTaskVoid SyncNow()
        {
            if (_busy) return;
            ShowBusy(true, "正在同步数据", "读取版本/清单");
            try
            {
                _cts = new CancellationTokenSource();
                string st = null;
                bool ok = await VLCdnClient.SyncAllAsync(true, s => { st = s; if (_busyStep != null) _busyStep.text = "同步中：" + s; }, _cts.Token);
                if (_syncText != null) _syncText.text = ok ? "● 已同步" : "● 同步失败";
                _status.text = ok ? "同步完成" : ("同步失败: " + (st ?? "网络错误"));
                if (ok) { _lives.Clear(); _lastDataCheck = 0f; }
            }
            catch (OperationCanceledException) { _status.text = "同步已取消"; }
            catch (Exception e) { if (_syncText != null) _syncText.text = "● 同步失败"; _status.text = "同步异常: " + e.Message; }
            finally { _cts = null; ShowBusy(false); }
        }

        private async UniTaskVoid PrepareAndEnter(MasterVirtualLive vl, bool enter)
        {
            if (vl == null || _busy) return;
            ShowBusy(true, (enter ? "正在准备「" : "正在下载「") + vl.name + "」", "下载资源");
            try
            {
                _cts = new CancellationTokenSource();
                if (!VLCdnClient.IsCdnReady && !VLCdnClient.IsOfflineReady)
                {
                    if (!await VLCdnClient.SyncAllAsync(false, s => { if (_busyStep != null) _busyStep.text = "同步：" + s; }, _cts.Token)) throw new Exception("同步失败");
                }
                var boot = new VirtualLiveBootData { IncludeAudienceAvatars = _audience };
                if (!boot.PrepareSetlists(vl.id)) throw new Exception("节目单读取失败");
                await EnsureDownloaded(boot.GetPreDownloadAssetBundleNameList(), "1/2", 0f, 0.15f);
                boot.FinalizeAfterPreDownload();
                var full = boot.GetDownloadAssetBundleNameList();
                await EnsureDownloaded(full, "2/2", 0.15f, 0.8f);
                if (_busyStep != null) _busyStep.text = "转换贴图";
                await ReSekaiBundlePatcher.PrepareAsync(VLCdnClient.GetStoragePaths(full), (d, t) =>
                {
                    if (_busyStep != null) _busyStep.text = "转换贴图 " + d + "/" + t;
                    SetBusyProgress(0.8f + 0.2f * d / Mathf.Max(1, t), null);
                }, _cts.Token);
                if (!enter) { _status.text = "「" + vl.name + "」已下载"; ShowBusy(false); _lives.Clear(); _lastDataCheck = 0f; return; }
                if (_busyStep != null) _busyStep.text = "进入演出";
                VirtualLiveBootData.ActiveBootData = boot;
                Sekai.Core.EntryPoint.PlayMode = Sekai.Core.PlayMode.SuperVirtualLive;
                CP.SingletonMonoBehaviour<Sekai.SceneManager>.Instance.RequestScene(Sekai.SceneManager.Scene.Core);
                Debug.Log("[BOOTUI] enter live vl=" + vl.id + " audience=" + _audience);
            }
            catch (OperationCanceledException) { _status.text = "已取消"; }
            catch (Exception e) { _status.text = "失败: " + e.Message; Debug.Log("[BOOTUI] enter threw " + e.GetType().Name + ": " + e.Message); }
            finally { _cts = null; ShowBusy(false); }
        }

        private async UniTask EnsureDownloaded(List<string> bundles, string tag, float from, float to)
        {
            if (bundles == null || bundles.Count == 0) return;
            var missing = VLCdnClient.GetMissingBundles(bundles);
            if (missing.Count > 0 && !VLCdnClient.IsCdnReady)
            {
                if (!await VLCdnClient.SyncAllAsync(false, s => { if (_busyStep != null) _busyStep.text = "同步：" + s; }, _cts.Token)) throw new Exception("同步失败");
                missing = VLCdnClient.GetMissingBundles(bundles);
            }
            await VLCdnClient.DownloadBundlesAsync(missing, (text, p) =>
            {
                if (_busyStep != null) _busyStep.text = "下载资源 " + tag + "  " + text;
                SetBusyProgress(Mathf.Lerp(from, to, p), null);
            }, _cts.Token);
        }

        private void RefreshData()
        {
            if (Time.unscaledTime - _lastDataCheck < 1f) return;
            _lastDataCheck = Time.unscaledTime;
            bool master = false;
            try { master = VLBootDashboard.IsMasterLoaded; } catch (Exception e) { Debug.Log("[BOOTUI] master threw " + e.GetType().Name + ": " + e.Message); }
            if (!master) { _status.text = "正在读取演出数据…（等待 master）"; return; }
            List<MasterVirtualLive> all;
            try { all = VLBootDashboard.FindLives("").ToList(); }
            catch (Exception e) { Debug.Log("[BOOTUI] FindLives threw " + e.GetType().Name + ": " + e.Message); return; }
            UpdateChipCounts(all);
            List<MasterVirtualLive> found;
            if (_filter == CachedFilter) found = all.Where(v => _cachedIds.Contains(v.id)).ToList();
            else if (!string.IsNullOrEmpty(_filter)) found = all.Where(v => string.Equals(v.virtualLiveType, _filter, StringComparison.OrdinalIgnoreCase)).ToList();
            else found = all;
            found.Sort((a, b) => a.startAt != b.startAt ? (_oldestFirst ? a.startAt.CompareTo(b.startAt) : b.startAt.CompareTo(a.startAt)) : b.id.CompareTo(a.id));
            if (found.Count == _lives.Count && (found.Count == 0 || found[0].id == _lives[0].id)) return;
            if (_lives.Count != found.Count) Debug.Log("[BOOTUI] master ready, lives=" + found.Count + " filter=" + (_filter ?? "all"));
            _lives.Clear(); _lives.AddRange(found);
            _selected = _lives.Count > 0 ? 0 : -1;
            RebuildRows();
            ScanCache().Forget();
            UpdateDetail();
        }

        private void RebuildRows()
        {
            try { RebuildRowsInner(); }
            catch (Exception e) { Debug.Log("[BOOTUI] RebuildRows threw " + e.GetType().Name + ": " + e.Message); _status.text = "列表构建失败: " + e.Message; }
        }

        private void RebuildRowsInner()
        {
            foreach (var r in _rows) if (r.Bg != null) Destroy(r.Bg.gameObject); // C10s: row Image lives ON the row GO; parent was the content container
            _rows.Clear();
            if (_content == null && _viewport != null)
            {
                var cg = new GameObject("Content", typeof(RectTransform));
                _content = Place(cg, _viewport, 0, 0, _viewport.rect.width, _viewport.rect.height);
                Debug.Log("[BOOTUI] content container recreated");
            }
            float vpW = LeftW - Pad * 2;
            _contentH = _lives.Count * RowPitch;
            _content.sizeDelta = new Vector2(vpW, Mathf.Max(_viewport.rect.height, _contentH));
            for (int i = 0; i < _lives.Count; i++)
            {
                var vl = _lives[i];
                var rowGo = new GameObject("Row" + i, typeof(RectTransform), typeof(Image), typeof(BoxCollider));
                Place(rowGo, _content, 0, i * RowPitch, vpW, RowH);
                rowGo.layer = UiLayer;
                var bg = rowGo.GetComponent<Image>(); bg.sprite = RoundedSprite(12); bg.type = Image.Type.Sliced; bg.pixelsPerUnitMultiplier = 1f;
                bg.color = RowIdleC; // flat rows; only the selected row gets a highlight like the original
                var col = rowGo.GetComponent<BoxCollider>(); col.size = new Vector3(vpW, RowH, 6); col.center = new Vector3(vpW * 0.5f, -RowH * 0.5f, 0);

                var idT = MakeText(rowGo.transform, "id", vl.id.ToString(), 8, 38, 122, 34, 28, TextAnchor.MiddleCenter, TextFaintC); // C10g: vertically centered like the original
                var nameT = MakeText(rowGo.transform, "name", vl.name ?? ("VL " + vl.id), 146, 12, 500, 48, 36, TextAnchor.MiddleLeft, TextMain);
                var metaT = MakeText(rowGo.transform, "meta", "", 146, 62, 500, 34, 24, TextAnchor.MiddleLeft, TextFaintC);
                string date;
                try { date = DateTimeOffset.FromUnixTimeMilliseconds(vl.startAt).ToLocalTime().ToString("yyyy-MM-dd"); } catch { date = "时间未知"; }
                metaT.text = date + " · " + vl.virtualLiveSetlists.Length + " 段";
                var badge = MakeText(rowGo.transform, "badge", "…", vpW - 170, 38, 150, 34, 26, TextAnchor.MiddleRight, TextDimC);
                if (_cachedIds.Contains(vl.id)) { badge.text = "可进"; badge.color = AccentC; }
                _rows.Add(new Row { Bg = bg, Id = idT, Name = nameT, Meta = metaT, Badge = badge, Vl = vl, Cache = _cachedIds.Contains(vl.id) ? 1 : -1 });
            }
            _count.text = _lives.Count + " 场可播放";
            _status.text = _lives.Count > 0 ? "已加载列表；正在扫描缓存状态…" : "没有符合的演出";
            _scroll = 0f; _content.anchoredPosition = Vector2.zero;
            Debug.Log("[BOOTUI] rows=" + _lives.Count);
        }

        private async UniTaskVoid ScanCache()
        {
            if (_busy) return;
            try
            {
                int done = 0;
                foreach (var r in _rows.ToArray())
                {
                    if (r.Vl == null) continue;
                    try
                    {
                        var boot = new VirtualLiveBootData { IncludeAudienceAvatars = false };
                        if (!boot.PrepareSetlists(r.Vl.id)) { r.Cache = 0; }
                        else
                        {
                            var miss = VLCdnClient.GetMissingBundles(boot.GetPreDownloadAssetBundleNameList());
                            r.Cache = (miss != null && miss.Count == 0) ? 1 : 0;
                        }
                    }
                    catch { r.Cache = 0; }
                    if (r.Cache == 1) _cachedIds.Add(r.Vl.id);
                    if (r.Badge != null) { r.Badge.text = r.Cache == 1 ? "可进" : "需下载"; r.Badge.color = r.Cache == 1 ? AccentC : TextFaintC; }
                    if (++done % 12 == 0) await UniTask.Yield();
                }
                _status.text = "缓存扫描完成";
                foreach (var c in _chips) if (c.Type == CachedFilter) { c.Count = _cachedIds.Count; RenderChipLabel(c, string.Equals(c.Type, _filter)); }
                Debug.Log("[BOOTUI] cache scan done (" + done + "), cached=" + _cachedIds.Count);
                UpdateDetail();
            }
            catch (Exception e) { Debug.Log("[BOOTUI] scan threw " + e.GetType().Name + ": " + e.Message); }
        }

        private string MusicTitle(int musicId)
        {
            if (_musicTitles.TryGetValue(musicId, out var t)) return t;
            try
            {
                var master = CP.SingletonMonoBehaviour<MasterDataManager>.Instance;
                var all = master != null ? master.GetMasterMusicAll(musicId) : null;
                t = all != null && all.music != null ? all.music.title : ("歌曲 " + musicId);
            }
            catch { t = "歌曲 " + musicId; }
            _musicTitles[musicId] = t;
            return t;
        }

        private void UpdateDetail()
        {
            var vl = Selected();
            foreach (var s in _srows) if (s.Go != null) Destroy(s.Go);
            _srows.Clear();
            if (vl == null) { _dName.text = "No.---"; _dMeta.text = ""; _dTitle.text = "选择一场演出"; _dState.text = ""; _watermark.text = ""; return; }
            _dName.text = "No. " + vl.id;
            _watermark.text = vl.id.ToString();
            string date;
            try { date = DateTimeOffset.FromUnixTimeMilliseconds(vl.startAt).ToLocalTime().ToString("yyyy-MM-dd"); } catch { date = "时间未知"; }
            bool cached = _cachedIds.Contains(vl.id);
            _dMeta.text = date + "  开演";
            _dTitle.text = vl.name ?? ("VL " + vl.id);
            int songs = 0, mcs = 0;
            try
            {
                songs = vl.virtualLiveSetlists.Count(s => s != null && string.Equals(s.virtualLiveSetlistType, "music", StringComparison.OrdinalIgnoreCase));
                mcs = vl.virtualLiveSetlists.Count(s => s != null && (s.virtualLiveSetlistType ?? "").StartsWith("mc", StringComparison.OrdinalIgnoreCase));
            }
            catch { }
            var row = _rows.Find(r => r.Vl == vl);
            string cache = row == null || row.Cache < 0 ? "缓存扫描中…" : row.Cache == 1 ? "已缓存" : "需下载";
            _dState.text = vl.virtualLiveSetlists.Length + " 段节目 · " + songs + " 首歌 · " + mcs + " 段 MC · " + cache;

            var parts = vl.virtualLiveSetlists.OrderBy(x => x.seq).ToList();
            int fit = Mathf.Max(1, Mathf.FloorToInt(_setlistArea.rect.height / RowPitch));
            int count = Mathf.Min(parts.Count, fit);
            float rowW = _setlistArea.rect.width;
            for (int i = 0; i < count; i++)
            {
                var p = parts[i];
                string type = p.virtualLiveSetlistType ?? "";
                string title; string kind;
                if (type.StartsWith("mc", StringComparison.OrdinalIgnoreCase)) { title = "MC"; kind = "谈话"; }
                else if (p.musicId.HasValue) { title = MusicTitle(p.musicId.Value); kind = "歌曲"; }
                else if (string.Equals(type, "virtual_message", StringComparison.OrdinalIgnoreCase)) { title = "语音留言"; kind = "留言"; }
                else { title = type; kind = "其他"; }

                var rowGo = new GameObject("SRow" + i, typeof(RectTransform), typeof(Image));
                Place(rowGo, _setlistArea, 0, i * RowPitch, rowW, RowH - 6);
                rowGo.layer = UiLayer;
                var bg = rowGo.GetComponent<Image>(); bg.sprite = RoundedSprite(14); bg.type = Image.Type.Sliced; bg.pixelsPerUnitMultiplier = 1f; bg.color = BtnColor;
                var num = MakeText(rowGo.transform, "n", (i + 1).ToString("D2"), 20, 0, 90, RowH - 6, 28, TextAnchor.MiddleCenter, TextFaintC); // C10f: centered
                var nm = MakeText(rowGo.transform, "t", title, 120, 0, rowW - 380, RowH - 6, 36, TextAnchor.MiddleLeft, TextMain);
                var kd = MakeText(rowGo.transform, "k", kind, rowW - 230, 0, 200, RowH - 6, 30, TextAnchor.MiddleRight, TextDimC);
                _srows.Add(new SLine { Go = rowGo, Num = num, Name = nm, Kind = kd, Bg = bg });
            }
        }

        private bool _updateThrewLogged;
        private void Update()
        {
            try { UpdateImpl(); }
            catch (Exception e)
            {
                if (!_updateThrewLogged) { _updateThrewLogged = true; Debug.Log("[BOOTUI] Update threw " + e.GetType().Name + ": " + e.Message + " | " + e.StackTrace); }
            }
        }

        private void UpdateImpl()
        {
            RefreshData();

            float target = _scrollDirPending * 3600f;
            _scrollPx = Mathf.Lerp(_scrollPx, target, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
            ApplyScroll(_scrollPx * Time.unscaledDeltaTime);

            Vector3 origin = _ptrPos; Vector3 dir = _ptrRot * Vector3.forward;
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            Row hover = null; Btn hoverBtn = null; Chip hoverChip = null; bool hoverList = false; Vector3 end = origin + dir * 3f;
            if (Physics.Raycast(new Ray(origin, dir), out RaycastHit hit, 4f))
            {
                end = hit.point;
                if (hit.collider != null)
                {
                    hover = _rows.Find(r => r.Bg != null && r.Bg.gameObject == hit.collider.gameObject);
                    hoverBtn = _btns.Find(b => b.Go != null && b.Go == hit.collider.gameObject);
                    hoverChip = _chips.Find(c => c.Border.gameObject == hit.collider.gameObject);
                    hoverList = hit.collider == _listArea || hover != null;
                }
            }
            _line.SetPosition(0, origin); _line.SetPosition(1, end);
            if (!_rayLogged && _ptrPos.sqrMagnitude > 1e-6f) { _rayLogged = true; Debug.Log("[BOOTUI] ray first draw origin=" + _ptrPos.ToString("F2") + " rows=" + _rows.Count); }

            bool trigNow = _trig > 0.5f; bool edge = trigNow && !_prevTrig;
            if (edge && hoverList && !_busy) { _dragScroll = true; _dragLastY = _ptrPos.y; _dragMoved = 0f; }
            if (_dragScroll && trigNow)
            {
                float dy = _dragLastY - _ptrPos.y; _dragLastY = _ptrPos.y;
                _dragMoved += Mathf.Abs(dy);
                ApplyScroll(dy / 0.00035f * 0.6f);
            }
            if (_dragScroll && !trigNow)
            {
                _dragScroll = false;
                if (_dragMoved < 0.02f && hover != null) { _selected = _rows.IndexOf(hover); hover.Flash = 0.25f; UpdateDetail(); Debug.Log("[BOOTUI] select id=" + hover.Vl.id); }
            }
            else if (edge && !_dragScroll)
            {
                if (hoverBtn != null && hoverBtn.Act != null) { hoverBtn.Act(); hoverBtn.Flash = 0.25f; }
                else if (hoverChip != null) { _filter = hoverChip.Type; RefreshChipColors(); _lives.Clear(); _lastDataCheck = 0f; Debug.Log("[BOOTUI] filter=" + (_filter ?? "all")); }
            }
            _prevTrig = trigNow;

            foreach (var r in _rows)
            {
                if (r.Flash > 0f) r.Flash -= Time.unscaledDeltaTime;
                bool on = _selected >= 0 && _selected < _rows.Count && _rows[_selected] == r;
                if (r == hover) r.Bg.color = RowHoverC;
                else if (r.Flash > 0f) r.Bg.color = new Color(SelectedC.r, SelectedC.g, SelectedC.b, 0.35f);
                else if (on) r.Bg.color = SelectedC;
                else r.Bg.color = RowIdleC;
                r.Id.color = on ? AccentC : TextFaintC;
            }
            foreach (var b in _btns)
            {
                if (b.Flash > 0f) b.Flash -= Time.unscaledDeltaTime;
                if (b == hoverBtn) b.Bg.color = Color.Lerp(b.Base, Color.cyan, 0.5f);
                else if (b.Flash > 0f) b.Bg.color = Color.Lerp(b.Base, Color.white, 0.5f);
                else b.Bg.color = b.Base;
            }

            if (!_dumpDone && (_rows.Count > 0 || Time.unscaledTime > 12f)) { _dumpDone = true; DumpCanvasSelfCheck(); }
        }

        private void ApplyScroll(float deltaPx)
        {
            if (_contentH <= 0f || _viewport == null) return;
            float maxScroll = Mathf.Max(0f, _contentH - _viewport.rect.height);
            _scroll = Mathf.Clamp(_scroll - deltaPx, 0f, maxScroll);
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private void DumpCanvasSelfCheck()
        {
            try
            {
                var camGo = new GameObject("SbBootDumpCam");
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false;
                cam.orthographic = true;
                cam.orthographicSize = H * K * 0.5f;
                cam.aspect = W / H;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.04f, 0.05f, 0.07f, 1f);
                cam.cullingMask = 1 << UiLayer;
                cam.nearClipPlane = 0.01f; cam.farClipPlane = 10f;
                Transform t = _canvas.transform;
                cam.transform.position = t.position - t.forward * 1.0f;
                cam.transform.rotation = Quaternion.LookRotation(t.position - cam.transform.position, t.up);
                var rt = new RenderTexture(2560, 1488, 0, RenderTextureFormat.ARGB32);
                rt.Create();
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(2560, 1488, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 2560, 1488), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                string dir = Application.persistentDataPath + "/xr_sandbox";
                try { System.IO.Directory.CreateDirectory(dir); } catch { }
                string path = dir + "/boot_ui_selfcheck_2560.png";
                System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                Debug.Log("[BOOTUI] selfcheck png saved: " + path);
                Destroy(tex); rt.Release(); Destroy(rt); Destroy(camGo);
            }
            catch (Exception e) { Debug.Log("[BOOTUI] selfcheck dump threw " + e.GetType().Name + ": " + e.Message); }
        }
    }
}
