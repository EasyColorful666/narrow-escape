using System;
using System.IO;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape.Core
{
    /// <summary>
    /// 设置（原 Godot 版 settings.gd 的移植）。
    ///
    /// Godot 用 ConfigFile（分节 + 手改不易写坏）；Unity 这边落在
    /// persistentDataPath/settings.json，和 save_1.json 放一起 —— 打包后同一个
    /// 目录，玩家想手改也能改。
    ///
    /// 和存档的区别：这些是"这台机器上的偏好"，不跟存档走。
    /// 换存档不该把音量/灵敏度也换掉。
    ///
    /// 值改完统一走 ApplyAll()：主菜单没有 player、游戏里没有菜单，两边共用
    /// 一个入口，缺谁就跳过谁。
    /// </summary>
    public static class GameSettings
    {
        // ---------------------------------------------------------- 值
        public static float MouseMult = 1.0f;      // 鼠标灵敏度倍率
        public static float Fov = 78f;             // 第三人称视场角（开镜再乘 zoom）
        public static float DayMinutes = 16f;      // 一整天多少分钟
        public static int Quality = 2;             // 0 低 / 1 中 / 2 高
        public static bool Fullscreen;
        public static bool FirstPerson;
        public static int TouchUi;                 // 0 自动 / 1 开 / 2 关 = 触屏控件
        /// <summary>触屏按键自定义布局（归一化坐标 "id:x,y;..."，由 TouchUi 读写）。</summary>
        public static string TouchLayout = "";

        public static float MusicVolume = 0.45f;
        public static float SfxVolume = 0.70f;

        public static string PlayerName = "";
        public static int NetPort = 27015;
        public static int NetMaxPlayers = 6;
        public static string LastIp = "127.0.0.1";

        public static bool TouchOverride;          // 命令行 --touchui / --notouch

        public static string FilePath => Path.Combine(Application.persistentDataPath, "settings.json");

        // ---------------------------------------------------------- 序列化
        [Serializable]
        sealed class Dto
        {
            public float MouseMult = 1.0f;
            public float Fov = 78f;
            public float DayMinutes = 16f;
            public int Quality = 2;
            public bool Fullscreen;
            public bool FirstPerson;
            public int TouchUi;
            public string TouchLayout = "";
            public float MusicVolume = 0.45f;
            public float SfxVolume = 0.70f;
            public string PlayerName = "";
            public int NetPort = 27015;
            public int NetMaxPlayers = 6;
            public string LastIp = "127.0.0.1";
        }

        static bool _loaded;

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            Load();
        }

        public static void Load()
        {
            _loaded = true;
            try
            {
                if (!File.Exists(FilePath)) { EnsureName(); return; }
                var dto = JsonUtility.FromJson<Dto>(File.ReadAllText(FilePath));
                if (dto == null) { EnsureName(); return; }

                MouseMult = Mathf.Clamp(dto.MouseMult, 0.3f, 2.5f);
                Fov = Mathf.Clamp(dto.Fov, 62f, 98f);
                DayMinutes = Mathf.Clamp(dto.DayMinutes, 4f, 60f);
                Quality = Mathf.Clamp(dto.Quality, 0, 2);
                Fullscreen = dto.Fullscreen;
                FirstPerson = dto.FirstPerson;
                TouchUi = Mathf.Clamp(dto.TouchUi, 0, 2);
                TouchLayout = dto.TouchLayout ?? "";
                MusicVolume = Mathf.Clamp01(dto.MusicVolume);
                SfxVolume = Mathf.Clamp01(dto.SfxVolume);
                PlayerName = dto.PlayerName ?? "";
                NetPort = Mathf.Clamp(dto.NetPort, 1024, 65535);
                NetMaxPlayers = Mathf.Clamp(dto.NetMaxPlayers, 2, 16);
                LastIp = string.IsNullOrEmpty(dto.LastIp) ? "127.0.0.1" : dto.LastIp;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[settings] 读取失败，用默认值：" + e.Message);
            }
            EnsureName();
        }

        static void EnsureName()
        {
            // 留空就现编一个"幸存者037"：联机名单里一排空白比一排重名更难认人
            if (!string.IsNullOrWhiteSpace(PlayerName)) return;
            PlayerName = "幸存者" + UnityEngine.Random.Range(0, 1000).ToString("000");
            Save();
        }

        public static void Save()
        {
            try
            {
                var dto = new Dto
                {
                    MouseMult = MouseMult, Fov = Fov, DayMinutes = DayMinutes,
                    Quality = Quality, Fullscreen = Fullscreen, FirstPerson = FirstPerson,
                    TouchUi = TouchUi, TouchLayout = TouchLayout ?? "",
                    MusicVolume = MusicVolume, SfxVolume = SfxVolume,
                    PlayerName = PlayerName, NetPort = NetPort, NetMaxPlayers = NetMaxPlayers,
                    LastIp = LastIp,
                };
                File.WriteAllText(FilePath, JsonUtility.ToJson(dto, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[settings] 保存失败：" + e.Message);
            }
        }

        // ---------------------------------------------------------- 应用
        /// <summary>
        /// 把设置推到具体对象上。任何一项为空就跳过 —— 主菜单没有 player，
        /// 游戏里没有菜单相机，两边共用这一个入口。
        /// </summary>
        public static void ApplyAll(PlayerMotor motor = null, Camera cam = null,
                                    DayNight env = null, ThirdPersonCamera tp = null)
        {
            TouchLook.SensMult = MouseMult;

            if (cam != null)
            {
                cam.fieldOfView = Fov;
                // 越肩视角比第一人称窄 4°，不然边缘拉伸一眼能看出来
                if (tp != null) cam.fieldOfView = Mathf.Clamp(Fov - 4f, 58f, 94f);
            }
            if (env != null) env.MinutesPerDay = DayMinutes;
            if (motor != null) ApplyQuality(motor.gameObject);
        }

        /// <summary>画质只管"花不花得起"：阴影距离、像素灯、雾。低配手机走 0。</summary>
        public static void ApplyQuality(GameObject ctx = null)
        {
            switch (Quality)
            {
                case 0:
                    QualitySettings.shadowDistance = 26f;
                    QualitySettings.shadowCascades = 1;
                    QualitySettings.lodBias = 0.7f;
                    break;
                case 1:
                    QualitySettings.shadowDistance = 45f;
                    QualitySettings.shadowCascades = 2;
                    QualitySettings.lodBias = 1f;
                    break;
                default:
                    QualitySettings.shadowDistance = 70f;
                    QualitySettings.shadowCascades = 2;
                    QualitySettings.lodBias = 1.4f;
                    break;
            }
            QualitySettings.vSyncCount = 1;
            if (Fullscreen != Screen.fullScreen && !Application.isEditor) Screen.fullScreen = Fullscreen;
        }

        public static string QualityName()
        {
            switch (Mathf.Clamp(Quality, 0, 2))
            {
                case 0: return "低";
                case 1: return "中";
                default: return "高";
            }
        }

        // ---------------------------------------------------------- 触屏探测
        /// <summary>
        /// 刻意不拿"有没有触摸屏"当判据：带触摸屏的 Windows 笔记本也会返回 true，
        /// 而那类机器有键鼠，糊一整套触屏摇杆只会让玩家找不到北。
        /// 真手机靠平台判定，编辑器里靠命令行开关。
        /// </summary>
        public static bool Touch
        {
            get
            {
                if (TouchOverride) return true;
                if (_forceNoTouch) return false;
                switch (Mathf.Clamp(TouchUi, 0, 2))
                {
                    case 1: return true;
                    case 2: return false;
                }
                return Application.isMobilePlatform;
            }
        }

        static bool _forceNoTouch;

        public static void ParseCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--touchui") { TouchOverride = true; _forceNoTouch = false; }
                else if (args[i] == "--notouch") { _forceNoTouch = true; TouchOverride = false; }
            }
        }

        public static string TouchModeName()
        {
            switch (Mathf.Clamp(TouchUi, 0, 2))
            {
                case 0: return "自动";
                case 1: return "开";
                default: return "关";
            }
        }

        public static void SetTouchMode(int v)
        {
            TouchUi = Mathf.Clamp(v, 0, 2);
            Save();
        }
    }
}
