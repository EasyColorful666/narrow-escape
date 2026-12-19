using NarrowEscape.Core;
using UnityEngine;

namespace NarrowEscape.Net
{
    /// <summary>
    /// 联机倒地救援（本地玩家视角）：
    ///   · 本地活着时：找 2.6m 内倒地的远端队友，按住 E 读条，完成发 revive 事件；
    ///   · 本地倒地时：PlayerHealth 自己倒计时，这里只在结算/倒下横幅处由 ObjectiveHud 显示。
    /// 是否允许倒地由 PlayerHealth.AllowDowned 判定（必须真的连上房间）。
    /// </summary>
    public sealed class ReviveSystem : MonoBehaviour
    {
        public static ReviveSystem Instance { get; private set; }

        public PlayerHealth Health;
        public PlayerMotor Motor;

        public const float HoldSeconds = 1.6f;
        public const float Range = 2.6f;

        /// <summary>当前正在救援的提示文本（没在救 = null）。</summary>
        public string Prompt { get; private set; }
        /// <summary>0~1 读条进度。</summary>
        public float HoldProgress { get; private set; }

        RemotePlayer _target;
        float _hold;

        void Awake()
        {
            Instance = this;
            if (Health == null) Health = GetComponent<PlayerHealth>();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            Prompt = null;
            var net = NetManager.Instance;
            if (Health == null || Health.IsDead || Health.IsDowned
                || net == null || !net.Connected || UI.UiFocus.Blocking)
            {
                _target = null;
                _hold = 0f;
                HoldProgress = 0f;
                return;
            }

            RemotePlayer best = null;
            float bestD = Range;
            foreach (var rp in net.Remotes)
            {
                if (rp == null || !rp.Downed || rp.Dead) continue;
                Vector3 d = rp.transform.position - transform.position;
                d.y = 0f;
                float dist = d.magnitude;
                if (dist < bestD)
                {
                    bestD = dist;
                    best = rp;
                }
            }
            if (best == null)
            {
                _target = null;
                _hold = 0f;
                HoldProgress = 0f;
                return;
            }

            if (best != _target)
            {
                _target = best;
                _hold = 0f;
            }

            float need = HoldSeconds * PlayerClass.ReviveTimeMult;
            Prompt = $"按住 [E] 拉起 {best.DisplayName}（剩余 {Mathf.CeilToInt(best.DownTimer)} 秒）";
            if (Input.GetKey(KeyCode.E))
            {
                _hold += Time.deltaTime;
                if (_hold >= need)
                {
                    net.SendRevive(best.Uid);
                    best.MarkRevivedLocally();
                    UI.Hud.Toast("正在拉起 " + best.DisplayName + "…");
                    _target = null;
                    _hold = 0f;
                    HoldProgress = 0f;
                    Prompt = null;
                    return;
                }
            }
            else _hold = Mathf.Max(0f, _hold - Time.deltaTime * 2f);
            HoldProgress = Mathf.Clamp01(_hold / need);
        }
    }
}
