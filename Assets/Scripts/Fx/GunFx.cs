using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Fx
{
    /// <summary>
    /// 射击特效（原 Godot 版 gun_fx.gd 的移植）：曳光弹 / 枪口闪光 / 命中迸溅。
    ///
    /// 全部是短命的一次性物体，到时间自己销毁。挂在一个不动的宿主上，
    /// 位置直接用世界坐标 —— 不会跟着人物转身被带歪。
    ///
    /// 三个细节和原版一致：
    ///   1) 光斑必须贴一张圆形软边贴图。加法混合的方片没贴图会画出硬边正方形,
    ///      第三人称背后看就是一整块米色平行四边形糊在屏幕上。
    ///   2) 命中不要用球：球在远处就是个实心圆点，像粘在僵尸身上的乒乓球。
    ///   3) 枪口除了小球还要一片面向相机的柔光面 + 一盏只活几十毫秒的点光，
    ///      夜里能照亮周围一圈。
    /// </summary>
    public static class GunFx
    {
        const float TracerLife = 0.09f;
        const float ImpactLife = 0.20f;
        const float MuzzleLife = 0.075f;

        sealed class Item
        {
            public GameObject Go;
            public Light Lamp;
            public Material Mat;
            public float T, Life, Grow, Base;
            public bool Billboard;
            public float BaseIntensity;
            /// <summary>模型原始尺寸（Godot 的 mesh size）：动画只改 scale，不能把 mesh 尺寸吞掉。</summary>
            public float Size = 1f;
        }

        sealed class Host : MonoBehaviour
        {
            public readonly List<Item> Items = new List<Item>();

            void Update()
            {
                if (Items.Count == 0) return;
                float dt = Time.deltaTime;
                var cam = Camera.main;
                for (int i = Items.Count - 1; i >= 0; i--)
                {
                    var it = Items[i];
                    it.T += dt;
                    if (it.Go == null) { Items.RemoveAt(i); continue; }

                    float u = it.T / it.Life;
                    if (u >= 1f)
                    {
                        if (it.Go != null) Object.Destroy(it.Go);
                        if (it.Lamp != null) Object.Destroy(it.Lamp.gameObject);
                        if (it.Mat != null) Object.Destroy(it.Mat);
                        Items.RemoveAt(i);
                        continue;
                    }

                    float k = 1f - u;

                    // 前段保持满亮再线性衰减：一上来就淡看着像没打出去
                    float a = Mathf.Clamp01(k * 1.6f);
                    if (it.Mat != null) it.Mat.SetFloat("_Intensity", a);

                    if (it.Grow != 0f)
                    {
                        float s = Mathf.Max(0.05f, it.Base + it.Grow * u);
                        it.Go.transform.localScale = Vector3.one * (it.Size * s);
                    }

                    if (it.Billboard && cam != null)
                        it.Go.transform.rotation = cam.transform.rotation;

                    if (it.Lamp != null)
                        it.Lamp.intensity = it.BaseIntensity * k * k;
                }
            }
        }

        static Host _host;

        static Host H
        {
            get
            {
                if (_host != null) return _host;
                var go = new GameObject("~GunFx");
                Object.DontDestroyOnLoad(go);
                _host = go.AddComponent<Host>();
                return _host;
            }
        }

        // ---------------------------------------------------------- 资源
        static Texture2D _glow;
        static Material _glowMatTemplate;

        static Texture2D GlowTex
        {
            get
            {
                if (_glow != null) return _glow;
                const int s = 64;
                _glow = new Texture2D(s, s, TextureFormat.RGBA32, false);
                _glow.name = "fx_glow";
                _glow.wrapMode = TextureWrapMode.Clamp;
                var px = new Color32[s * s];
                float c = (s - 1) * 0.5f, r = s * 0.5f;
                for (int y = 0; y < s; y++)
                {
                    for (int x = 0; x < s; x++)
                    {
                        float dx = x - c, dy = y - c;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) / r;
                        float a = Mathf.Clamp01(1f - d);
                        a = a * a * (3f - 2f * a);     // smoothstep，边缘不硬
                        px[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                    }
                }
                _glow.SetPixels32(px);
                _glow.Apply();
                return _glow;
            }
        }

        static Shader GlowShader
        {
            get
            {
                var s = Shader.Find("NarrowEscape/Glow");
                if (s == null) s = Shader.Find("Legacy Shaders/Particles/Additive");
                return s;
            }
        }

        static Material NewMat(Color c, bool withTex)
        {
            var shader = GlowShader;
            var m = new Material(shader) { name = "fx_glow_inst" };
            m.SetFloat("_Intensity", 1f);
            if (withTex)
            {
                m.mainTexture = GlowTex;
                m.SetTexture("_MainTex", GlowTex);
            }
            m.color = c;
            m.renderQueue = 3000;
            return m;
        }

        static GameObject Quad(string name, float size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
            go.transform.localScale = new Vector3(size, size, 1f);
            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        // ---------------------------------------------------------- 曳光
        public static void Tracer(Vector3 from, Vector3 to, Color? color = null)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 0.05f) return;

            var c = color ?? new Color(1f, 0.86f, 0.52f);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "tracer";
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);

            var mat = NewMat(new Color(c.r, c.g, c.b, 0.95f), false);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;

            go.transform.position = from + d * 0.5f;
            go.transform.rotation = Quaternion.LookRotation(d);
            go.transform.localScale = new Vector3(0.026f, 0.026f, len);

            H.Items.Add(new Item { Go = go, Mat = mat, Life = TracerLife, Grow = 0f, Base = 1f });
        }

        // ---------------------------------------------------------- 命中
        public static void Impact(Vector3 pos, Vector3 normal, Color color, float size = 0.10f)
        {
            var go = Quad("impact", size * 6f);
            var mat = NewMat(new Color(color.r, color.g, color.b, 0.95f), true);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            go.transform.position = pos + normal * 0.04f;
            go.transform.localScale = Vector3.one * (size * 6f * 0.30f);

            var lightGo = new GameObject("impact_light");
            lightGo.transform.SetParent(H.transform, false);
            var lamp = lightGo.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = color;
            lamp.range = 2.2f;
            lamp.intensity = 1.6f;
            lamp.shadows = LightShadows.None;
            lightGo.transform.position = pos + normal * 0.08f;

            H.Items.Add(new Item
            {
                Go = go, Mat = mat, Lamp = lamp, Life = ImpactLife,
                Grow = 1.6f, Base = 0.30f, Billboard = true, BaseIntensity = 1.6f,
                Size = size * 6f,
            });
        }

        // ---------------------------------------------------------- 枪口
        public static void Muzzle(Vector3 pos, Vector3 dir, float scale = 1f)
        {
            // 亮芯
            var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            core.name = "muzzle_core";
            var col = core.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
            var coreMat = NewMat(new Color(1f, 0.94f, 0.72f, 1f), false);
            var coreR = core.GetComponent<MeshRenderer>();
            coreR.sharedMaterial = coreMat;
            coreR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            core.transform.position = pos + dir * 0.02f;
            // 原始球径：0.164*scale 的球再乘 (0.8+0.5*scale) —— 与 Godot 一致
            float coreSize = 0.164f * scale * (0.8f + 0.5f * scale);
            core.transform.localScale = Vector3.one * coreSize;

            // 面向相机的柔光面：Godot 的 QuadMesh 尺寸 0.44*scale，再乘节点 scale(0.55 起步)
            // 早前这里把 Quad() 设的 0.44*scale 直接覆盖成 0.55，又没乘 scale，
            // 实际面积比原版大 5~10 倍 —— 这就是"开枪火花太大"。
            float glowSize = 0.44f * scale;
            var glow = Quad("muzzle_glow", glowSize);
            var glowMat = NewMat(new Color(1f, 0.82f, 0.46f, 0.85f), true);
            glow.GetComponent<MeshRenderer>().sharedMaterial = glowMat;
            glow.transform.position = pos + dir * 0.05f;
            glow.transform.localScale = Vector3.one * (glowSize * 0.55f);

            var lightGo = new GameObject("muzzle_light");
            lightGo.transform.SetParent(H.transform, false);
            var lamp = lightGo.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = new Color(1f, 0.82f, 0.50f);
            lamp.range = 8f * scale;
            lamp.intensity = 3.2f * scale;
            lamp.shadows = LightShadows.None;
            lightGo.transform.position = pos + dir * 0.12f;

            H.Items.Add(new Item
            {
                Go = core, Mat = coreMat, Lamp = lamp, Life = MuzzleLife,
                Grow = -0.5f, Base = 1f, BaseIntensity = 3.2f * scale, Size = coreSize,
            });
            H.Items.Add(new Item
            {
                Go = glow, Mat = glowMat, Life = MuzzleLife,
                Grow = 3.2f, Base = 0.55f, Billboard = true, Size = glowSize,
            });
        }
    }
}
