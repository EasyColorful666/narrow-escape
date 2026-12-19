using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 海岛高度场。纯函数，不依赖场景，可以在编辑器里离线跑、也能被存档/寻路复用。
    ///
    /// 三圈结构（按到原点的半径）：
    ///   r &lt; LandR       陆地，几座城市的台地压平，其余是起伏丘陵
    ///   LandR~BeachR   沙滩，从陆地高度一路降到海床
    ///   r &gt; BeachR      海域（海床 -7m，上面铺一张水面）
    ///
    /// 注意噪声是自带的 SimplexNoise，不用 Mathf.PerlinNoise：
    /// 后者的实现细节不保证跨 Unity 版本一致，同一个种子会生成不同的岛。
    /// </summary>
    public static class IslandTerrain
    {
        private static SimplexNoise _n1;
        private static SimplexNoise _n2;
        private static int _builtSeed = int.MinValue;

        // 台地：中心、半径、过渡宽度、高度。城市坐标直接喂进来，保证建筑落在平地上
        private struct Pad
        {
            public Vector2 Center;
            public float Radius;
            public float Blend;
            public float Height;
        }

        private static Pad[] _pads;

        private static void EnsureInit()
        {
            if (_n1 != null && _builtSeed == GameConfig.SurfaceSeed) return;

            _n1 = new SimplexNoise(GameConfig.SurfaceSeed);
            _n2 = new SimplexNoise(GameConfig.SurfaceSeed + 77);
            _builtSeed = GameConfig.SurfaceSeed;

            var pads = new System.Collections.Generic.List<Pad>
            {
                new Pad { Center = Vector2.zero, Radius = GameConfig.StartFlatR, Blend = 30f, Height = 0f }
            };
            foreach (var c in CityData.Cities)
            {
                if (!c.Generated) continue;
                pads.Add(new Pad { Center = c.Center, Radius = c.Radius, Blend = 26f, Height = c.Height });
            }
            _pads = pads.ToArray();
        }

        /// <summary>世界坐标 (x,z) 处的地表高度（米）。</summary>
        public static float HeightAt(float x, float z)
        {
            EnsureInit();

            float r = Mathf.Sqrt(x * x + z * z);

            // 陆地起伏。噪声在海岸附近会掉到负值，先抬到水面以上，
            // 否则岸线会碎成一堆浅水坑，空气墙也就埋得毫无意义。
            float baseH = Mathf.Max(
                _n1.Fbm(x * 0.0075f, z * 0.0075f, 4, 0.5f) * GameConfig.HillsHeight
                + _n2.Sample(x * 0.028f, z * 0.028f) * 1.6f,
                0.35f);

            // 沙滩：LandR 到 BeachR 之间从陆地高度压到海床
            float shore = SmoothStep(GameConfig.LandR, GameConfig.BeachR, r);
            float h = Mathf.Lerp(baseH, GameConfig.SeaFloor, shore);

            h = ApplyPads(x, z, h);

            // 海床再抖一点，水下不至于像块镜子（水是半透的，看得见）
            if (shore > 0.6f)
                h += _n2.Sample(x * 0.0616f, z * 0.0616f) * 1.1f * shore;   // *2.2 后的频率

            return h;
        }

        public static Vector3 NormalAt(float x, float z)
        {
            const float e = GameConfig.NormalSampleStep;
            float hl = HeightAt(x - e, z);
            float hr = HeightAt(x + e, z);
            float hd = HeightAt(x, z - e);
            float hu = HeightAt(x, z + e);
            // 中心差分：梯度指向"上坡"，法线是它的反向再加上世界 up
            var n = new Vector3(hl - hr, 2f * e, hd - hu);
            return n.normalized;
        }

        private static float ApplyPads(float x, float z, float h)
        {
            for (int i = 0; i < _pads.Length; i++)
            {
                var p = _pads[i];
                float d = Vector2.Distance(new Vector2(x, z), p.Center);
                float w = 1f - SmoothStep(p.Radius, p.Radius + p.Blend, d);
                if (w <= 0.001f) continue;
                // 台地本身留一点点起伏，完全死平看着像水泥地
                float micro = _n2.Sample(x * 0.084f, z * 0.084f) * 0.06f;
                h = Mathf.Lerp(h, p.Height + micro, w);
            }
            return h;
        }

        /// <summary>GLSL 语义的 smoothstep（Unity 的 Mathf.SmoothStep 是另一回事）。</summary>
        public static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}
