using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 三座程序化城市：坐标写死（玩家要能记住"北边那座城"），布局由固定种子掷骰。
    /// 同一个种子每次进游戏完全一致 —— 存档里的容器下标才对得上。
    ///
    /// 多层楼：层高 3m，楼梯靠东墙、楼板上开洞；楼梯的**可走面**是一块隐形斜板
    /// （CharacterController 不会自动迈台阶，实体踏步会把玩家卡在楼梯口）。
    /// </summary>
    public static class Cities
    {
        const float Fh = 3f;         // 层高
        const float T = 0.26f;       // 墙厚
        const float CullDist = 260f; // 远处城市整棵隐藏（省绘制调用）

        public static void Build(Transform parent)
        {
            var root = new GameObject("Cities");
            root.transform.SetParent(parent, false);

            foreach (var c in CityData.Cities)
            {
                if (!c.Generated) continue;
                BuildCity(c, root.transform);
            }
        }

        // =========================================================== 城市
        static void BuildCity(CityData.City c, Transform parent)
        {
            var holder = new GameObject("City_" + c.Name);
            holder.transform.SetParent(parent, false);
            holder.transform.position = new Vector3(c.Center.x, c.Height, c.Center.y);

            var rng = new System.Random(c.Seed);
            float rad = c.Radius;

            // ---- 地块：四个象限，离十字街至少 7.5m
            var rects = new List<Rect>();
            int want = 8 + rng.Next(0, 4);
            int tries = 0;
            while (rects.Count < want && tries < 400)
            {
                tries++;
                float bw = 9f + (float)rng.NextDouble() * 4.5f;
                float bd = 8.5f + (float)rng.NextDouble() * 3.5f;
                float qx = rng.NextDouble() > 0.5 ? 1f : -1f;
                float qz = rng.NextDouble() > 0.5 ? 1f : -1f;

                float loX = 7.5f + bw * 0.5f, hiX = rad * 0.86f - bw * 0.5f;
                float loZ = 7.5f + bd * 0.5f, hiZ = rad * 0.86f - bd * 0.5f;
                if (hiX <= loX || hiZ <= loZ) break;

                float cx = qx * RandRange(rng, loX, hiX);
                float cz = qz * RandRange(rng, loZ, hiZ);
                var r = new Rect(cx - bw * 0.5f, cz - bd * 0.5f, bw, bd);

                bool clash = false;
                foreach (var o in rects)
                    if (Clash(o, r, 3f)) { clash = true; break; }
                if (clash) continue;

                rects.Add(r);

                // 门朝城里（本地前方是 -Z，转到"朝向城市中心"）
                var face = new Vector2(-cx, -cz).normalized;
                float yaw = Mathf.Atan2(-face.x, -face.y);
                double roll = rng.NextDouble();
                int floors = roll < 0.4 ? 1 : (roll < 0.75 ? 2 : 3);
                string style = new[] { "brick", "plank", "concrete" }[rng.Next(3)];
                MakeBuilding(holder.transform, new Vector3(cx, 0f, cz), yaw, bw, bd, floors, style, rng);
            }

            // ---- 一座仓库（大平层，物资多）
            MakeBuilding(holder.transform, new Vector3(-rad * 0.62f, 0f, rad * 0.62f), 0f,
                         16f, 12f, 1, "concrete", rng, true);

            // ---- 街道点缀
            CityProps(holder.transform, rng, rad, holder.transform);

            // ---- 远距离整棵隐藏：三座城加起来上千个 mesh，全开的绘制调用在集显上很难看
            var culler = holder.AddComponent<CityCuller>();
            culler.Center = holder.transform.position;
            culler.Radius = CullDist;
            culler.Renderers = holder.GetComponentsInChildren<Renderer>(true);
        }

        static float RandRange(System.Random rng, float a, float b)
            => a + (float)rng.NextDouble() * (b - a);

        static bool Clash(Rect a, Rect b, float pad)
            => a.xMin - pad < b.xMax && a.xMax + pad > b.xMin
            && a.yMin - pad < b.yMax && a.yMax + pad > b.yMin;

        static void CityProps(Transform holder, System.Random rng, float rad, Transform anchorRoot)
        {
            var k = new BuildKit(holder, "Street");
            // 路灯：沿十字街摆
            for (int i = 0; i < 4; i++)
            {
                float side = i % 2 == 0 ? -1f : 1f;
                float along = rad * (0.3f + 0.16f * (i / 2));
                Props.StreetLamp(k, new Vector3(side * 5.4f, 0f, along), Mathf.PI * 0.5f * side, i == 1);
                Props.StreetLamp(k, new Vector3(along, 0f, -side * 5.4f), 0f, i == 2);
            }

            // 车 / 桶 / 沙袋
            Props.Car(k, new Vector3(RandRange(rng, -rad * 0.5f, rad * 0.5f), 0f, RandRange(rng, -6f, 6f)),
                      (float)rng.NextDouble() * Mathf.PI * 2f, new Color(0.35f, 0.33f, 0.3f), true);
            Props.Car(k, new Vector3(RandRange(rng, -6f, 6f), 0f, RandRange(rng, rad * 0.4f, rad * 0.7f)),
                      (float)rng.NextDouble() * Mathf.PI * 2f, new Color(0.22f, 0.26f, 0.34f), false);

            for (int i = 0; i < 6; i++)
            {
                double a = rng.NextDouble() * Mathf.PI * 2.0;
                float rr = RandRange(rng, rad * 0.35f, rad * 0.8f);
                var p = new Vector3((float)System.Math.Cos(a) * rr, 0f, (float)System.Math.Sin(a) * rr);
                if (Mathf.Abs(p.x) < 5f || Mathf.Abs(p.z) < 5f) continue;
                Props.Barrel(k, p, new Color(0.3f, 0.24f, 0.18f));
                LootSites.Add(holder.TransformPoint(p), (float)rng.NextDouble() * Mathf.PI * 2f,
                              new[] { "barrel", "drum", "crate" }[rng.Next(3)], false);
            }
            k.Finalize();
        }

        // =========================================================== 建筑
        static void MakeBuilding(Transform parent, Vector3 at, float yaw, float w, float d,
                                 int floors, string style, System.Random rng, bool isStore = false)
        {
            var node = new GameObject($"B_{style}_{floors}F");
            node.transform.SetParent(parent, false);
            node.transform.localPosition = at;
            node.transform.localRotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);

            var kit = new BuildKit(node.transform, "Parts");

            string wallMat = style;
            string floorMat = style != "concrete" ? "plank" : "concrete";
            string roofMat = style != "concrete" ? "shingle" : "concrete";
            // 2 层以上必须能放下楼梯
            if (floors > 1 && d < 6f) d = 8f;

            const float stairW = 1.2f, stairRun = 4f;
            float sx0 = w - 2.3f;         // 楼梯井左边界

            for (int f = 0; f < floors; f++)
            {
                float baseY = f * Fh;
                var front = new List<BuildKit.Opening>();
                var back = new List<BuildKit.Opening>();
                var left = new List<BuildKit.Opening>();
                var right = new List<BuildKit.Opening>();

                // 正门只在 1 层；上面几层全是窗
                if (f == 0)
                    front.Add(BuildKit.Opening.Hole(w * 0.5f, 1.05f, 0f, 2.06f));

                AddWindows(front, w, w > 6f ? new[] { 0.28f, 0.72f } : new[] { 0.5f });
                AddWindows(back, w, w > 6f ? new[] { 0.3f, 0.7f } : new[] { 0.5f });
                AddWindows(left, d, d > 6f ? new[] { 0.3f, 0.7f } : new[] { 0.5f });
                // 东墙是楼梯那侧，只在高处开一扇，免得窗台卡着楼梯
                right.Add(BuildKit.Opening.Window(d * 0.35f, 1.0f, Fh - 1.9f, Fh - 0.9f));

                kit.Wall(new Vector2(0f, 0f), new Vector2(w, 0f), Fh, T, wallMat, front.ToArray(), baseY);
                kit.Wall(new Vector2(w, d), new Vector2(0f, d), Fh, T, wallMat, back.ToArray(), baseY);
                kit.Wall(new Vector2(0f, d), new Vector2(0f, 0f), Fh, T, wallMat, left.ToArray(), baseY);
                kit.Wall(new Vector2(w, 0f), new Vector2(w, d), Fh, T, wallMat, right.ToArray(), baseY);

                // 内隔墙（留出楼梯走廊）
                if (d >= 7f)
                    kit.Wall(new Vector2(0f, d * 0.62f), new Vector2(sx0, d * 0.62f), Fh, 0.14f, "plank",
                             new[] { BuildKit.Opening.Hole(sx0 * 0.5f, 0.95f, 0f, 2.0f) }, baseY);

                kit.RoomLight(new Vector3(w * 0.5f, baseY + 2.4f, d * 0.4f), 4.2f, 13f);

                // 楼板（含楼梯井）
                if (f < floors - 1)
                {
                    SlabWithHole(kit, w, d, baseY + Fh,
                                 new Rect(sx0, d - 5f, 2.2f, 4.9f), floorMat);

                    // 楼梯：踏步只是看的，可走面是隐形斜板
                    float rise = Fh;
                    float angle = Mathf.Atan2(rise, stairRun) * Mathf.Rad2Deg;
                    float rampLen = Mathf.Sqrt(stairRun * stairRun + rise * rise);
                    kit.InvisibleBox(new Vector3(w - 1.6f, baseY + rise * 0.5f - 0.06f, d - 0.55f - stairRun * 0.5f),
                                     new Vector3(stairW, 0.22f, rampLen), new Vector3(angle, 0f, 0f));

                    for (int i = 0; i < 12; i++)
                    {
                        float hh = rise * ((i + 1f) / 12f);
                        float zz = d - 0.55f - stairRun * ((i + 1f) / 12f);
                        kit.Box(new Vector3(stairW, hh, 0.34f),
                                new Vector3(w - 1.6f, baseY + hh * 0.5f, zz), floorMat, default, false);
                    }
                }
            }

            // 门（1 层的正面）
            if (w > 2.4f)
            {
                var hinge = node.transform.TransformPoint(new Vector3(w * 0.5f - 0.525f, 0f, 0f));
                Door.Make(parent, hinge, yaw, 1.05f, 2.06f, T, -1f, style != "concrete" ? "wood" : "metal");
            }

            // 屋顶
            if (floors == 1)
                kit.GableRoof(new Vector3(w * 0.5f, 0f, d * 0.5f), w, d, Fh + 0.14f, 1.9f, roofMat, 0.4f);
            else
                kit.FlatRoof(new Vector3(w * 0.5f, 0f, d * 0.5f), w, d, floors * Fh, roofMat, 0.5f);
            // 门口一小段台阶（视觉）
            kit.Box(new Vector3(1.6f, 0.16f, 0.5f), new Vector3(w * 0.5f, 0.08f, -0.28f), "concrete", default, false);

            kit.Finalize();

            // ---- 物资锚点：每层 2 个柜子 + 1 个箱子
            for (int f = 0; f < floors; f++)
            {
                float baseY = f * Fh + 0.01f;
                LootSites.Add(node.transform.TransformPoint(new Vector3(0.85f, baseY, d * 0.32f)),
                              4.71f, Pick(rng, "cabinet", "drawer"), true);
                LootSites.Add(node.transform.TransformPoint(new Vector3(w * 0.42f, baseY, d - 0.85f)),
                              3.14f, Pick(rng, "drawer", "locker", "cabinet"), true);
                LootSites.Add(node.transform.TransformPoint(new Vector3(1.15f, baseY, d - 1.05f)),
                              (float)rng.NextDouble() * Mathf.PI * 2f, Pick(rng, "crate", "medbox"), false);
            }
            if (isStore)
            {
                for (int i = 0; i < 3; i++)
                    LootSites.Add(node.transform.TransformPoint(new Vector3(2.4f + i * 3.6f, 0.01f, 2.2f)),
                                  0f, Pick(rng, "crate", "drum", "locker"), false);
            }
        }

        static string Pick(System.Random rng, params string[] opts) => opts[rng.Next(opts.Length)];

        static void AddWindows(List<BuildKit.Opening> ops, float length, float[] fracs)
        {
            float winW = Mathf.Min(1.4f, length * 0.26f);
            foreach (var fr in fracs)
                ops.Add(BuildKit.Opening.Window(length * fr, winW, 1.05f, 2.15f));
        }

        /// <summary>带洞的楼板：楼梯井必须留出来，否则上到二楼就顶在天花板上。</summary>
        static void SlabWithHole(BuildKit kit, float w, float d, float y, Rect hole, string mat)
        {
            const float th = 0.22f;
            float cy = y - th * 0.5f;
            // 左 / 右
            if (hole.xMin > 0.01f)
                kit.Box(new Vector3(hole.xMin, th, d), new Vector3(hole.xMin * 0.5f, cy, d * 0.5f), mat);
            if (hole.xMax < w - 0.01f)
            {
                float ww = w - hole.xMax;
                kit.Box(new Vector3(ww, th, d), new Vector3(hole.xMax + ww * 0.5f, cy, d * 0.5f), mat);
            }
            // 前 / 后（只补洞的宽度那一条）
            if (hole.yMin > 0.01f)
                kit.Box(new Vector3(hole.width, th, hole.yMin),
                        new Vector3(hole.xMin + hole.width * 0.5f, cy, hole.yMin * 0.5f), mat);
            if (hole.yMax < d - 0.01f)
            {
                float dd = d - hole.yMax;
                kit.Box(new Vector3(hole.width, th, dd),
                        new Vector3(hole.xMin + hole.width * 0.5f, cy, hole.yMax + dd * 0.5f), mat);
            }
        }
    }

    /// <summary>
    /// 远距离整棵隐藏。只关渲染器、留着碰撞（静态碰撞体开销可以忽略），
    /// 玩家走近再打开 —— 三座城一千多个 mesh，全开在集显上掉帧很明显。
    /// </summary>
    public sealed class CityCuller : MonoBehaviour
    {
        public Vector3 Center;
        public float Radius = 260f;
        public Renderer[] Renderers;
        bool _visible = true;
        Transform _player;

        void Update()
        {
            if (_player == null)
            {
                var p = GameObject.Find("Player");
                if (p == null) return;
                _player = p.transform;
            }

            bool want = ( _player.position - Center).sqrMagnitude < Radius * Radius;
            if (want == _visible) return;
            _visible = want;
            var rs = Renderers;
            if (rs == null) return;
            for (int i = 0; i < rs.Length; i++)
                if (rs[i] != null) rs[i].enabled = want;
        }
    }
}
