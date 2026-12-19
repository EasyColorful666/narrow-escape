using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 三座程序化城市的坐标。位置写死（玩家要能记住"北边那座城"，地图也画得出来），
    /// 布局由各自的种子掷骰 —— 同一个种子每次进游戏完全一致，存档才对得上。
    /// 起始小镇不在这里：它是手工搭建的，只把坐标登记给地形压台地用。
    /// </summary>
    public static class CityData
    {
        public struct City
        {
            public string Name;
            public Vector2 Center;
            public float Radius;
            public float Height;
            public int Seed;
            public bool Generated;

            public City(string name, Vector2 center, float radius, float height, int seed, bool generated)
            {
                Name = name; Center = center; Radius = radius;
                Height = height; Seed = seed; Generated = generated;
            }
        }

        public static readonly City[] Cities =
        {
            new City("起始小镇", new Vector2(0f, 0f), 58f, 0f, 8848, false),
            new City("北岭", new Vector2(-168f, -140f), 46f, 0.35f, 12007, true),
            new City("东港", new Vector2(186f, -46f), 44f, 0.25f, 33017, true),
            new City("南谷", new Vector2(24f, 176f), 42f, 0.5f, 60231, true),
        };

        public const float FloorHeight = 3f;   // 层高
        public const float WallThickness = 0.26f;
        public const float CullDistance = 260f;
    }
}
