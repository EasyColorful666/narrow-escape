using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Items
{
    public enum ItemCat { Material = 0, Medical, Food, Weapon, Gun, Ammo, Gear }

    /// <summary>近战/枪械参数。gun=true 时后面的枪械字段才有意义。</summary>
    public struct WeaponDef
    {
        public float Dmg, Range, Arc, Cooldown, Stamina, Bleed, BreakPower;
        public int Style;              // 0 拳 / 1 匕首 / 2 斧 / 3 锤 / 4 枪
        public bool Gun;
        public string Ammo;
        public int Mag;
        public float Reload;
        public float Spread;           // 散布半角（度）
        public int Pellets;
        public float Noise;            // 枪声半径（米）
        public float Recoil;
        public bool Auto;
        public float AdsZoom;          // 开镜后视场角相对平时的比例
        public bool AdsScope;
    }

    public sealed class ItemDef
    {
        public string Id;
        public string Name;
        public string Glyph;
        public string Desc;
        public ItemCat Cat;
        public float Weight;
        public int Stack = 1;
        public Vector2Int Size = Vector2Int.one;
        public Color Color = Color.gray;
        public int Bandage;            // 包扎强度 1 碎布 / 2 纱布 / 3 绷带
        public float Food, Drink, Stamina;
        public string Equip;           // head / torso / hands / back
        public float Resist;
        public int BagCols, BagRows;
        public bool HasWeapon;
        public WeaponDef Weapon;
    }

    /// <summary>
    /// 物品 / 配方表（原 Godot 版 item_db.gd 的移植）。
    /// 数据集中在这里，界面、掉宝、制作都查同一张表 —— 改一个数值只改一处。
    /// </summary>
    public static class ItemDb
    {
        public static readonly string[] CatName = { "材料", "医疗", "食物", "武器", "枪械", "弹药", "装备" };

        public static readonly Color[] CatColor =
        {
            new Color(0.55f, 0.55f, 0.50f),
            new Color(0.72f, 0.30f, 0.28f),
            new Color(0.55f, 0.62f, 0.36f),
            new Color(0.62f, 0.50f, 0.28f),
            new Color(0.42f, 0.50f, 0.62f),
            new Color(0.68f, 0.60f, 0.34f),
            new Color(0.44f, 0.58f, 0.50f),
        };

        static readonly Dictionary<string, ItemDef> Items = new Dictionary<string, ItemDef>();

        static ItemDb() { Build(); }

        static ItemDef Add(string id, string name, ItemCat cat, float w, int stack, string size,
                           string glyph, Color color, string desc)
        {
            var s = size.Split('x');
            var d = new ItemDef
            {
                Id = id, Name = name, Cat = cat, Weight = w, Stack = stack,
                Size = new Vector2Int(int.Parse(s[0]), int.Parse(s[1])),
                Glyph = glyph, Color = color, Desc = desc,
            };
            Items[id] = d;
            return d;
        }

        static void Build()
        {
            // ---------------------------------------------------------- 医疗
            Add("rag", "碎布条", ItemCat.Medical, 0.03f, 40, "1x1", "布", new Color(0.62f, 0.55f, 0.43f),
                "从衣物上撕下来的布条。能勉强压住渗血，但伤口容易感染。").Bandage = 1;
            Add("gauze", "纱布", ItemCat.Medical, 0.05f, 20, "1x1", "纱", new Color(0.86f, 0.86f, 0.79f),
                "干净的无菌纱布，能彻底止血并护住伤口。").Bandage = 2;
            Add("bandage", "绷带", ItemCat.Medical, 0.08f, 20, "1x1", "绷", new Color(0.90f, 0.83f, 0.68f),
                "专业绷带：止血、护伤，还能压住感染。").Bandage = 3;

            // ---------------------------------------------------------- 材料
            Add("cloth", "布", ItemCat.Material, 0.12f, 20, "1x1", "布", new Color(0.52f, 0.46f, 0.38f),
                "整块布料，是绷带的底子。");
            Add("plank", "木板", ItemCat.Material, 0.55f, 20, "2x1", "木", new Color(0.64f, 0.49f, 0.30f),
                "拆箱子拆出来的木板，能做武器、也能当燃料。");
            Add("scrap", "废铁", ItemCat.Material, 0.45f, 20, "1x1", "铁", new Color(0.50f, 0.52f, 0.54f),
                "从油桶和铁桶上撬下来的铁片，斧头和锤子的骨架。");
            Add("stone", "石头", ItemCat.Material, 0.60f, 20, "1x1", "石", new Color(0.53f, 0.53f, 0.49f),
                "沉甸甸的碎石，砸东西很趁手。");
            Add("nail", "钉子", ItemCat.Material, 0.02f, 60, "1x1", "钉", new Color(0.60f, 0.62f, 0.64f),
                "锈钉子。暂时只能当废料，以后建工事要用。");
            Add("tape", "胶带", ItemCat.Material, 0.10f, 10, "1x1", "胶", new Color(0.74f, 0.66f, 0.42f),
                "半卷胶带，黏性还行。");
            Add("wire", "铁丝", ItemCat.Material, 0.15f, 10, "1x1", "丝", new Color(0.56f, 0.57f, 0.59f),
                "一截铁丝，捆东西很结实。");
            Add("gunpowder", "火药", ItemCat.Material, 0.03f, 30, "1x1", "药", new Color(0.28f, 0.26f, 0.24f),
                "从哑弹里倒出来的黑火药，复装子弹全靠它。");

            // ---------------------------------------------------------- 食物
            Add("canned", "罐头", ItemCat.Food, 0.50f, 10, "1x1", "罐", new Color(0.66f, 0.42f, 0.32f),
                "标签早掉光了，闻起来还行。").Food = 45f;
            Add("biscuit", "饼干", ItemCat.Food, 0.20f, 10, "1x1", "饼", new Color(0.78f, 0.66f, 0.42f),
                "受潮的压缩饼干。").Food = 22f;
            Add("water", "矿泉水", ItemCat.Food, 0.60f, 6, "1x1", "水", new Color(0.40f, 0.62f, 0.70f),
                "半瓶水，瓶身被晒得发白。").Drink = 52f;
            var soda = Add("soda", "汽水", ItemCat.Food, 0.40f, 6, "1x1", "汽", new Color(0.68f, 0.36f, 0.28f),
                "没气了，但糖分和咖啡因还在。");
            soda.Drink = 30f; soda.Stamina = 25f;

            // ---------------------------------------------------------- 武器
            Add("dagger", "匕首", ItemCat.Weapon, 0.60f, 1, "2x2", "匕", new Color(0.66f, 0.68f, 0.70f),
                "轻快的小刀，出手快、伤口深。").ApplyWeapon(new WeaponDef
            {
                Dmg = 46f, Range = 2.05f, Arc = 52f, Cooldown = 0.42f, Stamina = 4.5f,
                Style = 1, Bleed = 3.2f, BreakPower = 0.6f
            });
            Add("axe", "斧头", ItemCat.Weapon, 2.40f, 1, "2x2", "斧", new Color(0.58f, 0.45f, 0.30f),
                "木板加废铁敲出来的斧头。劈箱子和劈脑袋都一样好使。").ApplyWeapon(new WeaponDef
            {
                Dmg = 58f, Range = 2.15f, Arc = 58f, Cooldown = 0.72f, Stamina = 9f,
                Style = 2, Bleed = 0.8f, BreakPower = 2.4f
            });
            Add("hammer", "石锤", ItemCat.Weapon, 3.10f, 1, "2x2", "锤", new Color(0.50f, 0.48f, 0.44f),
                "石头绑在木柄上。慢，但一下顶三下。").ApplyWeapon(new WeaponDef
            {
                Dmg = 78f, Range = 2.05f, Arc = 50f, Cooldown = 0.90f, Stamina = 12f,
                Style = 3, Bleed = 0f, BreakPower = 3f
            });

            // ---------------------------------------------------------- 枪械
            Add("pistol", "手枪", ItemCat.Gun, 1.05f, 1, "2x2", "枪", new Color(0.46f, 0.50f, 0.56f),
                "老式 9mm 手枪。后坐小、出手快，子弹到处都翻得到。").ApplyWeapon(new WeaponDef
            {
                Dmg = 34f, Range = 46f, Cooldown = 0.20f, Stamina = 2f, Style = 4, BreakPower = 0.5f,
                Gun = true, Ammo = "ammo_9mm", Mag = 12, Reload = 1.55f, Spread = 1.4f, Pellets = 1,
                Noise = 46f, Recoil = 1.5f, Auto = false, AdsZoom = 0.74f
            });
            Add("shotgun", "霰弹枪", ItemCat.Gun, 3.30f, 1, "2x3", "散", new Color(0.48f, 0.42f, 0.34f),
                "泵动霰弹枪。贴脸一枪能把人打成筛子，远了就只是响。").ApplyWeapon(new WeaponDef
            {
                Dmg = 17f, Range = 24f, Cooldown = 0.82f, Stamina = 5f, Style = 4, BreakPower = 1.5f,
                Gun = true, Ammo = "ammo_shell", Mag = 5, Reload = 2.55f, Spread = 6.5f, Pellets = 8,
                Noise = 58f, Recoil = 5.2f, Auto = false, AdsZoom = 0.84f
            });
            Add("m416", "M416", ItemCat.Gun, 3.35f, 1, "2x3", "突", new Color(0.42f, 0.44f, 0.40f),
                "5.56 口径的突击步枪，30 发弹匣、可全自动。压不住枪的话后三发全飞天。").ApplyWeapon(new WeaponDef
            {
                Dmg = 42f, Range = 88f, Cooldown = 0.115f, Stamina = 1.1f, Style = 4, BreakPower = 1f,
                Gun = true, Ammo = "ammo_556", Mag = 30, Reload = 2.45f, Spread = 1.1f, Pellets = 1,
                Noise = 68f, Recoil = 1.6f, Auto = true, AdsZoom = 0.42f, AdsScope = true
            });

            // ---------------------------------------------------------- 弹药
            Add("ammo_9mm", "9mm 子弹", ItemCat.Ammo, 0.012f, 60, "1x1", "弹", new Color(0.72f, 0.60f, 0.32f),
                "手枪弹。一小把就能撑一场硬仗。");
            Add("ammo_shell", "霰弹", ItemCat.Ammo, 0.05f, 24, "1x1", "散", new Color(0.74f, 0.36f, 0.26f),
                "红色塑料壳的 12 号霰弹。");
            Add("ammo_556", "5.56mm 子弹", ItemCat.Ammo, 0.012f, 60, "1x1", "五", new Color(0.64f, 0.56f, 0.34f),
                "步枪弹，瓶颈壳、比手枪弹细长一截。");

            // ---------------------------------------------------------- 装备
            var helmet = Add("helmet", "消防头盔", ItemCat.Gear, 1.10f, 1, "2x2", "盔", new Color(0.66f, 0.42f, 0.24f),
                "内衬还带着焦味。护住脑袋 —— 这里的爆头是真的一击必死。");
            helmet.Equip = "head"; helmet.Resist = 0.35f;
            var vest = Add("vest", "防刺背心", ItemCat.Gear, 2.80f, 1, "2x2", "甲", new Color(0.36f, 0.40f, 0.34f),
                "凯夫拉内胆，挡不住子弹，但能挡住啃咬和爪子。");
            vest.Equip = "torso"; vest.Resist = 0.30f;
            var gloves = Add("gloves", "工作手套", ItemCat.Gear, 0.20f, 1, "1x1", "套", new Color(0.60f, 0.52f, 0.38f),
                "厚皮手套。手被咬住的概率小一点，抓东西也稳。");
            gloves.Equip = "hands"; gloves.Resist = 0.25f;

            Bag("pack_small", "小型战术挎包", 0.80f, "2x2", "挎", new Color(0.52f, 0.48f, 0.36f),
                3, 4, "斜挎在肋下的小包，12 格（3×4）。装些药和零碎，跑起来不晃。");
            Bag("pack_portable", "便携背包", 1.20f, "2x2", "背", new Color(0.48f, 0.44f, 0.34f),
                4, 4, "双肩小背包，16 格（4×4）。日常搜刮最划算的一档。");
            Bag("pack_large", "突击背包", 1.80f, "2x3", "囊", new Color(0.42f, 0.46f, 0.40f),
                5, 8, "军用突击包，40 格（5×8）。搬家式搜刮，代价是它自己就占 2×3。");
        }

        static void Bag(string id, string name, float w, string size, string glyph, Color color,
                        int cols, int rows, string desc)
        {
            var d = Add(id, name, ItemCat.Gear, w, 1, size, glyph, color, desc);
            d.Equip = "back"; d.BagCols = cols; d.BagRows = rows;
        }

        static ItemDef ApplyWeapon(this ItemDef d, WeaponDef w)
        {
            d.HasWeapon = true;
            d.Weapon = w;
            return d;
        }

        // =========================================================== 查询
        public static bool Has(string id) => Items.ContainsKey(id);
        public static ItemDef Get(string id) => Items.TryGetValue(id, out var d) ? d : null;
        public static string NameOf(string id) => Get(id)?.Name ?? id;
        public static int StackOf(string id) => Get(id)?.Stack ?? 1;
        public static float WeightOf(string id) => Get(id)?.Weight ?? 0.1f;
        public static Vector2Int SizeOf(string id) => Get(id)?.Size ?? Vector2Int.one;
        public static Color ColorOf(string id) => Get(id)?.Color ?? Color.gray;
        public static string GlyphOf(string id) => Get(id)?.Glyph ?? "?";
        public static string DescOf(string id) => Get(id)?.Desc ?? "";
        public static bool IsGun(string id) => Get(id)?.HasWeapon == true && Get(id).Weapon.Gun;
        public static bool IsEquipment(string id) => !string.IsNullOrEmpty(Get(id)?.Equip);
        public static int BandageOf(string id) => Get(id)?.Bandage ?? 0;

        // =========================================================== 配方
        public struct Ingredient { public string Id; public int Count; }

        public sealed class Recipe
        {
            public string Out;
            public int Count = 1;
            public Ingredient[] Cost;
        }

        public static readonly List<Recipe> Recipes = new List<Recipe>
        {
            R("gauze", 1, ("rag", 2)),
            R("cloth", 1, ("rag", 3)),
            R("bandage", 1, ("gauze", 2), ("cloth", 1)),
            R("dagger", 1, ("scrap", 2), ("rag", 1)),
            R("axe", 1, ("plank", 2), ("scrap", 3)),
            R("hammer", 1, ("plank", 1), ("scrap", 2), ("stone", 3)),
            R("ammo_9mm", 10, ("gunpowder", 2), ("scrap", 1)),
            R("ammo_shell", 6, ("gunpowder", 3), ("scrap", 2), ("cloth", 1)),
            R("ammo_556", 12, ("gunpowder", 3), ("scrap", 2), ("nail", 2)),
            R("pistol", 1, ("scrap", 5), ("tape", 1), ("nail", 3)),
            R("shotgun", 1, ("scrap", 6), ("plank", 2), ("tape", 2)),
            R("gloves", 1, ("cloth", 2), ("tape", 1)),
            R("pack_small", 1, ("cloth", 3), ("rag", 4), ("tape", 2)),
            R("helmet", 1, ("scrap", 3), ("cloth", 1), ("tape", 1)),
            R("vest", 1, ("scrap", 4), ("cloth", 3), ("tape", 2)),
            R("pack_portable", 1, ("cloth", 5), ("rag", 5), ("tape", 3), ("nail", 2)),
            R("pack_large", 1, ("cloth", 6), ("rag", 6), ("tape", 3), ("nail", 4)),
            R("m416", 1, ("scrap", 8), ("plank", 2), ("tape", 3), ("wire", 3), ("nail", 6)),
        };

        static Recipe R(string outId, int count, params (string Id, int Count)[] cost)
        {
            var r = new Recipe { Out = outId, Count = count, Cost = new Ingredient[cost.Length] };
            for (int i = 0; i < cost.Length; i++)
                r.Cost[i] = new Ingredient { Id = cost[i].Id, Count = cost[i].Count };
            return r;
        }
    }
}
