using UnityEngine;

namespace BetterCompass;

[System.Flags]
internal enum CursorUser { Fishing = 1, Markers = 2, Vendor = 4, Minimap = 8, Configuration = 16, QuestJournal = 32 }

internal struct MapCursorState
{
    private CursorUser owners;
    private bool gameVisible;
    private CursorLockMode gameLock;
    internal bool Held { get; private set; }

    // Keep the lease across Update and through gaps between LateUpdate clients.
    internal void BeginFrame() => owners = 0;

    internal bool CanInteract(bool requested, bool focused, bool visible, CursorLockMode mode) =>
        focused && visible && mode != CursorLockMode.Locked &&
        (!Held || (requested && owners != 0) || (gameVisible && gameLock != CursorLockMode.Locked));

    internal void Set(CursorUser user, bool requested, ref bool visible, ref CursorLockMode mode)
    {
        if (!requested)
        {
            owners &= ~user;
            return;
        }
        if (!Held)
        {
            gameVisible = visible;
            gameLock = mode;
            Held = true;
        }
        owners |= user;
        if (!visible || mode == CursorLockMode.Locked)
        {
            mode = CursorLockMode.None;
            visible = true;
        }
    }

    internal bool CaptureVisibility(bool value)
    {
        if (Held) gameVisible = value;
        return Held;
    }

    internal bool CaptureLock(CursorLockMode value)
    {
        if (Held) gameLock = value;
        return Held;
    }

    internal void Finish(ref bool visible, ref CursorLockMode mode)
    {
        if (!Held || owners != 0) return;
        Held = false;
        // Respect an unrelated caller that took the pointer away from us.
        if (!visible || mode == CursorLockMode.Locked) return;
        visible = gameVisible;
        mode = gameLock;
    }

    internal void LoseFocus() => this = default;
}
