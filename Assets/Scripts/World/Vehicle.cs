using System.Collections.Generic;
using NarrowEscape.AI;
using NarrowEscape.Core;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 可驾驶载具（原 Godot 版 scripts/vehicle/vehicle.gd 的移植）。
    ///
    /// 四轮射线弹簧悬挂 + 四轮驱动 + 强侧向抓地：刚度/阻尼/抓地全是明面数字，
    /// 不依赖 Unity 的 WheelCollider（它那套参数藏在组件里，调不动也测不出来）。
    ///   · 悬挂：每轮一条向下射线，F = k·压缩量 - c·压缩速度，作用在接地点
    ///   · 驱动：轮子沿"轮子朝向"推（前轮带转向角）→ 偏航是推出来的，不是扭出来的
    ///   · 抓地：每帧把接地点速度的横向分量按抓地力吃掉，纵向只留滚阻/滚阻刹车
    /// 坐标约定：车头朝 +Z（Unity 的 forward），原点在车厢中心高度。
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class Vehicle : MonoBehaviour
    {
        public string DisplayName = "民用轿车";
        public Color BodyColor = new Color(0.52f, 0.18f, 0.16f);
        public float MassKg = 1320f;
        public float MaxSpeed = 24f;        // m/s（≈86 km/h）
        public float EngineForce = 5600f;   // 每个驱动轮（N）
        public float ReverseMul = 0.45f;
        public float BrakeForce = 26f;
        public float SteerMax = 0.62f;      // 前轮最大转角（弧度）
        public float SteerRate = 4.4f;
        public float LateralGrip = 9.5f;
        public float RollResist = 0.95f;
        public float HpMax = 2000f;
        public float SuperSpringK = 26000f;
        public float SuperSpringC = 2400f;

        static readonly Vector3[] WheelAnchors =
        {
            new Vector3(-0.84f, -0.06f,  1.36f),   // 左前（+Z 是车头）
            new Vector3( 0.84f, -0.06f,  1.36f),   // 右前
            new Vector3(-0.84f, -0.06f, -1.40f),   // 左后
            new Vector3( 0.84f, -0.06f, -1.40f),   // 右后
        };
        const float SusRest = 0.62f;
        const float SusTravel = 0.34f;
        const float WheelRadius = 0.34f;

        public float Hp;
        public bool EngineOn;
        public bool Locked;
        public float Steer;
        public float Throttle;
        public bool Braking;
        public float SpeedMps;              // 沿车头的纵向速度（倒车为负）
        public int WheelContact;
        public int RamKills;

        /// <summary>正在开这辆车的人（由 PlayerCombat 上下车时填）。</summary>
        public PlayerCombat Driver;
        public bool IsOccupied => Driver != null;

        // 测试钩子：无焦点自动化时直接写这几个值，走的是和真输入完全相同的分支
        public bool TestDrive;
        public float TestThrottle;
        public float TestSteer;
        public bool TestBrake;
        public bool IsWrecked => Hp <= 0f;
        public bool EngineBroken => Hp <= HpMax * 0.22f;
        public bool CanEnter => Driver == null && Hp > 0f && !Locked;

        float _enginePower = 1f;
        float _stacked;
        float _sfxCd;
        Rigidbody _rb;
        readonly float[] _wheelDist = new float[4];
        readonly Transform[] _wheelPivots = new Transform[4];
        readonly Dictionary<int, float> _hitCd = new Dictionary<int, float>();

        // --------------------------------------------------------------- 摆放
        public struct Spot
        {
            public Vector3 Pos;
            public float Yaw;
            public Color Color;
            public string Name;
        }

        /// <summary>
        /// 两辆能开的车。避开检查站那两辆报废车（-2.2,20 和 3.4,8），
        /// 停在铺装路面上、车头朝能直接开出去的方向（坐标沿用原版）。
        /// </summary>
        public static readonly Spot[] Spots =
        {
            new Spot { Pos = new Vector3(3.4f, 0f, -18.0f), Yaw = 0f,
                       Color = new Color(0.46f, 0.15f, 0.13f), Name = "红色轿车" },
            new Spot { Pos = new Vector3(-17.6f, 0f, 31.2f), Yaw = 1.57f,
                       Color = new Color(0.18f, 0.26f, 0.40f), Name = "蓝色皮卡" },
        };

        /// <summary>场上所有车（交互找最近的车、HUD 用）。</summary>
        public static readonly List<Vehicle> All = new List<Vehicle>();

        // 车与僵尸分属独立图层，物理上互不阻挡：
        // 否则僵尸的 CharacterController 对刚体来说就是一堵石墩，车撞上去直接顶死，
        // 而 RamZombies 又有速度门槛 → 互相卡死（实测油门踩满 0 km/h、3 只满血僵尸围在车头）。
        // 撞击伤害/击飞改由 RamZombies 自己算；地面、房屋、玩家仍照常碰撞。
        public const int VehicleLayer = 10;
        public const int ZombieLayer = 9;

        public static void SetupLayers()
        {
            Physics.IgnoreLayerCollision(VehicleLayer, ZombieLayer, true);
        }

        public static List<Vehicle> SpawnAll(Transform parent)
        {
            All.Clear();
            var list = new List<Vehicle>();
            var holder = new GameObject("Vehicles");
            holder.transform.SetParent(parent, false);
            foreach (var s in Spots)
            {
                // 先建 inactive 再填字段：Awake 里读 DisplayName/BodyColor 建外观
                var go = new GameObject("Vehicle_" + s.Name);
                go.SetActive(false);
                go.transform.SetParent(holder.transform, false);
                var v = go.AddComponent<Vehicle>();
                v.DisplayName = s.Name;
                v.BodyColor = s.Color;
                float gy = IslandTerrain.HeightAt(s.Pos.x, s.Pos.z);
                go.transform.position = new Vector3(s.Pos.x, gy + 1.20f, s.Pos.z);
                go.transform.rotation = Quaternion.Euler(0f, s.Yaw * Mathf.Rad2Deg, 0f);
                go.SetActive(true);
                list.Add(v);
                All.Add(v);
            }
            return list;
        }

        void Awake()
        {
            SetupLayers();
            gameObject.layer = VehicleLayer;
            _rb = GetComponent<Rigidbody>();
            _rb.mass = MassKg;
            _rb.drag = 0.02f;
            _rb.angularDrag = 1.6f;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.maxAngularVelocity = 3.2f;
            _rb.centerOfMass = new Vector3(0f, -0.30f, 0f);

            Hp = HpMax;
            for (int i = 0; i < 4; i++) _wheelDist[i] = SusRest;
            BuildBody();
            BuildCollision();
        }

        // --------------------------------------------------------------- 外观
        void BuildBody()
        {
            var mb = new MeshBuilder();
            string paint = "tint|metal|" + ColorUtility.ToHtmlStringRGB(BodyColor);
            const string dark = "solid|0E0E0F";
            const string glass = "glass";
            const float uv = 0.8f;

            void Box(Vector3 size, Vector3 pos, string mat, Quaternion? rot = null)
                => mb.Box(mat, size, pos, rot ?? Quaternion.identity, uv);

            // 主车身 / 底盘
            Box(new Vector3(1.78f, 0.56f, 4.2f), new Vector3(0f, 0f, 0f), paint);
            Box(new Vector3(1.70f, 0.34f, 4.24f), new Vector3(0f, -0.26f, 0f), dark);
            // 引擎盖矮一截：一眼能分出哪头是车头（车头 +Z）
            Box(new Vector3(1.72f, 0.16f, 1.35f), new Vector3(0f, 0.30f, 1.45f), paint);
            // 车厢：暗色内腔 + 一圈玻璃 + 车顶 + 立柱
            Box(new Vector3(1.54f, 0.50f, 1.99f), new Vector3(0f, 0.52f, -0.15f), dark);
            Box(new Vector3(1.64f, 0.30f, 2.09f), new Vector3(0f, 0.56f, -0.15f), glass);
            Box(new Vector3(1.58f, 0.10f, 2.02f), new Vector3(0f, 0.79f, -0.15f), paint);
            for (int s = -1; s <= 1; s += 2)
            {
                Box(new Vector3(0.07f, 0.34f, 0.10f), new Vector3(s * 0.80f, 0.55f, 0.87f), paint);
                Box(new Vector3(0.07f, 0.34f, 0.10f), new Vector3(s * 0.80f, 0.55f, -1.17f), paint);
                Box(new Vector3(0.07f, 0.34f, 0.09f), new Vector3(s * 0.80f, 0.55f, -0.15f), paint);
                // 门缝 + 门把手
                Box(new Vector3(0.02f, 0.40f, 0.03f), new Vector3(s * 0.90f, 0.10f, 0.30f), dark);
                Box(new Vector3(0.02f, 0.40f, 0.03f), new Vector3(s * 0.90f, 0.10f, -1.05f), dark);
                Box(new Vector3(0.05f, 0.05f, 0.16f), new Vector3(s * 0.90f, 0.24f, 0.10f), dark);
            }
            // 灯：车头 +Z 白，车尾 -Z 红
            Box(new Vector3(1.50f, 0.14f, 0.06f), new Vector3(0f, 0.10f, 2.10f), "solid|c7bf9e");
            Box(new Vector3(1.50f, 0.14f, 0.06f), new Vector3(0f, 0.10f, -2.10f), "solid|7a1410");
            // 保险杠
            Box(new Vector3(1.82f, 0.16f, 0.20f), new Vector3(0f, -0.28f, 2.14f), dark);
            Box(new Vector3(1.82f, 0.16f, 0.20f), new Vector3(0f, -0.28f, -2.14f), dark);

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(transform, false);
            mb.Commit(bodyGo, false, MatLib.Get("metal"));

            // 四个轮子：各自一个 pivot，方便转向/随悬挂上下
            for (int i = 0; i < 4; i++)
            {
                var pivot = new GameObject("Wheel" + i).transform;
                pivot.SetParent(transform, false);
                float outX = WheelAnchors[i].x > 0f ? 0.06f : -0.06f;
                pivot.localPosition = WheelAnchors[i] + new Vector3(outX, -0.10f, 0f);
                pivot.localRotation = Quaternion.identity;

                var wb = new MeshBuilder();
                // 轮胎：圆柱轴默认 Y，绕 Z 转 90° 让轴沿 X
                wb.Cylinder("solid|0A0A0C", WheelRadius, WheelRadius, 0.24f, 14, Vector3.zero,
                            Quaternion.Euler(0f, 0f, 90f), 1.0f);
                var wgo = new GameObject("Tire");
                wgo.transform.SetParent(pivot, false);
                wb.Commit(wgo, false, MatLib.Get("metal"));

                // 轮毂方块：轮子转没转一眼能看出来
                var hb = new MeshBuilder();
                hb.Box("tint|metal|6E6E73", new Vector3(0.10f, 0.10f, 0.26f), Vector3.zero,
                       Quaternion.identity, 1.0f);
                var hgo = new GameObject("Hub");
                hgo.transform.SetParent(pivot, false);
                hb.Commit(hgo, false, MatLib.Get("metal"));

                _wheelPivots[i] = pivot;
            }
        }

        void BuildCollision()
        {
            // 只包车厢：轮子是射线虚拟的，不给碰撞，免得车骑在自己的轮子上
            var col = gameObject.AddComponent<BoxCollider>();
            col.size = new Vector3(1.86f, 0.78f, 4.30f);
            col.center = new Vector3(0f, 0.04f, 0f);
            var pm = new PhysicMaterial("car_pm")
            {
                dynamicFriction = 0.55f,
                staticFriction = 0.55f,
                bounciness = 0.05f,
                frictionCombine = PhysicMaterialCombine.Average,
                bounceCombine = PhysicMaterialCombine.Average,
            };
            col.material = pm;
        }

        // --------------------------------------------------------------- 上下车
        public bool Enter(PlayerCombat p)
        {
            if (p == null || Driver != null) return false;
            Driver = p;
            Throttle = 0f;
            Steer = 0f;
            if (_rb != null) _rb.WakeUp();
            return true;
        }

        public void Leave()
        {
            Driver = null;
            Throttle = 0f;
            Steer = 0f;
            EngineOn = false;
            Braking = false;
        }

        /// <summary>下车点在驾驶座左侧 1.9m（车够长，从车门侧出来）。</summary>
        public Vector3 ExitPoint => transform.position + transform.right * -1.9f + Vector3.up * 0.05f;
        public Vector3 SeatPoint => transform.position + transform.up * 0.30f;

        // --------------------------------------------------------------- 引擎 / 车锁
        public bool StartEngine()
        {
            if (EngineBroken || Hp <= 0f) return false;
            if (EngineOn) return true;
            EngineOn = true;
            if (_rb != null) _rb.WakeUp();
            Sfx.PlayAt("door_close", transform.position + Vector3.up * 1.0f, -8f, 0.10f);
            return true;
        }

        public void StopEngine() { EngineOn = false; }

        public bool ToggleEngine()
        {
            if (EngineOn) { StopEngine(); return false; }
            return StartEngine();
        }

        public void ToggleLock()
        {
            Locked = !Locked;
            if (_sfxCd <= 0f)
            {
                _sfxCd = 0.18f;
                Sfx.PlayAt("flashlight_click", transform.position + Vector3.up * 1.0f, -10f, 0.12f);
            }
        }

        // --------------------------------------------------------------- 仪表读数
        public float SpeedKmh => Mathf.Abs(SpeedMps) * 3.6f;
        public float HpRatio => Mathf.Clamp01(Hp / Mathf.Max(HpMax, 1f));
        public string GearText => !EngineOn ? "P" : SpeedMps < -0.4f ? "R" : SpeedMps > 0.4f ? "D" : "N";
        public string EngineStateText => Hp <= 0f ? "报废" : EngineBroken ? "发动机损坏" : EngineOn ? "运转中" : "熄火";
        public string LockStateText => Locked ? "已上锁" : "未上锁";

        // --------------------------------------------------------------- 输入
        void Update()
        {
            if (_sfxCd > 0f) _sfxCd -= Time.deltaTime;
            if (Driver == null || UI.UiFocus.Blocking || Time.timeScale <= 0f) return;
            if (Input.GetKeyDown(KeyCode.I)) ToggleEngine();
            if (Input.GetKeyDown(KeyCode.L)) ToggleLock();
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            _stacked = Mathf.Max(_stacked - dt, 0f);
            if (_rb == null) return;
            if (Driver != null && _rb.IsSleeping()) _rb.WakeUp();

            SpeedMps = Vector3.Dot(_rb.velocity, transform.forward);

            ApplySuspension();
            ReadInput(dt);
            ApplyDrive();
            RamZombies();
            SyncWheels();
        }

        void ApplySuspension()
        {
            Vector3 up = transform.up;
            int touching = 0;
            for (int i = 0; i < 4; i++)
            {
                Vector3 anchor = transform.TransformPoint(WheelAnchors[i]);
                if (Physics.Raycast(anchor, -up, out RaycastHit hit, SusRest + SusTravel,
                                    ~0, QueryTriggerInteraction.Ignore)
                    && !hit.transform.IsChildOf(transform))
                {
                    touching++;
                    _wheelDist[i] = hit.distance;
                    float comp = SusRest - hit.distance;
                    if (comp <= 0f) continue;
                    float vUp = Vector3.Dot(_rb.GetPointVelocity(hit.point), up);
                    float f = Mathf.Clamp(SuperSpringK * comp - SuperSpringC * vUp, 0f, MassKg * 40f);
                    _rb.AddForceAtPosition(up * f, hit.point);
                }
                else
                {
                    _wheelDist[i] = SusRest + SusTravel;
                }
            }
            WheelContact = touching;
            if (touching == 0) _rb.AddForce(-up * MassKg * 2f);
        }

        void ReadInput(float dt)
        {
            if (Driver == null)
            {
                Throttle = 0f;
                Steer = Mathf.MoveTowards(Steer, 0f, SteerRate * dt);
                Braking = false;
                return;
            }

            float thr = 0f, st = 0f;
            bool brake = false;
            if (TestDrive)
            {
                thr = Mathf.Clamp(TestThrottle, -1f, 1f);
                st = Mathf.Clamp(TestSteer, -1f, 1f);
                brake = TestBrake;
            }
            else if (!UI.UiFocus.Blocking)
            {
                if (Input.GetKey(KeyCode.W)) thr += 1f;
                if (Input.GetKey(KeyCode.S)) thr -= 1f;
                if (Input.GetKey(KeyCode.D)) st += 1f;
                if (Input.GetKey(KeyCode.A)) st -= 1f;
                var mv = TouchLook.MoveAxis;
                if (Mathf.Abs(mv.y) > 0.05f && Mathf.Abs(thr) < 0.01f) thr = mv.y;
                if (Mathf.Abs(mv.x) > 0.05f && Mathf.Abs(st) < 0.01f) st = mv.x;
                brake = Input.GetKey(KeyCode.Space);
            }
            Throttle = Mathf.Clamp(thr, -1f, 1f);
            Braking = brake;

            // 熄火时踩油门自动点火：省得玩家以为车坏了
            if (Throttle > 0.15f && !EngineOn && !EngineBroken) StartEngine();

            // 高速收窄转向角，免得轻轻一推就转过头
            float sp = Mathf.Clamp(Mathf.Abs(SpeedMps) / MaxSpeed, 0f, 1f);
            float limit = SteerMax * (1f - 0.55f * sp);
            Steer = Mathf.MoveTowards(Steer, Mathf.Clamp(st, -1f, 1f) * limit, SteerRate * dt);
        }

        void ApplyDrive()
        {
            Vector3 up = transform.up;
            Vector3 fwd = transform.forward;
            _enginePower = 0.55f + 0.45f * HpRatio;
            bool powered = EngineOn && Driver != null;

            for (int i = 0; i < 4; i++)
            {
                float dist = _wheelDist[i];
                if (dist >= SusRest + SusTravel - 0.001f) continue;

                Vector3 anchor = transform.TransformPoint(WheelAnchors[i]);
                Vector3 contact = anchor - up * dist;

                // 前轮带转向角，后轮直推 —— 偏航是推出来的
                Vector3 wheelFwd = i < 2
                    ? Quaternion.AngleAxis(Steer * Mathf.Rad2Deg, up) * fwd
                    : fwd;
                Vector3 wheelRight = Vector3.Cross(up, wheelFwd).normalized;

                Vector3 v = _rb.GetPointVelocity(contact);

                // 侧向抓地：吃掉横向速度
                float vLat = Vector3.Dot(v, wheelRight);
                _rb.AddForceAtPosition(-wheelRight * vLat * LateralGrip * MassKg * 0.25f, contact);

                float vFwd = Vector3.Dot(v, wheelFwd);
                float push = 0f;
                if (Braking && Mathf.Abs(vFwd) > 0.15f)
                {
                    push = -vFwd * BrakeForce * MassKg * 0.25f;
                }
                else if (powered && Mathf.Abs(vFwd) < MaxSpeed)
                {
                    float eff = EngineForce * _enginePower * 0.25f;
                    if (Throttle > 0.05f) push = eff * Throttle;
                    else if (Throttle < -0.05f)
                        push = eff * Throttle * (vFwd > 0.6f ? 1.6f : ReverseMul);
                }
                if (Mathf.Abs(push) < 0.001f)
                    push = -vFwd * RollResist * MassKg * 0.25f;   // 松油门自然滑停

                _rb.AddForceAtPosition(wheelFwd * push, contact);
            }

            // 泊车锁：没人开且基本停住时把水平速度按住。
            // 不能靠"加大制动力系数"来停：速度比例力乘完后 a·dt 会超过 1，
            // 每步反向放大，车会自己抖着飞出去（上一版就是这么翻的）。
            if (Driver == null && WheelContact > 0 && _rb.velocity.magnitude < 1.2f)
            {
                _rb.velocity = new Vector3(0f, _rb.velocity.y, 0f);
                _rb.angularVelocity = new Vector3(0f, _rb.angularVelocity.y * 0.4f, 0f);
            }

            // 高速下压力：过坎不轻飘
            float sp = Mathf.Abs(SpeedMps);
            if (sp > 6f)
                _rb.AddForce(-up * MassKg * 0.5f * Mathf.Clamp01(sp / MaxSpeed));
        }

        void RamZombies()
        {
            float sp = Mathf.Abs(SpeedMps);
            if (sp < 0.6f) return;
            Vector3 fwd = transform.forward;
            var hits = Physics.OverlapSphere(transform.position + fwd * 2.0f, 1.75f,
                                             ~0, QueryTriggerInteraction.Ignore);
            float now = Time.time;
            foreach (var col in hits)
            {
                var z = col.GetComponentInParent<Zombie>();
                if (z == null || z.IsDead) continue;

                int key = z.GetInstanceID();
                if (_hitCd.TryGetValue(key, out float last) && now - last < 0.55f) continue;

                Vector3 to = z.transform.position - transform.position;
                to.y = 0f;
                if (to.sqrMagnitude < 0.0025f || Vector3.Dot(fwd, to.normalized) < 0.15f) continue;

                _hitCd[key] = now;
                float dmg = Mathf.Max((sp - 1.2f) * 46f, 8f);
                bool headshot = Random.value < 0.22f;
                z.Hurt(dmg, headshot, false, 0f);
                if (z.IsDead) RamKills++;

                // 撞飞：车和僵尸图层互不碰撞，所以不靠物理顶开，这里主动给一份冲量 ——
                // 沿车头推飞 + 往车侧甩开（正中撞上用编号定个左右，别竖着卡在车头）
                Vector3 side = Vector3.Cross(Vector3.up, fwd).normalized;
                float sd = Vector3.Dot(to, side);
                if (Mathf.Abs(sd) < 0.25f) sd = (key & 1) == 0 ? 1f : -1f;
                z.Shove(fwd * Mathf.Max(sp * 1.35f, 3.2f)
                        + side * Mathf.Sign(sd) * (1.6f + sp * 0.35f));

                Damage(1.2f + sp * 0.10f);    // 撞人几乎不掉车况
                _stacked += 0.5f;
                if (_sfxCd <= 0f)
                {
                    _sfxCd = 0.22f;
                    Sfx.PlayAt("hit_small", z.transform.position + Vector3.up * 1.1f, -4f, 0.16f);
                }
            }
        }

        void SyncWheels()
        {
            for (int i = 0; i < 4; i++)
            {
                var p = _wheelPivots[i];
                if (p == null) continue;
                float outX = WheelAnchors[i].x > 0f ? 0.06f : -0.06f;
                Vector3 lp = WheelAnchors[i] + new Vector3(outX, -0.10f, 0f);
                lp.y -= Mathf.Clamp(_wheelDist[i] - SusRest, -0.18f, 0.20f);
                p.localPosition = lp;
                p.localRotation = Quaternion.Euler(0f, i < 2 ? Steer * Mathf.Rad2Deg : 0f, 0f);
            }
        }

        // --------------------------------------------------------------- 伤害
        public void Damage(float amount)
        {
            if (amount <= 0f || Hp <= 0f) return;
            Hp = Mathf.Max(Hp - amount, 0f);
            if (Hp <= 0f) EngineOn = false;
        }

        static bool IsGroundCollider(Collider col)
        {
            if (col == null) return false;
            Transform t = col.transform;
            if (t.name.StartsWith("Chunk_")) return true;
            return t.parent != null && t.parent.name == "TerrainChunks";
        }

        void OnCollisionEnter(Collision c)
        {
            if (c.collider != null && c.collider.GetComponentInParent<Zombie>() != null) return;
            // 地面/地形不算撞车：上坡时车头或底盘压到坡面，OnCollisionEnter 也会触发，
            // 但这是正常行驶，不该扣耐久。
            if (IsGroundCollider(c.collider)) return;

            // 只按接触面法线方向的撞击速度算伤害，并且忽略法线朝上的地面接触。
            // 旧逻辑只看车头纵向速度，哪怕只是坡度变陡导致底盘轻碰地面，只要车速上 9m/s
            // 就按撞墙处理，于是每次上坡都掉耐久。
            Vector3 rel = c.relativeVelocity;
            float impact = 0f;
            int n = c.contactCount;
            for (int i = 0; i < n; i++)
            {
                Vector3 nor = c.GetContact(i).normal;
                if (nor.y > 0.45f) continue;        // 地面/缓坡：面朝上，不扣耐久
                float v = Mathf.Abs(Vector3.Dot(rel, nor));
                if (v > impact) impact = v;
            }
            if (n == 0) impact = Mathf.Abs(SpeedMps);

            float sp = Mathf.Abs(SpeedMps);
            if (impact < 7.5f || sp < 7.5f || _stacked > 0f) return;
            _stacked = 0.6f;
            Damage(Mathf.Max(impact - 7.5f, 0f) * 11f);
            if (_sfxCd <= 0f)
            {
                _sfxCd = 0.3f;
                Sfx.PlayAt("barrel_break", transform.position + Vector3.up * 0.8f, -3f, 0.22f);
            }
        }
    }
}
