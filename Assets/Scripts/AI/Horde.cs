using System.Collections.Generic;
using NarrowEscape.Character;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape.AI
{
    /// <summary>
    /// 尸群管理（原 Godot 版 horde.gd 的移植）。
    ///
    /// 在玩家周围维持一定数量的僵尸，死了过一阵从视野外补进来：
    ///   · 只在玩家 22~52m 的环带上刷，避免"眼前凭空出现"
    ///   · 距离过远的回收，控制同屏数量保证帧率
    ///   · 提供 AlertNearby()，巨响（枪声/砸门）时整片尸群一起扑过来
    ///
    /// 数值按"一局里能喘口气"调过一轮：9 只 / 18 秒一补 / 开局 4 只。
    /// 清完一波之后有将近两分钟的空档，但长期待在一个地方还是会被慢慢围上来。
    /// </summary>
    public sealed class Horde : MonoBehaviour
    {
        public int MaxAlive = 9;
        public float MinSpawnDist = 22f;
        public float MaxSpawnDist = 52f;
        public float RespawnInterval = 18f;
        public float CullDist = 95f;
        public int InitialCount = 4;
        public int CorpseLingerSeconds = 45;

        /// <summary>血月夜袭是否进行中（HUD 时钟与其它系统读它）。</summary>
        public static bool BloodMoonActive { get; private set; }

        public static readonly List<Zombie> Alive = new List<Zombie>();

        Transform _target;
        float _t;
        int _warnedDay = -1;
        readonly List<Zombie> _owned = new List<Zombie>();
        readonly Dictionary<Zombie, float> _deathAt = new Dictionary<Zombie, float>();

        public void Bind(Transform player)
        {
            _target = player;
            PlayerRef.Transform = player;

            // 开局先在周围站几只，玩家一抬头就能看见
            for (int i = 0; i < InitialCount; i++) Spawn(false);
            Debug.Log($"[horde] 开局 {_owned.Count} 只");
        }

        static int CurrentDay => World.DayNight.Instance != null ? World.DayNight.Instance.Day : 1;

        /// <summary>按天递增的尸群上限：血月夜翻倍（封顶 40），平常封顶 22。</summary>
        public int CurrentMaxAlive()
        {
            int day = CurrentDay;
            float baseCap = MaxAlive + Mathf.Min((day - 1) * 1.15f, 13f);
            return Mathf.RoundToInt(BloodMoonActive ? Mathf.Min(baseCap * 2f, 40f) : Mathf.Min(baseCap, 22f));
        }

        /// <summary>补员间隔：天数越高越快；血月压到 28%，2.2 秒起步。</summary>
        public float CurrentRespawnInterval()
        {
            int day = CurrentDay;
            float baseInt = Mathf.Max(7f, RespawnInterval - (day - 1) * 0.8f);
            return BloodMoonActive ? Mathf.Max(2.2f, baseInt * 0.28f) : baseInt;
        }

        void Update()
        {
            if (_target == null) return;

            // ---------------------------------------------------- 血月 / 难度曲线
            var env = World.DayNight.Instance;
            int day = env != null ? env.Day : 1;
            float tod = env != null ? env.TimeOfDay : 0.5f;
            bool night = env != null && env.IsNight();
            bool blood = night && day % 3 == 0;

            // 血月当天黄昏先预警一次（17:00~19:30）
            if (env != null && day % 3 == 0 && tod >= 0.70f && tod < 0.82f && _warnedDay != day)
            {
                _warnedDay = day;
                UI.Hud.Toast($"今晚是血月（第 {day} 天）—— 加固门窗，备好弹药");
            }

            if (blood != BloodMoonActive)
            {
                BloodMoonActive = blood;
                if (blood)
                {
                    int wave = Mathf.Min(6 + day / 2, 12);
                    for (int i = 0; i < wave; i++) Spawn(true);
                    AlertNearby(_target.position, 90f);
                    UI.Hud.Toast("血月升起 —— 今晚它们不会停");
                }
                else
                {
                    UI.Hud.Toast("血月退去 —— 天亮了");
                }
            }

            _t += Time.deltaTime;
            Prune();

            if (_t >= CurrentRespawnInterval())
            {
                _t = 0f;
                int cap = CurrentMaxAlive();
                int burst = BloodMoonActive ? 2 : 1;
                for (int k = 0; k < burst && AliveRunning() < cap; k++) Spawn(true);
            }
        }

        int AliveRunning()
        {
            int n = 0;
            for (int i = 0; i < _owned.Count; i++)
                if (_owned[i] != null && !_owned[i].IsDead) n++;
            return n;
        }

        void Prune()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                var z = _owned[i];
                if (z == null) { _owned.RemoveAt(i); continue; }

                // 尸体不按距离回收：它是地标，留一阵再清
                if (z.IsDead)
                {
                    if (_deathAt.TryGetValue(z, out float at) && Time.time - at > CorpseLingerSeconds)
                    {
                        _owned.RemoveAt(i);
                        _deathAt.Remove(z);
                        Alive.Remove(z);
                        Destroy(z.gameObject);
                    }
                    continue;
                }

                if (Vector3.Distance(z.transform.position, _target.position) > CullDist)
                {
                    _owned.RemoveAt(i);
                    Destroy(z.gameObject);
                }
            }
        }

        // =========================================================== 生成
        /// <summary>在玩家周围环带上找一块能站人的地。</summary>
        public Zombie Spawn(bool avoidView)
        {
            if (_target == null) return null;
            Vector3 basePos = _target.position;

            Vector3 pos = Vector3.zero;
            bool ok = false;

            for (int attempt = 0; attempt < 14; attempt++)
            {
                float a = Random.value * Mathf.PI * 2f;
                float r = Random.Range(MinSpawnDist, MaxSpawnDist);
                var cand = basePos + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);

                float h = IslandTerrain.HeightAt(cand.x, cand.z);
                if (h < GameConfig.SeaLevel + 0.4f) continue;    // 别刷进海里
                cand.y = h + 0.15f;

                // 不站在墙里/箱子顶上
                if (Physics.CheckCapsule(cand + Vector3.up * 0.5f, cand + Vector3.up * 1.5f, 0.32f,
                                        ~0, QueryTriggerInteraction.Ignore))
                    continue;

                if (avoidView && InView(cand)) continue;

                pos = cand;
                ok = true;
                break;
            }

            if (!ok) return null;

            int day = CurrentDay;
            // 跑者比例随天数递增，血月再抬一截：前期多是蹒跚者，后期才真的逼你跑
            float runnerP = Mathf.Clamp(0.10f + (day - 1) * 0.022f + (BloodMoonActive ? 0.14f : 0f), 0.10f, 0.46f);
            float roll = Random.value;
            string arche = roll < runnerP ? "runner" : (roll < runnerP + 0.22f ? "shambler" : "walker");

            var z = CreateAt(pos, arche);
            z.SpeedMult = 1f + Mathf.Min((day - 1) * 0.015f + (BloodMoonActive ? 0.12f : 0f), 0.32f);
            z.DiedEvent += zz => _deathAt[zz] = Time.time;
            _owned.Add(z);
            return z;
        }

        static bool InView(Vector3 pos)
        {
            var cam = Camera.main;
            if (cam == null) return false;
            var vp = cam.WorldToViewportPoint(pos + Vector3.up);
            if (vp.z <= 0f) return false;
            if (vp.x < -0.1f || vp.x > 1.1f || vp.y < -0.1f || vp.y > 1.1f) return false;
            return Vector3.Distance(pos, cam.transform.position) < 55f;
        }

        /// <summary>造一只完整僵尸：控制器 + 状态机 + 程序化骨骼模型。</summary>
        public static Zombie CreateAt(Vector3 pos, string archetype)
        {
            var go = new GameObject("Zombie");
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, Random.value * 360f, 0f);

            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.78f;
            cc.radius = 0.30f;
            cc.center = new Vector3(0f, 0.89f, 0f);
            cc.slopeLimit = 50f;
            cc.stepOffset = 0.40f;
            cc.skinWidth = 0.03f;

            var z = go.AddComponent<Zombie>();
            z.Configure(archetype);

            var visual = new GameObject("Visual");
            visual.transform.SetParent(go.transform, false);
            z.BindVisual(visual.transform);

            Alive.Add(z);
            return z;
        }

        // =========================================================== 对外
        /// <summary>巨响（枪声/砸门）：范围内的僵尸一起朝声源去。</summary>
        public static void AlertNearby(Vector3 pos, float radius = 30f)
        {
            for (int i = 0; i < Alive.Count; i++)
            {
                var z = Alive[i];
                if (z == null || z.IsDead) continue;
                if (Vector3.Distance(z.transform.position, pos) > radius) continue;
                z.LastKnown = pos;
                z.HasLastKnown = true;
                z.Aggro = Mathf.Max(z.Aggro, 0.6f);
            }
        }

        public int AliveCount() => AliveRunning();

        /// <summary>尸体留一阵当地标，之后清掉（血月/读档时也能用一个调用全清）。</summary>
        public void ClearCorpses()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                var z = _owned[i];
                if (z == null) { _owned.RemoveAt(i); continue; }
                if (!z.IsDead) continue;
                _owned.RemoveAt(i);
                Alive.Remove(z);
                Destroy(z.gameObject);
            }
        }

        void OnDestroy()
        {
            // 场景切换/重开：别把静态列表留给下一个场景
            Alive.Clear();
            BloodMoonActive = false;
        }
    }
}
