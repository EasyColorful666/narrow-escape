using System.Collections.Generic;
using NarrowEscape.AI;
using NarrowEscape.Core;
using NarrowEscape.Items;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 可搜刮容器：箱子 / 油桶 / 铁桶 / 药箱（砸开）与柜子 / 抽屉 / 储物柜（拉开）。
    ///
    /// 两种交互是刻意的：
    ///   · 砸开的会掉血条，斧头砸三下、匕首敲半天 —— 制造噪音，招僵尸；
    ///   · 拉开的一按就开，但通常在家里，得先开门进去。
    /// 掉落按容器类型掷骰，掷一次就固定（关了再搜不会刷新）。
    /// </summary>
    public sealed class LootContainer : MonoBehaviour, ILootSource
    {
        public string Kind = "crate";
        public bool Breakable = true;
        public bool Opened;

        /// <summary>剩余耐久（存档用）。</summary>
        public float HpLeft => _hp;

        float _hp = 60f;
        float _maxHp = 60f;
        readonly List<(string Id, int Count)> _contents = new List<(string, int)>();
        bool _rolled;

        public string DisplayName => Kind switch
        {
            "crate" => "木箱",
            "barrel" => "油桶",
            "drum" => "铁桶",
            "medbox" => "药箱",
            "cabinet" => "柜子",
            "drawer" => "抽屉",
            "locker" => "储物柜",
            _ => "容器",
        };

        public string StatusText => Breakable ? $"{Mathf.CeilToInt(_hp)}" : (Opened ? "空" : "");

        // ---------------------------------------------------------- 掉落表
        static readonly Dictionary<string, (string Id, float Chance, int Min, int Max)[]> Tables =
            new Dictionary<string, (string, float, int, int)[]>
        {
            ["crate"] = new[] {
                ("plank", 1.0f, 1, 3), ("rag", 0.7f, 1, 2), ("nail", 0.65f, 1, 5),
                ("cloth", 0.28f, 1, 1), ("tape", 0.2f, 1, 1), ("gunpowder", 0.34f, 1, 2),
                ("ammo_9mm", 0.22f, 4, 12), ("pistol", 0.06f, 1, 1) },
            ["barrel"] = new[] {
                ("scrap", 1.0f, 2, 4), ("rag", 0.45f, 1, 2), ("wire", 0.3f, 1, 1),
                ("tape", 0.25f, 1, 1), ("gunpowder", 0.18f, 1, 2), ("shotgun", 0.04f, 1, 1) },
            ["drum"] = new[] {
                ("scrap", 1.0f, 1, 3), ("stone", 0.5f, 1, 2), ("nail", 0.45f, 1, 4),
                ("canned", 0.18f, 1, 1), ("ammo_556", 0.12f, 4, 10), ("gunpowder", 0.15f, 1, 1),
                ("m416", 0.05f, 1, 1) },
            ["medbox"] = new[] {
                ("bandage", 0.6f, 1, 2), ("gauze", 0.75f, 1, 3), ("rag", 0.5f, 1, 3),
                ("water", 0.3f, 1, 1), ("ammo_9mm", 0.12f, 3, 6) },
            ["cabinet"] = new[] {
                ("canned", 0.55f, 1, 2), ("water", 0.5f, 1, 2), ("rag", 0.55f, 1, 3),
                ("bandage", 0.3f, 1, 1), ("tape", 0.28f, 1, 1), ("ammo_9mm", 0.2f, 4, 10),
                ("ammo_556", 0.08f, 3, 8), ("gloves", 0.1f, 1, 1) },
            ["drawer"] = new[] {
                ("rag", 0.6f, 1, 2), ("nail", 0.55f, 2, 6), ("scrap", 0.4f, 1, 3),
                ("tape", 0.35f, 1, 1), ("bandage", 0.22f, 1, 1), ("pistol", 0.05f, 1, 1),
                ("ammo_9mm", 0.25f, 3, 8), ("helmet", 0.05f, 1, 1) },
            ["locker"] = new[] {
                ("scrap", 0.7f, 2, 4), ("wire", 0.45f, 1, 2), ("cloth", 0.35f, 1, 2),
                ("bandage", 0.3f, 1, 2), ("pistol", 0.07f, 1, 1), ("ammo_9mm", 0.3f, 6, 14),
                ("gunpowder", 0.2f, 1, 2), ("helmet", 0.1f, 1, 1), ("vest", 0.08f, 1, 1),
                ("pack_portable", 0.09f, 1, 1), ("pack_large", 0.05f, 1, 1) },
        };

        public static LootContainer Spawn(Transform parent, Vector3 pos, float yawRad, string kind, bool storage)
        {
            var go = new GameObject("Loot_" + kind);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yawRad * Mathf.Rad2Deg, 0f);

            var c = go.AddComponent<LootContainer>();
            c.Kind = kind;
            c.Breakable = !storage;
            c._maxHp = kind == "medbox" ? 40f : (kind == "drum" ? 90f : 70f);
            c._hp = c._maxHp;
            c.BuildMesh();
            return c;
        }

        void BuildMesh()
        {
            var mb = new MeshBuilder();
            switch (Kind)
            {
                case "barrel":
                    mb.Cylinder("tint|metal|8a6a3c", 0.31f, 0.31f, 0.92f, 14,
                                new Vector3(0f, 0.46f, 0f), Quaternion.identity, 1.2f);
                    break;
                case "drum":
                    mb.Cylinder("tint|metal|3f5a44", 0.34f, 0.34f, 0.96f, 14,
                                new Vector3(0f, 0.48f, 0f), Quaternion.identity, 1.2f);
                    break;
                case "medbox":
                    mb.Box("tint|metal|d8d2c4", new Vector3(0.62f, 0.42f, 0.4f),
                           new Vector3(0f, 0.21f, 0f), Quaternion.identity, 1.4f);
                    mb.Box("solid|b03028", new Vector3(0.3f, 0.06f, 0.02f),
                           new Vector3(0f, 0.26f, 0.21f), Quaternion.identity, 1.4f);
                    mb.Box("solid|b03028", new Vector3(0.06f, 0.18f, 0.02f),
                           new Vector3(0f, 0.26f, 0.21f), Quaternion.identity, 1.4f);
                    break;
                case "cabinet":
                case "drawer":
                case "locker":
                {
                    float h = Kind == "locker" ? 1.85f : 0.95f;
                    float w = Kind == "locker" ? 0.78f : 0.9f;
                    mb.Box("plank", new Vector3(w, h, 0.48f), new Vector3(0f, h * 0.5f, 0f),
                           Quaternion.identity, 1.0f);
                    // 门缝与把手：一眼能认出"这是能打开的"
                    mb.Box("solid|2a2620", new Vector3(w * 0.9f, 0.02f, 0.02f),
                           new Vector3(0f, h * 0.62f, 0.25f), Quaternion.identity, 1.0f);
                    mb.Box("metal", new Vector3(0.05f, 0.05f, 0.06f),
                           new Vector3(w * 0.32f, h * 0.55f, 0.26f), Quaternion.identity, 1.4f);
                    break;
                }
                default:    // crate
                    mb.Box("plank", new Vector3(0.95f, 0.85f, 0.95f),
                           new Vector3(0f, 0.43f, 0f), Quaternion.identity, 0.9f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        mb.Box("plank", new Vector3(0.06f, 0.87f, 0.06f),
                               new Vector3(s * 0.44f, 0.43f, 0.48f), Quaternion.identity, 0.9f);
                        mb.Box("plank", new Vector3(0.06f, 0.87f, 0.06f),
                               new Vector3(s * 0.44f, 0.43f, -0.48f), Quaternion.identity, 0.9f);
                    }
                    break;
            }

            var fallback = MatLib.Get("plank");
            mb.Commit(gameObject, false, fallback);

            // 碰撞：交互射线要能打到，所以给一个 BoxCollider（不参与角色推挤）
            var col = gameObject.AddComponent<BoxCollider>();
            if (Kind == "barrel" || Kind == "drum") { col.center = new Vector3(0f, 0.47f, 0f); col.size = new Vector3(0.68f, 0.95f, 0.68f); }
            else if (Kind == "locker") { col.center = new Vector3(0f, 0.93f, 0f); col.size = new Vector3(0.82f, 1.86f, 0.5f); }
            // 柜子/抽屉的模型只有 0.95m 高：碰撞盒不能沿用 1.85 的储物柜高度，
            // 否则头顶那截是空气墙，人走过去像撞上隐形柜（看着像"穿模/卡住"）
            else if (Kind == "cabinet" || Kind == "drawer") { col.center = new Vector3(0f, 0.475f, 0f); col.size = new Vector3(0.92f, 0.95f, 0.5f); }
            else if (Kind == "medbox") { col.center = new Vector3(0f, 0.22f, 0f); col.size = new Vector3(0.66f, 0.46f, 0.44f); }
            else { col.center = new Vector3(0f, 0.44f, 0f); col.size = new Vector3(0.98f, 0.88f, 0.98f); }
        }

        public void Hit(float dmg)
        {
            if (!Breakable || Opened) return;
            _hp -= dmg;
            Noise.Ping(transform.position, 14f, 0.9f);
            if (_hp <= 0f) BreakOpen();
            else
            {
                // 挨打抖一下：之前只有血条数字在变，手感像"没打中"
                _joltT = 0.14f;
                transform.localScale = new Vector3(1.04f, 0.94f, 1.04f);
            }
        }

        float _joltT;

        void Update()
        {
            if (_joltT <= 0f) return;
            _joltT -= Time.deltaTime;
            if (_joltT <= 0f) transform.localScale = Vector3.one;
        }

        /// <summary>
        /// 砸开：和原版 breakable.gd 的 _break_open 一致 —— 东西不是进背包，
        /// 而是**炸一地**（LootPickup 绕着箱子散开），玩家自己弯腰捡。
        /// 之前这里走的是 Open(null)：东西全留在容器里、又不给开窗口，
        /// 表现就是"砸开了屁都没有"。
        /// </summary>
        void BreakOpen()
        {
            if (Opened) return;
            Opened = true;
            RollContents();

            var parent = transform.parent;
            int n = _contents.Count;
            for (int i = 0; i < n; i++)
            {
                var it = _contents[i];
                float ang = Mathf.PI * 2f * i / Mathf.Max(n, 1) + Random.value * 0.5f;
                Vector3 off = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * Random.Range(0.35f, 0.7f);
                Vector3 p = transform.position + off;
                p.y = IslandTerrain.HeightAt(p.x, p.z) + 0.12f;
                LootPickup.Spawn(parent, p, it.Id, it.Count);
            }
            _contents.Clear();
            _joltT = 0f;

            // 箱子塌下去 + 压暗，一眼能看出"这个已经砸过了"
            transform.localScale = new Vector3(1f, 0.62f, 1f);
            var r = GetComponent<MeshRenderer>();
            if (r != null)
            {
                var mats = r.sharedMaterials;
                foreach (var m in mats) if (m != null) m.SetColor("_Color", new Color(0.5f, 0.46f, 0.42f));
            }
            Sfx.Play("hit_small", -4f, 0.12f);
        }

        public void Open(PlayerInventory pack)
        {
            if (Opened) return;
            Opened = true;
            RollContents();

            if (pack != null)
            {
                foreach (var it in _contents)
                {
                    int left = pack.Bag.Add(it.Id, it.Count);
                    if (left > 0)
                        Debug.Log($"[loot] 背包满了，{ItemDb.NameOf(it.Id)}×{left} 留在{DisplayName}里");
                }
            }

            // 搜完给个视觉反馈：箱子塌下去一点、柜门变暗
            transform.localScale = new Vector3(1f, 0.86f, 1f);
            var r = GetComponent<MeshRenderer>();
            if (r != null)
            {
                var mats = r.sharedMaterials;
                foreach (var m in mats) if (m != null) m.SetColor("_Color", new Color(0.55f, 0.52f, 0.48f));
            }
        }

        void RollContents()
        {
            if (_rolled) return;
            _rolled = true;
            _contents.Clear();
            if (!Tables.TryGetValue(Kind, out var table)) return;

            foreach (var t in table)
                if (Random.value < t.Chance)
                    _contents.Add((t.Id, Random.Range(t.Min, t.Max + 1)));

            // 一件都没出时兜底给点碎料，避免"敲半天什么都没有"
            if (_contents.Count == 0) _contents.Add(("rag", 1));
        }

        public IReadOnlyList<(string Id, int Count)> Contents
        {
            get { RollContents(); return _contents; }
        }

        // ---------------------------------------------------------- ILootSource
        public IReadOnlyList<(string Id, int Count)> LootItems => Contents;

        /// <summary>还能搜刮什么状态：砸开的没开就不能翻；拉开的一按就开。</summary>
        public bool CanLoot => !Opened || _contents.Count > 0;

        public int Remaining
        {
            get
            {
                RollContents();
                int n = 0;
                for (int i = 0; i < _contents.Count; i++) n += _contents[i].Count;
                return n;
            }
        }

        /// <summary>取走第 index 项的 count 件（<=0 = 整叠）。返回实际取走的。</summary>
        public (string Id, int Count) Take(int index, int count)
        {
            if (index < 0 || index >= _contents.Count) return (null, 0);
            var it = _contents[index];
            int n = count <= 0 ? it.Count : Mathf.Clamp(count, 1, it.Count);
            if (n >= it.Count) _contents.RemoveAt(index);
            else _contents[index] = (it.Id, it.Count - n);
            return (it.Id, n);
        }

        /// <summary>塞回容器。柜子没有容量上限，全部收下。</summary>
        public int Put(string id, int count)
        {
            if (string.IsNullOrEmpty(id) || count <= 0) return 0;
            for (int i = 0; i < _contents.Count; i++)
            {
                if (_contents[i].Id != id) continue;
                _contents[i] = (id, _contents[i].Count + count);
                return 0;
            }
            _contents.Add((id, count));
            return 0;
        }

        /// <summary>存档：只还原"开没过、剩多少血、里面还剩什么"。位置由锚点下标决定。</summary>
        public void RestoreState(float hp, bool opened, List<(string Id, int Count)> leftover)
        {
            _hp = Mathf.Max(hp, 0f);
            Opened = opened;
            _rolled = true;
            _contents.Clear();
            if (leftover != null) _contents.AddRange(leftover);

            if (opened)
            {
                transform.localScale = new Vector3(1f, 0.86f, 1f);
                var r = GetComponent<MeshRenderer>();
                if (r != null)
                    foreach (var m in r.sharedMaterials)
                        if (m != null) m.SetColor("_Color", new Color(0.55f, 0.52f, 0.48f));
            }
        }
    }
}
