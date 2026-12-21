using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Unity ML-Agents PPO agent for game mode B: decides when to offer a (+)/(-) item and at which
    /// intensity (5 / 10 / 20 %), or to skip offering an item.
    ///
    /// Observation (11): target level, fast/slow failure EMAs, streak, run time, last run duration,
    /// recent failure rate (16 hazards), acceptance rates for (+) and (-), post-item success rates
    /// for (+) and (-).
    /// Action (discrete, 7): 0 = no offer, 1..3 = (+5%, +10%, +20%), 4..6 = (-5%, -10%, -20%).
    /// </summary>
    public class ItemAgent : Agent
    {
        public const int ObservationSize = 11;
        public const int ActionCount = 7;

        public float targetFailure = 0.12f;
        public float decisionInterval = 5f;
        public float episodeSeconds = 600f;

        float nextDecision, episodeTime, emaFast, emaSlow;
        int cachedAction;
        bool hasAction, subscribed;

        static readonly float[] ActionIntensities = { 0f, 0.05f, 0.10f, 0.20f, 0.05f, 0.10f, 0.20f };

        void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null) return;
            if (!subscribed && gm.Telemetry != null) { gm.Telemetry.HazardResolved += OnHazard; subscribed = true; }
            if (gm.State != GameState.Playing || gm.Mode != GameMode.Items || gm.Items.policyMode != ItemPolicyMode.Agent)
                return;

            episodeTime += Time.deltaTime;
            if (Time.time < nextDecision) return;
            nextDecision = Time.time + decisionInterval;

            float rate = gm.Telemetry.Stats.FailRate(16);
            if (!float.IsNaN(rate))
                AddReward(Mathf.Clamp(1f - 8f * Mathf.Abs(rate - targetFailure), -1f, 1f));
            if (episodeSeconds > 0f && episodeTime >= episodeSeconds) { EndEpisode(); return; }
            RequestDecision();
        }

        void OnHazard(Hazard h)
        {
            float y = h.outcome == HazardOutcome.Failed ? 1f : 0f;
            emaFast += 0.15f * (y - emaFast);
            emaSlow += 0.04f * (y - emaSlow);
        }

        public bool ConsumeOffer(out ItemKind kind, out float intensity)
        {
            kind = ItemKind.Plus;
            intensity = 0.05f;
            if (!hasAction || cachedAction <= 0 || cachedAction >= ActionCount) return false;
            hasAction = false;
            kind = cachedAction <= 3 ? ItemKind.Plus : ItemKind.Minus;
            intensity = ActionIntensities[cachedAction];
            return true;
        }

        public void OnOfferDecided(ItemOffer o)
        {
            if (o.decision == ItemDecision.Ignored) AddReward(-0.08f);
            else if (o.decision == ItemDecision.Accepted) AddReward(0.10f);
        }

        public void OnOfferFinalized(ItemOffer o, bool ok)
        {
            if (o.decision == ItemDecision.Accepted) AddReward(ok ? 0.20f : -0.15f);
        }

        public override void OnEpisodeBegin()
        {
            episodeTime = 0f;
            nextDecision = 0f;
            emaFast = emaSlow = targetFailure;
            cachedAction = 0;
            hasAction = false;
            var gm = GameManager.Instance;
            if (gm != null && episodeSeconds > 0f) gm.BeginTrainingEpisode();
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
            sensor.AddObservation(gm.Items.HistAcceptPlus);
            sensor.AddObservation(gm.Items.HistAcceptMinus);
            sensor.AddObservation(gm.Items.PostPlusOkRate);
            sensor.AddObservation(gm.Items.PostMinusOkRate);
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            cachedAction = actions.DiscreteActions[0];
            hasAction = cachedAction > 0;
        }

        public override void Heuristic(in ActionBuffers actionsOut)
        {
            actionsOut.DiscreteActions.Array[0] = 0;
        }
    }
}
