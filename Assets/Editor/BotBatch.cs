using UnityEditor;
using UnityEditor.SceneManagement;

namespace RunnerDDA.EditorTools
{
    /// <summary>
    /// Batch entry point: opens the main scene and enters play mode so a BotPlayer (enabled with
    /// the RUNNER_BOT environment variable) can play. The bot exits the editor when its budget
    /// is spent. Use Tools/generate_bot_data.sh.
    /// </summary>
    public static class BotBatch
    {
        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Main.unity");
            EditorApplication.EnterPlaymode();
        }
    }
}
