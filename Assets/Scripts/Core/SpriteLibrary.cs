using System.Collections.Generic;
using UnityEngine;

namespace RunnerDDA
{
    /// <summary>Loads sprites from Resources/Sprites (16 px per unit, point filtered).</summary>
    public static class SpriteLibrary
    {
        public const float PixelsPerUnit = 16f;
        static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

        public static Sprite Get(string name)
        {
            if (cache.TryGetValue(name, out var cached) && cached != null) return cached;

            var sprite = Resources.Load<Sprite>("Sprites/" + name);
            if (sprite == null)
            {
                // Fallback when the texture was not imported as a Sprite.
                var tex = Resources.Load<Texture2D>("Sprites/" + name);
                if (tex != null)
                {
                    tex.filterMode = FilterMode.Point;
                    sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                        new Vector2(0.5f, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect);
                }
            }
            if (sprite == null) Debug.LogError("Missing sprite: Resources/Sprites/" + name);
            cache[name] = sprite;
            return sprite;
        }
    }
}
