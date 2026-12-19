using NarrowEscape.Core;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 暂停菜单（原 Godot 版 pause_menu.gd 的移植）。
    ///
    /// Esc 打开，时间冻结（Time.timeScale = 0）。菜单只做四件事：
    /// 继续、存档、读档、重开 —— 原版那套设置项（音量/灵敏度/画质）后面单独一页，
    /// 这里先保证"能停下来喘口气、能存能退"。
    /// </summary>
    public sealed class PauseMenu : MonoBehaviour
    {
        public GameObject Player;
        public DayNight Env;
        public BackpackUi Backpack;
        public LootWindow Loot;
        public HealthWindow Injuries;
        public MapView Map;
        public SettingsPanel Settings;

        Canvas _canvas;
        GameObject _panel;
        Text _info;
        bool _open;

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Pause", 150);
            _canvas.transform.SetParent(transform, false);
            Build();
            _panel.SetActive(false);
        }

        void Build()
        {
            var root = _canvas.transform;
            var dim = UiKit.Rect(root, "Dim", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                                 Vector2.zero, Vector2.zero);
            dim.offsetMin = Vector2.zero;
            dim.offsetMax = Vector2.zero;
            var dimImg = dim.gameObject.AddComponent<Image>();
            dimImg.color = new Color(0.02f, 0.02f, 0.025f, 0.72f);

            var panel = UiKit.Rect(dim, "Panel", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                                   new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(420f, 540f));
            _panel = dim.gameObject;
            var bg = panel.gameObject.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.055f, 0.06f, 0.97f);

            var title = UiKit.Label(panel, "Title", "暂停", 30, UiKit.Text, TextAnchor.UpperCenter);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(0f, -26f);
            title.rectTransform.sizeDelta = new Vector2(0f, 40f);

            string[] labels = { "继续", "存档", "读档", "设置", "主菜单", "重开", "退出到桌面" };
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                var btn = MakeButton(panel, labels[i], -92f - i * 54f);
                btn.onClick.AddListener(() => OnButton(idx));
            }

            _info = UiKit.Label(panel, "Info", "", 13, UiKit.TextDim, TextAnchor.LowerCenter);
            _info.rectTransform.anchorMin = new Vector2(0f, 0f);
            _info.rectTransform.anchorMax = new Vector2(1f, 0f);
            _info.rectTransform.pivot = new Vector2(0.5f, 0f);
            _info.rectTransform.anchoredPosition = new Vector2(0f, 12f);
            _info.rectTransform.sizeDelta = new Vector2(-24f, 48f);
        }

        Button MakeButton(RectTransform parent, string text, float y)
        {
            var rt = UiKit.Rect(parent, "Btn_" + text, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                                new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(300f, 46f));
            var img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0.06f);

            var btn = rt.gameObject.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 1f);
            colors.highlightedColor = new Color(1.25f, 1.2f, 1.1f, 1f);
            colors.pressedColor = new Color(0.8f, 0.78f, 0.7f, 1f);
            btn.colors = colors;

            var label = UiKit.Label(rt, "Text", text, 19, UiKit.Text, TextAnchor.MiddleCenter);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = Vector2.zero;
            label.rectTransform.offsetMax = Vector2.zero;
            return btn;
        }

        void OnButton(int idx)
        {
            switch (idx)
            {
                case 0: Close(); break;
                case 1:
                    _info.text = GameState.Save(Player, Env) ? "已存档" : "存档失败";
                    break;
                case 2:
                    _info.text = GameState.LoadInto(Player, Env, out var sum) ? "已读档 · " + sum : "没有可用的存档";
                    break;
                case 3:
                    if (Settings != null) Settings.Open();
                    break;
                case 4:
                    ToMainMenu();
                    break;
                case 5:
                    Time.timeScale = 1f;
                    UiFocus.Pop();
                    if (Net.NetManager.Instance != null) Net.NetManager.Instance.Leave();
                    SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                    break;
                default:
                    Time.timeScale = 1f;
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                    break;
            }
        }

        /// <summary>
        /// 回主菜单：主菜单是独立场景（Assets/Scenes/MainMenu.unity），直接切过去。
        /// 切场景前把时间/输入锁都复位，否则新场景一进来 UiFocus 残留会挡输入。
        /// </summary>
        void ToMainMenu()
        {
            _open = false;
            _panel.SetActive(false);
            Time.timeScale = 1f;
            UiFocus.ResetAll();
            if (Net.NetManager.Instance != null) Net.NetManager.Instance.Leave();
            Music.EnterMenu();
            SceneManager.LoadScene("MainMenu");
        }

        public bool IsOpen => _open;

        public void Open()
        {
            if (_open) return;
            if (Backpack != null && Backpack.IsOpen) Backpack.Close();
            _open = true;
            _panel.SetActive(true);
            UiFocus.Push();
            Time.timeScale = 0f;
            _info.text = GameState.Exists ? "上次存档：" + System.IO.File.GetLastWriteTime(GameState.Path).ToString("MM-dd HH:mm") : "还没有存档";
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            _panel.SetActive(false);
            UiFocus.Pop();
            Time.timeScale = 1f;
        }

        void Update()
        {
            // 触屏按键布局编辑期间：Esc 归 TouchUi 的「完成」，别再弹出暂停菜单盖上去
            if (TouchUi.Instance != null && TouchUi.Instance.Editing) return;
            if (Settings != null && Settings.IsOpen) return;   // 设置页自己处理 Esc

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (_open) { Close(); return; }
                // Esc 先从背包/搜刮/伤情退出来，第二次才弹暂停（几个面板都监听会一帧关一帧开）
                if (Backpack != null && Backpack.IsOpen) { Backpack.Close(); return; }
                if (Loot != null && Loot.IsOpen) { Loot.Close(); return; }
                if (Injuries != null && Injuries.IsOpen) { Injuries.Close(); return; }
                if (Map != null && Map.IsOpen) { Map.Close(); return; }
                Open();
            }
        }
    }
}
