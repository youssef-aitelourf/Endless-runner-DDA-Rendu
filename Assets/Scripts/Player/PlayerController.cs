using System;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// The screen scrolls forward on its own (speed = difficulty); the player moves left/right with
    /// the keys and MUST keep up: if the left edge of the screen catches him, he dies. He jumps with
    /// jump, and pressing crouch in the air dives down ("ground pound"): landing on a block this way
    /// breaks it. Rules: landing on top of blocks or enemies is safe, touching an enemy from the side,
    /// falling into a hole or being pushed off the left of the screen (for instance against a block)
    /// kills.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D), typeof(SpriteRenderer))]
    public class PlayerController : MonoBehaviour
    {
        public const float StartX = 0f;
        /// <summary>Top horizontal speed of the player (units/s). The screen scrolls slower than this.</summary>
        public const float MoveSpeed = 9f;
        public const float PoundSpeed = -24f;
        public const float PoundCooldown = 0.45f;
        const float Acceleration = 55f;
        const float CoyoteTime = 0.08f;
        const float JumpBuffer = 0.10f;
        const float PoundBuffer = 0.15f;
        const float JumpCutFactor = 0.45f;
        const float KillY = -8f;
        const float EdgeMargin = 0.2f;        // dies when the body is this far past the left screen edge
        const float RightMargin = 0.6f;       // cannot go beyond the right screen edge

        Rigidbody2D rb;
        BoxCollider2D col;
        SpriteRenderer sr;
        Sprite idle, run1, run2, jump, crouch;

        bool groundedFlag, grounded;
        float lastGroundedTime = -10f, jumpBufferedTime = -10f, poundBufferedTime = -10f;
        bool jumpHeld, jumpCutPending, jumping;
        bool pounding, frozen;
        float lastPoundEnd = -10f;
        float animTimer;

        // The block the player was last pushing against (to attribute a "crushed" death to it).
        Hazard touchedBlock;
        float touchedBlockTime = -10f;

        public bool IsAlive { get; private set; } = true;
        public bool IsGrounded => grounded;
        public bool IsPounding => pounding;
        /// <summary>Current horizontal speed in world units per second.</summary>
        public float Speed { get; private set; }
        public float X => transform.position.x;

        /// <summary>Remaining dive cooldown in seconds (0 = ready).</summary>
        public float PoundCooldownRemaining => pounding ? PoundCooldown : Mathf.Max(0f, lastPoundEnd + PoundCooldown - Time.time);

        /// <summary>(time since run start, player x)</summary>
        public event Action<float, float> Jumped;
        public event Action<float, float> Pounded;

        void Awake()
        {
            rb = GetComponent<Rigidbody2D>();
            col = GetComponent<BoxCollider2D>();
            sr = GetComponent<SpriteRenderer>();

            rb.gravityScale = JumpPhysics.GravityScale;
            rb.freezeRotation = true;
            rb.interpolation = RigidbodyInterpolation2D.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

            col.size = new Vector2(0.7f, 0.9f);
            col.offset = new Vector2(0f, -0.05f);
            col.sharedMaterial = new PhysicsMaterial2D("NoFriction") { friction = 0f, bounciness = 0f };

            idle = SpriteLibrary.Get("player_idle");
            run1 = SpriteLibrary.Get("player_run1");
            run2 = SpriteLibrary.Get("player_run2");
            jump = SpriteLibrary.Get("player_jump");
            crouch = SpriteLibrary.Get("player_crouch");
            sr.sprite = idle;
            sr.sortingOrder = 3;
        }

        public void ResetPlayer()
        {
            IsAlive = true;
            pounding = false;
            lastPoundEnd = -10f;
            col.enabled = true;
            rb.simulated = true;
            rb.bodyType = RigidbodyType2D.Dynamic;
            transform.position = new Vector3(StartX, 0.55f, 0f);
            transform.rotation = Quaternion.identity;
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
            Speed = 0f;
            groundedFlag = grounded = false;
            jumping = jumpCutPending = false;
            jumpBufferedTime = poundBufferedTime = -10f;
            touchedBlock = null;
            touchedBlockTime = -10f;
            sr.flipY = false;
            sr.sprite = idle;
            frozen = false;
        }

        /// <summary>Freezes the player in place (menu backdrop).</summary>
        public void SetFrozen(bool value)
        {
            frozen = value;
            rb.simulated = !value;
            if (value) sr.sprite = idle;
        }

        void Update()
        {
            if (!IsAlive || frozen) return;

            if (GameInput.JumpPressed) jumpBufferedTime = Time.time;
            if (GameInput.CrouchPressed) poundBufferedTime = Time.time;
            bool held = GameInput.JumpHeld;
            if (jumpHeld && !held && jumping && rb.linearVelocity.y > 0f) jumpCutPending = true;
            jumpHeld = held;

            Animate();
        }

        void FixedUpdate()
        {
            if (!IsAlive || frozen) return;
            var gm = GameManager.Instance;

            grounded = groundedFlag;
            groundedFlag = false;
            if (grounded)
            {
                lastGroundedTime = Time.time;
                jumping = false;
                if (pounding) { pounding = false; lastPoundEnd = Time.time; }
            }

            // --- horizontal movement: the player drives, the screen scrolls on its own
            var v = rb.linearVelocity;
            float target = Mathf.Clamp(GameInput.Horizontal, -1f, 1f) * MoveSpeed;
            float rightLimit = gm.Cam.RightEdge - RightMargin;
            if (X >= rightLimit && target > 0f) target = 0f;
            v.x = Mathf.MoveTowards(v.x, target, Acceleration * Time.fixedDeltaTime);
            Speed = v.x;

            // --- jump
            bool canJump = Time.time - lastGroundedTime <= CoyoteTime && !jumping;
            if (canJump && Time.time - jumpBufferedTime <= JumpBuffer)
            {
                v.y = JumpPhysics.JumpVelocity;
                jumping = true;
                jumpBufferedTime = -10f;
                jumpCutPending = false;
                Jumped?.Invoke(gm.RunTime, transform.position.x);
            }
            if (jumpCutPending)
            {
                if (v.y > 0f) v.y *= JumpCutFactor;
                jumpCutPending = false;
            }

            // --- dive (crouch in the air)
            if (!pounding && !grounded && Time.time - poundBufferedTime <= PoundBuffer &&
                Time.time - lastPoundEnd >= PoundCooldown)
            {
                pounding = true;
                poundBufferedTime = -10f;
                v.y = PoundSpeed;
                jumpCutPending = false;
                Pounded?.Invoke(gm.RunTime, transform.position.x);
            }

            rb.linearVelocity = v;

            // --- death conditions
            if (transform.position.y < KillY) { gm.PlayerDied(DeathCause.Hole, null); return; }
            if (X - 0.35f < gm.Cam.LeftEdge + EdgeMargin)
            {
                // Caught by the screen. If he was pushing against a block, that block is to blame.
                bool blockedRecently = touchedBlock != null && Time.time - touchedBlockTime < 1.0f;
                gm.PlayerDied(blockedRecently ? DeathCause.Block : DeathCause.Screen, blockedRecently ? touchedBlock : null);
            }
        }

        void Animate()
        {
            if (pounding) { sr.sprite = crouch; return; }
            if (!grounded && rb.linearVelocity.y != 0f && !(Time.time - lastGroundedTime < 0.05f))
            {
                sr.sprite = jump;
                return;
            }
            if (Mathf.Abs(Speed) < 0.3f) { sr.sprite = idle; return; }
            animTimer += Time.deltaTime * Mathf.Max(0.5f, Mathf.Abs(Speed) / 8f);
            sr.sprite = ((int)(animTimer / 0.09f) & 1) == 0 ? run1 : run2;
        }

        void OnCollisionEnter2D(Collision2D c) { Evaluate(c); }
        void OnCollisionStay2D(Collision2D c) { Evaluate(c); }

        void Evaluate(Collision2D c)
        {
            if (!IsAlive) return;
            var gm = GameManager.Instance;
            var enemy = c.collider.GetComponent<Enemy>();

            for (int i = 0; i < c.contactCount; i++)
            {
                var cp = c.GetContact(i);

                if (enemy != null)
                {
                    if (!enemy.IsAlive) return;
                    if (cp.normal.y > 0.5f)
                    {
                        enemy.Stomp();
                        var v = rb.linearVelocity;
                        v.y = JumpPhysics.BounceVelocity;
                        rb.linearVelocity = v;
                        jumping = true;
                        pounding = false;
                        lastPoundEnd = Time.time;
                        gm.OnEnemyStomped(enemy.Hazard);
                    }
                    else
                    {
                        gm.PlayerDied(DeathCause.Enemy, enemy.Hazard);
                    }
                    return;
                }

                var hz = c.collider.GetComponentInParent<HazardRef>();
                if (cp.normal.y > 0.5f)
                {
                    groundedFlag = true;
                    // Diving onto a block from above breaks it.
                    if (pounding && hz != null && hz.hazard.type == HazardType.Block)
                    {
                        gm.OnBlockSmashed(hz);
                        return;
                    }
                }
                else if (cp.normal.x < -0.5f && hz != null && hz.hazard.type == HazardType.Block)
                {
                    touchedBlock = hz.hazard;      // pushing against a block: the screen will crush him
                    touchedBlockTime = Time.time;
                }
            }
        }

        public void Kill()
        {
            IsAlive = false;
            pounding = false;
            col.enabled = false;
            sr.sprite = jump;
            sr.flipY = true;
            rb.linearVelocity = new Vector2(0f, 9f);
        }
    }
}
