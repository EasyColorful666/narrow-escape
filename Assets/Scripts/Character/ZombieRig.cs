using UnityEngine;

namespace NarrowEscape.Character
{
    /// <summary>
    /// 僵尸动画：复用人类 IK 骨架，只换一套风格参数 + 攻击/受击叠加层。
    ///
    /// 僵尸的"读感"来自这几件事，而不是换一套骨骼：
    ///   * 步频慢、支撑相长（几乎一直有只脚在地上拖）
    ///   * 驼背（脊柱逐节前倾）、头低垂并歪向一侧
    ///   * 双臂前伸不摆动，一脚拖着走（leg_lift_scale 不对称）
    ///   * 左右摇晃幅度大，重心不稳
    /// </summary>
    public sealed class ZombieRig : HumanoidRig
    {
        const float AtkWindup = 0.40f;
        const float AtkHit = 0.52f;
        const float AtkRecover = 0.82f;

        /// <summary>0 游荡 / 1 追击，手臂前伸幅度。</summary>
        public float Aggression;

        public System.Action AttackHit;

        float _atkT = -1f;
        bool _hitSent;
        float _stagger;

        protected override void OnSetupDone()
        {
            CadenceSlow = 1.60f;
            CadenceFast = 2.65f;
            StanceWalk = 0.70f;
            StanceRun = 0.56f;
            ArmSwingGain = 0.026f;
            LeanGain = 0.055f;
            LeanMax = 0.30f;
            // arm_* 是相对"肩关节"的偏移。肩本身已在 x=±0.19，
            // 所以 spread 取负值才能让双手收到身体前方，而不是向两侧张开。
            ArmDrop = 0.26f;
            ArmFwd = 0.46f;
            ArmSpread = -0.05f;
            ArmPole = new Vector3(0.55f, -0.60f, -0.50f);
            FootLift = new Vector2(0.042f, 0.095f);
            IdleAmp = 0.02f;
            ExtraSpine = new Vector3(0.40f, 0f, 0.10f);
            ExtraHead = new Vector3(0.19f, 0.12f, 0.16f);
            HeadStabilize = 0.18f;
            HipRollGain = 0.13f;
            HipYawGain = 0.06f;
            LegStrideScale = new[] { 1f, 0.80f };
            LegLiftScale = new[] { 1f, 0.52f };
        }

        // 攻击（AI 在进入攻击距离时调用）
        public void StartAttack()
        {
            _atkT = 0f;
            _hitSent = false;
        }

        public bool IsAttacking => _atkT >= 0f;

        /// <summary>受击：短暂后仰 + 头甩。</summary>
        public void Stagger(float strength = 1f) => _stagger = Mathf.Clamp(_stagger + strength, 0f, 1.4f);

        protected override void PreApply(float dt, float speed, Vector3 modelVel)
        {
            if (_atkT >= 0f)
            {
                _atkT += dt;
                if (!_hitSent && _atkT >= AtkHit)
                {
                    _hitSent = true;
                    AttackHit?.Invoke();
                }
                if (_atkT > AtkRecover) _atkT = -1f;
            }

            _stagger = Mathf.Max(_stagger - dt * 3.2f, 0f);

            float atkLean = 0f;
            if (_atkT >= 0f)
                atkLean = 0.34f * CurveAtk(_atkT, AtkHit - 0.08f, AtkRecover);
            LeanExtra = atkLean - 0.45f * _stagger;

            HeadYawExtra = 0.10f * Mathf.Sin(_idleT * 0.7f) + 0.22f * _stagger;
            // 追击时前伸更多
            ArmFwd = 0.40f + 0.12f * Aggression;
        }

        // 攻击曲线：抬臂 → 挥下 → 收回
        static float CurveAtk(float t, float peak, float end)
        {
            if (t < peak * 0.5f)
            {
                float u = t / Mathf.Max(peak * 0.5f, 0.01f);
                return -(1f - (u * u * (3f - 2f * u)));   // 抬手时躯干略后仰
            }
            float u2 = Mathf.Clamp01((t - peak * 0.5f) / Mathf.Max(peak * 0.5f, 0.01f));
            float v = 1f - Mathf.Clamp01((t - peak) / Mathf.Max(end - peak, 0.01f));
            return t < peak ? u2 : v;
        }

        protected override Vector3 HandOffset(int side, float ph)
        {
            var b = base.HandOffset(side, ph);
            float s = SideSign * (side == 0 ? 1f : -1f);

            // 飘摇：手臂随身体不规则晃
            b.y -= 0.025f * Mathf.Sin(_idleT * 1.7f + side * 1.9f);
            b.z += 0.045f * Mathf.Sin(_idleT * 1.13f + side * 2.7f);
            b.x += 0.02f * s * Mathf.Sin(_idleT * 0.9f);

            if (_atkT >= 0f)
            {
                float t = _atkT + (side == 1 ? 0.03f : 0f);   // 右手领先一点，像单臂横抓
                float restSpread = ArmSpread, restDrop = ArmDrop, restFwd = ArmFwd;
                const float wSpread = 0.20f, wDrop = 0.02f, wFwd = -0.08f;
                const float sSpread = 0.02f, sDrop = 0.10f, sFwd = 0.60f;
                float spread, drop, fwd;
                if (t < AtkWindup)
                {
                    float u = t / AtkWindup; u = u * u * (3f - 2f * u);
                    spread = Mathf.Lerp(restSpread, wSpread, u);
                    drop = Mathf.Lerp(restDrop, wDrop, u);
                    fwd = Mathf.Lerp(restFwd, wFwd, u);
                }
                else if (t < AtkHit)
                {
                    float u = (t - AtkWindup) / (AtkHit - AtkWindup); u *= u;
                    spread = Mathf.Lerp(wSpread, sSpread, u);
                    drop = Mathf.Lerp(wDrop, sDrop, u);
                    fwd = Mathf.Lerp(wFwd, sFwd, u);
                }
                else
                {
                    float u = Mathf.Clamp01((t - AtkHit) / (AtkRecover - AtkHit));
                    u = u * u * (3f - 2f * u);
                    spread = Mathf.Lerp(sSpread, restSpread, u);
                    drop = Mathf.Lerp(sDrop, restDrop, u);
                    fwd = Mathf.Lerp(sFwd, restFwd, u);
                }
                b.x = spread * s;
                b.y = -drop;
                b.z = fwd;
            }
            return b;
        }
    }
}
