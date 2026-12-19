using System;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 「拆分数量」小输入框（原 Godot 版 amount_dialog.gd 的移植）。
    ///
    /// 从背包右键菜单点「拆分数量…」时弹出来：输入框 + 滑块 + 三个快捷档（1 / 一半 / 全部）。
    /// 只负责"问一个数字"，不知道物品、不知道背包 —— 调用方拿到确认的 n 自己搬。
    /// 悬在背包之上，打开时压一层 UiFocus，避免点输入框顺手开枪。
    /// </summary>
    public sealed class AmountDialog : MonoBehaviour
    {
        public static AmountDialog Instance { get; private set; }

        Canvas _canvas;
        GameObject _root;
        Text _hint;
        InputField _edit;
        Slider _slider;
        Text _unit;

        int _max = 1;
        int _value = 1;
        bool _syncing;
        Action<int> _onOk;
        Action _onCancel;

        public bool IsOpen => _root != null && _root.activeSelf;
        public int ValueNow => _value;
        public int MaxNow => _max;

        /// <summary>取一个现成的对话框；场景里还没有就新建（挂在 UI 对象下更整洁，但独立也能跑）。</summary>
        public static AmountDialog Ensure(Transform parent = null)
        {
            if (Instance != null) return Instance;
            var go = new GameObject("AmountDialog");
            if (parent != null) go.transform.SetParent(parent, false);
            var d = go.AddComponent<AmountDialog>();   // Awake 里 Build
            return d;
        }

        void Awake()
        {
            Instance = this;
            Build();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // =========================================================== 构建
        void Build()
        {
            _canvas = UiKit.Canvas("UI_AmountDialog", 230);
            _canvas.transform.SetParent(transform, false);
            var root = UiKit.Stretch(_canvas.transform, "Root", 0f);
            _root = root.gameObject;

            var dim = root.gameObject.AddComponent<Image>();
            dim.color = new Color(0.01f, 0.015f, 0.01f, 0.60f);
            dim.raycastTarget = true;
            var dimBtn = root.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(Cancel);

            var win = UiKit.Panel(root, "Win", new Vector2(380f, 300f));
            win.anchorMin = win.anchorMax = new Vector2(0.5f, 0.5f);
            win.pivot = new Vector2(0.5f, 0.5f);
            win.anchoredPosition = Vector2.zero;

            var title = UiKit.Label(win, "Title", "拆分数量", 20, UiKit.Text);
            Place(title.rectTransform, 22f, 14f, 240f, 28f);

            _hint = UiKit.Label(win, "Hint", "", 12, UiKit.TextDim);
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(_hint.rectTransform, 22f, 48f, 336f, 36f);

            // ---------------- 输入框 + 滑块
            var row = UiKit.Rect(win, "Row", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                 new Vector2(0f, 1f), new Vector2(22f, -92f), new Vector2(336f, 40f));

            var editBg = UiKit.Round(row, "EditBg", new Color(1f, 1f, 1f, 0.09f));
            var editRt = editBg.rectTransform;
            editRt.anchorMin = editRt.anchorMax = new Vector2(0f, 0.5f);
            editRt.pivot = new Vector2(0f, 0.5f);
            editRt.anchoredPosition = new Vector2(0f, 0f);
            editRt.sizeDelta = new Vector2(104f, 38f);
            editBg.raycastTarget = true;

            var textRt = UiKit.Rect(editRt, "Text", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                                    Vector2.zero, Vector2.zero);
            textRt.offsetMin = new Vector2(6f, 0f);
            textRt.offsetMax = new Vector2(-6f, 0f);
            var text = textRt.gameObject.AddComponent<Text>();
            text.font = UiKit.Font;
            text.fontSize = 22;
            text.color = UiKit.Text;
            text.alignment = TextAnchor.MiddleCenter;
            text.supportRichText = false;
            text.raycastTarget = false;

            var phRt = UiKit.Rect(editRt, "Placeholder", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                                  Vector2.zero, Vector2.zero);
            phRt.offsetMin = new Vector2(6f, 0f);
            phRt.offsetMax = new Vector2(-6f, 0f);
            var ph = phRt.gameObject.AddComponent<Text>();
            ph.font = UiKit.Font;
            ph.fontSize = 22;
            ph.color = new Color(1f, 1f, 1f, 0.28f);
            ph.alignment = TextAnchor.MiddleCenter;
            ph.text = "1";
            ph.raycastTarget = false;

            _edit = editBg.gameObject.AddComponent<InputField>();
            _edit.targetGraphic = editBg;
            _edit.textComponent = text;
            _edit.placeholder = ph;
            _edit.contentType = InputField.ContentType.IntegerNumber;
            _edit.characterLimit = 4;
            _edit.caretColor = UiKit.Accent;
            _edit.selectionColor = new Color(0.86f, 0.62f, 0.24f, 0.35f);
            _edit.onValueChanged.AddListener(OnEditChanged);

            _unit = UiKit.Label(row, "Unit", "个", 13, UiKit.TextDim, TextAnchor.MiddleCenter);
            var urt = _unit.rectTransform;
            urt.anchorMin = urt.anchorMax = new Vector2(0f, 0.5f);
            urt.pivot = new Vector2(0f, 0.5f);
            urt.anchoredPosition = new Vector2(112f, 0f);
            urt.sizeDelta = new Vector2(20f, 24f);

            BuildSlider(row);

            // ---------------- 快捷档
            var quick = UiKit.Rect(win, "Quick", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                   new Vector2(0f, 1f), new Vector2(22f, -150f), new Vector2(336f, 36f));
            string[] qs = { "1", "一半", "全部" };
            for (int i = 0; i < qs.Length; i++)
            {
                int mode = i;
                var b = UiKit.TextButton(quick, qs[i], 102f, 34f, () => OnQuick(mode), 13);
                var brt = (RectTransform)b.transform;
                brt.anchorMin = brt.anchorMax = new Vector2(0f, 0.5f);
                brt.pivot = new Vector2(0f, 0.5f);
                brt.anchoredPosition = new Vector2(i * 110f, 0f);
                brt.sizeDelta = new Vector2(102f, 34f);
            }

            var line = UiKit.HLine(win, -198f);
            line.rectTransform.anchorMin = line.rectTransform.anchorMax = new Vector2(0f, 1f);
            line.rectTransform.pivot = new Vector2(0f, 1f);
            line.rectTransform.anchoredPosition = new Vector2(22f, -202f);
            line.rectTransform.sizeDelta = new Vector2(336f, 1f);

            // ---------------- 按钮
            var cancel = UiKit.TextButton(win, "取消", 92f, 36f, Cancel, 14);
            var crt = (RectTransform)cancel.transform;
            crt.anchorMin = crt.anchorMax = new Vector2(1f, 0f);
            crt.pivot = new Vector2(1f, 0f);
            crt.anchoredPosition = new Vector2(-124f, 18f);
            crt.sizeDelta = new Vector2(92f, 36f);

            var ok = UiKit.TextButton(win, "确 定", 92f, 36f, Confirm, 14);
            var ort = (RectTransform)ok.transform;
            ort.anchorMin = ort.anchorMax = new Vector2(1f, 0f);
            ort.pivot = new Vector2(1f, 0f);
            ort.anchoredPosition = new Vector2(-22f, 18f);
            ort.sizeDelta = new Vector2(92f, 36f);

            _root.SetActive(false);
        }

        void BuildSlider(RectTransform row)
        {
            var rt = UiKit.Rect(row, "Slider", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                                new Vector2(0f, 0.5f), new Vector2(142f, 0f), new Vector2(194f, 26f));
            var slider = rt.gameObject.AddComponent<Slider>();

            var bgRt = UiKit.Rect(rt, "Background", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
                                  new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 6f));
            bgRt.offsetMin = new Vector2(0f, bgRt.offsetMin.y);
            bgRt.offsetMax = new Vector2(0f, bgRt.offsetMax.y);
            var bgImg = bgRt.gameObject.AddComponent<Image>();
            bgImg.color = new Color(1f, 1f, 1f, 0.10f);
            bgImg.raycastTarget = false;

            var fillArea = UiKit.Rect(rt, "Fill Area", new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
                                      new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-20f, 8f));
            var fillRt = UiKit.Rect(fillArea, "Fill", new Vector2(0f, 0f), new Vector2(0f, 1f),
                                    new Vector2(0f, 0.5f), Vector2.zero, new Vector2(0f, 0f));
            var fillImg = fillRt.gameObject.AddComponent<Image>();
            fillImg.color = UiKit.Accent;
            fillImg.raycastTarget = false;

            var handleArea = UiKit.Rect(rt, "Handle Slide Area", Vector2.zero, Vector2.one,
                                        new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-20f, 0f));
            var handleRt = UiKit.Rect(handleArea, "Handle", new Vector2(0f, 0f), new Vector2(0f, 1f),
                                      new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(20f, 0f));
            var handleImg = handleRt.gameObject.AddComponent<Image>();
            handleImg.sprite = UiKit.RoundSprite;
            handleImg.type = Image.Type.Sliced;
            handleImg.color = new Color(0.90f, 0.88f, 0.82f, 1f);

            slider.fillRect = fillRt;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 1f;
            slider.maxValue = 1f;
            slider.wholeNumbers = true;
            slider.onValueChanged.AddListener(OnSliderChanged);
            _slider = slider;
        }

        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -Mathf.Abs(y));
            rt.sizeDelta = new Vector2(w, h);
        }

        // =========================================================== 对外
        public void Ask(string itemId, int maxN, Action<int> onOk, Action onCancel = null)
        {
            string name = NarrowEscape.Items.ItemDb.NameOf(itemId);
            AskNamed(name, maxN, onOk, onCancel);
        }

        public void AskNamed(string itemName, int maxN, Action<int> onOk, Action onCancel = null)
        {
            _max = Mathf.Max(maxN, 1);
            _value = Mathf.Max(_max / 2, 1);
            _onOk = onOk;
            _onCancel = onCancel;

            _hint.text = $"{itemName}   一共 ×{_max}，这一份拿几个？";
            _slider.minValue = 1f;
            _slider.maxValue = Mathf.Max(_max - 1, 1);
            _slider.wholeNumbers = true;

            _syncing = true;
            _slider.value = _value;
            _edit.text = _value.ToString();
            _edit.caretPosition = _edit.text.Length;
            _syncing = false;

            _root.SetActive(true);
            _root.transform.SetAsLastSibling();
            UiFocus.Push();
            if (_edit != null) _edit.ActivateInputField();
        }

        public void Close()
        {
            if (_root == null) return;
            if (_root.activeSelf) UiFocus.Pop();
            _root.SetActive(false);
            _onOk = null;
            _onCancel = null;
        }

        // =========================================================== 输入同步
        void OnEditChanged(string text)
        {
            if (_syncing) return;
            string digits = "";
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch >= '0' && ch <= '9') digits += ch;
            }
            if (digits != text)
            {
                _syncing = true;
                _edit.text = digits;
                _syncing = false;
            }
            if (digits.Length == 0) return;
            int parsed;
            if (!int.TryParse(digits, out parsed)) parsed = 1;
            _value = Mathf.Clamp(parsed, 1, Mathf.Max(_max - 1, 1));
            _syncing = true;
            _slider.value = _value;
            _syncing = false;
        }

        void OnSliderChanged(float v)
        {
            if (_syncing) return;
            _value = Mathf.Clamp(Mathf.RoundToInt(v), 1, Mathf.Max(_max - 1, 1));
            _syncing = true;
            _edit.text = _value.ToString();
            _syncing = false;
        }

        void OnQuick(int mode)
        {
            switch (mode)
            {
                case 0: _value = 1; break;
                case 1: _value = Mathf.Max(_max / 2, 1); break;
                default: _value = Mathf.Max(_max - 1, 1); break;   // 全部 = 全拆走，原格留 1 个
            }
            _syncing = true;
            _edit.text = _value.ToString();
            _slider.value = _value;
            _syncing = false;
        }

        void Confirm()
        {
            int n = Mathf.Clamp(_value, 1, Mathf.Max(_max - 1, 1));
            var cb = _onOk;
            Close();
            cb?.Invoke(n);
        }

        void Cancel()
        {
            var cb = _onCancel;
            Close();
            cb?.Invoke();
        }

        void Update()
        {
            if (!IsOpen) return;
            if (Input.GetKeyDown(KeyCode.Escape)) Cancel();
            else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Confirm();
        }
    }
}
