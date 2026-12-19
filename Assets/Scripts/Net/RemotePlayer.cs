using NarrowEscape.Character;
using UnityEngine;
using UnityEngine.UI;

namespace NarrowEscape.Net
{
    /// <summary>
    /// 联机队友的远端替身：只做位置/朝向插值、行走动画与头顶名牌，
    /// 不带 CharacterController / 碰撞 / AI，纯展示，不参与本地物理。
    /// </summary>
    public sealed class RemotePlayer : MonoBehaviour
    {
        public string Uid { get; private set; } = "";
        public string DisplayName { get; private set; } = "";
        public float Hp { get; private set; } = 100f;
        public bool Dead { get; private set; }
        public bool Crouching { get; private set; }
        public bool Driving { get; private set; }
        public bool Downed { get; private set; }
        public float DownTimer { get; private set; }
        public int VehicleIndex { get; private set; } = -1;

        Transform _visual;
        HumanoidRig _rig;
        Vector3 _targetPos;
        float _targetYaw;
        float _curYaw;
        bool _hasState;
        Vector3 _lastPos;

        // 头顶名牌 / 喊话气泡（屏幕空间，由 NetManager 的共享画布承载）
        Canvas _canvas;
        Camera _cam;
        Text _tag, _bubble;
        RectTransform _tagRt, _bubbleRt;
        float _bubbleT = -1f;
        const float BubbleLife = 1.5f;
        static readonly Color NameColor = new Color(0.80f, 0.93f, 1.0f, 0.95f);
        static readonly Color NameDead = new Color(0.72f, 0.48f, 0.44f, 0.9f);
        static readonly Color NameDowned = new Color(0.96f, 0.62f, 0.24f, 0.98f);
        static readonly Color NameDownedDim = new Color(0.96f, 0.62f, 0.24f, 0.9f);
        static readonly Color BubbleColor = new Color(0.99f, 0.95f, 0.82f, 1f);

        public void Init(string uid, string name, Transform parent, Canvas tagCanvas, Camera cam)
        {
            Uid = uid;
            DisplayName = string.IsNullOrEmpty(name) ? uid : name;
            gameObject.name = "Remote_" + uid;
            if (parent != null) transform.SetParent(parent, false);

            var visualGo = new GameObject("Visual");
            visualGo.transform.SetParent(transform, false);
            _visual = visualGo.transform;
            _rig = CharacterBuilder.Player(_visual, out _);
            if (_rig == null)
            {
                var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                body.name = "FallbackBody";
                body.transform.SetParent(_visual, false);
                body.transform.localPosition = new Vector3(0f, 0.89f, 0f);
                body.transform.localScale = new Vector3(0.62f, 0.9f, 0.62f);
                Destroy(body.GetComponent<Collider>());
            }

            _canvas = tagCanvas;
            _cam = cam;
            if (_canvas != null)
            {
                _tag = UI.UiKit.Label(_canvas.transform, "Name_" + uid, DisplayName, 15, NameColor, TextAnchor.MiddleCenter);
                _tagRt = _tag.rectTransform;
                _tagRt.anchorMin = _tagRt.anchorMax = new Vector2(0.5f, 0.5f);
                _tagRt.pivot = new Vector2(0.5f, 0.5f);
                _tagRt.sizeDelta = new Vector2(320f, 24f);

                _bubble = UI.UiKit.Label(_canvas.transform, "Bubble_" + uid, "", 20, BubbleColor, TextAnchor.MiddleCenter);
                _bubbleRt = _bubble.rectTransform;
                _bubbleRt.anchorMin = _bubbleRt.anchorMax = new Vector2(0.5f, 0.5f);
                _bubbleRt.pivot = new Vector2(0.5f, 0.5f);
                _bubbleRt.sizeDelta = new Vector2(460f, 30f);
                _bubbleRt.gameObject.SetActive(false);
            }
        }

        public void SetName(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            DisplayName = name;
            if (_tag != null) _tag.text = DisplayName;
        }

        /// <summary>写入一份来自房间快照的状态；snap=true 时立刻瞬移（初次同步）。</summary>
        public void ApplyState(Vector3 pos, float yaw, float hp, bool dead, bool crouch, bool driving, int veh,
                               Vector3 vel, float yawVel, bool snap = false, bool downed = false, float downTimer = 0f)
        {
            Hp = hp;
            Dead = dead;
            Downed = downed && !dead;
            DownTimer = Mathf.Max(0f, downTimer);
            Crouching = crouch;
            Driving = driving;
            VehicleIndex = veh;
            _targetPos = pos;
            _targetYaw = yaw;
            if (!_hasState || snap)
            {
                _hasState = true;
                transform.position = pos;
                _curYaw = yaw;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                _lastPos = pos;
                if (_rig != null)
                {
                    // 站立姿态先跑一帧骨骼，避免上屏瞬间是 T 字
                    _rig.Animate(0.016f, Vector3.zero, 0f, true, crouch ? 1f : 0f);
                }
            }
            if (_tag != null)
            {
                _tag.color = Dead ? NameDead : (Downed ? NameDowned : NameColor);
                string want = Downed ? DisplayName + " · 倒地" : DisplayName;
                if (_tag.text != want) _tag.text = want;
            }
        }

