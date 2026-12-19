using System.Collections.Generic;
using NarrowEscape.AI;
using NarrowEscape.Core;
using NarrowEscape.Items;
using UnityEngine;

namespace NarrowEscape.World
{
    /// <summary>
    /// 建造模式（原 Godot 版 build_system.gd 的移植）。
    ///
    /// B 开关。开着的时候准星前方 2.8m 出现半透明幽灵件（贴地、对齐 0.5m 网格），
    /// 绿色 = 能放，红色 = 缺材料 / 离太近 / 重叠 / 悬空。
    /// 1~6 选件、Q 旋转 45°、滚轮也能转、左键放、右键拆（退回一半材料）、Esc/B 退出。
    /// </summary>
    public sealed class BuildSystem : MonoBehaviour
    {
        public PlayerCombat Combat;
        public PlayerMotor Motor;
        public PlayerHealth Health;
        public PlayerInventory Pack;
        public Transform Host;
        public UI.BuildHud Hud;

        public bool Active { get; private set; }
        public int PieceIndex { get; private set; }
        public bool CanPlace { get; private set; }
        public string Reason { get; private set; } = "";

        /// <summary>联机钩子：本地放置/拆除成功后触发，由 OnlineSync 广播。</summary>
        public System.Action<BuildPiece> Placed;
        public System.Action<BuildPiece> Dismantled;

        BuildPiece _ghost;
        Material _ghostOk;
        Material _ghostBad;
        float _rot;                    // 相对朝向的额外旋转（弧度，45° 的整数倍）
        Vector3 _lastPos;
        bool _ghostInit;

        void Awake()
        {
            if (Combat == null) Combat = GetComponent<PlayerCombat>();
            if (Motor == null) Motor = GetComponent<PlayerMotor>();
            if (Health == null) Health = GetComponent<PlayerHealth>();
            if (Pack == null) Pack = GetComponent<PlayerInventory>();
        }

        void Start()
        {
            _ghostOk = GhostMat(new Color(0.42f, 0.92f, 0.52f, 0.45f));
            _ghostBad = GhostMat(new Color(0.95f, 0.38f, 0.34f, 0.45f));
            if (Host == null)
            {
                var w = GameObject.Find("World");
                if (w != null) Host = w.transform;
            }
        }

        static Material GhostMat(Color c)
        {
            var sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Standard");
            var m = new Material(sh) { name = "BuildGhost" };
            m.color = c;
            m.renderQueue = 3100;
            return m;
        }

        // =========================================================== 对外
        public string Kind => BuildPiece.Order[Mathf.Clamp(PieceIndex, 0, BuildPiece.Order.Length - 1)];
        public BuildPiece.Def CurrentDef => BuildPiece.DefOf(Kind);
        public string DisplayName => CurrentDef.Name;

        public bool Toggle()
        {
            if (Active) { Exit(); return true; }
            Enter();
            return Active;
        }

        public void Enter()
        {
            if (Active) return;
            if (Health != null && Health.IsDead) return;
            if (Combat != null && Combat.Driving != null) return;
            if (UI.UiFocus.Blocking) return;

            Active = true;
            RebuildGhost();
            if (Hud != null)
            {
                Hud.Bind(this);
                Hud.ShowCard();
            }
            UI.Hud.Toast("建造模式：" + (BuildPiece.Order.Length)
                         + " 件 · 1~" + BuildPiece.Order.Length
                         + " 选件 · Q 旋转 · 左键放置 · 右键拆除 · B 退出");
        }

        public void Exit()
        {
            if (!Active) return;
            Active = false;
            if (_ghost != null)
            {
                Destroy(_ghost.gameObject);
                _ghost = null;
            }
            if (Hud != null) Hud.HideCard();
        }

        public void SetPiece(int i)
        {
            int n = BuildPiece.Order.Length;
            i = Mathf.Clamp(i, 0, n - 1);
            if (i == PieceIndex) return;
            PieceIndex = i;
            RebuildGhost();
            if (Hud != null) Hud.Refresh();
        }

        public void RotatePiece(int step = 1)
        {
            _rot += Mathf.PI * 0.25f * step;
            while (_rot > Mathf.PI) _rot -= Mathf.PI * 2f;
            while (_rot < -Mathf.PI) _rot += Mathf.PI * 2f;
        }

