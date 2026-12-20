using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BetterCompass;

internal sealed class CompassPortrait
{
    private readonly Renderer stockRenderer;
    private readonly tk2dBaseSprite tkSprite;
    private readonly SpriteRenderer unitySprite;
    private readonly Bounds stockBounds;
    private SpriteRenderer substitute;
    private bool replaced, forceOffBefore;

    internal SpriteArt Artwork { get; }

    internal CompassPortrait(GameObject root)
    {
        if (!root)
            return;

        // Game_Map_Hornet and Wide Map are both TK2D: their stock Idle clip identifies the face.
        tkSprite = root.GetComponent<tk2dBaseSprite>();
        if (tkSprite && tkSprite.TryGetComponent<MeshRenderer>(out var mesh) &&
            SpriteArt.FromTk2d(tkSprite) is { } tkArt)
        {
            stockRenderer = mesh;
            Artwork = tkArt;
            stockBounds = Artwork.Bounds;
            return;
        }

        // Also support prefabs with SpriteRenderers. Check the full hierarchy and match the face
        // semantically; a larger halo/glow/ring is never a better match.
        unitySprite = root.GetComponentsInChildren<SpriteRenderer>(true)
            .Where(r => r.sprite && !IsDecoration(r.name) && !IsDecoration(r.sprite.name))
            .OrderByDescending(r => IsFace(r.sprite.name, true))
            .ThenByDescending(r => IsFace(r.name, true))
            .FirstOrDefault(r => IsFace(r.sprite.name) || (r.gameObject != root && IsFace(r.name, true)));
        if (unitySprite)
        {
            stockRenderer = unitySprite;
            stockBounds = unitySprite.sprite.bounds;
            Artwork = new SpriteArt(unitySprite.sprite);
        }
    }

    private static bool Has(string name, string part) => name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    private static bool IsDecoration(string name) =>
        Has(name, "halo") || Has(name, "glow") || Has(name, "ring") || Has(name, "shadow") ||
        Has(name, "backplate") || Has(name, "background");
    private static bool IsFace(string name, bool explicitFace = false) =>
        Has(name, "hornet") || Has(name, "head") || Has(name, "portrait") ||
        (!explicitFace && Has(name, "compass") && (Has(name, "pin") || Has(name, "icon")));

    internal void UseKnight(Sprite icon)
    {
        if (!stockRenderer)
            return;
        if (!substitute)
        {
            var node = new GameObject("BetterCompass Knight portrait") { layer = stockRenderer.gameObject.layer };
            node.transform.SetParent(stockRenderer.transform, false);
            substitute = node.AddComponent<SpriteRenderer>();
            substitute.sprite = icon;
            float stockSpan = Mathf.Sqrt(stockBounds.size.x * stockBounds.size.y);
            float iconSpan = Mathf.Sqrt(icon.bounds.size.x * icon.bounds.size.y);
            float scale = stockSpan > 0.001f && iconSpan > 0.001f
                ? stockSpan / iconSpan
                : Mathf.Max(stockBounds.size.x, stockBounds.size.y) /
                  Mathf.Max(icon.bounds.size.x, icon.bounds.size.y);
            node.transform.localScale = new Vector3(scale, scale, 1);
            node.transform.localPosition = stockBounds.center - icon.bounds.center * scale;
        }
        if (!replaced)
        {
            forceOffBefore = stockRenderer.forceRenderingOff;
            stockRenderer.forceRenderingOff = true;
            replaced = true;
        }
        substitute.enabled = stockRenderer.enabled && !forceOffBefore;
        substitute.sortingLayerID = stockRenderer.sortingLayerID;
        substitute.sortingOrder = stockRenderer.sortingOrder;
        // The original renderer/animator stays alive and receives the game's fade and map events.
        substitute.color = unitySprite ? unitySprite.color : tkSprite.color;
    }

    internal void Restore()
    {
        if (replaced && stockRenderer)
            stockRenderer.forceRenderingOff = forceOffBefore;
        if (substitute)
            substitute.enabled = false;
        replaced = false;
    }

    internal void Dispose()
    {
        Restore();
        if (substitute)
            Object.Destroy(substitute.gameObject);
    }
}
