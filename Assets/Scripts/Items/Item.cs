using System.Collections.Generic;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>A (+)/(-) item floating in the level. Touching it accepts the offer.</summary>
    [RequireComponent(typeof(SpriteRenderer), typeof(CircleCollider2D))]
    public class Item : MonoBehaviour
    {
        public static readonly List<Item> All = new List<Item>();

        public ItemOffer Offer { get; private set; }
        Vector3 basePos;
        bool collected;

        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }

        public void Init(ItemOffer offer)
        {
            Offer = offer;
            var sr = GetComponent<SpriteRenderer>();
            sr.sprite = SpriteLibrary.Get(offer.kind == ItemKind.Plus ? "item_plus" : "item_minus");
            sr.sortingOrder = 2;
            var col = GetComponent<CircleCollider2D>();
            col.isTrigger = true;
            col.radius = 0.5f;
            transform.localScale = Vector3.one * (1f + offer.intensity * 1.5f);
            basePos = transform.position;
        }

        void Update()
        {
            transform.position = basePos + Vector3.up * (Mathf.Sin(Time.time * 3f + Offer.id) * 0.12f);
        }

        void OnTriggerEnter2D(Collider2D other)
        {
            if (collected || other.GetComponent<PlayerController>() == null) return;
            var gm = GameManager.Instance;
            if (gm == null || !gm.Player.IsAlive) return;
            collected = true;
            gm.OnItemCollected(Offer);
            Destroy(gameObject);
        }
    }
}
