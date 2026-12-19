using NarrowEscape.Core;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 设置页（原 Godot 版 settings_panel.gd 的移植）。
    ///
    /// 主菜单和暂停菜单共用同一份 —— 值都落在 GameSettings 里，改完立刻 ApplyAll()，
    /// 天色/视野/阴影像素灯当场就能看到变化。
    ///
    /// 控件用「- 值 +」而不是滑条：uGUI 的滑条要自己算 CanvasScaler 下的拖拽，
    /// 而这里的每一项本来就是"点几档就够"的量（灵敏度 0.3~2.5，视野 62~98）。
    /// </summary>
    public sealed class SettingsPanel : MonoBehaviour
    {
        public System.Action OnClose;

        Canvas _canvas;
        GameObject _panel;
        RectTransform _rows;
        Text _note;
        GameObject _layoutRow;
        bool _open;

        sealed class Row
        {
            public string Label;
            public System.Func<string> Get;
            public System.Action<int> Step;
            public Text Value;
        }

        readonly System.Collections.Generic.List<Row> _list = new System.Collections.Generic.List<Row>();

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Settings", 220);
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

            var win = UiKit.Panel(dim.transform, "Win", new Vector2(760f, 720f));

            var title = UiKit.Label(win, "Title", "设 置", 22, UiKit.Text);
            Place(title.rectTransform, 28f, 18f, 240f, 30f);

            var sub = UiKit.Label(win, "Sub", "改完立刻生效，退出时自动保存", 11, UiKit.TextDim);
            Place(sub.rectTransform, 28f, 50f, 460f, 18f);

            var close = UiKit.TextButton(win, "×", 30f, 30f, Close, 15);
            var crt = (RectTransform)close.transform;
            crt.anchorMin = new Vector2(1f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(1f, 1f);
            crt.anchoredPosition = new Vector2(-18f, -18f);

            UiKit.HLine(win, -78f).rectTransform.sizeDelta = new Vector2(700f, 1f);
            ((RectTransform)win.GetChild(win.childCount - 1)).anchoredPosition = new Vector2(28f, -78f);

            _rows = UiKit.Rect(win, "Rows", new Vector2(0f, 1f), new Vector2(0f, 1f),
                               new Vector2(0f, 1f), new Vector2(28f, -96f), new Vector2(700f, 550f));

            Add("鼠标灵敏度", () => GameSettings.MouseMult.ToString("F2") + "×",
                d => { GameSettings.MouseMult = Mathf.Clamp(GameSettings.MouseMult + d * 0.1f, 0.3f, 2.5f); Apply(); });

            Add("视野 FOV", () => Mathf.RoundToInt(GameSettings.Fov) + "°",
                d => { GameSettings.Fov = Mathf.Clamp(GameSettings.Fov + d * 4f, 62f, 98f); Apply(); });

            Add("一天时长", () => Mathf.RoundToInt(GameSettings.DayMinutes) + " 分钟",
                d => { GameSettings.DayMinutes = Mathf.Clamp(GameSettings.DayMinutes + d * 2f, 4f, 60f); Apply(); });

            Add("画质", () => GameSettings.QualityName(),
                d => { GameSettings.Quality = Mathf.Clamp(GameSettings.Quality + d, 0, 2); Apply(); });

            Add("背景音乐", () => Mathf.RoundToInt(GameSettings.MusicVolume * 100f) + "%",
                d => { GameSettings.MusicVolume = Mathf.Clamp01(GameSettings.MusicVolume + d * 0.1f); Music.ApplyVolume(); Refresh(); });

            Add("音效", () => Mathf.RoundToInt(GameSettings.SfxVolume * 100f) + "%",
                d => { GameSettings.SfxVolume = Mathf.Clamp01(GameSettings.SfxVolume + d * 0.1f); Sfx.Volume = GameSettings.SfxVolume; Refresh(); });

            Add("触屏操作", () => GameSettings.TouchModeName(),
                d => { GameSettings.SetTouchMode((GameSettings.TouchUi + d + 3) % 3); Refresh(); });

            Add("全屏", () => GameSettings.Fullscreen ? "开" : "关",
                d => { GameSettings.Fullscreen = !GameSettings.Fullscreen; GameSettings.ApplyQuality(); Refresh(); });

            AddLayoutRow();

            _note = UiKit.Label(win, "Note", "", 11, UiKit.TextDim);
            Place(_note.rectTransform, 28f, 664f, 700f, 20f);
        }

        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -Mathf.Abs(y));
            rt.sizeDelta = new Vector2(w, h);
        }

        /// <summary>触屏按键布局入口（只在局内有 TouchUi 时显示）：收起菜单 → 暂停里拖按键。</summary>
        void AddLayoutRow()
        {
            const int index = 8;
            var bg = UiKit.Round(_rows, "RowLayout", new Color(1f, 1f, 1f, 0.035f));
            var rt = bg.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(0f, -index * 54f);
            rt.sizeDelta = new Vector2(700f, 46f);
            _layoutRow = rt.gameObject;

            var lab = UiKit.Label(rt, "L", "触屏按键布局", 15, UiKit.Text);
            Place(lab.rectTransform, 16f, 12f, 260f, 22f);

            var sub = UiKit.Label(rt, "S", "拖动按键与摇杆，改完自动保存", 12, UiKit.TextDim);
            Place(sub.rectTransform, 180f, 13f, 330f, 20f);

            var btn = UiKit.TextButton(rt, "编辑布局", 114f, 32f, OpenTouchLayoutEditor, 14);
            var brt = (RectTransform)btn.transform;
            brt.anchorMin = new Vector2(0f, 0.5f);
            brt.anchorMax = new Vector2(0f, 0.5f);
            brt.pivot = new Vector2(0f, 0.5f);
            brt.anchoredPosition = new Vector2(564f, 0f);
            brt.sizeDelta = new Vector2(114f, 32f);

            _layoutRow.SetActive(false);
        }

        void OpenTouchLayoutEditor()
        {
            if (TouchUi.Instance == null)
            {
                Hud.Toast("进入游戏后可调整触屏按键布局");
                return;
            }
            Close();   // 先收设置页
            var pause = FindObjectOfType<PauseMenu>();
            if (pause != null && pause.IsOpen) pause.Close();   // 再收暂停（TouchUi 会自己暂停）
            TouchUi.Instance.EnterEdit();
        }

        void Add(string label, System.Func<string> get, System.Action<int> step)
        {
            int index = _list.Count;
            float y = -index * 54f;

            var bg = UiKit.Round(_rows, "Row" + index, new Color(1f, 1f, 1f, 0.035f));
            var rt = bg.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(700f, 46f);

            var lab = UiKit.Label(rt, "L", label, 15, UiKit.Text);
            Place(lab.rectTransform, 16f, 12f, 260f, 22f);

            var val = UiKit.Label(rt, "V", get(), 15, UiKit.Accent, TextAnchor.MiddleCenter);
            Place(val.rectTransform, 400f, 12f, 160f, 22f);

            var minus = UiKit.TextButton(rt, "−", 34f, 30f, () => { step(-1); Refresh(); }, 16);
            var mrt = (RectTransform)minus.transform;
            mrt.anchorMin = new Vector2(0f, 0.5f);
            mrt.anchorMax = new Vector2(0f, 0.5f);
            mrt.pivot = new Vector2(0f, 0.5f);
            mrt.anchoredPosition = new Vector2(358f, 0f);

            var plus = UiKit.TextButton(rt, "+", 34f, 30f, () => { step(1); Refresh(); }, 16);
            var prt = (RectTransform)plus.transform;
            prt.anchorMin = new Vector2(0f, 0.5f);
            prt.anchorMax = new Vector2(0f, 0.5f);
            prt.pivot = new Vector2(0f, 0.5f);
            prt.anchoredPosition = new Vector2(568f, 0f);

            _list.Add(new Row { Label = label, Get = get, Step = step, Value = val });
        }

        void Apply()
        {
            var tp = FindObjectOfType<ThirdPersonCamera>();
            var cam = tp != null ? tp.GetComponent<Camera>() : Camera.main;
            var motor = FindObjectOfType<PlayerMotor>();
            GameSettings.ApplyAll(motor, cam, DayNight.Instance, tp);
            GameSettings.Save();
            Refresh();
        }

        void Refresh()
        {
            for (int i = 0; i < _list.Count; i++)
                UiKit.SetText(_list[i].Value, _list[i].Get());
            if (_layoutRow != null) _layoutRow.SetActive(TouchUi.Instance != null);
            if (_note != null)
                UiKit.SetText(_note, "存档目录：" + Application.persistentDataPath);
        }

        public bool IsOpen => _open;

        public void Open()
        {
            if (_open) return;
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
            GameSettings.Save();
            OnClose?.Invoke();
        }

        void Update()
        {
            if (_open && Input.GetKeyDown(KeyCode.Escape) && OnClose == null) Close();
        }
    }
}
