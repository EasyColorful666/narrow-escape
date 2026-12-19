using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using NarrowEscape.Core;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 手机触屏控件（原 Godot 版 touch_ui.gd 的移植）：
    /// 左下虚拟摇杆（推到底自动奔跑）+ 右下一圈动作键 + 顶部一排面板键。
    ///
    /// 为什么不直接用 uGUI Button：触摸转鼠标只服务第一根手指，
    /// 左手按住摇杆时右手点攻击收不到。这里自己读 Input.touches 按 fingerId
    /// 分归属，摇杆 / 按钮 / 视角各管各的指头，互不抢。
    ///
    /// 按钮不另开一套状态：动作翻译成 PlayerCombat 的 Touch* 输入、
    /// PlayerMotor 的 Crouch/Sprint/ConsumeJump、BuildSystem 的放置/拆除/旋转、
    /// PlayerFlashlight 的开关，面板类直接调各窗口的 Toggle/Open。
    ///
    /// 布局编辑（对应原版 touch_ui.gd 的 _edit_* 那一套）：设置页 → 「编辑布局」，
    /// 游戏暂停、控件常显，按住任意按键或摇杆拖到顺手的位置；「完成」或 Esc 把
    /// 整张布局按 0~1 归一化写进 settings.json，换分辨率按比例还原；「重置」清空。
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class TouchUi : MonoBehaviour
    {
        // ---------------------------------------------------------- 静态状态（给 PlayerMotor / TouchLook 读）
        public static TouchUi Instance { get; private set; }
        /// <summary>调试/截图用：强制显示（不依赖平台判定）。</summary>
        public static bool ForceShow;
        public static bool Active { get; private set; }
        public static bool Crouch { get; private set; }
        public static bool Sprint { get; private set; }
        public static bool StickActive => Instance != null && Instance._stickFinger >= 0;
        /// <summary>
        /// 摇杆方向（x 右 = +，y 前/上 = +）。_stickVec 本来就是画布坐标（y 向上），
        /// 之前又取了一次反，导致前推变后退；这里直接原样交给 PlayerMotor。
        /// </summary>
        public static Vector2 StickVector => Instance != null
            ? new Vector2(Instance._stickVec.x, Instance._stickVec.y)
            : Vector2.zero;

        static int _jumpQueued;
        /// <summary>「跳」键按下一次 → 返回 true 并清掉（PlayerMotor 消费）。</summary>
        public static bool ConsumeJump()
        {
            if (_jumpQueued <= 0) return false;
            _jumpQueued = 0;
            return true;
        }

        // ---------------------------------------------------------- 引用（Bootstrap 里接）
        public PlayerCombat Combat;
        public PlayerMotor Motor;
        public PlayerHealth Health;
        public BuildSystem Build;
        public PlayerVoice Voice;
        public PlayerFlashlight Torch;
        public BackpackUi PackUi;
        public HealthWindow HealthUi;
        public MapView MapUi;
        public PauseMenu Pause;

        // ---------------------------------------------------------- 布局几何（画布坐标，原点在左下角）
        const float BaseR = 104f;       // 摇杆底盘半径（基于 900 高基准）
        const float KnobR = 42f;
        const float Dead = 0.16f;
        const float SprintAt = 0.94f;
        const float EdgePad = 6f;

        sealed class Btn
        {
            public string Id;
            public string Label;
            public bool RectShape;
            public Vector2 Center;
            public float R;
            public float Size;
            public float Fs;
            public Image Img;
            public Image Hi;        // 编辑模式的描边高亮（在按钮后面）
            public Text Txt;
            public bool Pressed;
        }

        Canvas _canvas;
        RectTransform _root;
        CanvasScaler _scaler;
        bool _built;
        float _w = 1920f, _h = 1080f, _k = 1.2f;

        Vector2 _stickCenter;
        float _stickR = BaseR;
        float _knobR = KnobR;
        Image _stickBase, _knob, _stickHi;
        float _knobBaseA = 0.30f;

        readonly List<Btn> _btns = new List<Btn>();
        readonly Dictionary<int, string> _own = new Dictionary<int, string>();
        int _stickFinger = -1;
        Vector2 _stickOrigin, _stickVec;

        // ---------------------------------------------------------- 编辑模式
        bool _edit;
        string _dragId = "";            // 正在拖的按键 id（"stick" = 摇杆，"" = 没在拖）
        Vector2 _dragOff;
        int _editFinger = -1;
        bool _editMouseDown;
        Image _editDim;
        GameObject _editRoot;
        RectTransform _doneRt, _resetRt;
        Text _doneTxt, _resetTxt, _hintTxt;
        Rect _doneRect, _resetRect;

        static Sprite _circle, _ring;

        static Sprite CircleSprite
        {
            get
            {
                if (_circle != null) return _circle;
                const int size = 64;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.name = "ui_touch_circle";
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                var px = new Color32[size * size];
                float c = (size - 1) * 0.5f, rad = size * 0.5f - 1f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) - rad;
                        byte a = (byte)(Mathf.Clamp01(0.5f - d) * 255f);
                        px[y * size + x] = new Color32(255, 255, 255, a);
                    }
                }
                tex.SetPixels32(px);
                tex.Apply();
                _circle = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f),
                                        100f, 0, SpriteMeshType.FullRect);
                _circle.name = "ui_touch_circle";
                _circle.hideFlags = HideFlags.HideAndDontSave;
                return _circle;
            }
        }

        /// <summary>细圆环：编辑模式的摇杆外圈高亮（贴在底盘外侧，不盖住半透明底盘）。</summary>
        static Sprite RingSprite
        {
            get
            {
                if (_ring != null) return _ring;
                const int size = 64;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.name = "ui_touch_ring";
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                var px = new Color32[size * size];
                float c = (size - 1) * 0.5f, rad = size * 0.5f - 1f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                        float a = Mathf.Clamp01((d - rad * 0.925f) / 1.4f) * Mathf.Clamp01((rad - d) / 1.4f);
                        px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                    }
                }
                tex.SetPixels32(px);
                tex.Apply();
                _ring = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f),
                                      100f, 0, SpriteMeshType.FullRect);
                _ring.name = "ui_touch_ring";
                _ring.hideFlags = HideFlags.HideAndDontSave;
                return _ring;
            }
        }

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Active = false;
            Crouch = false;
            Sprint = false;
        }

        /// <summary>这个指头被触屏控件占了（摇杆/按钮/左侧留白），TouchLook 不要再拿它转视角。</summary>
        public static bool OwnsFinger(int fingerId)
        {
            return Instance != null && Instance._own.ContainsKey(fingerId);
        }

        /// <summary>是否正在编辑按键布局（暂停菜单靠它不要抢 Esc）。</summary>
        public bool Editing => _edit;

        // =========================================================== Builda 安全区 / 悬浮胶囊
        // 右上角是平台自己的悬浮条（聊天/更多/退出，160×32 CSS px），压在游戏控件上面。
        // 顶部按钮整排让到它左边；摇杆/右侧按键同时避开刘海和底部手势条。
        float _insetL, _insetR, _insetB, _insetT;     // 安全区，画布单位
        float _capRight, _capTop, _capW, _capH;       // 胶囊：距右/距上 + 宽高，画布单位

        /// <summary>测试辅助：编辑器/无 WebGL 时注入模拟的 CSS 像素值（不设则走 BuildaSDK）。</summary>
        public static bool DebugInsetsForced;
        public static Vector4 DebugSafeCss;            // (left, bottom, right, top)
        public static Vector4 DebugCapsuleCss;         // (right, top, width, height)
        public static Vector2 DebugCssViewport;        // x/y>8 时替代浏览器窗口 CSS 尺寸

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int NarrowEscape_CssWidth();
        [DllImport("__Internal")] private static extern int NarrowEscape_CssHeight();
