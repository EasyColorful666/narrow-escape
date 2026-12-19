using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 起始小镇：民居 A/B、仓库、加油站、检查站与街道点缀。
    /// 全部程序化拼装，坐标与 Godot 版逐点对齐（两个引擎的 Y 轴旋转矩阵是同一套公式，
    /// 所以位置和 yaw 都能直接搬）。这一版是本作的"新手区"：一进屋就有东西可搜。
    /// </summary>
    public static class Village
    {
        const float WallH = 3.1f;
        const float T = 0.26f;

        public static void Build(Transform parent)
        {
            var root = new GameObject("Village");
            root.transform.SetParent(parent, false);

            HouseA(root.transform);
            HouseB(root.transform);
            Warehouse(root.transform);
            GasStation(root.transform);
            Checkpoint(root.transform);
            StreetDressing(root.transform);
            Doors(root.transform);

            // 固定点位：砸开式 + 拉开式
            foreach (var s in LootSites.Spots) LootSites.AddSpot(s.X, s.Z, s.Yaw, s.Kind);
            foreach (var s in LootSites.Storage) LootSites.AddStorage(s.X, s.Z, s.Yaw, s.Kind);
        }

        static string Hex(Color c) => "solid|" + ColorUtility.ToHtmlStringRGB(c);

        // ------------------------------------------------------------------ 门
        // 坐标 = 门洞靠"合页"那一侧的边点；swing -1 表示往屋里开，玩家从街上一推就进屋。
        static void Doors(Transform root)
        {
            // 民居 A：朝街的正门（墙沿 +Z，合页在南侧）
            Door.Make(root, new Vector3(-18.0f, 0f, -18.575f), -Mathf.PI * 0.5f, 1.05f, 2.06f, 0.26f, -1f, "wood");
            // 民居 A：内隔门（薄墙 0.16，门框也薄）
            Door.Make(root, new Vector3(-25.2f, 0f, -20.515f), -Mathf.PI * 0.5f, 0.90f, 2.00f, 0.16f, -1f, "wood");
            // 民居 B：正门（墙沿 -Z，合页在北侧）
            Door.Make(root, new Vector3(17.0f, 0f, -21.45f), Mathf.PI * 0.5f, 1.02f, 2.04f, 0.26f, -1f, "wood");
            // 加油站：店门用铁门，僵尸砸起来更费劲
            Door.Make(root, new Vector3(-34.55f, 0f, 22.0f), 0f, 1.02f, 2.04f, 0.26f, -1f, "metal");
        }

        // ------------------------------------------------------------------ 民居 A（砖）
        static void HouseA(Transform parent)
        {
            var k = new BuildKit(parent, "House_A");
            const float x0 = -30f, x1 = -18f, z0 = -22.5f, z1 = -13.5f;
            const float h = WallH;

            BuildKit.Opening Win(float u) => BuildKit.Opening.Window(u, 1.25f, 1.05f, 2.15f);

            k.Wall(new Vector2(x0, z0), new Vector2(x1, z0), h, T, "brick", new[] { Win(3.2f), Win(8.6f) });
            k.Wall(new Vector2(x1, z1), new Vector2(x0, z1), h, T, "brick", new[] { Win(2.4f), Win(7.6f) });
            k.Wall(new Vector2(x0, z1), new Vector2(x0, z0), h, T, "brick", new[] { Win(2.6f), Win(6.4f) });
            // 东面朝街：门 + 两窗
            k.Wall(new Vector2(x1, z0), new Vector2(x1, z1), h, T, "brick", new[]
            {
                BuildKit.Opening.Hole(4.5f, 1.15f, 0f, 2.12f),
                Win(1.7f), Win(7.3f),
            });

            // 地板 / 吊顶
            k.Box(new Vector3(x1 - x0, 0.24f, z1 - z0), new Vector3((x0 + x1) * 0.5f, -0.12f, (z0 + z1) * 0.5f), "plank");
            k.Box(new Vector3(x1 - x0, 0.16f, z1 - z0), new Vector3((x0 + x1) * 0.5f, h + 0.08f, (z0 + z1) * 0.5f), "plank", default, false);

            // 内隔墙（带门洞）
            k.Wall(new Vector2(-25.2f, z0 + T), new Vector2(-25.2f, z1 - T), h, 0.16f, "plank",
                   new[] { BuildKit.Opening.Hole(2.2f, 0.95f, 0f, 2.05f) });

            // 家具
            k.Box(new Vector3(0.75f, 0.9f, 2.4f), new Vector3(-29.4f, 0.45f, -19.6f), "plank");       // 厨房台面
            k.Box(new Vector3(0.8f, 0.16f, 0.9f), new Vector3(-22.0f, 0.76f, -17.2f), "plank");        // 桌
            for (int s = -1; s <= 1; s += 2)
                k.Box(new Vector3(0.42f, 0.45f, 0.42f), new Vector3(-22.0f + s * 0.6f, 0.22f, -17.9f), Hex(new Color(0.14f, 0.11f, 0.08f)));
            k.Box(new Vector3(2.2f, 0.55f, 0.9f), new Vector3(-27.4f, 0.28f, -14.6f), Hex(new Color(0.16f, 0.13f, 0.16f))); // 沙发
            k.Box(new Vector3(0.35f, 2.0f, 1.6f), new Vector3(-18.8f, 1.0f, -21.4f), "plank");         // 柜

            k.GableRoof(new Vector3(-24f, 0f, -18f), x1 - x0, z1 - z0, h + 0.16f, 2.3f, "shingle", 0.4f);
            k.RoomLight(new Vector3(-22.6f, 2.35f, -18.0f), 4.0f, 13.0f);
            k.RoomLight(new Vector3(-27.4f, 2.35f, -18.0f), 3.4f, 12.0f);
            k.Finalize();
        }

        // ------------------------------------------------------------------ 民居 B（木板）
        static void HouseB(Transform parent)
        {
            var k = new BuildKit(parent, "House_B");
            const float x0 = 17f, x1 = 27f, z0 = -26f, z1 = -18f;
            const float h = 2.95f;

            BuildKit.Opening Win(float u) => BuildKit.Opening.Window(u, 1.1f, 1.0f, 2.05f);

            k.Wall(new Vector2(x0, z0), new Vector2(x1, z0), h, T, "plank", new[] { Win(3.0f), Win(7.0f) });
            k.Wall(new Vector2(x1, z1), new Vector2(x0, z1), h, T, "plank", new[] { Win(5.0f) });
            k.Wall(new Vector2(x0, z1), new Vector2(x0, z0), h, T, "plank",
                   new[] { BuildKit.Opening.Hole(4.0f, 1.1f, 0f, 2.08f), Win(6.6f) });
            k.Wall(new Vector2(x1, z0), new Vector2(x1, z1), h, T, "plank", new[] { Win(4.0f) });

            k.Box(new Vector3(x1 - x0, 0.24f, z1 - z0), new Vector3((x0 + x1) * 0.5f, -0.12f, (z0 + z1) * 0.5f), "plank");
            k.Box(new Vector3(x1 - x0, 0.14f, z1 - z0), new Vector3((x0 + x1) * 0.5f, h + 0.07f, (z0 + z1) * 0.5f), "plank", default, false);

            k.Box(new Vector3(1.0f, 0.62f, 2.0f), new Vector3(21.2f, 0.31f, -22.6f), "plank");
            k.Box(new Vector3(0.6f, 1.9f, 0.6f), new Vector3(26.3f, 0.95f, -25.1f), "metal");
            k.Box(new Vector3(1.2f, 0.1f, 1.9f), new Vector3(24.6f, 0.75f, -25.4f), "plank");

            k.GableRoof(new Vector3(22f, 0f, -22f), x1 - x0, z1 - z0, h + 0.14f, 1.9f, "shingle", 0.35f);
            k.RoomLight(new Vector3(22.0f, 2.25f, -22.0f), 3.4f, 12.0f);
            k.Finalize();
        }

        // ------------------------------------------------------------------ 仓库
        static void Warehouse(Transform parent)
        {
            var k = new BuildKit(parent, "Warehouse");
            const float x0 = 20f, x1 = 40f, z0 = 22f, z1 = 37f;
            const float h = 6.2f;

            k.Wall(new Vector2(x0, z0), new Vector2(x1, z0), h, 0.3f, "metal",
                   new[] { BuildKit.Opening.Hole(4.0f, 4.2f, 0f, 3.9f) });
            k.Wall(new Vector2(x1, z1), new Vector2(x0, z1), h, 0.3f, "metal",
                   new[] { BuildKit.Opening.Window(6.0f, 1.6f, 2.4f, 3.4f) });
            k.Wall(new Vector2(x0, z1), new Vector2(x0, z0), h, 0.3f, "metal",
                   new[] { BuildKit.Opening.Hole(6.0f, 3.4f, 0f, 3.7f) });
            k.Wall(new Vector2(x1, z0), new Vector2(x1, z1), h, 0.3f, "metal");

            k.Box(new Vector3(x1 - x0, 0.3f, z1 - z0), new Vector3((x0 + x1) * 0.5f, -0.15f, (z0 + z1) * 0.5f), "concrete");
            k.FlatRoof(new Vector3((x0 + x1) * 0.5f, 0f, (z0 + z1) * 0.5f), x1 - x0, z1 - z0, h, "concrete", 0.6f);

            // 卷帘门（半开）+ 货架 + 木箱
            k.Box(new Vector3(4.2f, 1.4f, 0.12f), new Vector3(20.0f, 4.6f, z0 + 4.0f), "metal", default, false);
            for (int i = 0; i < 4; i++)
                k.Box(new Vector3(0.9f, 3.2f, 3.2f), new Vector3(23.0f + i * 3.4f, 1.6f, 30.0f), "metal");
            Props.Crate(k, new Vector3(21.5f, 0f, 24.2f), 0.3f, 1.2f);
            Props.Crate(k, new Vector3(22.6f, 0f, 25.0f), 1.1f, 1.0f);
            Props.Barrel(k, new Vector3(37.5f, 0f, 23.6f), new Color(0.35f, 0.2f, 0.12f));
            Props.Barrel(k, new Vector3(38.2f, 0f, 24.4f), new Color(0.2f, 0.3f, 0.18f));
            // 内部一盏吊灯（坏掉，仅剩灯罩）
            k.Cyl(0.35f, 0.18f, new Vector3(30f, 5.2f, 29.5f), "metal", default, false, 0.15f);
            k.RoomLight(new Vector3(26.0f, 4.4f, 27.0f), 6.0f, 18.0f);
            k.RoomLight(new Vector3(35.0f, 4.4f, 33.0f), 5.5f, 17.0f);
            k.Finalize();
        }

        // ------------------------------------------------------------------ 加油站
        static void GasStation(Transform parent)
        {
            var k = new BuildKit(parent, "GasStation");
            const float x0 = -39f, x1 = -29f, z0 = 22f, z1 = 30f;
            const float h = 3.4f;

            k.Wall(new Vector2(x0, z0), new Vector2(x1, z0), h, T, "concrete",
                   new[] { BuildKit.Opening.Hole(5.0f, 1.1f, 0f, 2.1f) });
            k.Wall(new Vector2(x1, z1), new Vector2(x0, z1), h, T, "concrete", new[]
            {
                BuildKit.Opening.Window(2.4f, 1.5f, 1.0f, 2.2f),
                BuildKit.Opening.Window(6.4f, 1.5f, 1.0f, 2.2f),
            });
            k.Wall(new Vector2(x0, z1), new Vector2(x0, z0), h, T, "concrete",
                   new[] { BuildKit.Opening.Window(4.0f, 1.5f, 1.0f, 2.2f) });
            k.Wall(new Vector2(x1, z0), new Vector2(x1, z1), h, T, "concrete",
                   new[] { BuildKit.Opening.Window(4.0f, 1.2f, 1.0f, 2.1f) });

            k.Box(new Vector3(x1 - x0, 0.24f, z1 - z0), new Vector3((x0 + x1) * 0.5f, -0.12f, (z0 + z1) * 0.5f), "concrete");
            k.FlatRoof(new Vector3((x0 + x1) * 0.5f, 0f, (z0 + z1) * 0.5f), x1 - x0, z1 - z0, h, "shingle", 0.45f);

            // 柜台 / 货架
            k.Box(new Vector3(4.2f, 1.05f, 0.6f), new Vector3(-34.0f, 0.52f, 28.6f), "plank");
            k.Box(new Vector3(0.6f, 1.9f, 3.2f), new Vector3(-38.4f, 0.95f, 27.0f), "metal");
            Props.Crate(k, new Vector3(-30.2f, 0f, 23.2f), 0.6f, 0.8f);

            // 加油棚
            const float canopyY = 4.7f;
            foreach (var px in new[] { -27f, -21f })
                foreach (var pz in new[] { 22.5f, 28.5f })
                    k.Box(new Vector3(0.42f, canopyY, 0.42f), new Vector3(px, canopyY * 0.5f, pz), "concrete");
            k.Box(new Vector3(8.0f, 0.55f, 8.5f), new Vector3(-24f, canopyY + 0.27f, 25.5f), Hex(new Color(0.72f, 0.70f, 0.66f)), default, false);
            k.Box(new Vector3(8.3f, 0.12f, 8.8f), new Vector3(-24f, canopyY + 0.6f, 25.5f), "metal", default, false);

            // 加油机
            foreach (var pz in new[] { 23.4f, 27.6f })
            {
                k.Box(new Vector3(1.0f, 0.18f, 0.7f), new Vector3(-24f, 0.09f, pz), "concrete");
                k.Box(new Vector3(0.75f, 1.65f, 0.55f), new Vector3(-24f, 0.92f, pz), Hex(new Color(0.68f, 0.66f, 0.62f)));
                k.Box(new Vector3(0.6f, 0.4f, 0.06f), new Vector3(-24f, 1.35f, pz + 0.3f), Hex(new Color(0.08f, 0.08f, 0.09f)), default, false);
            }

            k.RoomLight(new Vector3(-34.0f, 2.4f, 26.0f), 4.2f, 13.0f);

            // 招牌
            k.Box(new Vector3(0.3f, 5.2f, 0.3f), new Vector3(-31.5f, 2.6f, 20.6f), "metal");
            k.Box(new Vector3(2.6f, 1.5f, 0.18f), new Vector3(-31.5f, 5.0f, 20.6f), Hex(new Color(0.55f, 0.12f, 0.1f)), default, false);
            k.Finalize();
        }

        // ------------------------------------------------------------------ 检查站
        static void Checkpoint(Transform parent)
        {
            var k = new BuildKit(parent, "Checkpoint");
            // 横跨马路的沙袋工事，中间留缺口
            Props.SandbagWall(k, new Vector2(-4.6f, 13.5f), new Vector2(-1.2f, 13.5f), 4);
            Props.SandbagWall(k, new Vector2(1.4f, 13.5f), new Vector2(4.6f, 13.5f), 4);
            Props.SandbagWall(k, new Vector2(-4.6f, 13.5f), new Vector2(-4.6f, 17.2f), 3);
            Props.Car(k, new Vector3(-2.2f, 0f, 20.0f), 0.35f, new Color(0.18f, 0.19f, 0.24f), true);
            Props.Car(k, new Vector3(3.4f, 0f, 8.0f), -2.7f, new Color(0.42f, 0.42f, 0.44f), true);
            Props.TireStack(k, new Vector3(-4.2f, 0f, 11.6f), 3);
            Props.Barrel(k, new Vector3(5.2f, 0f, 15.0f), new Color(0.55f, 0.18f, 0.1f));
            Props.Crate(k, new Vector3(-5.4f, 0f, 15.4f), 0.4f, 1.0f);
            k.Finalize();
        }

        // ------------------------------------------------------------------ 街道点缀
        static void StreetDressing(Transform parent)
        {
            var k = new BuildKit(parent, "StreetDressing");
            // 路灯（沿主街，部分还亮着）
            Props.StreetLamp(k, new Vector3(-5.6f, 0f, -30f), Mathf.PI * 0.5f, false);
            Props.StreetLamp(k, new Vector3(5.6f, 0f, -6f), -Mathf.PI * 0.5f, true);
            Props.StreetLamp(k, new Vector3(-5.6f, 0f, 26f), Mathf.PI * 0.5f, false);
            // 电线杆
            for (int i = 0; i < 4; i++)
                Props.PowerPole(k, new Vector3(-7.2f, 0f, -52f + i * 26f), 0f);

            // 篱笆：民居 A 前院（正门前留 2.6m 院门缺口，否则门被围死）
            Props.Fence(k, new Vector2(-15.8f, -23.2f), new Vector2(-15.8f, -19.3f));
            Props.Fence(k, new Vector2(-15.8f, -16.7f), new Vector2(-15.8f, -13.0f));
            Props.Fence(k, new Vector2(-30.5f, -23.2f), new Vector2(-15.8f, -23.2f));
            // 民居 B 前院同理
            Props.Fence(k, new Vector2(14.8f, -26.6f), new Vector2(14.8f, -23.4f));
            Props.Fence(k, new Vector2(14.8f, -20.6f), new Vector2(14.8f, -17.4f));
            Props.Fence(k, new Vector2(14.8f, -17.4f), new Vector2(27.6f, -17.4f));

            // 长椅 / 桶 / 杂物
            Props.Bench(k, new Vector3(-5f, 0f, -12f), Mathf.PI * 0.5f);
            Props.Bench(k, new Vector3(5f, 0f, -18f), -Mathf.PI * 0.5f);
            Props.Dumpster(k, new Vector3(-20.4f, 0f, -24.4f), 0.2f);
            Props.Pallet(k, new Vector3(19f, 0.02f, 18.4f), 0.4f);
            Props.Barrel(k, new Vector3(6.6f, 0f, 12.2f), new Color(0.15f, 0.25f, 0.4f));
            Props.Crate(k, new Vector3(-8.4f, 0f, 6.2f), 0.9f, 0.9f);

            // 树（村内零星几棵 + 外围林带）
            var rng = new System.Random(8848);
            int placed = 0, tries = 0;
            while (placed < 26 && tries < 400)
            {
                tries++;
                double a = rng.NextDouble() * Mathf.PI * 2.0;
                double r = 38.0 + rng.NextDouble() * 50.0;
                var p = new Vector3((float)(System.Math.Cos(a) * r), 0f, (float)(System.Math.Sin(a) * r));
                if (Mathf.Abs(p.x) < 12f && Mathf.Abs(p.z) < 40f) continue;
                Props.Tree(k, p, 0.85f + (float)rng.NextDouble() * 0.4f, rng.Next());
                placed++;
            }

            // 路面杂物：碎木板 / 石块 / 纸箱
            string[] debris = { "plank", "concrete", "metal" };
            for (int i = 0; i < 46; i++)
            {
                float side = rng.NextDouble() > 0.5 ? 1f : -1f;
                var p = new Vector3(side * (4.2f + (float)rng.NextDouble() * 3.3f), 0f,
                                    -46f + (float)rng.NextDouble() * 86f);
                var sz = new Vector3(0.12f + (float)rng.NextDouble() * 0.33f,
                                     0.04f + (float)rng.NextDouble() * 0.08f,
                                     0.12f + (float)rng.NextDouble() * 0.38f);
                k.Box(sz, p + Vector3.up * (sz.y * 0.5f), debris[rng.Next(3)],
                      new Vector3(0f, (float)rng.NextDouble() * 360f, 0f), false);
            }

            // 建筑周边灌木
            for (int i = 0; i < 18; i++)
            {
                var p = new Vector3(-46f + (float)rng.NextDouble() * 92f, 0f, -46f + (float)rng.NextDouble() * 92f);
                if (Mathf.Abs(p.x) < 6f) continue;
                Props.Bush(k, p, 0.8f + (float)rng.NextDouble() * 0.5f, rng.Next());
            }

            k.Finalize();
        }
    }
}
