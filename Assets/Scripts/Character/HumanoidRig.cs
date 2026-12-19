using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Character
{
    /// <summary>
    /// 人形骨骼动画（程序化 / IK 驱动）—— 原 Godot 版 HumanoidAnimator 的 C# 移植。
    ///
    /// 为什么不用 Animator + 烘焙动画：
    ///   Swat.fbx / zombie.fbx 里只有 Mixamo 的预览帧，没有可用的动作片段；
    ///   而这套解算能"按速度推步幅、按落地点解膝盖"，走/跑/蹲/挥击全是连续的，
    ///   不会出现动画切换的硬拐点，也省掉一整套 Animator 状态机的开销（低配手机很吃这个）。
    ///
    /// 实现要点：
    ///   * 骨骼名前缀自动探测（mixamorig: / mixamorig4: 都能用）。
    ///   * 腿用解析双骨 IK：由"落地点"反推大腿/小腿朝向，脚踩地不打滑。
    ///   * 步态相位按位移推进（distance-driven），任何速度下步幅都吻合。
    ///   * 手臂同样用 IK（手腕目标点），持械只是改目标点。
    ///   * 全部在模型空间计算（+Z 前 / +X 右 / +Y 上，Unity 左手系），再换算成骨骼局部姿态。
    ///
    /// 坐标系差异：原版写的是 Godot 右手系（+X 左）。移植时把"左右"的符号统一取反
    /// （见 SideSign），其余公式逐行对应。
    /// </summary>
    public class HumanoidRig : MonoBehaviour
    {
        protected Transform Model;          // 模型根（骨骼都挂在它下面）
        protected SkinnedMeshRenderer Skin;

        // --- 骨骼名 ---
        protected string N_HIPS;
        protected string[] N_SPINE = new string[3];
        protected string N_NECK, N_HEAD;
        protected string[] N_LEG = new string[2];
        protected string[] N_KNEE = new string[2];
        protected string[] N_FOOT = new string[2];
        protected string[] N_TOE = new string[2];
        protected string[] N_ARM = new string[2];
        protected string[] N_FORE = new string[2];
        protected string[] N_HAND = new string[2];

        // --- 风格参数（默认 = 正常人类；子类在 OnSetupDone 里改）---
        public float CadenceSlow = 1.75f;
        public float CadenceFast = 3.05f;
        public float StanceWalk = 0.62f;
        public float StanceRun = 0.34f;
        public float StanceSpeedRef = 5.2f;
        public float ArmSwingGain = 0.10f;
        public int MeleeStyle;              // 0 挥拳 / 1 匕首 / 2 斧 / 3 锤 / 4 枪
        public float MeleeDur = 0.56f;
        public float MeleeHitFrac = 0.54f;
        public float LeanGain = 0.068f;
        public float LeanMax = 0.38f;
        public float ArmDrop = 0.545f;
        public float ArmFwd = 0.03f;
        public float ArmSpread = 0.052f;
        public Vector3 ArmPole = new Vector3(0.35f, -0.15f, -1.0f);
        public Vector2 FootLift = new Vector2(0.105f, 0.23f);
        public float IdleAmp = 0.008f;
        public Vector3 ExtraSpine = Vector3.zero;
        public Vector3 ExtraHead = Vector3.zero;
        public float HeadStabilize = 0.55f;
        public float HipRollGain = 0.05f;
        public float HipYawGain = 0.10f;
        public float[] LegStrideScale = { 1f, 1f };
        public float[] LegLiftScale = { 1f, 1f };

        // 临时叠加（攻击前扑 / 受击后仰 / 转头盯人）
        public float LeanExtra;
        public float HeadYawExtra;

        protected float MeleeT = -1f;
        public float GunKick;

        // 骨骼缓存
        readonly Dictionary<string, Transform> _bones = new Dictionary<string, Transform>();
        readonly Dictionary<string, Quaternion> _restBasis = new Dictionary<string, Quaternion>();
        readonly Dictionary<string, Vector3> _restOrigin = new Dictionary<string, Vector3>();
        readonly Dictionary<string, Quaternion> _computed = new Dictionary<string, Quaternion>();
        readonly Dictionary<string, Transform> _parents = new Dictionary<string, Transform>();

        Vector3 _hipsOrigin;
        float _ankleH = 0.12f;
        readonly float[] _legLen = { 0.42f, 0.42f };
        readonly float[] _armLen = { 0.55f, 0.55f };

        // 步态状态
        protected float Phase;
        float _stride = 1.6f;
        float _stance = 0.6f;
        float _gaitW, _runW, _crouch, _lean, _swingAmp;
        protected float _breathT, _idleT;
        protected float SpeedNow;

        /// <summary>左右符号：Godot 是右手系（+X 左），Unity 左手系（+X 右），所以整体取反。</summary>
        protected const float SideSign = -1f;

        public bool Ready { get; private set; }

        // =========================================================== 初始化
        public void Setup(Transform model)
        {
            Model = model;

            // 允许重复调用（运行中热重载 / 模型换绑）：先清干净，免得旧前缀的键残留
            _bones.Clear();
            _parents.Clear();
            _restBasis.Clear();
            _restOrigin.Clear();
            _computed.Clear();

            Skin = model.GetComponentInChildren<SkinnedMeshRenderer>();
            if (Skin == null)
            {
                Debug.LogError("[rig] 模型里没有 SkinnedMeshRenderer");
                Ready = false;
                return;
            }

            string prefix = DetectPrefix();
            BuildNames(prefix);

            Cache(N_HIPS);
            foreach (var n in N_SPINE) Cache(n);
            Cache(N_NECK); Cache(N_HEAD);
            foreach (var arr in new[] { N_LEG, N_KNEE, N_FOOT, N_TOE, N_ARM, N_FORE, N_HAND })
                foreach (var n in arr) Cache(n);

            if (!_restOrigin.ContainsKey(N_HIPS))
            {
                Debug.LogError("[rig] 找不到 Hips 骨骼，模型可能不是 Mixamo 骨架");
                return;
            }

            _hipsOrigin = _restOrigin[N_HIPS];
            _ankleH = _restOrigin[N_FOOT[0]].y;
            for (int i = 0; i < 2; i++)
            {
                _legLen[i] = Vector3.Distance(_restOrigin[N_KNEE[i]], _restOrigin[N_LEG[i]])
                           + Vector3.Distance(_restOrigin[N_FOOT[i]], _restOrigin[N_KNEE[i]]);
                _armLen[i] = Vector3.Distance(_restOrigin[N_HAND[i]], _restOrigin[N_ARM[i]]);
            }

            Ready = true;
            OnSetupDone();
        }

        protected virtual void OnSetupDone() { }

        int _setupTries;

        void EnsureSetup()
        {
            if (_setupTries >= 3) return;
            _setupTries++;
            Setup(Model != null ? Model : transform);
        }

        string DetectPrefix()
        {
            foreach (var t in Skin.bones)
            {
                if (t == null) continue;
                if (t.name.EndsWith("Hips"))
                    return t.name == "Hips" ? "" : t.name.Substring(0, t.name.Length - 4);
            }
            return "";
        }

        void BuildNames(string p)
        {
            N_HIPS = p + "Hips";
            N_SPINE = new[] { p + "Spine", p + "Spine1", p + "Spine2" };
            N_NECK = p + "Neck";
            N_HEAD = p + "Head";
            N_LEG = new[] { p + "LeftUpLeg", p + "RightUpLeg" };
            N_KNEE = new[] { p + "LeftLeg", p + "RightLeg" };
            N_FOOT = new[] { p + "LeftFoot", p + "RightFoot" };
            N_TOE = new[] { p + "LeftToeBase", p + "RightToeBase" };
            N_ARM = new[] { p + "LeftArm", p + "RightArm" };
            N_FORE = new[] { p + "LeftForeArm", p + "RightForeArm" };
            N_HAND = new[] { p + "LeftHand", p + "RightHand" };
        }

        void Cache(string boneName)
        {
            var t = FindDeep(Model, boneName);
            if (t == null)
            {
                Debug.LogWarning("[rig] 缺失骨骼: " + boneName);
                return;
            }
            _bones[boneName] = t;
            _parents[boneName] = t.parent;
            // 静止姿态：换算到模型空间（此时还没有任何姿态被写过）
            _restBasis[boneName] = Quaternion.Inverse(Model.rotation) * t.rotation;
            _restOrigin[boneName] = Model.InverseTransformPoint(t.position);
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        // =========================================================== 对外接口
        public void StartMelee() => MeleeT = 0f;
        public void StartGunRecoil() => GunKick = 1f;

        public void SetStyle(int style)
        {
            MeleeStyle = style;
            switch (style)
            {
                case 1: MeleeDur = 0.48f; MeleeHitFrac = 0.55f; break;
                case 2: MeleeDur = 0.66f; MeleeHitFrac = 0.58f; break;
                case 3: MeleeDur = 0.86f; MeleeHitFrac = 0.64f; break;
                case 4: MeleeDur = 0.40f; MeleeHitFrac = 0.50f; break;
                default: MeleeDur = 0.56f; MeleeHitFrac = 0.54f; break;
            }
        }

        public float HitTime => MeleeDur * MeleeHitFrac;

        /// <summary>modelVel: 模型空间速度（+Z 前，+X 右）。</summary>
        public void Animate(float dt, Vector3 modelVel, float speed, bool grounded, float crouchTarget)
        {
            // 骨骼缓存为空 = 初始化没落地（热重载后运行时会丢非序列化状态）。
            // 与其每帧抛 KeyNotFound，不如自己补一次 —— 补不上就安静地不动。
            if (!Ready || _bones.Count == 0) EnsureSetup();
            if (!Ready || _bones.Count == 0) return;

            _crouch = Damp(_crouch, crouchTarget, 10f, dt);
            _breathT += dt;
            _idleT += dt;
            SpeedNow = speed;

            if (MeleeT >= 0f)
            {
                MeleeT += dt;
                if (MeleeT > MeleeDur) MeleeT = -1f;
            }
            GunKick = Mathf.Max(GunKick - dt * 7.5f, 0f);

            float gaitTarget = Mathf.Clamp01((speed - 0.12f) / 0.55f);
            _gaitW = Damp(_gaitW, gaitTarget, 12f, dt);
            _runW = Damp(_runW, Mathf.Clamp01((speed - 2.4f) / 2f), 6f, dt);

            _stance = Mathf.Lerp(StanceWalk, StanceRun, _runW);
            float cadence = Mathf.Lerp(CadenceSlow, CadenceFast, Mathf.Clamp01(speed / StanceSpeedRef));
            _stride = Mathf.Max(speed * 2f / Mathf.Max(cadence, 0.5f), 0.35f);
            if (speed > 0.12f)
                Phase = Mathf.Repeat(Phase + speed * dt / _stride, 1f);

            _lean = Damp(_lean, Mathf.Clamp(speed * LeanGain, 0f, LeanMax) + _crouch * 0.60f + LeanExtra + MeleeLean(), 6f, dt);
            _swingAmp = Damp(_swingAmp, Mathf.Clamp(speed * ArmSwingGain, 0f, 0.30f), 8f, dt);

            PreApply(dt, speed, modelVel);
            try
            {
                Apply(speed, modelVel);
            }
            catch (KeyNotFoundException e)
            {
                // 骨架缺骨（改装模型/半截导入）不该让整个角色消失：报一次，之后不再解算
                if (!_rigWarned)
                {
                    _rigWarned = true;
                    Debug.LogError("[rig] 骨骼不全，停止解算: " + e.Message);
                }
                Ready = false;
            }
        }

        bool _rigWarned;

        protected virtual void PreApply(float dt, float speed, Vector3 modelVel) { }
        protected virtual void PostApply() { }

        protected static float Damp(float cur, float target, float rate, float dt)
            => Mathf.Lerp(cur, target, 1f - Mathf.Exp(-rate * dt));

        // 挥击时的躯干前倾：举械时略后仰，砸下去时前压
        float MeleeLean()
        {
            if (MeleeT < 0f) return 0f;
            float u = Mathf.Clamp01(MeleeT / MeleeDur);
            switch (MeleeStyle)
            {
                case 1: return 0.13f * Mathf.Sin(u * Mathf.PI);
                case 2:
                    if (u < 0.34f) return -0.06f * (u / 0.34f);
                    if (u < 0.62f) return Mathf.Lerp(-0.06f, 0.26f, (u - 0.34f) / 0.28f);
                    return Mathf.Lerp(0.26f, 0f, (u - 0.62f) / 0.38f);
                case 3:
                    if (u < 0.42f) return -0.10f * (u / 0.42f);
                    if (u < 0.70f) return Mathf.Lerp(-0.10f, 0.32f, (u - 0.42f) / 0.28f);
                    return Mathf.Lerp(0.32f, 0f, (u - 0.70f) / 0.30f);
                default: return 0.20f * Mathf.Sin(u * Mathf.PI);
            }
        }

        // 挥击躯干扭转：蓄力向右、出拳向左
        float MeleeTwist()
        {
            if (MeleeT < 0f) return 0f;
            float u = Mathf.Clamp01(MeleeT / MeleeDur);
            switch (MeleeStyle)
            {
                case 1:
                    if (u < 0.30f) return Mathf.Lerp(0f, -0.10f, u / 0.30f);
                    if (u < 0.58f) return Mathf.Lerp(-0.10f, 0.30f, (u - 0.30f) / 0.28f);
                    return Mathf.Lerp(0.30f, 0f, (u - 0.58f) / 0.42f);
                case 2:
                    if (u < 0.34f) return Mathf.Lerp(0f, -0.34f, Smooth(u / 0.34f));
                    if (u < 0.62f) return Mathf.Lerp(-0.34f, 0.26f, (u - 0.34f) / 0.28f);
                    return Mathf.Lerp(0.26f, 0f, (u - 0.62f) / 0.38f);
                case 3:
                    if (u < 0.42f) return Mathf.Lerp(0f, -0.62f, Smooth(u / 0.42f));
                    if (u < 0.70f) return Mathf.Lerp(-0.62f, 0.58f, (u - 0.42f) / 0.28f);
                    return Mathf.Lerp(0.58f, 0f, (u - 0.70f) / 0.30f);
                default:
                    if (u < 0.35f) return Mathf.Lerp(0f, 0.40f, u / 0.35f);
                    if (u < 0.70f) return Mathf.Lerp(0.40f, -0.52f, (u - 0.35f) / 0.35f);
                    return Mathf.Lerp(-0.52f, 0f, (u - 0.70f) / 0.30f);
            }
        }

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        static Quaternion Euler(Vector3 e)
            => Quaternion.Euler(e.x * Mathf.Rad2Deg, e.y * Mathf.Rad2Deg, e.z * Mathf.Rad2Deg);

        static Quaternion Axis(Vector3 axis, float rad)
            => Quaternion.AngleAxis(rad * Mathf.Rad2Deg, axis);

        // =========================================================== 姿态求解
        void Apply(float speed, Vector3 modelVel)
        {
            _computed.Clear();
            if (!_restBasis.ContainsKey(N_HIPS)) return;

            // ---- 骨盆：起伏 / 侧摆 / 左右扭转 ----
            float p = Phase;
            float lowPhase = _stance * 0.5f;
            float walkBob = 0.024f * Mathf.Cos(2f * Mathf.PI * (p - lowPhase));
            float runBob = -0.058f * Mathf.Cos(2f * Mathf.PI * (p - lowPhase));
            float hipBob = Mathf.Lerp(walkBob, runBob, _runW) * _gaitW;
            hipBob += -0.012f * _crouch;
            float sway = 0.028f * _gaitW * Mathf.Sin(p * 2f * Mathf.PI);
            float hipsYaw = -HipYawGain * _gaitW * Mathf.Cos(p * 2f * Mathf.PI);
            float hipsRoll = HipRollGain * _gaitW * Mathf.Sin(p * 2f * Mathf.PI);
            float breath = 0.012f * Mathf.Sin(_breathT * 1.6f);

            float drop = _crouch * 0.165f;
            var hipsOff = new Vector3(sway, hipBob - drop + breath * _crouch, -0.075f * _crouch);
            var D = Euler(new Vector3(_lean * 0.5f, hipsYaw, hipsRoll));

            SetHips(D * _restBasis[N_HIPS], hipsOff);

            // ---- 脊柱 / 胸 / 头 ----
            var chestDelta = Euler(new Vector3(_lean * 0.55f, -hipsYaw * 0.75f, -hipsRoll * 0.6f));
            float tw = MeleeTwist();
            if (tw != 0f) chestDelta = Axis(Vector3.up, tw) * chestDelta;

            for (int i = 0; i < 3; i++)
            {
                float f = (i + 1f) / 3f;
                var q = Quaternion.Slerp(Quaternion.identity, chestDelta, f);
                var gb = q * _restBasis[N_SPINE[i]];
                if (ExtraSpine != Vector3.zero)
                    gb = Euler(ExtraSpine * f) * gb;
                SetBasis(N_SPINE[i], gb);
            }

            var headDelta = Euler(new Vector3(
                -_lean * HeadStabilize + Mathf.Sin(p * 2f * Mathf.PI * 2f) * 0.012f * _gaitW,
                hipsYaw * 0.45f + HeadYawExtra,
                hipsRoll * 0.3f));
            if (ExtraHead != Vector3.zero)
                headDelta = headDelta * Euler(ExtraHead);

            var neckQ = Quaternion.Slerp(Quaternion.identity, headDelta, 0.45f);
            SetBasis(N_NECK, neckQ * _restBasis[N_NECK]);
            SetBasis(N_HEAD, headDelta * _restBasis[N_HEAD]);

            // ---- 腿 ----
            for (int side = 0; side < 2; side++)
                SolveLeg(side, side == 0 ? p : Mathf.Repeat(p + 0.5f, 1f), hipsOff, D);

            // ---- 手臂 ----
            for (int side = 0; side < 2; side++)
                SolveArm(side, side == 0 ? p : Mathf.Repeat(p + 0.5f, 1f), hipsOff, D, speed);

            PostApply();
        }

        void SetHips(Quaternion gbasis, Vector3 hipsOff)
        {
            var t = _bones[N_HIPS];
            var parent = _parents[N_HIPS];
            // 位置：模型空间里的偏移换算成世界坐标。t.position 是世界坐标 setter，
            // 不要再自己乘父节点的逆变换 —— 那是把局部坐标当地世界写，骨骼会飞出去。
            Vector3 world = Model.TransformPoint(_hipsOrigin + hipsOff);
            t.position = world;

            if (parent != null)
                t.localRotation = Quaternion.Inverse(parent.rotation) * (Model.rotation * gbasis);
            else
                t.localRotation = Model.rotation * gbasis;

            _computed[N_HIPS] = gbasis;
        }

        /// <summary>骨骼全局朝向（模型空间）→ 局部姿态。</summary>
        void SetBasis(string boneName, Quaternion gbasis)
        {
            if (!_bones.TryGetValue(boneName, out var t)) return;
            var parentGlobal = ParentBasis(boneName);
            t.localRotation = Quaternion.Inverse(parentGlobal) * gbasis;
            _computed[boneName] = gbasis;
        }

        Quaternion ParentBasis(string boneName)
        {
            var parent = _parents[boneName];
            if (parent == null) return Quaternion.identity;
            string pname = parent.name;
            if (_computed.TryGetValue(pname, out var q)) return q;
            if (_restBasis.TryGetValue(pname, out var r)) return r;
            return Quaternion.Inverse(Model.rotation) * parent.rotation;
        }

        static Quaternion Align(Vector3 from, Vector3 to)
            => Quaternion.FromToRotation(from.normalized, to.normalized);

        /// <summary>骨盆变换作用于任意静止点。</summary>
        Vector3 HipsPoint(Vector3 pt, Vector3 hipsOff, Quaternion D)
            => _hipsOrigin + hipsOff + D * (pt - _hipsOrigin);

        // ---------------------------------------------------------------- 腿 IK
        void SolveLeg(int side, float ph, Vector3 hipsOff, Quaternion D)
        {
            string footName = N_FOOT[side];
            Vector3 hipRoot = HipsPoint(_restOrigin[N_LEG[side]], hipsOff, D);

            float a = _stride * _stance * 0.5f * _gaitW * LegStrideScale[side];
            float stanceRatio = _stance;
            float fz = 0f, fy = 0f, pitch = 0f;

            if (ph < stanceRatio)
            {
                float u = ph / Mathf.Max(stanceRatio, 0.001f);
                fz = Mathf.Lerp(a, -a, u);
                fy = 0f;
                if (u < 0.18f) pitch = Mathf.Lerp(0.16f, 0f, u / 0.18f);
                else if (u > 0.72f) pitch = Mathf.Lerp(0f, -0.52f, (u - 0.72f) / 0.28f);
                else pitch = 0f;
            }
            else
            {
                float u = (ph - stanceRatio) / Mathf.Max(1f - stanceRatio, 0.001f);
                float e = u * u * (3f - 2f * u);
                fz = Mathf.Lerp(-a, a, e);
                float lift = Mathf.Lerp(FootLift.x, FootLift.y, _runW) * _gaitW * LegLiftScale[side];
                fy = lift * Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.75f));
                if (u < 0.35f) pitch = Mathf.Lerp(-0.52f, 0.22f, u / 0.35f);
                else pitch = Mathf.Lerp(0.22f, 0.16f, (u - 0.35f) / 0.65f);
            }
            pitch *= _gaitW;

            float crouchFwd = 0.02f * _crouch;
            float footX = _restOrigin[footName].x * (1f + 0.10f * _crouch);
            var contact = new Vector3(footX, 0f, fz * (1f - 0.55f * _crouch) + crouchFwd);
            var ankleLocal = new Vector3(0f, _ankleH, _restOrigin[footName].z);
            Vector3 ankle = contact + Axis(Vector3.right, -pitch) * ankleLocal;
            ankle.y += fy;

            // 双骨 IK（膝盖朝前）
            Vector3 mid = TwoBone(hipRoot, ankle,
                                  Vector3.Distance(_restOrigin[N_KNEE[side]], _restOrigin[N_LEG[side]]),
                                  Vector3.Distance(_restOrigin[footName], _restOrigin[N_KNEE[side]]),
                                  Vector3.forward);
            Vector3 thighDir = (mid - hipRoot).normalized;
            Vector3 shinDir = (ankle - mid).normalized;

            Vector3 restThigh = (_restOrigin[N_KNEE[side]] - _restOrigin[N_LEG[side]]).normalized;
            Vector3 restShin = (_restOrigin[footName] - _restOrigin[N_KNEE[side]]).normalized;

            SetBasis(N_LEG[side], Align(restThigh, thighDir) * _restBasis[N_LEG[side]]);
            SetBasis(N_KNEE[side], Align(restShin, shinDir) * _restBasis[N_KNEE[side]]);

            float toeOut = 0.06f * SideSign * (side == 0 ? 1f : -1f);
            var fb = Axis(Vector3.up, toeOut) * Axis(Vector3.right, -pitch) * _restBasis[footName];
            SetBasis(footName, fb);

            float toePitch = Mathf.Max(-pitch, 0f) * 0.65f;
            SetBasis(N_TOE[side], Axis(Vector3.right, -toePitch) * _restBasis[N_TOE[side]]);
        }

        /// <summary>双骨 IK：返回中间关节（膝/肘）位置。</summary>
        static Vector3 TwoBone(Vector3 root, Vector3 target, float l1, float l2, Vector3 pole)
        {
            Vector3 toT = target - root;
            float dist = Mathf.Clamp(toT.magnitude, 0.02f, l1 + l2 - 0.002f);
            Vector3 dir = toT.normalized;
            float cosA = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
            float ang = Mathf.Acos(cosA);
            Vector3 pv = pole - dir * Vector3.Dot(pole, dir);
            if (pv.sqrMagnitude < 0.0001f)
                pv = Vector3.Cross(dir, Vector3.right);
            pv = pv.normalized;
            return root + (dir * Mathf.Cos(ang) + pv * Mathf.Sin(ang)) * l1;
        }

        // ---------------------------------------------------------------- 手臂 IK
        protected virtual Vector3 HandOffset(int side, float ph)
        {
            float s = SideSign * (side == 0 ? 1f : -1f);
            float idle = Mathf.Sin(_idleT * 0.8f + side * 2f) * IdleAmp;
            float swing = -_swingAmp * Mathf.Cos(ph * 2f * Mathf.PI);
            var off = new Vector3(
                ArmSpread * s + 0.014f * Mathf.Sin(ph * 2f * Mathf.PI) * _gaitW * s - 0.018f * _runW * s,
                -ArmDrop + 0.125f * _crouch + idle + 0.135f * _runW,
                ArmFwd + swing + 0.20f * _crouch + 0.055f * _runW);

            if (MeleeStyle == 4) return GunHand(side);
            if (MeleeT < 0f) return off;

            float u = Mathf.Clamp01(MeleeT / MeleeDur);
            float crouchY = 0.125f * _crouch;
            if (MeleeStyle == 3)
            {
                if (side == 0)
                    return MeleeHand(3, u, SideSign) + new Vector3(0.20f * -SideSign, -0.02f + crouchY, -0.06f);
                return MeleeHand(3, u, s) + new Vector3(0f, crouchY, 0f);
            }
            if (side == 1)
                return MeleeHand(MeleeStyle, u, s) + new Vector3(0f, crouchY, 0f);
            return off;
        }

        // 持枪姿态：两只手往身体中线收，开火时整双手往后坐一点、往上抬一点
        Vector3 GunHand(int side)
        {
            float k = GunKick * GunKick;
            float back = -0.050f * k;
            float lift = 0.026f * k;
            float crouchY = 0.125f * _crouch;
            // 偏移量相对肩关节，肩本身在 ±0.19：右手要往身体中线收（-0.105），
            // 左手托护木（+0.145）。Godot 版是 +0.105 / -0.145（+X 朝左），
            // 换算到 Unity 必须两边都乘 SideSign —— 右手漏乘会送到身体外侧、
            // 两只手在胸前拧成麻花（截图里"装备姿势不对"就是这个）。
            if (side == 1)
                return new Vector3((0.105f + 0.012f * k) * SideSign, -0.110f + lift + crouchY, 0.395f + back);
            return new Vector3((-0.145f - 0.008f * k) * SideSign, -0.132f + lift * 0.85f + crouchY, 0.415f + back * 1.1f);
        }

        // 挥击时右手相对肩部的轨迹：每个风格一条独立曲线
        Vector3 MeleeHand(int style, float u, float s)
        {
            float ax = 0.052f * s;
            float ay = -ArmDrop;
            float az = ArmFwd;

            switch (style)
            {
                case 1:
                    if (u < 0.30f)
                    {
                        float k = Smooth(u / 0.30f);
                        ax = Mathf.Lerp(0.052f * s, 0.006f * s, k);
                        ay = Mathf.Lerp(-ArmDrop, -0.30f, k);
                        az = Mathf.Lerp(ArmFwd, ArmFwd - 0.30f, k);
                    }
                    else if (u < 0.58f)
                    {
                        float k = (u - 0.30f) / 0.28f; k *= k;
                        ax = Mathf.Lerp(0.006f * s, -0.042f * s, k);
                        ay = Mathf.Lerp(-0.30f, -0.265f, k);
                        az = Mathf.Lerp(ArmFwd - 0.30f, ArmFwd + 0.54f, k);
                    }
                    else
                    {
                        float k = Smooth((u - 0.58f) / 0.42f);
                        ax = Mathf.Lerp(-0.042f * s, 0.052f * s, k);
                        ay = Mathf.Lerp(-0.265f, -ArmDrop, k);
                        az = Mathf.Lerp(ArmFwd + 0.54f, ArmFwd, k);
                    }
                    break;
                case 2:
                    if (u < 0.34f)
                    {
                        float k = Smooth(u / 0.34f);
                        ax = Mathf.Lerp(0.052f * s, 0.02f * s, k);
                        ay = Mathf.Lerp(-ArmDrop, 0.335f, k);
                        az = Mathf.Lerp(ArmFwd, ArmFwd - 0.12f, k);
                    }
                    else if (u < 0.62f)
                    {
                        float k = (u - 0.34f) / 0.28f; k *= k;
                        ax = Mathf.Lerp(0.02f * s, -0.03f * s, k);
                        ay = Mathf.Lerp(0.335f, -0.56f, k);
                        az = Mathf.Lerp(ArmFwd - 0.12f, ArmFwd + 0.52f, k);
                    }
                    else
                    {
                        float k = Smooth((u - 0.62f) / 0.38f);
                        ax = Mathf.Lerp(-0.03f * s, 0.052f * s, k);
                        ay = Mathf.Lerp(-0.56f, -ArmDrop, k);
                        az = Mathf.Lerp(ArmFwd + 0.52f, ArmFwd, k);
                    }
                    break;
                case 3:
                    if (u < 0.42f)
                    {
                        float k = Smooth(u / 0.42f);
                        ax = Mathf.Lerp(0.052f * s, 0.40f * s, k);
                        ay = Mathf.Lerp(-ArmDrop, -ArmDrop + 0.30f, k);
                        az = Mathf.Lerp(ArmFwd, ArmFwd - 0.34f, k);
                    }
                    else if (u < 0.70f)
                    {
                        float k = (u - 0.42f) / 0.28f; k *= k;
                        ax = Mathf.Lerp(0.40f * s, -0.26f * s, k);
                        ay = Mathf.Lerp(-ArmDrop + 0.30f, -0.50f, k);
                        az = Mathf.Lerp(ArmFwd - 0.34f, ArmFwd + 0.60f, k);
                    }
                    else
                    {
                        float k = Smooth((u - 0.70f) / 0.30f);
                        ax = Mathf.Lerp(-0.26f * s, 0.052f * s, k);
                        ay = Mathf.Lerp(-0.50f, -ArmDrop, k);
                        az = Mathf.Lerp(ArmFwd + 0.60f, ArmFwd, k);
                    }
                    break;
                default:
                    if (u < 0.35f)
                    {
                        float k = u / 0.35f;
                        ax = Mathf.Lerp(0.052f * s, -0.34f, k);
                        ay = Mathf.Lerp(-ArmDrop, -0.10f, k);
                        az = Mathf.Lerp(ArmFwd, -0.22f, k);
                    }
                    else if (u < 0.70f)
                    {
                        float k = (u - 0.35f) / 0.35f;
                        ax = Mathf.Lerp(-0.34f, 0.06f, k);
                        ay = Mathf.Lerp(-0.10f, -0.28f, k);
                        az = Mathf.Lerp(-0.22f, 0.64f, k);
                    }
                    else
                    {
                        float k = (u - 0.70f) / 0.30f;
                        ax = Mathf.Lerp(0.06f, 0.052f * s, k);
                        ay = Mathf.Lerp(-0.28f, -ArmDrop, k);
                        az = Mathf.Lerp(0.64f, ArmFwd, k);
                    }
                    break;
            }
            return new Vector3(ax, ay, az);
        }

        void SolveArm(int side, float ph, Vector3 hipsOff, Quaternion D, float speed)
        {
            string armName = N_ARM[side];
            float s = SideSign * (side == 0 ? 1f : -1f);

            var chestBasis = _computed[N_SPINE[2]];
            Vector3 chestLocal = Quaternion.Inverse(_restBasis[N_SPINE[2]]) * (_restOrigin[armName] - _restOrigin[N_SPINE[2]]);
            Vector3 shoulder = HipsPoint(_restOrigin[N_SPINE[2]], hipsOff, D) + chestBasis * chestLocal;

            Vector3 hand = shoulder + HandOffset(side, ph);
            Vector3 pole = new Vector3(ArmPole.x * s, ArmPole.y - 0.35f * _runW, ArmPole.z + 0.5f * _runW);

            float l1 = Vector3.Distance(_restOrigin[N_FORE[side]], _restOrigin[armName]);
            float l2 = Vector3.Distance(_restOrigin[N_HAND[side]], _restOrigin[N_FORE[side]]);
            Vector3 mid = TwoBone(shoulder, hand, l1, l2, pole);

            Vector3 upperDir = (mid - shoulder).normalized;
            Vector3 foreDir = (hand - mid).normalized;
            Vector3 restUpper = (_restOrigin[N_FORE[side]] - _restOrigin[armName]).normalized;
            Vector3 restFore = (_restOrigin[N_HAND[side]] - _restOrigin[N_FORE[side]]).normalized;

            SetBasis(armName, Align(restUpper, upperDir) * _restBasis[armName]);
            SetBasis(N_FORE[side], Align(restFore, foreDir) * _restBasis[N_FORE[side]]);
        }

        // =========================================================== 挂点
        /// <summary>在指定手骨上建挂载点（武器/道具跟随手骨）。</summary>
        public Transform HandAttachment(int side = 1)
        {
            string nm = "HandAttach" + side;
            var t = transform.Find(nm);
            if (t != null) return t;

            if (!_bones.TryGetValue(N_HAND[side], out var hand)) return null;
            var go = new GameObject(nm);
            go.transform.SetParent(hand, false);
            // 挂点保持骨空间的恒等姿态：原版武器偏移（绕 Z -80°）就是按骨空间给的
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }
    }
}
