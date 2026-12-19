using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>一个"可以搜"的点位：世界坐标 + 朝向 + 容器类型。</summary>
    public struct LootAnchor
    {
        public Vector3 Pos;
        public float Yaw;      // 弧度
        public string Kind;    // crate / barrel / drum / medbox / cabinet / drawer / locker
        public string Fixed;   // 非空 = 固定内容（新手补给），空 = 按容器掉落表掷骰
        public bool Storage;   // true = 拉开式（柜子/抽屉），false = 砸开式（箱/桶）

        public LootAnchor(Vector3 pos, float yaw, string kind, bool storage = false, string fixedLoot = null)
        {
            Pos = pos; Yaw = yaw; Kind = kind; Storage = storage; Fixed = fixedLoot;
        }
    }

    /// <summary>
    /// 全世界可搜刮点位的登记处。Village / Cities 建房时往里塞，LootProps 统一实例化。
    ///
    /// 两层表分开：<see cref="Spots"/> 是"砸开"的可破坏容器，<see cref="Storage"/>
    /// 是"拉开"的柜子抽屉 —— 布置时是两套节点（Breakable / StorageUnit），
    /// 存档里也是两组不同的下标，混在一起会串档。
    /// </summary>
    public static class LootSites
    {
        /// <summary>砸开式容器：[x, z, 类型, yaw(度)]</summary>
        public static readonly (float X, float Z, string Kind, float Yaw)[] Spots =
        {
            // 出生点附近（一进游戏就能试手）
            (-6.2f, -14.6f, "crate", 22.9f),
            (-9.4f, -14.0f, "barrel", 0f),
            (2.6f, -8.2f, "crate", 63.0f),
            (-4.4f, -6.4f, "drum", 0f),
            // 民居 A（砖房）
            (-20.4f, -20.6f, "crate", 45.8f),
            (-28.6f, -15.9f, "crate", 11.5f),
            (-22.0f, -14.9f, "medbox", 0f),
            // 民居 B（木板房）
            (19.6f, -24.4f, "crate", 28.6f),
            (25.0f, -19.4f, "medbox", 0f),
            (18.6f, -19.2f, "barrel", 0f),
            // 仓库
            (24.4f, 24.6f, "crate", 17.2f),
            (30.2f, 26.2f, "crate", 68.8f),
            (35.6f, 34.8f, "drum", 0f),
            (22.2f, 34.2f, "barrel", 0f),
            (38.2f, 30.0f, "drum", 0f),
            (27.0f, 35.6f, "crate", 40.1f),
            // 加油站
            (-37.2f, 24.2f, "crate", 22.9f),
            (-32.0f, 29.0f, "medbox", 0f),
            (-30.6f, 27.4f, "barrel", 0f),
            (-25.8f, 24.4f, "drum", 0f),
            (-22.2f, 27.2f, "drum", 0f),
            // 检查站
            (0.0f, 15.2f, "crate", 11.5f),
            (-3.2f, 18.6f, "barrel", 0f),
            (3.2f, 11.8f, "drum", 0f),
            (6.2f, 17.0f, "crate", 51.6f),
            // 街道
            (-6.6f, -2.2f, "barrel", 0f),
            (6.6f, 3.4f, "crate", 28.6f),
            (-6.4f, -24.2f, "drum", 0f),
            (6.4f, -30.6f, "crate", 80.2f),
            (-7.0f, 30.4f, "drum", 0f),
            (7.2f, 21.8f, "barrel", 0f),
            (0.8f, -40.0f, "barrel", 0f),
        };

        /// <summary>
        /// 拉开式家具：[x, z, 类型, yaw(度)]。门在模型本地 -Z 面上，
        /// 所以"门朝哪"就是本地 -Z 朝向：靠西墙 → 朝 +X（270°），靠东墙 → 朝 -X（90°），
        /// 靠北墙 → 朝 +Z（180°），靠南墙 → 朝 -Z（0°）。写反就是背板对着屋子。
        /// </summary>
        public static readonly (float X, float Z, string Kind, float Yaw)[] Storage =
        {
            // 民居 A（砖房）：西墙两窗之间 / 南墙两窗之间 / 东墙门内侧
            (-29.3f, -17.8f, "cabinet", 270f),
            (-23.0f, -14.3f, "drawer", 0f),
            (-18.45f, -16.3f, "drawer", 90f),
            // 民居 B（木板房）
            (17.9f, -23.6f, "drawer", 270f),
            (26.2f, -19.2f, "cabinet", 90f),
            // 仓库
            (21.4f, 36.2f, "locker", 270f),
            (33.0f, 22.7f, "locker", 180f),
            // 加油站
            (-29.5f, 29.0f, "cabinet", 90f),
            (-37.0f, 23.0f, "drawer", 180f),
        };

        /// <summary>新手保底补给：[物品, 数量, x, z]。直接撒在地上，一进游戏就能摸到枪。</summary>
        public static readonly (string Id, int Count, float X, float Z)[] Starter =
        {
            ("pistol", 1, -5.55f, -13.35f),
            ("ammo_9mm", 24, -5.15f, -13.75f),
            ("pack_small", 1, -5.95f, -13.05f),
            ("gloves", 1, -6.25f, -13.55f),
        };

        public static readonly List<LootAnchor> Anchors = new List<LootAnchor>(256);

        public static void Clear() => Anchors.Clear();

        public static void Add(Vector3 worldPos, float yaw, string kind, bool storage, string fixedLoot = null)
            => Anchors.Add(new LootAnchor(worldPos, yaw, kind, storage, fixedLoot));

        public static void AddSpot(float x, float z, float yawDeg, string kind)
        {
            var p = new Vector3(x, IslandTerrain.HeightAt(x, z), z);
            Add(p, yawDeg * Mathf.Deg2Rad, kind, false);
        }

        public static void AddStorage(float x, float z, float yawDeg, string kind)
        {
            var p = new Vector3(x, IslandTerrain.HeightAt(x, z), z);
            Add(p, yawDeg * Mathf.Deg2Rad, kind, true);
        }
    }
}
