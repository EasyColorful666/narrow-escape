using NarrowEscape.Core;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 主菜单界面层（Assets/Scenes/MainMenu.unity）。
    ///
    /// 和原 Godot 版 main_menu.gd 对齐：**背景是实时生成的真实场景**（黄昏的村口 +
    /// 缓慢摆动的镜头，见 MenuBoot），这里只盖一层左侧黑→透明的渐变让字读得清，
    /// 不再整屏压黑。整屏黑幕那版看着像"一张黑底菜单"，完全没有原来旋转场景的味道。
    ///
    /// 独立场景带来的好处：
    ///   · 场景里根本没有 PauseMenu / Player，Esc 不可能弹出暂停菜单；
    ///   · 也没有 TouchLook，光标不会被锁；
    ///   · 按"开始"是真正的场景切换，世界状态干净（不会带着上一局残留）。
    /// </summary>
    public sealed class MainMenu : MonoBehaviour
    {
        public DayNight Env;

        Canvas _canvas;
        SettingsPanel _settings;
        Button _continue;
        Text _hint;
        Texture2D _shadeTex;
        GameObject _saveBody;
        Text _saveClock, _saveStats, _saveAt;
        Button _classBtn;
        Text _classDesc;

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Menu", 190);
            _canvas.transform.SetParent(transform, false);
            _settings = gameObject.AddComponent<SettingsPanel>();
            Build();
        }

        void OnDestroy()
        {
            if (_shadeTex != null) Destroy(_shadeTex);
        }

        // ---------------------------------------------------------- 左侧渐变
        Texture2D MakeLeftShade()
        {
            const int W = 256;
            var tex = new Texture2D(W, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "MenuLeftShade",
            };
            var px = new Color32[W];
            for (int x = 0; x < W; x++)
            {
                float t = x / (float)(W - 1);
                // 0.90 → 0，中段留一点余晖（和 Godot 版的 GradientTexture2D 同曲线）
                float a = Mathf.Lerp(0.90f, 0f, Mathf.SmoothStep(0f, 1f, t));
                a = Mathf.Max(a, 0.66f * Mathf.Clamp01(1f - t / 0.42f));
                px[x] = new Color32(5, 6, 5, (byte)(Mathf.Clamp01(a) * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        void Build()
        {
            var root = UiKit.Stretch(_canvas.transform, "Menu", 0f);
            var rootRt = (RectTransform)root;

            // 左侧压暗：只占屏幕左边 560px（按 1080p 设计分辨率），右边全是实景
            _shadeTex = MakeLeftShade();
            var shadeRt = UiKit.Rect(root, "Shade", new Vector2(0f, 0f), new Vector2(0f, 1f),
                                     new Vector2(0f, 0.5f), Vector2.zero, new Vector2(620f, 0f));
            shadeRt.anchoredPosition = Vector2.zero;
            shadeRt.offsetMin = Vector2.zero;
            shadeRt.offsetMax = new Vector2(620f, 0f);
            var shade = shadeRt.gameObject.AddComponent<RawImage>();
            shade.texture = _shadeTex;
            shade.color = Color.white;
            shade.raycastTarget = false;

            // ---------------------------------------------------- 标题
            var title = UiKit.Label(root, "Title", "N A R R O W   E S C A P E", 36, UiKit.Text, TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(86f, -92f);
            title.rectTransform.sizeDelta = new Vector2(760f, 46f);

            var sub = UiKit.Label(root, "Sub", "窄境逃生  ·  搜刮、制造、建造，活过今晚", 14,
                                  new Color(0.80f, 0.76f, 0.64f), TextAnchor.MiddleLeft);
            sub.rectTransform.anchorMin = new Vector2(0f, 1f);
            sub.rectTransform.anchorMax = new Vector2(0f, 1f);
            sub.rectTransform.pivot = new Vector2(0f, 1f);
            sub.rectTransform.anchoredPosition = new Vector2(88f, -146f);
            sub.rectTransform.sizeDelta = new Vector2(760f, 22f);

            // ---------------------------------------------------- 按钮列
            string[] labels = { "继续游戏", "新游戏", "联机合作", "设置", "退出游戏" };
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                var btn = UiKit.TextButton(root, labels[i], 300f, 48f, () => OnPick(idx), 20);
                var rt = (RectTransform)btn.transform;
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(86f, -196f - i * 56f);
                rt.sizeDelta = new Vector2(300f, 48f);
                var lab = btn.GetComponentInChildren<Text>();
                if (lab != null) lab.alignment = TextAnchor.MiddleLeft;
                if (i == 0) _continue = btn;
            }

            // ---------------------------------------------------- 职业选择（新游戏/联机生效）
            var classPanel = UiKit.Rect(root, "ClassPanel", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                        new Vector2(0f, 1f), new Vector2(420f, -196f), new Vector2(360f, 152f));
            var classBg = classPanel.gameObject.AddComponent<Image>();
            classBg.sprite = UiKit.RoundSprite;
            classBg.type = Image.Type.Sliced;
            classBg.color = new Color(0.05f, 0.055f, 0.06f, 0.72f);

            var ct = UiKit.Label(classPanel, "CTitle", "职 业 · 新游戏 / 联机生效", 12, UiKit.Accent, TextAnchor.UpperLeft);
            ct.rectTransform.anchorMin = ct.rectTransform.anchorMax = new Vector2(0f, 1f);
            ct.rectTransform.pivot = new Vector2(0f, 1f);
            ct.rectTransform.anchoredPosition = new Vector2(14f, -10f);
            ct.rectTransform.sizeDelta = new Vector2(330f, 18f);

            var cyc = UiKit.TextButton(classPanel, "职业：医生  ▸", 330f, 40f, () =>
            {
                PlayerClass.Selected = PlayerClass.Next(PlayerClass.Selected);
                RefreshClass();
            }, 17);
            var cycRt = (RectTransform)cyc.transform;
            cycRt.anchorMin = cycRt.anchorMax = new Vector2(0f, 1f);
            cycRt.pivot = new Vector2(0f, 1f);
            cycRt.anchoredPosition = new Vector2(14f, -34f);
            _classBtn = cyc;

            _classDesc = UiKit.Label(classPanel, "CDesc", "", 12, UiKit.TextDim, TextAnchor.UpperLeft);
            _classDesc.rectTransform.anchorMin = _classDesc.rectTransform.anchorMax = new Vector2(0f, 1f);
            _classDesc.rectTransform.pivot = new Vector2(0f, 1f);
            _classDesc.rectTransform.anchoredPosition = new Vector2(14f, -82f);
            _classDesc.rectTransform.sizeDelta = new Vector2(332f, 62f);
            _classDesc.horizontalOverflow = HorizontalWrapMode.Wrap;
            _classDesc.verticalOverflow = VerticalWrapMode.Truncate;
            RefreshClass();

            _hint = UiKit.Label(root, "Hint", "F4 切换第一人称  ·  Esc 暂停  ·  C 制作  ·  Q 喊叫  ·  F7 联机面板", 12,
                                new Color(0.64f, 0.62f, 0.54f), TextAnchor.UpperLeft);
            _hint.rectTransform.anchorMin = new Vector2(0f, 1f);
            _hint.rectTransform.anchorMax = new Vector2(0f, 1f);
            _hint.rectTransform.pivot = new Vector2(0f, 1f);
            _hint.rectTransform.anchoredPosition = new Vector2(88f, -196f - labels.Length * 56f - 10f);
            _hint.rectTransform.sizeDelta = new Vector2(760f, 40f);
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;

            // ---------------------------------------------------- 右下：存档摘要
            var cardRt = UiKit.Rect(root, "SaveCard", new Vector2(1f, 0f), new Vector2(1f, 0f),
                                    new Vector2(1f, 0f), new Vector2(-52f, 52f), new Vector2(340f, 188f));
            var cardBg = cardRt.gameObject.AddComponent<Image>();
            cardBg.color = new Color(0.045f, 0.050f, 0.046f, 0.90f);
            _saveBody = cardRt.gameObject;

            // 卡片标题单独建一份不参与刷新，数据行放 _saveBody 下由 RefreshSave 重建
            var cardTitle = UiKit.Label(cardRt, "CardTitle", "上 次 存 档", 13,
                                        new Color(0.82f, 0.62f, 0.36f), TextAnchor.UpperLeft);
            cardTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            cardTitle.rectTransform.anchorMax = new Vector2(0f, 1f);
            cardTitle.rectTransform.pivot = new Vector2(0f, 1f);
            cardTitle.rectTransform.anchoredPosition = new Vector2(16f, -12f);
            cardTitle.rectTransform.sizeDelta = new Vector2(300f, 20f);
            cardTitle.raycastTarget = false;

            var data = UiKit.Rect(cardRt, "SaveData", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                                  Vector2.zero, Vector2.zero);
            data.offsetMin = new Vector2(16f, 12f);
            data.offsetMax = new Vector2(-16f, -38f);
            _saveBody = data.gameObject;

            // ---------------------------------------------------- 左下：版本
            var ver = UiKit.Label(root, "Ver", "v1.0  ·  Unity 移植版", 11,
                                  new Color(0.58f, 0.57f, 0.50f), TextAnchor.LowerLeft);
            ver.rectTransform.anchorMin = new Vector2(0f, 0f);
            ver.rectTransform.anchorMax = new Vector2(0f, 0f);
            ver.rectTransform.pivot = new Vector2(0f, 0f);
            ver.rectTransform.anchoredPosition = new Vector2(88f, 24f);
            ver.rectTransform.sizeDelta = new Vector2(320f, 20f);

            RefreshSave();
        }

        // ---------------------------------------------------------- 存档摘要
        public void RefreshSave()
        {
            if (_saveBody == null) return;
            for (int i = _saveBody.transform.childCount - 1; i >= 0; i--)
                Destroy(_saveBody.transform.GetChild(i).gameObject);

            var d = GameState.Peek();
            if (_continue != null) _continue.interactable = d != null;

            if (d == null)
            {
                Line("还没有存档。", 15, UiKit.Text, -4f);
                Line("点「新游戏」开始第一晚。", 12, UiKit.TextDim, -30f);
                return;
            }

            Line(string.IsNullOrEmpty(d.clock) ? "存档" : d.clock, 19, UiKit.Text, -4f);
            Line($"生命 {Mathf.CeilToInt(d.player.hp)}  /  血迹 {Mathf.CeilToInt(d.player.blood)}", 12, UiKit.TextDim, -36f);
            Line($"背包条目 {d.player.inventory?.Length ?? 0} 项", 12, UiKit.TextDim, -56f);
            Line(string.IsNullOrEmpty(d.savedAt) ? "" : "存于 " + d.savedAt, 10, UiKit.TextDim, -80f);
        }

        void RefreshClass()
        {
            if (_classBtn != null)
            {
                var lab = _classBtn.GetComponentInChildren<Text>();
                if (lab != null) lab.text = "职业：" + PlayerClass.NameOf(PlayerClass.Selected) + "  ▸";
            }
            if (_classDesc != null) _classDesc.text = PlayerClass.DescOf(PlayerClass.Selected);
        }

        void Line(string text, int size, Color c, float y)
        {
            var t = UiKit.Label(_saveBody.transform, "L", text, size, c, TextAnchor.UpperLeft);
            t.raycastTarget = false;
            t.rectTransform.anchorMin = new Vector2(0f, 1f);
            t.rectTransform.anchorMax = new Vector2(0f, 1f);
            t.rectTransform.pivot = new Vector2(0f, 1f);
            t.rectTransform.anchoredPosition = new Vector2(0f, y);
            t.rectTransform.sizeDelta = new Vector2(300f, 22f);
        }

        // ---------------------------------------------------------- 动作
        void OnPick(int idx)
        {
            switch (idx)
            {
                case 0:
                {
                    if (!GameState.Exists) return;
                    GameState.PendingLoad = true;
                    Net.NetManager.PendingStart = false;
                    SceneManager.LoadScene("Main");
                    break;
                }
                case 1:
                    GameState.PendingLoad = false;
                    Net.NetManager.PendingStart = false;
                    SceneManager.LoadScene("Main");
                    break;
                case 2:
                {
                    // 联机合作：进游戏场景后由 Bootstrap 拉起 NetManager（编辑器/本地默认走 127.0.0.1:7350 Mock）
                    GameState.PendingLoad = false;
                    Net.NetManager.PendingStart = true;
                    SceneManager.LoadScene("Main");
                    break;
                }
                case 3:
                    if (_settings != null) _settings.Open();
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
    }
}
