using NarrowEscape.World;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 载具仪表盘：屏幕下方一条《僵尸毁灭工程》风格的控制台。
    /// 左速度 + 中挡位 + 右三行（引擎 / 车锁 / 车况）+ 底部提示。
    /// 原版 vehicle_hud.gd 全 _draw 自绘；Unity 版用 uGUI 拼出来，同样全关射线。
    /// </summary>
    public sealed class VehicleHud : MonoBehaviour
    {
        const float W = 536f, H = 148f;

        public Vehicle Vehicle { get; private set; }

        Canvas _canvas;
        GameObject _panel;
        Text _speed, _unit, _gear, _gearLabel, _engineLabel, _engineText, _lockLabel, _lockText;
        Text _hpLabel, _hpPct, _hint, _kills;
        Image _engineDot, _lockDot, _hpFill;

        void Awake()
        {
            _canvas = UiKit.Canvas("UI_VehicleHud", 105);
            _canvas.transform.SetParent(transform, false);
            Build();
            _panel.SetActive(false);
        }

        void Build()
        {
            var root = _canvas.transform;
            var rt = UiKit.Rect(root, "Panel", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                                new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(W, H));
            _panel = rt.gameObject;
            var bg = rt.gameObject.AddComponent<Image>();
            bg.sprite = UiKit.RoundSprite;
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.048f, 0.052f, 0.056f, 0.93f);
            bg.raycastTarget = false;

            // 速度数字 + 单位（表盘位）
            _speed = UiKit.Label(rt, "Speed", "0", 30, UiKit.Text, TextAnchor.MiddleCenter);
            _speed.rectTransform.anchorMin = new Vector2(0f, 1f);
            _speed.rectTransform.anchorMax = new Vector2(0f, 1f);
            _speed.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _speed.rectTransform.anchoredPosition = new Vector2(84f, -60f);
            _speed.rectTransform.sizeDelta = new Vector2(120f, 40f);

            _unit = UiKit.Label(rt, "Unit", "km/h", 11, UiKit.TextDim, TextAnchor.MiddleCenter);
            _unit.rectTransform.anchorMin = new Vector2(0f, 1f);
            _unit.rectTransform.anchorMax = new Vector2(0f, 1f);
            _unit.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _unit.rectTransform.anchoredPosition = new Vector2(84f, -94f);
            _unit.rectTransform.sizeDelta = new Vector2(100f, 16f);

            // 挡位
            var gearBox = UiKit.Round(rt, "GearBox", new Color(0.10f, 0.11f, 0.115f, 0.95f));
            gearBox.rectTransform.anchorMin = new Vector2(0f, 1f);
            gearBox.rectTransform.anchorMax = new Vector2(0f, 1f);
            gearBox.rectTransform.pivot = new Vector2(0f, 1f);
            gearBox.rectTransform.anchoredPosition = new Vector2(168f, -26f);
            gearBox.rectTransform.sizeDelta = new Vector2(46f, 46f);

            _gear = UiKit.Label(gearBox.rectTransform, "Gear", "P", 26, UiKit.TextDim, TextAnchor.MiddleCenter);
            _gear.rectTransform.anchorMin = Vector2.zero;
            _gear.rectTransform.anchorMax = Vector2.one;
            _gear.rectTransform.offsetMin = Vector2.zero;
            _gear.rectTransform.offsetMax = Vector2.zero;

            _gearLabel = UiKit.Label(rt, "GearLabel", "挡位", 10, UiKit.TextDim, TextAnchor.MiddleCenter);
            _gearLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
            _gearLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            _gearLabel.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _gearLabel.rectTransform.anchoredPosition = new Vector2(191f, -84f);
            _gearLabel.rectTransform.sizeDelta = new Vector2(60f, 16f);

            // 右三行
            const float x0 = 232f, xv = 292f;
            _engineLabel = RowLabel(rt, "引擎", x0, 40f);
            _engineDot = Dot(rt, xv + 4f, 35f);
            _engineText = RowValue(rt, xv + 15f, 40f);

            _lockLabel = RowLabel(rt, "车锁", x0, 70f);
            _lockDot = Dot(rt, xv + 4f, 65f);
            _lockText = RowValue(rt, xv + 15f, 70f);

            _hpLabel = RowLabel(rt, "车况", x0, 100f);
            _hpFill = UiKit.Bar(rt, "HpBar", UiKit.Good, new Vector2(196f, 9f), out var hpRoot);
            hpRoot.anchorMin = new Vector2(0f, 1f);
            hpRoot.anchorMax = new Vector2(0f, 1f);
            hpRoot.pivot = new Vector2(0f, 1f);
            hpRoot.anchoredPosition = new Vector2(xv, -89f);

            _hpPct = UiKit.Label(rt, "HpPct", "100%", 13, UiKit.Text, TextAnchor.UpperLeft);
            _hpPct.rectTransform.anchorMin = new Vector2(0f, 1f);
            _hpPct.rectTransform.anchorMax = new Vector2(0f, 1f);
            _hpPct.rectTransform.pivot = new Vector2(0f, 1f);
            _hpPct.rectTransform.anchoredPosition = new Vector2(xv + 196f + 8f, -99f);
            _hpPct.rectTransform.sizeDelta = new Vector2(70f, 20f);

            // 底部提示
            _hint = UiKit.Label(rt, "Hint", "W/S 油门·刹车   A/D 转向   I 引擎   L 车锁   E 下车", 11,
                                UiKit.TextDim, TextAnchor.UpperLeft);
            _hint.rectTransform.anchorMin = new Vector2(0f, 0f);
            _hint.rectTransform.anchorMax = new Vector2(0f, 0f);
            _hint.rectTransform.pivot = new Vector2(0f, 0f);
            _hint.rectTransform.anchoredPosition = new Vector2(20f, 8f);
            _hint.rectTransform.sizeDelta = new Vector2(430f, 20f);

            _kills = UiKit.Label(rt, "Kills", "", 11, new Color(0.72f, 0.44f, 0.36f, 0.9f), TextAnchor.UpperRight);
            _kills.rectTransform.anchorMin = new Vector2(1f, 0f);
            _kills.rectTransform.anchorMax = new Vector2(1f, 0f);
            _kills.rectTransform.pivot = new Vector2(1f, 0f);
            _kills.rectTransform.anchoredPosition = new Vector2(-18f, 8f);
            _kills.rectTransform.sizeDelta = new Vector2(180f, 20f);
        }

        static Text RowLabel(Transform parent, string s, float x, float y)
        {
            var t = UiKit.Label(parent, "L_" + s, s, 12, UiKit.TextDim, TextAnchor.UpperLeft);
            t.rectTransform.anchorMin = new Vector2(0f, 1f);
            t.rectTransform.anchorMax = new Vector2(0f, 1f);
            t.rectTransform.pivot = new Vector2(0f, 1f);
            t.rectTransform.anchoredPosition = new Vector2(x, -y);
            t.rectTransform.sizeDelta = new Vector2(60f, 18f);
            return t;
        }

        static Text RowValue(Transform parent, float x, float y)
        {
            var t = UiKit.Label(parent, "V", "", 15, UiKit.Text, TextAnchor.UpperLeft);
            t.rectTransform.anchorMin = new Vector2(0f, 1f);
            t.rectTransform.anchorMax = new Vector2(0f, 1f);
            t.rectTransform.pivot = new Vector2(0f, 1f);
            t.rectTransform.anchoredPosition = new Vector2(x, -y);
            t.rectTransform.sizeDelta = new Vector2(140f, 20f);
            return t;
        }

        static Image Dot(Transform parent, float x, float y)
        {
            var img = UiKit.Image(parent, "Dot", UiKit.TextDim);
            img.rectTransform.anchorMin = new Vector2(0f, 1f);
            img.rectTransform.anchorMax = new Vector2(0f, 1f);
            img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            img.rectTransform.anchoredPosition = new Vector2(x, -y);
            img.rectTransform.sizeDelta = new Vector2(8f, 8f);
            return img;
        }

        // --------------------------------------------------------------- 对外
        public void Bind(Vehicle v)
        {
            Vehicle = v;
            if (_panel != null) _panel.SetActive(v != null);
        }

        public void Clear()
        {
            Vehicle = null;
            if (_panel != null) _panel.SetActive(false);
        }

        void Update()
        {
            if (Vehicle == null)
            {
                if (_panel.activeSelf) _panel.SetActive(false);
                return;
            }
            if (!_panel.activeSelf) _panel.SetActive(true);

            _speed.text = Mathf.RoundToInt(Vehicle.SpeedKmh).ToString();
            _gear.text = Vehicle.GearText;
            _gear.color = Vehicle.EngineOn ? UiKit.Accent : UiKit.TextDim;

            bool broken = Vehicle.EngineBroken || Vehicle.IsWrecked;
            _engineDot.color = broken ? UiKit.Danger : (Vehicle.EngineOn ? UiKit.Good : UiKit.TextDim);
            _engineText.text = Vehicle.EngineStateText;

            _lockDot.color = Vehicle.Locked ? UiKit.Accent : UiKit.TextDim;
            _lockText.text = Vehicle.LockStateText;
            _lockText.color = Vehicle.Locked ? UiKit.Text : UiKit.TextDim;

            float r = Vehicle.HpRatio;
            _hpFill.fillAmount = r;
            _hpFill.color = r < 0.22f ? UiKit.Danger
                          : r < 0.5f ? new Color(0.88f, 0.70f, 0.32f)
                          : UiKit.Good;
            _hpPct.text = Mathf.RoundToInt(r * 100f) + "%";

            _kills.text = Vehicle.RamKills > 0 ? "已撞倒 " + Vehicle.RamKills : "";
        }
    }
}
