using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 越肩第三人称相机。数值沿用 Godot 版：距离 3.35m、高度 1.52m、右肩偏移 0.52m，
    /// 俯仰 -34°~72°。相机被墙挡住时用 SphereCast 往回缩，不穿墙。
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class ThirdPersonCamera : MonoBehaviour
    {
        public Transform Target;
        public float Distance = 3.35f;
        public float Height = 1.52f;
        public float Shoulder = 0.52f;
        public float PitchMin = -34f;
        public float PitchMax = 72f;
        public float CollisionRadius = 0.28f;
        public LayerMask CollisionMask = ~0;
        public float FollowSharpness = 18f;

        /// <summary>第一人称（原版 F4）：相机挪到眼高、俯仰放宽到 ±78°。</summary>
        public bool FirstPerson;
        public float EyeHeight = 1.62f;

        /// <summary>相机弹簧臂要忽略的碰撞体（开车时忽略自己开的车，否则镜头被车顶缩到贴脸）。</summary>
        public Transform Ignore;

        /// <summary>驾驶时视角自动回正到车头方向（鼠标还能瞄一眼，松手自己转回来）。</summary>
        [System.NonSerialized] public bool AutoFace;
        [System.NonSerialized] public float AutoFaceTarget;
        [System.NonSerialized] public float AutoFaceRate = 5.5f;

        public void SetYaw(float deg) { _yaw = deg; _pivot = Vector3.zero; _pivotVel = Vector3.zero; }
        public void SetPitch(float deg) { _pitch = Mathf.Clamp(deg, PitchMin, PitchMax); }

        private TouchLook _input;
        private float _yaw;
        private float _pitch = 12f;
        private float _distanceNow;
        private Vector3 _pivot;
        private Vector3 _pivotVel;

        public void Bind(TouchLook input, float startYawDeg)
        {
            _input = input;
            _yaw = startYawDeg;
            _distanceNow = Distance;
        }

        private void LateUpdate()
        {
            if (Target == null) return;
            float dt = Time.deltaTime;

            bool touch = Input.touchCount > 0;
            // 双保险：输入源自己会挡，这里再挡一层，免得别的实现漏过来
            Vector2 look = _input != null && !UI.UiFocus.Blocking && Time.timeScale > 0f
                ? _input.ConsumeLookDegrees(touch)
                : Vector2.zero;
            if (_input != null && (UI.UiFocus.Blocking || Time.timeScale <= 0f))
                _input.ConsumeLookDegrees(false);   // 把攒下的增量吃掉，关菜单瞬间不跳

            _yaw += look.x;
            _pitch = Mathf.Clamp(_pitch + look.y,
                                 FirstPerson ? -78f : PitchMin,
                                 FirstPerson ? 78f : PitchMax);

            if (AutoFace)
            {
                float diff = Mathf.DeltaAngle(_yaw, AutoFaceTarget);
                float step = AutoFaceRate * dt;
                _yaw += Mathf.Clamp(diff, -step, step);
            }

            // 第一人称：眼高相机，不做弹簧臂（贴在头里，穿墙也无所谓）
            if (FirstPerson)
            {
                transform.position = Target.position + Vector3.up * EyeHeight;
                transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
                _pivot = Target.position + Vector3.up * Height;
                _distanceNow = 0.2f;
                return;
            }

            // 目标点平滑跟随（下坡/台阶时镜头不抖）
            Vector3 wantPivot = Target.position + Vector3.up * Height;
            _pivot = Vector3.SmoothDamp(_pivot, wantPivot, ref _pivotVel, 1f / FollowSharpness, Mathf.Infinity, dt);
            if (_pivot == Vector3.zero) _pivot = wantPivot;

            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 back = rot * Vector3.back;
            Vector3 shoulder = rot * new Vector3(Shoulder, 0f, 0f);
            Vector3 anchor = _pivot + shoulder;

            float wantDist = Distance;
            // 用 SphereCastAll 跳过 Ignore（自己开的车），不然弹簧臂会被车顶顶住
            var hits = Physics.SphereCastAll(anchor, CollisionRadius, back, Distance, CollisionMask,
                                             QueryTriggerInteraction.Ignore);
            float best = Distance;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null) continue;
                if (h.distance <= 0f) continue;   // 起点就重叠的（自身/贴脸）不算
                if (Ignore != null && h.collider.transform.IsChildOf(Ignore)) continue;
                if (h.distance < best) best = h.distance;
            }
            if (best < Distance) wantDist = Mathf.Max(0.45f, best - CollisionRadius);

            // 收近要快（否则穿墙），推远要慢（否则出墙时镜头猛地弹出去）
            float k = wantDist < _distanceNow ? 24f : 6f;
            _distanceNow = Mathf.Lerp(_distanceNow, wantDist, 1f - Mathf.Exp(-k * dt));

            transform.position = anchor + back * _distanceNow;
            transform.rotation = rot;
        }
    }
}
