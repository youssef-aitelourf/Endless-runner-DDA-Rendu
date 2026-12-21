using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Records a demo clip as a PNG sequence (fixed 30 fps game clock, so the clip is smooth whatever the
    /// machine speed). Active only when RUNNER_RECORD_DIR is set, together with a simulated player (RUNNER_BOT,
    /// config SHOT). RUNNER_RECORD_SCENE picks the clip: modeA_flow, modeA_fixed, modeB_items, experiment.
    /// Run in a standalone player: see Tools/record_demos.sh (which turns the frames into an mp4).
    /// </summary>
    public class DemoRecorder : MonoBehaviour
    {
        const int Fps = 30;
        string dir;
        GameManager gm;
        int frame;
        bool recording;

        IEnumerator Start()
        {
            dir = Environment.GetEnvironmentVariable("RUNNER_RECORD_DIR");
            Directory.CreateDirectory(dir);
            string scene = Environment.GetEnvironmentVariable("RUNNER_RECORD_SCENE") ?? "modeA_flow";
            float.TryParse(Environment.GetEnvironmentVariable("RUNNER_RECORD_SECONDS") ?? "60",
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float seconds);
            Time.captureFramerate = Fps;
            gm = GameManager.Instance;
            yield return null;

            recording = true;
            yield return Hold(2.5f);   // menu
            switch (scene)
            {
                case "modeA_fixed":
                    gm.SelectMode(GameMode.AutoDDA);
                    gm.Difficulty.SetRegulator(DifficultyMode.Fixed);
                    gm.Difficulty.ForceLevel(0.5f);
                    yield return Hold(seconds);
                    break;
                case "modeB_items":
                    gm.SelectMode(GameMode.Items);
                    gm.Items.exploreRate = 0f;
                    gm.Items.policyMode = ItemPolicyMode.Online;
                    yield return Hold(seconds);
                    break;
                case "experiment":
                    foreach (var st in new[] { ExpStage.Registration, ExpStage.PracticeIntro, ExpStage.BlockIntro,
                                               ExpStage.Questionnaire, ExpStage.Preference, ExpStage.Outro })
                    {
                        gm.Experiment.PreviewStage(st);
                        yield return Hold(4f);
                    }
                    break;
                default:
                    gm.SelectMode(GameMode.AutoDDA);
                    gm.Difficulty.SetRegulator(DifficultyMode.FlowBased);
                    yield return Hold(seconds);
                    break;
            }
            recording = false;
            yield return null;
            Debug.Log("[Record] done: " + frame + " frames");
            Application.Quit();
        }

        IEnumerator Hold(float seconds)
        {
            float t = 0f;
            while (t < seconds) { t += Time.deltaTime; yield return null; }
        }

        void LateUpdate()
        {
            if (!recording) return;
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "f" + frame.ToString("00000") + ".png"));
            frame++;
        }
    }
}
