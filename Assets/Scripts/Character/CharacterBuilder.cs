using UnityEngine;

namespace NarrowEscape.Character
{
    /// <summary>
    /// 角色模型工厂：从 Resources 里取出 FBX 实例化、换材质、挂骨骼解算。
    ///
    /// 用 Resources 而不是预制体：世界本来就是运行时拼的，模型也只有两个，
    /// 走 Resources 少一层"预制体丢了引用"的坑（WebGL 打包时引用断裂很难查）。
    /// </summary>
    public static class CharacterBuilder
    {
        const string Dir = "Characters/";

        public static HumanoidRig Player(Transform parent, out GameObject model)
        {
            var rig = Spawn("Swat", parent, false, out model);
            if (rig != null)
            {
                rig.SetStyle(0);
                rig.HeadStabilize = 0.55f;
            }
            return rig;
        }

        public static ZombieRig Zombie(Transform parent, out GameObject model)
        {
            var rig = SpawnZombie("zombie", parent, out model);
            return rig;
        }

        static HumanoidRig Spawn(string res, Transform parent, bool zombie, out GameObject model)
        {
            var prefab = Resources.Load<GameObject>(Dir + res);
            if (prefab == null)
            {
                Debug.LogError("[char] 找不到模型 " + res);
                model = null;
                return null;
            }

            model = Object.Instantiate(prefab, parent, false);
            model.name = res;
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            // Mixamo 的根节点常带一个 0.01 的缩放，统一归一
            NormalizeScale(model);

            CharacterMaterials.Apply(model, zombie);

            var rig = model.AddComponent<HumanoidRig>();
            rig.Setup(model.transform);
            return rig;
        }

        static ZombieRig SpawnZombie(string res, Transform parent, out GameObject model)
        {
            var prefab = Resources.Load<GameObject>(Dir + res);
            if (prefab == null)
            {
                Debug.LogError("[char] 找不到模型 " + res);
                model = null;
                return null;
            }

            model = Object.Instantiate(prefab, parent, false);
            model.name = res;
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            NormalizeScale(model);
            CharacterMaterials.Apply(model, true);

            var rig = model.AddComponent<ZombieRig>();
            rig.Setup(model.transform);
            return rig;
        }

        /// <summary>把 FBX 里可能的 0.01 缩放乘回子节点，保证模型是米制身高。</summary>
        static void NormalizeScale(GameObject model)
        {
            var t = model.transform;
            float s = t.localScale.x;
            if (Mathf.Abs(s - 1f) < 0.0001f) return;

            // 直接改根节点缩放会让骨骼 IK 的"米"失去意义，所以把缩放烘进子节点
            var smr = model.GetComponentInChildren<SkinnedMeshRenderer>();
            if (smr != null && smr.rootBone != null)
            {
                smr.rootBone.localScale *= s;
            }
            t.localScale = Vector3.one;
        }

        /// <summary>给角色套一个简单的球形碰撞代理，用于僵尸之间的挤推。</summary>
        public static CapsuleCollider AddBodyProxy(GameObject model, float height = 1.75f, float radius = 0.3f)
        {
            var cap = model.AddComponent<CapsuleCollider>();
            cap.height = height;
            cap.radius = radius;
            cap.center = new Vector3(0f, height * 0.5f, 0f);
            cap.isTrigger = true;
            return cap;
        }
    }
}
