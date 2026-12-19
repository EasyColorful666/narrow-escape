// 昼夜天空（原 Godot 版 sky_daynight.gdshader 的移植）。
//
// 为什么自绘而不是用 Unity 自带的 Procedural Skybox：
//   · 自带那套是物理大气，参数之间互相牵扯，想调出"黄昏整片地平线发橙"要试很久；
//   · 这套只有渐变 + 太阳辉光 + 星点 + 两层云噪声，全是几句乘加，
//     集显和 WebGL 上也能每帧跑。
// 所有颜色由 DayNight.cs 每帧推过来，shader 自己不做时间计算。
Shader "NarrowEscape/SkyDayNight"
{
    Properties
    {
        _ZenithColor  ("天顶色", Color) = (0.13, 0.27, 0.52, 1)
        _HorizonColor ("地平线色", Color) = (0.56, 0.64, 0.72, 1)
        _GroundColor  ("地面色", Color) = (0.05, 0.05, 0.05, 1)
        _SunsetColor  ("霞光色", Color) = (0.99, 0.52, 0.22, 1)
        _SunDir       ("太阳方向", Vector) = (0.35, 0.55, 0.42, 0)
        _MoonDir      ("月亮方向", Vector) = (-0.35, 0.55, -0.42, 0)
        _Sunset       ("霞光强度", Range(0, 1)) = 0
        _Night        ("夜晚强度", Range(0, 1)) = 0
        _StarAmount   ("星点", Range(0, 1)) = 0
        _CloudAmount  ("云量", Range(0, 1)) = 0.34
        _CloudDrift   ("云漂移", Float) = 0
        _CloudLit     ("云的受光色", Color) = (0.97, 0.96, 0.94, 1)
        _Exposure     ("曝光", Float) = 1
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            fixed4 _ZenithColor, _HorizonColor, _GroundColor, _SunsetColor, _CloudLit;
            float4 _SunDir, _MoonDir;
            float _Sunset, _Night, _StarAmount, _CloudAmount, _CloudDrift, _Exposure;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = normalize(mul((float3x3)unity_ObjectToWorld, v.vertex.xyz));
                return o;
            }

            // 便宜的值噪声：三次 hash + 平滑插值，两层就够云的形状
            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1));
                float d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                float up = saturate(dir.y);

                // ---------------------------------------------------- 渐变底
                float3 col = lerp(_HorizonColor, _ZenithColor, pow(up, 0.55));
                // 地平线以下压暗：不能看到"天在脚底下"，但也不要一刀切黑
                col = lerp(col, _GroundColor, saturate(-dir.y * 3.2));

                // ---------------------------------------------------- 霞光
                // 只在太阳那侧的地平线附近亮，垂直方向衰减很快 —— 这才是黄昏的样子
                float2 dh = normalize(float2(dir.x, dir.z) + 1e-5);
                float2 sh = normalize(float2(_SunDir.x, _SunDir.z) + 1e-5);
                float side = saturate(dot(dh, sh) * 0.5 + 0.5);
                float band = exp(-abs(dir.y) * 5.5);
                col = lerp(col, _SunsetColor, _Sunset * band * side * side * 0.85);

                // ---------------------------------------------------- 太阳 / 月亮
                float3 sunDir = normalize(_SunDir.xyz);
                float sd = saturate(dot(dir, sunDir));
                float sun = pow(sd, 1400.0) * 6.0 + pow(sd, 18.0) * 0.35;
                col += lerp(_SunsetColor, float3(1.0, 0.98, 0.92), 1.0 - _Sunset) * sun * (1.0 - _Night);

                float3 moonDir = normalize(_MoonDir.xyz);
                float md = saturate(dot(dir, moonDir));
                float moon = pow(md, 2000.0) * 3.0 + pow(md, 40.0) * 0.12;
                col += float3(0.82, 0.88, 1.0) * moon * _Night;

                // ---------------------------------------------------- 星
                if (_StarAmount > 0.001)
                {
                    float2 sp = dir.xz / max(dir.y + 0.35, 0.08) * 26.0;
                    float h = hash21(floor(sp));
                    float star = step(0.9955, h) * (0.5 + 0.5 * sin(h * 800.0 + _Time.y * 0.7));
                    col += star * _StarAmount * saturate(dir.y * 3.0);
                }

                // ---------------------------------------------------- 云
                if (_CloudAmount > 0.001)
                {
                    float2 cp = dir.xz / max(dir.y + 0.22, 0.10) * 1.35;
                    cp.x += _CloudDrift;
                    float n = vnoise(cp) * 0.62 + vnoise(cp * 2.7 + 13.1) * 0.38;
                    float cloud = smoothstep(1.0 - _CloudAmount, 1.0 - _CloudAmount + 0.32, n)
                                  * saturate(dir.y * 4.0);
                    col = lerp(col, _CloudLit, cloud * 0.72);
                }

                return fixed4(col * _Exposure, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
