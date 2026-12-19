using System.Collections.Generic;
using NarrowEscape.Items;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 把 Village / Cities 登记的点位实例化成真实容器，并把新手补给撒在出生点旁边。
    ///
    /// 点位顺序就是存档里的下标 —— 所以生成顺序必须稳定：先砸开式、再拉开式、
    /// 最后按城市顺序追加。任何"按字典遍历"的写法都会打乱它。
    /// </summary>
    public static class WorldPopulator
    {
        public static readonly List<LootContainer> All = new List<LootContainer>();

        public static void Populate(Transform parent)
        {
            All.Clear();

            var holder = new GameObject("Loot");
            holder.transform.SetParent(parent, false);

            foreach (var a in LootSites.Anchors)
            {
                var c = LootContainer.Spawn(holder.transform, a.Pos, a.Yaw, a.Kind, a.Storage);
                All.Add(c);
            }

            // 新手补给：直接躺在地上，走过去按 E 捡
            var starter = new GameObject("StarterLoot");
            starter.transform.SetParent(parent, false);
            foreach (var s in LootSites.Starter)
            {
                var pos = new Vector3(s.X, IslandTerrain.HeightAt(s.X, s.Z) + 0.12f, s.Z);
                LootPickup.Spawn(starter.transform, pos, s.Id, s.Count);
            }

            Debug.Log($"[loot] 容器 {All.Count} 个 · 新手补给 {LootSites.Starter.Length} 件");
        }
    }

    /// <summary>地上的单件物品（新手补给 / 掉落物）。按 E 捡起。</summary>
    public sealed class LootPickup : MonoBehaviour
    {
        public string ItemId = "rag";
        public int Count = 1;

        public static LootPickup Spawn(Transform parent, Vector3 pos, string id, int count)
        {
            var go = new GameObject("Pickup_" + id);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;

            var mb = new MeshBuilder();
            var size = ItemDb.SizeOf(id);
            var sz = new Vector3(0.16f * size.x, 0.08f, 0.16f * size.y);
            mb.Box("solid|" + ColorUtility.ToHtmlStringRGB(ItemDb.ColorOf(id)), sz,
                   new Vector3(0f, sz.y * 0.5f, 0f), Quaternion.identity, 2f);
            mb.Commit(go, false, MatLib.Get("plank"));

            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(sz.x * 2f, 0.3f, sz.z * 2f);
            col.center = new Vector3(0f, 0.15f, 0f);
            col.isTrigger = true;

            var p = go.AddComponent<LootPickup>();
            p.ItemId = id;
            p.Count = count;

            // 微微起伏，才在一片灰里看得见
            go.AddComponent<PickupBob>();
            return p;
        }

        public void Take(Inventory bag)
        {
            int left = bag.Add(ItemId, Count);
            Count = left;
            if (Count <= 0) Destroy(gameObject);
        }
    }

    public sealed class PickupBob : MonoBehaviour
    {
        float _t;
        Vector3 _base;

        void Start() { _base = transform.localPosition; _t = Random.value * 6f; }

        void Update()
        {
            _t += Time.deltaTime;
            transform.localPosition = _base + Vector3.up * (Mathf.Sin(_t * 2.2f) * 0.03f);
            transform.Rotate(0f, Time.deltaTime * 32f, 0f, Space.World);
        }
    }
}
