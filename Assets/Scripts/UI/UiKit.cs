using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>UI 打开时要停掉玩家输入：不然点背包格子会顺手开枪。</summary>
    public static class UiFocus
    {
        static int _blockers;
        public static bool Blocking => _blockers > 0;
        public static int Blockers => _blockers;

        public static void Push()
        {
            _blockers++;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        public static void Pop()
        {
            _blockers = Mathf.Max(_blockers - 1, 0);
            // 层数归零也不锁光标：菜单关掉后鼠标该留在外面，
            // 想转视角点一下左键再锁（TouchLook 里那段逻辑）。
            if (_blockers == 0)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        /// <summary>`_blockers` 是静态：重开场景不会重载域，残留会让新局一开始就动不了。</summary>
        public static void ResetAll()
        {
            _blockers = 0;
        }
    }

    /// <summary>
    /// UI 基座：字体解析 + 控件工厂（原 Godot 版 ui_kit.gd 的移植）。
    ///
    /// 字体为什么这么绕：Godot 版直接吃系统字体，Unity 在编辑器/桌面上也能
    /// Font.CreateDynamicFontFromOSFont 拿到系统中文字体，但 WebGL 没有系统字体。
    /// 所以顺序是：先找工程内嵌字体（Resources/Fonts/ui，打包时用子集化字体），
    /// 找不到再退系统字体，最后退内置字体（英文可读、中文会方框 —— 属于最后兜底）。
    ///
    /// 颜色沿用原版那套"低饱和 + 一种强调色"：
    /// 生存游戏的 UI 不该抢画面，信息层要能一眼扫到但闭眼就忘。
    /// </summary>
    public static class UiKit
    {
        // ---------------------------------------------------------- 配色
        public static readonly Color Ink = new Color(0.05f, 0.055f, 0.06f, 0.82f);
        public static readonly Color InkSoft = new Color(0.07f, 0.08f, 0.09f, 0.62f);
        public static readonly Color Line = new Color(1f, 1f, 1f, 0.12f);
        public static readonly Color Text = new Color(0.90f, 0.90f, 0.87f, 1f);
        public static readonly Color TextDim = new Color(0.68f, 0.69f, 0.66f, 1f);
        public static readonly Color Accent = new Color(0.86f, 0.62f, 0.24f, 1f);
        public static readonly Color Danger = new Color(0.74f, 0.26f, 0.22f, 1f);
        public static readonly Color Good = new Color(0.44f, 0.68f, 0.42f, 1f);
        public static readonly Color Blood = new Color(0.62f, 0.16f, 0.16f, 1f);
        public static readonly Color Stamina = new Color(0.55f, 0.76f, 0.62f, 1f);

        static Font _font;

        public static Font Font
        {
            get
            {
                if (_font != null) return _font;

                // 工程内嵌子集字体（tools/subset_font.py 生成，覆盖全部 UI 文案）：所有平台一律先走它，
                // 保证 WebGL 也有中文字形（WebGL 没有系统字体，拿不到就只能显示英文/空白）
                _font = Resources.Load<Font>("Fonts/ui");
                if (_font != null) return _font;

#if !UNITY_WEBGL
                // 系统字体兜底：只在编辑器 / 桌面版有效；WebGL 玩家没有系统字体，调了也只会拿到空字形
                _font = Font.CreateDynamicFontFromOSFont(new[]
                {
                    "Microsoft YaHei", "微软雅黑", "SimHei", "黑体",
                    "PingFang SC", "Hiragino Sans GB", "Noto Sans CJK SC",
                    "Source Han Sans SC", "Arial Unicode MS",
                }, 16);
#endif

#if UNITY_2022_2_OR_NEWER
                if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
                if (_font == null) _font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
                return _font;
            }
        }

        // ---------------------------------------------------------- 画布
        public static Canvas Canvas(string name, int sortOrder)
        {
            var go = new GameObject(name);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortOrder;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();  // 面板要能点（背包/菜单）

            // uGUI 的点击需要 EventSystem；场景是运行时拼的，得自己保证有一个
            if (Object.FindObjectOfType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<StandaloneInputModule>();
            }

            return canvas;
        }

        // ---------------------------------------------------------- 矩形
        public static RectTransform Rect(Transform parent, string name,
                                         Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
                                         Vector2 anchoredPos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            return rt;
        }

        /// <summary>按父级铺满（带四边留白）。</summary>
        public static RectTransform Stretch(Transform parent, string name, float pad = 0f)
        {
            var rt = Rect(parent, name, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                          Vector2.zero, Vector2.zero);
            rt.offsetMin = new Vector2(pad, pad);
            rt.offsetMax = new Vector2(-pad, -pad);
            return rt;
        }

        public static Image Image(Transform parent, string name, Color color, float radius = 0f)
        {
            var rt = Rect(parent, name, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f),
                          Vector2.zero, new Vector2(10f, 10f));
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            if (radius > 0f)
            {
                // 圆角用带圆角贴图的九宫格很贵，这里靠 4 个角的"削边"近似太脏；
                // 直接用 Sprite 缺失时的纯色矩形，需要圆角的地方再加一张 sprite
                img.type = UnityEngine.UI.Image.Type.Simple;
            }
            return img;
        }

        public static Text Label(Transform parent, string name, string text, int size,
                                 Color color, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var rt = Rect(parent, name, Vector2.zero, Vector2.zero, new Vector2(0f, 1f),
                          Vector2.zero, new Vector2(200f, size + 6f));
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            // 生存游戏的字要有"压印"感：细描边能把字从花背景里摘出来
            var outline = rt.gameObject.AddComponent<Shadow>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.75f);
            outline.effectDistance = new Vector2(1.2f, -1.2f);
            return t;
        }

        /// <summary>带背景的条：返回 fill（改 fillAmount）+ 可选文字。</summary>
        public static Image Bar(Transform parent, string name, Color fillColor,
                                Vector2 size, out RectTransform root)
        {
            root = Rect(parent, name, Vector2.zero, Vector2.zero, new Vector2(0f, 1f),
                        Vector2.zero, size);

            var bg = Rect(root, "BG", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                          Vector2.zero, Vector2.zero);
            bg.offsetMin = Vector2.zero;
            bg.offsetMax = Vector2.zero;
            var bgImg = bg.gameObject.AddComponent<Image>();
            bgImg.color = new Color(0f, 0f, 0f, 0.55f);
            bgImg.raycastTarget = false;

            var inner = Rect(root, "Fill", Vector2.zero, Vector2.one, new Vector2(0f, 0.5f),
                             Vector2.zero, Vector2.zero);
            inner.offsetMin = new Vector2(2f, 2f);
            inner.offsetMax = new Vector2(-2f, -2f);

            var img = inner.gameObject.AddComponent<Image>();
            img.color = fillColor;
            img.raycastTarget = false;
            img.type = UnityEngine.UI.Image.Type.Filled;
            img.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            img.fillOrigin = 0;
            img.fillAmount = 1f;
            return img;
        }

        public static void SetText(Text t, string s)
        {
            if (t != null && t.text != s) t.text = s;
        }

        public static void SetWidth(RectTransform rt, float w)
        {
            if (rt == null) return;
            var s = rt.sizeDelta;
            s.x = w;
            rt.sizeDelta = s;
        }

        // =========================================================== 圆角底板
        // Godot 版到处用 StyleBoxFlat(bg + 1px 边 + 3~4px 圆角)。uGUI 没有这种
        // 运行时样式，只能自带一张贴图：64×64 白色圆角方 + 九宫格边框，
        // Image 用 Sliced 拉伸 → 任意尺寸都不糊，一套贴图给面板/按钮/格子/行共用。
        static Sprite _round;
        public static Sprite RoundSprite
        {
            get
            {
                if (_round != null) return _round;

                const int size = 64, radius = 16;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.name = "ui_round";
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;

                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float d = RoundDist(x + 0.5f, y + 0.5f, size, radius);
                        // 0.5px 过渡带做抗锯齿，不然斜角有台阶
                        byte a = (byte)(Mathf.Clamp01(0.5f - d) * 255f);
                        px[y * size + x] = new Color32(255, 255, 255, a);
                    }
                }
                tex.SetPixels32(px);
                tex.Apply();

                _round = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f),
                                       100f, 0, SpriteMeshType.FullRect,
                                       new Vector4(radius, radius, radius, radius));
                _round.name = "ui_round";
                _round.hideFlags = HideFlags.HideAndDontSave;
                return _round;
            }
        }

        static float RoundDist(float x, float y, int size, int radius)
        {
            float half = size * 0.5f - 0.5f;
            float qx = Mathf.Abs(x - size * 0.5f) - (half - radius);
            float qy = Mathf.Abs(y - size * 0.5f) - (half - radius);
            float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        /// <summary>圆角实心块（面板底、按钮底、格子底都用它）。</summary>
        public static Image Round(Transform parent, string name, Color color)
        {
            var rt = Rect(parent, name, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f),
                          Vector2.zero, new Vector2(10f, 10f));
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = RoundSprite;
            img.type = UnityEngine.UI.Image.Type.Sliced;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>居中面板：圆角深底 + 1px 亮边（原版 UIKit.panel()）。</summary>
        public static RectTransform Panel(Transform parent, string name, Vector2 size)
        {
            var rt = Rect(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                          new Vector2(0.5f, 0.5f), Vector2.zero, size);
            var bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = RoundSprite;
            bg.type = UnityEngine.UI.Image.Type.Sliced;
            bg.color = new Color(0.055f, 0.060f, 0.065f, 0.985f);
            return rt;
        }

        /// <summary>全屏遮罩（点一下能关窗的那种）。</summary>
        public static Image Dim(Transform parent, float alpha)
        {
            var rt = Stretch(parent, "Dim", 0f);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(0.012f, 0.016f, 0.012f, alpha);
            img.raycastTarget = true;   // 吃掉点击，别让底下的 3D 视角跟着动
            return img;
        }

        /// <summary>1px 分隔线（原版 UIKit.hline()）。</summary>
        public static Image HLine(Transform parent, float y, float width = 0f)
        {
            var rt = Rect(parent, "Line", new Vector2(0f, 1f), new Vector2(0f, 1f),
                          new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(width, 1f));
            var img = rt.gameObject.AddComponent<Image>();
            img.color = Line;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>文字按钮：圆角底 + 居中字 + hover 提亮。</summary>
        public static Button TextButton(Transform parent, string text, float w, float h,
                                        UnityEngine.Events.UnityAction onClick, int fontSize = 0)
        {
            var rt = Rect(parent, "Btn_" + text, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f),
                          Vector2.zero, new Vector2(w, h));

            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = RoundSprite;
            img.type = UnityEngine.UI.Image.Type.Sliced;
            img.color = new Color(1f, 1f, 1f, 0.085f);

            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.55f, 1.48f, 1.30f, 1f);
            cb.pressedColor = new Color(0.72f, 0.70f, 0.64f, 1f);
            cb.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.55f);
            cb.fadeDuration = 0.06f;
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            var label = Label(rt, "Text", text,
                              fontSize > 0 ? fontSize : Mathf.RoundToInt(Mathf.Min(h * 0.46f, 18f)),
                              Text, TextAnchor.MiddleCenter);
            var lrt = label.rectTransform;
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero;
            lrt.offsetMax = Vector2.zero;
            return btn;
        }

        /// <summary>行底板（列表条目）：默认很淡，hover 提亮。</summary>
        public static Image Row(Transform parent, string name, float h, out HoverTint hover)
        {
            var img = Round(parent, name, new Color(1f, 1f, 1f, 0.035f));
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, h);
            rt.anchoredPosition = Vector2.zero;

            hover = img.gameObject.AddComponent<HoverTint>();
            hover.Target = img;
            hover.Normal = new Color(1f, 1f, 1f, 0.035f);
            hover.Hot = new Color(1f, 1f, 1f, 0.10f);
            return img;
        }

        /// <summary>物品左边那道 3px 色条（原版 UIKit.stripe）。</summary>
        public static Image Stripe(Transform parent, Color color, float h, float w = 3f)
        {
            var img = Round(parent, "Stripe", color);
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = Vector2.zero;
            return img;
        }

        /// <summary>常用色：血量随比例从绿到黄再到红。</summary>
        public static Color HealthTint(float fraction)
        {
            if (fraction > 0.6f) return Good;
            if (fraction > 0.3f) return new Color(0.82f, 0.68f, 0.30f);
            return Danger;
        }
    }

    /// <summary>鼠标划过提亮（列表行/格子用）。</summary>
    public sealed class HoverTint : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Image Target;
        public Color Normal = new Color(1f, 1f, 1f, 0.035f);
        public Color Hot = new Color(1f, 1f, 1f, 0.10f);

        public void OnPointerEnter(PointerEventData e) { if (Target != null) Target.color = Hot; }
        public void OnPointerExit(PointerEventData e) { if (Target != null) Target.color = Normal; }
        public void Reset() { if (Target != null) Target.color = Normal; }
    }

    /// <summary>
    /// 简易弹出菜单（替代 Godot 的 PopupMenu）。
    ///
    /// 用法：PopupList.Show(canvasTransform, screenPos, 标题, 条目, 选中回调)。
    /// 点条目或点其它地方就消失 —— 原版靠 PopupMenu 自带的"点外面关闭"，
    /// uGUI 没有现成的，这里铺一块全屏透明按钮兜住。
    /// </summary>
    public sealed class PopupList : MonoBehaviour
    {
        const float RowH = 32f;

        RectTransform _root;
        bool _closed;

        public static PopupList Show(Canvas canvas, Vector2 screenPos, string title,
                                     System.Collections.Generic.List<string> items,
                                     System.Action<int> onPick, float width = 300f)
        {
            if (canvas == null) return null;

            // 同一个 Canvas 上只留一个菜单
            var old = canvas.GetComponentsInChildren<PopupList>(true);
            for (int i = 0; i < old.Length; i++)
                if (old[i] != null && old[i].gameObject != null) Destroy(old[i].gameObject);

            var go = new GameObject("Popup", typeof(RectTransform));
            var pop = go.AddComponent<PopupList>();
            var root = (RectTransform)go.transform;
            root.SetParent(canvas.transform, false);
            root.SetAsLastSibling();
            // 菜单根必须铺满整个 canvas：挡板靠它撑满全屏，Box 的坐标也按它的左下角算
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.pivot = new Vector2(0.5f, 0.5f);
            root.offsetMin = Vector2.zero;
            root.offsetMax = Vector2.zero;
            pop._root = root;

            // 全屏挡板
            var block = UiKit.Stretch(root, "Block", 0f);
            var blockImg = block.gameObject.AddComponent<Image>();
            blockImg.color = new Color(0f, 0f, 0f, 0.001f);
            var blockBtn = block.gameObject.AddComponent<Button>();
            blockBtn.transition = Selectable.Transition.None;
            blockBtn.onClick.AddListener(pop.Close);

            int rows = (title == null ? 0 : 1) + items.Count;
            float h = rows * RowH + 10f;

            var box = UiKit.Round(root, "Box", new Color(0.085f, 0.09f, 0.085f, 0.99f));
            var brt = box.rectTransform;
            brt.anchorMin = new Vector2(0f, 0f);
            brt.anchorMax = new Vector2(0f, 0f);
            brt.pivot = new Vector2(0f, 1f);
            brt.sizeDelta = new Vector2(width, h);

            // 屏幕点 → Canvas 局部坐标（CanvasScaler 缩放后不能直接用屏幕像素）
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)canvas.transform, screenPos, canvas.worldCamera, out var local);
            // local 以画布中心为原点；Box 锚在画布左下角（anchorMin=anchorMax=(0,0), pivot 左上），
            // 所以要先换算到"距左下角"的坐标，再夹在屏幕内
            Vector2 canvasSize = ((RectTransform)canvas.transform).rect.size;
            float left = local.x + canvasSize.x * 0.5f;
            float bottom = local.y + canvasSize.y * 0.5f;
            float x = Mathf.Clamp(left, 8f, Mathf.Max(8f, canvasSize.x - width - 8f));
            float y = Mathf.Clamp(bottom, h + 8f, Mathf.Max(h + 8f, canvasSize.y - 8f));
            brt.anchoredPosition = new Vector2(x, y);

            float top = 5f;
            if (!string.IsNullOrEmpty(title))
            {
                var t = UiKit.Label(brt, "Head", title, 12, UiKit.TextDim, TextAnchor.MiddleLeft);
                var trt = t.rectTransform;
                trt.anchorMin = new Vector2(0f, 1f);
                trt.anchorMax = new Vector2(1f, 1f);
                trt.pivot = new Vector2(0.5f, 1f);
                trt.offsetMin = new Vector2(12f, 0f);
                trt.offsetMax = new Vector2(-12f, 0f);
                trt.sizeDelta = new Vector2(-24f, RowH);
                trt.anchoredPosition = new Vector2(0f, -top);
                top += RowH;
            }

            for (int i = 0; i < items.Count; i++)
            {
                int idx = i;
                var rt = UiKit.Rect(brt, "Item" + i, new Vector2(0f, 1f), new Vector2(1f, 1f),
                                    new Vector2(0.5f, 1f), new Vector2(0f, -top), new Vector2(-10f, RowH - 2f));
                rt.offsetMin = new Vector2(5f, rt.offsetMin.y);
                rt.offsetMax = new Vector2(-5f, rt.offsetMax.y);

                var img = rt.gameObject.AddComponent<Image>();
                img.color = new Color(1f, 1f, 1f, 0.02f);
                var btn = rt.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                var cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.9f, 1.75f, 1.35f, 1f);
                cb.pressedColor = new Color(0.8f, 0.76f, 0.66f, 1f);
                cb.fadeDuration = 0.05f;
                btn.colors = cb;
                btn.onClick.AddListener(() =>
                {
                    pop.Close();
                    onPick?.Invoke(idx);
                });

                var lab = UiKit.Label(rt, "T", items[i], 13, UiKit.Text, TextAnchor.MiddleLeft);
                var lrt = lab.rectTransform;
                lrt.anchorMin = Vector2.zero;
                lrt.anchorMax = Vector2.one;
                lrt.offsetMin = new Vector2(9f, 0f);
                lrt.offsetMax = new Vector2(-9f, 0f);

                top += RowH;
            }

            return pop;
        }

        public void Close()
        {
            if (_closed) return;
            _closed = true;
            Destroy(gameObject);
        }
    }
}
