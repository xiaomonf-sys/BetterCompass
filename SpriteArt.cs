using System;
using UnityEngine;

namespace BetterCompass;

// The same atlas geometry feeds the minimap without reading back or resampling game textures.
internal sealed class SpriteArt
{
    internal readonly Texture Texture, AlphaTexture;
    internal readonly Vector2[] Vertices, UV;
    internal readonly int[] Triangles;
    internal readonly Bounds Bounds;

    internal SpriteArt(Sprite sprite)
        : this(sprite.texture, sprite.associatedAlphaSplitTexture, sprite.vertices, sprite.uv,
            Array.ConvertAll(sprite.triangles, i => (int)i)) { }

    internal SpriteArt(Texture texture, Vector2[] vertices, Vector2[] uv, int[] triangles)
        : this(texture, null, vertices, uv, triangles) { }

    private SpriteArt(Texture texture, Texture alpha, Vector2[] vertices, Vector2[] uv, int[] triangles)
    {
        Texture = texture;
        AlphaTexture = alpha;
        Vertices = vertices;
        UV = uv;
        Triangles = triangles;
        var bounds = new Bounds(vertices[0], Vector3.zero);
        foreach (var point in vertices)
            bounds.Encapsulate(point);
        Bounds = bounds;
    }

    internal static SpriteArt FromTk2d(tk2dBaseSprite sprite)
    {
        var idle = sprite.GetComponent<tk2dSpriteAnimator>()?.GetClipByName("Idle");
        var definition = idle?.frames is { Length: > 0 }
            ? idle.frames[0].spriteCollection.inst.spriteDefinitions[idle.frames[0].spriteId]
            : sprite.CurrentSprite;
        var material = definition?.materialInst ? definition.materialInst : definition?.material;
        if (!material || !material.mainTexture || definition.positions is not { Length: > 0 })
            return null;
        var scale = sprite.scale;
        return new SpriteArt(material.mainTexture, Array.ConvertAll(definition.positions,
            p => (Vector2)Vector3.Scale(p, scale)), definition.uvs, definition.indices);
    }
}
