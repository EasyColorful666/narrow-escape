using System.Collections.Generic;
using NarrowEscape.AI;
using NarrowEscape.Items;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape.Core
{
    /// <summary>
    /// 一局的目标链 + 结局（三条主线：活过第一夜 → 凑齐修船物资 → 到南岸码头修好快艇离岛）。
    ///
    ///   阶段 1：活到第 2 天 06:00
    ///   阶段 2：背包里凑齐 废铁×8 / 木板×6 / 铁丝×3 / 胶带×2
    ///   阶段 3：带着这些材料走到南岸码头的快艇旁按 E 修好它 → 撤离成功（结算界面）
    /// 死亡时保留当前阶段与击杀数，结算行由 HUD 的死亡界面读取。
    /// 阶段与击杀数进存档（SaveData.goalStage / kills，版本 3）。
    /// </summary>
    public sealed class EscapeObjective : MonoBehaviour
    {
        public static EscapeObjective Instance { get; private set; }

        public GameObject Player;
        public DayNight Env;
        public PlayerInventory Pack;
        public PlayerHealth Health;

        public const int FinalStage = 4;
        public const float BoatInteractRange = 3.6f;

        public static readonly string[] NeedIds = { "scrap", "plank", "wire", "tape" };
        public static readonly int[] NeedNums = { 8, 6, 3, 2 };

        /// <summary>1 活过第一夜 / 2 凑物资 / 3 去码头修船 / 4 已撤离。</summary>
        public int Stage { get; private set; } = 1;
        public int Kills { get; private set; }
        public bool Escaped => Stage >= FinalStage;
        public Vector3 BoatPos { get; private set; }
        public float DistanceToBoat { get; private set; }
        public string CompassText { get; private set; } = "";
        public string Prompt { get; private set; }

        public event System.Action EscapedEvent;

        bool _setup;
        bool _escapedFired;
        Transform _boatRoot;

        public static string StatsLine
        {
            get
            {
                var g = Instance;
                if (g == null) return "";
                int days = g.Env != null ? Mathf.Max(1, g.Env.Day) : 1;
                int lv = 0;
                if (g.Player != null)
                {
                    var sk = g.Player.GetComponent<NarrowEscape.Player.Skills>();
                    if (sk != null) lv = sk.TotalLevels();
                }
                return $"存活 {days} 天 · 击杀 {g.Kills} · 技能总等级 {lv}";
            }
        }

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Zombie.AnyDied -= OnZombieDied;
        }

        void Start()
        {
            Setup();
        }

        void Setup()
        {
            if (_setup) return;
            _setup = true;
            Zombie.AnyDied += OnZombieDied;
            BoatPos = FindBoatSpot(out float yaw);
            BuildBoat(BoatPos, yaw);
        }

        void OnZombieDied(Zombie z)
        {
            if (z != null) Kills++;
        }

        // =========================================================== 存档
        public void Restore(int stage, int kills)
        {
            Stage = Mathf.Clamp(stage <= 0 ? 1 : stage, 1, FinalStage);
            Kills = Mathf.Max(0, kills);
            _escapedFired = false;
            if (Stage >= FinalStage) _escapedFired = false;   // 读档遇到已撤离：让 HUD 重新展示结算
        }

        // =========================================================== 进度
        int Have(string id) => Pack != null ? Pack.Bag.CountOf(id) : 0;

        bool HasAllNeeds()
        {
            for (int i = 0; i < NeedIds.Length; i++)
                if (Have(NeedIds[i]) < NeedNums[i]) return false;
            return true;
        }

        string MissingText()
        {
            var parts = new List<string>();
            for (int i = 0; i < NeedIds.Length; i++)
            {
                int lack = NeedNums[i] - Have(NeedIds[i]);
                if (lack > 0) parts.Add(ItemDb.NameOf(NeedIds[i]) + "×" + lack);
            }
            return string.Join("、", parts);
        }

        public string TitleText()
        {
            switch (Stage)
            {
                case 1: return "目标 1/3 · 活过第一夜";
                case 2: return "目标 2/3 · 凑齐修船物资";
                case 3: return "目标 3/3 · 修好南岸码头的快艇";
                default: return "目标完成 · 已撤离";
            }
        }

        public string DescText()
        {
            switch (Stage)
            {
                case 1: return "撑到第 2 天清晨 06:00 —— 夜里别被围死";
                case 2: return "废铁、木板、铁丝、胶带，搜刮镇子与房屋";
                case 3:
                    string dir = string.IsNullOrEmpty(CompassText) ? "" : $"（{CompassText}）";
                    return $"带着物资走到南岸码头的快艇旁，按 E 修好离岛 {dir}";
                default: return "快艇已修好 —— 你逃出了窄境";
            }
        }

        public string ProgressText()
        {
            if (Stage == 1)
            {
                int day = Env != null ? Env.Day : 1;
                return $"当前第 {day} 天 · 天亮后进入下一阶段";
            }
            if (Stage == 2 || Stage == 3)
            {
                var parts = new List<string>();
                for (int i = 0; i < NeedIds.Length; i++)
                {
                    int have = Have(NeedIds[i]);
                    parts.Add($"{ItemDb.NameOf(NeedIds[i])} {Mathf.Min(have, NeedNums[i])}/{NeedNums[i]}");
                }
                return string.Join("  ·  ", parts);
            }
            return $"存活 {Mathf.Max(1, Env != null ? Env.Day : 1)} 天 · 击杀 {Kills}";
        }

        // =========================================================== 每帧
        void Update()
        {
            Setup();
            Prompt = null;
            if (Player == null || Health == null || Pack == null || Env == null) return;

            Vector3 d = BoatPos - Player.transform.position;
            d.y = 0f;
            DistanceToBoat = d.magnitude;
            CompassText = CompassOf(d) + " " + Mathf.RoundToInt(DistanceToBoat) + "m";

            if (Health.IsDead) return;
            if (Stage >= FinalStage)
            {
                if (!_escapedFired)
                {
                    _escapedFired = true;
                    EscapedEvent?.Invoke();
                }
                return;
            }

            // 阶段 1 → 2：活到第 2 天 06:00
            if (Stage == 1)
            {
                if (Env.Day >= 2 && Env.TimeOfDay >= 0.25f && Env.TimeOfDay < 0.75f)
                {
                    Stage = 2;
                    UI.Hud.Toast("你活过了第一夜 —— 凑齐修船物资，去南岸码头修好快艇");
                }
                return;
            }

            // 阶段 2 → 3：凑齐物资
            if (Stage == 2 && HasAllNeeds())
            {
                Stage = 3;
                UI.Hud.Toast("修船物资齐了 —— 带着它们去南岸码头（目标方向见顶部）");
                return;
            }

            // 阶段 3：靠近快艇按 E
            if (Stage == 3 && DistanceToBoat <= BoatInteractRange
                && !UI.UiFocus.Blocking && !Health.IsDowned)
            {
                if (HasAllNeeds())
                {
                    Prompt = "[E] 修好快艇，离开这座岛";
                    if (Input.GetKeyDown(KeyCode.E)) DoEscape();
                }
                else
                {
                    Prompt = "修船还缺材料：" + MissingText();
                }
            }
        }

        void DoEscape()
        {
            for (int i = 0; i < NeedIds.Length; i++) Pack.Bag.Remove(NeedIds[i], NeedNums[i]);
            Pack.NotifyChanged();
            Stage = FinalStage;
            Prompt = null;
            UI.Hud.Toast("快艇修好了 —— 你逃出了窄境");
        }

        // =========================================================== 工具
        static string CompassOf(Vector3 d)
        {
            if (d.sqrMagnitude < 0.01f) return "脚下";
            // +Z = 北，-Z = 南，-X = 西，+X = 东
            float deg = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;   // 北=0，东=90
            if (deg < 0f) deg += 360f;
            string[] names = { "北", "东北", "东", "东南", "南", "西南", "西", "西北" };
            int idx = Mathf.RoundToInt(deg / 45f) % 8;
            return names[idx];
        }

        /// <summary>南岸空气墙内侧找一处能站人的沙滩作为码头。</summary>
        static Vector3 FindBoatSpot(out float yaw)
        {
            yaw = 180f;
            // 从正南附近往内侧扫，挑一块高于海面、半径在空气墙以内的沙地
            for (float z = -303f; z <= -286f; z += 0.5f)
            {
                for (float x = -18f; x <= 18f; x += 1f)
                {
                    float r = Mathf.Sqrt(x * x + z * z);
                    if (r > GameConfig.WallR - 2.5f) continue;
                    float h = IslandTerrain.HeightAt(x, z);
                    if (h >= GameConfig.SeaLevel + 0.55f && h <= GameConfig.SeaLevel + 3.2f)
                        return new Vector3(x, h, z);
                }
            }
            float fx = 0f, fz = -298f;
            return new Vector3(fx, IslandTerrain.HeightAt(fx, fz), fz);
        }

        /// <summary>程序化搭一条小快艇 + 蓝色信号灯，远处也能顺着光找到。</summary>
        void BuildBoat(Vector3 pos, float yaw)
        {
            var go = new GameObject("EscapeBoat");
            go.transform.SetParent(transform.parent != null ? transform.parent : transform, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            _boatRoot = go.transform;

            const string hull = "tint|plank|C9B088";
            const string hullDark = "tint|plank|8E7758";
            const string iron = "tint|metal|D6D0C6";

            var mb = new MeshBuilder();
            var id = Quaternion.identity;
            // 船底 / 两舷 / 船头船尾 / 座板
            mb.Box(hullDark, new Vector3(1.45f, 0.20f, 3.7f), new Vector3(0f, 0.20f, 0f), id, 0.5f);
            mb.Box(hull, new Vector3(0.14f, 0.62f, 3.7f), new Vector3(-0.76f, 0.46f, 0f), Quaternion.Euler(0f, 0f, 16f), 0.5f);
            mb.Box(hull, new Vector3(0.14f, 0.62f, 3.7f), new Vector3(0.76f, 0.46f, 0f), Quaternion.Euler(0f, 0f, -16f), 0.5f);
            mb.Box(hull, new Vector3(1.34f, 0.52f, 0.14f), new Vector3(0f, 0.46f, 1.78f), id, 0.5f);
            mb.Box(hull, new Vector3(1.10f, 0.48f, 0.14f), new Vector3(0f, 0.43f, -1.78f), id, 0.5f);
            mb.Box(hull, new Vector3(1.46f, 0.09f, 0.44f), new Vector3(0f, 0.55f, 0.55f), id, 0.5f);
            mb.Box(hull, new Vector3(1.40f, 0.09f, 0.40f), new Vector3(0f, 0.52f, -0.55f), id, 0.5f);
            // 舷边金属条 + 灯杆 + 舷外机
            mb.Box(iron, new Vector3(0.08f, 0.08f, 3.5f), new Vector3(-0.83f, 0.78f, 0f), id, 0.6f);
            mb.Box(iron, new Vector3(0.08f, 0.08f, 3.5f), new Vector3(0.83f, 0.78f, 0f), id, 0.6f);
            mb.Box(iron, new Vector3(0.09f, 0.62f, 0.09f), new Vector3(0f, 0.96f, -0.55f), id, 0.6f);
            mb.Box(iron, new Vector3(0.34f, 0.46f, 0.28f), new Vector3(0f, 0.42f, -1.98f), id, 0.6f);

            var vis = new GameObject("Visual");
            vis.transform.SetParent(go.transform, false);
            mb.Commit(vis, false, MatLib.Get("plank"));

            // 信号灯：暖白偏蓝，让远处一眼能看见码头
            var lgo = new GameObject("SignalLight");
            lgo.transform.SetParent(go.transform, false);
            lgo.transform.localPosition = new Vector3(0f, 1.34f, -0.55f);
            var l = lgo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(0.55f, 0.82f, 1f);
            l.intensity = 2.8f;
            l.range = 18f;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.ForceVertex;

            // 灯头小方块（自发光材质）
            var lamp = new GameObject("Lamp");
            lamp.transform.SetParent(lgo.transform, false);
            var lmb = new MeshBuilder();
            lmb.Cylinder("solid|9FD8FF|0.9|0", 0.11f, 0.11f, 0.20f, 8, Vector3.zero, Quaternion.identity, 1f);
            lmb.Commit(lamp, false, null);
        }
    }
}
