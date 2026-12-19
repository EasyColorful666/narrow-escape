using System.Collections;
using NarrowEscape.AI;
using NarrowEscape.Character;
using NarrowEscape.Core;
using NarrowEscape.World;
using UnityEngine;

namespace NarrowEscape
{
    /// <summary>
    /// 场景入口：按顺序把世界拼起来——昼夜/天空 → 地形 → 建筑 → 容器 → 玩家 → 相机 → 尸群。
    /// 故意不用预制体：和 Godot 版一样，世界是运行时生成的，
    /// 场景里只有这一个 Boot 物体，免得改一个数值要去动十几个预制体。
    /// </summary>
    public sealed class Bootstrap : MonoBehaviour
    {
        [Header("画质")]
        [Range(0, 2)] public int Quality = 1;

        [Header("材质")]
        public Material TerrainMaterial;

        public bool WorldReady { get; private set; }
        public DayNight Env { get; private set; }
        public AI.Horde HordeMgr { get; private set; }
        public GameObject Player { get; private set; }

        NarrowEscape.Player.Skills _skillsRef;
        PlayerInventory _packRef;
        float _baseWeight;

        IEnumerator Start()
        {
            // Builda 平台握手 + 云端存档：主菜单场景通常已经做过了，
            // PlatformBoot 里只执行一次（直接打开 Main 场景调试时由这里兜底）。
            PlatformBoot.Ensure();

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Quality >= 2 ? 60 : 45;

            // 静态计数跨"重开场景"会残留，新局一进来就 blocking 会像按键坏了
            UI.UiFocus.ResetAll();
            // 读档意图在本帧开始就定下：BuildPlayer 之后据此决定是否发职业开局物资
            bool pendingLoad = GameState.PendingLoad && GameState.Exists;

            GameSettings.ParseCommandLine();
            GameSettings.EnsureLoaded();
            Sfx.Volume = GameSettings.SfxVolume;

            ApplyQuality();
            BuildEnvironment();

            // ---------------------------------------------------- 地形
            var terrainGo = new GameObject("World");
            var terrain = terrainGo.AddComponent<TerrainBuilder>();
            // 场景里那份 Terrain.mat 是早期的纯色占位，没有接贴图；只有真正的地表混合着色器才用
            bool splat = TerrainMaterial != null && TerrainMaterial.shader != null
                         && TerrainMaterial.shader.name.Contains("TerrainSplat");
            terrain.TerrainMaterial = splat ? TerrainMaterial : MakeFallbackTerrainMaterial();

            var sw = System.Diagnostics.Stopwatch.StartNew();
            yield return terrain.BuildAsync();
            Debug.Log($"[world] 地形建成：{terrain.ChunkCount} 块 · {sw.ElapsedMilliseconds} ms");

            // ---------------------------------------------------- 村庄 + 三座城（固定坐标 + 固定种子）
            sw.Restart();
            LootSites.Clear();
            Village.Build(terrainGo.transform);
            Cities.Build(terrainGo.transform);
            Debug.Log($"[world] 建筑建成 · 可搜点位 {LootSites.Anchors.Count} 个 · {sw.ElapsedMilliseconds} ms");

            // ---------------------------------------------------- 容器 / 地面物资
            sw.Restart();
            WorldPopulator.Populate(terrainGo.transform);
            Debug.Log($"[world] 容器实例化完成 · {sw.ElapsedMilliseconds} ms");

            // ---------------------------------------------------- 载具
            var vehicles = Vehicle.SpawnAll(terrainGo.transform);
            Debug.Log($"[world] 载具 {vehicles.Count} 辆");

            // ---------------------------------------------------- 玩家
            Player = BuildPlayer(out var motor, out var skills);
            _skillsRef = skills;
            _packRef = Player.GetComponent<PlayerInventory>();
            if (_packRef != null) _baseWeight = _packRef.Bag.MaxWeight - skills.CarryBonus();

            // 新一局才发开局物资；读档由 LoadInto 按存档还原职业（不补发）
            if (!pendingLoad)
            {
                PlayerClass.Current = PlayerClass.Selected;
                PlayerClass.GiveStarterKit(_packRef);
            }

            // ---------------------------------------------------- 相机
            var camGo = new GameObject("MainCamera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 900f;
            cam.transform.position = Player.transform.position + Vector3.up * 1.6f;

            // 代码建的相机没有 AudioListener：没有它整个世界都是哑的
            if (Object.FindObjectOfType<AudioListener>() == null)
                camGo.AddComponent<AudioListener>();

            // 音乐放在相机之后起：AudioSource 一开播就需要有听者，否则控制台每帧刷警告
            Music.Boot();

            var look = camGo.AddComponent<TouchLook>();
            var follow = camGo.AddComponent<ThirdPersonCamera>();
            camGo.AddComponent<NarrowEscape.Fx.SunShafts>();   // 太阳光轴（自己找方向光）
            follow.Target = motor.Visual != null ? motor.Visual : Player.transform;
            follow.Bind(look, GameConfig.SpawnYawDeg);
            motor.CameraPivot = camGo.transform;

            var combat = Player.GetComponent<PlayerCombat>();
            combat.Cam = cam;
            combat.Rig = motor.Rig;
            combat.Skills = skills;
            combat.FollowCam = follow;
            // 手电：一盏暖白聚光灯挂在相机上，F 或触屏「手电」键开关
            var torch = Player.AddComponent<PlayerFlashlight>();
            torch.Bind(cam);

            var weapons = Player.GetComponent<PlayerWeapons>();
            weapons.Rig = motor.Rig;
            weapons.Pack = Player.GetComponent<PlayerInventory>();
            weapons.Cam = cam;
            combat.Weapons = weapons;

            // 技能升级弹一条提示（不打断操作，扫一眼就知道）
            skills.Leveled += (id, lv) =>
                UI.Hud.Toast("技能提升 · " + NarrowEscape.Player.Skills.Names[id] + " " + lv
                             + " 级 —— " + skills.EffectText(id));

            // ---------------------------------------------------- HUD
            var uiGo = new GameObject("UI");
            var hud = uiGo.AddComponent<UI.Hud>();
            hud.Health = Player.GetComponent<PlayerHealth>();
            hud.Pack = Player.GetComponent<PlayerInventory>();
            hud.Combat = combat;
            hud.Motor = motor;

            var vehHud = uiGo.AddComponent<UI.VehicleHud>();
            combat.VehHud = vehHud;

            // 建造模式（B）+ 建造栏 + Q 喊叫嗓音
            var build = Player.AddComponent<World.BuildSystem>();
            build.Combat = combat;
            build.Host = terrainGo.transform;
            build.Pack = Player.GetComponent<PlayerInventory>();
            var buildHud = uiGo.AddComponent<UI.BuildHud>();
            buildHud.Bind(build);
            build.Hud = buildHud;
            combat.Build = build;

            var voice = Player.AddComponent<PlayerVoice>();
            voice.Bind(combat);
            voice.Build = build;

            // 联机合作（Builda Online）：组件常驻，只有从主菜单「联机合作」进来（或测试里调 StartOnline）才连
            var netPanel = uiGo.AddComponent<UI.NetPanel>();
            var net = uiGo.AddComponent<Net.NetManager>();
            netPanel.Bind(net);
            net.Bind(Player, terrainGo.transform, cam, netPanel);
            var revive = Player.AddComponent<Net.ReviveSystem>();
            revive.Health = Player.GetComponent<PlayerHealth>();
            revive.Motor = motor;
            if (Net.NetManager.PendingStart)
            {
                Net.NetManager.PendingStart = false;
                net.StartOnline();
            }

            var packUi = uiGo.AddComponent<UI.BackpackUi>();
            packUi.Pack = hud.Pack;
            packUi.Health = hud.Health;

            // 搜刮窗口 / 身体状况：独立面板，HUD 上不占位置，开的时候互斥
            var lootUi = uiGo.AddComponent<UI.LootWindow>();
            lootUi.Pack = hud.Pack;

            var healthUi = uiGo.AddComponent<UI.HealthWindow>();
            healthUi.Health = hud.Health;
            healthUi.Pack = hud.Pack;

            combat.Loot = lootUi;
            combat.Injuries = healthUi;

            // 开镜镜筒（M416 的瞄准镜才出现）
            uiGo.AddComponent<UI.ScopeOverlay>();

            var mapUi = uiGo.AddComponent<UI.MapView>();
            mapUi.Player = Player.transform;

            var pause = uiGo.AddComponent<UI.PauseMenu>();
            pause.Player = Player;
            pause.Env = Env;
            pause.Backpack = packUi;
            pause.Loot = lootUi;
            pause.Injuries = healthUi;
            pause.Map = mapUi;

            var settingsUi = uiGo.AddComponent<UI.SettingsPanel>();
            pause.Settings = settingsUi;

            // 触屏控件（左下摇杆 + 右侧动作键 + 顶部面板键）：按平台/设置自动显隐
            var touchUi = uiGo.AddComponent<UI.TouchUi>();
            touchUi.Combat = combat;
            touchUi.Motor = motor;
            touchUi.Health = hud.Health;
            touchUi.Build = build;
            touchUi.Voice = voice;
            touchUi.Torch = torch;
            touchUi.PackUi = packUi;
            touchUi.HealthUi = healthUi;
            touchUi.MapUi = mapUi;
            touchUi.Pause = pause;

            // ---------------------------------------------------- 制作面板 / 生存目标 / 结算
            var craftUi = uiGo.AddComponent<UI.CraftPanel>();
            craftUi.Pack = hud.Pack;
            craftUi.Health = hud.Health;

            var goal = uiGo.AddComponent<Core.EscapeObjective>();
            goal.Player = Player;
            goal.Env = Env;
            goal.Pack = hud.Pack;
            goal.Health = hud.Health;
            var goalHud = uiGo.AddComponent<UI.ObjectiveHud>();
            goalHud.Bind(goal, hud.Health);

            // ---------------------------------------------------- 尸群
            var hordeGo = new GameObject("Horde");
            hordeGo.transform.SetParent(transform, false);
            HordeMgr = hordeGo.AddComponent<Horde>();
            HordeMgr.Bind(Player.transform);

            WorldReady = true;

            WorldReady = true;

            // 主菜单现在是独立场景（MainMenu.unity）：这里不再盖菜单、也没有
            // 需要跳过的 ShowStartMenu。菜单点「继续游戏」时会把 PendingLoad 置真，
            // 世界建完后在这里读档；新游戏/直接调试则清掉标记。
            // （pendingLoad 已在协程开头算好，上面发开局物资时就用过）
            GameState.PendingLoad = false;

            if (pendingLoad)
            {
                if (GameState.LoadInto(Player, Env, out var sum))
                    UI.Hud.Toast("已读档 · " + sum);
            }
            Music.EnterGame();

            if (HasArg("-smoketest"))
            {
                yield return new WaitForSeconds(1.2f);
                Debug.Log($"[smoke] 玩家 y={Player.transform.position.y:F2} · 相机 {camGo.transform.position:F2}"
                          + $" · 分块 {terrain.ChunkCount} · 容器 {WorldPopulator.All.Count}"
                          + $" · 僵尸 {HordeMgr.AliveCount()} · {Env.ClockText()}");
                Debug.Log("[smoke] PASS");
                Application.Quit(0);
            }
        }

        private static bool HasArg(string name)
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a == name) return true;
            return false;
        }

