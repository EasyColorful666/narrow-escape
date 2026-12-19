using NarrowEscape.AI;
using NarrowEscape.Character;
using NarrowEscape.Core;
using NarrowEscape.Fx;
using NarrowEscape.Items;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 战斗与交互（原 Godot 版 player.gd 里的攻击/开火/换弹/搜刮入口）。
    ///
    /// 近战是"扇形判定 + 一次挥击只结算一次"，枪是"从相机射线出发 + 弹道散布"——
    /// 两种手感差别很大，但共用同一套能耗与武器数据（ItemDb.WeaponDef）。
    /// 挥击同时驱动骨骼动画的对应风格（拳/匕/斧/锤/持枪），命中时刻由动画的
    /// hit_time 决定，所以"打中的那一下"和看到的动作是对齐的。
    /// </summary>
    [RequireComponent(typeof(PlayerMotor))]
    public sealed class PlayerCombat : MonoBehaviour
    {
        public const float Reach = 3.2f;         // 交互射线长度
        const float MeleeHitRadius = 1.35f;

        public PlayerInventory Pack;
        public PlayerHealth Health;
        public Camera Cam;
        public HumanoidRig Rig;
        public PlayerMotor Motor;
        public PlayerWeapons Weapons;
        public UI.LootWindow Loot;
        public UI.HealthWindow Injuries;

        /// <summary>驾驶中（null = 步行）。载具的物理/输入在 Vehicle 里，这里只管上下车与相机。</summary>
        public World.Vehicle Driving { get; private set; }
        public ThirdPersonCamera FollowCam;
        public UI.VehicleHud VehHud;
        /// <summary>建造模式（B 开关）；开着时武器/快捷栏/瞄准全部让位。</summary>
        public World.BuildSystem Build;
        CharacterController _cc;

        /// <summary>技能加成（近战伤害 / 枪械散布 / 动静传播），原版 skills.gd。</summary>
        public NarrowEscape.Player.Skills Skills;

        public float AimBlend { get; private set; }      // 0 腰射 / 1 开镜
        public bool IsAiming { get; private set; }
        public string Prompt { get; private set; }       // HUD 上的交互提示

        // ---- 触屏输入（由 UI.TouchUi 写入，这里消费一次后清掉）----
        [System.NonSerialized] public bool TouchAttackHeld;
        [System.NonSerialized] public bool TouchAttackPressed;
        [System.NonSerialized] public bool TouchInteractPressed;
        [System.NonSerialized] public bool TouchReloadPressed;

        // ---- 开镜状态（原 Godot 版 player.gd 的 aiming/aim_amount/_aim_forced_fp）----
        bool _touchAim;                 // 触屏没有"按住"，按钮切换
        bool _aimForcedFp;              // 这次第一人称是为了开镜强切的
        bool _aimWasFp;                 // 开镜之前本来就是第一人称

        float _meleeCd;
        float _meleeHitAt;
        bool _meleeSwung;
        float _reloadT;
        string _reloadingGun;
        Door _aimDoor;
        Zombie _aimZombie;
        LootContainer _aimBox;
        LootPickup _aimPickup;
        World.Vehicle _aimCar;
        float _lastShotAt;
        float _defaultFov = 62f;

        void Awake()
        {
            if (Pack == null) Pack = GetComponent<PlayerInventory>();
            if (Health == null) Health = GetComponent<PlayerHealth>();
            if (Motor == null) Motor = GetComponent<PlayerMotor>();
            if (Cam == null) Cam = Camera.main;
            if (Cam != null) _defaultFov = Cam.fieldOfView;
            _cc = GetComponent<CharacterController>();
            PlayerRef.Transform = transform;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            _meleeCd = Mathf.Max(_meleeCd - dt, 0f);
            TickFaceLock(dt);   // 放在 UI 检查前面，否则面板一开朝向锁就永远不放

            // 驾驶中：走路/武器/交互逻辑全部让开，只保留上下车与按键
            if (Driving != null)
            {
                if (Health != null && Health.IsDead) ExitVehicle();
                else DriveTick();
                return;
            }

            // 倒地待救援：和打开面板一样停手，只留相机视角
            if (Health != null && Health.IsDowned)
            {
                CancelAim(true);
                AimBlend = Mathf.MoveTowards(AimBlend, 0f, dt / 0.13f);
                UpdateFov(dt);
                Prompt = null;
                return;
            }

            // 界面打开时别让点击穿到游戏里（背包里点格子顺手开枪是最烦的 bug）
            if (UI.UiFocus.Blocking)
            {
                CancelAim(true);
                AimBlend = Mathf.MoveTowards(AimBlend, 0f, dt / 0.13f);
                UpdateFov(dt);
                Prompt = null;
                return;
            }

            HandleSelection();
            HandleReload(dt);
            HandleAim(dt);
            HandleAttack();
            HandleInteract();
            HandlePanels();
            UpdateTrail(dt);
            HandleAimPrompt();
            UpdateFov(dt);

            // 触屏的"按一下"标志只活一帧
            TouchAttackPressed = false;
            TouchInteractPressed = false;
            TouchReloadPressed = false;
        }

        // ---------------------------------------------------------- 挥击残影
        MeleeTrail _trail;
        float _trailT;

        void StartTrail(ItemDef def)
        {
            if (def == null || Weapons == null) return;
            // 只有"抡起来"的重武器才拉拖尾；匕首捅刺开了反而糊
            bool heavy = def.Id == "axe" || def.Id == "hammer";
            if (!heavy) return;

            if (_trail == null)
            {
                var go = new GameObject("MeleeTrail");
                go.transform.SetParent(transform, false);
                _trail = go.AddComponent<MeleeTrail>();
            }
            _trail.Begin(new Color(0.96f, 0.94f, 0.86f, 1f));
            _trailT = 0.30f;
        }

        void UpdateTrail(float dt)
        {
            if (_trailT <= 0f) return;
            _trailT -= dt;
            var def = Pack != null ? Pack.CurrentWeapon : null;
            Transform node = def != null && Weapons != null ? Weapons.NodeOf(def.Id) : null;
            if (node != null && _trail != null)
                _trail.Push(node.position + node.forward * 0.42f);
            if (_trailT <= 0f && _trail != null) _trail.End();
        }

        // ---------------------------------------------------------- 面板快捷键
        void HandlePanels()
        {
            if (Input.GetKeyDown(KeyCode.H) && Injuries != null) Injuries.Toggle();
        }

        // ---------------------------------------------------------- 快捷栏
        void HandleSelection()
        {
            if (Build != null && Build.Active) return;
            for (int i = 0; i < PlayerInventory.HotbarSlots; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) Pack.SelectSlot(i);

            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.1f) Pack.CycleSlot(wheel > 0 ? 1 : -1);

            var def = Pack.CurrentWeapon;
            if (Rig != null)
                Rig.SetStyle(def != null ? def.Weapon.Style : 0);
        }

        // ---------------------------------------------------------- 瞄准
        bool CanAim()
        {
            var def = Pack != null ? Pack.CurrentWeapon : null;
            return (Build == null || !Build.Active)
                   && def != null && def.Weapon.Gun
                   && (Health == null || !Health.IsDead)
                   && Driving == null;
        }

        /// <summary>触屏「开镜」键：按一下举镜、再按一下放下。</summary>
        public void ToggleTouchAim()
        {
            if (!_touchAim && !CanAim()) return;
            _touchAim = !_touchAim;
        }

        public bool TouchAimOn => _touchAim;
        public bool AimForcedFirstPerson => _aimForcedFp;

        /// <summary>收镜并还原为开镜前的人称（面板打开 / 死亡 / 下车 / 换刀都走这里）。</summary>
        public void CancelAim(bool restoreView)
        {
            _touchAim = false;
            if (!IsAiming && !_aimForcedFp) return;
            IsAiming = false;
            if (restoreView && _aimForcedFp)
            {
                _aimForcedFp = false;
                if (!_aimWasFp && Motor != null) Motor.SetFirstPerson(false, false);
            }
            else if (restoreView)
            {
                _aimForcedFp = false;
            }
        }

        void HandleAim(float dt)
        {
            bool want = CanAim() && (Input.GetMouseButton(1) || _touchAim);
            if (!want) _touchAim = false;

            if (want && !IsAiming)
            {
                // 开镜必须第一人称：越肩视角下枪在屏幕外侧，照门/镜筒根本没有意义
                var tpc = FollowCam;
                if (tpc == null && Motor != null && Motor.CameraPivot != null)
                    tpc = Motor.CameraPivot.GetComponent<ThirdPersonCamera>();
                if (tpc != null && !tpc.FirstPerson && Motor != null)
                {
                    _aimWasFp = false;
                    _aimForcedFp = true;
                    Motor.SetFirstPerson(true, false);
                }
                else
                {
                    _aimForcedFp = false;
                }
            }
            else if (!want && IsAiming)
            {
                if (_aimForcedFp)
                {
                    _aimForcedFp = false;
                    if (!_aimWasFp && Motor != null) Motor.SetFirstPerson(false, false);
                }
            }

            IsAiming = want;
            AimBlend = Mathf.MoveTowards(AimBlend, IsAiming ? 1f : 0f, dt / 0.13f);
        }

        void UpdateFov(float dt)
        {
            if (Cam == null) return;
            var def = Pack.CurrentWeapon;
            float zoom = def != null && def.Weapon.Gun ? def.Weapon.AdsZoom : 1f;
            // 基准跟着设置里的 FOV 走（越肩比第一人称窄 4°，与原版一致）
            float baseFov = NarrowEscape.Core.GameSettings.Fov;
            if (FollowCam != null && !FollowCam.FirstPerson)
                baseFov = Mathf.Clamp(baseFov - 4f, 58f, 94f);
            float ease = AimBlend * AimBlend * (3f - 2f * AimBlend);
            float want = Mathf.Lerp(baseFov, baseFov * zoom, ease);
            Cam.fieldOfView = Mathf.Lerp(Cam.fieldOfView, want, 1f - Mathf.Exp(-14f * dt));
        }

        // ---------------------------------------------------------- 攻击
        void HandleAttack()
        {
            if (Build != null && Build.Active) return;
            if (Health != null && Health.IsDead) return;
            var def = Pack.CurrentWeapon;

            if (def != null && def.Weapon.Gun)
            {
                bool fire = Input.GetMouseButton(0) || TouchAttackHeld;
                if (fire && (def.Weapon.Auto || Time.time - _lastShotAt > 0.12f))
                    TryShoot(def);
                return;
            }

            if (Input.GetMouseButtonDown(0) || TouchAttackPressed) TryMelee(def);
        }

        void TryMelee(ItemDef def)
        {
            if (_meleeCd > 0f) return;
            float stam = def != null ? def.Weapon.Stamina : 3f;
            // 以前是 "体力不够这一刀就整个吞掉点击"：连砍几下体力见底后，
            // 再点左键毫无反应，看着就像"箱子砍到一半砍不动了"。
            // 现在只在彻底力竭时拦，且一直挥到 0 为止。
            if (Motor != null && Motor.Stamina <= 0f) return;

            float cd = def != null ? def.Weapon.Cooldown : 0.42f;
            _meleeCd = cd;
            _meleeSwung = false;
            if (Motor != null && def != null) Motor.Stamina = Mathf.Max(0f, Motor.Stamina - stam);

            if (Rig != null)
            {
                Rig.SetStyle(def != null ? def.Weapon.Style : 0);
                Rig.StartMelee();
                _meleeHitAt = Time.time + Rig.HitTime;
            }
            else
            {
                _meleeHitAt = Time.time + 0.1f;
            }
            _pendingMelee = def;
            LockFace(0.45f);
            Sfx.Play("melee_swing", -6f, 0.08f);
            StartTrail(def);
        }

        ItemDef _pendingMelee;

        // 攻击时把模型拧到准星方向：判定本来就按相机算，模型不跟就会
        // "朝侧面挥、伤害却打正前方"（匕首/斧头看着最明显）
        float _faceLockT;

        void LockFace(float seconds)
        {
            _faceLockT = seconds;
            if (Motor == null || Cam == null) return;
            Vector3 f = Cam.transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 0.0001f) return;
            Motor.FaceLock = Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        void TickFaceLock(float dt)
        {
            if (_faceLockT <= 0f) return;
            _faceLockT -= dt;
            if (_faceLockT <= 0f && Motor != null) Motor.FaceLock = null;
        }

        void FixedUpdate()
        {
            if (_pendingMelee != null || _meleeHitAt > 0f)
            {
                if (!_meleeSwung && Time.time >= _meleeHitAt && _meleeHitAt > 0f)
                {
                    _meleeSwung = true;
                    _meleeHitAt = 0f;
                    ResolveMelee(_pendingMelee);
                    _pendingMelee = null;
                }
            }
        }

        void ResolveMelee(ItemDef def)
        {
            float dmg = def != null ? def.Weapon.Dmg : 12f;
            if (Health != null) dmg *= Health.MeleeMult();   // 手臂废掉后挥不动
            if (Skills != null) dmg *= Skills.MeleeMult();    // 近战等级：一刀更重
            float range = def != null ? def.Weapon.Range : 1.4f;
            float arc = def != null ? def.Weapon.Arc : 50f;
            float breakPow = def != null ? def.Weapon.BreakPower : 1f;
            float bleed = def != null ? def.Weapon.Bleed : 0f;

            Vector3 origin = transform.position + Vector3.up * 1.2f;
            Vector3 aim = Cam != null ? Cam.transform.forward : transform.forward;

            // 朝下砍：球心要跟着视线往下走，否则低头也只能打到腰以上的目标。
            // 但俯角限在 -60° 内，免得看脚下时球心扎进地里、只圈到地板。
            Vector3 dir3 = new Vector3(aim.x, Mathf.Clamp(aim.y, -0.86f, 0.45f), aim.z).normalized;

            // 水平扇形只在"人还站着"时才有意义；俯角由 dir3 自己带，
            // 夹角改用 3D 比较（见下面 toChest）。

            bool hitAny = false;
            var hits = Physics.OverlapSphere(origin + dir3 * 0.8f, range * 0.9f);
            foreach (var col in hits)
            {
                var z = col.GetComponentInParent<Zombie>();
                if (z != null && !z.IsDead)
                {
                    // 3D 方向比：压到平面上算时，"正下方"的水平角恒为 90°，
                    // 低头砍脚边的目标永远会被自己的扇形剔掉。这里对胸口取点，
                    // 再留 18° 余量兜住贴身的目标。
                    Vector3 toChest = z.transform.position + Vector3.up * 0.95f - origin;
                    if (toChest.sqrMagnitude > 0.0001f
                        && Vector3.Angle(dir3, toChest) > arc * 0.5f + 18f) continue;
                    bool head = false;   // 近战不按部位算，免得俯劈白送爆头
                    z.Hurt(dmg, head, false, bleed);
                    hitAny = true;
                    continue;
                }

                var door = col.GetComponentInParent<Door>();
                if (door != null && door.IsBlocking)
                {
                    door.Hit(dmg * breakPow);
                    Noise.Ping(door.CenterPoint, 12f, 0.8f);
                    hitAny = true;
                    continue;
                }

                var box = col.GetComponentInParent<LootContainer>();
                if (box != null && box.Breakable && !box.Opened)
                {
                    box.Hit(dmg * breakPow);
                    hitAny = true;
                }
            }

            Noise.Ping(transform.position,
                       (hitAny ? 8f : 5f) * (Skills != null ? Skills.NoiseMult() : 1f), 0.45f);
            Sfx.Play(hitAny ? "melee_hit" : "melee_swing", -4f, 0.06f);
            if (hitAny && Skills != null) Skills.AddXp("melee", 5f);
        }

        // ---------------------------------------------------------- 射击
        void TryShoot(ItemDef def)
        {
            if (Motor != null && Motor.Stamina < def.Weapon.Stamina) return;
            string gunId = def.Id;

            if (_reloadingGun == gunId) return;

            int rounds = Pack.RoundsOf(gunId, def);
            if (rounds <= 0)
            {
                Sfx.Play("dry_fire", -8f, 0.05f);
                _reloadT = 0.001f;
                _reloadingGun = gunId;
                return;
            }

            _lastShotAt = Time.time;
            Pack.SetRounds(gunId, rounds - 1);
            if (Motor != null) Motor.Stamina -= def.Weapon.Stamina;
            if (Rig != null) Rig.StartGunRecoil();
            LockFace(0.25f);

            Vector3 origin = Cam != null ? Cam.transform.position : transform.position + Vector3.up * 1.5f;
            Vector3 dir = Cam != null ? Cam.transform.forward : transform.forward;
            Vector3 muzzle = Weapons != null ? Weapons.MuzzlePoint(gunId) : origin + dir * 0.4f;

            Sfx.Gunshot(gunId, transform.position);
            GunFx.Muzzle(muzzle, dir, def.Weapon.Gun ? 1f : 0.7f);

            float spread = def.Weapon.Spread * Mathf.Lerp(1f, 0.45f, AimBlend)
                           * (Skills != null ? Skills.GunAimMult() : 1f);
            int pellets = Mathf.Max(def.Weapon.Pellets, 1);
            if (Skills != null) Skills.AddXp("gun", 1.2f);

            for (int i = 0; i < pellets; i++)
            {
                Vector3 d = Quaternion.Euler(
                    Random.Range(-spread, spread),
                    Random.Range(-spread, spread), 0f) * dir;

                if (!Physics.Raycast(origin, d, out var hit, def.Weapon.Range, ~0, QueryTriggerInteraction.Ignore))
                {
                    GunFx.Tracer(muzzle, origin + d * Mathf.Min(def.Weapon.Range, 60f));
                    continue;
                }

                GunFx.Tracer(muzzle, hit.point);

                var z = hit.collider.GetComponentInParent<Zombie>();
                if (z != null)
                {
                    float headY = z.transform.position.y + 1.55f;
                    bool head = Mathf.Abs(hit.point.y - headY) < 0.22f;
                    bool leg = hit.point.y < z.transform.position.y + 0.7f;
                    z.Hurt(def.Weapon.Dmg, head, leg);
                    GunFx.Impact(hit.point, hit.normal, new Color(0.62f, 0.10f, 0.08f), 0.12f);
                    if (Skills != null) Skills.AddXp("gun", 3.5f);
                }
                else
                {
                    var door = hit.collider.GetComponentInParent<Door>();
                    if (door != null) door.Hit(def.Weapon.Dmg * def.Weapon.BreakPower);
                    var box = hit.collider.GetComponentInParent<LootContainer>();
                    if (box != null && box.Breakable) box.Hit(def.Weapon.Dmg * def.Weapon.BreakPower);
                    GunFx.Impact(hit.point, hit.normal, new Color(0.86f, 0.80f, 0.66f), 0.09f);
                }
            }

            Noise.Ping(transform.position,
                       def.Weapon.Noise * (Skills != null ? Skills.NoiseMult() : 1f), 1.2f);
        }

        void HandleReload(float dt)
        {
            // 手动装填（R 键 / 触屏「装填」键）：空枪哑火也会自动开始装
            if (Input.GetKeyDown(KeyCode.R) || TouchReloadPressed) RequestReload();

            if (string.IsNullOrEmpty(_reloadingGun) || _reloadT <= 0f) return;
            var def = ItemDb.Get(_reloadingGun);
            if (def == null) { _reloadingGun = null; return; }

            // 第一次按键：进入装填计时
            if (_reloadT < def.Weapon.Reload)
            {
                _reloadT += dt;
                if (_reloadT < def.Weapon.Reload) return;
            }

            bool manual = Input.GetKeyDown(KeyCode.R) || TouchReloadPressed;
            var cur = Pack.CurrentWeapon;
            if (!manual && (cur == null || cur.Id != _reloadingGun))
            {
                _reloadingGun = null;
                _reloadT = 0f;
                return;
            }

            int loaded = Pack.Reload(_reloadingGun, def);
            _reloadingGun = null;
            _reloadT = 0f;
            if (loaded > 0)
            {
                Noise.Ping(transform.position, 4f, 0.3f);
                Sfx.Play("reload_in", -6f, 0.05f);
            }
        }

        public bool IsReloading => !string.IsNullOrEmpty(_reloadingGun);

        /// <summary>开始装填当前枪（手动 R / 触屏键）。已满或没枪/正在装填则忽略。</summary>
        public bool RequestReload()
        {
            if (Build != null && Build.Active) return false;
            var def = Pack != null ? Pack.CurrentWeapon : null;
            if (def == null || !def.Weapon.Gun) return false;
            if (_reloadingGun == def.Id) return false;
            int rounds = Pack.RoundsOf(def.Id, def);
            if (rounds >= def.Weapon.Mag) return false;
            if (Pack.Bag.CountOf(def.Weapon.Ammo) <= 0) return false;
            _reloadingGun = def.Id;
            _reloadT = 0.001f;
            return true;
        }

        public float ReloadProgress
        {
            get
            {
                if (string.IsNullOrEmpty(_reloadingGun)) return 0f;
                var def = ItemDb.Get(_reloadingGun);
                return def == null ? 0f : Mathf.Clamp01(_reloadT / Mathf.Max(def.Weapon.Reload, 0.01f));
            }
        }

        // ---------------------------------------------------------- 交互
        void HandleInteract()
        {
            _aimDoor = null;
            _aimZombie = null;
            _aimBox = null;
            _aimPickup = null;
            _aimCar = null;
            Prompt = null;

            // 地上的散装物资是 Trigger，射线默认打不到 —— 单独用球查询捞最近的一件
            float reachSq = Reach * Reach * 0.5f;
            float bestSq = float.MaxValue;
            var around = Physics.OverlapSphere(transform.position + Vector3.up * 0.9f, Reach * 0.7f,
                                               ~0, QueryTriggerInteraction.Collide);
            foreach (var col in around)
            {
                var p = col.GetComponentInParent<LootPickup>();
                if (p == null) continue;
                float d = (p.transform.position - transform.position).sqrMagnitude;
                if (d > reachSq || d >= bestSq) continue;
                bestSq = d;
                _aimPickup = p;
            }

            if (_aimPickup != null)
            {
                string nm = ItemDb.NameOf(_aimPickup.ItemId);
                Prompt = _aimPickup.Count > 1 ? $"[E] 捡起 {nm} ×{_aimPickup.Count}" : $"[E] 捡起 {nm}";
            }

            Vector3 origin = Cam != null ? Cam.transform.position : transform.position + Vector3.up * 1.5f;
            Vector3 dir = Cam != null ? Cam.transform.forward : transform.forward;

            if (Physics.Raycast(origin, dir, out var hit, Reach, ~0, QueryTriggerInteraction.Ignore))
            {
                var door = hit.collider.GetComponentInParent<Door>();
                if (door != null)
                {
                    _aimDoor = door;
                    Prompt = $"[E] {(door.IsOpen ? "关门" : "开门")} {door.DisplayName} {door.StatusText}";
                }

                var z = hit.collider.GetComponentInParent<Zombie>();
                if (z != null && z.CanLoot)
                {
                    _aimZombie = z;
                    Prompt = "[E] 搜刮尸体";
                }

                var box = hit.collider.GetComponentInParent<LootContainer>();
                if (box != null)
                {
                    _aimBox = box;
                    Prompt = box.Opened ? null : $"[E] {box.DisplayName}" + (box.Breakable ? $" {box.StatusText}" : "");
                }
            }

            // 车优先：站在车边按 E 是"上车"，不该去开隔壁那扇门（3.2m 内最近的一辆）
            World.Vehicle car = null;
            float carBest = 3.2f;
            foreach (var v in World.Vehicle.All)
            {
                if (v == null || v.Driver != null) continue;
                Vector3 to = v.transform.position - transform.position;
                to.y = 0f;
                float d = to.magnitude;
                if (d < carBest) { carBest = d; car = v; }
            }
            if (car != null)
            {
                _aimCar = car;
                Prompt = car.Locked ? $"[E] {car.DisplayName} 已上锁（按 L 解锁）"
                                    : $"[E] 上车 {car.DisplayName}";
            }

            if (Input.GetKeyDown(KeyCode.E) || TouchInteractPressed) Interact();
        }

        void HandleAimPrompt()
        {
            // 提示文本由 HUD 读 Prompt，这里只负责在无目标时清空
            if (Prompt == null && _aimBox == null && _aimDoor == null && _aimZombie == null) Prompt = null;
        }

        void Interact()
        {
            if (_aimCar != null) { EnterVehicle(_aimCar); return; }
            if (_aimPickup != null) { _aimPickup.Take(Pack.Bag); return; }
            if (_aimDoor != null) { _aimDoor.Toggle(); return; }

            // 尸体：开搜刮窗口（不再"一按全拿"，背包满了会丢一地）
            if (_aimZombie != null)
            {
                if (Loot != null) Loot.OpenFor(_aimZombie, Pack);
                else
                {
                    var lootList = _aimZombie.Loot();
                    foreach (var l in lootList) Pack.Bag.Add(l.Id, l.Count);
                    _aimZombie.MarkLooted();
                }
                return;
            }

            if (_aimBox == null) return;

            // 砸开的容器：没破就没得翻，得先动手（斧头三下，匕首敲很久）
            if (!_aimBox.Opened)
            {
                if (_aimBox.Breakable)
                {
                    UI.Hud.Toast(_aimBox.DisplayName + " 得砸开 —— 用斧头或石锤");
                    return;
                }
                _aimBox.Open(null);
            }
            if (Loot != null) Loot.OpenFor(_aimBox, Pack);
        }

        // ---------------------------------------------------------- 载具
        // 玩家本体不参与开车物理：位置每帧贴到车座上，相机从玩家位置往后拉。
        // 于是越肩弹簧臂、俯仰、灵敏度这些不用为载具重写一套（原版 player.gd 同思路）。
        void LateUpdate()
        {
            if (Driving != null)
                transform.position = Driving.SeatPoint;
        }

        void DriveTick()
        {
            if (UI.UiFocus.Blocking) { Prompt = null; return; }
            Prompt = null;

            // 视角锁在车尾后方：能瞄一眼，但自动回正到车头方向
            if (FollowCam != null && Driving != null)
            {
                Vector3 f = Driving.transform.forward;
                FollowCam.AutoFaceTarget = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            }

            if (Input.GetKeyDown(KeyCode.E)) ExitVehicle();
        }

        public void EnterVehicle(World.Vehicle v)
        {
            if (v == null || Driving != null) return;
            if (Health != null && Health.IsDead) return;
            if (UI.UiFocus.Blocking) return;

            if (v.Locked)
            {
                UI.Hud.Toast($"{v.DisplayName} 已上锁（按 L 解锁）");
                return;
            }
            if (!v.CanEnter)
            {
                UI.Hud.Toast($"{v.DisplayName} 没法开了");
                return;
            }
            if (!v.Enter(this)) return;

            Driving = v;
            if (_cc != null) _cc.enabled = false;          // 别让玩家胶囊跟车抢位置
            if (Motor != null)
            {
                Motor.enabled = false;
                if (Motor.Visual != null) Motor.Visual.gameObject.SetActive(false);
            }
            if (Weapons != null) Weapons.Hidden = true;    // 枪挂在玩家根节点下，藏 Visual 藏不住
            transform.position = v.SeatPoint;

            if (FollowCam != null)
            {
                float yaw = Mathf.Atan2(v.transform.forward.x, v.transform.forward.z) * Mathf.Rad2Deg;
                FollowCam.Target = transform;
                FollowCam.FirstPerson = false;
                FollowCam.Distance = 6.6f;
                FollowCam.Height = 2.45f;
                FollowCam.Shoulder = 0.32f;
                FollowCam.Ignore = v.transform;
                FollowCam.SetYaw(yaw);
                FollowCam.SetPitch(10f);
                FollowCam.AutoFace = true;
                FollowCam.AutoFaceTarget = yaw;
            }
            if (VehHud != null) VehHud.Bind(v);
            UI.Hud.Toast($"上车 · {v.DisplayName}   W/S 油门刹车 · A/D 转向 · I 引擎 · L 车锁 · E 下车");
        }

        public void ExitVehicle()
        {
            if (Driving == null) return;
            var v = Driving;
            Driving = null;
            v.Leave();

            // 落点：车门左侧 1.9m，往下找地面（别卡在半空/车底下）
            Vector3 p = v.ExitPoint;
            if (Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out var hit, 8f,
                                ~0, QueryTriggerInteraction.Ignore)
                && !hit.transform.IsChildOf(v.transform))
                p.y = hit.point.y + 0.08f;
            else
                p.y = IslandTerrain.HeightAt(p.x, p.z) + 0.1f;
            // 先挪位置再开 CharacterController，免得从车里挤出去时被碰撞弹飞
            transform.position = p;

            if (_cc != null) _cc.enabled = true;
            if (Motor != null)
            {
                Motor.enabled = true;
                Motor.FaceLock = null;
                if (Motor.Visual != null) Motor.Visual.gameObject.SetActive(true);
            }
            if (Weapons != null) Weapons.Hidden = false;

            if (FollowCam != null)
            {
                FollowCam.Target = Motor != null && Motor.Visual != null ? Motor.Visual : transform;
                FollowCam.Distance = 3.35f;
                FollowCam.Height = 1.52f;
                FollowCam.Shoulder = 0.52f;
                FollowCam.Ignore = null;
                FollowCam.AutoFace = false;
            }
            if (VehHud != null) VehHud.Clear();
            UI.Hud.Toast("下车 · " + v.DisplayName);
        }
    }
}
