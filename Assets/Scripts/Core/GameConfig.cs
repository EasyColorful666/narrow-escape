using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 全局世界常量。数值直接沿袭 Godot 版：一张 768m 的海岛，三圈结构
    /// （陆地 / 沙滩 / 海），四块台地各压平一座城。
    /// 改动这里会同时影响地形、碰撞、城市布局与存档里的坐标，不要随手调。
    /// </summary>
    public static class GameConfig
    {
        public const float WorldSize = 768f;
        public const float Half = WorldSize * 0.5f;

        public const float LandR = 300f;    // 陆地边缘
        public const float BeachR = 334f;   // 沙滩没了、开始是海
        public const float SeaLevel = -1.15f;
        public const float SeaFloor = -7f;
        public const float WallR = 306f;    // 空气墙半径（落在沙滩上、水线以内）
        public const float StartFlatR = 58f;

        public const float SurfaceStep = 3f;      // 地形网格步长（米）
        public const int SurfaceSeed = 20261106;
        public const float HillsHeight = 7.5f;

        // 出生点：起始小镇台地中央偏南，和 Godot 版同一个位置
        public static readonly Vector3 Spawn = new Vector3(-7.2f, 0f, -10f);
        // Godot 的 yaw 0.35rad 对应朝向 (-sin, 0, -cos)；换算成 Unity 的 Y 轴旋转角
        public const float SpawnYawDeg = 200.07f;

        public const int ChunksPerAxis = 4;       // 4×4=16 块，保住视锥剔除粒度
        public const float ChunkSize = WorldSize / ChunksPerAxis;

        /// <summary>地表法线用的采样间隔（米）。太小会放大噪声毛刺，太大顶面会发糊。</summary>
        public const float NormalSampleStep = 1.5f;
    }
}