        private void Update()
        {
            if (!WorldReady) return;

            // 兜底：UI 全关却还冻着时间，人就永远走不动。任何一条关闭路径漏了
            // 恢复 timeScale 都会被这里接住（暂停/背包打开时 Blockers>0，不会误触）。
            if (UI.UiFocus.Blockers == 0 && Time.timeScale == 0f) Time.timeScale = 1f;

            // 抗性等级实时喂给伤情系统：止血更快、骨折概率更低
            if (Player != null && _skillsRef != null)
            {
                var h = _skillsRef.GetComponent<PlayerHealth>();
                if (h != null)
                {
                    h.InjuryMult = _skillsRef.InjuryChanceMult();
                    h.ClotMult = _skillsRef.BleedDecayMult();
                }
            }

            // 力量等级是"随时可涨"的，负重上限每帧跟一次（背包那套只读这个数）
            if (_packRef != null && _skillsRef != null)
            {
                _packRef.Bag.MaxWeight = _baseWeight + _skillsRef.CarryBonus();
                _packRef.Bag.ThresholdMult = _skillsRef.OverweightThresholdMult();
            }

            // 调试期的存取档；正式版走暂停菜单
            if (Input.GetKeyDown(KeyCode.F5))
            {
                UI.Hud.Toast(GameState.Save(Player, Env) ? "已存档" : "存档失败");
            }
            if (Input.GetKeyDown(KeyCode.F9) && GameState.Exists)
            {
                UI.Hud.Toast(GameState.LoadInto(Player, Env, out var sum) ? "已读档" : "读档失败");
            }
        }

