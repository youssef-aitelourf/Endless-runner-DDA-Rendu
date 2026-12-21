using UnityEngine;

namespace RunnerDDA
{
    /// <summary>Walking enemy: moves toward the player, turns around on walls, can be stomped.</summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D), typeof(SpriteRenderer))]
    public class Enemy : MonoBehaviour
    {
        Rigidbody2D rb;
        BoxCollider2D col;
        SpriteRenderer sr;
        Sprite walk1, walk2, squished;
        float speed;
        float dir = -1f;
        float animTimer;

        public Hazard Hazard { get; private set; }
        public bool IsAlive { get; private set; } = true;

        public void Init(Hazard hazard, float walkSpeed)
        {
            Hazard = hazard;
            speed = walkSpeed;

            rb = GetComponent<Rigidbody2D>();
            col = GetComponent<BoxCollider2D>();
            sr = GetComponent<SpriteRenderer>();

            rb.gravityScale = JumpPhysics.GravityScale;
            rb.freezeRotation = true;
            col.size = new Vector2(0.8f, 0.75f);
            col.offset = new Vector2(0f, -0.1f);
            col.sharedMaterial = new PhysicsMaterial2D("EnemyNoFriction") { friction = 0f, bounciness = 0f };

            walk1 = SpriteLibrary.Get("enemy_walk1");
            walk2 = SpriteLibrary.Get("enemy_walk2");
            squished = SpriteLibrary.Get("enemy_squished");
            sr.sprite = walk1;
            sr.sortingOrder = 2;
        }

        void FixedUpdate()
        {
            if (!IsAlive) return;
            var v = rb.linearVelocity;
            v.x = dir * speed;
            rb.linearVelocity = v;
        }

        void Update()
        {
            if (!IsAlive) return;
            animTimer += Time.deltaTime;
            sr.sprite = ((int)(animTimer / 0.2f) & 1) == 0 ? walk1 : walk2;
            sr.flipX = dir > 0f;

            // Keep the hazard's footprint in sync so telemetry can tell when the player passed it.
            float x = transform.position.x;
            Hazard.startX = x - 0.5f;
            Hazard.endX = x + 0.5f;

            var gm = GameManager.Instance;
            if (transform.position.y < -10f || x < gm.Cam.LeftEdge - 5f) Destroy(gameObject);
        }

        void OnCollisionEnter2D(Collision2D c)
        {
            if (!IsAlive || c.collider.GetComponent<PlayerController>() != null) return;
            for (int i = 0; i < c.contactCount; i++)
            {
                float nx = c.GetContact(i).normal.x;
                if (Mathf.Abs(nx) > 0.7f) { dir = Mathf.Sign(nx); break; }
            }
        }

        public void Stomp()
        {
            if (!IsAlive) return;
            IsAlive = false;
            sr.sprite = squished;
            col.enabled = false;
            rb.simulated = false;
            Destroy(gameObject, 0.6f);
        }
    }
}
