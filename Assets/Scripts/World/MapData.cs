using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 地图数据（原 Godot 版 map_data.gd 的移植）。
    ///
    /// 为什么不从场景里现扫：村里的墙是一块一块垒的，场景树里没有"这栋房子在哪"
    /// 这种概念 —— 去扫只能拿到几十段墙，还得自己拼轮廓，拼错了没人看得出来。
    /// 所以手工维护一张平面图，坐标对着 Village 里的数抄。
    ///
    /// 新城不抄：那边本来就是 CityData 驱动的，地图直接读同一份表，
    /// 城市位置永远和世界一致。
    ///
    /// 坐标系和世界一致：x 向右、z 向上（地图上 +z 画在上方）。
    /// </summary>
    public static class MapData
    {
        public const float HalfSpan = 340f;

        public struct Road
        {
            public Vector2 A, B;
            public float HalfWidth;
            public Road(Vector2 a, Vector2 b, float w) { A = a; B = b; HalfWidth = w; }
        }

        public struct Place
        {
            public string Name;
            public Rect Area;
            public string Kind;
            public Place(string n, Rect r, string k) { Name = n; Area = r; Kind = k; }
        }

        // 起始小镇内部的路（主街 / 横街 / 几条支路）
        static readonly Road[] VillageRoads =
        {
            new Road(new Vector2(0f, -70f), new Vector2(0f, 70f), 4.6f),
            new Road(new Vector2(-70f, 0f), new Vector2(70f, 0f), 4.0f),
            new Road(new Vector2(0f, -20f), new Vector2(-24f, -20f), 2.6f),
            new Road(new Vector2(0f, 30f), new Vector2(30f, 30f), 2.8f),
            new Road(new Vector2(0f, 12f), new Vector2(-30f, 12f), 2.4f),
        };

        // [名字, 矩形(x, z, 宽, 深), 类别]
        static readonly Place[] Places_ =
        {
            new Place("民居 A", new Rect(-30f, -22.5f, 12f, 9f), "house"),
            new Place("民居 B", new Rect(17f, -26f, 10f, 8f), "house"),
            new Place("仓 库", new Rect(20f, 22f, 20f, 15f), "shed"),
            new Place("加油站", new Rect(-39f, 22f, 10f, 8f), "shop"),
        };

        // 检查站的沙袋工事
        static readonly Rect[] Barricades =
        {
            new Rect(-4.6f, 13.2f, 3.4f, 0.6f),
            new Rect(1.4f, 13.2f, 3.4f, 0.6f),
            new Rect(-4.6f, 13.4f, 0.6f, 3.8f),
        };

        public static readonly Vector2 Spawn = new Vector2(-5.4f, -13.6f);

        public static Place[] Places => Places_;

        /// <summary>镇内道路 + 每座新城到镇子的公路（和地形 splat 用同一套端点）。</summary>
        public static List<Road> Roads()
        {
            var list = new List<Road>(VillageRoads);
            var cities = CityData.Cities;
            for (int i = 0; i < cities.Length; i++)
            {
                var c = cities[i];
                if (!c.Generated) continue;
                list.Add(new Road(Vector2.zero, c.Center, 4.2f));
                float rad = c.Radius;
                list.Add(new Road(c.Center + new Vector2(0f, -rad * 0.9f),
                                  c.Center + new Vector2(0f, rad * 0.9f), 4.0f));
                list.Add(new Road(c.Center + new Vector2(-rad * 0.9f, 0f),
                                  c.Center + new Vector2(rad * 0.9f, 0f), 3.6f));
            }
            return list;
        }

        public static IEnumerable<Rect> Bunkers => Barricades;
    }
}
