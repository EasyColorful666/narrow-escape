// 体积光（屏幕空间径向光轴 / god rays）。
//
// 为什么不用 Post Processing Stack：项目只跑 Built-in RP + 程序化世界，
// 为了一个光轴去引入整套后处理不划算。这里三段式最省：
//   1) bright pass —— 只留比阈值亮的部分（天空/太阳/亮面）
//   2) 朝太阳屏幕位置做径向模糊 —— 亮部被"拉"成光柱
//   3) 叠加回原图
// 全屏在半分辨率上算，WebGL / 手机也能扛。
Shader "NarrowEscape/SunShafts"
{
    Properties
    {
        _MainTex ("Base", 2D) = "white" {}
        _Threshold ("亮度阈值", Range(0, 1)) = 0.70
        _Radius ("径向长度", Range(0, 1)) = 0.55
        _Intensity ("强度", Range(0, 3)) = 0.85
        _NearCut ("近处剔除距离（米）", Float) = 10
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _MainTex;
        sampler2D _ShaftsTex;
        UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
        float4 _SunPos;          // xy = 太阳的视口坐标
        float _Threshold;
        float _Radius;
        float _Intensity;
        float _Fade;             // 太阳出屏/入夜时整体淡出
        float _NearCut;          // 这个距离以内的东西不参与提亮（人物/枪械）
        ENDCG

        // ---------------------------------------------------------- 0 bright
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            fixed4 frag (v2f_img i) : SV_Target
            {
                fixed3 c = tex2D(_MainTex, i.uv).rgb;
                float lum = dot(c, float3(0.299, 0.587, 0.114));
                c *= saturate((lum - _Threshold) / max(1.0 - _Threshold, 0.001));

                // 近处剔除：第三人称视角下人物永远是最亮的一块，不挡掉的话
                // 光轴会从"人身上"放射出去，看着像人自己在发光（实测就是这个 bug）。
                // 深度纹理 0 = 远平面，所以没开深度时这里 saturate 出来是 1，安全。
                float eye = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv));
                c *= saturate((eye - _NearCut) / 8.0);
                return fixed4(c, 1);
            }
            ENDCG
        }

        // ---------------------------------------------------------- 1 径向模糊
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #define STEPS 40

            fixed4 frag (v2f_img i) : SV_Target
            {
                float2 dir = (_SunPos.xy - i.uv) * _Radius / STEPS;
                float2 p = i.uv;
                fixed3 sum = 0;
                float w = 0;

                // 越界采样直接丢弃：不然屏幕边缘的亮像素会被拉成一条硬白光带
                for (int k = 0; k < STEPS; k++)
                {
                    p += dir;
                    float inside = step(0.0, p.x) * step(p.x, 1.0)
                                 * step(0.0, p.y) * step(p.y, 1.0);
                    float f = 1.0 - k / (float)STEPS;
                    sum += tex2D(_MainTex, p).rgb * f * inside;
                    w += f;
                }
                return fixed4(sum / max(w, 0.001), 1);
            }
            ENDCG
        }

        // ---------------------------------------------------------- 2 叠加
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            fixed4 frag (v2f_img i) : SV_Target
            {
                fixed3 base = tex2D(_MainTex, i.uv).rgb;
                fixed3 ray = tex2D(_ShaftsTex, i.uv).rgb;
                // 加色混合：光轴是"光"，不该压暗画面任何地方
                return fixed4(base + ray * _Intensity * _Fade, 1);
            }
            ENDCG
        }
    }
    FallBack Off
}
