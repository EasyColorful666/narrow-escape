using System.Collections.Generic;
using System.Text;
using NarrowEscape.Items;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 制作面板（C 开关）：把 ItemDb.Recipes 全部列出来，材料够的显示绿色、不够的红色，
    /// 点一下直接做。之前配方表只有数据没有入口，等于白写。
    /// </summary>
    public sealed class CraftPanel : MonoBehaviour
    {
        public PlayerInventory Pack;
        public PlayerHealth Health;

        sealed class Row
        {
            public int Index;
            public Image Bg;
            public Text Name;
            public Text Cost;
        }

        Canvas _canvas;
        GameObject _panel;
        readonly List<Row> _rows = new List<Row>();
        bool _built;
        bool _open;

        void Awake()
        {
            EnsureUi();
        }

        void OnDestroy()
        {
            if (Pack != null) Pack.Changed -= Refresh;
            if (_open) UI.UiFocus.Pop();
        }

        void Start()
        {
            if (Pack != null) Pack.Changed += Refresh;
        }

        void EnsureUi()
        {
            if (_built) return;
            _built = true;
            _canvas = UiKit.Canvas("UI_Craft", 125);
            _canvas.transform.SetParent(transform, false);

            var dim = UiKit.Dim(_canvas.transform, 0.55f);
            dim.raycastTarget = true;

            var panel = UiKit.Panel(_canvas.transform, "CraftPanel", new Vector2(980f, 700f));
            _panel = panel.gameObject;

            var title = UiKit.Label(panel, "Title", "制 作", 26, UiKit.Text, TextAnchor.UpperLeft);
            title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(24f, -18f);
            title.rectTransform.sizeDelta = new Vector2(200f, 34f);

            var hint = UiKit.Label(panel, "Hint", "[C] 关闭 · 点一下制作 · 灰色 = 材料不够", 13,
                                   UiKit.TextDim, TextAnchor.UpperRight);
            hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(1f, 1f);
            hint.rectTransform.pivot = new Vector2(1f, 1f);
            hint.rectTransform.anchoredPosition = new Vector2(-24f, -24f);
            hint.rectTransform.sizeDelta = new Vector2(460f, 24f);

            const float colW = 456f, rowH = 34f, gapY = 2f, gapX = 16f, x0 = 24f, y0 = -66f;
            int n = ItemDb.Recipes.Count;
            int perCol = Mathf.CeilToInt(n / 2f);
            for (int i = 0; i < n; i++)
            {
                int col = i / perCol, row = i % perCol;
                var rt = UiKit.Rect(panel, "Row" + i, new Vector2(0f, 1f), new Vector2(0f, 1f),
                                    new Vector2(0f, 1f),
                                    new Vector2(x0 + col * (colW + gapX), y0 - row * (rowH + gapY)),
                                    new Vector2(colW, rowH));
                var bg = rt.gameObject.AddComponent<Image>();
                bg.sprite = UiKit.RoundSprite;
                bg.type = Image.Type.Sliced;
                bg.color = new Color(1f, 1f, 1f, 0.055f);
                bg.raycastTarget = true;

                var btn = rt.gameObject.AddComponent<Button>();
                btn.targetGraphic = bg;
                var cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.5f, 1.42f, 1.25f, 1f);
                cb.pressedColor = new Color(0.76f, 0.72f, 0.64f, 1f);
                cb.fadeDuration = 0.05f;
                btn.colors = cb;
                int idx = i;
                btn.onClick.AddListener(() => Craft(idx));

                var name = UiKit.Label(rt, "Name", "", 15, UiKit.Text, TextAnchor.MiddleLeft);
                name.rectTransform.anchorMin = name.rectTransform.anchorMax = new Vector2(0f, 1f);
                name.rectTransform.pivot = new Vector2(0f, 1f);
                name.rectTransform.anchoredPosition = new Vector2(10f, -6f);
                name.rectTransform.sizeDelta = new Vector2(150f, 22f);

                var cost = UiKit.Label(rt, "Cost", "", 12, UiKit.TextDim, TextAnchor.MiddleRight);
                cost.rectTransform.anchorMin = cost.rectTransform.anchorMax = new Vector2(1f, 1f);
                cost.rectTransform.pivot = new Vector2(1f, 1f);
                cost.rectTransform.anchoredPosition = new Vector2(-10f, -7f);
                cost.rectTransform.sizeDelta = new Vector2(colW - 172f, 20f);

                _rows.Add(new Row { Index = i, Bg = bg, Name = name, Cost = cost });
            }

            _panel.SetActive(false);
        }

        // =========================================================== 开关
        public void Open()
        {
            if (_open) return;
            if (Health != null && Health.IsDead) return;
            if (UI.UiFocus.Blocking) return;
            EnsureUi();
            _open = true;
            _panel.SetActive(true);
            UI.UiFocus.Push();
            Refresh();
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            if (_panel != null) _panel.SetActive(false);
            UI.UiFocus.Pop();
        }

        void Update()
        {
            if (Health != null && (Health.IsDead || Health.IsDowned))
            {
                if (_open) Close();
                return;
            }
            if (Input.GetKeyDown(KeyCode.C) && !UI.UiFocus.Blocking) Open();
            else if (_open && Input.GetKeyDown(KeyCode.C)) Close();
            else if (_open && Input.GetKeyDown(KeyCode.Escape)) Close();
        }

        // =========================================================== 刷新 / 制作
        void Refresh()
        {
            if (!_open) return;
            for (int r = 0; r < _rows.Count; r++)
            {
                var row = _rows[r];
                var recipe = ItemDb.Recipes[row.Index];
                var def = ItemDb.Get(recipe.Out);
                string nm = def != null ? def.Name : recipe.Out;
                UiKit.SetText(row.Name, recipe.Count > 1 ? $"{nm} ×{recipe.Count}" : nm);

                bool ok = Pack != null;
                var sb = new StringBuilder();
                for (int c = 0; c < recipe.Cost.Length; c++)
                {
                    var ing = recipe.Cost[c];
                    int have = Pack != null ? Pack.Bag.CountOf(ing.Id) : 0;
                    if (have < ing.Count) ok = false;
                    if (c > 0) sb.Append("  ");
                    sb.Append(ItemDb.NameOf(ing.Id)).Append('×').Append(ing.Count);
                }
                UiKit.SetText(row.Cost, sb.ToString());
                row.Name.color = ok ? UiKit.Text : new Color(0.62f, 0.62f, 0.60f, 0.9f);
                row.Cost.color = ok ? UiKit.Good : new Color(0.80f, 0.42f, 0.36f, 0.95f);
                row.Bg.color = ok ? new Color(1f, 1f, 1f, 0.075f) : new Color(1f, 1f, 1f, 0.035f);
            }
        }

        void Craft(int index)
        {
            if (Pack == null || index < 0 || index >= ItemDb.Recipes.Count) return;
            var recipe = ItemDb.Recipes[index];
            string err = Pack.Craft(index);
            if (!string.IsNullOrEmpty(err))
            {
                Hud.Toast(err);
                return;
            }
            var skills = Pack.GetComponent<NarrowEscape.Player.Skills>();
            if (skills != null) skills.AddXp("crafting", 14f);
            var def = ItemDb.Get(recipe.Out);
            string nm = def != null ? def.Name : recipe.Out;
            Hud.Toast("制作完成：" + nm + (recipe.Count > 1 ? " ×" + recipe.Count : ""));
            Refresh();
        }
    }
}
