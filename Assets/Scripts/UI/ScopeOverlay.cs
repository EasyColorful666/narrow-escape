using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 开镜镜筒（原 Godot 版 scope_overlay.gd 的移植）。
    ///
    /// 一张"中间透明、四周黑"的遮罩贴图 + 一层手画的分划，只在有光学瞄准镜的枪上出现
    /// （M416）。机瞄的枪（手枪 / 霰弹枪）不盖这层 —— 它们的准星就是枪上的照门，
    /// 盖一层镜筒反而挡住了唯一的瞄准依据。
    ///
    /// 为什么不用多边形"挖洞"：屏幕宽高比一变（16:9 / 21:9 / 手机横屏），
    /// 一圈四边形就会算成椭圆；贴图按当前视口比例生成，镜片永远是正圆。
    /// </summary>
    public sealed class ScopeOverlay : MonoBehaviour
    {
        const float LensRatio = 0.42f;    // 镜片半径 / 屏幕高度
        const float EdgeRatio = 0.455f;   // 遮罩开始全黑的半径（贴着镜片，边才利落）

        public static ScopeOverlay Instance { get; private set; }

        Canvas _canvas;
        Image _mask;
        RectTransform _lens;
        GameObject _root;
        float _amount;
        bool _scoped;

        void Awake()
        {
            Instance = this;
            _canvas = UiKit.Canvas("UI_Scope", 120);
            _canvas.transform.SetParent(transform, false);
            Build();
            _root.SetActive(false);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Build()
        {
            var root = UiKit.Stretch(_canvas.transform, "Scope", 0f);
            _root = root.gameObject;

            var maskRt = UiKit.Stretch(root, "Mask", 0f);
            _mask = maskRt.gameObject.AddComponent<Image>();
            _mask.raycastTarget = false;

            // 分划：放在一个"镜片"方框里，按屏幕高度定尺寸
            _lens = UiKit.Rect(root, "Lens", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                               new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(910f, 910f));

            var dark = new Color(0.015f, 0.02f, 0.018f, 0.95f);
            var thin = new Color(0.90f, 0.94f, 0.86f, 0.16f);

            // 四段主分划线（中间留一个小口，中间才是瞄准点）
            Line("L", new Vector2(-453f, 0f), new Vector2(428f, 1.5f), dark);
            Line("R", new Vector2(453f, 0f), new Vector2(428f, 1.5f), dark);
            Line("U", new Vector2(0f, 453f), new Vector2(1.5f, 428f), dark);
            Line("D", new Vector2(0f, -453f), new Vector2(1.5f, 428f), dark);

            var dot = UiKit.Image(_lens, "Dot", new Color(0.92f, 0.90f, 0.82f, 0.95f));
            dot.rectTransform.sizeDelta = new Vector2(3.2f, 3.2f);
            dot.rectTransform.anchoredPosition = Vector2.zero;

            // 密位刻度：每 1/6 半径一格，越往外越短
            for (int i = 1; i <= 4; i++)
            {
                float d = 453f * 0.16f * i;
                float t = 453f * (i % 2 == 1 ? 0.035f : 0.022f);
                Line("Md" + i, new Vector2(0f, d), new Vector2(t, 1.2f), thin);
                Line("Mu" + i, new Vector2(0f, -d), new Vector2(t, 1.2f), thin);
                Line("Ml" + i, new Vector2(-d, 0f), new Vector2(1.2f, t), thin);
                Line("Mr" + i, new Vector2(d, 0f), new Vector2(1.2f, t), thin);
            }
        }

        void Line(string name, Vector2 pos, Vector2 size, Color color)
        {
            var img = UiKit.Image(_lens, name, color);
            img.rectTransform.sizeDelta = size;
            img.rectTransform.anchoredPosition = pos;
        }

        Vector2 _builtFor = Vector2.zero;

        /// <summary>HUD 每帧喂：a = 开镜程度，on = 这把枪有没有瞄准镜。</summary>
        public void SetState(float a, bool on)
        {
            a = on ? Mathf.Clamp01(a) : 0f;

            if (a <= 0.012f)
            {
                if (_root.activeSelf)
                {
                    _root.SetActive(false);
                    _amount = 0f;
                }
                return;
            }

            if (!_root.activeSelf)
            {
                _root.SetActive(true);
                _builtFor = Vector2.zero;
            }

            var vp = new Vector2(Screen.width, Screen.height);
            if (_builtFor != vp || _mask.sprite == null) BuildMask(vp);

            if (Mathf.Abs(a - _amount) < 0.004f && on == _scoped) return;
            _amount = a;
            _scoped = on;
            var c = _mask.color;
            _mask.color = new Color(c.r, c.g, c.b, a);
        }

        void BuildMask(Vector2 vp)
        {
            if (vp.x < 16f || vp.y < 16f) return;
            _builtFor = vp;

            const int w = 256;
            int h = Mathf.Max(8, Mathf.RoundToInt(w * vp.y / vp.x));

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.name = "scope_mask";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float cx = w * 0.5f, cy = h * 0.5f;
            float rIn = h * LensRatio;
            float rOut = h * EdgeRatio;
            float span = Mathf.Max(rOut - rIn, 0.001f);

            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01((d - rIn) / span);
                    // 镜筒不是纯黑：留一点冷色，画面才不像被抠掉一块
                    px[y * w + x] = new Color32(2, 3, 4, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply();

            var sp = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
            _mask.sprite = sp;
            _mask.type = Image.Type.Simple;
            _mask.color = new Color(1f, 1f, 1f, 0f);
        }
    }
}
