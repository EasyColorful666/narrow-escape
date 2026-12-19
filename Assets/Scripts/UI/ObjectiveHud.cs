using NarrowEscape.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 顶部目标条 + 交互提示 + 倒地横幅 + 撤离结算界面。
    /// 目标数据全从 EscapeObjective 现读，这里不存进度。
    /// </summary>
    public sealed class ObjectiveHud : MonoBehaviour
    {
        public EscapeObjective Goal;
        public PlayerHealth Health;

        Canvas _canvas;
        Text _title, _desc, _progress;
        RectTransform _cardRt;
        GameObject _card;
        Text _prompt;
        GameObject _downRoot;
        Text _downText;

        Canvas _resultCanvas;
        GameObject _result;
        Text _resultTitle, _resultStats;
        bool _resultShown;
        bool _built;

        public void Bind(EscapeObjective goal, PlayerHealth health)
        {
            Goal = goal;
            Health = health;
            EnsureUi();
            if (goal != null) goal.EscapedEvent += ShowVictory;
        }

        void OnDestroy()
        {
            if (Goal != null) Goal.EscapedEvent -= ShowVictory;
        }

        void EnsureUi()
        {
            if (_built) return;
            _built = true;

            _canvas = UiKit.Canvas("UI_Objective", 106);
            _canvas.transform.SetParent(transform, false);
            var ray = _canvas.GetComponent<GraphicRaycaster>();
            if (ray != null) Destroy(ray);      // 这个层只展示，不吃点击
            var root = _canvas.transform;

            // ---------------------------------------------------- 顶部目标卡
            _cardRt = UiKit.Rect(root, "GoalCard", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                                 new Vector2(0.5f, 1f), new Vector2(0f, -54f), new Vector2(680f, 86f));
            _card = _cardRt.gameObject;
            var bg = _card.AddComponent<Image>();
            bg.sprite = UiKit.RoundSprite;
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.045f, 0.050f, 0.055f, 0.72f);
            bg.raycastTarget = false;

            var stripe = UiKit.Image(_cardRt, "Stripe", UiKit.Accent);
            stripe.rectTransform.anchorMin = new Vector2(0f, 1f);
            stripe.rectTransform.anchorMax = new Vector2(0f, 1f);
            stripe.rectTransform.pivot = new Vector2(0f, 1f);
            stripe.rectTransform.anchoredPosition = new Vector2(0f, -4f);
            stripe.rectTransform.sizeDelta = new Vector2(3f, 78f);
            stripe.raycastTarget = false;

            _title = UiKit.Label(_cardRt, "Title", "", 15, UiKit.Accent, TextAnchor.UpperLeft);
            _title.rectTransform.anchorMin = _title.rectTransform.anchorMax = new Vector2(0f, 1f);
            _title.rectTransform.pivot = new Vector2(0f, 1f);
            _title.rectTransform.anchoredPosition = new Vector2(18f, -8f);
            _title.rectTransform.sizeDelta = new Vector2(620f, 20f);

            _desc = UiKit.Label(_cardRt, "Desc", "", 17, UiKit.Text, TextAnchor.UpperLeft);
            _desc.rectTransform.anchorMin = _desc.rectTransform.anchorMax = new Vector2(0f, 1f);
            _desc.rectTransform.pivot = new Vector2(0f, 1f);
            _desc.rectTransform.anchoredPosition = new Vector2(18f, -30f);
            _desc.rectTransform.sizeDelta = new Vector2(650f, 24f);

            _progress = UiKit.Label(_cardRt, "Progress", "", 13, UiKit.TextDim, TextAnchor.UpperLeft);
            _progress.rectTransform.anchorMin = _progress.rectTransform.anchorMax = new Vector2(0f, 1f);
            _progress.rectTransform.pivot = new Vector2(0f, 1f);
            _progress.rectTransform.anchoredPosition = new Vector2(18f, -58f);
            _progress.rectTransform.sizeDelta = new Vector2(650f, 20f);

            // ---------------------------------------------------- 中下方交互提示
            _prompt = UiKit.Label(root, "Prompt", "", 22, new Color(1f, 0.92f, 0.74f), TextAnchor.MiddleCenter);
            _prompt.rectTransform.anchorMin = _prompt.rectTransform.anchorMax = new Vector2(0.5f, 0.30f);
            _prompt.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _prompt.rectTransform.anchoredPosition = Vector2.zero;
            _prompt.rectTransform.sizeDelta = new Vector2(1000f, 30f);

            // ---------------------------------------------------- 倒地横幅
            _downRoot = UiKit.Rect(root, "Downed", new Vector2(0.5f, 0.70f), new Vector2(0.5f, 0.70f),
                                   new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820f, 92f)).gameObject;
            var dbg = _downRoot.AddComponent<Image>();
            dbg.sprite = UiKit.RoundSprite;
            dbg.type = Image.Type.Sliced;
            dbg.color = new Color(0.10f, 0.025f, 0.025f, 0.82f);
            dbg.raycastTarget = false;

            var dt = UiKit.Label(_downRoot.transform, "Title", "你 倒 下 了", 30, new Color(0.92f, 0.36f, 0.30f), TextAnchor.MiddleCenter);
            dt.rectTransform.anchorMin = new Vector2(0f, 1f);
            dt.rectTransform.anchorMax = new Vector2(1f, 1f);
            dt.rectTransform.pivot = new Vector2(0.5f, 1f);
            dt.rectTransform.anchoredPosition = new Vector2(0f, -8f);
            dt.rectTransform.sizeDelta = new Vector2(0f, 36f);

            _downText = UiKit.Label(_downRoot.transform, "Sub", "", 16, UiKit.Text, TextAnchor.MiddleCenter);
            _downText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _downText.rectTransform.anchorMax = new Vector2(1f, 0f);
            _downText.rectTransform.pivot = new Vector2(0.5f, 0f);
            _downText.rectTransform.anchoredPosition = new Vector2(0f, 10f);
            _downText.rectTransform.sizeDelta = new Vector2(0f, 26f);
            _downRoot.SetActive(false);

            // ---------------------------------------------------- 结算（懒创建在更高层画布）
            BuildResult();
        }

        void BuildResult()
        {
            _resultCanvas = UiKit.Canvas("UI_EscapeResult", 145);
            _resultCanvas.transform.SetParent(transform, false);
            var root = _resultCanvas.transform;

            _result = UiKit.Stretch(root, "Result", 0f).gameObject;
            var dim = _result.AddComponent<Image>();
            dim.color = new Color(0.015f, 0.02f, 0.025f, 0.80f);
            dim.raycastTarget = true;

            var panel = UiKit.Panel(_result.transform, "Panel", new Vector2(620f, 420f));
            var bg = panel.gameObject.GetComponent<Image>();
            if (bg != null) bg.color = new Color(0.045f, 0.052f, 0.058f, 0.985f);

            _resultTitle = UiKit.Label(panel, "Title", "撤 离 成 功", 38, UiKit.Accent, TextAnchor.MiddleCenter);
            _resultTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            _resultTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
            _resultTitle.rectTransform.pivot = new Vector2(0.5f, 1f);
            _resultTitle.rectTransform.anchoredPosition = new Vector2(0f, -36f);
            _resultTitle.rectTransform.sizeDelta = new Vector2(0f, 48f);

            var sub = UiKit.Label(panel, "Sub", "你修好了南岸的快艇，把这座岛甩在了身后。", 17, UiKit.Text,
                                  TextAnchor.MiddleCenter);
            sub.rectTransform.anchorMin = new Vector2(0f, 1f);
            sub.rectTransform.anchorMax = new Vector2(1f, 1f);
            sub.rectTransform.pivot = new Vector2(0.5f, 1f);
            sub.rectTransform.anchoredPosition = new Vector2(0f, -96f);
            sub.rectTransform.sizeDelta = new Vector2(0f, 26f);

            _resultStats = UiKit.Label(panel, "Stats", "", 20, UiKit.Text, TextAnchor.MiddleCenter);
            _resultStats.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            _resultStats.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _resultStats.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _resultStats.rectTransform.anchoredPosition = new Vector2(0f, 12f);
            _resultStats.rectTransform.sizeDelta = new Vector2(0f, 34f);

            var again = UiKit.TextButton(panel, "再活一次", 220f, 48f, () => Restart(false), 18);
            var art = (RectTransform)again.transform;
            art.anchorMin = art.anchorMax = new Vector2(0.5f, 0f);
            art.pivot = new Vector2(0.5f, 0f);
            art.anchoredPosition = new Vector2(-120f, 42f);

            var menu = UiKit.TextButton(panel, "返回主菜单", 220f, 48f, () => Restart(true), 18);
            var mrt = (RectTransform)menu.transform;
            mrt.anchorMin = mrt.anchorMax = new Vector2(0.5f, 0f);
            mrt.pivot = new Vector2(0.5f, 0f);
            mrt.anchoredPosition = new Vector2(120f, 42f);

            _result.SetActive(false);
        }

        public void ShowVictory()
        {
            if (_resultShown || _result == null) return;
            _resultShown = true;
            _resultStats.text = EscapeObjective.StatsLine;
            _result.SetActive(true);
            UI.UiFocus.Push();
            Time.timeScale = 0f;
            Debug.Log("[goal] 撤离成功 · " + EscapeObjective.StatsLine);
        }

        static void Restart(bool toMenu)
        {
            Time.timeScale = 1f;
            UI.UiFocus.ResetAll();
            if (Net.NetManager.Instance != null) Net.NetManager.Instance.Leave();
            GameState.PendingLoad = false;
            Net.NetManager.PendingStart = false;
            if (toMenu)
            {
                Music.EnterMenu();
                SceneManager.LoadScene("MainMenu");
            }
            else
            {
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            }
        }

        // =========================================================== 每帧
        void Update()
        {
            if (!_built) return;

            if (Goal != null)
            {
                UiKit.SetText(_title, Goal.TitleText());
                UiKit.SetText(_desc, Goal.DescText());
                UiKit.SetText(_progress, Goal.ProgressText());
            }

            // 交互提示：优先修船提示，其次拉起队友
            string prompt = Goal != null ? Goal.Prompt : null;
            if (string.IsNullOrEmpty(prompt))
            {
                var rev = Net.ReviveSystem.Instance;
                if (rev != null && !string.IsNullOrEmpty(rev.Prompt))
                    prompt = rev.Prompt + (rev.HoldProgress > 0.01f
                        ? $"  [{Mathf.RoundToInt(rev.HoldProgress * 100f)}%]"
                        : "");
            }
            UiKit.SetText(_prompt, prompt ?? "");

            // 倒地横幅
            bool downed = Health != null && Health.IsDowned && !Health.IsDead;
            if (_downRoot.activeSelf != downed) _downRoot.SetActive(downed);
            if (downed)
            {
                UiKit.SetText(_downText,
                    $"等待队友靠近按住 E 拉起 · 剩余 {Mathf.CeilToInt(Health.DownTimer)} 秒");
            }
        }
    }
}
