using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 材质库：贴图来自原 Godot 工程的 assets/textures（已在 Assets/Resources/Textures 下），
    /// 每套是 albedo + normal 两张。
    ///
    /// 真实感的来源不是"更花哨的着色器"，而是三件事同时成立：
    ///   1) 表面有微观起伏（法线贴图）—— 平整的纯色方块在任何光照下都像塑料；
    ///   2) 高光有层次（roughness/metallic 分开设）—— 铁皮和木头不能同样反光；
    ///   3) UV 密度全世界一致（见 MeshBuilder）—— 砖块不会被拉伸成大花脸。
    /// 这三条在 Built-in RP 的 Standard shader 上就够，不需要 URP。
    /// </summary>
    public static class MatLib
    {
        const string TexDir = "Textures/";

        class Def
        {
            public string Tex;        // albedo 资源名（null = 纯色）
            public string Normal;     // 法线资源名
            public Color Tint = Color.white;
            public float Smooth = 0.15f;
            public float Metallic;
            public float BumpScale = 1f;
            public float Alpha = 1f;
            public bool Cutout;
            public bool DoubleSided;
        }

        static readonly Dictionary<string, Def> Defs = new Dictionary<string, Def>
        {
            ["grass"]    = new Def { Tex = "grass",    Normal = "grass_n",    Smooth = 0.06f, BumpScale = 0.7f },
            ["dirt"]     = new Def { Tex = "dirt",     Normal = "dirt_n",     Smooth = 0.05f, BumpScale = 0.8f },
            ["asphalt"]  = new Def { Tex = "asphalt",  Normal = "asphalt_n",  Smooth = 0.12f, BumpScale = 0.6f },
            ["concrete"] = new Def { Tex = "concrete", Normal = "concrete_n", Smooth = 0.10f, BumpScale = 0.7f },
            ["brick"]    = new Def { Tex = "brick",    Normal = "brick_n",    Smooth = 0.08f, BumpScale = 1.0f },
            ["plank"]    = new Def { Tex = "plank",    Normal = "plank_n",    Smooth = 0.12f, BumpScale = 0.6f },
            ["metal"]    = new Def { Tex = "metal",    Normal = "metal_n",    Smooth = 0.55f, Metallic = 0.65f, BumpScale = 0.6f },
            ["shingle"]  = new Def { Tex = "shingle",  Normal = "shingle_n",  Smooth = 0.15f, BumpScale = 1.1f },
            ["bark"]     = new Def { Tex = "bark",     Normal = "bark_n",     Smooth = 0.05f, BumpScale = 1.2f },
            ["sandbag"]  = new Def { Tex = "sandbag",  Normal = "sandbag_n",  Smooth = 0.05f, BumpScale = 0.9f },
            ["foliage"]  = new Def { Tex = "foliage",  Smooth = 0.10f, Alpha = 0.42f, Cutout = true, DoubleSided = true },
            ["glass"]    = new Def { Tint = new Color(0.05f, 0.07f, 0.08f, 0.72f), Smooth = 0.92f, Metallic = 0.4f, Alpha = 0.72f, DoubleSided = true },
            ["glass_hole"] = new Def { Tint = new Color(0.04f, 0.05f, 0.06f, 0.35f), Smooth = 0.85f, Alpha = 0.35f, DoubleSided = true },
        };

        static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();
        static Shader _std;

        static Shader Std
        {
            get
            {
                if (_std == null)
                {
                    _std = Shader.Find("Standard");
                    if (_std == null) _std = Shader.Find("Legacy Shaders/Diffuse");
                }
                return _std;
            }
        }

        static Texture2D LoadTex(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var t = Resources.Load<Texture2D>(TexDir + name);
            return t;
        }

        public static Material Get(string kind)
        {
            if (Cache.TryGetValue(kind, out var cached)) return cached;

            // MeshBuilder 只认字符串 key，染色材质用 "tint|<base>|<hex>"、"solid|<hex>" 表达
            if (kind != null && kind.StartsWith("tint|"))
            {
                var parts = kind.Split('|');
                if (parts.Length == 3 && ColorUtility.TryParseHtmlString("#" + parts[2], out var col))
                {
                    var t = Tint(parts[1], col);
                    Cache[kind] = t;
                    return t;
                }
            }
            if (kind != null && kind.StartsWith("solid|"))
            {
                // 支持两种写法：
                //   "solid|RRGGBB"            —— 只有颜色，用默认粗糙度
                //   "solid|RRGGBB|粗|金属"     —— 小零件（枪械/工具）需要分开调高光
                var p = kind.Split('|');
                if (p.Length >= 2 && ColorUtility.TryParseHtmlString("#" + p[1], out var sc))
                {
                    float rough = 0.85f, metal = 0f;
                    if (p.Length > 2) float.TryParse(p[2], System.Globalization.NumberStyles.Float,
                                                     System.Globalization.CultureInfo.InvariantCulture, out rough);
                    if (p.Length > 3) float.TryParse(p[3], System.Globalization.NumberStyles.Float,
                                                     System.Globalization.CultureInfo.InvariantCulture, out metal);
                    var sm = Solid(sc, rough, metal);
                    Cache[kind] = sm;
                    return sm;
                }
            }

            if (!Defs.TryGetValue(kind, out var d))
            {
                var plain = MakeSolid(Color.gray, 0.8f, 0f);
                Cache[kind] = plain;
                return plain;
            }

            var m = new Material(Std) { name = "mat_" + kind };
            var albedo = LoadTex(d.Tex);
            if (albedo != null)
            {
                m.SetTexture("_MainTex", albedo);
                m.SetColor("_Color", d.Tint);
            }
            else
            {
                // 贴图缺失也不崩：退化成纯色，法线仍然生效
                m.SetColor("_Color", d.Tex == null ? d.Tint : new Color(0.55f, 0.53f, 0.5f) * d.Tint);
            }

            var nrm = LoadTex(d.Normal);
            if (nrm != null)
            {
                m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_BumpMap", nrm);
                m.SetFloat("_BumpScale", d.BumpScale);
            }

            m.SetFloat("_Glossiness", d.Smooth);
            m.SetFloat("_Metallic", d.Metallic);

            if (d.Alpha < 1f)
            {
                m.SetFloat("_Mode", d.Cutout ? 1f : 3f);
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", d.Cutout ? 1 : 0);
                if (d.Cutout)
                {
                    m.EnableKeyword("_ALPHATEST_ON");
                    m.SetFloat("_Cutoff", d.Alpha);
                }
                else
                {
                    m.EnableKeyword("_ALPHABLEND_ON");
                }
                m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                m.renderQueue = d.Cutout ? 2450 : 3000;
            }

            if (d.DoubleSided) m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);

            Cache[kind] = m;
            return m;
        }

        public static Material Solid(Color color, float roughness = 0.85f, float metallic = 0f)
        {
            string key = "solid|" + ColorUtility.ToHtmlStringRGB(color) + "|" + roughness.ToString("F2") + "|" + metallic.ToString("F2");
            if (Cache.TryGetValue(key, out var c)) return c;
            var m = MakeSolid(color, roughness, metallic);
            Cache[key] = m;
            return m;
        }

        static Material MakeSolid(Color color, float roughness, float metallic)
        {
            var m = new Material(Std) { name = "solid" };
            m.SetColor("_Color", color);
            m.SetFloat("_Glossiness", Mathf.Clamp01(1f - roughness));
            m.SetFloat("_Metallic", metallic);
            return m;
        }

        /// <summary>带染色的贴图材质：同一张木纹/金属贴图靠 tint 分出不同物件。</summary>
        public static Material Tint(string kind, Color tint)
        {
            string key = "tint|" + kind + "|" + ColorUtility.ToHtmlStringRGB(tint);
            if (Cache.TryGetValue(key, out var c)) return c;
            var baseMat = Get(kind);
            var m = new Material(baseMat) { name = "mat_" + kind + "_t" };
            m.SetColor("_Color", tint);
            Cache[key] = m;
            return m;
        }
    }
}