#endif

        static float CssViewportWidth()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return NarrowEscape_CssWidth();
#else
            return 0f;
#endif
        }

        static float CssViewportHeight()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return NarrowEscape_CssHeight();
#else
            return 0f;
#endif
        }

        void ReadInsets()
        {
            float sl = 0f, sb = 0f, sr = 0f, st = 0f;
            float cr = 0f, ct = 0f, cw = 0f, ch = 0f;

            if (DebugInsetsForced)
            {
                sl = DebugSafeCss.x; sb = DebugSafeCss.y; sr = DebugSafeCss.z; st = DebugSafeCss.w;
                cr = DebugCapsuleCss.x; ct = DebugCapsuleCss.y; cw = DebugCapsuleCss.z; ch = DebugCapsuleCss.w;
            }
            else
            {
                // 非 WebGL / 非 Builda 宿主时返回全 0，按"无刘海、无胶囊"处理
                try
                {
                    var sa = Builda.BuildaSDK.RuntimeSafeArea();
                    sl = sa.Left; sb = sa.Bottom; sr = sa.Right; st = sa.Top;
                    var cap = Builda.BuildaSDK.RuntimeCapsuleMenuRect();
                    cr = cap.Right; ct = cap.Top; cw = cap.Width; ch = cap.Height;
                }
                catch (System.Exception)
                {
                    sl = sb = sr = st = cr = ct = cw = ch = 0f;
                }
            }

            float cssW = DebugCssViewport.x > 8f ? DebugCssViewport.x : CssViewportWidth();
            float cssH = DebugCssViewport.y > 8f ? DebugCssViewport.y : CssViewportHeight();
            // CSS px → 画布单位（_w/_h 是画布本身的大小，两者同比例）
            float kx = cssW > 8f ? _w / cssW : 1f;
            float ky = cssH > 8f ? _h / cssH : 1f;

            _insetL = Mathf.Max(0f, sl) * kx;
            _insetR = Mathf.Max(0f, sr) * kx;
            _insetB = Mathf.Max(0f, sb) * ky;
            _insetT = Mathf.Max(0f, st) * ky;
            _capRight = Mathf.Max(0f, cr) * kx;
            _capTop = Mathf.Max(0f, ct) * ky;
            _capW = Mathf.Max(0f, cw) * kx;
            _capH = Mathf.Max(0f, ch) * ky;
        }

        // =========================================================== 构建
        void EnsureBuilt()
        {
            if (_built) return;
            _built = true;

            _canvas = UiKit.Canvas("UI_Touch", 140);   // 压在 HUD(100) 之上、暂停菜单(150) 之下
            _canvas.transform.SetParent(transform, false);
            var rc = _canvas.GetComponent<GraphicRaycaster>();
            if (rc != null) Destroy(rc);               // 手动接触摸，不走 uGUI 射线
            _root = (RectTransform)_canvas.transform;
            _scaler = _canvas.GetComponent<CanvasScaler>();

            // 编辑模式的压暗层：最先建，垫在所有控件下面
            var dimRt = UiKit.Stretch(_root, "EditDim", 0f);
            _editDim = dimRt.gameObject.AddComponent<Image>();
            _editDim.color = new Color(0.015f, 0.02f, 0.016f, 0.52f);
            _editDim.raycastTarget = false;

            _stickHi = NewCircle(_root, "StickHi", AccentColor(0.9f));
            _stickHi.sprite = RingSprite;
            _stickBase = NewCircle(_root, "StickBase", new Color(0.03f, 0.038f, 0.034f, 0.32f));
            _knob = NewCircle(_root, "StickKnob", new Color(0.66f, 0.64f, 0.55f, 0.34f));

            AddBtn("pause", "暂停", true, 17f);
            AddBtn("bag", "背包", true, 17f);
            AddBtn("health", "健康", true, 17f);
            AddBtn("build", "建造", true, 17f);
            AddBtn("view", "视角", true, 17f);
            AddBtn("map", "地图", true, 17f);
            AddBtn("aim", "开镜", false, 16f);
            AddBtn("attack", "攻击", false, 24f);
            AddBtn("reload", "装填", false, 16f);
            AddBtn("interact", "交互", false, 17f);
            AddBtn("jump", "跳", false, 17f);
            AddBtn("crouch", "蹲", false, 17f);
            AddBtn("torch", "手电", false, 15f);
            AddBtn("shout", "喊", false, 15f);

            BuildEditUi();
            Layout();
            SetEditVisuals(false);
            _canvas.gameObject.SetActive(false);
        }

        static Color AccentColor(float a) => new Color(UiKit.Accent.r, UiKit.Accent.g, UiKit.Accent.b, a);

        static Image NewCircle(Transform parent, string name, Color color)
        {
            var rt = UiKit.Rect(parent, name, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f),
                                Vector2.zero, new Vector2(100f, 100f));
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = CircleSprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        void AddBtn(string id, string label, bool rect, float fs)
        {
            // 编辑模式的描边高亮先建：排在按钮下面，按钮底色不透明时只露出外圈一圈
            var hiRt = UiKit.Rect(_root, "THi_" + id, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f),
                                  Vector2.zero, new Vector2(80f, 80f));
            var hiImg = hiRt.gameObject.AddComponent<Image>();
            if (rect)
            {
                hiImg.sprite = UiKit.RoundSprite;
                hiImg.type = Image.Type.Sliced;
            }
            else
            {
                hiImg.sprite = RingSprite;
            }
            hiImg.color = AccentColor(0.92f);
            hiImg.raycastTarget = false;

            var rt = UiKit.Rect(_root, "TBtn_" + id, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f),
                                Vector2.zero, new Vector2(80f, 80f));
            var img = rt.gameObject.AddComponent<Image>();
            if (rect)
            {
                img.sprite = UiKit.RoundSprite;
                img.type = Image.Type.Sliced;
            }
            else
            {
                img.sprite = CircleSprite;
            }
            img.color = new Color(0.035f, 0.042f, 0.038f, 0.62f);
            img.raycastTarget = false;

            var t = UiKit.Label(rt, "Label", label, Mathf.RoundToInt(fs * _k),
                                new Color(0.94f, 0.92f, 0.85f, 0.85f), TextAnchor.MiddleCenter);
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = Vector2.zero;
            t.rectTransform.offsetMax = Vector2.zero;

            _btns.Add(new Btn
            {
                Id = id, Label = label, RectShape = rect, Fs = fs, Img = img, Hi = hiImg, Txt = t,
            });
        }

        void BuildEditUi()
        {
            _editRoot = new GameObject("EditRoot", typeof(RectTransform));
            var ert = (RectTransform)_editRoot.transform;
            ert.SetParent(_root, false);
            ert.anchorMin = Vector2.zero;
            ert.anchorMax = Vector2.one;
            ert.offsetMin = Vector2.zero;
            ert.offsetMax = Vector2.zero;

            _doneRt = NewEditButton(_editRoot.transform, "Done", "完成",
                                    new Color(0.09f, 0.12f, 0.09f, 0.96f),
                                    new Color(0.94f, 0.92f, 0.85f, 1f), out _doneTxt);
            _resetRt = NewEditButton(_editRoot.transform, "Reset", "重置",
                                     new Color(0.13f, 0.09f, 0.05f, 0.96f),
                                     new Color(0.95f, 0.80f, 0.60f, 1f), out _resetTxt);

            _hintTxt = UiKit.Label(_editRoot.transform, "Hint",
                "拖动按键或摇杆调整位置 · 「重置」恢复默认 · 「完成」保存并回到游戏",
                14, new Color(0.90f, 0.86f, 0.70f, 0.92f), TextAnchor.MiddleCenter);
            _hintTxt.raycastTarget = false;
        }

        RectTransform NewEditButton(Transform parent, string name, string text, Color bg, Color fg, out Text label)
        {
            var rt = UiKit.Rect(parent, name, Vector2.zero, Vector2.zero, Vector2.zero,
                                Vector2.zero, new Vector2(96f, 44f));
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = UiKit.RoundSprite;
            img.type = Image.Type.Sliced;
            img.color = bg;
            img.raycastTarget = false;

            var lab = UiKit.Label(rt, "T", text, 17, fg, TextAnchor.MiddleCenter);
            lab.rectTransform.anchorMin = Vector2.zero;
            lab.rectTransform.anchorMax = Vector2.one;
            lab.rectTransform.offsetMin = Vector2.zero;
            lab.rectTransform.offsetMax = Vector2.zero;
            lab.raycastTarget = false;
            label = lab;
            return rt;
        }

        Btn Find(string id)
        {
            for (int i = 0; i < _btns.Count; i++)
                if (_btns[i].Id == id) return _btns[i];
            return null;
        }

        void Layout()
        {
            var size = _root.rect.size;
            if (size.x > 10f && size.y > 10f) { _w = size.x; _h = size.y; }
            _k = Mathf.Clamp(_h / 900f, 0.70f, 1.30f);
            ReadInsets();

            _stickR = BaseR * _k;
            _knobR = KnobR * _k;
            // 摇杆别贴边：留 60*k 的舒适边距，再叠上刘海/底部手势条的安全区
            const float StickEdgePad = 60f;
            _stickCenter = new Vector2(_insetL + StickEdgePad * _k + _stickR,
                                       _insetB + StickEdgePad * _k + _stickR);

            // 顶部方形键：从右往左排；整排让到 Builda 右上角胶囊的左边
            float s = 66f * _k, gap = 8f * _k;
            float rightReserve = _insetR;
            if (_capW > 1f)
                rightReserve = Mathf.Max(rightReserve, _capRight + _capW + 14f * _k);
            float x = _w - rightReserve - 14f * _k;
            float topPad = Mathf.Max(16f * _k, _insetT + 8f * _k);
            string[] order = { "pause", "bag", "health", "build", "view", "map" };
            for (int i = 0; i < order.Length; i++)
            {
                var b = Find(order[i]);
                if (b == null) continue;
                b.Size = s;
                b.Center = new Vector2(x - s * 0.5f, _h - topPad - s * 0.5f);
                x -= s + gap;
            }

            // 右手主区（坐标原点在左下角，y 向上；对应原版 touch_ui.gd 里以左上角为原点、
            // 按 _vh - y 摆放的同一组位置——之前直接抄了 _h - y 把整组键镜像到了屏幕上半部）
            float rx = _w - _insetR;
            float by = _insetB;
            SetCircle("attack", new Vector2(rx - 116f * _k, by + 128f * _k), 80f * _k);
            SetCircle("reload", new Vector2(rx - 108f * _k, by + 288f * _k), 48f * _k);
            SetCircle("interact", new Vector2(rx - 248f * _k, by + 168f * _k), 50f * _k);
            SetCircle("aim", new Vector2(rx - 360f * _k, by + 240f * _k), 48f * _k);
            SetCircle("jump", new Vector2(rx - 244f * _k, by + 296f * _k), 44f * _k);
            SetCircle("torch", new Vector2(rx - 106f * _k, by + 392f * _k), 38f * _k);
            SetCircle("shout", new Vector2(rx - 196f * _k, by + 392f * _k), 38f * _k);
            // 蹲：摇杆正上方（跟着摇杆走）
            SetCircle("crouch", new Vector2(_stickCenter.x - _stickR + 44f * _k,
                                            _stickCenter.y + _stickR + 60f * _k),
                      44f * _k);

            // 默认摆完再盖一层玩家拖过的自定义位置（归一化，换分辨率按比例还原）
            ApplySaved();

            _stickHi.rectTransform.sizeDelta = Vector2.one * (_stickR * 2f + 16f);
            _stickHi.rectTransform.anchoredPosition = _stickCenter;

            foreach (var b in _btns) ApplyGeometry(b);
            LayoutEditUi();
        }

        void ApplyGeometry(Btn b)
        {
            float d = b.RectShape ? b.Size : b.R * 2f;
            b.Img.rectTransform.sizeDelta = new Vector2(d, d);
            b.Img.rectTransform.anchoredPosition = b.Center;
            b.Txt.fontSize = Mathf.RoundToInt(b.Fs * _k);

            // 圆形键用细环，方形键用实心底块（按钮编辑态底色不透明，只露出外圈一圈）
            float hd = b.RectShape ? b.Size + 10f * _k : b.R * 2f + 14f * _k;
            b.Hi.rectTransform.sizeDelta = new Vector2(hd, hd);
            b.Hi.rectTransform.anchoredPosition = b.Center;
        }

        void ApplyStickGeometry()
        {
            _stickBase.rectTransform.sizeDelta = Vector2.one * (_stickR * 2f);
            _stickBase.rectTransform.anchoredPosition = _stickCenter;
            _stickHi.rectTransform.sizeDelta = Vector2.one * (_stickR * 2f + 16f);
            _stickHi.rectTransform.anchoredPosition = _stickCenter;
            _knob.rectTransform.sizeDelta = Vector2.one * (_knobR * 2f);
        }

        void LayoutEditUi()
        {
            if (_doneRt == null) return;
            float w = 96f * _k, h = 44f * _k, gap = 12f * _k, y = 20f * _k;
            float x = _w * 0.5f - w - gap * 0.5f;
            _doneRt.anchoredPosition = new Vector2(x, y);
            _doneRt.sizeDelta = new Vector2(w, h);
            _doneRect = new Rect(x, y, w, h);
            _doneTxt.fontSize = Mathf.RoundToInt(17f * _k);

            float rx = x + w + gap;
            _resetRt.anchoredPosition = new Vector2(rx, y);
            _resetRt.sizeDelta = new Vector2(w, h);
            _resetRect = new Rect(rx, y, w, h);
            _resetTxt.fontSize = Mathf.RoundToInt(17f * _k);

            _hintTxt.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            _hintTxt.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            _hintTxt.rectTransform.pivot = new Vector2(0.5f, 0f);
            _hintTxt.rectTransform.anchoredPosition = new Vector2(0f, 76f * _k);
            _hintTxt.rectTransform.sizeDelta = new Vector2(_w * 0.92f, 22f * _k);
            _hintTxt.fontSize = Mathf.RoundToInt(14f * _k);
        }

        void SetCircle(string id, Vector2 c, float r)
        {
            var b = Find(id);
            if (b == null) return;
            b.Center = c;
            b.R = r;
        }

        // =========================================================== 自定义布局存取
        void ApplySaved()
        {
            if (string.IsNullOrEmpty(GameSettings.TouchLayout)) return;
            var d = ParseLayout(GameSettings.TouchLayout);
            if (d.Count == 0) return;

            if (d.TryGetValue("stick", out var ps))
            {
                _stickCenter = new Vector2(
                    Mathf.Clamp(ps.x * _w, _stickR + EdgePad, Mathf.Max(_stickR + EdgePad, _w - _stickR - EdgePad)),
                    Mathf.Clamp(ps.y * _h, _stickR + EdgePad, Mathf.Max(_stickR + EdgePad, _h - _stickR - EdgePad)));
                ApplyStickGeometry();
            }
            for (int i = 0; i < _btns.Count; i++)
            {
                var b = _btns[i];
                if (!d.TryGetValue(b.Id, out var p)) continue;
                if (b.RectShape)
                {
                    float half = b.Size * 0.5f;
                    b.Center = new Vector2(
                        Mathf.Clamp(p.x * _w, half + EdgePad, Mathf.Max(half + EdgePad, _w - half - EdgePad)),
                        Mathf.Clamp(p.y * _h, half + EdgePad, Mathf.Max(half + EdgePad, _h - half - EdgePad)));
                }
                else
                {
                    b.Center = new Vector2(
                        Mathf.Clamp(p.x * _w, b.R + EdgePad, Mathf.Max(b.R + EdgePad, _w - b.R - EdgePad)),
                        Mathf.Clamp(p.y * _h, b.R + EdgePad, Mathf.Max(b.R + EdgePad, _h - b.R - EdgePad)));
                }
            }
        }

        static Dictionary<string, Vector2> ParseLayout(string raw)
        {
            var d = new Dictionary<string, Vector2>();
            if (string.IsNullOrEmpty(raw)) return d;
            foreach (var part in raw.Split('|'))
            {
                int c = part.IndexOf(':');
                if (c <= 0) continue;
                string id = part.Substring(0, c);
                var xy = part.Substring(c + 1).Split(',');
                if (xy.Length != 2) continue;
                if (float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    && float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                {
                    d[id] = new Vector2(Mathf.Clamp01(x), Mathf.Clamp01(y));
                }
            }
            return d;
        }

        /// <summary>把当前整张布局（含摇杆）按 0~1 归一化写进设置。</summary>
        void StoreLayout()
        {
            if (_w < 1f || _h < 1f) return;
            var sb = new StringBuilder();
            for (int i = 0; i < _btns.Count; i++)
            {
                var b = _btns[i];
                if (sb.Length > 0) sb.Append('|');
                sb.Append(b.Id).Append(':')
                  .Append(Mathf.Clamp01(b.Center.x / _w).ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                  .Append(Mathf.Clamp01(b.Center.y / _h).ToString("F4", CultureInfo.InvariantCulture));
            }
            if (sb.Length > 0) sb.Append('|');
            sb.Append("stick:")
              .Append(Mathf.Clamp01(_stickCenter.x / _w).ToString("F4", CultureInfo.InvariantCulture)).Append(',')
              .Append(Mathf.Clamp01(_stickCenter.y / _h).ToString("F4", CultureInfo.InvariantCulture));

            GameSettings.TouchLayout = sb.ToString();
            GameSettings.Save();
        }

        void SetEditVisuals(bool on)
        {
            if (_editDim != null) _editDim.gameObject.SetActive(on);
            if (_editRoot != null) _editRoot.SetActive(on);
            if (_stickHi != null) _stickHi.gameObject.SetActive(on);
            for (int i = 0; i < _btns.Count; i++)
                if (_btns[i].Hi != null) _btns[i].Hi.gameObject.SetActive(on);
        }

        // =========================================================== 编辑模式进出
        /// <summary>进入布局编辑：游戏暂停、控件常显。由设置页调用（调用前设置页/暂停菜单已收起）。</summary>
        public void EnterEdit()
        {
            if (_edit) return;
            EnsureBuilt();
            ReleaseAll();
            _edit = true;
            _dragId = "";
            _editFinger = -1;
            _editMouseDown = false;
            SetEditVisuals(true);
            _canvas.gameObject.SetActive(true);
            Layout();
            UiFocus.Push();
            Time.timeScale = 0f;
            Active = true;
        }

        /// <summary>保存布局并回到游戏（「完成」/ Esc）。</summary>
        public void FinishEdit()
        {
            if (!_edit) return;
            StoreLayout();
            _edit = false;
            _dragId = "";
            _editFinger = -1;
            _editMouseDown = false;
            SetEditVisuals(false);
            UiFocus.Pop();
            Time.timeScale = 1f;
        }

        // =========================================================== 每帧
        bool IsActive()
        {
            if (!ForceShow && !GameSettings.Touch) return false;
            if (UiFocus.Blocking || Time.timeScale <= 0f) return false;
            if (Health != null && Health.IsDead) return false;
            return true;
        }

        void Update()
        {
            EnsureBuilt();
            var size = _root.rect.size;
            if (size.x > 10f && (Mathf.Abs(size.x - _w) > 1f || Mathf.Abs(size.y - _h) > 1f)) Layout();

            // 编辑模式：常显、只拖不按，靠自己的指针处理（Esc 等于「完成」）
            if (_edit)
            {
                Active = true;
                if (_canvas != null && !_canvas.gameObject.activeSelf) _canvas.gameObject.SetActive(true);
                ProcessEditInput();
                RefreshVisuals();
                return;
            }

            bool on = IsActive();
            if (on != _canvas.gameObject.activeSelf)
            {
                _canvas.gameObject.SetActive(on);
                if (on) Layout();
            }

            if (!on)
            {
                if (Active || _own.Count > 0 || Crouch || Sprint) ReleaseAll();
                Active = false;
                return;
            }
            Active = true;

            ProcessTouches();
            RefreshVisuals();
        }

        // =========================================================== 编辑模式输入（触摸优先，鼠标兜底）
        void ProcessEditInput()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                FinishEdit();
                return;
            }

            float sf = Mathf.Max(_canvas.scaleFactor, 0.0001f);

            if (Input.touchCount > 0)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    Touch t = Input.GetTouch(i);
                    if (t.phase == TouchPhase.Began && _editFinger < 0)
                    {
                        _editFinger = t.fingerId;
                        EditDown(t.position / sf);
                    }
                    else if (t.fingerId == _editFinger)
                    {
                        if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                            EditMove(t.position / sf);
                        else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                        {
                            EditUp();
                            _editFinger = -1;
                        }
                    }
                }
                return;
            }

            // 编辑器 / 桌面调试：左键当手指拖
            Vector2 mp = (Vector2)Input.mousePosition / sf;
            if (Input.GetMouseButtonDown(0) && !_editMouseDown)
            {
                _editMouseDown = true;
                EditDown(mp);
            }
            else if (_editMouseDown && Input.GetMouseButton(0))
            {
                EditMove(mp);
            }
            else if (_editMouseDown)
            {
                _editMouseDown = false;
                EditUp();
            }
        }

        void EditDown(Vector2 pos)
        {
            if (_doneRect.Contains(pos)) { FinishEdit(); return; }
            if (_resetRect.Contains(pos))
            {
                GameSettings.TouchLayout = "";
                GameSettings.Save();
                Layout();
                return;
            }

            // 按钮先于摇杆：按键被拖到摇杆边上后还得抓得到按键；抓没被盖住的盘面才拖摇杆
            var b = HitButton(pos);
            if (b != null)
            {
                _dragId = b.Id;
                _dragOff = pos - b.Center;
                return;
            }
            if ((pos - _stickCenter).magnitude <= _stickR * 1.2f)
            {
                _dragId = "stick";
                _dragOff = pos - _stickCenter;
            }
        }

        void EditMove(Vector2 pos)
        {
            if (string.IsNullOrEmpty(_dragId)) return;
            Vector2 c = pos - _dragOff;

            if (_dragId == "stick")
            {
                _stickCenter = new Vector2(
                    Mathf.Clamp(c.x, _stickR + EdgePad, Mathf.Max(_stickR + EdgePad, _w - _stickR - EdgePad)),
                    Mathf.Clamp(c.y, _stickR + EdgePad, Mathf.Max(_stickR + EdgePad, _h - _stickR - EdgePad)));
                ApplyStickGeometry();
                return;
            }

            var b = Find(_dragId);
            if (b == null) return;
            if (b.RectShape)
            {
                float half = b.Size * 0.5f;
                b.Center = new Vector2(
                    Mathf.Clamp(c.x, half + EdgePad, Mathf.Max(half + EdgePad, _w - half - EdgePad)),
                    Mathf.Clamp(c.y, half + EdgePad, Mathf.Max(half + EdgePad, _h - half - EdgePad)));
            }
            else
            {
                b.Center = new Vector2(
                    Mathf.Clamp(c.x, b.R + EdgePad, Mathf.Max(b.R + EdgePad, _w - b.R - EdgePad)),
                    Mathf.Clamp(c.y, b.R + EdgePad, Mathf.Max(b.R + EdgePad, _h - b.R - EdgePad)));
            }
            ApplyGeometry(b);
        }

        void EditUp()
        {
            if (!string.IsNullOrEmpty(_dragId)) StoreLayout();
            _dragId = "";
        }

        // =========================================================== 常规触摸
        void ProcessTouches()
        {
            float sf = Mathf.Max(_canvas.scaleFactor, 0.0001f);
            bool anyStickGone = false;

            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch t = Input.GetTouch(i);
                Vector2 p = t.position / sf;

                if (t.phase == TouchPhase.Began)
                {
                    if (_own.ContainsKey(t.fingerId)) continue;
                    var b = HitButton(p);
                    if (b != null)
                    {
                        _own[t.fingerId] = "b:" + b.Id;
                        b.Pressed = true;
                        Press(b.Id);
                        continue;
                    }
                    // 按钮外沿一圈留白也算控件：落点偏一点（尤其大圆攻击键）不能变成转视角
                    if (NearButton(p, 26f * _k))
                    {
                        _own[t.fingerId] = "ui";
                        continue;
                    }
                    if (_stickFinger < 0 && (p - _stickCenter).magnitude <= _stickR * 1.32f)
                    {
                        _own[t.fingerId] = "stick";
                        _stickFinger = t.fingerId;
                        _stickOrigin = p;
                        UpdateStick(p);
                        continue;
                    }
                    if (p.x < _w * 0.40f)
                    {
                        _own[t.fingerId] = "ui";
                        continue;
                    }
                    // 其余（右侧）不占：留给 TouchLook 转视角
                    continue;
                }

                if (!_own.TryGetValue(t.fingerId, out var own)) continue;

                if (own == "stick")
                {
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                    {
                        _own.Remove(t.fingerId);
                        _stickFinger = -1;
                        _stickVec = Vector2.zero;
                        RefreshSprint();
                    }
                    else if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                    {
                        UpdateStick(p);
                    }
                }
                else if (own.StartsWith("b:"))
                {
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                    {
                        _own.Remove(t.fingerId);
                        string id = own.Substring(2);
                        var b = Find(id);
                        if (b != null) b.Pressed = false;
                        Release(id);
                    }
                }
                else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                {
                    _own.Remove(t.fingerId);
                }
            }

            // 兜底：手指被系统掐掉（没给 Ended）时，仍在表里的 fingerId 必须清掉
            if (_own.Count > 0)
            {
                _tmpGone.Clear();
                foreach (var kv in _own)
                {
                    bool found = false;
                    for (int i = 0; i < Input.touchCount; i++)
                        if (Input.GetTouch(i).fingerId == kv.Key) { found = true; break; }
                    if (!found) _tmpGone.Add(kv.Key);
                }
                for (int i = 0; i < _tmpGone.Count; i++)
                {
                    int fid = _tmpGone[i];
                    string own = _own[fid];
                    _own.Remove(fid);
                    if (own == "stick")
                    {
                        _stickFinger = -1;
                        _stickVec = Vector2.zero;
                        anyStickGone = true;
                    }
                    else if (own.StartsWith("b:"))
                    {
                        string id = own.Substring(2);
                        var b = Find(id);
                        if (b != null) b.Pressed = false;
                        Release(id);
                    }
                }
                if (anyStickGone) RefreshSprint();
            }
        }

        readonly List<int> _tmpGone = new List<int>();

        Btn HitButton(Vector2 p)
        {
            for (int i = _btns.Count - 1; i >= 0; i--)
            {
                var b = _btns[i];
                if (b.RectShape)
                {
                    float h = b.Size * 0.5f;
                    if (Mathf.Abs(p.x - b.Center.x) <= h && Mathf.Abs(p.y - b.Center.y) <= h) return b;
                }
                else if ((p - b.Center).magnitude <= b.R)
                {
                    return b;
                }
            }
            return null;
        }

        /// <summary>落点是否在任意按钮外沿 pad 像素内（不算真正按中，只用来把指头收归控件、不转视角）。</summary>
        bool NearButton(Vector2 p, float pad)
        {
            for (int i = 0; i < _btns.Count; i++)
            {
                var b = _btns[i];
                if (b.RectShape)
                {
                    float h = b.Size * 0.5f + pad;
                    if (Mathf.Abs(p.x - b.Center.x) <= h && Mathf.Abs(p.y - b.Center.y) <= h) return true;
                }
                else if ((p - b.Center).magnitude <= b.R + pad)
                {
                    return true;
                }
            }
            return false;
        }

        void UpdateStick(Vector2 p)
        {
            Vector2 v = (p - _stickOrigin) / _stickR;
            if (v.magnitude > 1f) v = v.normalized;
            _stickVec = v.magnitude < Dead ? Vector2.zero : v;
            RefreshSprint();
        }

        void RefreshSprint()
        {
            Sprint = _stickVec.magnitude >= SprintAt && !Crouch;
        }

        // =========================================================== 按钮动作
        void Press(string id)
        {
            bool building = Build != null && Build.Active;
            switch (id)
            {
                case "attack":
                    if (building) Build.TryPlace();
                    else if (Combat != null)
                    {
                        Combat.TouchAttackHeld = true;
                        Combat.TouchAttackPressed = true;
                    }
                    break;
                case "reload":
                    if (building) Build.TryDismantle();
                    else if (Combat != null) Combat.TouchReloadPressed = true;
                    break;
                case "interact":
                    if (building) Build.RotatePiece(1);
                    else if (Combat != null) Combat.TouchInteractPressed = true;
                    break;
                case "jump":
                    _jumpQueued = 1;
                    break;
                case "crouch":
                    Crouch = !Crouch;
                    RefreshSprint();
                    break;
                case "torch":
                    if (Torch != null) Torch.Toggle();
                    break;
                case "shout":
                    if (Voice != null) Voice.Shout();
                    break;
                case "aim":
                    if (Combat != null) Combat.ToggleTouchAim();
                    break;
                case "view":
                    if (Motor != null) Motor.ToggleView(true);
                    break;
                case "build":
                    if (Build != null) Build.Toggle();
                    break;
                case "pause":
                    if (Pause != null && !Pause.IsOpen) Pause.Open();
                    break;
                case "bag":
                    if (PackUi != null) PackUi.Toggle();
                    break;
                case "health":
                    if (HealthUi != null) HealthUi.Toggle();
                    break;
                case "map":
                    if (MapUi != null) MapUi.Toggle();
                    break;
            }
        }

        void Release(string id)
        {
            if (id == "attack" && Combat != null) Combat.TouchAttackHeld = false;
        }

        void ReleaseAll()
        {
            foreach (var kv in _own)
            {
                if (kv.Value.StartsWith("b:"))
                {
                    string id = kv.Value.Substring(2);
                    var b = Find(id);
                    if (b != null) b.Pressed = false;
                    Release(id);
                }
            }
            _own.Clear();
            _stickFinger = -1;
            _stickVec = Vector2.zero;
            Crouch = false;
            Sprint = false;
            _jumpQueued = 0;
            if (Combat != null)
            {
                Combat.TouchAttackHeld = false;
                Combat.TouchAttackPressed = false;
                Combat.TouchInteractPressed = false;
                Combat.TouchReloadPressed = false;
            }
        }

        string LabelOf(string id)
        {
            if (Build != null && Build.Active)
            {
                switch (id)
                {
                    case "attack": return "放置";
                    case "reload": return "拆除";
                    case "interact": return "旋转";
                    case "build": return "退出";
                }
            }
            var b = Find(id);
            return b != null ? b.Label : "";
        }

        // =========================================================== 绘制
        void RefreshVisuals()
        {
            var kc = _knob.color;
            var kpos = _stickCenter + _stickVec * (_stickR - _knobR * 0.55f);
            if (_edit) { kpos = _stickCenter; }
            _knob.rectTransform.anchoredPosition = kpos;
            float hot = _edit ? 0f : Mathf.Clamp01((_stickVec.magnitude - Dead) / (1f - Dead));
            kc.a = _knobBaseA + hot * 0.10f;
            _knob.color = kc;

            for (int i = 0; i < _btns.Count; i++)
            {
                var b = _btns[i];
                bool toggled = (b.Id == "crouch" && Crouch)
                               || (b.Id == "build" && Build != null && Build.Active)
                               || (b.Id == "aim" && Combat != null && Combat.TouchAimOn)
                               || (b.Id == "torch" && Torch != null && Torch.IsOn);
                Color bg, tc;
                if (b.Pressed && !_edit)
                {
                    bg = new Color(0.42f, 0.33f, 0.15f, 0.85f);
                    tc = new Color(1f, 0.94f, 0.76f, 0.96f);
                }
                else if (toggled)
                {
                    bg = new Color(0.30f, 0.25f, 0.13f, _edit ? 0.96f : 0.78f);
                    tc = new Color(0.94f, 0.92f, 0.85f, 0.95f);
                }
                else
                {
                    // 编辑时底色不透明：压住后面的高亮块，只露出外圈一圈
                    bg = new Color(0.035f, 0.042f, 0.038f, _edit ? 0.95f : 0.62f);
                    tc = new Color(0.94f, 0.92f, 0.85f, _edit ? 0.92f : 0.82f);
                }
                b.Img.color = bg;
                b.Txt.color = tc;
                UiKit.SetText(b.Txt, LabelOf(b.Id));
            }
        }

        // =========================================================== 测试辅助
        public void DemoStick(Vector2 v)
        {
            _stickVec = Vector2.ClampMagnitude(v, 1f);
            RefreshSprint();
        }

        /// <summary>屏幕像素坐标下的按钮中心（截图/自动化测试用）。</summary>
        public Rect ButtonRect(string id)
        {
            EnsureBuilt();
            var b = Find(id);
            if (b == null) return new Rect();
            float sf = _canvas.scaleFactor;
            if (b.RectShape)
            {
                float h = b.Size * 0.5f;
                return new Rect((b.Center.x - h) * sf, (b.Center.y - h) * sf, b.Size * sf, b.Size * sf);
            }
            return new Rect((b.Center.x - b.R) * sf, (b.Center.y - b.R) * sf, b.R * 2f * sf, b.R * 2f * sf);
        }

        public Vector2 ButtonCenter(string id)
        {
            EnsureBuilt();
            var b = Find(id);
            return b != null ? b.Center : Vector2.zero;
        }

        public Vector2 StickCenter => _stickCenter;

        public void DebugTap(string id)
        {
            EnsureBuilt();
            Press(id);
            Release(id);
        }

        public void DebugDrag(Vector2 downCanvasPos, Vector2 moveCanvasPos)
        {
            EnsureBuilt();
            EditDown(downCanvasPos);
            EditMove(moveCanvasPos);
            EditUp();
        }

        public Rect DoneRect => _doneRect;
        public Rect ResetRect => _resetRect;

        // 安全区 / 胶囊换算后的画布值（自动化测试用）
        public float InsetLeft => _insetL;
        public float InsetRight => _insetR;
        public float InsetBottom => _insetB;
        public float CapsuleWidthCanvas => _capW;
        public void DebugLayout() { EnsureBuilt(); Layout(); }

        public void DebugTapDone() => EditDown(new Vector2(_doneRect.center.x, _doneRect.center.y));
        public void DebugTapReset() => EditDown(new Vector2(_resetRect.center.x, _resetRect.center.y));
    }
}
