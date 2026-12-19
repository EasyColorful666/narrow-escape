#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NarrowEscape.EditorTools
{
    /// <summary>
    /// 工程的初始化与自检（批处理调用）：
    ///   Unity.exe -batchmode -nographics -quit -projectPath E:\narrow-escape-unity
    ///             -executeMethod NarrowEscape.EditorTools.ProjectSetup.Run
    ///
    /// 做三件事：建材质资源、建 Main 场景、把 Player Settings 调到 WebGL 要求的值，
    /// 最后打印一份地形自检（高度范围 / 台地平整度 / 分块数量）。
    /// </summary>
    public static class ProjectSetup
    {
        private const string ScenePath = "Assets/Scenes/Main.unity";
        private const string MenuScenePath = "Assets/Scenes/MainMenu.unity";
        private const string MaterialDir = "Assets/Resources/Materials";

        [MenuItem("NarrowEscape/初始化工程")]
        public static void Run()
        {
            var terrainMat = EnsureTerrainMaterial();
            EnsureScene(terrainMat);
            ApplyPlayerSettings();
            RunSelfCheck();
            AssetDatabase.SaveAssets();
            Debug.Log("[setup] 完成");
        }

        private static Material EnsureTerrainMaterial()
        {
            if (!Directory.Exists(MaterialDir)) Directory.CreateDirectory(MaterialDir);

            string path = MaterialDir + "/Terrain.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = new Color(0.36f, 0.34f, 0.27f);
            mat.SetFloat("_Glossiness", 0.12f);
            mat.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void EnsureScene(Material terrainMat)
        {
            if (!Directory.Exists("Assets/Scenes")) Directory.CreateDirectory("Assets/Scenes");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var bootGo = new GameObject("Boot");
            var boot = bootGo.AddComponent<Bootstrap>();
            boot.TerrainMaterial = terrainMat;
            boot.Quality = 1;

            EditorSceneManager.SaveScene(scene, ScenePath);
            // 只保证「主菜单第一、Main 第二」，不要覆盖成只有 Main：
            // 之前这里把 Build Settings 写成单个 Main，重新初始化后发布的包会直接跳过主菜单。
            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>();
            if (File.Exists(MenuScenePath)) list.Add(new EditorBuildSettingsScene(MenuScenePath, true));
            list.Add(new EditorBuildSettingsScene(ScenePath, true));
            foreach (var sc in EditorBuildSettings.scenes)
                if (sc != null && sc.enabled && sc.path != ScenePath && sc.path != MenuScenePath) list.Add(sc);
            EditorBuildSettings.scenes = list.ToArray();
        }

        private static void ApplyPlayerSettings()
        {
            PlayerSettings.productName = "Narrow Escape";
            PlayerSettings.companyName = "Easycolorful";
            PlayerSettings.colorSpace = ColorSpace.Linear;

            // WebGL 的硬性要求：压缩 + 解压回退，否则 bundle-check 直接拒
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.memorySize = 512;
            PlayerSettings.WebGL.threadsSupport = false;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.WebGL, ManagedStrippingLevel.Medium);
            PlayerSettings.runInBackground = true;
        }

        private static void RunSelfCheck()
        {
            float min = float.MaxValue, max = float.MinValue;
            for (float z = -GameConfig.Half; z <= GameConfig.Half; z += 8f)
            {
                for (float x = -GameConfig.Half; x <= GameConfig.Half; x += 8f)
                {
                    float h = IslandTerrain.HeightAt(x, z);
                    if (h < min) min = h;
                    if (h > max) max = h;
                }
            }

            // 台地：城中心附近必须接近登记高度（房子要落在平地上）
            float centerH = IslandTerrain.HeightAt(0f, 0f);
            float north = IslandTerrain.HeightAt(-168f, -140f);
            float east = IslandTerrain.HeightAt(186f, -46f);
            float south = IslandTerrain.HeightAt(24f, 176f);

            // 海岸线：陆地边缘外必须沉到水面以下
            float shore = IslandTerrain.HeightAt(GameConfig.BeachR + 10f, 0f);
            float inland = IslandTerrain.HeightAt(0f, 180f);

            Debug.Log($"[check] 高度范围 {min:F2} ~ {max:F2}");
            Debug.Log($"[check] 台地 起始={centerH:F2} 北岭={north:F2} 东港={east:F2} 南谷={south:F2}");
            Debug.Log($"[check] 内陆 {inland:F2} / 外海 {shore:F2}");
            Debug.Log($"[check] 出生点地面 {IslandTerrain.HeightAt(GameConfig.Spawn.x, GameConfig.Spawn.z):F2}");

            bool ok = Mathf.Abs(centerH) < 0.2f && Mathf.Abs(north - 0.35f) < 0.2f
                      && Mathf.Abs(east - 0.25f) < 0.2f && Mathf.Abs(south - 0.5f) < 0.2f
                      && shore < GameConfig.SeaLevel && inland > 0.3f;
            Debug.Log(ok ? "[check] PASS" : "[check] FAIL");
        }
    }
}
#endif
