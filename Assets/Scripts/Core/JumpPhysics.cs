using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Single source of truth for the jump model. The level generator uses it to
    /// guarantee that every hole / block it spawns is actually clearable at the
    /// current run speed.
    /// </summary>
    public static class JumpPhysics
    {
        public const float JumpVelocity = 13f;
        public const float BounceVelocity = 11f;     // bounce after stomping an enemy
        public const float GravityScale = 3.5f;
        public const float Gravity = 9.81f * GravityScale;

        /// <summary>Total time spent in the air for a full jump (s).</summary>
        public static float AirTime => 2f * JumpVelocity / Gravity;

        /// <summary>Peak height of a full jump (world units).</summary>
        public static float MaxJumpHeight => JumpVelocity * JumpVelocity / (2f * Gravity);

        /// <summary>Largest hole width that is comfortably jumpable when running at <paramref name="speed"/>
        /// (the generator uses the player's top speed: the player can always sprint before a hole).</summary>
        public static float MaxHoleWidth(float speed) => 0.7f * speed * AirTime;

        /// <summary>Minimal runway between two hazards so the player can land and react.</summary>
        public static float MinSpacing(float speed) => 0.8f * speed;
    }
}
