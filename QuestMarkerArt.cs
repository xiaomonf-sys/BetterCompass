using System;
using UnityEngine;

namespace BetterCompass;

internal static class QuestMapMath
{
    internal static Bounds PreviewBounds(Bounds original, Vector2? limit)
    {
        if (limit.HasValue) original.Encapsulate(limit.Value);
        return original;
    }

    // Same room normalization as GameMap.GetMapPosition, also for inactive geometry.
    internal static Vector2 Offset(QuestLocation location, Vector2 size) =>
        new Vector2(Mathf.Clamp01(location.X/location.Width)-.5f, Mathf.Clamp01(location.Y/location.Height)-.5f) * size;

    internal static Vector2 Center(Vector2 position, Vector2 viewport, Vector2 projected, Vector2 scale, out Vector2 limit)
    {
        var desired = position + viewport - projected;
        limit = desired / scale; // GameMap.GetClampedPosition scales the bounds after the hook.
        return desired;
    }
}

// Coordinates in [-1,1], origin at the centre. RGB stays white through transparent
// texels so mip filtering doesn't put a grey fringe around the small-scale marker.
internal static class QuestMarkerArt
{
    internal enum Layer { Point, Halo, Zone, Frame }
    internal static Color32[] Raster(Layer layer, int size)
    {
        var pixels = new Color32[size * size];
        for (int row = 0; row < size; row++)
        for (int col = 0; col < size; col++)
        {
            float x = (2 * col + 1f) / size - 1, y = (2 * row + 1f) / size - 1;
            float r = MathF.Sqrt(x*x + y*y);
            float Edge(float distance) => Math.Clamp(.5f - distance * size * .5f, 0, 1);
            float alpha;
            switch (layer)
            {
                case Layer.Point:
                    float dy = y - Math.Clamp(y, -.19f, .68f);
                    float stem = MathF.Sqrt(x*x + dy*dy) - (.133f + .061f * y);
                    float dot = MathF.Sqrt(x*x + (y+.61f)*(y+.61f)) - .166f;
                    alpha = Edge(Math.Min(stem, dot));
                    break;
                case Layer.Halo:
                    float d = r - .53f;
                    alpha = (.46f * MathF.Exp(-10*d*d) + .54f * MathF.Exp(-180*d*d)) * Math.Clamp((1-r)*5,0,1);
                    break;
                case Layer.Zone:
                    float arc = MathF.Cos(18 * MathF.Atan2(y,x));
                    float dash = Edge(Math.Max(Math.Abs(r-.935f)-.026f, (-.24f-arc)/20));
                    alpha = Math.Max(dash, .25f * Edge(r-.935f));
                    break;
                default:
                    float side = Math.Max(Math.Abs(x), Math.Abs(y));
                    float along = Math.Min(Math.Abs(x), Math.Abs(y));
                    alpha = Edge(Math.Abs(side-.98f)-.012f) * (MathF.Cos(36*along) > 0 ? .65f : 0);
                    break;
            }
            pixels[row*size+col] = new Color32(255,255,255,(byte)MathF.Round(255*alpha));
        }
        return pixels;
    }
}
