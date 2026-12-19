using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Items
{
    /// <summary>
    /// 物品图标贴图：全程序化生成，不依赖任何美术资源文件（原 item_icons.gd 的移植）。
    ///
    /// 用有向距离场（SDF）描形状 —— 胶囊、圆、带旋转的方块、环 —— 再按 1px
    /// 抗锯齿合成到 64×64 的 RGBA 图上，最后压一层竖向明暗和细颗粒，
    /// 看起来像手绘小图标。第一次用到某个物品时才生成，之后走静态缓存。
    ///
    /// 坐标约定：形状表里的 p 是 0..1 的**屏幕坐标（左上原点，y 向下）**，
    /// 和 Godot 版完全一致，方便逐条对照。Unity 的 Texture2D 原点在左下，
    /// 所以采样时把 y 翻一下（见 Render 里的 p.y = 1 - ...），图不会上下颠倒。
    /// </summary>
    public static class ItemIcons
    {
        const int S = 64;

        static readonly Dictionary<string, Texture2D> _cache = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>();

        /// <summary>uGUI 的 Image 要 Sprite；精灵也缓存，别每次都 Create。</summary>
        public static Sprite SpriteOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_sprites.TryGetValue(id, out var sp) && sp != null) return sp;
            var tex = Icon(id);
            if (tex == null) return null;
            sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            sp.name = "icon_" + id;
            _sprites[id] = sp;
            return sp;
        }

        /// <summary>取图标；同一个 id 只画一次。</summary>
        public static Texture2D Icon(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_cache.TryGetValue(id, out var hit) && hit != null) return hit;
            var tex = Render(Shapes(id));
            _cache[id] = tex;
            return tex;
        }

        enum Kind { Cap, Cir, Box, Ring }

        struct Shape
        {
            public Kind K;
            public Color C;
            public Vector2 A, B, P, Half;
            public float R, W, Rot;
        }

        static Shape Cap(Color c, Vector2 a, Vector2 b, float r)
        {
            return new Shape { K = Kind.Cap, C = c, A = a, B = b, R = r };
        }

        static Shape Cir(Color c, Vector2 p, float r)
        {
            return new Shape { K = Kind.Cir, C = c, P = p, R = r };
        }

        static Shape Box(Color c, Vector2 p, Vector2 half, float rot)
        {
            return new Shape { K = Kind.Box, C = c, P = p, Half = half, Rot = rot };
        }

        static Shape Ring(Color c, Vector2 p, float r, float w)
        {
            return new Shape { K = Kind.Ring, C = c, P = p, R = r, W = w };
        }

        // =========================================================== 物品外形
        static Shape[] Shapes(string id)
        {
            switch (id)
            {
                case "rag":
                    return new[]
                    {
                        Cap(new Color(0.74f, 0.68f, 0.55f), new Vector2(0.20f, 0.34f), new Vector2(0.78f, 0.42f), 0.085f),
                        Cap(new Color(0.62f, 0.56f, 0.44f), new Vector2(0.22f, 0.60f), new Vector2(0.80f, 0.52f), 0.070f),
                        Cap(new Color(0.50f, 0.44f, 0.34f), new Vector2(0.34f, 0.29f), new Vector2(0.37f, 0.44f), 0.014f),
                    };

                case "gauze":
                    return new[]
                    {
                        Cir(new Color(0.80f, 0.82f, 0.78f), new Vector2(0.50f, 0.52f), 0.29f),
                        Cir(new Color(0.94f, 0.95f, 0.91f), new Vector2(0.50f, 0.52f), 0.21f),
                        Cap(new Color(0.78f, 0.80f, 0.76f), new Vector2(0.34f, 0.52f), new Vector2(0.66f, 0.52f), 0.011f),
                        Cap(new Color(0.78f, 0.80f, 0.76f), new Vector2(0.50f, 0.36f), new Vector2(0.50f, 0.68f), 0.011f),
                    };

                case "bandage":
                    return new[]
                    {
                        Cir(new Color(0.82f, 0.76f, 0.62f), new Vector2(0.50f, 0.55f), 0.28f),
                        Cir(new Color(0.92f, 0.87f, 0.75f), new Vector2(0.50f, 0.55f), 0.19f),
                        Box(new Color(0.72f, 0.24f, 0.20f), new Vector2(0.50f, 0.34f), new Vector2(0.10f, 0.032f), 0f),
                        Box(new Color(0.72f, 0.24f, 0.20f), new Vector2(0.50f, 0.34f), new Vector2(0.032f, 0.10f), 0f),
                    };

                case "cloth":
                    return new[]
                    {
                        Box(new Color(0.50f, 0.44f, 0.36f), new Vector2(0.50f, 0.50f), new Vector2(0.27f, 0.20f), 0.06f),
                        Box(new Color(0.64f, 0.56f, 0.46f), new Vector2(0.50f, 0.41f), new Vector2(0.26f, 0.075f), 0.06f),
                        Cap(new Color(0.40f, 0.35f, 0.28f), new Vector2(0.24f, 0.62f), new Vector2(0.76f, 0.58f), 0.011f),
                    };

                case "plank":
                    return new[]
                    {
                        Box(new Color(0.66f, 0.48f, 0.28f), new Vector2(0.50f, 0.38f), new Vector2(0.38f, 0.10f), 0f),
                        Box(new Color(0.60f, 0.43f, 0.25f), new Vector2(0.50f, 0.62f), new Vector2(0.38f, 0.10f), 0f),
                        Cap(new Color(0.44f, 0.31f, 0.18f), new Vector2(0.16f, 0.36f), new Vector2(0.84f, 0.37f), 0.008f),
                        Cap(new Color(0.44f, 0.31f, 0.18f), new Vector2(0.18f, 0.60f), new Vector2(0.82f, 0.61f), 0.008f),
                    };

                case "scrap":
                    return new[]
                    {
                        Box(new Color(0.52f, 0.54f, 0.57f), new Vector2(0.46f, 0.54f), new Vector2(0.28f, 0.22f), 0.24f),
                        Box(new Color(0.64f, 0.66f, 0.69f), new Vector2(0.58f, 0.43f), new Vector2(0.19f, 0.12f), -0.35f),
                        Cir(new Color(0.52f, 0.32f, 0.20f), new Vector2(0.62f, 0.63f), 0.055f),
                    };

                case "stone":
                    return new[]
                    {
                        Cir(new Color(0.49f, 0.49f, 0.46f), new Vector2(0.47f, 0.57f), 0.26f),
                        Cir(new Color(0.58f, 0.58f, 0.54f), new Vector2(0.60f, 0.46f), 0.19f),
                        Box(new Color(0.68f, 0.68f, 0.63f), new Vector2(0.42f, 0.42f), new Vector2(0.10f, 0.045f), -0.35f),
                    };

                case "nail":
                case "nails":
                    return new[]
                    {
                        Cir(new Color(0.60f, 0.62f, 0.64f), new Vector2(0.33f, 0.27f), 0.050f),
                        Cap(new Color(0.68f, 0.70f, 0.72f), new Vector2(0.34f, 0.30f), new Vector2(0.60f, 0.70f), 0.026f),
                        Cir(new Color(0.60f, 0.62f, 0.64f), new Vector2(0.52f, 0.28f), 0.045f),
                        Cap(new Color(0.68f, 0.70f, 0.72f), new Vector2(0.53f, 0.31f), new Vector2(0.76f, 0.66f), 0.024f),
                        Cir(new Color(0.60f, 0.62f, 0.64f), new Vector2(0.22f, 0.43f), 0.042f),
                        Cap(new Color(0.68f, 0.70f, 0.72f), new Vector2(0.23f, 0.46f), new Vector2(0.44f, 0.74f), 0.022f),
                    };

                case "tape":
                    return new[]
                    {
                        Ring(new Color(0.80f, 0.70f, 0.42f), new Vector2(0.46f, 0.48f), 0.26f, 0.09f),
                        Cir(new Color(0.20f, 0.18f, 0.14f), new Vector2(0.46f, 0.48f), 0.14f),
                        Cap(new Color(0.72f, 0.63f, 0.38f), new Vector2(0.60f, 0.66f), new Vector2(0.86f, 0.82f), 0.045f),
                    };

                case "wire":
                    return new[]
                    {
                        Ring(new Color(0.62f, 0.63f, 0.66f), new Vector2(0.48f, 0.48f), 0.24f, 0.030f),
                        Ring(new Color(0.54f, 0.55f, 0.58f), new Vector2(0.48f, 0.48f), 0.145f, 0.030f),
                        Cap(new Color(0.62f, 0.63f, 0.66f), new Vector2(0.66f, 0.66f), new Vector2(0.86f, 0.84f), 0.030f),
                    };

                case "canned":
                    return new[]
                    {
                        Box(new Color(0.60f, 0.62f, 0.64f), new Vector2(0.50f, 0.52f), new Vector2(0.16f, 0.27f), 0f),
                        Box(new Color(0.66f, 0.33f, 0.26f), new Vector2(0.50f, 0.52f), new Vector2(0.163f, 0.11f), 0f),
                        Box(new Color(0.74f, 0.76f, 0.78f), new Vector2(0.50f, 0.27f), new Vector2(0.155f, 0.028f), 0f),
                    };

                case "biscuit":
                    return new[]
                    {
                        Box(new Color(0.80f, 0.68f, 0.46f), new Vector2(0.50f, 0.52f), new Vector2(0.25f, 0.22f), 0.05f),
                        Cir(new Color(0.58f, 0.46f, 0.30f), new Vector2(0.42f, 0.44f), 0.033f),
                        Cir(new Color(0.58f, 0.46f, 0.30f), new Vector2(0.58f, 0.44f), 0.033f),
                        Cir(new Color(0.58f, 0.46f, 0.30f), new Vector2(0.42f, 0.60f), 0.033f),
                        Cir(new Color(0.58f, 0.46f, 0.30f), new Vector2(0.58f, 0.60f), 0.033f),
                    };

                case "water":
                    return new[]
                    {
                        Box(new Color(0.36f, 0.60f, 0.68f), new Vector2(0.50f, 0.58f), new Vector2(0.13f, 0.24f), 0f),
                        Box(new Color(0.32f, 0.54f, 0.62f), new Vector2(0.50f, 0.33f), new Vector2(0.055f, 0.07f), 0f),
                        Box(new Color(0.30f, 0.42f, 0.46f), new Vector2(0.50f, 0.235f), new Vector2(0.075f, 0.035f), 0f),
                        Box(new Color(0.86f, 0.88f, 0.84f), new Vector2(0.50f, 0.60f), new Vector2(0.132f, 0.07f), 0f),
                    };

                case "soda":
                    return new[]
                    {
                        Box(new Color(0.70f, 0.30f, 0.26f), new Vector2(0.50f, 0.52f), new Vector2(0.14f, 0.26f), 0f),
                        Box(new Color(0.80f, 0.82f, 0.84f), new Vector2(0.50f, 0.52f), new Vector2(0.142f, 0.055f), 0f),
                        Box(new Color(0.76f, 0.78f, 0.80f), new Vector2(0.50f, 0.27f), new Vector2(0.135f, 0.028f), 0f),
                    };

                case "dagger":
                    return new[]
                    {
                        Cap(new Color(0.74f, 0.76f, 0.80f), new Vector2(0.32f, 0.72f), new Vector2(0.72f, 0.28f), 0.045f),
                        Cap(new Color(0.92f, 0.94f, 0.97f), new Vector2(0.62f, 0.38f), new Vector2(0.72f, 0.28f), 0.018f),
                        Box(new Color(0.34f, 0.30f, 0.26f), new Vector2(0.35f, 0.67f), new Vector2(0.095f, 0.022f), -0.79f),
                        Cap(new Color(0.30f, 0.24f, 0.18f), new Vector2(0.30f, 0.76f), new Vector2(0.19f, 0.88f), 0.045f),
                    };

                case "axe":
                    return new[]
                    {
                        Cap(new Color(0.52f, 0.38f, 0.22f), new Vector2(0.30f, 0.84f), new Vector2(0.64f, 0.30f), 0.042f),
                        Box(new Color(0.58f, 0.60f, 0.63f), new Vector2(0.66f, 0.27f), new Vector2(0.13f, 0.085f), -0.65f),
                        Box(new Color(0.82f, 0.84f, 0.88f), new Vector2(0.735f, 0.205f), new Vector2(0.045f, 0.055f), -0.65f),
                    };

                case "hammer":
                    return new[]
                    {
                        Cap(new Color(0.52f, 0.38f, 0.22f), new Vector2(0.30f, 0.84f), new Vector2(0.60f, 0.32f), 0.040f),
                        Box(new Color(0.50f, 0.50f, 0.47f), new Vector2(0.62f, 0.29f), new Vector2(0.14f, 0.11f), -0.65f),
                        Cap(new Color(0.62f, 0.54f, 0.38f), new Vector2(0.55f, 0.35f), new Vector2(0.68f, 0.23f), 0.013f),
                    };

                case "pistol":
                    return new[]
                    {
                        Box(new Color(0.40f, 0.43f, 0.48f), new Vector2(0.52f, 0.34f), new Vector2(0.28f, 0.072f), 0f),
                        Box(new Color(0.28f, 0.30f, 0.34f), new Vector2(0.58f, 0.43f), new Vector2(0.20f, 0.042f), 0f),
                        Box(new Color(0.36f, 0.27f, 0.20f), new Vector2(0.34f, 0.60f), new Vector2(0.072f, 0.145f), 0.24f),
                        Cir(new Color(0.74f, 0.76f, 0.80f), new Vector2(0.79f, 0.34f), 0.032f),
                        Ring(new Color(0.30f, 0.32f, 0.36f), new Vector2(0.42f, 0.50f), 0.055f, 0.016f),
                    };

                case "shotgun":
                    return new[]
                    {
                        Cap(new Color(0.36f, 0.38f, 0.42f), new Vector2(0.18f, 0.30f), new Vector2(0.86f, 0.30f), 0.026f),
                        Cap(new Color(0.34f, 0.36f, 0.40f), new Vector2(0.40f, 0.40f), new Vector2(0.80f, 0.40f), 0.022f),
                        Box(new Color(0.46f, 0.32f, 0.20f), new Vector2(0.60f, 0.44f), new Vector2(0.085f, 0.075f), 0f),
                        Box(new Color(0.40f, 0.28f, 0.17f), new Vector2(0.20f, 0.46f), new Vector2(0.115f, 0.085f), 0.42f),
                        Cir(new Color(0.20f, 0.20f, 0.22f), new Vector2(0.88f, 0.30f), 0.030f),
                    };

                case "m416":
                    // AR 平台侧视：伸缩托 → 机匣 → 护木 → 枪管，顶部一条通长导轨，
                    // 下方挂微弯弹匣和手枪握把。这几个件凑齐就认得出来是 M416 那一类。
                    return new[]
                    {
                        Box(new Color(0.24f, 0.24f, 0.25f), new Vector2(0.135f, 0.420f), new Vector2(0.060f, 0.042f), 0f),
                        Box(new Color(0.30f, 0.31f, 0.33f), new Vector2(0.082f, 0.420f), new Vector2(0.016f, 0.056f), 0f),
                        Cap(new Color(0.30f, 0.31f, 0.33f), new Vector2(0.175f, 0.400f), new Vector2(0.240f, 0.400f), 0.020f),
                        Box(new Color(0.30f, 0.31f, 0.33f), new Vector2(0.315f, 0.395f), new Vector2(0.085f, 0.037f), 0f),
                        Box(new Color(0.26f, 0.27f, 0.29f), new Vector2(0.305f, 0.436f), new Vector2(0.070f, 0.022f), 0f),
                        Box(new Color(0.24f, 0.24f, 0.25f), new Vector2(0.316f, 0.520f), new Vector2(0.030f, 0.058f), 0.20f),
                        Box(new Color(0.22f, 0.22f, 0.23f), new Vector2(0.300f, 0.610f), new Vector2(0.026f, 0.040f), 0.36f),
                        Box(new Color(0.24f, 0.24f, 0.25f), new Vector2(0.240f, 0.540f), new Vector2(0.026f, 0.048f), -0.32f),
                        Box(new Color(0.26f, 0.27f, 0.29f), new Vector2(0.545f, 0.400f), new Vector2(0.140f, 0.036f), 0f),
                        Cap(new Color(0.36f, 0.38f, 0.41f), new Vector2(0.680f, 0.400f), new Vector2(0.872f, 0.400f), 0.018f),
                        Box(new Color(0.36f, 0.38f, 0.41f), new Vector2(0.884f, 0.400f), new Vector2(0.022f, 0.026f), 0f),
                        Box(new Color(0.30f, 0.31f, 0.33f), new Vector2(0.660f, 0.330f), new Vector2(0.010f, 0.020f), 0f),
                        Box(new Color(0.30f, 0.31f, 0.33f), new Vector2(0.335f, 0.330f), new Vector2(0.016f, 0.016f), 0f),
                        Box(new Color(0.40f, 0.41f, 0.44f), new Vector2(0.450f, 0.352f), new Vector2(0.245f, 0.009f), 0f),
                    };

                case "ammo_9mm":
                    return new[]
                    {
                        Cap(new Color(0.74f, 0.62f, 0.32f), new Vector2(0.38f, 0.74f), new Vector2(0.38f, 0.36f), 0.042f),
                        Cir(new Color(0.62f, 0.52f, 0.28f), new Vector2(0.38f, 0.29f), 0.052f),
                        Cap(new Color(0.80f, 0.67f, 0.35f), new Vector2(0.54f, 0.76f), new Vector2(0.54f, 0.40f), 0.042f),
                        Cir(new Color(0.66f, 0.55f, 0.30f), new Vector2(0.54f, 0.33f), 0.052f),
                        Cap(new Color(0.70f, 0.58f, 0.30f), new Vector2(0.70f, 0.78f), new Vector2(0.70f, 0.44f), 0.040f),
                        Cir(new Color(0.58f, 0.48f, 0.26f), new Vector2(0.70f, 0.37f), 0.048f),
                    };

                case "ammo_shell":
                    return new[]
                    {
                        Box(new Color(0.72f, 0.24f, 0.19f), new Vector2(0.37f, 0.46f), new Vector2(0.062f, 0.19f), 0f),
                        Box(new Color(0.82f, 0.68f, 0.32f), new Vector2(0.37f, 0.70f), new Vector2(0.066f, 0.070f), 0f),
                        Box(new Color(0.66f, 0.20f, 0.16f), new Vector2(0.55f, 0.46f), new Vector2(0.062f, 0.19f), 0f),
                        Box(new Color(0.74f, 0.60f, 0.28f), new Vector2(0.55f, 0.70f), new Vector2(0.066f, 0.070f), 0f),
                        Box(new Color(0.74f, 0.26f, 0.20f), new Vector2(0.73f, 0.46f), new Vector2(0.062f, 0.19f), 0f),
                    };

                case "ammo_556":
                    // 5.56 是瓶颈壳：粗壳身 → 收颈 → 细弹头，三段拼出来才不像手枪弹
                    return new[]
                    {
                        Cap(new Color(0.62f, 0.53f, 0.30f), new Vector2(0.34f, 0.82f), new Vector2(0.34f, 0.40f), 0.033f),
                        Cap(new Color(0.70f, 0.60f, 0.34f), new Vector2(0.34f, 0.38f), new Vector2(0.34f, 0.31f), 0.019f),
                        Cap(new Color(0.80f, 0.68f, 0.38f), new Vector2(0.34f, 0.30f), new Vector2(0.34f, 0.19f), 0.018f),
                        Cap(new Color(0.58f, 0.50f, 0.29f), new Vector2(0.50f, 0.84f), new Vector2(0.50f, 0.42f), 0.031f),
                        Cap(new Color(0.66f, 0.57f, 0.32f), new Vector2(0.50f, 0.40f), new Vector2(0.50f, 0.33f), 0.018f),
                        Cap(new Color(0.76f, 0.65f, 0.36f), new Vector2(0.50f, 0.32f), new Vector2(0.50f, 0.21f), 0.017f),
                        Cap(new Color(0.62f, 0.53f, 0.30f), new Vector2(0.66f, 0.80f), new Vector2(0.66f, 0.38f), 0.033f),
                        Cap(new Color(0.70f, 0.60f, 0.34f), new Vector2(0.66f, 0.36f), new Vector2(0.66f, 0.29f), 0.019f),
                        Cap(new Color(0.80f, 0.68f, 0.38f), new Vector2(0.66f, 0.28f), new Vector2(0.66f, 0.17f), 0.018f),
                    };

                case "gunpowder":
                    return new[]
                    {
                        Box(new Color(0.34f, 0.33f, 0.30f), new Vector2(0.50f, 0.58f), new Vector2(0.17f, 0.21f), 0f),
                        Box(new Color(0.28f, 0.27f, 0.25f), new Vector2(0.50f, 0.37f), new Vector2(0.175f, 0.045f), 0f),
                        Cir(new Color(0.62f, 0.52f, 0.30f), new Vector2(0.50f, 0.26f), 0.055f),
                        Cap(new Color(0.16f, 0.15f, 0.14f), new Vector2(0.36f, 0.36f), new Vector2(0.62f, 0.36f), 0.020f),
                    };
            }

            // 没写过的物品：给个灰色小方块兜底，不至于画不出来
            return new[]
            {
                Box(new Color(0.55f, 0.55f, 0.52f), new Vector2(0.5f, 0.5f), new Vector2(0.22f, 0.22f), 0f),
            };
        }

        // =========================================================== 栅格化
        static Texture2D Render(Shape[] shapes)
        {
            var boxes = new Rect[shapes.Length];
            for (int i = 0; i < shapes.Length; i++) boxes[i] = Bbox(shapes[i]);

            var px = new Color32[S * S];

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    // 形状表用的是"左上原点、y 向下"的坐标，Unity 贴图原点在左下
                    var p = new Vector2((x + 0.5f) / S, 1f - (y + 0.5f) / S);

                    Color col = new Color(0f, 0f, 0f, 0f);
                    for (int i = 0; i < shapes.Length; i++)
                    {
                        if (!boxes[i].Contains(p)) continue;
                        Shape sh = shapes[i];
                        float d = Sdf(sh, p);
                        // 0.5 像素的软边 = 抗锯齿
                        float a = Mathf.Clamp01(0.5f - d * S);
                        if (a <= 0f) continue;
                        a *= sh.C.a;
                        if (a > 0f) col = Over(sh.C, a, col);
                    }

                    if (col.a > 0f)
                    {
                        // 上亮下暗 + 一点颗粒，免得像纯色塑料片
                        float shade = 1f - 0.15f * p.y;
                        float grain = (Hash(x, y) - 0.5f) * 0.09f;
                        col = new Color(
                            Mathf.Clamp01(col.r * shade + grain),
                            Mathf.Clamp01(col.g * shade + grain),
                            Mathf.Clamp01(col.b * shade + grain),
                            col.a);
                    }

                    px[y * S + x] = new Color32(
                        (byte)(Mathf.Clamp01(col.r) * 255f),
                        (byte)(Mathf.Clamp01(col.g) * 255f),
                        (byte)(Mathf.Clamp01(col.b) * 255f),
                        (byte)(Mathf.Clamp01(col.a) * 255f));
                }
            }

            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.name = "icon";
            tex.SetPixels32(px);
            tex.Apply(false, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            return tex;
        }

        static float Hash(int x, int y)
        {
            int h = (x * 7919 + y * 104729 + 12345) % 1024;
            if (h < 0) h += 1024;
            return h / 1024f;
        }

        // 正片叠底（source over）
        static Color Over(Color src, float a, Color dst)
        {
            float oa = a + dst.a * (1f - a);
            if (oa <= 0.00001f) return new Color(0f, 0f, 0f, 0f);
            return new Color(
                (src.r * a + dst.r * dst.a * (1f - a)) / oa,
                (src.g * a + dst.g * dst.a * (1f - a)) / oa,
                (src.b * a + dst.b * dst.a * (1f - a)) / oa,
                oa);
        }

        static Rect Bbox(Shape sh)
        {
            switch (sh.K)
            {
                case Kind.Cap:
                {
                    float r = sh.R + 0.02f;
                    Vector2 min = Vector2.Min(sh.A, sh.B) - new Vector2(r, r);
                    Vector2 size = new Vector2(Mathf.Abs(sh.A.x - sh.B.x), Mathf.Abs(sh.A.y - sh.B.y))
                                   + new Vector2(r, r) * 2f;
                    return new Rect(min.x, min.y, size.x, size.y);
                }
                case Kind.Cir:
                {
                    float r = sh.R + 0.02f;
                    return new Rect(sh.P.x - r, sh.P.y - r, r * 2f, r * 2f);
                }
                case Kind.Ring:
                {
                    float r = sh.R + sh.W + 0.02f;
                    return new Rect(sh.P.x - r, sh.P.y - r, r * 2f, r * 2f);
                }
                default:
                {
                    float ext = sh.Half.magnitude + 0.02f;
                    return new Rect(sh.P.x - ext, sh.P.y - ext, ext * 2f, ext * 2f);
                }
            }
        }

        static float Sdf(Shape sh, Vector2 p)
        {
            switch (sh.K)
            {
                case Kind.Cap:
                {
                    Vector2 pa = p - sh.A;
                    Vector2 ba = sh.B - sh.A;
                    float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(Vector2.Dot(ba, ba), 0.000001f));
                    return (pa - ba * h).magnitude - sh.R;
                }
                case Kind.Cir:
                    return (p - sh.P).magnitude - sh.R;

                case Kind.Ring:
                    return Mathf.Abs((p - sh.P).magnitude - sh.R) - sh.W;

                default:
                {
                    Vector2 q = p - sh.P;
                    float rot = sh.Rot;
                    if (rot != 0f)
                    {
                        float cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
                        q = new Vector2(q.x * cs + q.y * sn, -q.x * sn + q.y * cs);
                    }
                    Vector2 dd = new Vector2(Mathf.Abs(q.x) - sh.Half.x, Mathf.Abs(q.y) - sh.Half.y);
                    Vector2 outside = new Vector2(Mathf.Max(dd.x, 0f), Mathf.Max(dd.y, 0f));
                    return outside.magnitude + Mathf.Min(Mathf.Max(dd.x, dd.y), 0f);
                }
            }
        }
    }
}
