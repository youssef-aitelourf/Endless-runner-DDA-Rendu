using System;
using UnityEngine;

namespace RunnerDDA
{
    public enum DifficultyMode
    {
        Fixed,      // control condition: difficulty never moves ("without DDA")
        RuleBased,  // game mode A: B- regulator, deterministic thresholds on telemetry
        MLBased,    // game mode A: A- regulator, closed loop on the ONNX failure model
        FlowBased,  // game mode A: A+ regulator, online skill/challenge (Flow) model
        AgentBased, // game mode A: A+ regulator, PPO agent trained with Unity ML-Agents
        ItemDriven  // game mode B: only the player's (+)/(-) items move the level
    }

    /// <summary>
    /// The set of difficulty knobs exposed to the generator and the player.
    /// Everything the DDA (rules now, ML later) can touch lives here.
    /// </summary>
    [Serializable]
    public struct DifficultyParameters
    {
        public float runSpeed;         // screen scroll speed (units/s): the player must keep up with it
        public float holeWidth;        // nominal hole width (units); clamped to what is jumpable
        public float obstacleSpacing;  // nominal runway between two hazards (units)
        public float enemyShare;       // probability that a hazard is an enemy
        public float enemySpeed;       // enemy walking speed toward the player
        public int blockWidth;         // max width of a block group (tiles)
        public int blockHeight;        // max height of a block stack (tiles)
    }

    /// <summary>
    /// Owns the continuous difficulty level in [0,1] and maps it to concrete parameters.
    /// A regulator only sets <see cref="TargetLevel"/>; the level then moves toward it at
    /// a bounded rate so transitions are never abrupt.
    /// </summary>
    public class DifficultyManager : MonoBehaviour
    {
        public DifficultyMode mode = DifficultyMode.RuleBased;
        [Range(0f, 1f)] public float initialLevel = 0.2f;
        [Tooltip("Max change of the level per second (smooth transitions).")]
        public float maxLevelRate = 0.05f;
        [Tooltip("Max change of the level per second when applying a player-chosen item (mode B).")]
        public float itemLevelRate = 0.12f;

        [Header("Parameter ranges (level 0 -> level 1)")]
        public Vector2 runSpeedRange = new Vector2(3.0f, 7.5f);   // screen scroll speed (units/s); the player runs at 9
        public Vector2 holeWidthRange = new Vector2(2.0f, 3.8f);
        public Vector2 spacingRange = new Vector2(15f, 9f);
        public Vector2 enemyShareRange = new Vector2(0.15f, 0.4f);
        public Vector2 enemySpeedRange = new Vector2(1.5f, 3.5f);

        public float Level { get; private set; }
        public float TargetLevel { get; private set; }
        public DifficultyParameters Current { get; private set; }

        /// <summary>(oldTarget, newTarget, reason)</summary>
        public event Action<float, float, string> TargetChanged;

        void Awake()
        {
            Level = TargetLevel = initialLevel;
            Current = Evaluate(Level);
        }

        void Update()
        {
            float rate = mode == DifficultyMode.ItemDriven ? itemLevelRate : maxLevelRate;
            if (!Mathf.Approximately(Level, TargetLevel))
                Level = Mathf.MoveTowards(Level, TargetLevel, rate * Time.deltaTime);
            Current = Evaluate(Level);
        }

        public void SetTarget(float value, string reason)
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, TargetLevel)) return;
            float old = TargetLevel;
            TargetLevel = value;
            TargetChanged?.Invoke(old, value, reason);
        }

        /// <summary>Game mode A (automatic DDA) or B (player-driven items). Resets the level.</summary>
        public void SetGameMode(GameMode gameMode)
        {
            mode = gameMode == GameMode.AutoDDA ? DifficultyMode.RuleBased : DifficultyMode.ItemDriven;
            Level = TargetLevel = initialLevel;
            Current = Evaluate(Level);
        }

        /// <summary>Mode A only: picks the regulator (Fixed = control condition without DDA).</summary>
        public void SetRegulator(DifficultyMode regulator)
        {
            if (mode == DifficultyMode.ItemDriven) return;
            mode = regulator;
            if (mode == DifficultyMode.Fixed) SetTarget(initialLevel, "mode_fixed");
        }

        /// <summary>Sets level and target at once (simulated players / experiments only).</summary>
        public void ForceLevel(float value)
        {
            Level = TargetLevel = Mathf.Clamp01(value);
            Current = Evaluate(Level);
        }

        /// <summary>Mode B: a collected (+)/(-) item moves the target level by <paramref name="delta"/>.</summary>
        public void ApplyItem(float delta, string reason)
        {
            SetTarget(TargetLevel + delta, reason);
        }

        public DifficultyParameters Evaluate(float t)
        {
            return new DifficultyParameters
            {
                runSpeed = Mathf.Lerp(runSpeedRange.x, runSpeedRange.y, t),
                holeWidth = Mathf.Lerp(holeWidthRange.x, holeWidthRange.y, t),
                obstacleSpacing = Mathf.Lerp(spacingRange.x, spacingRange.y, t),
                enemyShare = Mathf.Lerp(enemyShareRange.x, enemyShareRange.y, t),
                enemySpeed = Mathf.Lerp(enemySpeedRange.x, enemySpeedRange.y, t),
                blockWidth = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(1f, 3f, t)), 1, 3),
                blockHeight = t < 0.45f ? 1 : 2
            };
        }
    }
}
