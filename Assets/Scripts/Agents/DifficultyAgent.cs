using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Unity ML-Agents agent that regulates the difficulty (game mode A, "agent" regulator), trained with PPO.
    ///
    /// Observation (7): target level, fast and slow moving averages of the failure rate, current streak,
    /// time in the run, last run duration, recent failure rate over 16 hazards.
    /// Action (discrete, 3 options): lower / keep / raise the target level by <see cref="step"/>.
    /// Reward (every decision): 1 - 8 |recent failure rate - target failure| clipped to [-1, 1], i.e. keep the
    /// player failing about <see cref="targetFailure"/> of the hazards ("flow"). A small cost penalises changes.
    ///
    /// Training: the agent plays against the simulated players (episodes of <see cref="episodeSeconds"/>, a
    /// random skill profile each episode, so the agent must infer the skill from the outcomes).
    /// Inference: the trained ONNX model drives the level in game.
    /// </summary>
    public class DifficultyAgent : Agent
    {
        public const int ObservationSize = 7;

        public float targetFailure = 0.12f;
        public float interval = 1.5f;       // game seconds between decisions
        public float step = 0.04f;
        public float episodeSeconds = 600f; // training only (0 = never ends)

        float nextDecision, episodeTime, emaFast, emaSlow;
        bool subscribed;

        void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null) return;
            if (!subscribed && gm.Telemetry != null) { gm.Telemetry.HazardResolved += OnHazard; subscribed = true; }
            if (gm.State != GameState.Playing || gm.Difficulty.mode != DifficultyMode.AgentBased) return;

            episodeTime += Time.deltaTime;
            if (Time.time < nextDecision) return;
            nextDecision = Time.time + interval;

            // Reward for the situation produced by the previous decision, then ask for the next one.
            float rate = gm.Telemetry.Stats.FailRate(16);
            if (!float.IsNaN(rate)) AddReward(Mathf.Clamp(1f - 8f * Mathf.Abs(rate - targetFailure), -1f, 1f));
            if (episodeSeconds > 0f && episodeTime >= episodeSeconds) { EndEpisode(); return; }
            RequestDecision();
        }

        void OnHazard(Hazard h)
        {
            float y = h.outcome == HazardOutcome.Failed ? 1f : 0f;
            emaFast += 0.15f * (y - emaFast);
            emaSlow += 0.04f * (y - emaSlow);
        }

        public override void OnEpisodeBegin()
        {
            episodeTime = 0f;
            nextDecision = 0f;
            emaFast = emaSlow = targetFailure;
            var gm = GameManager.Instance;
            if (gm != null && episodeSeconds > 0f) gm.BeginTrainingEpisode();   // new simulated player, level reset
        }

        public override void CollectObservations(VectorSensor sensor)
        {
            var gm = GameManager.Instance;
            if (gm == null) { for (int i = 0; i < ObservationSize; i++) sensor.AddObservation(0f); return; }
            var s = gm.Telemetry.Stats;
            float rate16 = s.FailRate(16);
            float last = s.LastRunDuration;
            sensor.AddObservation(gm.Difficulty.TargetLevel);
            sensor.AddObservation(emaFast);
            sensor.AddObservation(emaSlow);
            sensor.AddObservation(Mathf.Min(s.StreakCleared, 20) / 20f);
            sensor.AddObservation(Mathf.Min(gm.RunTime, 60f) / 60f);
            sensor.AddObservation(last < 0f ? 0f : Mathf.Min(last, 60f) / 60f);
            sensor.AddObservation(float.IsNaN(rate16) ? targetFailure : rate16);
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.Difficulty.mode != DifficultyMode.AgentBased) return;
            int a = actions.DiscreteActions[0];            // 0 lower, 1 keep, 2 raise
            if (a == 1) return;
            var d = gm.Difficulty;
            d.SetTarget(Mathf.Clamp(d.TargetLevel + (a == 2 ? step : -step), 0.05f, 0.95f), "agent");
            AddReward(-0.01f);                              // small cost for changing the level
        }

        public override void Heuristic(in ActionBuffers actionsOut)
        {
            actionsOut.DiscreteActions.Array[0] = 1;        // keep
        }
    }
}
