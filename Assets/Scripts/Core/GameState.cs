using System;
using System.Collections.Generic;
using System.IO;
using NarrowEscape.AI;
using NarrowEscape.Items;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 存档（原 Godot 版 game_state.gd 的移植）。
    ///
    /// 单槽 JSON，写在 persistentDataPath/save_1.json。为什么是 JSON 不是二进制：
    ///   · 出问题时能直接打开看，不用写一堆解析器；
    ///   · 这份档是"人写的世界"（背包、容器、门、自己搭的墙），几十 KB，
    ///     序列化开销可以忽略。
    ///
    /// 存什么：玩家（位置/朝向/伤情/背包/装备/弹匣/体力）、容器（打过没、剩多少血、
    /// 里面还剩什么）、门（开/破/血量）、地上的物资、昼夜时间。
    /// 不存僵尸：读档时重刷一批，逻辑上就是"你又活过来一晚"。
    ///
    /// 容器与门的对应方式按**登记顺序/位置排序**，不按 FindObjectsOfType 的随机顺序：
    /// 世界布局由固定坐标 + 固定种子生成，顺序稳定，下标才靠得住。
    /// </summary>
    public static class GameState
    {
        public const int Version = 3;
        public const string FileName = "save_1.json";

        [Serializable]
        public class StackSave
        {
            public string id;
            public int count;
        }

        [Serializable]
        public class PlayerSave
        {
            public float px, py, pz;
            public float yaw;
            public float stamina;
            public int hotbarIndex;
            public string[] hotbar;
            public StackSave[] inventory;
            public string[] equip;
            public string[] magIds;
            public int[] magCounts;

            public float hp, blood, pain, infection, hunger, thirst;
            public float[] partHp, partBleed;
            public bool[] partBandaged, partFracture;
            public string[] partBandageItem;
            public float[] skillXp;
            public int playerClass;
        }

        [Serializable]
        public class ContainerSave
        {
            public float hp;
            public bool opened;
            public StackSave[] items;
        }

        [Serializable]
        public class DoorSave
        {
            public bool open;
            public bool broken;
            public float hp;
        }

        [Serializable]
        public class PickupSave
        {
            public string id;
            public int count;
            public float px, py, pz;
        }

        [Serializable]
        public class SaveData
        {
            public int version = Version;
            public string savedAt;
            public string clock;
            public int day = 1;
            public float timeOfDay = 0.34f;
            public float minutesPerDay = 16f;
            // v3：目标阶段 / 击杀数（老存档缺省：阶段 1、击杀 0）
            public int goalStage = 1;
            public int kills;
            public PlayerSave player = new PlayerSave();
            public ContainerSave[] containers;
            public DoorSave[] doors;
            public PickupSave[] pickups;
        }

        public static string Path => System.IO.Path.Combine(Application.persistentDataPath, FileName);

        // =========================================================== 云存档
        // 平台规则：游戏自己维护的持久数据必须走 Builda.privateKV，不许自建
        // IndexedDB / localStorage。WebGL 构建里就只用云端；编辑器和桌面端
        // 没有宿主（SDK 返回 UNSUPPORTED），这时仍用本地文件方便调试。
        const string CloudKey = "save_main";
        static byte[] _cloudJson;
        static bool _cloudReady;

        public static bool CloudMode =>
#if UNITY_WEBGL && !UNITY_EDITOR
            true;
#else
            false;
#endif

        public static bool CloudReady => _cloudReady;

        /// <summary>启动时拉一次云端存档到内存，之后 Exists / Read / LoadInto 都是同步的。</summary>
        public static void FetchCloud(System.Action done = null)
        {
            if (!CloudMode)
            {
                _cloudReady = true;
                if (done != null) done();
                return;
            }

            Builda.BuildaSDK.KvGet(CloudKey, r =>
            {
                _cloudJson = Bytes(r);
                _cloudReady = true;
                Debug.Log("[save] 云端存档 " + (_cloudJson != null ? _cloudJson.Length + " 字节" : "不存在"));
                if (done != null) done();
            });
        }

        static byte[] Bytes(Builda.BuildaResult r)
        {
            if (r == null || !r.Ok || r.Data == null) return null;
            var s = r.Data as string;
            if (string.IsNullOrEmpty(s)) return null;
            try { return System.Convert.FromBase64String(s); }
            catch { return null; }
        }

        /// <summary>
        /// 主菜单场景 → 游戏场景的意图传递：主菜单点「继续游戏」置 true，
        /// Main 场景建好玩家后据此读档；新游戏置 false。静态字段跨场景保留。
        /// </summary>
        public static bool PendingLoad;

        public static bool Exists =>
            CloudMode ? (_cloudJson != null && _cloudJson.Length > 0) : File.Exists(Path);

        public static void Delete()
        {
            if (CloudMode)
            {
                _cloudJson = null;
                Builda.BuildaSDK.KvRemove(CloudKey);
                return;
            }
            if (File.Exists(Path)) File.Delete(Path);
        }

        // =========================================================== 写档
        public static bool Save(GameObject player, DayNight env)
        {
            if (player == null) return false;

            var health = player.GetComponent<PlayerHealth>();
            var pack = player.GetComponent<PlayerInventory>();
            var motor = player.GetComponent<PlayerMotor>();
            if (health != null && (health.IsDead || health.IsDowned)) return false;   // 死了/倒地不存

            var d = new SaveData
            {
                savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                clock = env != null ? env.ClockText() : "",
                day = env != null ? env.Day : 1,
                timeOfDay = env != null ? env.TimeOfDay : 0.34f,
                minutesPerDay = env != null ? env.MinutesPerDay : 16f,
            };

            // ---------------------------------------------------- 玩家
            var ps = d.player;
            var t = player.transform;
            ps.px = t.position.x; ps.py = t.position.y; ps.pz = t.position.z;
            ps.yaw = t.eulerAngles.y;
            ps.stamina = motor != null ? motor.Stamina : PlayerMotor.StaminaMax;
            ps.hotbarIndex = pack != null ? pack.HotbarIndex : 0;
            ps.playerClass = (int)Core.PlayerClass.Current;

            if (pack != null)
            {
                ps.hotbar = new string[PlayerInventory.HotbarSlots];
                for (int i = 0; i < PlayerInventory.HotbarSlots; i++) ps.hotbar[i] = pack.Bag.Hotbar[i];

                var inv = new List<StackSave>();
                foreach (var it in pack.Bag.Items)
                    if (it.Count > 0) inv.Add(new StackSave { id = it.Id, count = it.Count });
                ps.inventory = inv.ToArray();

                ps.equip = new string[4];
                for (int i = 0; i < 4; i++) ps.equip[i] = pack.EquipSlot[i];

                var ids = new List<string>();
                var cnt = new List<int>();
                foreach (var kv in pack.Mags) { ids.Add(kv.Key); cnt.Add(kv.Value); }
                ps.magIds = ids.ToArray();
                ps.magCounts = cnt.ToArray();
            }

            if (health != null)
            {
                ps.hp = health.Health; ps.blood = health.Blood; ps.pain = health.Pain;
                ps.infection = health.Infection; ps.hunger = health.Hunger; ps.thirst = health.Thirst;
                ps.partHp = health.CopyPartHp();
                ps.partBleed = health.CopyPartBleed();
                ps.partBandaged = health.CopyPartBandaged();
                ps.partFracture = health.CopyPartFracture();
                ps.partBandageItem = (string[])health.PartBandageItem.Clone();
            }

            // 技能：只存 xp，等级/加成读档时现算（改数值不用动存档格式）
            var skills = player.GetComponent<NarrowEscape.Player.Skills>();
            if (skills != null) ps.skillXp = skills.Export();

            // ---------------------------------------------------- 容器（按登记下标）
            var cs = new List<ContainerSave>();
            foreach (var c in WorldPopulator.All)
            {
                if (c == null) continue;
                var items = new List<StackSave>();
                foreach (var it in c.Contents)
                    if (it.Count > 0) items.Add(new StackSave { id = it.Id, count = it.Count });
                cs.Add(new ContainerSave { hp = c.HpLeft, opened = c.Opened, items = items.ToArray() });
            }
            d.containers = cs.ToArray();

            // ---------------------------------------------------- 门（按位置排序）
            var doors = UnityEngine.Object.FindObjectsOfType<Door>();
            Array.Sort(doors, (a, b) => ComparePos(a.transform.position, b.transform.position));
            var ds = new List<DoorSave>();
            foreach (var dr in doors)
                ds.Add(new DoorSave { open = dr.IsOpen, broken = dr.IsBroken, hp = dr.Hp });
            d.doors = ds.ToArray();

            // ---------------------------------------------------- 地上的物资
            var picks = UnityEngine.Object.FindObjectsOfType<LootPickup>();
            var pk = new List<PickupSave>();
            foreach (var p in picks)
            {
                var lp = p.GetComponent<LootPickup>();
                if (lp == null || lp.Count <= 0) continue;
                var pos = p.transform.position;
                pk.Add(new PickupSave { id = lp.ItemId, count = lp.Count, px = pos.x, py = pos.y, pz = pos.z });
            }
            d.pickups = pk.ToArray();

            // ---------------------------------------------------- 生存目标进度
            if (Core.EscapeObjective.Instance != null)
            {
                d.goalStage = Core.EscapeObjective.Instance.Stage;
                d.kills = Core.EscapeObjective.Instance.Kills;
            }

            try
            {
                string json = JsonUtility.ToJson(d, true);

                if (CloudMode)
                {
                    _cloudJson = System.Text.Encoding.UTF8.GetBytes(json);
                    Builda.BuildaSDK.KvSet(CloudKey, _cloudJson);
                    Debug.Log($"[save] 已上传云端 · {d.clock} · {_cloudJson.Length} 字节");
                    return true;
                }

                File.WriteAllText(Path, json);
                Debug.Log($"[save] 已存档 · {d.clock} · 容器 {d.containers.Length} · 门 {d.doors.Length} · 掉落 {d.pickups.Length}");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[save] 写档失败: " + e.Message);
                return false;
            }
        }

        static int ComparePos(Vector3 a, Vector3 b)
        {
            if (!Mathf.Approximately(a.x, b.x)) return a.x < b.x ? -1 : 1;
            if (!Mathf.Approximately(a.z, b.z)) return a.z < b.z ? -1 : 1;
            return a.y < b.y ? -1 : 1;
        }

        // =========================================================== 读档
        public static SaveData Read()
        {
            if (!Exists) return null;
            try
            {
                var json = CloudMode ? System.Text.Encoding.UTF8.GetString(_cloudJson) : File.ReadAllText(Path);
                var d = JsonUtility.FromJson<SaveData>(json);
                if (d == null) return null;
                if (d.version > Version)
                    Debug.LogWarning($"[save] 存档版本 {d.version} 比当前 {Version} 新，可能读不全");
                return d;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[save] 存档解析失败: " + e.Message);
                return null;
            }
        }

        /// <summary>主菜单"继续游戏"用：只读不建场景。</summary>
        public static SaveData Peek() => Read();

        public static bool LoadInto(GameObject player, DayNight env, out string summary)
        {
            summary = "";
            var d = Read();
            if (d == null || player == null) return false;

            // 读档前清场：上一个存档里的僵尸不该跟着过来
            foreach (var z in UnityEngine.Object.FindObjectsOfType<Zombie>())
                if (z != null) UnityEngine.Object.Destroy(z.gameObject);
            Horde.Alive.Clear();

            var ps = d.player;
            var t = player.transform;
            t.position = new Vector3(ps.px, ps.py, ps.pz);
            t.rotation = Quaternion.Euler(0f, ps.yaw, 0f);

            // 职业（加成实时读 Current，补回存档里的职业即可）
            Core.PlayerClass.SetCurrent(ps.playerClass);

            var motor = player.GetComponent<PlayerMotor>();
            if (motor != null) motor.Stamina = ps.stamina;

            // ---------------------------------------------------- 背包 / 装备 / 弹匣
            var pack = player.GetComponent<PlayerInventory>();
            if (pack != null)
            {
                pack.Bag.Items.Clear();
                if (ps.inventory != null)
                    foreach (var s in ps.inventory)
                        if (!string.IsNullOrEmpty(s.id) && s.count > 0) pack.Bag.Add(s.id, s.count);

                for (int i = 0; i < PlayerInventory.HotbarSlots; i++)
                    pack.Bag.HotbarSet(i, ps.hotbar != null && i < ps.hotbar.Length ? ps.hotbar[i] : "");
                pack.HotbarIndex = Mathf.Clamp(ps.hotbarIndex, 0, PlayerInventory.HotbarSlots - 1);

                for (int i = 0; i < 4; i++)
                    pack.EquipSlot[i] = ps.equip != null && i < ps.equip.Length ? ps.equip[i] : null;

                pack.Mags.Clear();
                if (ps.magIds != null && ps.magCounts != null)
                    for (int i = 0; i < Mathf.Min(ps.magIds.Length, ps.magCounts.Length); i++)
                        pack.Mags[ps.magIds[i]] = ps.magCounts[i];

                // 顺序很讲究：装备先还原再 ApplyEquipment，负重上限与部位减免才跟存档一致
                pack.ApplyEquipment();
            }

            // ---------------------------------------------------- 伤情
            var health = player.GetComponent<PlayerHealth>();
            if (health != null)
                health.Restore(ps.hp, ps.blood, ps.pain, ps.infection, ps.hunger, ps.thirst,
                               ps.partHp, ps.partBleed, ps.partBandaged, ps.partBandageItem, ps.partFracture);

            var skillsLoad = player.GetComponent<NarrowEscape.Player.Skills>();
            if (skillsLoad != null) skillsLoad.Restore(ps.skillXp);

            // ---------------------------------------------------- 容器
            if (d.containers != null)
            {
                int n = Mathf.Min(d.containers.Length, WorldPopulator.All.Count);
                for (int i = 0; i < n; i++)
                {
                    var cs = d.containers[i];
                    var list = new List<(string, int)>();
                    if (cs.items != null)
                        foreach (var s in cs.items) list.Add((s.id, s.count));
                    WorldPopulator.All[i].RestoreState(cs.hp, cs.opened, list);
                }
            }

            // ---------------------------------------------------- 门
            if (d.doors != null)
            {
                var doors = UnityEngine.Object.FindObjectsOfType<Door>();
                Array.Sort(doors, (a, b) => ComparePos(a.transform.position, b.transform.position));
                int n = Mathf.Min(d.doors.Length, doors.Length);
                for (int i = 0; i < n; i++)
                    doors[i].RestoreState(d.doors[i].open, d.doors[i].broken, d.doors[i].hp);
            }

            // ---------------------------------------------------- 地上的物资
            if (d.pickups != null)
            {
                foreach (var p in UnityEngine.Object.FindObjectsOfType<LootPickup>())
                    if (p != null) UnityEngine.Object.Destroy(p.gameObject);

                var holder = new GameObject("SavedLoot");
                foreach (var s in d.pickups)
                    LootPickup.Spawn(holder.transform, new Vector3(s.px, s.py, s.pz), s.id, s.count);
            }

            // ---------------------------------------------------- 时间
            if (env != null)
            {
                env.ApplyState(new DayNight.State
                {
                    Day = d.day,
                    TimeOfDay = d.timeOfDay,
                    MinutesPerDay = d.minutesPerDay,
                });
            }

            // 目标阶段与击杀数（老存档缺省：阶段 1 / 0 杀）
            Core.EscapeObjective.Instance?.Restore(d.goalStage, d.kills);

            summary = $"{d.clock} · 生命 {Mathf.CeilToInt(ps.hp)} · 血迹 {Mathf.CeilToInt(ps.blood)}";
            Debug.Log("[save] 已读档 · " + summary);
            return true;
        }
    }
}
