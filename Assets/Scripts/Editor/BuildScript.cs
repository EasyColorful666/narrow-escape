#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

namespace NarrowEscape.EditorTools
{
    /// <summary>
    /// 打包入口。先出 Windows 包做运行时自检（不需要 WebGL 模块），
    /// WebGL 模块装好后再切目标直接复用同一套 Build 参数。
    /// </summary>
    public static class BuildScript
    {
        private const string MenuScenePath = "Assets/Scenes/MainMenu.unity";
        private const string ScenePath = "Assets/Scenes/Main.unity";
        private const string FontAssetPath = "Assets/Resources/Fonts/ui.otf";

        /// <summary>
        /// 统一的打包场景表：主菜单永远排第一（构建后的启动场景），其后是 Build Settings 里
        /// 其余勾选的场景（Main 等），最后兜底补 Main。任何构建入口都必须走这里，别再只打 Main。
        /// </summary>
        public static string[] BuildScenes()
        {
            var list = new System.Collections.Generic.List<string>();
            if (File.Exists(MenuScenePath)) list.Add(MenuScenePath);
            else Debug.LogError("[build] 缺少主菜单场景 " + MenuScenePath + "，发布包会直接进游戏！");
            foreach (var sc in EditorBuildSettings.scenes)
                if (sc != null && sc.enabled && File.Exists(sc.path) && !list.Contains(sc.path)) list.Add(sc.path);
            if (!list.Contains(ScenePath) && File.Exists(ScenePath)) list.Add(ScenePath);
            foreach (var p in list) Debug.Log("[build] scene: " + p + (p == MenuScenePath ? "  (启动场景)" : ""));
            return list.ToArray();
        }

        [MenuItem("NarrowEscape/构建 Windows（自检用）")]
        public static void BuildWindows()
        {
            string outDir = Path.GetFullPath("Builds/Windows/NarrowEscape.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(outDir));

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = BuildScenes(),
                locationPathName = outDir,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });

            var s = report.summary;
            Debug.Log($"[build] {s.result} · {s.totalSize / 1048576f:F1} MB · {s.totalTime}");
            if (s.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        /// <summary>
        /// 改完任何 UI 文案都要先重跑字体子集化（否则 WebGL 里新字变空白），
        /// 再显式设置动态字体导入参数（includeFontData=true 才会把字体打进包）。
        /// </summary>
        public static void EnsureFontSubset()
        {
            string script = Path.GetFullPath("tools/subset_font.py");
            if (File.Exists(script))
            {
                try
                {
                    var psi = new ProcessStartInfo("python", "\"" + script + "\"")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetFullPath("."),
                    };
                    using (var p = Process.Start(psi))
                    {
                        string outText = p.StandardOutput.ReadToEnd();
                        string errText = p.StandardError.ReadToEnd();
                        if (!p.WaitForExit(120000))
                        {
                            Debug.LogWarning("[font] subset_font.py 超时，跳过子集化");
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(outText)) Debug.Log("[font] " + outText.Trim());
                            if (p.ExitCode != 0)
                                Debug.LogWarning("[font] subset_font.py 退出码 " + p.ExitCode + " " + errText);
                        }
                    }
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[font] 无法运行 tools/subset_font.py（沿用现有 ui.otf）：" + e.Message);
                }
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(FontAssetPath) as TrueTypeFontImporter;
            if (importer != null)
            {
                importer.fontTextureCase = FontTextureCase.Dynamic;
                importer.includeFontData = true;
                importer.fontRenderingMode = FontRenderingMode.Smooth;
                importer.SaveAndReimport();
                Debug.Log("[font] importer 已设置 Dynamic / includeFontData=true");
            }
            else
            {
                Debug.LogError("[font] 缺少 " + FontAssetPath + " —— WebGL 中文会空白");
            }
        }

        [MenuItem("NarrowEscape/构建 WebGL")]
        public static void BuildWebGL()
        {
            // WebGL 没有系统字体：先保证子集字体在包里
            EnsureFontSubset();

            // Builda 上传硬性要求（sdk-guidance/0.29.3/md_unity_webgl.md）：
            // Builda 模板（index.html 引 builda-sdk.js）、压缩 + Decompression Fallback、WASM 内存 ≤ 1GiB
            PlayerSettings.WebGL.template = "PROJECT:Builda";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            if (PlayerSettings.WebGL.maximumMemorySize > 1024)
                PlayerSettings.WebGL.maximumMemorySize = 1024;

            string outDir = Path.GetFullPath("Builds/WebGL");
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);

            // 场景：主菜单必须是第 0 个（启动场景），Main 紧随其后。
            // 不能只打 Main，否则 WebGL 会直接跳过主菜单进游戏。
            var scenes = BuildScenes();
            if (scenes.Length == 0 || scenes[0] != MenuScenePath)
            {
                Debug.LogError("[build] 启动场景不是主菜单（scenes[0]=" + (scenes.Length > 0 ? scenes[0] : "空") + "），中止构建");
                EditorApplication.Exit(1);
                return;
            }

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None
            });

            var s = report.summary;
            Debug.Log($"[build] WebGL {s.result} · {s.totalSize / 1048576f:F1} MB · {s.totalTime}");
            if (s.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
#endif
