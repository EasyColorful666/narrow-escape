using System.Collections.Generic;

namespace NarrowEscape.World
{
    /// <summary>
    /// 能"打开翻东西"的容器（原 Godot 版那套鸭子类型接口的显式版）：
    /// 木箱/油桶/柜子/抽屉，以及僵尸尸体，都实现同一组方法，
    /// 搜刮窗口只认这一组，不关心背后是柜子还是尸体。
    ///
    /// 约定：Take 的 count 传 0 = 整叠拿走；Put 返回"实在塞不进去的件数"
    /// （容器目前无容量上限，所以恒为 0，留出接口给以后的储物箱）。
    /// </summary>
    public interface ILootSource
    {
        string DisplayName { get; }
        bool CanLoot { get; }
        IReadOnlyList<(string Id, int Count)> LootItems { get; }
        int Remaining { get; }
        (string Id, int Count) Take(int index, int count);
        int Put(string id, int count);
    }
}
