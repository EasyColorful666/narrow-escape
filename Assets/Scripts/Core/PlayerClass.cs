using NarrowEscape.Items;
using UnityEngine;

namespace NarrowEscape.Core
{
    public enum PlayerClassId { Doctor = 0, Engineer = 1, Gunner = 2 }

    /// <summary>
    /// 开局职业（只读静态表 + 当前生效职业）。
    ///   Selected —— 主菜单选的职业，新一局开始时写入 Current；
    ///   Current  —— 这一局实际生效的职业（读档时从存档恢复）。
    /// 加成一律"读 Current 现算"，不缓存乘数，改数值不用动存档。
    /// </summary>
    public static class PlayerClass
    {
        public static readonly PlayerClassId[] All =
        {
            PlayerClassId.Doctor, PlayerClassId.Engineer, PlayerClassId.Gunner,
        };

        public static PlayerClassId Selected = PlayerClassId.Doctor;
        public static PlayerClassId Current = PlayerClassId.Doctor;

        public static string NameOf(PlayerClassId id)
        {
            switch (id)
            {
                case PlayerClassId.Doctor: return "医生";
                case PlayerClassId.Engineer: return "工程师";
                default: return "枪手";
            }
        }

        public static string DescOf(PlayerClassId id)
        {
            switch (id)
            {
                case PlayerClassId.Doctor:
                    return "包扎回复 +35% · 感染推进 -20% · 拉起队友快 40% · 开局带纱布×4、绷带×2";
                case PlayerClassId.Engineer:
                    return "建造省料 25%（工作台旁可叠加到 44%）· 开局带废铁×6、木板×4、胶带×2、钉子×4";
                default:
                    return "枪械散布与后坐 -20% · 开局带手枪与 24 发 9mm 子弹";
            }
        }

        public static PlayerClassId Next(PlayerClassId id)
        {
            int i = System.Array.IndexOf(All, id);
            return All[(i + 1 + All.Length) % All.Length];
        }

        public static void SetCurrent(int idx)
        {
            Current = All[Mathf.Clamp(idx, 0, All.Length - 1)];
        }

        // ---------------------------------------------------------- 加成（读 Current 现算）
        public static float MedicalMult => Current == PlayerClassId.Doctor ? 1.35f : 1f;
        public static float InfectionDecayMult => Current == PlayerClassId.Doctor ? 0.80f : 1f;
        public static float ReviveTimeMult => Current == PlayerClassId.Doctor ? 0.60f : 1f;
        public static float BuildCostMult => Current == PlayerClassId.Engineer ? 0.75f : 1f;
        public static float GunMult => Current == PlayerClassId.Gunner ? 0.80f : 1f;

        /// <summary>新一局的开局物资（读档不补发）。</summary>
        public static void GiveStarterKit(PlayerInventory pack)
        {
            if (pack == null) return;
            switch (Current)
            {
                case PlayerClassId.Doctor:
                    pack.Bag.Add("gauze", 4);
                    pack.Bag.Add("bandage", 2);
                    pack.Bag.Add("cloth", 2);
                    break;
                case PlayerClassId.Engineer:
                    pack.Bag.Add("scrap", 6);
                    pack.Bag.Add("plank", 4);
                    pack.Bag.Add("tape", 2);
                    pack.Bag.Add("nail", 4);
                    break;
                default:
                    pack.Bag.Add("pistol", 1);
                    pack.Bag.Add("ammo_9mm", 24);
                    break;
            }
            pack.NotifyChanged();
        }
    }
}
