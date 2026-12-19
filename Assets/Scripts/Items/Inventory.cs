using System;
using System.Collections.Generic;
using UnityEngine;

namespace NarrowEscape.Items
{
    public sealed class ItemStack
    {
        public string Id;
        public int Count;
        public Vector2Int Pos;
        public int Region;      // 0 身上 / 1 背包
    }

    /// <summary>
    /// 背包模型（原 Godot 版 inventory.gd 的移植）。
    ///
    /// 两套规则并存：
    ///   · 固定格子 —— 物品有实际占格（木板 2×1、武器 2×2），放不下就是放不下；
    ///   · 重量软上限 —— 超重不禁止捡，但拖慢移动、加快掉体力。
    /// 两个格区：区 0 身上 6×5，区 1 背包（3×4 / 4×4 / 5×8，由装备决定，没包就没这一区）。
    /// 快捷栏只存 id，物品本体仍在格子里，所以快捷栏是背包的一部分而不是第二个背包。
    /// </summary>
    public sealed class Inventory
    {
        public const int Cols = 6;
        public const int Rows = 5;
        public const float BaseWeight = 26f;
        public const float OverweightSlow = 0.55f;
        public const int HotbarSlots = 6;

        public static readonly (string Id, int Count)[] StartItems =
        {
            ("dagger", 1), ("rag", 4), ("gauze", 2), ("water", 1), ("canned", 1),
        };

        public float MaxWeight = BaseWeight;
        public float ThresholdMult = 1f;
        public float WasteReduction;

        public int BagCols, BagRows;
        public readonly List<ItemStack> Items = new List<ItemStack>();
        public readonly string[] Hotbar = new string[HotbarSlots];
        public int Selected = -1;

        public event Action Changed;
        public event Action<string, int> Picked;

        public Inventory(bool withStartItems = true)
        {
            for (int i = 0; i < HotbarSlots; i++) Hotbar[i] = "";
            if (withStartItems)
                foreach (var s in StartItems) Add(s.Id, s.Count);
            HotbarAutofill();
        }

        void RaiseChanged() => Changed?.Invoke();

        // =========================================================== 格区
        public int ColsOf(int r) => r <= 0 ? Cols : BagCols;
        public int RowsOf(int r) => r <= 0 ? Rows : BagRows;
        public bool HasBag => BagCols > 0 && BagRows > 0;

        /// <summary>换背包：返回新尺寸装不下、被挤出来的东西（外面负责丢到地上）。</summary>
        public List<(string Id, int Count)> SetBag(int cols, int rows)
        {
            var outList = new List<(string, int)>();
            if (cols == BagCols && rows == BagRows) return outList;
            BagCols = Mathf.Max(cols, 0);
            BagRows = Mathf.Max(rows, 0);

            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].Region == 0) continue;
                var it = Items[i];
                bool fitsNow = BagRows > 0
                               && it.Pos.x + ItemDb.SizeOf(it.Id).x <= BagCols
                               && it.Pos.y + ItemDb.SizeOf(it.Id).y <= BagRows;
                if (fitsNow) continue;

