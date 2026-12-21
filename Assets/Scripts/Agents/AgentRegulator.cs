using System;
using Unity.InferenceEngine;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Owns the ML-Agents difficulty agent. The agent is only created and active when the "agent" regulator
    /// is selected, and only if it can act: either a trainer is expected (RUNNER_TRAIN=1, training build) or
    /// a trained model is bundled (Resources/Models/difficulty_agent.onnx, inference only).
    /// </summary>
    public class AgentRegulator : MonoBehaviour
    {
        const string ModelPath = "Models/difficulty_agent";
        GameObject agentGo;
        ModelAsset model;
        bool modelChecked;

        public static bool Training => Environment.GetEnvironmentVariable("RUNNER_TRAIN") == "1";

        /// <summary>True if the agent can run (training session or bundled trained model).</summary>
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
            bool want = gm.Difficulty.mode == DifficultyMode.AgentBased && Available;
            if (want && agentGo == null) Create();
            if (agentGo != null && agentGo.activeSelf != want) agentGo.SetActive(want);
        }

        void Create()
        {
            // Configure while inactive: the Agent reads its behaviour parameters when it is enabled.
            agentGo = new GameObject("DifficultyAgent");
            agentGo.transform.SetParent(transform, false);
            agentGo.SetActive(false);
            var agent = agentGo.AddComponent<DifficultyAgent>();
            var bp = agentGo.GetComponent<BehaviorParameters>();
            bp.BehaviorName = "DifficultyAgent";
            bp.BrainParameters.VectorObservationSize = DifficultyAgent.ObservationSize;
            bp.BrainParameters.NumStackedVectorObservations = 1;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(3);
            if (Training)
            {
                bp.BehaviorType = BehaviorType.Default;       // talks to the Python trainer
            }
            else
            {
                bp.BehaviorType = BehaviorType.InferenceOnly;
                bp.Model = model;
                agent.episodeSeconds = 0f;                    // no episodes when playing
            }
            agent.MaxStep = 0;
        }
    }
}
