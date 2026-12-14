using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AuctionRemake.EditorTools
{
    /// <summary>单独生成可脱离 Unity 运行的 Steam 联机测试包，不干预正式发行构建。</summary>
    public static class SteamWindowsTestBuild
    {
        /// <summary>构建到新的目录，检查运行库并写入仅限本地测试的 AppID。</summary>
        [MenuItem("Tools/zzz-auction-remake/Steam/构建 Windows 测试包")]
        public static void Build()
        {
            var directory = Path.GetFullPath($"Build/Steam-Win64-{DateTime.Now:yyyyMMdd-HHmmss}");
            if (Directory.Exists(directory)) throw new IOException("输出目录已存在，请稍后重试。");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = Path.Combine(directory, Application.productName + ".exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Windows 测试构建失败。");
            string plugins = Path.Combine(directory, Application.productName + "_Data", "Plugins", "x86_64");
            foreach (string name in new[] { "steam_api64.dll", "SteamOverlayStartup.dll" })
                if (!File.Exists(Path.Combine(plugins, name))) throw new FileNotFoundException("测试包缺少 " + name);
            File.WriteAllText(Path.Combine(directory, "steam_appid.txt"), "480", System.Text.Encoding.ASCII);
            Debug.Log($"Steam 测试包输出到 {directory}");
        }
    }
}
