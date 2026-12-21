using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RunnerDDA.EditorTools
{
    /// <summary>
    /// First-open setup: creates Assets/Scenes/Main.unity (camera only, the game builds itself
    /// at runtime), registers it in the build settings and sets the product name.
    /// Also adds a few convenience menu items.
    /// </summary>
    [InitializeOnLoad]
    public static class SceneSetup
    {
        const string ScenePath = "Assets/Scenes/Main.unity";

        static SceneSetup() { EditorApplication.delayCall += Ensure; }

        static void Ensure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            PlayerSettings.productName = "Endless Runner DDA";
            PlayerSettings.companyName = "UQAR";

            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory("Assets/Scenes");
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var cam = new GameObject("Main Camera") { tag = "MainCamera" };
                var c = cam.AddComponent<Camera>();
                c.orthographic = true;
                c.orthographicSize = 6.5f;
                cam.AddComponent<AudioListener>();
                EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.SaveAssets();
            }

            if (!EditorBuildSettings.scenes.Any(s => s.path == ScenePath))
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            var active = EditorSceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(active.path) && !active.isDirty)
                EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem("Runner/Open Telemetry Folder")]
        static void OpenTelemetryFolder()
        {
            string dir = Path.Combine(Application.persistentDataPath, "Telemetry");
            Directory.CreateDirectory(dir);
            EditorUtility.RevealInFinder(dir);
        }

        [MenuItem("Runner/Clear Telemetry")]
        static void ClearTelemetry()
        {
            string dir = Path.Combine(Application.persistentDataPath, "Telemetry");
            if (Directory.Exists(dir) &&
                EditorUtility.DisplayDialog("Clear telemetry", "Delete all CSV files in\n" + dir + "?", "Delete", "Cancel"))
                Directory.Delete(dir, true);
        }
    }
}
