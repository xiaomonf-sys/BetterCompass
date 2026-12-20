using UnityEngine;

namespace BetterCompass;

internal interface IMinimapSettings
{
    int Width { get; }
    int Height { get; }
    int X { get; }
    int Y { get; }
    int Zoom { get; }
    int Opacity { get; }
    bool Snap { get; }
    int SnapDistance { get; }
    KeyCode ZoomIn { get; }
    KeyCode ZoomOut { get; }
    KeyCode DragModifier { get; }
    void SavePosition(Vector2Int position);
    void SaveZoom(int zoom);
}

internal static class MinimapLayout
{
    internal const int WidthMin = 160, WidthMax = 680, WidthDefault = 300;
    internal const int HeightMin = 120, HeightMax = 560, HeightDefault = 218;
    internal const int ZoomMin = 50, ZoomMax = 250, ZoomDefault = 100, ZoomStep = 15;
    internal const int OpacityMin = 30, OpacityMax = 100, OpacityDefault = 92;
    internal const int SnapMax = 160, SnapDefault = 36;

    internal static void StepZoom(this IMinimapSettings settings, int steps)
    {
        int zoom = Mathf.Clamp(settings.Zoom + steps * ZoomStep, ZoomMin, ZoomMax);
        if (zoom != settings.Zoom)
            settings.SaveZoom(zoom);
    }

    internal static Rect ScreenBounds(Rect safe, Rect camera) =>
        Rect.MinMaxRect(Mathf.Max(safe.xMin, camera.xMin), Mathf.Max(safe.yMin, camera.yMin),
            Mathf.Min(safe.xMax, camera.xMax), Mathf.Min(safe.yMax, camera.yMax));

    internal static float PixelScale(Rect screen) => Mathf.Min(screen.height / 1080, screen.width / 720);

    internal static PanelPlacement Placement(this IMinimapSettings settings, Rect screen, float scale) =>
        new PanelPlacement(screen, new Vector2(settings.Width, settings.Height) * scale,
            scale, settings.Snap ? settings.SnapDistance * scale : 0);
}
