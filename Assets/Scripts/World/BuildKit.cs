using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 几何搭建工具箱：盒子 / 圆柱 / 墙（带门窗洞）/ 坡屋顶 / 平屋顶 / 楼梯 / 室内补光。
    ///
    /// 每栋建筑一个 BuildKit，内部攒两个网格：
    ///   solid —— 参与碰撞（墙、地板、柜台）
    ///   deco  —— 不参与碰撞（屋顶瓦片、窗框、招牌、地面碎屑）
    /// 这样既不用逐块加碰撞体，也不会让地上的碎木板把玩家绊住。
    /// </summary>
    public class BuildKit
    {
        public struct Opening
        {
            public float U;      // 沿墙方向的位置（米，从 a 点起）
            public float W;      // 洞宽
            public float Y0, Y1; // 洞的下沿/上沿
            public bool Glass;

            public static Opening Door(float u, float w, float h)
                => new Opening { U = u, W = w, Y0 = 0f, Y1 = h };
            public static Opening Window(float u, float w, float y0, float y1)
                => new Opening { U = u, W = w, Y0 = y0, Y1 = y1, Glass = true };
            public static Opening Hole(float u, float w, float y0, float y1)
                => new Opening { U = u, W = w, Y0 = y0, Y1 = y1 };
        }

        public readonly Transform Root;
        readonly MeshBuilder _solid = new MeshBuilder();
        readonly MeshBuilder _deco = new MeshBuilder();
        readonly GameObject _solidGo;
        readonly GameObject _decoGo;
        readonly System.Collections.Generic.List<(Vector3 pos, Vector3 size, Quaternion rot)> _hidden
            = new System.Collections.Generic.List<(Vector3, Vector3, Quaternion)>();
        public float UvTiles = 0.35f;   // 每米几格纹理（0.35 ≈ 2.85m 一格，沿用 Godot 版）

        public BuildKit(Transform parent, string name)
        {
            var go = new GameObject(name);
            Root = go.transform;
            Root.SetParent(parent, false);

            _solidGo = new GameObject("Solid");
            _solidGo.transform.SetParent(Root, false);
            _decoGo = new GameObject("Deco");
            _decoGo.transform.SetParent(Root, false);
        }

        Transform Target(bool collide) => collide ? _solidGo.transform : _decoGo.transform;

        // ------------------------------------------------------------------ 基本体
        // 所有坐标/朝向都相对 Root（Root 的父级建筑节点带着位移和 yaw）。
        // 顶点直接留在 Root 局部空间，由 Solid/Deco 子节点的 Transform 统一施加建筑位姿 ——
        // 以前把顶点预先乘了 Root 的世界矩阵、节点又挂在 Root 下，生成在旋转/平移过的
        // 建筑节点上时被做了**两次**变换，就是"地图房屋全乱套"的根因。
        public void Box(Vector3 size, Vector3 pos, string mat, Vector3 eulerDeg = default, bool collide = true)
            => (collide ? _solid : _deco).Box(mat, size, pos, Quaternion.Euler(eulerDeg), UvTiles);

        /// <summary>本工程一律局部坐标搭建，BoxAbs 只是"不再套一层 Root"的直通写法。</summary>
        public void BoxAbs(Vector3 size, Vector3 pos, Quaternion rot, string mat, bool collide = true)
            => (collide ? _solid : _deco).Box(mat, size, pos, rot, UvTiles);

        public void BoxTint(Vector3 size, Vector3 pos, Color tint, string baseMat = "plank",
                            Vector3 eulerDeg = default, bool collide = true)
        {
            string key = "tint|" + baseMat + "|" + ColorUtility.ToHtmlStringRGB(tint);
            (collide ? _solid : _deco).Box(key, size, pos, Quaternion.Euler(eulerDeg), UvTiles);
        }

        public void Cyl(float radius, float height, Vector3 pos, string mat,
                        Vector3 eulerDeg = default, bool collide = true, float topRadius = -1f, int segs = 12)
        {
            float rt = topRadius < 0f ? radius : topRadius;
            (collide ? _solid : _deco).Cylinder(mat, radius, rt, height, segs,
                pos, Quaternion.Euler(eulerDeg), UvTiles);
        }

        public void Quad(Vector2 size, Vector3 pos, string mat, Vector3 eulerDeg = default)
            => _deco.Quad(mat, size, pos, Quaternion.Euler(eulerDeg), UvTiles);

        /// <summary>
        /// 只有碰撞、不渲染的盒子 —— 专门给楼梯的可走面用。
        ///
        /// CharacterController 不会自动迈 25cm 的台阶，实体踏步会把玩家卡在楼梯口，
        /// 所以楼梯的做法一直是"看得见的是踏步，走得上去的是藏在里面的斜板"。
        /// 斜板做成可见的盒子会从踏步缝里露出来，所以只留碰撞。
        /// </summary>
        public void InvisibleBox(Vector3 center, Vector3 size, Vector3 eulerDeg = default)
            => _hidden.Add((center, size, Quaternion.Euler(eulerDeg)));

        // ------------------------------------------------------------------ 墙体
        /// <summary>
        /// a/b 是 XZ 平面上的端点（局部坐标）。openings 里的 U 从 a 点起算。
        /// 门洞下沿为 0、窗洞有 y0/y1，都会被切成"窗台 + 过梁 + 两侧墙垛"。
        /// </summary>
        public void Wall(Vector2 a, Vector2 b, float height, float thickness, string mat,
                         Opening[] openings = null, float baseY = 0f)
        {
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length < 0.01f) return;
            Vector2 d = delta / length;
            float yaw = Mathf.Atan2(-d.y, d.x) * Mathf.Rad2Deg;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 origin = new Vector3(a.x, baseY, a.y);

            float cursor = 0f;
            if (openings != null && openings.Length > 0)
            {
                var ops = (Opening[])openings.Clone();
                System.Array.Sort(ops, (x, y) => x.U.CompareTo(y.U));
                foreach (var op in ops)
                {
                    float u0 = op.U - op.W * 0.5f;
                    float u1 = op.U + op.W * 0.5f;
                    if (u0 < cursor) u0 = cursor;
                    if (u1 > length) u1 = length;
                    if (u1 <= u0) continue;

                    if (u0 > cursor + 0.01f)
                        Seg(origin, d, rot, cursor, u0, 0f, height, thickness, mat);
                    if (op.Y0 > 0.01f)
                        Seg(origin, d, rot, u0, u1, 0f, op.Y0, thickness, mat);       // 窗台
                    if (op.Y1 < height - 0.01f)
                        Seg(origin, d, rot, u0, u1, op.Y1, height, thickness, mat);   // 过梁

                    if (op.Glass)
                    {
                        Vector2 mid = a + d * ((u0 + u1) * 0.5f);
                        Vector3 gp = new Vector3(mid.x, baseY + (op.Y0 + op.Y1) * 0.5f, mid.y);
                        _deco.Quad("glass", new Vector2(u1 - u0, op.Y1 - op.Y0), gp, rot, UvTiles);
                        // 窗框：比墙略厚，出挑 2cm 才有厚度感
                        float ft = thickness + 0.04f;
                        Seg(origin, d, rot, u0, u1, op.Y0, op.Y0 + 0.07f, ft, "metal");
                        Seg(origin, d, rot, u0, u1, op.Y1 - 0.07f, op.Y1, ft, "metal");
                        float cm = (u0 + u1) * 0.5f;
                        Seg(origin, d, rot, cm - 0.04f, cm + 0.04f, op.Y0, op.Y1, ft, "metal");
                    }
                    cursor = Mathf.Max(cursor, u1);
                }
            }
            if (cursor < length - 0.01f)
                Seg(origin, d, rot, cursor, length, 0f, height, thickness, mat);
        }

        void Seg(Vector3 origin, Vector2 d, Quaternion rot, float u0, float u1,
                 float y0, float y1, float thickness, string mat)
        {
            if (u1 - u0 < 0.005f || y1 - y0 < 0.005f) return;
            Vector3 mid = origin + new Vector3(d.x, 0f, d.y) * ((u0 + u1) * 0.5f)
                          + Vector3.up * ((y0 + y1) * 0.5f);
            _solid.Box(mat, new Vector3(u1 - u0, y1 - y0, thickness), mid, rot, UvTiles);
        }

        // ------------------------------------------------------------------ 屋顶
        /// <summary>双坡屋顶，屋脊沿 X 轴。center 是屋顶平面中心（y 忽略）。</summary>
        public void GableRoof(Vector3 center, float width, float depth, float eaveY, float rise,
                              string mat, float overhang = 0.35f)
        {
            float halfD = depth * 0.5f;
            float slant = Mathf.Sqrt(halfD * halfD + rise * rise);
            float a = Mathf.Atan2(rise, halfD) * Mathf.Rad2Deg;
            float ridgeY = eaveY + rise;
            const float t = 0.14f;

            BoxAbs(new Vector3(width + overhang * 2f, t, slant + overhang),
                   new Vector3(center.x, ridgeY - rise * 0.5f, center.z + halfD * 0.5f),
                   Quaternion.Euler(a, 0f, 0f), mat, false);
            BoxAbs(new Vector3(width + overhang * 2f, t, slant + overhang),
                   new Vector3(center.x, ridgeY - rise * 0.5f, center.z - halfD * 0.5f),
                   Quaternion.Euler(-a, 0f, 0f), mat, false);

            // 山墙三角：用逐渐收窄的三层板近似，比一块方板更像山墙
            for (int i = 0; i < 3; i++)
            {
                float f = i / 3f;
                float w = width * (1f - f * 0.55f);
                float y = eaveY + rise * (0.12f + f * 0.42f);
                float h = rise * 0.30f;
                BoxAbs(new Vector3(w, h, 0.2f),
                       new Vector3(center.x, y, center.z + halfD - 0.02f),
                       Quaternion.identity, "brick", false);
                BoxAbs(new Vector3(w, h, 0.2f),
                       new Vector3(center.x, y, center.z - halfD + 0.02f),
                       Quaternion.identity, "brick", false);
            }

            // 屋檐封板
            for (int s = -1; s <= 1; s += 2)
                BoxAbs(new Vector3(width + overhang * 2f, 0.22f, 0.16f),
                       new Vector3(center.x, eaveY - 0.02f, center.z + s * halfD),
                       Quaternion.identity, "tint|plank|9E9484", false);
        }

        public void FlatRoof(Vector3 center, float width, float depth, float y, string mat, float parapet = 0.5f)
        {
            BoxAbs(new Vector3(width, 0.2f, depth), new Vector3(center.x, y, center.z),
                   Quaternion.identity, mat, false);
            const float pw = 0.22f;
            BoxAbs(new Vector3(width, parapet, pw), new Vector3(center.x, y + parapet * 0.5f, center.z + depth * 0.5f - pw * 0.5f), Quaternion.identity, "concrete");
            BoxAbs(new Vector3(width, parapet, pw), new Vector3(center.x, y + parapet * 0.5f, center.z - depth * 0.5f + pw * 0.5f), Quaternion.identity, "concrete");
            BoxAbs(new Vector3(pw, parapet, depth), new Vector3(center.x + width * 0.5f - pw * 0.5f, y + parapet * 0.5f, center.z), Quaternion.identity, "concrete");
            BoxAbs(new Vector3(pw, parapet, depth), new Vector3(center.x - width * 0.5f + pw * 0.5f, y + parapet * 0.5f, center.z), Quaternion.identity, "concrete");
        }

        // ------------------------------------------------------------------ 楼梯
        public void Stairs(Vector3 start, Vector2 dir, float width, float totalRise, float totalRun,
                           int steps, string mat)
        {
            Vector2 d = dir.normalized;
            for (int i = 0; i < steps; i++)
            {
                float h = totalRise * ((i + 1f) / steps);
                float run = totalRun * ((i + 1f) / steps);
                Vector3 mid = start + new Vector3(d.x * run, 0f, d.y * run);
                BoxAbs(new Vector3(width, h, 0.32f),
                       new Vector3(mid.x, start.y + h * 0.5f, mid.z),
                       Quaternion.Euler(0f, Mathf.Atan2(-d.y, d.x) * Mathf.Rad2Deg, 0f), mat);
            }
            // 斜坡碰撞：CharacterController 不会自动迈 25cm 的台阶，会卡在原地
            var slope = new GameObject("StairRamp");
            slope.transform.SetParent(Root, false);
            slope.transform.localPosition = start + new Vector3(d.x * totalRun * 0.5f, totalRise * 0.5f, d.y * totalRun * 0.5f);
            slope.transform.localRotation = Quaternion.LookRotation(new Vector3(d.x, 0f, d.y), Vector3.up);
            var bc = slope.AddComponent<BoxCollider>();
            float len = Mathf.Sqrt(totalRun * totalRun + totalRise * totalRise);
            bc.size = new Vector3(width, 0.3f, len);
            bc.center = Vector3.zero;
            slope.transform.localRotation *= Quaternion.Euler(-Mathf.Atan2(totalRise, totalRun) * Mathf.Rad2Deg, 0f, 0f);
        }

        // ------------------------------------------------------------------ 光照
        /// <summary>室内补光：模拟天光反弹，进屋不会全黑。低配档会被关掉（见 Bootstrap）。</summary>
        public Light RoomLight(Vector3 pos, float intensity = 1.2f, float range = 9f,
                               Color? color = null)
        {
            var go = new GameObject("RoomLight");
            go.transform.SetParent(Root, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color ?? new Color(0.72f, 0.76f, 0.82f);
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.ForceVertex;  // 顶点光照：便宜且够用
            return l;
        }

        /// <summary>收尾：把两个网格合成两个 GameObject（solid 带 MeshCollider）。</summary>
        public void Finalize(float cleanupBelowY = -0.5f)
        {
            _ = cleanupBelowY;
            var fallback = MatLib.Get("concrete");

            if (!_solid.IsEmpty)
            {
                var go = _solidGo;
                go.transform.SetParent(Root, false);
                _solid.Commit(go, true, fallback);
                go.layer = 0;
            }
            if (!_deco.IsEmpty)
            {
                var go = _decoGo;
                go.transform.SetParent(Root, false);
                _deco.Commit(go, false, fallback);
            }
            if (_hidden.Count > 0)
            {
                // 每块斜板单独一个物体：BoxCollider 的朝向只能靠 Transform 表达，
                // 挂同一个物体上就没法各自倾斜。一层楼只有一块，开销可忽略。
                foreach (var h in _hidden)
                {
                    var go = new GameObject("RampCollider");
                    go.transform.SetParent(Root, false);
                    go.transform.localPosition = h.pos;
                    go.transform.localRotation = h.rot;
                    var bc = go.AddComponent<BoxCollider>();
                    bc.size = h.size;
                    bc.center = Vector3.zero;
                }
            }
        }
    }
}
