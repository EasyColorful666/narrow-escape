using System.Collections.Generic;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape.Items
{
    /// <summary>
    /// 程序化武器模型（原 Godot 版 gun_models.gd / melee_models.gd / dagger.gd 的移植）。
    ///
    /// 坐标约定（和原版一致，只是 Z 轴方向相反）：
    ///   · 枪：枪口朝本地 **+Z**（Unity 的前方），+Y 是枪身上方，原点落在握把 ——
    ///     挂到手上时用 LookRotation(相机朝向) 摆正，枪口永远指着准星，
    ///     不用去猜手骨那套局部轴到底朝哪。
    ///   · 近战：柄沿本地 **+Y**、刃/锤头在 +Y 远端，挂在手骨下再绕 Z 转 -80°。
    ///
    /// 材质一律用 solid（色值可控）：小零件的 triplanar 贴图一放大就糊成暗块，
    /// 再叠金属度（没有环境反射）在第三人称背影里直接变成一条黑影。
    /// </summary>
    public static class WeaponModels
    {
        const float Scale = 1.22f;      // 背影下枪只占几十像素，等比放大一点才有存在感

        static readonly Color Wood = new Color(0.42f, 0.29f, 0.17f);
        static readonly Color Polymer = new Color(0.16f, 0.16f, 0.17f);
        static readonly Color Brass = new Color(0.66f, 0.52f, 0.26f);

        // 材质 key：solid|RRGGBB|粗糙度|金属度
        static string Steel(Color c) => Key(c, 0.44f, 0.12f);
        static string Dark(Color c) => Key(c, 0.58f, 0.10f);
        static string Matte(Color c) => Key(c, 0.72f, 0.0f);

        static string Key(Color c, float rough, float metal) =>
            "solid|" + ColorUtility.ToHtmlStringRGB(c) + "|"
            + rough.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "|"
            + metal.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

        // =========================================================== 对外
        public static bool IsGun(string id) => id == "pistol" || id == "shotgun" || id == "m416";

        /// <summary>枪口到原点的距离（已含 Scale），射击时算曳光弹起点。</summary>
        public static float MuzzleZ(string id) => id switch
        {
            "shotgun" => 0.625f * Scale,
            "m416" => 0.612f * Scale,
            _ => 0.226f * Scale,
        };

        /// <summary>长枪要往前挪一点，枪托才不会捅进胸腔。</summary>
        public static float HoldOffset(string id) => id switch
        {
            "shotgun" => 0.100f,
            "m416" => 0.125f,
            _ => 0.015f,
        };

        public static GameObject Build(string id)
        {
            switch (id)
            {
                case "shotgun": return Wrap(Shotgun(), "ShotgunModel");
                case "m416": return Wrap(M416(), "M416Model");
                case "pistol": return Wrap(Pistol(), "PistolModel");
                case "axe": return Axe();
                case "hammer": return Hammer();
                case "dagger": return Dagger();
                default: return null;
            }
        }

        // =========================================================== 零件
        static void Box(MeshBuilder mb, string mat, Vector3 size, Vector3 pos, Vector3 eulerDeg) =>
            mb.Box(mat, size, pos, eulerDeg, 1.6f);

        static void Box(MeshBuilder mb, string mat, Vector3 size, Vector3 pos) =>
            mb.Box(mat, size, pos, Vector3.zero, 1.6f);

        static void Cyl(MeshBuilder mb, string mat, float r, float h, Vector3 pos, Vector3 eulerDeg) =>
            mb.Cylinder(mat, r, r, h, 12, pos, Quaternion.Euler(eulerDeg), 1.6f);

        static GameObject Wrap(GameObject inner, string name)
        {
            inner.name = name + "Body";
            inner.transform.localScale = Vector3.one * Scale;
            return inner;
        }

        static GameObject Host(string name)
        {
            var go = new GameObject(name);
            go.transform.localPosition = Vector3.zero;
            return go;
        }

        // =========================================================== 手枪
        static GameObject Pistol()
        {
            var mb = new MeshBuilder();
            string steel = Steel(new Color(0.66f, 0.70f, 0.76f));
            string dark = Dark(new Color(0.26f, 0.27f, 0.30f));
            string grip = Matte(new Color(0.34f, 0.26f, 0.20f));

            // 套筒 + 机匣
            Box(mb, steel, new Vector3(0.046f, 0.058f, 0.195f), new Vector3(0f, 0.036f, 0.100f));
            Box(mb, dark, new Vector3(0.040f, 0.034f, 0.105f), new Vector3(0f, 0.004f, 0.055f));
            // 枪管口
            Cyl(mb, dark, 0.012f, 0.032f, new Vector3(0f, 0.034f, 0.206f), new Vector3(90f, 0f, 0f));
            // 握把（后倾 16°；Z 镜像后 X 角变号）
            Box(mb, grip, new Vector3(0.042f, 0.118f, 0.060f), new Vector3(0f, -0.072f, -0.006f),
                new Vector3(16f, 0f, 0f));
            // 扳机护圈 + 扳机
            Box(mb, dark, new Vector3(0.022f, 0.014f, 0.056f), new Vector3(0f, -0.022f, 0.048f));
            Box(mb, dark, new Vector3(0.034f, 0.036f, 0.012f), new Vector3(0f, -0.014f, 0.020f));
            Box(mb, steel, new Vector3(0.010f, 0.024f, 0.010f), new Vector3(0f, -0.020f, 0.030f));
            // 准星 / 照门
            Box(mb, dark, new Vector3(0.007f, 0.011f, 0.011f), new Vector3(0f, 0.069f, 0.190f));
            Box(mb, dark, new Vector3(0.024f, 0.011f, 0.011f), new Vector3(0f, 0.067f, -0.006f));
            // 套筒防滑纹
            for (int i = 0; i < 3; i++)
                Box(mb, dark, new Vector3(0.048f, 0.032f, 0.005f),
                    new Vector3(0f, 0.036f, 0.012f + i * 0.014f));

            var go = Host("PistolModel");
            mb.Commit(go, false, MatLib.Get(steel));
            return go;
        }

        // =========================================================== 霰弹枪
        static GameObject Shotgun()
        {
            var mb = new MeshBuilder();
            string steel = Steel(new Color(0.60f, 0.64f, 0.68f));
            string dark = Dark(new Color(0.25f, 0.25f, 0.28f));
            string wood = Matte(new Color(0.50f, 0.34f, 0.20f));

            // 枪管 + 弹仓管
            Cyl(mb, steel, 0.021f, 0.560f, new Vector3(0f, 0.050f, 0.345f), new Vector3(90f, 0f, 0f));
            Cyl(mb, steel, 0.017f, 0.470f, new Vector3(0f, 0.012f, 0.300f), new Vector3(90f, 0f, 0f));
            // 枪口箍
            Cyl(mb, dark, 0.024f, 0.032f, new Vector3(0f, 0.032f, 0.600f), new Vector3(90f, 0f, 0f));
            // 机匣
            Box(mb, dark, new Vector3(0.054f, 0.080f, 0.185f), new Vector3(0f, 0.038f, 0.005f));
            // 泵柄（前手抓这里）
            Box(mb, wood, new Vector3(0.058f, 0.056f, 0.145f), new Vector3(0f, 0.014f, 0.235f));
            // 枪托
            Box(mb, wood, new Vector3(0.048f, 0.094f, 0.170f), new Vector3(0f, 0.008f, -0.100f),
                new Vector3(-7f, 0f, 0f));
            Box(mb, dark, new Vector3(0.052f, 0.108f, 0.032f), new Vector3(0f, -0.004f, -0.188f));
            // 握把
            Box(mb, wood, new Vector3(0.042f, 0.096f, 0.056f), new Vector3(0f, -0.052f, -0.020f),
                new Vector3(18f, 0f, 0f));
            // 扳机护圈
            Box(mb, dark, new Vector3(0.022f, 0.012f, 0.062f), new Vector3(0f, -0.018f, 0.020f));
            // 顶部瞄具
            Box(mb, dark, new Vector3(0.007f, 0.013f, 0.013f), new Vector3(0f, 0.086f, 0.560f));
            Box(mb, dark, new Vector3(0.022f, 0.011f, 0.013f), new Vector3(0f, 0.084f, -0.040f));

            var go = Host("ShotgunModel");
            mb.Commit(go, false, MatLib.Get(steel));
            return go;
        }

        // =========================================================== M416
        static GameObject M416()
        {
            var mb = new MeshBuilder();
            string body = Dark(new Color(0.29f, 0.30f, 0.32f));     // 阳极氧化铝
            string steel = Steel(new Color(0.40f, 0.42f, 0.45f));   // 枪管、消焰器、小件
            string poly = Matte(new Color(0.34f, 0.33f, 0.32f));    // 弹匣、握把、枪托
            string rail = Steel(new Color(0.34f, 0.35f, 0.37f));
            string slot = Dark(new Color(0.18f, 0.19f, 0.20f));

            // 上机匣 / 下机匣 / 弹匣井
            Box(mb, body, new Vector3(0.048f, 0.054f, 0.250f), new Vector3(0f, 0.042f, 0.020f));
            Box(mb, body, new Vector3(0.044f, 0.048f, 0.170f), new Vector3(0f, -0.006f, -0.008f));
            Box(mb, body, new Vector3(0.048f, 0.046f, 0.082f), new Vector3(0f, -0.040f, 0.052f));
            // 弹匣
            Box(mb, poly, new Vector3(0.040f, 0.125f, 0.064f), new Vector3(0f, -0.118f, 0.058f),
                new Vector3(-9f, 0f, 0f));
            Box(mb, poly, new Vector3(0.044f, 0.014f, 0.070f), new Vector3(0f, -0.176f, 0.068f),
                new Vector3(-9f, 0f, 0f));
            // 握把 + 扳机护圈 + 扳机
            Box(mb, poly, new Vector3(0.038f, 0.098f, 0.052f), new Vector3(0f, -0.072f, -0.036f),
                new Vector3(18f, 0f, 0f));
            Box(mb, body, new Vector3(0.020f, 0.011f, 0.058f), new Vector3(0f, -0.034f, 0.012f));
            Box(mb, steel, new Vector3(0.008f, 0.024f, 0.010f), new Vector3(0f, -0.046f, 0.022f));
            // 护木 + 散热槽
            Box(mb, body, new Vector3(0.050f, 0.052f, 0.215f), new Vector3(0f, 0.0405f, 0.255f));
            for (int i = 0; i < 3; i++)
                Box(mb, slot, new Vector3(0.054f, 0.013f, 0.030f),
                    new Vector3(0f, 0.0385f, 0.192f + i * 0.048f));
            // 顶部通长导轨 + 齿
            Box(mb, rail, new Vector3(0.021f, 0.008f, 0.452f), new Vector3(0f, 0.0705f, 0.148f));
            for (int i = 0; i < 17; i++)
                Box(mb, rail, new Vector3(0.023f, 0.008f, 0.006f),
                    new Vector3(0f, 0.0775f, -0.070f + i * 0.026f));
            // 照门 / 前准星
            Box(mb, steel, new Vector3(0.020f, 0.022f, 0.014f), new Vector3(0f, 0.0885f, -0.056f));
            Box(mb, steel, new Vector3(0.010f, 0.030f, 0.012f), new Vector3(0f, 0.0865f, 0.352f));
            // 枪管 + 消焰器
            Cyl(mb, steel, 0.0105f, 0.185f, new Vector3(0f, 0.044f, 0.455f), new Vector3(90f, 0f, 0f));
            Cyl(mb, body, 0.0155f, 0.058f, new Vector3(0f, 0.044f, 0.578f), new Vector3(90f, 0f, 0f));
            Box(mb, body, new Vector3(0.034f, 0.010f, 0.050f), new Vector3(0f, 0.044f, 0.578f));
            // 缓冲管 + 伸缩托 + 托底板
            Cyl(mb, body, 0.016f, 0.130f, new Vector3(0f, 0.040f, -0.118f), new Vector3(90f, 0f, 0f));
            Box(mb, poly, new Vector3(0.040f, 0.062f, 0.070f), new Vector3(0f, 0.036f, -0.190f));
            Box(mb, body, new Vector3(0.044f, 0.078f, 0.016f), new Vector3(0f, 0.032f, -0.226f));
            // 抛壳口盖 / 拉机柄 / 辅助推机柄
            Box(mb, Dark(new Color(0.20f, 0.21f, 0.22f)), new Vector3(0.050f, 0.020f, 0.052f),
                new Vector3(0f, 0.034f, -0.022f));
            Box(mb, steel, new Vector3(0.026f, 0.010f, 0.028f), new Vector3(0f, 0.062f, -0.086f));
            Box(mb, steel, new Vector3(0.012f, 0.012f, 0.014f), new Vector3(0f, 0.050f, -0.078f));

            var go = Host("M416Model");
            mb.Commit(go, false, MatLib.Get(body));
            return go;
        }

        // =========================================================== 近战
        const string WoodKey = "solid|6B4A2E|0.72|0.00";
        const string MetalKey = "solid|75797F|0.44|0.30";
        const string StoneKey = "solid|666560|0.85|0.00";
        const string WrapKey = "solid|382E24|0.90|0.00";

        static GameObject Axe()
        {
            var go = Host("AxeModel");
            var mb = new MeshBuilder();

            Cyl(mb, WoodKey, 0.021f, 0.58f, new Vector3(0f, 0.29f, 0f), Vector3.zero);
            Cyl(mb, WrapKey, 0.026f, 0.13f, new Vector3(0f, 0.075f, 0f), Vector3.zero);
            // 斧头座 + 楔形斧刃
            Box(mb, MetalKey, new Vector3(0.052f, 0.10f, 0.075f), new Vector3(0f, 0.515f, 0.012f));
            Box(mb, MetalKey, new Vector3(0.030f, 0.155f, 0.105f), new Vector3(0f, 0.515f, 0.085f));
            Box(mb, MetalKey, new Vector3(0.016f, 0.115f, 0.045f), new Vector3(0f, 0.515f, 0.152f));
            // 柄尾配重
            Cyl(mb, MetalKey, 0.028f, 0.035f, new Vector3(0f, 0.006f, 0f), Vector3.zero);

            mb.Commit(go, false, MatLib.Get(WoodKey));
            return go;
        }

        static GameObject Hammer()
        {
            var go = Host("HammerModel");
            var mb = new MeshBuilder();

            Cyl(mb, WoodKey, 0.023f, 0.52f, new Vector3(0f, 0.26f, 0f), Vector3.zero);
            // 石头：两块错开，看起来像凿出来的
            Box(mb, StoneKey, new Vector3(0.105f, 0.135f, 0.125f), new Vector3(0f, 0.505f, 0f),
                new Vector3(0f, 10f, 3.4f));
            Box(mb, StoneKey, new Vector3(0.085f, 0.075f, 0.105f), new Vector3(0.008f, 0.545f, 0.012f),
                new Vector3(0f, -17f, 5.7f));
            // 绑绳
            Cyl(mb, WrapKey, 0.031f, 0.022f, new Vector3(0f, 0.455f, 0f), Vector3.zero);
            Cyl(mb, WrapKey, 0.031f, 0.022f, new Vector3(0f, 0.5f, 0f), Vector3.zero);
            Cyl(mb, WrapKey, 0.026f, 0.10f, new Vector3(0f, 0.07f, 0f), Vector3.zero);

            mb.Commit(go, false, MatLib.Get(WoodKey));
            return go;
        }

        static GameObject Dagger()
        {
            var go = Host("DaggerModel");
            var mb = new MeshBuilder();

            // 护手（黄铜）
            mb.Box(BrassKey, new Vector3(0.064f, 0.011f, 0.020f), new Vector3(0f, 0.057f, 0f),
                   Vector3.zero, 1.6f);
            // 握柄（上细下粗）+ 柄头
            mb.Cylinder(WrapKey, 0.0152f, 0.0132f, 0.094f, 10, new Vector3(0f, 0.005f, 0f),
                        Quaternion.identity, 1.6f);
            mb.Cylinder(BrassKey, 0.0152f, 0.0152f, 0.024f, 10, new Vector3(0f, -0.045f, 0f),
                        Quaternion.identity, 1.6f);

            var blade = BladeMesh();
            var bladeGo = new GameObject("Blade");
            bladeGo.transform.SetParent(go.transform, false);
            bladeGo.AddComponent<MeshFilter>().sharedMesh = blade;
            var mr = bladeGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = MatLib.Get(Steel(new Color(0.60f, 0.63f, 0.66f)));
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            mb.Commit(go, false, MatLib.Get(WoodKey));
            return go;
        }

        const string BrassKey = "solid|66572E|0.42|0.80";

        /// <summary>菱形截面沿 +Y 挤出，末端收成刀尖（原版就是手写 SurfaceTool）。</summary>
        static Mesh BladeMesh()
        {
            // 三圈：y 位置、半宽(x)、半厚(z)
            var ringsDef = new[]
            {
                new Vector3(0.0168f, 0.062f, 0.0042f),
                new Vector3(0.0166f, 0.150f, 0.0040f),
                new Vector3(0.0128f, 0.236f, 0.0032f),
            };
            const float tipY = 0.286f;

            var rings = new List<Vector3[]>();
            foreach (var r in ringsDef)
            {
                var pts = new Vector3[4];
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI * 0.5f;
                    pts[i] = new Vector3(Mathf.Cos(a) * r.x, r.y, Mathf.Sin(a) * r.z);
                }
                rings.Add(pts);
            }

            var verts = new List<Vector3>();
            var tris = new List<int>();

            void Quad(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1)
            {
                int i0 = verts.Count;
                verts.Add(a0); verts.Add(a1); verts.Add(b1);
                verts.Add(a0); verts.Add(b1); verts.Add(b0);
                for (int k = 0; k < 6; k++) tris.Add(i0 + k);
            }

            for (int k = 0; k < rings.Count - 1; k++)
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) % 4;
                    Quad(rings[k][i], rings[k][j], rings[k + 1][i], rings[k + 1][j]);
                }

            // 刀尖
            var tip = new Vector3(0f, tipY, 0f);
            var last = rings[rings.Count - 1];
            for (int i = 0; i < 4; i++)
            {
                int i0 = verts.Count;
                verts.Add(last[i]); verts.Add(last[(i + 1) % 4]); verts.Add(tip);
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
            }

            // 底部封口
            var first = rings[0];
            var bas = new Vector3(0f, ringsDef[0].y, 0f);
            for (int i = 0; i < 4; i++)
            {
                int i0 = verts.Count;
                verts.Add(bas); verts.Add(first[i]); verts.Add(first[(i + 1) % 4]);
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
            }

            var mesh = new Mesh { name = "DaggerBlade" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
