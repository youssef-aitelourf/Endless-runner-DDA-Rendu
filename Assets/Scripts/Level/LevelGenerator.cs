using System.Collections.Generic;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>
    /// Procedural level generator. The world is a flat ground at y = 0 made of "runs" (solid
    /// platforms) separated by holes, with blocks and enemies placed on top. Segments are
    /// produced ahead of the player from the current <see cref="DifficultyParameters"/> and
    /// destroyed behind. Every hole/block is clamped so it is physically clearable.
    /// </summary>
    public class LevelGenerator : MonoBehaviour
    {
        public float lookAhead = 10f;
        public float cleanupBehind = 30f;
        public float initialSafeRun = 22f;
        const float GroundDepth = 5f;
        const float Overlap = 0.15f;   // overlap of consecutive runs: no seam snagging

        struct Spawned { public GameObject go; public float endX; }

        readonly List<Spawned> spawned = new List<Spawned>();
        float cursor;
        bool prevEndedWithHole;
        int hazardCounter;

        Sprite groundTop, groundDirt, boxSprite;

        void Awake()
        {
            groundTop = SpriteLibrary.Get("ground_top");
            groundDirt = SpriteLibrary.Get("ground_dirt");
            boxSprite = SpriteLibrary.Get("box");

            // All ground runs merge into ONE composite collider: no seams between adjacent runs,
            // hence no ghost collisions that would pin the player on flat ground.
            var g = new GameObject("Ground");
            g.transform.SetParent(transform, false);
            var body = g.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Static;
            var composite = g.AddComponent<CompositeCollider2D>();
            composite.geometryType = CompositeCollider2D.GeometryType.Outlines;
            composite.generationType = CompositeCollider2D.GenerationType.Synchronous;
            composite.sharedMaterial = NoFriction;
            groundRoot = g.transform;
        }

        Transform groundRoot;

        public void ResetWorld()
        {
            foreach (var s in spawned) if (s.go != null) Destroy(s.go);
            spawned.Clear();
            foreach (var e in FindObjectsByType<Enemy>(FindObjectsSortMode.None)) Destroy(e.gameObject);

            float start = PlayerController.StartX - 12f;
            CreateRun(start, start + initialSafeRun + 12f);
            cursor = start + initialSafeRun + 12f;
            prevEndedWithHole = false;
        }

        void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.Player == null || gm.State == GameState.Menu) return;
            float px = gm.Cam.RightEdge;   // generation front follows the screen, not the player
            float behind = gm.Cam.LeftEdge;

            int guard = 0;
            while (cursor < px + lookAhead && guard++ < 20) SpawnSegment(gm.Difficulty.Current, gm.Difficulty.Level);

            for (int i = spawned.Count - 1; i >= 0; i--)
            {
                if (spawned[i].go == null || spawned[i].endX < behind - cleanupBehind)
                {
                    if (spawned[i].go != null) Destroy(spawned[i].go);
                    spawned.RemoveAt(i);
                }
            }
        }

        void SpawnSegment(DifficultyParameters p, float level)
        {
            float spacing = Mathf.Max(p.obstacleSpacing, JumpPhysics.MinSpacing(PlayerController.MoveSpeed));
            float gap = spacing * Random.Range(1.0f, 1.35f);
            float hazardStart = cursor + gap;

            // Mode B: maybe offer a (+)/(-) item in the runway. Placed early enough that jumping
            // for it lands before the next hazard.
            var offer = GameManager.Instance.Items.TryCreateOffer(cursor + gap * 0.4f);
            if (offer != null) CreateItem(offer);

            float roll = Random.value;
            HazardType type = roll < p.enemyShare ? HazardType.Enemy
                : (Random.value < 0.5f ? HazardType.Hole : HazardType.Block);

            float runFrom = cursor - (prevEndedWithHole ? 0f : Overlap);

            switch (type)
            {
                case HazardType.Hole:
                {
                    float w = Mathf.Clamp(p.holeWidth * Random.Range(0.85f, 1.15f), 1.5f,
                        JumpPhysics.MaxHoleWidth(PlayerController.MoveSpeed));
                    var h = NewHazard(HazardType.Hole, hazardStart, hazardStart + w, w, 0f, p, level);
                    CreateRun(runFrom, hazardStart);
                    cursor = hazardStart + w;
                    prevEndedWithHole = true;
                    Register(h);
                    break;
                }
                case HazardType.Block:
                {
                    int bw = Random.Range(1, p.blockWidth + 1);
                    int bh = Random.Range(1, p.blockHeight + 1);
                    var h = NewHazard(HazardType.Block, hazardStart, hazardStart + bw, bw, bh, p, level);
                    float end = hazardStart + bw + 1.5f;
                    CreateRun(runFrom, end);
                    CreateBlock(h, bw, bh);
                    cursor = end;
                    prevEndedWithHole = false;
                    Register(h);
                    break;
                }
                default:
                {
                    var h = NewHazard(HazardType.Enemy, hazardStart - 0.5f, hazardStart + 0.5f, 1f, 1f, p, level);
                    h.enemySpeed = p.enemySpeed;
                    float end = hazardStart + 3f;
                    CreateRun(runFrom, end);
                    CreateEnemy(h, hazardStart, p.enemySpeed);
                    cursor = end;
                    prevEndedWithHole = false;
                    Register(h);
                    break;
                }
            }
        }

        Hazard NewHazard(HazardType type, float x0, float x1, float w, float hgt, DifficultyParameters p, float level)
        {
            return new Hazard
            {
                id = ++hazardCounter,
                type = type,
                startX = x0,
                endX = x1,
                sizeW = w,
                sizeH = hgt,
                spawnRunSpeed = p.runSpeed,
                spawnLevel = level,
                spawnTime = GameManager.Instance != null ? GameManager.Instance.RunTime : 0f
            };
        }

        void Register(Hazard h) { GameManager.Instance.Telemetry.RegisterHazard(h); }

        void CreateRun(float x0, float x1)
        {
            float len = x1 - x0;
            var root = new GameObject("GroundRun");
            root.transform.SetParent(groundRoot, false);
            root.transform.position = new Vector3(x0 + len * 0.5f, 0f, 0f);

            var col = root.AddComponent<BoxCollider2D>();
            col.size = new Vector2(len, GroundDepth);
            col.offset = new Vector2(0f, -GroundDepth * 0.5f);
            col.compositeOperation = Collider2D.CompositeOperation.Merge;

            AddTiled(root.transform, groundTop, new Vector2(len, 1f), new Vector3(0f, -0.5f, 0f), 0);
            AddTiled(root.transform, groundDirt, new Vector2(len, GroundDepth - 1f),
                new Vector3(0f, -1f - (GroundDepth - 1f) * 0.5f, 0f), 0);

            spawned.Add(new Spawned { go = root, endX = x1 });
        }

        void CreateBlock(Hazard h, int bw, int bh)
        {
            var go = new GameObject("Block");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(h.startX + bw * 0.5f, bh * 0.5f, 0f);
            var col = go.AddComponent<BoxCollider2D>();
            col.size = new Vector2(bw, bh);
            col.sharedMaterial = NoFriction;
            go.AddComponent<HazardRef>().hazard = h;
            AddTiled(go.transform, boxSprite, new Vector2(bw, bh), Vector3.zero, 1);
            spawned.Add(new Spawned { go = go, endX = h.endX });
        }

        void CreateItem(ItemOffer offer)
        {
            var go = new GameObject("Item");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(offer.x, 1.9f, 0f);
            go.AddComponent<SpriteRenderer>();
            go.AddComponent<CircleCollider2D>();
            go.AddComponent<Item>().Init(offer);
            spawned.Add(new Spawned { go = go, endX = offer.x });
        }

        void CreateEnemy(Hazard h, float x, float speed)
        {
            var go = new GameObject("Enemy");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(x, 0.55f, 0f);
            go.AddComponent<SpriteRenderer>();
            var rb = go.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Dynamic;
            go.AddComponent<BoxCollider2D>();
            go.AddComponent<HazardRef>().hazard = h;
            var e = go.AddComponent<Enemy>();
            e.Init(h, speed);
        }

        static void AddTiled(Transform parent, Sprite sprite, Vector2 size, Vector3 localPos, int order)
        {
            var go = new GameObject("Tiles");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.drawMode = SpriteDrawMode.Tiled;
            sr.tileMode = SpriteTileMode.Continuous;
            sr.size = size;
            sr.sortingOrder = order;
        }

        static PhysicsMaterial2D noFriction;
        static PhysicsMaterial2D NoFriction =>
            noFriction != null ? noFriction : (noFriction = new PhysicsMaterial2D("Ground") { friction = 0f, bounciness = 0f });
    }
}
