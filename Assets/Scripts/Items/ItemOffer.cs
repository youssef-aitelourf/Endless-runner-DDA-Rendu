namespace RunnerDDA
{
    public enum ItemKind { Plus, Minus }

    public enum ItemDecision { Pending, Accepted, Ignored }

    /// <summary>
    /// One (+)/(-) item proposed to the player (game mode B). Holds what the proposal policy
    /// saw when it proposed (the "pre" features), what the player decided, and the performance
    /// measured on the next hazards afterwards (the "post" window): the ML training example.
    /// </summary>
    public class ItemOffer
    {
        public int id;
        public ItemKind kind;
        public float intensity;      // fraction of the difficulty range: 0.05 / 0.10 / 0.20
        public string policy;        // "rules" or "explore"
        public float x;              // world position
        public float offerTime;      // run time when proposed
        public float visibleTime = -1f; // run time when it entered the screen
        public float levelAtOffer;   // difficulty target at that time

        // State of the player when the item was proposed
        public int preStreak;
        public float preSuccessRate = float.NaN;
        public float preAvgReaction = float.NaN;
        public int preShortRuns;
        public float preLastRun = -1f;

        // What the ONNX models predicted for this item when it was proposed (NaN if unavailable)
        public float pAcceptPred = float.NaN;
        public float pRiskPred = float.NaN;

        // Decision
        public ItemDecision decision = ItemDecision.Pending;
        public float decisionTime;
        public float levelTargetAfter;

        // Performance after the decision (next hazards)
        public int postCount;
        public int postSuccess;
        public float postReactionSum;
        public int postReactionCount;
        public bool postDied;
        public bool finalized;

        /// <summary>Signed change of the difficulty level this item applies.</summary>
        public float Delta => (kind == ItemKind.Plus ? 1f : -1f) * intensity;

        public string Label => (kind == ItemKind.Plus ? "+" : "-") + (int)(intensity * 100f + 0.5f) + "%";
    }
}
