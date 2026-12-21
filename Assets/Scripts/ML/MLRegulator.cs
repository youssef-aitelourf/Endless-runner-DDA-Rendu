using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// A- level regulator (game mode A): closed loop driven by the ONNX failure model.
    ///
    /// Every <see cref="interval"/> seconds the model predicts, for the CURRENT player state (recent
    /// failures, streak, reaction, ...), the probability of failing a typical hazard at each candidate
    /// difficulty level. The level whose predicted risk is closest to <see cref="targetFailure"/>
    /// becomes the new target ("flow": challenging but not frustrating). The target moves by at most
    /// <see cref="maxStep"/> per evaluation and the DifficultyManager then follows it at a bounded
    /// rate, so transitions are never abrupt. The loop therefore adapts to the player: it lowers the
    /// level after failures and raises it during a streak, without any hand-written threshold.
    /// </summary>
    public class MLRegulator : MonoBehaviour
    {
        [Tooltip("Desired probability of failing a hazard (the 'flow' target).")]
        public float targetFailure = 0.12f;
        [Tooltip("Seconds between two evaluations.")]
        public float interval = 1.5f;
        [Tooltip("Largest change of the target level per evaluation.")]
        public float maxStep = 0.04f;
        public float minLevel = 0.05f;
        public float maxLevel = 0.95f;

        static readonly float[] Levels = MakeLevels();

        float next;

        /// <summary>Predicted risk at the level chosen at the last evaluation (NaN before the first one).</summary>
        public float LastRisk { get; private set; } = float.NaN;
        /// <summary>Level the model considered ideal at the last evaluation.</summary>
        public float LastIdeal { get; private set; } = float.NaN;

        static float[] MakeLevels()
        {
            var l = new float[19];
            for (int i = 0; i < l.Length; i++) l[i] = 0.05f * (i + 1);
            return l;
        }

        public void OnRunStarted() { next = 0f; }

        void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.State != GameState.Playing || gm.Difficulty.mode != DifficultyMode.MLBased) return;
            if (gm.ML == null || !gm.ML.FailureReady || Time.time < next) return;
            next = Time.time + interval;
            Evaluate(gm);
        }

        void Evaluate(GameManager gm)
        {
            var d = gm.Difficulty;
            var risk = gm.ML.PredictFailureAtLevels(d, Levels, gm.Telemetry.Stats, gm.RunTime);

            // A harder level must never look safer: enforce a non-decreasing risk curve.
            for (int i = 1; i < risk.Length; i++) risk[i] = Mathf.Max(risk[i], risk[i - 1]);

            int best = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < risk.Length; i++)
            {
                float dist = Mathf.Abs(risk[i] - targetFailure);
                if (dist < bestDist) { bestDist = dist; best = i; }
            }

            LastIdeal = Levels[best];
            LastRisk = risk[best];
            float current = d.TargetLevel;
            float step = Mathf.Clamp(LastIdeal - current, -maxStep, maxStep);
            d.SetTarget(Mathf.Clamp(current + step, minLevel, maxLevel), "ml");
            gm.Telemetry.LogEvent("ml_regulator", "ideal=" + LastIdeal.ToString("0.00") + " risk=" +
                                  LastRisk.ToString("0.000") + " target=" + d.TargetLevel.ToString("0.00"));
        }
    }
}
