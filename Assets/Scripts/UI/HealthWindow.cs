using System.Collections.Generic;
using NarrowEscape.Items;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 身体状况窗口（原 Godot 版 health_window.gd 的移植）。
    ///
    /// 左边人形图 + 生命/血容量/感染总览，右边六个部位逐条列出来。
    /// 点任意一行 → 弹出背包里现有的包扎用品 → 选一个就直接处理这个部位。
    /// 骨折的行额外给一项"木板固定"。
    ///
    /// 这里没有"切开膛破肚"那一套，只有头、躯干、四肢六处。
    /// </summary>
    public sealed class HealthWindow : MonoBehaviour
    {
        public PlayerHealth Health;
        public PlayerInventory Pack;

        Canvas _canvas;
        GameObject _panel;
        BodyPanel _body;

        Image _hpFill, _infFill;
        Text _bloodLine, _infLine, _hint;
        readonly List<RowRef> _rows = new List<RowRef>();
        bool _open;

        sealed class RowRef
        {
            public int Part;
            public Image Fill;
            public Text Name, Hp, Status;
            public Button Btn;
            public Image Bg;
        }

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Health", 210);
            _canvas.transform.SetParent(transform, false);
            Build();
            _panel.SetActive(false);
        }

        // =========================================================== 搭建
        void Build()
        {
            var root = _canvas.transform;

            var dim = UiKit.Dim(root, 0.52f);
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(Close);
            _panel = dim.gameObject;

            var win = UiKit.Panel(dim.transform, "Win", new Vector2(880f, 492f));

            var title = UiKit.Label(win, "Title", "身 体 状 况", 22, UiKit.Text);
            Place(title.rectTransform, 24f, 16f, 240f, 32f);

            var sub = UiKit.Label(win, "Sub", Win32() ? "点部位 → 用背包里的包扎用品处理"
                                                     : "点部位 → 用背包里的包扎用品处理",
                                  11, UiKit.TextDim);
            Place(sub.rectTransform, 250f, 24f, 520f, 20f);

            var close = UiKit.TextButton(win, "×", 30f, 26f, Close, 15);
            AnchorTopRight((RectTransform)close.transform, 14f, 14f);

            UiKit.HLine(win, -54f).rectTransform.sizeDelta = new Vector2(832f, 1f);
            ((RectTransform)win.GetChild(win.childCount - 1)).anchoredPosition = new Vector2(24f, -54f);

            // ---------------- 左：人形 + 总览
            var bodyHolder = UiKit.Rect(win, "BodyBox", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                        new Vector2(0f, 1f), new Vector2(24f, -70f), new Vector2(152f, 218f));
            _body = bodyHolder.gameObject.AddComponent<BodyPanel>();
            _body.Health = Health;

            float y = -300f;
            var hpLab = UiKit.Label(win, "HpLab", "生命", 11, new Color(UiKit.TextDim.r, UiKit.TextDim.g, UiKit.TextDim.b, 0.75f));
            Place(hpLab.rectTransform, 24f, y, 160f, 16f);
            _hpFill = Bar(win, 24f, y - 16f, 152f, new Color(0.74f, 0.20f, 0.16f));

            _bloodLine = UiKit.Label(win, "Blood", "", 11, UiKit.TextDim);
            Place(_bloodLine.rectTransform, 24f, y - 34f, 210f, 30f);
            _bloodLine.horizontalOverflow = HorizontalWrapMode.Wrap;

            var infLab = UiKit.Label(win, "InfLab", "感染", 11, new Color(UiKit.TextDim.r, UiKit.TextDim.g, UiKit.TextDim.b, 0.75f));
            Place(infLab.rectTransform, 24f, y - 76f, 160f, 16f);
            _infFill = Bar(win, 24f, y - 92f, 152f, new Color(0.42f, 0.50f, 0.22f));

            _infLine = UiKit.Label(win, "InfLine", "", 11, UiKit.TextDim);
            Place(_infLine.rectTransform, 24f, y - 110f, 210f, 30f);
            _infLine.horizontalOverflow = HorizontalWrapMode.Wrap;

            // ---------------- 右：部位清单
            var head = UiKit.Label(win, "PartHead", "部 位", 12, UiKit.TextDim);
            Place(head.rectTransform, 208f, 62f, 120f, 20f);
            var head2 = UiKit.Label(win, "PartHead2", "损伤 / 状态", 10, UiKit.TextDim, TextAnchor.MiddleRight);
            Place(head2.rectTransform, 468f, 62f, 380f, 20f);

            for (int i = 0; i < PlayerHealth.PartCount; i++)
                _rows.Add(MakeRow(win, i, -88f - i * 46f));

            _hint = UiKit.Label(win, "Hint", "", 11, UiKit.TextDim);
            Place(_hint.rectTransform, 208f, -372f, 640f, 34f);
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;
        }

        static bool Win32() { return Application.isMobilePlatform; }

        RowRef MakeRow(RectTransform win, int part, float y)
        {
            var bg = UiKit.Round(win, "Row" + part, new Color(1f, 1f, 1f, 0.035f));
            var rt = bg.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(208f, y);
            rt.sizeDelta = new Vector2(648f, 42f);

            var btn = bg.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(2.2f, 2.1f, 1.8f, 1f);
            cb.pressedColor = new Color(0.9f, 0.86f, 0.76f, 1f);
            cb.fadeDuration = 0.06f;
            btn.colors = cb;
            int idx = part;
            btn.onClick.AddListener(() => OpenPartMenu(idx));

            var hover = bg.gameObject.AddComponent<HoverTint>();
            hover.Target = bg;
            hover.Normal = new Color(1f, 1f, 1f, 0.035f);
            hover.Hot = new Color(1f, 1f, 1f, 0.10f);

            var nm = UiKit.Label(rt, "Name", PlayerHealth.PartName[part], 14, UiKit.Text);
            Place(nm.rectTransform, 12f, 8f, 90f, 20f);

            var hp = UiKit.Label(rt, "Hp", "", 10, UiKit.TextDim);
            Place(hp.rectTransform, 12f, 24f, 90f, 16f);

            var fill = Bar(rt, 112f, 15f, 200f, UiKit.Good, 10f, false);

            var st = UiKit.Label(rt, "Status", "", 11, UiKit.TextDim, TextAnchor.MiddleRight);
            Place(st.rectTransform, 330f, 11f, 306f, 20f);

            return new RowRef { Part = part, Fill = fill, Name = nm, Hp = hp, Status = st, Btn = btn, Bg = bg };
        }

        /// <summary>放到父级左上角（y 向下为正的写法，跟原版 GDScript 一致）。</summary>
        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -Mathf.Abs(y));
            rt.sizeDelta = new Vector2(w, h);
        }

        static void AnchorTopRight(RectTransform rt, float right, float top)
        {
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-right, -top);
        }

        static Image Bar(RectTransform parent, float x, float y, float w, Color color,
                         float h = 9f, bool placeFromTop = true)
        {
            var rootRt = UiKit.Rect(parent, "Bar", Vector2.zero, Vector2.zero, new Vector2(0f, 1f),
                                    Vector2.zero, new Vector2(w, h));
            rootRt.anchorMin = new Vector2(0f, 1f);
            rootRt.anchorMax = new Vector2(0f, 1f);
            rootRt.pivot = new Vector2(0f, 1f);
            rootRt.anchoredPosition = new Vector2(x, -Mathf.Abs(y));
            rootRt.sizeDelta = new Vector2(w, h);

            var bgRt = UiKit.Rect(rootRt, "BG", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                                  Vector2.zero, Vector2.zero);
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var bg = bgRt.gameObject.AddComponent<Image>();
            bg.sprite = UiKit.RoundSprite;
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.05f, 0.06f, 0.055f, 0.78f);
            bg.raycastTarget = false;

            var fillRt = UiKit.Rect(rootRt, "Fill", Vector2.zero, Vector2.one, new Vector2(0f, 0.5f),
                                    Vector2.zero, Vector2.zero);
            fillRt.offsetMin = new Vector2(1f, 1f);
            fillRt.offsetMax = new Vector2(-1f, -1f);
            var fill = fillRt.gameObject.AddComponent<Image>();
            fill.sprite = UiKit.RoundSprite;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            fill.fillAmount = 1f;
            fill.color = color;
            fill.raycastTarget = false;
            return fill;
        }

        // =========================================================== 开关
        public bool IsOpen => _open;

        public void Open()
        {
            if (_open) return;
            if (Health == null)
            {
                var p = FindObjectOfType<PlayerHealth>();
                if (p != null) Health = p;
            }
            if (Pack == null)
            {
                var p = FindObjectOfType<PlayerInventory>();
                if (p != null) Pack = p;
            }
            if (_body != null) _body.Health = Health;

            _open = true;
            _panel.SetActive(true);
            UiFocus.Push();
            Refresh();
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            _panel.SetActive(false);
            UiFocus.Pop();
        }

        public void Toggle()
        {
            if (_open) Close(); else Open();
        }

        // =========================================================== 刷新
        void Update()
        {
            if (_open) Refresh();
        }

        void Refresh()
        {
            if (Health == null) return;

            _hpFill.fillAmount = Mathf.Clamp01(Health.Health / PlayerHealth.MaxHealth);
            _hpFill.color = UiKit.HealthTint(_hpFill.fillAmount);

            float bleed = Health.TotalBleed();
            if (Health.Blood >= 99.5f && bleed <= 0.02f)
            {
                UiKit.SetText(_bloodLine, "血容量 充足");
                _bloodLine.color = UiKit.TextDim;
            }
            else
            {
                string s = "血容量 " + Mathf.CeilToInt(Health.Blood) + "%";
                if (bleed > 0.02f) s += "  ·  失血 " + bleed.ToString("F1") + "/s";
                if (Health.Blood < 40f) s += "  ·  休克边缘";
                UiKit.SetText(_bloodLine, s);
                _bloodLine.color = Health.Blood < 40f ? UiKit.Danger : UiKit.Accent;
            }

            _infFill.fillAmount = Mathf.Clamp01(Health.Infection / 100f);

            var bits = new List<string>();
            if (Health.Infection > 0f) bits.Add("感染 " + Mathf.CeilToInt(Health.Infection) + "%");
            if (Health.Pain > 20f) bits.Add("疼痛 " + Mathf.CeilToInt(Health.Pain));
            if (Health.Hunger > 40f) bits.Add("饥饿 " + Mathf.CeilToInt(Health.Hunger));
            if (Health.Thirst > 40f) bits.Add("口渴 " + Mathf.CeilToInt(Health.Thirst));
            UiKit.SetText(_infLine, string.Join("   ", bits));

            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                float f = Health.PartFraction(r.Part);
                r.Fill.fillAmount = f;
                r.Fill.color = RatioColor(f);
                UiKit.SetText(r.Hp, Mathf.CeilToInt(Mathf.Max(Health.PartHp[r.Part], 0f)) + " / "
                                    + Mathf.CeilToInt(PlayerHealth.PartMax[r.Part]));
                UiKit.SetText(r.Status, Health.PartStatus(r.Part));

                if (Health.PartBleed[r.Part] > 0.02f) r.Status.color = UiKit.Danger;
                else if (Health.PartFracture[r.Part]) r.Status.color = UiKit.Accent;
                else if (Health.PartBandaged[r.Part]) r.Status.color = UiKit.Good;
                else r.Status.color = UiKit.TextDim;
            }

            if (Health.IsDead) UiKit.SetText(_hint, "你已经死了。");
            else if (Pack == null || BandageIds().Count == 0)
                UiKit.SetText(_hint, "背包里没有包扎用品 —— 砸开木箱、油桶和医疗箱找碎布条和纱布。");
            else
                UiKit.SetText(_hint, "点部位 → 选择要用的包扎用品（碎布条只能压住，纱布/绷带才止得住）。");
        }

        static Color RatioColor(float f)
        {
            if (f < 0.35f) return UiKit.Danger;
            if (f < 0.7f) return UiKit.Accent;
            return UiKit.Good;
        }

        // =========================================================== 部位菜单
        readonly List<string> _cand = new List<string>();

        List<string> BandageIds()
        {
            _cand.Clear();
            if (Pack == null) return _cand;
            for (int i = 0; i < Pack.Bag.Items.Count; i++)
            {
                string id = Pack.Bag.Items[i].Id;
                if (ItemDb.BandageOf(id) <= 0) continue;
                if (_cand.Contains(id)) continue;
                _cand.Add(id);
            }
            return _cand;
        }

        void OpenPartMenu(int part)
        {
            if (Health == null) return;

            var labels = new List<string>();
            var actions = new List<System.Action>();

            var cand = BandageIds();
            bool needBandage = Health.PartBleed[part] > 0.02f;

            if (needBandage && cand.Count > 0)
            {
                for (int i = 0; i < cand.Count; i++)
                {
                    string id = cand[i];
                    int power = ItemDb.BandageOf(id);
                    string tag = power == 1 ? "勉强止血" : (power == 2 ? "彻底止血" : "止血 + 抗感染");
                    labels.Add(ItemDb.NameOf(id) + " ×" + Pack.Bag.CountOf(id) + "   （" + tag + "）");
                    actions.Add(() =>
                    {
                        if (Pack == null || !Pack.Bag.Remove(id, 1)) return;
                        if (Health.BandageWith(part, id)) Pack.ApplyEquipment();
                    });
                }
            }
            else if (needBandage)
            {
                labels.Add("没有可用的包扎用品");
                actions.Add(null);
            }
            else
            {
                labels.Add("这个部位没有出血");
                actions.Add(null);
            }

            if (Health.PartFracture[part])
            {
                bool hasPlank = Pack != null && Pack.Bag.CountOf("plank") > 0;
                labels.Add(hasPlank ? "木板固定 ×" + Pack.Bag.CountOf("plank") : "木板固定（缺木板）");
                actions.Add(hasPlank ? new System.Action(() =>
                {
                    if (Pack.Bag.Remove("plank", 1)) Health.Splint(part);
                }) : null);
            }

            PopupList.Show(_canvas, Input.mousePosition,
                           PlayerHealth.PartName[part] + " · " + Health.PartStatus(part),
                           labels, i =>
                           {
                               if (i < 0 || i >= actions.Count) return;
                               actions[i]?.Invoke();
                               Refresh();
                           });
        }
    }
}
