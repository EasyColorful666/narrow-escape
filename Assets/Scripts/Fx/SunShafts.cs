using UnityEngine;

namespace NarrowEscape.Fx
{
    /// <summary>
    /// 太阳体积光（屏幕空间 god rays）。挂在主相机上，用 OnRenderImage 三段处理：
    /// bright pass → 朝太阳方向的径向模糊 → 加色叠回。
    ///
    /// 为什么值得做：这个世界的天空是自绘的、雾也是线性雾，白天画面里
    /// 最缺的就是"空气感"。光轴一加，树影/屋檐之间的空隙会自己亮起来，
    /// 比单纯调高曝光更像真实日照（后者只会把人物一起推白）。
    ///
    /// 太阳位置怎么来：平行光的 forward 是光线方向，所以太阳在
    /// 「相机位置 - forward × 500m」方向上，投到视口就知道该往哪拉。
    /// 太阳出屏或入夜时整体淡出，不会留一条假光带。
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class SunShafts : MonoBehaviour
    {
        public Light Sun;
        [Range(0f, 1f)] public float Threshold = 0.90f;
        [Range(0f, 1f)] public float Radius = 0.26f;
        [Range(0f, 3f)] public float Intensity = 0.40f;
        [Range(0.25f, 1f)] public float ResolutionScale = 0.5f;

        /// <summary>比这更近的像素不参与提亮：人物/枪械永远比场景亮，
        /// 不剔除的话光轴会以人身为圆心放射（看着像人在发光）。</summary>
        public float NearCut = 12f;

        Material _mat;
        static Shader _shader;

        static readonly int SunPosId = Shader.PropertyToID("_SunPos");
        static readonly int FadeId = Shader.PropertyToID("_Fade");
        static readonly int ShaftsId = Shader.PropertyToID("_ShaftsTex");
        static readonly int ThresholdId = Shader.PropertyToID("_Threshold");
        static readonly int RadiusId = Shader.PropertyToID("_Radius");
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int NearCutId = Shader.PropertyToID("_NearCut");

        void OnEnable()
        {
            // bright pass 要读深度才知道"这块离镜头多远"
            var cam = GetComponent<Camera>();
            if (cam != null) cam.depthTextureMode |= DepthTextureMode.Depth;
        }

        void Start()
        {
            if (Sun != null) return;
            var lights = FindObjectsOfType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional)
                {
                    Sun = lights[i];
                    break;
                }
            }
        }

        void OnDisable()
        {
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
        }

        void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            if (Sun == null || !Sun.isActiveAndEnabled || Sun.intensity < 0.15f)
            {
                Graphics.Blit(src, dst);
                return;
            }

            if (_shader == null) _shader = Shader.Find("NarrowEscape/SunShafts");
            if (_shader == null)
            {
                Graphics.Blit(src, dst);
                return;
            }
            if (_mat == null) _mat = new Material(_shader) { hideFlags = HideFlags.HideAndDontSave };

            var cam = GetComponent<Camera>();
            Vector3 sunWorld = cam.transform.position - Sun.transform.forward * 500f;
            Vector3 vp = cam.WorldToViewportPoint(sunWorld);
            if (vp.z <= 0f)
            {
                Graphics.Blit(src, dst);
                return;
            }

            float off = Mathf.Max(Mathf.Max(-vp.x, vp.x - 1f), Mathf.Max(-vp.y, vp.y - 1f));
            // 只认"太阳真的在画面里"：一旦出屏就整段关掉。宁可没有光轴，
            // 也不要屏幕上那些朝太阳方向拉出来的白丝 —— 那比没效果更出戏。
            float fade = Mathf.Clamp01(1f - off * 25f);
            fade *= Mathf.Clamp01((Sun.intensity - 0.15f) / 1.2f);
            if (fade <= 0.002f)
            {
                Graphics.Blit(src, dst);
                return;
            }

            _mat.SetVector(SunPosId, new Vector4(vp.x, vp.y, 0f, 0f));
            _mat.SetFloat(FadeId, fade);
            _mat.SetFloat(ThresholdId, Threshold);
            _mat.SetFloat(RadiusId, Radius);
            _mat.SetFloat(IntensityId, Intensity);
            _mat.SetFloat(NearCutId, NearCut);

            int w = Mathf.Max(64, (int)(src.width * ResolutionScale));
            int h = Mathf.Max(64, (int)(src.height * ResolutionScale));
            var bright = RenderTexture.GetTemporary(w, h, 0, src.format);
            var shafts = RenderTexture.GetTemporary(w, h, 0, src.format);

            Graphics.Blit(src, bright, _mat, 0);
            Graphics.Blit(bright, shafts, _mat, 1);
            _mat.SetTexture(ShaftsId, shafts);
            Graphics.Blit(src, dst, _mat, 2);

            RenderTexture.ReleaseTemporary(bright);
            RenderTexture.ReleaseTemporary(shafts);
        }
    }
}
