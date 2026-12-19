using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.UI
{
    /// <summary>
    /// 身体状况人形图（原 Godot 版 body_panel.gd 的移植）。
    ///
    /// 六个部位各自一个圆角块，按该部位 HP 上色：满 = 半透明墨色，
    /// 越往下越红；出血在伤口旁点一颗血点（越大渗得越快），
    /// 骨折画一个白叉。整块泛绿表示感染。
    ///
    /// Godot 版是 _draw() 纯绘制（不占节点）；uGUI 这边用 6 张 Image +
    /// 少量装饰件，节点数依然很低，而且能吃 CanvasScaler 的缩放。
    /// </summary>
    public sealed class BodyPanel : MonoBehaviour
    {
        // 原版 104×150 设计坐标系（左上角为原点，向下为正）
        const float DesignW = 104f, DesignH = 150f;

        static readonly Color Ink = new Color(0.83f, 0.81f, 0.74f);
        static readonly Color Wound = new Color(0.62f, 0.11f, 0.09f);

        public PlayerHealth Health;

        Image _head, _torso, _armL, _armR, _legL, _legR, _infection;
        Image[] _bleedDots = new Image[6];
        GameObject[] _fractureMarks = new GameObject[6];

        // 出血点锚点（同原版）
        static readonly Vector2[] BleedAnchor =
        {
            new Vector2(64f, 26f), new Vector2(62f, 56f), new Vector2(32f, 60f),
            new Vector2(71f, 60f), new Vector2(45f, 112f), new Vector2(54f, 112f),
        };

        RectTransform _root;
        float _sx = 1f, _sy = 1f;

        void Awake() { Build(); }

        void Build()
        {
            _root = (RectTransform)transform;
            if (_root.sizeDelta.x < 10f)
                _root.sizeDelta = new Vector2(152f, 218f);
            _sx = _root.sizeDelta.x / DesignW;
            _sy = _root.sizeDelta.y / DesignH;

            // 底板
            var box = UiKit.Round(_root, "Box", new Color(0.05f, 0.06f, 0.055f, 0.55f));
            var brt = box.rectTransform;
            brt.anchorMin = Vector2.zero;
            brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero;
            brt.offsetMax = Vector2.zero;

            _head = Part("Head", 39f, 9f, 26f, 26f);
            _torso = Part("Torso", 41f, 38f, 22f, 46f);
            _armL = Part("ArmL", 29f, 40f, 9f, 46f);
            _armR = Part("ArmR", 66f, 40f, 9f, 46f);
            _legL = Part("LegL", 43f, 86f, 9f, 46f);
            _legR = Part("LegR", 52f, 86f, 9f, 46f);

            for (int i = 0; i < 6; i++)
            {
                var dot = UiKit.Round(_root, "Bleed" + i, Wound);
                var rt = dot.rectTransform;
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(6f, 6f);
                rt.anchoredPosition = new Vector2(BleedAnchor[i].x * _sx, -BleedAnchor[i].y * _sy);
                dot.gameObject.SetActive(false);
                _bleedDots[i] = dot;

                var mark = new GameObject("Fx" + i, typeof(RectTransform));
                var mrt = (RectTransform)mark.transform;
                mrt.SetParent(_root, false);
                mrt.anchorMin = new Vector2(0f, 1f);
                mrt.anchorMax = new Vector2(0f, 1f);
                mrt.pivot = new Vector2(0.5f, 0.5f);
                mrt.sizeDelta = new Vector2(11f * _sx, 11f * _sy);
                mrt.anchoredPosition = new Vector2(BleedAnchor[i].x * _sx, -BleedAnchor[i].y * _sy);
                for (int k = 0; k < 2; k++)
                {
                    var bar = UiKit.Round(mrt, "Bar" + k, new Color(0.88f, 0.88f, 0.82f, 0.92f));
                    var brt2 = bar.rectTransform;
                    brt2.anchorMin = Vector2.zero;
                    brt2.anchorMax = Vector2.one;
                    brt2.offsetMin = new Vector2(0f, 4.5f * _sy);
                    brt2.offsetMax = new Vector2(0f, -4.5f * _sy);
                    brt2.localRotation = Quaternion.Euler(0f, 0f, k == 0 ? 45f : -45f);
                }
                mark.SetActive(false);
                _fractureMarks[i] = mark;
            }

            // 感染：整块泛绿，压在部位之上（alpha 很低，不挡读数）
            _infection = UiKit.Round(_root, "Infection", new Color(0.35f, 0.48f, 0.20f, 0f));
            var irt = _infection.rectTransform;
            irt.anchorMin = Vector2.zero;
            irt.anchorMax = Vector2.one;
            irt.offsetMin = Vector2.zero;
            irt.offsetMax = Vector2.zero;
        }

        Image Part(string name, float x, float y, float w, float h)
        {
            var img = UiKit.Round(_root, name, new Color(Ink.r, Ink.g, Ink.b, 0.42f));
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w * _sx, h * _sy);
            rt.anchoredPosition = new Vector2(x * _sx, -y * _sy);
            return img;
        }

        void Update()
        {
            if (Health == null) return;
            if (Mathf.Abs(_root.sizeDelta.x / DesignW - _sx) > 0.01f) Rebuild();

            _head.color = PartColor(Health.PartFraction((int)PlayerHealth.Part.Head), 0.42f);
            _torso.color = PartColor(Health.PartFraction((int)PlayerHealth.Part.Torso), 0.42f);
            _armL.color = PartColor(Health.PartFraction((int)PlayerHealth.Part.LArm), 0.42f);
            _armR.color = PartColor(Health.PartFraction((int)PlayerHealth.Part.RArm), 0.42f);
            _legL.color = PartColor(Health.PartFraction((int)PlayerHealth.Part.LLeg), 0.42f);
            _legR.color = PartColor(Health.PartFraction((int)PlayerHealth.Part.RLeg), 0.42f);

            for (int i = 0; i < 6; i++)
            {
                float bleed = Health.PartBleed[i];
                bool showBleed = bleed > 0.02f;
                if (_bleedDots[i].gameObject.activeSelf != showBleed)
                    _bleedDots[i].gameObject.SetActive(showBleed);
                if (showBleed)
                {
                    float r = (2.2f + Mathf.Clamp(bleed, 0f, 2f) * 1.5f) * _sx;
                    _bleedDots[i].rectTransform.sizeDelta = new Vector2(r * 2f, r * 2f);
                }

                bool frac = Health.PartFracture[i];
                if (_fractureMarks[i].activeSelf != frac) _fractureMarks[i].SetActive(frac);
            }

            float inf = Mathf.Clamp01(Health.Infection / 100f) * 0.30f;
            var c = _infection.color;
            _infection.color = new Color(c.r, c.g, c.b, inf);
        }

        void Rebuild()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
                Destroy(transform.GetChild(i).gameObject);
            Build();
        }

        /// <summary>满血几乎透明，越伤越红 —— 一眼能看出哪块"废了"。</summary>
        static Color PartColor(float f, float fullAlpha)
        {
            float v = Mathf.Clamp01(f);
            if (v > 0.98f) return new Color(Ink.r, Ink.g, Ink.b, fullAlpha);

            var hot = new Color(0.72f, 0.16f, 0.13f, 0.85f);
            var warm = new Color(0.78f, 0.55f, 0.22f, 0.75f);
            if (v < 0.5f) return Color.Lerp(hot, warm, v / 0.5f);
            return Color.Lerp(warm, new Color(Ink.r, Ink.g, Ink.b, 0.60f), (v - 0.5f) / 0.5f);
        }
    }
}
