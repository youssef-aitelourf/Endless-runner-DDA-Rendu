using UnityEngine;

namespace RunnerDDA
{
    public enum HazardType { Hole, Block, Enemy }

    /// <summary>Stomped = enemy squashed from above; Smashed = block broken by diving onto it.</summary>
    public enum HazardOutcome { Pending, Cleared, Stomped, Smashed, Failed }

    /// <summary>Screen = caught by the left edge of the screen without a block to blame.</summary>
    public enum DeathCause { Hole, Block, Enemy, Screen }

    /// <summary>
    /// Runtime description of one obstacle. Created by the LevelGenerator, observed and
    /// completed by the TelemetryLogger (visibility, reaction time, outcome).
    /// </summary>
    public class Hazard
    {
        public int id;
        public HazardType type;
        public float startX;
        public float endX;
        public float sizeW;          // hole width / block width / enemy width
        public float sizeH;          // block height (0 for holes)
        public float enemySpeed;     // enemies only
        public float spawnRunSpeed;  // difficulty parameters when it was generated
        public float spawnLevel;
        public float spawnTime;

        // Filled by telemetry
        public float pFailPred = float.NaN; // ONNX model: probability that the player fails it (mode A)
        public float visibleTime = -1f;   // run time when it entered the screen
        public float jumpTime = -1f;      // run time of the jump that handled it
        public float reactionTime = float.NaN;
        public float jumpLead = float.NaN; // distance to the hazard at the jump
        public HazardOutcome outcome = HazardOutcome.Pending;
        public float resolveTime;
        public float resolveX;
        public float playerSpeedAtResolve;
    }

    /// <summary>Attached to the GameObject of a hazard so collisions can find it.</summary>
    public class HazardRef : MonoBehaviour
    {
        public Hazard hazard;
    }
}
