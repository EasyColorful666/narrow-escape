// 地形三路混合：草地 / 泥土 / 沙地（原 Godot 版 terrain.gdshader 的移植）。
//
// 为什么不用 Unity 的 Terrain 系统：整个世界是运行时生成的 768m 海岛，
// Terrain 的 splat 需要预先分配 alphamap 分辨率，16 块分块反而更省也更好控。
//
// 与原版的两点差别：
//   · 原版是"运行时烘一张 splat 贴图"，这里是"顶点色当权重"——
//     分块网格 1m 一个点，1m 的过渡带在地面上看不出来，还省掉一张大贴图；
//   · 原版三通道是 草/土/沥青（村庄铺装），这里第三通道改成沙：
//     这座岛的海岸线比村道重要得多，沙滩要一路铺到水线。
// 采样尺度照抄原版：detail 0.42/m（2.4m 一张）+ macro 0.09/m 打散重复感。
Shader "NarrowEscape/TerrainSplat"
{
    Properties
    {
        _GrassAlbedo ("草地", 2D) = "white" {}
        _GrassNormal ("草地法线", 2D) = "bump" {}
        _DirtAlbedo ("泥土", 2D) = "white" {}
        _DirtNormal ("泥土法线", 2D) = "bump" {}
        _SandAlbedo ("沙地", 2D) = "white" {}
        _SandNormal ("沙地法线", 2D) = "bump" {}

        _DetailScale ("细节尺度 (每米)", Float) = 0.42
        _MacroScale ("宏观尺度 (每米)", Float) = 0.09
        _BumpScale ("法线强度", Range(0, 2)) = 0.9
        _Smoothness ("光滑度", Range(0, 1)) = 0.07
        _Brightness ("整体亮度", Range(0.5, 3)) = 1.18

        _SandColor ("沙地色", Color) = (1.58, 1.45, 1.14, 1)
        _DirtColor ("泥土色", Color) = (1.06, 0.97, 0.85, 1)
        _GrassColor ("草地色", Color) = (1.12, 1.26, 0.96, 1)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 300

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        sampler2D _GrassAlbedo, _GrassNormal;
        sampler2D _DirtAlbedo, _DirtNormal;
        sampler2D _SandAlbedo, _SandNormal;
        float _DetailScale, _MacroScale, _BumpScale, _Smoothness, _Brightness;
        fixed4 _SandColor, _DirtColor, _GrassColor;

        struct Input
        {
            float3 worldPos;
            float4 color : COLOR;      // r 草 / g 土 / b 沙
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float2 dp = IN.worldPos.xz * _DetailScale;
            float2 mp = IN.worldPos.xz * _MacroScale;

            // 权重不归一化：过渡带靠"两边都有值"自然交叠，再统一除总和
            float3 w = IN.color.rgb;
            float sum = max(w.r + w.g + w.b, 1e-3);
            w /= sum;

            // 宏观明暗：拿草地贴图当低频噪声用，同一片草地才不会像壁纸
            float macro = lerp(0.90, 1.10, tex2D(_GrassAlbedo, mp).r);

            fixed3 gc = tex2D(_GrassAlbedo, dp).rgb * _GrassColor.rgb;
            fixed3 dc = tex2D(_DirtAlbedo, dp).rgb * _DirtColor.rgb;
            fixed3 sc = tex2D(_SandAlbedo, dp).rgb * _SandColor.rgb;

            o.Albedo = (gc * w.r + dc * w.g + sc * w.b) * macro * _Brightness;
            o.Smoothness = _Smoothness;
            o.Metallic = 0.0;

            // 法线：三张各自 unpack 后按同一组权重混合，再压回切线空间
            float3 gn = UnpackNormal(tex2D(_GrassNormal, dp));
            float3 dn = UnpackNormal(tex2D(_DirtNormal, dp));
            float3 sn = UnpackNormal(tex2D(_SandNormal, dp));
            float3 n = gn * w.r + dn * w.g + sn * w.b;
            n = lerp(float3(0, 0, 1), normalize(n), _BumpScale);
            o.Normal = n;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
