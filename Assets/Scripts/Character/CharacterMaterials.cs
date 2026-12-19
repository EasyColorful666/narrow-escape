using UnityEngine;

namespace NarrowEscape.Character
{
    /// <summary>
    /// 角色材质：用原工程的贴图（Swat_0/1 底色 + Swat_4/5 法线，
    /// zombie_0/3 + zombie_1）现场拼 Standard 材质。
    ///
    /// 为什么不在 FBX 里"提取材质"：这两个 FBX 是 Mixamo 导出的，材质槽指向的是
    /// 下载包里的外部贴图，Unity 导入后 _MainTex 是空的 —— 这就是模型一片惨白的原因。
    /// 贴图本来就在（Godot 版拿的是同一套），手动接管着色器参数反而更可控：
    /// 人体皮肤要高粗糙低金属，装具的尼龙要略高光，法线强度也得按部件分开调。
    /// </summary>
    public static class CharacterMaterials
    {
        const string Dir = "Characters/";

        static Material _playerBody, _playerHead, _zombieBody, _zombieHair;

        static Texture2D Tex(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var t = Resources.Load<Texture2D>(Dir + name);
            if (t == null) Debug.LogWarning("[mat] 缺贴图 " + name);
            return t;
        }

        static Material Make(string name, string albedo, string normal, float smooth, float metallic, float bump,
                             Color? tint = null)
        {
            var shader = Shader.Find("Standard");
            var m = new Material(shader) { name = name };
            var a = Tex(albedo);
            if (a != null) m.SetTexture("_MainTex", a);
            else m.SetColor("_Color", new Color(0.55f, 0.53f, 0.50f));

            // Swat 贴图本身接近白模，日照下会烧成一块白，顺带把人物顶成体积光的光源。
            // 这里用 _Color 乘一层灰，比降日照强度更精准（地面不受影响）。
            m.SetColor("_Color", tint ?? new Color(0.66f, 0.65f, 0.62f));

            var n = Tex(normal);
            if (n != null)
            {
                m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_BumpMap", n);
                m.SetFloat("_BumpScale", bump);
            }
            m.SetFloat("_Glossiness", smooth);
            m.SetFloat("_Metallic", metallic);
            // 关掉高光与环境反射：Standard 的掠射角菲涅尔会把天空反射成
            // 一圈惨白描边（像人物自己在发光），人物又是背光面朝向镜头，
            // 只靠漫反射 + 环境光反而更贴合原版。这里保留一点粗糙高光即可。
            m.SetFloat("_SpecularHighlights", 0f);
            m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.SetFloat("_GlossyReflections", 0f);
            m.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            return m;
        }

        public static Material PlayerBody =>
            _playerBody ??= Make("swat_body", "Swat_0", "Swat_4", 0.10f, 0.0f, 0.9f,
                                 new Color(0.62f, 0.61f, 0.58f));

        public static Material PlayerHead =>
            _playerHead ??= Make("swat_head", "Swat_1", "Swat_5", 0.12f, 0.0f, 0.6f,
                                 new Color(0.62f, 0.60f, 0.56f));

        public static Material ZombieBody =>
            _zombieBody ??= Make("zombie_body", "zombie_0", "zombie_3", 0.16f, 0.0f, 1.0f);

        public static Material ZombieHair =>
            _zombieHair ??= Make("zombie_hair", "zombie_1", null, 0.12f, 0f, 1f);

        /// <summary>按材质名把 FBX 自带的白模材质换成真材质。</summary>
        public static void Apply(GameObject model, bool zombie)
        {
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mats = smr.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string n = mats[i] != null ? mats[i].name.ToLowerInvariant() : "";
                    if (n.Contains("hair"))
                        mats[i] = zombie ? ZombieHair : PlayerHead;
                    else if (n.Contains("head"))
                        mats[i] = zombie ? ZombieBody : PlayerHead;
                    else
                        mats[i] = zombie ? ZombieBody : PlayerBody;
                }
                smr.sharedMaterials = mats;
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                // 玩家接阴影：不接的话整个人是"打光板"，怎么调都像贴上去的
                smr.receiveShadows = !zombie;
                smr.skinnedMotionVectors = false;
            }
        }
    }
}
