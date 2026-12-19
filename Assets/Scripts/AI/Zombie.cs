using System.Collections.Generic;
using NarrowEscape.Character;
using NarrowEscape.Items;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape.AI
{
    /// <summary>
    /// 僵尸（原 Godot 版 zombie.gd 的移植）。
    ///
    /// 结构：状态机 + 感知 + 简单转向。没有用 NavMesh —— 世界是运行时生成的海岛，
    /// 烘焙 NavMesh 在 WebGL 上启动成本太高；这里的"避障"是朝目标走 + 前方射线偏转，
    /// 对街区/屋内这种短距离追逐够用，也避免了寻路网格和程序化建筑对不齐的问题。
    ///
    /// 视线判定：距离 → 视野角 → 射线（墙、门、建筑都会挡）。
    /// 门挡路时会砸门，砸破才进得来 —— 这是"守屋子"这套玩法的核心。
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class Zombie : MonoBehaviour, ILootSource
    {
        public enum State { Idle, Wander, Alert, Chase, Attack, Stagger, Dead }

        public struct Archetype
        {
            public float Hp, Walk, Chase, Turn, Dmg, Cadence;
        }

        public static readonly Dictionary<string, Archetype> Archetypes = new Dictionary<string, Archetype>
        {
            // 追速上限压在人跑速（5.2）之下：跑者是"逼你跑"的压力，不是追不上也逃不掉的绝望。
            // shambler/walker 仍慢于人的走速（2.4），只有跑者介于走跑之间。
            ["shambler"] = new Archetype { Hp = 90f, Walk = 0.85f, Chase = 1.50f, Turn = 2.6f, Dmg = 11f, Cadence = 0.9f },
            ["walker"] = new Archetype { Hp = 120f, Walk = 1.15f, Chase = 2.05f, Turn = 3.4f, Dmg = 15f, Cadence = 1.0f },
            ["runner"] = new Archetype { Hp = 100f, Walk = 1.85f, Chase = 4.30f, Turn = 5.2f, Dmg = 17f, Cadence = 1.5f },
        };

        public static readonly List<Zombie> All = new List<Zombie>();

        /// <summary>倒地时回调（波次管理用：尸体留一阵再清）。</summary>
        public event System.Action<Zombie> DiedEvent;
        /// <summary>联机钩子：任意僵尸受伤（含流血/车撞）时触发；NetManager 广播给队友。</summary>
        public static System.Action<Zombie, float, bool> AnyHurt;
        /// <summary>联机钩子：任意僵尸倒下时触发。</summary>
        public static System.Action<Zombie> AnyDied;

        const float Gravity = 16f;

        [Header("感官")]
        public string ArchetypeId = "walker";
        public float SightRange = 22f;
        public float FovDegrees = 130f;
        public float HearingRange = 18f;
        public float AttackRange = 1.55f;
        public float AttackCooldown = 1.15f;
        public bool Passive;
        /// <summary>随生存天数/血月抬升的移速倍率（由 Horde 生成时写入）。</summary>
        public float SpeedMult = 1f;

        [Header("状态")]
        public State S;
        public float Aggro;
        public float Hp;
        public float MaxHp;
        public bool IsDead;
        public bool Looted;
        public float Bleed;
        public bool Crippled;

        public Transform Target;
        public Vector3 LastKnown;
        public bool HasLastKnown;

        ZombieRig _rig;
        CharacterController _cc;
        Transform _visual;
        readonly List<(string Id, int Count)> _loot = new List<(string, int)>();
        bool _lootRolled;

        Archetype _cfg;
        float _stateT, _senseT, _attackCd, _staggerT, _deathT, _avoidT, _repathT;
        float _avoidSide = 1f, _desiredSpeed;
        float _verticalVel;
        Vector3 _wanderTarget;
        Vector3 _shove;            // 被车撞开的余速（m/s），按秒衰减
        static int _seed = 9187;

        void Awake()
        {
            gameObject.layer = World.Vehicle.ZombieLayer;
            _cfg = Archetypes.TryGetValue(ArchetypeId, out var c) ? c : Archetypes["walker"];
            MaxHp = _cfg.Hp;
            Hp = MaxHp;
            _avoidSide = Random.value > 0.5f ? 1f : -1f;
            _cc = GetComponent<CharacterController>();
            All.Add(this);
        }

        void OnDestroy() => All.Remove(this);

        /// <summary>
        /// 生成时改原型。必须走这里而不是直接写 ArchetypeId ——
        /// Awake 已经把默认原型算成 _cfg 了，直接改字段血量不会跟着变。
        /// </summary>
        public void Configure(string archetypeId)
        {
            ArchetypeId = archetypeId;
            _cfg = Archetypes.TryGetValue(archetypeId, out var c) ? c : Archetypes["walker"];
            MaxHp = _cfg.Hp;
            Hp = MaxHp;
            if (_rig != null)
            {
                _rig.CadenceSlow = _cfg.Cadence;
                _rig.CadenceFast = _cfg.Cadence * 1.9f;
            }
        }

        /// <summary>挂模型 + 骨骼（由生成方调用）。</summary>
        public void BindVisual(Transform visualRoot)
        {
            _visual = visualRoot;
            var rig = CharacterBuilder.Zombie(visualRoot, out var model);
            _rig = rig;
            if (_rig != null)
            {
                // 每只僵尸姿态略有差异，避免一群僵尸像克隆人
                _rig.ExtraSpine = new Vector3(Rand(0.22f, 0.40f), Rand(-0.06f, 0.06f), Rand(-0.12f, 0.12f));
                _rig.ExtraHead = new Vector3(Rand(0.05f, 0.25f), Rand(-0.18f, 0.18f), Rand(-0.22f, 0.22f));
                _rig.LegLiftScale = new[] { 1f, Rand(0.42f, 0.65f) };
                _rig.LegStrideScale = new[] { 1f, Rand(0.72f, 0.88f) };
                _rig.CadenceSlow = _cfg.Cadence * Rand(0.9f, 1.1f);
                _rig.CadenceFast = _rig.CadenceSlow * 1.9f;
                _rig.AttackHit = OnAttackHit;
            }
            float s = Rand(0.94f, 1.06f);
            visualRoot.localScale = new Vector3(s, Rand(0.96f, 1.04f), s);

            LastKnown = transform.position;
            EnterWander();
        }

        static float Rand(float a, float b) => a + Random.value * (b - a);

        void OnEnable() => Noise.Made += OnNoise;
        void OnDisable() => Noise.Made -= OnNoise;

        // =========================================================== 主循环
        void Update()
        {
            float dt = Time.deltaTime;

            if (IsDead)
            {
                _deathT += dt;
                // 倒地：绕脚踝前倾放平，2 秒后停住
                if (_deathT < 1.4f)
                {
                    float k = Mathf.Clamp01(_deathT / 0.75f);
                    k = k * k * (3f - 2f * k);
                    if (_visual != null)
                        _visual.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 84f, k), 0f, 0f);
                }
                return;
            }

            if (Bleed > 0f) Hurt(Bleed * dt, false);

            _stateT += dt;
            _attackCd = Mathf.Max(_attackCd - dt, 0f);
            _senseT += dt;

            if (!Passive && _senseT >= 0.25f)
            {
                _senseT = 0f;
                Sense();
            }

            Think(dt);
            Move(dt);
            Animate(dt);
        }

        // ---------------------------------------------------------- 感知
        void Sense()
        {
            var player = PlayerRef.Position;
            if (player == null) return;

            // Target 永远指向玩家实体（不再"看见才赋值"）：以前靠噪音或挨打
            // 进入追击的僵尸 Target 是 null，走到脸上也进不了 Attack 分支。
            Target = PlayerRef.Transform;

            float dist = Vector3.Distance(transform.position, player.Value);
            bool see = dist <= SightRange && CanSee(player.Value);

            if (see)
            {
                Aggro = Mathf.Min(Aggro + 0.35f, 1f);
                LastKnown = player.Value;
                HasLastKnown = true;
                Target = PlayerRef.Transform;
            }
            else
            {
                Aggro = Mathf.Max(Aggro - 0.05f, 0f);
            }
        }

        bool CanSee(Vector3 p)
        {
            Vector3 eye = transform.position + Vector3.up * 1.55f;
            Vector3 to = p + Vector3.up * 1.2f - eye;
            if (Vector3.Angle(transform.forward, new Vector3(to.x, 0f, to.z)) > FovDegrees * 0.5f)
                return false;
            return !Physics.Linecast(eye, p + Vector3.up * 1.2f, out var hit, ~0, QueryTriggerInteraction.Ignore)
                   || hit.transform == null
                   || hit.transform.IsChildOf(transform.root);
        }

        void OnNoise(Noise.Event e)
        {
            if (IsDead) return;
            float d = Vector3.Distance(transform.position, e.Pos);
            float hear = Mathf.Lerp(HearingRange, SightRange * 1.4f, Mathf.Clamp01(e.Loudness - 0.5f));
            if (e.Radius > 0f) hear = Mathf.Max(hear, e.Radius);
            if (d > hear) return;
            Aggro = Mathf.Min(Aggro + 0.25f * Mathf.Clamp01(e.Loudness), 1f);
            LastKnown = e.Pos;
            HasLastKnown = true;
            if (PlayerRef.Transform != null) Target = PlayerRef.Transform;
            if (S == State.Idle || S == State.Wander) EnterAlert(e.Pos);
        }

        // ---------------------------------------------------------- 状态机
        void EnterWander()
        {
            S = State.Wander;
            _stateT = 0f;
            PickWanderTarget();
        }

        void PickWanderTarget()
        {
            float a = Random.value * Mathf.PI * 2f;
            float r = Rand(4f, 16f);
            var p = transform.position + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            p.y = IslandTerrain.HeightAt(p.x, p.z);
            _wanderTarget = p;
        }

        void EnterAlert(Vector3 pos)
        {
            S = State.Alert;
            _stateT = 0f;
            LastKnown = pos;
            HasLastKnown = true;
        }

        void EnterChase()
        {
            if (S == State.Chase) return;
            S = State.Chase;
            _stateT = 0f;
        }

        void Think(float dt)
        {
            if (Passive) { IdlePatrol(dt); return; }

            float distToKnown = Vector3.Distance(transform.position, LastKnown);

            if (S == State.Attack)
            {
                if (Target == null || Vector3.Distance(transform.position, Target.position) > AttackRange * 1.25f)
                    EnterChase();
                _desiredSpeed = 0f;
                return;
            }

            if (Aggro >= 0.6f && HasLastKnown)
            {
                EnterChase();
            }

            switch (S)
            {
                case State.Idle:
                    _desiredSpeed = 0f;
                    if (_stateT > Rand(1.5f, 3.5f)) EnterWander();
                    break;

                case State.Wander:
                    _desiredSpeed = _cfg.Walk * SpeedMult;
                    _repathT -= dt;
                    if (_repathT <= 0f)
                    {
                        _repathT = Rand(2.5f, 5f);
                    }
                    if (Vector3.Distance(transform.position, _wanderTarget) < 1.2f || _stateT > 12f)
                    {
                        if (Random.value < 0.35f) { S = State.Idle; _stateT = 0f; }
                        else { EnterWander(); }
                    }
                    break;

                case State.Alert:
                    _desiredSpeed = 0f;
                    FaceTowards(LastKnown, 4f, dt);
                    if (_stateT > 1.4f)
                    {
                        if (Aggro >= 0.4f) EnterChase();
                        else EnterWander();
                    }
                    break;

                case State.Chase:
                    _desiredSpeed = _cfg.Chase * SpeedMult;
                    FaceTowards(LastKnown, _cfg.Turn, dt);
                    if (distToKnown < 0.9f && !CanSee(LastKnown)) Aggro = Mathf.Max(Aggro - 0.3f, 0f);
                    if (Target != null && Vector3.Distance(transform.position, Target.position) <= AttackRange
                        && _attackCd <= 0f)
                        EnterAttack();
                    if (Aggro <= 0.05f) EnterWander();
                    break;
            }
        }

        void IdlePatrol(float dt)
        {
            _desiredSpeed = 0f;
            _stateT += 0f;
        }

        void EnterAttack()
        {
            S = State.Attack;
            _stateT = 0f;
            _attackCd = AttackCooldown;
            _desiredSpeed = 0f;
            if (_rig != null) _rig.StartAttack();
        }

        void OnAttackHit()
        {
            if (IsDead) return;
            var tgt = Target != null ? Target : PlayerRef.Transform;
            if (tgt == null) return;

            // 判定按"玩家实体当前位置"算，并要求大致朝着玩家挥：
            // 这样玩家侧移躲开、或者僵尸还没转过来时，爪子不会隔空打到人。
            Vector3 to = tgt.position - transform.position;
            Vector3 flat = new Vector3(to.x, 0f, to.z);
            if (Mathf.Abs(to.y) > 2.0f) return;                       // 不在同一层（站箱子上/屋顶）
            if (flat.magnitude > AttackRange * 1.45f) return;
            if (flat.sqrMagnitude > 0.01f && Vector3.Angle(transform.forward, flat) > 75f) return;

            var h = tgt.GetComponentInParent<PlayerHealth>();
            if (h != null) h.TakeDamage(_cfg.Dmg, transform.position, true);
            Noise.Ping(transform.position, 6f, 0.5f);
        }

        // ---------------------------------------------------------- 移动
        void Move(float dt)
        {
            Vector3 dest = HasLastKnown ? LastKnown : _wanderTarget;
            Vector3 dir = dest - transform.position;
            dir.y = 0f;
            Vector3 wish = Vector3.zero;

            if (S != State.Attack && dir.sqrMagnitude > 0.04f && _desiredSpeed > 0.01f)
            {
                Vector3 d = dir.normalized;
                // 前方有墙就绕：左右各探一条，哪边空走哪边。
                // 以前是"计时到了就随机翻面"，在墙角/门框里会左右反复横跳，
                // 看着就是"寻路坏了、卡在门口不动"。
                Vector3 probe = transform.position + Vector3.up * 0.9f;
                if (Physics.SphereCast(probe, 0.34f, d, out var hit, 1.15f, ~0, QueryTriggerInteraction.Ignore)
                    && !hit.transform.IsChildOf(transform.root))
                {
                    Vector3 dl = Quaternion.Euler(0f, -48f, 0f) * d;
                    Vector3 dr = Quaternion.Euler(0f, 48f, 0f) * d;
                    bool bl = Physics.SphereCast(probe, 0.30f, dl, out _, 1.9f, ~0, QueryTriggerInteraction.Ignore);
                    bool br = Physics.SphereCast(probe, 0.30f, dr, out _, 1.9f, ~0, QueryTriggerInteraction.Ignore);
                    if (bl && !br) _avoidSide = 1f;
                    else if (br && !bl) _avoidSide = -1f;
                    else if (_avoidT <= 0f)
                    {
                        _avoidT = Rand(0.6f, 1.2f);
                        if (bl && br) _avoidSide = -_avoidSide;
                    }
                    d = Quaternion.Euler(0f, 52f * _avoidSide, 0f) * d;
                }
                else _avoidT = 0f;
                wish = d * _desiredSpeed;
            }

            if (S == State.Chase || S == State.Attack)
            {
                Vector3 face = Target != null ? Target.position
                             : (HasLastKnown ? LastKnown : transform.position + transform.forward);
                FaceTowards(face, _cfg.Turn, dt);
            }

            if (_cc.isGrounded)
            {
                if (_verticalVel < 0f) _verticalVel = -2f;
                float h = IslandTerrain.HeightAt(transform.position.x, transform.position.z);
                if (transform.position.y < h - 0.6f) transform.position = new Vector3(transform.position.x, h, transform.position.z);
            }
            else _verticalVel -= Gravity * dt;

            var motion = wish;
            motion.y = _verticalVel;
            // 被车撞飞的余速：独立于 AI 的 wish（不然一边追人一边被推，立刻就被拉回去了）
            if (_shove.sqrMagnitude > 0.0004f)
            {
                motion.x += _shove.x;
                motion.z += _shove.z;
                _shove = Vector3.MoveTowards(_shove, Vector3.zero, 18f * dt);
            }
            _cc.Move(motion * dt);

            if (transform.position.y < GameConfig.SeaLevel - 6f)
                transform.position = new Vector3(transform.position.x, IslandTerrain.HeightAt(transform.position.x, transform.position.z) + 0.2f, transform.position.z);
        }

        void FaceTowards(Vector3 p, float rate, float dt)
        {
            Vector3 d = p - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.0004f) return;
            var want = Quaternion.LookRotation(d.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, want, 1f - Mathf.Exp(-rate * dt));
        }

        void Animate(float dt)
        {
            if (_rig == null) return;
            _rig.Aggression = Mathf.Clamp01(Aggro);
            float speed = _desiredSpeed;
            Vector3 local = transform.InverseTransformDirection(
                S == State.Attack ? Vector3.zero : transform.forward * speed);
            _rig.Animate(dt, local, speed, _cc.isGrounded, 0f);
        }

        // ---------------------------------------------------------- 受伤
        /// <summary>被车撞飞/顶开：给一份水平初速（m/s），在 Move 里叠加并按 18 m/s² 衰减。</summary>
        public void Shove(Vector3 impulse)
        {
            if (IsDead) return;
            impulse.y = 0f;
            _shove = impulse;
            if (_rig != null) _rig.Stagger(1.0f);
        }

        public void Hurt(float dmg, bool headshot, bool legHit = false, float bleedDps = 0f)
        {
            if (IsDead) return;
            Hp -= headshot ? dmg * 2.6f : dmg;
            if (bleedDps > 0f) Bleed += bleedDps;
            if (legHit && !Crippled && Hp < MaxHp * 0.6f)
            {
                Crippled = true;
                if (_rig != null) _rig.LegStrideScale = new[] { 1f, 0.45f };
            }
            if (_rig != null) _rig.Stagger(headshot ? 1.2f : 0.7f);

            Aggro = 1f;
            HasLastKnown = true;
            if (PlayerRef.Transform != null) Target = PlayerRef.Transform;
            LastKnown = PlayerRef.Position ?? transform.position;

            if (Hp <= 0f) Die();
            else AnyHurt?.Invoke(this, dmg, headshot);
        }

        void Die()
        {
            IsDead = true;
            S = State.Dead;
            _deathT = 0f;
            // 只关 CharacterController（不再移动/阻挡），但尸体必须留一个能被
            // 交互射线打到的碰撞体 —— 以前把碰撞体一并关了，"[E] 搜刮尸体"
            // 永远不出现，表现就是"僵尸没有战利品系统"。
            if (_cc != null) _cc.enabled = false;
            bool hasOther = false;
            foreach (var c in GetComponents<Collider>())
                if (c != _cc && c.enabled) { hasOther = true; break; }
            if (!hasOther)
            {
                // 尸体朝前扑倒（约 84°），碰撞盒按"倒下的位置"铺开
                var box = gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.32f, 0.5f);
                box.size = new Vector3(0.9f, 0.62f, 1.7f);
            }
            Noise.Ping(transform.position, 10f, 0.8f);
            DiedEvent?.Invoke(this);
            AnyDied?.Invoke(this);
        }

        // ---------------------------------------------------------- 尸体
        public bool CanLoot => IsDead && !Looted;

        // ---------------------------------------------------------- ILootSource
        public IReadOnlyList<(string Id, int Count)> LootItems => Loot();

        public int Remaining
        {
            get
            {
                var l = Loot();
                int n = 0;
                for (int i = 0; i < l.Count; i++) n += l[i].Count;
                return n;
            }
        }

        public (string Id, int Count) Take(int index, int count)
        {
            var l = Loot();
            if (index < 0 || index >= l.Count) return (null, 0);
            var it = l[index];
            int n = count <= 0 ? it.Count : Mathf.Clamp(count, 1, it.Count);
            if (n >= it.Count) _loot.RemoveAt(index);
            else _loot[index] = (it.Id, it.Count - n);
            if (_loot.Count == 0) Looted = true;   // 掏空了就不再提示"搜刮尸体"
            return (it.Id, n);
        }

        public int Put(string id, int count)
        {
            if (string.IsNullOrEmpty(id) || count <= 0) return 0;
            var l = Loot();
            for (int i = 0; i < l.Count; i++)
            {
                if (l[i].Id != id) continue;
                _loot[i] = (id, l[i].Count + count);
                Looted = false;
                return 0;
            }
            _loot.Add((id, count));
            Looted = false;
            return 0;
        }

        public IReadOnlyList<(string Id, int Count)> Loot()
        {
            if (!_lootRolled)
            {
                _lootRolled = true;
                var table = new (string Id, float Chance, int Min, int Max)[]
                {
                    ("rag", 0.7f, 1, 3), ("bandage", 0.25f, 1, 1), ("ammo_9mm", 0.3f, 3, 9),
                    ("ammo_556", 0.12f, 3, 8), ("canned", 0.3f, 1, 1), ("tape", 0.2f, 1, 1),
                    ("gunpowder", 0.15f, 1, 2),
                };
                foreach (var r in table)
                    if (Random.value < r.Chance)
                        _loot.Add((r.Id, Random.Range(r.Min, r.Max + 1)));
                if (_loot.Count == 0) _loot.Add(("rag", 1));
            }
            return _loot;
        }

        public void MarkLooted() => Looted = true;

        public string DisplayName => ArchetypeId switch
        {
            "runner" => "奔逃者",
            "shambler" => "拖着腿的",
            _ => "游荡者",
        };

        public string StatusText =>
            IsDead ? "倒地" : (S == State.Attack ? "攻击" : (S == State.Chase ? "追击" : $"{Mathf.CeilToInt(Hp)} HP"));
    }

    /// <summary>玩家引用（世界只有一个玩家，避免每只僵尸每帧 Find）。</summary>
    public static class PlayerRef
    {
        public static Transform Transform;
        public static Vector3? Position => Transform != null ? Transform.position : (Vector3?)null;
    }
}
