using System.Collections.Generic;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// B- level regulator: deterministic rules on fixed thresholds, no machine learning.
    ///
    /// Rules (an up/down "staircase", the classic non-learning baseline)
    ///  R1  After every <see cref="streakStep"/> consecutively cleared hazards: level +bigStep.
    ///      (Optional <see cref="useReactionTime"/>: use the mean reaction time to go up faster or down.)
    ///  R2  On death: level -deathPenalty (halved after a long run).
    /// With +0.04 per 3 cleared hazards and -0.10 per death, the level settles where about 12 % of the
    /// hazards are failed, the same target as the ML regulator, which makes the comparison fair.
    /// The DifficultyManager then moves the actual level toward the target at a bounded rate.
    /// </summary>
    public class RuleBasedRegulator : MonoBehaviour
    {
        public int streakStep = 3;
        public float fastReaction = 1.1f;    // s (reaction = time between a hazard appearing and the jump)
        public float slowReaction = 1.8f;   // s
        public float bigStep = 0.04f;
        public float smallStep = 0.04f;
        public float deathPenalty = 0.10f;
        public float earlyDeathTime = 0f;    // s (0 = no extra penalty for early deaths)
        public float earlyDeathPenalty = 0.0f;
        [Tooltip("Also use the mean reaction time of the streak. Off by default: in this game the reaction time mostly reflects when a hazard appears, not the skill.")]
        public bool useReactionTime = false;
        public float longRunTime = 45f;      // s
        public float minLevel = 0.05f;
        public float maxLevel = 1f;

        int streak;
        readonly List<float> streakReactions = new List<float>();
        TelemetryLogger telemetry;
        DifficultyManager difficulty;

        void Start()
        {
            var gm = GameManager.Instance;
            telemetry = gm.Telemetry;
            difficulty = gm.Difficulty;
            telemetry.HazardResolved += OnHazardResolved;
        }

        void OnDestroy()
        {
            if (telemetry != null) telemetry.HazardResolved -= OnHazardResolved;
        }

        public void OnRunStarted()
        {
            streak = 0;
            streakReactions.Clear();
        }

        void OnHazardResolved(Hazard h)
        {
            if (difficulty.mode != DifficultyMode.RuleBased) return;

            if (h.outcome == HazardOutcome.Failed)
            {
                streak = 0;
                streakReactions.Clear();
                return;
            }

            streak++;
            if (!float.IsNaN(h.reactionTime)) streakReactions.Add(h.reactionTime);
            if (streak % streakStep != 0) return;

            float mean = -1f;
            if (streakReactions.Count > 0)
            {
                float sum = 0f;
                foreach (var r in streakReactions) sum += r;
                mean = sum / streakReactions.Count;
            }
            streakReactions.Clear();

            float delta;
            string reason;
            if (!useReactionTime) { delta = bigStep; reason = "streak"; }   // up/down staircase
            else if (mean >= 0f && mean < fastReaction) { delta = bigStep; reason = "streak_fast"; }
            else if (mean > slowReaction) { delta = -smallStep; reason = "streak_slow"; }
            else { delta = smallStep; reason = "streak_ok"; }
            Apply(delta, reason);
        }

        /// <summary>Called by the GameManager when the run ends.</summary>
        public void OnRunEnded(float runTime)
        {
            if (difficulty.mode != DifficultyMode.RuleBased) return;
            float penalty = deathPenalty;
            if (runTime > longRunTime) penalty *= 0.5f;
            if (runTime < earlyDeathTime) penalty += earlyDeathPenalty;
            Apply(-penalty, runTime < earlyDeathTime ? "death_early" : "death");
        }

        void Apply(float delta, string reason)
        {
            difficulty.SetTarget(Mathf.Clamp(difficulty.TargetLevel + delta, minLevel, maxLevel), reason);
        }
    }
}
