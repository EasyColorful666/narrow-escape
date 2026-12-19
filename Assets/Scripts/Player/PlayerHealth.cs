using NarrowEscape.AI;
using NarrowEscape.Items;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 健康系统（原 Godot 版 health.gd 的完整移植，思路照《僵尸毁灭工程》）。
    ///
    /// 核心是"总生命 + 分部位状态"双层结构：
    ///   · 每个部位有独立 HP，部位打废 → 该部位功能受损（腿瘸、手无力、头即死）
    ///   · 总生命由各部位伤害按倍率折算，是"你还能撑多久"的读数
    ///   · 出血按部位持续掉血容量，不止血会失血性休克
    ///   · 骨折（钝器重击才有概率）断腿移动速度腰斩
    ///   · 感染（被咬才感染）缓慢推进 → 发烧 → 死亡
    ///   · 疼痛即时反馈，高疼痛降低速度与瞄准稳定性
    ///   · 饥饿 / 口渴非常缓慢，为进食系统留接口
    ///
    /// 所有数值都以"每秒"为单位，方便直接乘 delta。
    /// </summary>
    public sealed class PlayerHealth : MonoBehaviour
    {
        public enum Part { Head = 0, Torso = 1, LArm = 2, RArm = 3, LLeg = 4, RLeg = 5 }
        public enum Kind { Blunt = 0, Cut = 1, Bite = 2, Bullet = 3 }

        public const int PartCount = 6;

        public static readonly string[] PartName = { "头部", "躯干", "左臂", "右臂", "左腿", "右腿" };
        public static readonly float[] PartMax = { 32f, 95f, 60f, 60f, 70f, 70f };
        // 部位伤害折算到总生命的倍率（爆头极其致命）
        public static readonly float[] PartVital = { 2.4f, 1f, 0.42f, 0.42f, 0.52f, 0.52f };

        // ---------------------------------------------------------- 调参
        public const float MaxHealth = 100f;
        public const float BleedClot = 0.0035f;      // 未处理伤口自然凝血速度
        public const float BloodLossScale = 0.55f;   // 失血速率 → 血容量掉速
        public const float Regen = 0.22f;            // 总生命自然恢复
        public const float RegenMinBlood = 65f;
        public const float PainDecay = 1.15f;
        public const float InfectionRate = 0.042f;
        public const float HungerRate = 0.020f;
        public const float ThirstRate = 0.030f;

        // ---------------------------------------------------------- 基础
        public float Health = MaxHealth;
        public float Blood = 100f;
        public float Pain;
        public float Infection;
        public float Hunger;        // 0 = 饱, 100 = 饿死
        public float Thirst;
        public bool IsDead;
        public string DeadCause = "";

        // ---------------------------------------------------------- 联机倒地 / 待救援
        public bool IsDowned;
        public float DownTimer;
        public float DownDuration = 40f;
        /// <summary>单机测试用：置真后不联机也会进倒地状态（正式逻辑看是否已连上联机房间）。</summary>
        public static bool ForceDownedForTest;
        public static bool AllowDowned =>
            (Net.NetManager.Instance != null && Net.NetManager.Instance.Connected) || ForceDownedForTest;

        public event System.Action DownedChanged;

        public readonly float[] PartHp = (float[])PartMax.Clone();
        public readonly float[] PartBleed = new float[PartCount];              // 每秒失血
        public readonly bool[] PartBandaged = new bool[PartCount];
        public readonly string[] PartBandageItem = new string[PartCount];
        public readonly bool[] PartFracture = new bool[PartCount];

        [Header("部位减免（由装备写入，0 = 裸奔）")]
        public float HeadResist, TorsoResist, HandsResist, LegResist;

        // 身体抗性（技能推进来）：越低越抗伤 / 越高越容易凝血
        public float InjuryMult = 1f;
        public float ClotMult = 1f;

        public event System.Action<int, float, int> Damaged;   // part, amount, kind
        public event System.Action<string> Died;
        public event System.Action Changed;                    // HUD 用
        public event System.Action<string> Message;

        float _sinceHit;
        bool _feverWarned;

        // =========================================================== 受伤入口
        /// <summary>通用受伤：装备减伤在"进伤口之前"折算，出血/疼痛/骨折都跟着变小。</summary>
        public void ApplyHit(int part, float amount, Kind kind)
        {
            if (IsDead || IsDowned) return;
            part = Mathf.Clamp(part, 0, PartCount - 1);

            float dmg = Mathf.Max(amount, 0f) * (1f - Mathf.Clamp(ResistOf(part), 0f, 0.75f));
            if (dmg <= 0f) return;

            PartHp[part] = Mathf.Max(PartHp[part] - dmg, -20f);
            Health = Mathf.Clamp(Health - dmg * PartVital[part], 0f, MaxHealth);
            Pain = Mathf.Clamp(Pain + dmg * 0.62f, 0f, 100f);
            _sinceHit = 0f;

            // 出血：切割与撕咬都出血，咬伤更猛且污染
            if (kind == Kind.Cut || kind == Kind.Bite)
            {
                float add = dmg * (kind == Kind.Bite ? 0.075f : 0.045f) * InjuryMult;
                PartBleed[part] = Mathf.Min(PartBleed[part] + add, 3.6f);
                PartBandaged[part] = false;
                PartBandageItem[part] = null;
            }
            if (kind == Kind.Bite)
            {
                Infection = Mathf.Clamp(Infection + 9f + Random.value * 7f, 0f, 100f);
                Message?.Invoke("被咬伤了 —— 伤口正在感染");
            }

            // 骨折：钝器重击（四肢才有）
            if (kind == Kind.Blunt && dmg >= 22f
                && (part == (int)Part.LLeg || part == (int)Part.RLeg
                    || part == (int)Part.LArm || part == (int)Part.RArm)
                && !PartFracture[part] && Random.value < 0.28f * InjuryMult)
            {
                PartFracture[part] = true;
                Message?.Invoke(PartName[part] + " 骨折了");
            }

            // 头打废 = 直接死
            if (part == (int)Part.Head && PartHp[part] <= 0f) { Die("头部重创"); return; }

            // 躯干打废 = 内出血
            if (part == (int)Part.Torso && PartHp[part] <= 0f)
            {
                PartBleed[(int)Part.Torso] = Mathf.Max(PartBleed[(int)Part.Torso], 1.6f);
                if (Health <= 0f) { Die("躯干重创"); return; }
            }

            Noise.Ping(transform.position, 6f, 0.5f);
            if (Health <= 0f) { Die("失血过多"); return; }

            Damaged?.Invoke(part, dmg, (int)kind);
            Changed?.Invoke();
        }

        /// <summary>兼容入口：0 头 / 1 躯干 / 2 手（旧的部位编号）。</summary>
        public void TakeDamage(float dmg, Vector3 from, bool bite = false, int part = 1)
        {
            int p = part == 0 ? (int)Part.Head : (part == 2 ? (Random.value > 0.5f ? (int)Part.LArm : (int)Part.RArm) : (int)Part.Torso);
            ApplyHit(p, dmg, bite ? Kind.Bite : Kind.Cut);
        }

        /// <summary>摔落：腿 + 躯干各摊一部分。</summary>
        public void ApplyFall(float dmg)
        {
            int leg = Random.value < 0.5f ? (int)Part.LLeg : (int)Part.RLeg;
            ApplyHit(leg, dmg * 0.7f, Kind.Blunt);
            ApplyHit((int)Part.Torso, dmg * 0.5f, Kind.Blunt);
        }

        float ResistOf(int part) => part switch
        {
            (int)Part.Head => HeadResist,
            (int)Part.Torso => TorsoResist,
            (int)Part.LArm or (int)Part.RArm => HandsResist,
            _ => LegResist,
        };

        // =========================================================== 治疗
        /// <summary>
        /// 用某件包扎用品处理指定部位。强度来自物品表：
        ///   1 碎布条（只能压住大半，还在渗，且容易感染）
        ///   2 纱布（彻底止血，回一点 HP）
        ///   3 绷带（彻底止血 + 回更多 HP + 压住感染）
        /// 物品扣除由 Inventory 负责 —— 这里只管伤情。
        /// </summary>
        public bool BandageWith(int part, string itemId)
        {
            if (IsDead || IsDowned) return false;
            part = Mathf.Clamp(part, 0, PartCount - 1);
            if (PartBleed[part] <= 0.02f)
            {
                Message?.Invoke(PartName[part] + " 没有需要处理的伤口");
                return false;
            }

            int power = ItemDb.BandageOf(itemId);
            if (power <= 0) return false;

            switch (power)
            {
                case 1:
                    PartBleed[part] = Mathf.Max(PartBleed[part] * 0.30f, 0.02f);
                    PartBandaged[part] = false;
                    Infection = Mathf.Clamp(Infection + 2.5f, 0f, 100f);
                    Message?.Invoke(PartName[part] + " 用碎布条压住了，但还在渗血");
                    break;
                case 2:
                    PartBleed[part] = 0f;
                    PartBandaged[part] = true;
                    PartHp[part] = Mathf.Min(PartHp[part] + 6f * Core.PlayerClass.MedicalMult, PartMax[part]);
                    Pain = Mathf.Max(Pain - 6f, 0f);
                    Message?.Invoke(PartName[part] + " 已用纱布包扎");
                    break;
                default:
                    PartBleed[part] = 0f;
                    PartBandaged[part] = true;
                    PartHp[part] = Mathf.Min(PartHp[part] + 12f * Core.PlayerClass.MedicalMult, PartMax[part]);
                    Infection = Mathf.Max(Infection - 7f * Core.PlayerClass.MedicalMult, 0f);
                    Pain = Mathf.Max(Pain - 10f, 0f);
                    Message?.Invoke(PartName[part] + " 已用绷带包扎，感染得到控制");
                    break;
            }

            PartBandageItem[part] = itemId;
            Changed?.Invoke();
            return true;
        }

        public void Splint(int part)
        {
            part = Mathf.Clamp(part, 0, PartCount - 1);
            if (!PartFracture[part]) return;
            PartFracture[part] = false;
            Message?.Invoke(PartName[part] + " 已固定");
            Changed?.Invoke();
        }

        public void Eat(float amount) { Hunger = Mathf.Max(Hunger - amount, 0f); Changed?.Invoke(); }
        public void Drink(float amount) { Thirst = Mathf.Max(Thirst - amount, 0f); Changed?.Invoke(); }

        // =========================================================== 查询
        public string PartStatus(int part)
        {
            var bits = new System.Collections.Generic.List<string>();
            if (PartFracture[part]) bits.Add("骨折");
            if (PartBleed[part] > 0.02f) bits.Add($"出血 {PartBleed[part]:F1}/s");
            if (PartBandaged[part])
            {
                string nm = string.IsNullOrEmpty(PartBandageItem[part]) ? "敷料" : ItemDb.NameOf(PartBandageItem[part]);
                bits.Add("已包扎·" + nm);
            }
            if (PartHp[part] <= 0f) bits.Add("失去功能");
            return bits.Count == 0 ? "正常" : string.Join(" · ", bits);
        }

        public float TotalBleed()
        {
            float s = 0f;
            for (int i = 0; i < PartCount; i++) s += PartBleed[i];
            return s;
        }

        public float PartFraction(int part) => Mathf.Clamp01(PartHp[part] / PartMax[part]);
        public float LegFraction() => Mathf.Min(PartFraction((int)Part.LLeg), PartFraction((int)Part.RLeg));
        public float ArmFraction() => Mathf.Max(PartFraction((int)Part.LArm), PartFraction((int)Part.RArm));

        public bool IsLimping =>
            PartFracture[(int)Part.LLeg] || PartFracture[(int)Part.RLeg] || LegFraction() < 0.45f;

        /// <summary>移动速度倍率：断腿 / 剧痛 / 失血 / 高烧。</summary>
        public float SpeedMult()
        {
            float m = 1f;
            if (PartFracture[(int)Part.LLeg] || PartFracture[(int)Part.RLeg]) m *= 0.48f;
            else if (LegFraction() < 0.45f) m *= 0.70f;
            if (Pain > 55f) m *= 0.86f;
            if (Blood < 55f) m *= Mathf.Lerp(0.72f, 1f, Mathf.Clamp01(Blood / 55f));
            if (Infection > 70f) m *= 0.90f;
            return Mathf.Clamp(m, 0.30f, 1f);
        }

        /// <summary>体力上限倍率。</summary>
        public float StaminaMult()
        {
            float m = 1f;
            if (Blood < 70f) m *= Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(Blood / 70f));
            if (Pain > 40f) m *= 0.85f;
            if (Infection > 50f) m *= 0.80f;
            return Mathf.Clamp(m, 0.35f, 1f);
        }

        /// <summary>近战伤害倍率（手臂废掉后挥不动）。</summary>
        public float MeleeMult()
        {
            float m = Mathf.Lerp(0.45f, 1f, ArmFraction());
            if (PartFracture[(int)Part.LArm] && PartFracture[(int)Part.RArm]) m *= 0.5f;
            return m;
        }

        public string[] StatusWords()
        {
            var outList = new System.Collections.Generic.List<string>();
            if (Infection > 0f) outList.Add(Infection < 55f ? "感染" : "高烧");
            if (TotalBleed() > 0.25f) outList.Add("出血");
            if (Pain > 45f) outList.Add("剧痛");
            if (IsLimping) outList.Add("跛行");
            if (Hunger > 60f) outList.Add("饥饿");
            if (Thirst > 60f) outList.Add("口渴");
            return outList.ToArray();
        }

        // =========================================================== 每帧
        void Update()
        {
            if (IsDead) return;
            float dt = Time.deltaTime;

            // 倒地：暂停伤情推进，只走救援倒计时；没人拉就真死
            if (IsDowned)
            {
                DownTimer -= dt;
                if (DownTimer <= 0f)
                {
                    IsDowned = false;
                    DieNow("伤重不治");
                }
                Changed?.Invoke();
                return;
            }

            _sinceHit += dt;

            // 出血 → 掉血容量
            float bleedSum = 0f;
            for (int i = 0; i < PartCount; i++)
            {
                if (PartBleed[i] <= 0f) continue;
                bleedSum += PartBleed[i];
                if (!PartBandaged[i])
                    PartBleed[i] = Mathf.Max(PartBleed[i] - BleedClot * dt * ClotMult, 0f);
            }
            if (bleedSum > 0f)
            {
                Blood = Mathf.Max(Blood - bleedSum * BloodLossScale * dt, 0f);
                Pain = Mathf.Min(Pain + bleedSum * 0.15f * dt, 100f);
            }

            Pain = Mathf.Max(Pain - PainDecay * dt, 0f);

            // 感染推进
            if (Infection > 0f)
            {
                Infection = Mathf.Min(Infection + InfectionRate * Core.PlayerClass.InfectionDecayMult * dt, 100f);
                if (Infection > 55f && !_feverWarned)
                {
                    _feverWarned = true;
                    Message?.Invoke("开始发烧……");
                }
                if (Infection >= 100f) { Die("感染发作"); return; }
            }

            // 饥饿 / 口渴
            Hunger = Mathf.Min(Hunger + HungerRate * dt, 100f);
            Thirst = Mathf.Min(Thirst + ThirstRate * dt, 100f);
            if (Thirst >= 100f || Hunger >= 100f) Health = Mathf.Max(Health - 0.6f * dt, 0f);

            // 自然恢复（没有活动性出血、血容量够）
            if (bleedSum <= 0f && Blood > RegenMinBlood && _sinceHit > 6f)
            {
                Health = Mathf.Min(Health + Regen * dt, MaxHealth);
                for (int i = 0; i < PartCount; i++)
                    PartHp[i] = Mathf.Min(PartHp[i] + Regen * 0.5f * dt, PartMax[i]);
            }

            if (Blood <= 0f) { Die("失血过多"); return; }
            if (Health <= 0f) { Die("伤重不治"); return; }

            Changed?.Invoke();
        }

        void Die(string cause)
        {
            if (IsDead) return;
            // 联机里非即死伤害先倒地，等队友来拉；爆头/感染发作/单机直接死
            if (!IsDowned && AllowDowned && cause != "头部重创" && cause != "感染发作")
            {
                EnterDowned();
                return;
            }
            DieNow(cause);
        }

        void DieNow(string cause)
        {
            if (IsDead) return;
            IsDowned = false;
            DownTimer = 0f;
            IsDead = true;
            DeadCause = cause;
            Health = 0f;
            Died?.Invoke(cause);
            Message?.Invoke("你死了 —— " + cause);
        }

        /// <summary>进入倒地等待救援（联机里由致命伤触发，也可以由测试直接调用）。</summary>
        public void EnterDowned()
        {
            if (IsDead || IsDowned) return;
            IsDowned = true;
            DownTimer = DownDuration;
            Health = Mathf.Max(Health, 1f);
            Pain = Mathf.Min(Pain + 20f, 100f);
            Message?.Invoke("你倒下了 —— 等队友靠近按住 E 拉起");
            DownedChanged?.Invoke();
            Changed?.Invoke();
        }

        /// <summary>被队友拉起：恢复部分生命并稳住伤势。</summary>
        public bool ReviveFromAlly(float hpFrac = 0.40f)
        {
            if (IsDead || !IsDowned) return false;
            IsDowned = false;
            DownTimer = 0f;
            Health = Mathf.Clamp(MaxHealth * hpFrac, 10f, MaxHealth);
            Blood = Mathf.Max(Blood, 55f);
            Pain = Mathf.Min(Pain, 35f);
            for (int i = 0; i < PartCount; i++)
            {
                PartBleed[i] = 0f;
                if (PartHp[i] < PartMax[i] * 0.25f) PartHp[i] = PartMax[i] * 0.25f;
            }
            Message?.Invoke("被队友拉了起来 —— 先别冲太快");
            DownedChanged?.Invoke();
            Changed?.Invoke();
            return true;
        }

        /// <summary>篝火旁休整：缓慢回血、缓解疼痛（由 BuildPiece 的篝火每帧喂）。</summary>
        public void RestHeal(float hpPerSec, float dt)
        {
            if (IsDead || IsDowned) return;
            Health = Mathf.Min(Health + hpPerSec * dt, MaxHealth);
            Pain = Mathf.Max(Pain - 0.8f * dt, 0f);
        }

        // =========================================================== 存档
        public float[] CopyPartHp() => (float[])PartHp.Clone();
        public float[] CopyPartBleed() => (float[])PartBleed.Clone();
        public bool[] CopyPartBandaged() => (bool[])PartBandaged.Clone();
        public bool[] CopyPartFracture() => (bool[])PartFracture.Clone();

        public void Restore(float hp, float blood, float pain, float infection, float hunger, float thirst,
                            float[] partHp, float[] partBleed, bool[] partBandaged, string[] partBandageItem,
                            bool[] partFracture)
        {
            Health = Mathf.Clamp(hp, 0f, MaxHealth);
            Blood = Mathf.Clamp(blood, 0f, 100f);
            Pain = Mathf.Clamp(pain, 0f, 100f);
            Infection = Mathf.Clamp(infection, 0f, 100f);
            Hunger = Mathf.Clamp(hunger, 0f, 100f);
            Thirst = Mathf.Clamp(thirst, 0f, 100f);
            for (int i = 0; i < PartCount; i++)
            {
                if (partHp != null && i < partHp.Length) PartHp[i] = partHp[i];
                if (partBleed != null && i < partBleed.Length) PartBleed[i] = partBleed[i];
                if (partBandaged != null && i < partBandaged.Length) PartBandaged[i] = partBandaged[i];
                if (partBandageItem != null && i < partBandageItem.Length) PartBandageItem[i] = partBandageItem[i];
                if (partFracture != null && i < partFracture.Length) PartFracture[i] = partFracture[i];
            }
            IsDead = false;
            IsDowned = false;
            DownTimer = 0f;
            _feverWarned = false;
            _sinceHit = 99f;
            Changed?.Invoke();
        }
    }
}
