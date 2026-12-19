using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 街道道具：箱子、油桶、轮胎堆、沙袋墙、篱笆、路灯、电线杆、长椅、垃圾箱、托盘、树、灌木、车。
    /// 全部由 BuildKit 的基本体拼出来 —— 不依赖外部模型资源，但材质是 PBR 的
    /// （法线 + 粗糙度 + 金属度），所以近看有细节，不是纯色方块。
    /// </summary>
    public static class Props
    {
        public static void Crate(BuildKit k, Vector3 pos, float yaw, float scale = 1f)
        {
            float s = 1.05f * scale;
            var rot = new Vector3(0f, yaw * Mathf.Rad2Deg, 0f);
            k.Box(new Vector3(s, s * 0.92f, s), pos + new Vector3(0f, s * 0.46f, 0f), "plank", rot);
            // 木条加固：四角立柱 + 两道横带，比一个光秃秃的立方体真实得多
            float t = 0.07f * scale;
            float h = s * 0.92f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 c = pos + new Vector3(sx * (s * 0.5f - t * 0.5f), h * 0.5f, sz * (s * 0.5f - t * 0.5f));
                    k.Box(new Vector3(t, h * 1.005f, t), c, "plank", rot, false);
                }
            for (int i = 0; i < 2; i++)
            {
                float y = pos.y + h * (0.28f + i * 0.44f);
                k.Box(new Vector3(s * 1.01f, t, t), new Vector3(pos.x, y, pos.z + s * 0.5f), "plank", rot, false);
                k.Box(new Vector3(s * 1.01f, t, t), new Vector3(pos.x, y, pos.z - s * 0.5f), "plank", rot, false);
            }
        }

        public static void Barrel(BuildKit k, Vector3 pos, Color tint, float scale = 1f)
        {
            float r = 0.31f * scale;
            float h = 0.92f * scale;
            k.Cyl(r, h, pos + Vector3.up * (h * 0.5f), "tint|metal|" + ColorUtility.ToHtmlStringRGB(tint), default, true, r, 14);
            // 桶箍
            for (int i = 0; i < 2; i++)
            {
                float y = pos.y + h * (0.30f + i * 0.40f);
                k.Cyl(r * 1.05f, 0.06f, new Vector3(pos.x, y, pos.z), "metal", default, false, r * 1.05f, 14);
            }
        }

        public static void TireStack(BuildKit k, Vector3 pos, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float y = pos.y + 0.12f + i * 0.24f;
                // 轮胎用深色圆柱近似；侧壁略收腰，从远处看就有橡胶的体积感
                k.Cyl(0.34f, 0.22f, new Vector3(pos.x, y, pos.z), "solid|141414", default, i == 0, 0.30f, 14);
            }
        }

        public static void SandbagWall(BuildKit k, Vector2 a, Vector2 b, int layers)
        {
            Vector2 d = (b - a);
            float len = d.magnitude;
            if (len < 0.05f) return;
            d /= len;
            float yaw = Mathf.Atan2(-d.y, d.x) * Mathf.Rad2Deg;
            float bagL = 0.62f;
            int perRow = Mathf.Max(1, Mathf.FloorToInt(len / bagL));
            float step = len / perRow;
            for (int l = 0; l < layers; l++)
            {
                float y = 0.13f + l * 0.24f;
                float off = (l % 2 == 0) ? 0f : step * 0.5f;
                for (int i = 0; i < perRow + (l % 2 == 0 ? 0 : 1); i++)
                {
                    float u = off + i * step + step * 0.5f;
                    if (u > len) continue;
                    Vector2 p = a + d * u;
                    k.Box(new Vector3(step * 0.96f, 0.24f, 0.42f),
                          new Vector3(p.x, y, p.y), "sandbag", new Vector3(0f, yaw, 0f), l == 0);
                }
            }
        }

        public static void Fence(BuildKit k, Vector2 a, Vector2 b)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.2f) return;
            Vector2 dir = d / len;
            float yaw = Mathf.Atan2(-dir.y, dir.x) * Mathf.Rad2Deg;
            var rot = new Vector3(0f, yaw, 0f);

            int posts = Mathf.Max(2, Mathf.RoundToInt(len / 2.2f) + 1);
            for (int i = 0; i < posts; i++)
            {
                Vector2 p = a + dir * (len * i / (posts - 1));
                k.Box(new Vector3(0.12f, 1.25f, 0.12f), new Vector3(p.x, 0.62f, p.y), "plank", rot);
            }
            // 两道横板
            for (int i = 0; i < 2; i++)
            {
                Vector2 mid = (a + b) * 0.5f;
                k.Box(new Vector3(len, 0.13f, 0.05f),
                      new Vector3(mid.x, 0.45f + i * 0.52f, mid.y), "plank", rot, false);
            }
        }

        public static void StreetLamp(BuildKit k, Vector3 pos, float yaw, bool lit)
        {
            var rot = new Vector3(0f, yaw * Mathf.Rad2Deg, 0f);
            k.Cyl(0.9f, 0.18f, pos + Vector3.up * 0.09f, "concrete", default, true, 0.75f, 8);
            k.Cyl(0.075f, 5.4f, pos + Vector3.up * 2.8f, "metal", default, true, 0.06f, 8);
            // 悬臂 + 灯头
            Vector3 arm = Quaternion.Euler(rot) * Vector3.forward;
            k.Box(new Vector3(0.09f, 0.09f, 1.15f), pos + Vector3.up * 5.45f + arm * 0.5f, "metal", rot, false);
            Vector3 headPos = pos + Vector3.up * 5.36f + arm * 1.0f;
            k.Box(new Vector3(0.46f, 0.16f, 0.62f), headPos, "metal", rot, false);
            if (lit)
                k.Box(new Vector3(0.36f, 0.05f, 0.5f), headPos - Vector3.up * 0.10f, "solid|ffe0a0", rot, false);
        }

        public static void PowerPole(BuildKit k, Vector3 pos, float yaw)
        {
            var rot = new Vector3(0f, yaw * Mathf.Rad2Deg, 0f);
            k.Cyl(0.19f, 8.6f, pos + Vector3.up * 4.3f, "bark", default, true, 0.14f, 8);
            k.Box(new Vector3(2.0f, 0.12f, 0.12f), pos + Vector3.up * 7.6f, "plank", rot, false);
            k.Box(new Vector3(1.5f, 0.10f, 0.10f), pos + Vector3.up * 6.9f, "plank", rot, false);
            for (int i = -1; i <= 1; i += 2)
                k.Cyl(0.05f, 0.18f, pos + Vector3.up * 7.72f + Quaternion.Euler(rot) * new Vector3(i * 0.85f, 0f, 0f),
                      "glass", default, false, 0.05f, 6);
        }

        public static void Bench(BuildKit k, Vector3 pos, float yaw)
        {
            var rot = new Vector3(0f, yaw * Mathf.Rad2Deg, 0f);
            k.Box(new Vector3(1.85f, 0.09f, 0.52f), pos + Vector3.up * 0.46f, "plank", rot, true);
            k.Box(new Vector3(1.85f, 0.48f, 0.08f), pos + Vector3.up * 0.72f + Quaternion.Euler(rot) * new Vector3(0f, 0f, -0.24f), "plank", rot, true);
            for (int i = -1; i <= 1; i += 2)
            {
                Vector3 c = pos + Quaternion.Euler(rot) * new Vector3(i * 0.78f, 0.23f, 0f);
                k.Box(new Vector3(0.09f, 0.46f, 0.46f), c, "metal", rot, true);
            }
        }

        public static void Dumpster(BuildKit k, Vector3 pos, float yaw)
        {
            var rot = new Vector3(0f, yaw * Mathf.Rad2Deg, 0f);
            k.Box(new Vector3(2.0f, 1.1f, 1.25f), pos + Vector3.up * 0.62f, "metal", rot, true);
            // 顶盖微翘
            k.Box(new Vector3(2.05f, 0.09f, 1.32f), pos + Vector3.up * 1.22f, "metal", rot + new Vector3(-6f, 0f, 0f), false);
            for (int i = -1; i <= 1; i += 2)
                k.Cyl(0.11f, 0.10f, pos + Quaternion.Euler(rot) * new Vector3(i * 0.8f, 0.06f, 0.45f), "solid|111111", default, false, 0.11f, 8);
        }

        public static void Pallet(BuildKit k, Vector3 pos, float yaw)
        {
            var rot = new Vector3(0f, yaw * Mathf.Rad2Deg, 0f);
            for (int i = 0; i < 3; i++)
                k.Box(new Vector3(1.1f, 0.08f, 0.12f), pos + Vector3.up * 0.04f + Quaternion.Euler(rot) * new Vector3(0f, 0f, (i - 1) * 0.42f), "plank", rot, true);
            for (int i = 0; i < 5; i++)
                k.Box(new Vector3(0.14f, 0.03f, 1.0f), pos + Vector3.up * 0.10f + Quaternion.Euler(rot) * new Vector3((i - 2) * 0.24f, 0f, 0f), "plank", rot, false);
        }

        public static void Tree(BuildKit k, Vector3 pos, float scale, int seed)
        {
            var rng = new System.Random(seed);
            float h = (3.6f + (float)rng.NextDouble() * 1.8f) * scale;
            float r = (0.16f + (float)rng.NextDouble() * 0.07f) * scale;
            k.Cyl(r, h, pos + Vector3.up * (h * 0.5f), "bark", default, true, r * 0.62f, 8);
            // 树冠：三层交叉的叶簇（alpha 裁剪面片）。比球体更像树，且几乎不占面数。
            int clusters = 3 + rng.Next(2);
            for (int i = 0; i < clusters; i++)
            {
                double ang = rng.NextDouble() * Mathf.PI * 2.0;
                float rr = (float)rng.NextDouble() * 0.55f * scale;
                Vector3 c = pos + new Vector3(Mathf.Cos((float)ang) * rr, h * (0.72f + (float)rng.NextDouble() * 0.42f), Mathf.Sin((float)ang) * rr);
                float w = (1.9f + (float)rng.NextDouble() * 1.1f) * scale;
                for (int q = 0; q < 2; q++)
                    k.Quad(new Vector2(w, w * 0.85f), c, "foliage", new Vector3(0f, q * 90f + (float)ang * Mathf.Rad2Deg, 0f));
            }
        }

        public static void Bush(BuildKit k, Vector3 pos, float scale, int seed)
        {
            var rng = new System.Random(seed);
            float w = (0.85f + (float)rng.NextDouble() * 0.5f) * scale;
            for (int q = 0; q < 2; q++)
                k.Quad(new Vector2(w, w * 0.8f), pos + Vector3.up * (w * 0.36f), "foliage",
                       new Vector3(0f, q * 90f + (float)rng.NextDouble() * 90f, 0f));
        }

        public static void Car(BuildKit k, Vector3 pos, float yaw, Color color, bool blocking = true)
        {
            var rot = new Vector3(0f, yaw * Mathf.Rad2Deg, 0f);
            var q = Quaternion.Euler(rot);
            string body = "tint|metal|" + ColorUtility.ToHtmlStringRGB(color);

            k.Box(new Vector3(1.86f, 0.62f, 4.35f), pos + Vector3.up * 0.66f, body, rot, blocking);
            k.Box(new Vector3(1.78f, 0.22f, 4.05f), pos + Vector3.up * 0.36f, "metal", rot, false);
            // 车顶（前挡风倾角）
            k.Box(new Vector3(1.66f, 0.56f, 2.05f), pos + Vector3.up * 1.20f + q * new Vector3(0f, 0f, -0.18f), body, rot, blocking);
            // 玻璃：前挡 / 后挡 / 侧窗
            k.Quad(new Vector2(1.55f, 0.55f), pos + Vector3.up * 1.20f + q * new Vector3(0f, 0.05f, 0.85f) + Vector3.up * 0.0f, "glass", rot + new Vector3(-26f, 0f, 0f));
            k.Quad(new Vector2(1.55f, 0.52f), pos + Vector3.up * 1.20f + q * new Vector3(0f, 0.05f, -1.15f), "glass", rot + new Vector3(24f, 0f, 0f));
            for (int sx = -1; sx <= 1; sx += 2)
                k.Quad(new Vector2(1.85f, 0.44f), pos + Vector3.up * 1.22f + q * new Vector3(sx * 0.835f, 0f, -0.12f), "glass", rot + new Vector3(0f, sx * 90f, 0f));
            // 轮子
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 c = pos + q * new Vector3(sx * 0.86f, 0.34f, sz * 1.42f);
                    k.Cyl(0.34f, 0.24f, c, "solid|101010", new Vector3(0f, 0f, 90f) + rot, false, 0.34f, 14);
                }
            // 灯与保险杠
            k.Box(new Vector3(1.9f, 0.16f, 0.18f), pos + Vector3.up * 0.42f + q * new Vector3(0f, 0f, 2.16f), "metal", rot, false);
            k.Box(new Vector3(1.9f, 0.16f, 0.18f), pos + Vector3.up * 0.42f + q * new Vector3(0f, 0f, -2.16f), "metal", rot, false);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                k.Box(new Vector3(0.42f, 0.16f, 0.08f), pos + Vector3.up * 0.75f + q * new Vector3(sx * 0.62f, 0f, 2.2f), "solid|e8e2c8", rot, false);
                k.Box(new Vector3(0.38f, 0.14f, 0.08f), pos + Vector3.up * 0.78f + q * new Vector3(sx * 0.64f, 0f, -2.2f), "solid|5a1010", rot, false);
            }
        }
    }
}
