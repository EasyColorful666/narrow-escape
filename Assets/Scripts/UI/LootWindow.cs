using System.Collections.Generic;
using NarrowEscape.Core;
using NarrowEscape.Items;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 搜刮窗口（原 Godot 版 loot_window.gd 的移植）。
    ///
    /// 柜子 / 抽屉 / 箱子 / 僵尸尸体共用同一个窗口：左边逐条列出里面还剩什么
    /// （每行「拿 1 / 一半 / 全部」），右边是玩家自己的背包格 —— 点自己的格子
    /// 就是把这一叠放回去。
    ///
    /// 为什么不再"按 E 全拿"：
    ///   · 背包塞不下时原来的做法是把剩下的丢在柜子前面，一地小方块很乱；
    ///   · 柜子里有枪有弹药时玩家想挑，不想被迫连三块木板一起收。
    /// 关窗不等于搜完 —— 没拿完还留在里面，下次再按 E 接着拿。
    /// </summary>
    public sealed class LootWindow : MonoBehaviour
    {
        public PlayerInventory Pack;

        Canvas _canvas;
        GameObject _panel;
        RectTransform _rowsBox, _gridBox;
        Text _title, _sub, _weight, _hint;
        Button _takeAll;

        ILootSource _src;
        readonly List<GameObject> _rowObjs = new List<GameObject>();
        readonly List<GameObject> _cells = new List<GameObject>();
        bool _open;
        bool _dirty = true;

        const float Cell = 54f;
        const float Gap = 4f;

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Loot", 205);
            _canvas.transform.SetParent(transform, false);
            Build();
            _panel.SetActive(false);
        }

        // =========================================================== 搭建
        void Build()
        {
            var root = _canvas.transform;
            var dim = UiKit.Dim(root, 0.55f);
            _panel = dim.gameObject;
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(Close);

            var win = UiKit.Panel(dim.transform, "Win", new Vector2(940f, 540f));
            _canvas.GetComponent<Canvas>().sortingOrder = 205;

            _title = UiKit.Label(win, "Title", "搜 刮", 21, UiKit.Text);
            Place(_title.rectTransform, 24f, 16f, 260f, 30f);

            _sub = UiKit.Label(win, "Sub", "", 11, UiKit.TextDim);
            Place(_sub.rectTransform, 24f, 46f, 460f, 18f);

            _takeAll = UiKit.TextButton(win, "全部拿走", 92f, 30f, OnTakeAll, 13);
            var ta = (RectTransform)_takeAll.transform;
            ta.anchorMin = new Vector2(1f, 1f);
            ta.anchorMax = new Vector2(1f, 1f);
            ta.pivot = new Vector2(1f, 1f);
            ta.anchoredPosition = new Vector2(-58f, -16f);

            var close = UiKit.TextButton(win, "×", 30f, 30f, Close, 15);
            var cr = (RectTransform)close.transform;
            cr.anchorMin = new Vector2(1f, 1f);
            cr.anchorMax = new Vector2(1f, 1f);
            cr.pivot = new Vector2(1f, 1f);
            cr.anchoredPosition = new Vector2(-18f, -16f);

            var line = UiKit.HLine(win, -74f);
            line.rectTransform.anchorMin = new Vector2(0f, 1f);
            line.rectTransform.anchorMax = new Vector2(0f, 1f);
            line.rectTransform.pivot = new Vector2(0f, 1f);
            line.rectTransform.anchoredPosition = new Vector2(24f, -74f);
            line.rectTransform.sizeDelta = new Vector2(892f, 1f);

            // ---------------- 左：容器里还剩什么
            var lh = UiKit.Label(win, "LHead", "里  面", 12, UiKit.TextDim);
            Place(lh.rectTransform, 24f, 88f, 120f, 20f);
            var lhint = UiKit.Label(win, "LHint", "点一下拿一个 · 背包放不下的会留在里面", 10, UiKit.TextDim);
            Place(lhint.rectTransform, 100f, 90f, 320f, 18f);

            _rowsBox = UiKit.Rect(win, "Rows", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                  new Vector2(0f, 1f), new Vector2(24f, -116f), new Vector2(400f, 380f));

            // ---------------- 右：我的背包
            var rh = UiKit.Label(win, "RHead", "我 的 背 包", 12, UiKit.TextDim);
            Place(rh.rectTransform, 452f, 88f, 200f, 20f);
            var rhint = UiKit.Label(win, "RHint", "点格子 = 放回去", 10, UiKit.TextDim);
            Place(rhint.rectTransform, 558f, 90f, 200f, 18f);

            _gridBox = UiKit.Rect(win, "Grid", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                  new Vector2(0f, 1f), new Vector2(452f, -116f), new Vector2(420f, 350f));

            _weight = UiKit.Label(win, "Weight", "", 12, UiKit.TextDim);
            Place(_weight.rectTransform, 452f, 480f, 300f, 20f);

            _hint = UiKit.Label(win, "Hint", "", 10, UiKit.TextDim);
            Place(_hint.rectTransform, 24f, 502f, 892f, 20f);
        }

        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -Mathf.Abs(y));
            rt.sizeDelta = new Vector2(w, h);
        }

        // =========================================================== 开关
        public bool IsOpen => _open;

        public void OpenFor(ILootSource src, PlayerInventory pack)
        {
            if (src == null) return;
            _src = src;
            if (pack != null) Pack = pack;
            if (Pack == null) Pack = FindObjectOfType<PlayerInventory>();

            _open = true;
            _panel.SetActive(true);
            UiFocus.Push();
            _dirty = true;
            Refresh();
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            _panel.SetActive(false);
            _src = null;
            UiFocus.Pop();
        }

        // =========================================================== 刷新
        void Update()
        {
            if (!_open) return;
            if (_dirty) { _dirty = false; Refresh(); }
            UiKit.SetText(_weight, Pack == null ? ""
                : $"负重 {Pack.Bag.Weight():F1} / {Pack.Bag.MaxWeight:F0} kg");
            if (Pack != null) _weight.color = Pack.Bag.OverLimit() > 0f ? UiKit.Danger : UiKit.TextDim;
        }

        void Refresh()
        {
            if (_src == null || Pack == null) return;

            UiKit.SetText(_title, _src.DisplayName);
            int n = _src.Remaining;
            int kinds = _src.LootItems.Count;
            UiKit.SetText(_sub, n > 0 ? $"还有 {n} 件 · 共 {kinds} 种" : "已经空了");
            if (_takeAll != null) _takeAll.interactable = kinds > 0;

            BuildRows();
            BuildGrid();

            UiKit.SetText(_hint, "Esc 关闭 · 没拿走的东西还留在" + _src.DisplayName + "里，下次再来拿。");
        }

        void BuildRows()
        {
            for (int i = 0; i < _rowObjs.Count; i++) if (_rowObjs[i] != null) Destroy(_rowObjs[i]);
            _rowObjs.Clear();

            var items = _src.LootItems;
            if (items.Count == 0)
            {
                var empty = UiKit.Label(_rowsBox, "Empty", "里面空了。", 13, UiKit.TextDim);
                Place(empty.rectTransform, 0f, 4f, 300f, 22f);
                _rowObjs.Add(empty.gameObject);
                return;
            }

            for (int i = 0; i < items.Count && i < 8; i++)
                _rowObjs.Add(MakeRow(i, items[i].Id, items[i].Count));
        }

        GameObject MakeRow(int index, string id, int count)
        {
            var bg = UiKit.Round(_rowsBox, "Row" + index, new Color(1f, 1f, 1f, 0.04f));
            var rt = bg.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(0f, -index * 50f);
            rt.sizeDelta = new Vector2(400f, 44f);

            var hover = bg.gameObject.AddComponent<HoverTint>();
            hover.Target = bg;
            hover.Normal = new Color(1f, 1f, 1f, 0.04f);
            hover.Hot = new Color(1f, 1f, 1f, 0.11f);

            // 点行本身 = 拿一个（触屏上比去点小按钮准）
            var btn = bg.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            int idx = index;
            btn.onClick.AddListener(() => Take(idx, 1));

            var stripe = UiKit.Stripe(rt, ItemDb.ColorOf(id), 30f);
            stripe.rectTransform.anchoredPosition = new Vector2(6f, 0f);
            stripe.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            stripe.rectTransform.anchorMax = new Vector2(0f, 0.5f);

            var rowSp = ItemIcons.SpriteOf(id);
            if (rowSp != null)
            {
                var ic = UiKit.Image(rt, "Glyph", Color.white);
                Place(ic.rectTransform, 14f, 6f, 30f, 32f);
                ic.sprite = rowSp;
                ic.preserveAspect = true;
                ic.raycastTarget = false;
            }
            else
            {
                var glyph = UiKit.Label(rt, "Glyph", ItemDb.GlyphOf(id), 16, ItemDb.ColorOf(id), TextAnchor.MiddleCenter);
                Place(glyph.rectTransform, 14f, 6f, 30f, 32f);
            }

            var nm = UiKit.Label(rt, "Name", ItemDb.NameOf(id), 14, UiKit.Text);
            Place(nm.rectTransform, 50f, 6f, 180f, 20f);

            var meta = UiKit.Label(rt, "Meta", "×" + count, 10, UiKit.TextDim);
            Place(meta.rectTransform, 50f, 25f, 120f, 16f);

            var b1 = UiKit.TextButton(rt, "拿 1", 52f, 30f, () => Take(idx, 1), 12);
            PutRight((RectTransform)b1.transform, 172f, 7f);

            var bh = UiKit.TextButton(rt, "一半", 52f, 30f, () => Take(idx, Mathf.Max(count / 2, 1)), 12);
            PutRight((RectTransform)bh.transform, 116f, 7f);
            bh.interactable = count > 1;

            var ba = UiKit.TextButton(rt, "全部", 52f, 30f, () => Take(idx, 0), 12);
            PutRight((RectTransform)ba.transform, 60f, 7f);
            ba.interactable = count > 1;

            return bg.gameObject;
        }

        static void PutRight(RectTransform rt, float right, float top)
        {
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-right, -top);
        }

        void BuildGrid()
        {
            for (int i = 0; i < _cells.Count; i++) if (_cells[i] != null) Destroy(_cells[i]);
            _cells.Clear();

            var bag = Pack.Bag;
            int cols = bag.ColsOf(1);
            int rows = bag.RowsOf(1);

            // 网格底板（每格一个淡框，空位也画出来 —— 不然看不出包有多大）
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    var cell = UiKit.Round(_gridBox, "C" + r + "_" + c, new Color(1f, 1f, 1f, 0.035f));
                    var rt = cell.rectTransform;
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(0f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = new Vector2(c * (Cell + Gap), -r * (Cell + Gap));
                    rt.sizeDelta = new Vector2(Cell, Cell);
                    _cells.Add(cell.gameObject);
                }
            }

            // 叠（按格子位置摆，多格物品按 SizeOf 拉伸）
            var items = bag.Items;
            for (int k = 0; k < items.Count; k++)
            {
                var st = items[k];
                if (st.Region != 1) continue;
                var size = ItemDb.SizeOf(st.Id);
                int sw = Mathf.Max(size.x, 1), sh = Mathf.Max(size.y, 1);

                var bg = UiKit.Round(_gridBox, "I" + k, new Color(1f, 1f, 1f, 0.10f));
                var rt = bg.rectTransform;
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(st.Pos.x * (Cell + Gap), -st.Pos.y * (Cell + Gap));
                rt.sizeDelta = new Vector2(sw * Cell + (sw - 1) * Gap, sh * Cell + (sh - 1) * Gap);

                var btn = bg.gameObject.AddComponent<Button>();
                btn.targetGraphic = bg;
                int idx = k;
                btn.onClick.AddListener(() => PutBack(idx));

                var hover = bg.gameObject.AddComponent<HoverTint>();
                hover.Target = bg;
                hover.Normal = new Color(1f, 1f, 1f, 0.10f);
                hover.Hot = new Color(1.6f, 1.5f, 1.2f, 1f);

                var bagSp = ItemIcons.SpriteOf(st.Id);
                if (bagSp != null)
                {
                    var ic = UiKit.Image(rt, "G", Color.white);
                    ic.rectTransform.anchorMin = Vector2.zero;
                    ic.rectTransform.anchorMax = Vector2.one;
                    ic.rectTransform.offsetMin = new Vector2(4f, 8f);
                    ic.rectTransform.offsetMax = new Vector2(-4f, -4f);
                    ic.sprite = bagSp;
                    ic.preserveAspect = true;
                    ic.raycastTarget = false;
                }
                else
                {
                    var glyph = UiKit.Label(rt, "G", ItemDb.GlyphOf(st.Id), 18, ItemDb.ColorOf(st.Id), TextAnchor.MiddleCenter);
                    glyph.rectTransform.anchorMin = Vector2.zero;
                    glyph.rectTransform.anchorMax = Vector2.one;
                    glyph.rectTransform.offsetMin = Vector2.zero;
                    glyph.rectTransform.offsetMax = new Vector2(0f, -6f);
                }

                var cnt = UiKit.Label(rt, "N", st.Count > 1 ? st.Count.ToString() : "", 11, UiKit.Text, TextAnchor.LowerRight);
                cnt.rectTransform.anchorMin = Vector2.zero;
                cnt.rectTransform.anchorMax = Vector2.one;
                cnt.rectTransform.offsetMin = new Vector2(3f, 2f);
                cnt.rectTransform.offsetMax = new Vector2(-3f, 0f);

                _cells.Add(bg.gameObject);
            }
        }

        // =========================================================== 拿 / 放
        void Take(int index, int count)
        {
            if (_src == null || Pack == null) return;
            var got = _src.Take(index, count);
            if (string.IsNullOrEmpty(got.Id) || got.Count <= 0) return;

            int left = Pack.Bag.Add(got.Id, got.Count);
            int moved = got.Count - left;
            if (moved > 0)
            {
                Hud.Toast("拿到 " + ItemDb.NameOf(got.Id) + " ×" + moved);
                Sfx.Play("pickup", -11f, 0.05f);
            }
            if (left > 0)
            {
                _src.Put(got.Id, left);
                Hud.Toast("背包放不下 " + ItemDb.NameOf(got.Id) + "，先留在里面");
            }
            Pack.NotifyChanged();
            _dirty = true;
        }

        void OnTakeAll()
        {
            if (_src == null) return;
            // 从后往前拿：Take 会删掉这一项，正着走会越界
            for (int i = _src.LootItems.Count - 1; i >= 0; i--) Take(i, 0);
            _dirty = true;
        }

        void PutBack(int stackIndex)
        {
            if (_src == null || Pack == null) return;
            if (stackIndex < 0 || stackIndex >= Pack.Bag.Items.Count) return;

            var stack = Pack.Bag.Items[stackIndex];
            string id = stack.Id;
            int n = stack.Count;
            var taken = Pack.Bag.TakeFrom(stackIndex, 0);
            if (string.IsNullOrEmpty(taken.Id) || taken.Count <= 0) return;

            int left = _src.Put(taken.Id, taken.Count);
            if (left > 0) Pack.Bag.Add(taken.Id, left);

            Hud.Toast("放进" + _src.DisplayName + "：" + ItemDb.NameOf(id) + " ×" + n);
            Sfx.Play("ui_click", -12f, 0.05f);
            Pack.NotifyChanged();
            _dirty = true;
        }
    }
}
