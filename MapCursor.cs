using UnityEngine;

namespace BetterCompass;

internal static class MapCursor
{
    private static MapCursorState state;

    internal static bool ModifierHeld(KeyCode extra) =>
        Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
        (extra != KeyCode.None && Input.GetKey(extra));

    internal static bool Ready => CanInteract(true);
    internal static bool CanInteract(bool requested) =>
        state.CanInteract(requested, Application.isFocused, Cursor.visible, Cursor.lockState);

    internal static void BeginFrame() => state.BeginFrame();

    internal static void Set(CursorUser user, bool requested)
    {
        if (!Application.isFocused) { LoseFocus(); return; }
        bool visible = Cursor.visible;
        var mode = Cursor.lockState;
        state.Set(user, requested, ref visible, ref mode);
        if (!requested) return;
        Apply(visible, mode);
    }

    internal static void EndFrame()
    {
        if (!state.Held) return;
        if (!Application.isFocused) { LoseFocus(); return; }
        bool visible = Cursor.visible;
        var mode = Cursor.lockState;
        state.Finish(ref visible, ref mode);
        Apply(visible, mode);
    }

    internal static void LoseFocus() => state.LoseFocus();

    private static void Apply(bool visible, CursorLockMode mode)
    {
        if (Cursor.lockState != mode) Cursor.lockState = mode;
        if (Cursor.visible != visible) Cursor.visible = visible;
    }

    internal static void GameVisibility(bool value)
    {
        if (!state.CaptureVisibility(value)) Cursor.visible = value;
    }

    internal static void GameLock(CursorLockMode value)
    {
        if (!state.CaptureLock(value)) Cursor.lockState = value;
    }
}
