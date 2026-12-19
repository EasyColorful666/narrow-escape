using System.Collections;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape.Core
{
    /// <summary>
    /// 主菜单场景（Assets/Scenes/MainMenu.unity）的唯一入口。
    ///
    /// 和原 Godot 版一致，菜单是**独立场景 + 自己的镜头**：
    /// 现场只生成"看得见的那一块"——黄昏的天空、岛的地形、村口的房子——
    /// 不建玩家、不建尸群、不刷容器，所以进得很快；镜头在村口慢慢横移，
    /// 云在飘、太阳压在地平线上，这就是原版那个"旋转的场景"。
    ///
    /// 和旧实现（主菜单盖在游戏场景上）相比：
    ///   · 场景里没有 PauseMenu，Esc 不会弹出暂停菜单；
    ///   · 场景里没有 TouchLook，光标从头到尾自由可见；
    ///   · 不再靠 Time.timeScale=0 冻世界，天黑天亮、云、镜头都按真实时间走。
    /// </summary>
    public sealed class MenuBoot : MonoBehaviour
    {
        [Header("画质")]
        [Range(0, 2)] public int Quality = 1;

        [Header("材质")]
        public Material TerrainMaterial;

        const float MenuClock = 0.722f;        // 黄昏：太阳贴着地平线，影子很长

        DayNight _env;
        Camera _cam;
        UI.MainMenu _menu;
        float _t;
        bool _saveRefreshed;
        bool _worldReady;

        IEnumerator Start()
        {
            // 菜单里光标必须自由：这里不是游戏，没有"锁定视角"这回事
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            Time.timeScale = 1f;
            UI.UiFocus.ResetAll();

            PlatformBoot.Ensure();

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Quality >= 2 ? 60 : 45;

            GameSettings.ParseCommandLine();
            GameSettings.EnsureLoaded();
            Sfx.Volume = GameSettings.SfxVolume;
            GameSettings.ApplyQuality();

            BuildEnvironment();
            BuildCamera();
            Music.Boot();
            Music.EnterMenu();

            // 菜单界面先出来（天空已经在背后渲染），地形随后补上
            _menu = gameObject.AddComponent<UI.MainMenu>();
            _menu.Env = _env;
            _menu.RefreshSave();

            // ---------------------------------------------------- 地形（只生成岛，不建城）
            var terrainGo = new GameObject("World");
            var terrain = terrainGo.AddComponent<TerrainBuilder>();
            terrain.TerrainMaterial = TerrainMaterial != null ? TerrainMaterial
                                                              : Bootstrap.MakeFallbackTerrainMaterial();
            yield return terrain.BuildAsync();

            // ---------------------------------------------------- 村口（镜头看的就是这里）
            Village.Build(terrainGo.transform);
            _worldReady = true;
            _t = 0f;
            UpdateCamera();
        }

        void BuildEnvironment()
        {
            var envGo = new GameObject("WorldEnv");
            var sunGo = new GameObject("Sun");
            sunGo.transform.SetParent(envGo.transform, false);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.94f, 0.84f);
            sun.intensity = 1.05f;
            sun.shadows = Quality >= 1 ? LightShadows.Soft : LightShadows.None;
            sun.shadowStrength = 0.86f;
            sunGo.transform.rotation = Quaternion.Euler(38f, 148f, 0f);

            _env = envGo.AddComponent<DayNight>();
            _env.Bind(sun);
            _env.AutoAdvance = true;
            _env.CloudAmount = 0.5f;
            _env.ExposureBias = 0.22f;
            _env.MinutesPerDay = Mathf.Max(GameSettings.DayMinutes * 2.4f, 24f);
            _env.SetTime(MenuClock);
            _env.SetDay(1);
        }

        void BuildCamera()
        {
            var camGo = new GameObject("MenuCamera");
            camGo.tag = "MainCamera";
            _cam = camGo.AddComponent<Camera>();
            _cam.fieldOfView = 62f;
            _cam.nearClipPlane = 0.08f;
            _cam.farClipPlane = 900f;
            _cam.clearFlags = CameraClearFlags.Skybox;
            if (FindObjectOfType<AudioListener>() == null)
                camGo.AddComponent<AudioListener>();
            camGo.AddComponent<NarrowEscape.Fx.SunShafts>();
            UpdateCamera();
        }

        void Update()
        {
            // 设置里改了"一天时长"会顺带改到 Env 的节奏，菜单始终要慢一点
            if (_env != null)
                _env.MinutesPerDay = Mathf.Max(GameSettings.DayMinutes * 2.4f, 24f);

            // 云端存档是异步拉的：拉到了再刷一次存档卡片
            if (!_saveRefreshed && GameState.CloudReady)
            {
                _saveRefreshed = true;
                if (_menu != null) _menu.RefreshSave();
            }

            if (!_worldReady) return;
            _t += Time.unscaledDeltaTime;
            UpdateCamera();
        }

        /// <summary>
        /// 村口高机位：缓慢横移 + 轻微起伏，站在检查站外往村里看。
        /// 系数照搬原版 main_menu.gd 的 _update_camera。
        /// </summary>
        void UpdateCamera()
        {
            if (_cam == null) return;
            float x = 2.0f + Mathf.Sin(_t * 0.085f) * 2.6f;
            float z = 25.0f + Mathf.Cos(_t * 0.061f) * 1.8f;
            float ground = IslandTerrain.HeightAt(x, z);
            float y = ground + 6.2f + Mathf.Sin(_t * 0.052f) * 0.28f;

            Vector3 pos = new Vector3(x, y, z);
            Vector3 target = new Vector3(-1.2f, IslandTerrain.HeightAt(-1.2f, -30f) + 1.9f, -30f);
            _cam.transform.position = pos;
            _cam.transform.rotation = Quaternion.LookRotation(target - pos, Vector3.up);
        }
    }
}
