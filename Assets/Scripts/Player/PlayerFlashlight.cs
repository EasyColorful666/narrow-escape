using NarrowEscape.Core;
using NarrowEscape.UI;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 手电（原 Godot 版 player.gd 的 Flashlight / FlashlightFP 的合并版）：
    /// 一盏暖白的聚光灯挂在相机前方——原版两盏灯也都在相机节点下，按人称切显隐，
    /// 这里只有一台相机，于是只留一盏，按 F 或触屏「手电」键开关。
    /// </summary>
    public sealed class PlayerFlashlight : MonoBehaviour
    {
        public bool IsOn { get; private set; }

        Light _spot;

        /// <summary>相机建好后由 Bootstrap 调一次：把灯挂到相机上并指向正前方。</summary>
        public void Bind(Camera cam)
        {
            if (_spot != null || cam == null) return;

            var go = new GameObject("Flashlight");
            go.transform.SetParent(cam.transform, false);
            go.transform.localPosition = new Vector3(0.16f, -0.08f, 0.06f);
            go.transform.localRotation = Quaternion.identity;

            var l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = new Color(1f, 0.95f, 0.87f);
            l.intensity = 2.8f;
            l.range = 32f;
            l.spotAngle = 64f;        // 原版 spot_angle 33° 是半角，Unity 的 spotAngle 是全角
            l.innerSpotAngle = 46f;
            l.shadows = LightShadows.Soft;
            l.shadowStrength = 0.72f;
            l.enabled = IsOn;
            _spot = l;
        }

        public void Toggle() => Set(!IsOn);

        public void Set(bool on)
        {
            if (IsOn == on) return;
            IsOn = on;
            if (_spot != null) _spot.enabled = on;
            Sfx.Play("flashlight_click", -7f, 0.03f);
        }

        void Update()
        {
            // 界面打开时 F 不响应，否则在背包里翻东西会顺手把手电按掉
            if (Input.GetKeyDown(KeyCode.F) && !UiFocus.Blocking) Toggle();
        }
    }
}