        // =========================================================== 环境
        private void BuildEnvironment()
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

            Env = envGo.AddComponent<DayNight>();
            // 低配档：一天走得更"慢"花钱的地方在哪都省不掉，但阴影距离已在 ApplyQuality 里压过
            if (Quality == 0) sun.shadowStrength = 0.75f;
            Env.Bind(sun);
        }

        private void ApplyQuality()
        {
            switch (Quality)
            {
                case 0:
                    QualitySettings.shadowDistance = 30f;
                    QualitySettings.shadowCascades = 1;
                    QualitySettings.antiAliasing = 0;
                    QualitySettings.pixelLightCount = 1;
                    break;
                case 1:
                    QualitySettings.shadowDistance = 55f;
                    QualitySettings.shadowCascades = 2;
                    QualitySettings.antiAliasing = 2;
                    QualitySettings.pixelLightCount = 2;
                    break;
                default:
                    QualitySettings.shadowDistance = 80f;
                    QualitySettings.shadowCascades = 4;
                    QualitySettings.antiAliasing = 4;
                    QualitySettings.pixelLightCount = 4;
                    break;
            }
        }

        // =========================================================== 玩家
        private GameObject BuildPlayer(out PlayerMotor motor, out NarrowEscape.Player.Skills skills)
        {
            var go = new GameObject("Player");
            go.transform.position = SnapToGround(GameConfig.Spawn);

            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.78f;
            cc.radius = 0.32f;
            cc.center = new Vector3(0f, 0.89f, 0f);
            cc.slopeLimit = 52f;
            cc.stepOffset = 0.42f;
            cc.skinWidth = 0.03f;

            // 造型：Swat 模型 + 程序化骨骼动画（与 Godot 版同一套 Mixamo 骨架）
            var visual = new GameObject("Visual");
            visual.transform.SetParent(go.transform, false);
            // 出生朝向 = 相机朝向（第三人称一进游戏就是背对镜头）
            visual.transform.rotation = Quaternion.Euler(0f, GameConfig.SpawnYawDeg, 0f);

            var rig = CharacterBuilder.Player(visual.transform, out _);
            if (rig == null)
            {
                // 模型缺失也别崩：退回胶囊，至少能跑动
                var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                body.name = "FallbackBody";
                body.transform.SetParent(visual.transform, false);
                body.transform.localPosition = new Vector3(0f, 0.89f, 0f);
                body.transform.localScale = new Vector3(0.62f, 0.9f, 0.62f);
                Object.Destroy(body.GetComponent<Collider>());
            }

            var health = go.AddComponent<PlayerHealth>();
            var pack = go.AddComponent<PlayerInventory>();

            // 技能要早于 Motor/Combat 加：它们的 Awake 会抓不到引用就退化成无加成
            skills = go.AddComponent<NarrowEscape.Player.Skills>();

            motor = go.AddComponent<PlayerMotor>();
            motor.Visual = visual.transform;
            motor.Rig = rig;
            motor.Health = health;
            motor.Skills = skills;

            var combat = go.AddComponent<PlayerCombat>();
            combat.Pack = pack;
            combat.Health = health;
            combat.Motor = motor;
            combat.Rig = rig;
            combat.Skills = skills;
            go.AddComponent<PlayerWeapons>();

            // 力量等级直接加负重上限；超重阈值也一起放宽
            pack.Bag.MaxWeight += skills.CarryBonus();
            pack.Bag.ThresholdMult = skills.OverweightThresholdMult();

            // 出生自带一份"身上穿的"：贴身的衣物不影响负重上限，先给个最基础的
            pack.ApplyEquipment();

            return go;
        }

        public static Vector3 SnapToGround(Vector3 p)
        {
            p.y = IslandTerrain.HeightAt(p.x, p.z) + 1.2f;
            return p;
        }

        // =========================================================== 地表材质
        public static Material MakeFallbackTerrainMaterial()
        {
            var shader = Shader.Find("NarrowEscape/TerrainSplat");
            if (shader != null)
            {
                var m = new Material(shader) { name = "TerrainSplat" };
                m.SetTexture("_GrassAlbedo", Resources.Load<Texture2D>("Textures/grass"));
                m.SetTexture("_GrassNormal", Resources.Load<Texture2D>("Textures/grass_n"));
                m.SetTexture("_DirtAlbedo", Resources.Load<Texture2D>("Textures/dirt"));
                m.SetTexture("_DirtNormal", Resources.Load<Texture2D>("Textures/dirt_n"));
                // 没有专门的沙地贴图：用泥土贴图 + 沙色染，远看反而比纯色沙更像海滩
                m.SetTexture("_SandAlbedo", Resources.Load<Texture2D>("Textures/dirt"));
                m.SetTexture("_SandNormal", Resources.Load<Texture2D>("Textures/dirt_n"));
                m.SetFloat("_DetailScale", 0.42f);
                m.SetFloat("_MacroScale", 0.09f);
                m.SetFloat("_BumpScale", 0.9f);
                m.SetFloat("_Smoothness", 0.07f);
                // 与 TerrainSplat.shader 的默认值保持一致：这里曾被旧的 1.15 覆盖，
                // 导致着色器里调亮的默认值根本没生效。日照方向修正后 1.18 足够亮，
                // 再高草地会发荧光/发黄。
                m.SetFloat("_Brightness", 1.18f);
                m.SetColor("_SandColor", new Color(1.58f, 1.45f, 1.14f));
                m.SetColor("_DirtColor", new Color(1.06f, 0.97f, 0.85f));
                m.SetColor("_GrassColor", new Color(1.12f, 1.26f, 0.96f));
                return m;
            }

            var mat = new Material(Shader.Find("Standard"));
            mat.color = new Color(0.36f, 0.34f, 0.27f);
            mat.SetFloat("_Glossiness", 0.12f);
            return mat;
        }
    }
}
