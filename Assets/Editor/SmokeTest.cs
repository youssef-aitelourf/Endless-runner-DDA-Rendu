using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RunnerDDA.EditorTools
{
    /// <summary>
    /// Headless smoke test: plays both game modes for a few seconds (time-scaled), forces an item
    /// pick-up, checks the ONNX integration (models loaded, parity with Python, latency) and fails
    /// if anything logs an error or exception. Run with Tools/smoke_test.sh.
    ///
    /// The editor may recompile scripts shortly after start (license resolution changes the define
    /// symbols), which reloads the domain. The test therefore keeps its state in SessionState,
    /// re-arms itself after a reload and only enters play mode once the editor has been quiet.
    /// </summary>
    [InitializeOnLoad]
    public static class SmokeTest
    {
        const double ModeSeconds = 25.0;    // real seconds per mode (time scale applied on top)
        const double QuietSeconds = 12.0;   // no reload / compile for this long before entering play mode
        const double MinStartup = 25.0;     // never enter play mode earlier than this after launch
        const double GiveUp = 200.0;

        const string KActive = "smoke.active", KPhase = "smoke.phase", KModeStart = "smoke.modeStart",
                     KItem = "smoke.item", KProblems = "smoke.problems", KPrevEnabled = "smoke.prevEnabled",
                     KPrevOptions = "smoke.prevOptions";

        static double loadedAt;

        static SmokeTest()
        {
            loadedAt = EditorApplication.timeSinceStartup;
            if (!SessionState.GetBool(KActive, false)) return;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += Tick;
        }

        /// <summary>-executeMethod entry point.</summary>
        public static void Run()
        {
            SessionState.SetBool(KActive, true);
            SessionState.SetInt(KPhase, -1);          // -1 waiting for a quiet editor, 0 menu, 1 mode A, 2 mode B
            SessionState.SetBool(KItem, false);
            SessionState.SetString(KProblems, "");
            SessionState.SetBool(KPrevEnabled, EditorSettings.enterPlayModeOptionsEnabled);
            SessionState.SetInt(KPrevOptions, (int)EditorSettings.enterPlayModeOptions);
            PlayerPrefs.SetString("participant_id", "smoketest");
            Application.logMessageReceived -= OnLog;
            EditorApplication.update -= Tick;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += Tick;
        }

        static void AddProblem(string text)
        {
            SessionState.SetString(KProblems, SessionState.GetString(KProblems, "") + text + "\n@@\n");
        }

        static void OnLog(string condition, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                AddProblem(type + ": " + condition + "\n" + stack);
        }

        static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            int phase = SessionState.GetInt(KPhase, -1);

            if (phase == -1)
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) { loadedAt = now; return; }
                if (now < MinStartup || now - loadedAt < QuietSeconds) return;

                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload |
                                                      EnterPlayModeOptions.DisableSceneReload;
                EditorSceneManager.OpenScene("Assets/Scenes/Main.unity");
                SessionState.SetInt(KPhase, 0);
                EditorApplication.EnterPlaymode();
                return;
            }

            if (!EditorApplication.isPlaying)
            {
                if (now > GiveUp) Finish("never entered play mode");
                return;
            }

            var gm = GameManager.Instance;
            if (gm == null)
            {
                if (now > GiveUp) Finish("no GameManager (domain reloaded during play?)");
                return;
            }
            Time.timeScale = 3f;
            double modeStart = SessionState.GetFloat(KModeStart, 0f);

            if (phase == 0 && gm.State == GameState.Menu)
            {
                gm.SelectMode(GameMode.AutoDDA);
                SessionState.SetFloat(KModeStart, (float)now);
                SessionState.SetInt(KPhase, 1);
            }
            else if (phase == 1 && now - modeStart > ModeSeconds)
            {
                gm.SelectMode(GameMode.Items);
                SessionState.SetFloat(KModeStart, (float)now);
                SessionState.SetInt(KPhase, 2);
            }
            else if (phase == 2)
            {
                if (!SessionState.GetBool(KItem, false) && now - modeStart > 4.0 && gm.State == GameState.Playing)
                {
                    SessionState.SetBool(KItem, true);
                    var offer = new ItemOffer
                    {
                        id = 9999, kind = ItemKind.Plus, intensity = 0.1f, policy = "smoke",
                        x = gm.Player.X + 10f, offerTime = gm.RunTime, levelAtOffer = gm.Difficulty.TargetLevel
                    };
                    gm.Telemetry.RegisterItem(offer);
                    gm.OnItemCollected(offer);
                }
                if (gm.State == GameState.GameOver) gm.SelectMode(GameMode.Items);
                if (now - modeStart > ModeSeconds) Finish(null);
            }
        }

        static void Finish(string error)
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            SessionState.SetBool(KActive, false);

            var gm = GameManager.Instance;
            if (gm != null) gm.Telemetry.Flush();
            PlayerPrefs.DeleteKey("participant_id");
            if (error != null) AddProblem(error);

            // ONNX integration checks: models loaded, C# output equals the Python reference, inference is cheap.
            try
            {
                if (gm != null && gm.ML != null)
                {
                    var ml = gm.ML;
                    if (!ml.FailureReady || !ml.ItemsReady) AddProblem("ONNX models not loaded");
                    else
                    {
                        float parity = ml.ParityMaxError();
                        Debug.Log("[SmokeTest] ml: parity max error " + parity.ToString("0.0e+0") + ", calls " + ml.TotalCalls +
                                  ", avg " + ml.AverageMs.ToString("0.000") + " ms, max " + ml.MaxMs.ToString("0.000") + " ms");
                        if (parity > 1e-4f) AddProblem("ONNX parity error " + parity);
                        if (ml.TotalCalls == 0) AddProblem("no ONNX inference happened");
                        if (ml.AverageMs > 2.0) AddProblem("ONNX inference too slow: " + ml.AverageMs + " ms");
                    }
                }
            }
            catch (Exception e) { AddProblem("ML check threw: " + e); }

            try
            {
                EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(KPrevOptions, 0);
                EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(KPrevEnabled, false);
                AssetDatabase.SaveAssets();
            }
            catch (Exception) { /* settings are restored best effort */ }

            string all = SessionState.GetString(KProblems, "");
            var list = all.Split(new[] { "\n@@\n" }, StringSplitOptions.RemoveEmptyEntries);
            Debug.Log("[SmokeTest] problems: " + list.Length);
            foreach (var p in list) Debug.Log("[SmokeTest] " + p);
            EditorApplication.Exit(list.Length == 0 ? 0 : 1);
        }
    }
}
