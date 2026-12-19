using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 触控 + 鼠标输入。桌面端用鼠标锁定后读轴；手机端左半屏是虚拟摇杆、
    /// 右半屏拖动转视角。Godot 版踩过的坑保留在这里：
    ///
    /// 1) 左右转视角的手感必须和上下对齐。鼠标灵敏度按弧度/像素给的是
    ///    0.126°/px（水平）和 0.172°/px（垂直），天生差 36%，手指横划会觉得"转不动"。
    ///    触控统一乘 TouchLookMult 压到同一水平。
    /// 2) 摇杆区域不能死按屏幕尺寸切：玩家可能把摇杆换到右边。这里按"首次按下的
    ///    半屏"判定，并且在离按下点一定半径内都算摇杆。
    /// </summary>
    public sealed class TouchLook : MonoBehaviour
    {
        public const float MouseSensX = 0.0022f;   // 弧度/像素
        public const float MouseSensY = 0.0030f;
        /// <summary>
        /// 触屏视角倍率（相对鼠标）。真机反馈「滑动太快」：原来 2.2 在手机上轻轻一划
        /// 就甩出去半圈，压到 0.62 后水平 ≈0.078°/px、垂直 ≈0.107°/px，半屏滑约 90°。
        /// </summary>
        public const float TouchLookMult = 0.62f;

        /// <summary>设置里的灵敏度倍率（0.3~2.5）。静态是因为它由设置页写、这里读。</summary>
        public static float SensMult = 1f;

        public static Vector2 MoveAxis { get; private set; }
        public static Vector2 LookDeltaPixels { get; private set; }

        public float StickRadiusScreenRatio = 0.16f;
        public float StickDeadzone = 0.12f;

        private int _moveFingerId = -1;
        private int _lookFingerId = -1;
        private Vector2 _stickOrigin;
        private Vector2 _stickValue;
        private Vector2 _lookLastPos;
        private bool _useMouse;

        private void Start()
        {
            _useMouse = !Application.isMobilePlatform;
            // 开局可能正盖着暂停菜单（timeScale=0）/ 有面板在（Blocking）：
            // 这时候绝不能锁光标 —— 以前无条件 lock，菜单里鼠标直接消失。
            if (_useMouse && !UI.UiFocus.Blocking && Time.timeScale > 0f)
                Cursor.lockState = CursorLockMode.Locked;
        }

        private void Update()
        {
            LookDeltaPixels = Vector2.zero;

            // 面板/暂停打开时一个像素都不吃。
            // Godot 版靠 get_tree().paused 自动停 _input，uGUI 不会：如果不挡，
            // 在菜单里拖鼠标会把镜头转到背后（Time.timeScale=0 也拦不住，
            // 因为角度累加不乘 deltaTime），关掉菜单后玩家按 W 就朝一个
            // 莫名其妙的方向走，看着完全像"按键失灵"。
            if (UI.UiFocus.Blocking || Time.timeScale <= 0f)
            {
                MoveAxis = Vector2.zero;
                _stickValue = Vector2.zero;
                // 面板/暂停期间触摸的 Ended 会被吞掉：把手指归属也清掉，回来时不留残影
                _moveFingerId = -1;
                _lookFingerId = -1;
                // 面板打开期间光标必须是"看得见、不锁"的状态，任何路径漏了都在这里兜底
                if (Cursor.lockState != CursorLockMode.None)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                return;
            }

            if (_useMouse)
            {
                // 有手指按在屏幕上（带触摸屏的桌面/网页端）就别再读鼠标轴，否则两份位移叠加
                bool hasTouch = Input.touchCount > 0;
                // 光标没锁就不吃鼠标：编辑器里 Game 视图失焦/重新锁定会伪造一次
                // 巨大的位移，视角会莫名甩到天上或脚下
                bool locked = Cursor.lockState == CursorLockMode.Locked;
                float mx = locked && !hasTouch ? Input.GetAxisRaw("Mouse X") : 0f;
                float my = locked && !hasTouch ? Input.GetAxisRaw("Mouse Y") : 0f;
                LookDeltaPixels = new Vector2(mx * 12f, my * 12f);   // 轴值≈像素/帧，12 是经验换算
                // 单帧超过 120px 一律当噪声丢掉（重新锁定/切窗口的那一帧）
                if (LookDeltaPixels.sqrMagnitude > 120f * 120f) LookDeltaPixels = Vector2.zero;
                MoveAxis = ReadKeyboardAxis();
                // 桌面带触屏 / --touchui 调试：没有 Input.touches 也要让触屏摇杆生效
                if (UI.TouchUi.Active && UI.TouchUi.StickActive)
                    MoveAxis = UI.TouchUi.StickVector;
                if (Input.GetKeyDown(KeyCode.Escape)) Cursor.lockState = CursorLockMode.None;
                else if (Input.GetMouseButtonDown(0) && Cursor.lockState != CursorLockMode.Locked)
                    Cursor.lockState = CursorLockMode.Locked;

                // 桌面端也允许用触屏（带触摸屏的笔记本）
                if (!hasTouch) return;
            }

            HandleTouches();
            // 触屏控件（UI.TouchUi）自己管摇杆：它按住的指头这里不碰，摇杆值以它为准
            if (UI.TouchUi.Active && UI.TouchUi.StickActive)
                MoveAxis = UI.TouchUi.StickVector;
        }

        private void HandleTouches()
        {
            float radius = Screen.height * StickRadiusScreenRatio;

            // 先核对上一帧记下的手指还在不在：系统吞掉 Ended（切后台/弹面板/手势接管）时
            // 旧 fingerId 会残留，下根手指复用同一个 id 就会被错当成视角指 / 摇杆指。
            bool moveSeen = false, lookSeen = false;
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch tt = Input.GetTouch(i);
                if (tt.fingerId == _moveFingerId) moveSeen = true;
                if (tt.fingerId == _lookFingerId) lookSeen = true;
            }
            if (!moveSeen) { _moveFingerId = -1; _stickValue = Vector2.zero; }
            if (!lookSeen) _lookFingerId = -1;

            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch t = Input.GetTouch(i);

                // 触屏控件（按钮/摇杆/左侧留白）占着的指头：任何阶段都不参与转视角。
                // 只在 Began 跳过不够：按住攻击键时指头若被记为上一根残留的视角指，
                // 或者身份错位，拖动就会被当成转视角 —— 真机反馈的「攻击误判成转视角」。
                if (UI.TouchUi.OwnsFinger(t.fingerId))
                {
                    if (t.fingerId == _lookFingerId) _lookFingerId = -1;
                    if (t.fingerId == _moveFingerId)
                    {
                        _moveFingerId = -1;
                        _stickValue = Vector2.zero;
                    }
                    continue;
                }

                if (t.phase == TouchPhase.Began)
                {
                    // 左半屏按下 → 摇杆；右半屏按下 → 视角（与 touch_ui.gd 的 0.40 分界一致）
                    if (t.position.x < Screen.width * 0.40f && _moveFingerId < 0)
                    {
                        _moveFingerId = t.fingerId;
                        _stickOrigin = t.position;
                        _stickValue = Vector2.zero;
                    }
                    else if (t.position.x >= Screen.width * 0.40f && _lookFingerId < 0)
                    {
                        _lookFingerId = t.fingerId;
                        _lookLastPos = t.position;
                    }
                }

                if (t.fingerId == _moveFingerId)
                {
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                    {
                        _moveFingerId = -1;
                        _stickValue = Vector2.zero;
                        continue;
                    }

                    Vector2 d = (t.position - _stickOrigin) / radius;
                    _stickValue = d.magnitude < StickDeadzone ? Vector2.zero : Vector2.ClampMagnitude(d, 1f);
                }
                else if (t.fingerId == _lookFingerId)
                {
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                    {
                        _lookFingerId = -1;
                        continue;
                    }
                    // 不用 Touch.deltaPosition：Unity WebGL 上它方向是反的、还是按帧累加的
                    // （真机表现为左右上下全反 + 越划越快）。用本次 position 减上次 position，
                    // 方向和幅度都由自己掌控。
                    Vector2 dp = t.position - _lookLastPos;
                    _lookLastPos = t.position;
                    if (dp.sqrMagnitude > 260f * 260f) dp = Vector2.zero;   // 切后台/掉帧的跳变
                    if (dp.sqrMagnitude > 0f) LookDeltaPixels += dp;
                }
            }

            MoveAxis = _stickValue;
            if (_moveFingerId < 0 && Input.touchCount == 0) MoveAxis = ReadKeyboardAxis();
        }

        private static Vector2 ReadKeyboardAxis()
        {
            float x = 0f, z = 0f;
            if (Input.GetKey(KeyCode.A)) x -= 1f;
            if (Input.GetKey(KeyCode.D)) x += 1f;
            if (Input.GetKey(KeyCode.S)) z -= 1f;
            if (Input.GetKey(KeyCode.W)) z += 1f;
            return new Vector2(x, z);
        }

        /// <summary>把本帧累积的像素增量换成角度增量（度）。触屏额外乘倍率。</summary>
        public Vector2 ConsumeLookDegrees(bool touch)
        {
            float mul = (touch ? TouchLookMult : 1f) * SensMult;
            Vector2 d = LookDeltaPixels;
            LookDeltaPixels = Vector2.zero;
            return new Vector2(
                d.x * MouseSensX * Mathf.Rad2Deg * mul,
                -d.y * MouseSensY * Mathf.Rad2Deg * mul);   // 屏幕 y 向下，屏幕往上推应该抬头
        }
    }
}
