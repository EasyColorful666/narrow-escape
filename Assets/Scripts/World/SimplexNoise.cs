using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 自带实现的二维单纯形噪声。不用 Mathf.PerlinNoise 有两个原因：
    /// 一是它的实现细节不保证跨 Unity 版本一致，存档里的世界会漂；
    /// 二是它只有单层，做丘陵需要自己叠 fBm，不如一次写清楚。
    /// 这里用整数置换表 + 固定种子，任何时候、任何平台结果都一样。
    /// </summary>
    public sealed class SimplexNoise
    {
        private static readonly float F2 = 0.5f * (Mathf.Sqrt(3f) - 1f);
        private static readonly float G2 = (3f - Mathf.Sqrt(3f)) / 6f;

        private static readonly Vector2[] Grad2 =
        {
            new Vector2(1f, 1f), new Vector2(-1f, 1f), new Vector2(1f, -1f), new Vector2(-1f, -1f),
            new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f)
        };

        private readonly int[] _perm = new int[512];

        public SimplexNoise(int seed)
        {
            var p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;

            // xorshift：避免 System.Random 的实现在不同运行时不保证一致
            uint s = (uint)seed;
            if (s == 0) s = 0x9E3779B9u;
            for (int i = 255; i > 0; i--)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                int j = (int)(s % (uint)(i + 1));
                (p[i], p[j]) = (p[j], p[i]);
            }

            for (int i = 0; i < 512; i++) _perm[i] = p[i & 255];
        }

        /// <summary>返回约 [-1, 1] 的噪声值。</summary>
        public float Sample(float x, float y)
        {
            float s = (x + y) * F2;
            int i = FastFloor(x + s);
            int j = FastFloor(y + s);

            float t = (i + j) * G2;
            float x0 = x - (i - t);
            float y0 = y - (j - t);

            int i1 = x0 > y0 ? 1 : 0;
            int j1 = x0 > y0 ? 0 : 1;

            float x1 = x0 - i1 + G2;
            float y1 = y0 - j1 + G2;
            float x2 = x0 - 1f + 2f * G2;
            float y2 = y0 - 1f + 2f * G2;

            int ii = i & 255;
            int jj = j & 255;

            float n0 = Corner(ii + _perm[jj], x0, y0);
            float n1 = Corner(ii + i1 + _perm[jj + j1], x1, y1);
            float n2 = Corner(ii + 1 + _perm[jj + 1], x2, y2);

            // 70 是二维单纯形的经验归一化系数，让结果落在 ±1 附近
            return 70f * (n0 + n1 + n2);
        }

        /// <summary>分形叠加。octaves 越多越细，但每多一层就多一次采样。</summary>
        public float Fbm(float x, float y, int octaves, float gain = 0.5f, float lacunarity = 2f)
        {
            float sum = 0f;
            float amp = 1f;
            float norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += Sample(x, y) * amp;
                norm += amp;
                amp *= gain;
                x *= lacunarity;
                y *= lacunarity;
            }
            return norm > 0f ? sum / norm : 0f;
        }

        private float Corner(int hash, float x, float y)
        {
            float t = 0.5f - x * x - y * y;
            if (t <= 0f) return 0f;
            Vector2 g = Grad2[hash & 7];
            t *= t;
            return t * t * (g.x * x + g.y * y);
        }

        private static int FastFloor(float v)
        {
            int i = (int)v;
            return v < i ? i - 1 : i;
        }
    }
}