        /// <summary>某条配方的实际所需数量：工作台范围内 -25%，工程师 -25%（可叠乘，至少 1）。</summary>
        public int NeedOf(int costIndex)
        {
            var def = CurrentDef;
            if (costIndex < 0 || costIndex >= def.CostNums.Length) return 0;
            float m = Core.PlayerClass.BuildCostMult;
            if (BuildPiece.NearWorkbench(transform.position)) m *= 0.75f;
            return Mathf.Max(1, Mathf.CeilToInt(def.CostNums[costIndex] * m));
        }

        public string CostText()
        {
            var def = CurrentDef;
            var parts = new List<string>();
            for (int i = 0; i < def.CostIds.Length; i++)
            {
                int have = Pack != null ? Pack.Bag.CountOf(def.CostIds[i]) : 0;
                parts.Add(ItemDb.NameOf(def.CostIds[i]) + " " + have + "/" + NeedOf(i));
            }
            return string.Join(" · ", parts);
        }

        // =========================================================== 幽灵件
        void RebuildGhost()
        {
            if (_ghost != null)
            {
                Destroy(_ghost.gameObject);
                _ghost = null;
            }
            if (_ghostOk == null) _ghostOk = GhostMat(new Color(0.42f, 0.92f, 0.52f, 0.45f));
            if (_ghostBad == null) _ghostBad = GhostMat(new Color(0.95f, 0.38f, 0.34f, 0.45f));
            _ghost = BuildPiece.Make(Kind, _lastPos, 0f, Host, true);
            _ghost.SetGhostMaterial(_ghostOk);
            _ghost.gameObject.SetActive(true);
        }

        void Update()
        {
            if (!Active)
            {
                if (Input.GetKeyDown(KeyCode.B)) Enter();
                return;
            }
            if (Health != null && Health.IsDead) { Exit(); return; }
            if (UI.UiFocus.Blocking || (Combat != null && Combat.Driving != null))
            {
                Exit();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape)) { Exit(); return; }

            for (int i = 0; i < BuildPiece.Order.Length && i < 9; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) SetPiece(i);

            if (Input.GetKeyDown(KeyCode.Q)) RotatePiece(1);
            if (Input.GetMouseButtonDown(0)) TryPlace();
            if (Input.GetMouseButtonDown(1)) TryDismantle();

            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.1f) RotatePiece(wheel > 0f ? 1 : -1);

