using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace RunnerDDA.EditorTools
{
    /// <summary>Batch builds: the playable game and the headless build used to train the ML-Agents agent.</summary>
    public static class BuildTools
    {
        /// <summary>Standalone macOS build into the folder given by the BUILD_PATH environment variable.</summary>
        public static void BuildStandalone()
        {
            string path = Environment.GetEnvironmentVariable("BUILD_PATH");
            if (string.IsNullOrEmpty(path)) path = "Build/EndlessRunnerDDA.app";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));

            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.runInBackground = true;   // training and bots must keep running unfocused
            PlayerSettings.productName = "Endless Runner DDA";

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Main.unity" },
                locationPathName = path,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None
            });
            Debug.Log("[Build] " + report.summary.result + " -> " + path + " (" + report.summary.totalSize / (1024 * 1024) + " MB)");
            EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }
    }
}
