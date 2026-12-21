using System.Collections.Generic;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>Decorative parallax clouds that recycle around the camera.</summary>
    public class Background : MonoBehaviour
    {
        const int CloudCount = 9;
        const float Parallax = 0.5f;

        readonly List<Transform> clouds = new List<Transform>();
        readonly List<float> worldX = new List<float>();
        Camera cam;

        void Start()
        {
            cam = Camera.main;
            var sprite = SpriteLibrary.Get("cloud");
            for (int i = 0; i < CloudCount; i++)
            {
                var go = new GameObject("Cloud");
                go.transform.SetParent(transform, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.sortingOrder = -10;
                float s = Random.Range(2.5f, 5f);
                go.transform.localScale = new Vector3(s, s, 1f);
                clouds.Add(go.transform);
                worldX.Add(Random.Range(-15f, 30f));
                go.transform.position = new Vector3(0f, Random.Range(5f, 9f), 0f);
            }
        }

        void LateUpdate()
        {
            if (cam == null) { cam = Camera.main; if (cam == null) return; }
            float camX = cam.transform.position.x;
            float halfW = cam.orthographicSize * cam.aspect + 4f;
            for (int i = 0; i < clouds.Count; i++)
            {
                float sx = worldX[i] - camX * Parallax;       // screen-relative position
                while (sx < -halfW) { worldX[i] += halfW * 2f; sx += halfW * 2f; }
                while (sx > halfW) { worldX[i] -= halfW * 2f; sx -= halfW * 2f; }
                var p = clouds[i].position;
                p.x = camX + sx;
                clouds[i].position = p;
            }
        }
    }
}