            UpdateGhost();
            if (Hud != null) Hud.Refresh();
        }

        void UpdateGhost()
        {
            if (_ghost == null) RebuildGhost();
            if (_ghost == null) return;

            var cam = Combat != null && Combat.Cam != null ? Combat.Cam : Camera.main;
            Vector3 fwd = cam != null ? cam.transform.forward : transform.forward;
            var flat = new Vector3(fwd.x, 0f, fwd.z);
            if (flat.sqrMagnitude < 0.0001f) return;
            flat.Normalize();
            Vector3 target = transform.position + flat * 2.8f;

            float y = 0f;
            bool hitGround = false;
            // 起点高于 2.7m 墙顶，否则屋顶架不上去
            Vector3 from = target + Vector3.up * 4.2f;
            Vector3 to = target + Vector3.down * 6.0f;
            var hits = Physics.RaycastAll(from, Vector3.down, 10.2f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.distance >= best) continue;
                if (h.collider is CharacterController) continue;
                if (h.collider.GetComponentInParent<Zombie>() != null) continue;
                if (h.collider.GetComponentInParent<Vehicle>() != null) continue;
                if (h.collider.transform == transform || h.collider.transform.IsChildOf(transform)) continue;
                best = h.distance;
                y = h.point.y;
                hitGround = true;
            }
            if (!hitGround)
            {
                y = IslandTerrain.HeightAt(target.x, target.z);
                hitGround = true;
            }

            Vector3 pos = new Vector3(Mathf.Round(target.x * 2f) * 0.5f, y, Mathf.Round(target.z * 2f) * 0.5f);
            _lastPos = pos;

            float camYaw = cam != null ? cam.transform.eulerAngles.y : transform.eulerAngles.y;
            float yaw = Mathf.Round((camYaw + _rot * Mathf.Rad2Deg) / 45f) * 45f;

            _ghost.transform.position = pos;
            _ghost.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            Reason = Check(pos, hitGround, yaw);
            CanPlace = string.IsNullOrEmpty(Reason);
            _ghost.SetGhostMaterial(CanPlace ? _ghostOk : _ghostBad);
        }

        string Check(Vector3 pos, bool hitGround, float yaw)
        {
            if (!hitGround) return "这里悬空，得贴着地面放";
            if (Vector3.Distance(transform.position, pos + Vector3.up * 0.5f) < 0.85f)
                return "离自己太近了";

            var def = CurrentDef;
            for (int i = 0; i < BuildPiece.All.Count; i++)
            {
                var b = BuildPiece.All[i];
                if (b == null) continue;
                if (b.Layer != def.Layer) continue;
                Vector3 d = b.transform.position - pos;
                d.y = 0f;
                if (d.magnitude < def.Flat)
                    return "和已有的 " + b.DisplayName + " 挤在一起了";
            }

            var lack = Missing();
            if (lack.Count > 0) return "缺材料：" + string.Join("、", lack);
            return "";
        }

        List<string> Missing()
        {
            var outList = new List<string>();
            if (Pack == null) return outList;
            var def = CurrentDef;
            for (int i = 0; i < def.CostIds.Length; i++)
            {
                int need = NeedOf(i);
                int have = Pack.Bag.CountOf(def.CostIds[i]);
                if (have < need)
                    outList.Add(ItemDb.NameOf(def.CostIds[i]) + "×" + (need - have));
            }
            return outList;
        }

        bool Consume()
        {
            if (Pack == null) return false;
            var def = CurrentDef;
            for (int i = 0; i < def.CostIds.Length; i++)
                if (!Pack.Bag.Remove(def.CostIds[i], NeedOf(i))) return false;
            Pack.NotifyChanged();
            return true;
        }

        // =========================================================== 放置 / 拆除
        public bool TryPlace()
        {
            if (!Active || !CanPlace || _ghost == null) return false;
            if (!Consume())
            {
                CanPlace = false;
                Reason = "材料不够了";
                return false;
            }

            Vector3 pos = _ghost.transform.position;
            float yaw = _ghost.transform.eulerAngles.y;
            var p = BuildPiece.Make(Kind, pos, yaw, Host);
            // 联机编号由 OnlineSync 在 Placed 回调里分配
            Placed?.Invoke(p);

            UI.Hud.Toast("建好 " + p.DisplayName);
            if (Kind == "workbench") UI.Hud.Toast("工作台生效：4.5 米内建造省 25% 材料");
            else if (Kind == "rain_catcher") UI.Hud.Toast("雨水收集器每 35 秒积 1 瓶水，靠近自动装包");
            Noise.Ping(transform.position, 9f, 0.5f);
            Sfx.PlayAt("craft", pos + Vector3.up * 0.3f, -1f, 0.06f);

            CanPlace = false;   // 下一帧重新判定，避免连点重复放同一位置
            if (Pack != null) Pack.NotifyChanged();
            return true;
        }

        public bool TryDismantle()
        {
            if (!Active) return false;
            var cam = Combat != null && Combat.Cam != null ? Combat.Cam : Camera.main;
            Vector3 fwd = cam != null ? cam.transform.forward : transform.forward;
            var flat = new Vector3(fwd.x, 0f, fwd.z);
            if (flat.sqrMagnitude < 0.0001f) return false;
            flat.Normalize();

            BuildPiece best = null;
            float bestD = 4.5f;
            for (int i = 0; i < BuildPiece.All.Count; i++)
            {
                var b = BuildPiece.All[i];
                if (b == null) continue;
                Vector3 to = b.transform.position - transform.position;
                to.y = 0f;
                float d = to.magnitude;
                if (d > bestD || d < 0.01f) continue;
                if (Vector3.Dot(flat, to.normalized) < 0.25f) continue;
                bestD = d;
                best = b;
            }
            if (best == null)
            {
                UI.Hud.Toast("前面 4m 内没有可拆的东西");
                return false;
            }

            var refund = BuildPiece.RefundOf(best.Kind);
            var txt = new List<string>();
            foreach (var kv in refund)
            {
                if (Pack != null) Pack.Bag.Add(kv.Key, kv.Value);
                txt.Add(ItemDb.NameOf(kv.Key) + "×" + kv.Value);
            }
            UI.Hud.Toast("拆掉 " + best.DisplayName + "，收回 " + string.Join("、", txt));
            Sfx.PlayAt("hit_small", best.transform.position + Vector3.up * 0.4f, -1f, 0.12f);

            Dismantled?.Invoke(best);
            Destroy(best.gameObject);
            if (Pack != null) Pack.NotifyChanged();
            UpdateGhost();
            return true;
        }
    }
}
