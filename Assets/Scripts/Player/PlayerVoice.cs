using System.Collections.Generic;
using NarrowEscape.AI;
using NarrowEscape.Core;
using NarrowEscape.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace NarrowEscape
{
    /// <summary>
    /// 玩家嗓音（原 Godot 版 voice.gd 的移植）：Q 键喊叫。
    ///
    /// 模仿《僵尸毁灭工程》的"喊叫"：按 Q 冲嗓子喊一句，台词蹦在头顶，
    /// 同时往噪声总线上丢一次事件 —— 附近的僵尸循声摸到你喊叫时站的位置。
    /// 喊完立刻挪窝，僵尸就会扑空。
    ///
    /// 项目里没有配音资源，反馈全靠视觉：
    ///   1) 头顶蹦台词（屏幕空间文字，跟随头部投影，穿墙也看得见）
    ///   2) 脚下一圈向外扩的声波环，把"喊到多远"直接画在地上
    /// </summary>
    public sealed class PlayerVoice : MonoBehaviour
    {
        public const float ShoutRadius = 24f;
        public const float ShoutLoudness = 1.4f;
        public const float ShoutCd = 1.7f;
        const float BubbleLife = 1.50f;
        const float RingLife = 1.25f;
        const float RingGrow = 0.42f;
        const float PanicDist = 9.0f;
        const int RingSegs = 72;
        static readonly Color RingColor = new Color(0.99f, 0.93f, 0.74f);

        static readonly string[] CallLines =
        {
            "喂！过来啊！", "你们就这点能耐？", "来啊，追我啊！",
            "一群废物！", "这儿呢，看不见？", "都给我过来！",
        };

        static readonly string[] PanicLines =
        {
            "你咬我啊！", "滚远点，蠢货！", "就这点本事？", "来啊，打我啊！",
        };

        public string LastLine { get; private set; } = "";
        public bool LastPanic { get; private set; }
        public int ShoutCount { get; private set; }
        public float Cooldown => _cd;
        /// <summary>联机钩子：喊出一句后触发（NetManager 广播给队友）。</summary>
        public System.Action<string> Shouted;
        /// <summary>建造模式引用：建造型态下 Q 是旋转，不喊叫。</summary>
        public BuildSystem Build;

        PlayerCombat _combat;
        PlayerMotor _motor;
        PlayerHealth _health;
        Camera _cam;

        float _cd;
        float _bubbleT = -1f;
        Color _bubbleBase = new Color(0.98f, 0.94f, 0.80f);

        Canvas _canvas;
        RectTransform _canvasRt;
        RectTransform _bubbleRt;
        Text _bubbleText;

        sealed class Ring
        {
            public LineRenderer Lr;
            public Transform Tr;
            public float T;
            public float Radius;
        }

        readonly List<Ring> _rings = new List<Ring>();

        public void Bind(PlayerCombat combat)
        {
            _combat = combat;
            _motor = GetComponent<PlayerMotor>();
            _health = GetComponent<PlayerHealth>();
            _cam = combat != null ? combat.Cam : null;
            EnsureUi();
        }

        void EnsureUi()
        {
            if (_canvas != null) return;
            _canvas = UI.UiKit.Canvas("UI_Shout", 102);
            _canvas.transform.SetParent(transform, false);
            // 只用来摆气泡文字，不需要吃输入
            var raycaster = _canvas.GetComponent<GraphicRaycaster>();
            if (raycaster != null) Destroy(raycaster);
            _canvasRt = (RectTransform)_canvas.transform;

            var t = UI.UiKit.Label(_canvasRt, "Bubble", "", 30, _bubbleBase, TextAnchor.MiddleCenter);
            _bubbleText = t;
            _bubbleRt = t.rectTransform;
            _bubbleRt.anchorMin = _bubbleRt.anchorMax = new Vector2(0.5f, 0.5f);
            _bubbleRt.pivot = new Vector2(0.5f, 0.5f);
            _bubbleRt.sizeDelta = new Vector2(720f, 48f);
            var shadow = t.GetComponent<Shadow>();
            if (shadow != null)
            {
                shadow.effectColor = new Color(0.05f, 0.04f, 0.03f, 0.92f);
                shadow.effectDistance = new Vector2(2f, -2f);
            }
            _bubbleRt.gameObject.SetActive(false);
        }

        // =========================================================== 对外
        public bool ReadyToShout => _cd <= 0f;

        /// <summary>喊一声，返回喊出来的台词；喊不出来（冷却中/未绑定）返回空串。</summary>
        public string Shout()
        {
            if (_combat == null || _cd > 0f) return "";
            _cd = ShoutCd;
            LastPanic = LivingZombieWithin(PanicDist);
            var pool = LastPanic ? PanicLines : CallLines;
            LastLine = pool[Random.Range(0, pool.Length)];
            ShoutCount++;
            ShowBubble(LastLine);
            SpawnRing(ShoutRadius);
            Noise.Ping(transform.position, ShoutRadius, ShoutLoudness);
            Shouted?.Invoke(LastLine);
            return LastLine;
        }

        public bool BubbleVisible => _bubbleRt != null && _bubbleRt.gameObject.activeSelf;
        public int RingCount => _rings.Count;

        // =========================================================== 每帧
        void Update()
        {
            // Q 喊叫：UI 打开、开车、建造模式（Q = 旋转）、死亡时不响应
            if (!Input.GetKeyDown(KeyCode.Q)) return;
            if (UI.UiFocus.Blocking) return;
            if (Build != null && Build.Active) return;
            if (_combat != null && _combat.Driving != null) return;
            if (_health != null && _health.IsDead) return;
            Shout();
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            _cd = Mathf.Max(_cd - dt, 0f);
            TickBubble(dt);
            TickRings(dt);
        }

        bool LivingZombieWithin(float r)
        {
            foreach (var z in Zombie.All)
            {
                if (z == null || z.IsDead) continue;
                if (Vector3.Distance(z.transform.position, transform.position) < r) return true;
            }
            return false;
        }

        float HeadHeight()
        {
            float y = 2.10f;
            if (_motor != null && _motor.IsCrouching) y = 1.48f;
            return y;
        }

        void ShowBubble(string text)
        {
            EnsureUi();
            if (_bubbleText == null) return;
            _bubbleText.text = text;
            // 骂人的话偏红，普通喊话偏暖白
            _bubbleBase = LastPanic ? new Color(0.99f, 0.62f, 0.44f) : new Color(0.98f, 0.94f, 0.80f);
            _bubbleText.color = _bubbleBase;
            _bubbleRt.gameObject.SetActive(true);
            _bubbleRt.localScale = Vector3.one;
            _bubbleT = 0f;
        }

        void TickBubble(float dt)
        {
            if (_bubbleRt == null || _bubbleT < 0f) return;
            _bubbleT += dt;
            float u = _bubbleT / BubbleLife;
            if (u >= 1f)
            {
                _bubbleRt.gameObject.SetActive(false);
                _bubbleT = -1f;
                return;
            }
            // 弹出来：先 1.5 倍再收回
            float pop = 1f + 0.5f * Mathf.Exp(-_bubbleT * 16f);
            _bubbleRt.localScale = Vector3.one * pop;

            float a = 1f;
            if (u > 0.62f) a = 1f - (u - 0.62f) / 0.38f;
            _bubbleText.color = new Color(_bubbleBase.r, _bubbleBase.g, _bubbleBase.b, a);

            // 跟随头部、边飘边淡
            var cam = _cam != null ? _cam : (_combat != null ? _combat.Cam : Camera.main);
            if (cam != null && _canvasRt != null)
            {
                Vector3 head = transform.position + Vector3.up * (HeadHeight() + 0.16f * u + 0.18f);
                Vector3 sp = cam.WorldToScreenPoint(head);
                if (sp.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        _canvasRt, sp, null, out var local))
                    _bubbleRt.anchoredPosition = local;
            }
        }

        void TickRings(float dt)
        {
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                var r = _rings[i];
                r.T += dt;
                float u = r.T / RingLife;
                if (u >= 1f || r.Lr == null)
                {
                    if (r.Lr != null) Destroy(r.Lr.gameObject);
                    _rings.RemoveAt(i);
                    continue;
                }
                float grow = Mathf.Clamp01(u / RingGrow);
                // ease-out：一出声就冲出去，之后迅速减速
                float e = 1f - Mathf.Pow(1f - grow, 3f);
                float sc = Mathf.Max(0.05f, e) * r.Radius;
                r.Tr.localScale = new Vector3(sc, sc, sc);

                float a = 0.62f * Mathf.Pow(1f - u, 1.25f) * Mathf.Clamp01(u / 0.05f);
                var c = new Color(RingColor.r, RingColor.g, RingColor.b, a);
                r.Lr.startColor = c;
                r.Lr.endColor = c;
            }
        }

        void SpawnRing(float radius)
        {
            var go = new GameObject("ShoutWave");
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.positionCount = RingSegs;
            lr.widthMultiplier = 0.018f;      // 乘以 scale：满半径 24m 时约 0.43m 宽
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;

            var sh = Shader.Find("Sprites/Default");
            var mat = sh != null ? new Material(sh) : new Material(Shader.Find("Standard"));
            lr.material = mat;
            lr.startColor = new Color(RingColor.r, RingColor.g, RingColor.b, 0f);
            lr.endColor = new Color(RingColor.r, RingColor.g, RingColor.b, 0f);

            // 环留在"喊叫时站的位置"不动，玩家跑开之后它能当地标看
            Vector3 center = transform.position;
            go.transform.position = new Vector3(center.x, center.y + 0.06f, center.z);
            go.transform.rotation = Quaternion.identity;

            // 沿圆周探一圈地面高度，归一化后烘进本地坐标（缩放时 y 自动按比例插值）
            for (int i = 0; i < RingSegs; i++)
            {
                float ang = Mathf.PI * 2f * i / RingSegs;
                float cx = Mathf.Cos(ang), sz = Mathf.Sin(ang);
                float wx = center.x + cx * radius;
                float wz = center.z + sz * radius;
                float h = IslandTerrain.HeightAt(wx, wz) - center.y;
                lr.SetPosition(i, new Vector3(cx, h / radius, sz));
            }

            float s0 = radius * 0.05f;
            go.transform.localScale = new Vector3(s0, s0, s0);
            _rings.Add(new Ring { Lr = lr, Tr = go.transform, T = 0f, Radius = radius });
        }
    }
}
