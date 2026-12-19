using System.Collections.Generic;
using NarrowEscape.Items;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 玩家的背包 + 装备 + 快捷栏 + 弹匣（原 Godot 版 player.gd 里那部分职责拆出来）。
    ///
    /// 关键设计：快捷栏只存 id，弹药消耗记在"这把枪的弹匣"上而不是物品堆里 ——
    /// 这样换枪再换回来，弹匣里剩几发还是几发，符合直觉。
    /// </summary>
    public sealed class PlayerInventory : MonoBehaviour
    {
        public const int HotbarSlots = 6;

        public readonly Inventory Bag = new Inventory(true);
        public readonly Dictionary<string, int> Mags = new Dictionary<string, int>();

        public string[] EquipSlot = new string[4];   // head / torso / hands / back
        public int HotbarIndex;
        public string CurrentId => HotbarIndex >= 0 && HotbarIndex < HotbarSlots ? Bag.Hotbar[HotbarIndex] : null;

        public event System.Action Changed;

        /// <summary>外部（搜刮窗口等）直接改 Bag 之后，让订阅者刷新一次。</summary>
        public void NotifyChanged() => Changed?.Invoke();

        void Awake()
        {
            Bag.Changed += () => Changed?.Invoke();
        }

        // ---------------------------------------------------------- 快捷栏
        public void SelectSlot(int i)
        {
            if (i < 0 || i >= HotbarSlots) return;
            HotbarIndex = i;
            Changed?.Invoke();
        }

        public void CycleSlot(int dir)
        {
            HotbarIndex = (HotbarIndex + dir + HotbarSlots) % HotbarSlots;
            Changed?.Invoke();
        }

        public ItemDef CurrentWeapon
        {
            get
            {
                var id = CurrentId;
                if (string.IsNullOrEmpty(id)) return null;
                var d = ItemDb.Get(id);
                if (d == null || !d.HasWeapon) return null;
                return Bag.CountOf(id) > 0 ? d : null;
            }
        }

        // ---------------------------------------------------------- 弹药
        public int RoundsOf(string gunId, ItemDef def)
        {
            if (def == null || !def.Weapon.Gun) return 0;
            if (!Mags.TryGetValue(gunId, out int n))
            {
                n = Mathf.Min(def.Weapon.Mag, Bag.CountOf(def.Weapon.Ammo));
                if (n > 0) Bag.Remove(def.Weapon.Ammo, n);
                Mags[gunId] = n;
            }
            return n;
        }

        public void SetRounds(string gunId, int n) => Mags[gunId] = Mathf.Clamp(n, 0, 999);

        public int Reload(string gunId, ItemDef def)
        {
            if (def == null || !def.Weapon.Gun) return 0;
            int cur = Mags.TryGetValue(gunId, out var c) ? c : 0;
            int need = def.Weapon.Mag - cur;
            if (need <= 0) return 0;
            int have = Bag.CountOf(def.Weapon.Ammo);
            int take = Mathf.Min(need, have);
            if (take <= 0) return 0;
            Bag.Remove(def.Weapon.Ammo, take);
            Mags[gunId] = cur + take;
            Changed?.Invoke();
            return take;
        }

        // ---------------------------------------------------------- 装备
        public bool Equip(string id)
        {
            var def = ItemDb.Get(id);
            if (def == null || string.IsNullOrEmpty(def.Equip)) return false;
            if (Bag.CountOf(id) <= 0) return false;

            int slot = SlotIndex(def.Equip);
            if (slot < 0) return false;

            // 先把旧的换回背包（如果背包塞不下就不换，避免吞装备）
            string old = EquipSlot[slot];
            if (!string.IsNullOrEmpty(old))
            {
                Bag.Remove(id, 1);
                if (Bag.Add(old, 1) > 0)
                {
                    Bag.Add(id, 1);
                    return false;
                }
            }
            else
            {
                Bag.Remove(id, 1);
            }

            EquipSlot[slot] = id;
            ApplyEquipment();
            Changed?.Invoke();
            return true;
        }

        public bool Unequip(int slot)
        {
            if (slot < 0 || slot >= 4) return false;
            string id = EquipSlot[slot];
            if (string.IsNullOrEmpty(id)) return false;
            if (Bag.Add(id, 1) > 0) return false;
            EquipSlot[slot] = null;
            ApplyEquipment();
            Changed?.Invoke();
            return true;
        }

        static int SlotIndex(string slot) => slot switch
        {
            "head" => 0, "torso" => 1, "hands" => 2, "back" => 3, _ => -1
        };

        public void ApplyEquipment()
        {
            float head = 0f, torso = 0f, hands = 0f;
            int bagC = 0, bagR = 0;

            foreach (var id in EquipSlot)
            {
                if (string.IsNullOrEmpty(id)) continue;
                var d = ItemDb.Get(id);
                if (d == null) continue;
                switch (d.Equip)
                {
                    case "head": head = d.Resist; break;
                    case "torso": torso = d.Resist; break;
                    case "hands": hands = d.Resist; break;
                    case "back": bagC = d.BagCols; bagR = d.BagRows; break;
                }
            }

            var hp = GetComponent<PlayerHealth>();
            if (hp != null)
            {
                hp.HeadResist = head;
                hp.TorsoResist = torso;
                hp.HandsResist = hands;
            }

            // 换包：装不下的东西掉在地上（这里简化成"直接丢弃并提示"）
            if (bagC != Bag.BagCols || bagR != Bag.BagRows)
            {
                var dropped = Bag.SetBag(bagC, bagR);
                foreach (var d in dropped)
                    Debug.Log($"[item] 背包换小，{ItemDb.NameOf(d.Id)}×{d.Count} 掉了");
            }
        }

        // ---------------------------------------------------------- 制作
        public string Craft(int recipeIndex)
        {
            if (recipeIndex < 0 || recipeIndex >= ItemDb.Recipes.Count) return "没有这个配方";
            var r = ItemDb.Recipes[recipeIndex];

            foreach (var c in r.Cost)
                if (Bag.CountOf(c.Id) < c.Count) return "材料不够：" + ItemDb.NameOf(c.Id);

            foreach (var c in r.Cost)
                Bag.Remove(c.Id, c.Count);
            int left = Bag.Add(r.Out, r.Count);
            if (left > 0) Bag.Add(r.Out, r.Count - left);
            Changed?.Invoke();
            return "";
        }
    }
}