                Items.RemoveAt(i);
                int left = AddToRegion(it.Id, it.Count, 1);
                if (left > 0) left = AddToRegion(it.Id, left, 0);
                if (left > 0) outList.Add((it.Id, left));
            }
            RaiseChanged();
            return outList;
        }

        // =========================================================== 占格
        bool[] Occupied(int r)
        {
            int c = ColsOf(r), rw = RowsOf(r);
            var g = new bool[Mathf.Max(c * rw, 0)];
            if (rw <= 0) return g;
            foreach (var it in Items)
            {
                if (it.Region != r) continue;
                var s = ItemDb.SizeOf(it.Id);
                for (int y = 0; y < s.y; y++)
                    for (int x = 0; x < s.x; x++)
                    {
                        int cx = it.Pos.x + x, cy = it.Pos.y + y;
                        if (cx >= 0 && cy >= 0 && cx < c && cy < rw) g[cy * c + cx] = true;
                    }
            }
            return g;
        }

        bool Fits(bool[] g, Vector2Int p, Vector2Int s, int r)
        {
            int c = ColsOf(r), rw = RowsOf(r);
            if (rw <= 0) return false;
            if (p.x < 0 || p.y < 0 || p.x + s.x > c || p.y + s.y > rw) return false;
            for (int y = 0; y < s.y; y++)
                for (int x = 0; x < s.x; x++)
                    if (g[(p.y + y) * c + (p.x + x)]) return false;
            return true;
        }

        /// <summary>r &lt; 0 = 先找身上，再找包里（捡东西的默认行为）。</summary>
        public Vector2Int FindSpot(Vector2Int s, int r = -1)
        {
            if (r >= 0) return FindSpotIn(Occupied(r), s, r);
            var spot = FindSpotIn(Occupied(0), s, 0);
            if (spot.x >= 0) return spot;
            if (HasBag) return FindSpotIn(Occupied(1), s, 1);
            return spot;
        }

        Vector2Int FindSpotIn(bool[] g, Vector2Int s, int r)
        {
            int c = ColsOf(r), rw = RowsOf(r);
            if (rw <= 0) return new Vector2Int(-1, -1);
            for (int y = 0; y <= rw - s.y; y++)
                for (int x = 0; x <= c - s.x; x++)
                    if (Fits(g, new Vector2Int(x, y), s, r)) return new Vector2Int(x, y);
            return new Vector2Int(-1, -1);
        }

        // =========================================================== 增删
        /// <summary>返回没塞进去的数量（0 = 全部收下）。</summary>
        public int Add(string id, int count)
        {
            if (!ItemDb.Has(id) || count <= 0) return count;
            int left = StackIntoExisting(id, count);
            if (left > 0) left = NewStacks(id, left);
            if (left < count)
            {
                Picked?.Invoke(id, count - left);
                HotbarAutobind(id);
                RaiseChanged();
            }
            return left;
        }

        public int AddToRegion(string id, int count, int r)
        {
            if (!ItemDb.Has(id) || count <= 0) return count;
            int cap = ItemDb.StackOf(id);
            int left = count;
            foreach (var it in Items)
            {
                if (left <= 0) break;
                if (it.Id != id || it.Region != r) continue;
                int room = cap - it.Count;
                if (room <= 0) continue;
                int take = Mathf.Min(room, left);
                it.Count += take;
                left -= take;
            }
            if (left > 0 && RowsOf(r) > 0)
            {
                var size = ItemDb.SizeOf(id);
                while (left > 0)
                {
                    var spot = FindSpotIn(Occupied(r), size, r);
                    if (spot.x < 0) break;
                    int take = Mathf.Min(cap, left);
                    Items.Add(new ItemStack { Id = id, Count = take, Pos = spot, Region = r });
                    left -= take;
                }
            }
            return left;
        }

        int StackIntoExisting(string id, int count)
        {
            int cap = ItemDb.StackOf(id);
            int left = count;
            foreach (var it in Items)
            {
                if (left <= 0) break;
                if (it.Id != id) continue;
                int room = cap - it.Count;
                if (room <= 0) continue;
                int take = Mathf.Min(room, left);
                it.Count += take;
                left -= take;
            }
            return left;
        }

        int NewStacks(string id, int count)
        {
            int cap = ItemDb.StackOf(id);
            var size = ItemDb.SizeOf(id);
            int left = count;
            while (left > 0)
            {
                // 先身上、后包里：先算区 0 的空位，没有再看区 1
                int region = 0;
                var spot = FindSpotIn(Occupied(0), size, 0);
                if (spot.x < 0 && HasBag)
                {
                    region = 1;
                    spot = FindSpotIn(Occupied(1), size, 1);
                }
                if (spot.x < 0) break;

                int take = Mathf.Min(cap, left);
                Items.Add(new ItemStack { Id = id, Count = take, Pos = spot, Region = region });
                left -= take;
            }
            return left;
        }

        public int CountOf(string id)
        {
            int n = 0;
            foreach (var it in Items) if (it.Id == id) n += it.Count;
            return n;
        }

        public bool Remove(string id, int count = 1)
        {
            if (CountOf(id) < count) return false;
            for (int i = Items.Count - 1; i >= 0 && count > 0; i--)
            {
                if (Items[i].Id != id) continue;
                int take = Mathf.Min(Items[i].Count, count);
                Items[i].Count -= take;
                count -= take;
                if (Items[i].Count <= 0) Items.RemoveAt(i);
            }
            RaiseChanged();
            return true;
        }

        public ItemStack TakeStack(int index)
        {
            if (index < 0 || index >= Items.Count) return null;
            var s = Items[index];
            Items.RemoveAt(index);
            Selected = Mathf.Clamp(Selected, -1, Items.Count - 1);
            RaiseChanged();
            return s;
        }

        public ItemStack TakeFrom(int index, int n = 0)
        {
            if (index < 0 || index >= Items.Count) return null;
            var it = Items[index];
            if (n <= 0 || n >= it.Count)
            {
                Items.RemoveAt(index);
                Selected = Mathf.Clamp(Selected, -1, Items.Count - 1);
                RaiseChanged();
                return it;
            }
            it.Count -= n;
            RaiseChanged();
            return new ItemStack { Id = it.Id, Count = n, Pos = it.Pos, Region = it.Region };
        }

        // =========================================================== 移动 / 拆分
        /// <summary>把第 index 件挪到 pos（可跨区）。返回错误串，空 = 成功。</summary>
        public string MoveTo(int index, Vector2Int pos, int r = -1)
        {
            if (index < 0 || index >= Items.Count) return "没这件东西";
            var it = Items[index];
            int region = r >= 0 ? r : it.Region;
            var size = ItemDb.SizeOf(it.Id);

            var g = Occupied(region);
            // 先把自己从占用表里抹掉，否则永远"自己挡自己"
            for (int y = 0; y < size.y; y++)
                for (int x = 0; x < size.x; x++)
                {
                    int cx = it.Pos.x + x, cy = it.Pos.y + y;
                    int c = ColsOf(it.Region), rw = RowsOf(it.Region);
                    if (it.Region == region && cx >= 0 && cy >= 0 && cx < c && cy < rw)
                        g[cy * c + cx] = false;
                }

            if (!Fits(g, pos, size, region)) return "放不下";

            // 目标格上有同类且能叠：合并
            foreach (var o in Items)
            {
                if (o == it || o.Region != region || o.Id != it.Id) continue;
                bool overlap = pos.x < o.Pos.x + size.x && pos.x + size.x > o.Pos.x
                            && pos.y < o.Pos.y + size.y && pos.y + size.y > o.Pos.y;
                if (!overlap) continue;
                int cap = ItemDb.StackOf(it.Id);
                int room = cap - o.Count;
                if (room <= 0) return "那格满了";
                int take = Mathf.Min(room, it.Count);
                o.Count += take;
                it.Count -= take;
                if (it.Count <= 0) Items.Remove(it);
                RaiseChanged();
                return "";
            }

            it.Pos = pos;
            it.Region = region;
            RaiseChanged();
            return "";
        }

        public bool PreviewOk(int index, Vector2Int pos, int r = -1)
        {
            if (index < 0 || index >= Items.Count) return false;
            var it = Items[index];
            int region = r >= 0 ? r : it.Region;
            var size = ItemDb.SizeOf(it.Id);
            var g = Occupied(region);
            for (int y = 0; y < size.y; y++)
                for (int x = 0; x < size.x; x++)
                {
                    int cx = it.Pos.x + x, cy = it.Pos.y + y;
                    int c = ColsOf(it.Region), rw = RowsOf(it.Region);
                    if (it.Region == region && cx >= 0 && cy >= 0 && cx < c && cy < rw)
                        g[cy * c + cx] = false;
                }
            return Fits(g, pos, size, region);
        }

        /// <summary>拆分数量：mode 1 = 一半，2 = 1 个。</summary>
        public int SplitCount(int index, int mode = 1)
        {
            if (index < 0 || index >= Items.Count) return 0;
            int n = Items[index].Count;
            if (n < 2) return 0;
            return mode == 2 ? 1 : n / 2;
        }

        public string SplitTo(int index, Vector2Int pos, int mode = 1, int r = -1)
        {
            if (index < 0 || index >= Items.Count) return "没这件东西";
            int n = SplitCount(index, mode);
            if (n <= 0) return "分不开";
            var it = Items[index];
            int region = r >= 0 ? r : it.Region;
            var size = ItemDb.SizeOf(it.Id);
            var g = Occupied(region);
            if (!Fits(g, pos, size, region)) return "放不下";
            it.Count -= n;
            Items.Add(new ItemStack { Id = it.Id, Count = n, Pos = pos, Region = region });
            RaiseChanged();
            return "";
        }

        /// <summary>
        /// 把某一格拆出 n 个（原版 backpack_ui._split_amount）：优先挑数量够拆的那一格，
        /// 拆出来的那一份放到整张格子图里第一个放得下的位置（先在原区找，再跨区找）。
        /// 返回错误串，空 = 成功。
        /// </summary>
        public string SplitById(string id, int n)
        {
            int idx = -1;
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].Id == id && Items[i].Count > n) { idx = i; break; }
            if (idx < 0)
                for (int i = 0; i < Items.Count; i++)
                    if (Items[i].Id == id && Items[i].Count > 1) { idx = i; break; }
            if (idx < 0) return "没这件东西";
            int take = Mathf.Clamp(n, 1, Items[idx].Count - 1);
            return SplitStack(idx, take);
        }

        public string SplitStack(int index, int n)
        {
            if (index < 0 || index >= Items.Count) return "没这件东西";
            var it = Items[index];
            if (n <= 0 || n >= it.Count) return "分不开";
            var size = ItemDb.SizeOf(it.Id);
            int region = it.Region;
            var spot = FindSpotIn(Occupied(region), size, region);
            if (spot.x < 0)
            {
                int other = region == 0 ? 1 : 0;
                if (RowsOf(other) > 0)
                {
                    var s2 = FindSpotIn(Occupied(other), size, other);
                    if (s2.x >= 0) { spot = s2; region = other; }
                }
            }
            if (spot.x < 0) return "格子里没有空位，先整理一下再拆";
            it.Count -= n;
            Items.Add(new ItemStack { Id = it.Id, Count = n, Pos = spot, Region = region });
            RaiseChanged();
            return "";
        }

        // =========================================================== 负重
        public float Weight()
        {
            float w = 0f;
            foreach (var it in Items) w += ItemDb.WeightOf(it.Id) * it.Count;
            return w;
        }

        /// <summary>超重倍率：0 = 没超重，否则是负重/上限 - 1（越小越接近上限）。</summary>
        public float OverLimit() => Mathf.Max(0f, Weight() / Mathf.Max(MaxWeight * ThresholdMult, 0.01f) - 1f);

        public float SlowFactor() => Mathf.Clamp(1f - OverLimit() * 0.35f, OverweightSlow, 1f);

        // =========================================================== 快捷栏
        public string HotbarSlot(int i) => (i >= 0 && i < HotbarSlots) ? Hotbar[i] : "";
        public void HotbarSet(int i, string id)
        {
            if (i < 0 || i >= HotbarSlots) return;
            Hotbar[i] = id ?? "";
            RaiseChanged();
        }

        public int HotbarIndexOf(string id)
        {
            for (int i = 0; i < HotbarSlots; i++) if (Hotbar[i] == id) return i;
            return -1;
        }

        public int HotbarFirstFree()
        {
            for (int i = 0; i < HotbarSlots; i++) if (string.IsNullOrEmpty(Hotbar[i])) return i;
            return -1;
        }

        public void HotbarAutobind(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (HotbarIndexOf(id) >= 0) return;
            int i = HotbarFirstFree();
            if (i >= 0) Hotbar[i] = id;
        }

        public void HotbarAutofill()
        {
            foreach (var it in Items)
            {
                var def = ItemDb.Get(it.Id);
                if (def == null || !def.HasWeapon) continue;
                HotbarAutobind(it.Id);
            }
        }

        public void SortGrid()
        {
            for (int r = 0; r <= 1; r++)
            {
                if (RowsOf(r) <= 0) continue;
                // 按"占格大 → 小、重量大 → 小"重排，和原版一致的直觉顺序
                var list = new List<ItemStack>();
                foreach (var it in Items) if (it.Region == r) list.Add(it);
                list.Sort((a, b) =>
                {
                    var sa = ItemDb.SizeOf(a.Id); var sb = ItemDb.SizeOf(b.Id);
                    int area = sb.x * sb.y - sa.x * sa.y;
                    if (area != 0) return area;
                    return ItemDb.WeightOf(b.Id).CompareTo(ItemDb.WeightOf(a.Id));
                });

                foreach (var it in list) Items.Remove(it);
                foreach (var it in list)
                {
                    var spot = FindSpotIn(Occupied(r), ItemDb.SizeOf(it.Id), r);
                    if (spot.x < 0) { Items.Add(it); continue; }
                    it.Pos = spot;
                    Items.Add(it);
                }
            }
            RaiseChanged();
        }
    }
}
