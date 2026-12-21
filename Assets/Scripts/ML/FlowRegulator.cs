using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// A+ regulator (game mode A): a formal skill/challenge ("Flow") model learned online.
    ///
    /// Model. The chance of failing a hazard is P = sigmoid(g(level) + theta): g(level) is the logit of the
    /// failure risk of a typical hazard at that level for an average player (the population challenge
    /// curve, read once from the ONNX failure model) and theta is this player's own offset in logit units
    /// (theta &gt; 0: weaker than average, theta &lt; 0: stronger).
    ///
    /// Learning. After every hazard the player's theta is updated with a Bayesian (Laplace / extended
    /// Kalman) step: the more surprising the outcome, the larger the correction, the more certain the
    /// estimate, the smaller. A small random-walk variance lets theta drift (tiredness, progress).
    /// Control. Every <see cref="interval"/> seconds the level whose risk sigmoid(g + theta) is closest
    /// to <see cref="targetFailure"/> becomes the target (the "flow channel": challenge matched to skill);
    /// the target moves by at most <see cref="maxStep"/> per evaluation and the DifficultyManager then
    /// follows it at a bounded rate.
    ///
    /// Unlike the ML regulator (which re-predicts from short-term history), this keeps a persistent,
    /// per-player skill estimate and corrects it from the observed failures: a feedback loop.
    /// </summary>
    public class FlowRegulator : MonoBehaviour
    {
        [Tooltip("Desired probability of failing a hazard (the 'flow' target).")]
        public float targetFailure = 0.12f;
        public float interval = 1.5f;
        public float maxStep = 0.04f;
        [Tooltip("Prior variance of the player offset theta (logit units^2).")]
        public float priorVariance = 1.0f;
        [Tooltip("Variance added to theta per hazard: lets the skill estimate drift.")]
        public float driftVariance = 0.01f;
        public float minLevel = 0.05f;
        public float maxLevel = 0.95f;

        static readonly float[] Levels = MakeLevels();

        float[] baseLogit;       // g(level) at Levels[i]
        float theta;             // posterior mean of the player offset
        float variance;          // posterior variance
        float next;
        bool subscribed;

        public float Theta => theta;
        public float Uncertainty => Mathf.Sqrt(variance);
        public float LastIdeal { get; private set; } = float.NaN;

        static float[] MakeLevels()
        {
            var l = new float[19];
            for (int i = 0; i < l.Length; i++) l[i] = 0.05f * (i + 1);
            return l;
        }

        void Awake()
        {
            ResetSkill();
            // Sensitivity analyses: RUNNER_TARGET_FAILURE overrides the target failure probability.
            string env = System.Environment.GetEnvironmentVariable("RUNNER_TARGET_FAILURE");
            if (!string.IsNullOrEmpty(env) && float.TryParse(env, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float t))
                targetFailure = Mathf.Clamp(t, 0.02f, 0.5f);
        }

        /// <summary>Forget the player (new session).</summary>
        public void ResetSkill()
        {
            theta = 0f;
            variance = priorVariance;
            LastIdeal = float.NaN;
        }

        public void OnRunStarted() { next = 0f; }

        void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null) return;
            if (!subscribed && gm.Telemetry != null) { gm.Telemetry.HazardResolved += OnHazard; subscribed = true; }
            if (gm.State != GameState.Playing || gm.Difficulty.mode != DifficultyMode.FlowBased) return;
            if (gm.ML == null || !gm.ML.FailureReady || Time.time < next) return;
            EnsureCurve(gm);
            next = Time.time + interval;
            Evaluate(gm);
        }

        void EnsureCurve(GameManager gm)
        {
            if (baseLogit != null) return;
            // Population challenge curve: a fresh player (no history), typical hazard mix, mid-run.
            var risk = gm.ML.PredictFailureAtLevels(gm.Difficulty, Levels, new PlayerStats(), 20f);
            baseLogit = new float[Levels.Length];
            float prev = 0.01f;
            for (int i = 0; i < Levels.Length; i++)
            {
                prev = Mathf.Clamp(Mathf.Max(risk[i], prev), 0.01f, 0.99f);   // a harder level is never safer
                baseLogit[i] = Logit(prev);
            }
        }

        void OnHazard(Hazard h)
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.Difficulty.mode != DifficultyMode.FlowBased) return;
            EnsureCurve(gm);
            if (baseLogit == null) return;

            float p = Sigmoid(CurveAt(h.spawnLevel) + theta);
            float y = h.outcome == HazardOutcome.Failed ? 1f : 0f;
            variance += driftVariance;                       // predict: skill may have moved
            float info = Mathf.Max(p * (1f - p), 1e-4f);      // Fisher information of one Bernoulli outcome
            variance = 1f / (1f / variance + info);          // update (Laplace approximation)
            theta += variance * (y - p);
        }

        void Evaluate(GameManager gm)
        {
            int best = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < Levels.Length; i++)
            {
                float d = Mathf.Abs(Sigmoid(baseLogit[i] + theta) - targetFailure);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            LastIdeal = Levels[best];
            var diff = gm.Difficulty;
            float current = diff.TargetLevel;
            float step = Mathf.Clamp(LastIdeal - current, -maxStep, maxStep);
            diff.SetTarget(Mathf.Clamp(current + step, minLevel, maxLevel), "flow");
            gm.Telemetry.LogEvent("flow", "theta=" + theta.ToString("0.00") + " sd=" + Uncertainty.ToString("0.00") +
                                  " ideal=" + LastIdeal.ToString("0.00") + " target=" + diff.TargetLevel.ToString("0.00"));
        }

        float CurveAt(float level)
        {
            float t = Mathf.Clamp((level - Levels[0]) / (Levels[Levels.Length - 1] - Levels[0]), 0f, 1f) * (Levels.Length - 1);
            int i = Mathf.Min(Levels.Length - 2, (int)t);
            return Mathf.Lerp(baseLogit[i], baseLogit[i + 1], t - i);
        }

        static float Logit(float p) => Mathf.Log(p / (1f - p));
        static float Sigmoid(float x) => 1f / (1f + Mathf.Exp(-x));
    }
}
