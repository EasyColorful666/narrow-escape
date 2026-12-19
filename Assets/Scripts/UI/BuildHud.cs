using NarrowEscape.Items;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 建造栏（原 Godot 版 build_hud.gd 的移植）：贴着准星（屏幕中心）的浮动卡片。
    ///
    /// 通栏固定在屏幕底部时，玩家盯着准星瞄放置点根本扫不到最下面那一条；
    /// 现在卡片贴在准星右下方，造什么、缺什么、为什么放不下去一眼就看见。
    /// 越界会自动翻到左侧/上方并夹进视口，小窗口也不会被切掉。
    /// </summary>
    public sealed class BuildHud : MonoBehaviour
    {
        const float CardW = 262f;
        const float RowH = 34f;
        const float RowGap = 4f;
        const float Pad = 9f;
        const float HeadH = 17f;
        const float FootH = 15f;
        const float GapAfterHead = 6f;
        const float GapBeforeFoot = 6f;

        BuildSystem _bs;
        Canvas _canvas;
        RectTransform _card;
        RectTransform _canvasRt;
        float _cardH;

        readonly Image[] _slotBg = new Image[BuildPiece.Order.Length];
        readonly Text[] _slotName = new Text[BuildPiece.Order.Length];
        readonly Text[] _slotCost = new Text[BuildPiece.Order.Length];
        Text _status;
        int _shownIndex = -1;
        readonly string[] _shownCost = new string[BuildPiece.Order.Length];
        string _shownStatus = "";
        bool _built;

        public bool Visible => _card != null && _card.gameObject.activeSelf;

        public void Bind(BuildSystem system)
        {
            _bs = system;
            EnsureUi();
            Refresh();
        }

        void EnsureUi()
        {
            if (_built) return;
            _built = true;

            _canvas = UiKit.Canvas("UI_BuildHud", 104);
            _canvas.transform.SetParent(transform, false);
            // 卡片不吃场景点击：面板本体不挡鼠标
            var raycaster = _canvas.GetComponent<GraphicRaycaster>();
            if (raycaster != null) Destroy(raycaster);
            _canvasRt = (RectTransform)_canvas.transform;

            int rows = BuildPiece.Order.Length;
            _cardH = Pad * 2f + HeadH + GapAfterHead + rows * RowH + (rows - 1) * RowGap
                     + GapBeforeFoot + FootH;

            _card = UiKit.Rect(_canvasRt, "Card", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                               new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(CardW, _cardH));

            // 深底 + 左侧金色竖条
            var bg = UiKit.Round(_card, "BG", new Color(0.055f, 0.060f, 0.055f, 0.955f));
            var brt = bg.rectTransform;
            brt.anchorMin = Vector2.zero;
            brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero;
            brt.offsetMax = Vector2.zero;

            var edge = UiKit.Image(_card, "Edge", UiKit.Accent);
            var ert = edge.rectTransform;
            ert.anchorMin = new Vector2(0f, 1f);
            ert.anchorMax = new Vector2(0f, 1f);
            ert.pivot = new Vector2(0f, 1f);
            ert.anchoredPosition = new Vector2(0f, -3f);
            ert.sizeDelta = new Vector2(2f, _cardH - 6f);

            var title = UiKit.Label(_card, "Title", "建 造", 13, UiKit.Accent);
            title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(Pad + 4f, -Pad);
            title.rectTransform.sizeDelta = new Vector2(80f, 18f);

            var hint = UiKit.Label(_card, "Hint", "B 退出", 10, UiKit.TextDim, TextAnchor.UpperRight);
            hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(0f, 1f);
            hint.rectTransform.pivot = new Vector2(0f, 1f);
            hint.rectTransform.anchoredPosition = new Vector2(CardW - Pad - 50f, -(Pad + 1f));
            hint.rectTransform.sizeDelta = new Vector2(46f, 14f);

            for (int i = 0; i < rows; i++)
            {
                var kind = BuildPiece.Order[i];
                var def = BuildPiece.DefOf(kind);
                float y = Pad + HeadH + GapAfterHead + i * (RowH + RowGap);

                // 槽位底板（可点选件）
                var slot = UiKit.Round(_card, "Slot" + i, new Color(1f, 1f, 1f, 0.045f));
                var srt = slot.rectTransform;
                srt.anchorMin = srt.anchorMax = new Vector2(0f, 1f);
                srt.pivot = new Vector2(0f, 1f);
                srt.anchoredPosition = new Vector2(Pad, -y);
                srt.sizeDelta = new Vector2(CardW - Pad * 2f, RowH);
                slot.raycastTarget = true;
                _slotBg[i] = slot;

                int idx = i;
                var btn = slot.gameObject.AddComponent<Button>();
                btn.targetGraphic = slot;
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() => { if (_bs != null) _bs.SetPiece(idx); });

                var num = UiKit.Label(srt, "Num", (i + 1).ToString(), 14, UiKit.TextDim);
                num.rectTransform.anchorMin = num.rectTransform.anchorMax = new Vector2(0f, 1f);
                num.rectTransform.pivot = new Vector2(0f, 1f);
                num.rectTransform.anchoredPosition = new Vector2(7f, -6f);
                num.rectTransform.sizeDelta = new Vector2(18f, 22f);

                var nm = UiKit.Label(srt, "Name", def.Name, 13, UiKit.Text);
                nm.rectTransform.anchorMin = nm.rectTransform.anchorMax = new Vector2(0f, 1f);
                nm.rectTransform.pivot = new Vector2(0f, 1f);
                nm.rectTransform.anchoredPosition = new Vector2(24f, -7f);
                nm.rectTransform.sizeDelta = new Vector2(100f, 20f);
                _slotName[i] = nm;

                var cost = UiKit.Label(srt, "Cost", "", 11, UiKit.TextDim, TextAnchor.UpperRight);
                cost.rectTransform.anchorMin = cost.rectTransform.anchorMax = new Vector2(0f, 1f);
                cost.rectTransform.pivot = new Vector2(0f, 1f);
                cost.rectTransform.anchoredPosition = new Vector2(128f, -9f);
                cost.rectTransform.sizeDelta = new Vector2(CardW - Pad * 2f - 134f, 18f);
                _slotCost[i] = cost;
                _shownCost[i] = "";
            }

            _status = UiKit.Label(_card, "Status", "", 11, UiKit.Good);
            _status.rectTransform.anchorMin = _status.rectTransform.anchorMax = new Vector2(0f, 1f);
            _status.rectTransform.pivot = new Vector2(0f, 1f);
            _status.rectTransform.anchoredPosition = new Vector2(Pad + 4f, -(Pad + HeadH + GapAfterHead
                + rows * RowH + (rows - 1) * RowGap + GapBeforeFoot - 2f));
            _status.rectTransform.sizeDelta = new Vector2(CardW - Pad * 2f - 8f, FootH);

            _card.gameObject.SetActive(false);
        }

        // =========================================================== 显示 / 隐藏
        public void ShowCard()
        {
            EnsureUi();
            if (_card == null) return;
            Refresh();
            _card.gameObject.SetActive(true);
            PlaceAt();
        }

        public void HideCard()
        {
            if (_card != null) _card.gameObject.SetActive(false);
        }

        void PlaceAt()
        {
            if (_canvasRt == null || _card == null) return;
            // 光标锁定时准星 = 屏幕正中；卡片贴在右下方，越界翻边并夹进画布
            Vector2 anchor = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRt, anchor, null, out var local))
                return;

            Rect r = _canvasRt.rect;
            float halfW = r.width * 0.5f, halfH = r.height * 0.5f;
            float x = local.x + 26f;
            float y = local.y - 24f;   // 卡片 pivot 在中心，往下挪让它在准星右下方
            // 夹进视口
            x = Mathf.Min(x, halfW - 8f - CardW * 0.5f);
            x = Mathf.Max(x, -halfW + 8f + CardW * 0.5f);
            y = Mathf.Min(y, halfH - 8f - _cardH * 0.5f);
            y = Mathf.Max(y, -halfH + 8f + _cardH * 0.5f);
            _card.anchoredPosition = new Vector2(x, y);
        }

        // =========================================================== 刷新
        public void Refresh()
        {
            if (_bs == null || _card == null) return;
            int selected = _bs.PieceIndex;

            for (int i = 0; i < _slotBg.Length; i++)
            {
                var kind = BuildPiece.Order[i];
                var def = BuildPiece.DefOf(kind);
                bool on = i == selected;
                if (_shownIndex != selected || _slotBg[i].color.a == 0f)
                {
                    _slotBg[i].color = on
                        ? new Color(0.86f, 0.62f, 0.24f, 0.22f)
                        : new Color(1f, 1f, 1f, 0.045f);
                    _slotName[i].color = on ? UiKit.Text : UiKit.TextDim;
                }

                var parts = new string[def.CostIds.Length];
                bool ok = true;
                for (int k = 0; k < def.CostIds.Length; k++)
                {
                    int have = _bs.Pack != null ? _bs.Pack.Bag.CountOf(def.CostIds[k]) : 0;
                    int need = def.CostNums[k];
                    if (have < need) ok = false;
                    string nm = ItemDb.NameOf(def.CostIds[k]);
                    parts[k] = (nm.Length > 0 ? nm.Substring(0, 1) : "?") + have + "/" + need;
                }
                string txt = string.Join(" ", parts);
                if (_shownCost[i] != txt)
                {
                    _shownCost[i] = txt;
                    _slotCost[i].text = txt;
                    _slotCost[i].color = ok ? UiKit.Good : UiKit.Danger;
                }
            }
            if (_shownIndex != selected) _shownIndex = selected;

            string st = _bs.CanPlace ? "可以放置" : (string.IsNullOrEmpty(_bs.Reason) ? "材料不够" : _bs.Reason);
            if (st != _shownStatus)
            {
                _shownStatus = st;
                _status.text = st;
                _status.color = _bs.CanPlace ? UiKit.Good : new Color(0.86f, 0.52f, 0.40f);
            }
        }

        void LateUpdate()
        {
            if (_card != null && _card.gameObject.activeSelf && _bs != null)
            {
                Refresh();
                PlaceAt();
            }
        }
    }
}
