using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Player
{
    /// <summary>
    /// 身体技能（原 Godot 版 skills.gd 的移植）。
    ///
    /// 七项，全部"用出来"才会涨（僵尸毁灭工程那套：不做属性点分配，靠行为累计）：
    ///   melee 近战 / gun 射击 / stealth 潜行 —— 各 10 级
    ///   strength 力量 / athletics 运动 / crafting 制作 / resilience 抗性 —— 各 20 级
    ///
    /// 两条升级曲线，因为"满级要多久"完全不是一回事：
    ///   10 级：needed = 70 * 1.42^lv
    ///   20 级：needed = 60 * 1.14^lv    （用 1.42 的话最后一级要 5 万经验，练不满）
    ///
    /// 加成一律"读等级现算"，不缓存乘数：改数值只要动这里，存档只存 xp。
    /// </summary>
    public sealed class Skills : MonoBehaviour
    {
        public const int MaxLevel = 10;
        public const int MaxLevelLong = 20;

        public static readonly string[] Ids =
        {
            "melee", "gun", "stealth", "strength", "athletics", "crafting", "resilience",
        };

        public static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["melee"] = "近战",
            ["gun"] = "射击",
            ["stealth"] = "潜行",
            ["strength"] = "四肢力量",
            ["athletics"] = "运动能力",
            ["crafting"] = "物资制作",
            ["resilience"] = "身体抗性",
        };

        static readonly HashSet<string> LongIds = new HashSet<string>
        {
            "strength", "athletics", "crafting", "resilience",
        };

        const float BaseXp = 70f, Growth = 1.42f;
        const float BaseXpLong = 60f, GrowthLong = 1.14f;

        readonly Dictionary<string, float> _xp = new Dictionary<string, float>();
        readonly Dictionary<string, int> _levels = new Dictionary<string, int>();

        public event System.Action<string, int> Leveled;   // id, 新等级

        void Awake() { ResetAll(); }

        public void ResetAll()
        {
            for (int i = 0; i < Ids.Length; i++)
            {
                _xp[Ids[i]] = 0f;
                _levels[Ids[i]] = 0;
            }
        }

        // ---------------------------------------------------------- 经验
        public static int MaxLevelOf(string id) => LongIds.Contains(id) ? MaxLevelLong : MaxLevel;

        public static float Needed(int lv, string id)
        {
            int cap = MaxLevelOf(id);
            lv = Mathf.Clamp(lv, 0, cap);
            return LongIds.Contains(id)
                ? BaseXpLong * Mathf.Pow(GrowthLong, lv)
                : BaseXp * Mathf.Pow(Growth, lv);
        }

        public int LevelOf(string id) => _levels.TryGetValue(id, out var lv) ? lv : 0;

        public float XpInto(string id)
        {
            int lv = LevelOf(id);
            float used = 0f;
            for (int i = 0; i < lv; i++) used += Needed(i, id);
            _xp.TryGetValue(id, out var total);
            return Mathf.Max(total - used, 0f);
        }

        public float Progress(string id)
        {
            if (LevelOf(id) >= MaxLevelOf(id)) return 1f;
            return Mathf.Clamp01(XpInto(id) / Mathf.Max(Needed(LevelOf(id), id), 0.001f));
        }

        /// <summary>加经验，返回这次升了几级。</summary>
        public int AddXp(string id, float amount)
        {
            if (amount <= 0f || !_xp.ContainsKey(id)) return 0;
            int before = LevelOf(id);
            if (before >= MaxLevelOf(id)) return 0;

            _xp[id] += amount;
            Recalc();

            int after = LevelOf(id);
            if (after <= before) return 0;
            Leveled?.Invoke(id, after);
            return after - before;
        }

        void Recalc()
        {
            for (int i = 0; i < Ids.Length; i++)
            {
                string id = Ids[i];
                float left = _xp[id];
                int cap = MaxLevelOf(id);
                int lv = 0;
                while (lv < cap && left >= Needed(lv, id))
                {
                    left -= Needed(lv, id);
                    lv++;
                }
                _levels[id] = lv;
            }
        }

        public int TotalLevels()
        {
            int n = 0;
            for (int i = 0; i < Ids.Length; i++) n += LevelOf(Ids[i]);
            return n;
        }

        // ---------------------------------------------------------- 战斗三项
        /// <summary>近战伤害：每级 +5%（10 级 1.5 倍）。</summary>
        public float MeleeMult() => 1f + 0.05f * LevelOf("melee");

        /// <summary>枪械散布/后坐：每级 -3.5%（10 级 -35%）。</summary>
        public float GunAimMult() => Mathf.Clamp(1f - 0.035f * LevelOf("gun"), 0.55f, 1f) * NarrowEscape.Core.PlayerClass.GunMult;

        /// <summary>动静（脚步/挥砍/枪声的传播半径）：每级 -4%，最低留 60%。</summary>
        public float NoiseMult() => Mathf.Clamp(1f - 0.04f * LevelOf("stealth"), 0.60f, 1f);

        // ---------------------------------------------------------- 力量
        public float CarryBonus() => 1.2f * LevelOf("strength");
        public float OverweightThresholdMult() => 1f + 0.02f * LevelOf("strength");
        public float SprintMult() => 1f + 0.01f * LevelOf("strength");
        public float JumpMult() => 1f + 0.006f * LevelOf("strength");

        // ---------------------------------------------------------- 运动
        public float StaminaMaxMult() => 1f + 0.02f * LevelOf("athletics");
        public float StaminaRegenMult() => 1f + 0.02f * LevelOf("athletics");
        public float JumpStaminaMult() => Mathf.Clamp(1f - 0.02f * LevelOf("athletics"), 0.55f, 1f);

        // ---------------------------------------------------------- 其它
        public float MaterialSave() => Mathf.Clamp(0.02f * LevelOf("crafting"), 0f, 0.5f);

        public float BleedDecayMult() => 1f + 0.02f * LevelOf("resilience");
        public float InjuryChanceMult() => Mathf.Clamp(1f - 0.02f * LevelOf("resilience"), 0.55f, 1f);

        // ---------------------------------------------------------- 文案
        public string EffectText(string id)
        {
            int lv = LevelOf(id);
            switch (id)
            {
                case "melee": return "近战伤害 +" + Mathf.RoundToInt(5f * lv) + "%";
                case "gun": return "散布与后坐 -" + Mathf.RoundToInt(3.5f * lv) + "%";
                case "stealth": return "动静 -" + Mathf.RoundToInt(4f * lv) + "%";
                case "strength":
                    return "负重 +" + (1.2f * lv).ToString("F1") + " kg · 超重阈值 +" + 2 * lv
                           + "% · 冲刺 +" + lv + "% · 跳跃 +" + Mathf.RoundToInt(0.6f * lv) + "%";
                case "athletics":
                    return "体力上限 +" + 2 * lv + "% · 恢复 +" + 2 * lv + "% · 跳跃耗体 -" + 2 * lv + "%";
                case "crafting": return "制作省料 " + Mathf.RoundToInt(100f * MaterialSave()) + "%";
                case "resilience": return "止血快 " + 2 * lv + "% · 骨折概率 -" + 2 * lv + "%";
            }
            return "";
        }

        public static string DescOf(string id)
        {
            switch (id)
            {
                case "melee": return "挥中、补刀都会涨。等级越高，一刀越重。";
                case "gun": return "开枪与命中累积。等级越高，散布和后坐越小。";
                case "stealth": return "蹲着走路累积。等级越高，脚步和挥砍声传得越近。";
                case "strength": return "搬重物、冲刺、起跳累积。等级越高，背得越多、跑得越快、跳得越高。";
                case "athletics": return "跑动和跳跃累积。等级越高，体力越多、回得越快、起跳越省力。";
                case "crafting": return "每做成一件东西累积。等级越高，同样的配方越省材料。";
                case "resilience": return "挨打累积。等级越高，流血止得越快，骨折概率越低。";
            }
            return "";
        }

        // ---------------------------------------------------------- 存档
        public float[] Export()
        {
            var arr = new float[Ids.Length];
            for (int i = 0; i < Ids.Length; i++) arr[i] = _xp[Ids[i]];
            return arr;
        }

        public void Restore(float[] arr)
        {
            ResetAll();
            if (arr == null) return;
            for (int i = 0; i < Ids.Length && i < arr.Length; i++)
                _xp[Ids[i]] = Mathf.Max(arr[i], 0f);
            Recalc();
        }

        public string Summary()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Ids.Length; i++)
            {
                if (i > 0) sb.Append(" · ");
                sb.Append(Names[Ids[i]]).Append(LevelOf(Ids[i]));
            }
            return sb.ToString();
        }
    }
}
