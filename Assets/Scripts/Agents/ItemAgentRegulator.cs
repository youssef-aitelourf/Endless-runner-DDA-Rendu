using System;
using Unity.InferenceEngine;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Owns the ML-Agents PPO agent for mode B (item proposals). Only instantiated when mode B uses
    /// ItemPolicyMode.Agent and either a trainer is attached (RUNNER_ITEM_TRAIN=1) or a trained ONNX
    /// model is bundled at Resources/Models/item_agent.onnx.
    /// </summary>
    public class ItemAgentRegulator : MonoBehaviour
    {
        const string ModelPath = "Models/item_agent";
        GameObject agentGo;
        ItemAgent agent;
        ModelAsset model;
        bool modelChecked;

        public static bool Training => Environment.GetEnvironmentVariable("RUNNER_ITEM_TRAIN") == "1";

        public bool Available
        {
            get
            {
                if (Training) return true;
                if (!modelChecked) { model = Resources.Load<ModelAsset>(ModelPath); modelChecked = true; }
                return model != null;
            }
        }

        void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null) return;
            bool want = gm.Mode == GameMode.Items && gm.Items.policyMode == ItemPolicyMode.Agent && Available;
            if (want && agentGo == null) Create();
            if (agentGo != null && agentGo.activeSelf != want) agentGo.SetActive(want);
        }

        public bool TryGetAction(out ItemKind kind, out float intensity)
        {
            kind = ItemKind.Plus;
            intensity = 0.05f;
            if (agent == null) return false;
            return agent.ConsumeOffer(out kind, out intensity);
        }

        public void NotifyDecision(ItemOffer o) { agent?.OnOfferDecided(o); }
        public void NotifyOutcome(ItemOffer o, bool ok) { agent?.OnOfferFinalized(o, ok); }

        void Create()
        {
            agentGo = new GameObject("ItemAgent");
            agentGo.transform.SetParent(transform, false);
            agentGo.SetActive(false);
            agent = agentGo.AddComponent<ItemAgent>();
            var bp = agentGo.GetComponent<BehaviorParameters>();
            bp.BehaviorName = "ItemAgent";
            bp.BrainParameters.VectorObservationSize = ItemAgent.ObservationSize;
            bp.BrainParameters.NumStackedVectorObservations = 1;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(ItemAgent.ActionCount);
            if (Training)
            {
                bp.BehaviorType = BehaviorType.Default;
            }
            else
            {
                bp.BehaviorType = BehaviorType.InferenceOnly;
                bp.Model = model;
                agent.episodeSeconds = 0f;
            }
            agent.MaxStep = 0;
        }
    }
}
