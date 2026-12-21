using System;
using System.Collections.Generic;

namespace RunnerDDA
{
    /// <summary>
    /// Rolling performance summary of the player, fed by resolved hazards and finished runs.
    /// The window spans several runs on purpose: a run always ends on a failure, so inside a
    /// single run the success rate would be trivially 100 %.
    ///
    /// The window statistics mirror the pandas features of ml/common.py (rolling over the last n
    /// hazards, NaN values skipped), because the ONNX models are fed with them in game.
    /// </summary>
    public class PlayerStats
    {
        const int MaxRecent = 30;
        const int MaxRuns = 10;
        public const float ShortRunSeconds = 20f;

        struct Rec { public bool success, smash; public float reaction, lead; }

        readonly List<Rec> recent = new List<Rec>();
        readonly List<float> runDurations = new List<float>();

        /// <summary>Consecutive hazards cleared since the last failure.</summary>
        public int StreakCleared { get; private set; }

        /// <summary>Duration of the previous run in seconds, or -1 if there is none.</summary>
        public float LastRunDuration => runDurations.Count > 0 ? runDurations[runDurations.Count - 1] : -1f;

        public void OnHazardResolved(Hazard h)
        {
            bool ok = h.outcome != HazardOutcome.Failed;
            recent.Add(new Rec { success = ok, smash = h.outcome == HazardOutcome.Smashed,
                                 reaction = h.reactionTime, lead = h.jumpLead });
            if (recent.Count > MaxRecent) recent.RemoveAt(0);
            StreakCleared = ok ? StreakCleared + 1 : 0;
        }

        /// <summary>Forget everything (new simulated player in a training episode).</summary>
        public void Reset()
        {
            recent.Clear();
            runDurations.Clear();
            StreakCleared = 0;
        }

        public void OnRunEnded(float duration)
        {
            runDurations.Add(duration);
            if (runDurations.Count > MaxRuns) runDurations.RemoveAt(0);
        }

        /// <summary>Share of the last n hazards that were cleared (NaN if none yet).</summary>
        public float SuccessRate(int n)
        {
            float f = FailRate(n);
            return float.IsNaN(f) ? float.NaN : 1f - f;
        }

        /// <summary>Share of the last n hazards that were failed (NaN if none yet).</summary>
        public float FailRate(int n)
        {
            int count = 0, bad = 0;
            for (int i = recent.Count - 1; i >= 0 && count < n; i--, count++)
                if (!recent[i].success) bad++;
            return count == 0 ? float.NaN : (float)bad / count;
        }

        /// <summary>Share of the last n hazards that were smashed by a slide (NaN if none yet).</summary>
        public float SmashRate(int n)
        {
            int count = 0, smashed = 0;
            for (int i = recent.Count - 1; i >= 0 && count < n; i--, count++)
                if (recent[i].smash) smashed++;
            return count == 0 ? float.NaN : (float)smashed / count;
        }

        /// <summary>Mean reaction time (s) over the last n hazards that have one (NaN if none).</summary>
        public float AvgReaction(int n)
        {
            int count = 0, used = 0;
            float sum = 0f;
            for (int i = recent.Count - 1; i >= 0 && count < n; i--, count++)
            {
                if (float.IsNaN(recent[i].reaction)) continue;
                sum += recent[i].reaction;
                used++;
            }
            return used == 0 ? float.NaN : sum / used;
        }

        /// <summary>Sample standard deviation of the jump lead over the last n hazards (NaN below minValid values).</summary>
        public float LeadStd(int n, int minValid)
        {
            int count = 0;
            var vals = new List<float>();
            for (int i = recent.Count - 1; i >= 0 && count < n; i--, count++)
                if (!float.IsNaN(recent[i].lead)) vals.Add(recent[i].lead);
            if (vals.Count < minValid || vals.Count < 2) return float.NaN;
            float mean = 0f;
            foreach (var v in vals) mean += v;
            mean /= vals.Count;
            float ss = 0f;
            foreach (var v in vals) ss += (v - mean) * (v - mean);
            return (float)Math.Sqrt(ss / (vals.Count - 1));
        }

        /// <summary>How many of the last n runs lasted less than <see cref="ShortRunSeconds"/>.</summary>
        public int ShortRunsInLast(int n)
        {
            int count = 0, shorts = 0;
            for (int i = runDurations.Count - 1; i >= 0 && count < n; i--, count++)
                if (runDurations[i] < ShortRunSeconds) shorts++;
            return shorts;
        }
    }
}
