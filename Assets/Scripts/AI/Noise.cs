using System;
using UnityEngine;

namespace NarrowEscape.AI
{
    /// <summary>
    /// 噪声总线（原 Godot 版 NoiseUtil 的移植）。
    ///
    /// 僵尸的"听觉"不该每只都做一次距离遍历，也不该被墙挡住就听不见：
    /// 发声方只广播一条 (位置, 半径, 响度)，由僵尸自己判断在不在范围内。
    /// 这样跑步、开枪、砸门、破门都能用同一条通道，加新声源不用改 AI。
    /// </summary>
    public static class Noise
    {
        public struct Event
        {
            public Vector3 Pos;
            public float Radius;
            public float Loudness;
        }

        public static event Action<Event> Made;

        public static void Ping(Vector3 pos, float radius, float loudness = 1f)
            => Made?.Invoke(new Event { Pos = pos, Radius = radius, Loudness = loudness });
    }
}
