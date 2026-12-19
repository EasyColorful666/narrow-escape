using System.Collections.Generic;
using NarrowEscape.Items;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 背包 / 装备面板（原 Godot 版 backpack_ui.gd + item_grid.gd 的核心）。
    ///
    /// 交互刻意做成"点一下拿起、再点一下放下"，而不是拖拽：
    ///   · 拖拽在触屏上要额外处理长按与误触，手机端反而更慢；
    ///   · 这套格子本来就是"占几格"的棋盘逻辑，点选能直接看到预览是几格。
    /// 右键 = 使用 / 装备 / 绑到快捷栏。
    /// </summary>
    public sealed class BackpackUi : MonoBehaviour
    {
        public PlayerInventory Pack;
        public PlayerHealth Health;

        Canvas _canvas;
        GameObject _panel;
        RectTransform _bodyGrid, _bagGrid, _equipRow;
        Text _weightText, _infoText, _bagLabel;
        Image _weightFill;

        readonly List<GameObject> _cells = new List<GameObject>();
        int _held = -1;                  // 拿在手上的物品在 Items 里的下标
        int _selected = -1;

        Image _ghost;                    // 拖拽时跟着鼠标走的半透明图标（按占格尺寸）
        Text _ghostGlyph;
        Image _dropHi, _dropHiFill;      // 落点高亮（外框 + 内填充）
        int _dragIdx = -1;
        Vector2Int _dragSize = Vector2Int.one;
        Vector2 _dragGrab;               // 指针相对物品块左上角的偏移（x 向右、y 向下，单位像素）
        int _dropRegion = -1;
        Vector2Int _dropPos;
        bool _dropValid;

        const float CellSize = 58f;
        const float Gap = 4f;
        const float Step = CellSize + Gap;

        static Vector2 BlockSize(Vector2Int s) =>
            new Vector2(s.x * CellSize + (s.x - 1) * Gap, s.y * CellSize + (s.y - 1) * Gap);

        bool _built;

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_Backpack", 130);
            _canvas.transform.SetParent(transform, false);
            Build();
            _panel.SetActive(false);
        }

        void Start()
        {
            if (Pack != null) Pack.Changed += Refresh;
        }

        void OnDestroy()
        {
            if (Pack != null) Pack.Changed -= Refresh;
        }

        // =========================================================== 构建
        void Build()
        {
            var root = _canvas.transform;
            var panel = UiKit.Rect(root, "Panel", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                                   new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(980f, 640f));
            _panel = panel.gameObject;

            // 落点高亮：放在 root 下、panel 之后、幽灵之前 → 盖在面板上、被幽灵压着
            _dropHi = UiKit.Image(root, "DropHi", new Color(0.45f, 0.80f, 0.40f, 0.95f));
            _dropHi.raycastTarget = false;
            _dropHi.enabled = false;
            _dropHi.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            _dropHi.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _dropHi.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _dropHi.rectTransform.sizeDelta = new Vector2(CellSize, CellSize);

            _dropHiFill = UiKit.Image(_dropHi.rectTransform, "Fill", new Color(0.30f, 0.46f, 0.26f, 0.32f));
            _dropHiFill.raycastTarget = false;
            _dropHiFill.enabled = false;   // Image.enabled=false 不影响子节点，必须单独关
            Fill(_dropHiFill.rectTransform, 2f, 2f);

            // 拖拽幽灵：放在 root 下、panel 之后 → 渲染在整个面板之上
            _ghost = UiKit.Image(root, "DragGhost", new Color(1f, 1f, 1f, 0.80f));
            _ghost.raycastTarget = false;
            _ghost.preserveAspect = true;
            _ghost.enabled = false;
            _ghost.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            _ghost.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _ghost.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _ghost.rectTransform.sizeDelta = new Vector2(CellSize, CellSize);

            _ghostGlyph = UiKit.Label(_ghost.rectTransform, "Glyph", "", 26, UiKit.Text, TextAnchor.MiddleCenter);
            Fill(_ghostGlyph.rectTransform, 0f, 0f);
            _ghostGlyph.raycastTarget = false;
            var bg = _panel.AddComponent<Image>();
            bg.color = new Color(0.045f, 0.05f, 0.055f, 1f);

            var title = UiKit.Label(panel, "Title", "背包", 26, UiKit.Text, TextAnchor.UpperLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(24f, -18f);
            title.rectTransform.sizeDelta = new Vector2(200f, 34f);

            var hint = UiKit.Label(panel, "Hint", "[Tab] 关闭 · 拖动整理 · 右键使用或装备", 14,
                                   UiKit.TextDim, TextAnchor.UpperRight);
            hint.rectTransform.anchorMin = new Vector2(1f, 1f);
            hint.rectTransform.anchorMax = new Vector2(1f, 1f);
            hint.rectTransform.pivot = new Vector2(1f, 1f);
            hint.rectTransform.anchoredPosition = new Vector2(-24f, -22f);
            hint.rectTransform.sizeDelta = new Vector2(560f, 24f);

            // ---------------------------------------------------- 装备槽
            _equipRow = UiKit.Rect(panel, "Equip", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                   new Vector2(0f, 1f), new Vector2(24f, -64f), new Vector2(4f * 96f, 76f));
            string[] slotNames = { "头", "身", "手", "背" };
            for (int i = 0; i < 4; i++)
            {
                var slot = UiKit.Rect(_equipRow, "Equip" + i, new Vector2(0f, 1f), new Vector2(0f, 1f),
                                      new Vector2(0f, 1f), new Vector2(i * 96f, 0f), new Vector2(76f, 72f));
                var img = slot.gameObject.AddComponent<Image>();
                img.color = new Color(1f, 1f, 1f, 0.10f);

                var g = UiKit.Label(slot, "Glyph", "", 24, UiKit.Text, TextAnchor.MiddleCenter);
                Fill(g.rectTransform, 0f, 6f);
                var nm = UiKit.Label(slot, "Name", slotNames[i], 12, UiKit.TextDim, TextAnchor.LowerCenter);
                Fill(nm.rectTransform, 0f, 5f);
            }

            // ---------------------------------------------------- 身上格子
            var bodyLabel = UiKit.Label(panel, "BodyLabel", "身上", 15, UiKit.TextDim);
            bodyLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
            bodyLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            bodyLabel.rectTransform.pivot = new Vector2(0f, 1f);
            bodyLabel.rectTransform.anchoredPosition = new Vector2(24f, -154f);
            bodyLabel.rectTransform.sizeDelta = new Vector2(200f, 22f);

            _bodyGrid = UiKit.Rect(panel, "BodyGrid", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                   new Vector2(0f, 1f), new Vector2(24f, -180f), new Vector2(500f, 400f));

            // ---------------------------------------------------- 背包格子
            _bagLabel = UiKit.Label(panel, "BagLabel", "背包（未携带）", 15, UiKit.TextDim);
            _bagLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
            _bagLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            _bagLabel.rectTransform.pivot = new Vector2(0f, 1f);
            _bagLabel.rectTransform.anchoredPosition = new Vector2(548f, -154f);
            _bagLabel.rectTransform.sizeDelta = new Vector2(300f, 22f);

            _bagGrid = UiKit.Rect(panel, "BagGrid", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                  new Vector2(0f, 1f), new Vector2(548f, -180f), new Vector2(400f, 400f));

            // ---------------------------------------------------- 负重 + 描述
            Image wf;
            _weightFill = UiKit.Bar(panel, "Weight", UiKit.Accent, new Vector2(420f, 12f), out var wroot);
            wf = _weightFill;
            wroot.anchorMin = new Vector2(0f, 0f);
            wroot.anchorMax = new Vector2(0f, 0f);
            wroot.pivot = new Vector2(0f, 0f);
            wroot.anchoredPosition = new Vector2(24f, 96f);

            _weightText = UiKit.Label(panel, "WeightText", "", 14, UiKit.TextDim);
            _weightText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _weightText.rectTransform.anchorMax = new Vector2(0f, 0f);
            _weightText.rectTransform.pivot = new Vector2(0f, 0f);
            _weightText.rectTransform.anchoredPosition = new Vector2(24f, 112f);
            _weightText.rectTransform.sizeDelta = new Vector2(420f, 22f);

            _infoText = UiKit.Label(panel, "Info", "", 15, UiKit.Text);
            _infoText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _infoText.rectTransform.anchorMax = new Vector2(1f, 0f);
            _infoText.rectTransform.pivot = new Vector2(0f, 0f);
            _infoText.rectTransform.anchoredPosition = new Vector2(24f, 24f);
            _infoText.rectTransform.sizeDelta = new Vector2(-48f, 60f);

            _built = true;
        }

        static void Fill(RectTransform rt, float padX, float padY)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }

        // =========================================================== 开关
        public bool IsOpen => _panel != null && _panel.activeSelf;

        public void Toggle()
        {
            if (IsOpen) Close(); else Open();
        }

        public void Open()
        {
            if (!IsOpen) UiFocus.Push();
            _panel.SetActive(true);
            _held = -1;
            _selected = -1;
            HideDropHi();
            Rebuild();
        }

        public void Close()
        {
            if (IsOpen) UiFocus.Pop();
            _panel.SetActive(false);
            _held = -1;
            _dragIdx = -1;
            _dropValid = false;
            if (_ghost != null) _ghost.enabled = false;
            HideDropHi();
            if (_canvas != null)
            {
                var pops = _canvas.GetComponentsInChildren<PopupList>(true);
                for (int i = 0; i < pops.Length; i++)
                    if (pops[i] != null) Destroy(pops[i].gameObject);
            }
        }

        void HideDropHi()
        {
            if (_dropHi != null) _dropHi.enabled = false;
            if (_dropHiFill != null) _dropHiFill.enabled = false;
        }

        void Update()
        {
            if (Pack == null || Health == null) return;

            if (Input.GetKeyDown(KeyCode.Tab))
            {
                Toggle();
                return;
            }
            if (!IsOpen) return;
            if (Input.GetKeyDown(KeyCode.R)) Rebuild();
        }

        // =========================================================== 网格
        void Rebuild()
        {
            if (!_built || Pack == null) return;

            Clear(_bodyGrid);
            Clear(_bagGrid);
            Clear(_equipRow, 4);        // 保留 4 个槽，只清内容

            var bag = Pack.Bag;

            // 装备槽显示已穿的东西
            for (int i = 0; i < 4; i++)
            {
                var slot = _equipRow.GetChild(i);
                var glyph = slot.Find("Glyph").GetComponent<Text>();
                var nm = slot.Find("Name").GetComponent<Text>();
                string id = Pack.EquipSlot[i];
                bool has = !string.IsNullOrEmpty(id);

                var iconT = slot.Find("Icon");
                var icon = iconT != null ? iconT.GetComponent<Image>() : null;
                if (icon == null)
                {
                    icon = UiKit.Image((RectTransform)slot, "Icon", Color.white);
                    Fill(icon.rectTransform, 12f, 26f);
                    icon.preserveAspect = true;
                    icon.raycastTarget = false;
                }
                var sp = has ? ItemIcons.SpriteOf(id) : null;
                icon.enabled = sp != null;
                icon.sprite = sp;

                glyph.text = has && sp == null ? ItemDb.GlyphOf(id) : "";
                glyph.color = has ? ItemDb.ColorOf(id) : UiKit.TextDim;
                nm.text = has ? ItemDb.NameOf(id) : SlotLabel(i);
            }

            // 身上格子：先铺底格（空格也能接收掉落），再把物品按整体尺寸叠上去
            BuildRegion(_bodyGrid, 0, bag.ColsOf(0), bag.RowsOf(0));

            // 背包格子
            _bagLabel.text = bag.HasBag ? $"背包 {bag.BagCols}×{bag.BagRows}" : "背包（未装备）";
            if (bag.HasBag)
                BuildRegion(_bagGrid, 1, bag.BagCols, bag.BagRows);

            UpdateWeight();
            UpdateInfo();
        }

        static string SlotLabel(int i) => i switch { 0 => "头", 1 => "身", 2 => "手", _ => "背" };

        static void Clear(RectTransform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                Destroy(parent.GetChild(i).gameObject);
        }

        static void Clear(RectTransform parent, int keep)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                if (i >= keep) Destroy(parent.GetChild(i).gameObject);
        }

        void BuildRegion(RectTransform grid, int region, int cols, int rows)
        {
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++)
                    Cell(grid, x, y, region);

            // 物品块后加 → 绘制在底格之上，也优先接收射线
            for (int i = 0; i < Pack.Bag.Items.Count; i++)
            {
                var st = Pack.Bag.Items[i];
                if (st.Region != region) continue;
                ItemBlock(grid, st, i, region, cols, rows);
            }
        }

        void Cell(RectTransform grid, int x, int y, int region)
        {
            var rt = UiKit.Rect(grid, $"c{region}_{x}_{y}", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                new Vector2(0f, 1f),
                                new Vector2(x * Step, -y * Step),
                                new Vector2(CellSize, CellSize));
            var img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0.06f);

            var btn = rt.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            var pos = new Vector2Int(x, y);
            btn.onClick.AddListener(() => OnCellClick(pos, region, -1));
        }

        /// <summary>
        /// 一件物品 = 一整块按占格尺寸拉伸的矩形（原版 item_grid._draw 的跨格画法）。
        /// 整块都能点、能拖、能右键，所以 2×2 的枪不会再"只认左上角那一格"。
        /// </summary>
        void ItemBlock(RectTransform grid, ItemStack stack, int index, int region, int cols, int rows)
        {
            var size = ItemDb.SizeOf(stack.Id);
            if (size.x < 1) size.x = 1;
            if (size.y < 1) size.y = 1;
            var def = ItemDb.Get(stack.Id);
            var c = ItemDb.ColorOf(stack.Id);

            var rt = UiKit.Rect(grid, $"item_{region}_{index}", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                new Vector2(0f, 1f),
                                new Vector2(stack.Pos.x * Step, -stack.Pos.y * Step),
                                BlockSize(size));
            var img = rt.gameObject.AddComponent<Image>();
            bool selected = index == _selected || index == _held;
            img.color = selected
                ? new Color(c.r * 0.75f + 0.15f, c.g * 0.75f + 0.15f, c.b * 0.75f + 0.15f, 0.42f)
                : new Color(c.r, c.g, c.b, 0.24f);

            // 外框：分类色 / 选中时换成强调色
            var ol = rt.gameObject.AddComponent<Outline>();
            ol.effectColor = selected ? UiKit.Accent : new Color(c.r, c.g, c.b, 0.85f);
            ol.effectDistance = new Vector2(selected ? 2f : 1.2f, selected ? -2f : -1.2f);

            // 左上分类色条（原版的"贴纸"标记）
            if (def != null)
            {
                var strip = UiKit.Image(rt, "Cat", ItemDb.CatColor[(int)def.Cat]);
                strip.raycastTarget = false;
                strip.rectTransform.anchorMin = new Vector2(0f, 1f);
                strip.rectTransform.anchorMax = new Vector2(0f, 1f);
                strip.rectTransform.pivot = new Vector2(0f, 1f);
                strip.rectTransform.anchoredPosition = new Vector2(4f, -4f);
                strip.rectTransform.sizeDelta = new Vector2(4f, 12f);
            }

            // 2×2 以上才写名字，省得小格挤成一团
            float nameH = (size.x >= 2 && size.y >= 2) ? 15f : 0f;
            float bw = BlockSize(size).x, bh = BlockSize(size).y;
            var iconSp = ItemIcons.SpriteOf(stack.Id);
            if (iconSp != null)
            {
                float box = Mathf.Max(12f, Mathf.Min(bw, bh) - 10f - nameH);
                var icon = UiKit.Image(rt, "Icon", Color.white);
                icon.sprite = iconSp;
                icon.preserveAspect = true;
                icon.raycastTarget = false;
                icon.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                icon.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                icon.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                icon.rectTransform.anchoredPosition = new Vector2(0f, nameH * 0.5f);
                icon.rectTransform.sizeDelta = new Vector2(box, box);
            }
            else
            {
                var glyph = UiKit.Label(rt, "Glyph", ItemDb.GlyphOf(stack.Id), 22, UiKit.Text,
                                        TextAnchor.MiddleCenter);
                Fill(glyph.rectTransform, 0f, 6f + nameH);
                glyph.raycastTarget = false;
            }

            if (nameH > 0f && def != null)
            {
                var nm = UiKit.Label(rt, "Name", def.Name, 11, new Color(0.92f, 0.90f, 0.84f, 0.85f),
                                     TextAnchor.LowerCenter);
                nm.rectTransform.anchorMin = new Vector2(0f, 0f);
                nm.rectTransform.anchorMax = new Vector2(1f, 0f);
                nm.rectTransform.pivot = new Vector2(0.5f, 0f);
                nm.rectTransform.anchoredPosition = new Vector2(0f, 3f);
                nm.rectTransform.sizeDelta = new Vector2(-6f, 14f);
                nm.raycastTarget = false;
            }

            if (stack.Count > 1)
            {
                var cnt = UiKit.Label(rt, "Count", "×" + stack.Count, 13, UiKit.Text, TextAnchor.LowerRight);
                Fill(cnt.rectTransform, 4f, 3f);
                cnt.raycastTarget = false;
            }

            var btn = rt.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            int idx = index;
            var pos = stack.Pos;
            int reg = region;
            btn.onClick.AddListener(() => OnCellClick(pos, reg, idx));

            var drag = rt.gameObject.AddComponent<CellDrag>();
            drag.Ui = this;
            drag.Index = index;
            drag.Region = region;
            drag.Pos = pos;
        }

        ItemStack StackAt(int region, Vector2Int pos)
        {
            foreach (var it in Pack.Bag.Items)
            {
                if (it.Region != region) continue;
                var s = ItemDb.SizeOf(it.Id);
                if (pos.x >= it.Pos.x && pos.x < it.Pos.x + s.x && pos.y >= it.Pos.y && pos.y < it.Pos.y + s.y)
                    return it;
            }
            return null;
        }

        int IndexAt(int region, Vector2Int pos)
        {
            for (int i = 0; i < Pack.Bag.Items.Count; i++)
            {
                var it = Pack.Bag.Items[i];
                if (it.Region != region) continue;
                var s = ItemDb.SizeOf(it.Id);
                if (pos.x >= it.Pos.x && pos.x < it.Pos.x + s.x && pos.y >= it.Pos.y && pos.y < it.Pos.y + s.y)
                    return i;
            }
            return -1;
        }

        // =========================================================== 交互
        void OnCellClick(Vector2Int pos, int region, int index)
        {
            // 拖拽过程中松手会同时触发点击：拖拽有自己的落点逻辑，这里直接吞掉
            if (_dragIdx >= 0) return;

            // 右键由 CellDrag.IPointerClickHandler 单独派发（uGUI 的 Button 只认左键，
            // 这里再读 Input.GetMouseButton(1) 永远为 false，菜单就弹不出来）
            if (_held < 0)
            {
                if (index < 0) return;
                _held = index;
                _selected = index;
                Rebuild();
                return;
            }

            // 已在别的地方拿着东西：放到这一格
            string err = Pack.Bag.MoveTo(_held, pos, region);
            if (!string.IsNullOrEmpty(err)) Hud.Toast(err);
            _held = -1;
            _selected = -1;
            Rebuild();
        }

        // =========================================================== 拖拽
        public void DragBegin(int index, Vector2Int pos, int region, Vector2 screenPos)
        {
            if (index < 0 || index >= Pack.Bag.Items.Count) { _dragIdx = -1; return; }
            _dragIdx = index;
            _selected = index;
            _held = -1;

            var st = Pack.Bag.Items[index];
            _dragSize = ItemDb.SizeOf(st.Id);
            if (_dragSize.x < 1) _dragSize.x = 1;
            if (_dragSize.y < 1) _dragSize.y = 1;
            var bs = BlockSize(_dragSize);

            // 抓取偏移：按"抓哪儿还从哪儿落下"算（原版 _drag_grab），不然 2×2 的枪永远偏半格
            _dragGrab = new Vector2(bs.x * 0.5f, bs.y * 0.5f);
            var grid = region == 0 ? _bodyGrid : _bagGrid;
            if (grid != null
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(grid, screenPos, null, out var lp))
            {
                Vector2 topLeft = new Vector2(st.Pos.x * Step, -st.Pos.y * Step);   // grid 局部：左上为原点
                Vector2 ptrDown = new Vector2(lp.x, -lp.y);                         // 向右、向下为正
                _dragGrab.x = Mathf.Clamp(ptrDown.x - topLeft.x, 0f, bs.x);
                _dragGrab.y = Mathf.Clamp(ptrDown.y - topLeft.y, 0f, bs.y);
            }

            // 幽灵按整个占格尺寸 + 图标画（不再是一格大的小方块）
            var sp = ItemIcons.SpriteOf(st.Id);
            _ghost.sprite = sp;
            _ghost.enabled = true;
            _ghost.rectTransform.sizeDelta = bs;
            if (_ghostGlyph != null)
                _ghostGlyph.text = sp == null ? ItemDb.GlyphOf(st.Id) : "";

            UpdateDrag(screenPos);
            // 拖拽期间不 Rebuild：重建会销毁正在被 EventSystem 追踪的拖拽节点，后续 OnDrag/OnEndDrag 全部收不到
        }

        public void DragMove(UnityEngine.EventSystems.PointerEventData e)
        {
            if (_dragIdx < 0 || _ghost == null) return;
            UpdateDrag(e.position);
        }

        /// <summary>算落点并刷新幽灵位置 + 落点高亮（绿=放得下，红=放不下）。</summary>
        void UpdateDrag(Vector2 screen)
        {
            if (_dragIdx < 0 || _ghost == null) return;
            var canvasRt = (RectTransform)_canvas.transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, screen, null, out var ptr))
                return;

            var bs = BlockSize(_dragSize);
            // 幽灵左上角 = 指针 - 抓取偏移（canvas 局部 y 向上，抓取下移要加回来）
            _ghost.rectTransform.anchoredPosition = new Vector2(
                ptr.x - _dragGrab.x + bs.x * 0.5f,
                ptr.y + _dragGrab.y - bs.y * 0.5f);

            _dropValid = false;
            _dropRegion = -1;

            for (int r = 0; r <= 1; r++)
            {
                if (r == 1 && !Pack.Bag.HasBag) continue;
                var grid = r == 0 ? _bodyGrid : _bagGrid;
                if (grid == null) continue;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(grid, screen, null, out var lp))
                    continue;

                int cols = Pack.Bag.ColsOf(r), rows = Pack.Bag.RowsOf(r);
                if (cols <= 0 || rows <= 0) continue;
                float gw = cols * Step - Gap, gh = rows * Step - Gap;

                Vector2 ptrDown = new Vector2(lp.x, -lp.y);
                // 指针在网格矩形（含少量外沿）内才算落在这块格区上
                if (ptrDown.x < -Gap || ptrDown.y < -Gap
                    || ptrDown.x > gw + Gap || ptrDown.y > gh + Gap) continue;

                Vector2 tl = ptrDown - _dragGrab;
                int px = Mathf.Clamp(Mathf.FloorToInt(tl.x / Step), 0, Mathf.Max(cols - _dragSize.x, 0));
                int py = Mathf.Clamp(Mathf.FloorToInt(tl.y / Step), 0, Mathf.Max(rows - _dragSize.y, 0));

                _dropRegion = r;
                _dropPos = new Vector2Int(px, py);
                _dropValid = true;

                bool ok = Pack.Bag.PreviewOk(_dragIdx, _dropPos, r);
                ShowDropHi(grid, ok);

                // 不用 EventSystem 的 RaycastAll：落点已经由几何算出来了，再射线会打到格子里的图标/文字
                break;
            }

            if (!_dropValid && _dropHi != null)
            {
                _dropHi.enabled = false;
                if (_dropHiFill != null) _dropHiFill.enabled = false;
            }
        }

        void ShowDropHi(RectTransform grid, bool ok)
        {
            if (_dropHi == null) return;
            var bs = BlockSize(_dragSize);

            // grid 局部（pivot 左上，y 向下为负）→ canvas 局部（pivot 中心）
            Vector3 world = grid.TransformPoint(new Vector3(_dropPos.x * Step, -_dropPos.y * Step, 0f));
            var canvasRt = (RectTransform)_canvas.transform;
            Vector2 local = canvasRt.InverseTransformPoint(world);

            _dropHi.enabled = true;
            _dropHiFill.enabled = true;
            _dropHi.rectTransform.sizeDelta = bs;
            _dropHi.rectTransform.anchoredPosition = new Vector2(local.x + bs.x * 0.5f, local.y - bs.y * 0.5f);
            _dropHi.color = ok ? new Color(0.45f, 0.82f, 0.40f, 0.95f) : new Color(0.90f, 0.32f, 0.26f, 0.95f);
            _dropHiFill.color = ok ? new Color(0.30f, 0.46f, 0.26f, 0.34f) : new Color(0.52f, 0.16f, 0.14f, 0.34f);
        }

        public void DragEnd(UnityEngine.EventSystems.PointerEventData e)
        {
            if (_ghost != null) _ghost.enabled = false;
            HideDropHi();
            if (_dragIdx < 0) return;

            // 以松手位置重新算一次落点（UpdateDrag 会把高亮重新点亮，算完再灭掉）
            UpdateDrag(e.position);
            HideDropHi();

            int from = _dragIdx;
            int reg = _dropValid ? _dropRegion : -1;
            var pos = _dropPos;
            _dragIdx = -1;
            _dropValid = false;

            if (reg >= 0)
            {
                string err = Pack.Bag.MoveTo(from, pos, reg);
                if (!string.IsNullOrEmpty(err)) Hud.Toast(err);
            }
            else
            {
                // 拖到格子外面 = 取消，东西留在原处
                _selected = -1;
            }
            Rebuild();
        }

        // =========================================================== 右键菜单
        /// <summary>物品块收到右键点击时由 CellDrag 调进来。</summary>
        public void RightClick(int index)
        {
            if (_dragIdx >= 0) return;
            ShowContextMenu(index);
        }

        void ShowContextMenu(int index)
        {
            if (index < 0 || index >= Pack.Bag.Items.Count) return;
            var stack = Pack.Bag.Items[index];
            var def = ItemDb.Get(stack.Id);
            if (def == null) return;

            var labels = new List<string>();
            var acts = new List<System.Action>();

            if (def.Cat == ItemCat.Food)
            {
                labels.Add("使用");
                acts.Add(() => Use(index));
            }
            else if (def.Bandage > 0)
            {
                labels.Add("包扎");
                acts.Add(() => Use(index));
            }

            if (!string.IsNullOrEmpty(def.Equip))
            {
                labels.Add("装备");
                acts.Add(() =>
                {
                    if (Pack.Equip(stack.Id)) Hud.Toast("已装备 " + def.Name);
                    else Hud.Toast("装不上：" + def.Name);
                    Rebuild();
                });
            }

            if (def.HasWeapon)
            {
                labels.Add("绑到快捷栏");
                acts.Add(() => BindHotbar(stack.Id));
            }

            // 一叠超过 1 个才谈得上拆
            if (stack.Count > 1)
            {
                string splitId = stack.Id;
                labels.Add("拆分数量…");
                acts.Add(() =>
                {
                    var dlg = AmountDialog.Ensure(transform);
                    dlg.AskNamed(def.Name, stack.Count, n => SplitStack(splitId, n));
                });
            }

            labels.Add("丢弃");
            acts.Add(() =>
            {
                Pack.Bag.Remove(stack.Id, stack.Count);
                Hud.Toast("丢弃了 " + def.Name);
                Rebuild();
            });

            Vector2 at = Input.mousePosition;
            PopupList.Show(_canvas, at, def.Name, labels,
                           i => { if (i >= 0 && i < acts.Count) acts[i](); });
        }

        void SplitStack(string id, int n)
        {
            if (Pack == null || Pack.Bag == null) return;
            string err = Pack.Bag.SplitById(id, n);
            if (!string.IsNullOrEmpty(err))
            {
                Hud.Toast(err);
                return;
            }
            NarrowEscape.Core.Sfx.Play("ui_click", -11f, 0.05f);
            Hud.Toast($"拆出 {ItemDb.NameOf(id)} ×{n}");
            Rebuild();
        }

        void BindHotbar(string id)
        {            for (int i = 0; i < PlayerInventory.HotbarSlots; i++)
            {
                if (Pack.Bag.Hotbar[i] == id)
                {
                    Pack.SelectSlot(i);
                    Hud.Toast("已在快捷栏 " + (i + 1));
                    return;
                }
            }
            for (int i = 0; i < PlayerInventory.HotbarSlots; i++)
            {
                if (string.IsNullOrEmpty(Pack.Bag.Hotbar[i]))
                {
                    Pack.Bag.Hotbar[i] = id;
                    Pack.SelectSlot(i);
                    Hud.Toast("绑到快捷栏 " + (i + 1));
                    return;
                }
            }
            Pack.Bag.Hotbar[Pack.HotbarIndex] = id;
            Pack.SelectSlot(Pack.HotbarIndex);
            Hud.Toast("替换了快捷栏 " + (Pack.HotbarIndex + 1));
        }

        void Use(int index)
        {
            if (index < 0 || index >= Pack.Bag.Items.Count) return;
            var stack = Pack.Bag.Items[index];
            var def = ItemDb.Get(stack.Id);
            if (def == null) return;

            // 装备
            if (!string.IsNullOrEmpty(def.Equip))
            {
                if (Pack.Equip(stack.Id)) Hud.Toast("已装备 " + def.Name);
                else Hud.Toast("装不上：" + def.Name);
                Rebuild();
                return;
            }

            // 食物 / 水
            if (def.Cat == ItemCat.Food)
            {
                if (Health != null)
                {
                    if (stack.Id == "water" || stack.Id == "soda") Health.Drink(28f);
                    else Health.Eat(24f);
                }
                Pack.Bag.Remove(stack.Id, 1);
                Hud.Toast("用了 " + def.Name);
                Rebuild();
                return;
            }

            // 包扎：处理出血最严重的部位
            if (def.Bandage > 0 && Health != null)
            {
                int worst = -1;
                float most = 0.02f;
                for (int i = 0; i < PlayerHealth.PartCount; i++)
                    if (Health.PartBleed[i] > most) { most = Health.PartBleed[i]; worst = i; }

                if (worst < 0) { Hud.Toast("没有需要处理的伤口"); return; }
                if (Health.BandageWith(worst, stack.Id))
                {
                    Pack.Bag.Remove(stack.Id, 1);
                    Rebuild();
                }
                return;
            }

            // 武器：绑到快捷栏
            if (def.HasWeapon)
            {
                Pack.Bag.HotbarAutobind(stack.Id);
                Hud.Toast("已放入快捷栏：" + def.Name);
                Rebuild();
                return;
            }

            Hud.Toast(def.Name + "：" + def.Desc);
        }

        void UpdateWeight()
        {
            if (Pack == null) return;
            var bag = Pack.Bag;
            float w = bag.Weight();
            float max = Mathf.Max(bag.MaxWeight * bag.ThresholdMult, 0.01f);

            _weightFill.fillAmount = Mathf.Clamp01(w / max);
            _weightFill.color = w > max ? UiKit.Danger : UiKit.Accent;
            _weightText.text = $"负重 {w:F1} / {max:F0} kg"
                               + (w > max ? "  · 超重，移动变慢" : "");
        }

        void UpdateInfo()
        {
            if (_selected < 0 || _selected >= Pack.Bag.Items.Count)
            {
                _infoText.text = _held >= 0 ? "选一个格子放下" : "";
                return;
            }
            var stack = Pack.Bag.Items[_selected];
            var def = ItemDb.Get(stack.Id);
            if (def == null) { _infoText.text = ""; return; }

            string extra = def.HasWeapon
                ? (def.Weapon.Gun
                    ? $"\n伤害 {def.Weapon.Dmg:F0} · 弹匣 {def.Weapon.Mag} · 弹药 {ItemDb.NameOf(def.Weapon.Ammo)}"
                    : $"\n伤害 {def.Weapon.Dmg:F0} · 范围 {def.Weapon.Range:F1}m · 耗体力 {def.Weapon.Stamina:F0}")
                : "";
            _infoText.text = $"{def.Name} ×{stack.Count} · {def.Weight:F2} kg\n{def.Desc}{extra}";
        }

        void Refresh()
        {
            if (IsOpen) Rebuild();
        }
    }

    /// <summary>格子上带的位置信息：拖拽落地时要靠它知道"放到哪个区哪一格"。</summary>
    public sealed class CellMeta : MonoBehaviour
    {
        public int Region;
        public Vector2Int Pos;
    }

    /// <summary>
    /// 格子的拖拽桥。Button 只管点击，拖拽走 EventSystem 的 drag 通道，
    /// 两者能共存：不移动就是点击（点起→点放），移动了就是拖。
    /// </summary>
    public sealed class CellDrag : MonoBehaviour,
        UnityEngine.EventSystems.IBeginDragHandler,
        UnityEngine.EventSystems.IDragHandler,
        UnityEngine.EventSystems.IEndDragHandler,
        UnityEngine.EventSystems.IPointerClickHandler
    {
        public BackpackUi Ui;
        public int Index;
        public int Region;
        public Vector2Int Pos;

        public void OnPointerClick(UnityEngine.EventSystems.PointerEventData e)
        {
            if (e.button != UnityEngine.EventSystems.PointerEventData.InputButton.Right) return;
            if (Ui != null) Ui.RightClick(Index);
        }

        public void OnBeginDrag(UnityEngine.EventSystems.PointerEventData e)
        {
            // 右键不拖拽：右键点按只用来弹菜单
            if (e.button != UnityEngine.EventSystems.PointerEventData.InputButton.Left) return;
            if (Ui != null) Ui.DragBegin(Index, Pos, Region, e.position);
        }

        public void OnDrag(UnityEngine.EventSystems.PointerEventData e)
        {
            if (Ui != null) Ui.DragMove(e);
        }

        public void OnEndDrag(UnityEngine.EventSystems.PointerEventData e)
        {
            if (Ui != null) Ui.DragEnd(e);
        }
    }
}
