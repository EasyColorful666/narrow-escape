using NarrowEscape.Character;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 第三人称角色控制器。数值全部沿用 Godot 版：走路不耗体力，
    /// Shift 奔跑耗体力，Ctrl 蹲伏，空格小跳（有体力代价）。
    /// 触控端由 TouchLook 喂 look 增量，桌面端用鼠标。
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerMotor : MonoBehaviour
    {
        public const float SpeedWalk = 2.40f;
        public const float SpeedRun = 5.20f;
        public const float SpeedCrouch = 1.35f;
        public const float Accel = 13.0f;
        public const float Decel = 18.0f;
        public const float AccelAir = 3.0f;
        public const float JumpVelocity = 3.5f;
        public const float JumpStamina = 4.0f;
        public const float Gravity = 14.0f;
        public const float TurnSpeed = 11.0f;

        public const float StaminaMax = 100f;
        public const float StaminaRunDrain = 9.5f;
        public const float StaminaRegen = 11f;
        public const float StaminaRegenDelay = 1.1f;

        [Header("引用")]
        public Transform Visual;
        public Transform CameraPivot;
        /// <summary>骨骼解算：每帧按实际速度推步态，走/跑/蹲/挥击都是连续的。</summary>
        public HumanoidRig Rig;
        /// <summary>伤情会压移动速度与体力上限（断腿 / 剧痛 / 失血 / 高烧）。</summary>
        public PlayerHealth Health;

        /// <summary>运动能力/力量：抬体力上限、冲刺更快、跳得更高（原版 skills.gd）。</summary>
        public NarrowEscape.Player.Skills Skills;

        /// <summary>
        /// 攻击时把模型朝向锁到准星水平方向。判定本来就按相机算，
        /// 但模型还朝着移动方向的话，看起来就是"朝侧面挥、伤害却打正前方"。
        /// 由 PlayerCombat 在挥击/开枪时设，几百毫秒后清掉。
        /// </summary>
        [System.NonSerialized] public Quaternion? FaceLock;

        [Header("状态（只读）")]
        public float Stamina = StaminaMax;
        public bool IsCrouching;
        public bool IsRunning;

        private CharacterController _cc;
        private float _verticalVel;
        private float _regenDelay;
        private Vector3 _planarVel;
        private float _standHeight;
        private Vector3 _standCenter;

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _standHeight = _cc.height;
            _standCenter = _cc.center;
            if (Health == null) Health = GetComponent<PlayerHealth>();
        }

        /// <summary>体力上限随伤情收缩：失血/剧痛/高烧会让你"跑两步就喘"。</summary>
        public float StaminaCap => StaminaMax
            * (Health != null ? Health.StaminaMult() : 1f)
            * (Skills != null ? Skills.StaminaMaxMult() : 1f);

        /// <summary>
        /// 移动方向由相机的水平朝向决定，而不是角色自己的朝向 ——
        /// 这是第三人称生存游戏的手感前提：镜头看着哪边，W 就往哪边走。
        /// </summary>
        private Quaternion CameraYaw()
        {
            if (CameraPivot == null) return transform.rotation;
            Vector3 f = CameraPivot.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 0.0001f) return transform.rotation;
            return Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            Vector3 input = UI.UiFocus.Blocking ? Vector3.zero : ReadMoveInput();
            bool touchCrouch = UI.TouchUi.Crouch;
            bool wantRun = !UI.UiFocus.Blocking
                           && (Input.GetKey(KeyCode.LeftShift)
                               || (UI.TouchUi.Sprint && !touchCrouch));
            bool wantCrouch = !UI.UiFocus.Blocking
                              && (Input.GetKey(KeyCode.LeftControl) || touchCrouch);

            // F4 人称切换（原版就有）：第一人称把模型藏掉，免得相机卡在自己脸里
            if (!UI.UiFocus.Blocking) HandleViewToggle();

            bool moving = input.sqrMagnitude > 0.01f;
            IsRunning = wantRun && moving && !wantCrouch && Stamina > 0.5f;
            IsCrouching = wantCrouch && !IsRunning;

            ApplyCrouch(IsCrouching, dt);

            float speed = IsCrouching ? SpeedCrouch : (IsRunning ? SpeedRun : SpeedWalk);
            if (IsRunning && Skills != null) speed *= Skills.SprintMult();
            if (Health != null)
            {
                if (Health.IsDead || Health.IsDowned) { _planarVel = Vector3.zero; return; }
                speed *= Health.SpeedMult();
            }

            // 行为累积：跑步→运动能力，蹲着走→潜行（原版 skills.gd 的触发方式）
            if (Skills != null && moving)
            {
                if (IsRunning) Skills.AddXp("athletics", dt * 1.1f);
                else if (IsCrouching) Skills.AddXp("stealth", dt * 1.4f);
            }

            // 相机朝向驱动移动：yaw 是相机的水平角，前方向量直接由它算
            // 注意 input 是 Vector3(x, 0, z)，前后在 .z —— 这里写成 input.y
            // 就会把前进分量整条抹成 0，表现是"只能左右横走、按 W 不动"。
            Quaternion camYaw = CameraYaw();
            Vector3 wish = camYaw * new Vector3(input.x, 0f, input.z).normalized * speed;

            float accel = _cc.isGrounded ? (moving ? Accel : Decel) : AccelAir;
            _planarVel = Vector3.MoveTowards(_planarVel, wish, accel * dt);

            if (_cc.isGrounded)
            {
                if (_verticalVel < 0f) _verticalVel = -2f;
                bool jumpKey = Input.GetKeyDown(KeyCode.Space);
                bool jumpTouch = UI.TouchUi.ConsumeJump();
                if ((jumpKey || jumpTouch) && Stamina >= JumpStamina)
                {
                    _verticalVel = JumpVelocity * (Skills != null ? Skills.JumpMult() : 1f);
                    Stamina -= JumpStamina * (Skills != null ? Skills.JumpStaminaMult() : 1f);
                    _regenDelay = StaminaRegenDelay;
                    if (Skills != null) Skills.AddXp("strength", 1.2f);
                }
            }
            else
            {
                _verticalVel -= Gravity * dt;
            }

            Vector3 motion = _planarVel;
            motion.y = _verticalVel;
            _cc.Move(motion * dt);

            // 模型平滑转向移动方向（相机自己转的时候人不跟着甩）；
            // 攻击时会临时锁到准星方向，否则"人朝侧面挥、判定却打正前方"
            if (Visual != null)
            {
                if (FaceLock.HasValue)
                {
                    Visual.rotation = Quaternion.Slerp(Visual.rotation, FaceLock.Value,
                                                       1f - Mathf.Exp(-26f * dt));
                }
                else if (_planarVel.sqrMagnitude > 0.04f)
                {
                    Quaternion want = Quaternion.LookRotation(_planarVel.normalized, Vector3.up);
                    Visual.rotation = Quaternion.Slerp(Visual.rotation, want, 1f - Mathf.Exp(-TurnSpeed * dt));
                }
            }

            UpdateStamina(dt);
            UpdateRig(dt);
        }

        // 骨骼动画：把世界速度换算回模型空间（+Z 前 / +X 右），步幅才对得上
        private void UpdateRig(float dt)
        {
            if (Rig == null) return;
            Vector3 modelVel = Visual != null
                ? Visual.InverseTransformDirection(_planarVel)
                : _planarVel;
            float speed = new Vector2(_planarVel.x, _planarVel.z).magnitude;
            Rig.Animate(dt, new Vector3(modelVel.x, 0f, modelVel.z), speed,
                        _cc.isGrounded, IsCrouching ? 1f : 0f);
        }

        void HandleViewToggle()
        {
            if (!Input.GetKeyDown(KeyCode.F4)) return;
            ToggleView(true);
        }

        /// <summary>切换第一/第三人称（F4，或触屏的「视角」键；开镜也会临时强制第一人称）。</summary>
        public void ToggleView(bool announce)
        {
            if (CameraPivot == null) return;
            var tpc = CameraPivot.GetComponent<ThirdPersonCamera>();
            if (tpc == null) return;
            SetFirstPerson(!tpc.FirstPerson, announce);
        }

        public void SetFirstPerson(bool on, bool announce = false)
        {
            var tpc = CameraPivot != null ? CameraPivot.GetComponent<ThirdPersonCamera>() : null;
            if (tpc == null) return;
            if (tpc.FirstPerson == on) return;
            tpc.FirstPerson = on;
            // 第一人称看不见自己的身体（镜头就在颈子里，看到的是模型内壁）
            if (Visual != null) Visual.gameObject.SetActive(!on);
            if (!announce) return;
            bool touch = NarrowEscape.Core.GameSettings.Touch;
            UI.Hud.Toast(on
                ? (touch ? "第一人称视角 · 点「视角」切回" : "第一人称 · F4 切回越肩")
                : (touch ? "越肩视角 · 点「视角」切第一人称" : "越肩视角"));
        }

        private Vector3 ReadMoveInput()
        {
            float x = 0f, z = 0f;
            if (Input.GetKey(KeyCode.A)) x -= 1f;
            if (Input.GetKey(KeyCode.D)) x += 1f;
            if (Input.GetKey(KeyCode.S)) z -= 1f;
            if (Input.GetKey(KeyCode.W)) z += 1f;

            if (TouchLook.MoveAxis.sqrMagnitude > 0.001f)
            {
                x = TouchLook.MoveAxis.x;
                z = TouchLook.MoveAxis.y;
            }

            if (x == 0f && z == 0f) return Vector3.zero;
            return new Vector3(x, 0f, z);
        }

        private void ApplyCrouch(bool crouch, float dt)
        {
            float targetHeight = crouch ? _standHeight * 0.62f : _standHeight;
            float h = Mathf.MoveTowards(_cc.height, targetHeight, 6f * dt);
            _cc.height = h;
            _cc.center = new Vector3(_standCenter.x, h * 0.5f, _standCenter.z);
        }

        private void UpdateStamina(float dt)
        {
            if (IsRunning)
            {
                Stamina = Mathf.Max(0f, Stamina - StaminaRunDrain * dt);
                _regenDelay = StaminaRegenDelay;
                return;
            }

            if (_regenDelay > 0f)
            {
                _regenDelay -= dt;
                return;
            }

            Stamina = Mathf.Min(StaminaCap,
                Stamina + StaminaRegen * (Skills != null ? Skills.StaminaRegenMult() : 1f) * dt);
        }
    }
}
