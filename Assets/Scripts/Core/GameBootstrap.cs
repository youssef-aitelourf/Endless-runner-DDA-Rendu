using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Builds the whole game from code when any scene starts, so the scene itself can be
    /// empty (only a camera). Nothing happens if a GameManager already exists in the scene.
    /// </summary>
    public static class GameBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
#if !ENABLE_LEGACY_INPUT_MANAGER
            Debug.LogError("Set Project Settings > Player > Active Input Handling to 'Input Manager (Old)' or 'Both'.");
#endif
            if (Object.FindFirstObjectByType<GameManager>() != null) return;

            // Camera
            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
            }
            cam.orthographic = true;
            cam.orthographicSize = 6.5f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.47f, 0.75f, 0.95f);
            var follow = cam.GetComponent<CameraFollow>();
            if (follow == null) follow = cam.gameObject.AddComponent<CameraFollow>();

            // Player
            var playerGo = new GameObject("Player");
            playerGo.AddComponent<SpriteRenderer>();
            playerGo.AddComponent<Rigidbody2D>();
            playerGo.AddComponent<BoxCollider2D>();
            var player = playerGo.AddComponent<PlayerController>();
            follow.target = playerGo.transform;

            // Systems
            var root = new GameObject("Game");
            var gm = root.AddComponent<GameManager>();
            gm.Difficulty = root.AddComponent<DifficultyManager>();
            gm.Telemetry = root.AddComponent<TelemetryLogger>();
            gm.Regulator = root.AddComponent<RuleBasedRegulator>();
            gm.MLRegulator = root.AddComponent<MLRegulator>();
            gm.FlowRegulator = root.AddComponent<FlowRegulator>();
            gm.AgentRegulator = root.AddComponent<AgentRegulator>();
            gm.ItemAgent = root.AddComponent<ItemAgentRegulator>();
            gm.Experiment = root.AddComponent<ExperimentManager>();
            gm.ML = root.AddComponent<MLService>();
            gm.Items = root.AddComponent<ItemDirector>();
            gm.Level = new GameObject("Level").AddComponent<LevelGenerator>();
            root.AddComponent<Background>();
            gm.Player = player;
            gm.Cam = follow;

            // Simulated player for batch data generation: RUNNER_BOT=novice|intermediate|expert
            if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("RUNNER_BOT")))
                root.AddComponent<BotPlayer>();
            if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("RUNNER_SCREENSHOT_DIR")))
                root.AddComponent<ScreenshotTool>();
            if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("RUNNER_RECORD_DIR")))
                root.AddComponent<DemoRecorder>();
        }
    }
}
