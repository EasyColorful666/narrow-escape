using System.Collections.Generic;
using NarrowEscape.Character;
using NarrowEscape.Items;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 手上/身上的武器模型（原 Godot 版 player.gd 里 _setup_weapon / _apply_weapon 的移植）。
    ///
    /// 两种挂法是有原因的：
    ///   · 近战（匕首 / 斧头 / 石锤）挂在右手骨下，跟着挥击动作走；
    ///   · 枪不挂手骨 —— 每帧用「手骨位置 + 相机朝向」直接摆世界变换，
    ///     枪口永远指着准星。挂手骨试过，枪口方向要么朝地要么朝侧面，
    ///     因为手骨那套局部轴是 Mixamo 的、不是武器的。
    /// 模型只在切换时改显隐，不反复 new —— 反复建会因为骨骼附件刷新而闪。
    /// </summary>
    public sealed class PlayerWeapons : MonoBehaviour
    {
        public HumanoidRig Rig;
        public PlayerInventory Pack;
        public Camera Cam;

        readonly Dictionary<string, GameObject> _nodes = new Dictionary<string, GameObject>();
        Transform _hand;
        string _shown;

        /// <summary>在车里时整把枪收起来（枪不挂在 Visual 下，隐藏 Visual 藏不住它）。</summary>
        public bool Hidden;

        void Start()
        {
            _hand = Rig != null ? Rig.HandAttachment(1) : null;
            BuildAll();
        }

        void BuildAll()
        {
            // 近战：柄沿 +Y、刃/锤头在 +Y 远端。
            // 原版 dagger.gd 是直接 add_child 到手骨的 —— Mixamo 手骨的局部 +Y 就是
            // 手指方向，所以**不要再加任何旋转**。早前这里抄了个 Euler(0,0,-80)，
            // 那是旧挂点带 -80° 时的补偿，挂点改成恒等之后就成了双重偏移，
            // 刃会横着指向侧后方（就是"匕首方向不对"）。
            if (_hand != null)
            {
                var dagger = WeaponModels.Build("dagger");
                if (dagger != null)
                {
                    dagger.transform.SetParent(_hand, false);
                    dagger.transform.localPosition = new Vector3(0f, 0.05f, 0f);
                    dagger.transform.localRotation = Quaternion.identity;
                    _nodes["dagger"] = dagger;
                }

                var axe = WeaponModels.Build("axe");
                if (axe != null)
                {
                    axe.transform.SetParent(_hand, false);
                    axe.transform.localPosition = new Vector3(0f, 0.048f, 0f);
                    axe.transform.localRotation = Quaternion.identity;
                    _nodes["axe"] = axe;
                }

                var hammer = WeaponModels.Build("hammer");
                if (hammer != null)
                {
                    hammer.transform.SetParent(_hand, false);
                    hammer.transform.localPosition = new Vector3(0f, 0.046f, 0f);
                    hammer.transform.localRotation = Quaternion.identity;
                    _nodes["hammer"] = hammer;
                }
            }

            // 枪：挂在自己身上，每帧摆世界变换
            foreach (var gid in new[] { "pistol", "shotgun", "m416" })
            {
                var g = WeaponModels.Build(gid);
                if (g == null) continue;
                g.name = "Gun_" + gid;
                g.transform.SetParent(transform, false);
                _nodes[gid] = g;
            }

            foreach (var n in _nodes.Values) n.SetActive(false);
        }

        string CurrentId()
        {
            var def = Pack != null ? Pack.CurrentWeapon : null;
            return def != null ? def.Id : "fist";
        }

        void LateUpdate()
        {
            if (Hidden)
            {
                if (_shown != "__hidden")
                {
                    foreach (var kv in _nodes)
                        if (kv.Value != null) kv.Value.SetActive(false);
                    _shown = "__hidden";
                }
                return;
            }

            string id = CurrentId();

            if (id != _shown)
            {
                foreach (var kv in _nodes)
                    if (kv.Value != null) kv.Value.SetActive(kv.Key == id);
                _shown = id;
            }

            if (WeaponModels.IsGun(id) && _nodes.TryGetValue(id, out var gun) && gun != null)
                PoseGun(id, gun.transform);
        }

        void PoseGun(string id, Transform node)
        {
            Vector3 fwd = Cam != null ? Cam.transform.forward : transform.forward;
            Vector3 up = Vector3.up;
            if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.985f) up = Vector3.forward;

            var combat = GetComponent<PlayerCombat>();
            var follow = combat != null ? combat.FollowCam : null;
            float aim = combat != null ? combat.AimBlend : 0f;
            float ease = aim * aim * (3f - 2f * aim);

            if (follow != null && follow.FirstPerson && Cam != null)
            {
                // 第一人称视图模型：枪挂在相机局部固定位置（原版 fp_gun_offset / fp_gun_aim_offset）
                Transform ct = Cam.transform;
                Vector3 idleOff = new Vector3(0.150f, -0.140f, 0.50f);
                Vector3 aimOff = new Vector3(0.0f, -0.055f, 0.34f);
                Vector3 off = Vector3.Lerp(idleOff, aimOff, ease);
                Vector3 origin = ct.position + ct.right * off.x + ct.up * off.y + fwd * off.z;

                // 枪口向准星汇聚：腰射收敛得近一点，开镜后几乎平行于视线
                float conv = Mathf.Lerp(3.0f, 30.0f, ease);
                Vector3 aimPt = ct.position + fwd * conv;
                Vector3 dir = (aimPt - origin).normalized;
                if (Mathf.Abs(Vector3.Dot(dir, up)) > 0.985f) up = Vector3.forward;

                node.localScale = Vector3.one * 0.42f;
                node.SetPositionAndRotation(origin, Quaternion.LookRotation(dir, up));

                // 有光学瞄准镜的枪：开到 85% 就把枪模收起来，只留 HUD 镜筒（原版行为）
                var def = Pack != null ? Pack.CurrentWeapon : null;
                bool scoped = def != null && def.Weapon.AdsScope;
                node.gameObject.SetActive(!(scoped && aim >= 0.85f));
                return;
            }

            node.localScale = Vector3.one;
            Vector3 handOrigin;
            if (_hand != null)
                handOrigin = _hand.position + fwd * WeaponModels.HoldOffset(id);
            else
                handOrigin = transform.position + Vector3.up * 1.35f + fwd * 0.35f;

            node.SetPositionAndRotation(handOrigin, Quaternion.LookRotation(fwd, up));
        }

        /// <summary>枪口的世界坐标 —— 曳光弹/火光的起点。</summary>
        public Vector3 MuzzlePoint(string id)
        {
            if (_nodes.TryGetValue(id, out var gun) && gun != null)
                return gun.transform.position + gun.transform.forward * WeaponModels.MuzzleZ(id);
            return transform.position + Vector3.up * 1.4f;
        }

        /// <summary>某个武器模型节点（挥击残影要采样斧刃的世界坐标）。</summary>
        public Transform NodeOf(string id)
        {
            if (_nodes.TryGetValue(id, out var n) && n != null) return n.transform;
            return null;
        }
    }
}
