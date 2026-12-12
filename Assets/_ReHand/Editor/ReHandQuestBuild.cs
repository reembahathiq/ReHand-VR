using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ReHand.EditorTools
{
    /// <summary>
    /// Menu ReHand > Quest: test builds for the Meta Quest (3 / 3S) over USB.
    ///   1. Switch to Android (Quest)      – once; Unity re-imports the project (several minutes the first time).
    ///   2. Build And Run - Full Game      – our scenes in Build Profiles order (living room first).
    ///   2. Build And Run - Bedroom Only   – just 03_Bedroom (Reem's bedroom, the one in the game).
    ///   2. Build And Run - bedroom_v2 (Seham) Only – Seham's bedroom, kept outside the game.
    /// The headset must be connected with USB, in Developer Mode, with "Allow USB debugging" accepted.
    /// The APK goes to Builds/ (ignored by Unity Version Control). A short result is written to
    /// Builds/last_build_status.txt.
    /// </summary>
    public static class ReHandQuestBuild
    {
        const string BuildFolder = "Builds";
        const string ApkPath = BuildFolder + "/ReHandVR_Quest.apk";
        const string StatusFile = BuildFolder + "/last_build_status.txt";
        const string BedroomScene = "Assets/_ReHand/Scenes/03_Bedroom.unity";

        [MenuItem("ReHand/Quest/1. Switch to Android (Quest)", priority = 50)]
        public static void SwitchToAndroid()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                Status("ANDROID MODULE MISSING: Unity Hub > Installs > 6000.6.6f1 > Add modules > Android Build Support (+ OpenJDK, Android SDK & NDK).");
                EditorUtility.DisplayDialog("ReHand – Quest",
                    "Android Build Support is not installed for this Unity version.\n\n" +
                    "Unity Hub > Installs > 6000.6.6f1 > ⚙ > Add modules > Android Build Support (with OpenJDK and Android SDK & NDK Tools).",
                    "OK");
                return;
            }
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
            {
                Status("Already on Android.");
                return;
            }
            Status("Switching to Android…");
            bool ok = EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            Status(ok ? "Switched to Android." : "Switch to Android FAILED (see Console).");
        }

        /// <summary>Game order in Build Profiles: the five ReHand rooms (sandboxes / extra bedrooms are left out).</summary>
        static readonly string[] k_GameScenes =
        {
            "Assets/_ReHand/Scenes/00_LivingRoom.unity",
            "Assets/_ReHand/Scenes/01_Kitchen.unity",
            "Assets/_ReHand/Scenes/02_Garden.unity",
            "Assets/_ReHand/Scenes/03_Bedroom.unity",
            "Assets/_ReHand/Scenes/04_Results.unity",
        };

        [MenuItem("ReHand/Quest/0. Fix Game Scene List", priority = 49)]
        public static void FixSceneList()
        {
            var list = k_GameScenes.Where(File.Exists).Select(p => new EditorBuildSettingsScene(p, true)).ToList();
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
            Status("Scene list: " + string.Join(", ", list.Select(s => Path.GetFileNameWithoutExtension(s.path))));
        }

        [MenuItem("ReHand/Quest/2. Build And Run - Full Game", priority = 51)]
        public static void BuildFullGame()
        {
            var scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled && s.path.StartsWith("Assets/_ReHand/Scenes/"))
                .Select(s => s.path)
                .ToArray();
            BuildAndRun(scenes, "full game");
        }

        [MenuItem("ReHand/Quest/2. Build And Run - Bedroom Only", priority = 52)]
        public static void BuildBedroomOnly()
        {
            BuildAndRun(new[] { BedroomScene }, "bedroom only");
        }

        [MenuItem("ReHand/Quest/2. Build And Run - bedroom_v2 (Seham) Only", priority = 53)]
        public static void BuildBedroom2Only()
        {
            BuildAndRun(new[] { "Assets/_ReHand/Scenes/bedroom_v2.unity" }, "bedroom_v2 only");
        }

        static void BuildAndRun(string[] scenes, string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Status("Stop Play Mode first.");
                return;
            }
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                Status("Not on Android yet: run ReHand > Quest > 1. Switch to Android first.");
                EditorUtility.DisplayDialog("ReHand – Quest", "Run ReHand > Quest > 1. Switch to Android (Quest) first.", "OK");
                return;
            }
            if (scenes == null || scenes.Length == 0)
            {
                Status("No scenes to build.");
                return;
            }

            Directory.CreateDirectory(BuildFolder);
            Status($"Building {label}: {string.Join(", ", scenes.Select(Path.GetFileNameWithoutExtension))} …");

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.AutoRunPlayer // install and start on the connected headset
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;

            var sb = new StringBuilder();
            sb.AppendLine($"Result: {summary.result} ({label})");
            sb.AppendLine($"Scenes: {string.Join(", ", scenes.Select(Path.GetFileNameWithoutExtension))}");
            sb.AppendLine($"Time: {summary.totalTime.TotalMinutes:0.0} min, errors: {summary.totalErrors}, warnings: {summary.totalWarnings}");
            if (summary.result == BuildResult.Succeeded)
                sb.AppendLine($"APK: {ApkPath} ({summary.totalSize / (1024f * 1024f):0.0} MB) – installed and started on the headset if one was connected.");

            foreach (var step in report.steps)
                foreach (var m in step.messages)
                    if (m.type == LogType.Error || m.type == LogType.Exception)
                        sb.AppendLine($"ERROR [{step.name}]: {m.content}");

            Status(sb.ToString());
        }

        static void Status(string message)
        {
            Directory.CreateDirectory(BuildFolder);
            File.WriteAllText(StatusFile, System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + message);
            Debug.Log("[ReHand Quest] " + message);
        }
    }
}
