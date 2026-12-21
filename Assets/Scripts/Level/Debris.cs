using UnityEngine;

namespace RunnerDDA
{
    /// <summary>Small flying fragments spawned when a block is broken.</summary>
    public class Debris : MonoBehaviour
    {
        Vector2 velocity;
        float life = 0.9f;

        public static void Burst(Vector3 center, Sprite sprite, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject("Debris");
                go.transform.position = center + new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(-0.3f, 0.3f), 0f);
                go.transform.localScale = Vector3.one * Random.Range(0.25f, 0.4f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.sortingOrder = 4;
                go.AddComponent<Debris>().velocity = new Vector2(Random.Range(-3f, 6f), Random.Range(4f, 9f));
            }
        }

        void Update()
        {
            velocity.y -= 28f * Time.deltaTime;
            transform.position += (Vector3)(velocity * Time.deltaTime);
            transform.Rotate(0f, 0f, 420f * Time.deltaTime);
            life -= Time.deltaTime;
            if (life <= 0f) Destroy(gameObject);
        }
    }
}
