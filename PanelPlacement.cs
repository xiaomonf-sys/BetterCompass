using UnityEngine;

namespace BetterCompass;

// Bottom-left screen pixels in both the HUD and Input.mousePosition; config Y grows downward.
internal readonly struct PanelPlacement
{
    private readonly Vector2 minimum, size, travel;
    private readonly float threshold;

    internal PanelPlacement(Rect screen, Vector2 preferredSize, float scale, float threshold)
    {
        float margin = Mathf.Min(22 * scale, Mathf.Min(screen.width, screen.height) * 0.12f);
        minimum = screen.min + Vector2.one * margin;
        var available = screen.size - Vector2.one * (2 * margin);
        size = Vector2.Min(preferredSize, available);
        travel = available - size;
        this.threshold = threshold;
    }

    internal Rect FromSettings(int x, int y) =>
        At(minimum + Vector2.Scale(travel, new Vector2(x, 100 - y) / 100f), out _);

    internal Rect At(Vector2 bottomLeft, out bool snapped)
    {
        var offset = bottomLeft - minimum;
        float x = Axis(offset.x, travel.x, out bool snapX);
        float y = Axis(offset.y, travel.y, out bool snapY);
        snapped = snapX || snapY;
        return new Rect(minimum + new Vector2(x, y), size);
    }

    internal Vector2Int ToSettings(Rect rect, int currentX, int currentY)
    {
        Vector2 offset = rect.position - minimum;
        return new Vector2Int(Percent(offset.x, travel.x, currentX), 100 - Percent(offset.y, travel.y, 100 - currentY));
    }

    private int Percent(float offset, float range, int current)
    {
        if (range <= 0)
            return current;
        int percent = Mathf.RoundToInt(100 * Mathf.Clamp01(offset / range));
        if (threshold <= 0)
            return percent;
        float near = Mathf.Min(offset, range - offset);
        if (near <= threshold)
            return offset <= range / 2 ? 0 : 100;
        // Rounding an unsnapped drop to a whole percent must not pull it into the magnet.
        int interior = Mathf.FloorToInt(100 * threshold / range) + 1;
        return Mathf.Clamp(percent, interior, 100 - interior);
    }

    private float Axis(float desired, float range, out bool snapped)
    {
        float clamped = Mathf.Clamp(desired, 0, range);
        snapped = threshold > 0 && range > 0 && Mathf.Min(clamped, range - clamped) <= threshold;
        return snapped ? (clamped <= range / 2 ? 0 : range) : clamped;
    }
}
