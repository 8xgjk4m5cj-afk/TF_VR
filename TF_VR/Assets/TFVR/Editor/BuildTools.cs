// Build menu: Windows PC VR (SteamVR / Steam Link), Meta Quest (native APK), macOS (desktop testing).
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TFVR.EditorTools
{
    public static class BuildTools
    {
        private static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        private static string RepoRoot => Path.GetFullPath(Path.Combine(ProjectRoot, ".."));

        [MenuItem("TF_VR/Build/Windows PC VR (SteamVR, Steam Link)", priority = 20)]
        public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, "Builds/Windows/TF_VR.exe",
            "Windows Build Support (Mono)");

        [MenuItem("TF_VR/Build/Meta Quest (Android APK)", priority = 21)]
        public static void BuildQuest() => Build(BuildTarget.Android, BuildTargetGroup.Android, "Builds/Quest/TF_VR.apk", "Android Build Support");

        [MenuItem("TF_VR/Build/macOS (desktop test build)", priority = 22)]
        public static void BuildMac() => Build(BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "Builds/Mac/TF_VR.app", "Mac Build Support");

        private static void Build(BuildTarget target, BuildTargetGroup group, string output, string moduleName)
        {
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
            {
                var msg = $"The '{moduleName}' module isn't installed for this Unity version.\n\nOpen Unity Hub > Installs > 6000.4 > Add modules, tick '{moduleName}', then try again.";
                if (Application.isBatchMode) throw new Exception(msg);
                EditorUtility.DisplayDialog("TF_VR build", msg, "OK");
                return;
            }
            ProjectSetup.CreateBootScene();
            var path = Path.Combine(ProjectRoot, output);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ProjectSetup.BootScenePath },
                locationPathName = path,
                target = target,
                targetGroup = group,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            var ok = summary.result == BuildResult.Succeeded;
            var text = ok ? $"Built {output} ({summary.totalSize / (1024 * 1024)} MB) in {summary.totalTime.TotalSeconds:0}s"
                          : $"Build failed: {summary.result} with {summary.totalErrors} error(s). See the Console.";
            Debug.Log("TF_VR: " + text);
            if (Application.isBatchMode)
            {
                if (!ok) throw new Exception(text);
                return;
            }
            if (ok) EditorUtility.RevealInFinder(path);
            EditorUtility.DisplayDialog("TF_VR build", text, "OK");
        }

        /// <summary>Batch: Unity -batchmode -quit -projectPath TF_VR -executeMethod TFVR.EditorTools.BuildTools.BatchBuildMac</summary>
        public static void BatchBuildMac() => BuildMac();
        public static void BatchBuildWindows() => BuildWindows();
        public static void BatchBuildQuest() => BuildQuest();

        [MenuItem("TF_VR/Build/Copy built-in maps to Server content", priority = 40)]
        public static void CopyMapsToServer()
        {
            var src = Path.Combine(Application.dataPath, "TFVR/Resources/Maps");
            var dst = Path.Combine(RepoRoot, "Server/content/maps");
            Directory.CreateDirectory(dst);
            var n = 0;
            foreach (var f in Directory.GetFiles(src, "*.json"))
            {
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                n++;
            }
            Debug.Log($"TF_VR: copied {n} map(s) to {dst}");
        }

        [MenuItem("TF_VR/Help/Open README", priority = 100)]
        public static void OpenReadme() => EditorUtility.OpenWithDefaultApp(Path.Combine(RepoRoot, "README.md"));

        [MenuItem("TF_VR/Help/Open docs folder", priority = 101)]
        public static void OpenDocs() => EditorUtility.RevealInFinder(Path.Combine(RepoRoot, "docs", "PLATFORMS.md"));

        [MenuItem("TF_VR/Help/Open player data folder (maps, settings)", priority = 102)]
        public static void OpenPersistent() => EditorUtility.RevealInFinder(Application.persistentDataPath);
    }
}