        /// <summary>倒地队友被拉起（本地先清标记，不等下一次状态快照）。</summary>
        public void MarkRevivedLocally()
        {
            Downed = false;
            DownTimer = 0f;
            if (_tag != null) _tag.text = DisplayName;
        }

        public void ShowBubble(string text)
        {
            if (_bubble == null || string.IsNullOrEmpty(text)) return;
            _bubble.text = text;
            _bubble.color = BubbleColor;
            _bubbleRt.gameObject.SetActive(true);
            _bubbleRt.localScale = Vector3.one;
            _bubbleT = 0f;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (_hasState)
            {
                Vector3 before = transform.position;
                if ((_targetPos - before).sqrMagnitude > 18f * 18f)
                    transform.position = _targetPos;   // 远端丢包太久：直接贴过去，别横穿整张地图
                else
                    transform.position = Vector3.Lerp(before, _targetPos, 1f - Mathf.Exp(-14f * dt));

                _curYaw = Mathf.LerpAngle(_curYaw, _targetYaw, 1f - Mathf.Exp(-12f * dt));
                transform.rotation = Quaternion.Euler(0f, _curYaw, 0f);

                if (_visual != null)
                {
                    // 倒地/死亡：朝前扑倒（和僵尸同一角度）
                    if (Dead || Downed)
                    {
                        var e = _visual.localEulerAngles;
                        float cur = e.x > 180f ? e.x - 360f : e.x;
                        _visual.localEulerAngles = new Vector3(Mathf.MoveTowards(cur, 84f, dt * 260f), 0f, 0f);
                    }
                    else if (_rig != null)
                    {
                        Vector3 delta = transform.position - before;
                        Vector3 localVel = dt > 0.0001f ? transform.InverseTransformDirection(delta / dt) : Vector3.zero;
                        // 车里的队友不做跑步摆臂
                        float sp = Driving ? 0f : localVel.magnitude;
                        _rig.Animate(dt, Driving ? Vector3.zero : localVel, sp, true, Crouching ? 1f : 0f);
                    }
                }
            }
            TickUi(dt);
        }

        void TickUi(float dt)
        {
            if (_canvas == null) return;
            var cam = _cam != null ? _cam : Camera.main;
            if (cam == null) { return; }

            float h = (Dead || Downed) ? 0.5f : (Crouching ? 1.35f : 1.95f);
            Vector3 head = transform.position + Vector3.up * h;
            Vector3 sp = cam.WorldToScreenPoint(head);
            bool visible = sp.z > 0.05f && sp.x > -200f && sp.x < Screen.width + 200f && sp.y > -100f && sp.y < Screen.height + 100f;
            Vector2 local = Vector2.zero;
            bool ok = visible && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)_canvas.transform, sp, null, out local);

            if (_tag != null)
            {
                if (_tagRt.gameObject.activeSelf != visible) _tagRt.gameObject.SetActive(visible);
                if (visible && ok)
                {
                    _tagRt.anchoredPosition = local + new Vector2(0f, 26f);
                    float d = Vector3.Distance(cam.transform.position, transform.position);
                    // 太远时缩淡，避免整屏都是名字
                    float a = Mathf.Clamp01(1f - (d - 22f) / 18f) * 0.95f + 0.05f;
                    Color c = Dead ? NameDead : (Downed ? NameDownedDim : NameColor);
                    _tag.color = new Color(c.r, c.g, c.b, (Dead || Downed) ? 0.95f : a);
                    _tag.fontSize = d > 28f ? 13 : 15;
                }
            }

            if (_bubbleT >= 0f && _bubble != null)
            {
                _bubbleT += dt;
                float u = _bubbleT / BubbleLife;
                if (u >= 1f)
                {
                    _bubbleT = -1f;
                    _bubbleRt.gameObject.SetActive(false);
                }
                else
                {
                    if (_bubbleRt.gameObject.activeSelf != visible) _bubbleRt.gameObject.SetActive(visible);
                    if (visible && ok)
                    {
                        _bubbleRt.anchoredPosition = local + new Vector2(0f, 54f);
                        _bubbleRt.localScale = Vector3.one * (1f + 0.35f * Mathf.Exp(-_bubbleT * 16f));
                        float a = u > 0.62f ? 1f - (u - 0.62f) / 0.38f : 1f;
                        _bubble.color = new Color(BubbleColor.r, BubbleColor.g, BubbleColor.b, a);
                    }
                }
            }
        }

        void OnDestroy()
        {
            if (_tag != null) Destroy(_tag.gameObject);
            if (_bubble != null) Destroy(_bubble.gameObject);
        }
    }
}
