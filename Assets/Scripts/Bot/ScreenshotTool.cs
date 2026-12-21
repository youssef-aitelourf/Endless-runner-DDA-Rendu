using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Takes the screenshots used in the report (menu, both modes, game over, experiment screens). Active only
    /// when RUNNER_SCREENSHOT_DIR is set, together with a simulated player that plays (RUNNER_BOT, config SHOT).
    /// Run in a standalone player: see Tools/take_screenshots.sh.
    /// </summary>
    public class ScreenshotTool : MonoBehaviour
    {
        string dir;
        GameManager gm;

        IEnumerator Start()
        {
            dir = Environment.GetEnvironmentVariable("RUNNER_SCREENSHOT_DIR");
            Directory.CreateDirectory(dir);
            gm = GameManager.Instance;
            yield return new WaitForSeconds(1.0f);

            yield return Shot("01_menu");

            // Mode A: a moment with obstacles on screen, then the game over screen.
            gm.SelectMode(GameMode.AutoDDA);
            yield return WaitFor(() => gm.State == GameState.Playing && gm.RunTime > 14f && Hazards() >= 2, 90f);
            yield return Shot("02_mode_a_jeu");
            yield return WaitFor(() => gm.State == GameState.GameOver, 240f);
            yield return Shot("03_game_over");

            // Mode B: an item on screen.
            gm.SelectMode(GameMode.Items);
            yield return WaitFor(() => gm.State == GameState.Playing && ItemOnScreen(), 400f);
            yield return Shot("04_mode_b_items");

            // Experiment screens.
            gm.Experiment.PreviewStage(ExpStage.Registration);
            yield return new WaitForSeconds(0.3f);
            yield return Shot("05_experience_inscription");
            gm.Experiment.PreviewStage(ExpStage.Questionnaire);
            yield return new WaitForSeconds(0.3f);
            yield return Shot("06_experience_questionnaire");

            Debug.Log("[Shots] done");
            Application.Quit();
        }

        int Hazards()
        {
            int n = 0;
            var cam = gm.Cam;
            foreach (var h in gm.Telemetry.Pending)
                if (h.outcome == HazardOutcome.Pending && h.startX > gm.Player.X + 2f && h.startX < cam.RightEdge - 2f) n++;
            return n;
        }

        bool ItemOnScreen()
        {
            foreach (var it in Item.All)
                if (it != null && it.transform.position.x > gm.Player.X + 3f && it.transform.position.x < gm.Cam.RightEdge - 3f) return true;
            return false;
        }

        IEnumerator WaitFor(Func<bool> cond, float timeout)
        {
            float t = 0f;
            while (!cond() && t < timeout) { t += Time.deltaTime; yield return null; }
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            yield return null;
            yield return null;
        }
    }
}
