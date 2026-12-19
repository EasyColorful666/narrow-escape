using System.Collections.Generic;
using NarrowEscape.AI;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 玩家自己搭的东西（原 Godot 版 build_piece.gd 的移植）：
    /// 木栅墙 / 木墙 / 木地板 / 平屋顶 / 尖刺陷阱 / 篝火。
    ///
    /// 外观走 MeshBuilder + MatLib 真贴图（plank / metal / concrete 染色），
    /// 碰撞层是默认 world 层：挡僵尸、挡相机臂、挡近战射线。
    /// 层（Layer）用来区分"地板/墙/屋顶"：判重叠只和同层比，
    /// 否则铺好地板后墙就永远立不上去。
    /// </summary>
    public sealed class BuildPiece : MonoBehaviour
    {
        public sealed class Def
        {
            public string Kind;
            public string Name;
            public string Desc;
            public float Hp;
            public float Flat;
            public int Layer;              // 0 落地件 / 1 墙 / 2 屋顶
            public string[] CostIds;
            public int[] CostNums;
        }

        public static readonly string[] Order =
        {
            "wall", "house_wall", "floor", "roof", "spike", "campfire", "rain_catcher", "workbench",
        };

        static readonly Dictionary<string, Def> Defs = new Dictionary<string, Def>
        {
            ["wall"] = new Def
            {
                Kind = "wall", Name = "木栅墙", Hp = 240f, Flat = 1.7f, Layer = 1,
                CostIds = new[] { "plank", "nail" }, CostNums = new[] { 3, 4 },
                Desc = "两米宽的板条栅栏，挡得住一两只僵尸，但挡不住视线和风。",
            },
            ["house_wall"] = new Def
            {
                Kind = "house_wall", Name = "木墙", Hp = 320f, Flat = 1.7f, Layer = 1,
                CostIds = new[] { "plank", "nail" }, CostNums = new[] { 3, 6 },
                Desc = "两面拼满的实心木板墙，2 米宽 2.7 米高，四面围起来就是一间隔好的屋子。",
            },
            ["floor"] = new Def
            {
                Kind = "floor", Name = "木地板", Hp = 200f, Flat = 1.9f, Layer = 0,
                CostIds = new[] { "plank", "nail" }, CostNums = new[] { 2, 2 },
                Desc = "两米见方的台面，把烂泥地垫平。",
            },
            ["roof"] = new Def
            {
                Kind = "roof", Name = "平屋顶", Hp = 260f, Flat = 1.6f, Layer = 2,
                CostIds = new[] { "plank", "nail" }, CostNums = new[] { 4, 2 },
                Desc = "两米二见方的平顶板，架在墙顶上，四面出檐。",
            },
            ["spike"] = new Def
            {
                Kind = "spike", Name = "尖刺陷阱", Hp = 150f, Flat = 1.3f, Layer = 0,
                CostIds = new[] { "plank", "scrap" }, CostNums = new[] { 1, 2 },
                Desc = "踩上去就扎，僵尸走上来会一直掉血。",
            },
            ["campfire"] = new Def
            {
                Kind = "campfire", Name = "篝火", Hp = 90f, Flat = 1.1f, Layer = 0,
                CostIds = new[] { "stone", "plank" }, CostNums = new[] { 3, 1 },
                Desc = "照亮一片地方；靠近能缓慢回血、缓解疼痛，但火光会把附近的感染者引过来。",
            },
            ["rain_catcher"] = new Def
            {
                Kind = "rain_catcher", Name = "雨水收集器", Hp = 120f, Flat = 1.3f, Layer = 0,
                CostIds = new[] { "plank", "cloth", "scrap" }, CostNums = new[] { 2, 2, 1 },
                Desc = "每隔一阵积一瓶水（最多存 3 瓶），靠近自动装进背包。",
            },
            ["workbench"] = new Def
            {
                Kind = "workbench", Name = "工作台", Hp = 220f, Flat = 1.8f, Layer = 0,
                CostIds = new[] { "plank", "scrap", "nail" }, CostNums = new[] { 3, 2, 4 },
                Desc = "4.5 米内建造省 25% 材料；工程师职业可再叠加。",
            },
        };

        public static Def DefOf(string kind)
            => kind != null && Defs.TryGetValue(kind, out var d) ? d : Defs["wall"];

        /// <summary>场上所有真实存在的件（幽灵不算）。</summary>
        public static readonly List<BuildPiece> All = new List<BuildPiece>();

        public string Kind = "wall";
        public float Hp = 100f;
        public float MaxHp = 100f;
        public bool Ghost;
        /// <summary>联机同步用的全网唯一编号（0 = 单机/尚未分配）。</summary>
        public int NetId;

        public string DisplayName => DefOf(Kind).Name;
        public int Layer => DefOf(Kind).Layer;
        public float Flat => DefOf(Kind).Flat;

        MeshBuilder _mb;
        MeshRenderer _mr;
        Light _light;
        Transform _flame;
        float _t;
        float _spikeT;
        int _storedWater;
        float _waterT, _collectCd;
        bool _nearToast;

        const int WaterCap = 3;
        const float WaterInterval = 35f;
        const float WaterPickRange = 2.6f;
        const float WorkbenchRadius = 4.5f;
        const float CampRestRange = 3.2f;

        /// <summary>位置附近 4.5m 内有没有建好的工作台（建造省料判定用）。</summary>
        public static bool NearWorkbench(Vector3 pos, float radius = WorkbenchRadius)
        {
            float r2 = radius * radius;
            for (int i = 0; i < All.Count; i++)
            {
                var b = All[i];
                if (b == null || b.Kind != "workbench") continue;
                Vector3 d = b.transform.position - pos;
                d.y = 0f;
                if (d.sqrMagnitude <= r2) return true;
            }
            return false;
        }

        public static BuildPiece Make(string kindId, Vector3 pos, float yaw, Transform parent, bool ghost = false)
        {
            var def = DefOf(kindId);
            var go = new GameObject("Build_" + def.Kind);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            var p = go.AddComponent<BuildPiece>();
            p.Kind = def.Kind;
            p.MaxHp = def.Hp;
            p.Hp = def.Hp;
            p.Ghost = ghost;
            p.Build();
            if (!ghost) All.Add(p);
            return p;
        }

        /// <summary>拆掉退回一半材料（向上取整，不让玩家亏零头）。</summary>
        public static Dictionary<string, int> RefundOf(string kind)
        {
            var def = DefOf(kind);
            var outMap = new Dictionary<string, int>();
            for (int i = 0; i < def.CostIds.Length; i++)
                outMap[def.CostIds[i]] = Mathf.CeilToInt(def.CostNums[i] * 0.5f);
            return outMap;
        }

        public static BuildPiece FindByNetId(int netId)
        {
            if (netId == 0) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i] != null && All[i].NetId == netId) return All[i];
            return null;
        }

        void OnDestroy()
        {
            All.Remove(this);
        }

        // =========================================================== 外观
        void Build()
        {
            var visual = new GameObject("Visual");
            visual.transform.SetParent(transform, false);

            _mb = new MeshBuilder();
            switch (Kind)
            {
                case "wall": BuildWall(); break;
                case "house_wall": BuildHouseWall(); break;
                case "floor": BuildFloor(); break;
                case "roof": BuildRoof(); break;
                case "spike": BuildSpike(); break;
                case "rain_catcher": BuildRainCatcher(); break;
                case "workbench": BuildWorkbench(); break;
                default: BuildCampfire(); break;
            }

            _mb.Commit(visual, false, null);
            _mr = visual.GetComponent<MeshRenderer>();
            if (_mr != null && Ghost)
            {
                _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _mr.receiveShadows = false;
            }

            if (!Ghost) AddCollider();
        }

        void AddCollider()
        {
            var bc = gameObject.AddComponent<BoxCollider>();
            switch (Kind)
            {
                case "wall": bc.center = new Vector3(0f, 1.10f, 0f); bc.size = new Vector3(2.0f, 2.2f, 0.20f); break;
                case "house_wall": bc.center = new Vector3(0f, 1.35f, 0f); bc.size = new Vector3(2.0f, 2.70f, 0.21f); break;
                case "floor": bc.center = new Vector3(0f, 0.09f, 0f); bc.size = new Vector3(2.0f, 0.18f, 2.0f); break;
                case "roof": bc.center = new Vector3(0f, 0.10f, 0f); bc.size = new Vector3(2.2f, 0.20f, 2.2f); break;
                case "spike": bc.center = new Vector3(0f, 0.08f, 0f); bc.size = new Vector3(1.25f, 0.16f, 1.25f); break;
                case "rain_catcher": bc.center = new Vector3(0f, 0.50f, 0f); bc.size = new Vector3(1.0f, 1.0f, 1.0f); break;
                case "workbench": bc.center = new Vector3(0f, 0.48f, 0f); bc.size = new Vector3(1.72f, 0.96f, 0.84f); break;
                default: bc.center = new Vector3(0f, 0.15f, 0f); bc.size = new Vector3(0.95f, 0.30f, 0.95f); break;
            }
        }

        /// <summary>幽灵预览：所有子网格统一换成半透明单色材质。</summary>
        public void SetGhostMaterial(Material m)
        {
            if (_mr == null || m == null) return;
            var n = _mr.sharedMaterials.Length;
            var arr = new Material[n];
            for (int i = 0; i < n; i++) arr[i] = m;
            _mr.sharedMaterials = arr;
        }

        // 用 "tint|基底|RRGGBB" 让 MeshBuilder / MatLib 拿到染色材质
        const string Wood = "tint|plank|EAD7BD";
        const string WoodDark = "tint|plank|98846F";
        const string WoodLight = "tint|plank|F3E6D2";
        const string Iron = "tint|metal|D6D0C6";
        const string Stone = "tint|concrete|A9A59C";
        const string AshWood = "tint|plank|C8B296";

        void Box(Vector3 size, Vector3 pos, string mat, Vector3 euler = default, float uvTiles = 0.55f)
        {
            _mb.Box(mat, size, pos, Quaternion.Euler(euler), uvTiles);
        }

        void Cyl(float r, float h, Vector3 pos, string mat, Vector3 euler = default, float top = -1f)
        {
            float rt = top < 0f ? r : top;
            _mb.Cylinder(mat, r, rt, h, 10, pos, Quaternion.Euler(euler), 0.55f);
        }

        void BuildWall()
        {
            const int n = 6;
            for (int i = 0; i < n; i++)
            {
                float x = -0.85f + 1.7f * i / (n - 1);
                float h = 2.05f + (i % 2 == 0 ? 0.10f : -0.05f);
                Box(new Vector3(0.28f, h, 0.10f), new Vector3(x, h * 0.5f, 0f), Wood);
            }
            Box(new Vector3(1.94f, 0.14f, 0.14f), new Vector3(0f, 1.78f, -0.03f), WoodDark);
            Box(new Vector3(1.94f, 0.14f, 0.14f), new Vector3(0f, 0.30f, -0.03f), WoodDark);
            Box(new Vector3(1.6f, 0.10f, 0.08f), new Vector3(0f, 1.05f, 0.07f), WoodDark, new Vector3(0f, 0f, 0.62f));
            for (int i = -1; i <= 1; i++)
                Box(new Vector3(0.05f, 0.05f, 0.03f), new Vector3(i * 0.85f, 1.78f, 0.06f), Iron, default, 1.2f);
        }

        void BuildHouseWall()
        {
            const int n = 9;
            float w = 2.0f / n;
            for (int i = 0; i < n; i++)
            {
                float x = -1.0f + w * (i + 0.5f);
                float t = 0.115f + (i % 3 == 0 ? 0.006f : -0.004f);
                Box(new Vector3(w - 0.004f, 2.64f, t), new Vector3(x, 1.35f, 0f), WoodLight);
            }
            Box(new Vector3(2.0f, 0.16f, 0.19f), new Vector3(0f, 0.08f, 0f), WoodDark);
            Box(new Vector3(2.0f, 0.11f, 0.17f), new Vector3(0f, 1.36f, 0.012f), WoodDark);
            Box(new Vector3(2.0f, 0.20f, 0.19f), new Vector3(0f, 2.60f, 0f), WoodDark);
            Box(new Vector3(0.12f, 2.70f, 0.21f), new Vector3(-0.95f, 1.35f, 0f), WoodDark);
            Box(new Vector3(0.12f, 2.70f, 0.21f), new Vector3(0.95f, 1.35f, 0f), WoodDark);
            foreach (float x in new[] { -0.63f, 0f, 0.63f })
            {
                Box(new Vector3(0.045f, 0.045f, 0.03f), new Vector3(x, 2.60f, 0.102f), Iron, default, 1.2f);
                Box(new Vector3(0.045f, 0.045f, 0.03f), new Vector3(x, 1.36f, 0.095f), Iron, default, 1.2f);
            }
        }

        void BuildRoof()
        {
            const int n = 8;
            float d = 2.2f / n;
            for (int i = 0; i < n; i++)
            {
                float z = -1.1f + d * (i + 0.5f);
                Box(new Vector3(2.2f, 0.15f, d - 0.004f), new Vector3(0f, 0.10f, z), Wood);
            }
            Box(new Vector3(2.24f, 0.19f, 0.10f), new Vector3(0f, 0.10f, -1.08f), WoodDark);
            Box(new Vector3(2.24f, 0.19f, 0.10f), new Vector3(0f, 0.10f, 1.08f), WoodDark);
            Box(new Vector3(0.10f, 0.19f, 2.24f), new Vector3(-1.08f, 0.10f, 0f), WoodDark);
            Box(new Vector3(0.10f, 0.19f, 2.24f), new Vector3(1.08f, 0.10f, 0f), WoodDark);
            foreach (float z in new[] { -0.75f, 0f, 0.75f })
                Box(new Vector3(2.12f, 0.12f, 0.12f), new Vector3(0f, 0.02f, z), WoodDark);
        }

        void BuildFloor()
        {
            for (int i = 0; i < 8; i++)
            {
                float z = -0.875f + 1.75f * i / 7f;
                Box(new Vector3(1.98f, 0.08f, 0.22f), new Vector3(0f, 0.13f, z), WoodLight);
            }
            foreach (float z in new[] { -0.7f, 0f, 0.7f })
                Box(new Vector3(1.9f, 0.10f, 0.14f), new Vector3(0f, 0.05f, z), WoodDark);
        }

        void BuildSpike()
        {
            Box(new Vector3(1.20f, 0.12f, 1.20f), new Vector3(0f, 0.06f, 0f), Wood);
            Box(new Vector3(1.24f, 0.16f, 0.10f), new Vector3(0f, 0.10f, 0.55f), Wood);
            Box(new Vector3(1.24f, 0.16f, 0.10f), new Vector3(0f, 0.10f, -0.55f), Wood);
            for (int ix = 0; ix < 3; ix++)
            {
                for (int iz = 0; iz < 3; iz++)
                {
                    if (ix == 1 && iz == 1) continue;
                    float px = -0.36f + 0.36f * ix;
                    float pz = -0.36f + 0.36f * iz;
                    var tilt = new Vector3(Random.Range(-0.12f, 0.12f), 0f, Random.Range(-0.12f, 0.12f));
                    Cyl(0.042f, 0.44f, new Vector3(px, 0.34f, pz), Iron, tilt, 0.004f);
                }
            }
        }

        void BuildRainCatcher()
        {
            // 木桶 + 上方倒锥形布漏斗 + 三根支杆
            Cyl(0.34f, 0.78f, new Vector3(0f, 0.42f, 0f), "tint|plank|A8845C", default, 0.34f);
            Cyl(0.37f, 0.07f, new Vector3(0f, 0.72f, 0f), Iron);
            Cyl(0.37f, 0.07f, new Vector3(0f, 0.20f, 0f), Iron);
            Box(new Vector3(0.88f, 0.06f, 0.88f), new Vector3(0f, 0.84f, 0f), WoodDark);
            Cyl(0.16f, 0.36f, new Vector3(0f, 1.08f, 0f), "tint|plank|C2B89E", default, 0.58f);
            for (int i = 0; i < 3; i++)
            {
                float a = Mathf.PI * 2f * i / 3f + 0.5f;
                Box(new Vector3(0.07f, 0.80f, 0.07f),
                    new Vector3(Mathf.Cos(a) * 0.40f, 1.05f, Mathf.Sin(a) * 0.40f), WoodDark);
            }
        }

        void BuildWorkbench()
        {
            // 台面 + 四条腿 + 下层横撑
            Box(new Vector3(1.72f, 0.10f, 0.82f), new Vector3(0f, 0.90f, 0f), WoodLight);
            foreach (float sx in new[] { -0.76f, 0.76f })
                foreach (float sz in new[] { -0.31f, 0.31f })
                    Box(new Vector3(0.10f, 0.86f, 0.10f), new Vector3(sx, 0.43f, sz), WoodDark);
            Box(new Vector3(1.60f, 0.08f, 0.08f), new Vector3(0f, 0.28f, -0.31f), WoodDark);
            Box(new Vector3(1.60f, 0.08f, 0.08f), new Vector3(0f, 0.28f, 0.31f), WoodDark);
            // 台钳 + 锯子 + 木料
            Box(new Vector3(0.26f, 0.20f, 0.22f), new Vector3(0.56f, 1.04f, 0.06f), Iron);
            Box(new Vector3(0.46f, 0.05f, 0.06f), new Vector3(0.56f, 1.16f, 0.06f), Iron);
            Box(new Vector3(0.52f, 0.05f, 0.14f), new Vector3(-0.36f, 0.98f, 0.04f), Iron, new Vector3(0f, 24f, 0f));
            Box(new Vector3(0.44f, 0.08f, 0.08f), new Vector3(-0.36f, 1.02f, 0.04f), WoodDark, new Vector3(0f, 24f, 0f));
            Box(new Vector3(0.60f, 0.07f, 0.18f), new Vector3(-0.42f, 0.98f, -0.24f), Wood, new Vector3(0f, -12f, 0f));
        }

        void BuildCampfire()
        {
            for (int i = 0; i < 9; i++)
            {
                float a = Mathf.PI * 2f * i / 9f;
                Box(new Vector3(0.20f, 0.16f, 0.18f),
                    new Vector3(Mathf.Cos(a) * 0.46f, 0.08f, Mathf.Sin(a) * 0.46f),
                    Stone, new Vector3(0f, a * Mathf.Rad2Deg, Random.Range(-0.2f, 0.2f)), 1.0f);
            }
            Cyl(0.075f, 0.78f, new Vector3(0f, 0.16f, 0f), AshWood, new Vector3(0f, 0.5f, 1.35f));
            Cyl(0.070f, 0.74f, new Vector3(0f, 0.18f, 0f), AshWood, new Vector3(0f, -0.9f, 1.42f));

            // 火苗：自发光的小锥体
            var flameGo = new GameObject("Flame");
            flameGo.transform.SetParent(transform, false);
            flameGo.transform.localPosition = new Vector3(0f, 0.40f, 0f);
            var fm = new MeshBuilder();
            fm.Cylinder("solid|FF9E38|0.9|0", 0.16f, 0f, 0.42f, 7, Vector3.zero, Quaternion.identity, 1f);
            fm.Commit(flameGo, false, null);
            var fmr = flameGo.GetComponent<MeshRenderer>();
            if (fmr != null) fmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _flame = flameGo.transform;

            var lgo = new GameObject("FireLight");
            lgo.transform.SetParent(transform, false);
            lgo.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            _light = lgo.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = new Color(1f, 0.68f, 0.34f);
            _light.intensity = 2.1f;
            _light.range = 7.5f;
            _light.shadows = LightShadows.None;
        }

        // =========================================================== 每帧
        void Update()
        {
            if (Ghost) return;
            float dt = Time.deltaTime;
            _t += dt;
            if (Kind == "campfire")
            {
                if (_light != null)
                {
                    float f = 0.82f + 0.18f * Mathf.Sin(_t * 9f) + Random.value * 0.10f;
                    _light.intensity = 2.1f * f;
                }
                if (_flame != null)
                    _flame.localScale = new Vector3(1f, 0.82f + 0.26f * Mathf.Sin(_t * 13f), 1f);
                _spikeT += dt;
                if (_spikeT > 7f)
                {
                    _spikeT = 0f;
                    Noise.Ping(transform.position, 8f, 0.5f);
                }

                // 篝火旁休整：缓慢回血、缓解疼痛
                var pt = PlayerRef.Transform;
                if (pt != null)
                {
                    Vector3 pd = pt.position - transform.position;
                    pd.y = 0f;
                    if (pd.sqrMagnitude <= CampRestRange * CampRestRange)
                    {
                        var h = pt.GetComponent<PlayerHealth>();
                        if (h != null) h.RestHeal(0.4f, dt);
                        if (!_nearToast)
                        {
                            _nearToast = true;
                            UI.Hud.Toast("篝火旁休整：缓慢恢复生命、缓解疼痛");
                        }
                    }
                    else _nearToast = false;
                }
            }
            else if (Kind == "rain_catcher")
            {
                // 积露水：每 35 秒 +1 瓶，最多 3 瓶
                _waterT += dt;
                if (_waterT >= WaterInterval && _storedWater < WaterCap)
                {
                    _waterT = 0f;
                    _storedWater++;
                }
                _collectCd = Mathf.Max(_collectCd - dt, 0f);
                if (_storedWater > 0 && _collectCd <= 0f)
                {
                    var pt = PlayerRef.Transform;
                    if (pt != null)
                    {
                        Vector3 pd = pt.position - transform.position;
                        pd.y = 0f;
                        if (pd.sqrMagnitude <= WaterPickRange * WaterPickRange)
                        {
                            var pack = pt.GetComponent<PlayerInventory>();
                            if (pack != null)
                            {
                                _collectCd = 0.6f;
                                int left = pack.Bag.Add("water", 1);
                                if (left == 0)
                                {
                                    _storedWater--;
                                    pack.NotifyChanged();
                                    UI.Hud.Toast($"从雨水收集器取走矿泉水（剩 {_storedWater}/{WaterCap}）");
                                }
                                else if (!_nearToast)
                                {
                                    _nearToast = true;
                                    UI.Hud.Toast("背包满了，装不下水");
                                }
                            }
                        }
                        else _nearToast = false;
                    }
                }
            }
            else if (Kind == "spike")
            {
                _spikeT += dt;
                if (_spikeT >= 0.45f)
                {
                    _spikeT = 0f;
                    HurtZombies();
                }
            }
        }

        void HurtZombies()
        {
            Vector3 p = transform.position;
            for (int i = 0; i < Zombie.All.Count; i++)
            {
                var z = Zombie.All[i];
                if (z == null || z.IsDead) continue;
                Vector3 to = z.transform.position - p;
                to.y = 0f;
                if (to.sqrMagnitude < 0.85f * 0.85f)
                    z.Hurt(9f, false, false, 0f);
            }
        }

        /// <summary>被近战/爆炸打（保留接口：拆建筑走 BuildSystem，不会走这里）。</summary>
        public void Damage(float dmg)
        {
            if (Ghost) return;
            Hp -= dmg;
            if (Hp <= 0f) Destroy(gameObject);
        }
    }
}
