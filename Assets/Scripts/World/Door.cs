using System;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 可开合的门（UI 交互 / 僵尸砸门两用）。
    ///
    /// 原点 = 合页。门扇沿本地 +X 铺开、厚度在 Z 上，于是"整块 root 绕 Y 转"
    /// 就是绕合页开门——碰撞盒挂在 root 上跟着一起转，不用维护两套坐标。
    /// 关着的门挡人、挡近战射线；开到 22° 以上撤掉碰撞，人和僵尸都能直接过。
    /// 破门后门扇下垂 10°，碰撞永久撤掉。
    /// </summary>
    public sealed class Door : MonoBehaviour
    {
        struct Def
        {
            public string Name;
            public float Hp;
            public float OpenDeg;
            public float BreakDeg;
        }

        static readonly Def WoodDef = new Def { Name = "木门", Hp = 165f, OpenDeg = 104f, BreakDeg = 141f };
        static readonly Def MetalDef = new Def { Name = "铁门", Hp = 285f, OpenDeg = 96f, BreakDeg = 128f };

        const float OpenRate = 11f;    // 开合跟随速率（越大越快）
        const float BlockDeg = 22f;    // 转到这个角度就不再挡路
        const float LeafT = 0.055f;    // 门扇厚度

        public string Kind = "wood";
        public float Width = 1.05f;
        public float Height = 2.06f;
        public float Thickness = 0.26f;
        public float Swing = -1f;      // -1 = 往本地 -Z 侧开（室内），+1 = 往 +Z
        public float ClosedYaw;        // 弧度

        public bool IsOpen { get; private set; }
        public bool IsBroken { get; private set; }
        public float Hp { get; private set; }
        public float MaxHp { get; private set; } = 165f;

        public event Action<bool> StateChanged;
        public event Action Broken;

        float _angle;
        float _target;
        float _shake;
        Transform _leaf;
        BoxCollider _col;
        Material _panelMat;
        readonly Transform[] _cracks = new Transform[3];

        Def D => Kind == "metal" ? MetalDef : WoodDef;

        public static Door Make(Transform parent, Vector3 pos, float yaw, float w = 1.05f,
                                float h = 2.06f, float thick = 0.26f, float swing = -1f,
                                string kind = "wood")
        {
            var go = new GameObject("Door_" + kind);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);

            var d = go.AddComponent<Door>();
            d.Kind = kind;
            d.Width = w;
            d.Height = h;
            d.Thickness = thick;
            d.Swing = swing;
            d.ClosedYaw = yaw;
            d.MaxHp = d.D.Hp;
            d.Hp = d.MaxHp;

            d.BuildLeaf();
            if (parent != null) d.BuildFrame();
            d.RefreshDamage();
            return d;
        }

        // ------------------------------------------------------------------ 外观
        void BuildLeaf()
        {
            bool wood = Kind != "metal";
            var mb = new MeshBuilder();

            // 每扇门一份自己的材质：被砸时要单独压暗，不能动 MatLib 缓存里的公用材质
            _panelMat = new Material(MatLib.Get(wood ? "plank" : "metal")) { name = "door_panel" };
            _panelMat.SetColor("_Color", wood ? Color.white : new Color(0.80f, 0.83f, 0.86f));

            var leafGo = new GameObject("Leaf");
            _leaf = leafGo.transform;
            _leaf.SetParent(transform, false);

            // 门扇：4 块竖板留细缝，比一整块平板有体积感
            const int boards = 4;
            float bw = (Width - 0.05f) / boards;
            for (int i = 0; i < boards; i++)
            {
                float cx = 0.025f + bw * (i + 0.5f);
                mb.Box("panel", new Vector3(bw - 0.014f, Height - 0.09f, LeafT),
                       new Vector3(cx, Height * 0.5f, 0f), Quaternion.identity, 0.6f);
            }

            if (wood)
            {
                for (int i = 0; i < 2; i++)
                {
                    float by = i == 0 ? 0.40f : Height - 0.40f;
                    mb.Box("trim", new Vector3(Width - 0.10f, 0.13f, LeafT + 0.022f),
                           new Vector3(Width * 0.5f, by, 0f), Quaternion.identity, 0.6f);
                }
                // 斜撑
                float len = new Vector2(Width - 0.30f, Height - 0.85f).magnitude;
                mb.Box("trim", new Vector3(len, 0.095f, LeafT + 0.014f),
                       new Vector3(Width * 0.5f, Height * 0.5f, 0.012f),
                       Quaternion.Euler(0f, 0f, Mathf.Atan2(Height - 0.85f, Width - 0.30f) * Mathf.Rad2Deg), 0.6f);
            }
            else
            {
                for (int i = 0; i < 2; i++)
                {
                    float by = i == 0 ? 0.34f : Height - 0.34f;
                    mb.Box("iron", new Vector3(Width - 0.12f, 0.09f, LeafT + 0.018f),
                           new Vector3(Width * 0.5f, by, 0f), Quaternion.identity, 0.6f);
                }
            }

            // 合页
            foreach (var hy in new[] { 0.36f, Height * 0.5f, Height - 0.36f })
                mb.Box("iron", new Vector3(0.055f, 0.15f, LeafT + 0.045f),
                       new Vector3(0.035f, hy, 0f), Quaternion.identity, 0.6f);

            // 把手：两面各一个，省得贴图翻面
            for (int s = -1; s <= 1; s += 2)
            {
                mb.Box("iron", new Vector3(0.055f, 0.055f, 0.10f),
                       new Vector3(Width - 0.135f, 1.02f, 0.055f * s), Quaternion.identity, 0.6f);
                mb.Box("iron", new Vector3(0.16f, 0.032f, 0.032f),
                       new Vector3(Width - 0.21f, 1.02f, 0.10f * s), Quaternion.identity, 0.6f);
            }

            var leafMat = new Material(_panelMat);
            var mesh = mb.Commit(leafGo, false, leafMat);
            if (mesh != null)
            {
                var mr = leafGo.GetComponent<MeshRenderer>();
                // Commit 里 MatLib.Get("panel") 拿不到，统一换成门自己的材质
                var mats = new Material[mr.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = _panelMat;
                mr.sharedMaterials = mats;
            }

            // 破损裂痕：三组，按血量依次露出来
            for (int i = 0; i < 3; i++)
            {
                var g = new GameObject("Crack" + i);
                g.transform.SetParent(_leaf, false);
                g.transform.localPosition = new Vector3(Width * (0.30f + 0.21f * i),
                                                        Height * (0.62f - 0.16f * i), 0f);
                var cm = new MeshBuilder();
                for (int k = 0; k < 3; k++)
                {
                    cm.Box("crack", new Vector3(0.52f - 0.10f * k, 0.026f, 0.018f),
                           new Vector3(0f, -0.055f * k, LeafT * 0.5f + 0.010f),
                           Quaternion.Euler(0f, 0f, (0.5f - 0.42f * k + 0.18f * i) * Mathf.Rad2Deg), 0.6f);
                }
                var rock = new Material(MatLib.Solid(new Color(0.05f, 0.038f, 0.028f), 0.95f));
                cm.Commit(g, false, rock);
                var r = g.GetComponent<MeshRenderer>();
                if (r != null) { r.sharedMaterial = rock; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
                g.SetActive(false);
                _cracks[i] = g.transform;
            }

            // 碰撞盒跟着 root 转
            _col = gameObject.AddComponent<BoxCollider>();
            _col.size = new Vector3(Width, Height, LeafT + 0.02f);
            _col.center = new Vector3(Width * 0.5f, Height * 0.5f, 0f);
        }

        void BuildFrame()
        {
            // 门框不跟着门扇转，所以单独一个静态物体定在世界里
            var holder = new GameObject("DoorFrame");
            holder.transform.SetParent(transform.parent, false);
            holder.transform.position = transform.position;
            holder.transform.rotation = Quaternion.Euler(0f, ClosedYaw * Mathf.Rad2Deg, 0f);

            bool wood = Kind != "metal";
            var mb = new MeshBuilder();
            float depth = Thickness + 0.02f;
            const float jamb = 0.055f;
            foreach (var jx in new[] { -jamb * 0.5f - 0.004f, Width + jamb * 0.5f + 0.004f })
                mb.Box(wood ? "plank" : "metal", new Vector3(jamb, Height + 0.09f, depth),
                       new Vector3(jx, (Height + 0.09f) * 0.5f, 0f), Quaternion.identity, 1.2f);
            mb.Box(wood ? "plank" : "metal", new Vector3(Width + jamb * 2f + 0.02f, 0.075f, depth),
                   new Vector3(Width * 0.5f, Height + 0.045f, 0f), Quaternion.identity, 1.2f);

            var fallback = MatLib.Get(wood ? "plank" : "metal");
            mb.Commit(holder, false, fallback);
        }

        // ------------------------------------------------------------------ 查询
        public string DisplayName => D.Name;
        public float HpRatio => Mathf.Clamp01(Hp / Mathf.Max(MaxHp, 0.001f));
        public bool IsBlocking => !IsBroken && _angle < BlockDeg * Mathf.Deg2Rad;

        public Vector3 HandlePoint =>
            transform.TransformPoint(new Vector3(Width - 0.17f, Height * 0.52f, 0f));

        public Vector3 CenterPoint =>
            transform.TransformPoint(new Vector3(Width * 0.5f, Height * 0.5f, 0f));

        public string StatusText => IsBroken ? "已被撞开" : (IsOpen ? "开" : $"{Mathf.FloorToInt(HpRatio * 100f)}%");

        // ------------------------------------------------------------------ 操作
        public void Toggle()
        {
            if (IsBroken) return;
            SetOpen(!IsOpen);
        }

        public void SetOpen(bool v)
        {
            if (IsBroken || IsOpen == v) return;
            IsOpen = v;
            _target = v ? D.OpenDeg * Mathf.Deg2Rad : 0f;
            _shake = Mathf.Max(_shake, 0.25f);
            StateChanged?.Invoke(IsOpen);
        }

        /// <summary>被砸：僵尸每抓一下算一次。</summary>
        public void Hit(float dmg)
        {
            if (IsBroken) return;
            Hp = Mathf.Max(Hp - dmg, 0f);
            _shake = Mathf.Min(_shake + 0.5f, 1f);
            RefreshDamage();
            if (Hp <= 0f) BreakDown();
        }

        void BreakDown()
        {
            IsBroken = true;
            IsOpen = true;
            _target = D.BreakDeg * Mathf.Deg2Rad;
            if (_col != null) _col.enabled = false;
            if (_leaf != null)
            {
                _leaf.localRotation = Quaternion.Euler(0f, 0f, -10.5f);
                _leaf.localPosition = new Vector3(0f, -0.06f, 0f);
            }
            _shake = 1f;
            RefreshDamage();
            Broken?.Invoke();
            StateChanged?.Invoke(true);
        }

        /// <summary>读档：一次性摆到位，不播开合动画。</summary>
        public void RestoreState(bool open, bool broken, float hpLeft)
        {
            Hp = Mathf.Clamp(hpLeft, 0f, MaxHp);
            IsBroken = false;
            IsOpen = false;
            _angle = 0f;
            _target = 0f;
            if (_col != null) _col.enabled = true;
            if (_leaf != null)
            {
                _leaf.localRotation = Quaternion.identity;
                _leaf.localPosition = Vector3.zero;
            }
            if (broken)
            {
                IsBroken = true;
                IsOpen = true;
                _target = D.BreakDeg * Mathf.Deg2Rad;
                _angle = _target;
                if (_col != null) _col.enabled = false;
                if (_leaf != null)
                {
                    _leaf.localRotation = Quaternion.Euler(0f, 0f, -10.5f);
                    _leaf.localPosition = new Vector3(0f, -0.06f, 0f);
                }
            }
            else if (open)
            {
                IsOpen = true;
                _target = D.OpenDeg * Mathf.Deg2Rad;
                _angle = _target;
            }
            transform.rotation = Quaternion.Euler(0f, ClosedYaw * Mathf.Rad2Deg + _angle * Swing * Mathf.Rad2Deg, 0f);
            RefreshDamage();
        }

        void RefreshDamage()
        {
            float r = HpRatio;
            for (int i = 0; i < _cracks.Length; i++)
                if (_cracks[i] != null)
                    _cracks[i].gameObject.SetActive(r < (0.78f - 0.24f * i));

            // 越砸越暗：贴图不变，只压反照率，够读作"被打烂"
            if (_panelMat != null)
            {
                float k = 0.40f + 0.60f * r;
                _panelMat.SetColor("_Color", new Color(k, k * 0.95f, k * 0.88f));
            }
        }

        void Update()
        {
            float diff = _target - _angle;
            if (Mathf.Abs(diff) > 0.0015f)
                _angle = Mathf.Lerp(_angle, _target, 1f - Mathf.Exp(-OpenRate * Time.deltaTime));
            else
                _angle = _target;

            transform.rotation = Quaternion.Euler(0f, ClosedYaw * Mathf.Rad2Deg + _angle * Swing * Mathf.Rad2Deg, 0f);

            // 开到 22° 以上就撤碰撞，人和僵尸直接穿过去
            if (_col != null)
            {
                bool want = IsBroken || _angle >= BlockDeg * Mathf.Deg2Rad;
                if (_col.enabled == want) _col.enabled = !want;
            }

            if (_shake > 0f)
            {
                _shake = Mathf.Max(_shake - Time.deltaTime * 3.2f, 0f);
                if (_leaf != null)
                {
                    _leaf.localPosition = new Vector3(Mathf.Sin(Time.time * 43f) * 0.010f * _shake,
                                                      _leaf.localPosition.y,
                                                      Mathf.Sin(Time.time * 58f) * 0.022f * _shake);
                }
            }
        }
    }
}
