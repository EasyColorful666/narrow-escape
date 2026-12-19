using NarrowEscape.World;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 地图（原 Godot 版 map_view.gd 的移植）：M 键开合。
    ///
    /// 底图是一次性烘出来的 512×512 贴图：按 IslandTerrain.HeightAt 采样上色，
    /// 再把镇内道路、城际公路、建筑块、沙袋、出生点画上去 —— 全在图里，
    /// 打开只是显示一张贴图，不占绘制调用。
    /// 玩家自己是一个单独的小三角，每帧跟着位置和朝向转。
    ///
    /// 为什么不实时重画：512×512 逐个采样地形高度是 26 万次噪声，够卡一下；
    /// 而地形和建筑在一局里根本不会变。
    /// </summary>
    public sealed class MapView : MonoBehaviour
    {
        public Transform Player;

        Canvas _canvas;
        GameObject _panel;
        Image _map;
        RectTransform _mapRt;
        RectTransform _marker;
        Sprite _markerSprite;
        Text _coord;
        bool _open;
        bool _built;

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Map", 215);
            _canvas.transform.SetParent(transform, false);
            Build();
            _panel.SetActive(false);
        }

        void Build()
        {
            var dim = UiKit.Dim(_canvas.transform, 0.62f);
            _panel = dim.gameObject;
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(Close);

            var win = UiKit.Panel(dim.transform, "Win", new Vector2(800f, 920f));

            var title = UiKit.Label(win, "Title", "地 图", 22, UiKit.Text);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(26f, -18f);
            title.rectTransform.sizeDelta = new Vector2(220f, 30f);

            var sub = UiKit.Label(win, "Sub", "M 关闭 · 图上的方框是起始小镇的建筑", 11, UiKit.TextDim);
            sub.rectTransform.anchorMin = new Vector2(0f, 1f);
            sub.rectTransform.anchorMax = new Vector2(0f, 1f);
            sub.rectTransform.pivot = new Vector2(0f, 1f);
            sub.rectTransform.anchoredPosition = new Vector2(26f, -50f);
            sub.rectTransform.sizeDelta = new Vector2(600f, 18f);

            var close = UiKit.TextButton(win, "×", 30f, 30f, Close, 15);
            var crt = (RectTransform)close.transform;
            crt.anchorMin = new Vector2(1f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(1f, 1f);
            crt.anchoredPosition = new Vector2(-18f, -18f);

            _mapRt = UiKit.Rect(win, "Map", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                                new Vector2(0.5f, 0.5f), new Vector2(0f, -18f), new Vector2(760f, 760f));
            _map = _mapRt.gameObject.AddComponent<Image>();
            _map.raycastTarget = false;
            _map.color = Color.white;

            _marker = UiKit.Rect(_mapRt, "Player", Vector2.zero, Vector2.zero,
                                 new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(18f, 18f));
            var mi = _marker.gameObject.AddComponent<Image>();
            mi.sprite = MarkerSprite();
            mi.color = new Color(0.95f, 0.72f, 0.25f);
            mi.raycastTarget = false;

            _coord = UiKit.Label(win, "Coord", "", 12, UiKit.TextDim);
            _coord.rectTransform.anchorMin = new Vector2(0f, 0f);
            _coord.rectTransform.anchorMax = new Vector2(1f, 0f);
            _coord.rectTransform.pivot = new Vector2(0.5f, 0f);
            _coord.rectTransform.anchoredPosition = new Vector2(0f, 14f);
            _coord.rectTransform.sizeDelta = new Vector2(-40f, 20f);
            _coord.alignment = TextAnchor.MiddleCenter;
        }

        // =========================================================== 底图
        void BuildMap()
        {
            if (_built) return;
            _built = true;

            const int size = 512;
            float span = MapData.HalfSpan;
            var px = new Color32[size * size];

            var water = new Color(0.055f, 0.085f, 0.115f);
            var shallow = new Color(0.11f, 0.17f, 0.19f);
            var sand = new Color(0.42f, 0.38f, 0.27f);
            var grass = new Color(0.20f, 0.26f, 0.165f);
            var high = new Color(0.33f, 0.33f, 0.27f);
            var rock = new Color(0.40f, 0.40f, 0.36f);

            for (int py = 0; py < size; py++)
            {
                float z = (0.5f - (py + 0.5f) / size) * 2f * span;
                for (int pxi = 0; pxi < size; pxi++)
                {
                    float x = ((pxi + 0.5f) / size - 0.5f) * 2f * span;
                    float h = IslandTerrain.HeightAt(x, z);

                    Color c;
                    if (h < -0.5f) c = Color.Lerp(shallow, water, Mathf.Clamp01(-h / 8f));
                    else if (h < 0.55f) c = Color.Lerp(shallow, sand, Mathf.Clamp01((h + 0.5f) / 1.05f));
                    else if (h < 2.2f) c = Color.Lerp(sand, grass, Mathf.Clamp01((h - 0.55f) / 1.65f));
                    else if (h < 9f) c = Color.Lerp(grass, high, Mathf.Clamp01((h - 2.2f) / 6.8f));
                    else c = Color.Lerp(high, rock, Mathf.Clamp01((h - 9f) / 10f));

                    // 等高线：每 2m 一道很淡的暗线，地形起伏才看得出来
                    float band = Mathf.Repeat(h, 2f);
                    if (h > 0.6f && band < 0.12f) c *= 0.88f;

                    px[py * size + pxi] = c;
                }
            }

            // ---- 道路
            var roads = MapData.Roads();
            var roadColor = new Color(0.30f, 0.29f, 0.26f);
            for (int i = 0; i < roads.Count; i++)
                StampLine(px, size, span, roads[i].A, roads[i].B, roads[i].HalfWidth, roadColor);

            // ---- 建筑
            var places = MapData.Places;
            for (int i = 0; i < places.Length; i++)
                StampRect(px, size, span, places[i].Area, new Color(0.52f, 0.48f, 0.40f));

            // ---- 沙袋
            foreach (var b in MapData.Bunkers)
                StampRect(px, size, span, b, new Color(0.60f, 0.55f, 0.36f));

            // ---- 城市：一圈亮环 + 中间点
            var cities = CityData.Cities;
            for (int i = 0; i < cities.Length; i++)
            {
                var c = cities[i];
                if (!c.Generated) continue;
                StampRing(px, size, span, c.Center, c.Radius, new Color(0.72f, 0.66f, 0.50f));
            }

            // ---- 出生点小十字
            StampRect(px, size, span, new Rect(MapData.Spawn.x - 2.5f, MapData.Spawn.y - 0.8f, 5f, 1.6f),
                      new Color(0.85f, 0.62f, 0.24f));
            StampRect(px, size, span, new Rect(MapData.Spawn.x - 0.8f, MapData.Spawn.y - 2.5f, 1.6f, 5f),
                      new Color(0.85f, 0.62f, 0.24f));

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.name = "world_map";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixels32(px);
            tex.Apply();

            _map.sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _map.type = Image.Type.Simple;
        }

        static void StampLine(Color32[] px, int size, float span, Vector2 a, Vector2 b, float halfW, Color col)
        {
            float len = Vector2.Distance(a, b);
            int steps = Mathf.Max(2, Mathf.CeilToInt(len / 1.2f));
            for (int s = 0; s <= steps; s++)
            {
                Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                StampDisc(px, size, span, p, halfW, col, 0.85f);
            }
        }

        static void StampDisc(Color32[] px, int size, float span, Vector2 world, float radius,
                              Color col, float strength)
        {
            float sx = size / (2f * span);
            int cx = Mathf.RoundToInt((world.x / (2f * span) + 0.5f) * size);
            int cy = Mathf.RoundToInt((0.5f - world.y / (2f * span)) * size);
            int r = Mathf.Max(1, Mathf.CeilToInt(radius * sx));
            for (int y = cy - r; y <= cy + r; y++)
            {
                if (y < 0 || y >= size) continue;
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || x >= size) continue;
                    float dx = x - cx, dy = y - cy;
                    if (dx * dx + dy * dy > r * r) continue;
                    int i = y * size + x;
                    var c = Color.Lerp(px[i], col, strength);
                    px[i] = c;
                }
            }
        }

        static void StampRect(Color32[] px, int size, float span, Rect area, Color col)
        {
            float x0 = (area.xMin / (2f * span) + 0.5f) * size;
            float x1 = (area.xMax / (2f * span) + 0.5f) * size;
            float y0 = (0.5f - area.yMax / (2f * span)) * size;
            float y1 = (0.5f - area.yMin / (2f * span)) * size;

            int ix0 = Mathf.Clamp(Mathf.FloorToInt(x0), 0, size - 1);
            int ix1 = Mathf.Clamp(Mathf.CeilToInt(x1), 0, size - 1);
            int iy0 = Mathf.Clamp(Mathf.FloorToInt(y0), 0, size - 1);
            int iy1 = Mathf.Clamp(Mathf.CeilToInt(y1), 0, size - 1);

            for (int y = iy0; y <= iy1; y++)
            {
                for (int x = ix0; x <= ix1; x++)
                {
                    bool edge = x == ix0 || x == ix1 || y == iy0 || y == iy1;
                    int i = y * size + x;
                    px[i] = Color.Lerp(px[i], col, edge ? 0.92f : 0.45f);
                }
            }
        }

        static void StampRing(Color32[] px, int size, float span, Vector2 world, float radius, Color col)
        {
            int steps = Mathf.Max(48, Mathf.RoundToInt(radius * 3f));
            for (int i = 0; i < steps; i++)
            {
                float ang = i / (float)steps * Mathf.PI * 2f;
                var p = world + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * radius;
                StampDisc(px, size, span, p, 0.9f, col, 0.9f);
            }
        }

        // =========================================================== 标记
        Sprite MarkerSprite()
        {
            if (_markerSprite != null) return _markerSprite;

            const int s = 32;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            tex.name = "map_marker";
            var px = new Color32[s * s];
            var clear = new Color32(255, 255, 255, 0);
            for (int i = 0; i < px.Length; i++) px[i] = clear;

            // 朝上的三角形（Unity 的前方 = 图上方向）
            for (int y = 0; y < s; y++)
            {
                float t = y / (float)(s - 1);
                int half = Mathf.RoundToInt((1f - t) * (s * 0.42f));
                for (int x = s / 2 - half; x <= s / 2 + half; x++)
                {
                    if (x < 0 || x >= s) continue;
                    px[y * s + x] = new Color32(255, 255, 255, 255);
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            _markerSprite = Sprite.Create(tex, new Rect(0f, 0f, s, s), new Vector2(0.5f, 0.5f), 100f);
            return _markerSprite;
        }

        // =========================================================== 开关
        public bool IsOpen => _open;

        public void Toggle() { if (_open) Close(); else Open(); }

        public void Open()
        {
            if (_open) return;
            BuildMap();
            _open = true;
            _panel.SetActive(true);
            UiFocus.Push();
            UpdateMarker();
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            _panel.SetActive(false);
            UiFocus.Pop();
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.M)) Toggle();
            if (_open) UpdateMarker();
        }

        void UpdateMarker()
        {
            if (Player == null)
            {
                var p = FindObjectOfType<PlayerMotor>();
                if (p != null) Player = p.transform;
                if (Player == null) return;
            }

            Vector3 pos = Player.position;
            float span = MapData.HalfSpan;
            float u = Mathf.Clamp01(pos.x / (2f * span) + 0.5f);
            float v = Mathf.Clamp01(0.5f - pos.z / (2f * span));

            _marker.anchorMin = new Vector2(u, 1f - v);
            _marker.anchorMax = new Vector2(u, 1f - v);
            _marker.anchoredPosition = Vector2.zero;

            // Unity 的 yaw 加到屏幕上是顺时针，图上的"上"是 +z，所以取负
            _marker.localRotation = Quaternion.Euler(0f, 0f, -Player.eulerAngles.y);

            UiKit.SetText(_coord, $"X {pos.x:F0}   Z {pos.z:F0}   ·   {DayNight.Instance?.ClockText()}");
        }
    }
}
